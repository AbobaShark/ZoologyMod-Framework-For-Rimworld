"""Audit every declared route and staging of all static generated categories."""
from __future__ import annotations

import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import pandas as pd
from core.generation_registry import load_registry
from core.pipeline import stage_pipeline
from core.generation_registry import outputs_for
from core.xml_routing import route_dependency, validate_target, plan

CHECKER = Path(__file__).resolve().parents[1]

# Relevant LoadFolders.xml entries are copied from the GitHub main tree at
# 4eb6a84813257cabcdaaf4d58859f66733af00ae. Both versions currently
# have the same conditional paths; use the real names, not guessed placeholders.
RULES = (
    ('Core', None),
    ('DLC/Biotech', 'Ludeon.Rimworld.Biotech'),
    ('DLC/Royalty', 'Ludeon.RimWorld.Royalty'),
    ('DLC/Odyssey', 'Ludeon.Rimworld.Odyssey'),
    ('ModPatches/CombatExtended', 'CETeam.CombatExtended'),
    ('ModPatches/CombatExtended', 'CETeam.CombatExtended_copy'),
    ('ModPatches/VanillaAnimalsExpanded', 'VanillaExpanded.VanillaAnimalsExpanded'),
    ('ModPatches/VanillaAnimalsExpandedRoyal', 'VanillaExpanded.VAERoy'),
    ('ModPatches/VanillaAnimalsExpandedEndangered', 'VanillaExpanded.VAEEndAndExt'),
    ('ModPatches/VanillaAnimalsExpandedWasteland', 'VanillaExpanded.VAEWaste'),
    ('ModPatches/AlphaAnimals', 'sarg.alphaanimals'),
    ('ModPatches/Dinosauria', 'spincrus.dinosauria'),
    ('ModPatches/Megafauna', 'Spino.Megafauna'),
    ('ModPatches/AlphaBiomes', 'sarg.alphabiomes'),
)


def write_loadfolders(mod):
    from lxml import etree as E
    root = E.Element('loadFolders')
    for version in ('v1.6', 'v1.7'):
        item = E.SubElement(root, version)
        for folder, dependency in RULES:
            attrs = {'IfModActive': dependency} if dependency else {}
            E.SubElement(item, 'li', **attrs).text = folder
    (mod/'LoadFolders.xml').write_bytes(E.tostring(root))


