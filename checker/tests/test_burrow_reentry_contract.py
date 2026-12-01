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
            "private void ClearForcedReentry", 1)[0]
        self.assertLess(policy.index("if (forcedReentryUntil == null) return false;"),
                        policy.index("GenTicks.TicksGame"))
        self.assertIn("forcedReentryUntil.TryGetValue(pawn.thingIDNumber, out int until)", policy)
        self.assertIn("now < until", policy)
        self.assertIn("ClearForcedReentry();", policy)
        self.assertIn("LookMode.Value, LookMode.Value", burrow)

    def test_no_per_pawn_or_general_shelter_timer(self):
        for path in ("Predation/AnimalStrategies.cs", "Flee/AnimalRefuges.cs",
                     "Shared/AnimalWinterDormancy.cs", "Childcare/AnimalNursery.cs"):
            with self.subTest(path=path):
                source = read(path)
                self.assertNotIn("forcedReentryUntil", source)
                self.assertNotIn("AvoidsBurrow(", source)
                self.assertNotIn("burrowReentryAfter", source)

    def test_cooldown_does_not_affect_family_claims_or_future_reuse(self):
        burrow = read("Flee/AnimalBurrow.cs")
        for start, end in (
            ("internal bool CanReuseEventually", "internal bool HasYoungFor"),
            ("internal static bool CanShelterInfant", "private bool FamilyMemberAllowed"),
            ("private bool FamilyNeedsDen", "public bool IsFamilyDenFor"),
            ("private bool CanRemain", "public bool Contains"),
            ("protected override void Tick()", "public override void EjectContents()"),
        ):
            with self.subTest(method=start):
                body = burrow.split(start, 1)[1].split(end, 1)[0]
                self.assertNotIn("ReentryBlocked(", body)
                self.assertNotIn("CanReceiveInfant(", body)
                self.assertNotIn("forcedReentryUntil", body)

    def test_admission_checks_once_and_delivery_revalidates(self):
        burrow = read("Flee/AnimalBurrow.cs")
        accept = burrow.split("public override bool Accepts", 1)[1].split(
            "public override bool TryAcceptThing", 1)[0]
        self.assertEqual(accept.count("ReentryBlocked("), 1)
        self.assertIn("CanHouseFamilyCore(pawn)", accept)
        self.assertNotIn("CanReceiveInfant(", accept)
        self.assertIn("!ReentryBlocked(mother) && CanHouseFamilyCore(mother)", burrow)
        self.assertIn("!ReentryBlocked(baby) && CanShelterInfant(baby)", burrow)
        self.assertIn("!OwnInfant(baby) || !CanReceiveInfant(baby)", burrow)
        nursery = read("Childcare/AnimalNursery.cs")
        self.assertIn("den.CanReceiveInfant(child)", nursery)
        delivery = nursery.split("class JobDriver_DeliverNurseryBaby", 1)[1].split(
            "class JobDriver_FeedNurseryYoung", 1)[0]
        self.assertNotIn("CanReceiveInfant(", delivery)
        self.assertIn("den.TryReceiveCarriedBaby(pawn)", delivery)

    def test_failed_excavation_records_only_successfully_extracted_pawns(self):
        burrow = read("Flee/AnimalBurrow.cs")
        excavation = burrow.split("public void Excavate(", 1)[1].split(
            "public override void ExposeData", 1)[0]
        self.assertLess(excavation.rindex("Destroy(DestroyMode.Vanish);"),
                        excavation.index("BlockForcedReentry(resident);"))
        self.assertIn("NotifyAttacked(excavator, targetedChild, extracted);", excavation)
        self.assertLess(excavation.index("if (!Drop(content)) continue;"),
                        excavation.index("extracted.Add(resident);"))
        self.assertIn("SimplePool<List<Pawn>>.Get()", excavation)
        self.assertIn("finally", excavation)
        self.assertIn("SimplePool<List<Pawn>>.Return(extracted);", excavation)
        self.assertNotIn("new List<Pawn>", excavation)
        self.assertNotIn("EjectContents()", excavation)

    def test_forced_waking_displacement_and_defense_use_same_local_timer(self):
        burrow = read("Flee/AnimalBurrow.cs")
        wake = burrow.split("internal void WakeDormantOccupants", 1)[1].split(
            "public void NotifyAttacked", 1)[0]
        self.assertLess(wake.index("!Drop(resident)"),
                        wake.index("RecordForcedExit(resident, extracted);"))
        attack = burrow.split("private void NotifyAttacked(", 1)[1].split(
            "private bool SafeToJoin", 1)[0]
        self.assertIn("if (!inside || Drop(mother))", attack)
        self.assertIn("if (inside) RecordForcedExit(mother, extracted);", attack)
        exit_family = burrow.split("private void ExitFamily", 1)[1].split(
            "private bool Drop", 1)[0]
        self.assertLess(exit_family.index("if (Drop(member) && member.Spawned)"),
                        exit_family.index("if (displaced) BlockForcedReentry(member);"))
        self.assertIn("if (extracted == null) BlockForcedReentry(pawn);", burrow)

    def test_pruning_occurs_only_on_writes_and_saving(self):
        burrow = read("Flee/AnimalBurrow.cs")
        prune = burrow.split("private void PruneForcedReentry", 1)[1].split(
            "private void BlockForcedReentry", 1)[0]
        self.assertIn("now < nextForcedReentryExpiry", prune)
        self.assertIn("entry.Value <= now", prune)
        self.assertIn("forcedReentryUntil.Remove(id)", prune)
        self.assertEqual(burrow.count("PruneForcedReentry("), 3)
        self.assertEqual(burrow.count("new Dictionary<int, int>()"), 1)
        self.assertIn("if (Scribe.mode == LoadSaveMode.Saving && forcedReentryUntil != null)", burrow)

    def test_family_displacement_cannot_overrun_or_admit_predator_after_failed_drop(self):
        burrow = read("Flee/AnimalBurrow.cs")
        accept = burrow.split("public override bool TryAcceptThing", 1)[1].split(
            "Map originalMap = Map;", 1)[0]
        self.assertIn("i < innerContainer.Count && innerContainer[i] is Pawn resident", accept)
        self.assertIn("innerContainer[i] is Pawn remaining && Threatens(pawn, remaining)", accept)
        self.assertIn("return false;", accept.split("Pawn remaining", 1)[1])


if __name__ == "__main__":
    unittest.main()
