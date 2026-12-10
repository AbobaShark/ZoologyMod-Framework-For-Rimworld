"""Ownership, communal dens, and capacity reservation contracts."""
from pathlib import Path
import unittest

SOURCE = Path(__file__).resolve().parents[2] / "Zoology/Source/Behaviour"


def read(path):
    return (SOURCE / path).read_text(encoding="utf-8-sig")


class BurrowOwnershipContracts(unittest.TestCase):
    def test_owner_access_and_live_group_successor(self):
        own = read("Flee/AnimalBurrowOwnership.cs")
        self.assertIn("pawn.MapHeld == Map", own)
        self.assertIn("if (ActiveGroupMember(owner)) return owner;", own)
        self.assertIn("return owner = groupOwners[i];", own)
        self.assertIn("if (GroupMember(pawn) || Present(AssignedMotherOf(pawn))) return true;", own)
        self.assertIn("if (!allowCapture || !CanDisplaceOwner(pawn, current)) return false;", own)
        burrow = read("Flee/AnimalBurrow.cs")
        self.assertIn("!OwnerAllows(pawn, false, out _)", burrow)

    def test_capture_is_voluntary_and_requires_all_residents_to_be_vulnerable(self):
        own = read("Flee/AnimalBurrowOwnership.cs")
        self.assertIn("!CanDisplaceOwner(pawn, member)", own)
        self.assertIn("!CanDisplaceOwner(pawn, resident)", own)
        self.assertIn("Threatens(predator, prey) && !Threatens(prey, predator)", own)
        self.assertIn("!ProtectedByMotherFrom(predator, prey)", own)
        self.assertIn("!AnimalWinterDormancy.IsDormant(prey)", own)
        self.assertIn("pendingCapture || !CompatibleGroup(claimant, pawn)", own)
        burrow = read("Flee/AnimalBurrow.cs")
        accept = burrow.split("public override bool TryAcceptThing", 1)[1].split(
            "private static bool InFamily", 1)[0]
        self.assertIn("pawn.CurJob.count == VoluntaryEntry", accept)
        self.assertLess(accept.index("Pawn previousOwner = CurrentOwner"),
                        accept.index("ExitFamily(resident, pawn, false, true)"))
        self.assertLess(accept.index("if (!accepted)"),
                        accept.index("AdoptAtEntry(pawn, previousOwner, capture)"))
        self.assertIn("state.familyBurrow = null", own)
        self.assertIn("state.homeBurrow = null", own)

    def test_initial_group_and_expansion_use_mature_body_size(self):
        own = read("Flee/AnimalBurrowOwnership.cs")
        self.assertIn("groupBodyRequirement += MatureBodyUnits(pawn)", own)
        self.assertIn("groupBodyRequirement += size", own)
        self.assertIn("entranceBodySize = Math.Max(entranceBodySize, size)", own)
        self.assertIn("totalBodyCapacity = Math.Max(totalBodyCapacity, groupBodyRequirement)", own)
        refuges = read("Flee/AnimalRefuges.cs")
        self.assertIn("state.burrowBuilder = pawn", refuges)
        self.assertIn("member.CanReach(pawn, PathEndMode.Touch, Danger.Some)", refuges)
        self.assertIn("Building_AnimalBurrow.HasPendingGroupWork(pawn)", refuges)
        self.assertIn("expansion.ExpandGroup(pawn, plannedGroup)", refuges)
        self.assertIn("burrow.EstablishOwnership(pawn, plannedGroup, IsGroupWork, familyOnly)", refuges)

    def test_reservations_consume_capacity_until_job_finishes(self):
        own = read("Flee/AnimalBurrowOwnership.cs")
        self.assertIn("occupied + reservedBodyCapacity - ownReservation", own)
        self.assertIn("reservedBodyCapacity += size", own)
        self.assertIn("reservedBodyCapacity - size", own)
        refuges = read("Flee/AnimalRefuges.cs")
        entry = refuges.split("class JobDriver_EnterAnimalBurrow", 1)[1].split(
            "class JobDriver_AnimalTreeRefuge", 1)[0]
        self.assertIn("burrow.ReserveEntry(pawn, Voluntary)", entry)
        self.assertIn("?.ReleaseEntry(pawn)", entry)
        self.assertIn("!burrow.EntryReservedBy(pawn)", entry)
        self.assertNotIn("!burrow.Accepts(pawn)", entry)
        self.assertIn("burrow.TryAcceptThing(pawn)", entry)

    def test_mothers_feed_only_their_own_young_and_share_group_den(self):
        own = read("Flee/AnimalBurrowOwnership.cs")
        self.assertIn("mother.TryGetComp<CompAnimalStrategyState>()?.familyBurrow == this", own)
        self.assertIn("InfantOf(infant, mother)", own)
        burrow = read("Flee/AnimalBurrow.cs")
        self.assertIn("if (groupRace != null) return CanUseGroupFamily(mother);", burrow)
        self.assertIn("!InfantOf(baby, carrier)", burrow)
        self.assertIn("InfantOf(infant, mother) && Contains(infant) && IsNursingAtEntrance(mother)", burrow)

    def test_no_periodic_ownership_or_reservation_sweep(self):
        own = read("Flee/AnimalBurrowOwnership.cs")
        self.assertNotIn("override void Tick(", own)
        burrow = read("Flee/AnimalBurrow.cs")
        tick = burrow.split("protected override void Tick()", 1)[1].split(
            "public override void EjectContents()", 1)[0]
        self.assertNotIn("PruneEntryReservations(", tick)
        self.assertNotIn("ExpandGroup(", tick)
        self.assertNotIn("CurrentOwner", tick)
        self.assertIn('Scribe_Collections.Look(ref groupOwners, "burrowGroup"', own)
        self.assertIn('Scribe_Collections.Look(ref entryReservations, "burrowEntryReservations"', own)


if __name__ == "__main__":
    unittest.main()