class RouteAudit(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.mod = self.root/'Zoology'; self.mod.mkdir()
        write_loadfolders(self.mod)
        (self.root/'checker').mkdir()
        self.stage = self.root/'output'/'staged'

    def test_whole_registry_and_every_static_category(self):
        reg = load_registry(CHECKER/'generation.json', self.mod)
        self.assertEqual((len(reg['groups']), len(reg['biomes']), len(reg['shared_defs'])), (81, 29, 3))
        self.assertEqual(len(outputs_for(reg,'products')), 6)
        seen = set()
        category_paths = []
        category_paths.extend((x['destination'],'animal_patch',x.get('requires')) for x in reg['groups'])
        category_paths.extend((x['destination'],'biome_patch',x.get('requires')) for x in reg['biomes'])
        category_paths.extend((x['destination'],x['category'],x.get('requires')) for x in reg['shared_defs'])
        category_paths.extend((x['destination'],x['category'],x.get('requires')) for x in reg['outputs'])
        for dest, category, required in category_paths:
            with self.subTest(destination=dest):
                self.assertNotIn(dest.lower(), seen)
                seen.add(dest.lower())
                if category != 'source_code':
                    self.assertEqual(route_dependency(self.mod,dest,preferred=required),required)
                self.assertEqual(validate_target(self.mod,{'destination':dest,'category':category,'requires':required}).as_posix(),dest)

    def test_reproduction_paths_cover_energetics_products_and_amphibians(self):
        products=[e['destination'] for e in load_registry(CHECKER/'generation.json',self.mod)['outputs'] if e['pipeline_category']=='products']
        self.assertEqual(set(products), {
            'Core/Patches/Core/Misc/AnimalProducts_Generated.xml',
            'Core/Defs/Misc/EnergeticsProfiles_Generated.xml',
            'DLC/Odyssey/Defs/ThingDefs_Items/AmphibianRoe.xml',
            'DLC/Odyssey/Patches/Misc/CompProperties_EggLayer_Amphibians.xml',
            'ModPatches/Megafauna/Defs/ThingDefs_Items/AquaticReproduction_Generated.xml',
            'ModPatches/Megafauna/Patches/Misc/AquaticReproduction_Generated.xml',
        })
        for path in products:
            with self.subTest(path=path):
                dependency = route_dependency(self.mod,path)
                if path.startswith('Core/'): self.assertIsNone(dependency)
                else: self.assertIsNotNone(dependency)

    def test_conditional_dependency_required_and_conflicts_detected(self):
        odyssey='DLC/Odyssey/Patches/Misc/CompProperties_EggLayer_Odyssey.xml'
        self.assertEqual(route_dependency(self.mod,odyssey),'Ludeon.Rimworld.Odyssey')
        with self.assertRaisesRegex(ValueError,'does not match LoadFolders'):
            route_dependency(self.mod,odyssey,preferred='VanillaExpanded.VAERoy')
        with self.assertRaisesRegex(ValueError,'unconditional'):
            route_dependency(self.mod,'Core/Patches/Core/Misc/example.xml',preferred='Ludeon.Rimworld.Odyssey')
        ce='ModPatches/CombatExtended/Patches/HediffDefs/BionicAnimalVariants_CE.xml'
        self.assertEqual(route_dependency(self.mod,ce),'CETeam.CombatExtended')

    def test_reproduction_stages_dependencies_and_can_be_previewed(self):
        targets = {
            'Core/Patches/Core/Misc/AnimalProducts_Generated.xml': b'<Patch><Operation Class="PatchOperationConditional"/></Patch>',
            'DLC/Odyssey/Patches/Misc/CompProperties_EggLayer_Amphibians.xml': b'<Patch><Operation Class="PatchOperationConditional"/></Patch>',
            'DLC/Odyssey/Defs/ThingDefs_Items/AmphibianRoe.xml': b'<Defs><ThingDef/></Defs>',
        }
        energetics = 'Core/Defs/Misc/EnergeticsProfiles_Generated.xml'
        for dest, payload in targets.items():
            f=self.mod/dest; f.parent.mkdir(parents=True,exist_ok=True)
            f.write_bytes(b'<Defs/>' if '/Defs/' in dest else b'<Patch/>')
        with (patch('core.pipeline.render_reproduction',return_value=(list(targets.items()),[])),
              patch('core.pipeline._read_repro',return_value=pd.DataFrame()),
              patch('core.pipeline.render_energetics_profiles',return_value=(b'<Defs/>',{}))):
            out=stage_pipeline('unused-source',root=self.root,registry_path=CHECKER/'generation.json',
                               output_dir=self.stage,categories=('products',))
        obj=json.loads(out.read_text(encoding='utf8'))
        self.assertEqual({e['destination'] for e in obj['files']}, set(targets) | {energetics})
        for entry in obj['files']:
            self.assertEqual(entry['requires'],route_dependency(self.mod,entry['destination']))
        actions,_ = plan(out,self.root)
        self.assertEqual({a[3]:a[0] for a in actions},
                         {**dict.fromkeys(targets,'replace'), energetics:'copy'})
        self.assertEqual((self.mod/next(iter(targets))).read_bytes(), b'<Patch/>')

    def test_generation_report_and_deployment_are_independent_across_real_runs(self):
        from core.xml_routing import deploy
        from rimworld_patch_generator import generation_summary, deployment_summary
        dest = 'Core/Patches/Core/Misc/AnimalProducts_Generated.xml'
        energetics = 'Core/Defs/Misc/EnergeticsProfiles_Generated.xml'
        target = self.mod/dest
        target.parent.mkdir(parents=True)
        target.write_bytes(b'<Patch/>')

        def generate(payload):
            with (patch('core.pipeline.render_reproduction', return_value=([(dest, payload)], [])),
                  patch('core.pipeline._read_repro', return_value=pd.DataFrame()),
                  patch('core.pipeline.render_energetics_profiles', return_value=(b'<Defs/>', {}))):
                return stage_pipeline('unused-source', root=self.root,
                    registry_path=CHECKER/'generation.json', output_dir=self.stage,
                    categories=('products',), optimize=False)

        first = generate(b'<Patch><First/></Patch>')
        self.assertIn('Generated: 2 files (2 XML, 0 other)', generation_summary(first))
        self.assertIn('2 new to staging, 0 changed, 0 identical', generation_summary(first))
        self.assertEqual(target.read_bytes(), b'<Patch/>')
        self.assertEqual({op[3]: op[0] for op in deploy(first,self.root,current_run_only=True)},
                         {dest: 'replace', energetics: 'copy'})
        self.assertIn('0 changes (0 XML files)', deployment_summary(plan(first,self.root,current_run_only=True)[0]))
        self.assertIn('Generated: 2 files', generation_summary(first))

        second = generate(b'<Patch><Second/></Patch>')
        self.assertIn('0 new to staging, 1 changed, 1 identical', generation_summary(second))
        self.assertIn('UPDATED OUTPUT: '+dest, generation_summary(second))
        self.assertEqual(target.read_bytes(), b'<Patch><First/></Patch>')
        self.assertEqual({op[3]: op[0] for op in deploy(second,self.root,current_run_only=True)},
                         {dest: 'replace', energetics: 'skip'})
        self.assertEqual(target.read_bytes(), b'<Patch><Second/></Patch>')

        third = generate(b'<Patch><Second/></Patch>')
        self.assertIn('Generated: 2 files', generation_summary(third))
        self.assertIn('0 new to staging, 0 changed, 2 identical', generation_summary(third))
        self.assertTrue(all(op[0]=='skip' for op in deploy(third,self.root,current_run_only=True)))

    def test_only_evaluated_species_profiles_are_life_stage_outputs(self):
        outputs=outputs_for(load_registry(CHECKER/'generation.json',self.mod),'life-stages')
        self.assertEqual({e['id'] for e in outputs},
                         {'life-stages.species','life-stages.attacks.cs',
                          'life-stages.sex','life-stages.juvenile-graphics'})
        self.assertEqual(len(outputs),4)
        self.assertFalse(any('LifeStageDefs/LifeStages' in e['destination'] for e in outputs))

    def test_generation_never_reintroduces_legacy_life_stage_xml(self):
        from core.generated_source_contract import LIFE_STAGE_ATTACK_CSHARP_HEADER
        from core.xml_routing import deploy
        old=('Core/Patches/Core/LifeStageDefs/LifeStages.xml',
             'Core/Patches/Core/LifeStageDefs/CombatPowerFactors.xml',
             'ModPatches/CombatExtended/Patches/LifeStageDefs/LifeStages_CE.xml')
        for destination in old:
            target=self.mod/destination
            target.parent.mkdir(parents=True,exist_ok=True)
            target.write_text('<Patch><existing/></Patch>',encoding='utf-8')
        cs=(LIFE_STAGE_ATTACK_CSHARP_HEADER
            +'\nnamespace ZoologyMod { internal static class ZoologyGeneratedLifeStageAttacks {} }\n').encode()
        with (patch('core.pipeline.read_table',return_value=pd.DataFrame()),
              patch('core.pipeline.render_species_life_stage_profiles',
                    return_value=(b'<Defs/>',{})),
              patch('core.pipeline.render_life_stage_attack_profiles_cs',
                    return_value=(cs,{})),
              patch('core.pipeline.render_juvenile_graphic_profiles',
                    return_value=(b'<Defs/>',{}))):
            result=stage_pipeline('test',root=self.root,registry_path=CHECKER/'generation.json',
                                  output_dir=self.stage,categories=('life-stages',),ce=True)
        manifest=json.loads(result.read_text())
        self.assertEqual(len(manifest['generated_this_run']),3)
        self.assertFalse(set(old)&set(manifest['generated_this_run']))
        self.assertEqual(len(manifest['remove']),6)
        deploy(result,self.root,current_run_only=True)
        for destination in old:
            self.assertFalse((self.mod/destination).exists())
        self.assertTrue((self.mod/'Core/Defs/Misc/LifeStageProfiles_Generated.xml').is_file())
        self.assertTrue((self.mod/'Source/Behaviour/Shared/ZoologyLifeStageAttackProfiles_Generated.cs').is_file())

    def test_partial_generation_keeps_staged_reproduction_when_static_changed(self):
        product='DLC/Odyssey/Patches/Misc/CompProperties_EggLayer_Amphibians.xml'
        p=self.mod/product;p.parent.mkdir(parents=True,exist_ok=True);p.write_text('<Patch/>')
        bionic='Core/Defs/HediffDefs/BionicAnimalVariants.xml'
        b=self.mod/bionic;b.parent.mkdir(parents=True,exist_ok=True);b.write_text('<Defs/>')
        with (patch('core.pipeline.render_reproduction',return_value=([(product,b'<Patch><Operation/></Patch>')],[])),
              patch('core.pipeline._read_repro',return_value=pd.DataFrame()),
              patch('core.pipeline.render_energetics_profiles',return_value=(b'<Defs/>',{}))):
            stage_pipeline('unused-source',root=self.root,registry_path=CHECKER/'generation.json',
                           output_dir=self.stage,categories=('products',))
        with patch('core.pipeline.read_table',return_value=pd.DataFrame()), \
             patch('core.pipeline.update_bionics',return_value=([],[])):
            out=stage_pipeline('unused-source',root=self.root,registry_path=CHECKER/'generation.json',
                               output_dir=self.stage,categories=('bionics',),ce=False)
        entries={x['destination']:x for x in json.loads(out.read_text())['files']}
        self.assertEqual(len(entries),3)
        self.assertEqual(entries[product]['requires'],'Ludeon.Rimworld.Odyssey')
        self.assertEqual(entries[bionic]['requires'],None)
        self.assertEqual(len(plan(out,self.root)[0]),3)


if __name__ == '__main__': unittest.main()

class RoutingAuditExtensions(unittest.TestCase):
    def test_aggregate_audit_catches_missing_static_files(self):
        from core.generation_registry import audit_routes
        with tempfile.TemporaryDirectory() as tmp:
            mod=Path(tmp)/'Zoology';mod.mkdir();write_loadfolders(mod)
            report=audit_routes(CHECKER/'generation.json',mod)
            self.assertEqual(set(report['missing_static']), {
                'DLC/Odyssey/Defs/ThingDefs_Items/AmphibianRoe.xml',
                'DLC/Odyssey/Patches/Misc/CompProperties_EggLayer_Amphibians.xml',
                'Core/Defs/HediffDefs/BionicAnimalVariants.xml',
            })
            with self.assertRaisesRegex(ValueError,'Missing installed static XML'):
                audit_routes(CHECKER/'generation.json',mod,require_static_sources=True)

    def test_old_staging_without_dependency_is_repaired_on_next_stage(self):
        from core.pipeline import stage_pipeline
        from core.xml_routing import plan
        from unittest.mock import patch
        with tempfile.TemporaryDirectory() as tmp:
            root=Path(tmp);mod=root/'Zoology';mod.mkdir();write_loadfolders(mod)
            target='DLC/Odyssey/Patches/Misc/CompProperties_EggLayer_Amphibians.xml'
            f=mod/target;f.parent.mkdir(parents=True);f.write_text('<Patch/>')
            stage=root/'staging'
            with (patch('core.pipeline.render_reproduction',return_value=([(target,b'<Patch><li/></Patch>')],[])),
                  patch('core.pipeline._read_repro',return_value=pd.DataFrame()),
                  patch('core.pipeline.render_energetics_profiles',return_value=(b'<Defs/>',{}))):
                staged=stage_pipeline('dummy',root=root,registry_path=CHECKER/'generation.json',
                        output_dir=stage,categories=('products',))
            content=json.loads(staged.read_text())
            next(x for x in content['files'] if x['destination']==target)['requires']=None
            staged.write_text(json.dumps(content))
            # Regenerate a disjoint category; the old staged patch is retained
            # but its conditional LoadFolders requirement is revalidated.
            bionic='Core/Defs/HediffDefs/BionicAnimalVariants.xml';bf=mod/bionic
            bf.parent.mkdir(parents=True);bf.write_text('<Defs/>')
            with patch('core.pipeline.read_table',return_value=pd.DataFrame()), \
                 patch('core.pipeline.update_bionics',return_value=([],[])):
                staged=stage_pipeline('dummy',root=root,registry_path=CHECKER/'generation.json',
                        output_dir=stage,categories=('bionics',),ce=False)
            after=json.loads(staged.read_text())
            self.assertEqual(next(x for x in after['files'] if x['destination']==target)['requires'],
                             'Ludeon.Rimworld.Odyssey')
            self.assertEqual(len(plan(staged,root)[0]),3)

    def test_cached_excel_tabs_are_revision_aware(self):
        from core.animalstats_source import read_excel_cached
        with tempfile.TemporaryDirectory() as tmp:
            p=Path(tmp)/'example.xlsx'
            pd.DataFrame({'Value':['first']}).to_excel(p,index=False,sheet_name='Animals')
            self.assertEqual(read_excel_cached(p,sheet_name='Animals').iloc[0]['Value'],'first')
            pd.DataFrame({'Value':['second']}).to_excel(p,index=False,sheet_name='Animals')
            self.assertEqual(read_excel_cached(p,sheet_name='Animals').iloc[0]['Value'],'second')
