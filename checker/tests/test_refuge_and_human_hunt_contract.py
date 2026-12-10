"""Runtime source contracts for refuge access and last-resort human hunting."""
from pathlib import Path
import unittest

SOURCE = Path(__file__).resolve().parents[2] / "Zoology/Source"


def read(path):
    return (SOURCE / path).read_text(encoding="utf-8")


def section(src, start, end):
    return src.split(start, 1)[1].split(end, 1)[0]


class RefugeAndHumanHuntContracts(unittest.TestCase):
    def test_refuge_size_and_temporary_occupancy(self):
        burrow = read("Behaviour/Flee/AnimalBurrow.cs")
        self.assertIn("entranceBodySize = MatureBodyUnits(creator)", burrow)
        self.assertIn("float size = MatureBodyUnits(builder)", burrow)
        self.assertIn("ZoologySexAdultProfiles.GetForStage(pawn.def, i, pawn.gender)", burrow)
        refuges = read("Behaviour/Flee/AnimalRefuges.cs")
        self.assertIn("HasPotentialBurrow(pawn, Danger.None, familiarOnly: false)", refuges)
        self.assertIn("CanReuseEventually(pawn, size)", refuges)
        self.assertIn("job.count == (int)AnimalShelterDigPurpose.FamilyDen", refuges)

    def test_family_nursing_does_not_depend_on_mother_fitting_entrance(self):
        nursery = read("Behaviour/Childcare/AnimalNursery.cs")
        family = section(nursery, "private static Job TryFamilyBurrow(", "protected override Job TryGiveJob(")
        self.assertLess(family.index("den.NeedsFeeding(mother)"), family.index("den.CanHouseFamily(mother)"))
        self.assertIn("held.HasYoungFor(mother)", family)
        self.assertIn("den.CanReceiveInfant(child)", family)
        burrow = read("Behaviour/Flee/AnimalBurrow.cs")
        self.assertIn("after < Settings.hungerExitThreshold && after <= before", burrow)
        self.assertIn("AnimalDefense.StartGroundEscape(infant, null, true)", burrow)
        self.assertIn("food < Settings.foodToReuseShelter", burrow)

    def test_settings_gate_creation_occupancy_and_delivery(self):
        burrow = read("Behaviour/Flee/AnimalBurrow.cs")
        self.assertIn("!CanRemain(resident)", burrow)
        self.assertIn("ModConstants.FamilyDenAllowed(carrier)", burrow)
        self.assertIn("ModConstants.OrdinaryBurrowAllowed(pawn)", burrow)
        nursery = read("Behaviour/Childcare/AnimalNursery.cs")
        self.assertIn("!ModConstants.NestAllowed(pawn)", nursery)
        self.assertIn("!ModConstants.FamilyDenAllowed(pawn)", nursery)
        settings = read("ZoologyModSettings.cs")
        runtime = section(settings, "private int GetRuntimePatchToggleHash()", "public bool GetAnimalsFreeFromHumansFor(")
        for flag in ("EnableAdvancedReproductiveBehavior", "EnableAdvancedThreatAvoidance",
                     "EnableWinterDormancy", "EnableWaterHabitatBehavior"):
            self.assertIn(flag, runtime)

    def test_human_hunt_requires_absence_of_alternatives(self):
        food = read("Behaviour/Predation/PredatorFoodChoiceUtility.cs")
        fallback = section(food, "internal static bool TryResolveHumanFallback(", "internal const int WildForageMinStack")
        self.assertLess(fallback.index("TryFindNonHumanFood("), fallback.index("result = human"))
        retry = section(food, "internal static bool TryFindNonHumanFood(", "internal static bool TryResolveHumanFallback(")
        self.assertIn("FoodUtility.TryFindBestFoodSourceFor(", retry)
        self.assertIn("forceScanWholeMap: true", retry)
        self.assertIn("finally", retry)
        self.assertIn("nonHumanFoodSearcher = previous", retry)
        self.assertIn("humanFallback || shelterScore > bestScore", food)
        self.assertIn("humanFallback || fishScore > bestScore", food)
        self.assertIn("humanFallback || harvestScore > bestScore", food)
        self.assertIn("humanFallback || forageScore > bestScore", food)

    def test_tamer_is_dynamic_and_specific(self):
        flee = read("Behaviour/Predation/Patch_AnimalFleeFromDanger.cs")
        tamer = section(flee, "private static bool CanInteractWithTarget(", "private static bool IsHumanDoingAnimalTamingJob(")
        self.assertIn("human.CurJob.def == JobDefOf.Tame", tamer)
        self.assertIn("human.CurJob?.targetA.Pawn == animal", tamer)
        self.assertIn("companion.playerSettings.RespectedMaster", tamer)
        self.assertIn("JobTag.Fieldwork", tamer)
        self.assertIn("ShouldFollowMaster(companion)", tamer)
        self.assertIn("HasAggressiveJob(companion)", tamer)
        prey = read("Behaviour/Predation/Patch_IsAcceptablePreyForPredator.cs")
        prefix = section(prey, "private static bool Prefix(Pawn predator, Pawn prey", "private static void Postfix(Pawn predator, Pawn prey")
        self.assertLess(prefix.index("ExcludeHumanPrey(predator, prey)"), prefix.index("TryGetPackHuntHotCachedAcceptablePrey("))
        self.assertIn("!predIsSpectrobionta && !Find.Storyteller.difficulty.predatorsHuntHumanlikes", prey)
        pack = read("Behaviour/Predation/Patch_PackHunt.cs")
        self.assertIn("HasOtherFoodForHumanHunt(candidate)", pack)
        self.assertIn("IsProtectedTamer(candidate, prey)", pack)
        self.assertNotIn("IsProtectedTamer", read("Behaviour/Predation/AnimalStrategies.cs"))
        self.assertNotIn("IsProtectedTamer", read("Behaviour/Predation/AnimalConstriction.cs"))
        food = read("Behaviour/Predation/PredatorFoodChoiceUtility.cs")
        self.assertIn("!AnimalHuntStrategy.IsCommittedHunt(predator, human)", food)

    def test_spectrobionta_are_exempt_from_human_priority(self):
        food = read("Behaviour/Predation/PredatorFoodChoiceUtility.cs")
        policy = section(food, "internal static bool HumanLastResort(", "internal static bool HumanHuntPolicyEnabled(")
        self.assertIn("!ZoologyCacheUtility.IsSpectrobionta(predator.def)", policy)
        prey = read("Behaviour/Predation/Patch_IsAcceptablePreyForPredator.cs")
        scoring = section(prey, "public static float GetPreySelectionScore(", "private static float GetPredatorPreySizeFit(")
        self.assertNotIn("Humanlike", scoring)
        self.assertIn("GetPreyOpportunityAdjustment(predator, prey)", prey)


    def test_failed_excavation_keeps_work_designation(self):
        opening = read("Behaviour/Flee/AnimalRefugeOpening.cs")
        finish = section(opening, "Thing target = TargetA.Thing;", "\n        }\n    }")
        self.assertIn("AnimalBurrowHunt.Open(pawn, target);", finish)
        self.assertIn("if (target.Spawned && target is not Building_AnimalBurrow)", finish)
        self.assertIn("target.Map.designationManager.TryRemoveDesignationOn(", finish)
        self.assertNotIn("RemoveDesignation(designation)", finish)
        burrow = read("Behaviour/Flee/AnimalBurrow.cs")
        excavation = section(burrow, "public void Excavate(", "public override void ExposeData()")
        after_drop = excavation.split("if (!Drop(content)) continue;", 1)[1]
        self.assertRegex(after_drop, r"if \(!Spawned\) return;\s*"
                         r"if \(innerContainer.Count == 0\)\s*\{\s*Destroy\(DestroyMode.Vanish\);")

    def test_family_den_switch_preserves_independent_winter_dormancy(self):
        burrow = read("Behaviour/Flee/AnimalBurrow.cs")
        remain = section(burrow, "private bool CanRemain(Pawn pawn)", "public bool Contains(Pawn pawn)")
        self.assertIn("AnimalWinterDormancy.IsDormant(pawn)", remain)
        self.assertNotIn("Drop(familyMother);", burrow)
        self.assertIn("ModConstants.FamilyDenAllowed(mother) && ModConstants.FamilyDenAllowed(pawn)", remain)
        self.assertIn("!ModConstants.FamilyDenAllowed(baby)", burrow)

    def test_human_pack_recruitment_respects_current_vanilla_eligibility(self):
        predation = read("Behaviour/Predation/PreyProtection/Patch_Predation.cs")
        current = section(predation, "internal static bool IsVanillaHuntCandidateCurrent(", "private static bool IsValidVanillaHuntTarget(")
        for condition in ("predator.GetDistrict() == target.GetDistrict()",
                          "!target.IsForbidden(predator)",
                          "SummaryHealthPercent >= 0.25f",
                          "!TutorSystem.TutorialMode"):
            self.assertIn(condition, current)
        self.assertIn("return IsVanillaHuntCandidateCurrent(predator, target)", predation)
        pack = read("Behaviour/Predation/Patch_PackHunt.cs")
        self.assertIn("!PredatorFoodChoiceUtility.HumanHuntPolicyEnabled(candidate)", pack)
        self.assertIn("PredationHarmonyPatches.ShouldBlockLivePreyHunt(candidate)", pack)
        self.assertIn("!PredationHarmonyPatches.IsVanillaHuntCandidateCurrent(candidate, preyPawn)", pack)
        food = read("Behaviour/Predation/PredatorFoodChoiceUtility.cs")
        alternative = section(food, "internal static bool HasOtherFoodForHumanHunt(", "internal static Job TryFindWildForageJob(")
        self.assertIn("canUsePackAnimalInventory: true", alternative)
        self.assertIn("if (!humanFallback\n                && pawn.needs.food.CurLevelPercentage", food)


if __name__ == "__main__":
    unittest.main()
