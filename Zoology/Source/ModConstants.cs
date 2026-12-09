using RimWorld;
using Verse;

namespace ZoologyMod
{
    public static class ModConstants
    {
        public const bool DefaultEnableCustomFleeDanger = true;
        public const bool DefaultEnableIgnoreSmallPetsByRaiders = true;
        public const bool DefaultEnableSmallPetNoMeleeRetaliation = true;
        public const bool DefaultEnablePreyFleeFromPredators = true;
        public const bool DefaultAnimalsFleeFromNonHostilePredators = true;
        public const bool DefaultEnablePackHunt = true;
        public const bool DefaultEnableAdvancedPredationLogic = true;
        public const bool DefaultEnableAnimalFoodChoice = true;
        public const bool DefaultEnableWildAnimalForage = true;
        public const bool DefaultEnableHumanBionicOnAnimal = true;
        public const bool DefaultEnableAgroAtSlaughter = true;
        public const bool DefaultAnimalsFreeFromHumans = true;
        public const bool DefaultEnableCannotBeMutatedProtection = true;
        public const bool DefaultEnableCannotBeAugmentedProtection = true;
        public const bool DefaultEnableNoFleeExtension = true;
        public const bool DefaultEnableFleeFromCarrier = true;
        public const bool DefaultEnableFlyingFleeStart = true;
        public const bool DefaultEnableGenderRestrictedAttacks = true;
        public const bool DefaultEnableEctothermicPatch = true;
        public const bool DefaultEnableAgelessPatch = true;
        public const bool DefaultEnableDrugsImmunePatch = true;
        public const bool DefaultEnableAnimalRegenerationComp = true;
        public const bool DefaultEnableAnimalClottingComp = true;
        public const bool DefaultEnableNoPorcupineQuillPatch = true;
        public const bool DefaultEnableMammalLactation = true;
        public const bool DefaultEnableHandlerBabyFeeding = true;
        public const bool DefaultEnableAnimalChildcare = true;
        public const bool DefaultEnableAdvancedReproductiveBehavior = true;
        public const bool DefaultEnableAdvancedThreatAvoidance = true;
        public const bool DefaultEnableTreeClimbing = true;
        public const bool DefaultEnableAnimalBurrows = true;
        public const bool DefaultEnableAnimalNests = true;
        public const bool DefaultShowTreeClimbingIndicator = true;
        public const bool DefaultEnableWaterHabitatBehavior = true;
        public const bool DefaultEnableWinterDormancy = true;
        public const bool DefaultAllowTamedAnimalWinterDormancy = false;
        public const bool DefaultAllowTamedAnimalNests = true;
        public const bool DefaultAllowTamedAnimalBurrows = true;
        public const bool DefaultAllowTamedAnimalFamilyDens = true;
        public const bool DefaultEnableAnimalEggProtection = true;
        public const bool DefaultPreventFleeFromHumansWhileProtectingYoung = false;
        public const bool DefaultPreventFleeFromHumansWhileProtectingEggClutches = true;
        public const bool DefaultEnableAnimalWoundLicking = true;
        public const bool DefaultEnableWildAnimalReproduction = true;
        public const bool DefaultLimitWildAnimalReproductionByEcosystem = true;
        public const bool DefaultForceWildAnimalsToLeaveOnEcosystemOverload = true;
        public const bool DefaultLimitWildAnimalsPerSpecies = true;
        public const int DefaultWildAnimalSpeciesLimit = 30;
        public const int MinWildAnimalSpeciesLimit = 10;
        public const int MaxWildAnimalSpeciesLimit = 100;
        public const bool DefaultEnableCannotChewExtension = true;
        public const bool DefaultEnablePredatorDefendCorpse = true;
        public const bool DefaultEnablePredatorDefendPreyFromHumansAndMechanoids = true;
        public const bool DefaultEnableScavengering = true;
        public const bool DefaultAllowSlaughterLactating = false;
        public const bool DefaultDisableAllRuntimePatches = false;
        public const bool DefaultEnableInsectCocoonSpawnFix = true;
        public const bool DefaultEnableAnimalBarn = true;
        public const float DefaultAnimalBarnMaximumBodySize = 32.5f;
        public const float MinAnimalBarnMaximumBodySize = 10f;
        public const float MaxAnimalBarnMaximumBodySize = 100f;
        public const bool DefaultEnableRaidAnimals = true;
        public const bool DefaultOrphanedRaidAnimalsBecomeWild = false;
        public const bool DefaultEnableAnimalDamageReduction = true;
        public const bool DefaultEnableAnimalDraftControl = true;
        public const bool DefaultEnableLinearMeatAmount = true;
        public const bool DefaultEnableDynamicAnimalGrowth = true;
        public const bool DefaultEnableSexualDimorphism = true;
        public const bool DefaultEnableAutomaticJuvenileSpriteScaling = true;
        public const bool DefaultEnablePetPlay = true;
        public const bool DefaultEnablePetBonding = true;
        public const bool DefaultEnableAnimalBonding = false;

