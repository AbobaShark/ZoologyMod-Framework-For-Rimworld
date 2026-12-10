"""Burrow nursing and vanilla ground-sleep selection contracts."""
from pathlib import Path
import unittest

SOURCE = Path(__file__).resolve().parents[2] / "Zoology/Source/Behaviour"


def read(path):
    return (SOURCE / path).read_text(encoding="utf-8-sig")


class BurrowNursingAndSleepContracts(unittest.TestCase):
    def test_passive_suckling_requires_shared_containment(self):
        burrow = read("Flee/AnimalBurrow.cs")
        tick = burrow.split("protected override void Tick()", 1)[1]
        self.assertIn("motherPresent && !mom.Spawned && Contains(mom)", tick)
        self.assertNotIn("mom.Position.InHorDistOf(Position, 4f)", tick)
        self.assertIn("&& !(CanNurseAtEntrance(mom, infant) && AnimalLactationUtility.CanMotherFeed(mom))", tick)
        lactation = read("Lactation/AnimalLactationUtility.cs")
        self.assertIn("burrow.Contains(mom) || burrow.CanNurseAtEntrance(mom, pup)", lactation)
        self.assertIn("InfantOf(infant, mother) && Contains(infant) && IsNursingAtEntrance(mother)", burrow)
        self.assertNotIn("mom.Position.InHorDistOf(burrow.Position, 4f)", lactation)

    def test_entrance_nursing_is_an_elapsed_timed_job(self):
        burrow = read("Flee/AnimalBurrow.cs")
        self.assertIn("mother.Position.AdjacentTo8WayOrInside(this)", burrow)
        self.assertIn("feeding.IsNursingAt(this)", burrow)
        self.assertIn("SuckleFromLactatingPawn(infant, mother, elapsedTicks, feedNutrition)", burrow)
        self.assertNotIn("SuckleFromLactatingPawn(infant, mother, 2500)", burrow)
        driver = read("Childcare/AnimalNursery.cs").split(
            "class JobDriver_FeedNurseryYoung", 1)[1].split(
            "class Patch_LayEgg_UseAnimalNursery", 1)[0]
        self.assertIn("CurToilIndex == 1 && OnLastToil", driver)
        self.assertIn("Toils_General.Wait(AnimalLactationUtility.FullFeedSessionTicks", driver)
        self.assertIn("ticksLeftThisToil % NursingStepTicks != 0", driver)
        self.assertIn("burrow.FeedYoung(pawn, NursingStepTicks, ref nutritionRecipients)", driver)
        self.assertIn("FailOnCannotTouch(TargetIndex.A, PathEndMode.Touch)", driver)
        self.assertIn("nest.FeedYoung(pawn)", driver)

    def test_sleep_routing_follows_vanilla_ground_sleep_decision(self):
        refuges = read("Flee/AnimalRefuges.cs")
        patch = refuges.split("class Patch_AnimalGroundSleepRefuge", 1)[1].split(
            "class JobDriver_DigAnimalBurrow", 1)[0]
        self.assertIn("__result?.def != JobDefOf.LayDown || __result.targetA.HasThing", patch)
        self.assertIn("JobGiver_AnimalBurrow.FindSleepRefuge(pawn)", patch)
        self.assertIn("if (refuge == null) return;", patch)
        self.assertIn("JobMaker.ReturnToPool(__result)", patch)
        self.assertIn("__result.startInvoluntarySleep", patch)
        self.assertIn("pawn.roping?.IsRoped != true", refuges)
        sleep = refuges.split("internal static Job FindSleepRefuge", 1)[1].split(
            "internal static bool Diggable", 1)[0]
        self.assertNotIn("0.3f", sleep)
        self.assertIn("pawn.needs?.food?.CurLevelPercentage >= 0.4f", sleep)
        self.assertIn("budgetUnfamiliar: true", sleep)
        self.assertIn("SleepEntryJob(den)", sleep)
        self.assertIn("Zoology_SleepInTree", sleep)
        self.assertIn("(!useBurrow && !useTree && !burrower) || !CanPlanShelter(pawn)", sleep)

    def test_known_burrows_precede_budgeted_unfamiliar_search(self):
        refuges = read("Flee/AnimalRefuges.cs")
        search = refuges.split("internal Building_AnimalBurrow FindReusableBurrow", 1)[1].split(
            "internal bool HasPotentialBurrow", 1)[0]
        self.assertLess(search.index("return known;"), search.index("budgetUnfamiliar && !TryPlan()"))
        self.assertLess(search.index("budgetUnfamiliar && !TryPlan()"),
                        search.index("foreach (Building_AnimalBurrow den in Burrows)"))
        dig = refuges.split("class JobDriver_DigAnimalBurrow", 1)[1].split(
            "class JobDriver_EnterAnimalBurrow", 1)[0]
        self.assertIn("HasPotentialBurrow(pawn, Danger.None, familiarOnly: false)", dig)


if __name__ == "__main__":
    unittest.main()
