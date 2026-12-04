using System;
using System.Linq.Expressions;
using System.Reflection;
using RimWorld;
using Verse;

namespace ZoologyMod
{
    internal static class DubsBadHygieneCompatibility
    {
        // DBH 1.7 Need_Thirst.CurCategory and IngestedPostfix.
        private const float ThirstThreshold = 0.2f;
        private const float FoodHydration = 0.2f;

        private sealed class Api
        {
            internal NeedDef ThirstDef;
            internal Func<bool> Enabled;
            internal Action<Need, float> Drink;
            internal Type TroughType;
            internal FieldInfo WaterUses;
            internal MethodInfo UseBucket;
            internal MethodInfo TroughQuality;
            internal Type ContaminationComp;
            internal FieldInfo BottleQuality;
            internal MethodInfo CheckContamination;
        }

        private static readonly Api api = Resolve();
        internal static readonly ThingDef WaterBottleDef =
            api == null ? null : DefDatabase<ThingDef>.GetNamedSilentFail("DBH_WaterBottle");

        private static Api Resolve()
        {
            if (!ModsConfig.IsActive("Dubwise.DubsBadHygiene"))
                return null;
            NeedDef def = DefDatabase<NeedDef>.GetNamedSilentFail("DBHThirst");
            Type needType = def?.needClass;
            if (needType?.FullName != "DubsBadHygiene.Need_Thirst")
                return null;
            try
            {
                Assembly assembly = needType.Assembly;
                Type settings = assembly.GetType("DubsBadHygiene.Settings", true);
                FieldInfo pets = settings.GetField("PetsGetThirst", BindingFlags.Public | BindingFlags.Static);
                PropertyInfo thirst = settings.GetProperty("ThirstNeed", BindingFlags.Public | BindingFlags.Static);
                MethodInfo drink = needType.GetMethod("Drink", new[] { typeof(float) });
                if (pets?.FieldType != typeof(bool) || thirst?.PropertyType != typeof(bool)
                    || drink?.ReturnType != typeof(void))
                    throw new InvalidOperationException("DBH animal thirst API not recognized.");

                var need = Expression.Parameter(typeof(Need));
                var amount = Expression.Parameter(typeof(float));
                var result = new Api
                {
                    ThirstDef = def,
                    Enabled = Expression.Lambda<Func<bool>>(Expression.AndAlso(
                        Expression.Field(null, pets), Expression.Property(null, thirst))).Compile(),
                    Drink = Expression.Lambda<Action<Need, float>>(
                        Expression.Call(Expression.Convert(need, needType), drink, amount), need, amount).Compile(),
                    TroughType = assembly.GetType("DubsBadHygiene.Building_WaterTrough"),
                    ContaminationComp = assembly.GetType("DubsBadHygiene.CompContamination"),
                    CheckContamination = assembly.GetType("DubsBadHygiene.SanitationUtil")
                        ?.GetMethod("ContaminationCheckDrinking", BindingFlags.Public | BindingFlags.Static)
                };
                result.WaterUses = result.TroughType?.GetField("WaterUsesRemaining");
                result.UseBucket = result.TroughType?.GetMethod("UseBucket", Type.EmptyTypes);
                result.TroughQuality = result.TroughType?.GetMethod("ContamLevel", Type.EmptyTypes);
                result.BottleQuality = result.ContaminationComp?.GetField("level");
                return result;
            }
            catch (Exception e)
            {
                Log.WarningOnce("[Zoology] Dubs Bad Hygiene thirst compatibility unavailable: " + e, 0x44564248);
                return null;
            }
        }

        internal static bool Active => api != null && api.Enabled();

        internal static bool IsWaterBottle(Thing thing) =>
            WaterBottleDef != null && thing?.def == WaterBottleDef;

        internal static Need Thirst(Pawn pawn) =>
            Active && pawn?.RaceProps?.Animal == true && !pawn.Dead
                ? pawn.needs?.TryGetNeed(api.ThirstDef) : null;

        internal static bool IsThirsty(Pawn pawn)
        {
            Need need = Thirst(pawn);
            return need != null && need.CurLevel < ThirstThreshold;
        }

        internal static float Urgency(Pawn pawn)
        {
            Need need = Thirst(pawn);
            return need != null && need.CurLevel < ThirstThreshold ? need.CurLevelPercentage : 1f;
        }

        internal static float Deficit(Need need) =>
            need == null ? 0f : Math.Max(0f, Math.Min(1f, need.MaxLevel) - need.CurLevel);

        internal static float AvailableWater(Need need) =>
            need == null ? 0f : Math.Max(0f, need.CurLevel - ThirstThreshold);