        public const int DefaultPredatorSearchRadius = 18;
        public const int DefaultNonHostilePredatorSearchRadius = 12;
        public const int DefaultHumanSearchRadius = 12;
        public const int DefaultFleeDistancePredator = 16;
        public const int DefaultFleeDistanceTargetPredator = 24;
        public const int DefaultFleeDistanceHuman = 16;
        public const int DefaultPreyProtectionRange = 20;
        public const float DefaultSmallPetBodySizeThreshold = 0.45f;
        public const float DefaultSafePredatorBodySizeThreshold = 0.7f;
        public const float DefaultSafeNonPredatorBodySizeThreshold = 3f;
        public const float DefaultWildAnimalReproductionEcosystemLimitFactor = 1.2f;
        public const float MinWildAnimalReproductionEcosystemLimitFactor = 1f;
        public const float MaxWildAnimalReproductionEcosystemLimitFactor = 3f;
        public const int DefaultMinCombatPowerToDefendPreyFromHumans = 70;
        public const int DefaultChildcareProtectionRange = 10;
        public const int DefaultMinCombatPowerToDefendYoungFromHumans = 70;
        public const int DefaultCorpseUnownedSizeMultiplier = 5;
        public const float DefaultAnimalInfantCombatPowerFactor = 0.2f;
        public const float DefaultAnimalJuvenileCombatPowerFactor = 0.5f;
        public const float CombatPowerDominanceFactor = 1.3f;
        public const float DefaultPetPlayMaxWildness = 0.2f;

        public static ZoologyModSettings Settings => ZoologyModSettings.Instance ?? ZoologyMod.Settings;

        // These gates are O(1) settings reads. They are also used by XML
        // ThinkTree job givers and ThingComps, not only Harmony patches.
        public static bool AdvancedReproduction =>
            Settings is ZoologyModSettings s
                ? !s.DisableAllRuntimePatches && s.EnableAdvancedReproductiveBehavior
                : DefaultEnableAdvancedReproductiveBehavior;
        public static bool AdvancedThreatAvoidance =>
            Settings is ZoologyModSettings s
                ? !s.DisableAllRuntimePatches && s.EnableAdvancedThreatAvoidance
                : DefaultEnableAdvancedThreatAvoidance;
        public static bool TreeClimbing => AdvancedThreatAvoidance
            && (Settings?.EnableTreeClimbing ?? DefaultEnableTreeClimbing);
        public static bool AnimalBurrows =>
            Settings is ZoologyModSettings s
                ? !s.DisableAllRuntimePatches && s.EnableAnimalBurrows
                : DefaultEnableAnimalBurrows;
        public static bool AnimalNests =>
            Settings is ZoologyModSettings s
                ? !s.DisableAllRuntimePatches && s.EnableAnimalNests
                : DefaultEnableAnimalNests;
        public static bool WaterHabitatBehavior =>
            Settings is ZoologyModSettings s
                ? !s.DisableAllRuntimePatches && s.EnableWaterHabitatBehavior
                : DefaultEnableWaterHabitatBehavior;
        public static bool WinterDormancy =>
            Settings is ZoologyModSettings s
                ? !s.DisableAllRuntimePatches && s.EnableWinterDormancy
                : DefaultEnableWinterDormancy;
        public static bool FamilyDens => AdvancedReproduction && AdvancedThreatAvoidance && AnimalBurrows;
        public static bool IsTamedAnimal(Pawn pawn) =>
            pawn?.Faction == Faction.OfPlayer && pawn.RaceProps?.Animal == true;
        public static bool TamedWinterDormancy => WinterDormancy
            && (Settings?.AllowTamedAnimalWinterDormancy ?? DefaultAllowTamedAnimalWinterDormancy);
        public static bool TamedNestBuilding => AdvancedReproduction && AnimalNests
            && (Settings?.AllowTamedAnimalNests ?? DefaultAllowTamedAnimalNests);
        public static bool TamedBurrowDigging => AdvancedThreatAvoidance
            && AnimalBurrows && (Settings?.AllowTamedAnimalBurrows ?? DefaultAllowTamedAnimalBurrows);
        public static bool TamedFamilyDenBuilding => FamilyDens
            && (Settings?.AllowTamedAnimalFamilyDens ?? DefaultAllowTamedAnimalFamilyDens);

        internal static bool OrdinaryBurrowAllowed(Pawn pawn) => pawn != null
            && AnimalBurrows && AdvancedThreatAvoidance && (!IsTamedAnimal(pawn) || TamedBurrowDigging);
        internal static bool FamilyDenAllowed(Pawn mother) => mother != null
            && FamilyDens && (!IsTamedAnimal(mother) || TamedFamilyDenBuilding);
        internal static bool NestAllowed(Pawn pawn) => pawn != null
            && AdvancedReproduction && AnimalNests && (!IsTamedAnimal(pawn) || TamedNestBuilding);

        public static float SmallPetBodySizeThreshold => Settings?.SmallPetBodySizeThreshold ?? DefaultSmallPetBodySizeThreshold;
        public static float SafePredatorBodySizeThreshold => Settings?.SafePredatorBodySizeThreshold ?? DefaultSafePredatorBodySizeThreshold;
        public static float SafeNonPredatorBodySizeThreshold => Settings?.SafeNonPredatorBodySizeThreshold ?? DefaultSafeNonPredatorBodySizeThreshold;
        public static int MinCombatPowerToDefendPreyFromHumans => Settings?.MinCombatPowerToDefendPreyFromHumans ?? DefaultMinCombatPowerToDefendPreyFromHumans;
        public static int ChildcareProtectionRange => Settings?.ChildcareProtectionRange ?? DefaultChildcareProtectionRange;
        public static int MinCombatPowerToDefendYoungFromHumans => Settings?.MinCombatPowerToDefendYoungFromHumansAndMechanoids ?? DefaultMinCombatPowerToDefendYoungFromHumans;
        public static float AnimalInfantCombatPowerFactor => DefaultAnimalInfantCombatPowerFactor;
        public static float AnimalJuvenileCombatPowerFactor => DefaultAnimalJuvenileCombatPowerFactor;
    }
}
