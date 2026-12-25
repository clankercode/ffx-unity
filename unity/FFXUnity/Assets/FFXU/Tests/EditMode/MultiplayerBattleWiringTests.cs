// FFXU (lane mp-plugin-integrate): the Overdrives (lib/overdrive.lua) in the multiplayer mod's shared battles: whole mods joined
// by a relay, each over the made-up battle of MultiplayerCoopTests and the made-up mini-games of MultiplayerOverdriveTests.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;
using static FFXU.Tests.MultiplayerCoopTests;
using Native = FFXU.Tests.MultiplayerOverdriveTests.Native;

namespace FFXU.Tests
{
    public sealed class MultiplayerBattleWiringTests
    {
        private const uint First = (9u << 16) + 1;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-wiring-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        /// <summary>This player's FFXU shares Overdrives, and the player plays each of theirs for some frames.</summary>
        private static void Scores(Player p, int frames = 5)
        {
            var native = new Native { Charge = n => p.Mod.Budget.Charge(n) };
            p.Game.Scores = native;
            p.Mod.Script.Globals["OD"] = DynValue.NewTable(native.Api(p.Mod.Script));
            int up = 0;
            p.Acts = me =>
            {
                int chr = native.Up;
                if (chr < 0 || native.Waits(chr) || !me.Game.Going) { up = 0; return; }
                if (++up < frames) return;
                up = 0;
                native.Play(chr, Result(chr, me.Id));
            };
        }

        /// <summary>What a player scores: another in every game that plays it.</summary>
        private static byte[] Result(int chr, uint id) => chr == 4 ? MultiplayerOverdriveTests.Reel(time: id) : MultiplayerOverdriveTests.Limit((byte)chr, count: 1, x: id / 8f);

        private Table_ Room(int count = 3, string settings = "{}", int frames = 5, Action<Player> before = null, bool join = true)
        {
            var t = new Table_(_dir, count, settings, join, before: p => { Scores(p, frames); before?.Invoke(p); });
            foreach (var p in t.Players) p.Pick = MultiplayerCoopTests.Game.Overdrive;
            return t;
        }

        private static List<string> Dealt(Player p) => p.Game.Scores.Dealt.Select(d => d.Chr + "/" + d.Seq + " " + d.Result).ToList();

        /// <summary>Every command of the party's is an Overdrive: who commands plays it, and all games go on with that result.</summary>
        [Test]
        public void EveryGameGoesOnWithTheScoreOfWhoCommands([Values(2, 3, 4)] int count, [Values(false, true)] bool takeTurns, [Values(0, 20)] int turnFrames)
        {
            using var t = Room(count, takeTurns ? "{\"take_turns\":true}" : "{}", before: p => p.Game.TurnFrames = turnFrames);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends everywhere");
            t.Frames(20);
            t.Same();
            int scored = t.Players[0].Game.Scores.Dealt.Count;
            Assert.That(scored, Is.GreaterThan(5), "Tidus, Auron, Wakka and Lulu all had one");
            foreach (var p in t.Players)
            {
                Assert.That(Dealt(p), Is.EqualTo(Dealt(t.Players[0])), p.Name);
                Assert.That(p.Game.Scores.Dealt.All(d => d.From is "player" or "owner"), Is.True, p.Name + ": no miss, no timeout");
                Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
            }
            Assert.That(t.Players.Sum(p => p.Game.Scores.Dealt.Count(d => d.From == "player")), Is.EqualTo(scored), "each was played in one game");
            Assert.That(t.Of(11).Count + t.Of(12).Count, Is.GreaterThanOrEqualTo(scored));
            Assert.That(t.Of(11).All(m => m.Payload.Length == 22) && t.Of(12).All(m => m.Payload.Length == 302), Is.True);
            // and it was played by who gave the command: taking turns that is mostly not whose character it is
            var commanded = new Dictionary<int, uint>();
            int others = 0;
            foreach (var m in t.Battle)
            {
                if (m.Payload[0] == 4) commanded[m.Payload[9]] = m.From;
                if (m.Payload[0] != 11 && m.Payload[0] != 12) continue;
                int chr = m.Payload[5];
                Assert.That(m.From, Is.EqualTo(commanded[chr]), "character " + chr);
                if (m.From != t.Players[chr % count].Id) others++;
            }
            Assert.That(others > 0, Is.EqualTo(takeTurns), others + " by a player who does not have the character");
        }

