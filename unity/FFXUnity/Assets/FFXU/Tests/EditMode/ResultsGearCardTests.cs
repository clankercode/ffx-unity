using System.Collections.Generic;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B182: the results screen's card for a piece of gear won, read from the native records
    /// (<c>ffxu_battle_end_gear</c>, 24 bytes each since lane B360:
    /// the 20 of the card and the <c>u32</c> sell price of the row). Made-up ids, names and values only.
    /// </summary>
    public sealed class ResultsGearCardTests
    {
        private static void Put(byte[] b, int index, ushort id, ushort name, byte chr, bool armor, byte formula, byte power,
            byte crit, byte slots, params ushort[] abilities)
        {
            int o = index * WonGearCard.RecordBytes;
            b[o] = (byte)id; b[o + 1] = (byte)(id >> 8);
            b[o + 2] = (byte)name; b[o + 3] = (byte)(name >> 8);
            b[o + 4] = chr; b[o + 5] = armor ? (byte)1 : (byte)0;
            b[o + 6] = formula; b[o + 7] = power; b[o + 8] = crit; b[o + 9] = slots;
            for (int i = 0; i < 4; i++)
            {
                ushort a = i < abilities.Length ? abilities[i] : (ushort)0xff;
                b[o + 10 + 2 * i] = (byte)a; b[o + 11 + 2 * i] = (byte)(a >> 8);
            }
        }

        private static string Name(int id) => "Ability " + (id & 0xfff).ToString("x");

        [Test]
        public void AWonWeaponShowsItsOwnerStatsAndAbilitiesInSlotOrder()
        {
            var b = new byte[WonGearCard.RecordBytes * 6];
            Put(b, 0, 0x7000, 0x123, 4, false, 1, 16, 3, 2, 0x801e, 0xff);
            Put(b, 1, 0x7001, 0x200, 2, true, 0, 0, 0, 4, 0x8001, 0x8002, 0xff, 0xff);
            Assert.That(WonGearCard.Find(b, 2, 0x7001), Is.EqualTo(1));
            Assert.That(WonGearCard.Find(b, 2, 0x7005), Is.EqualTo(-1), "a piece not in the records has no card");
            Assert.That(WonGearCard.Find(b, 1, 0x7001), Is.EqualTo(-1), "only the records written count");

            var w = WonGearCard.Read(b, 0);
            Assert.That(WonGearCard.KindLine(in w, "Wakka"), Is.EqualTo("Weapon · for Wakka"));
            Assert.That(WonGearCard.StatsLine(in w), Is.EqualTo("Power 16 · Crit +3%"));
            Assert.That(WonGearCard.FormulaLine(in w), Is.Empty, "the usual formula says nothing");
            var lines = new List<string>();
            WonGearCard.AbilityLines(in w, Name, lines);
            Assert.That(lines, Is.EqualTo(new[] { "Ability 1e", "· empty slot" }), "two slots: one ability, one empty");

            var a = WonGearCard.Read(b, 1);
            Assert.That(WonGearCard.KindLine(in a, ""), Is.EqualTo("Armour"));
            Assert.That(WonGearCard.StatsLine(in a), Is.Empty, "armour without a crit bonus has no stats line");
            WonGearCard.AbilityLines(in a, Name, lines);
            Assert.That(lines, Is.EqualTo(new[] { "Ability 1", "Ability 2", "· empty slot", "· empty slot" }));
        }

        [Test]
        public void AnUnusualFormulaIsSaidAndAPieceWithoutSlotsSaysSo()
        {
            var b = new byte[WonGearCard.RecordBytes];
            Put(b, 0, 0x7000, 1, 0, false, 2, 20, 5, 0);
            var r = WonGearCard.Read(b, 0);
            Assert.That(WonGearCard.FormulaLine(in r), Is.EqualTo("Ignores defence"));
            var lines = new List<string>();
            WonGearCard.AbilityLines(in r, Name, lines);
            Assert.That(lines, Is.EqualTo(new[] { "No ability slots" }));
            // an ability beyond the slot count still shows (the record wins over the count)
            Put(b, 0, 0x7000, 1, 0, false, 1, 20, 5, 0, 0xff, 0x8010);
            r = WonGearCard.Read(b, 0);
            WonGearCard.AbilityLines(in r, Name, lines);
            Assert.That(lines, Is.EqualTo(new[] { "· empty slot", "Ability 10" }));
        }

        [Test]
        public void SameDetectsEveryFieldChangeAndGuardsNullBuffers()
        {
            Assert.That(WonGearCard.Find(null, 1, 0x7000), Is.EqualTo(-1));
            var b = new byte[WonGearCard.RecordBytes];
            Put(b, 0, 0x7000, 10, 0, false, 1, 16, 3, 2, 0x8001, 0xff);
            Assert.That(WonGearCard.Find(b, 0, 0x7000), Is.EqualTo(-1));
            var baseRec = WonGearCard.Read(b, 0);
            Assert.That(WonGearCard.Same(in baseRec, in baseRec), Is.True);
            Assert.That(WonGearCard.KindLine(in baseRec, null), Is.EqualTo("Weapon"));

            // Swapping a piece in exchange keeps the same slot id (0x7000), slots and abilities,
            // while changing name, owner, kind, power, crit or formula: Same must report false.
            var diff = baseRec; diff.Name = 11; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Character = 1; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Armor = true; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Formula = 2; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Power = 20; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Crit = 6; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Slots = 3; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Ability1 = 0x8002; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);
            diff = baseRec; diff.Sell = 125; Assert.That(WonGearCard.Same(in baseRec, in diff), Is.False);

            // Lane B360: the price is the record's last word; a record without it says the piece cannot be sold
            var priced = new byte[WonGearCard.RecordBytes * 2];
            Put(priced, 0, 0x7000, 10, 0, false, 1, 16, 3, 2, 0x8001, 0xff);
            Put(priced, 1, 0x7001, 11, 0, false, 1, 16, 3, 2, 0x8001, 0xff);
            priced[20] = 0x39; priced[21] = 0x30;
            priced[24 + 20] = 0xff; priced[24 + 21] = 0xff; priced[24 + 22] = 0xff; priced[24 + 23] = 0xff;
            var first = WonGearCard.Read(priced, 0);
            var second = WonGearCard.Read(priced, 1);
            Assert.That((first.Sell, first.SellKnown), Is.EqualTo((12_345u, true)), "little-endian, the last four bytes");
            Assert.That((second.Sell, second.SellKnown), Is.EqualTo((WonGearCard.SellUnknown, false)));
            Assert.That(second.Ability0, Is.EqualTo(0x8001), "the record after a priced one still reads whole");
            Assert.That(SellValue.RowText(in first), Is.EqualTo("12k G"), "from 10,000 the row writes thousands");
            Assert.That(SellValue.CardText(in first), Is.EqualTo("Sells for 12,345 G"), "the card writes the price whole");
            Assert.That(SellValue.RowText(in second), Is.Empty);
            Assert.That(baseRec.SellKnown, Is.True, "a record without a price word is a piece that cannot be sold");
        }
    }
}
