using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace ZoologyMod
{
    public partial class Building_AnimalBurrow
    {
        private Pawn owner;
        private List<Pawn> groupOwners;
        private ThingDef groupRace;
        private Faction groupFaction;
        private float groupBodyRequirement;
        private Pawn expandingPawn;
        private Pawn pendingClaimant;
        private bool pendingCapture;
        private Dictionary<Pawn, float> entryReservations;
        private float reservedBodyCapacity;
        private List<Pawn> reservationKeys;
        private List<float> reservationValues;

        internal const float GroupRadius = HerdPredatorHuntPatch.HerdRadius;
        internal const int VoluntaryEntry = 1;

        internal static bool SocialBurrower(Pawn pawn) =>
            pawn?.RaceProps?.herdAnimal == true && ModConstants.OrdinaryBurrowAllowed(pawn)
            && DefModExtensionCache<ModExtension_Burrower>.Has(pawn);

        private bool Present(Pawn pawn) =>
            pawn != null && !pawn.Dead && !pawn.Destroyed && pawn.MapHeld == Map;

        private bool GroupMember(Pawn pawn) =>
            groupRace != null && pawn?.def == groupRace && pawn.Faction == groupFaction
            && pawn.TryGetComp<CompAnimalStrategyState>()?.homeBurrow == this;

        private bool ActiveGroupMember(Pawn pawn) => Present(pawn) && GroupMember(pawn);

        private Pawn CurrentOwner
        {
            get
            {
                if (groupRace != null)
                {
                    if (ActiveGroupMember(owner)) return owner;
                    if (groupOwners != null)
                        for (int i = 0; i < groupOwners.Count; i++)
                            if (ActiveGroupMember(groupOwners[i]))
                                return owner = groupOwners[i];
                }
                else if (Present(owner))
                {
                    CompAnimalStrategyState state = owner.TryGetComp<CompAnimalStrategyState>();
                    if (state?.homeBurrow == null || state.homeBurrow == this
                        || IsAssignedMother(owner) && FamilyNeedsDenFor(owner))
                        return owner;
                }
                if (Present(familyMother) && (owner == null || FamilyNeedsDen))
                    return familyMother;
                // Occupied shelters loaded without an owner must not be
                // treated as vacant. The first resident is their representative.
                for (int i = 0; i < innerContainer.Count; i++)
                    if (innerContainer[i] is Pawn resident && Present(resident))
                        return resident;
                return null;
            }
        }

        internal bool IsOwnedBy(Pawn pawn) =>
            Spawned && Present(pawn) && (GroupMember(pawn) || CurrentOwner == pawn);

        private static bool CompatibleGroup(Pawn a, Pawn b) =>
            a != null && b != null && a.def == b.def && a.Faction == b.Faction
            && a.RaceProps.herdAnimal && b.RaceProps.herdAnimal;

        internal static Building_AnimalBurrow OwnedHome(Pawn pawn)
        {
            Building_AnimalBurrow home = pawn?.TryGetComp<CompAnimalStrategyState>()?.homeBurrow;
            return home?.Spawned == true && home.Map == pawn.MapHeld && home.IsOwnedBy(pawn)
                ? home : null;
        }

        internal static bool HasPendingGroupWork(Pawn pawn)
        {
            CompAnimalStrategyState state = pawn?.TryGetComp<CompAnimalStrategyState>();
            Pawn builder = state?.burrowBuilder;
            if (builder == null) return false;
            if (builder.Spawned && !builder.Dead && builder.Map == pawn.MapHeld
                && CompatibleGroup(pawn, builder)
                && builder.jobs?.curDriver is JobDriver_DigAnimalBurrow dig
                && dig.IsGroupWork)
                return builder != pawn;
            state.burrowBuilder = null;
            return false;
        }

        internal bool CanJoinGroup(Pawn pawn)
        {
            if (GroupMember(pawn)) return true;
            if (!SocialBurrower(pawn) || groupRace != pawn.def || groupFaction != pawn.Faction
                || !Present(pawn)
                || !Contains(pawn) && (!pawn.Spawned
                    || !pawn.Position.InHorDistOf(Position, GroupRadius)))
                return false;
            Building_AnimalBurrow home = OwnedHome(pawn);
            return home == null || home == this;
        }

        private bool OwnerAllows(Pawn pawn, bool allowCapture, out bool capture)
        {
            capture = false;
            Pawn claimant = pendingClaimant;
            if (claimant != null && claimant != pawn
                && (entryReservations == null || !entryReservations.ContainsKey(claimant)
                    || !claimant.Spawned || claimant.Dead
                    || claimant.CurJob?.targetA.Thing != this
                    || claimant.jobs?.curDriver is not JobDriver_EnterAnimalBurrow))
            {
                ReleaseEntry(claimant);
                pendingClaimant = claimant = null;
                pendingCapture = false;
            }
            if (claimant != null && claimant != pawn
                && (pendingCapture || !CompatibleGroup(claimant, pawn)))
                return false;

            if (GroupMember(pawn) || Present(AssignedMotherOf(pawn))) return true;
            Pawn current = CurrentOwner;
            if (current == null || current == pawn
                || (groupRace != null && CanJoinGroup(pawn)))
                return true;
            if (!allowCapture || !CanDisplaceOwner(pawn, current)) return false;

            if (groupOwners != null)
                for (int i = 0; i < groupOwners.Count; i++)
                {
                    Pawn member = groupOwners[i];
                    if (ActiveGroupMember(member) && member != current
                        && !CanDisplaceOwner(pawn, member))
                        return false;
                }

            if (Present(familyMother) && familyMother != current
                && !CanDisplaceOwner(pawn, familyMother)) return false;

            // Every resident must be displaceable, including protected young.
            // A capture cannot share a refuge with a non-prey resident.
            for (int i = 0; i < innerContainer.Count; i++)
                if (innerContainer[i] is Pawn resident && !resident.Dead
                    && !CanDisplaceOwner(pawn, resident))
                    return false;
            capture = true;
            return true;
        }

        private bool CanDisplaceOwner(Pawn predator, Pawn prey) =>
            Threatens(predator, prey) && !Threatens(prey, predator)
            && !AnimalWinterDormancy.IsDormant(prey)
            && !ProtectedByMotherFrom(predator, prey);

        private void ForgetOwnership(Pawn pawn)
        {
            CompAnimalStrategyState state = pawn?.TryGetComp<CompAnimalStrategyState>();
            if (state == null) return;
            if (state.homeBurrow == this) state.homeBurrow = null;
            if (state.familyBurrow == this) state.familyBurrow = null;
            if (state.shelter == this) state.shelter = null;
            state.familiarBurrows.Remove(this);
        }

        private void ClearOwnership()
        {
            ForgetOwnership(owner);
            ForgetOwnership(familyMother);
            if (groupOwners != null)
                for (int i = 0; i < groupOwners.Count; i++) ForgetOwnership(groupOwners[i]);
            owner = familyMother = null;
            groupOwners = null;
            groupRace = null;
            groupFaction = null;
            groupBodyRequirement = 0f;
        }

        private void AddGroupMember(Pawn pawn)
        {
            if (!Present(pawn) || pawn.def != groupRace || pawn.Faction != groupFaction)
                return;
            CompAnimalStrategyState state = pawn.TryGetComp<CompAnimalStrategyState>();
            if (state == null || state.homeBurrow == this)
                return;
            Building_AnimalBurrow previous = OwnedHome(pawn);
            if (previous != null && previous != this) return;
            if (!groupOwners.Contains(pawn))
            {
                groupOwners.Add(pawn);
                groupBodyRequirement += MatureBodyUnits(pawn);
            }
            state.homeBurrow = this;
            state.Remember(this);
        }

        private void Claim(Pawn pawn, bool collective, bool family = false)
        {
            ClearOwnership();
            owner = pawn;
            CompAnimalStrategyState state = pawn.TryGetComp<CompAnimalStrategyState>();
            if (collective && state != null)
            {
                groupRace = pawn.def;
                groupFaction = pawn.Faction;
                groupOwners = new List<Pawn>();
                // A captured or newly claimed home supersedes the former home.
                state.homeBurrow = null;
                AddGroupMember(pawn);
            }
            else if (state != null && (!family || OwnedHome(pawn) == null))
                state.homeBurrow = this;
        }

        internal void EstablishOwnership(Pawn creator, List<Pawn> members, bool collective, bool family)
        {
            Claim(creator, collective, family);
            if (collective)
                ExpandGroup(creator, members);
        }

        private void AdoptAtEntry(Pawn pawn, Pawn previousOwner, bool capture)
        {
            if (capture || previousOwner == null)
            {
                if (capture)
                {
                    InvalidateEntries();
                    ForgetOwnership(previousOwner);
                }
                Claim(pawn, SocialBurrower(pawn));
                return;
            }
            if (owner == null && groupRace == null)
            {
                owner = previousOwner;
                CompAnimalStrategyState state = owner.TryGetComp<CompAnimalStrategyState>();
                if (state != null && OwnedHome(owner) == null) state.homeBurrow = this;
            }
            if (groupRace != null && (CanJoinGroup(pawn) || OwnInfant(pawn)))
                AddGroupMember(pawn);
        }

        private bool IsAssignedMother(Pawn mother) =>
            mother != null && (groupRace == null ? mother == familyMother
                : GroupMember(mother)
                    && mother.TryGetComp<CompAnimalStrategyState>()?.familyBurrow == this);

        private void AssignMother(Pawn mother)
        {
            if (CurrentOwner == null) Claim(mother, SocialBurrower(mother), family: true);
            if (groupRace != null) AddGroupMember(mother);
            else familyMother = mother;
            CompAnimalStrategyState state = mother.TryGetComp<CompAnimalStrategyState>();
            if (state != null)
            {
                state.familyBurrow = this;
                state.Remember(this);
            }
        }

        private Pawn AssignedMotherOf(Pawn infant)
        {
            if (groupRace == null) return InfantOf(infant, familyMother) ? familyMother : null;
            if (infant == null || infant.Dead
                || !AnimalLifeStageUtility.IsAnimalInfantLifeStage(infant.ageTracker?.CurLifeStage)
                || !ChildcareUtility.TryGetKnownBiologicalMother(infant, out Pawn mother)
                || infant.def != mother.def || !IsAssignedMother(mother))
                return null;
            return mother;
        }

        private bool FamilyClaimBlocks(Pawn pawn) =>
            groupRace == null && pawn != familyMother && !OwnInfant(pawn) && FamilyNeedsDen;

        private bool FamilyHasYoung(Pawn mother)
        {
            if (!IsAssignedMother(mother)) return false;
            for (int i = 0; i < innerContainer.Count; i++)
                if (innerContainer[i] is Pawn infant && InfantOf(infant, mother))
                    return true;
            return false;
        }

        private bool CanUseGroupFamily(Pawn mother) =>
            groupRace != null && CanJoinGroup(mother) && SafeToJoin(mother);

        internal bool CanExpandFor(Pawn pawn)
        {
            if (!Spawned || groupRace == null || !CanJoinGroup(pawn)
                || !SocialBurrower(pawn) || FamilyClaimBlocks(pawn)
                || ReentryBlocked(pawn) || ExpansionInProgress)
                return false;
            float size = MatureBodyUnits(pawn);
            float required = groupBodyRequirement + (GroupMember(pawn) ? 0f : size);
            if (required <= totalBodyCapacity + 0.0001f
                && size <= entranceBodySize + 0.0001f) return false;

            // Only when there is an apparent shortage, sum current live
            // members. Departed or dead members must not cause excavation.
            required = GroupMember(pawn) ? 0f : size;
            for (int i = 0; i < groupOwners.Count; i++)
                if (ActiveGroupMember(groupOwners[i]))
                    required += MatureBodyUnits(groupOwners[i]);
            return required > totalBodyCapacity + 0.0001f
                || size > entranceBodySize + 0.0001f;
        }

        private bool ExpansionInProgress => expandingPawn != null && expandingPawn.Spawned
            && !expandingPawn.Dead && expandingPawn.Map == Map
            && expandingPawn.jobs?.curDriver is JobDriver_DigAnimalBurrow dig
            && dig.IsExpansionOf(this);

        internal bool ReserveExpansion(Pawn pawn)
        {
            if (expandingPawn == pawn && ExpansionInProgress) return true;
            if (!CanExpandFor(pawn)) return false;
            expandingPawn = pawn;
            return true;
        }

        internal bool ExpansionReservedBy(Pawn pawn) =>
            expandingPawn == pawn && Spawned && groupRace != null && CanJoinGroup(pawn);

        internal void ReleaseExpansion(Pawn pawn)
        {
            if (expandingPawn == pawn) expandingPawn = null;
        }

        internal void ExpandGroup(Pawn builder, List<Pawn> members)
        {
            if (groupRace == null || !CanJoinGroup(builder)) return;
            AddGroupMember(builder);
            if (members != null)
                for (int i = 0; i < members.Count; i++)
                    if (Present(members[i])) AddGroupMember(members[i]);

            groupBodyRequirement = 0f;
            for (int i = groupOwners.Count - 1; i >= 0; i--)
            {
                Pawn member = groupOwners[i];
                if (!ActiveGroupMember(member))
                {
                    ForgetOwnership(member);
                    groupOwners.RemoveAt(i);
                    continue;
                }
                float size = MatureBodyUnits(member);
                groupBodyRequirement += size;
                entranceBodySize = Math.Max(entranceBodySize, size);
            }
            totalBodyCapacity = Math.Max(totalBodyCapacity, groupBodyRequirement);
        }

        private float EntryBodyUnits(Pawn pawn) => OwnInfant(pawn) ? 0f : BodyUnits(pawn);

        private bool HasEntrySpace(Pawn pawn, float occupied)
        {
            float ownReservation = 0f;
            if (entryReservations != null)
                entryReservations.TryGetValue(pawn, out ownReservation);
            float demand = occupied + reservedBodyCapacity - ownReservation + BodyUnits(pawn);
            if (demand <= totalBodyCapacity + 0.0001f) return true;
            if (entryReservations == null) return false;
            PruneEntryReservations();
            ownReservation = 0f;
            if (entryReservations != null)
                entryReservations.TryGetValue(pawn, out ownReservation);
            return occupied + reservedBodyCapacity - ownReservation + BodyUnits(pawn)
                <= totalBodyCapacity + 0.0001f;
        }

        private void PruneEntryReservations()
        {
            if (entryReservations == null) return;
            List<Pawn> stale = null;
            foreach (var entry in entryReservations)
                if (entry.Key == null || !entry.Key.Spawned || entry.Key.Dead
                    || entry.Key.Map != Map || entry.Key.CurJob?.targetA.Thing != this
                    || entry.Key.jobs?.curDriver is not JobDriver_EnterAnimalBurrow)
                    (stale ??= SimplePool<List<Pawn>>.Get()).Add(entry.Key);
            if (stale == null) return;
            foreach (Pawn pawn in stale) ReleaseEntry(pawn);
            stale.Clear();
            SimplePool<List<Pawn>>.Return(stale);
        }

        internal bool ReserveEntry(Pawn pawn, bool allowCapture)
        {
            if (!CanEnter(pawn, allowCapture, out bool capture)) return false;
            if (entryReservations?.ContainsKey(pawn) == true) return true;
            float size = EntryBodyUnits(pawn);
            (entryReservations ??= new Dictionary<Pawn, float>()).Add(pawn, size);
            reservedBodyCapacity += size;
            if (capture || CurrentOwner == null)
            {
                pendingClaimant = pawn;
                pendingCapture = capture;
            }
            return true;
        }

        internal bool EntryReservedBy(Pawn pawn) =>
            Spawned && entryReservations?.ContainsKey(pawn) == true;

        internal void ReleaseEntry(Pawn pawn)
        {
            if (pawn == null || entryReservations == null
                || !entryReservations.TryGetValue(pawn, out float size)) return;
            entryReservations.Remove(pawn);
            reservedBodyCapacity = Math.Max(0f, reservedBodyCapacity - size);
            if (pendingClaimant == pawn)
            {
                pendingClaimant = null;
                pendingCapture = false;
            }
            if (entryReservations.Count == 0)
            {
                entryReservations = null;
                reservedBodyCapacity = 0f;
            }
        }

        private void InvalidateEntries()
        {
            entryReservations = null;
            reservedBodyCapacity = 0f;
            pendingClaimant = null;
            pendingCapture = false;
            expandingPawn = null;
        }

        private void ExposeOwnership()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                PruneEntryReservations();
                if (groupOwners != null)
                {
                    groupBodyRequirement = 0f;
                    for (int i = groupOwners.Count - 1; i >= 0; i--)
                    {
                        Pawn member = groupOwners[i];
                        if (!ActiveGroupMember(member))
                        {
                            ForgetOwnership(member);
                            groupOwners.RemoveAt(i);
                        }
                        else groupBodyRequirement += MatureBodyUnits(member);
                    }
                }
                if (!Present(owner)) owner = CurrentOwner;
            }
            Scribe_References.Look(ref owner, "burrowOwner");
            Scribe_Collections.Look(ref groupOwners, "burrowGroup", LookMode.Reference);
            Scribe_Defs.Look(ref groupRace, "burrowGroupRace");
            Scribe_References.Look(ref groupFaction, "burrowGroupFaction");
            Scribe_Values.Look(ref groupBodyRequirement, "burrowGroupBodyRequirement");
            Scribe_References.Look(ref expandingPawn, "burrowExpandingPawn");
            Scribe_References.Look(ref pendingClaimant, "burrowPendingClaimant");
            Scribe_Values.Look(ref pendingCapture, "burrowPendingCapture");
            Scribe_Collections.Look(ref entryReservations, "burrowEntryReservations",
                LookMode.Reference, LookMode.Value, ref reservationKeys, ref reservationValues);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                reservedBodyCapacity = 0f;
                if (entryReservations != null)
                    foreach (float size in entryReservations.Values) reservedBodyCapacity += size;
                if (groupRace != null) groupOwners ??= new List<Pawn>();
            }
        }
    }
}
