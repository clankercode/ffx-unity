// FFXU (lane mp-duel-engine): a duel as a shared battle, on the challenger's game and on the accepter's, against a game that
// keeps the native side's rules (BattleSyncFakeGame.Duel.cs): the order of the calls, who has won however it ends, and that
// the player's own save is back whole with nothing won or lost. The same ways out are played on the real game in
// native/ffx-unity-core/tests/battle_sync_drive.rs.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using Owner = FFXU.Interop.FfxGame.BattleSyncOwner;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;
using TapEvent = FFXU.Interop.FfxGame.BattleSyncEvent;

namespace FFXU.Tests
{
    public sealed class SharedBattleDuelTests
    {
        private const uint Sam = PvpSamples.Sam, Mira = PvpSamples.Mira;
        private BattleSyncFakeGame _game;
        private SharedBattle _battle;
        private double _now;
        private byte[] _own;
        private DuelAgreement _agreed;
        private BattleStart _start;
        private readonly List<string> _notices = new List<string>();

        [SetUp]
        public void Make() => Make(Sam);

        /// <summary>The game of the challenger (Sam) or of the accepter (Mira), each with their own save.</summary>
        private void Make(uint me)
        {
            byte[] live = PvpApplyTests.Save(1);
            _agreed = DuelSamples.Agreed(live);
            _start = DuelSamples.Start(_agreed, live);
            _game = new BattleSyncFakeGame { Save = PvpApplyTests.Save(me == Sam ? 1 : 2) };
            _own = (byte[])_game.Save.Clone();
            _notices.Clear();
            _battle = new SharedBattle { Notice = _notices.Add };
            _now = 100;
        }

        private void Tick(int n = 1) { for (; n > 0; n--) { _game.Step(); _now += 1 / 30d; _battle.Tick(_game, _now); } }

        private List<SharedBattleEvent> Taken()
        {
            var all = new List<SharedBattleEvent>();
            while (_battle.TryTake(out var e)) all.Add(e);
            return all;
        }

        private string Play(uint me) => _battle.PlayDuel(_game, _start, _agreed, me, _now);

        private void To(SharedBattle.Phases phase, uint me = Sam)
        {
            Assert.That(Play(me), Is.Null);
            for (int i = 0; i < 9 && _battle.Phase < phase; i++)
            {
                if (_battle.Phase == SharedBattle.Phases.Loading) _game.DuelLoads();
                if (_battle.Phase == SharedBattle.Phases.Loaded) Assert.That(_battle.Go(_game, _start.Battle), Is.Null);
                Tick();
            }
            Assert.That(_battle.Phase, Is.EqualTo(phase));
        }

        /// <summary>After the duel: the player's save as it was, nothing won, nobody asked to be paid, and nothing armed.</summary>
        private List<SharedBattleEvent> Home()
        {
            Tick(3);
            var events = Taken();
            Assert.That(_game.Save, Is.EqualTo(_own), "the player's own save, byte for byte");
            Assert.That(_game.Borrowed, Is.False);
            Assert.That(_game.Calls.Where(c => c.StartsWith("commanded", StringComparison.Ordinal)), Is.Empty, "whoever commands is paid");
            foreach (var e in events.Where(e => e.Kind == "restored"))
                Assert.That((e.Spoils?.Gil ?? 0, e.Spoils?.Items.Count ?? 0, e.Spoils?.Ap.Sum(a => a) ?? 0), Is.EqualTo((0u, 0, 0L)));
            Assert.That((_battle.Role, _battle.Phase, _game.Armed, _battle.Duel.Active), Is.EqualTo((SharedBattle.Roles.None, SharedBattle.Phases.Off, false, false)));
            return events;
        }

        private static (string Kind, PvpResult Result, bool Off, bool Tell) End(IEnumerable<SharedBattleEvent> events)
        {
            var e = events.Single(x => x.Kind == "duel");
            return (e.Kind, (PvpResult)e.Duel.Result, e.Duel.CalledOff, e.Tell);
        }

        // ---- both games are driven ------------------------------------------------------------------------------------

