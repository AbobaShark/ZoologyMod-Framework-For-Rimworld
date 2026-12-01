using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace ZoologyMod
{
    internal static class LargeMammalPredationUtility
    {
        private static readonly Func<Pawn, Pawn, bool> IsPreyProtectedFromPredatorByFenceFunc = CreateFenceProtectionDelegate();

        private const float LargeMammalPredatorMinBodySize = 0.5f;
        private const float PreferredPreyRatioMin = 0.5f;
        private const float PreferredPreyRatioMax = 1.5f;
        private const float TinyPreyPenaltyScale = 1.2f;
        private const float OversizedPreyPenaltyScale = 0.15f;
        private const float MinScoreFactor = 0.05f;
        private const float MinimumUndersizedFit = 0.1f;
        private const float OversizedSelectionFalloff = 2.4f;
        private const float PreferredSizeScore = 38f;
        private const float CombatEaseScore = 18f;
        private const float VulnerabilityScore = 16f;
        private const float PredatorPreyNeutralSizeFit = 0.45f;

        public static bool UsesLargeMammalSizing(Pawn predator)
        {
            return predator != null
                && predator.RaceProps?.predator == true
                && predator.BodySize >= LargeMammalPredatorMinBodySize
                && (predator.IsMammal() || ZoologyCacheUtility.IsSpectrobionta(predator.def));
        }

        public static float GetThreatSizeFactor(Pawn predator, Pawn prey)
        {
            float predatorBodySize = predator?.BodySize ?? 0f;
            float preyBodySize = prey?.BodySize ?? 0f;
            if (predatorBodySize <= 0f || preyBodySize <= 0f)
            {
                return preyBodySize > 0f ? preyBodySize : 1f;
            }

            if (prey?.RaceProps?.predator == true)
            {
                return preyBodySize;
            }

            float preyToPredatorRatio = preyBodySize / predatorBodySize;
            if (preyToPredatorRatio < PreferredPreyRatioMin)
            {
                float undersizeDelta = PreferredPreyRatioMin - preyToPredatorRatio;
                return preyBodySize * (1f + undersizeDelta * TinyPreyPenaltyScale);
            }

            if (preyToPredatorRatio <= PreferredPreyRatioMax)
            {
                return predatorBodySize;
            }

            float oversizeDelta = preyToPredatorRatio - PreferredPreyRatioMax;
            float oversizePenaltyPerRatio = OversizedPreyPenaltyScale / Math.Max(predatorBodySize, LargeMammalPredatorMinBodySize);
            return predatorBodySize * (1f + oversizeDelta * oversizePenaltyPerRatio);
        }

        public static float GetPreySelectionScore(Pawn predator, Pawn prey)
        {
            float predatorBodySize = predator?.BodySize ?? 0f;
            float preyBodySize = prey?.BodySize ?? 0f;
            float predatorCombatPower = Math.Max(AnimalCombatPowerUtility.GetAdjustedCombatPower(predator), 0.01f);
            float preyCombatPower = PreyCombatPowerUtility.GetAdjustedCombatPower(prey);
            if (predatorBodySize <= 0f || preyBodySize <= 0f || prey == null)
            {
                return 0f;
            }

            float distance = 0f;
            if (predator.Spawned && prey.Spawned && predator.Map == prey.Map)
            {
                distance = (predator.Position - prey.Position).LengthHorizontal;
            }

            float healthPercent = prey.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
            if (prey.Downed)
            {
                healthPercent = Mathf.Min(healthPercent, 0.2f);
            }

            float sizeFit = prey.RaceProps?.predator == true
                ? GetPredatorPreySizeFit(predatorBodySize, preyBodySize)
                : GetPreySizeFit(predatorBodySize, preyBodySize);
            float combatEase = Mathf.Clamp01(1f - preyCombatPower / predatorCombatPower);
            float vulnerability = 1f - healthPercent * healthPercent;
            float score = PreferredSizeScore * sizeFit
                + CombatEaseScore * sizeFit * combatEase
                + VulnerabilityScore * vulnerability
                - distance;

            if (IsPreyProtectedFromPredatorByFence(predator, prey))
            {
                score -= 17f;
            }

            return score;
        }

        private static float GetPredatorPreySizeFit(float predatorBodySize, float preyBodySize)
        {
            float preyToPredatorRatio = preyBodySize / predatorBodySize;
            if (preyToPredatorRatio < PreferredPreyRatioMin)
            {
                float normalized = preyToPredatorRatio / PreferredPreyRatioMin;
                return PredatorPreyNeutralSizeFit * normalized * normalized;
            }

            if (preyToPredatorRatio <= PreferredPreyRatioMax)
            {
                return PredatorPreyNeutralSizeFit;
            }

            float oversizeDelta = preyToPredatorRatio - PreferredPreyRatioMax;
            float result = PredatorPreyNeutralSizeFit / (1f + oversizeDelta * OversizedSelectionFalloff);
            return result < MinScoreFactor ? MinScoreFactor : result;
        }

        private static float GetPreySizeFit(float predatorBodySize, float preyBodySize)
        {
            float preyToPredatorRatio = preyBodySize / predatorBodySize;
            if (preyToPredatorRatio < PreferredPreyRatioMin)
            {
                float normalized = preyToPredatorRatio / PreferredPreyRatioMin;
                return MinimumUndersizedFit + (1f - MinimumUndersizedFit) * normalized * normalized;
            }

            if (preyToPredatorRatio <= PreferredPreyRatioMax)
            {
                return 1f;
            }

            float oversizeDelta = preyToPredatorRatio - PreferredPreyRatioMax;
            float result = 1f / (1f + oversizeDelta * OversizedSelectionFalloff);
            return result < MinScoreFactor ? MinScoreFactor : result;
        }

        private static Func<Pawn, Pawn, bool> CreateFenceProtectionDelegate()
        {
            try
            {
                var method = AccessTools.Method(typeof(FoodUtility), "IsPreyProtectedFromPredatorByFence", new[] { typeof(Pawn), typeof(Pawn) });
                if (method == null)
                {
                    return null;
                }

                return (Func<Pawn, Pawn, bool>)Delegate.CreateDelegate(typeof(Func<Pawn, Pawn, bool>), method);
            }
            catch
            {
                return null;
            }
        }

        internal static bool IsPreyProtectedFromPredatorByFence(Pawn predator, Pawn prey)
        {
            if (IsPreyProtectedFromPredatorByFenceFunc == null || predator == null || prey == null)
            {
                return false;
            }

            try
            {
                return IsPreyProtectedFromPredatorByFenceFunc(predator, prey);
            }
            catch
            {
                return false;
            }
        }
    }

    internal static class PreyCombatPowerUtility
    {
        public static float GetAdjustedCombatPower(Pawn prey)
        {
            return AnimalCombatPowerUtility.GetAdjustedCombatPower(prey);
        }
    }

    [HarmonyPatch(typeof(FoodUtility), nameof(FoodUtility.GetPreyScoreFor), new[] { typeof(Pawn), typeof(Pawn) })]
    public static class Patch_GetPreyScoreForPredator
    {
        public static bool Prepare()
        {
            return Patch_IsAcceptablePreyForPredator.Prepare();
        }

        public static void Postfix(Pawn predator, Pawn prey, ref float __result)
        {
            try
            {
                var settings = ZoologyModSettings.Instance;
                if (settings != null && !settings.EnableAdvancedPredationLogic)
                {
                    return;
                }

                float childcareDelta = ChildcareDefenseUtility.GetYoungPreyScoreDelta(predator, prey);

                if (!LargeMammalPredationUtility.UsesLargeMammalSizing(predator)
                    || prey == null || predator?.kindDef == null || prey.kindDef == null)
                {
                    // Vanilla 1.7 ranks ordinary predators with static
                    // PawnKindDef.combatPower and lifeStage.bodySizeFactor,
                    // ignoring sex and continuous growth. Preserve its
                    // distance, faction and fence adjustments, replacing
                    // only the stale vulnerability term.
                    if (predator?.kindDef != null && prey?.kindDef != null
                        && prey.ageTracker?.CurLifeStage != null
                        && (ZoologyAnimalGrowth.Enabled || ZoologySexAdultProfiles.Enabled))
                    {
                        float oldPredatorPower = predator.kindDef.combatPower;
                        float oldPreyPower = prey.kindDef.combatPower;
                        float predatorPower =
                            AnimalCombatPowerUtility.GetAdjustedCombatPower(predator);
                        float preyPower =
                            AnimalCombatPowerUtility.GetAdjustedCombatPower(prey);
                        float adultBaselineSize = prey.RaceProps?.baseBodySize ?? 0f;
                        if (oldPredatorPower > 0f && oldPreyPower >= 0f
                            && predatorPower > 0f && preyPower >= 0f
                            && adultBaselineSize > 0f)
                        {
                            float nativeBodyFactor =
                                prey.ageTracker.CurLifeStage.bodySizeFactor;
                            float actualBodyFactor = prey.BodySize / adultBaselineSize;
                            float health = prey.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
                            if (prey.Downed)
                                health = Mathf.Min(health, 0.2f);
                            __result += 56f * health * health
                                * (oldPreyPower / oldPredatorPower * nativeBodyFactor
                                    - preyPower / predatorPower * actualBodyFactor);
                        }
                    }
                    if (!Mathf.Approximately(childcareDelta, 0f))
                        __result += childcareDelta;
                    __result += PredatorFoodChoiceUtility.GetPreyOpportunityAdjustment(predator, prey);
                    if (PredatorFoodChoiceUtility.HumanLastResort(predator, prey))
                        __result += PredatorFoodChoiceUtility.HumanPreyScore;
                    else if (prey?.RaceProps?.Humanlike == true && predator != null
                        && ZoologyCacheUtility.IsSpectrobionta(predator.def))
                        __result += LargeMammalPredationUtility.IsPreyProtectedFromPredatorByFence(predator, prey)
                            ? 18f : 35f;
                    return;
                }

                // Cache the stable biological component, not distance:
                // the latter changes while the predator and prey move.
                float distance = predator.Spawned && prey.Spawned && predator.Map == prey.Map
                    ? (predator.Position - prey.Position).LengthHorizontal : 0f;
                if (PredationDecisionCache.TryGetPreyScore(predator, prey, out float cachedBenefit))
                {
                    __result = cachedBenefit - distance;
                }
                else
                {
                    __result = LargeMammalPredationUtility.GetPreySelectionScore(predator, prey);
                    PredationDecisionCache.StorePreyScore(predator, prey, __result + distance);
                }

                if (!Mathf.Approximately(childcareDelta, 0f))
                {
                    __result += childcareDelta;
                }
                __result += PredatorFoodChoiceUtility.GetPreyOpportunityAdjustment(predator, prey);
                if (PredatorFoodChoiceUtility.HumanLastResort(predator, prey))
                    __result += PredatorFoodChoiceUtility.HumanPreyScore;
            }
            catch (Exception ex)
            {
                Log.Error($"[Zoology] Patch_GetPreyScoreForPredator error: {ex}");
            }
        }
    }

    [HarmonyPatch(typeof(FoodUtility), "IsAcceptablePreyFor", new[] { typeof(Pawn), typeof(Pawn) })]
    public static class Patch_IsAcceptablePreyForPredator
    {
        private const float PackHuntCombatPowerMultiplier = 2f;
        private const int PackHuntHotCacheDurationTicks = 10;
        private const int PackHuntHotCacheSize = 8192;
        private const int PackHuntHotCacheMask = PackHuntHotCacheSize - 1;
        private const int GuardedYoungBlockCacheDurationTicks = 30;
        private const int GuardedYoungBlockHotCacheSize = 32768;
        private const int GuardedYoungBlockHotCacheMask = GuardedYoungBlockHotCacheSize - 1;

        private readonly struct PackHuntHotCacheEntry
        {
            public PackHuntHotCacheEntry(long pairKey, bool value, int tick)
            {
                PairKey = pairKey;
                Value = value;
                Tick = tick;
            }

            public long PairKey { get; }
            public bool Value { get; }
            public int Tick { get; }
        }

        private readonly struct GuardedYoungBlockCacheEntry
        {
            public GuardedYoungBlockCacheEntry(long pairKey, bool value, int tick)
            {
                PairKey = pairKey;
                Value = value;
                Tick = tick;
            }

            public long PairKey { get; }
            public bool Value { get; }
            public int Tick { get; }
        }

        private readonly struct AcceptablePreyPatchState
        {
            public AcceptablePreyPatchState(bool active, bool usePackHuntHotCache, int currentTick)
            {
                Active = active;
                UsePackHuntHotCache = usePackHuntHotCache;
                CurrentTick = currentTick;
            }

            public bool Active { get; }
            public bool UsePackHuntHotCache { get; }
            public int CurrentTick { get; }
        }

        private static readonly PackHuntHotCacheEntry[] packHuntHotCacheSlots = new PackHuntHotCacheEntry[PackHuntHotCacheSize];
        private static readonly GuardedYoungBlockCacheEntry[] guardedYoungBlockHotCacheSlots = new GuardedYoungBlockCacheEntry[GuardedYoungBlockHotCacheSize];
        private static readonly Dictionary<long, bool> factionHostilityByPairKey = new Dictionary<long, bool>(128);
        private static Game runtimeCacheGame;
        private static int runtimeCacheLastTick = -1;

        private static bool AreFactionsHostileSafe(Faction sourceFaction, Faction targetFaction)
        {
            if (sourceFaction == null || targetFaction == null || ReferenceEquals(sourceFaction, targetFaction))
            {
                return false;
            }

            int sourceId = sourceFaction.loadID;
            int targetId = targetFaction.loadID;
            if (sourceId < 0 || targetId < 0)
            {
                FactionRelation directRelation = sourceFaction.RelationWith(targetFaction, allowNull: true);
                return directRelation != null && directRelation.kind == FactionRelationKind.Hostile;
            }

            long key = ((long)(uint)sourceId << 32) | (uint)targetId;
            if (factionHostilityByPairKey.TryGetValue(key, out bool cached))
            {
                return cached;
            }

            FactionRelation relation = sourceFaction.RelationWith(targetFaction, allowNull: true);
            bool hostile = relation != null && relation.kind == FactionRelationKind.Hostile;
            factionHostilityByPairKey[key] = hostile;
            return hostile;
        }

        private static bool IsFeatureEnabledNow()
        {
            ZoologyModSettings settings = ZoologyModSettings.Instance;
            return settings == null || (!settings.DisableAllRuntimePatches && settings.EnableAdvancedPredationLogic);
        }

        public static bool Prepare() => IsFeatureEnabledNow();

        static bool IsMammalBaby(Pawn p)
        {
            return p != null
                && p.IsMammal()
                && p.needs?.food != null
                && AnimalLactationUtility.IsAnimalBaby(p);
        }

        private static long PairKey(Pawn predator, Pawn prey)
        {
            if (predator == null || prey == null)
            {
                return 0L;
            }

            uint predatorId = (uint)predator.thingIDNumber;
            uint preyId = (uint)prey.thingIDNumber;
            return ((long)predatorId << 32) | preyId;
        }

        private static bool TryGetPackHuntHotCachedAcceptablePrey(Pawn predator, Pawn prey, int currentTick, out bool value)
        {
            value = false;
            long pairKey = PairKey(predator, prey);
            if (pairKey == 0L || currentTick <= 0)
            {
                return false;
            }

            int slotIndex = (int)((ulong)pairKey & PackHuntHotCacheMask);
            PackHuntHotCacheEntry cached = packHuntHotCacheSlots[slotIndex];
            if (cached.PairKey != pairKey || currentTick - cached.Tick > PackHuntHotCacheDurationTicks)
            {
                return false;
            }

            value = cached.Value;
            return true;
        }

        private static void StorePackHuntHotCachedAcceptablePrey(Pawn predator, Pawn prey, int currentTick, bool value)
        {
            long pairKey = PairKey(predator, prey);
            if (pairKey == 0L || currentTick <= 0)
            {
                return;
            }

            int slotIndex = (int)((ulong)pairKey & PackHuntHotCacheMask);
            packHuntHotCacheSlots[slotIndex] = new PackHuntHotCacheEntry(pairKey, value, currentTick);
        }

        private static bool TryGetGuardedYoungBlockCached(Pawn predator, Pawn prey, int currentTick, out bool value)
        {
            value = false;
            long pairKey = PairKey(predator, prey);
            if (pairKey == 0L || currentTick <= 0)
            {
                return false;
            }

            int slotIndex = (int)((ulong)pairKey & GuardedYoungBlockHotCacheMask);
            GuardedYoungBlockCacheEntry cached = guardedYoungBlockHotCacheSlots[slotIndex];
            if (cached.PairKey != pairKey || currentTick - cached.Tick > GuardedYoungBlockCacheDurationTicks)
            {
                return false;
            }

            value = cached.Value;
            return true;
        }

        private static bool ShouldBlockGuardedYoungPredationCached(Pawn predator, Pawn prey, int currentTick)
        {
            if (TryGetGuardedYoungBlockCached(predator, prey, currentTick, out bool cached))
            {
                return cached;
            }

            bool value = ChildcareDefenseUtility.ShouldBlockProtectedYoungPredation(predator, prey);
            StoreGuardedYoungBlockCached(predator, prey, currentTick, value);
            return value;
        }

        private static void StoreGuardedYoungBlockCached(Pawn predator, Pawn prey, int currentTick, bool value)
        {
            long pairKey = PairKey(predator, prey);
            if (pairKey == 0L || currentTick <= 0)
            {
                return;
            }

            int slotIndex = (int)((ulong)pairKey & GuardedYoungBlockHotCacheMask);
            guardedYoungBlockHotCacheSlots[slotIndex] = new GuardedYoungBlockCacheEntry(pairKey, value, currentTick);
        }

        private static void EnsureRuntimeCacheState(int currentTick)
        {
            Game currentGame = Current.Game;
            bool gameChanged = !ReferenceEquals(runtimeCacheGame, currentGame);
            bool tickRewound = currentTick > 0 && runtimeCacheLastTick > 0 && currentTick < runtimeCacheLastTick;
            if (gameChanged || tickRewound)
            {
                System.Array.Clear(packHuntHotCacheSlots, 0, packHuntHotCacheSlots.Length);
                System.Array.Clear(guardedYoungBlockHotCacheSlots, 0, guardedYoungBlockHotCacheSlots.Length);
                factionHostilityByPairKey.Clear();
                runtimeCacheGame = currentGame;
            }

            if (currentTick > 0)
            {
                runtimeCacheLastTick = currentTick;
            }
        }

        private static void StoreAcceptablePreyResult(Pawn predator, Pawn prey, bool value, bool usePackHuntHotCache, int currentTick)
        {
            if (usePackHuntHotCache)
            {
                StorePackHuntHotCachedAcceptablePrey(predator, prey, currentTick, value);
                return;
            }

            PredationDecisionCache.StoreAcceptablePrey(predator, prey, value);
        }

        // A newly blocked pursuit must override any positive answer left in
        // either short-lived prey cache, without clearing unrelated pairs.
        internal static void CacheBlockedPair(Pawn predator, Pawn prey)
        {
            if (predator == null || prey == null) return;
            int now = Find.TickManager?.TicksGame ?? 0;
            EnsureRuntimeCacheState(now);
            StorePackHuntHotCachedAcceptablePrey(predator, prey, now, false);
            PredationDecisionCache.StoreAcceptablePrey(predator, prey, false);
        }

        private static void EnsurePackSupport(Pawn predator, Pawn prey, ref bool packSupportChecked, ref bool packSupport, ref float packMultiplier)
        {
            if (packSupportChecked)
            {
                return;
            }

            packSupport = HerdPredatorHuntPatch.HasPackSupport(predator, prey);
            packSupportChecked = true;
            if (packSupport)
            {
                packMultiplier = PackHuntCombatPowerMultiplier;
            }
        }

        private static bool UsesPackHuntHotCache(Pawn predator, Pawn prey, ZoologyModSettings settings)
        {
            return (settings == null || settings.EnablePackHunt)
                && predator?.RaceProps?.herdAnimal == true
                && predator.RaceProps.predator == true
                && prey != null
                && !prey.Downed;
        }

        private static bool HasAdjustedPreyCombatPower(Pawn prey, float preyCombatPowerAdjusted)
        {
            return prey?.kindDef != null && !Mathf.Approximately(preyCombatPowerAdjusted, prey.kindDef.combatPower);
        }

        private static bool NeedsCustomAcceptablePreyEvaluation(
            Pawn predator,
            Pawn prey,
            float preyCombatPowerAdjusted,
            bool spectrobiontaPairInTheirFaction)
        {
            if (spectrobiontaPairInTheirFaction)
            {
                return true;
            }

            if (prey == null || prey.Downed)
            {
                return false;
            }

            if (prey.RaceProps?.predator == true)
            {
                return true;
            }

            if (LargeMammalPredationUtility.UsesLargeMammalSizing(predator))
            {
                return true;
            }

            // An adult male or female predator can have the vanilla prey's
            // combat power while still needing its OWN sex-specific power
            // for prey acceptability; otherwise the code falls back to
            // RimWorld's static kindDef.combatPower.
            if (predator?.kindDef != null
                && !Mathf.Approximately(
                    AnimalCombatPowerUtility.GetAdjustedCombatPower(predator),
                    predator.kindDef.combatPower))
                return true;

            return HasAdjustedPreyCombatPower(prey, preyCombatPowerAdjusted);
        }

        private static bool EvaluateCustomAcceptablePrey(
            Pawn predator,
            Pawn prey,
            float preyCombatPowerAdjusted,
            bool spectrobiontaPairInTheirFaction)
        {
            float predatorCombatPower = AnimalCombatPowerUtility.GetAdjustedCombatPower(predator);
            bool useLargeMammalSizing = !prey.Downed && LargeMammalPredationUtility.UsesLargeMammalSizing(predator);
            bool packSupport = false;
            bool packSupportChecked = false;
            float packMultiplier = 1f;

            if (prey.RaceProps.predator && !prey.Downed)
            {
                float requiredPredatorCP = preyCombatPowerAdjusted * (4f / 3f) * Mathf.Min(1f, prey.BodySize / predator.BodySize);
                if (predatorCombatPower < requiredPredatorCP)
                {
                    if (useLargeMammalSizing)
                    {
                        EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);
                    }

                    if (!packSupport)
                    {
                        return false;
                    }
                }
            }

            if (!prey.Downed)
            {
                if (useLargeMammalSizing)
                {
                    if (preyCombatPowerAdjusted > predatorCombatPower)
                    {
                        EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);
                        if (preyCombatPowerAdjusted > predatorCombatPower * packMultiplier)
                        {
                            return false;
                        }
                    }
                }
                else if (preyCombatPowerAdjusted > 2f * predatorCombatPower)
                {
                    return false;
                }

                float preySizeFactor = useLargeMammalSizing
                    ? LargeMammalPredationUtility.GetThreatSizeFactor(predator, prey)
                    : prey.BodySize;
                float preyHealthPercent = prey.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
                float predatorHealthPercent = predator.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
                float preyScore = preyCombatPowerAdjusted * preyHealthPercent * preySizeFactor;
                float predatorScore = predatorCombatPower * predatorHealthPercent * predator.BodySize;
                if (packSupport)
                {
                    predatorScore *= packMultiplier;
                }

                if (preyScore >= predatorScore)
                {
                    if (useLargeMammalSizing && !packSupportChecked)
                    {
                        EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);
                        if (packSupport)
                        {
                            predatorScore *= PackHuntCombatPowerMultiplier;
                        }
                    }

                    if (preyScore >= predatorScore)
                    {
                        return false;
                    }
                }
            }

            if (spectrobiontaPairInTheirFaction)
            {
                return true;
            }

            bool hostileToPreyFactionOrMissing = predator.Faction == null
                || prey.Faction == null
                || AreFactionsHostileSafe(predator.Faction, prey.Faction);
            bool hostileToHostFactionOrMissing = predator.Faction == null
                || prey.HostFaction == null
                || AreFactionsHostileSafe(predator.Faction, prey.HostFaction);

            return hostileToPreyFactionOrMissing
                && hostileToHostFactionOrMissing
                && (predator.Faction != Faction.OfPlayer || prey.Faction != Faction.OfPlayer)
                && !prey.IsHiddenFromPlayer()
                && !prey.IsPsychologicallyInvisible()
                && (!ModsConfig.AnomalyActive || !prey.IsMutant || prey.mutant.Def.canBleed);
        }

        // Container safety needs physical prey suitability before applying the resident mother's protection.
        internal static bool IsSuitableWithoutYoungProtection(Pawn predator, Pawn prey)
        {
            if (predator == null || prey == null || predator == prey || predator.def == prey.def
                || predator.Dead || prey.Dead || predator.RaceProps.predator != true || predator.kindDef == null || prey.kindDef == null
                || !prey.RaceProps.IsFlesh || !prey.RaceProps.canBePredatorPrey
                || !Find.Storyteller.difficulty.predatorsHuntHumanlikes && prey.RaceProps.Humanlike
                    && !ZoologyCacheUtility.IsSpectrobionta(predator.def)
                || CannotChewUtility.IsPreyTooLargeForPredator(predator, prey) || IsMammalBaby(predator)) return false;
            if (ChildcareUtility.HasChildcareExtension(predator) && ChildcareUtility.HasChildcareExtension(prey)
                && ZoologyCacheUtility.AreCrossbreedRelated(predator.def, prey.def)) return false;
            bool spectrobionta = ZoologyCacheUtility.IsSpectrobionta(predator.def);
            if (!spectrobionta && ZoologyCacheUtility.IsSpectrobionta(prey.def)) return false;
            EnsureRuntimeCacheState(Find.TickManager?.TicksGame ?? 0);
            return EvaluateCustomAcceptablePrey(predator, prey, PreyCombatPowerUtility.GetAdjustedCombatPower(prey),
                spectrobionta && ZoologyCacheUtility.IsSpectrobiontaPairInTheirFaction(predator, prey));
        }

        internal static bool IsAcceptableSpectrobiontaPreyForFlee(Pawn predator, Pawn prey)
        {
            try
            {
                if (predator == null || prey == null || predator.def == prey.def)
                {
                    return false;
                }

                if (predator.kindDef == null || prey.kindDef == null)
                {
                    return false;
                }

                if (predator.RaceProps?.predator != true)
                {
                    return false;
                }

                if (!ZoologyCacheUtility.IsSpectrobionta(predator.def) || !ZoologyCacheUtility.IsSpectrobionta(prey.def))
                {
                    return false;
                }

                if (!prey.RaceProps.canBePredatorPrey || !prey.RaceProps.IsFlesh)
                {
                    return false;
                }

                if (CannotChewUtility.IsPreyTooLargeForPredator(predator, prey))
                {
                    return false;
                }

                float preyCombatPowerAdjusted = PreyCombatPowerUtility.GetAdjustedCombatPower(prey);
                float predatorCombatPower = AnimalCombatPowerUtility.GetAdjustedCombatPower(predator);
                bool useLargeMammalSizing = LargeMammalPredationUtility.UsesLargeMammalSizing(predator);
                bool packSupport = false;
                bool packSupportChecked = false;
                float packMultiplier = 1f;

                if (prey.RaceProps.predator && !prey.Downed)
                {
                    float requiredPredatorCP = preyCombatPowerAdjusted * (4f / 3f) * Mathf.Min(1f, prey.BodySize / predator.BodySize);
                    if (predatorCombatPower < requiredPredatorCP)
                    {
                        if (useLargeMammalSizing)
                        {
                            EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);
                        }

                        if (!packSupport)
                        {
                            return false;
                        }
                    }
                }

                if (prey.Downed)
                {
                    return true;
                }

                if (useLargeMammalSizing)
                {
                    if (preyCombatPowerAdjusted > predatorCombatPower)
                    {
                        EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);

                        if (preyCombatPowerAdjusted > predatorCombatPower * packMultiplier)
                        {
                            return false;
                        }
                    }
                }
                else if (preyCombatPowerAdjusted > 2f * predatorCombatPower)
                {
                    return false;
                }

                float preyHealthPercent = prey.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
                float predatorHealthPercent = predator.health?.summaryHealth?.SummaryHealthPercent ?? 1f;
                float preySizeFactor = useLargeMammalSizing
                    ? LargeMammalPredationUtility.GetThreatSizeFactor(predator, prey)
                    : prey.BodySize;
                float preyScore = preyCombatPowerAdjusted * preyHealthPercent * preySizeFactor;
                float predatorScore = predatorCombatPower * predatorHealthPercent * predator.BodySize;
                if (packSupport)
                {
                    predatorScore *= packMultiplier;
                }

                if (preyScore >= predatorScore)
                {
                    if (useLargeMammalSizing && !packSupportChecked)
                    {
                        EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);
                        if (packSupport)
                        {
                            predatorScore *= PackHuntCombatPowerMultiplier;
                        }
                    }

                    if (preyScore >= predatorScore)
                    {
                        return false;
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool Prefix(Pawn predator, Pawn prey, ref bool __result, out AcceptablePreyPatchState __state)
        {
            __state = default;

            try
            {
                ZoologyModSettings settings = ZoologyModSettings.Instance;
                if (!IsFeatureEnabledNow())
                {
                    return true;
                }

                if (predator != null && prey != null
                    && (PredatorFoodChoiceUtility.ExcludeHumanPrey(predator, prey)
                        || prey.Flying && !predator.Flying && predator.flight?.CanFlyNow != true
                            && !AnimalDefense.IsRanged(predator)))
                {
                    __result = false;
                    return false;
                }

                int currentTick = Find.TickManager?.TicksGame ?? 0;
                EnsureRuntimeCacheState(currentTick);

                // Sex-specific size and combat power never permit hunting one's own species.
                // Check before hot and standard caches, which may contain older decisions.
                if (predator != null && prey != null && predator.def == prey.def)
                {
                    __result = false;
                    PredationDecisionCache.StoreAcceptablePrey(predator, prey, false);
                    return false;
                }

                bool usePackHuntHotCache = UsesPackHuntHotCache(predator, prey, settings);

                if (usePackHuntHotCache
                    && TryGetPackHuntHotCachedAcceptablePrey(predator, prey, currentTick, out bool hotCachedAcceptable))
                {
                    if (hotCachedAcceptable && ShouldBlockGuardedYoungPredationCached(predator, prey, currentTick))
                    {
                        hotCachedAcceptable = false;
                        StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    }

                    __result = hotCachedAcceptable;
                    return false;
                }

                if (!usePackHuntHotCache
                    && PredationDecisionCache.TryGetAcceptablePrey(predator, prey, out bool cachedAcceptable))
                {
                    if (cachedAcceptable && ShouldBlockGuardedYoungPredationCached(predator, prey, currentTick))
                    {
                        cachedAcceptable = false;
                        StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    }

                    __result = cachedAcceptable;
                    return false;
                }

                if (predator == null || prey == null)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (ReferenceEquals(predator, prey))
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (predator.RaceProps?.predator != true)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (LactationSettingsGate.Enabled() && IsMammalBaby(predator))
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                ZoologyPursuitGameComponent comp = ZoologyPursuitGameComponent.Instance;
                if (comp != null && comp.IsPairBlockedNow(predator, prey))
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (predator.kindDef == null || prey.kindDef == null)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                bool predIsSpectrobionta = ZoologyCacheUtility.IsSpectrobionta(predator.def);
                bool preyIsSpectrobionta = ZoologyCacheUtility.IsSpectrobionta(prey.def);

                if (preyIsSpectrobionta && !predIsSpectrobionta)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                bool spectrobiontaPairInTheirFaction = predIsSpectrobionta
                    && preyIsSpectrobionta
                    && ZoologyCacheUtility.IsSpectrobiontaPairInTheirFaction(predator, prey);

                if (!spectrobiontaPairInTheirFaction)
                {
                    if (ChildcareUtility.HasChildcareExtension(predator) && ChildcareUtility.HasChildcareExtension(prey))
                    {
                        if (ZoologyCacheUtility.AreCrossbreedRelated(predator.def, prey.def))
                        {
                            __result = false;
                            StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                            return false;
                        }
                    }
                }

                if (!prey.RaceProps.canBePredatorPrey)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (!prey.RaceProps.IsFlesh)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (!predIsSpectrobionta && !Find.Storyteller.difficulty.predatorsHuntHumanlikes && prey.RaceProps.Humanlike)
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (CannotChewUtility.IsPreyTooLargeForPredator(predator, prey))
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                if (ShouldBlockGuardedYoungPredationCached(predator, prey, currentTick))
                {
                    __result = false;
                    StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                    return false;
                }

                float preyCombatPowerAdjusted = PreyCombatPowerUtility.GetAdjustedCombatPower(prey);
                float predatorCombatPower = AnimalCombatPowerUtility.GetAdjustedCombatPower(predator);
                bool useLargeMammalSizing = !prey.Downed && LargeMammalPredationUtility.UsesLargeMammalSizing(predator);
                bool packSupport = false;
                bool packSupportChecked = false;
                float packMultiplier = 1f;

                if (prey.RaceProps.predator && !prey.Downed)
                {
                    float requiredPredatorCP = preyCombatPowerAdjusted * (4f / 3f) * Mathf.Min(1f, prey.BodySize / predator.BodySize);
                    if (predatorCombatPower < requiredPredatorCP)
                    {
                        if (useLargeMammalSizing)
                        {
                            EnsurePackSupport(predator, prey, ref packSupportChecked, ref packSupport, ref packMultiplier);
                        }

                        if (!packSupport)
                        {
                            __result = false;
                            StoreAcceptablePreyResult(predator, prey, false, usePackHuntHotCache, currentTick);
                            return false;
                        }
                    }
                }

                bool acceptable = EvaluateCustomAcceptablePrey(predator, prey, preyCombatPowerAdjusted, spectrobiontaPairInTheirFaction);
                __result = acceptable;
                StoreAcceptablePreyResult(predator, prey, __result, usePackHuntHotCache, currentTick);
                return false;
            }
            catch (Exception ex)
            {
                Log.Error($"[Zoology] Patch_IsAcceptablePreyForPredator error: {ex}");
                return true;
            }
        }

        private static void Postfix(Pawn predator, Pawn prey, ref bool __result, AcceptablePreyPatchState __state)
        {
            if (!__state.Active || predator == null || prey == null)
            {
                return;
            }

            try
            {
                StoreAcceptablePreyResult(predator, prey, __result, __state.UsePackHuntHotCache, __state.CurrentTick);
            }
            catch (Exception ex)
            {
                Log.Warning($"[Zoology] Patch_IsAcceptablePreyForPredator postfix cache store failed: {ex}");
            }
        }

        [HarmonyPatch(typeof(Faction), nameof(Faction.Notify_RelationKindChanged))]
        private static class Patch_Faction_NotifyRelationKindChanged_AcceptablePreyCache
        {
            private static bool Prepare() => Patch_IsAcceptablePreyForPredator.Prepare();

            private static void Postfix()
            {
                factionHostilityByPairKey.Clear();
            }
        }
    }
}
