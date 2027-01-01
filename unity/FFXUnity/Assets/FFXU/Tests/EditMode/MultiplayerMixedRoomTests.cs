// FFXU (lane mp-crossimpl-coop-open): rooms of shared battles in which some play the desktop multiplayer mod or the web version.
// Whole mods joined by a scripted relay, over the made-up ffxu.battle_sync of MultiplayerCoopTests. A player of another game is
// one of Table_.Others: nobody hears an announce of theirs, they hear none, and their Poses say what the test has them say. What
// is expected of the rules is the desktop mod's own choice (its Session.ParityRules, public domain).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Modding;
using FFXU.Runtime.Field;
using MoonSharp.Interpreter;
using NUnit.Framework;
using static FFXU.Tests.MultiplayerCoopTests;

namespace FFXU.Tests
{
    public sealed class MultiplayerMixedRoomTests
    {
        private const string Id = "multiplayer";
        private const byte CoopMode = 1, FiendMode = 2;
        private const uint First = (9u << 16) + 1;
        /// <summary>What today's desktop mod and web version claim in a Fiend Master room: duels, both parity rules, fiend seats, no cues in the hash.</summary>
        private static readonly (byte, byte) Today = (0x46, 0x50);
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-mixed-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder()
        {
            try { MultiplayerModLoads.Unload(); }
            finally
            {
                RemoteFigures.ResetForTest();
                if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            }
        }

        /// <summary>A room of players whose games share Overdrives, as every desktop and web game does; <paramref name="others"/> play those.</summary>
        private Table_ Room(int count, Dictionary<string, (byte, byte)?> others, byte mode = CoopMode, string settings = "{}", Action<Player> before = null)
        {
            var t = new Table_(_dir, count, settings, join: false, mode: mode, before: p =>
            {
                MultiplayerBattleWiringTests.Scores(p);
                p.State.HasLeader = true;
                if (mode == FiendMode) MultiplayerFiendMasterTests.Fiends(p);
                before?.Invoke(p);
            });
            RemoteFigures.ClockForTest = () => t.Now;
            foreach (var (name, claims) in others.Select(x => (x.Key, x.Value))) t.Others[t[name].Id] = claims;
            t.Join();
            return t;
        }

        private static Dictionary<string, (byte, byte)?> Others(params (string Name, (byte, byte)? Claims)[] all) => all.ToDictionary(x => x.Name, x => x.Claims);

        private static string Lua(Player p, string expression) => p.Mod.Script.DoString("return tostring(" + expression + ")").String;

        /// <summary>The battle was played to its end by all, turn by turn the same, and its End has the hash of everybody's save.</summary>
        private static void Equal(Table_ t, uint rules)
        {
            t.Until(() => t.Players.All(p => p.Game.Over), "the battle ends everywhere");
            t.Frames(20);
            t.Same();
            var start = t.Of(1).Single();
            Assert.That((start.From, (uint)start.Payload[10]), Is.EqualTo((t.Host, rules)), "the Start's rules");
            var end = t.Of(7).Single();
            Assert.That((end.From, U32(end.Payload, 5)), Is.EqualTo((t.Host, 1u)), "a victory");
            foreach (var p in t.Players)
            {
                Assert.That(p.Game.SaveHash, Is.EqualTo(U32(end.Payload, 9)), p.Name + "'s save");
                foreach (var (from, _, hash) in t.Of(5).Where(m => m.From == p.Id))
                    Assert.That(U32(hash, 9), Is.EqualTo(t.Players[0].Game.Hashes[(int)U32(hash, 5) - 1]), p.Name + ", turn " + U32(hash, 5));
                Assert.That(p.Log, Does.Not.Contain("DESYNC"), p.Name);
                Assert.That(p.Sent(0x05), Is.Empty, p.Name + " stays in the room");
            }
            Assert.That((t.Of(2).Count, t.Of(3).Count, t.Of(9).Count, t.Of(10).Count), Is.EqualTo((t.Players.Count - 1, 1, 0, 0)), "Ready, Go, and nobody is out");
        }

        // ---- which rules ---------------------------------------------------------------------------------------------------

