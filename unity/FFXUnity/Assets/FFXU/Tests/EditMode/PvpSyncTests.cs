// FFXU (lane mp-duel-records): duels, the level sync, the teams, the draft and the results, with numbers worked out by hand.
// The published vectors are checked in PvpVectorsTests.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Modding.Net;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class PvpSyncTests
    {
        private static byte[] Eight(byte v) => Enumerable.Repeat(v, 8).ToArray();
        private static readonly BaseStats Base = new BaseStats(500, 10, Eight(10));
        private static GearEffects Gear(params (int Percent, int Mask, int Flags)[] all) =>
            new GearEffects(all.Select(a => new GearAbility((byte)a.Percent, (ushort)a.Mask, (ushort)a.Flags)));

        // 80 levels, a grid of 40 HP points, 20 MP points and 33 of each stat
        [TestCase(0, 40, 20, 33)]
        [TestCase(30, 15, 7, 12)]
        [TestCase(50, 25, 12, 20)]
        [TestCase(70, 35, 17, 28)]
        [TestCase(100, 40, 20, 33)]
        public void EveryBracketCutsTheGridsPointsAndRoundsDown(int bracket, int hp, int mp, int stat)
        {
            Assert.That(PvpSync.Brackets, Does.Contain((byte)bracket));
            var kept = PvpSync.Scale(new GridSums(40, 20, Eight(33)), 80, bracket);
            Assert.That((kept.Hp, kept.Mp), Is.EqualTo((hp, mp)));
            Assert.That(kept.Stats, Is.EqualTo(Eight((byte)stat)));
            var s = PvpSync.Sync(Base, new GridSums(40, 20, Eight(33)), 80, bracket, GearEffects.None, 9999, 1);
            Assert.That((s.MaxHp, s.MaxMp, s.Hp, s.Mp), Is.EqualTo(((uint)(500 + 50 * hp), (uint)(10 + 5 * mp), (uint)(500 + 50 * hp), 1u)));
            Assert.That(s.Stats, Is.EqualTo(Eight((byte)(10 + stat))));
        }

        [Test]
        public void TheBracketsAreTheFiveAChallengeOffers()
        {
            Assert.That(PvpSync.Brackets, Is.EqualTo(new byte[] { 0, 30, 50, 70, 100 }));
            Assert.That(PvpSync.Brackets, Does.Contain(PvpSync.DefaultBracket));
        }

        [Test]
        public void ACharacterAtOrUnderTheBracketIsNotChanged()
        {
            var grid = new GridSums(41, 13, Eight(77));
            foreach (int bracket in PvpSync.Brackets.Select(b => (int)b).Where(b => b > 0))
            {
                Assert.That(PvpSync.Scale(grid, bracket, bracket).Same(grid), Is.True);
                Assert.That(PvpSync.Scale(grid, bracket - 1, bracket).Same(grid), Is.True);
                Assert.That(PvpSync.Scale(grid, 0, bracket).Same(grid), Is.True, "no level at all divides nothing");
                Assert.That(PvpSync.Scale(grid, bracket + 1, bracket).Same(grid), Is.False);
            }
            Assert.That(PvpSync.TotalLevels(200, 101), Is.EqualTo(301), "more than a byte holds");
            Assert.That(PvpSync.Scale(new GridSums(int.MaxValue, 0, Eight(255)), 510, 100).Hp, Is.EqualTo((int)(int.MaxValue * 100L / 510)));
        }

        [Test]
        public void PercentsAddUpAndAreAppliedOnceAndTheDivisionComesFirst()
        {
            var ten = new GridSums(0, 0, new byte[8]);
            // 10 + 20 + 5 = 35%: 10 * 35 / 100 = 3. One after the other would give 10 + 1 + 2 + 0
            var s = PvpSync.Derive(Base, ten, Gear((10, 1, 0), (20, 1, 0), (5, 1, 0)), 1, 1);
            Assert.That(s.Stats[(int)PvpStat.Strength], Is.EqualTo(13));
            Assert.That(PvpSync.Derive(Base, ten, Gear((9, 2, 0)), 1, 1).Stats[(int)PvpStat.Defence], Is.EqualTo(10), "9% of 10 is nothing");
            var both = PvpSync.Derive(Base, ten, Gear((10, 0x300, 0)), 1, 1);
            Assert.That((both.MaxHp, both.MaxMp), Is.EqualTo((550u, 11u)));
        }

        [Test]
        public void TheLimitsAreTheGames()
        {
            var much = new BaseStats(200000, 20000, Eight(255));
            var none = new BaseStats(0, 0, new byte[8]);
            var full = new GridSums(1000, 1000, Eight(255));
            var plain = PvpSync.Derive(much, full, GearEffects.None, uint.MaxValue, uint.MaxValue);
            Assert.That((plain.MaxHp, plain.MaxMp, plain.Hp, plain.Mp), Is.EqualTo((9999u, 999u, 9999u, 999u)));
            Assert.That(plain.Stats, Is.EqualTo(Eight(255)));
            var broken = PvpSync.Derive(much, full, Gear((0, 0, GearEffects.BreakHp), (0, 0, GearEffects.BreakMp)), 5, 6);
            Assert.That((broken.MaxHp, broken.MaxMp, broken.Hp, broken.Mp), Is.EqualTo((99999u, 9999u, 5u, 6u)));
            var least = PvpSync.Derive(none, GridSums.Zero, GearEffects.None, 7, 7);
            Assert.That((least.MaxHp, least.Hp), Is.EqualTo((0u, 0u)));
            Assert.That(least.Stats, Is.EqualTo(new byte[] { 1, 1, 1, 1, 1, 1, 0, 1 }), "only evasion can be 0");
        }

        [Test]
        public void TheGridCountsOnlyWhatTheCharacterLit()
        {
            var grid = new byte[PvpSync.GridBytes];
            void Node(int i, byte kind, byte bits) { grid[2 * i] = kind; grid[2 * i + 1] = bits; }
            Node(0, 1, 0x01); Node(1, 1, 0x03); Node(2, 2, 0x01); Node(3, 3, 0x40); Node(4, 9, 0x7F); Node(0x3FF, 2, 0x01);
            NodeKind? Kinds(byte k) => k == 1 ? new NodeKind(0x001, 4) : k == 2 ? new NodeKind(0x300, 2) : k == 3 ? new NodeKind(0x0C0, 3) : (NodeKind?)null;
            var tidus = PvpSync.Sums(grid, 0, Kinds);
            Assert.That((tidus.Hp, tidus.Mp, tidus.Stats[0]), Is.EqualTo((4, 4, (byte)8)));
            Assert.That(PvpSync.Sums(grid, 1, Kinds).Stats[0], Is.EqualTo(4));
            Assert.That(PvpSync.Sums(grid, 6, Kinds).Stats, Is.EqualTo(new byte[] { 0, 0, 0, 0, 0, 0, 3, 3 }));
            for (int i = 0; i < PvpSync.GridNodes; i++) Node(i, 1, 0x01);
            Assert.That(PvpSync.Sums(grid, 0, Kinds).Stats[0], Is.EqualTo(255), "a stat stops at 255");
            Assert.Throws<ArgumentOutOfRangeException>(() => PvpSync.Sums(grid, 7, Kinds));
        }

        // ---- teams and results ---------------------------------------------------------------------------------------

        private static readonly PvpTeams Teams = new PvpTeams(new byte[] { 0, 2, 5 }, new byte[] { 1, 3, 6 });
        private static PvpActor Up(int slot) => new PvpActor(slot, true, true, 100, false, false);
        private static PvpActor Down(int slot) => new PvpActor(slot, true, true, 0, true, false);
        private static PvpActor Fled(int slot) => new PvpActor(slot, false, true, 100, false, false, true);

        [Test]
        public void AnActorFightsForTheTeamThatPickedIt()
        {
            foreach (var (actor, team) in new[] { (0, PvpTeam.A), (5, PvpTeam.A), (1, PvpTeam.B), (6, PvpTeam.B), (4, PvpTeam.None), (7, PvpTeam.None),
                         (0x13, PvpTeam.None), (0x14, PvpTeam.Placeholder), (0x1B, PvpTeam.Placeholder), (0x1C, PvpTeam.None), (-1, PvpTeam.None), (256, PvpTeam.None) })
                Assert.That(Teams.TeamOf(actor), Is.EqualTo(team), actor.ToString());
            Assert.That(Enumerable.Range(-1, 8).Select(PvpTeams.TeamOfPartySlot), Is.EqualTo(new[]
                { PvpTeam.None, PvpTeam.A, PvpTeam.A, PvpTeam.A, PvpTeam.B, PvpTeam.B, PvpTeam.B, PvpTeam.None }));
            foreach (var (a, b) in new[] { (new byte[0], new byte[] { 1 }), (new byte[] { 1 }, new byte[0]), (new byte[] { 0, 1 }, new byte[] { 1 }),
                         (new byte[] { 7 }, new byte[] { 1 }), (new byte[] { 0, 1, 2, 3 }, new byte[] { 4 }) })
                Assert.Throws<ArgumentException>(() => new PvpTeams(a, b));
            Assert.That(PvpTeams.Problem(new byte[] { 0 }, new byte[] { 1 }), Is.Null, "a team may be short");
        }

        [Test]
        public void EachSideAimsAtTheOther()
        {
            var actors = new[] { Up(0), Up(2), Down(5), Up(1), Up(3), Up(6), Up(0x14) };
            Assert.That(Teams.SideMasks(0, actors), Is.EqualTo((0b101u, 0b1001010u)));
            Assert.That(Teams.SideMasks(3, actors), Is.EqualTo((0b1001010u, 0b101u)));
            Assert.That(Teams.SideMasks(0x14, actors), Is.EqualTo((0u, 0u)));
        }

        [Test]
        public void ADuelEndsAsItsActorsStand()
        {
            Assert.That(Teams.Result(new[] { Up(0), Up(1), Up(0x14) }), Is.EqualTo(PvpResult.None));
            Assert.That(Teams.Result(new[] { Up(0), Down(1), Up(0x14) }), Is.EqualTo(PvpResult.AWins), "the stage's monster counts for nobody");
            Assert.That(Teams.Result(new[] { Up(0), new PvpActor(1, true, true, 100, false, true) }), Is.EqualTo(PvpResult.AWins), "a stoned actor is out");
            Assert.That(Teams.Result(new[] { Down(0), Up(1) }), Is.EqualTo(PvpResult.BWins));
            Assert.That(Teams.Result(new[] { Down(0), Down(1) }), Is.EqualTo(PvpResult.Draw));
            Assert.That(Teams.Result(new[] { Up(0), Down(1) }, PvpTeam.A), Is.EqualTo(PvpResult.AForfeits), "a forfeit comes first");
            Assert.That(Teams.Result(new[] { Up(0), Up(2), Fled(3) }), Is.EqualTo(PvpResult.BForfeits));
            var all = new[] { Fled(0), Fled(2), Fled(1), Fled(3) };
            Assert.That(new[] { -1, 2, 3, 0x14 }.Select(by => Teams.Result(all, fleeBy: by)),
                Is.EqualTo(new[] { PvpResult.Draw, PvpResult.AForfeits, PvpResult.BForfeits, PvpResult.Draw }));
            Assert.That(((PvpResult[])Enum.GetValues(typeof(PvpResult))).Select(PvpTeams.Winner),
                Is.EqualTo(new[] { PvpTeam.None, PvpTeam.A, PvpTeam.B, PvpTeam.None, PvpTeam.B, PvpTeam.A }));
            Assert.That(((PvpResult[])Enum.GetValues(typeof(PvpResult))).Select(PvpTeams.EndStatus), Is.EqualTo(new[] { 0, 2, 2, 2, 2, 2 }));
        }

        [Test]
        public void TheDraftGoesABBAABAndAPickIsGoneForBoth()
        {
            var d = new PvpDraft();
            Assert.That(PvpDraft.Order, Is.EqualTo(new[] { PvpTeam.A, PvpTeam.B, PvpTeam.B, PvpTeam.A, PvpTeam.A, PvpTeam.B }));
            Assert.That(d.Apply(PvpTeam.B, 0, 1), Is.EqualTo(PickVerdict.NotYourTurn));
            Assert.That(d.Apply(PvpTeam.A, 1, 1), Is.EqualTo(PickVerdict.WrongSeq));
            Assert.That(d.Apply(PvpTeam.A, 0, 7), Is.EqualTo(PickVerdict.BadCharacter));
            Assert.That(d.Apply(PvpTeam.A, 0, 4), Is.EqualTo(PickVerdict.Accepted));
            Assert.That(d.Apply(PvpTeam.B, 1, 4), Is.EqualTo(PickVerdict.Struck));
            Assert.That((d.Seq, d.Turn, d.CanPick(0x7F, 4), d.CanPick(0x01, 1), d.CanPick(0x7F, 1)), Is.EqualTo((1, PvpTeam.B, false, false, true)));
            Assert.That(d.HasChoice(1 << 4), Is.False);
            Assert.That(d.AutoPick(0x7F, new byte[] { 4, 0xFF, 6 }), Is.EqualTo(6), "the front line first");
            Assert.That(d.AutoPick(0x18, new byte[] { 4, 0xFF, 6 }), Is.EqualTo(3), "then the lowest they have");
            Assert.That(d.AutoPick(0x10, new byte[] { 4, 0xFF, 6 }), Is.EqualTo(PvpDraft.Pass));
            foreach (var (team, chr) in new[] { (PvpTeam.B, (byte)1), (PvpTeam.B, PvpDraft.Pass), (PvpTeam.A, (byte)0), (PvpTeam.A, (byte)2), (PvpTeam.B, PvpDraft.Pass) })
                Assert.That(d.Apply(team, d.Seq, chr), Is.EqualTo(PickVerdict.Accepted));
            Assert.That((d.Done, d.Failed, d.Turn, d.Apply(PvpTeam.A, 6, 3)), Is.EqualTo((true, false, PvpTeam.None, PickVerdict.Done)));
            Assert.That(d.PicksA, Is.EqualTo(new byte[] { 4, 0, 2 }));
            Assert.That(d.PicksB, Is.EqualTo(new byte[] { 1 }));
        }

        [Test]
        public void ADraftThatLeavesATeamWithNobodyFailed()
        {
            var d = new PvpDraft();
            byte next = 0;
            while (!d.Done) d.Apply(d.Turn, d.Seq, d.Turn == PvpTeam.A ? next++ : PvpDraft.Pass);
            Assert.That(d.Failed, Is.True);
        }
    }
}
