#if RIMWORLD17
using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace ZoologyMod
{
    public sealed partial class Building_AnimalBarn
    {
        private int waterSampleTick = -1;
        private int waterStock;
        private int waterTarget;
        private int waterThirsty;

        // Reserve one full DBH bottle for each resident that actually has
        // the thirst need. Water uses its own inventory capacity.
        private void SampleWaterStock()
        {
            int now = GenTicks.TicksGame;
            if (waterSampleTick >= 0 && now >= waterSampleTick
                && now - waterSampleTick < FeedingIntervalTicks) return;
            waterSampleTick = now;
            waterStock = waterTarget = waterThirsty = 0;
            for (int i = 0; i < contents.Count; i++)
            {
                Thing thing = contents[i];
                if (thing is Pawn animal)
                {
                    Need need = DubsBadHygieneCompatibility.Thirst(animal);
                    if (need == null) continue;
                    waterTarget++;
                    if (DubsBadHygieneCompatibility.IsThirsty(need)) waterThirsty++;
                }
                else if (!thing.Destroyed && DubsBadHygieneCompatibility.IsWaterBottle(thing))
                    waterStock += thing.stackCount;
            }
        }

        internal bool NeedsWater
        {
            get
            {
                if (!Enabled || !Spawned || !DubsBadHygieneCompatibility.Active
                    || DubsBadHygieneCompatibility.WaterBottleDef == null) return false;
                SampleWaterStock();
                return waterStock < waterTarget;
            }
        }

        internal float WaterRestockPriority
        {
            get
            {
                if (!NeedsWater) return -1f;
                return Math.Max(1f - (float)waterStock / waterTarget,
                    (float)waterThirsty / waterTarget);
            }
        }

        private int WaterCountToAccept(Thing bottle) =>
            NeedsWater && !bottle.Destroyed && bottle.IngestibleNow
                ? Math.Min(bottle.stackCount, waterTarget - waterStock) : 0;

        private void CollectAdjacentTroughs(List<Thing> result)
        {
            CellRect occupied = this.OccupiedRect();
            foreach (IntVec3 cell in occupied.ExpandedBy(1).EdgeCells)
            {
                // A shared edge, not a diagonal or a remote fixture.
                if ((cell.x < occupied.minX || cell.x > occupied.maxX)
                    && (cell.z < occupied.minZ || cell.z > occupied.maxZ)) continue;
                if (!cell.InBounds(Map)) continue;
                List<Thing> things = Map.thingGrid.ThingsListAtFast(cell);
                for (int i = 0; i < things.Count; i++)
                {
                    Thing thing = things[i];
                    if (DubsBadHygieneCompatibility.IsTrough(thing)
                        && !result.Contains(thing))
                        result.Add(thing);
                }
            }
        }

        private void TickWater()
        {
            if (!DubsBadHygieneCompatibility.Active) return;

            // Build lists only when a resident actually needs a drink.
            List<(Pawn pawn, Need need)> thirsty = null;
            for (int i = 0; i < contents.Count; i++)
            {
                if (contents[i] is not Pawn animal || animal.Dead) continue;
                Need need = DubsBadHygieneCompatibility.Thirst(animal);
                if (!DubsBadHygieneCompatibility.IsThirsty(need)) continue;
                thirsty ??= new List<(Pawn, Need)>();
                thirsty.Add((animal, need));
            }
            if (thirsty == null) return;
            thirsty.Sort((a, b) => a.need.CurLevel.CompareTo(b.need.CurLevel));

            var troughs = new List<Thing>();
            CollectAdjacentTroughs(troughs);
            List<Thing> bottles = null;
            int bottleIndex = 0;
            int troughIndex = 0;

            for (int i = 0; i < thirsty.Count; i++)
            {
                var (animal, need) = thirsty[i];
                if (animal.Dead) continue;
                bool served = false;
                // Prefer native replenishable fixtures over stored bottles.
                while (troughIndex < troughs.Count)
                {
                    if (DubsBadHygieneCompatibility.TryDrinkTrough(animal, need, troughs[troughIndex]))
                    {
                        served = true;
                        break;
                    }
                    troughIndex++;
                }
                if (served) continue;

                if (bottles == null)
                {
                    bottles = new List<Thing>();
                    for (int j = 0; j < contents.Count; j++)
                        if (DubsBadHygieneCompatibility.IsWaterBottle(contents[j]))
                            bottles.Add(contents[j]);
                }

                while (bottleIndex < bottles.Count)
                {
                    Thing bottle = bottles[bottleIndex];
                    if (!bottle.Destroyed && DubsBadHygieneCompatibility.TryDrinkBottle(animal, need, bottle))
                        break;
                    bottleIndex++;
                }
                if (bottleIndex >= bottles.Count) break;
            }
            waterSampleTick = -1;
        }

        private string WaterInspectString()
        {
            if (!DubsBadHygieneCompatibility.Active) return "";
            SampleWaterStock();
            string text = "\n" + "Zoology_BarnWaterReserve".Translate(waterStock, waterTarget);
            if (waterThirsty > 0)
                text += "\n" + "Zoology_BarnThirstyResidents".Translate(waterThirsty);
            return text;
        }
    }
}
#endif
