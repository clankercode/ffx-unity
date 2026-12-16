// FFXU (lane B449 review, auto-sale-marks): the remembered list's rule. A kind is on it while the player marks gear for
// sale; one piece of it unmarked, or made a favourite, takes it off.
#nullable enable
using System;
using FFXU.Runtime;
using FFXU.Runtime.EquipmentMarks;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class AutoSaleMarksTests
    {
        [Test]
        public void UnmarkingAnyPieceOfAKindOrMakingItAFavouriteTakesTheKindOffTheList()
        {
            var store = Store();
            store.SetSaveIdentity("dev-9");
            store.SetMark(At(1, Sword), EquipmentMark.ForSale);
            store.SetMark(At(2, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True);

            // One of the two is unmarked: the player has said that not everything like this is for sale.
            store.SetMark(At(2, Sword), EquipmentMark.None);
            Assert.That(store.IsRemembered(Sword), Is.False, "unmarked: off the list, while slot 1 is still marked");
            Assert.That(store.GetMarkBySlot(1), Is.EqualTo(EquipmentMark.ForSale), "the other piece keeps its own mark");
            Assert.That(store.GetMarkBySlot(2), Is.EqualTo(EquipmentMark.None));

            // Marked for sale again: back on. Made a favourite: off again, the other piece notwithstanding.
            store.SetMark(At(2, Sword), EquipmentMark.ForSale);
            Assert.That(store.IsRemembered(Sword), Is.True);
            store.SetMark(At(2, Sword), EquipmentMark.Favourite);
            Assert.That(store.IsRemembered(Sword), Is.False, "a favourite is never sold again");
            Assert.That(store.GetMarkBySlot(2), Is.EqualTo(EquipmentMark.Favourite));

            // The list as it is written says the same.
            var again = Store();
            again.SetSaveIdentity("dev-9");
            Assert.That(again.IsRemembered(Sword), Is.False);
            Assert.That(again.GetMarkBySlot(1), Is.EqualTo(EquipmentMark.ForSale));
        }
    }
}
