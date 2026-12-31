// FFXU (lane mp-duel-records): duels, the save block: a team out of a save, both teams in one block, and the player's own save
// back byte for byte. The saves are made up here.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class PvpApplyTests
    {
        private const byte W = PvpSave.KindWeapon, A = PvpSave.KindArmour;
        private static readonly byte[] PicksA = { 0, 2, 4 }, PicksB = { 1, 3, 5 };

        internal static void Put(byte[] save, int slot, byte[] piece) => piece.CopyTo(save, PvpSave.GearAt(slot));
        private static byte[] At(byte[] save, int slot) => PvpSave.GearOf(save, slot).ToArray();
        private static bool Hidden(byte[] save, int slot) => (At(save, slot)[PvpSave.GearFlags] & PvpSave.Hidden) != 0;
        private static byte Worn(byte[] save, int chr, int which) => PvpSave.PlyOf(save, chr)[which];

        /// <summary>A save of seven characters. Character c wears the weapon in slot c and the armour in slot 10 + c, and has a
        /// second weapon in slot 20 + c.</summary>
        internal static byte[] Save(int seed = 1)
        {
            var save = new byte[PvpSave.Size];
            new Random(seed).NextBytes(save);
            for (int slot = 0; slot < PvpSave.GearSlots; slot++) Put(save, slot, new byte[OpponentRecord.GearBytes]);
            for (byte c = 0; c < 7; c++)
            {
                Put(save, c, PvpSamples.Piece(c, W, seed));
                Put(save, 10 + c, PvpSamples.Piece(c, A, seed));
                Put(save, 20 + c, PvpSamples.Piece(c, W, seed + 1));
                int ply = PvpSave.PlyAt(c);
                PvpSave.PutU32(save, ply + PvpSave.BaseHp, 500);
                PvpSave.PutU32(save, ply + PvpSave.BaseMp, 10);
                PvpSave.PutU32(save, ply + PvpSave.Hp, 2000);
                PvpSave.PutU32(save, ply + PvpSave.Mp, 5);
                for (int i = 0; i < 8; i++) save[ply + PvpSave.StatsBase + i] = 10;
                save[ply + PvpSave.JoinFlags] = 0x11;
                save[ply + PvpSave.WeaponWorn] = c;
                save[ply + PvpSave.ArmourWorn] = (byte)(10 + c);
                save[ply + PvpSave.LevelsAvailable] = 20;
                save[ply + PvpSave.LevelsSpent] = 60;
            }
            for (int i = 0; i < 3; i++) save[PvpSave.Front + i] = (byte)i;
            for (int i = 0; i < 17; i++) save[PvpSave.Reserve + i] = i < 4 ? (byte)(3 + i) : PvpSave.Nobody;
            return save;
        }

        internal static GridSums Sums(byte chr) => new GridSums(40, 20, Enumerable.Repeat((byte)33, 8).ToArray());
        internal static GearAbility? NoAbility(ushort id) => null;
        internal static OpponentTeam Team(byte[] save, byte[] picks, int bracket = 50) => PvpSave.Team(save, picks, bracket, Sums, NoAbility);

        private static OpponentBlock Block(OpponentTeam a, OpponentTeam b) => new OpponentBlock
            { Bracket = 50, DuelId = PvpSamples.Duel, TeamA = a.Characters, SumsA = a.Records.Select(r => r.Sums).ToArray(), TeamB = b };

        private static DuelField Field(byte[] saveA, byte[] picksA, OpponentTeam b)
        {
            var mine = Team(saveA, picksA);
            byte[] start = PvpStart.SaveFor(saveA, mine), before = (byte[])start.Clone();
            var field = PvpApply.Field(start, Block(mine, b), out string why);
            Assert.That(field, Is.Not.Null, why);
            Assert.That(start, Is.EqualTo(before), "the Start's own save stays as it came: bag A is hashed from it");
            return field;
        }

        // ---- a team out of a save ------------------------------------------------------------------------------------

        [TestCase(0, 2500, 110, 43)]
        [TestCase(30, 1250, 45, 22)]
        [TestCase(50, 1750, 70, 30)]
        [TestCase(70, 2250, 95, 38)]
        [TestCase(100, 2500, 110, 43)]
        public void ARecordHasTheSyncedStatsAndTheSaveStaysAsItWas(int bracket, int maxHp, int maxMp, int stat)
        {
            byte[] save = Save(), before = (byte[])save.Clone();
            var r = PvpSave.Record(save, 3, bracket, Sums(3), NoAbility);
            Assert.That(save, Is.EqualTo(before));
            Assert.That((BitConverter.ToInt32(r.PlySave, PvpSave.MaxHp), BitConverter.ToInt32(r.PlySave, PvpSave.MaxMp)), Is.EqualTo((maxHp, maxMp)));
            Assert.That((BitConverter.ToInt32(r.PlySave, PvpSave.Hp), BitConverter.ToInt32(r.PlySave, PvpSave.Mp)), Is.EqualTo((Math.Min(2000, maxHp), 5)));
            Assert.That(r.PlySave.Skip(PvpSave.StatsNow).Take(8), Is.EqualTo(Enumerable.Repeat((byte)stat, 8)));
            Assert.That(r.Sums.Same(PvpSync.Scale(Sums(3), 80, bracket)), Is.True);
            // nothing else of the character is another
            var changed = Enumerable.Range(0, r.PlySave.Length).Where(i => r.PlySave[i] != PvpSave.PlyOf(before, 3)[i]);
            Assert.That(changed, Is.All.InRange(PvpSave.Hp, PvpSave.MaxMp + 3).Or.InRange(PvpSave.StatsNow, PvpSave.StatsNow + 7));
            Assert.That(r.Weapon, Is.EqualTo(At(save, 3)));
            Assert.That(r.Armour, Is.EqualTo(At(save, 13)));
            Assert.That(r.Weapons, Is.EqualTo(new[] { At(save, 3), At(save, 23) }));
            Assert.That(r.Armours, Is.EqualTo(new[] { At(save, 13) }));
            Assert.That(r.Name, Is.EqualTo(PvpSave.NameOf(save, 3).ToArray()));
            Assert.That(r.Abilities, Is.EqualTo(PvpSave.PlyOf(save, 3).Slice(PvpSave.Abilities, 12).ToArray()));
            Assert.That(r.Playable(), Is.Null);
        }

        [Test]
        public void WhatIsWornCountsIntoTheStats()
        {
            byte[] save = Save();
            void Ability(int slot, int place, ushort id) => BitConverter.GetBytes(id).CopyTo(save, PvpSave.GearAt(slot) + PvpSave.GearAbilities + 2 * place);
            Ability(3, 0, 0x8001); Ability(3, 3, 0x00FF); Ability(13, 1, 0x8002); Ability(23, 0, 0x8001);
            var asked = new List<ushort>();
            var r = PvpSave.Record(save, 3, 0, GridSums.Zero, id => { asked.Add(id); return id == 1 ? new GearAbility(20, 1, 0) : new GearAbility(50, 0x100, 0); });
            Assert.That(asked, Is.EqualTo(new ushort[] { 1, 2 }), "the low 12 bits, the empty places not asked, and not what lies in the bag");
            Assert.That((r.PlySave[PvpSave.StatsNow], BitConverter.ToInt32(r.PlySave, PvpSave.MaxHp)), Is.EqualTo(((byte)12, 750)));
        }

        [Test]
        public void ATeamTakesTheBagTheCommandsAndSixteenPiecesOfAKind()
        {
            byte[] save = Save();
            for (int slot = 30; slot < 60; slot++) Put(save, slot, PvpSamples.Piece(1, W, slot));
            save[PvpSave.GearAt(31) + PvpSave.GearFlags] = PvpSave.Hidden;
            var team = Team(save, PicksB);
            Assert.That(team.Characters, Is.EqualTo(PicksB));
            Assert.That(team.Bag.ToBytes(), Is.EqualTo(save.Skip(0x3ECC).Take(224).Concat(save.Skip(0x40CC).Take(112))));
            Assert.That(team.Shared, Is.EqualTo(save.Skip(0x3D6C).Take(32)));
            var yuna = team.Records[0].Weapons;
            Assert.That(yuna, Is.EqualTo(new[] { 1, 21, 30 }.Concat(Enumerable.Range(32, 13)).Select(slot => At(save, slot))));
            PvpSamples.Written(team);
            save[PvpSave.PlyAt(4) + PvpSave.JoinFlags] = 0x10;
            Assert.That(PvpSave.Pool(save), Is.EqualTo(0x6F), "one who has left is no choice");
        }

        // ---- both teams in one block ---------------------------------------------------------------------------------

        [Test]
        public void TeamBTakesThePlacesOfItsCharacters()
        {
            byte[] saveA = Save(1), saveB = Save(2);
            var b = Team(saveB, PicksB);
            var field = Field(saveA, PicksA, b);
            byte[] save = field.Save;
            // the free slots of A's save are 7 to 9, 17 to 19, 27 and up: weapons worn, armours worn, the rest
            Assert.That(field.Placed.Select(p => (p.Chr, p.Kind, p.Piece, p.Slot)), Is.EqualTo(new[]
            {
                ((byte)1, W, 0, 7), ((byte)3, W, 0, 8), ((byte)5, W, 0, 9), ((byte)1, A, 0, 17), ((byte)3, A, 0, 18), ((byte)5, A, 0, 19),
                ((byte)1, W, 1, 27), ((byte)3, W, 1, 28), ((byte)5, W, 1, 29),
            }));
            Assert.That(field.LeftOut, Is.Zero);
            for (int i = 0; i < 3; i++)
            {
                var r = b.Records[i];
                Assert.That((Worn(save, r.Chr, PvpSave.WeaponWorn), Worn(save, r.Chr, PvpSave.ArmourWorn)), Is.EqualTo(((byte)(7 + i), (byte)(17 + i))));
                byte[] ply = PvpSave.PlyOf(save, r.Chr).ToArray();
                ply[PvpSave.WeaponWorn] = r.PlySave[PvpSave.WeaponWorn];
                ply[PvpSave.ArmourWorn] = r.PlySave[PvpSave.ArmourWorn];
                Assert.That(ply, Is.EqualTo(r.PlySave), "all but the two slots");
                Assert.That(PvpSave.NameOf(save, r.Chr).ToArray(), Is.EqualTo(r.Name));
                Assert.That(At(save, 7 + i), Is.EqualTo(r.Weapon));
                Assert.That(At(save, 17 + i), Is.EqualTo(r.Armour));
                Assert.That(Hidden(save, r.Chr) && Hidden(save, 10 + r.Chr) && Hidden(save, 20 + r.Chr), Is.True, "what A has for B's characters is not offered");
                Assert.That(PvpSave.Owned(save, r.Chr, W, Worn(save, r.Chr, PvpSave.WeaponWorn)), Is.EqualTo(r.Weapons));
            }
            foreach (byte c in PicksA) Assert.That(At(save, c), Is.EqualTo(At(saveA, c)), "A's own gear stays, and is offered");
            Assert.That(PvpSave.BagOf(save).Same(PvpSave.BagOf(saveA)), Is.True, "the game's one bag begins as A's");
            Assert.That(save.Skip(PvpSave.Front).Take(20), Is.EqualTo(new byte[] { 0, 2, 4, 1, 3, 5, 6 }.Concat(Enumerable.Repeat((byte)0xFF, 13))));
        }

        [Test]
        public void TheAbilityTableHasTheSyncedSumsAndEachOwnersAbilities()
        {
            byte[] saveA = Save(1), saveB = Save(2);
            var b = Team(saveB, PicksB);
            var field = Field(saveA, PicksA, b);
            Assert.That(field.AbilityTable.Keys, Is.EquivalentTo(new byte[] { 0, 1, 2, 3, 4, 5 }));
            foreach (var (chr, owner) in new[] { ((byte)2, saveA), ((byte)3, saveB) })
            {
                byte[] record = field.AbilityTable[chr];
                Assert.That((record.Length, BitConverter.ToInt32(record, 0), BitConverter.ToInt32(record, 4)), Is.EqualTo((28, 25, 12)));
                Assert.That(record.Skip(8).Take(8), Is.EqualTo(Enumerable.Repeat((byte)20, 8)));
                Assert.That(record.Skip(16), Is.EqualTo(PvpSave.PlyOf(owner, chr).Slice(PvpSave.Abilities, 12).ToArray()));
            }
        }

        [Test]
        public void AShortTeamLeavesItsPlacesEmpty()
        {
            var field = Field(Save(1), new byte[] { 4 }, Team(Save(2), new byte[] { 0, 6 }));
            Assert.That(field.Save.Skip(PvpSave.Front).Take(20), Is.EqualTo(new byte[] { 4, 0xFF, 0xFF, 0, 6, 3, 5, 1, 2 }.Concat(Enumerable.Repeat((byte)0xFF, 11))),
                "nobody of the old front line stands beside A's one");
        }

        [Test]
        public void AFullBagOfGearStillArmsEveryDuelist()
        {
            byte[] saveA = Save(1);
            for (int slot = 0; slot < PvpSave.GearSlots; slot++)
                if (saveA[PvpSave.GearAt(slot) + PvpSave.InUse] == 0) Put(saveA, slot, PvpSamples.Piece(0, A, slot));
            Put(saveA, 150, new byte[22]);
            var field = Field(saveA, PicksA, Team(Save(2), PicksB));
            // the one free slot, then what was A's for characters 1, 3 and 5
            Assert.That(field.Placed.Select(p => p.Slot), Is.EqualTo(new[] { 150, 1, 3, 5, 11, 13, 15, 21, 23 }));
            Assert.That((field.LeftOut, field.Placed.Skip(1).Any(p => Hidden(field.Save, p.Slot))), Is.EqualTo((0, false)));
            Assert.That(Hidden(field.Save, 25), Is.True);
            Assert.That(PvpSave.Owned(field.Save, 0, A, Worn(field.Save, 0, PvpSave.ArmourWorn)).Count, Is.EqualTo(16));
            Assert.That(Enumerable.Range(0, 200).Count(s => PvpSave.IsListed(PvpSave.GearOf(field.Save, s), 0, A)), Is.EqualTo(16), "A's lists end where a record's do");
        }

        [Test]
        public void WhatFindsNoRoomIsLeftOutButNeverWhatIsWorn()
        {
            byte[] saveA = Save(1);
            for (int slot = 0; slot < PvpSave.GearSlots; slot++)
                if (saveA[PvpSave.GearAt(slot) + PvpSave.Owner] % 2 == 1 || saveA[PvpSave.GearAt(slot) + PvpSave.InUse] == 0)
                    Put(saveA, slot, PvpSamples.Piece(0, W, slot));
            foreach (int slot in new[] { 50, 60, 70, 80, 90, 100, 110 }) Put(saveA, slot, new byte[22]);
            var b = Team(Save(2), PicksB);
            var field = Field(saveA, PicksA, b);
            Assert.That((field.Placed.Count, field.LeftOut), Is.EqualTo((7, 2)));
            Assert.That(field.Placed.Take(6).All(p => p.Piece == 0), Is.True);

            Put(saveA, 50, PvpSamples.Piece(0, W)); Put(saveA, 60, PvpSamples.Piece(0, W));
            var mine = Team(saveA, PicksA);
            byte[] start = PvpStart.SaveFor(saveA, mine), before = (byte[])start.Clone();
            Assert.That(PvpApply.Field(start, Block(mine, b), out string why), Is.Null);
            Assert.That(why, Does.Contain("room"));
            Assert.That(start, Is.EqualTo(before));
        }

        [Test]
        public void ASlotTeamAWearsIsNeverTaken()
        {
            byte[] saveA = Save(1);
            var mine = Team(saveA, PicksA);
            byte[] start = PvpStart.SaveFor(saveA, mine);
            start[PvpSave.GearAt(0) + PvpSave.InUse] = 0;  // looks free
            start[PvpSave.GearAt(12) + PvpSave.Owner] = 1; // looks like one of B's characters'
            var field = PvpApply.Field(start, Block(mine, Team(Save(2), PicksB)), out string why);
            Assert.That(field, Is.Not.Null, why);
            Assert.That(At(field.Save, 0), Is.EqualTo(At(start, 0)));
            Assert.That(At(field.Save, 12), Is.EqualTo(At(start, 12)));
        }

        [Test]
        public void AWrongBlockOrSaveMakesNoField()
        {
            var block = Block(Team(Save(1), PicksA), Team(Save(2), PicksB));
            foreach (byte[] save in new[] { null, new byte[0], new byte[PvpSave.Size - 1], new byte[PvpSave.Size + 1] })
                Assert.That(PvpApply.Field(save, block, out string why) == null && why.Contains("length"), Is.True);
            block.DuelId = 0;
            Assert.That(PvpApply.Field(Save(1), block, out _), Is.Null);
        }

        // ---- and the player's own save again -------------------------------------------------------------------------

        [Test]
        public void ThePlayersSaveComesBackByteForByteWhateverTheDuelDid()
        {
            foreach (int player in new[] { 1, 2 }) // the challenger's and the accepter's
            {
                byte[] live = Save(player), before = (byte[])live.Clone();
                var kept = new DuelSave(live);
                Field(Save(1), PicksA, Team(Save(2), PicksB)).Save.CopyTo(live, 0);
                // the battle spends items and pays gil, AP and drops
                new Random(3).NextBytes(live);
                byte[] seen = null;
                Assert.That(kept.Restore(live, () => { seen = (byte[])live.Clone(); live[PvpSave.PlyAt(0)] ^= 0xFF; }), Is.Null);
                Assert.That(seen, Is.EqualTo(before), "the game works out its tables from the player's own save");
                Assert.That(live, Is.EqualTo(before));
                new Random(4).NextBytes(live);
                Assert.That(kept.Restore(live, () => { live[0] ^= 1; throw new InvalidOperationException("x"); }), Is.InstanceOf<InvalidOperationException>());
                Assert.That(live, Is.EqualTo(before), "a rebuild that fails costs the player nothing");
                Assert.That(kept.Own.ToArray(), Is.EqualTo(before));
            }
            Assert.Throws<ArgumentException>(() => new DuelSave(new byte[10]));
        }

        [Test]
        public void TheSaveIsDueOnceAndOnlyWhenTheBattleRanAndIsOver()
        {
            var kept = new DuelSave(Save());
            Assert.That(new[] { 1, 0 }.Any(kept.Due), Is.False, "another battle's end, before the duel's load");
            kept.Began();
            Assert.That(new[] { 0, 0, 0x15, 1, 1, 0x16 }.Any(kept.Due), Is.False, "the load passes through 0");
            Assert.That(kept.Due(0), Is.True);
            Assert.That(new[] { 0, 1, 0 }.Any(kept.Due), Is.False);
        }

        /// <summary>A way out before the battle's end puts the save back itself. What the player does after it must not be undone when
        /// the battle's status comes to 0 later.</summary>
        [Test]
        public void ASaveThatWentBackEarlyIsNotDueAgain()
        {
            byte[] live = Save();
            var kept = new DuelSave(live);
            kept.Began();
            Assert.That(new[] { 0x15, 1 }.Any(kept.Due), Is.False);
            Assert.That(kept.Restore(live, () => { }), Is.Null);
            Assert.That(new[] { 1, 0, 0 }.Any(kept.Due), Is.False);
        }

        [Test]
        public void TheOtherGameHearsOnceOfAWayOutThatDecidedNothing()
        {
            var kept = new DuelSave(Save());
            Assert.That((kept.Leave(false, false), kept.Leave(true, true)), Is.EqualTo((false, false)), "nobody to tell, or nothing");
            Assert.That((kept.Leave(true, false), kept.Leave(true, false)), Is.EqualTo((true, false)));
        }
    }
}
