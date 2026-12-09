import sys
import tempfile
import unittest
from pathlib import Path

import pandas as pd
from lxml import etree as LET


CHECKER_DIR = Path(__file__).resolve().parents[1]
if str(CHECKER_DIR) not in sys.path:
    sys.path.insert(0, str(CHECKER_DIR))

from core.rimworld_original_xml import OriginalXmlIndex
from core.rimworld_patch_apply import PatchApplier
from core.patch_engine import PatchGenerator
from core.rimworld_patch_optimizer import PatchOptimizer
from core.xml_routing import load_rules
from rimworld_xml_generator import build_ce_patch, update_ce_on_thing_inplace


class PatchOptimizerRuntimeGuardTests(unittest.TestCase):
    def _index(self):
        temp_dir = tempfile.TemporaryDirectory()
        self.addCleanup(temp_dir.cleanup)
        xml_path = Path(temp_dir.name) / "Races.xml"
        xml_path.write_text(
            """<?xml version="1.0" encoding="utf-8"?>
<Defs>
  <ThingDef Name="BigCatThingBase" Abstract="True">
    <race>
      <lifeStageAges>
        <li><def>AnimalAdult</def><minAge>0.5</minAge></li>
      </lifeStageAges>
    </race>
  </ThingDef>
  <ThingDef ParentName="BigCatThingBase">
    <defName>Panther</defName>
  </ThingDef>
</Defs>
""",
            encoding="utf-8",
        )
        return OriginalXmlIndex(temp_dir.name).load()

    def test_duplicate_reference_target_disables_semantic_optimization(self):
        temp_dir = tempfile.TemporaryDirectory()
        self.addCleanup(temp_dir.cleanup)
        base = Path(temp_dir.name)
        for filename in ("First.xml", "Second.xml"):
            (base / filename).write_text(
                '<Defs><ThingDef Name="LeatherBase" Abstract="True">'
                '<statBases><MarketValue>1</MarketValue></statBases>'
                '</ThingDef></Defs>', encoding='utf-8')
        index = OriginalXmlIndex(str(base)).load()
        self.assertEqual(len(index.duplicates), 1)
        patch = LET.fromstring(
            b'<Patch><Operation Class="PatchOperationReplace">'
            b'<xpath>/Defs/ThingDef[@Name="LeatherBase"]/statBases/MarketValue</xpath>'
            b'<value><MarketValue>1</MarketValue></value>'
            b'</Operation></Patch>')
        optimizer = PatchOptimizer(index)
        result = optimizer.optimize(patch)
        self.assertEqual(len(result), 1)
        self.assertEqual(result[0].get("Class"), "PatchOperationReplace")
        self.assertEqual(optimizer.stats["semantic_skipped_ambiguous_def"], 1)

    def test_unrelated_duplicate_does_not_disable_unique_def_optimization(self):
        temp_dir = tempfile.TemporaryDirectory()
        self.addCleanup(temp_dir.cleanup)
        base = Path(temp_dir.name)
        for filename in ("First.xml", "Second.xml"):
            (base / filename).write_text(
                '<Defs><ThingDef Name="SharedBase" Abstract="True"/></Defs>',
                encoding='utf-8')
        (base / "Unique.xml").write_text(
            '<Defs><ThingDef><defName>UniqueAnimal</defName>'
            '<statBases><MarketValue>1</MarketValue></statBases>'
            '</ThingDef></Defs>', encoding='utf-8')
        index = OriginalXmlIndex(str(base)).load()
        self.assertTrue(index.duplicates)
        patch = LET.fromstring(
            b'<Patch><Operation Class="PatchOperationReplace">'
            b'<xpath>/Defs/ThingDef[defName="UniqueAnimal"]/statBases/MarketValue</xpath>'
            b'<value><MarketValue>1</MarketValue></value>'
            b'</Operation></Patch>')
        optimizer = PatchOptimizer(index)
        optimizer.optimize(patch)
        self.assertEqual(optimizer.stats["semantic_skipped_ambiguous_def"], 0)

    def test_missing_field_add_precondition_is_kept_by_default(self):
        patch = LET.fromstring(
            b"""<Patch>
  <Operation Class="PatchOperationConditional">
    <xpath>/Defs/ThingDef[defName = "Panther"]/race</xpath>
    <nomatch Class="PatchOperationAdd">
      <xpath>/Defs/ThingDef[defName = "Panther"]</xpath>
      <value><race/></value>
    </nomatch>
  </Operation>
</Patch>"""
        )

        optimizer = PatchOptimizer(self._index())
        optimized = optimizer.optimize(patch)

        self.assertEqual(optimized[0].get("Class"), "PatchOperationConditional")
        self.assertEqual(optimizer.stats["conditionals_kept_missing_target_guard"], 1)

    def test_closed_world_mode_can_still_resolve_missing_field_guard(self):
        patch = LET.fromstring(
            b"""<Patch>
  <Operation Class="PatchOperationConditional">
    <xpath>/Defs/ThingDef[defName = "Panther"]/race</xpath>
    <nomatch Class="PatchOperationAdd">
      <xpath>/Defs/ThingDef[defName = "Panther"]</xpath>
      <value><race/></value>
    </nomatch>
  </Operation>
</Patch>"""
        )

        optimized = PatchOptimizer(
            self._index(),
            preserve_missing_target_guards=False,
        ).optimize(patch)

        self.assertEqual(optimized[0].get("Class"), "PatchOperationAdd")

    def test_missing_defensive_remove_is_not_discarded(self):
        patch = LET.fromstring(
            b"""<Patch>
  <Operation Class="PatchOperationConditional">
    <xpath>/Defs/ThingDef[@Name = "BigCatThingBase"]/race/litterSizeCurve</xpath>
    <match Class="PatchOperationRemove">
      <xpath>/Defs/ThingDef[@Name = "BigCatThingBase"]/race/litterSizeCurve</xpath>
    </match>
  </Operation>
</Patch>"""
        )

        optimized = PatchOptimizer(self._index()).optimize(patch)

        self.assertEqual(len(optimized), 1)
        self.assertEqual(optimized[0].get("Class"), "PatchOperationConditional")

    def test_panther_fields_replace_earlier_mod_values_without_duplicates(self):
        generator = PatchGenerator.__new__(PatchGenerator)
        patch = LET.Element("Patch")
        ensure_race = LET.fromstring(
            b"""<Operation Class="PatchOperationConditional">
  <xpath>/Defs/ThingDef[defName = "Panther"]/race</xpath>
  <nomatch Class="PatchOperationAdd">
    <xpath>/Defs/ThingDef[defName = "Panther"]</xpath>
    <value><race/></value>
  </nomatch>
</Operation>"""
        )
        patch.append(ensure_race)
        patch.append(
            generator.create_life_stage_full_replace_or_add(
                "Panther",
                "0.2",
                "0.4",
            )
        )
        patch.append(
            generator.create_litter_curve_replace(
                "Panther",
                [(0.4, 0), (1.6, 1)],
            )
        )

        index = self._index()
        optimized = PatchOptimizer(index).optimize(patch)
        runtime_root = index.clone_root()
        panther = runtime_root.xpath('./ThingDef[defName="Panther"]')[0]
        prior_race = LET.SubElement(panther, "race")
        prior_stages = LET.SubElement(prior_race, "lifeStageAges")
        prior_stage = LET.SubElement(prior_stages, "li")
        LET.SubElement(prior_stage, "def").text = "PriorModStage"
        prior_litter = LET.SubElement(prior_race, "litterSizeCurve")
        prior_points = LET.SubElement(prior_litter, "points")
        LET.SubElement(prior_points, "li").text = "(99, 1)"

        PatchApplier(record_missing=True).apply_patch_root(optimized, runtime_root)

        self.assertEqual(len(panther.findall("race")), 1)
        self.assertEqual(len(panther.findall("race/lifeStageAges")), 1)
        self.assertEqual(len(panther.findall("race/litterSizeCurve")), 1)
        self.assertEqual(
            panther.xpath("race/lifeStageAges/li/def/text()"),
            ["AnimalBaby", "AnimalJuvenile", "AnimalAdult"],
        )
        self.assertEqual(panther.xpath("race/lifeStageAges/@Inherit"), ["False"])
        self.assertEqual(panther.xpath("race/litterSizeCurve/@Inherit"), ["False"])


