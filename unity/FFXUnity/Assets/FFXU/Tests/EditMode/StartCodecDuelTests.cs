// FFXU (lane mp-duel-engine): a duel's battle Start: the opponent block between the seats' extras and the two encounter bytes,
// and that no other Start has one.
using System;
using System.Linq;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    /// <summary>A duel that both agreed to, and its Start. The saves are made up (<see cref="PvpApplyTests.Save"/>).</summary>
    internal static class DuelSamples
    {
        internal const byte Rules = BattleStart.Pvp | BattleStart.ParityV1 | BattleStart.ParityV2 | BattleStart.HashNoCues;
        internal static readonly byte[] PicksA = { 4, 0, 2 }, PicksB = { 5, 1, 3 };

        internal static DuelAgreement Agreed(byte[] live, byte[] a = null, byte[] b = null) => new DuelAgreement
        {
            DuelId = PvpSamples.Duel, Challenger = PvpSamples.Sam, Accepter = PvpSamples.Mira, Bracket = 50, PicksA = a ?? PicksA, PicksB = b ?? PicksB,
            RecordsA = PvpApplyTests.Team(live, a ?? PicksA), RecordsB = PvpApplyTests.Team(PvpApplyTests.Save(2), b ?? PicksB),
        };

        internal static BattleStart Start(DuelAgreement agreed, byte[] live, byte rules = Rules, uint battle = 0x00070003)
        {
            var s = PvpStart.Make(agreed, live, battle, rules, b => { for (int i = 0; i < b.Length; i++) b[i] = (byte)(i * 5 + 1); }, out string why);
            Assert.That(s, Is.Not.Null, why);
            return s;
        }

        /// <summary>The challenger's save is <see cref="PvpApplyTests.Save"/>'s first.</summary>
        internal static BattleStart Start(byte rules = Rules) { byte[] live = PvpApplyTests.Save(1); return Start(Agreed(live), live, rules); }
    }

    public sealed class StartCodecDuelTests
    {
        private static byte[] Body(BattleStart s)
        {
            byte[] body = StartCodec.Write(s, out string why);
            Assert.That(body, Is.Not.Null, why);
            return body;
        }

        private static string Refused(byte[] body)
        {
            Assert.That(StartCodec.Read(body, out string why), Is.Null);
            Assert.That(why, Is.Not.Null.And.Not.Empty);
            return why;
        }

        private static string NotWritten(BattleStart s)
        {
            Assert.That(StartCodec.Write(s, out string why), Is.Null);
            return why;
        }

        [TestCase(0x21)]
        [TestCase(0x23)]
        [TestCase(0xA1)]
        [TestCase(0xA3)]
        public void ADuelsStartComesBackWhole(int rules)
        {
            var s = DuelSamples.Start((byte)rules);
            byte[] body = Body(s), block = PvpSamples.Written(s.Opponent);
            // from the end: the two encounter bytes, the block, the rules
            Assert.That(body.Skip(body.Length - 2), Is.EqualTo(new byte[] { 0, 0 }));
            Assert.That(body.Skip(body.Length - 2 - block.Length).Take(block.Length), Is.EqualTo(block));
            Assert.That(body[body.Length - 3 - block.Length], Is.EqualTo((byte)rules));
            var t = StartCodec.Read(body, out string why);
            Assert.That(t, Is.Not.Null, why);
            Assert.That((t.Battle, t.Label, t.Flags, t.Rules, t.A, t.B, t.FirstStrike), Is.EqualTo((s.Battle, PvpStart.StageLabel, PvpStart.Flags, (byte)rules, (byte)0, (byte)0, -1)));
            Assert.That(t.Save, Is.EqualTo(s.Save));
            Assert.That(t.Seats, Is.EqualTo(s.Seats));
            Assert.That(t.Brnd, Is.EqualTo(s.Brnd));
            Assert.That(PvpSamples.Written(t.Opponent), Is.EqualTo(block));
            Assert.That(Body(t), Is.EqualTo(body));
            Assert.That(PvpStart.Problem(t, t.Opponent, DuelSamples.Agreed(PvpApplyTests.Save(1))), Is.Null, "and it is the duel agreed to");
        }

        [Test]
        public void TheLongestTeamsFit()
        {
            byte[] a = PvpApplyTests.Save(1), b = PvpApplyTests.Save(2);
            foreach (byte[] save in new[] { a, b })
                for (int slot = 30; slot < 200; slot++)
                    PvpApplyTests.Put(save, slot, PvpSamples.Piece((byte)(slot % 7), slot / 7 % 2 == 0 ? PvpSave.KindWeapon : PvpSave.KindArmour, slot));
            var agreed = DuelSamples.Agreed(a);
            agreed.RecordsB = PvpApplyTests.Team(b, DuelSamples.PicksB);
            var s = DuelSamples.Start(agreed, a);
            byte[] body = Body(s);
            Assert.That(body.Length, Is.LessThanOrEqualTo(StartCodec.MaxBody));
            Assert.That(StartCodec.Read(body, out string why), Is.Not.Null, why);
        }

        [Test]
        public void ADuelGoesWithNoRuleThatBringsOthersIn()
        {
            foreach (byte with in new[] { BattleStart.RallyCall, BattleStart.Pursuers, BattleStart.FullParty })
            {
                var s = DuelSamples.Start();
                s.Rules |= with;
                Assert.That(NotWritten(s), Does.Contain("Full party"));
                byte[] body = Body(DuelSamples.Start());
                int rules = body.Length - 3 - PvpSamples.Written(s.Opponent).Length;
                body[rules] |= with;
                Assert.That(Refused(body), Is.Not.Empty, "0x" + with.ToString("x2"));
            }
            foreach (byte rules in new[] { BattleStart.Pvp, (byte)(BattleStart.Pvp | BattleStart.ParityV2), (byte)(BattleStart.Pvp | BattleStart.HashNoCues) })
            {
                var s = DuelSamples.Start();
                s.Rules = rules;
                Assert.That(NotWritten(s), Does.Contain("ParityV1"));
            }
        }

        [Test]
        public void TheOpponentBlockIsADuelsAlone()
        {
            var s = StartCodecTests.Sample();
            s.Opponent = DuelSamples.Start().Opponent;
            Assert.That(NotWritten(s), Does.Contain("no duel"));
            var none = DuelSamples.Start();
            none.Opponent = null;
            Assert.That(NotWritten(none), Does.Contain("no opponent block"));
            var broken = DuelSamples.Start();
            broken.Opponent.DuelId = 0;
            Assert.That(NotWritten(broken), Is.Not.Empty);
        }

        [Test]
        public void ADuelsStartCutShortOrChangedIsRefusedWithoutAnException()
        {
            byte[] body = Body(DuelSamples.Start());
            int block = PvpSamples.Written(DuelSamples.Start().Opponent).Length, from = body.Length - 3 - block;
            for (int n = from; n < body.Length; n++) if (n != from + 2) Assert.That(Refused(body.Take(n).ToArray()), Is.Not.Empty, n.ToString());
            // the rules byte is optional: with one byte behind it, it is the older layout's encounter bytes, and no duel
            var older = StartCodec.Read(body.Take(from + 2).ToArray(), out string no);
            Assert.That((older.Rules, older.A, older.Opponent), Is.EqualTo(((byte)0, DuelSamples.Rules, (OpponentBlock)null)), no);
            Assert.That(Refused(body.Concat(new byte[1]).ToArray()), Does.Contain("opponent block"));
            var random = new Random(7);
            int read = 0;
            for (int n = 0; n < 2000; n++)
            {
                byte[] b = (byte[])body.Clone();
                b[random.Next(from, b.Length)] ^= (byte)(1 << random.Next(8));
                BattleStart s = null;
                string why = null;
                Assert.DoesNotThrow(() => s = StartCodec.Read(b, out why), "round " + n);
                if (s == null) { Assert.That(why, Is.Not.Empty); continue; }
                read++;
                Assert.That(Body(s).AsSpan().SequenceEqual(b), Is.True, "what is read is written the same, round " + n); // (NUnit takes some 17 ms to compare two Starts)
            }
            Assert.That(read, Is.GreaterThan(100), "a stat or a name may be any");
        }
    }
}
