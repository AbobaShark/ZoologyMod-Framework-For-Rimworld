"""Forced exits temporarily block reentry to the same surviving burrow."""
from pathlib import Path
import unittest

SOURCE = Path(__file__).resolve().parents[2] / "Zoology/Source/Behaviour"


def read(path):
    return (SOURCE / path).read_text(encoding="utf-8")


class BurrowReentryContracts(unittest.TestCase):
    def test_normal_burrows_return_before_clock_or_dictionary_access(self):
        burrow = read("Flee/AnimalBurrow.cs")
        policy = burrow.split("private bool ReentryBlocked", 1)[1].split(
            "internal static bool CanShelterInfant", 1)[0]
        self.assertLess(policy.index("if (forcedReentryUntil == null) return false;"),
                        policy.index("GenTicks.TicksGame"))
        self.assertIn("forcedReentryUntil.TryGetValue(pawn.thingIDNumber, out int until)", policy)
        self.assertIn("now < until", policy)
        self.assertIn("forcedReentryUntil = null;", policy)
        self.assertIn("|| ReentryBlocked(pawn)", burrow)
        self.assertIn("CanShelterInfant(baby, this)", burrow)
        self.assertNotIn("ReentryBlocked(carrier)", burrow)
        self.assertIn("LookMode.Value, LookMode.Value", burrow)

    def test_no_per_pawn_or_general_shelter_timer(self):
        for path in ("Predation/AnimalStrategies.cs", "Flee/AnimalRefuges.cs",
                     "Shared/AnimalWinterDormancy.cs", "Childcare/AnimalNursery.cs"):
            with self.subTest(path=path):
                source = read(path)
                self.assertNotIn("forcedReentryUntil", source)
                self.assertNotIn("AvoidsBurrow(", source)
                self.assertNotIn("burrowReentryAfter", source)

    def test_failed_excavation_records_only_successfully_extracted_pawns(self):
        burrow = read("Flee/AnimalBurrow.cs")
        excavation = burrow.split("public void Excavate(", 1)[1].split("public override void ExposeData", 1)[0]
        self.assertLess(excavation.index("Destroy(DestroyMode.Vanish);"),
                        excavation.index("BlockForcedReentry(resident);"))
        self.assertIn("Destroy(DestroyMode.Vanish);\n                return;", excavation)
        self.assertIn("if (!Spawned || occupants == null) return;", excavation)
        self.assertIn("NotifyAttacked(excavator, targetedChild, deferReentryBlock: true);", excavation)
        block = burrow.split("private void BlockForcedReentry", 1)[1].split(
            "internal static bool CanShelterInfant", 1)[0]
        self.assertIn("!Spawned || pawn?.Spawned != true || pawn.Dead || Contains(pawn)", block)
        self.assertEqual(burrow.count("new Dictionary<int, int>()"), 1)
        self.assertNotIn("forcedReentryUntil", burrow.split("protected override void Tick()", 1)[1])
        self.assertNotIn("EjectContents()", excavation)

    def test_forced_waking_and_predator_displacement_use_same_local_timer(self):
        burrow = read("Flee/AnimalBurrow.cs")
        wake = burrow.split("internal void WakeDormantOccupants", 1)[1].split("public void NotifyAttacked", 1)[0]
        self.assertLess(wake.index("!Drop(resident)"),
                        wake.index("if (!deferReentryBlock) BlockForcedReentry(resident);"))
        exit_family = burrow.split("private void ExitFamily", 1)[1].split("private bool Drop", 1)[0]
        self.assertLess(exit_family.index("if (Drop(member) && member.Spawned)"),
                        exit_family.index("if (displaced) BlockForcedReentry(member);"))
        self.assertEqual(burrow.count("BlockForcedReentry("), 4)

    def test_family_displacement_cannot_overrun_or_admit_predator_after_failed_drop(self):
        burrow = read("Flee/AnimalBurrow.cs")
        accept = burrow.split("public override bool TryAcceptThing", 1)[1].split(
            "Map originalMap = Map;", 1)[0]
        self.assertIn("i < innerContainer.Count && innerContainer[i] is Pawn resident", accept)
        self.assertIn("innerContainer[i] is Pawn remaining && Threatens(pawn, remaining)", accept)
        self.assertIn("return false;", accept.split("Pawn remaining", 1)[1])


if __name__ == "__main__":
    unittest.main()