        // ---- the host's role while a battle is shared (lib/handover.lua) -------------------------------------------------------

        private static byte[] Pending(uint epoch, byte reason) =>
            FakeRelay.Body(0x9B, w => { w.Write((ushort)0); w.Write(epoch); w.Write(reason); w.Write(9u); w.Write(0u); w.Write(8000u); });
        private static byte[] Offer(uint epoch, string ctx) =>
            FakeRelay.Body(0x9C, w => { w.Write((ushort)0); w.Write(epoch); w.Write((ushort)1); w.Write(3000u); FakeRelay.Blob(w, FakeRelay.FromHex(ctx)); });
        private static byte[] Settled(uint epoch, byte outcome) =>
            FakeRelay.Body(0x9D, w => { w.Write((ushort)0); w.Write(epoch); w.Write(outcome); w.Write(9u); w.Write((byte)0); FakeRelay.Blob(w, new byte[0]); });

        /// <summary>What a player answered to the offers of the role: the epoch, the answer (0 no, 1 yes) and why.</summary>
        private static List<string> Answers(Player p) => p.Dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 0x18)
            .Select(b => BitConverter.ToUInt32(b, 3) + " " + b[9] + " " + b[10]).ToList();

        /// <summary>Two parts of the mod can tell the relay which battle its host is in: it hears it once, before the Start, and the end once.</summary>
        [Test]
        public void TheRelayHearsOfABattleOnce([Values(false, true)] bool handoverRoom)
        {
            using var t = Room();
            if (handoverRoom) t.ToAll(Settled(1, 3));
            t.Frames(10);
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends everywhere");
            t.Frames(60);
            Assert.That(t.Contexts.Select(c => c.Substring(c.IndexOf(':') + 1)), Is.EqualTo(new[] { "01" + FakeRelay.Hex(BitConverter.GetBytes(First)), "" }));
            Assert.That(t.Contexts[0], Does.StartWith("0:"), "before anything of the battle");
        }

        /// <summary>Nobody can go on with a battle whose host is gone, so a guest in it does not take the role; after it they do.</summary>
        [Test]
        public void AGuestInABattleTakesTheHostsRoleOnlyAfterIt()
        {
            using var t = Room();
            t.ToAll(Settled(1, 3));
            t.Fight();
            string ctx = "01" + FakeRelay.Hex(BitConverter.GetBytes(First));
            var yuna = t["Yuna"];
            yuna.Coming.Enqueue(Pending(2, 3)); // the host does not answer, and is still there
            yuna.Coming.Enqueue(Offer(2, ctx));
            t.Frames(10);
            Assert.That(Answers(yuna), Is.EqualTo(new[] { "2 0 1" }), "not in this battle");
            yuna.Coming.Enqueue(Settled(2, 0));
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle goes on and ends everywhere");
            t.Frames(60);
            t.Same();
            yuna.Coming.Enqueue(Pending(3, 3));
            yuna.Coming.Enqueue(Offer(3, ""));
            t.Frames(10);
            Assert.That(Answers(yuna), Is.EqualTo(new[] { "2 0 1", "3 1 0" }), "and now they can");
        }

