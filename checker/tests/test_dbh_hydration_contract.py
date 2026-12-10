"""Source contracts for Dubs Bad Hygiene hydration integration."""
from pathlib import Path
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / "Zoology/Source"


def read(path):
    return (SOURCE / path).read_text(encoding="utf-8-sig")


class DbhHydrationContracts(unittest.TestCase):
    def test_optional_api_and_actual_need(self):
        api = read("Behaviour/Shared/DubsBadHygieneCompatibility.cs")
        self.assertIn('GetNamedSilentFail("DBHThirst")', api)
        self.assertIn('GetField("PetsGetThirst"', api)
        self.assertIn('GetProperty("ThirstNeed"', api)
        self.assertIn('api != null && api.Enabled()', api)
        self.assertIn('TryGetNeed(api.ThirstDef)', api)
        self.assertNotIn("BadHygiene.dll", read("ZoologyMod.csproj"))
        self.assertIn('GetMethod("Drink", new[] { typeof(float) })', api)

    def test_real_water_consumption_and_quality(self):
        api = read("Behaviour/Shared/DubsBadHygieneCompatibility.cs")
        self.assertIn('GetMethod("UseBucket", Type.EmptyTypes)', api)
        self.assertIn('GetMethod("ContamLevel", Type.EmptyTypes)', api)
        self.assertIn('ContaminationCheckDrinking', api)
        trough = api.split("internal static bool TryDrinkTrough", 1)[1].split(
            "internal static bool TryDrinkBottle", 1)[0]
        self.assertLess(trough.index("TroughUses(trough) <= 0"), trough.index("api.UseBucket.Invoke"))
        self.assertLess(trough.index("api.UseBucket.Invoke"), trough.index("Drink(need, 1f)"))
        bottle = api.split("internal static bool TryDrinkBottle", 1)[1]
        self.assertLess(bottle.index("bottle.SplitOff(1)"), bottle.index("Drink(need, 1f)"))
        self.assertIn("consumed.Destroy(DestroyMode.Vanish)", bottle)

    def test_barn_water_uses_existing_interval_and_separate_stock(self):
        barn = read("Buildings/Building_AnimalBarn.cs")
        water = read("Buildings/AnimalBarnWater.cs")
        jobs = read("Buildings/AnimalBarnJobs.cs")
        self.assertIn("TickFeeding();\n                TickWater();", barn)
        self.assertEqual(barn.count("TickWater();"), 1)
        self.assertIn("if (!DubsBadHygieneCompatibility.Active) return;", water)
        self.assertIn("waterStock < waterTarget", water)
        self.assertIn("waterTarget - waterStock", water)
        self.assertIn("return WaterCountToAccept(food);", barn)
        self.assertIn("!DubsBadHygieneCompatibility.IsWaterBottle(contents[i])", barn)
        self.assertIn("DubsBadHygieneCompatibility.WaterBottleDef", jobs)
        self.assertIn("occupied.ExpandedBy(1).EdgeCells", water)
        self.assertIn("thirsty.Sort", water)

    def test_parental_hydration_can_be_requested_without_hunger(self):
        api = read("Behaviour/Shared/DubsBadHygieneCompatibility.cs")
        nursing = read("Behaviour/Lactation/AnimalLactationUtility.cs")
        nest = read("Behaviour/Childcare/AnimalNursery.cs")
        den = read("Behaviour/Flee/AnimalBurrow.cs")
        self.assertIn("|| DubsBadHygieneCompatibility.IsThirsty(pup)", nursing)
        self.assertIn("if (!dbh && nutritionWanted <= 0f) return false;", nursing)
        self.assertIn("NurseWater(mom, pup, momDeduct)", nursing)
        self.assertIn("IsThirsty(young) ? Deficit(young)", api)
        self.assertIn("Math.Min(AvailableWater(adult), requested)", api)
        self.assertIn("adult.CurLevel - received", api)
        self.assertIn("canHydrate && DubsBadHygieneCompatibility.IsThirsty(child)", nest)
        feed = nest.split("public void FeedYoung(Pawn adult)", 1)[1]
        self.assertLess(feed.index("FeedYoungWater(adult);"), feed.index("if (available <= 0f) return;"))
        self.assertIn("remaining * wanted / required", nest)
        self.assertIn("canHydrate && DubsBadHygieneCompatibility.IsThirsty(infant)", den)

    def test_water_only_nursing_cannot_debit_nutrition(self):
        api = read("Behaviour/Shared/DubsBadHygieneCompatibility.cs")
        nursing = read("Behaviour/Lactation/AnimalLactationUtility.cs")
        self.assertIn("Thirst(young) == null || young.needs?.food?.CurLevelPercentage < hungerThreshold", api)
        self.assertIn("ShouldFeedNutrition(pup, feedingThreshold)", nursing)
        water_only = nursing.split("if (!feedNutrition)", 1)[1].split(
            "float nutritionWanted", 1)[0]
        self.assertIn("NurseWater(mom, pup, 0f)", water_only)
        self.assertIn("return true;", water_only)
        self.assertNotIn("needs.food.CurLevel", water_only)
        self.assertNotIn("momDeduct", water_only)

    def test_nursing_jobs_keep_the_initial_nutritional_intent(self):
        for driver in ("JobDriver_YoungSuckle.cs", "JobDriver_AnimalBreastfeed.cs"):
            with self.subTest(driver=driver):
                source = read("Behaviour/Lactation/" + driver)
                self.assertIn("private int nutritionMode = -1;", source)
                self.assertIn('Scribe_Values.Look(ref nutritionMode, "zoologyNutritionMode", -1)', source)
                self.assertIn("if (nutritionMode < 0)", source)
                self.assertIn("ShouldFeedNutrition(", source)
                self.assertIn("nutritionMode == 1);", source)

    def test_water_only_nest_and_den_visits_do_not_feed_other_young(self):
        nest = read("Behaviour/Childcare/AnimalNursery.cs")
        feed = nest.split("public void FeedYoung(Pawn adult)", 1)[1].split(
            "private void FeedYoungWater(Pawn adult)", 1)[0]
        self.assertLess(feed.index("FeedYoungWater(adult);"), feed.index("if (!hungryYoung) return;"))
        self.assertLess(feed.index("if (!hungryYoung) return;"), feed.index("adultFood.CurLevel -= allocated;"))
        self.assertIn("bool hungryYoung = !independentNeeds;", feed)
        self.assertIn("required += NestNutritionDemand(chick, independentNeeds);", feed)
        self.assertIn("float wanted = NestNutritionDemand(chick, independentNeeds);", feed)
        self.assertIn("ShouldFeedNutrition(chick, 0.55f)", feed)
        den = read("Behaviour/Flee/AnimalBurrow.cs")
        self.assertIn("if (independentNeeds && nutritionRecipients == null)", den)
        self.assertIn("if (!hungryYoung) nutritionRecipients.Clear();", den)
        self.assertIn("ShouldFeedNutrition(infant, 0.55f)", den)
        self.assertIn("!independentNeeds || nutritionRecipients.Contains(infant)", den)
        self.assertIn("Scribe_Collections.Look(ref nutritionRecipients", nest)
        self.assertIn("before < 0.7f);", den)
        pouch = read("Behaviour/Childcare/AnimalOffspringPouch.cs")
        self.assertIn("!DubsBadHygieneCompatibility.IsThirsty(baby)", pouch)
        self.assertIn("DubsBadHygieneCompatibility.ShouldFeedNutrition(", pouch)

    def test_all_supported_language_catalogs_contain_water_ui(self):
        for language in ("English", "Russian", "Spanish", "SpanishLatin"):
            path = ROOT / "Zoology/Languages" / language / "Keyed/Keys.xml"
            tags = [element.tag for element in ET.parse(path).getroot()]
            for key in ("Zoology_BarnWaterReserve", "Zoology_BarnThirstyResidents",
                        "Zoology_BarnAnimalsDehydrated", "Zoology_BarnAnimalsDehydratedDesc"):
                with self.subTest(language=language, key=key):
                    self.assertEqual(tags.count(key), 1)


if __name__ == "__main__":
    unittest.main()