        [TestCase(Sam)]
        [TestCase(Mira)]
        public void BothPlayersGamesPlayItFromTheOneStart(uint me)
        {
            Make(me);
            Assert.That(Play(me), Is.Null);
            Assert.That(_game.Calls, Is.EqualTo(new[] { "arm 131", "enforce", "hold off", "seats" }), "nobody shares a battle of their own");
            Assert.That((_battle.Role, _battle.Battle), Is.EqualTo((SharedBattle.Roles.Guest, _start.Battle)));
            var mine = me == Sam ? DuelSamples.PicksA : DuelSamples.PicksB;
            for (int i = 0; i < FfxGame.BattleSyncSeats; i++)
                Assert.That(_game.Seats[i], Is.EqualTo(i > 5 ? Owner.Game : mine.Contains((byte)i) ? Owner.Local : Owner.Remote), "seat " + i);

            Tick(4);
            Assert.That(_game.Calls.Skip(4), Is.EqualTo(new[] { "borrow duel", "drive duel" }));
            var field = PvpApply.Field(_start.Save, _start.Opponent, out _);
            Assert.That(_game.Save, Is.EqualTo(field.Save), "both teams in one block, the same on both games");
            Assert.That((_game.DuelStart.Scene, _game.DuelStart.Rules, _game.DuelStart.FirstStrike, _game.DuelStart.EncounterA, _game.DuelStart.EncounterB),
                Is.EqualTo((PvpStart.StageLabel, (uint)DuelSamples.Rules, -1, 0u, 0u)));
            Assert.That(_game.DuelStart.Brnd, Is.EqualTo(_start.Brnd));
            Assert.That(_game.Duelled.TeamA.Concat(_game.Duelled.TeamB), Is.EqualTo(new byte[] { 4, 0, 2, 5, 1, 3 }));
            Assert.That(_battle.Duel.Active, Is.True);
            Assert.That(_game.Sides, Is.SameAs(_battle.Duel), "those who draw the battle have the sides");

            _game.DuelLoads();
            Tick();
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Loaded), "it waits for Go");
            Assert.That(_battle.Go(_game, _start.Battle), Is.Null);
            Tick();
            _game.Turn(1, 0xABCD);
            _game.Point(1);
            Tick();
            var events = Taken();
            Assert.That(events.Select(e => e.Kind), Is.EqualTo(new[] { "starting", "loaded", "began", "turn", "menu" }));
            Assert.That(events[3].Hash, Is.EqualTo(0xABCDu), "the native hash as it is: the duel's tail is in it");
            Assert.That(events[4].Text, Is.EqualTo(me == Sam ? "remote" : "local"));

