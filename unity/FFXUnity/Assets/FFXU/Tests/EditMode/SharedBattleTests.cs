// FFXU (lane B611, mp-battle-api): one shared battle from its asking to its end, against a game that keeps the native
// side's rules (BattleSyncFakeGame): the order of the calls, what a stranger may send, and that a guest's own save is back
// whole however the battle is left. The same ways out are played on the real game in native/ffx-unity-core/tests/
// battle_sync_drive.rs.
using System;
using System.Collections.Generic;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using NUnit.Framework;
using Owner = FFXU.Interop.FfxGame.BattleSyncOwner;
using Refusal = FFXU.Interop.FfxGame.BattleSyncRefusal;
using Reject = FFXU.Interop.FfxGame.BattleSyncReject;
using TapEvent = FFXU.Interop.FfxGame.BattleSyncEvent;

namespace FFXU.Tests
{
    public sealed class SharedBattleTests
    {
        private BattleSyncFakeGame _game;
        private SharedBattle _battle;
        private double _now;
        private readonly List<string> _notices = new List<string>();

        [SetUp]
        public void Make()
        {
            _game = new BattleSyncFakeGame();
            _notices.Clear();
            _battle = new SharedBattle { Notice = _notices.Add };
            _now = 100;
        }

        private void Tick(double seconds = 1 / 30d) { _game.Step(); _now += seconds; _battle.Tick(_game, _now); }

        private List<SharedBattleEvent> Taken()
        {
            var all = new List<SharedBattleEvent>();
            while (_battle.TryTake(out var e)) all.Add(e);
            return all;
        }
        private string[] Kinds() => Taken().Select(e => e.Kind).ToArray();

        /// <summary>Tidus is the host's, Yuna the guest's, the first monster another player's.</summary>
        private static Owner[] Seats(bool host)
        {
            var s = new Owner[FfxGame.BattleSyncSeats];
            (s[0], s[1], s[0x14]) = (host ? Owner.Local : Owner.Remote, host ? Owner.Remote : Owner.Local, Owner.Remote);
            return s;
        }

        private static BattleStart Start()
        {
            var s = StartCodecTests.Sample();
            s.Flags = BattleStart.Random;
            s.Save = BattleSyncFakeGame.Block(9);
            return s;
        }