        /// <summary>FFXU shares the Overdrives of a battle that began while they were held: a host holds them before, a guest does not.</summary>
        [Test]
        public void AHostStandsByBeforeItsBattleAndAGuestDoesNot()
        {
            using var t = Room();
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t.Frames(20);
            Assert.That(t["Tidus"].Game.Scores.Calls, Is.EqualTo(new[] { "arm 0 1 2 3 4 5 6 in any for 60" }));
            foreach (string name in new[] { "Yuna", "Wakka" }) Assert.That(t[name].Game.Scores.Calls, Is.Empty, name);
            // and no more when somebody is there with whom nothing can be shared
            t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(60, "Desktop")));
            t.Until(() => t.Players.All(p => p.Game.Role == null), "nothing is armed");
            Assert.That((t["Tidus"].Game.Scores.Held, t["Tidus"].Game.Scores.Calls.Last()), Is.EqualTo((false, "disarm")));
        }

        /// <summary>A host whose FFXU did not hold them as the battle began keeps it to itself: the guests would wait a minute for each.</summary>
        [Test]
        public void ABattleThatBeganUnheldIsNotShared()
        {
            using var t = Room(before: p => { if (p.Name == "Tidus") p.Game.Scores.Refuses = "the overdrives are held by another"; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => !t["Tidus"].Game.Shared, "it is his alone");
            t.Frames(100);
            Assert.That(t.Of(1), Is.Empty, "no Start");
            Assert.That(t["Tidus"].Game.Aborted, Does.Contain("Overdrives cannot be shared"));
            foreach (var p in t.Players) Assert.That((p.Game.Scores.Held, p.Game.Scores.Running), Is.EqualTo((false, false)), p.Name);
        }

        /// <summary>A guest whose FFXU does not hold them stays out of the battle, and the others play it.</summary>
        [Test]
        public void AGuestWhoCannotHoldThemStaysOut()
        {
            using var t = Room(before: p => { if (p.Name == "Yuna") p.Game.Scores.Refuses = "no"; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the others play it");
            t.Same("Tidus", "Wakka");
            Assert.That((t["Yuna"].Game.Borrowed, t["Yuna"].Game.Scores.Held), Is.EqualTo((false, false)));
            Assert.That(t.Of(9).Single().Payload[5], Is.EqualTo(9), "refused");
            Assert.That(t["Yuna"].Log, Does.Contain("Overdrives cannot be shared"));
        }

        /// <summary>However a shared battle ends early, FFXU is told to let go of its Overdrives: by itself it does not.</summary>
        [Test]
        public void EveryEarlyEndLetsGoOfThem([Values("the button", "a fault", "the link", "out of the room", "a save is loaded", "FFXU lets go", "network mods off", "the host ends it",
            "the host is gone", "the host's own")] string how, [Values(false, true)] bool up)
        {
            using var t = Room(frames: 100000, before: p => p.Game.Turns = 100000);
            var (tidus, yuna) = (t["Tidus"], t["Yuna"]);
            var who = how == "the host's own" ? tidus : yuna;
            if (!up) foreach (var p in t.Players) p.Pick = 0x30;
            t.Fight();
            if (up) t.Until(() => t.Players.All(p => p.Game.Scores.Up == 0), "Tidus's own is up everywhere, and nobody ends it");
            Assert.That((who.Game.Scores.Held, who.Game.Scores.Running), Is.EqualTo((true, true)));
            int before = who.Game.Scores.Calls.Count;
            switch (how)
            {
                case "the button": yuna.Click("Leave the shared battle", yuna.Hud); break;
                case "the host's own": tidus.Click("End the shared battle", tidus.Hud); break;
                case "a fault": yuna.Game.Alone("the game threw it away"); break;
                case "the link": yuna.Link.Close("the network went"); break;
                case "out of the room": yuna.Click("Leave the room"); break;
                case "a save is loaded": yuna.Game.Leave(); break;
                case "FFXU lets go": yuna.Game.LetGo(); break;
                case "network mods off": yuna.Game.Allowed = false; yuna.Game.LetGo(); yuna.Game.Scores.Stop("network mods are off"); break;
                case "the host ends it": tidus.Click("End the shared battle", tidus.Hud); break;
                case "the host is gone": t.ToAll(FakeRelay.MemberLeft(9, 0), 9); break;
            }
            t.Until(() => !who.Game.Shared && !who.Game.Scores.Running, "it is shared no more, and neither are its Overdrives", 100);
            t.Frames(3);
            if (how != "network mods off") Assert.That(who.Game.Scores.Calls.Skip(before), Does.Contain("disarm"));
            Assert.That(who.Game.Scores.Up is -1 or 0 && !who.Game.Scores.Waits(0), Is.True, "nothing waits for a result");
            if (who != tidus) Assert.That(who.Game.Scores.Held, Is.False);
        }

        /// <summary>FFXU lets go of the Overdrives alone: then our game has another battle than the rest, so it leaves theirs.</summary>
        [Test]
        public void ABattleWhoseOverdrivesAreLetGoOfIsLeft()
        {
            using var t = Room(before: p => p.Game.Turns = 40);
            t.Fight();
            t["Yuna"].Game.Scores.Stop("the game let go of the overdrives");
            t.Until(() => !t["Yuna"].Game.Shared, "Yuna plays on alone", 100);
            Assert.That(t["Yuna"].Game.Aborted, Does.Contain("the game let go of the overdrives"));
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the others play it to its end");
            t.Same("Tidus", "Wakka");
            Assert.That(t.Of(9).Select(m => m.From), Is.EqualTo(new[] { 7u }));
        }

        /// <summary>A score of somebody who does not command the character counts in no game, the host's word included.</summary>
        [Test]
        public void AScoreCountsOnlyFromWhoCommands([Values(false, true)] bool takeTurns, [Values("the host", "another player", "a watcher")] string who)
        {
            using var t = Room(3, takeTurns ? "{\"take_turns\":true}" : "{}", frames: 40);
            t.Fill(4);
            t.Fight();
            // Yuna's is the second turn, or Auron's, whom Wakka has: a stranger to it sends one for every character, early and again
            uint from = who == "the host" ? 9u : who == "another player" ? 12u : 30u;
            byte[] theirs = MultiplayerOverdriveTests.Limit(0, x: 3.25f, battle: First), more = MultiplayerOverdriveTests.Limit(2, x: 3.25f, battle: First);
            var mine = new HashSet<string>(Dealt(t.Players[0]));
            for (int i = 0; i < 40; i++)
            {
                if (from != 9) t.Relay(from, 0, 3, MultiplayerOverdriveTests.With(theirs, 6, (byte)(1 + i / 20)));
                if (from != 12) t.Relay(from, 0, 3, more);
                t.Frames(10);
            }
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Same();
            foreach (var p in t.Players)
            {
                Assert.That(Dealt(p), Is.EqualTo(Dealt(t.Players[0])), p.Name);
                if (!takeTurns) Assert.That(Dealt(p).Any(d => d.Contains(FakeRelay.Hex(BitConverter.GetBytes(3.25f)))), Is.False, p.Name);
            }
        }

        /// <summary>The last turn's Overdrive ends the battle here: its score is out before the End, and nobody waits for it.</summary>
        [Test]
        public void TheScoreThatEndsTheBattleReachesTheOthers([Values(3, 10, 12)] int turns)
        {
            using var t = Room(3, before: p => p.Game.Turns = turns);
            t.Fight();
            double from = t.Now;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends everywhere", 1500);
            t.Same();
            Assert.That(t.Now - from, Is.LessThan(20000), "nobody waited for the time to run out");
            foreach (var p in t.Players) Assert.That(Dealt(p), Is.EqualTo(Dealt(t.Players[0])), p.Name);
        }

        /// <summary>The game tells the last score and the end in the very same frame: the score still goes out, and before the End.</summary>
        [Test]
        public void AScoreToldTogetherWithTheEndIsStillSent()
        {
            using var t = Room(3, before: p => p.Game.Turns = 10); // (the tenth turn is Tidus's own again)
            var tidus = t["Tidus"];
            var native = tidus.Game.Scores;
            tidus.Acts = me =>
            {
                int chr = native.Up;
                if (chr < 0 || native.Waits(chr) || !me.Game.Going) return;
                native.Play(chr, Result(chr, me.Id));
                if (me.Game.Turn == 10) me.Game.Tick(); // (it is over before the mod has its frame)
            };
            t.Fight();
            double from = t.Now;
            t.Until(() => tidus.Game.Over, "the host's is over", 1500);
            t.Until(() => t.Players.All(p => p.Game.Over), "and everybody's", 1500);
            Assert.That(t.Now - from, Is.LessThan(20000), "nobody waited for the time to run out");
            t.Same();
            foreach (var p in t.Players) Assert.That(Dealt(p), Is.EqualTo(Dealt(tidus)), p.Name);
            Assert.That(t.Battle.FindLastIndex(m => m.Payload[0] == 11), Is.LessThan(t.Battle.FindIndex(m => m.Payload[0] == 7)), "before the End");
        }

        /// <summary>A host who waits for a battle holds them already: out of the room they are let go of, with no battle to end.</summary>
        [Test]
        public void AHostWhoStandsByLetsGoOnTheWayOut([Values("leaves", "the link", "the room closes")] string how)
        {
            using var t = Room();
            var tidus = t["Tidus"];
            t.Until(() => tidus.Game.Scores.Held, "he stands by");
            switch (how)
            {
                case "leaves": tidus.Click("Leave the room"); break;
                case "the link": tidus.Link.Close("the network went"); break;
                case "the room closes": tidus.Coming.Enqueue(FakeRelay.RoomLeft(4)); break;
            }
            t.Until(() => !tidus.Game.Scores.Held, "he lets go", 100);
            t.Frames(100);
            Assert.That((tidus.Game.Scores.Held, tidus.Game.Scores.Calls.Last()), Is.EqualTo((false, "disarm")), "and asks for them no more");
        }

        /// <summary>All games in the room share Overdrives or none does.</summary>
        [Test]
        public void ARoomWithAGameThatCannotShareThemSharesNoBattles([Values("Tidus", "Yuna")] string without)
        {
            using var t = new Table_(_dir, 2, before: p => { if (p.Name != without) Scores(p); });
            t.Until(() => t.Players.All(p => p.Text.Contains("cannot share Overdrives")), "both are told", 200);
            Assert.That(t.Players.All(p => p.Game.Role == null), Is.True);
        }

        /// <summary>A player whose seats move while theirs is up: the host decides it for all.</summary>
        [Test]
        public void AnOverdriveWhosePlayerLeavesIsTheHostsToEnd()
        {
            using var t = Room(3, frames: 100000);
            var yuna = t["Yuna"];
            foreach (var p in t.Players) if (p != yuna) p.Pick = 0x30;
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Players.All(p => p.Game.Scores.Up == 4 || p.Game.Scores.Up == 1), "one of Yuna's is up", 2000);
            int chr = yuna.Game.Scores.Up;
            yuna.Click("Leave the room");
            foreach (var p in t.Players) if (p != yuna) Scoring(p);
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the others play it to its end");
            t.Same("Tidus", "Wakka");
            Assert.That(Dealt(t["Wakka"]), Is.EqualTo(Dealt(t["Tidus"])), "character " + chr);
        }

        // ---- Rally (lib/rally.lua): ready for an FFXU that can do it, and nothing of it before ------------------------------

        /// <summary>What FFXU says today: nothing about Rally. Then its library is not even loaded, a Start with latecomers is
        /// refused whole, and neither a cry nor a command with a caller behind it is heard.</summary>
        [Test]
        public void WithoutAnFfxuThatCanDoItNothingOfRallyIsPlayedOrClaimed([Values(false, true)] bool cry)
        {
            using var t = Room(3, before: p => p.State.HasLeader = true);
            foreach (var p in t.Players)
                Assert.That(p.Mod.Script.DoString("local B = require('lib.battle_proto') local A = require('lib.ffxu_announce') "
                    + "return bit32.band(B.FLAGS, 64) .. ' ' .. bit32.band(B.RULES, 4) .. ' ' .. table.concat(A.FEATURES, ' ')").String,
                    Is.EqualTo("0 0 coop parity1 parity2 hash_no_cues fiend_seats overdrives"), p.Name);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t.Frames(100);
            foreach (var p in t.Players)
            {
                var claims = MultiplayerFiendMasterTests.Claims(p); // (as the others see them: caps is 0 in each, and this is caps2)
                Assert.That(claims, Is.Not.Empty);
                Assert.That(claims.Select(c => c & 8), Is.All.EqualTo(0), p.Name);
            }
            (t["Tidus"].Game.Plan, t["Tidus"].Game.Cry) = (new[] { new[] { 1, 1, 2 } }, cry); // (only its Start says so)
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(9).Count == 2, "both guests refuse it");
            Assert.That(t.Of(9).Select(m => m.Payload[5]), Is.EqualTo(new byte[] { 9, 9 }));
            foreach (string name in new[] { "Yuna", "Wakka" }) Assert.That((t[name].Game.Borrowed, t[name].Game.Scores.Held), Is.EqualTo((false, false)), name);
        }

        [Test]
        public void ACryAndACommandWithACallerAreNothingWithoutIt()
        {
            using var t = Room(3, before: p => p.Game.Turns = 100000);
            t.Fight();
            var yuna = t["Yuna"];
            yuna.Mod.Script.DoString("HEARD = 0 local B = require('lib.battle') local put = B.put B.put = function(self, from, m) if m.kind == 'call' or m.caller then HEARD = HEARD + 1 end return put(self, from, m) end");
            for (int i = 0; i < 5; i++)
            {
                t.Relay(9, 0, 3, Small(14, First, 1));
                t.Relay(9, 0, 3, Cmd(First, 3, 0, AttackBlock(0)).Concat(new byte[] { 1 }).ToArray());
                t.Frames(5);
            }
            Assert.That(yuna.Mod.Script.Globals.Get("HEARD").Number, Is.EqualTo(0));
            Assert.That((yuna.Game.Shared, yuna.Game.Came.Count), Is.EqualTo((true, 0)));
        }

        /// <summary>Over an FFXU as there is none yet, for the guests' side: who is late walks in at the same menu in every game, and a
        /// cry cheers in the same turn.</summary>
        [Test]
        public void OverAnFfxuThatCanDoItLatecomersWalkInAtTheSameMenu([Values(false, true)] bool cry)
        {
            using var t = new Table_(_dir, 3, before: p => p.Game.Plan = new[] { new[] { 1, 1, 2 }, new[] { 2, 2, 5 } });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t["Yuna"].Game.Turn > 0 && t["Wakka"].Game.Turn > 0, "it begins");
            // (Auron is Wakka's, and still on the way)
            if (cry)
            {
                t.Relay(12, 0xFFFFFFFF, 3, Small(14, First, 2));
                t.Frames(2);
            }
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            Assert.That(t["Yuna"].Game.Came.Count(x => !x.Contains("cheer")), Is.EqualTo(2), string.Join(" ", t["Yuna"].Game.Came));
            Assert.That(t["Wakka"].Game.Came.Where(x => !x.Contains("cheer")), Is.EqualTo(t["Yuna"].Game.Came.Where(x => !x.Contains("cheer"))));
            Assert.That(t["Yuna"].Game.Came.Where(x => !x.Contains("cheer")).Select(x => x.Split(' ')[1]), Is.EqualTo(new[] { "1/1", "2/2" }));
            if (cry) Assert.That(t.Of(4).Count(m => m.Payload.Length == 87), Is.EqualTo(1), "one command carries the cry");
        }

        /// <summary>FFXU's own reader lets plans through that no host makes: those are refused before the battle is begun.</summary>
        [TestCase(1, 1, 0, TestName = "Rally: a latecomer at turn 0")]
        [TestCase(1, 5, 2, TestName = "Rally: a latecomer who is not in the line")]
        [TestCase(1, 1, 7, TestName = "Rally: a latecomer after the last turn")]
        public void ABadPlanIsRefusedWhole(int slot, int chr, int arrive)
        {
            using var t = new Table_(_dir, 3, before: p => p.Game.Plan = new[] { new[] { slot, chr, arrive } });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(9).Count == 2, "both guests refuse it");
            Assert.That((t["Yuna"].Game.Borrowed, t["Wakka"].Game.Borrowed), Is.EqualTo((false, false)));
        }

        private static void Scoring(Player p)
        {
            var native = p.Game.Scores;
            p.Acts = me => { int chr = native.Up; if (chr >= 0 && !native.Waits(chr)) native.Play(chr, Result(chr, me.Id)); };
        }

        /// <summary>
        /// A long message that is neither a Start nor a score costs two looks, and no game sends one: so it counts for eight, and a
        /// score of Wakka's reels, as long as the least of Starts, for one like all else.
        /// </summary>
        [Test]
        public void ALongMessageThatIsNothingCountsForMoreAndAScoreDoesNot([Values(false, true)] bool score)
        {
            using var t = Room(3, before: p => (p.Game.Turns, p.Game.TurnFrames) = (100000, 60)); // (a turn a second: a turn a frame is too much by itself)
            foreach (var p in t.Players) p.Pick = 0x30;
            t.Fight();
            // (whole windows of the relay's clock, so that all of them fall into one)
            t.Until(() => ((ulong)t.Now & 0x1FFF) < 200, "a new count", 1000);
            byte[] body = score ? MultiplayerOverdriveTests.Reel(battle: First) : new byte[302];
            bool Deaf() => t["Yuna"].Log.Contains("sends too much");
            for (int i = 0; i < 18; i++) t.Relay(12, 0, 3, body);
            t.Frames(10);
            Assert.That(Deaf(), Is.False);
            for (int i = 0; i < 12; i++) t.Relay(12, 0, 3, body);
            t.Frames(10);
            Assert.That(Deaf(), Is.EqualTo(!score));
        }

        /// <summary>One player sends all the results the relay lets them, bad ones and reels among them, in a full room.</summary>
        [Test]
        public void AFloodOfScoresStopsNobody([Values("limits", "reels", "bad reels", "of every sort")] string what, [Values("player", "host", "watcher")] string who,
            [Values(10, 30)] int fps, [Values(false, true)] bool takeTurns)
        {
            using var t = Room(3, takeTurns ? "{\"take_turns\":true,\"turn_timeout_s\":10}" : "{\"turn_timeout_s\":10}", before: p => { p.Game.Turns = 100000; p.Game.TurnFrames = 3; });
            t.Fill(16);
            t.Fight();
            uint from = who == "player" ? 12u : who == "host" ? 9u : 30u;
            foreach (var p in t.Players) p.MostSteps = 0;
            byte[] One(int i)
            {
                int seq = 1 + i % 9;
                switch (what == "of every sort" ? i % 3 : what == "limits" ? 0 : what == "reels" ? 1 : 2)
                {
                    case 0: return MultiplayerOverdriveTests.Limit((byte)(i % 2 == 0 ? 2 : 5), seq, x: i, battle: First);
                    case 1: return MultiplayerOverdriveTests.Reel(seq, MultiplayerOverdriveTests.Spin(i % 4), time: i, battle: First);
                    default: return MultiplayerOverdriveTests.Reel(seq, time: float.NaN, battle: First);
                }
            }
            int n = 0;
            double due = 0;
            for (int frame = 0; frame < 20 * fps; frame++)
            {
                for (due += 300.0 / fps; due >= 1; due--) t.Relay(from, 0, 3, One(n++));
                t.Frame(1000.0 / fps);
                foreach (var p in t.Players) Assert.That((p.Mod.Running, p.Link.Over), Is.EqualTo((true, false)), p.Name + " in frame " + frame + " " + p.Mod.Error);
            }
            TestContext.Out.WriteLine($"{what} from the {who}, {fps} fps, turns {takeTurns}: turn {string.Join(" ", t.Players.Select(p => p.Game.Turn))}, most steps {string.Join(" ", t.Players.Select(p => p.MostSteps))}, waiting {string.Join(" ", t.Players.Select(p => p.Link.Stats().Waiting))}");
            foreach (var p in t.Players)
            {
                Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
                Assert.That(p.Link.Stats().Waiting, Is.LessThan(200), p.Name);
            }
        }
    }
}
