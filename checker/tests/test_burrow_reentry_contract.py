"""Forced underground refuge exits must not disable unrelated refuges."""
from pathlib import Path
import unittest

SOURCE = Path(__file__).resolve().parents[2] / "Zoology/Source/Behaviour"


def read(path):
    return (SOURCE / path).read_text(encoding="utf-8")


class BurrowReentryContracts(unittest.TestCase):
    def test_avoidance_requires_same_live_burrow(self):
        strategy = read("Predation/AnimalStrategies.cs")
        policy = strategy.split("internal bool AvoidsBurrow", 1)[1].split(
            "private void PruneRefugeReferences", 1)[0]
        self.assertIn("avoidedBurrow == burrow && burrow.Spawned", policy)
        self.assertIn("avoidBurrowUntil > GenTicks.TicksGame", policy)
        self.assertIn('Scribe_References.Look(ref avoidedBurrow, "avoidedBurrow")', strategy)
        self.assertIn("avoidedBurrow.Destroyed", strategy)
        self.assertNotIn("burrowReentryAfter", strategy)

    def test_no_global_reentry_gate(self):
        refuges = read("Flee/AnimalRefuges.cs")
        use = refuges.split("public static bool CanUseShelter", 1)[1].split(
            "private static bool FamilyFoodReady", 1)[0]
        self.assertIn("destination != null && parentState.AvoidsBurrow(destination)", use)
        self.assertIn("Building_AnimalBurrow destination = null", use)
        self.assertNotIn("burrowReentryAfter", refuges)
        self.assertNotIn("AvoidsBurrow(", read("Shared/AnimalWinterDormancy.cs"))
        burrow = read("Flee/AnimalBurrow.cs")
        self.assertIn("!AnimalDefense.CanUseShelter(pawn, this)", burrow)
        self.assertIn("CanShelterInfant(baby, this)", burrow)
        self.assertIn("ReentryBlocked(mother)", burrow)

    def test_only_successfully_displaced_pawns_receive_avoidance(self):
        burrow = read("Flee/AnimalBurrow.cs")
        exit_family = burrow.split("private void ExitFamily", 1)[1].split("private bool Drop", 1)[0]
        self.assertLess(exit_family.index("if (Drop(member)"), exit_family.index("AvoidBurrow(this)"))
        excavation = burrow.split("public void Excavate(", 1)[1].split("public override void ExposeData", 1)[0]
        self.assertLess(excavation.index("if (!Drop(content)) continue;"), excavation.index("AvoidBurrow(this)"))
        self.assertIn("if (Spawned && innerContainer.Count == 0)", excavation)
        self.assertNotIn("EjectContents()", excavation)

    def test_family_displacement_cannot_overrun_or_admit_predator_after_failed_drop(self):
        burrow = read("Flee/AnimalBurrow.cs")
        accept = burrow.split("public override bool TryAcceptThing", 1)[1].split(
            "Map originalMap = Map;", 1)[0]
        self.assertIn("i < innerContainer.Count && innerContainer[i] is Pawn resident", accept)
        self.assertIn("innerContainer[i] is Pawn remaining && Threatens(pawn, remaining)", accept)
        self.assertIn("return false;", accept.split("Pawn remaining", 1)[1])


if __name__ == "__main__":
    unittest.main()
