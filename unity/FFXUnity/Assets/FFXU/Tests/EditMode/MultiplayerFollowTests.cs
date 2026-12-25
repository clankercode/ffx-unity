// FFXU (lane mp-plugin-follow): lib/follow.lua of the multiplayer mod: a guest without random battles of their own, and the
// offer to go where the host is. The game's side (API 63) is a table made here, the room's side the relay's own messages.
using System;
using System.IO;
using System.Linq;
using FFXU.Modding;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerFollowTests
    {
        private const string Id = "multiplayer";
        private const byte Coop = 1, FiendMaster = 2, Hunt = 3, Wander = 4;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-follow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { _api = null; if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");
        /// <summary>Another mod API for the mod than its own, for a test of an FFXU that lacks a call.</summary>
        private string _api;

        /// <summary>A host with the mod's libraries in a mod's sandbox and <paramref name="main"/> in place of its main.lua.</summary>
        private ModHost Load(string main, IModServices services = null, ModState state = null)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.WriteAllText(Path.Combine(folder, ModManifest.FileName), System.Text.RegularExpressions.Regex.Replace(
                File.ReadAllText(Path.Combine(Bundled, Id, ModManifest.FileName)), "(?m)^api = [0-9]+", m => _api == null ? m.Value : "api = " + _api));
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(services ?? new ModNetServices(), state ?? new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host;
        }

        /// <summary>
        /// The room as main.lua keeps it, fed with the relay's messages (hear), and a game that writes down what it is asked:
        /// `sets` the switch, `warps` the jumps. set_no and warp_no: why it refuses. Nothing moves the clock but run().
        /// </summary>
        private const string World = @"
proto, Room, Handover, Follow = require('lib.proto'), require('lib.room'), require('lib.handover'), require('lib.follow')
now, sets, warps, toasts, changes = 1000, {}, {}, {}, 0
state = { map = 7, scene = { free = true } }
deps = {
  encounters = {
    enabled = function() return true end,
    set = function(on)
      assert(type(on) == 'boolean', 'takes true or false')
      sets[#sets + 1] = now .. ' ' .. tostring(on)
      if set_no then return false, set_no end
      return true
    end,
  },
  field = { warp = function(room, entrance)
    warps[#warps + 1] = room .. ' ' .. entrance
    if warp_no then return false, warp_no end
    return true
  end },
  state = state,
  places = { name = function(index) return 'Place ' .. index end },
  clock = { ms = function() return now end },
  ui = { toast = function(text) toasts[#toasts + 1] = text end },
  changed = function() changes = changes + 1 end,
}
on = {}
function from_json(b) local text = ffxu.bytes.from_utf8(b) return text and ffxu.json.decode(text) end
room = Room.new{ decode = from_json, encode = ffxu.json.encode, on = function(e, a, b) if on[e] then on[e](a, b) end end }
handover = Handover.new(room, function() return true end)
follow = Follow.new(room, deps)
function on.joined() handover:reset() follow:reset() end
function on.left() handover:reset() follow:reset() end
function on.settings() follow:on_room_updated() end
function on.host() follow:on_host_changed() end
function on.member_left(m) follow:drop(m.id) end
function hear(body)
  local m = assert(proto.decode(body))
  if not handover:take(m) then room:take(m) end
end
function run(ms, step)
  local to = now + ms
  while now < to do
    now = math.min(now + (step or 16), to)
    follow:tick()
  end
end
function take(list) local s = table.concat(list, ', ') for i = #list, 1, -1 do list[i] = nil end return s end
";

        private Script Lua(string more = "") => Load(World + more).Find(Id).Script;

        private static void Hear(Script lua, params byte[][] bodies)
        {
            foreach (byte[] b in bodies) lua.Call(lua.Globals.Get("hear"), DynValue.NewString(FakeRelay.Text(b)));
        }

        private static string Get(Script lua, string expression) => lua.DoString("return tostring(" + expression + ")").String;
        private static void Run(Script lua, int ms, int step = 16) => lua.DoString($"run({ms}, {step})");
        /// <summary>What the game's switch was asked since the last call: "when true|false" each.</summary>
        private static string Sets(Script lua) => Get(lua, "take(sets)");
        /// <summary>The same without the times.</summary>
        private static string Asked(Script lua) => string.Join(", ", Sets(lua).Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split(' ')[1]));
        private static string Status(Script lua) => Get(lua, "tostring(follow:status().suppressing) .. ' ' .. tostring(follow:status().reason) .. ' ' .. tostring(follow:status().refusal)");

        /// <summary>We are player 9, in a room with Yuna (7), who hosts unless <paramref name="host"/> says otherwise.</summary>
        private static byte[] Joined(byte mode, string settings = "{}", uint host = 7) =>
            FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, host, 9, settings, new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus"));

        private static void Join(Script lua, byte mode, string settings = "{}", uint host = 7) => Hear(lua, Joined(mode, settings, host), FakeRelay.ReplayDone(0));

        // the relay's own vectors: the host left (nobody hosts, epoch 3), and we (9) got the room
        private const string PendingLeft = "9b000003000000020700000000000000204e0000", Handed = "9d000003000000010900000000050000000103000700",
            // nobody took it over (epoch 3), and the room goes on without a host (epoch 4)
            Fallback = "9d00000300000002000000000b00000000", NoHost = "9b00000400000006000000000000000000000000";

        private static byte[] Pending(uint epoch, byte reason) => FakeRelay.Body(0x9B, w =>
        { w.Write((ushort)0); w.Write(epoch); w.Write(reason); w.Write(7u); w.Write(0u); w.Write(8000u); });
        /// <summary>The end of a handover: outcome 0 the host stays, 1 a new one.</summary>
        private static byte[] Settled(uint epoch, byte outcome, uint host) => FakeRelay.Body(0x9D, w =>
        { w.Write((ushort)0); w.Write(epoch); w.Write(outcome); w.Write(host); w.Write((byte)0); FakeRelay.Blob(w, new byte[0]); });

        // ---- a guest's random battles --------------------------------------------------------------------------------

        [Test]
        public void AGuestsRandomBattlesGoOffWithOneCall()
        {
            var lua = Lua();
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty, "outside a room");
            Hear(lua, Joined(Coop));
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty, "the join is still being told");
            Hear(lua, FakeRelay.ReplayDone(0));
            Run(lua, 16);
            Assert.That(Asked(lua), Is.EqualTo("false"));
            Run(lua, 60000);
            Assert.That(Sets(lua), Is.Empty, "3750 frames later: once is enough");
            Assert.That(Status(lua), Is.EqualTo("true guest nil"));
        }

        [Test]
        public void TheRoomsSettingTurnsThemOnAndOffAtOnce([Values(Coop, FiendMaster)] byte mode)
        {
            var lua = Lua();
            Join(lua, mode, "{\"guest_encounters_off\":false}");
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty, "the host lets guests have theirs");
            Hear(lua, FakeRelay.RoomUpdated(mode, "{\"guest_encounters_off\":true}"));
            Assert.That(Asked(lua), Is.EqualTo("false"), "with the message, not a frame later");
            Hear(lua, FakeRelay.RoomUpdated(mode, "{\"guest_encounters_off\":true,\"take_turns\":true}"));
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty, "another setting changed");
            Hear(lua, FakeRelay.RoomUpdated(mode, "{\"guest_encounters_off\":false}"));
            Assert.That(Asked(lua), Is.EqualTo("true"));
            Assert.That(Status(lua), Is.EqualTo("false nil nil"));
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty);
        }

        [Test]
        public void AHostKeepsTheirsAndANewHostGetsThemBackAtOnce()
        {
            var lua = Lua();
            Join(lua, Coop, host: 9);
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty, "ours is the host's game");
            Hear(lua, FakeRelay.HostChanged(7));
            Assert.That(Asked(lua), Is.EqualTo("false"), "a guest now");
            Hear(lua, FakeRelay.HostChanged(9));
            Assert.That(Asked(lua), Is.EqualTo("true"));

            // a confirmed handover: nobody hosts for a while, and then we do
            Hear(lua, FakeRelay.HostChanged(7));
            Sets(lua);
            Hear(lua, FakeRelay.FromHex(PendingLeft));
            Run(lua, 3000);
            Assert.That((Get(lua, "room.host"), Sets(lua)), Is.EqualTo(("0", "")), "still a guest while nobody hosts");
            Hear(lua, FakeRelay.FromHex(Handed));
            Assert.That((Get(lua, "room:is_host()"), Asked(lua)), Is.EqualTo(("true", "true")));
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty);
        }

        /// <summary>While it is being settled who hosts, a guest stays one. When nobody takes it over, each game's battles are its
        /// own until somebody does, in a room with visible fiends too: nobody runs those then.</summary>
        [Test]
        public void ARoomLeftWithoutAHostGivesThemBack([Values(Coop, FiendMaster, Hunt)] byte mode)
        {
            var lua = Lua();
            Join(lua, mode);
            Hear(lua, FakeRelay.MemberJoined(new FakeRelay.Member(8, "Rikku")));
            Run(lua, 100);
            Assert.That(Asked(lua), Is.EqualTo("false"));
            Hear(lua, FakeRelay.MemberLeft(7, 0), FakeRelay.FromHex(PendingLeft));
            Run(lua, 20000);
            Assert.That((Sets(lua), Get(lua, "follow:status().suppressing")), Is.EqualTo(("", "true")), "the host left: it is being settled");
            Hear(lua, FakeRelay.FromHex(Fallback), FakeRelay.FromHex(NoHost));
            Run(lua, 16);
            Assert.That((Get(lua, "room.host .. ' ' .. room.pending.reason"), Asked(lua), Status(lua)), Is.EqualTo(("0 6", "true", "false nil nil")));
            Run(lua, 600000, 100);
            Assert.That(Sets(lua), Is.Empty, "ten minutes without a host");
            Hear(lua, Settled(4, 1, 8));
            Assert.That(Asked(lua), Is.EqualTo("false"), "Rikku hosts now");
        }

        [Test]
        public void EveryWayOutOfTheRoomGivesThemBack()
        {
            var lua = Lua();
            foreach (string way in new[] { "left", "lost", "reset", "alone" })
            {
                Join(lua, Coop);
                Run(lua, 100);
                Assert.That(Asked(lua), Is.EqualTo("false"), way);
                switch (way)
                {
                    case "left": Hear(lua, FakeRelay.RoomLeft(0)); break;
                    case "lost": lua.DoString("room:lost('the link closed')"); break;
                    case "reset": lua.DoString("follow:reset()"); break;
                    default: Hear(lua, FakeRelay.MemberLeft(7, 0)); break;
                }
                Assert.That(Asked(lua), Is.EqualTo("true"), way + ": at once, not a frame later");
                if (way == "reset") Hear(lua, FakeRelay.RoomLeft(0));
                Run(lua, 3000);
                Assert.That((Sets(lua), Status(lua)), Is.EqualTo(("", "false nil nil")), way);
            }
        }

        [Test]
        public void AWanderRoomLeavesThemAlone()
        {
            var lua = Lua();
            Join(lua, Wander, "{\"guest_encounters_off\":true}");
            Run(lua, 5000);
            Assert.That((Sets(lua), Status(lua)), Is.EqualTo(("", "false nil nil")));
            Hear(lua, FakeRelay.RoomUpdated(Coop, "{}"));
            Assert.That(Asked(lua), Is.EqualTo("false"), "its host made another kind of room of it");
            Hear(lua, FakeRelay.RoomUpdated(Wander, "{}"));
            Assert.That(Asked(lua), Is.EqualTo("true"));
        }

        [Test]
        public void VisibleFiendsTakeThemFromEverybody([Values(7u, 9u)] uint host, [Values(Coop, FiendMaster, Wander)] byte mode)
        {
            var lua = Lua();
            string on = "{\"overworld_fiends\":true,\"guest_encounters_off\":false}", off = "{\"overworld_fiends\":false,\"guest_encounters_off\":false}";
            Join(lua, mode, on, host);
            Run(lua, 5000);
            Assert.That((Asked(lua), Status(lua)), Is.EqualTo(("false", "true fiends nil")));
            Hear(lua, FakeRelay.RoomUpdated(mode, off));
            Assert.That(Asked(lua), Is.EqualTo("true"));
            Hear(lua, FakeRelay.RoomUpdated(mode, on));
            Assert.That(Asked(lua), Is.EqualTo("false"));
            Hear(lua, FakeRelay.MemberLeft(7, 0));
            Run(lua, 3000);
            Assert.That(Asked(lua), Is.EqualTo("true"), "alone");
        }

        [Test]
        public void AHuntTakesThemFromEverybody([Values(7u, 9u)] uint host)
        {
            var lua = Lua();
            Join(lua, Hunt, "{\"guest_encounters_off\":false}", host);
            Run(lua, 5000);
            Assert.That((Asked(lua), Status(lua)), Is.EqualTo(("false", "true fiends nil")));
        }

        /// <summary>The setting alone does not say that fiends walk: a member may not be able to show them. The part that
        /// runs them knows, and without them a room must not be left with no battles at all.</summary>
        [Test]
        public void WhoRunsTheFiendsHasTheLastWord()
        {
            var lua = Lua("fiends = false deps.fiends_active = function() return fiends end follow = Follow.new(room, deps)");
            Join(lua, Wander, "{\"overworld_fiends\":true}");
            Run(lua, 3000);
            Assert.That(Sets(lua), Is.Empty, "asked for, not running");
            lua.DoString("fiends = true");
            Run(lua, 3000);
            Assert.That(Asked(lua), Is.EqualTo("false"));
            lua.DoString("fiends = false");
            Run(lua, 3000);
            Assert.That(Asked(lua), Is.EqualTo("true"));
        }

        [Test]
        public void ARefusalIsTriedAgainLessAndLessOften()
        {
            var lua = Lua("set_no = 'the game is not running'");
            Join(lua, Coop);
            Run(lua, 35000, 10);
            var times = Sets(lua).Split(new[] { ", " }, StringSplitOptions.None).Select(s => int.Parse(s.Split(' ')[0])).ToArray();
            Assert.That(times.Zip(times.Skip(1), (a, b) => b - a), Is.EqualTo(new[] { 500, 1000, 2000, 4000, 8000, 8000, 8000 }));
            Assert.That(Status(lua), Is.EqualTo("false guest the game is not running"));
            lua.DoString("set_no = nil");
            Run(lua, 8000);
            Assert.That((Asked(lua), Status(lua)), Is.EqualTo(("false", "true guest nil")));
            Run(lua, 20000);
            Assert.That(Sets(lua), Is.Empty);
        }

        [Test]
        public void ARefusalIsForgottenWithTheWishAndANewWishIsAskedAtOnce()
        {
            var lua = Lua("set_no = 'no'");
            Join(lua, Coop);
            Run(lua, 10000);
            Sets(lua);
            Hear(lua, FakeRelay.RoomUpdated(Coop, "{\"guest_encounters_off\":false}"));
            Run(lua, 20000);
            Assert.That((Sets(lua), Status(lua)), Is.EqualTo(("", "false nil nil")), "it never was off: nothing to give back");
            lua.DoString("set_no = nil");
            Hear(lua, FakeRelay.RoomUpdated(Coop, "{}"));
            Assert.That(Asked(lua), Is.EqualTo("false"), "without the last wish's wait");
        }

        /// <summary>The player turned "Allow network mods" off: FFXU let go by itself, the link closed, and set(true) is refused
        /// like every other call. With the switch on again the next room must be asked for anew.</summary>
        [Test]
        public void ARefusedReleaseLeavesNothingBelieved()
        {
            var lua = Lua();
            Join(lua, Coop);
            Run(lua, 100);
            Sets(lua);
            lua.DoString("set_no = 'network mods are off' room:lost('the link closed')");
            Assert.That((Asked(lua), Status(lua)), Is.EqualTo(("true", "false nil network mods are off")));
            Run(lua, 1000);
            Assert.That(Asked(lua), Is.EqualTo("true"), "tried again");
            lua.DoString("set_no = nil");
            Join(lua, Coop);
            Run(lua, 16);
            Assert.That(Asked(lua), Does.EndWith("false"), "asked for, whatever was believed");
            Assert.That(Status(lua), Is.EqualTo("true guest nil"));
        }

        [Test]
        public void WithoutTheGamesSwitchNothingBreaks()
        {
            _api = "62"; // the mod's own ffxu, older than the switch
            var lua = Lua("follow = Follow.new(room)");
            Assert.That(Get(lua, "ffxu.encounters"), Is.EqualTo("nil"), "this test is of an FFXU without it");
            Join(lua, Coop);
            Run(lua, 3000);
            Assert.That(Status(lua), Is.EqualTo("false guest this FFXU cannot turn random battles off"));
            Hear(lua, FakeRelay.RoomLeft(0));
            Run(lua, 3000);
            Assert.That(Status(lua), Is.EqualTo("false nil nil"));
        }

        // ---- the offer to go where the host is ------------------------------------------------------------------------

        private const int Here = 7, There = 97;
        private static void HostIn(Script lua, object map, uint id = 7) => lua.DoString($"follow:on_host_pose({id}, {map})");
        private static string Offer(Script lua) => Get(lua, "follow.offer and follow.offer.room");
        private static string Warps(Script lua) => Get(lua, "take(warps)");
        private static string Accept(Script lua) => lua.DoString("local ok, why = follow:accept_jump() return tostring(ok) .. ' ' .. tostring(why)").String;

        /// <summary>In a room, the host in <see cref="There"/> for long enough.</summary>
        private Script Offered(string more = "", byte mode = Wander, string settings = "{}")
        {
            var lua = Lua(more);
            Join(lua, mode, settings);
            HostIn(lua, There);
            Run(lua, 3000);
            Assert.That(Offer(lua), Is.EqualTo("97"));
            return lua;
        }

        [Test]
        public void TheOfferComesWhenTheHostWasElsewhereForTwoSeconds([Values(Coop, FiendMaster, Wander)] byte mode)
        {
            var lua = Lua();
            Join(lua, mode);
            Run(lua, 5000);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "nobody knows where the host is");
            HostIn(lua, Here);
            Run(lua, 5000);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "here");
            HostIn(lua, There);
            lua.DoString("follow:tick() began = now changes = 0");
            Run(lua, 1999, 7);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
            Run(lua, 1);
            Assert.That(Get(lua, "follow.offer.room .. ' ' .. follow.offer.host_name .. ' ' .. (follow.offer.since_ms - began) .. ' ' .. changes"), Is.EqualTo("97 Yuna 0 1"));
            Run(lua, 60000);
            Assert.That((Offer(lua), Get(lua, "changes"), Get(lua, "follow:status().offer == follow.offer")), Is.EqualTo(("97", "1", "true")), "it stands, and is drawn once");
            HostIn(lua, Here);
            Run(lua, 16);
            Assert.That((Offer(lua), Get(lua, "changes")), Is.EqualTo(("nil", "2")), "the host came back");
        }

        [Test]
        public void AHostWhoIsBackOrGoesOnStartsTheTimeAgain()
        {
            var lua = Lua();
            Join(lua, Wander);
            HostIn(lua, There);
            Run(lua, 1900);
            HostIn(lua, Here);
            Run(lua, 100);
            HostIn(lua, There);
            Run(lua, 1900);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "back for a moment");
            HostIn(lua, Here);
            HostIn(lua, There);
            Run(lua, 1900);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "between two frames");
            // running through rooms: none of them is offered, so none that was left already is either
            for (int map = 98; map < 120; map++)
            {
                HostIn(lua, map);
                Run(lua, 1900);
                Assert.That(Offer(lua), Is.EqualTo("nil"), "room " + map);
            }
            Run(lua, 200);
            Assert.That(Offer(lua), Is.EqualTo("119"));
            HostIn(lua, 120);
            Run(lua, 16);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "never another room in the place of the one that was read");
            Run(lua, 2100);
            Assert.That(Offer(lua), Is.EqualTo("120"));
        }

        /// <summary>FFXU's own ffxu.state here, each of its reasons not to be free.</summary>
        [Test]
        public void OnlyWhoWalksAboutIsAskedAndTheTimeStartsAgain([Values(1, 2, 4, 8, 16, 32, 1 + 8)] int bits)
        {
            var state = new ModState { Map = Here, Update = 1, SceneBits = 0 };
            var host = Load(World + "deps.state = nil follow = Follow.new(room, deps) ffxu.on('frame', function() now = now + 20 follow:tick() end)", null, state);
            var lua = host.Find(Id).Script;
            void Frames(int n) { for (int i = 0; i < n; i++) host.Fire(ModEvent.Frame, 0.016); }
            Join(lua, Wander);
            HostIn(lua, There);
            Frames(101);
            Assert.That(Offer(lua), Is.EqualTo("97"));
            state.SceneBits = bits;
            Frames(1);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "at once");
            Frames(500);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
            state.SceneBits = 0;
            Frames(100);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "the time before does not count");
            Frames(1);
            Assert.That(Offer(lua), Is.EqualTo("97"));
            state.Map = There;
            Frames(1);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "we walked there");
        }

        [Test]
        public void APlaceAloneIsNoReasonAndNamesOnlyItsOwnRoom()
        {
            var lua = Lua();
            Join(lua, Wander);
            lua.DoString("follow:on_place(7, 97, 'Besaid - Village')");
            Run(lua, 10000);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "a place decides nothing");
            HostIn(lua, 98);
            Run(lua, 3000);
            Assert.That((Offer(lua), Get(lua, "follow.offer.place_name")), Is.EqualTo(("98", "nil")), "another room's name");
            lua.DoString("changes = 0 follow:on_place(8, 98, 'a stranger') follow:on_place(7, 98, '') follow:on_place(7, 99, 'x') follow:on_place(7, 98, nil)");
            Assert.That((Offer(lua), Get(lua, "follow.offer.place_name"), Get(lua, "changes")), Is.EqualTo(("98", "nil", "0")));
            lua.DoString("follow:on_place(7, 98, 'Besaid - Beach') follow:on_place(7, 98, 'Besaid - Beach')");
            Assert.That((Get(lua, "follow.offer.place_name"), Get(lua, "changes")), Is.EqualTo(("Besaid - Beach", "1")), "it may come late");
            Assert.That(Warps(lua), Is.Empty);
        }

        /// <summary>places.name goes by the game's place index, which is no room number: a room's is known once we were there.</summary>
        [Test]
        public void WithoutTheHostsWordARoomWeWereInHasTheGamesName()
        {
            var lua = Lua("state.map, state.place = 97, 12");
            Join(lua, Wander);
            Run(lua, 1500);
            // the game sets the next place before the room changes, and passes through another one on the way
            lua.DoString("state.place = 26");
            Run(lua, 100);
            lua.DoString("state.map, state.place = 7, 25");
            HostIn(lua, There);
            Run(lua, 2100);
            Assert.That(Get(lua, "follow.offer.place_name"), Is.EqualTo("Place 12"));
            HostIn(lua, 98);
            Run(lua, 2100);
            Assert.That(Get(lua, "follow.offer.place_name"), Is.EqualTo("nil"), "never seen: not 'Place 98'");
            foreach (string none in new[] { "nil, 'no game is loaded'", "''" })
            {
                lua.DoString("deps.places.name = function() return " + none + " end");
                HostIn(lua, Here);
                Run(lua, 16);
                HostIn(lua, There);
                Run(lua, 2100);
                Assert.That((Offer(lua), Get(lua, "follow.offer.place_name")), Is.EqualTo(("97", "nil")), none);
            }
        }

        [Test]
        public void RoomsNobodyMayGoToAreNeverOffered()
        {
            var lua = Lua();
            Join(lua, Wander);
            var refused = new[] { 0, 1, 2, 23, 230, 240, 292, 321, 348, 349, 352, 365 }.Concat(Enumerable.Range(393, 7)).Select(n => n.ToString());
            foreach (string map in refused.Concat(new[] { "-1", "402", "65535", "97.5", "0/0", "1/0", "-1/0", "'97'", "{}", "nil" }))
            {
                HostIn(lua, map);
                Run(lua, 2500, 50);
                Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false there is nowhere to follow to")), map);
            }
            Assert.That(Warps(lua), Is.Empty);
            foreach (int map in new[] { 16, 22, 41, 239, 291, 347, 351, 364, 366, 392 })
            {
                HostIn(lua, map);
                Run(lua, 2100, 50);
                Assert.That(Offer(lua), Is.EqualTo(map.ToString()));
            }
        }

        [Test]
        public void NotNowCountsUntilSomebodyMoves()
        {
            var lua = Offered();
            lua.DoString("changes = 0 follow:dismiss()");
            Assert.That((Offer(lua), Get(lua, "changes"), Accept(lua)), Is.EqualTo(("nil", "1", "false there is nowhere to follow to")));
            Run(lua, 60000);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
            lua.DoString("state.scene.free = false");
            Run(lua, 1000);
            lua.DoString("state.scene.free = true");
            Run(lua, 10000);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "a battle in between is no other place");
            // the link was away for a moment: nobody knew where the host was
            HostIn(lua, "nil");
            Run(lua, 100);
            HostIn(lua, There);
            Run(lua, 10000);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
            HostIn(lua, 98);
            Run(lua, 2100);
            Assert.That(Offer(lua), Is.EqualTo("98"), "the host went on");
            HostIn(lua, There);
            Run(lua, 2100);
            Assert.That(Offer(lua), Is.EqualTo("97"), "and came back");
            lua.DoString("follow:dismiss() state.map = 8");
            Run(lua, 2100);
            Assert.That(Offer(lua), Is.EqualTo("97"), "we went on");
            lua.DoString("follow:dismiss() follow:dismiss()");
            Hear(lua, FakeRelay.HostChanged(8), FakeRelay.HostChanged(7));
            lua.DoString("follow:reset()");
            HostIn(lua, There);
            Run(lua, 2100);
            Assert.That(Offer(lua), Is.EqualTo("97"), "another room of players");
        }

        [Test]
        public void TheRoomSaysWhetherGuestsFollow()
        {
            var lua = Offered();
            Hear(lua, FakeRelay.RoomUpdated(Wander, "{\"follow_host\":false}"));
            Assert.That(Offer(lua), Is.EqualTo("nil"), "at once");
            Run(lua, 10000);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
            Hear(lua, FakeRelay.RoomUpdated(Wander, "{\"follow_host\":true}"));
            Run(lua, 1900);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
            Run(lua, 200);
            Assert.That(Offer(lua), Is.EqualTo("97"));
        }

        [Test]
        public void TheOfferGoesWithTheHostAndWithTheRoom()
        {
            var lua = Offered();
            HostIn(lua, 120, id: 8);
            Run(lua, 3000);
            Assert.That(Offer(lua), Is.EqualTo("97"), "where another guest walks is nothing to follow");

            // Rikku hosts now, in the same room of the game
            Hear(lua, FakeRelay.MemberJoined(new FakeRelay.Member(8, "Rikku")), FakeRelay.HostChanged(8));
            Assert.That(Offer(lua), Is.EqualTo("nil"), "at once");
            Run(lua, 5000);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "where the last host was says nothing of her");
            HostIn(lua, There, id: 8);
            Run(lua, 2100);
            Assert.That(Get(lua, "follow.offer.host_name"), Is.EqualTo("Rikku"));

            Hear(lua, FakeRelay.HostChanged(9));
            Assert.That(Offer(lua), Is.EqualTo("nil"), "we host");
            HostIn(lua, There, id: 9);
            Run(lua, 5000);
            Assert.That(Offer(lua), Is.EqualTo("nil"));

            Hear(lua, FakeRelay.HostChanged(7));
            HostIn(lua, There);
            Run(lua, 2100);
            Assert.That(Offer(lua), Is.EqualTo("97"));
            Hear(lua, FakeRelay.FromHex(PendingLeft));
            Assert.That((Get(lua, "room.host"), Offer(lua)), Is.EqualTo(("0", "nil")), "the host left, and nobody hosts");
            Run(lua, 5000);
            Assert.That(Offer(lua), Is.EqualTo("nil"));

            foreach (string way in new[] { "RoomLeft", "lost" })
            {
                Join(lua, Wander);
                HostIn(lua, There);
                Run(lua, 2100);
                Assert.That(Offer(lua), Is.EqualTo("97"));
                if (way == "lost") lua.DoString("room:lost('the link closed')"); else Hear(lua, FakeRelay.RoomLeft(0));
                Assert.That(Offer(lua), Is.EqualTo("nil"), way);
                Run(lua, 5000);
                Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false there is nowhere to follow to")), way);
            }
            Join(lua, Wander);
            Run(lua, 5000);
            Assert.That((Offer(lua), Warps(lua)), Is.EqualTo(("nil", "")), "the last room's host");
        }

        [Test]
        public void NothingIsOfferedWhileTheJoinIsStillBeingTold()
        {
            var lua = Lua();
            Hear(lua, Joined(Wander));
            HostIn(lua, There);
            Run(lua, 5000);
            Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false there is nowhere to follow to")));
            Hear(lua, FakeRelay.ReplayDone(0));
            Run(lua, 1900);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "the time before does not count");
            Run(lua, 200);
            Assert.That(Offer(lua), Is.EqualTo("97"));
        }

        /// <summary>For every reason the relay has: most of them leave the host in place until it is settled.</summary>
        [Test]
        public void NothingIsOfferedWhileItIsBeingSettledWhoHosts([Values(1, 2, 3, 4, 5, 6, 7)] byte reason)
        {
            var lua = Offered();
            Hear(lua, Pending(4, reason));
            Run(lua, 16);
            Assert.That((Offer(lua), Get(lua, "follow:banner()")), Is.EqualTo(("nil", "nil")));
            Run(lua, 5000);
            Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false there is nowhere to follow to")));
            Hear(lua, Settled(4, 1, 7));
            HostIn(lua, There);
            Run(lua, 1900);
            Assert.That(Offer(lua), Is.EqualTo("nil"), "the time before does not count");
            Run(lua, 200);
            Assert.That(Offer(lua), Is.EqualTo("97"), "Yuna hosts");
            Hear(lua, Pending(5, reason));
            Assert.That((Accept(lua), Warps(lua)), Is.EqualTo(("false there is nowhere to follow to", "")), "a press before the next frame");
        }

        /// <summary>The relay says that the host left before it says who hosts now.</summary>
        [Test]
        public void AHostWhoIsNoMemberIsNotFollowed([Values(100, 3000)] int before)
        {
            var lua = Lua();
            Join(lua, Wander);
            Hear(lua, FakeRelay.MemberJoined(new FakeRelay.Member(8, "Rikku")));
            HostIn(lua, There);
            Run(lua, before);
            Hear(lua, FakeRelay.MemberLeft(7, 0));
            Assert.That((Get(lua, "room.host"), Offer(lua)), Is.EqualTo(("7", "nil")));
            HostIn(lua, There);
            lua.DoString("follow:on_place(7, 97, 'Besaid')");
            Run(lua, 5000);
            Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false there is nowhere to follow to")));
        }

        /// <summary>Who hunts: a member with role 1, else the pinned one, else the first player who does not host.</summary>
        [Test]
        public void AHunterIsNotToldWhereThePreyIs()
        {
            FakeRelay.Member Player(uint id, byte role = 0, byte spectator = 0) => new FakeRelay.Member(id, "P" + id, spectator: spectator) { Role = role };
            void In(Script l, string settings, params FakeRelay.Member[] members)
            {
                Hear(l, FakeRelay.RoomJoined("BCDF", "", Hunt, 8, 7, 9, settings, members), FakeRelay.ReplayDone(0));
                HostIn(l, There);
                Run(l, 3000);
            }
            var lua = Lua();
            foreach (var (who, settings, members, hunts) in new[]
                     {
                         ("the first who does not host", "{}", new[] { Player(7), Player(9), Player(8) }, true),
                         ("another one is first", "{}", new[] { Player(7), Player(8), Player(9) }, false),
                         ("who only watches is no player", "{}", new[] { Player(7), Player(8, spectator: 1), Player(9) }, true),
                         ("pinned", "{\"fiend_master\":9}", new[] { Player(7), Player(8), Player(9) }, true),
                         ("another one is pinned", "{\"fiend_master\":8}", new[] { Player(7), Player(9), Player(8) }, false),
                         ("the pinned one is gone", "{\"fiend_master\":44}", new[] { Player(7), Player(9), Player(8) }, true),
                         ("the pin names the host, who never hunts", "{\"fiend_master\":7}", new[] { Player(7), Player(9), Player(8) }, true),
                         ("the same, and another one is first", "{\"fiend_master\":7}", new[] { Player(7), Player(8), Player(9) }, false),
                         ("the role", "{\"fiend_master\":8}", new[] { Player(7), Player(8), Player(9, role: 1) }, true),
                         ("another one's role", "{\"fiend_master\":9}", new[] { Player(7), Player(9), Player(8, role: 1) }, false),
                     })
            {
                In(lua, settings, members);
                Assert.That(Offer(lua), Is.EqualTo(hunts ? "nil" : "97"), who);
                if (!hunts) continue;
                Assert.That((Accept(lua), Warps(lua), Get(lua, "follow:banner()")), Is.EqualTo(("false there is nowhere to follow to", "", "nil")), who);
                In(lua, settings.Replace("}", (settings == "{}" ? "" : ",") + "\"minimap_prey\":true}"), members);
                Assert.That(Offer(lua), Is.EqualTo("97"), who + ", and the room shows the prey");
            }
            // it stands, and then we are the hunter: gone with the message that says so
            In(lua, "{\"fiend_master\":8}", Player(7), Player(8), Player(9));
            Assert.That(Offer(lua), Is.EqualTo("97"));
            Hear(lua, FakeRelay.RoomUpdated(Hunt, "{\"fiend_master\":9}"));
            Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false there is nowhere to follow to")));
            // the pinned hunter gets the room, and the settings stay as they are: the next player hunts, and that is us
            In(lua, "{\"fiend_master\":8}", Player(8), Player(9), Player(7));
            Assert.That(Offer(lua), Is.EqualTo("97"));
            Hear(lua, FakeRelay.HostChanged(8));
            HostIn(lua, There, id: 8);
            Run(lua, 3000);
            Assert.That(Offer(lua), Is.EqualTo("nil"));
        }

        // ---- the jump: only ever the player's own press --------------------------------------------------------------

        [Test]
        public void APressTakesUsThereOnce()
        {
            var lua = Lua();
            Assert.That(Accept(lua), Is.EqualTo("false there is nowhere to follow to"));
            Join(lua, Wander);
            HostIn(lua, There);
            Run(lua, 1000);
            Assert.That((Accept(lua), Warps(lua)), Is.EqualTo(("false there is nowhere to follow to", "")), "not offered yet");
            Run(lua, 2000);
            Assert.That((Accept(lua), Warps(lua), Offer(lua)), Is.EqualTo(("true nil", "97 0", "nil")));
            Assert.That((Accept(lua), Warps(lua)), Is.EqualTo(("false on the way already", "")), "a double tap");
            Run(lua, 1900);
            Assert.That((Accept(lua), Warps(lua)), Is.EqualTo(("false on the way already", "")));
            // the game took the jump and did nothing of it: we are asked again, and may press again
            Run(lua, 200);
            Assert.That((Offer(lua), Accept(lua), Warps(lua)), Is.EqualTo(("97", "true nil", "97 0")));
            // it loads and we are there
            lua.DoString("state.scene.free, state.map = false, 97");
            Run(lua, 1000);
            lua.DoString("state.scene.free = true");
            Run(lua, 10000);
            Assert.That((Offer(lua), Warps(lua), Get(lua, "#toasts")), Is.EqualTo(("nil", "", "0")));
        }

        /// <summary>With a shorter time before an offer than after a jump, to tell the two apart.</summary>
        [Test]
        public void TheWaitAfterAJumpEndsWithTheRoom()
        {
            var lua = Lua("Follow.DWELL_MS = 100");
            Join(lua, Wander);
            HostIn(lua, There);
            Run(lua, 200);
            Assert.That((Accept(lua), Warps(lua)), Is.EqualTo(("true nil", "97 0")));
            Run(lua, 1000);
            Assert.That((Offer(lua), Accept(lua)), Is.EqualTo(("nil", "false on the way already")), "no offer either");
            Hear(lua, FakeRelay.RoomLeft(0));
            Assert.That(Accept(lua), Is.EqualTo("false there is nowhere to follow to"));
            Join(lua, Wander);
            HostIn(lua, There);
            Run(lua, 200);
            Assert.That((Offer(lua), Accept(lua), Warps(lua)), Is.EqualTo(("97", "true nil", "97 0")), "another room of players");
        }

        [Test]
        public void TheKeyAndTheButtonsDoIt()
        {
            var lua = Offered();
            lua.DoString("follow:press('ping')");
            Assert.That(Warps(lua), Is.Empty, "another key of the mod's");
            lua.DoString("follow:press('follow')");
            Assert.That(Warps(lua), Is.EqualTo("97 0"));
        }

        [Test]
        public void WhatChangedSinceTheLastFrameCounts()
        {
            var lua = Offered();
            foreach (var (change, back, why) in new[]
                     {
                         ("state.scene.free = false", "state.scene.free = true", "not now"),
                         ("follow:on_host_pose(7, 98)", "follow:on_host_pose(7, 97)", "there is nowhere to follow to"),
                         ("follow:on_host_pose(7, 23)", "follow:on_host_pose(7, 97)", "there is nowhere to follow to"),
                         ("state.map = 97", "state.map = 7", "there is nowhere to follow to"),
                     })
            {
                Assert.That(Offer(lua), Is.EqualTo("97"), change);
                lua.DoString(change);
                Assert.That((Accept(lua), Warps(lua), Offer(lua)), Is.EqualTo(("false " + why, "", "nil")), change);
                lua.DoString(back);
                Run(lua, 2100);
            }
        }

        [Test]
        public void ARefusedJumpIsSaidOnceAndLeftToThePlayer()
        {
            var lua = Offered("warp_no = 'a screen fade is in progress'");
            Assert.That(Accept(lua), Is.EqualTo("false a screen fade is in progress"));
            Assert.That((Warps(lua), Get(lua, "take(toasts)")), Is.EqualTo(("97 0", "Multiplayer: a screen fade is in progress.")));
            Assert.That(Get(lua, "follow:status().jump_refusal"), Is.EqualTo("a screen fade is in progress"));
            Run(lua, 60000);
            Assert.That((Warps(lua), Get(lua, "take(toasts)"), Offer(lua)), Is.EqualTo(("", "", "97")), "nothing is tried again by itself");
            lua.DoString("warp_no = nil");
            Assert.That((Accept(lua), Warps(lua), Get(lua, "follow:status().jump_refusal")), Is.EqualTo(("true nil", "97 0", "nil")), "a refusal is no jump to wait for");
        }

        /// <summary>A toast is one row, and FFXU cuts its end: whoever hosts, the row must say why. FFXU keeps the reason
        /// whole when the mod's name comes first; only one too wide for any row loses its own end.</summary>
        [Test]
        public void ARefusedJumpsReasonIsOnTheOneRowOfAToast([Values("Yuna", "WWWWWWWWWWWWWWWWWWWWWWWW")] string name)
        {
            var mod = Load(World).Find(Id);
            var lua = mod.Script;
            Join(lua, Wander);
            Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, name)));
            HostIn(lua, There);
            Run(lua, 2100);
            Assert.That(Get(lua, "follow.offer.host_name"), Is.EqualTo(name));
            string Row(string why)
            {
                lua.Globals["warp_no"] = why;
                Assert.That(Accept(lua), Is.EqualTo("false " + why));
                return ModHost.ModToast(mod.Name, Get(lua, "take(toasts)"));
            }
            // what FFXU answers while the player is in the middle of something, and some of the game's own
            foreach (string why in new[]
                     {
                         "in a battle", "a room is loading", "a menu is open", "somebody is talking", "in a cutscene", "there is no player character",
                         "the game is paused", "a screen fade is in progress", "cannot warp during a battle", "game has not loaded a field yet",
                     })
                Assert.That(Row(why), Is.EqualTo("Multiplayer: " + why + "."), "whole");
            Assert.That(Row("cannot warp while a dialog or message window is open"), Is.EqualTo("Multiplayer: cannot warp while a dialog\u2026"));
        }

        [Test]
        public void AnFfxuWithoutJumpsSaysSo()
        {
            _api = "62";
            var lua = Offered("deps.field = nil follow = Follow.new(room, deps)");
            Assert.That(Get(lua, "ffxu.field.warp"), Is.EqualTo("nil"), "this test is of an FFXU without it");
            Assert.That((Accept(lua), Get(lua, "take(toasts)")), Is.EqualTo(("false this FFXU cannot jump", "Multiplayer: this FFXU cannot jump.")));
        }

        // ---- the banner, and its key --------------------------------------------------------------------------------

        /// <summary>The mod's keys through FFXU's own table, as the player's game binds them.</summary>
        private sealed class KeyServices : ModNetServices, IModServices
        {
            public readonly FFXU.Runtime.UserSettings Prefs = new FFXU.Runtime.UserSettings();
            string IModServices.BindKey(string modId, string modName, string name, string key, string label) =>
                FFXU.Runtime.ModKeys.Bind(Prefs, modId, modName, name, key, label);
            void IModServices.ReleaseKeys(string modId) => FFXU.Runtime.ModKeys.Release(modId);
        }

        private const string Banner = "function shown() local b = follow:banner() return b and b.text end ";

        [Test]
        public void TheBannerSaysWhoWhereAndHow()
        {
            var lua = Offered(Banner);
            Assert.That(Get(lua, "shown()"), Is.EqualTo("Follow Yuna to another room?"), "no name yet: never the room's number; and no key was bound");
            lua.DoString("follow:bind() follow:on_place(7, 97, 'Besaid - Beach')");
            Assert.That(Get(lua, "shown()"), Is.EqualTo("Follow Yuna to Besaid - Beach? [F10]"), "these services give any key");
            Assert.That((Warps(lua), Offer(lua)), Is.EqualTo(("", "97")), "to look at it does nothing");
            lua.DoString("follow:dismiss()");
            Assert.That(Get(lua, "follow:banner()"), Is.EqualTo("nil"));
        }

        /// <summary>F10 opens FFXU's Settings, so FFXU gives it to no mod: the banner must name the key we have.</summary>
        [Test]
        public void TheKeyIsOneThePlayerHasFree()
        {
            FFXU.Runtime.ModKeys.ClearForTest();
            try
            {
                var host = Load(World + Banner, new KeyServices());
                var lua = host.Find(Id).Script;
                Join(lua, Wander);
                HostIn(lua, There);
                Run(lua, 2100);
                Assert.That(Get(lua, "ffxu.keys.bind('x', 'F10')"), Is.EqualTo("false"));
                Assert.That(Get(lua, "follow:bind()"), Is.EqualTo("8"));
                Assert.That(Get(lua, "shown()"), Is.EqualTo("Follow Yuna to another room? [8]"));
                Assert.That(FFXU.Runtime.ModKeys.Entries.Select(e => e.Name + " " + e.Key), Is.EqualTo(new[] { "follow Digit8" }));
                // another mod has that one, and then every one
                foreach (string shown in new[] { "7", "6", "nil" })
                {
                    string taken = FFXU.Runtime.ModKeys.Entries.Last(e => e.ModId == Id).Key.ToString();
                    FFXU.Runtime.ModKeys.Release(Id);
                    Assert.That(FFXU.Runtime.ModKeys.Bind(new FFXU.Runtime.UserSettings(), "other", "Other", "k" + taken.ToLowerInvariant(), taken, "x"), Is.Null);
                    Assert.That(Get(lua, "follow:bind()"), Is.EqualTo(shown));
                }
                Assert.That(Get(lua, "shown()"), Is.EqualTo("Follow Yuna to another room?"), "the button is still there");
            }
            finally { FFXU.Runtime.ModKeys.ClearForTest(); }
        }

        [Test]
        public void TheBannersButtonsAreThePlayers()
        {
            var host = Load(World + "function draw() local b = follow:banner() if b then ffxu.ui.window('follow', { anchor = 'top', show = 'field', items = b.items }) else ffxu.ui.close('follow') end end");
            var lua = host.Find(Id).Script;
            void Click(string button)
            {
                var w = host.Find(Id).OpenWindows.Single();
                int at = Enumerable.Range(0, w.Count).Single(i => w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text == button);
                host.Click(w, at);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            }
            Join(lua, Wander);
            HostIn(lua, There);
            Run(lua, 2100);
            lua.DoString("draw()");
            Click("Not now");
            Assert.That((Offer(lua), Warps(lua)), Is.EqualTo(("nil", "")));
            HostIn(lua, 98);
            Run(lua, 2100);
            lua.DoString("draw()");
            Click("Go there");
            Assert.That((Offer(lua), Warps(lua)), Is.EqualTo(("nil", "98 0")));
            Click("Go there");
            Assert.That(Warps(lua), Is.Empty, "a window that is still up a moment later");
        }

        // ---- what a frame of it takes --------------------------------------------------------------------------------

        /// <summary>The dearest rooms: a Hunt of sixteen, where each member is looked at to know who hunts.</summary>
        private ModHost Crowd(string frame, string settings = "{}")
        {
            var state = new ModState { Map = Here, Update = 1, SceneBits = 0 };
            var host = Load(World + "deps.state = nil follow = Follow.new(room, deps) frames, extra = 0, nil ffxu.on('frame', function() now = now + 16 frames = frames + 1 " + frame + " end)", null, state);
            var members = Enumerable.Range(1, 16).Select(i => new FakeRelay.Member((uint)i, "Player number " + i, spectator: (byte)(i > 8 && i != 9 ? 1 : 0))).ToArray();
            Hear(host.Find(Id).Script, FakeRelay.RoomJoined("BCDF", "", Hunt, 8, 7, 9, settings, members), FakeRelay.ReplayDone(0));
            return host;
        }

        private static (long Most, long Mean) Steps(ModHost host, int frames)
        {
            long most = 0, all = 0;
            for (int i = 0; i < frames; i++)
            {
                host.Fire(ModEvent.Frame, 0.016);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
                long steps = host.Find(Id).Budget.Steps;
                most = Math.Max(most, steps);
                all += steps;
            }
            return (most, all / frames);
        }

        [Test]
        public void AFrameTakesLittleWhateverStands()
        {
            foreach (string walk in new[] { "97", "90 + math.floor(frames / 150) % 9", "90 + frames % 9", "7" })
            {
                var host = Crowd($"follow:on_host_pose(7, {walk}) follow:on_place(7, 97, 'Besaid - Beach') follow:tick()");
                var (first, _) = Steps(host, 1); // reads the settings and looks who hunts
                var (most, mean) = Steps(host, 1000);
                TestContext.Out.WriteLine($"host in {walk}: first frame {first} steps, then most {most}, mean {mean}");
                Assert.That(first, Is.LessThan(5000), walk);
                Assert.That(most, Is.LessThan(1000), walk);
                if (walk == "97") Assert.That(Offer(host.Find(Id).Script), Is.EqualTo("97"));
            }
        }

        [Test]
        public void TheWorstFramesStayUnderTheLimit()
        {
            // no frame of main.lua's has this (room:newest gives one pose a member): 200 in one frame. The loop and the calls
            // are this test's own, so the same loop over a function that does nothing is taken off.
            var host = Crowd("local f = follow for i = 1, 200 do f:nothing(7, 97) end");
            host.Find(Id).Script.DoString("function Follow:nothing(id, map) end");
            long loop = Steps(host, 300).Most;
            host = Crowd("local f = follow for i = 1, 200 do f:on_host_pose(7, 97) end f:tick()");
            long first = Steps(host, 1).Most;
            var (most, mean) = Steps(host, 300);
            TestContext.Out.WriteLine($"200 poses in each frame: first frame {first} steps, then most {most}, mean {mean}; {loop} of each are the test's loop");
            Assert.That(first - loop, Is.LessThan(5000));
            Assert.That(most - loop, Is.LessThan(2500));
            Assert.That(first, Is.LessThan(ModBudget.FreeSteps / 2), "the loop included");
            (most, mean) = Steps(Crowd("for i = 1, 50 do follow:on_host_pose(7, 90 + i % 9) end follow:tick()"), 300);
            TestContext.Out.WriteLine($"50 other rooms a frame: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThan(5000));

            // the settings are read when somebody asks, and this does as soon as they come: 4 KiB is what the relay takes. A
            // step for each value and one for every four characters: a list of digits is the dearest text there is
            string Filled(string start, string with, string end) =>
                start + string.Concat(Enumerable.Repeat(with, (4096 - start.Length - end.Length) / with.Length)) + end;
            foreach (var (what, settings) in new[]
                     {
                         ("one long string", Filled("{\"guest_encounters_off\":true,\"x\":\"", "y", "\"}")),
                         ("a list of digits", Filled("{\"guest_encounters_off\":true,\"x\":[1", ",1", "]}")),
                         ("nothing but a list", Filled("[1", ",1", "]")),
                         ("empty lists", Filled("{\"x\":[[]", ",[]", "]}")),
                     })
            {
                Assert.That(settings.Length, Is.InRange(4090, 4096), what);
                host = Crowd("if again then room:take(again) end if busy then room.version = room.version + 1 follow:on_host_pose(7, 97) end follow:tick()", settings);
                var lua = host.Find(Id).Script;
                Assert.That(Get(lua, "ffxu.json.decode(room.settings_text) ~= nil"), Is.EqualTo("true"), what + " is JSON");
                lua.Globals["body"] = FakeRelay.Text(FakeRelay.RoomUpdated(Hunt, settings));
                lua.DoString("again = proto.decode(body)");
                (most, mean) = Steps(host, 300);
                TestContext.Out.WriteLine($"4 KiB of settings a frame, {what}: most {most} steps, mean {mean}");
                Assert.That(most, Is.LessThan(5000), what);
                // and all at once: they are read for on_room_updated(), and then the host is elsewhere and the members are others
                lua.DoString("busy = true");
                (most, mean) = Steps(host, 300);
                TestContext.Out.WriteLine($"the same with the host elsewhere and other members: most {most} steps, mean {mean}");
                Assert.That(most, Is.LessThan(6500), what);
            }

            // the members' records change all the time: who hunts is found again each frame
            host = Crowd("follow:on_host_pose(7, 97) room.version = room.version + 1 follow:tick()");
            (most, mean) = Steps(host, 300);
            TestContext.Out.WriteLine($"other members each frame: most {most} steps, mean {mean}");
            Assert.That(most, Is.LessThan(5000));
        }

        /// <summary>No message, no frame and no time takes the player anywhere, whatever a host sends: 500 frames of all of it.</summary>
        [Test]
        public void NothingAHostSendsMovesThePlayer([Values(16, 700, 2500)] int frameMs, [Values(1, 2, 3)] int seed)
        {
            var lua = Lua("offers = 0");
            var random = new System.Random(seed);
            Join(lua, Wander);
            int map = There;
            for (int i = 0; i < 500; i++)
            {
                for (int n = random.Next(5); n > 0; n--)
                    switch (random.Next(8))
                    {
                        case 0: map = random.Next(-2, 410); break;
                        case 1: lua.DoString($"follow:on_place(7, {random.Next(410)}, 'Go')"); break;
                        case 2: Hear(lua, FakeRelay.RoomUpdated((byte)random.Next(1, 5), random.Next(2) == 0 ? "{\"follow_host\":true,\"minimap_prey\":true}" : "{\"overworld_fiends\":true}")); break;
                        case 3: Hear(lua, FakeRelay.HostChanged((uint)new[] { 0, 7, 9 }[random.Next(3)]), FakeRelay.HostChanged(7)); break;
                        case 4: Hear(lua, FakeRelay.RoomUpdated(Wander, "not JSON")); break;
                        case 5: Hear(lua, FakeRelay.MemberUpdated(new FakeRelay.Member(7, "F10") { Role = 1 })); break;
                        case 6: lua.DoString("state.scene.free = " + (random.Next(3) > 0 ? "true" : "false")); break;
                        default: Hear(lua, FakeRelay.RoomUpdated(Wander, "{\"field\":\"warp\",\"follow_host\":true}")); break;
                    }
                HostIn(lua, map);
                Run(lua, frameMs, frameMs);
                lua.DoString("if follow.offer then offers = offers + 1 follow:banner() follow:status() end");
                Assert.That(Get(lua, "#warps"), Is.EqualTo("0"), "frame " + i);
            }
            if (frameMs > 100) Assert.That(int.Parse(Get(lua, "offers")), Is.GreaterThan(5), "there was something to press");
            Hear(lua, FakeRelay.RoomUpdated(Wander, "{}"));
            lua.DoString("state.scene.free = true");
            HostIn(lua, 98);
            Run(lua, 2100);
            Assert.That((Accept(lua), Warps(lua)), Is.EqualTo(("true nil", "98 0")), "and one press");
        }

        /// <summary>The same rule in the source: the jump is asked for in accept_jump and nowhere else, and nothing in the file
        /// calls that but the player's key and button.</summary>
        [Test]
        public void TheJumpIsInOnePlaceOfTheSource()
        {
            var code = File.ReadAllLines(Path.Combine(Bundled, Id, "lib", "follow.lua")).Select(l => l.Split(new[] { "--" }, 2, StringSplitOptions.None)[0]).ToList();
            string Within(int line) => code.Take(line + 1).Last(l => l.StartsWith("function ") || l.StartsWith("local function ")).Trim();
            string[] Where(string what) => Enumerable.Range(0, code.Count).Where(i => code[i].Contains(what) && !code[i].StartsWith("function ")).Select(Within).Distinct().ToArray();
            Assert.That(Where("warp"), Is.EqualTo(new[] { "function follow:accept_jump()" }));
            Assert.That(Where("accept_jump"), Is.EqualTo(new[] { "function follow:press(name)", "function follow:banner()" }));
        }
    }
}