        /// <summary>For each of the 256 capability bytes the parity rules are the desktop's: none without 0x02, both only with 0x04 too.</summary>
        [Test]
        public void TheRulesOfACapabilityByteAreTheDesktops()
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            MultiplayerModLoads.Load(host, _dir, "Proto = require('lib.battle_proto')");
            var lua = host.Find(Id).Script;
            for (int caps = 0; caps < 256; caps++)
                Assert.That(lua.DoString("return Proto.rules_of(" + caps + ")").Number, Is.EqualTo((caps & 2) == 0 ? 0 : (caps & 4) == 0 ? 1 : 3), "0x" + caps.ToString("x2"));
            // of a Start all these can be played, and no other: neither the second parity rule without the first, nor a rule we do not know
            for (int rules = 0; rules < 256; rules++)
                Assert.That(lua.DoString("return Proto.known_rules(" + rules + ")").Boolean, Is.EqualTo((rules & 0x3C) == 0 && (rules & 3) != 2), "0x" + rules.ToString("x2"));
        }

        /// <summary>A host's battle has the rules that every game in the room knows, and the battle is played by them to the same end.</summary>
        [TestCase(0x06, 0x40, 0x83u)]
        [TestCase(0x06, 0x50, 0x83u)]
        [TestCase(0x46, 0x50, 0x83u)]
        [TestCase(0xC6, 0x50, 0x83u)]
        [TestCase(0x06, 0x00, 0x03u)]
        [TestCase(0x02, 0x00, 0x01u)]
        [TestCase(0x02, 0x40, 0x81u)]
        [TestCase(0x04, 0x00, 0x00u)]
        [TestCase(0x00, 0x40, 0x80u)]
        [TestCase(0x00, 0x00, 0x00u)]
        [TestCase(0xFF, 0xFF, 0x83u)]
        public void OurBattleHasTheRulesThatTheOtherGameKnows(int caps, int caps2, uint rules)
        {
            using var t = Room(2, Others(("Yuna", ((byte)caps, (byte)caps2))));
            t.Until(() => t["Tidus"].Game.Role == "host", "armed", 400);
            Assert.That(t["Tidus"].Game.Rules, Is.EqualTo(rules));
            t.Fight();
            Assert.That(t.Players.Select(p => Lua(p, "ALIKE()")), Is.All.EqualTo("false"), "by the desktop's rules where ours are others");
            Equal(t, rules);
        }

