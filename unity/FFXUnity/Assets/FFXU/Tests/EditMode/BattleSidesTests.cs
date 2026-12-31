// FFXU (lane mp-duel-battle-ui): who is a foe, in an ordinary battle and in a duel, and from when to when a duel is one.
#nullable enable
using System;
using System.Reflection;
using System.Runtime.InteropServices;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class BattleSidesTests
    {
        private const uint Loads = FfxGame.DuelStanding.Loads, Fought = FfxGame.DuelStanding.Fought, Over = FfxGame.DuelStanding.Over;

        private static FfxGame.DuelStanding Standing(uint stage, DuelResult result = DuelResult.None) =>
            new FfxGame.DuelStanding { Stage = stage, Result = (uint)result, Forfeit = 3 };

        /// <summary>A battle between the characters given, team A in the save's front line.</summary>
        private static Snapshot Battle(uint update, byte[] a, byte[] b)
        {
            var s = new Snapshot { Update = update, Save = new Save { Valid = true, Frontline = new byte[] { 0xff, 0xff, 0xff } } };
            s.World.Battle = true;
            a.CopyTo(s.Save.Frontline, 0);
            foreach (byte c in a) s.Battlers.Add(new Battler { Index = c, Exists = true, Hp = 100, MaxHp = 100 });
            foreach (byte c in b) s.Battlers.Add(new Battler { Index = c, Exists = true, Hp = 100, MaxHp = 100 });
            return s;
        }

        private static Snapshot Field(uint update, bool results = false, bool control = false)
        {
            var s = new Snapshot { Update = update };
            s.Menus.BattleEnd.Open = results;
            s.World.PlayerControl = control;
            return s;
        }

        private static readonly byte[] A = { 0, 4, 6 }, B = { 1, 2, 3 };

        [Test]
        public void OutsideADuelTheSlotSaysItWhoeverActs()
        {
            Assert.That(BattleSides.IsDuel, Is.False);
            Assert.That(BattleSides.LocalTeam, Is.EqualTo(BattleSides.NoTeam));
            Assert.That(BattleSides.ResultsAreADuels, Is.False);
            Assert.That(BattleSides.Outcome, Is.Null);
            for (int slot = -1; slot < 40; slot++)
            {
                bool monster = slot >= 20;
                Assert.That(BattleSides.TeamOf(slot), Is.EqualTo(BattleSides.NoTeam), $"slot {slot}");
                Assert.That(BattleSides.IsFoeOfViewer(slot), Is.EqualTo(monster), $"slot {slot}");
                for (int acting = -1; acting < 40; acting++)
                    Assert.That(BattleSides.IsFoeOfActor(slot, acting), Is.EqualTo(monster), $"slot {slot} for {acting}");
                if (slot < 0) continue;
                var b = new BattlerInfo { Index = slot };
                Assert.That((b.IsFoe, b.Monster, b.Team), Is.EqualTo((monster, monster, BattleSides.NoTeam)));
            }
        }

        [TestCase(new byte[] { 0, 4, 6 }, new byte[] { 1, 2, 3 })]
        [TestCase(new byte[] { 5, 0 }, new byte[] { 6, 2 })]
        [TestCase(new byte[] { 3 }, new byte[] { 0 })]
        [TestCase(new byte[] { 1 }, new byte[] { 0, 2, 5 })]
        public void InADuelTheTeamsSayItForEitherPlayer(byte[] a, byte[] b)
        {
            uint maskA = DuelSideSnapshot.Mask(a), maskB = DuelSideSnapshot.Mask(b);
            foreach (int local in new[] { BattleSides.TeamA, BattleSides.TeamB, BattleSides.NoTeam })
            {
                BattleSides.StageForTest(new DuelSideSnapshot(maskA, maskB, local));
                Assert.That(BattleSides.IsDuel, Is.True);
                Assert.That(BattleSides.LocalTeam, Is.EqualTo(local));
                int viewer = local == BattleSides.TeamB ? BattleSides.TeamB : BattleSides.TeamA;
                Assert.That(BattleSides.ViewerTeam, Is.EqualTo(viewer), "a spectator sees it from team A's side");
                foreach (byte x in a)
                {
                    Assert.That(BattleSides.TeamOf(x), Is.EqualTo(BattleSides.TeamA));
                    Assert.That(BattleSides.IsFoeOfViewer(x), Is.EqualTo(viewer == BattleSides.TeamB));
                    foreach (byte y in b)
                    {
                        Assert.That(BattleSides.IsFoeOfActor(x, y) && BattleSides.IsFoeOfActor(y, x), Is.True, $"{x} and {y} for the viewer {local}");
                    }
                    foreach (byte y in a) Assert.That(BattleSides.IsFoeOfActor(x, y), Is.False, $"{x} and {y} are one team");
                }
                foreach (byte x in b)
                {
                    Assert.That(BattleSides.TeamOf(x), Is.EqualTo(BattleSides.TeamB));
                    Assert.That(BattleSides.IsFoeOfViewer(x), Is.EqualTo(viewer == BattleSides.TeamA));
                    foreach (byte y in b) Assert.That(BattleSides.IsFoeOfActor(x, y), Is.False, $"{x} and {y} are one team");
                }
                // an actor of no team sees it as the viewer does; a monster is in no team, and never a real one's friend
                Assert.That(BattleSides.IsFoeOfActor(b[0], -1), Is.EqualTo(BattleSides.IsFoeOfViewer(b[0])));
                Assert.That(BattleSides.IsFoeOfViewer(20), Is.True);
                Assert.That(BattleSides.TeamOf(20), Is.EqualTo(BattleSides.NoTeam));
                var info = new BattlerInfo { Index = b[0] };
                Assert.That((info.Monster, info.Team), Is.EqualTo((false, BattleSides.TeamB)), "a duelist is never a monster");
            }
        }

        [Test]
        public void ADuelIsOnScreenOnceItsSixStandAndUntilItsResultsAreClosed()
        {
            BattleSides.Announce(new DuelSideSnapshot(0x51, 0x0e, BattleSides.TeamB, "Sam", "Mira"));
            Assert.That(BattleSides.IsDuel, Is.False, "saying who fights starts nothing");
            BattleSides.Step(Standing(Loads), Battle(1, A, B));
            Assert.That(BattleSides.IsDuel, Is.False, "its battle loads");
            BattleSides.Step(Standing(Fought), Battle(2, A, B));
            Assert.That((BattleSides.IsDuel, BattleSides.LocalTeam, BattleSides.TeamOf(4), BattleSides.TeamOf(2)), Is.EqualTo((true, 1, 0, 1)));
            Assert.That((BattleSides.TitleOf(0), BattleSides.TitleOf(1)), Is.EqualTo(("Sam", "Mira")));
            Assert.That(BattleSides.ResultsAreADuels, Is.False, "undecided");

            BattleSides.Step(Standing(Fought, DuelResult.BWins), Battle(3, A, B));
            Assert.That((BattleSides.Result, BattleSides.Outcome), Is.EqualTo((DuelResult.BWins, "won")));
            // the native side is an update ahead: the battle is still on the screen, and so are the two teams
            BattleSides.Step(Standing(Over, DuelResult.BWins), Battle(4, A, B));
            Assert.That(BattleSides.IsDuel, Is.True);
            int version = BattleSides.Version;
            BattleSides.Step(Standing(Over, DuelResult.BWins), Field(5));
            Assert.That(BattleSides.IsDuel, Is.False);
            Assert.That(BattleSides.Version, Is.Not.EqualTo(version), "the views style their battlers again");
            Assert.That(BattleSides.IsFoeOfViewer(0), Is.False, "the slots count again");
            Assert.That((BattleSides.ResultsAreADuels, BattleSides.Outcome), Is.EqualTo((true, "won")), "said until the results are closed");
            for (uint u = 6; u < 400; u++) BattleSides.Step(Standing(Over, DuelResult.BWins), Field(u, results: true, control: true));
            Assert.That(BattleSides.ResultsAreADuels, Is.True, "however long they are up");
            BattleSides.Step(Standing(Over, DuelResult.BWins), Field(400));
            Assert.That((BattleSides.ResultsAreADuels, BattleSides.Outcome), Is.EqualTo((false, (string?)null)));

            // what was announced was for that duel: the next one is nobody's yet
            BattleSides.Step(Standing(Fought), Battle(500, A, B));
            Assert.That((BattleSides.IsDuel, BattleSides.LocalTeam), Is.EqualTo((true, BattleSides.NoTeam)));
            Assert.That(BattleSides.TitleOf(0), Is.EqualTo("Team A"));
        }

        [Test]
        public void ResultsThatOpenInsideTheBattleAreTheDuelsToo()
        {
            BattleSides.Step(Standing(Fought), Battle(1, A, B));
            var open = Battle(2, A, B);
            open.Menus.BattleEnd.Open = true;
            BattleSides.Step(Standing(Fought, DuelResult.AWins), open);
            Assert.That(BattleSides.ResultsAreADuels, Is.True);
            BattleSides.Step(Standing(Over, DuelResult.AWins), Field(3));
            Assert.That(BattleSides.Outcome, Is.EqualTo("won"), "the update the battle ends in still tells the mods how");
            BattleSides.Step(Standing(Over, DuelResult.AWins), Field(4));
            Assert.That(BattleSides.ResultsAreADuels, Is.False, "they were closed already");
        }

        [Test]
        public void AResultsScreenThatNeverCameIsNotAwaitedForLong()
        {
            BattleSides.Step(Standing(Fought), Battle(1, A, B));
            BattleSides.Step(Standing(Over, DuelResult.Draw), Field(2));
            Assert.That(BattleSides.Outcome, Is.EqualTo("fled"), "nobody won");
            for (uint u = 3; u < 1000; u++) BattleSides.Step(Standing(Over, DuelResult.Draw), Field(u));
            Assert.That(BattleSides.ResultsAreADuels, Is.True, "a fade or a load may come before them");
            BattleSides.Step(Standing(Over, DuelResult.Draw), Field(1000, control: true));
            BattleSides.Step(Standing(Over, DuelResult.Draw), Field(1000 + BattleSides.ResultsWithin - 1, control: true));
            Assert.That(BattleSides.ResultsAreADuels, Is.True);
            BattleSides.Step(Standing(Over, DuelResult.Draw), Field(1000 + BattleSides.ResultsWithin, control: true));
            Assert.That(BattleSides.ResultsAreADuels, Is.False, "the next one is a chest's");
        }

        [Test]
        public void ADuelCutOffUndecidedHasNoResultsAndTheNextBattleIsItsOwn()
        {
            BattleSides.Step(Standing(Fought), Battle(1, A, B));
            BattleSides.Step(Standing(Over), Field(2));
            Assert.That((BattleSides.IsDuel, BattleSides.ResultsAreADuels, BattleSides.Outcome), Is.EqualTo((false, false, (string?)null)));

            // decided, and another battle at once, without a snapshot between them
            BattleSides.Step(Standing(Fought, DuelResult.AWins), Battle(10, A, B));
            BattleSides.Step(Standing(Over, DuelResult.AWins), Battle(11, A, B));
            BattleSides.Step(Standing(Over, DuelResult.AWins), Battle(11 + BattleSides.OverWithin, A, B));
            Assert.That((BattleSides.IsDuel, BattleSides.ResultsAreADuels), Is.EqualTo((false, false)), "its results are its own");

            // and one after the field, before any results
            BattleSides.Step(Standing(Fought, DuelResult.AWins), Battle(50, A, B));
            BattleSides.Step(Standing(Over, DuelResult.AWins), Field(51));
            BattleSides.Step(Standing(Over, DuelResult.AWins), Battle(52, A, B));
            Assert.That((BattleSides.IsDuel, BattleSides.ResultsAreADuels), Is.EqualTo((false, false)));
        }

        [Test]
        public void AnOlderLibraryOrAnOrdinaryBattleIsNoDuel()
        {
            BattleSides.Announce(new DuelSideSnapshot(0x51, 0x0e, BattleSides.TeamA));
            BattleSides.Step(default, Battle(1, A, B));
            Assert.That(BattleSides.IsDuel, Is.False, "announced, and never fought");
            BattleSides.Step(Standing(Over, DuelResult.AWins), Battle(2, A, B));
            Assert.That(BattleSides.IsDuel, Is.False, "the last duel's standing stays until the next one");
            BattleSides.Refresh(null, Battle(3, A, B));
            Assert.That(BattleSides.IsDuel, Is.False, "no game");
            BattleSides.Withdraw();
            BattleSides.Step(Standing(Fought), Battle(4, A, B));
            Assert.That(BattleSides.LocalTeam, Is.EqualTo(BattleSides.NoTeam), "withdrawn");
        }

        [Test]
        public void TeamsNobodySaidComeFromTheSaveBlock()
        {
            // not all of them yet: asked again
            var early = Battle(1, A, new byte[0]);
            BattleSides.Step(Standing(Fought), early);
            Assert.That(BattleSides.IsDuel, Is.False);
            BattleSides.Step(Standing(Fought), Battle(2, new byte[] { 5, 0 }, new byte[] { 6 }));
            Assert.That((BattleSides.TeamOf(5), BattleSides.TeamOf(0), BattleSides.TeamOf(6), BattleSides.TeamOf(1)),
                Is.EqualTo((0, 0, 1, BattleSides.NoTeam)));

            // the side alone may be told, before or in the middle of it
            BattleSides.Announce(new DuelSideSnapshot(0, 0, BattleSides.TeamB));
            Assert.That((BattleSides.LocalTeam, BattleSides.TeamOf(6), BattleSides.IsFoeOfViewer(5)), Is.EqualTo((1, 1, true)));
            Assert.That((BattleSides.TitleOf(0), BattleSides.TitleOf(1)), Is.EqualTo(("Opponents", "Your team")));

            var unread = Battle(3, A, B);
            unread.Save.Valid = false;
            Assert.That(BattleSides.FromSave(unread, out _, out _), Is.False);
            var fiends = Battle(3, A, new byte[0]);
            fiends.Battlers.Add(new Battler { Index = 20 });
            Assert.That(BattleSides.FromSave(fiends, out _, out _), Is.False, "monsters are no team");
        }

        [TestCase(DuelResult.AWins, "won", "lost")]
        [TestCase(DuelResult.BForfeits, "won", "lost")]
        [TestCase(DuelResult.BWins, "lost", "won")]
        [TestCase(DuelResult.AForfeits, "lost", "won")]
        [TestCase(DuelResult.Draw, "fled", "fled")]
        [TestCase(DuelResult.None, null, null)]
        public void TheOutcomeIsTheViewersOwn(DuelResult result, string? forA, string? forB)
        {
            BattleSides.StageForTest(new DuelSideSnapshot(0x51, 0x0e, BattleSides.TeamA), result);
            Assert.That(BattleSides.Outcome, Is.EqualTo(forA));
            BattleSides.StageForTest(new DuelSideSnapshot(0x51, 0x0e), result);
            Assert.That(BattleSides.Outcome, Is.EqualTo(forA), "a spectator's");
            BattleSides.StageForTest(new DuelSideSnapshot(0x51, 0x0e, BattleSides.TeamB), result);
            Assert.That(BattleSides.Outcome, Is.EqualTo(forB));
        }

        [Test]
        public void TeamsThatCannotFightAreNoTeams()
        {
            Assert.That(new DuelSideSnapshot(1, 2).HasTeams, Is.True);
            Assert.That(new DuelSideSnapshot(1, 0).HasTeams, Is.False);
            Assert.That(new DuelSideSnapshot(3, 2).HasTeams, Is.False, "one in both");
            Assert.That(new DuelSideSnapshot(1, 1u << 20).HasTeams, Is.False, "a monster");
            Assert.That(DuelSideSnapshot.Mask(new byte[] { 2, 0xff, 0xff }), Is.EqualTo(4u), "an empty place");

            Assert.That(BattleSides.Parse("0,1,2:3,4,5:b") is { TeamA: 7, TeamB: 0x38, LocalTeam: 1 }, Is.True);
            Assert.That(BattleSides.Parse("0:1") is { TeamA: 1, TeamB: 2, LocalTeam: BattleSides.NoTeam }, Is.True);
            foreach (string? bad in new[] { null, "", "0", "0:0", "0:x", "0:20", "0,1:2:a:b" }) Assert.That(BattleSides.Parse(bad), Is.Null, bad);
        }

        [Test]
        public void AGameThatNeverStartedHasNoDuel()
        {
            Assert.That(Marshal.SizeOf<FfxGame.DuelStanding>(), Is.EqualTo(16), "ffxu_battle_duel_state");
            using var game = new FfxGame(false);
            Assert.That(game.TryDuelStanding(out var standing), Is.False);
            Assert.That(standing.Stage, Is.EqualTo(FfxGame.DuelStanding.None));
        }

        /// <summary>The import has a name of its own (<c>EntryPoint</c>): that it finds the library's export is checked by calling
        /// it, without a game, which the library answers with 0. A wrong name would only ever look like an older library.</summary>
        [Test]
        public void TheImportFindsTheLibrarysExport()
        {
            var call = typeof(FfxGame).GetMethod("read_duel_standing", BindingFlags.NonPublic | BindingFlags.Static)!;
            object?[] args = { IntPtr.Zero, default(FfxGame.DuelStanding) };
            object? answer = null;
            try { answer = call.Invoke(null, args); }
            catch (TargetInvocationException e) when (e.InnerException is EntryPointNotFoundException)
            {
                Assert.Ignore("the installed native library is from before duels: tools/native.sh build, install-unity");
            }
            Assert.That(answer, Is.EqualTo(0));
        }

        [Test]
        public void ASteadyUpdateAllocatesNothing()
        {
            var ordinary = Battle(1, A, B);
            Allocations.None("battle sides: an ordinary battle's update", () => BattleSides.Step(default, ordinary));
            BattleSides.Step(Standing(Fought), ordinary);
            Assert.That(BattleSides.IsDuel, Is.True);
            Allocations.None("battle sides: a duel's update", () => BattleSides.Step(Standing(Fought), ordinary));
        }
    }
}
