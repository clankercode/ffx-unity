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
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A host with the mod's libraries in a mod's sandbox and <paramref name="main"/> in place of its main.lua.</summary>
        private ModHost Load(string main, IModServices services = null)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(services ?? new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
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
        private const string PendingLeft = "9b000003000000020700000000000000204e0000", Handed = "9d000003000000010900000000050000000103000700";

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
                    default: Hear(lua, FakeRelay.MemberLeft(7, 0)); Run(lua, 16); break;
                }
                Assert.That(Asked(lua), Is.EqualTo("true"), way);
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
            // the mod's own ffxu, whose API is older than 63 here
            var lua = Lua("follow = Follow.new(room)");
            Assert.That(Get(lua, "ffxu.encounters"), Is.EqualTo("nil"), "this test is of an FFXU without it");
            Join(lua, Coop);
            Run(lua, 3000);
            Assert.That(Status(lua), Is.EqualTo("false guest this FFXU cannot turn random battles off"));
            Hear(lua, FakeRelay.RoomLeft(0));
            Run(lua, 3000);
            Assert.That(Status(lua), Is.EqualTo("false nil nil"));
        }
    }
}
