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
        /// <summary>What a call may take with everything on: more than the parts' own tests allow each, and under the free 20,000 still (README.md names it).</summary>
        private const long MostWithEverything = 18800;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-wiring-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { try { MultiplayerModLoads.Unload(); } finally { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } }

        /// <summary>This player's FFXU shares Overdrives, and the player plays each of theirs for some frames.</summary>
        internal static void Scores(Player p, int frames = 5)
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

        private Table_ Room(int count = 3, string settings = "{}", int frames = 5, Action<Player> before = null, bool join = true, Action<Player> greet = null)
        {
            var t = new Table_(_dir, count, settings, join, before: p => { Scores(p, frames); before?.Invoke(p); }, greet: greet);
            foreach (var p in t.Players) p.Pick = MultiplayerCoopTests.Game.Overdrive;
            return t;
        }

        private static List<string> Dealt(Player p) => p.Game.Scores.Dealt.Select(d => d.Chr + "/" + d.Seq + " " + d.Result).ToList();

        /// <summary>Every command of the party's is an Overdrive: who commands plays it, and all games go on with that result.</summary>
        [Test, Pairwise]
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
            t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(60, "Stranger")));
            t.Relay(60, 0, 0xF0, MultiplayerDesktopRulesTests.Announced(1, "coop", "parity1", "parity2"));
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
                    Is.EqualTo("0 0 coop2 parity1 parity2 hash_no_cues fiend_seats overdrives"), p.Name);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t.Frames(100);
            foreach (var p in t.Players)
            {
                var claims = MultiplayerFiendMasterTests.Claims(p); // (as the others see them: caps, and caps2 above it)
                Assert.That(claims, Is.Not.Empty);
                Assert.That(claims.Select(c => c & 0x808), Is.All.EqualTo(0), p.Name);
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

        /// <summary>Counts what lib/overdrive.lua is handed in this game from now on: LOST, how many it refused; MOST, of one player in a frame; FRAMES, in how many.</summary>
        private static Func<string, int> Handed(Player p)
        {
            p.Mod.Script.DoString(@"AT, HANDED, MOST, FRAMES, LOST = 0, {}, 0, 0, 0
                local O = require('lib.overdrive')
                local wire = O.on_wire
                O.on_wire = function(self, from, body, only_ask)
                  if only_ask then return wire(self, from, body, true) end -- (nothing is handed over)
                  if AT ~= ffxu.clock.ms() then AT, HANDED, FRAMES = ffxu.clock.ms(), {}, FRAMES + 1 end
                  HANDED[from] = (HANDED[from] or 0) + 1
                  MOST = math.max(MOST, HANDED[from])
                  local ok, why = wire(self, from, body)
                  if not ok then LOST = LOST + 1 end
                  return ok, why
                end");
            return what => (int)p.Mod.Script.Globals.Get(what).Number;
        }

        /// <summary>How long several players flood: six windows of the relay's clock. A row that grows by a few messages a second would be
        /// full after two minutes or three; it shows before that, by what is left of it when a window ends.</summary>
        private const int FloodSeconds = 50;
        private const int LeftAtMost = 60;

        /// <summary>The most messages that waited to be judged in this game after a frame, from now on.</summary>
        private static Func<int> Row(Player p)
        {
            p.Mod.Script.DoString("DEEP, ROW = 0, 0 local B = require('lib.battle') local tick = B.tick "
                + "B.tick = function(self, ...) local work = tick(self, ...) ROW = self.in_last - self.in_first + 1 DEEP = math.max(DEEP, ROW) return work end");
            return () => (int)p.Mod.Script.Globals.Get("DEEP").Number;
        }

        /// <summary>Eight results of one player and nothing between them: four in the first frame, then as each is checked the next.</summary>
        [Test]
        public void OfManyScoresInARowNoneIsLostAndTheOrderStays()
        {
            using var t = Room(3, before: p => (p.Game.Turns, p.Game.TurnFrames) = (100000, 60));
            foreach (var p in t.Players) p.Pick = 0x30;
            t.Fight();
            var yuna = t["Yuna"];
            var Said = Handed(yuna);
            var given = Enumerable.Range(1, 8).Select(i => MultiplayerOverdriveTests.Limit(0, i, x: i, battle: First)).ToList();
            foreach (byte[] body in given) t.Relay(9, 0, 3, body);
            yuna.MostSteps = 0;
            t.Until(() => Said("FRAMES") > 0, "they are read", 5);
            Assert.That((Said("LOST"), Said("MOST")), Is.EqualTo((0, 4)), "the first frame's");
            t.Frames(12);
            TestContext.Out.WriteLine($"eight in a row: at most {Said("MOST")} in a frame, over {Said("FRAMES")} frames, {Said("LOST")} lost, most {yuna.MostSteps} steps");
            Assert.That((Said("LOST"), Said("MOST")), Is.EqualTo((0, 4)));
            // (FFXU itself keeps four, and is given the others again when their mini-games come)
            Assert.That(yuna.Game.Scores.Applied.Select(a => a.Body), Is.EqualTo(given.Select(FakeRelay.Hex)), "in their order");
            Assert.That(yuna.Log, Does.Not.Contain("are lost"));
            Assert.That(yuna.MostSteps, Is.LessThan(MostInAFrame));
        }

        /// <summary>
        /// Only what can still count is kept until there is room for it. Were every result kept, three players who each send as many
        /// as are heard would fill the row of a slow game (1,024 messages), and it would leave the battle.
        /// </summary>
        [Test]
        public void ThreeWhoFloodWithScoresTogetherDoNotFillTheRow()
        {
            const int fps = 10;
            using var t = Room(4, frames: 2, before: p => (p.Game.Turns, p.Game.TurnFrames) = (100000, fps));
            foreach (var p in t.Players) p.Pick = 0x30;
            t.Fight();
            var tidus = t["Tidus"];
            var Deep = Row(tidus);
            var left = new List<int>();
            tidus.MostSteps = 0;
            ulong window = 0;
            int turn = tidus.Game.Turn;
            // (what a result costs that finds no room and cannot count closed the battle only after more than 60 s, review 1)
            for (int frame = 0; frame < FloodSeconds * fps; frame++)
            {
                // (just under what is heard of each in a window of the relay's clock, all at its start)
                if ((ulong)t.Now >> 13 != window)
                {
                    left.Add((int)tidus.Mod.Script.Globals.Get("ROW").Number);
                    window = (ulong)t.Now >> 13;
                    foreach (uint from in new uint[] { 7, 12, 15 })
                        for (int i = 0; i < 120; i++) t.Relay(from, 0, 3, MultiplayerOverdriveTests.Limit((byte)(i % 2 == 0 ? 2 : 5), 1 + i % 8, x: i, battle: First));
                }
                t.Frame(1000.0 / fps);
                Assert.That(tidus.Game.Shared, Is.True, $"out of the battle after {frame / fps} s: {tidus.Game.Aborted}");
            }
            TestContext.Out.WriteLine($"three who flood with scores: at most {Deep()} in the row ({string.Join(" ", left)} left of each window), {tidus.Game.Turn - turn} turns in {FloodSeconds} s, most {tidus.MostSteps} steps");
            Assert.That(left[left.Count - 1], Is.LessThanOrEqualTo(LeftAtMost), "what comes in a window is read in it: " + string.Join(" ", left));
            Assert.That(tidus.MostSteps, Is.LessThan(MostInAFrame));
        }

        /// <summary>
        /// Two or three players each send, as often as they are heard, every result that can still count: of every character and
        /// kind of reels, for the eight mini-games to come. Nearly all of them are dropped: each counts once. The host reads on as
        /// fast as they come and stays in the battle, though every now and then one is kept until there is room for it.
        /// </summary>
        [TestCase(10, 2, true, true)]
        [TestCase(10, 2, true, false)]
        [TestCase(15, 3, true, false)]
        public void SomeWhoFloodWithScoresThatMayCountDoNotFillTheRow(int fps, int flooders, bool takeTurns, bool atOnce)
        {
            using var t = Room(4, takeTurns ? "{\"take_turns\":true}" : "{}", frames: 2, before: p => (p.Game.Turns, p.Game.TurnFrames) = (100000, fps));
            foreach (var p in t.Players) p.Pick = 0x30;
            t.Fight();
            var tidus = t["Tidus"];
            var Deep = Row(tidus);
            var left = new List<int>();
            foreach (var p in t.Players) p.MostSteps = 0;
            const int each = 150; // (in a window of the relay's clock: just under what is heard)
            ulong window = 0;
            int sent = 0, turn = tidus.Game.Turn;
            for (int frame = 0; frame < FloodSeconds * fps; frame++)
            {
                if ((ulong)t.Now >> 13 != window) { (window, sent) = ((ulong)t.Now >> 13, 0); left.Add((int)tidus.Mod.Script.Globals.Get("ROW").Number); }
                int next = 1 + tidus.Game.Scores.Dealt.Where(d => d.Chr == 2).Select(d => d.Seq).DefaultIfEmpty(0).Max();
                var all = new List<byte[]>();
                for (int seq = next; seq < next + 8; seq++)
                {
                    foreach (byte chr in new byte[] { 0, 2, 5 }) all.Add(MultiplayerOverdriveTests.Limit(chr, seq, x: seq, battle: First));
                    for (int reel = 0; reel < 4; reel++) all.Add(MultiplayerOverdriveTests.Reel(seq, MultiplayerOverdriveTests.Spin(reel), time: seq, battle: First));
                }
                int due = atOnce ? each : (int)(each * (((ulong)t.Now & 8191) + 1) / 8192);
                for (; sent < due; sent++) foreach (uint from in new uint[] { 7, 12, 15 }.Take(flooders)) t.Relay(from, 0, 3, all[sent % all.Count]);
                t.Frame(1000.0 / fps);
                Assert.That((tidus.Game.Shared, tidus.Mod.Running, tidus.Link.Over), Is.EqualTo((true, true, false)), $"out of the battle after {frame / fps} s: {tidus.Game.Aborted} {tidus.Mod.Error}");
            }
            TestContext.Out.WriteLine($"{flooders} who flood with scores that may count, {fps} fps, take turns {takeTurns}, at once {atOnce}: at most {Deep()} in the row ({string.Join(" ", left)} left of each window), {tidus.Game.Turn - turn} turns in {FloodSeconds} s, most {t.Players.Max(p => p.MostSteps)} steps ({string.Join(" ", t.Players.Select(p => p.MostSteps))})");
            Assert.That(left[left.Count - 1], Is.LessThanOrEqualTo(LeftAtMost), "what comes in a window is read in it: " + string.Join(" ", left));
            foreach (var p in t.Players) Assert.That(p.MostSteps, Is.LessThan(MostInAFrame), p.Name);
        }

        /// <summary>
        /// A link says nothing for a while, up to a minute, and then all of it in one frame. Its player has no turn (Kimahri does
        /// not fight), so the others played on, and more than four results of one of them wait: lib/overdrive.lua looks at four of
        /// a player's at once. The fifth was lost here and in no other game, and the battle ended in DESYNC (review 1).
        /// </summary>
        [Test]
        public void ManyScoresThatALinkBringsAtOnceAllCount([Values(9, 30)] int seconds)
        {
            const double ms = 50;
            using var t = Room(4, frames: 2, before: p => (p.Game.Turns, p.Game.TurnFrames) = (50, seconds * 2 / 3)); // (some 30 turns in that time)
            t.Fight();
            var late = t["Lulu"];
            var Said = Handed(late);
            int from = t.Battle.Count;
            late.Deaf = true;
            t.Frames((int)(seconds * 1000 / ms), ms);
            late.Deaf = false;
            var waiting = t.Battle.Skip(from).Where(m => m.Payload[0] is 11 or 12).ToList();
            int most = waiting.GroupBy(m => m.From).Max(g => g.Count());
            Assert.That(most, Is.GreaterThan(4), "results of one player, all in the next frame");
            late.MostSteps = 0;
            t.Frames(40, ms);
            TestContext.Out.WriteLine($"{seconds} s late: {waiting.Count} results at once, {most} of one player; at most {Said("MOST")} of a player in a frame, over {Said("FRAMES")} frames, {Said("LOST")} lost, most {late.MostSteps} steps");
            Assert.That(late.MostSteps, Is.LessThan(MostInAFrame));
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends everywhere", 2000, ms);
            t.Frames(20);
            t.Same();
            Assert.That(Said("LOST"), Is.Zero);
            Assert.That(Said("MOST"), Is.LessThanOrEqualTo(4), "of one player in a frame");
            foreach (var p in t.Players)
            {
                Assert.That(Dealt(p), Is.EqualTo(Dealt(t.Players[0])), p.Name);
                Assert.That(p.Game.Scores.Dealt.All(d => d.From is "player" or "owner"), Is.True, p.Name + ": no miss, no timeout");
                Assert.That(p.Log, Does.Not.Contain("are lost").And.Not.Contain("DESYNC"), p.Name);
            }
        }

        /// <summary>One player sends all the results the relay lets them, bad ones and reels among them, in a full room.</summary>
        [Test, Pairwise]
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
            for (int frame = 0; frame < 12 * fps; frame++)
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

        // ---- everything at once ------------------------------------------------------------------------------------------------

        /// <summary>A relay that chats too, as the host's role goes on in its rooms (features 7).</summary>
        private static void GreetWithChat(Player p)
        {
            p.Dialer.Last.Events.Opened(p.Dialer.Last);
            p.Link.Pump();
            p.Dialer.Say(p.Link, FakeRelay.Body(0x81, w =>
            {
                w.Write((ushort)2); w.Write(p.Id); w.Write(50000ul); FakeRelay.Str(w, "hi"); w.Write(new byte[16]); w.Write(30000u); w.Write(7u);
                FakeRelay.Str(w, p.Name + "#2"); w.Write(99ul);
            }));
        }

        private static byte[] Payload(Action<BinaryWriter> write)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) write(w);
            return stream.ToArray();
        }

        /// <summary>A member who walks in our room of the game.</summary>
        private static byte[] Walking(int i) { byte[] pose = PoseOf(i); (pose[5], pose[6]) = (7, 0); return pose; }

        /// <summary>A ping, or a waypoint set or taken away (channel 6).</summary>
        private static byte[] MapMark(int i) => Payload(w =>
        {
            w.Write((byte)1); w.Write((byte)(i % 3)); w.Write((byte)0); w.Write((byte)(i % 3 == 0 ? 8 : 0)); w.Write((ushort)i); w.Write((ushort)7);
            w.Write((float)(i % 50)); w.Write(0f); w.Write((float)(i % 30)); w.Write((byte)0); w.Write((ushort)0);
        });

        /// <summary>
        /// All that a room can have at once: sixteen in it, everybody walking, chatting and setting marks, the host's role offered
        /// again and again, and a shared battle in which every command is an Overdrive; and one member who sends all the relay
        /// lets them, of every kind. At 15 frames a second the battle begins, goes on and ends in the same way everywhere, no link's
        /// inbox fills up and no call comes near the steps the mod may be stopped after. (At 10 it does not begin in time: README.md.)
        /// </summary>
        [TestCase("player", 1)]
        [TestCase("watcher", 2)]
        public void WithEverythingAtOnceABattleIsPlayedAtFifteenFramesASecond(string who, int seed)
        {
            const int fps = 15;
            FFXU.Runtime.Field.RemoteFigures.ClockForTest = () => _now;
            try { Everything(fps, who, seed); }
            finally { FFXU.Runtime.Field.RemoteFigures.ResetForTest(); }
        }

        private double _now;

        private void Everything(int fps, string who, int seed)
        {
            var random = new System.Random(seed);
            using var t = Room(4, "{\"turn_timeout_s\":20}", frames: 3, greet: GreetWithChat, before: p =>
            {
                Assert.That(p.Host.StepModSetting("multiplayer", "chat", 1), Is.True);
                p.State.HasLeader = true;
                p.State.LeaderModel = "c001";
                (p.Game.Turns, p.Game.TurnFrames, p.Game.StartSize) = (14, fps, 27300); // (a turn a second; as long as a Start gets)
            });
            t.Fill(16);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed in a full room");
            foreach (var p in t.Players) p.Host.BoundKey("multiplayer", "chat");
            t.Frames(10);
            // (Lulu plays Kimahri, who has no turn: the battle does not hang on her)
            uint from = who == "player" ? 15u : 30u;
            var honest = t.Players.Where(p => p.Id != from).ToList();
            uint battle = First, epoch = 1;
            ulong mid = 0;
            byte[] Line(uint id) => MultiplayerChatTests.Said(0, ++mid, "a line of words " + mid, id, "Player number " + id, seq: mid);
            int n = 0;
            double messages = 600, bytes = 2 << 20, poses = 0, lines = 0, marks = 0;
            void Send(int kind)
            {
                int size = 0;
                void Relay(byte channel, byte[] payload) { size = payload.Length + 27; t.Relay(from, 0, channel, payload); }
                switch (kind)
                {
                    case 0: t.ToAll(FakeRelay.MemberUpdated(new FakeRelay.Member(from, "Loud", spectator: (byte)(from == 30 ? 1 : 0)) { Ready = (byte)(n % 4) })); size = 40; break;
                    case 1: Relay(1, Walking(n)); break;
                    case 2: Relay(6, MapMark(n)); break;
                    case 3: Relay(3, MultiplayerOverdriveTests.Limit((byte)(n % 2 == 0 ? 2 : 5), 1 + n % 9, x: n, battle: battle)); break;
                    case 4: Relay(3, MultiplayerOverdriveTests.Reel(1 + n % 9, MultiplayerOverdriveTests.Spin(n % 4), time: n, battle: battle)); break;
                    case 5: Relay(3, Small(5, battle, (uint)(1 + n % 40), (uint)n)); break;
                    case 6: Relay(3, Payload(w => { w.Write((byte)1); w.Write(battle + 1 + (uint)n); w.Write(new byte[9000]); })); break;
                    case 7: Relay(9, new byte[42]); break;
                    case 8: Relay(5, new byte[3000]); break;
                    default: Relay(1, new byte[45 * 1024]); break;
                }
                bytes -= size;
                messages--;
                n++;
            }
            bool offers = true, offered = false;
            // which kinds come how often is another mixture every two seconds
            int[] mix = { 0 };
            void Frame(int i)
            {
                if (i % (2 * fps) == 0) mix = Enumerable.Range(0, 40).Select(_ => random.Next(40) == 0 ? 9 : random.Next(9)).ToArray();
                while (messages >= 1 && bytes >= 46 * 1024) Send(mix[random.Next(mix.Length)]);
                messages = Math.Min(600, messages + 300.0 / fps);
                bytes = Math.Min(2 << 20, bytes + (double)(1 << 20) / fps);
                for (poses += 15.0 / fps; poses >= 1; poses--) for (uint id = 31; id < 42; id++) t.Relay(id, 0, 1, Walking(i * 7 + (int)id));
                for (lines += 12.0 / fps; lines >= 1; lines--) t.ToAll(Line(31 + (uint)random.Next(11)));
                for (marks += 6.0 / fps; marks >= 1; marks--) t.Relay(31 + (uint)random.Next(11), 0, 6, MapMark(random.Next(1000)));
                // (not while a battle begins: a game whose host may be about to change refuses its Start)
                if (offers && i % (4 * fps) == fps) { t.ToAll(Pending(++epoch, 3)); t.ToAll(Offer(epoch, "01" + FakeRelay.Hex(BitConverter.GetBytes(battle)))); offered = true; }
                if (offered && i % (4 * fps) == 3 * fps) { t.ToAll(Settled(epoch, 0)); offered = false; }
                t.Frame(1000.0 / fps);
                _now = t.Now;
                foreach (var p in honest) Assert.That(p.Link.Over, Is.False, $"{p.Name}: the link closed after {i / fps} s ({p.Link.Why})");
            }
            foreach (var p in t.Players) p.MostSteps = 0;
            int frame = 0, begun = 0, inbox = 0;
            for (; frame < 6 * fps || offered || honest.Any(p => p.Game.Role == null); frame++)
            {
                offers = frame < 6 * fps;
                Frame(frame);
                Assert.That(frame, Is.LessThan(20 * fps), "nobody is armed");
            }
            offers = false;
            t["Tidus"].Game.Encounter();
            for (int at = frame; begun == 0; frame++)
            {
                Frame(frame);
                if (honest.All(p => p.Game.Turn > 0)) begun = frame - at + 1;
                Assert.That(frame - at, Is.LessThan(20 * fps), "the battle does not begin: " + string.Join(", ", honest.Select(p => p.Name + " at turn " + p.Game.Turn + ", " + p.Link.Stats().Waiting + " wait")));
            }
            offers = true;
            for (int at = frame; honest.Any(p => !p.Game.Over); frame++)
            {
                Frame(frame);
                inbox = Math.Max(inbox, honest.Max(p => p.Link.Stats().Waiting));
                Assert.That(frame - at, Is.LessThan(90 * fps), "the battle does not end: " + string.Join(", ", honest.Select(p => p.Name + " at turn " + p.Game.Turn + " " + p.Game.Aborted)));
            }
            TestContext.Out.WriteLine($"everything at once, one {who} floods, {fps} fps, mixture {seed}: {n} messages of theirs in {frame / fps} s, begun after {(double)begun / fps:0.0} s, most in an inbox {inbox}, most {honest.Max(p => p.MostSteps)} steps ({string.Join(" ", honest.Select(p => p.MostSteps))})");
            t.Same(honest.Select(p => p.Name).ToArray());
            foreach (var p in honest)
            {
                Assert.That(Dealt(p), Is.EqualTo(Dealt(honest[0])), p.Name);
                Assert.That(p.Log, Does.Not.Contain("DESYNC").And.Not.Contain("are lost"), p.Name);
                Assert.That(p.MostSteps, Is.LessThan(MostWithEverything), p.Name);
            }
            Assert.That(Dealt(honest[0]).Count, Is.GreaterThan(5), "Overdrives were played");
        }
    }
}
