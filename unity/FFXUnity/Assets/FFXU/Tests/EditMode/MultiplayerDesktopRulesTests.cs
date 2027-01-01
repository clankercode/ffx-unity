// FFXU (lane mp-coop-rules-parity): the rules of a shared battle that the desktop multiplayer mod and FFXU have to agree on, or
// a battle between the two stalls or splits. Each is played by whole mods joined by a scripted relay, over the made-up
// ffxu.battle_sync of MultiplayerCoopTests; what a desktop game would send is written here, byte for byte.
using System;
using System.IO;
using System.Linq;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;
using static FFXU.Tests.MultiplayerCoopTests;

namespace FFXU.Tests
{
    public sealed class MultiplayerDesktopRulesTests
    {
        private const string Id = "multiplayer";
        private const byte CoopMode = 1, FiendMode = 2;
        private const uint First = (9u << 16) + 1;
        private const string HostPlayed = "Time ran out: the host played your turn.";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-rules-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private Script Libraries(string main)
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(CopyMod(_dir, main));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        private static string Lua(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;

        private static string Rules(bool takeTurns, int limit = 0) => "{\"turn_timeout_s\":" + limit + ",\"take_turns\":" + (takeTurns ? "true}" : "false}");

        private static byte[] Attack(byte actor, byte what) { var b = AttackBlock(actor); b[8] = what; return b; }

        private static string[] In(Player p, int turn) => p.Game.Played.Where(x => x.StartsWith(turn + ":")).ToArray();

        private static void Split(Table_ t, bool split = false)
        {
            foreach (var p in t.Players) Assert.That(p.Log.Contains("DESYNC"), Is.EqualTo(split), p.Name + ": " + p.Log);
        }

        // ---- R1: the host plays for a player who does not answer --------------------------------------------------------

        /// <summary>
        /// A desktop host does not take a silent player's seats: it plays the plain command for that one turn and tells everybody.
        /// Every game plays it, hers too, whose menu closes; and her next turn is hers again.
        /// </summary>
        [Test]
        public void TheHostsCommandForAPlayerWhoDoesNotAnswerIsPlayedInEveryGame([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 3, Rules(takeTurns));
            var yuna = t["Yuna"];
            yuna.Idle = true;
            yuna.Pick = 0x3A;
            t.Fight();
            t.Until(() => yuna.Game.Menu == 1 && t.Players.All(p => p.Game.Waits == 1), "all wait for Yuna");
            t.Frames(100);
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            // (the host's own game does it as it says it; the made-up desktop host here is FFXU's, which has to be told)
            HostPlays(t, 2, 1);
            t.Until(() => t.Players.All(p => p.Game.Turn > 2), "it goes on in every game", 60);
            foreach (var p in t.Players) Assert.That(In(p, 2), Is.EqualTo(new[] { "2:1:instinct" }), p.Name);
            Assert.That(yuna.Services.Toasts.Count(x => x == HostPlayed), Is.EqualTo(1), yuna.Said);
            Assert.That(t["Wakka"].Said, Does.Not.Contain("host played"));
            yuna.Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
            Assert.That((t.Of(9).Count, t.Of(10).Count), Is.EqualTo((0, 0)), "nobody is out of it, and she keeps her characters");
            Assert.That(t["Tidus"].Game.Played.Count(x => x.EndsWith(":3a")), Is.GreaterThan(0), "her later turns are hers");
        }

        /// <summary>The host's own game plays a command that a scripted host sent in its name (nobody hears their own word).</summary>
        private static void HostPlays(Table_ t, int turn, int actor, byte[] block = null)
        {
            var lua = t["Tidus"].Mod.Script;
            lua.Globals["BLOCK"] = block == null ? DynValue.Nil : DynValue.NewString(FakeRelay.Text(block));
            var given = lua.DoString($"if BLOCK then return ffxu.battle_sync.command({turn}, {actor}, BLOCK, 0) end return ffxu.battle_sync.plain({turn}, {actor})");
            Assert.That(given.ToScalar().CastToBool(), Is.True, given.ToString());
        }

        /// <summary>The host's word comes while her turn is still ahead in one game: it is kept for it there, and no menu opens.</summary>
        [Test]
        public void TheHostsCommandWaitsInAGameThatIsBehind([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 3, Rules(takeTurns));
            var yuna = t["Yuna"];
            yuna.Game.TurnFrames = 60;
            t.Fight();
            yuna.Idle = true;
            t.Until(() => t["Tidus"].Game.Waits == 1 && t["Wakka"].Game.Waits == 1 && yuna.Game.Turn == 1, "hers is behind");
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            HostPlays(t, 2, 1);
            t.Until(() => yuna.Game.Turn == 3, "her game comes past it", 400);
            Assert.That(In(yuna, 2), Is.EqualTo(new[] { "2:1:instinct" }));
            Assert.That(yuna.Services.Toasts.Count(x => x == HostPlayed), Is.EqualTo(1), yuna.Said);
            yuna.Idle = false;
            yuna.Game.TurnFrames = 0;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
        }

        /// <summary>Of two commands for one turn the first in the relay's order counts in every game, the one that is behind too.</summary>
        [Test]
        public void TheFirstOfTwoCommandsCounts([Values(false, true)] bool takeTurns, [Values(false, true)] bool hostFirst, [Values(false, true)] bool behind)
        {
            using var t = new Table_(_dir, 3, Rules(takeTurns), before: p => { if (behind && p.Name == "Wakka") p.Game.TurnFrames = 60; });
            t["Yuna"].Frozen = false;
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t["Tidus"].Game.Waits == 1 && (behind ? t["Wakka"].Game.Turn == 1 : t["Wakka"].Game.Waits == 1), "her turn");
            t["Yuna"].Frozen = true;
            byte[] hers = Cmd(First, 2, 1, Attack(1, 0x3A)), hosts = Cmd(First, 2, 1);
            t["Tidus"].Deaf = t["Wakka"].Deaf = true;
            t.Relay(hostFirst ? 9u : 7u, 0, 3, hostFirst ? hosts : hers);
            if (hostFirst) HostPlays(t, 2, 1);
            t.Relay(hostFirst ? 7u : 9u, 0, 3, hostFirst ? hers : hosts);
            t["Tidus"].Deaf = t["Wakka"].Deaf = false;
            t.Until(() => t["Tidus"].Game.Turn > 2 && t["Wakka"].Game.Turn > 2, "both go on", 400);
            foreach (string name in new[] { "Tidus", "Wakka" }) Assert.That(In(t[name], 2), Is.EqualTo(new[] { hostFirst ? "2:1:instinct" : "2:1:3a" }), name);
        }

