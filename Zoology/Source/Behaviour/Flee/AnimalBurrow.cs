using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace ZoologyMod
{
    // The only underground refuge holder. Dens, winter shelters and ordinary
    // burrows are different defs, not distinct container implementations.
    public partial class Building_AnimalBurrow : Building_Casket, IThingHolderTickable
    {
        public bool ShouldTickContents => false;

        private Pawn threat;
        private Pawn acceptingPawn;
        private Pawn familyMother;
        private int enteredAt;
        private float entranceBodySize = 2f;
        private float totalBodyCapacity = 2f;
        private Dictionary<int, int> forcedReentryUntil;
        private int latestForcedReentryUntil;
        private int nextForcedReentryExpiry;

        public static AnimalRefugeDef Settings =>
            DefDatabase<AnimalRefugeDef>.GetNamed("Zoology_AnimalRefuges");

        public int ContentsCount => innerContainer.Count;
        public Pawn PawnAt(int index) =>
            index >= 0 && index < innerContainer.Count
                ? innerContainer[index] as Pawn : null;

        private static bool IsKnownOccupant(Thing thing) =>
            thing is Pawn pawn && !pawn.Dead && !pawn.Destroyed
            && pawn.RaceProps.Animal && pawn.Faction == Faction.OfPlayer;

        internal bool HasKnownOccupants
        {
            get
            {
                for (int i = 0; i < innerContainer.Count; i++)
                    if (IsKnownOccupant(innerContainer[i])) return true;
                return false;
            }
        }

        internal void CopyKnownOccupants(List<Thing> destination)
        {
            destination.Clear();
            for (int i = 0; i < innerContainer.Count; i++)
                if (IsKnownOccupant(innerContainer[i]))
                    destination.Add(innerContainer[i]);
        }

        private string KnownContentsLabel()
        {
            var label = new StringBuilder();
            bool unknown = false;
            for (int i = 0; i < innerContainer.Count; i++)
            {
                Thing occupant = innerContainer[i];
                if (!IsKnownOccupant(occupant))
                {
                    unknown = true;
                    continue;
                }
                if (label.Length != 0) label.Append(", ");
                label.Append(occupant.LabelCap.ToString());
            }
            if (unknown || label.Length == 0)
            {
                if (label.Length != 0) label.Append(", ");
                label.Append("UnknownLower".Translate().ToString());
            }
            return label.ToString().CapitalizeFirst();
        }

        public float TotalBodyCapacity => totalBodyCapacity;
        public float OccupiedBodySize
        {
            get
            {
                float total = 0f;
                for (int i = 0; i < innerContainer.Count; i++)
                    if (innerContainer[i] is Pawn occupant)
                        total += BodyUnits(occupant);
                return total;
            }
        }

        private static float BodyUnits(Pawn pawn) => Math.Max(0.001f, pawn.BodySize);

        internal static float MatureBodyUnits(Pawn pawn)
        {
            float size = BodyUnits(pawn);
            var stages = pawn.RaceProps.lifeStageAges;
            if (stages == null) return size;
            for (int i = pawn.ageTracker.CurLifeStageIndex; i < stages.Count; i++)
            {
                LifeStageDef stage = stages[i]?.def;
                if (stage == null) continue;
                float factor = ZoologySexAdultProfiles.Enabled
                    ? ZoologySexAdultProfiles.GetForStage(pawn.def, i, pawn.gender)?.bodySizeFactor
                        ?? stage.bodySizeFactor
                    : stage.bodySizeFactor;
                size = Math.Max(size, pawn.RaceProps.baseBodySize * factor);
            }
            return size;
        }

        internal bool CanReuseEventually(Pawn pawn, float size)
        {
            if (pawn == null || !Spawned || pawn.Map != Map
                || FamilyClaimBlocks(pawn) || !OwnerAllows(pawn, false, out _)) return false;
            if (groupRace != null && CanJoinGroup(pawn)) return true;
            return size <= entranceBodySize + 0.0001f && size <= totalBodyCapacity + 0.0001f;
        }

        internal bool HasYoungFor(Pawn mother) => Spawned && FamilyHasYoung(mother);

        private bool ReentryBlocked(Pawn pawn)
        {
            if (forcedReentryUntil == null) return false;
            int now = GenTicks.TicksGame;
            if (now >= latestForcedReentryUntil)
            {
                ClearForcedReentry();
                return false;
            }
            return pawn != null
                && forcedReentryUntil.TryGetValue(pawn.thingIDNumber, out int until)
                && now < until;
        }

        private void ClearForcedReentry()
        {
            forcedReentryUntil = null;
            latestForcedReentryUntil = 0;
            nextForcedReentryExpiry = 0;
        }

        // Expired entries are pruned on rare writes and saving, never in Tick.
        private void PruneForcedReentry(int now)
        {
            if (forcedReentryUntil == null || now < nextForcedReentryExpiry) return;
            if (now >= latestForcedReentryUntil)
            {
                ClearForcedReentry();
                return;
            }

            List<int> expired = null;
            int next = int.MaxValue;
            int latest = 0;
            foreach (var entry in forcedReentryUntil)
            {
                if (entry.Value <= now)
                    (expired ??= SimplePool<List<int>>.Get()).Add(entry.Key);
                else
                {
                    next = Math.Min(next, entry.Value);
                    latest = Math.Max(latest, entry.Value);
                }
            }
            if (expired != null)
            {
                foreach (int id in expired) forcedReentryUntil.Remove(id);
                expired.Clear();
                SimplePool<List<int>>.Return(expired);
            }
            if (forcedReentryUntil.Count == 0) ClearForcedReentry();
            else
            {
                nextForcedReentryExpiry = next;
                latestForcedReentryUntil = latest;
            }
        }

        private void BlockForcedReentry(Pawn pawn)
        {
            if (!Spawned || pawn?.Spawned != true || pawn.Dead || Contains(pawn)) return;
            int now = GenTicks.TicksGame;
            int until = now + Settings.forcedExitReentryDelay;
            if (until <= now) return;
            PruneForcedReentry(now);
            if (forcedReentryUntil == null)
            {
                forcedReentryUntil = new Dictionary<int, int>();
                nextForcedReentryExpiry = until;
            }
            else nextForcedReentryExpiry = Math.Min(nextForcedReentryExpiry, until);
            forcedReentryUntil[pawn.thingIDNumber] = until;
            latestForcedReentryUntil = Math.Max(latestForcedReentryUntil, until);
        }

        private void RecordForcedExit(Pawn pawn, List<Pawn> extracted)
        {
            if (extracted == null) BlockForcedReentry(pawn);
            else extracted.Add(pawn);
        }

        internal bool CanReceiveInfant(Pawn baby) =>
            !ReentryBlocked(baby) && CanShelterInfant(baby);

        internal static bool CanShelterInfant(Pawn baby)
        {
            if (baby?.Dead != false || baby.Destroyed || !ModConstants.FamilyDenAllowed(baby))
                return false;
            float food = baby.needs?.food?.CurLevelPercentage ?? 1f;
            var state = baby.TryGetComp<CompAnimalStrategyState>();
            if (state?.groundEscapeUntilFed == true)
            {
                if (food < Settings.foodToReuseShelter) return false;
                state.groundEscapeUntilFed = false;
            }
            return food >= Settings.hungerExitThreshold;
        }

        private bool FamilyMemberAllowed(Pawn pawn)
        {
            Pawn mother = AssignedMotherOf(pawn);
            return mother != null && ModConstants.FamilyDenAllowed(mother)
                && ModConstants.FamilyDenAllowed(pawn)
                || IsAssignedMother(pawn) && FamilyNeedsDenFor(pawn);
        }

        private bool CanRemain(Pawn pawn)
        {
            if (AnimalWinterDormancy.IsDormant(pawn)) return true;
            Pawn mother = AssignedMotherOf(pawn);
            if (mother != null)
                return ModConstants.FamilyDenAllowed(mother) && ModConstants.FamilyDenAllowed(pawn);
            return ModConstants.OrdinaryBurrowAllowed(pawn)
                || IsAssignedMother(pawn) && FamilyNeedsDenFor(pawn);
        }
        public bool Contains(Pawn pawn) => pawn != null && innerContainer.Contains(pawn);
        public override AcceptanceReport ClaimableBy(Faction fac) => false;
        // Natural refuges are never player construction projects, even if
        // a resident's faction happens to match the colony.
        public override AcceptanceReport DeconstructibleBy(Faction fac) => false;

        public static bool CanConstructShelter(Pawn pawn)
        {
            if (pawn == null) return false;
            if (DefModExtensionCache<ModExtension_Burrower>.Has(pawn)
                || AnimalOffspringShelter.For(pawn.def) == OffspringShelterMode.DEN)
                return true;

            return AnimalWinterDormancy.For(pawn.def);
        }

        public static ThingDef SelectDefFor(Pawn builder)
        {
            if (builder == null) return null;
            float size = MatureBodyUnits(builder);
            int side = size < 0.5f ? 1 : size < 2f ? 2 : 3;
            bool burrow = DefModExtensionCache<ModExtension_Burrower>.Has(builder);
            string name = burrow
                ? side == 1 ? "Zoology_AnimalBurrow"
                    : side == 2 ? "Zoology_AnimalBurrowMedium"
                        : "Zoology_AnimalBurrowLarge"
                : side == 1 ? "Zoology_AnimalFamilyDen"
                    : side == 2 ? "Zoology_AnimalFamilyDenMedium"
                        : "Zoology_AnimalFamilyDenLarge";
            return DefDatabase<ThingDef>.GetNamedSilentFail(name);
        }

        public void InitializeFor(Pawn creator)
        {
            entranceBodySize = MatureBodyUnits(creator);
            totalBodyCapacity = entranceBodySize * Math.Max(1, def.size.x * def.size.z);
        }

        private static bool InfantOf(Pawn infant, Pawn mother)
        {
            return infant != null && mother != null && !infant.Dead
                && infant.def == mother.def
                && AnimalLifeStageUtility.IsAnimalInfantLifeStage(
                    infant.ageTracker?.CurLifeStage)
                && ChildcareUtility.TryGetKnownBiologicalMother(infant, out Pawn parent)
                && parent == mother;
        }

        internal static bool NeedsFamilyBurrow(Pawn mother)
        {
            if (!ModConstants.FamilyDenAllowed(mother) || mother?.gender != Gender.Female
                || AnimalOffspringShelter.For(mother.def) != OffspringShelterMode.DEN
                || mother.relations == null)
                return false;
            foreach (Pawn child in mother.relations.Children)
                if (child != null && child.MapHeld == mother.MapHeld
                    && InfantOf(child, mother)
                    && (ThingOwnerUtility.GetAnyParent<Building_AnimalBurrow>(child) != null
                        || CanShelterInfant(child)))
                    return true;
            return false;
        }

        private bool OwnInfant(Pawn infant) => AssignedMotherOf(infant) != null;

        public bool HasDependentYoung
        {
            get
            {
                for (int i = 0; i < innerContainer.Count; i++)
                    if (innerContainer[i] is Pawn infant && OwnInfant(infant))
                        return true;
                return false;
            }
        }

        // A family claims its refuge even while the first infant is being
        // carried to it. After the last infant matures, it becomes freely usable.
        private bool FamilyNeedsDen => FamilyNeedsDenFor(familyMother);

        private bool FamilyNeedsDenFor(Pawn mother)
        {
            if (mother == null || mother.Dead || mother.Destroyed
                || mother.MapHeld != Map || !ModConstants.FamilyDenAllowed(mother))
                return false;
            if (FamilyHasYoung(mother)) return true;
            if (mother.relations == null) return false;
            foreach (Pawn child in mother.relations.Children)
                if (child != null && child.MapHeld == Map && InfantOf(child, mother)
                    && ThingOwnerUtility.GetAnyParent<Building_AnimalBurrow>(child) == null
                    && CanShelterInfant(child))
                    return true;
            return false;
        }

        public bool IsFamilyDenFor(Pawn mother) =>
            Spawned && IsAssignedMother(mother) && FamilyNeedsDenFor(mother);

        public bool CanHouseFamily(Pawn mother) =>
            !ReentryBlocked(mother) && CanHouseFamilyCore(mother);

        private bool CanHouseFamilyCore(Pawn mother)
        {
            if (!Spawned || !ModConstants.FamilyDenAllowed(mother)
                || mother?.Spawned != true || mother.gender != Gender.Female
                || mother.Map != Map || mother.BodySize > entranceBodySize + 0.0001f
                || !OwnerAllows(mother, false, out _)
                || FamilyClaimBlocks(mother))
                return false;
            if (groupRace != null) return CanUseGroupFamily(mother);
            for (int i = 0; i < innerContainer.Count; i++)
                if (innerContainer[i] is Pawn resident
                    && resident != mother && !(familyMother == mother && OwnInfant(resident)))
                    return false;
            return true;
        }

        public bool TryAssignFamily(Pawn mother)
        {
            if (!ModConstants.FamilyDenAllowed(mother) || !CanHouseFamily(mother)) return false;
            AssignMother(mother);
            return true;
        }

        public bool TryReceiveCarriedBaby(Pawn carrier)
        {
            if (!ModConstants.FamilyDenAllowed(carrier)) return false;
            Pawn baby = carrier?.carryTracker?.CarriedThing as Pawn;
            if (!Spawned || carrier == null || !IsAssignedMother(carrier)
                || carrier.Map != Map
                || !InfantOf(baby, carrier) || !CanReceiveInfant(baby))
                return false;
            // The carrying check is intentionally independent of BodySize:
            // babies may continue growing until they leave the infant stage.
            bool transferred = carrier.carryTracker.innerContainer.TryTransferToContainer(
                baby, innerContainer, 1) == 1;
            if (transferred && groupRace != null) AddGroupMember(baby);
            return transferred;
        }

        internal bool CanBirthInside(Pawn mother)
        {
            if (!ModConstants.FamilyDenAllowed(mother) || !Spawned || !Contains(mother)
                || !IsAssignedMother(mother)
                || !AnimalWinterDormancy.MaternityDenning(mother))
                return false;
            for (int i = 0; i < innerContainer.Count; i++)
                if (innerContainer[i] is Pawn resident && resident != mother
                    && !InfantOf(resident, mother))
                    return false;
            return true;
        }

        internal bool PrepareContainedBirth(Pawn mother, out IntVec3 birthCell)
        {
            birthCell = IntVec3.Invalid;
            if (!CanBirthInside(mother)) return false;
            foreach (IntVec3 cell in GenRadial.RadialCellsAround(Position, 3f, true))
                if (cell.InBounds(Map) && cell.Standable(Map))
                {
                    birthCell = cell;
                    return true;
                }
            ExitFamily(mother, threat, false, false);
            return false;
        }

        internal bool ReceiveNewborn(Pawn mother, Pawn baby)
        {
            if (!ModConstants.FamilyDenAllowed(mother) || !Spawned || !Contains(mother) || !InfantOf(baby, mother)
                || baby.holdingOwner != null || !baby.Spawned || baby.Map != Map)
                return false;
            IntVec3 position = baby.Position;
            Map map = baby.Map;
            baby.DeSpawn();
            if (!innerContainer.TryAdd(baby, false))
            {
                if (!baby.Spawned && baby.holdingOwner == null)
                    GenSpawn.Spawn(baby, position, map);
                return false;
            }
            AssignMother(mother);
            if (groupRace != null) AddGroupMember(baby);
            baby.Drawer?.renderer?.SetAnimation(null);
            return true;
        }

        internal void ReleaseMotherForBirth(Pawn mother)
        {
            if (Contains(mother)) ExitFamily(mother, threat, false, false);
        }

        public bool NeedsFeeding(Pawn mother)
        {
            if (!IsAssignedMother(mother) || mother?.Spawned != true || !Spawned
                || !ModConstants.FamilyDenAllowed(mother)
                || !AnimalLactationUtility.CanMotherFeed(mother))
                return false;
            bool canHydrate = DubsBadHygieneCompatibility.CanSupplyWater(mother);
            for (int i = 0; i < innerContainer.Count; i++)
                if (innerContainer[i] is Pawn infant && InfantOf(infant, mother)
                    && (infant.needs?.food?.CurLevelPercentage < 0.55f
                        || canHydrate && DubsBadHygieneCompatibility.IsThirsty(infant)))
                    return true;
            return false;
        }

        internal bool IsNursingAtEntrance(Pawn mother) =>
            Spawned && mother?.Spawned == true && IsAssignedMother(mother)
            && mother.Map == Map && mother.Position.AdjacentTo8WayOrInside(this)
            && mother.jobs?.curDriver is JobDriver_FeedNurseryYoung feeding
            && feeding.IsNursingAt(this);

        internal bool CanNurseAtEntrance(Pawn mother, Pawn infant) =>
            InfantOf(infant, mother) && Contains(infant) && IsNursingAtEntrance(mother);

        internal bool FeedYoung(Pawn mother, int elapsedTicks, ref List<Pawn> nutritionRecipients)
        {
            if (!IsNursingAtEntrance(mother)
                || !ModConstants.FamilyDenAllowed(mother)
                || !AnimalLactationUtility.CanMotherFeed(mother))
                return false;

            bool independentNeeds = DubsBadHygieneCompatibility.Active;
            if (independentNeeds && nutritionRecipients == null)
            {
                // Capture nutritional intent once so hungry infants can finish
                // nursing after their food level crosses the job's start threshold.
                nutritionRecipients = new List<Pawn>();
                bool hungryYoung = false;
                for (int i = 0; i < innerContainer.Count; i++)
                {
                    if (innerContainer[i] is not Pawn infant || !InfantOf(infant, mother)
                        || infant.needs?.food is not Need_Food food) continue;
                    hungryYoung |= food.CurLevelPercentage < 0.55f;
                    if (DubsBadHygieneCompatibility.ShouldFeedNutrition(infant, 0.55f))
                        nutritionRecipients.Add(infant);
                }
                if (!hungryYoung) nutritionRecipients.Clear();
            }

            bool continueFeeding = false;
            for (int i = 0; i < innerContainer.Count; i++)
            {
                if (innerContainer[i] is not Pawn infant || !InfantOf(infant, mother)
                    || infant.needs?.food is not Need_Food food) continue;
                bool feedNutrition = food.CurLevelPercentage < 0.99f
                    && (!independentNeeds || nutritionRecipients.Contains(infant));
                if (!feedNutrition && !(DubsBadHygieneCompatibility.IsThirsty(infant)
                    && DubsBadHygieneCompatibility.CanSupplyWater(mother))) continue;

                float before = food.CurLevel;
                AnimalLactationUtility.SuckleFromLactatingPawn(infant, mother, elapsedTicks, feedNutrition);
                if (food.CurLevel > before && food.CurLevelPercentage < 0.99f)
                    continueFeeding = true;
            }
            return continueFeeding && AnimalLactationUtility.CanMotherFeed(mother);
        }

        private static bool Threatens(Pawn hunter, Pawn prey) =>
            prey != null && !prey.Dead
            && Patch_IsAcceptablePreyForPredator.IsSuitableWithoutYoungProtection(
                hunter, prey);

        private bool HasResidentMother(Pawn child, out Pawn mother)
        {
            mother = null;
            return ChildcareUtility.IsAnimalChild(child)
                && ChildcareUtility.TryGetKnownBiologicalMother(child, out mother)
                && Contains(mother);
        }

        internal bool ProtectedByMotherFrom(Pawn predator, Pawn child)
        {
            if (ChildcareDefenseUtility.ShouldBlockProtectedYoungPredation(predator, child))
                return true;
            Pawn mother = AssignedMotherOf(child)
                ?? (HasResidentMother(child, out Pawn resident) ? resident : null);
            return mother != null && !mother.Dead && mother.MapHeld == Map
                && (Contains(mother)
                    || mother.Spawned && mother.Position.InHorDistOf(Position, 30f))
                && !Patch_IsAcceptablePreyForPredator.IsSuitableWithoutYoungProtection(
                    predator, mother);
        }

        // Shared response for the start of digging, an ongoing excavation,
        // damage, and the final opening. The attacker is always the actual
        // digger, never an inferred nearby pawn.
        internal void WakeDormantOccupants(Pawn attacker, List<Pawn> extracted = null)
        {
            if (!Spawned) return;
            bool human = attacker?.RaceProps?.Humanlike == true;
            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                if (i >= innerContainer.Count || innerContainer[i] is not Pawn resident
                    || !AnimalWinterDormancy.IsDormant(resident))
                    continue;
                if (!Drop(resident) || !resident.Spawned || resident.Dead) continue;
                RecordForcedExit(resident, extracted);
                if (resident.TryGetComp<CompAnimalStrategyState>() is CompAnimalStrategyState state)
                    state.nextDefensePlan = 0;
                if (human && Rand.Chance(resident.RaceProps.manhunterOnDamageChance)
                    && !resident.InMentalState
                    && resident.mindState.mentalStateHandler.TryStartMentalState(
                        MentalStateDefOf.Manhunter, forceWake: true))
                {
                    ZoologyNotificationUtility.NotifyProvokedManhunter(resident, attacker);
                    continue;
                }
                AnimalDefense.StartGroundEscape(resident, attacker, false);
            }
        }

        public void NotifyAttacked(Pawn attacker, Pawn targetedChild = null) =>
            NotifyAttacked(attacker, targetedChild, null);

        private void NotifyAttacked(Pawn attacker, Pawn targetedChild, List<Pawn> extracted)
        {
            if (!Spawned || attacker?.Spawned != true || attacker.Dead || attacker.Map != Map)
                return;

            Pawn protectedChild = targetedChild != null && Contains(targetedChild)
                && ChildcareUtility.IsAnimalChild(targetedChild) ? targetedChild : null;
            if (protectedChild == null)
                for (int i = 0; i < innerContainer.Count; i++)
                    if (innerContainer[i] is Pawn child && !child.Dead && OwnInfant(child))
                    {
                        protectedChild = child;
                        break;
                    }

            if (protectedChild != null && ChildcareDefenseUtility.IsYoungProtectionEnabled
                && ChildcareUtility.TryGetBiologicalMother(protectedChild, out Pawn mother)
                && mother != attacker && !mother.Dead && !mother.Downed
                && mother.MapHeld == Map && ChildcareUtility.HasChildcareExtension(mother))
            {
                bool inside = Contains(mother);
                if (!inside || Drop(mother))
                {
                    if (inside) RecordForcedExit(mother, extracted);
                    ChildcareDefenseUtility.TryOrderProtection(mother, attacker, protectedChild);
                }
            }

            WakeDormantOccupants(attacker, extracted);
        }

        private bool SafeToJoin(Pawn incoming)
        {
            for (int i = 0; i < innerContainer.Count; i++)
            {
                if (innerContainer[i] is not Pawn resident
                    || resident == incoming || resident.Dead || resident.def == incoming.def)
                    continue;
                if (Threatens(resident, incoming)
                    || Threatens(incoming, resident)
                        && (AnimalWinterDormancy.IsDormant(resident)
                            || ProtectedByMotherFrom(incoming, resident)))
                    return false;

                if (IsAssignedMother(incoming) && incoming.relations != null)
                    foreach (Pawn infant in incoming.relations.Children)
                        if (infant != null && InfantOf(infant, incoming)
                            && Threatens(resident, infant))
                            return false;
            }
            return true;
        }

        public override bool Accepts(Thing thing)
        {
            // Building_Casket rechecks acceptance after the pawn has been despawned.
            if (acceptingPawn != null && thing == acceptingPawn)
                return base.Accepts(thing);
            return thing is Pawn pawn && CanEnter(pawn, false);
        }

        internal bool CanEnter(Pawn pawn, bool allowCapture) =>
            CanEnter(pawn, allowCapture, out _);

        private bool CanEnter(Pawn pawn, bool allowCapture, out bool capture)
        {
            capture = false;
            if (!ModConstants.AnimalBurrows || !Spawned || pawn?.Spawned != true || pawn.Map != Map || pawn.Dead
                || ReentryBlocked(pawn) || Contains(pawn)
                || !OwnerAllows(pawn, allowCapture, out capture))
                return false;

            bool infant = OwnInfant(pawn);
            bool familyAllowed = FamilyMemberAllowed(pawn);
            if ((infant && (!familyAllowed || !CanShelterInfant(pawn)))
                || (!familyAllowed && !ModConstants.OrdinaryBurrowAllowed(pawn)
                    && !AnimalWinterDormancy.CanUseWinterDen(pawn))
                || !AnimalDefense.CanUseShelter(pawn) || !capture && !SafeToJoin(pawn))
                return false;

            bool maternalWinter = ModConstants.FamilyDenAllowed(pawn)
                && AnimalWinterDormancy.CanEnter(pawn)
                && AnimalWinterDormancy.MaternityDenning(pawn);
            if (maternalWinter && !CanHouseFamilyCore(pawn))
                return false;

            foreach (Hediff h in pawn.health.hediffSet.hediffs)
                if (h is Hediff_Pregnant && h.Severity > 0.9f && !maternalWinter)
                    return false;

            if (!capture && FamilyClaimBlocks(pawn))
                return false;
            if (infant)
                return true;

            bool burrower = DefModExtensionCache<ModExtension_Burrower>.Has(pawn);
            bool denSpecies = AnimalOffspringShelter.For(pawn.def) == OffspringShelterMode.DEN;
            bool winterGuest = AnimalWinterDormancy.CanUseWinterDen(pawn);
            if (!burrower && !denSpecies && !winterGuest && !IsAssignedMother(pawn))
                return false;
            ModExtension_Burrower digging = burrower
                ? DefModExtensionCache<ModExtension_Burrower>.Get(pawn.def) : null;
            if (digging != null && pawn.BodySize > digging.maxBodySize
                && !IsAssignedMother(pawn) && !winterGuest)
                return false;
            if (pawn.BodySize > entranceBodySize + 0.0001f)
                return false;

            if (capture) return BodyUnits(pawn) <= totalBodyCapacity + 0.0001f;

            float occupiedAdults = 0f;
            for (int i = 0; i < innerContainer.Count; i++)
                if (innerContainer[i] is Pawn resident && !OwnInfant(resident))
                {
                    if (AnimalWinterDormancy.IsDormant(resident)
                        && AnimalWinterDormancy.MaternityDenning(resident))
                        return false;
                    occupiedAdults += BodyUnits(resident);
                }
            return HasEntrySpace(pawn, occupiedAdults);
        }

        public override bool TryAcceptThing(Thing thing, bool allowSpecialEffects = true)
        {
            if (thing is not Pawn pawn) return false;
            bool allowCapture = pawn.jobs?.curDriver is JobDriver_EnterAnimalBurrow
                && pawn.CurJob.targetA.Thing == this && pawn.CurJob.count == VoluntaryEntry;
            if (!CanEnter(pawn, allowCapture, out bool capture)
                || pawn.stances.stunner.Stunned
                || ZoologyFleeSafetyUtility.IsPawnUnderMeleeAttack(pawn))
                return false;

            bool winterEntry = AnimalWinterDormancy.CanEnter(pawn);
            bool maternalWinter = ModConstants.FamilyDenAllowed(pawn) && winterEntry
                && AnimalWinterDormancy.MaternityDenning(pawn);

            Pawn previousOwner = CurrentOwner;
            bool attemptedDisplacement = false;
            if (capture)
                for (int i = innerContainer.Count - 1; i >= 0; i--)
                    if (i < innerContainer.Count && innerContainer[i] is Pawn resident && !resident.Dead)
                    {
                        attemptedDisplacement = true;
                        ExitFamily(resident, pawn, false, true);
                    }

            // Do not admit a predator if a victim could not be displaced.
            if (attemptedDisplacement)
                for (int i = 0; i < innerContainer.Count; i++)
                    if (innerContainer[i] is Pawn remaining && !remaining.Dead)
                        return false;

            Map originalMap = Map;
            IntVec3 originalPos = pawn.Spawned ? pawn.Position : Position;
            if (pawn.Spawned) pawn.DeSpawn();
            bool accepted;
            acceptingPawn = pawn;
            try
            {
                accepted = base.TryAcceptThing(thing, allowSpecialEffects) && Contains(pawn);
            }
            finally
            {
                acceptingPawn = null;
            }
            if (!accepted)
            {
                if (pawn.holdingOwner == null)
                    GenSpawn.Spawn(pawn, originalPos, originalMap);
                return false;
            }

            ReleaseEntry(pawn);
            AdoptAtEntry(pawn, previousOwner, capture);

            enteredAt = GenTicks.TicksGame;
            var state = pawn.TryGetComp<CompAnimalStrategyState>();
            state?.Remember(this);
            AnimalWinterDormancy.Enter(pawn, this, winterEntry);
            if (maternalWinter && AnimalWinterDormancy.IsDormant(pawn))
            {
                AssignMother(pawn);
            }
            AnimalDefense.InvalidatePrey(pawn, Map);

            if (ModConstants.FamilyDenAllowed(pawn) && pawn.relations != null)
                foreach (Pawn infant in pawn.relations.Children)
                    if (infant?.Spawned == true && infant.Map == Map
                        && InfantOf(infant, pawn) && CanReceiveInfant(infant)
                        && infant.Position.InHorDistOf(Position, Settings.searchRadius)
                        && AnimalDefense.CanUseShelter(infant)
                        && !ZoologyFleeSafetyUtility.IsPawnUnderMeleeAttack(infant)
                        && infant.CanReserveAndReach(this, PathEndMode.OnCell,
                            Danger.Some, int.MaxValue, 0))
                        infant.jobs.StartJob(JobMaker.MakeJob(
                            DefDatabase<JobDef>.GetNamed("Zoology_EnterBurrow"),
                            this, threat), JobCondition.InterruptForced);
            return true;
        }

        private static bool InFamily(Pawn mother, Pawn member)
        {
            if (mother == member) return true;
            return member != null && mother != null
                && ChildcareUtility.TryGetKnownBiologicalMother(member, out Pawn parent)
                && parent == mother;
        }

        private Pawn ResidentMotherOrSelf(Pawn animal) =>
            HasResidentMother(animal, out Pawn mother) ? mother : animal;

        internal void EnsureBirthSite(Pawn mother)
        {
            if (!CanBirthInside(mother))
                ExitFamily(mother, threat, false, false);
        }

        private void ExitFamily(Pawn animal, Pawn attacker, bool hungry, bool displaced)
        {
            // Ordinary exits must never evict dependent babies. Their need
            // meters are serviced through the shelter; only an actual attack
            // that displaces the family, excavation or destruction may release
            // infants before they reach Juvenile.
            if (!displaced && AnimalLifeStageUtility.IsAnimalInfantLifeStage(
                    animal?.ageTracker?.CurLifeStage))
                return;
            Pawn mother = ResidentMotherOrSelf(animal);
            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                if (i >= innerContainer.Count || innerContainer[i] is not Pawn member
                    || !InFamily(mother, member)
                    || !displaced && AnimalLifeStageUtility.IsAnimalInfantLifeStage(
                        member.ageTracker?.CurLifeStage))
                    continue;
                if (Drop(member) && member.Spawned)
                {
                    if (displaced) BlockForcedReentry(member);
                    AnimalDefense.StartGroundEscape(member, attacker, hungry);
                }
            }
        }

        private bool Drop(Thing thing)
        {
            if (!Spawned || thing == null || !innerContainer.Contains(thing))
                return false;
            if (!innerContainer.TryDrop(thing, Position, Map, ThingPlaceMode.Near, out _))
                return false;
            if (thing is Pawn pawn)
            {
                AnimalWinterDormancy.Wake(pawn);
                if (pawn.TryGetComp<CompAnimalStrategyState>() is CompAnimalStrategyState state)
                    state.burrowWoundLickFinishTick = 0;
                ResumeAfterContainer(pawn);
                PredationDecisionCache.InvalidatePrey(pawn);
            }
            return true;
        }

        private static void ResumeAfterContainer(Pawn pawn)
        {
            if (pawn.Spawned && !pawn.Dead && pawn.CurJob?.def == JobDefOf.Carried)
                pawn.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
        }

        public void SetThreat(Pawn attacker) => threat = attacker;

        // Other mods and vanilla jobs may call Open() directly. Resolve an
        // actor only when exactly one nearby pawn is actually assigned a job
        // targeting this refuge; never blame an unrelated nearby colonist.
        public override void Open()
        {
            Pawn opener = null;
            if (Map?.mapPawns != null)
                foreach (Pawn candidate in Map.mapPawns.AllPawnsSpawned)
                {
                    Job current = candidate.CurJob;
                    if (current == null || !candidate.Position.InHorDistOf(Position, 3f)
                        || current.targetA.Thing != this
                            && current.targetB.Thing != this
                            && current.targetC.Thing != this)
                        continue;
                    if (opener != null)
                    {
                        opener = null;
                        break;
                    }
                    opener = candidate;
                }
            Excavate(opener);
        }

        public void Excavate(Pawn excavator, Pawn targetedChild = null)
        {
            if (!Spawned) return;
            if (innerContainer.Count == 0)
            {
                Destroy(DestroyMode.Vanish);
                return;
            }

            // Collect only animals actually released by this excavation.
            List<Pawn> extracted = SimplePool<List<Pawn>>.Get();
            try
            {
                NotifyAttacked(excavator, targetedChild, extracted);
                for (int i = innerContainer.Count - 1; i >= 0; i--)
                {
                    if (i >= innerContainer.Count) continue;
                    Thing content = innerContainer[i];
                    if (!Drop(content)) continue;
                    if (content is Pawn resident && resident.Spawned && !resident.Dead)
                    {
                        extracted.Add(resident);
                        if (resident.TryGetComp<CompAnimalStrategyState>() is CompAnimalStrategyState state)
                            state.nextDefensePlan = 0;
                        if (resident.CurJob != null)
                            resident.jobs.EndCurrentJob(JobCondition.InterruptForced, false);
                        AnimalDefense.StartGroundEscape(resident, excavator, false);
                    }
                }
                if (!Spawned) return;
                if (innerContainer.Count == 0)
                {
                    Destroy(DestroyMode.Vanish);
                    return;
                }

                foreach (Pawn resident in extracted)
                    BlockForcedReentry(resident);
            }
            finally
            {
                extracted.Clear();
                SimplePool<List<Pawn>>.Return(extracted);
            }
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_References.Look(ref threat, "refugeThreat");
            Scribe_Values.Look(ref enteredAt, "enteredAt");
            Scribe_Values.Look(ref entranceBodySize, "entranceBodySize", 2f);
            Scribe_Values.Look(ref totalBodyCapacity, "totalBodyCapacity", 2f);
            Scribe_References.Look(ref familyMother, "zoologyFamilyBurrowMother");
            ExposeOwnership();
            if (Scribe.mode == LoadSaveMode.Saving && forcedReentryUntil != null)
                PruneForcedReentry(Find.TickManager?.TicksGame ?? 0);
            if (Scribe.mode != LoadSaveMode.Saving || forcedReentryUntil != null)
            {
                Scribe_Collections.Look(ref forcedReentryUntil, "forcedReentryUntil",
                    LookMode.Value, LookMode.Value);
                Scribe_Values.Look(ref latestForcedReentryUntil, "latestForcedReentryUntil");
            }
        }

        private static bool TickWoundLicking(Pawn pawn)
        {
            var state = pawn.TryGetComp<CompAnimalStrategyState>();
            if (state == null) return false;
            if (!AnimalWoundLickingUtility.CanUseWoundLicking(pawn)
                || pawn.health.hediffSet.BleedRateTotal <= 0f)
            {
                state.burrowWoundLickFinishTick = 0;
                return false;
            }
            if (state.burrowWoundLickFinishTick > 0
                && GenTicks.TicksGame >= state.burrowWoundLickFinishTick)
            {
                AnimalWoundLickingUtility.TryApplyWoundLicking(pawn);
                state.burrowWoundLickFinishTick = 0;
            }
            if (!AnimalWoundLickingUtility.HasLickableWounds(pawn))
            {
                state.burrowWoundLickFinishTick = 0;
                return false;
            }
            if (state.burrowWoundLickFinishTick == 0)
                state.burrowWoundLickFinishTick = GenTicks.TicksGame
                    + AnimalWoundLickingUtility.GetLickDurationTicks();
            return true;
        }

        protected override void Tick()
        {
            if (innerContainer.Count == 0 && !this.IsHashIntervalTick(250))
                return;
            base.Tick();
            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                if (i >= innerContainer.Count || innerContainer[i] is not Pawn pawn
                    || pawn.Dead)
                    continue;

                if (!AnimalWinterDormancy.FactionAllowed(pawn)
                    && pawn.TryGetComp<CompAnimalStrategyState>()?.inWinterDormancy == true)
                {
                    Drop(pawn);
                    continue;
                }

                AnimalGameApi.TickContainedPhysiology(pawn);
                if (!pawn.Dead && !AnimalWinterDormancy.IsDormant(pawn))
                    pawn.TryGetComp<CompEggLayer>()?.CompTick();
            }

            if (!this.IsHashIntervalTick(250)) return;
            for (int i = innerContainer.Count - 1; i >= 0; i--)
                if (innerContainer[i] is Pawn resident
                    && (!CanRemain(resident)
                        || (!ModConstants.WinterDormancy
                            && resident.TryGetComp<CompAnimalStrategyState>()?.inWinterDormancy == true)))
                    Drop(resident);
            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                if (i >= innerContainer.Count) continue;
                if (innerContainer[i] is Corpse corpse)
                    Drop(corpse);
                else if (innerContainer[i] is Pawn pawn && !pawn.Dead
                    && !AnimalLifeStageUtility.IsAnimalInfantLifeStage(pawn.ageTracker?.CurLifeStage)
                    && ChildcareUtility.TryGetKnownBiologicalMother(pawn, out Pawn parent)
                    && !GroupMember(pawn)
                    && (IsAssignedMother(parent) || Contains(parent)))
                    Drop(pawn);
            }

            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                if (innerContainer[i] is not Pawn infant || infant.Dead
                    || !AnimalLifeStageUtility.IsAnimalInfantLifeStage(infant.ageTracker?.CurLifeStage))
                    continue;
                ChildcareUtility.TryGetKnownBiologicalMother(infant, out Pawn mom);
                float before = infant.needs?.food?.CurLevelPercentage ?? 1f;
                bool motherPresent = mom != null && !mom.Dead && !mom.Destroyed
                    && mom.MapHeld == Map;
                // A held infant may suckle a mother sharing the refuge.
                // A mother outside feeds only through her active nursing job.
                if (motherPresent && !mom.Spawned && Contains(mom)
                    && (before < 0.7f || DubsBadHygieneCompatibility.IsThirsty(infant)
                        && DubsBadHygieneCompatibility.CanSupplyWater(mom))
                    && AnimalLactationUtility.CanMotherFeed(mom))
                    AnimalLactationUtility.SuckleFromLactatingPawn(infant, mom, 250,
                        before < 0.7f);

                float after = infant.needs?.food?.CurLevelPercentage ?? 1f;
                if (!motherPresent || after < Settings.hungerExitThreshold && after <= before
                    && !(CanNurseAtEntrance(mom, infant) && AnimalLactationUtility.CanMotherFeed(mom)))
                {
                    if (Drop(infant))
                        AnimalDefense.StartGroundEscape(infant, null, true);
                }
            }

            if (HasAnyContents)
            {
                if (GenTicks.TicksGame % Settings.occupiedRepairInterval < 250)
                    HitPoints = Math.Min(MaxHitPoints, HitPoints + 1);
                for (int i = innerContainer.Count - 1; i >= 0; i--)
                {
                    if (i >= innerContainer.Count || innerContainer[i] is not Pawn pawn)
                        continue;
                    bool hungry = pawn.needs?.food?.CurLevelPercentage
                        < Settings.hungerExitThreshold;
                    bool urgent = pawn.health.hediffSet.BleedRateTotal > 0f;
                    if (AnimalWinterDormancy.IsDormant(pawn))
                    {
                        if (!AnimalWinterDormancy.Winter(pawn, Map) || hungry)
                        {
                            ExitFamily(pawn, null, hungry, false);
                            continue;
                        }
                        if (!urgent) continue;
                        AnimalWinterDormancy.Wake(pawn);
                    }

                    // Treat reachable surface wounds before deciding to leave.
                    bool licking = !hungry && TickWoundLicking(pawn);
                    if (AnimalLifeStageUtility.IsAnimalInfantLifeStage(
                            pawn.ageTracker?.CurLifeStage))
                        continue;
                    if (licking) continue;

                    // Late pregnancy requires a birth site unless the family den can host it.
                    if (pawn.gender != Gender.Male
                        && pawn.health.hediffSet.GetFirstHediffOfDef(HediffDefOf.Pregnant)?.Severity > 0.9f
                        && !CanBirthInside(pawn))
                    {
                        ExitFamily(pawn, threat, false, false);
                        continue;
                    }

                    List<Pawn> dangers = Patch_AnimalFleeFromPredators.RefugeThreats(
                        pawn, threat);
                    AnimalDefense.RemoveUncatchablePassiveThreats(pawn, dangers);

                    // Only this adult's needs determine its voluntary exit.
                    // A hungry baby requests milk; it must not evict its mother.
                    bool rested = pawn.needs?.rest == null
                        || pawn.needs.rest.CurLevelPercentage >= 0.95f;
                    urgent = pawn.health.hediffSet.BleedRateTotal > 0f;

                    Pawn firstThreat = dangers.Count > 0 ? dangers[0] : threat;
                    if (hungry || dangers.Count == 0
                            && (urgent || rested || threat != null)
                        || urgent && GenTicks.TicksGame - enteredAt > 2500)
                        ExitFamily(pawn, firstThreat, hungry, false);
                }
                if (!HasAnyContents) threat = null;
            }
            else if (GenTicks.TicksGame % Settings.unusedDecayInterval < 250)
            {
                if (HitPoints <= 1) Destroy();
                else HitPoints--;
            }
        }

        public override void EjectContents()
        {
            if (!Spawned) return;
            for (int i = innerContainer.Count - 1; i >= 0; i--)
            {
                if (i >= innerContainer.Count) continue;
                Drop(innerContainer[i]);
            }
            threat = null;
        }

        public override string GetInspectString()
        {
            // Preserve the building's inspect text and replace the casket's
            // all-or-nothing contents line with the player-visible occupants.
            string description = base.GetInspectString();
            string header = "CasketContains".Translate().ToString() + ": ";
            int contentsLine = description.LastIndexOf("\n" + header, StringComparison.Ordinal);
            description = (contentsLine >= 0 ? description.Substring(0, contentsLine + 1) : "")
                + header + KnownContentsLabel();
            if (!Prefs.DevMode) return description;
            string capacity = "Zoology_BurrowCapacity".Translate(
                OccupiedBodySize.ToString("0.###"), totalBodyCapacity.ToString("0.###"));
            return string.IsNullOrWhiteSpace(description)
                ? capacity : description.TrimEnd() + "\n" + capacity;
        }

        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (Gizmo gizmo in base.GetGizmos())
                if (gizmo is not Command_Action && gizmo is not Command_Toggle)
                    yield return gizmo;
            if (Spawned)
                yield return AnimalRefugeOpening.Command(this);
        }

        public override void Destroy(DestroyMode mode = DestroyMode.Vanish)
        {
            EjectContents();
            for (int i = innerContainer.Count - 1; i >= 0; i--)
                if (innerContainer[i] is Pawn occupant
                    && !occupant.Dead && !occupant.Destroyed)
                {
                    AnimalWinterDormancy.Wake(occupant);
                    innerContainer.Remove(occupant);
                    Find.WorldPawns.PassToWorld(
                        occupant, RimWorld.Planet.PawnDiscardDecideMode.KeepForever);
                }
            base.Destroy(mode);
        }
    }

    [HarmonyPatch(typeof(Hediff_Pregnant), nameof(Hediff_Pregnant.DoBirthSpawn))]
    internal static class Patch_BurrowBirthSite
    {
        private static bool Prepare() => ModConstants.AnimalBurrows
            && (ModConstants.AdvancedThreatAvoidance || ModConstants.WinterDormancy);

        private static void Prefix(Pawn __0)
        {
            if (__0?.Spawned != false || __0.RaceProps?.Animal != true) return;
            if (ThingOwnerUtility.GetAnyParent<Building_AnimalBurrow>(__0) is Building_AnimalBurrow den)
                den.EnsureBirthSite(__0);
        }
    }


}