        private void Guest()
        {
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Guest, 0), Is.Null);
            Assert.That(_battle.Seat(_game, Seats(false)), Is.Null);
        }

        /// <summary>A guest's battle up to <paramref name="phase"/>.</summary>
        private void GuestTo(SharedBattle.Phases phase)
        {
            Guest();
            Assert.That(_battle.Apply(Start(), _now), Is.Null);
            for (int i = 0; i < 9 && _battle.Phase < phase; i++)
            {
                if (_battle.Phase == SharedBattle.Phases.Loading) _game.Loaded();
                if (_battle.Phase == SharedBattle.Phases.Loaded) Assert.That(_battle.Go(_game, 0), Is.Null);
                Tick();
            }
            Assert.That(_battle.Phase, Is.EqualTo(phase));
        }

        private void HostRuns()
        {
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, 0), Is.Null);
            Assert.That(_battle.Seat(_game, Seats(true)), Is.Null);
            _game.OwnBattle();
            Tick();
            _game.Loaded();
            Tick();
            Assert.That(_battle.Go(_game, 0), Is.Null);
            Tick();
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Running));
        }

        // ---- the two roles ------------------------------------------------------------------------------------------

        [Test]
        public void AHostSharesTheBattleItsGameStarts()
        {
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, BattleStart.ParityV1), Is.Null);
            Assert.That(_game.Calls, Is.EqualTo(new[] { "arm 1", "enforce", "hold" }));
            Assert.That(_battle.Seat(_game, Seats(true)), Is.Null);
            _game.OwnBattle();
            Tick();
            var starting = Taken().Single();
            Assert.That((starting.Kind, starting.Label, starting.FirstStrike, starting.Rules), Is.EqualTo(("starting", 0x00460005u, -1, 1u)));

            var seats = new uint[BattleStart.SeatCount];
            (seats[0], seats[1]) = (7, 9);
            byte[] body = _battle.StartMessage(_game, 0x00070001, BattleStart.Random, seats, out string why);
            Assert.That(body, Is.Not.Null, why);
            var sent = StartCodec.Read(body, out why);
            Assert.That(sent, Is.Not.Null, why);
            Assert.That((sent.Battle, sent.Label, sent.Rules, sent.Flags, sent.FirstStrike), Is.EqualTo((0x00070001u, 0x00460005u, (byte)1, (byte)1, -1)));
            Assert.That((sent.Rnd, sent.Rnd2, sent.RandFixed, sent.A, sent.B), Is.EqualTo((5u, 6u, (ushort)7, (byte)1, (byte)3)));
            Assert.That(sent.Brnd, Is.EqualTo(Enumerable.Range(0, 68).Select(i => (uint)i * 3)));
            Assert.That(sent.Seats, Is.EqualTo(seats));
            Assert.That(sent.Save, Is.EqualTo(_game.Own));

            _game.Loaded();
            Tick();
            Assert.That(Kinds(), Is.EqualTo(new[] { "loaded" }));
            Assert.That(_game.AtBarrier, Is.True, "it waits for Go");
            Assert.That(_battle.Go(_game, 5), Is.EqualTo("another battle is shared"));
            Assert.That(_battle.Go(_game, 0x00070001), Is.Null);
            Tick();
            Assert.That(Kinds(), Is.EqualTo(new[] { "began" }));

            _game.Turn(0, 0xAB);
            _game.Point(0);
            byte[] attack = Attack(0);
            _game.Choose(0, attack, 0);
            Tick();
            var events = Taken();
            Assert.That(events.Select(e => (e.Kind, e.Battle, e.Turn, e.Actor)), Is.EqualTo(new[] {
                ("turn", 0x00070001u, 1u, 0u), ("menu", 0x00070001u, 1u, 0u), ("local", 0x00070001u, 1u, 0u) }));
            Assert.That((events[0].Hash, events[1].Text, events[1].Point, events[2].Point), Is.EqualTo((0xABu, "local", 1u, 1u)));
            Assert.That(events[2].Block, Is.EqualTo(attack));

            _game.Over();
            Tick();
            var over = Taken().Single();
            Assert.That((over.Kind, over.Text, over.Turn, over.Hash, over.SaveHash), Is.EqualTo(("ended", "victory", 1u, 0xABu, 0x9BB2809Fu)), "the last turn's hash, and the save's");
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Armed), "armed for the next one");
            Assert.That(_game.Calls, Has.None.EqualTo("borrow").And.None.EqualTo("return"), "a host plays on its own save");
        }

        [Test]
        public void AGuestsSaveIsBorrowedBeforeItsBattleIsAskedFor()
        {
            Guest();
            Assert.That(_battle.Apply(Start(), _now), Is.Null);
            _battle.Tick(_game, _now);
            _battle.Tick(_game, _now += 1);
            Assert.That(_game.Calls.Skip(4), Is.EqualTo(new[] { "borrow" }), "no battle before the answer");
            Tick();
            Assert.That(_game.Calls.Skip(4), Is.EqualTo(new[] { "borrow", "commanded 2", "drive" }), "Yuna is this player's");
            Assert.That(_game.Save, Is.EqualTo(Start().Save));
            Tick();
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Loading));
            var starting = Taken().Single();
            Assert.That((starting.Kind, starting.Battle, starting.Label), Is.EqualTo(("starting", 0x00070001u, 0x00460005u)));
            _game.Loaded();
            Tick();
            Assert.That(_battle.Go(_game, 0x00070001), Is.Null);
            Tick();
            _game.Turn(1, 7);
            _game.Over();
            Tick();
            var all = Taken();
            Assert.That(all.Select(e => e.Kind), Is.EqualTo(new[] { "loaded", "began", "turn", "ended", "restored" }).Or.EqualTo(
                new[] { "loaded", "began", "restored", "turn", "ended" }));
            var restored = all.Single(e => e.Kind == "restored");
            Assert.That((restored.Battle, restored.Text, restored.Spoils.Gil), Is.EqualTo((0x00070001u, "win", 120u)));
            Assert.That(restored.Spoils.Items.Single(), Is.EqualTo(new KeyValuePair<int, int>(0x2000, 2)));
            Assert.That(restored.Spoils.Ap[1], Is.EqualTo(34));
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
            Assert.That(_game.Unborrowed, Is.Zero);
        }

        [Test]
        public void AGoThatComesEarlyIsKept()
        {
            Guest();
            _battle.Apply(Start(), _now);
            Assert.That(_battle.Go(_game, 0x00070001), Is.Null);
            Assert.That(_battle.Go(_game, 0x00070001), Is.Not.Null, "once");
            Assert.That(_game.Calls, Has.None.EqualTo("go"));
            for (int i = 0; i < 3; i++) Tick();
            _game.Loaded();
            Tick();
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Running));
        }

        [Test]
        public void AGuestsOwnBattlesAreNotShared()
        {
            Guest();
            _game.OwnBattle();
            _game.Turn(0, 1);
            Tick();
            _game.Over();
            Tick();
            Assert.That(Kinds(), Is.Empty);
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Armed));
        }

        // ---- armed anew, without arm(nil) in between ----------------------------------------------------------------

        /// <summary>The player's own battle runs as ever: nothing holds it, and it is no shared one.</summary>
        private void OwnBattleRuns()
        {
            _game.Loaded();
            for (int i = 0; i < 4; i++) Tick(60);
            Assert.That(_game.AtBarrier, Is.False, "nothing waits at the barrier");
            Assert.That((_battle.Phase, _battle.Shared), Is.EqualTo((SharedBattle.Phases.Armed, false)));
            Assert.That(Kinds(), Is.Empty);
        }

        [Test]
        public void AHostThatBecomesAGuestHoldsNoBattleOfItsOwn()
        {
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, BattleStart.ParityV1), Is.Null);
            Assert.That(_game.Held, Is.True);
            Guest();
            Assert.That((_game.Armed, _game.Held), Is.EqualTo((true, false)));
            _game.OwnBattle();
            Tick();
            OwnBattleRuns();
            // and the other way round its battles are shared again
            _game.Over();
            Tick();
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, BattleStart.ParityV1), Is.Null);
            _game.OwnBattle();
            Tick();
            Assert.That((_battle.Phase, _game.AtBarrier), Is.EqualTo((SharedBattle.Phases.Loading, true)));
        }

        /// <summary>The battle started after the last frame's look, so its Start is not read yet.</summary>
        [Test]
        public void ABattleThatIsHeldAlreadyIsLetGoByTheNextArm([Values(SharedBattle.Roles.Host, SharedBattle.Roles.Guest)] SharedBattle.Roles next)
        {
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, BattleStart.ParityV1), Is.Null);
            Assert.That(_battle.Seat(_game, Seats(true)), Is.Null);
            Tick();
            _game.OwnBattle();
            Assert.That(_game.AtBarrier, Is.True);
            Assert.That(_battle.Arm(_game, next, BattleStart.ParityV1 | BattleStart.HashNoCues), Is.Null);
            Assert.That((_game.Armed, _game.Enforced, _game.Rules), Is.EqualTo((true, true, (uint)(BattleStart.ParityV1 | BattleStart.HashNoCues))));
            OwnBattleRuns();
            Assert.That(_game.Seats[1], Is.EqualTo(Owner.Remote), "the seats stay");
            _game.Over();
            Tick();
            _game.OwnBattle();
            Tick();
            Assert.That(_battle.Phase, Is.EqualTo(next == SharedBattle.Roles.Host ? SharedBattle.Phases.Loading : SharedBattle.Phases.Armed), "the next one");
        }

        // ---- a start that has to wait -------------------------------------------------------------------------------

        [Test]
        public void AStartWaitsForItsMoment()
        {
            Guest();
            _game.BorrowRefusals.Enqueue("a menu is open");
            _game.DriveRefusals.Enqueue(Refusal.Busy);
            _game.LateRefusals.Enqueue(Refusal.Locked);
            _battle.Apply(Start(), _now);
            for (int i = 0; i < 40 && _battle.Phase == SharedBattle.Phases.Asked; i++) Tick(0.1);
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Loading));
            Assert.That(_game.Calls.Count(c => c == "borrow"), Is.EqualTo(2));
            Assert.That(_game.Calls.Count(c => c == "drive"), Is.EqualTo(3));
            Assert.That((_game.Unborrowed, _notices.Count), Is.EqualTo((0, 0)));
        }

        [Test]
        public void AStartThatFindsNoMomentIsGivenUp()
        {
            Guest();
            for (int i = 0; i < 200; i++) _game.BorrowRefusals.Enqueue("a menu is open");
            _battle.Apply(Start(), _now);
            for (int i = 0; i < 200 && _battle.Phase == SharedBattle.Phases.Asked; i++) Tick(0.1);
            var fault = Taken().Single();
            Assert.That((fault.Kind, fault.Battle, fault.Text), Is.EqualTo(("fault", 0x00070001u, "the battle could not start in time: a menu is open")));
            Assert.That(_now - 100, Is.EqualTo(SharedBattle.StartSeconds).Within(0.3));
            Assert.That((_battle.Phase, _game.Armed), Is.EqualTo((SharedBattle.Phases.Armed, true)), "the next start may come");
            Assert.That(_notices, Has.Count.EqualTo(1));
        }

        [TestCase(Refusal.Game, "this game does not know that battle")]
        [TestCase(Refusal.BadStart, "the battle's start is wrong")]
        [TestCase(Refusal.Replaced, "the game started something else instead")]
        public void AStartTheGameCannotPlayIsGivenUpAtOnce(Refusal refusal, string why)
        {
            foreach (bool late in new[] { false, true })
            {
                Make();
                Guest();
                (late ? _game.LateRefusals : _game.DriveRefusals).Enqueue(refusal);
                _battle.Apply(Start(), _now);
                for (int i = 0; i < 6; i++) Tick();
                Assert.That(Taken().Select(e => (e.Kind, e.Text)), Is.EqualTo(new[] { ("fault", why), ("restored", "abort") }));
                Assert.That(_game.Save, Is.EqualTo(_game.Own));
            }
        }

        [Test]
        public void ABorrowThatIsGoneIsAskedForAgain()
        {
            Guest();
            _game.LateRefusals.Enqueue(Refusal.NotBorrowed);
            _battle.Apply(Start(), _now);
            for (int i = 0; i < 40 && _battle.Phase == SharedBattle.Phases.Asked; i++) Tick(0.1);
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Loading));
            Assert.That(_game.Calls.Where(c => c == "borrow" || c == "drive"), Is.EqualTo(new[] { "borrow", "drive", "borrow", "drive" }));
        }

        /// <summary>The answer to a start that was given up is not taken for the next one's.</summary>
        [Test]
        public void ANewStartWaitsForItsOwnBorrow()
        {
            Guest();
            _battle.Apply(Start(), _now);
            _battle.Tick(_game, _now); // asked for, not answered
            Assert.That(_battle.Abort(_game, "the host left"), Is.Null);
            var next = Start();
            (next.Battle, next.Save) = (0x00070002, BattleSyncFakeGame.Block(5));
            Assert.That(_battle.Apply(next, _now), Is.Null);
            for (int i = 0; i < 40 && _battle.Phase == SharedBattle.Phases.Asked; i++) Tick(0.1);
            Assert.That((_battle.Phase, _battle.Battle), Is.EqualTo((SharedBattle.Phases.Loading, 0x00070002u)));
            Assert.That(_game.Save, Is.EqualTo(next.Save));
            _game.Over();
            Tick();
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
            Assert.That(_game.Unborrowed, Is.Zero);
        }

        // ---- the ways out -------------------------------------------------------------------------------------------

        private static readonly SharedBattle.Phases[] Moments = { SharedBattle.Phases.Asked, SharedBattle.Phases.Loading, SharedBattle.Phases.Loaded, SharedBattle.Phases.Running };
        private static readonly string[] Ways = { "abort", "end", "load", "title", "behind", "own end" };

        /// <summary>However a guest leaves, and whenever: nothing waits any more, its own save is back whole, and its game is its
        /// own again.</summary>
        [Test]
        public void EveryWayOutGivesTheGuestItsWholeSaveBack([ValueSource(nameof(Moments))] SharedBattle.Phases moment,
            [ValueSource(nameof(Ways))] string way)
        {
            if (moment == SharedBattle.Phases.Asked)
            {
                Guest();
                _battle.Apply(Start(), _now);
                Tick(); // asked for
                Tick(); // borrowed, and the battle is asked for
            }
            else GuestTo(moment);
            Assert.That(_game.Save, Is.Not.EqualTo(_game.Own));
            switch (way)
            {
                case "abort": Assert.That(_battle.Abort(_game, "the player left"), Is.Null); break;
                case "end": _battle.End(_game, "the link is gone"); break;
                case "load": case "title": _game.Leave(way); break;
                case "behind": _game.Lost = 3; break;
                case "own end": if (_game.InBattle) _game.Over(TapEvent.Escape, "flee"); else _battle.End(_game, null); break;
            }
            Tick();
            Assert.That(_game.Shared, Is.False, "no turn waits for another player");
            if (way == "end" || way == "behind") Assert.That(_game.Seats, Is.All.EqualTo(Owner.Game));
            Assert.That(_game.AtBarrier, Is.False, "nothing waits at the barrier");
            _game.Lost = 0;
            for (int i = 0; i < 4; i++) Tick();
            // it is played on alone, on the host's save, until it is over
            if (_game.InBattle)
            {
                Assert.That(_game.Save, Is.Not.EqualTo(_game.Own));
                _game.Over(TapEvent.Escape, "flee");
                for (int i = 0; i < 4; i++) Tick();
            }
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
            var told = Taken();
            Assert.That(told.Count(e => e.Kind == "restored"), Is.EqualTo(1));
            Assert.That(told.Count(e => e.Kind == "fault" || e.Kind == "ended"), Is.EqualTo(1), string.Join(",", told.Select(e => e.Kind)));
            Assert.That(_battle.Shared, Is.False);
            _battle.End(_game, null);
            Assert.That((_game.Armed, _game.Enforced, _battle.Idle), Is.EqualTo((false, false, true)));
        }

        /// <summary>A guest that has won and reads its results.</summary>
        private void GuestWon()
        {
            GuestTo(SharedBattle.Phases.Running);
            _game.Turn(1, 7);
            _game.Over(results: true);
            Tick();
            Assert.That(Kinds(), Is.EqualTo(new[] { "starting", "loaded", "began", "turn", "ended" }));
            Assert.That((_battle.Phase, _game.Borrowed), Is.EqualTo((SharedBattle.Phases.Armed, true)));
            _game.Calls.Clear();
        }

        /// <summary>The results are closed: the guest has its own save again, and what battle 1 brought.</summary>
        private void TheWinIsPaid()
        {
            Assert.That(_game.Borrowed, Is.True, "the results still pay into the host's save");
            _game.CloseResults();
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
            Tick();
            var restored = Taken().Single(e => e.Kind == "restored");
            Assert.That((restored.Battle, restored.Text, restored.Spoils.Gil, restored.Spoils.Ap[1]), Is.EqualTo((0x00070001u, "win", 120u, 34u)));
        }

        [Test]
        public void TheEndOfTheSharingLeavesAWinToItsResults()
        {
            _game.LateReturnCosts = true;
            GuestWon();
            _battle.End(_game, "the link is gone");
            for (int i = 0; i < 4; i++) Tick();
            Assert.That(_game.Calls, Has.None.EqualTo("return"), "the game gives the save back by itself");
            Assert.That(_battle.Idle, Is.False, "it is still looked at");
            TheWinIsPaid();
            Assert.That(_battle.Idle, Is.True);
        }

        [Test]
        public void AStartThatComesUnderTheResultsCostsNoWin([Values(false, true)] bool closedInTime)
        {
            _game.LateReturnCosts = true;
            GuestWon();
            var next = Start();
            (next.Battle, next.Save) = (0x00070002, BattleSyncFakeGame.Block(5));
            Assert.That(_battle.Apply(next, _now), Is.Null);
            for (int i = 0; i < (closedInTime ? 40 : 200) && _battle.Phase == SharedBattle.Phases.Asked; i++) Tick(0.1);
            if (closedInTime)
            {
                TheWinIsPaid();
                for (int i = 0; i < 40 && _battle.Phase == SharedBattle.Phases.Asked; i++) Tick(0.1);
                Assert.That((_battle.Phase, _battle.Battle, _game.Unborrowed), Is.EqualTo((SharedBattle.Phases.Loading, 0x00070002u, 0)));
                Assert.That(_game.Save, Is.EqualTo(next.Save));
                return;
            }
            var fault = Taken().Single();
            Assert.That((fault.Kind, fault.Battle, fault.Text), Is.EqualTo(("fault", 0x00070002u, "the battle could not start in time: the last shared battle is not over yet")));
            Assert.That((_battle.Phase, _game.Armed), Is.EqualTo((SharedBattle.Phases.Armed, true)));
            Assert.That(_game.Calls, Has.None.EqualTo("return"));
            for (int i = 0; i < 4; i++) Tick();
            TheWinIsPaid();
        }

        /// <summary>The results are closed and the next battle's borrow is granted in one update, and the sharing ends before
        /// either was read: that borrow has to go back too.</summary>
        [Test]
        public void ABorrowGrantedRightAfterTheResultsGoesBack()
        {
            GuestWon();
            Assert.That(_battle.Apply(Start(), _now), Is.Null);
            _battle.Tick(_game, _now); // asked for
            _game.CloseResults();
            _game.Step();
            Assert.That(_game.Borrowed, Is.True, "the next battle's");
            _battle.End(_game, null);
            for (int i = 0; i < 4; i++) Tick();
            Assert.That((_game.Borrowed, _battle.Idle), Is.EqualTo((false, true)));
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
            Assert.That(Taken().Where(e => e.Kind == "restored").Select(e => (e.Text, e.Spoils.Gil)), Is.EqualTo(new[] { ("win", 120u), ("abort", 0u) }));
        }

        /// <summary>Another battle started over the shared one: the borrow is still held, and nothing on it is won.</summary>
        [Test]
        public void ABattleThatWasThrownAwayIsNotOverForTheSave()
        {
            GuestTo(SharedBattle.Phases.Running);
            _game.Over(TapEvent.Aborted, "flee", results: true);
            Tick();
            Assert.That(Taken().Last().Text, Is.EqualTo("aborted"));
            _battle.End(_game, null);
            Assert.That(_game.Calls.Last(), Is.EqualTo("return"));
            _game.CloseResults();
            Tick();
            Assert.That((_battle.Idle, _game.LastExit), Is.EqualTo((true, "flee")));
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
        }

        /// <summary>The link closes in the frame of the win, before its end was read: only the native side knows of it, and an ask
        /// that comes after the end changes nothing there (save_borrow.rs).</summary>
        [Test]
        public void AWinNobodyHasReadYetIsPaidToo([Values(false, true)] bool abort)
        {
            GuestTo(SharedBattle.Phases.Running);
            _game.Over(results: true);
            if (abort) Assert.That(_battle.Abort(_game, "the player left"), Is.Null);
            else _battle.End(_game, "the link is gone");
            for (int i = 0; i < 4; i++) Tick();
            TheWinIsPaid();
        }

        /// <summary>Who leaves a battle that still runs gets nothing for it, however often the save is asked for.</summary>
        [Test]
        public void ABattleLeftBeforeItsEndBringsNothing()
        {
            GuestTo(SharedBattle.Phases.Running);
            Assert.That(_battle.Abort(_game, "the player left"), Is.Null);
            Tick();
            _game.Over(results: true);
            Tick();
            _battle.End(_game, null);
            Tick();
            _game.CloseResults();
            Tick();
            Assert.That(_game.LastExit, Is.EqualTo("abort"));
            Assert.That(_game.Save, Is.EqualTo(_game.Own));
        }

        [Test]
        public void AStoppedGameIsLetGoOf()
        {
            GuestTo(SharedBattle.Phases.Running);
            Taken();
            _game.Running = false;
            _battle.Tick(_game, ++_now);
            Assert.That(Taken().Select(e => (e.Kind, e.Text)), Is.EqualTo(new[] { ("fault", "the game stopped") }));
            Assert.That((_battle.Idle, _battle.Role), Is.EqualTo((true, SharedBattle.Roles.None)));
            _battle.Tick(null, ++_now);
        }

        /// <summary>For a mod that forgot: from the Start on, and not from when this game had loaded.</summary>
        [Test]
        public void ABattleNobodyLetsBeginIsPlayedAlone([Values(false, true)] bool host)
        {
            Assert.That(SharedBattle.BarrierSeconds, Is.EqualTo(300), "well behind the mod's own 120 s, whose clock leaves out up to 60 s for each quiet player");
            double start = _now;
            if (host)
            {
                Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, 0), Is.Null);
                Assert.That(_battle.Seat(_game, Seats(true)), Is.Null);
                _game.OwnBattle();
                Tick();
                start = _now;
            }
            else GuestTo(SharedBattle.Phases.Loading);
            Tick(25); // (a slow load)
            _game.Loaded();
            Tick(299 - (_now - start));
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Loaded));
            Tick(2);
            Assert.That(Taken().Last().Text, Is.EqualTo("nobody let the battle begin"));
            Assert.That(_game.AtBarrier, Is.False);
        }

        [Test]
        public void ABattleThatBeginsByItselfIsNoSharedOne()
        {
            GuestTo(SharedBattle.Phases.Loading);
            Taken();
            _game.BeginsEarly();
            Tick();
            Assert.That(Taken().Select(e => (e.Kind, e.Text)), Is.EqualTo(new[] { ("fault", "the battle began before Go") }));
        }

        [Test]
        public void AModThatNeverPollsLosesTheBattle()
        {
            HostRuns();
            for (int i = 0; i < SharedBattle.MostEvents; i++) _game.Turn(0, 1);
            Tick();
            Tick();
            Assert.That(_battle.Role, Is.EqualTo(SharedBattle.Roles.None));
            Assert.That(Taken().Last().Text, Is.EqualTo("the mod does not read its events"));
        }

        [Test]
        public void NoFrameWithoutABattleAsksTheGameForAnything()
        {
            for (int i = 0; i < 5; i++) Tick();
            Assert.That((_battle.Idle, _game.Calls.Count), Is.EqualTo((true, 0)));
        }

        // ---- commands -----------------------------------------------------------------------------------------------

        /// <summary>A command block: the actor and its entries (id, picked, targets).</summary>
        internal static byte[] Block(int actor, params (int Id, int Picked, uint Targets)[] entries)
        {
            var b = new byte[FfxGame.BattleSyncCommandBlock];
            (b[0], b[3]) = ((byte)actor, (byte)entries.Length);
            for (int k = 0; k < entries.Length; k++)
            {
                int at = 8 + 16 * k;
                BitConverter.GetBytes((ushort)entries[k].Id).CopyTo(b, at);
                BitConverter.GetBytes((ushort)entries[k].Picked).CopyTo(b, at + 2);
                BitConverter.GetBytes(entries[k].Targets).CopyTo(b, at + 8);
            }
            return b;
        }
        private static byte[] Attack(int actor) => Block(actor, (0x3000, 0xFF, 1u << 0x14));

        private string Give(int actor, byte[] block, uint turn = 1, uint point = 0, int gil = 0, bool own = false) =>
            _battle.Command(_game, turn, actor, point, block, gil, own);

        [Test]
        public void OnlyWhoHasTheSeatCommands()
        {
            Assert.That(Give(1, Attack(1)), Is.EqualTo(SharedBattle.NoBattle));
            HostRuns();
            _game.Turn(1, 1);
            Tick();
            Assert.That(Give(0, Attack(0)), Is.EqualTo("the actor is this player's"), "from another game");
            Assert.That(Give(2, Attack(2)), Is.EqualTo("the actor has no other player"));
            Assert.That(Give(1, Attack(1), own: true), Is.EqualTo("the actor is not this player's"));
            foreach (int none in new[] { -1, 0x12, 0x13, 0x1C, 30, 255 }) Assert.That(Give(none, null), Does.StartWith("no actor"));
            Assert.That(_game.Submitted, Is.Empty);
            Assert.That(Give(1, Attack(1), gil: 40), Is.Null);
            Assert.That(Give(0, null, own: true), Is.Null, "this player's time is up");
            Assert.That(_game.Submitted.Select(c => (c.Turn, c.Actor, c.Point, c.Block == null, c.Gil)),
                Is.EqualTo(new[] { (1u, 1u, 1u, false, 40), (1u, 0u, 1u, true, 0) }));
        }

        [Test]
        public void EachMenuPointTakesItsFirstCommand()
        {
            HostRuns();
            _game.Turn(1, 1);
            _game.Point(1);
            Tick();
            Assert.That(Give(1, Attack(1), point: 1), Is.Null);
            Assert.That(Give(1, null, point: 1), Is.EqualTo("that menu point has its command"));
            Assert.That(Give(1, null, point: 3), Is.Null, "one for later");
            Assert.That(Give(1, null), Is.Null, "without a number: the first that has none");
            Assert.That(Give(1, null), Is.Null);
            Assert.That(_game.Submitted.Select(c => c.Point), Is.EqualTo(new[] { 1u, 3u, 2u, 4u }));

            Assert.That(Give(1, null, 1 + SharedBattle.TurnsAhead), Is.Null);
            Assert.That(Give(1, null, 2 + SharedBattle.TurnsAhead), Is.EqualTo("the turn is too far ahead"));
            Assert.That(Give(1, null, uint.MaxValue), Is.EqualTo("the turn is too far ahead"));
            Assert.That(Give(1, null, 0), Is.EqualTo("the turn is too far ahead"));
            _game.Turn(0, 2);
            Tick();
            Assert.That(Give(1, null, 1), Is.EqualTo("that turn is over"));
        }

        [Test]
        public void AChoiceMadeHereIsTheMenuPointsCommand()
        {
            HostRuns();
            _game.Turn(0, 1);
            _game.Point(0);
            _game.Choose(0, Attack(0));
            Tick();
            Assert.That(Give(0, null, point: 1, own: true), Is.EqualTo("that menu point has its command"), "the time ran out too late");
            _game.Point(0);
            Tick();
            Assert.That(Taken().Where(e => e.Kind == "menu").Select(e => e.Point), Is.EqualTo(new[] { 1u, 2u }));
        }

        [TestCase(Reject.Late, "that turn is over")]
        [TestCase(Reject.Full, "too many commands wait")]
        [TestCase(Reject.Bad, "the game refused the command")]
        [TestCase(Reject.Duplicate, "that menu point has its command")]
        [TestCase(Reject.Far, "the turn is too far ahead")]
        [TestCase(Reject.NoBattle, "no shared battle runs")]
        public void WhatTheGameRefusesMayBeGivenAgain(Reject answer, string why)
        {
            HostRuns();
            _game.Turn(1, 1);
            Tick();
            _game.SubmitAnswer = answer;
            Assert.That(Give(1, null, point: 1), Is.EqualTo(why));
            _game.SubmitAnswer = Reject.None;
            Assert.That(Give(1, null, point: 1), Is.Null);
        }

        /// <summary>Every game of the battle finds the same command unfit at the same menu point, so each gives the plain one
        /// itself: a word from the host could come before another game is there, and would be lost.</summary>
        [Test]
        public void AnUnfitCommandBecomesThePlainOneInEveryGame()
        {
            HostRuns();
            _game.Turn(1, 1);
            _game.Point(1);
            Tick();
            Taken();
            Assert.That(Give(1, Attack(1), point: 1), Is.Null);
            _game.Unfit(1, FfxGame.BattleSyncUnfit.Target);
            Assert.That(Give(1, Attack(1), point: 1), Is.EqualTo("that menu point has its command"), "nor before the frame that sees it");
            Tick();
            Assert.That(_game.Submitted.Select(c => (c.Turn, c.Actor, c.Point, c.Block == null)), Is.EqualTo(new[] { (1u, 1u, 1u, false), (1u, 1u, 1u, true) }));
            var told = Taken().Single();
            Assert.That((told.Kind, told.Turn, told.Actor, told.Point, told.Text), Is.EqualTo(("unfit", 1u, 1u, 1u, "it cannot have those targets now")));
            Assert.That(Give(1, Attack(1), point: 1), Is.EqualTo("that menu point has its command"), "and nothing takes its place");
            Assert.That(_battle.Phase, Is.EqualTo(SharedBattle.Phases.Running));
        }

        [Test]
        public void EveryReasonForAnUnfitCommandHasItsWords()
        {
            var words = Enum.GetValues(typeof(FfxGame.BattleSyncUnfit)).Cast<FfxGame.BattleSyncUnfit>().Select(SharedBattle.Say).ToArray();
            Assert.That(words, Is.Unique.And.None.EqualTo(SharedBattle.Say((FfxGame.BattleSyncUnfit)99)));
        }

        [Test]
        public void TheGamesOwnCommandsAreGood()
        {
            void Good(int actor, params (int, int, uint)[] entries) =>
                Assert.That(SharedBattle.BadCommand(actor, Block(actor, entries), 0), Is.Null, entries[0].ToString());
            Good(0, (0x3000, 0xFF, 1u << 0x14));                                   // attack
            Good(0, (0x3001, 0x2000, 1u));                                         // an item
            Good(3, (0x3002, 5, 0));                                               // a switch
            Good(1, (0x3003, 8, 0));                                               // a summon
            Good(1, (0x3004, 0x5000, 0));                                          // a weapon
            Good(5, (0x3029, 0x3040, 1u << 0x14), (0x3041, 0xFF, 1u << 0x15));     // two spells
            Good(6, (0x311E, 0x2001, 1u), (0x2002, 0xFF, 1u));                     // a mix
            Good(0x14, (0x4003, 0, 1u));                                           // a monster's own: 0 for nothing picked
            Good(0x1B, (0x6005, 0xFF, 7u));
            Assert.That(SharedBattle.BadCommand(0, new byte[72], 0), Is.Null, "the plain one");
        }

        [Test]
        public void WrongCommandsAreRefusedWithAReason()
        {
            void Bad(string why, int actor, byte[] block, int gil = 0) =>
                Assert.That(SharedBattle.BadCommand(actor, block, gil), Does.StartWith(why));
            foreach (int length in new[] { 0, 1, 71, 73, 4096 }) Bad("a command has 72 bytes", 0, new byte[length]);
            Bad("the command is another actor's", 1, Attack(0));
            var four = Attack(0);
            four[3] = 4;
            Bad("the command has too many entries", 0, four);
            Bad("the gil", 0, Attack(0), -1);
            Bad("the gil", 0, Attack(0), 1_000_000_000);
            foreach (int id in new[] { 0, 0xFF, 5, 0x1000, 0x2000, 0x3140, 0x4000, 0x5000, 0x6000, 0x8000, 0xFFFF })
                Bad("the actor has no command", 0, Block(0, (id, 0xFF, 1)));
            foreach (int id in new[] { 0, 0xFF, 0x2000, 0x3140, 0x412C, 0x60F7, 0x7000 })
                Bad("the actor has no command", 0x14, Block(0x14, (id, 0xFF, 1)));
            foreach (int picked in new[] { 0x12, 0x100, 0x2070, 0x3140, 0x4000, 0x50C8, 0xFFFF })
                Bad("nobody can pick", 0, Block(0, (0x3001, picked, 1)));
            foreach (int picked in new[] { 1, 0x2000, 0x4001 }) Bad("nobody can pick", 0x14, Block(0x14, (0x4000, picked, 1)));
            foreach (int slot in new[] { 0x12, 0x13, 0x1C, 0x1F }) Bad("a target is no actor", 0, Block(0, (0x3000, 0xFF, 1u << slot)));
        }

        /// <summary>Whatever comes, there is an answer and no exception, and what is let through is within the game's tables.</summary>
        [Test]
        public void NoBytesGetPastTheCheck()
        {
            HostRuns();
            _game.Turn(1, 1);
            Tick();
            var random = new Random(611);
            int good = 0;
            for (int n = 0; n < 20000; n++)
            {
                byte[] b;
                if (n % 4 == 0) { b = new byte[random.Next(0, 150)]; random.NextBytes(b); }
                else
                {
                    b = Attack(1);
                    for (int k = random.Next(1, 4); k > 0; k--) b[random.Next(b.Length)] = (byte)random.Next(256);
                }
                int before = _game.Submitted.Count;
                string why = Give(1, b, (uint)random.Next(0, 70), (uint)random.Next(0, 4), random.Next(-5, 5));
                Assert.That(why == null, Is.EqualTo(_game.Submitted.Count == before + 1));
                if (why != null) { Assert.That(why, Is.Not.Empty); continue; }
                good++;
                Assert.That((b.Length, b[0]), Is.EqualTo((72, (byte)1)));
                Assert.That(b[3], Is.LessThanOrEqualTo(3));
                for (int k = 0; k < b[3]; k++)
                {
                    int id = BitConverter.ToUInt16(b, 8 + 16 * k);
                    Assert.That(id >= 0x3000 && id < 0x3140 || k > 0 && id >= 0x2000 && id <= 0x206F, Is.True, $"0x{id:x4}");
                    Assert.That(BitConverter.ToUInt32(b, 16 + 16 * k) & ~SharedBattle.TargetBits, Is.Zero);
                }
            }
            Assert.That(good, Is.GreaterThan(50), "the fuzz reaches the game too");
        }

        // ---- monsters -----------------------------------------------------------------------------------------------

        private static FfxGame.BattleFiendMove Move(int id, FfxGame.BattleFiendScope scope, params uint[] targets) =>
            new FfxGame.BattleFiendMove { Id = id, Mp = 4, Usable = true, Scope = scope, Targets = targets };

        [Test]
        public void AMonstersCommandIsOneOfItsMovesChoices()
        {
            var tired = Move(0x3005, FfxGame.BattleFiendScope.One, 1);
            tired.Usable = false;
            var moves = new[]
            {
                Move(0x4001, FfxGame.BattleFiendScope.One, 1, 2, 4), Move(0x6002, FfxGame.BattleFiendScope.Group, 3, 4),
                Move(0x4003, FfxGame.BattleFiendScope.Self, 1u << 0x14), Move(0x4004, FfxGame.BattleFiendScope.None, 0), tired,
            };
            void Gives(int id, uint targets, uint hit)
            {
                byte[] block = SharedBattle.FiendCommand(moves, 0x14, id, targets, out string why);
                Assert.That(block, Is.EqualTo(Block(0x14, (id, 0, hit))), why);
                Assert.That(SharedBattle.BadCommand(0x14, block, 0), Is.Null, "the other games take it");
            }
            Gives(0x4001, 2, 2);
            Gives(0x6002, 3, 3);
            Gives(0x6002, 2, 3); // one of a group: the group
            Gives(0x4003, 0, 1u << 0x14);
            Gives(0x4003, 1u << 0x14, 1u << 0x14);
            Gives(0x4004, 0, 0);
            void Refuses(int id, uint targets, string reason)
            {
                Assert.That(SharedBattle.FiendCommand(moves, 0x14, id, targets, out string why), Is.Null);
                Assert.That(why, Is.EqualTo(reason));
            }
            Refuses(0x4001, 0, "the move needs a target");
            Refuses(0x4001, 3, "the move cannot be given those targets");
            Refuses(0x4001, 8, "the move cannot be given those targets");
            Refuses(0x6002, 7, "the move cannot be given those targets");
            Refuses(0x4004, 1, "the move cannot be given those targets");
            Refuses(0x3005, 1, "the move cannot be used now");
            Refuses(0x4009, 1, "the monster has no move 0x4009");
            Assert.That(SharedBattle.FiendCommand(null, 0x14, 0x4001, 1, out string none), Is.Null);
            Assert.That(none, Is.EqualTo(SharedBattle.NoFiend));
        }

        // ---- refusals -----------------------------------------------------------------------------------------------

        [Test]
        public void CallsAtTheWrongTimeAreRefused()
        {
            Assert.That(_battle.Seat(_game, Seats(true)), Is.EqualTo(SharedBattle.NotArmed));
            Assert.That(_battle.Apply(Start(), _now), Is.EqualTo("only a guest applies a start"));
            Assert.That(_battle.Go(_game, 0), Is.EqualTo(SharedBattle.NoBattle));
            Assert.That(_battle.Abort(_game, "x"), Is.EqualTo(SharedBattle.NoBattle));
            foreach (uint rules in new uint[] { 4, 8, 0x10, 0x20, 0x40, 0x100 })
                Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, rules), Does.StartWith("this game does not play by the rules"));
            _game.ArmRefused = true;
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, 0), Is.EqualTo("the game cannot share battles"));
            Assert.That((_battle.Role, _game.Enforced), Is.EqualTo((SharedBattle.Roles.None, false)));
            _game.ArmRefused = false;

            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Guest, 0), Is.Null);
            Assert.That(_battle.Apply(Start(), _now), Does.StartWith("say who plays whom first"));
            _battle.Seat(_game, Seats(false));
            Assert.That(_battle.StartMessage(_game, 1, 0, new uint[31], out string why), Is.Null);
            Assert.That(why, Is.EqualTo("only a host has a start to send"));
            Assert.That(_battle.Apply(Start(), _now), Is.Null);
            Assert.That(_battle.Apply(Start(), _now), Is.EqualTo("a shared battle runs"));
            Assert.That(_battle.Arm(_game, SharedBattle.Roles.Host, 0), Is.EqualTo("a shared battle runs"));

            Make();
            _battle.Arm(_game, SharedBattle.Roles.Host, 0);
            Assert.That(_battle.StartMessage(_game, 1, 0, new uint[31], out why), Is.Null);
            Assert.That(why, Is.EqualTo("no battle waits to be shared"));
            _game.OwnBattle();
            Tick();
            Assert.That(_battle.StartMessage(_game, 0, 0, new uint[31], out why), Is.Null);
            Assert.That(why, Is.EqualTo("the battle needs a number"));
            Assert.That(_battle.StartMessage(_game, 1, BattleStart.AwayTakeover, new uint[31], out why), Is.Null);
            Assert.That(why, Does.StartWith("this game does not play with the flags"));
        }

        [Test]
        public void AStartWithRulesThisGameDoesNotPlayIsRefused()
        {
            var s = Start();
            Assert.That(SharedBattle.Unplayable(s), Is.Null);
            foreach (byte rule in new[] { BattleStart.RallyCall, BattleStart.Pursuers, BattleStart.FullParty, BattleStart.Pvp })
            {
                s.Rules = rule;
                Assert.That(SharedBattle.Unplayable(s), Does.StartWith("this game does not play by the rules"));
            }
            s.Rules = SharedBattle.KnownRules;
            Assert.That(SharedBattle.Unplayable(s), Is.Null);
            s.Flags |= BattleStart.AwayTakeover;
            Assert.That(SharedBattle.Unplayable(s), Is.EqualTo("this game does not take over for players who are away"));
            Guest();
            Assert.That(_battle.Apply(s, _now), Is.EqualTo("this game does not take over for players who are away"));
            Assert.That(_game.Calls, Has.None.EqualTo("borrow"));
        }

        [Test]
        public void ARefusedSaveIsSaidOnce()
        {
            GuestTo(SharedBattle.Phases.Running);
            _game.SaveRefused("Saving is off during a shared multiplayer battle.");
            Tick();
            Tick();
            Assert.That(_notices, Is.EqualTo(new[] { "Saving is off during a shared multiplayer battle." }));
        }
    }
}
