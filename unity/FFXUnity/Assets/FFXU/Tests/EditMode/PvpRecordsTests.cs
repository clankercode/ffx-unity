// FFXU (lane mp-duel-records): duels, what travels: a team's records, the opponent block, the messages, the rules byte and a
// duel's part of the hash. The bytes expected are written here by hand, apart from the codec.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>Teams and saves that are nobody's.</summary>
    internal static class PvpSamples
    {
        internal const uint Duel = 0x00070001, Sam = 7, Mira = 9;

        internal static byte[] Piece(byte owner, byte kind, int number = 0)
        {
            var g = new byte[OpponentRecord.GearBytes];
            g[0] = (byte)number;
            g[1] = 0x50;
            g[PvpSave.InUse] = 1;
            g[PvpSave.Owner] = owner;
            g[PvpSave.Kind] = kind;
            if (kind != PvpSave.KindWeapon) return g;
            g[PvpSave.Model] = (byte)(10 * owner + 1 + number % 5);
            g[PvpSave.Model + 1] = PvpSave.WeaponModelHigh;
            return g;
        }

        internal static byte[] Bytes(int count, int from) => Enumerable.Range(from, count).Select(i => (byte)i).ToArray();

        /// <summary>A character with a weapon and an armour on and more in the bag.</summary>
        internal static OpponentRecord Record(byte chr, int weapons = 2, int armours = 1)
        {
            var r = new OpponentRecord { Chr = chr, PlySave = Bytes(OpponentRecord.PlySaveBytes, chr), Abilities = Bytes(12, 60 + chr), Name = Bytes(20, 80 + chr),
                Sums = new GridSums(37 + chr, 5 + chr, Bytes(8, 10 * chr)) };
            for (int i = 0; i < weapons; i++) r.Weapons.Add(Piece(chr, PvpSave.KindWeapon, i));
            for (int i = 0; i < armours; i++) r.Armours.Add(Piece(chr, PvpSave.KindArmour, i));
            r.PlySave[PvpSave.WeaponWorn] = weapons > 0 ? (byte)(20 + chr) : PvpSave.NoGear;
            r.PlySave[PvpSave.ArmourWorn] = armours > 0 ? (byte)(40 + chr) : PvpSave.NoGear;
            if (weapons > 0) r.Weapon = (byte[])r.Weapons[0].Clone();
            if (armours > 0) r.Armour = (byte[])r.Armours[0].Clone();
            return r;
        }

        internal static PvpBag Bag(int from = 1) => PvpBag.From(Bytes(PvpBag.IdBytes, from), Bytes(PvpBag.Slots, 2 * from));

        internal static OpponentTeam Team(params byte[] characters) => new OpponentTeam
            { Records = characters.Select(c => Record(c)).ToList(), Shared = Bytes(32, 100), Bag = Bag() };

        internal static OpponentBlock Block(byte[] a, OpponentTeam b, byte bracket = 50) => new OpponentBlock
            { Bracket = bracket, DuelId = Duel, TeamA = a, SumsA = a.Select(c => new GridSums(100 + c, c, Bytes(8, c))).ToArray(), TeamB = b };

        internal static byte[] Written(OpponentTeam team) { byte[] raw = team.Write(out string why); Assert.That(raw, Is.Not.Null, why); return raw; }
        internal static byte[] Written(OpponentBlock block) { byte[] raw = block.Write(out string why); Assert.That(raw, Is.Not.Null, why); return raw; }
    }

    public sealed class PvpRecordsTests
    {
        private static byte[] ByHand(Action<BinaryWriter> write)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) write(w);
            return stream.ToArray();
        }

        private static void ByHand(BinaryWriter w, OpponentTeam team)
        {
            w.Write((byte)2);
            w.Write((byte)team.Records.Count);
            foreach (var r in team.Records)
            {
                w.Write(r.Chr); w.Write(r.PlySave); w.Write(r.Weapon); w.Write(r.Armour); w.Write(r.Abilities); w.Write(r.Name);
                w.Write(r.Sums.Hp); w.Write(r.Sums.Mp); w.Write(r.Sums.Stats);
                w.Write((byte)r.Weapons.Count); foreach (byte[] g in r.Weapons) w.Write(g);
                w.Write((byte)r.Armours.Count); foreach (byte[] g in r.Armours) w.Write(g);
            }
            w.Write(team.Shared);
            for (int i = 0; i < 112; i++) w.Write(team.Bag.Id(i));
            for (int i = 0; i < 112; i++) w.Write(team.Bag.Count(i));
        }

        [Test]
        public void ATeamHasItsLayoutAndComesBackWhole()
        {
            foreach (byte[] characters in new[] { new byte[] { 4 }, new byte[] { 6, 0 }, new byte[] { 1, 3, 6 } })
            {
                var team = PvpSamples.Team(characters);
                byte[] raw = PvpSamples.Written(team);
                Assert.That(raw, Is.EqualTo(ByHand(w => ByHand(w, team))));
                var back = OpponentTeam.Read(raw, out string why);
                Assert.That(back, Is.Not.Null, why);
                Assert.That(back.Characters, Is.EqualTo(characters));
                Assert.That(PvpSamples.Written(back), Is.EqualTo(raw));
                Assert.That((back.Bag.Id(1), back.Bag.Count(3), back.Bag.Same(team.Bag)), Is.EqualTo(((ushort)0x0403, (byte)5, true)));
            }
        }

        [Test]
        public void TheSizesAreTheProtocols()
        {
            Assert.That((OpponentRecord.MinBytes, OpponentRecord.MaxBytes, OpponentTeam.MaxBytes, PvpBag.Bytes), Is.EqualTo((243, 947, 3211, 336)));
            var most = new OpponentTeam { Records = new byte[] { 0, 1, 2 }.Select(c => PvpSamples.Record(c, 16, 16)).ToList() };
            Assert.That(PvpSamples.Written(most).Length, Is.EqualTo(OpponentTeam.MaxBytesFor(3)).And.EqualTo(OpponentTeam.MaxBytes));
            Assert.That(PvpSamples.Written(PvpSamples.Block(new byte[] { 4, 5, 6 }, most)).Length, Is.EqualTo(OpponentBlock.MaxBytes));
            var least = new OpponentTeam { Records = { PvpSamples.Record(0, 0, 0) } };
            Assert.That(PvpSamples.Written(least).Length, Is.EqualTo(2 + 243 + 32 + 336));
        }

        [Test]
        public void ATeamThatIsNotOneIsNeitherWrittenNorRead()
        {
            void Not(Action<OpponentTeam> change, string says)
            {
                var team = PvpSamples.Team(1, 3);
                change(team);
                Assert.That(team.Write(out string why), Is.Null, says);
                Assert.That(why, Does.Contain(says));
            }
            Not(t => t.Records.Clear(), "one to three");
            Not(t => t.Records.AddRange(PvpSamples.Team(0, 2).Records), "one to three");
            Not(t => t.Records[1].Chr = 1, "twice");
            Not(t => t.Records[1].Chr = 7, "cannot duel");
            Not(t => t.Shared = new byte[31], "shared");
            Not(t => t.Bag = null, "bag");
            Not(t => t.Records[0].Name = new byte[19], "length");
            Not(t => t.Records[0].Sums = new GridSums(-1, 0, new byte[8]), "sums");
            Not(t => t.Records[0].Weapons.Reverse(), "weapon worn");
            Not(t => t.Records[0].Armours.Clear(), "armour worn");
            Not(t => t.Records[0].Weapons.AddRange(Enumerable.Repeat(new byte[22], 15)), "at most 16");

            byte[] raw = PvpSamples.Written(PvpSamples.Team(1, 3));
            byte[] With(int at, byte v) { var b = (byte[])raw.Clone(); b[at] = v; return b; }
            const int sums = 2 + 1 + 148 + 22 + 22 + 12 + 20;
            foreach (var (bytes, says) in new[] { (With(0, 1), "version 1"), (With(0, 3), "version 3"), (With(1, 0), "one to three"), (With(1, 4), "one to three"),
                         (With(1, 3), "broken"), (With(1, 1), "broken"), (With(2, 3), "twice"), (With(2, 7), "cannot duel"), (With(sums + 3, 0x80), "0x7FFFFFFF"),
                         (With(sums + 7, 0x80), "0x7FFFFFFF"), (With(sums + 16, 17), "pieces"), (With(sums + 17, 99), "weapon worn"),
                         (raw.Append((byte)0).ToArray(), "broken"), (new byte[0], "empty"), (null, "empty"), (new byte[4000], "too long") })
            {
                Assert.That(OpponentTeam.Read(bytes, out string why), Is.Null, says);
                Assert.That(why, Does.Contain(says));
            }
            for (int n = 0; n < raw.Length; n++) Assert.That(OpponentTeam.Read(raw.Take(n).ToArray(), out _), Is.Null, n + " bytes");
        }

        [Test]
        public void OnlyGearTheGameCanLoadIsPlayable()
        {
            Assert.That(PvpSamples.Team(0, 5, 6).Playable(), Is.Null);
            void Not(Action<OpponentRecord> change, string says)
            {
                var r = PvpSamples.Record(3);
                change(r);
                Assert.That(r.Playable(), Does.Contain(says));
            }
            Not(r => r.PlySave[PvpSave.WeaponWorn] = PvpSave.NoGear, "no weapon");
            Not(r => r.PlySave[PvpSave.WeaponWorn] = 200, "weapon slot 200");
            Not(r => r.PlySave[PvpSave.ArmourWorn] = 254, "armour slot 254");
            Not(r => r.Weapons[1][PvpSave.InUse] = 0, "weapon 1: not in use");
            Not(r => r.Weapons[0][PvpSave.GearFlags] = 2, "hidden");
            Not(r => r.Weapons[0][PvpSave.Kind] = 1, "other kind");
            Not(r => r.Armours[0][PvpSave.Owner] = 255, "character 255's");
            Not(r => r.Weapons[0][PvpSave.Model + 1] = 0, "model");
            Not(r => r.Chr = 7, "cannot duel");
            var bare = PvpSamples.Record(3, 1, 0);
            bare.Weapon[PvpSave.GearFlags] = bare.Weapons[0][PvpSave.GearFlags] = 0x0D;
            Assert.That(bare.Playable(), Is.Null, "no armour is fine, and so are the other flags");
            // the models each character's weapons have
            foreach (var (chr, first, last) in new[] { (0, 1, 8), (1, 11, 16), (2, 21, 25), (3, 31, 36), (4, 41, 46), (5, 51, 56), (6, 61, 69) })
                for (int model = 0; model < 256; model++)
                {
                    var r = PvpSamples.Record((byte)chr, 1);
                    r.Weapons[0][PvpSave.Model] = (byte)model;
                    Assert.That(r.Playable() == null, Is.EqualTo(model >= first && model <= last), chr + ", model " + model);
                }
        }

        [Test]
        public void TheOpponentBlockHasItsLayoutWithShortTeamsToo()
        {
            foreach (var (a, b) in new[] { (new byte[] { 0, 2, 5 }, new byte[] { 1, 3, 6 }), (new byte[] { 4 }, new byte[] { 6, 1 }), (new byte[] { 3, 0 }, new byte[] { 2 }) })
                foreach (byte bracket in PvpSync.Brackets)
                {
                    var block = PvpSamples.Block(a, PvpSamples.Team(b), bracket);
                    byte[] raw = PvpSamples.Written(block);
                    Assert.That(raw, Is.EqualTo(ByHand(w =>
                    {
                        w.Write((byte)0); w.Write(bracket); w.Write(PvpSamples.Duel); w.Write((byte)a.Length); w.Write(a); w.Write((byte)0);
                        foreach (var s in block.SumsA) { w.Write(s.Hp); w.Write(s.Mp); w.Write(s.Stats); }
                        ByHand(w, block.TeamB);
                    })));
                    var back = OpponentBlock.Read(raw, out string why);
                    Assert.That(back, Is.Not.Null, why);
                    Assert.That((back.Bracket, back.DuelId), Is.EqualTo((bracket, PvpSamples.Duel)));
                    Assert.That(back.TeamA, Is.EqualTo(a));
                    Assert.That(back.TeamB.Characters, Is.EqualTo(b));
                    Assert.That(PvpSamples.Written(back), Is.EqualTo(raw));
                }
        }

        [Test]
        public void ABlockThatIsNoDuelIsRefused()
        {
            void Not(Action<OpponentBlock> change, string says)
            {
                var block = PvpSamples.Block(new byte[] { 0, 2 }, PvpSamples.Team(1));
                change(block);
                Assert.That(block.Write(out string why), Is.Null, says);
                Assert.That(why, Does.Contain(says));
            }
            Not(b => b.Mode = 1, "mode");
            foreach (byte flags in new byte[] { 1, 0x40, 0x81 }) Not(b => b.Flags = flags, "flags");
            Not(b => b.DuelId = 0, "id");
            Not(b => b.TeamA = new byte[] { 0, 1 }, "twice");
            Not(b => b.TeamA = new byte[] { 0, 7 }, "cannot duel");
            Not(b => b.SumsA = b.SumsA.Take(1).ToArray(), "sums");
            Not(b => b.TeamB = null, "team B");

            var lives = PvpSamples.Block(new byte[] { 0, 2 }, PvpSamples.Team(1));
            lives.Flags = OpponentBlock.AutoLife;
            Assert.That(OpponentBlock.Read(PvpSamples.Written(lives), out string no)?.Flags, Is.EqualTo(0x80), no);

            byte[] raw = PvpSamples.Written(PvpSamples.Block(new byte[] { 0, 2 }, PvpSamples.Team(1)));
            for (int n = 0; n < raw.Length; n++) Assert.That(OpponentBlock.Read(raw.Take(n).ToArray(), out _), Is.Null, n + " bytes");
            Assert.That(OpponentBlock.Read(raw.Concat(new byte[2]).ToArray(), out _), Is.Null, "the encounter bytes are not the block's");
            var random = new Random(5);
            for (int i = 0; i < 3000; i++)
            {
                var b = (byte[])raw.Clone();
                b[random.Next(b.Length)] ^= (byte)(1 << random.Next(8));
                var back = OpponentBlock.Read(b, out string why);
                if (back == null) Assert.That(why, Is.Not.Empty);
                else Assert.That(PvpSamples.Written(back), Is.EqualTo(b));
            }
        }

        // ---- the messages --------------------------------------------------------------------------------------------

        private static byte[] Written(DuelMessage m) { byte[] raw = DuelWire.Write(m, out string why); Assert.That(raw, Is.Not.Null, why); return raw; }

        private static readonly (DuelMessage Message, string Hex)[] Messages =
        {
            (new DuelMessage { Kind = DuelKind.Challenge, Id = 0x01020304, To = 9, Bracket = 70, Flags = DuelMessage.RecordsV2, Starter = 2, Recipe = 0x0506 }, "0104030201090000000046010206" + "05"),
            (new DuelMessage { Kind = DuelKind.Accept, Id = 5, Starter = 1, Recipe = 0x0203 }, "0205000000010302"),
            (new DuelMessage { Kind = DuelKind.Decline, Id = 5, Reason = DeclineReason.UpdateNeeded }, "030500000008"),
            (new DuelMessage { Kind = DuelKind.Pick, Id = 5, Seq = 3, Chr = PvpDraft.Pass }, "040500000003ff"),
            (new DuelMessage { Kind = DuelKind.Rematch, Id = 5 }, "0605000000"),
            (new DuelMessage { Kind = DuelKind.Ready, Id = 5 }, "0705000000"),
        };

        [Test]
        public void EveryMessageHasItsLayoutAndOneLength()
        {
            foreach (var (m, hex) in Messages)
            {
                byte[] raw = Written(m);
                Assert.That(FakeRelay.Hex(raw), Is.EqualTo(hex));
                var back = DuelWire.Read(raw, out string why);
                Assert.That(back, Is.Not.Null, why);
                Assert.That((back.Kind, back.Id, back.To, back.Mode, back.Bracket, back.Flags, back.Starter), Is.EqualTo((m.Kind, m.Id, m.To, m.Mode, m.Bracket, m.Flags, m.Starter)));
                Assert.That((back.Recipe, back.Reason, back.Seq, back.Chr), Is.EqualTo((m.Recipe, m.Reason, m.Seq, m.Chr)));
                for (int n = 0; n < raw.Length; n++) Assert.That(DuelWire.Read(raw.Take(n).ToArray(), out _), Is.Null);
                Assert.That(DuelWire.Read(raw.Append((byte)0).ToArray(), out _), Is.Null);
            }
            Assert.That(DuelWire.Write(new DuelMessage { Kind = 8, Id = 1 }, out _), Is.Null);
            Assert.That(DuelWire.Read(new byte[] { 8, 1, 0, 0, 0 }, out _), Is.Null);
        }

        [Test]
        public void RecordsCarryOnePackedTeamAndNothingElse()
        {
            var team = PvpSamples.Team(1, 3, 6);
            byte[] raw = Written(new DuelMessage { Kind = DuelKind.Records, Id = 5, Team = team });
            Assert.That((raw[0], BitConverter.ToUInt32(raw, 1), raw[5], BitConverter.ToInt32(raw, 6)), Is.EqualTo(((byte)5, 5u, (byte)3, raw.Length - 10)));
            var back = DuelWire.Read(raw, out string why);
            Assert.That(back, Is.Not.Null, why);
            Assert.That(PvpSamples.Written(back.Team), Is.EqualTo(PvpSamples.Written(team)));

            byte[] Packed(byte n, byte[] stream) => ByHand(w => { w.Write((byte)5); w.Write(5u); w.Write(n); w.Write(stream.Length); w.Write(stream); });
            byte[] good = ModDeflate.Deflate(PvpSamples.Written(team));
            Assert.That(DuelWire.Read(Packed(3, good), out _), Is.Not.Null);
            foreach (var (bytes, what) in new[] { (Packed(2, good), "two said, three there"), (Packed(0, good), "nobody"), (Packed(4, good), "four"),
                         (Packed(3, ModDeflate.Deflate(PvpSamples.Written(PvpSamples.Team(1, 3)))), "three said, two there"),
                         (Packed(3, good.Append((byte)0).ToArray()), "a byte behind the stream"), (Packed(3, good.Take(good.Length - 1).ToArray()), "a stream cut short"),
                         (Packed(3, ModDeflate.Deflate(new byte[1 << 20])), "a bomb"), (Packed(3, new byte[4097]), "too long"), (Packed(3, new byte[0]), "nothing") })
                Assert.That(DuelWire.Read(bytes, out _), Is.Null, what);
            Assert.That(DuelWire.Write(new DuelMessage { Kind = DuelKind.Records, Id = 5 }, out _), Is.Null);
        }

        [Test]
        public void NoiseIsRefusedWithoutAnException()
        {
            var random = new Random(9);
            var seeds = Messages.Select(m => Written(m.Message)).Append(Written(new DuelMessage { Kind = DuelKind.Records, Id = 5, Team = PvpSamples.Team(1) })).ToArray();
            for (int i = 0; i < 4000; i++)
            {
                var b = i % 2 == 0 ? (byte[])seeds[random.Next(seeds.Length)].Clone() : new byte[random.Next(1, 80)];
                if (i % 2 == 0) b[random.Next(b.Length)] = (byte)random.Next(256);
                else { random.NextBytes(b); b[0] = (byte)random.Next(9); }
                string why = null;
                DuelMessage m = null;
                Assert.DoesNotThrow(() => m = DuelWire.Read(b, out why));
                if (m == null) Assert.That(why, Is.Not.Empty);
            }
        }

        // ---- the rules and the hash ----------------------------------------------------------------------------------

        [Test]
        public void ADuelsRulesNeedParityAndGoWithNoPlan()
        {
            for (int rules = 0; rules < 256; rules++)
                Assert.That(PvpRules.Problem((byte)rules) != null, Is.EqualTo((rules & 0x20) != 0 && (rules & 0x1C) != 0), rules.ToString());
            Assert.That(PvpRules.For(0x46, 0x46, false), Is.EqualTo(0x23));
            Assert.That(PvpRules.For(0x46, 0x42, false), Is.EqualTo(0x21));
            Assert.That(PvpRules.For(0x42, 0x46, true), Is.EqualTo(0xA1));
            Assert.That(PvpRules.For(0x46, 0x44, false), Is.EqualTo(0x20), "the second parity rule says nothing without the first");
        }

        [Test]
        public void ADuelsHashGoesOnFromTheBattlesOverStatsBagsAndForfeit()
        {
            var actors = new byte[PvpHash.Actors * PvpHash.ActorBytes];
            for (int i = 0; i < actors.Length; i++) actors[i] = (byte)(i * 7);
            for (int i = 0; i < PvpHash.Actors; i++) actors[i * 0xF90 + 0xDD2] = (byte)(i == 1 ? 1 : i == 30 ? 0x80 : 0);
            byte[] live = PvpHash.LiveStats(actors);
            Assert.That(live, Is.EqualTo(actors.Skip(0xF90 + 0x5A8).Take(8).Concat(actors.Skip(30 * 0xF90 + 0x5A8).Take(8))));
            PvpBag a = PvpSamples.Bag(1), b = PvpSamples.Bag(9);
            byte[] tail = PvpHash.Tail(a, b, PvpTeam.None);
            Assert.That(tail, Is.EqualTo(a.ToBytes().Concat(b.ToBytes()).Append((byte)3)));
            Assert.That(tail.Length, Is.EqualTo(336 + 336 + 1).And.EqualTo(PvpHash.TailBytes));
            uint by = 0x12345678;
            foreach (byte x in live.Concat(tail)) by = unchecked((by ^ x) * 16777619);
            Assert.That(PvpHash.Extend(0x12345678, live, a, b, PvpTeam.None), Is.EqualTo(by));
            Assert.That(new[] { PvpTeam.A, PvpTeam.B, PvpTeam.None }.Select(t => PvpHash.Extend(1, live, a, b, t)).Distinct().Count(), Is.EqualTo(3));
            Assert.That(PvpHash.Extend(1, live, b, a, PvpTeam.None), Is.Not.EqualTo(PvpHash.Extend(1, live, a, b, PvpTeam.None)), "A's bag comes first");
            Assert.Throws<ArgumentException>(() => PvpHash.LiveStats(new byte[100]));
            Assert.Throws<ArgumentException>(() => PvpHash.Extend(1, new byte[7], a, b, PvpTeam.None));
        }
    }
}