            _game.DuelEnds(PvpResult.AWins);
            var over = Home();
            Assert.That(over.Select(e => e.Kind), Is.EqualTo(new[] { "restored", "duel", "ended" }).Or.EqualTo(new[] { "duel", "ended", "restored" }));
            Assert.That(End(over), Is.EqualTo(("duel", PvpResult.AWins, false, false)));
            Assert.That(_battle.Duel.Winner, Is.EqualTo(BattleDuelState.TeamA));
            Assert.That(_notices, Is.Empty);
        }

        /// <summary>The names in the block are the six duelists'. The player's own names would be put over the other team's.</summary>
        [Test]
        public void TheOtherTeamsNamesStay()
        {
            Assert.That(BattleSyncGame.DuelKeep, Is.EqualTo(SaveBorrowKeep.Config), "the settings are the player's, the names are the block's");
            To(SharedBattle.Phases.Running, Mira);
            foreach (byte c in DuelSamples.PicksA) Assert.That(PvpSave.NameOf(_game.Save, c).ToArray(), Is.EqualTo(PvpSave.NameOf(PvpApplyTests.Save(1), c).ToArray()));
            foreach (byte c in DuelSamples.PicksB) Assert.That(PvpSave.NameOf(_game.Save, c).ToArray(), Is.EqualTo(PvpSave.NameOf(PvpApplyTests.Save(2), c).ToArray()));
        }

        // ---- what is not played ---------------------------------------------------------------------------------------

        [Test]
        public void OnlyTheDuelThatWasAgreedIsPlayed()
        {
            void Not(string says, Action change, uint me = Mira)
            {
                Make(me);
                change();
                Assert.That(Play(me), Does.Contain(says));
                Assert.That(_game.Calls, Is.Empty, says + ": the game is not even asked");
                Assert.That((_battle.Role, _battle.Duel), Is.EqualTo((SharedBattle.Roles.None, (BattleDuelState)null)));
            }
            Not("not in the duel", () => { }, 5);
            Not("another duel's", () => _agreed.DuelId++);
            Not("bracket", () => _agreed.Bracket = 70);
            Not("seat", () => _agreed.PicksA = new byte[] { 4, 0, 6 });
            Not("no opponent block", () => _start.Opponent = null);
            Not("not a duel's", () => _start.Label++);
            Not("name", () => _start.Save[PvpSave.NameAt(0)]++);
            Not("bag", () => _start.Save[PvpSave.ItemCounts]++, Sam);
            Not(SharedBattle.NoDuels, () => _game.NoDuels = true);
            Not(SharedBattle.NoGame, () => _game.Running = false);
        }

        /// <summary>A Start with the duel's rule that came to somebody who agreed to nothing.</summary>
        [Test]
        public void ADuelIsNoGuestsBattle()
        {
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Guest, 0), Is.Null);
            Assert.That(_battle.Seat(_game, new Owner[FfxGame.BattleSyncSeats]), Is.Null);
            Assert.That(_battle.Apply(_start, _now), Does.Contain("rules 0x20"));
            Assert.That(SharedBattle.Unplayable(_start), Does.Contain("rules 0x20"));
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Armed));
        }

        [Test]
        public void OneBattleAtATime()
        {
            To(SharedBattle.Phases.Running);
            Assert.That(Play(Sam), Is.EqualTo("a shared battle runs"));
            Assert.That(_battle.Seat(_game, new Owner[FfxGame.BattleSyncSeats]), Does.Contain("stay as they are"));
        }

        [Test]
        public void AGameThatTakesNoDuelNowSaysSoAndTheSaveIsBack()
        {
            _game.DriveRefusals.Enqueue(Refusal.Rules);
            Assert.That(Play(Sam), Is.Null);
            Tick(3);
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.None, true, true)));
            Assert.That(_notices.Single(), Does.StartWith("The duel is over: "));
        }

        // ---- the end --------------------------------------------------------------------------------------------------

        [TestCase(PvpResult.AWins, BattleDuelState.TeamA)]
        [TestCase(PvpResult.BWins, BattleDuelState.TeamB)]
        [TestCase(PvpResult.Draw, BattleDuelState.NoTeam)]
        [TestCase(PvpResult.AForfeits, BattleDuelState.TeamB)]
        [TestCase(PvpResult.BForfeits, BattleDuelState.TeamA)]
        public void WhoWonIsTheDuelsWordNotTheBattles(PvpResult result, int winner)
        {
            To(SharedBattle.Phases.Running);
            _game.DuelEnds(result);
            var over = Home();
            Assert.That(End(over), Is.EqualTo(("duel", result, false, false)));
            Assert.That(over.Single(e => e.Kind == "ended").Text, Is.EqualTo("victory"), "the game's word is that to everybody");
            Assert.That((_battle.Duel.Decided, _battle.Duel.Winner), Is.EqualTo((true, winner)));
        }

        [TestCase(Sam, PvpResult.AForfeits, "forfeit 0")]
        [TestCase(Mira, PvpResult.BForfeits, "forfeit 1")]
        public void WhoGivesUpAfterGoHasLostAndTheOtherGameIsTold(uint me, PvpResult result, string call)
        {
            Make(me);
            To(SharedBattle.Phases.Running, me);
            Assert.That(_battle.Forfeit(_game), Is.Null);
            Assert.That(_game.Calls.Last(), Is.EqualTo(call));
            Assert.That(_battle.Forfeit(_game), Is.EqualTo("the duel is decided"));
            _game.DuelEnds();
            Assert.That(End(Home()), Is.EqualTo(("duel", result, false, true)));
            Assert.That(_battle.Forfeit(_game), Is.EqualTo(SharedBattle.NoDuel));
        }

        [TestCase(SharedBattle.Phases.Loading)]
        [TestCase(SharedBattle.Phases.Loaded)]
        public void BeforeGoItIsCalledOffAndNobodyHasLost(SharedBattle.Phases phase)
        {
            To(phase);
            Assert.That(_battle.Forfeit(_game), Is.Null);
            Assert.That(_game.Calls.Skip(_game.Calls.Count - 2), Is.EqualTo(new[] { "forfeit 2", "go" }), "nobody is waited for");
            if (phase == SharedBattle.Phases.Loading) _game.DuelLoads();
            Tick();
            _game.DuelEnds();
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.None, true, true)));
            Assert.That((_battle.Duel.Decided, _battle.Duel.Winner), Is.EqualTo((true, BattleDuelState.NoTeam)));
        }

        [Test]
        public void OneThatIsCalledOffBeforeTheGameWasAskedNeverStarts()
        {
            Assert.That(Play(Sam), Is.Null);
            Tick();
            Assert.That(_battle.Dropped(_game, Mira, 1), Is.True);
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.None, true, false)));
            Assert.That((_game.InBattle, _game.Calls.Contains("drive duel")), Is.EqualTo((false, false)));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TheOtherPlayersWayOutEndsItHereToo(bool left)
        {
            To(SharedBattle.Phases.Running);
            bool Out(uint who) => left ? _battle.Left(_game, who) : _battle.Dropped(_game, who, 1);
            Assert.That(Out(5), Is.False, "somebody who only watches");
            Assert.That((Out(Mira), Out(Sam)), Is.EqualTo((true, false)), "the first word counts");
            Assert.That(_game.Calls.Last(), Is.EqualTo("forfeit 1"));
            _game.DuelEnds();
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.BForfeits, false, false)), "they know it");
        }

        [Test]
        public void ASilenceThatIsReportedIsTheSilentOnesLoss()
        {
            To(SharedBattle.Phases.Running, Sam);
            Assert.That(_battle.Dropped(_game, Mira, DuelDrops.Silent), Is.True, "Mira's game says that Sam's is silent");
            Assert.That(_game.Calls.Last(), Is.EqualTo("forfeit 0"));
        }

        /// <summary>Between the deciding blow and the battle's end are seconds in which the winner may leave. The game's result is the
        /// first word, on both games: A has won, and the other game knows it.</summary>
        [TestCase(Sam, "nobody leaves")]
        [TestCase(Mira, "A leaves the room")]
        [TestCase(Mira, "a Dropped comes from A")]
        [TestCase(Sam, "A's link is lost")]
        [TestCase(Sam, "A's mod gives up")]
        public void WhoLeavesAfterWinningHasWon(uint me, string then)
        {
            Make(me);
            To(SharedBattle.Phases.Running, me);
            Taken();
            _game.DuelDecides(PvpResult.AWins);
            switch (then)
            {
                case "nobody leaves": Tick(); break;
                case "A leaves the room": Assert.That(_battle.Left(_game, Sam), Is.False); break;
                case "a Dropped comes from A": Assert.That(_battle.Dropped(_game, Sam, 1), Is.False); break;
                case "A's link is lost": _battle.End(_game, "the link to the other players is gone"); break;
                default: Assert.That(_battle.Forfeit(_game), Is.EqualTo("the duel is decided")); break;
            }
            var events = Taken();
            Assert.That(End(events), Is.EqualTo(("duel", PvpResult.AWins, false, false)), "told at once");
            Assert.That(_game.Calls.Where(c => c.StartsWith("forfeit", StringComparison.Ordinal)), Is.Empty);
            Assert.That(_battle.Duel.Active, Is.True, "the battle's end is still to come");
            _game.DuelEnds();
            Assert.That(Home().Where(e => e.Kind == "duel"), Is.Empty, "once");
            Assert.That(_battle.Duel.Winner, Is.EqualTo(BattleDuelState.TeamA));
        }

        /// <summary>The game runs by itself: the blow may fall after it was asked for its result and before the forfeit reaches it. It
        /// refuses that, and its result counts.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void ABlowThatFallsAsSomebodyLeavesIsFirst(bool ends)
        {
            To(SharedBattle.Phases.Running);
            Taken();
            _game.BeforeForfeit = () => _game.DuelDecides(PvpResult.AWins);
            if (ends) _battle.End(_game, "x");
            else _battle.Forfeit(_game);
            Assert.That(End(Taken()), Is.EqualTo(("duel", PvpResult.AWins, false, false)));
            _game.DuelEnds();
            Home();
        }

        /// <summary>The game stops in those seconds: there is nothing left to ask, but it was asked every frame.</summary>
        [Test]
        public void AWonDuelStaysWonWhenTheGameStops()
        {
            To(SharedBattle.Phases.Running);
            Taken();
            _game.DuelDecides(PvpResult.AWins);
            Tick();
            _game.Running = false;
            Tick();
            Assert.That(End(Taken()), Is.EqualTo(("duel", PvpResult.AWins, false, false)));
        }

        /// <summary>Until the game takes a new duel it still has the last one's result.</summary>
        [Test]
        public void TheLastDuelsResultIsNotTheNextOnes()
        {
            To(SharedBattle.Phases.Running);
            _game.DuelEnds(PvpResult.AWins);
            Home();
            Assert.That(Play(Sam), Is.Null);
            _battle.Tick(_game, _now);
            Assert.That(_game.DuelNow.Result, Is.EqualTo((uint)PvpResult.AWins));
            Assert.That(_battle.Forfeit(_game), Is.Null);
            Assert.That(End(Taken()), Is.EqualTo(("duel", PvpResult.None, true, true)));
        }

        /// <summary>The sharing ended in mid-duel, and then the game stops: no battle runs any more.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void NoDuelIsActiveOnceTheGameStopped(bool shared)
        {
            To(SharedBattle.Phases.Running);
            if (!shared) _battle.End(_game, "x");
            Tick();
            Assert.That(_battle.Duel.Active, Is.True);
            _game.Running = false;
            Tick();
            Assert.That((_battle.Duel.Active, _battle.Idle), Is.EqualTo((false, true)));
        }

        /// <summary>A load, the title or a soft reset: the battle ends without an answer.</summary>
        [TestCase(Sam, PvpResult.AForfeits)]
        [TestCase(Mira, PvpResult.BForfeits)]
        public void ABattleThatIsThrownAwayAfterGoIsAForfeit(uint me, PvpResult result)
        {
            Make(me);
            To(SharedBattle.Phases.Running, me);
            _game.Leave("load");
            Assert.That(End(Home()), Is.EqualTo(("duel", result, false, true)));
        }

        [Test]
        public void ABattleThatIsThrownAwayBeforeGoIsNobodysLoss()
        {
            To(SharedBattle.Phases.Loaded);
            _game.Leave("title");
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.None, true, true)));
        }

        /// <summary>The game could not put the six in place: it would end as a draw at its first look, on this game alone.</summary>
        [Test]
        public void ADuelWhoseSixDoNotStandIsCalledOff()
        {
            To(SharedBattle.Phases.Loading);
            _game.DuelLoads(false);
            Tick();
            Assert.That(_game.Calls.Skip(_game.Calls.Count - 2), Is.EqualTo(new[] { "forfeit 2", "go" }));
            _game.DuelEnds();
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.None, true, true)));
        }

        /// <summary>The mod lets go of the battle, its link is gone, or it stops. The six do not fight on alone.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void WhenTheSharingEndsTheDuelIsLost(bool abort)
        {
            To(SharedBattle.Phases.Running);
            Taken();
            if (abort) Assert.That(_battle.Abort(_game, "x"), Is.Null);
            else _battle.End(_game, "x");
            Assert.That(_game.Calls, Has.Some.EqualTo("forfeit 0"));
            Assert.That(_battle.Duel.Active, Is.True, "a battle of six to its end");
            var events = Taken();
            Assert.That(events.Select(e => e.Kind), Is.EqualTo(new[] { "duel", "fault" }));
            Assert.That(End(events), Is.EqualTo(("duel", PvpResult.AForfeits, false, true)));
            Assert.That(_notices, Is.EqualTo(new[] { "The duel is over: x" }));
            Tick();
            Assert.That(_game.Borrowed, Is.True, "not under the battle");
            _game.DuelEnds();
            Assert.That(Home().Select(e => e.Kind), Is.EqualTo(new[] { "restored" }));
        }

        [Test]
        public void WhatWasArmedBeforeIsArmedAgainWithItsSeats()
        {
            var seats = new Owner[FfxGame.BattleSyncSeats];
            (seats[0], seats[6]) = (Owner.Remote, Owner.Local);
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, BattleStart.ParityV1), Is.Null);
            Assert.That(_battle.Seat(_game, seats), Is.Null);
            To(SharedBattle.Phases.Running);
            _game.DuelEnds(PvpResult.BWins);
            Tick(3);
            Assert.That((_battle.Role, _battle.Phase, _battle.Rules), Is.EqualTo((SharedBattle.Roles.Host, SharedBattle.Phases.Armed, BattleStart.ParityV1)));
            Assert.That((_game.Armed, _game.Held, _game.Rules), Is.EqualTo((true, true, 1u)));
            Assert.That(_game.Seats, Is.EqualTo(seats), "not the duel's");
            Assert.That(_game.Save, Is.EqualTo(_own));
        }

        [Test]
        public void ASecondDuelHasNothingOfTheFirst()
        {
            To(SharedBattle.Phases.Running);
            Assert.That(_battle.Forfeit(_game), Is.Null);
            _game.DuelEnds();
            Home();
            To(SharedBattle.Phases.Running);
            Assert.That((_battle.Duel.Decided, _battle.Duel.Active), Is.EqualTo((false, true)));
            _game.DuelEnds(PvpResult.BWins);
            Assert.That(End(Home()), Is.EqualTo(("duel", PvpResult.BWins, false, false)));
        }

        // ---- the sides ------------------------------------------------------------------------------------------------

        [Test]
        public void TheSidesSayWhoIsAFoe()
        {
            var s = new BattleDuelState(1, 0x15, 0x2A, BattleDuelState.TeamB);
            Assert.That((s.IsFoe(1, 0), s.IsFoe(0x14, 0), s.IsFoe(0, 0x14), s.IsFoeOfViewer(0x14), s.IsFoeOfViewer(0)), Is.EqualTo((false, true, true, true, false)),
                "no duel's battle runs: the monsters");
            s.Active = true;
            Assert.That((s.TeamA_Mask, s.TeamB_Mask, s.LocalTeam), Is.EqualTo(((byte)0x15, (byte)0x2A, 1)));
            Assert.That(Enumerable.Range(-1, 9).Select(s.TeamOf), Is.EqualTo(new[] { -1, 0, 1, 0, 1, 0, 1, -1, -1 }));
            Assert.That((s.IsFoe(1, 0), s.IsFoe(0, 1), s.IsFoe(2, 0), s.IsFoe(3, 1), s.IsFoe(0x14, 0), s.IsFoe(6, 0)), Is.EqualTo((true, true, false, false, false, false)));
            Assert.That((s.IsFoeOfViewer(0), s.IsFoeOfViewer(1), s.IsFoeOfViewer(0x14)), Is.EqualTo((true, false, false)));
            var watcher = new BattleDuelState(1, 0x15, 0x2A, BattleDuelState.NoTeam) { Active = true };
            Assert.That((watcher.IsFoeOfViewer(0), watcher.IsFoeOfViewer(1)), Is.EqualTo((false, true)));
        }

        /// <summary>The running game's side of it tells the battle's screens too: the native state has no teams in it.</summary>
        [TestCase(BattleDuelState.TeamA, true)]
        [TestCase(BattleDuelState.TeamB, false)]
        public void TheBattlesScreensAreToldTheSides(int local, bool foe)
        {
            BattleSides.ResetForTest();
            try
            {
                using var game = new FfxGame(false);
                var sides = new BattleDuelState(1, 0x15, 0x2A, local);
                new BattleSyncGame(game).DuelState = sides;
                Assert.That(game.DuelState, Is.SameAs(sides));
                var s = new Snapshot { Update = 1 };
                s.World.Battle = true;
                BattleSides.Step(new FfxGame.DuelStanding { Stage = FfxGame.DuelStanding.Fought, Forfeit = 3 }, s);
                Assert.That((BattleSides.IsDuel, BattleSides.LocalTeam, BattleSides.TeamOf(4), BattleSides.TeamOf(5)), Is.EqualTo((true, local, 0, 1)));
                Assert.That((BattleSides.IsFoeOfViewer(5), BattleSides.IsFoeOfViewer(4)), Is.EqualTo((foe, !foe)));
            }
            finally { BattleSides.ResetForTest(); }
        }

        /// <summary>A duel that ends before its battle was on screen takes its announcement back: the next one that nobody announces is
        /// seen as a spectator's, not with the sides of the one that never came.</summary>
        [TestCase("given up")]
        [TestCase("called off by the other")]
        [TestCase("refused")]
        [TestCase("too late")]
        [TestCase("let go")]
        [TestCase("stopped")]
        [TestCase("thrown away as it loads")]
        [TestCase("fought")]
        public void ADuelThatNeverComesIsAnnouncedNoMore(string how)
        {
            Make(Mira);
            if (how == "refused") _game.DriveRefusals.Enqueue(Refusal.Rules);
            if (how == "too late") for (int i = 0; i < 99; i++) _game.DriveRefusals.Enqueue(Refusal.Busy);
            if (how == "fought" || how.StartsWith("thrown", StringComparison.Ordinal)) To(SharedBattle.Phases.Loading, Mira);
            else Assert.That(Play(Mira), Is.Null);
            Assert.That(_game.Sides, Is.SameAs(_battle.Duel), "announced");
            switch (how)
            {
                case "given up": Assert.That(_battle.Forfeit(_game), Is.Null); break;
                case "called off by the other": Assert.That(_battle.Left(_game, Sam), Is.True); break;
                case "refused": Tick(4); break;
                case "too late": Tick(2); _now += SharedBattle.StartSeconds; Tick(); break;
                case "let go": _battle.End(_game, "x"); break;
                case "stopped": _game.Running = false; Tick(); break;
                case "thrown away as it loads": _game.Leave("load"); Tick(); break;
            }
            Assert.That(_battle.Duel.Decided, Is.EqualTo(how != "fought"));
            var s = new Snapshot { Update = 1 };
            s.World.Battle = true;
            s.Save.Valid = true;
            s.Save.Frontline = new byte[] { 0, 1, 2 };
            for (byte i = 0; i < 6; i++) s.Battlers.Add(new Battler { Index = i });
            BattleSides.Step(new FfxGame.DuelStanding { Stage = FfxGame.DuelStanding.Fought, Forfeit = 3 }, s);
            Assert.That((BattleSides.IsDuel, BattleSides.LocalTeam, BattleSides.TeamOf(1)), Is.EqualTo(how == "fought"
                ? (true, BattleSides.TeamB, BattleSides.TeamB) : (true, BattleSides.NoTeam, BattleSides.TeamA)));
        }

        // ---- a team out of the game's own tables ------------------------------------------------------------------------

        [Test]
        public void ATeamIsMadeOfTheGamesTables()
        {
            byte[] save = PvpApplyTests.Save(1), tables = BattleSyncFakeGame.MakeTables();
            var team = new PvpFacts(save, tables).Team(DuelSamples.PicksA, 50, out string why);
            Assert.That(team, Is.Not.Null, why);
            Assert.That(PvpSamples.Written(team), Is.EqualTo(PvpSamples.Written(PvpSave.Team(save, DuelSamples.PicksA, 50, PvpApplyTests.Sums, _ => new GearAbility(0, 0, 0)))));

            // with the node kinds the grid is summed here, as the web client and the desktop mod do
            tables[FfxGame.DuelTablesThereAt] = 3;
            Array.Clear(save, PvpSave.Grid, PvpSync.GridBytes);
            for (byte c = 0; c < 7; c++) Assert.That(new PvpFacts(save, tables).Sums(c).Same(GridSums.Zero), Is.True);

            foreach (var picks in new[] { new byte[] { 7 }, new byte[] { 1, 1 }, new byte[0], new byte[] { 0, 1, 2, 3 } })
            {
                Assert.That(new PvpFacts(save, tables).Team(picks, 50, out why), Is.Null);
                Assert.That(why, Is.Not.Empty);
            }
            tables[FfxGame.DuelTablesThereAt] = 1;
            Assert.That(new PvpFacts(save, tables).Team(DuelSamples.PicksA, 50, out why), Is.Null);
            Assert.That(why, Does.Contain("tables"));
            Assert.Throws<ArgumentException>(() => new PvpFacts(save, new byte[10]));
        }
    }
}
