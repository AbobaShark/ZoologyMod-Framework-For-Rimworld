"""Shared underground refuge inspection and cargo UI contracts."""
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "Zoology/Source/Behaviour/Flee"


class BurrowContentsContracts(unittest.TestCase):
    def test_all_underground_refuges_inherit_one_cargo_tab(self):
        defs = ET.parse(ROOT / "Zoology/Core/Defs/ThingDefs/AnimalBurrow.xml").getroot()
        shared = defs.find("./ThingDef[@Name='Zoology_SharedBurrowBase']")
        self.assertIsNotNone(shared)
        self.assertEqual(shared.findtext("thingClass"), "ZoologyMod.Building_AnimalBurrow, ZoologyMod")
        self.assertEqual(shared.findtext("inspectorTabs/li"), "ZoologyMod.ITab_AnimalBurrowContents")
        self.assertEqual(shared.findtext("containedPawnsSelectable"), "false")
        self.assertEqual(shared.findtext("containedItemsSelectable"), "false")
        children = defs.findall("./ThingDef[@ParentName='Zoology_SharedBurrowBase']")
        self.assertEqual(len(children), 6)
        for child in children:
            self.assertIsNone(child.find("inspectorTabs"))
            self.assertIsNone(child.find("thingClass"))

    def test_visibility_uses_occupant_faction_not_building_faction(self):
        burrow = (SOURCE / "AnimalBurrow.cs").read_text(encoding="utf-8")
        policy = burrow.split("private static bool IsKnownOccupant", 1)[1].split(
            "public float TotalBodyCapacity", 1)[0]
        self.assertIn("thing is Pawn pawn && !pawn.Dead && !pawn.Destroyed", policy)
        self.assertIn("pawn.RaceProps.Animal && pawn.Faction == Faction.OfPlayer", policy)
        self.assertEqual(policy.count("IsKnownOccupant("), 3)
        self.assertIn("bool unknown = false;", policy)
        self.assertIn("unknown = true;", policy)
        self.assertEqual(policy.count('label.Append("UnknownLower".Translate()'), 1)
        self.assertIn("if (unknown || label.Length == 0)", policy)
        self.assertIn("label.Append(occupant.LabelCap.ToString());", policy)
        self.assertIn("+ header + KnownContentsLabel();", burrow)
        self.assertNotIn("Building.SelectContainedItemGizmo(this, occupant)", burrow)

    def test_cargo_is_native_read_only_and_ui_only(self):
        tab = (SOURCE / "ITab_AnimalBurrowContents.cs").read_text(encoding="utf-8")
        self.assertIn("ITab_AnimalBurrowContents : ITab_ContentsBase", tab)
        self.assertIn('labelKey = "TabTransporterContents";', tab)
        self.assertIn("canRemoveThings = false;", tab)
        self.assertIn("IsVisible => Burrow?.HasKnownOccupants == true", tab)
        self.assertIn("Burrow?.CopyKnownOccupants(visibleContents);", tab)
        self.assertIn("base.FillTab();", tab)
        self.assertNotIn("HarmonyPatch", tab)
        self.assertNotIn("OnDropThing(", tab)
        self.assertNotIn("#if RIMWORLD17", tab)
        burrow = (SOURCE / "AnimalBurrow.cs").read_text(encoding="utf-8")
        tick = burrow.split("protected override void Tick()", 1)[1].split(
            "public override void EjectContents()", 1)[0]
        for name in ("IsKnownOccupant", "HasKnownOccupants", "CopyKnownOccupants", "KnownContentsLabel"):
            self.assertNotIn(name, tick)


if __name__ == "__main__":
    unittest.main()