        /// <summary>Who watches counts as who plays does, and so does FFXU's announce; when one goes, the rules follow.</summary>
        [Test]
        public void TheRulesAreTheIntersectionOfAllInTheRoom()
        {
            using var t = Room(4, Others(("Yuna", (0x06, 0x40)), ("Lulu", (0x02, 0x40))));
            var tidus = t["Tidus"];
            t.Until(() => tidus.Game.Rules == 0x81, "Lulu's game knows one parity rule", 400);
            t["Lulu"].Click("Leave the room");
            t.Until(() => tidus.Game.Rules == 0x83, "without her both", 200);
            t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(40, "Cid", spectator: 1)));
            t.Until(() => tidus.Game.Role == null, "he has just come, and nobody knows what his game can do", 60);
            t.Until(() => tidus.Text.Contains("Battles are not shared yet: Cid has just come."), "the window says so", 60);
            t.Relay(40, 0, 1, PoseOf(1));
            t.Until(() => tidus.Game.Role == "host", "his Pose claims nothing", 100);
            Assert.That(tidus.Game.Rules, Is.EqualTo(0u), "so the battles have no rule");
            var knows = PoseOf(2);
            (knows[35], knows[39]) = (0x06, 0x40);
            t.Relay(40, 0, 1, knows);
            t.Until(() => tidus.Game.Rules == 0x83, "a newer one does", 100);
            t.ToAll(FakeRelay.MemberLeft(40, 0));
            t.Frames(60);
            Assert.That(tidus.Game.Rules, Is.EqualTo(0x83));
            foreach (string name in new[] { "Yuna", "Wakka" }) Assert.That((t[name].Game.Role, t[name].Game.Rules), Is.EqualTo(("guest", 0u)), name);
        }

        /// <summary>Whose Pose does not come (at the title, say) is waited for a few seconds and then counts as one whose game knows no rule,
        /// as the desktop has it. They are never sent away for it, and neither do we go.</summary>
        [Test]
        public void AMemberWithoutAPoseCountsAsOneWithoutRules()
        {
            using var t = Room(2, Others(("Yuna", null)));
            var tidus = t["Tidus"];
            t.Frames(100);
            Assert.That(tidus.Game.Role, Is.Null);
            Assert.That(tidus.Text, Does.Contain("Battles are not shared yet: Yuna has just come."));
            t.Until(() => tidus.Game.Role == "host", "shared all the same", 400);
            Assert.That(tidus.Game.Rules, Is.EqualTo(0u));
            t.Fight();
            Equal(t, 0);
        }

        // ---- whole battles ---------------------------------------------------------------------------------------------------

        /// <summary>Co-op with another game on either side, as host and as guest: longer in the room than FFXU once waited, then a battle whose
        /// every turn and End are the same in all.</summary>
        [Test]
        public void ACoopBattleWithAnotherGameIsTheSameInAll([Values("Tidus", "Yuna", "Tidus Wakka", "Yuna Wakka")] string others, [Values(false, true)] bool takeTurns)
        {
            var names = others.Split(' ');
            using var t = Room(names.Length + 1, Others(names.Select(n => (n, ((byte, byte)?)((byte)0x06, (byte)0x40))).ToArray()),
                settings: takeTurns ? "{\"take_turns\":true}" : "{}");
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Frames(125, 128);
            foreach (var p in t.Players) Assert.That(p.Text, Does.Contain("Battles are shared.").And.Contain("Leave the room"), p.Name + ", after a quarter of a minute");
            t.Fight();
            Equal(t, 0x83);
            var whose = t.Players[0].Game.Played.Where(x => !x.EndsWith("instinct")).Select(x => x.Split(':')[2]).Distinct();
            Assert.That(whose.Count(), Is.EqualTo(t.Players.Count), "everybody's own choices came through");
        }

        /// <summary>
        /// Fiend Master with another game on either side. Those have no button to ask for the fiends by, so our host gives them to the
        /// other game's player when nobody else wants them; and a host of another game gives them to us.
        /// </summary>
        [Test]
        public void AFiendMasterBattleWithAnotherGameIsTheSameInBoth([Values("Tidus", "Yuna")] string other)
        {
            using var t = Room(2, Others((other, Today)), FiendMode);
            t.Fight();
            Equal(t, 0x83);
            byte[] start = t.Of(1).Single().Payload;
            uint Seat(int slot) => U32(start, 11 + 4 * slot);
            Assert.That(Enumerable.Range(0, 18).Select(Seat), Is.All.EqualTo(9u), "the host has the party");
            Assert.That(Enumerable.Range(0x14, 8).Select(Seat), Is.All.EqualTo(7u), "and the other the fiends");
            var fiends = t.Of(4).Where(m => m.Payload[9] >= 0x14).ToList();
            Assert.That(fiends, Is.Not.Empty);
            Assert.That(fiends.All(m => m.From == 7 && m.Payload[13] == 1), Is.True, "every one a move that was chosen");
        }

        /// <summary>Among FFXU's players nobody is made to play the fiends; who asks for them has them before anybody who did not; and a game
        /// that does not say it can play them is not given any.</summary>
        [Test]
        public void WhoAskedForTheFiendsHasThemFirst()
        {
            using var t = Room(4, Others(("Wakka", Today), ("Lulu", Today)), FiendMode, "{\"fiend_master\":15}");
            string Masters() => Lua(t["Tidus"], "table.concat(require('lib.fiend_master').masters(ROOM(), { 9, 7, 12, 15 }), ' ')");
            t.Frames(60);
            Assert.That(Masters(), Is.EqualTo("15"), "the one the settings name");
            t.ToAll(FakeRelay.RoomUpdated(FiendMode, "{\"fiend_master\":7}"));
            t.Frames(100);
            Assert.That(Masters(), Is.EqualTo("12"), "Yuna plays FFXU, and would press the button");
            t.Others[12] = (0x06, 0x40);
            t.Frames(100);
            Assert.That(Masters(), Is.EqualTo("15"), "Wakka's game does not say that it can");
            t.Others[15] = (0x06, 0x40);
            t.Frames(100);
            Assert.That(Masters(), Is.Empty, "then they act on their own");
            t["Yuna"].Click("Play the fiends");
            t.Others[12] = Today;
            t.Frames(100);
            Assert.That(Masters(), Is.EqualTo("7"));
        }

        // ---- what the desktop does otherwise than FFXU's games among themselves -------------------------------------------------

        /// <summary>By itself, from who announced FFXU and who did not: the second menu point of a turn is the host's to answer, and Wakka's
        /// reels are checked as the desktop checks them. Without another game in the battle neither is so.</summary>
        [Test]
        public void AnotherGameInTheBattleBringsTheDesktopsRules([Values(null, "Tidus", "Yuna", "Wakka")] string other)
        {
            using var t = Room(3, other == null ? Others() : Others((other, Today)), before: p => p.Game.TwiceAt = 2);
            byte pick = 0x30;
            foreach (var p in t.Players) p.Pick = pick++;
            t.Fight();
            string mixed = other == null ? "true" : "false";
            // (the made-up other game is one of FFXU's, which takes all of us for others)
            foreach (var p in t.Players) Assert.That((Lua(p, "ALIKE()"), Lua(p, "WIDE()")), Is.EqualTo((mixed, mixed)), p.Name);
            Equal(t, 0x83);
            foreach (var p in t.Players)
                Assert.That(p.Game.Played.Where(x => x.StartsWith("2:")), Is.EqualTo(new[] { "2:1:31", other == null ? "2:1:31" : "2:1:instinct" }), p.Name);
        }

        /// <summary>One who only watches is in no battle: with another game among those the battle is still one of FFXU's games alone.</summary>
        [Test]
        public void AnotherGameThatOnlyWatchesChangesNoTurns()
        {
            using var t = Room(2, Others());
            t.ToAll(FakeRelay.MemberJoined(new FakeRelay.Member(40, "Cid", spectator: 1)));
            t.Relay(40, 0, 1, PoseOf(1));
            t.Until(() => t["Tidus"].Game.Role == "host" && t["Tidus"].Game.Rules == 0, "his Pose claims nothing", 100);
            t.Fight();
            Assert.That(t.Players.Select(p => Lua(p, "ALIKE()")), Is.All.EqualTo("true"));
            Equal(t, 0);
        }

        /// <summary>Other games go on with the next host when theirs is gone, and would wait for our characters: they hear that we are out.
        /// FFXU's games among themselves have nothing to say, since all of them play on alone.</summary>
        [Test]
        public void WhenTheHostGoesTheOtherGamesHearThatWeAreOut([Values(false, true)] bool mixed)
        {
            using var t = Room(3, mixed ? Others(("Tidus", Today), ("Wakka", Today)) : Others());
            foreach (var p in t.Players) p.Idle = true;
            t.Fight();
            t["Tidus"].Frozen = true;
            t.ToAll(FakeRelay.HostChanged(12), 9);
            t.ToAll(FakeRelay.MemberLeft(9, 3), 9);
            t.Until(() => !t["Yuna"].Game.Shared && !t["Wakka"].Game.Shared, "both are let go", 100);
            t.Frames(10);
            var dropped = t.Of(9).Where(m => m.From == 7).ToList();
            Assert.That(dropped.Select(m => (m.Target, U32(m.Payload, 1), U32(m.Payload, 5))), Is.EqualTo(mixed ? new[] { (0xFFFFFFFFu, First, 1u) } : new (uint, uint, uint)[0]));
            Assert.That(t["Yuna"].Log, Does.Contain("You play on alone: the host is gone."));
        }

        // ---- Starts of another game's host ----------------------------------------------------------------------------------------

        private static byte[] Start(uint battle, byte flags, byte rules) => Bytes(w =>
        {
            w.Write((byte)1); w.Write(battle); w.Write(50u); w.Write(flags); w.Write(rules);
            for (int slot = 0; slot < 31; slot++) w.Write(slot < 18 ? slot % 2 == 0 ? 9u : 7u : 0u);
            w.Write(new byte[426 - 11 - 124]);
        });

        /// <summary>Every set of rules a desktop host can choose for us is played, also none; a duel of two others is sat out, for the reason the
        /// desktop gives; and a rule we do not know is declined.</summary>
        [TestCase(0x00, 0)]
        [TestCase(0x01, 0)]
        [TestCase(0x03, 0)]
        [TestCase(0x80, 0)]
        [TestCase(0x81, 0)]
        [TestCase(0x83, 0)]
        [TestCase(0xC3, 0)]
        [TestCase(0x02, 9)]
        [TestCase(0x87, 9)]
        [TestCase(0x8B, 9)]
        [TestCase(0x93, 9)]
        [TestCase(0xA3, 10)]
        public void AStartOfAnotherGamesHostIsPlayedByItsRules(int rules, int refused)
        {
            using var t = Room(2, Others(("Tidus", Today)));
            var yuna = t["Yuna"];
            t.Until(() => yuna.Game.Role == "guest", "armed", 400);
            t["Tidus"].Frozen = true;
            t.Relay(9, 0, 3, Start(First, 0, (byte)rules));
            t.Until(() => refused > 0 ? t.Of(9).Count > 0 : t.Of(2).Count > 0, refused > 0 ? "she says no" : "she is ready", 200);
            Assert.That(yuna.Game.Borrowed, Is.EqualTo(refused == 0));
            if (refused > 0) Assert.That((t.Of(9).Single().From, U32(t.Of(9).Single().Payload, 5)), Is.EqualTo((7u, (uint)refused)));
            if (refused == 10) Assert.That(yuna.Said, Does.Not.Contain("No shared battle"), "it was none of hers");
        }

        /// <summary>The rules are what the game reads out of the Start, and nothing is taken from its bytes besides. (In a real one the byte that
        /// the made-up one has them at is of the random numbers: taken for the rules, every second battle was a duel.)</summary>
        [Test]
        public void ARandomByteOfAStartIsNotItsRules([Values(0x20, 0x70, 0xFF)] int random)
        {
            using var t = Room(2, Others(("Tidus", Today)), before: p => p.Game.RulesRead = 0x83);
            t.Until(() => t["Yuna"].Game.Role == "guest", "armed", 400);
            t["Tidus"].Frozen = true;
            t.Relay(9, 0, 3, Start(First, 0, (byte)random));
            t.Until(() => t.Of(2).Count > 0, "she is ready", 200);
            Assert.That((t.Of(9).Count, t["Yuna"].Game.Borrowed), Is.EqualTo((0, true)));
        }

        // ---- FFXU's own checks still hold -----------------------------------------------------------------------------------------------

        /// <summary>Two who both play FFXU are still compared by their announces, whoever else is in the room: another version or other data,
        /// and nothing is shared.</summary>
        [TestCase("an older version", "Wakka's FFXU is older and plays shared battles by other rules: both need the same version")]
        [TestCase("other data", "Wakka's game data is not the same as yours")]
        public void AnFfxuThatDoesNotFitIsStillRefusedBesideAnotherGame(string what, string why)
        {
            using var t = Room(3, Others(("Yuna", Today)), before: p => { if (p.Name == "Wakka" && what == "other data") p.Game.DataHash = 9; });
            if (what == "an older version")
            {
                t.Until(() => t["Tidus"].Game.Role == "host", "armed", 400);
                t.Relay(12, 0, 0xF0, MultiplayerDesktopRulesTests.Announced(1, "coop", "parity1", "parity2", "hash_no_cues", "fiend_seats", "overdrives"));
            }
            t.Until(() => t["Tidus"].Text.Contains("Battles are not shared: " + why), "it is said", 400);
            Assert.That(t["Tidus"].Game.Role, Is.Null);
            t["Tidus"].Game.Encounter();
            t.Frames(60);
            Assert.That(t.Battle, Is.Empty, "the host's battle is its own");
        }

        /// <summary>Our announce is out before our first Pose: who gets a Pose without one knows that it is another game's.</summary>
        [Test]
        public void TheAnnounceGoesBeforeTheFirstPose()
        {
            using var t = Room(2, Others());
            t.Frames(60);
            foreach (var p in t.Players)
            {
                var channels = p.Sent(0x06).Select(x => x.Substring(2, 2)).ToList();
                Assert.That(channels.IndexOf("f0"), Is.InRange(0, channels.IndexOf("01") - 1), p.Name);
            }
        }

        /// <summary>Duels are open beside another game's players, in every room, where this game can fight one; blitzball duels stay shut.
        /// What is no message of either is not answered, and where duels are shut too nothing of theirs is claimed, read or answered.
        /// (A whole duel in such a room: MultiplayerDuelFightTests.)</summary>
        [Test]
        public void DuelsAreOpenWhereThisGameCanFightThem([Values(true, false)] bool able, [Values(CoopMode, FiendMode)] byte mode)
        {
            using var t = Room(2, Others(("Tidus", (0xC6, 0x53))), mode, before: p => p.Game.Duels = able);
            t.Frames(134, 48);
            Assert.That(Lua(t["Yuna"], "ROOM().routed[9] ~= nil"), Is.EqualTo(able ? "true" : "false"), "is the duels' channel heard?");
            Assert.That(Lua(t["Yuna"], "ROOM().routed[10] ~= nil"), Is.EqualTo("false"));
            int sent = t["Yuna"].Sent(0x06).Count(x => x.Substring(2, 2) is "09" or "0a");
            t.Relay(9, 7, 9, new byte[40]);
            t.Relay(9, 7, 10, new byte[40]);
            t.Frames(60);
            Assert.That((sent, t["Yuna"].Sent(0x06).Count(x => x.Substring(2, 2) is "09" or "0a")), Is.EqualTo((0, 0)));
            Assert.That(MultiplayerFiendMasterTests.Claims(t["Yuna"]), Is.Not.Empty.And.All.EqualTo(able ? 0x5046 : 0x5006));
        }
    }
}