        internal static bool CanSupplyWater(Pawn adult) => AvailableWater(Thirst(adult)) > 0f;

        private static float Drink(Need need, float amount)
        {
            float wanted = Math.Min(Deficit(need), amount);
            if (!(wanted > 0f)) return 0f;
            float before = need.CurLevel;
            api.Drink(need, wanted);
            return Math.Max(0f, need.CurLevel - before);
        }

        // Water delivered by a parent is debited from its own DBH need.
        // Leave the provider at least DBH's thirsty threshold so it can seek water.
        internal static float TransferWater(Need adult, Need young, float requested)
        {
            if (adult == null || young == null || ReferenceEquals(adult, young))
                return 0f;
            float received = Drink(young, Math.Min(AvailableWater(adult), requested));
            if (received > 0f)
                adult.CurLevel = Math.Max(0f, adult.CurLevel - received);
            return received;
        }

        internal static float NurseWater(Pawn mother, Pawn child, float nutrition,
            int deltaTicks, int sessionTicks)
        {
            Need young = Thirst(child);
            if (young == null || nutrition <= 0f && young.CurLevel >= ThirstThreshold)
                return 0f;
            Need adult = Thirst(mother);
            // An exempt parent has no water ledger; actual food still supplies
            // the same hydration as DBH's ordinary ingestion.
            if (adult == null)
                return Drink(young, nutrition * FoodHydration);
            // A milk session can satisfy water demand independently of hunger.
            // Normalize delivery over the existing full nursing-session duration.
            float requested = Math.Max(nutrition * FoodHydration,
                Math.Min(1f, young.MaxLevel) * Math.Max(1, deltaTicks) / Math.Max(1, sessionTicks));
            return TransferWater(adult, young, requested);
        }

        internal static void HydrateFoodFromExemptParent(Pawn adult, Pawn child, float nutrition)
        {
            if (nutrition <= 0f || !Active || Thirst(adult) != null) return;
            Need young = Thirst(child);
            if (young != null) Drink(young, nutrition * FoodHydration);
        }

        private static void CheckQuality(Pawn pawn, object quality)
        {
            if (quality == null || api.CheckContamination == null) return;
            try { api.CheckContamination.Invoke(null, new[] { (object)pawn, quality }); }
            catch (Exception e)
            {
                Log.WarningOnce("[Zoology] DBH drinking contamination check failed: " + e, 0x44564351);
            }
        }

        internal static bool IsTrough(Thing thing) => Active && thing?.Spawned == true
            && api.TroughType?.IsInstanceOfType(thing) == true
            && api.WaterUses != null && api.UseBucket != null
            && api.TroughQuality != null && api.CheckContamination != null
            && !thing.IsForbidden(Faction.OfPlayer);

        internal static int TroughUses(Thing thing)
        {
            if (!IsTrough(thing)) return 0;
            return api.WaterUses.GetValue(thing) is int uses ? Math.Max(0, uses) : 0;
        }

        internal static bool TryDrinkTrough(Pawn pawn, Need need, Thing trough)
        {
            if (Deficit(need) <= 0f || TroughUses(trough) <= 0) return false;
            try
            {
                // DBH's own bottling job consumes one bucket use per bottle.
                object quality = api.TroughQuality.Invoke(trough, null);
                api.UseBucket.Invoke(trough, null);
                Drink(need, 1f);
                CheckQuality(pawn, quality);
                return true;
            }
            catch (Exception e)
            {
                Log.WarningOnce("[Zoology] DBH trough drinking failed: " + e, 0x44565452);
                return false;
            }
        }

        internal static bool TryDrinkBottle(Pawn pawn, Need need, Thing bottle)
        {
            if (Deficit(need) <= 0f || !IsWaterBottle(bottle) || bottle.Destroyed
                || bottle.stackCount <= 0 || !bottle.IngestibleNow
                || api.BottleQuality == null || api.CheckContamination == null) return false;
            try
            {
                object quality = null;
                if (bottle is ThingWithComps withComps)
                    foreach (ThingComp comp in withComps.AllComps)
                        if (api.ContaminationComp.IsInstanceOfType(comp))
                        {
                            quality = api.BottleQuality.GetValue(comp);
                            break;
                        }
                // DBH_WaterBottle has WaterExt.water=1 and no food nutrition.
                // Consume exactly one physical item without triggering food ingestion.
                Thing consumed = bottle.SplitOff(1);
                consumed.Destroy(DestroyMode.Vanish);
                Drink(need, 1f);
                CheckQuality(pawn, quality);
                return true;
            }
            catch (Exception e)
            {
                Log.WarningOnce("[Zoology] DBH bottled drinking failed: " + e, 0x44564254);
                return false;
            }
        }
    }
}