class FullListReplacementTests(unittest.TestCase):
    def setUp(self):
        self.generator = PatchGenerator.__new__(PatchGenerator)

    def test_life_stage_replacement_disables_list_inheritance(self):
        op = self.generator.create_life_stage_full_replace_or_add(
            "Panther",
            "0.2",
            "0.4",
            inherit_false=False,
        )

        nodes = op.xpath("./match/value/lifeStageAges | ./nomatch/value/lifeStageAges")
        self.assertEqual(len(nodes), 2)
        self.assertTrue(all(node.get("Inherit") == "False" for node in nodes))

    def test_litter_curve_replacement_disables_point_inheritance(self):
        op = self.generator.create_litter_curve_replace(
            "Panther",
            [(0.4, 0), (1.6, 1)],
            inherit_false=False,
        )

        nodes = op.xpath("./match/value/litterSizeCurve | ./nomatch/value/litterSizeCurve")
        self.assertEqual(len(nodes), 2)
        self.assertTrue(all(node.get("Inherit") == "False" for node in nodes))


class CombatExtendedBodyShapeSafetyTests(unittest.TestCase):
    def _generate_ce_block(self, shapes):
        generator = PatchGenerator.__new__(PatchGenerator)
        vanilla_rows = [
            {
                "XML name": f"<li>{def_name}</li>",
                "Parrent abstract": "BaseTestAnimal",
            }
            for def_name in shapes
        ]
        ce_rows = [
            {
                "XML name": f"<li>{def_name}</li>",
                "Body shape": body_shape,
            }
            for def_name, body_shape in shapes.items()
        ]
        generator.vanilla_df = pd.DataFrame(vanilla_rows)
        generator.ce_df = pd.DataFrame(ce_rows)
        def_to_row = {
            def_name: generator.vanilla_df.iloc[index]
            for index, def_name in enumerate(shapes)
        }
        return generator.generate_ce_block(def_to_row, LET.Element("Defs"))

    def _body_shape_remove_xpaths(self, patch):
        return [
            xpath
            for xpath in patch.xpath('.//*[@Class="PatchOperationRemove"]/xpath/text()')
            if "RacePropertiesExtensionCE" in xpath and xpath.rstrip().endswith("/bodyShape")
        ]

    def _assert_concrete_body_shape_upsert(self, patch, def_name, expected):
        target_xpath = (
            f'Defs/ThingDef[defName="{def_name}"]/modExtensions/'
            'li[@Class="CombatExtended.RacePropertiesExtensionCE"]'
        )
        operations = [
            node
            for node in patch.xpath('.//li[@Class="PatchOperationConditional"]')
            if node.findtext("xpath") == target_xpath
        ]
        self.assertEqual(len(operations), 1, def_name)
        self.assertEqual(set(operations[0].xpath(".//bodyShape/text()")), {expected})

    def test_different_child_shapes_remove_whole_parent_extension(self):
        patch = self._generate_ce_block(
            {
                "Megaspider": "QuadrupedLow",
                "TestLarva": "Serpentine",
            }
        )

        parent_extension_xpath = (
            'Defs/ThingDef[@Name="BaseTestAnimal"]/modExtensions/'
            'li[@Class="CombatExtended.RacePropertiesExtensionCE"]'
        )
        remove_xpaths = patch.xpath(
            './/*[@Class="PatchOperationRemove"]/xpath/text()'
        )
        self.assertIn(parent_extension_xpath, remove_xpaths)
        self.assertEqual(self._body_shape_remove_xpaths(patch), [])
        self._assert_concrete_body_shape_upsert(
            patch, "Megaspider", "QuadrupedLow"
        )
        self._assert_concrete_body_shape_upsert(
            patch, "TestLarva", "Serpentine"
        )

    def test_common_parent_shape_is_also_written_to_every_child(self):
        patch = self._generate_ce_block(
            {
                "CatA": "Quadruped",
                "CatB": "Quadruped",
            }
        )

        self.assertEqual(self._body_shape_remove_xpaths(patch), [])
        self._assert_concrete_body_shape_upsert(patch, "CatA", "Quadruped")
        self._assert_concrete_body_shape_upsert(patch, "CatB", "Quadruped")

    def test_ce_guard_uses_package_identity(self):
        patch = self._generate_ce_block({"TestAnimal": "Quadruped"})
        self.assertEqual(patch.get("Class"), "ZoologyMod.PatchOperation_FindCombatExtended")
        for active, expected in [([], False), (["ceteam.combatextended"], True),
                                 (["ceteam.combatextended_copy"], True)]:
            with self.subTest(active=active):
                root = LET.fromstring(b"""<Defs>
                    <ThingDef Name="BaseTestAnimal" Abstract="True"/>
                    <ThingDef><defName>TestAnimal</defName></ThingDef>
                </Defs>""")
                PatchApplier(active_mods=active, record_missing=False).apply_patch_root(patch, root)
                self.assertEqual(bool(root.xpath(
                    './ThingDef[defName="TestAnimal"]/modExtensions/'
                    'li[@Class="CombatExtended.RacePropertiesExtensionCE"]/bodyShape'
                )), expected)

    def test_missing_body_shape_fails_generation(self):
        with self.assertRaisesRegex(
            ValueError, "Combat Extended Body shape is required"
        ):
            self._generate_ce_block({"BrokenAnimal": ""})

    def test_standalone_generator_never_removes_child_body_shape(self):
        patch = build_ce_patch(
            "CatA",
            pd.Series({"XML name": "<li>CatA</li>"}),
            pd.Series({"Body shape": "Quadruped"}),
            parent_abstract="BaseTestAnimal",
            ce_parent_common={"Body shape": "Quadruped"},
            generate_parent=True,
        )

        self.assertEqual(self._body_shape_remove_xpaths(patch), [])
        body_shape_values = patch.xpath(
            './/li[@Class="CombatExtended.RacePropertiesExtensionCE"]/'
            "bodyShape/text()"
        )
        self.assertEqual(body_shape_values, ["Quadruped", "Quadruped"])

    def test_patch_fills_body_shape_on_every_existing_extension(self):
        patch = self._generate_ce_block({"TestAnimal": "Quadruped"})
        runtime_root = LET.fromstring(
            b"""<Defs>
  <ThingDef Name="BaseTestAnimal" Abstract="True"/>
  <ThingDef>
    <defName>TestAnimal</defName>
    <modExtensions>
      <li Class="CombatExtended.RacePropertiesExtensionCE">
        <bodyShape>OldShape</bodyShape>
      </li>
      <li Class="CombatExtended.RacePropertiesExtensionCE">
        <canParry>true</canParry>
      </li>
    </modExtensions>
  </ThingDef>
</Defs>"""
        )

        PatchApplier(
            active_mods=["ceteam.combatextended"],
            record_missing=True,
        ).apply_patch_root(patch, runtime_root)

        extensions = runtime_root.xpath(
            './ThingDef[defName="TestAnimal"]/modExtensions/'
            'li[@Class="CombatExtended.RacePropertiesExtensionCE"]'
        )
        self.assertEqual(
            [extension.findtext("bodyShape") for extension in extensions],
            ["Quadruped", "Quadruped"],
        )

    def test_inplace_generator_fills_body_shape_on_every_extension(self):
        runtime_root = LET.fromstring(
            b"""<Defs>
  <ThingDef>
    <defName>TestAnimal</defName>
    <modExtensions>
      <li Class="CombatExtended.RacePropertiesExtensionCE">
        <bodyShape>OldShape</bodyShape>
      </li>
      <li Class="CombatExtended.RacePropertiesExtensionCE">
        <canParry>true</canParry>
      </li>
    </modExtensions>
  </ThingDef>
</Defs>"""
        )
        thing = runtime_root.find("ThingDef")

        update_ce_on_thing_inplace(
            runtime_root,
            thing,
            pd.Series({"XML name": "<li>TestAnimal</li>"}),
            pd.Series({"Body shape": "Quadruped"}),
        )

        extensions = thing.xpath(
            './modExtensions/'
            'li[@Class="CombatExtended.RacePropertiesExtensionCE"]'
        )
        self.assertEqual(
            [extension.findtext("bodyShape") for extension in extensions],
            ["Quadruped", "Quadruped"],
        )

    def test_committed_patches_never_remove_only_body_shape(self):
        mod = CHECKER_DIR.parent / "Zoology"
        # Scan the directories RimWorld loads, including optional content for
        # either supported version. Local builds also live under the mod root.
        content_roots = {mod}
        for rules in load_rules(mod).values():
            content_roots.update(mod / folder for folder, _ in rules)
        roots = [root / kind for root in sorted(content_roots) for kind in ("Defs", "Patches")]
        roots.append(CHECKER_DIR / "output/staged/files")
        unsafe = []
        incomplete_extensions = []
        for root in roots:
            for xml_path in root.rglob("*.xml"):
                patch = LET.parse(str(xml_path))
                for xpath in self._body_shape_remove_xpaths(patch):
                    unsafe.append(f"{xml_path}: {xpath}")
                for extension in patch.xpath(
                    './/value/li[@Class="CombatExtended.RacePropertiesExtensionCE"]'
                ):
                    body_shape = extension.findtext("bodyShape")
                    if body_shape is None or not body_shape.strip():
                        incomplete_extensions.append(str(xml_path))

        self.assertEqual(unsafe, [], "\n".join(unsafe))
        self.assertEqual(
            incomplete_extensions,
            [],
            "\n".join(incomplete_extensions),
        )