        /// <summary>
        /// After the host's word another player's command is for no later menu point of that actor either: a Switch out and in again in
        /// the same turn asks anew, and only the host answers there. (Taking turns it is the next player's: theirs came too early.)
        /// </summary>
        [Test]
        public void ACommandAfterTheHostsAnswersNoSecondMenuPoint([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 4, Rules(takeTurns), before: p => p.Game.TwiceAt = 2);
            var lulu = t["Lulu"];
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Waits == 1), "her turn");
            foreach (string name in new[] { "Tidus", "Yuna", "Wakka" }) t[name].Frozen = true;
            lulu.Deaf = true;
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            t.Relay(takeTurns ? 12u : 7u, 0, 3, Cmd(First, 2, 1, Attack(1, 0x3A)));
            lulu.Deaf = false;
            t.Frames(30);
            Assert.That(In(lulu, 2), Is.EqualTo(new[] { "2:1:instinct" }), "the second one waits");
            Assert.That(lulu.Game.Waits, Is.EqualTo(1));
            t.Relay(9, 0, 3, Cmd(First, 2, 1, Attack(1, 0x3B)));
            t.Frames(5);
            Assert.That(In(lulu, 2), Is.EqualTo(new[] { "2:1:instinct", "2:1:3b" }), "for the host's word");
        }

        /// <summary>
        /// Whoever's that second menu point would be, no menu opens for them: what they chose there no other game would play.
        /// </summary>
        [Test]
        public void NoMenuOpensAtASecondMenuPointOfATurnTheHostPlayed([Values(false, true)] bool takeTurns)
        {
            using var t = new Table_(_dir, 3, Rules(takeTurns), before: p => p.Game.TwiceAt = 2);
            var guests = t.Players.Where(p => p.Name != "Tidus").ToList();
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Waits == 1), "her turn");
            t["Wakka"].Idle = true;
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            HostPlays(t, 2, 1);
            t.Until(() => t.Players.All(p => In(p, 2).Length == 1 && p.Game.Waits == 1), "the second one", 20);
            Assert.That(guests.Select(p => p.Game.Menu), Is.All.EqualTo(-1));
            t["Yuna"].Idle = t["Wakka"].Idle = false;
            for (int i = 0; i < 40; i++)
            {
                t.Frame();
                Assert.That(guests.Select(p => p.Game.Menu), Is.All.EqualTo(-1));
            }
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            HostPlays(t, 2, 1);
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
            foreach (var p in guests) Assert.That(In(p, 2), Is.EqualTo(new[] { "2:1:instinct", "2:1:instinct" }), p.Name);
            Assert.That(guests.Sum(p => p.Services.Toasts.Count(x => x == HostPlayed)), Is.EqualTo(1), "her time ran out, and nobody else's");
            Assert.That(t.Of(9).Count, Is.EqualTo(0));
        }

        // ---- a battle with a desktop game in it ----------------------------------------------------------------------------------

        /// <summary>The mod is told that one player's game is no FFXU: what follows from that is tested here, and how it comes to know
        /// it in MultiplayerMixedRoomTests.</summary>
        private static void WithADesktopGame(Table_ t)
        {
            foreach (var p in t.Players) p.Mod.Script.DoString("require('lib.battle').alike = function() return false end");
        }

        /// <summary>
        /// An actor whose command was played comes to a menu point again in the same turn. To a desktop game that is a command given
        /// back: no menu opens anywhere, and the host gives the instinct at once. (Among FFXU's games it is a player's to choose.)
        /// </summary>
        [Test]
        public void WithADesktopGameASecondMenuPointInATurnIsTheHosts([Values(false, true)] bool takeTurns, [Values(1, 2)] int turn, [Values(false, true)] bool behind)
        {
            using var t = new Table_(_dir, 3, Rules(takeTurns), before: p => (p.Game.TwiceAt, p.Game.TurnFrames) = (turn, behind && p.Name == "Wakka" ? 30 : 0));
            WithADesktopGame(t);
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
            int actor = turn - 1;
            foreach (var p in t.Players) Assert.That(In(p, turn), Is.EqualTo(new[] { $"{turn}:{actor}:{0x30 + actor:x}", $"{turn}:{actor}:instinct" }), p.Name);
            Assert.That(t.Of(4).Where(m => U32(m.Payload, 5) == turn).Select(m => m.From), Is.EqualTo(new[] { t.Players[actor].Id, 9u }));
            Assert.That(t.Players.All(p => p.Said.IndexOf("host played", StringComparison.Ordinal) < 0), Is.True, "nobody was late");
            Assert.That((t.Of(9).Count, t.Of(10).Count), Is.EqualTo((0, 0)));
            // the round went on at the second one too
            var next = t["Tidus"].Game.Played.First(x => x.StartsWith((turn == 1 ? 2 : 4) + ":")).Split(':');
            Assert.That(next[2], Is.EqualTo((0x30 + (takeTurns ? (actor + 2) % 3 : turn == 1 ? 1 : 2)).ToString("x")));
        }

        /// <summary>A game that is behind has both of the host's words for its own player's character before it comes to that turn: the
        /// player hears once that time ran out, for the first.</summary>
        [Test]
        public void WithADesktopGameWhoIsBehindHearsOnceThatTheHostPlayed()
        {
            using var t = new Table_(_dir, 3, Rules(false), before: p => (p.Game.TwiceAt, p.Game.TurnFrames) = (2, p.Name == "Yuna" ? 60 : 0));
            WithADesktopGame(t);
            var yuna = t["Yuna"];
            t.Fight();
            t.Until(() => t["Tidus"].Game.Waits == 1 && t["Wakka"].Game.Waits == 1 && yuna.Game.Turn == 1, "hers is behind");
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            HostPlays(t, 2, 1);
            // (a desktop host answers the second one at once; the made-up one here has to be told)
            t.Until(() => In(t["Tidus"], 2).Length == 1 && t["Tidus"].Game.Waits == 1, "the second one", 20);
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            HostPlays(t, 2, 1);
            Assert.That(yuna.Game.Turn, Is.EqualTo(1), "still behind");
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
            Assert.That(In(yuna, 2), Is.EqualTo(new[] { "2:1:instinct", "2:1:instinct" }));
            Assert.That(t.Players.Select(p => p.Services.Toasts.Count(x => x == HostPlayed)), Is.EqualTo(new[] { 0, 1, 0 }));
        }

        /// <summary>What the host said for a menu point that had its command already waits there for the actor's next one in that turn.</summary>
        [Test]
        public void WithADesktopGameTheHostsLateCommandIsForTheSecondMenuPoint([Values(false, true)] bool takeTurns, [Values(false, true)] bool twice)
        {
            using var t = new Table_(_dir, 3, Rules(takeTurns), before: p => p.Game.TwiceAt = twice ? 2 : -1);
            WithADesktopGame(t);
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Waits == 1), "her turn");
            t["Tidus"].Frozen = t["Yuna"].Frozen = true;
            t["Wakka"].Idle = true;
            t["Wakka"].Deaf = true;
            t.Relay(7, 0, 3, Cmd(First, 2, 1, Attack(1, 0x3A)));
            t.Relay(9, 0, 3, Cmd(First, 2, 1, Attack(1, 0x3B)));
            t["Wakka"].Deaf = false;
            t.Frames(30);
            Assert.That(In(t["Wakka"], 2), Is.EqualTo(twice ? new[] { "2:1:3a", "2:1:3b" } : new[] { "2:1:3a" }));
            Assert.That(t["Wakka"].Game.Turn, Is.GreaterThan(2));
        }

        /// <summary>
        /// Whether all play FFXU decides some of the rules, so every game has to say the same: of those the Start names, also when one
        /// of them has left before this game reads it.
        /// </summary>
        [Test]
        public void WhoLeftBeforeTheStartWasReadStillCountsForItsRules()
        {
            using var t = new Table_(_dir, 3);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Yuna"].Deaf = true;
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(1).Count == 1, "the Start");
            t.ToAll(FakeRelay.MemberLeft(12, 0), 12);
            t["Yuna"].Deaf = false;
            t.Until(() => Lua(t["Yuna"].Mod.Script, "ALIKE()") != "nil", "she has read it", 60);
            Assert.That((Lua(t["Tidus"].Mod.Script, "ALIKE()"), Lua(t["Yuna"].Mod.Script, "ALIKE()")), Is.EqualTo(("true", "true")));

            string Asked(string members, string went) => Lua(t["Yuna"].Mod.Script,
                "require('lib.battle').alike({ room = { me = 7, members = " + members + " }, went = " + went + " }, { [7] = true, [9] = true })");
            Assert.That(Asked("{ [7] = {}, [9] = { ffxu = {} }, [12] = {} }", "{}"), Is.EqualTo("true"), "who only watches counts for nothing");
            Assert.That(Asked("{ [7] = {}, [9] = {} }", "{}"), Is.EqualTo("false"));
            Assert.That(Asked("{ [7] = {} }", "{ [9] = true }"), Is.EqualTo("true"));
            Assert.That(Asked("{ [7] = {} }", "{ [9] = false }"), Is.EqualTo("false"));
            Assert.That(Asked("{ [7] = {} }", "{}"), Is.EqualTo("false"), "never seen");
        }

        /// <summary>
        /// She chose, and the host's command for the same turn comes after that: nobody can tell her game whose word the others heard
        /// first. It keeps its own, as a desktop game does, and the turns' hashes say whether it was theirs.
        /// </summary>
        [Test]
        public void OurOwnCommandIsKeptWhenTheHostsComesAfterIt()
        {
            using var t = new Table_(_dir, 2, Rules(false));
            var yuna = t["Yuna"];
            yuna.Idle = true;
            t["Tidus"].Deaf = false;
            t.Fight();
            t.Until(() => yuna.Game.Menu == 1 && t["Tidus"].Game.Waits == 1, "her menu");
            yuna.Deaf = true;
            t.Relay(9, 0, 3, Cmd(First, 2, 1));
            HostPlays(t, 2, 1);
            yuna.Game.Choose(0x3A);
            t.Frames(3);
            yuna.Deaf = false;
            t.Frames(20);
            Assert.That(In(yuna, 2), Is.EqualTo(new[] { "2:1:3a" }));
            Assert.That(yuna.Log, Does.Contain("DESYNC at turn 3 with Tidus"));
            Assert.That(yuna.Said, Does.Not.Contain("host played"));
        }

        /// <summary>Only the host stands in for somebody: from anyone else such a command is no command.</summary>
        [Test]
        public void NobodyButTheHostPlaysForAnother()
        {
            using var t = new Table_(_dir, 3, Rules(false));
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Waits == 1), "all wait for Yuna");
            t.Relay(12, 0, 3, Cmd(First, 2, 1));
            t.Frames(30);
            Assert.That(t.Players.Where(p => p.Name != "Wakka").Select(p => p.Game.Waits), Is.All.EqualTo(1));
        }

        // ---- R2: taking turns, every menu point of the party is the next player's -------------------------------------------

        /// <summary>A Switch brings another character in, who comes to a menu point in the same turn: the next player answers it.</summary>
        [Test]
        public void ASwitchPassesTheTurnToTheNextPlayer([Values(2, 3)] int count, [Values(false, true)] bool out_and_in)
        {
            using var t = new Table_(_dir, count, Rules(true), before: p => { if (out_and_in) p.Game.TwiceAt = 2; else p.Game.SwitchAt = 2; });
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
            // the round goes on at every one: twelve turns, nine of them the party's, and one more menu point in the second
            var whose = t["Tidus"].Game.Played.Where(x => !x.EndsWith("instinct")).Select(x => x.Split(':')).ToList();
            Assert.That(whose.Count, Is.EqualTo(10));
            Assert.That(whose.Select(x => x[2]), Is.EqualTo(Enumerable.Range(0, 10).Select(i => (0x30 + i % count).ToString("x"))));
            Assert.That(whose.Where(x => x[0] == "2").Select(x => x[1]), Is.EqualTo(new[] { "1", out_and_in ? "1" : "5" }));
            Assert.That(t.Of(4).Select(m => m.From), Is.EqualTo(Enumerable.Range(0, 10).Select(i => t.Players[i % count].Id)), "each said by who it was");
        }

        // ---- R3 and R4: the fiends of a player who is gone ------------------------------------------------------------------

        private Table_ Fiends(int count, params string[] masters)
        {
            var t = new Table_(_dir, count, Rules(false), mode: FiendMode, before: p =>
            {
                foreach (int slot in new[] { 0, 1, 2, 0x14, 0x15 }) p.State.Battlers.Add(new ModBattler { Index = slot, Name = "B" + slot, Letter = "", Enemy = slot >= 0x14 });
            });
            foreach (string name in masters) t[name].Click("Play the fiends");
            t.Until(() => masters.All(name => t[name].Text.Contains("Play the party instead")), "the relay has told everybody", 200);
            return t;
        }

        /// <summary>The host stands in for a master who does not answer as for anybody else: her window goes, and the fiend stays hers.</summary>
        [Test]
        public void TheHostsCommandForAMastersFiendIsPlayedInEveryGame()
        {
            using var t = Fiends(3, "Yuna");
            var yuna = t["Yuna"];
            ModWindow Picker() => yuna.Mod.OpenWindows.FirstOrDefault(w => w.Id == "fiend");
            t.Fight();
            t.Until(() => Picker() != null && t.Players.All(p => p.Game.Waits == 0x14), "all wait for her fiend");
            t.Relay(9, 0, 3, Cmd(First, 3, 0x14, FiendBlock(0x14, 0x4001, 2)));
            HostPlays(t, 3, 0x14, FiendBlock(0x14, 0x4001, 2));
            t.Until(() => t.Players.All(p => p.Game.Turn > 3), "it goes on in every game", 60);
            foreach (var p in t.Players) Assert.That(In(p, 3), Is.EqualTo(new[] { "3:20:1" }), p.Name);
            Assert.That((Picker(), yuna.Services.Toasts.Count(x => x == HostPlayed)), Is.EqualTo(((ModWindow)null, 1)), yuna.Said);
            yuna.Acts = p => { if (Picker() is { } w) p.Click("Act on instinct", w); };
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            Split(t);
            Assert.That(t.Of(4).Where(m => m.Payload[9] >= 0x14).Select(m => (m.From, U32(m.Payload, 5))), Is.EqualTo(new[] { (9u, 3u), (7u, 8u), (7u, 12u) }), "her later turns are hers");
        }

        /// <summary>
        /// A guest does nothing for a freed fiend but wait: from a desktop host the word comes, and only then does it act. A game that
        /// chose by itself would be ahead of the others by a turn that they had not agreed on.
        /// </summary>
        [Test]
        public void AGuestWaitsForTheHostsWordForAFreedFiend()
        {
            using var t = Fiends(3, "Yuna");
            t.Fight();
            var (host, wakka) = (t["Tidus"], t["Wakka"]);
            t["Yuna"].Click("Leave the room");
            t.Until(() => t.Of(10).Count == 1, "the host gives her fiends away", 60);
            Assert.That(U32(t.Of(10).Single().Payload, 9), Is.EqualTo(9u), "a Seat names the host");
            host.Game.NoPlain = 8; // (it does not come to it yet)
            t.Until(() => wakka.Game.Waits == 0x14 && host.Game.Waits == 0x14, "the fiend's turn");
            t.Frames(30);
            Assert.That((In(wakka, 3).Length, wakka.Game.Calls.Contains("plain")), Is.EqualTo((0, false)), "it says nothing by itself");
            t.Until(() => host.Game.Over && wakka.Game.Over, "and with the host's word it goes on to the end");
            t.Same("Tidus", "Wakka");
            var words = t.Of(4).Where(m => m.Payload[9] >= 0x14).ToList();
            Assert.That(words.Select(m => (m.From, m.Target, U32(m.Payload, 5), m.Payload[9])), Is.EqualTo(new[] { (9u, 0u, 3u, (byte)0x14), (9u, 0u, 8u, (byte)0x15), (9u, 0u, 12u, (byte)0x14) }));
            foreach (var m in words) Assert.That(FakeRelay.Hex(m.Payload), Is.EqualTo(FakeRelay.Hex(Cmd(First, U32(m.Payload, 5), m.Payload[9]))), "the plain command");
        }

        /// <summary>
        /// Where only the host's word counts, the battle's window names the host for as long as it does not come, to everybody else:
        /// for a freed fiend, and with a desktop game for a second menu point too. With the word that is over.
        /// </summary>
        [Test]
        public void TheWindowNamesTheHostWhileItsWordIsWaitedFor([Values(false, true)] bool fiend)
        {
            using var t = fiend ? Fiends(3, "Yuna") : new Table_(_dir, 3, Rules(false), before: p => p.Game.TwiceAt = 2);
            foreach (var p in t.Players) p.Game.TurnFrames = 60; // (the window is drawn five times a second at most)
            if (!fiend) WithADesktopGame(t);
            t.Fight();
            var (host, wakka) = (t["Tidus"], t["Wakka"]);
            if (fiend) t["Yuna"].Click("Leave the room");
            var guests = fiend ? new[] { wakka } : new[] { t["Yuna"], wakka };
            int turn = fiend ? 3 : 2, before = fiend ? 0 : 1, actor = fiend ? 0x14 : 1;
            host.Game.NoPlain = 8; // (two seconds)
            t.Until(() => t.Players.Where(p => p == host || guests.Contains(p)).All(p => p.Game.Turn == turn && p.Game.Waits == actor && In(p, turn).Length == before), "the host's to answer");
            t.Frames(40);
            foreach (var p in guests) Assert.That(Shown(p.Hud), Does.StartWith("Waiting for Tidus...\nTime | -\n"), p.Name);
            Assert.That(Shown(host.Hud), Does.StartWith("The battle goes on\n"), "it waits for nobody");
            t.Until(() => guests.All(p => In(p, turn).Length == before + 1), "its word", 200);
            t.Frames(20);
            foreach (var p in guests) Assert.That((p.Game.Turn, Shown(p.Hud).Split('\n')[0]), Is.EqualTo((turn, "The battle goes on")), p.Name);
        }

        /// <summary>The host's word for a fiend comes before this game has heard that its player went, or been at that turn.</summary>
        [Test]
        public void TheHostsWordForAFreedFiendMayComeEarly()
        {
            using var t = Fiends(3, "Yuna");
            t["Wakka"].Game.TurnFrames = 50;
            t.Fight();
            t["Yuna"].Click("Leave the room");
            t.Until(() => t["Tidus"].Game.Turn > 3 && t["Wakka"].Game.Turn < 3, "the host is past it", 400);
            t["Wakka"].Game.TurnFrames = 0;
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "it ends");
            t.Same("Tidus", "Wakka");
            Split(t);
        }

        /// <summary>With another master in the battle, and with a host who is one: a leaver's fiends are nobody's all the same.</summary>
        [Test]
        public void ALeaversFiendsNeverGoToAnotherMaster([Values(false, true)] bool theHostIsOne)
        {
            using var t = Fiends(4, theHostIsOne ? new[] { "Yuna", "Tidus" } : new[] { "Yuna", "Wakka" });
            t.Fight();
            uint other = theHostIsOne ? 9u : 12u;
            int hers = theHostIsOne ? 0x15 : 0x14; // (dealt in the order they joined: Tidus, Yuna, Wakka)
            Assert.That(Enumerable.Range(0x14, 2).Select(slot => U32(t.Of(1).Single().Payload, 11 + 4 * slot)), Is.EqualTo(theHostIsOne ? new[] { 9u, 7u } : new[] { 7u, 12u }));
            t["Yuna"].Click("Leave the room");
            t.Until(() => t.Of(10).Count == 1, "the host's Seat", 60);
            t.Frames(10);
            foreach (string name in new[] { "Tidus", "Wakka", "Lulu" })
            {
                Assert.That(t[name].Game.Seats[hers], Is.EqualTo("host"), name);
                Assert.That(t[name].Game.Seats[hers == 0x14 ? 0x15 : 0x14], Is.EqualTo(t[name].Id == other ? "local" : "remote"), name);
                Assert.That(t[name].Said, Does.Contain("Yuna's fiends act on their own now."), name);
            }
        }

        // ---- R5: what an End says of the save ---------------------------------------------------------------------------------

        /// <summary>The End has the hash of the save the battle left and not of its last turn; 0 only where a Game Over leaves none.</summary>
        [TestCase("victory", false, 1u)]
        [TestCase("escape", false, 2u)]
        [TestCase("defeat", false, 3u)]
        [TestCase("defeat", true, 3u)]
        public void AnEndCarriesTheHashOfTheSave(string how, bool gameOver, uint result)
        {
            using var t = new Table_(_dir, 2, before: p => (p.Game.Ends, p.Game.GameOver) = (how, gameOver));
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends");
            t.Frames(20);
            var end = t.Of(7).Single();
            var host = t["Tidus"].Game;
            Assert.That(host.SaveHash, Is.Not.EqualTo(host.Hash));
            Assert.That((end.From, end.Target, FakeRelay.Hex(end.Payload)), Is.EqualTo((9u, 0u, FakeRelay.Hex(Small(7, First, result, gameOver ? 0 : host.SaveHash)))));
            foreach (var p in t.Players) Assert.That(p.Said, Does.Not.Contain("ended this battle differently"), p.Name);
        }

        /// <summary>What a desktop host's End says is compared with our own save, whichever comes first; a Game Over's is not.</summary>
        [TestCase(0u, false, false)]
        [TestCase(1u, true, false)]
        [TestCase(null, false, false)]
        [TestCase(0u, false, true)]
        [TestCase(1u, true, true)]
        public void ADesktopHostsEndIsComparedWithOurSave(uint? other, bool differs, bool first)
        {
            using var t = new Table_(_dir, 2, before: p => p.Game.Turns = p.Name == "Tidus" ? 100 : 12);
            t.Fight();
            var yuna = t["Yuna"];
            if (first) t.Until(() => yuna.Game.Turn == 11, "hers is nearly over");
            else t.Until(() => yuna.Game.Over, "hers is over");
            t.Relay(9, 0, 3, Small(7, First, 1, other ?? yuna.Game.SaveHash));
            t.Until(() => yuna.Game.Over, "hers is over");
            t.Frames(5);
            Assert.That(yuna.Said.Contains("The games ended this battle differently"), Is.EqualTo(differs), yuna.Said);
        }

        // ---- R6: how long a guest waits for Go ---------------------------------------------------------------------------------

        /// <summary>
        /// Two minutes from the Start, as the desktop has it: a host in a browser may still fetch the battle's files. Not from when our
        /// own game had loaded, however long that took.
        /// </summary>
        [Test]
        public void AGuestWaitsTwoMinutesFromTheStartForGo([Values(3, 1200)] int loadFrames)
        {
            using var t = new Table_(_dir, 2, before: p => p.Game.LoadFrames = p.Name == "Yuna" ? loadFrames : 1000000);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(1).Count == 1, "the Start");
            double start = t.Now;
            t.Until(() => t["Yuna"].Game.Loaded, "she has loaded", 2000);
            t.Until(() => t.Now - start > 119000, "nearly two minutes", 9000);
            Assert.That((t["Yuna"].Game.Shared, t.Of(9).Count), Is.EqualTo((true, 0)), "she waits");
            t.Until(() => t.Of(9).Count == 1, "she asks to be let go of", 200);
            Assert.That(t.Now - start, Is.InRange(120000, 120600));
            Assert.That((U32(t.Of(9).Single().Payload, 5), U32(t.Of(9).Single().Payload, 9)), Is.EqualTo((8u, 6u)), "a proposal, for want of a Go");
            t.Until(() => !t["Yuna"].Game.Shared, "and is", 60);
        }

        [Test]
        public void AGoAfterNearlyTwoMinutesStillBeginsTheBattle()
        {
            using var t = new Table_(_dir, 2, before: p => { if (p.Name == "Tidus") p.Game.LoadFrames = 7000; });
            t.Until(() => t.Players.All(p => p.Game.Role != null), "armed");
            t["Tidus"].Game.Encounter();
            t.Until(() => t.Of(1).Count == 1, "the Start");
            double start = t.Now;
            t.Until(() => t.Of(3).Count == 1, "Go", 9000);
            Assert.That(t.Now - start, Is.InRange(110000, 114000), "as long as the longest the desktop's notes tell of");
            t.Until(() => t.Players.All(p => p.Game.Over), "it is played by both to the end");
            t.Same();
        }

        // ---- R8: the messages and the words ------------------------------------------------------------------------------------

        private static DynValue Decode(Script lua, byte[] payload)
        {
            lua.Globals["BODY"] = FakeRelay.Text(payload);
            return lua.DoString("return Proto.decode(BODY)");
        }

        private static void Reads(Script lua, byte[] payload, string kind, params (string Field, object Value)[] fields)
        {
            var got = Decode(lua, payload).ToScalar();
            Assert.That(got.Type, Is.EqualTo(DataType.Table), kind);
            Assert.That((got.Table.Get("kind").String, got.Table.Get("battle").Number), Is.EqualTo((kind, (double)First)));
            foreach (var (field, value) in fields) Assert.That(got.Table.Get(field).ToObject(), Is.EqualTo(value), kind + "." + field);
            lua.Globals["M"] = got;
            Assert.That(FakeRelay.Hex(lua.DoString("return (assert(Proto.encode(M)))").String), Is.EqualTo(FakeRelay.Hex(payload)), kind);
        }

        [Test]
        public void AwayCallAndAfterAreReadAndWrittenByteForByte()
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            byte[] Away(byte on) => FakeRelay.FromHex("0d" + "01000900" + on.ToString("x2"));
            Reads(lua, Away(1), "away", ("on", true));
            Reads(lua, Away(0), "away", ("on", false));
            Reads(lua, FakeRelay.FromHex("0e" + "01000900" + "05000000" + "00000000"), "call", ("chr", 5.0));
            Reads(lua, FakeRelay.FromHex("0f" + "01000900" + "01efcdab" + "78563412"), "after", ("rule", (double)0xABCDEF01), ("hash", (double)0x12345678));
            foreach (byte[] bad in new[]
                     {
                         Away(2), Away(255), Away(1).Take(5).ToArray(), Away(1).Append((byte)0).ToArray(), FakeRelay.FromHex("0c" + "01000900" + "01"),
                         Small(13, First, 1), Small(14, First, 0x12), Small(14, First, 5, 1), Small(14, First, 0xFFFFFFFF), Small(16, First), Small(11, First),
                     })
                Assert.That(Decode(lua, bad).ToScalar().IsNil(), Is.True, FakeRelay.Hex(bad));
            foreach (string bad in new[] { "{ kind = 'away', battle = 1 }", "{ kind = 'away', battle = 1, on = 1 }", "{ kind = 'away', battle = -1, on = true }", "{ kind = 'call', battle = 1, chr = 18 }",
                         "{ kind = 'call', battle = 1, chr = -1 }", "{ kind = 'after', battle = 1, rule = 1 }", "{ kind = 'after', battle = 1, rule = 2^32, hash = 0 }" })
                Assert.That(lua.DoString("return Proto.encode(" + bad + ")").ToScalar().IsNil(), Is.True, bad);
        }

        [Test]
        public void EveryReasonToDropOutHasItsWords()
        {
            var lua = Libraries("Proto = require('lib.battle_proto')");
            foreach (int reason in new[] { 1, 2, 3, 4, 5, 6, 7, 9, 10, 11 }) Assert.That(Lua(lua, $"Proto.WHY[{reason}]"), Is.Not.EqualTo("nil").And.Not.Empty, "" + reason);
            Assert.That((Lua(lua, "Proto.WHY[10]"), Lua(lua, "Proto.WHY[11]")), Is.EqualTo(("did not take the duel", "heard nothing from the other player in the duel")));
        }

        /// <summary>What a desktop game says besides, in the middle of a battle: it is known, and changes nothing.</summary>
        [Test]
        public void AwayCallAndAfterChangeNothingInABattle()
        {
            using var t = new Table_(_dir, 3, Rules(false));
            t["Yuna"].Idle = true;
            t.Fight();
            t.Until(() => t.Players.All(p => p.Game.Waits == 1), "all wait for Yuna");
            foreach (uint from in new[] { 9u, 12u })
                foreach (string body in new[] { "0d0100090001", "0d0100090000", "0d0100090007", "0e010009000500000000000000", "0f0100090001efcdab78563412" })
                    t.Relay(from, 0xFFFFFFFF, 3, FakeRelay.FromHex(body));
            t.Frames(10);
            t["Yuna"].Idle = false;
            t.Until(() => t.Players.All(p => p.Game.Over), "it ends for all");
            t.Same();
            t.Relay(9, 0, 3, FakeRelay.FromHex("0f0100090001efcdab78563412")); // (After, where it belongs)
            t.Frames(10);
            foreach (var p in t.Players) Assert.That(p.Mod.Running, Is.True, p.Mod.Error);
        }

        /// <summary>Somebody is out for a reason of the desktop's: the others are told in words, and play on.</summary>
        [TestCase(10u, "Yuna did not take the duel")]
        [TestCase(11u, "Yuna heard nothing from the other player in the duel")]
        public void WhoDropsOutForAReasonOfTheDesktopsIsNamedWithIt(uint reason, string words)
        {
            using var t = new Table_(_dir, 3, Rules(false));
            t["Yuna"].Idle = true;
            t.Fight();
            t["Yuna"].Frozen = true;
            t.Relay(7, 0, 3, Small(9, First, reason));
            t.Until(() => t["Tidus"].Game.Over && t["Wakka"].Game.Over, "the two play on to the end");
            foreach (string name in new[] { "Tidus", "Wakka" }) Assert.That(t[name].Log, Does.Contain(words + ": the host plays for them."), name);
        }

        // ---- an FFXU from before these rules --------------------------------------------------------------------------------------

        internal static byte[] Announced(byte version, params string[] features) => Bytes(w =>
        {
            w.Write(new byte[] { 0x46, 0x46, 0x58, 0x55, version, (byte)features.Length });
            foreach (string name in features) FakeRelay.Str(w, name);
            w.Write(new byte[] { 4, 1, 2, 255, 0 });
        });

        /// <summary>
        /// It would play the same battle by other rules, and nobody would notice before the games split. So neither shares a battle with
        /// the other: ours sees its old name for them, and it asks for that name in ours, which no longer says it.
        /// </summary>
        [Test]
        public void AnOlderFfxuSharesNoBattleWithOurs([Values(CoopMode, FiendMode)] byte mode)
        {
            using var t = new Table_(_dir, 2, mode: mode);
            t.Until(() => t.Players.All(p => p.Game.Role != null), "two of one version share battles");
            t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(20, "Cid")));
            t.Relay(20, 0, 0xF0, Announced(1, "coop", "parity1", "parity2", "hash_no_cues", "fiend_seats"));
            t.Frames(400);
            Assert.That(t.Players.Select(p => p.Game.Role), Is.All.Null);
            foreach (var p in t.Players)
                Assert.That(p.Text, Does.Contain("Cid's FFXU is older and plays shared battles by other rules: both need the same version"), p.Name);
            t["Tidus"].Game.Encounter();
            t.Frames(60);
            Assert.That(t.Battle, Is.Empty, "and the host's battle is its own");
            // what the old one looks at in our announce (its lib/battle_proto.lua's bars(): coop, parity1 and parity2)
            var sent = FakeRelay.FromHex(t["Tidus"].Sent(0x06).First(x => x.Substring(2, 2) == "f0"));
            string text = FakeRelay.Text(sent.Skip(11).ToArray());
            Assert.That((text[4], text.Contains("\u0005\0coop2"), text.Contains("\u0004\0coop")), Is.EqualTo(((char)2, true, false)));
        }
    }
}
