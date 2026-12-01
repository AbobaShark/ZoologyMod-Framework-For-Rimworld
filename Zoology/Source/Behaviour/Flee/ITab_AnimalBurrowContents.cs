using System.Collections.Generic;
using RimWorld;
using Verse;

namespace ZoologyMod
{
    // Vanilla cargo rows provide direct selection and information cards.
    // Natural refuges expose only the colony's living animals.
    public sealed class ITab_AnimalBurrowContents : ITab_ContentsBase
    {
        private readonly List<Thing> visibleContents = new List<Thing>();

        private Building_AnimalBurrow Burrow => SelThing as Building_AnimalBurrow;

        public ITab_AnimalBurrowContents()
        {
            labelKey = "TabTransporterContents";
            containedItemsKey = "ContainedItems";
            canRemoveThings = false;
        }

        public override bool IsVisible => Burrow?.HasKnownOccupants == true;

        public override IList<Thing> container
        {
            get
            {
                visibleContents.Clear();
                Burrow?.CopyKnownOccupants(visibleContents);
                return visibleContents;
            }
        }

        protected override void FillTab()
        {
            try
            {
                base.FillTab();
            }
            finally
            {
                visibleContents.Clear();
            }
        }
    }
}