if __name__ == "__main__":
    unittest.main()


class AlphaBiomesCompatibilityTests(unittest.TestCase):
    def setUp(self):
        self.generator = PatchGenerator.__new__(PatchGenerator)

    def test_alpha_biome_race_reference_gets_mayrequire(self):
        node = self.generator._build_wild_biomes_element(
            ['TemperateForest', 'AB_OcularForest'],
            '0.25',
        )
        self.assertIsNone(node.find('TemperateForest').get('MayRequire'))
        self.assertEqual(
            node.find('AB_OcularForest').get('MayRequire'),
            'sarg.alphabiomes',
        )

    def test_default_animal_cleanup_removes_whole_wildbiomes_container(self):
        op = self.generator.create_safe_remove(
            'AA_OcularJelly', 'race', 'wildBiomes'
        )
        xpath = op.findtext('xpath')
        self.assertEqual(
            xpath,
            '/Defs/ThingDef[defName = "AA_OcularJelly"]/race/wildBiomes',
        )
        self.assertEqual(op.find('match').get('Class'), 'PatchOperationRemove')
        self.assertEqual(op.find('match/xpath').text, xpath)

    def test_alpha_biome_generation_uses_guarded_full_rebuild(self):
        self.generator.vanilla_df = pd.DataFrame([
            {
                'XML name': '<li>AA_OcularJelly</li>',
                'WildBiomes': 'AB_OcularForest',
                'Eco system number': '0.05',
                'Toxic eco system number': 'No',
                'Costal': 'false',
                'PackAnimal': 'false',
                'MayRequire': 'sarg.alphaanimals',
                'ModConflict': 'None',
            }
        ])

        with tempfile.TemporaryDirectory() as tmp:
            created = self.generator.generate_biome_patch_files(tmp)
            self.assertEqual(len(created), 1)
            self.assertTrue(created[0].endswith('Biomes_AB_OcularForest.xml'))
            root = LET.parse(created[0]).getroot()

        top = root[0]
        self.assertEqual(top.get('Class'), 'PatchOperationFindMod')
        self.assertEqual(top.xpath('./mods/li/text()'), ['Alpha Biomes'])
        self.assertEqual(len(top.xpath('./nomatch')), 0)

        # Alpha biomes are authoritative too: existing spawn containers are reset.
        remove_xpaths = root.xpath('.//*[@Class="PatchOperationRemove"]/xpath/text()')
        self.assertIn(
            '/Defs/BiomeDef[defName="AB_OcularForest"]/wildAnimals',
            remove_xpaths,
        )
        self.assertIn(
            '/Defs/BiomeDef[defName="AB_OcularForest"]/pollutionWildAnimals',
            remove_xpaths,
        )
        self.assertIn(
            '/Defs/BiomeDef[defName="AB_OcularForest"]/coastalWildAnimals',
            remove_xpaths,
        )

        # The rebuilt list comes solely from AnimalStats.
        adds = [
            node for node in root.xpath('.//*[@Class="PatchOperationAdd"]')
            if node.findtext('xpath') == '/Defs/BiomeDef[defName="AB_OcularForest"]/wildAnimals'
            and node.xpath('./value/AA_OcularJelly')
        ]
        self.assertEqual(len(adds), 1)
        self.assertEqual(adds[0].xpath('./value/AA_OcularJelly/text()'), ['0.05'])
        self.assertEqual(
            adds[0].xpath('./value/AA_OcularJelly/@MayRequire'),
            ['sarg.alphaanimals'],
        )

        # Apply the real generated patch to a biome: without the mod the old
        # entries survive, while with it the source table replaces them.
        fixture = b'<Defs><BiomeDef><defName>AB_OcularForest</defName><wildAnimals><OldAnimal>1</OldAnimal></wildAnimals></BiomeDef></Defs>'
        inactive = LET.fromstring(fixture)
        PatchApplier(active_mods=[]).apply_patch_root(root, inactive)
        self.assertEqual(inactive.xpath('./BiomeDef/wildAnimals/OldAnimal/text()'), ['1'])
        active = LET.fromstring(fixture)
        applier = PatchApplier(active_mods=['Alpha Biomes'])
        applier.apply_patch_root(root, active)
        self.assertEqual(active.xpath('./BiomeDef/wildAnimals/OldAnimal'), [])
        self.assertEqual(active.xpath('./BiomeDef/wildAnimals/AA_OcularJelly/text()'), ['0.05'])
        self.assertEqual(applier.errors, [])

