[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$GameRoot,
    [string]$ManagedPath,
    [string]$DotnetExe = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$GameRoot = (Resolve-Path -LiteralPath $GameRoot).Path
$required = @('Assembly-CSharp.dll', 'UnityStubs.dll', 'Waylith.UnityCompat.dll', 'Waylith.dll')
function Test-ReferenceDirectory([string]$Directory) {
    if (!(Test-Path -LiteralPath $Directory -PathType Container)) { return $false }
    foreach ($name in $required) {
        if (!(Test-Path -LiteralPath (Join-Path $Directory $name) -PathType Leaf)) { return $false }
    }
    return $true
}
if ([string]::IsNullOrWhiteSpace($ManagedPath)) {
    $candidates = @($GameRoot)
    foreach ($relative in @('Managed', 'RimWorldWin64_Data\Managed', 'RimWorld_Data\Managed')) {
        $candidates += (Join-Path $GameRoot $relative)
    }
    $matches = @($candidates | Where-Object { Test-ReferenceDirectory $_ } | Select-Object -Unique)
    if ($matches.Count -eq 0) {
        $matches = @(Get-ChildItem -LiteralPath $GameRoot -Directory |
            Where-Object { $_.Name -notin @('Mods', 'MonoBleedingEdge') } |
            ForEach-Object {
                Get-ChildItem -LiteralPath $_.FullName -Filter 'Waylith.dll' -File -Recurse -ErrorAction SilentlyContinue
            } | ForEach-Object { $_.DirectoryName } |
            Where-Object { Test-ReferenceDirectory $_ } | Select-Object -Unique)
    }
    if ($matches.Count -eq 0) {
        throw "RimWorld 1.7 reference assemblies not found under $GameRoot. Required: $($required -join ', '). Verify the installed game branch or pass -ManagedPath."
    }
    if ($matches.Count -gt 1) {
        throw "Multiple RimWorld 1.7 reference directories found: $($matches -join '; '). Pass -ManagedPath explicitly."
    }
    $ManagedPath = $matches[0]
}
$ManagedPath = (Resolve-Path -LiteralPath $ManagedPath).Path
if (!(Test-ReferenceDirectory $ManagedPath)) {
    throw "Incomplete RimWorld 1.7 reference directory: $ManagedPath. Required: $($required -join ', ')."
}
Write-Host "RimWorld 1.7 references: $ManagedPath"
$modRoot = Split-Path $PSScriptRoot -Parent
$target = Join-Path $modRoot '1.7\Assemblies'
$legacy = Join-Path $modRoot '1.6\Assemblies'
$legacyHashes = @{}
foreach ($name in @('ZoologyMod.dll', 'ZoologyMod.pdb')) {
    $path = Join-Path $legacy $name
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        $legacyHashes[$path] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
    }
}
$stage = Join-Path ([System.IO.Path]::GetTempPath()) ('Zoology17-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
    $source = Join-Path $stage 'src'
    New-Item -ItemType Directory -Path $source | Out-Null
    $project = Join-Path $source 'ZoologyMod.csproj'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ZoologyMod.csproj') -Destination $project
    $files = @(& git -C $PSScriptRoot -c core.quotepath=false ls-files --cached --others --exclude-standard -- '*.cs' | Select-Object -Unique)
    if ($LASTEXITCODE -ne 0 -or $files.Count -eq 0) {
        throw 'Cannot enumerate C# sources. Run from a Git checkout.'
    }
    foreach ($file in $files) {
        if ($file -match '^(codex-build|obj|bin|_Extracted)/') { continue }
        $original = Join-Path $PSScriptRoot $file
        if (!(Test-Path -LiteralPath $original -PathType Leaf)) { continue }
        $destination = Join-Path $source $file
        New-Item -ItemType Directory -Path (Split-Path $destination -Parent) -Force | Out-Null
        Copy-Item -LiteralPath $original -Destination $destination
    }
    $out = Join-Path $stage 'out'
    & $DotnetExe build $project -c Release '-p:RimWorldVersion=1.7' "-p:GameRoot=$GameRoot" "-p:RimWorld17Managed=$ManagedPath" '-p:EnableDefaultEmbeddedResourceItems=false' -o $out
    if ($LASTEXITCODE -ne 0) { throw "RimWorld 1.7 compilation failed (exit $LASTEXITCODE)." }
    foreach ($name in @('ZoologyMod.dll', 'ZoologyMod.pdb')) {
        if (!(Test-Path -LiteralPath (Join-Path $out $name) -PathType Leaf)) {
            throw "Expected build output missing: $name"
        }
    }
    foreach ($path in $legacyHashes.Keys) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ne $legacyHashes[$path]) {
            throw "RimWorld 1.6 assembly changed unexpectedly: $path"
        }
    }
    New-Item -ItemType Directory -Path $target -Force | Out-Null
    foreach ($name in @('ZoologyMod.dll', 'ZoologyMod.pdb')) {
        Copy-Item -LiteralPath (Join-Path $out $name) -Destination (Join-Path $target $name) -Force
    }
    Write-Host "Built: $target\ZoologyMod.dll"
    Write-Host "SHA256: $((Get-FileHash -LiteralPath (Join-Path $target 'ZoologyMod.dll') -Algorithm SHA256).Hash)"
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
