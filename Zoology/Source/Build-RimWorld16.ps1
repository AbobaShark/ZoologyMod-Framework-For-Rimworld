[CmdletBinding()]
param(
    [string]$ManagedPath,
    [switch]$NoInstall
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSEdition -ne 'Desktop') {
    throw 'Run with Windows PowerShell 5.1 (powershell.exe).'
}
if ([string]::IsNullOrWhiteSpace($ManagedPath)) {
    $ManagedPath = Join-Path $PSScriptRoot 'RimWorldAssemblies'
}
$project = Join-Path $PSScriptRoot 'ZoologyMod.csproj'
$modRoot = Split-Path $PSScriptRoot -Parent
$target = Join-Path $modRoot '1.6\Assemblies'
$modern = Join-Path $modRoot '1.7\Assemblies\ZoologyMod.dll'
$modernHash = (Get-FileHash -LiteralPath $modern -Algorithm SHA256).Hash
$ManagedPath = (Resolve-Path -LiteralPath $ManagedPath).Path
foreach ($name in @('Assembly-CSharp.dll','UnityEngine.dll','UnityEngine.UI.dll','UnityEngine.CoreModule.dll','UnityEngine.IMGUIModule.dll','UnityEngine.TextRenderingModule.dll')) {
    if (!(Test-Path -LiteralPath (Join-Path $ManagedPath $name) -PathType Leaf)) {
        throw "Missing RimWorld 1.6 reference: $name"
    }
}
function Get-AssemblyReferences([string]$Path) {
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    return [System.Reflection.Assembly]::ReflectionOnlyLoad($bytes).GetReferencedAssemblies()
}
function Assert-LegacyAssembly([string]$Path) {
    $refs = @(Get-AssemblyReferences $Path)
    if (!($refs | Where-Object { $_.Name -eq 'mscorlib' -and $_.Version.Major -eq 4 })) {
        throw "Expected .NET Framework/Mono assembly: $Path"
    }
    $bad = @($refs | Where-Object {
        $_.Name -in @('Waylith','Waylith.UnityCompat','UnityStubs') -or
        ($_.Name -match '^(System\.Runtime|System\.Collections|System\.Private\.CoreLib)$' -and $_.Version.Major -ge 5)
    })
    if ($bad.Count -gt 0) { throw "Incompatible references in $Path : $bad" }
}
Assert-LegacyAssembly (Join-Path $ManagedPath 'Assembly-CSharp.dll')
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('Zoology16-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $source = Join-Path $stage 'src'
    New-Item -ItemType Directory -Path $source | Out-Null
    $stagedProject = Join-Path $source 'ZoologyMod.csproj'
    Copy-Item -LiteralPath $project -Destination $stagedProject
    # Stage tracked source files from the working tree, without local build caches.
    $files = @(& git -C $PSScriptRoot ls-files -- '*.cs')
    if ($LASTEXITCODE -ne 0 -or $files.Count -eq 0) {
        throw 'Cannot enumerate tracked C# sources. Run from a Git checkout.'
    }
    foreach ($file in $files) {
        if ($file -match '^(codex-build|obj|bin)/') { continue }
        $destination = Join-Path $source $file
        New-Item -ItemType Directory -Path (Split-Path $destination -Parent) -Force | Out-Null
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $destination
    }
    $out = Join-Path $stage 'out'
    & dotnet build $stagedProject -c Release '-p:RimWorldVersion=1.6' "-p:RimWorld16Managed=$ManagedPath" '-p:EnableDefaultEmbeddedResourceItems=false' -o $out
    if ($LASTEXITCODE -ne 0) { throw "RimWorld 1.6 compilation failed (exit $LASTEXITCODE)." }
    $dll = Join-Path $out 'ZoologyMod.dll'
    Assert-LegacyAssembly $dll
    if ((Get-FileHash -LiteralPath $modern -Algorithm SHA256).Hash -ne $modernHash) {
        throw 'RimWorld 1.7 assembly changed unexpectedly.'
    }
    if ($NoInstall) {
        Write-Host "Validated DLL: $dll"
        Write-Host "SHA256: $((Get-FileHash -LiteralPath $dll -Algorithm SHA256).Hash)"
        Write-Host "Output retained in $stage"
    } else {
        New-Item -ItemType Directory -Path $target -Force | Out-Null
        Copy-Item -LiteralPath $dll -Destination (Join-Path $target 'ZoologyMod.dll') -Force
        $pdb = Join-Path $out 'ZoologyMod.pdb'
        if (Test-Path -LiteralPath $pdb) {
            Copy-Item -LiteralPath $pdb -Destination (Join-Path $target 'ZoologyMod.pdb') -Force
        }
        Write-Host "Installed: $target\ZoologyMod.dll"
        Write-Host "SHA256: $((Get-FileHash -LiteralPath (Join-Path $target 'ZoologyMod.dll') -Algorithm SHA256).Hash)"
    }
} finally {
    if (!$NoInstall) { Remove-Item -LiteralPath $stage -Recurse -Force }
}
