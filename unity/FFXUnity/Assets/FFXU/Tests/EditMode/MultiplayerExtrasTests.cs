// FFXU (lane mp-plugin-integrate): the parts of the bundled multiplayer mod that stand beside its core (lib/extras.lua): visible
// fiends and Hunt, both kinds of duels, the scene mirror and Possess. Each has tests of its own; here they run in the real
// mod, over a scripted relay and a made-up game: who hears what, what is claimed, what a frame of each handler takes, and
// that nothing is left behind.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.Field;
using FFXU.Runtime.RoomMap;
using MoonSharp.Interpreter;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerExtrasTests
    {
        private const string Id = "multiplayer";
        /// <summary>What a test holds every handler to; the mod is stopped by nothing under 20,000.</summary>
        private const long Most = 18000;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-extras-" + Guid.NewGuid().ToString("N"));
            var floor = new WalkMeshFloor(new WalkMesh
            {
                Vertices = new float[] { -2000, 0, -2000, 2000, 0, -2000, 2000, 0, 2000, -2000, 0, 2000 },
                Triangles = new[] { 0, 1, 2, -1, -1, 1, 0, 0, 2, 3, 0, -1, -1, 0 },
            });
            FieldFloor.ForTest = () => (floor, "");
        }

        [TearDown]
        public void RemoveFolder()
        {
            FieldFloor.ForTest = null;
            RemoteFigures.ResetForTest();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        // ---- the game, made up ---------------------------------------------------------------------------------------------

        private sealed class Game : ModNetServices, IModServices, IModEncounters, IModBattleSync, IModSceneActors, ISceneActors, IModFieldActors
        {
            public readonly List<string> Bound = new List<string>(), Taken = new List<string>(), Toasts = new List<string>();
            string IModServices.BindKey(string modId, string modName, string name, string key, string label)
            {
                if (Taken.Contains(key)) return "held";
                Bound.Add(name + "=" + key);
                return null;
            }
            void IModServices.Toast(string modId, string text, bool error) => Toasts.Add(text);

            public bool Off, Valid = true;
            public ModEncounterSwitches Encounters() => new ModEncounterSwitches { Valid = Valid, Game = true, Gear = true, Mode = 1 };
            public void WantEncounters(bool off, bool hold) => Off = off;
            public FfxGame.EncounterZone EncounterZone(int room, out string why)
            {
                why = null;
                return new FfxGame.EncounterZone
                {
                    ready = true, map = 0x46,
                    groups = new[] { new FfxGame.EncounterZoneGroup { map = 0x46, rate = 10, level = "a", formations = new[] { new FfxGame.EncounterZoneFormation { id = 4, weight = 5 } } } },
                };
            }
            public string FieldWarp(int room, int entrance) => null;

            public readonly BattleSyncFakeGame Battle = new BattleSyncFakeGame();
            public string Changer;
            public string BattleChanger() => Changer;
            public IBattleSyncGame BattleGame => Battle;

            /// <summary>Who stands in the room, by slot; who of them is lent; the poses they got; everything asked for.</summary>
            public readonly Dictionary<int, int> People = new Dictionary<int, int> { [3] = 0x2017, [4] = 0x2018, [5] = 0x2019 };
            public readonly Dictionary<int, int> Lent = new Dictionary<int, int>();
            public readonly List<ActorPose> Poses = new List<ActorPose>();
            public int Asked, AllBack;
            public bool Hidden;
            public ISceneActors SceneActors => this;
            public string Borrow(int slot, int key)
            {
                Asked++;
                if (!People.TryGetValue(slot, out int who) || who != key || Lent.ContainsKey(slot)) return "not free";
                Lent[slot] = key;
                return null;
            }
            public string Pose(in ActorPose pose)
            {
                if (!Lent.ContainsKey((int)pose.Slot)) return "not borrowed";
                Poses.Add(pose);
                return null;
            }
            public string Release(int slot) => Lent.Remove(slot) ? null : "not borrowed";
            public void ReleaseAll(bool leader) { AllBack++; Lent.Clear(); if (leader) Hidden = false; }
            public string HideLeader(bool on) { Hidden = on; return null; }
            public void Beat() { }
            public SceneActorsState Read(SceneActor[] rows) => new SceneActorsState { Count = (uint)Lent.Count, Leader = Hidden ? SceneLeaderFlags.Asked : 0 };
            public void FieldActors(List<ModActor> into)
            {
                into.Clear();
                into.Add(new ModActor { Slot = 0, Id = 1, Model = "c001", Player = true });
                foreach (var p in People) into.Add(new ModActor { Slot = p.Key, Id = p.Value, Model = "n", X = 10 * p.Key - 20 });
            }
        }

        /// <summary>The game's side of the two kinds of duels, which no FFXU has yet.</summary>
        private const string Sides = @"
EVENTS, LOADED, STARTS, MADE = {}, nil, 0, {}
local function on(kind) return function(event, a) EVENTS[#EVENTS + 1] = kind .. ' ' .. event end end
DUELS = { busy = function() return false end, shared_save = function() return false end,
  party = function() return { pool = { [0] = true, true, true, true, true, true, true }, front = { 0, 1, 2 } } end,
  team = function(chars) return MADE[table.concat(chars, ' ')] end, start = function() return true end, drop = function() return true end, on = on('duel') }
BLITZ = { busy = function() return false end, levels = function() return { 1, 2, 3, 4, 5, 6 } end, make_start = function() end,
  load_start = function(s) LOADED = #s.save STARTS = STARTS + 1 return true end, hold_tick = function() return true end,
  release_tick = function() end, write_var = function() end, read_hash = function() end, on = on('blitz') }
CLAIMS = { 2, 0 }
local function noise(n, from) local t = {} for i = 1, n do t[i] = string.char((i * i * 7 + i * from * 13 + math.floor(i / 9)) % 256) end return table.concat(t) end
function TEAM(chars)
  local records = {}
  for i, chr in ipairs(chars) do
    records[i] = { chr = chr, ply_save = noise(0x2D, chr) .. '\17\18' .. noise(0x94 - 0x2F, chr + 9), weapon = noise(22, 3), armour = noise(22, 5), abi_map = noise(12, 3),
      name = noise(20, 4), hp = 1000 + chr, mp = 100, stats = { 1, 2, 3, 4, 5, 6, 7, 8 }, weapons = noise(22, 3) .. noise(330, chr), armours = noise(22, 5) .. noise(330, chr + 3) }
  end
  return { records = records, shared = noise(32, 1), bag_ids = noise(224, 2), bag_counts = noise(112, 3) }
end
";
        private const string Deps = "duels = DUELS, blitz = BLITZ, ", OwnClaims = "claims = function() return battle:claims() end,";

        // ---- the mod, switched on --------------------------------------------------------------------------------------------

        private sealed class Player : IDisposable
        {
            public readonly Game Game = new Game();
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly ModHost Host;
            public NetLink Link;
            public double Now = 1000;
            /// <summary>The most steps of each frame handler, in the order they were registered.</summary>
            public readonly long[] Worst = new long[16];
            /// <summary>The relay sends what we relay to everybody back to us too.</summary>
            public bool Echo;
            private long _linkMs = 1000, _heardMs;
            private int _read, _echoed;
            private ulong _seq = 10;

            /// <param name="sides">With the game's side of the duels, and what the rest of the mod claims.</param>
            public Player(string dir, bool sides = false, Action<Game> before = null, bool connect = true)
            {
                before?.Invoke(Game);
                string folder = Path.Combine(dir, "mods", Id);
                Directory.CreateDirectory(Path.Combine(folder, "lib"));
                foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua")) File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
                File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
                string main = File.ReadAllText(Path.Combine(Bundled, Id, "main.lua"));
                Assert.That(main, Does.Contain("Extras.new{ "));
                Assert.That(main, Does.Contain(OwnClaims));
                if (sides) main = Sides + main.Replace("Extras.new{ ", "Extras.new{ " + Deps).Replace(OwnClaims, "claims = function() return CLAIMS[1], CLAIMS[2] end,");
                File.WriteAllText(Path.Combine(folder, "main.lua"), main + "\nX, ROOM, AVATARS, FOLLOWING, LEAVE, BATTLE = extras, room, avatars, follow, leave, battle\n");
                RemoteFigures.ClockForTest = () => Now;
                Host = new ModHost(Game, State, id => id == Id, () => Now / 1000) { StoreFolder = Path.Combine(dir, "stores"), MonotonicMs = () => Now };
                Host.NetOpen = (address, hello) => Link = new NetLink(Dialer, hello, () => _linkMs, () => 0.5, false);
                Host.LoadAll(Path.Combine(dir, "mods"));
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Stand(0);
                if (!connect) return;
                Assert.That(Host.RunAction(Id, "window"), Is.Null);
                Frame(250);
                Click("Connect");
                Frame();
                Dialer.Welcome(Link, 9);
                Frame();
                Host.RunAction(Id, "window"); // shut: what a window costs is measured elsewhere
                Frame();
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public string Lua(string expression) => Mod.Script.DoString("return tostring(" + expression + ")").String;
            public void Do(string code) => Mod.Script.DoString(code);
            /// <summary>The bytes a Lua expression gives.</summary>
            public byte[] Bytes(string expression)
            {
                var got = Mod.Script.DoString("return " + expression).ToScalar();
                Assert.That(got.Type, Is.EqualTo(DataType.String), expression);
                return got.String.Select(c => (byte)c).ToArray();
            }

            public void Click(string button)
            {
                var w = Mod.OpenWindows.First();
                for (int i = 0; i < w.Count; i++)
                    if (w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text == button) { Host.Click(w, i); return; }
                Assert.Fail("no button " + button);
            }

            public void Stand(float x, float z = 0, int bits = 0)
            {
                State.HasLeader = true;
                State.SceneBits = bits;
                (State.LeaderX, State.LeaderY, State.LeaderZ, State.LeaderYaw) = (x, 0, z, 0);
                State.LeaderModel = "c001"; State.LeaderKey = 1;
            }

            /// <summary>One frame, each of the mod's handlers in a round of its own: only then is it known what each took.</summary>
            public void Frame(double ms = 16)
            {
                Now += ms;
                _linkMs = 1000 + (long)Now;
                State.Update++;
                Game.Battle.Step();
                Link?.Pump();
                if (Link != null && Dialer.All.Count > 0 && Link.State == NetState.Up && _linkMs - _heardMs >= 1000)
                {
                    _heardMs = _linkMs;
                    Dialer.Say(Link, FakeRelay.Body(0x94, w => w.Write((byte)0)));
                }
                if (Echo) SendBack();
                Host.BeginFrame();
                Host.PollNet();
                Host.PollBattle();
                Host.PollSceneActors();
                ref var all = ref Mod.Handlers[(int)ModEvent.Frame];
                var list = all.ToArray();
                for (int i = 0; i < list.Length; i++)
                {
                    all = new List<DynValue> { list[i] };
                    Host.Fire(ModEvent.Frame, ms / 1000);
                    Worst[i] = Math.Max(Worst[i], Mod.Budget.Steps);
                    Assert.That(Mod.Running, Is.True, "handler " + i + ": " + Mod.Error);
                }
                all = list.ToList();
            }

            public void Frames(int count, double ms = 16, Action<int> before = null)
            {
                for (int i = 0; i < count; i++) { before?.Invoke(i); Frame(ms); }
            }

            private void SendBack()
            {
                var all = Dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 0x06).ToList();
                foreach (var b in all.Skip(_echoed).Where(b => b[1] == 9 || b[1] == 10)) Dialer.Say(Link, From(9, b[1], b.Skip(11).ToArray()));
                _echoed = all.Count;
            }

            public static byte[] Room(byte mode = 4, string settings = "{}", uint host = 7, params FakeRelay.Member[] more) => FakeRelay.RoomJoined("BCDF", "Besaid", mode, 8, host, 9, settings,
                new[] { new FakeRelay.Member(7, "Yuna", 0xBA68C8FF), new FakeRelay.Member(9, "Tidus", 0x4FC3F7FF) }.Concat(more).ToArray());

            public void Join(string settings = "{}", uint host = 7, params FakeRelay.Member[] more)
            {
                Say(Room(4, settings, host, more), FakeRelay.ReplayDone(0));
                Frames(4);
                Sent();
            }

            public void Say(params byte[][] bodies) { Dialer.Say(Link, bodies); Frame(); Frame(); }

            public byte[] From(uint member, byte channel, byte[] payload, byte flags = 0)
            {
                Assert.That(Link.ServerNow(out double ms), Is.True);
                return FakeRelay.Body(0x89, w => { w.Write(member); w.Write(channel); w.Write(flags); w.Write(_seq++); w.Write((ulong)ms); FakeRelay.Blob(w, payload); });
            }

            /// <summary>Our own messages since the last call: "05" for a LeaveRoom, "4:01..." for a relay on a channel.</summary>
            public List<string> Sent()
            {
                Link.Pump();
                var all = Dialer.All.SelectMany(c => c.Written).Where(b => b[0] >= 2 && b[0] <= 9 && b[0] != 7).ToList();
                var fresh = all.Skip(_read).Select(b => b[0] == 6 ? b[1] + ":" + FakeRelay.Hex(b.Skip(11).ToArray()) : FakeRelay.Hex(b)).ToList();
                _read = all.Count;
                return fresh;
            }
            public List<string> SentOn(byte channel) => Sent().Where(s => s.StartsWith(channel + ":", StringComparison.Ordinal)).Select(s => s.Substring(s.IndexOf(':') + 1)).ToList();

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        // ---- what others say -------------------------------------------------------------------------------------------------

        private static byte[] Payload(Action<BinaryWriter> fields)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) fields(w);
            return stream.ToArray();
        }

        private static byte[] Pose(float x = 0, float z = 0, byte caps = 0, byte caps2 = 0x30, byte slot = 0xFF, ushort key = 0, ushort room = 7, byte state = 0) => Payload(w =>
        {
            w.Write((byte)1); w.Write(1u); w.Write(room); w.Write(x); w.Write(0f); w.Write(z); w.Write(0f); w.Write(0f); w.Write((byte)0); w.Write(state);
            w.Write((ushort)0); w.Write(-1f); w.Write(caps); w.Write(slot); w.Write(key); w.Write(caps2);
        });

        /// <summary>A Set of <paramref name="n"/> fiends in a row, the first at x.</summary>
        private static byte[] Set(int n, float x = 300, uint label = BattleSyncFakeGame.KnownLabel, ushort first = 1) => Payload(w =>
        {
            w.Write((byte)1); w.Write((ushort)7); w.Write((byte)n);
            for (int i = 0; i < n; i++)
            {
                w.Write((ushort)(first + i)); w.Write(label); w.Write(x + 40 * i); w.Write(0f); w.Write(0f); w.Write(0f);
                w.Write((byte)1); w.Write(0u); w.Write((byte)0);
            }
        });

        /// <summary>A scene of these slots, each with its key; the first is the sender's own character.</summary>
        private static byte[] Scene(uint tick, float x, params (byte Slot, ushort Key)[] rows) => Payload(w =>
        {
            w.Write((byte)1); w.Write(tick); w.Write((ushort)7); w.Write((byte)0); w.Write((byte)rows.Length);
            for (int i = 0; i < rows.Length; i++)
            {
                w.Write(rows[i].Slot); w.Write(rows[i].Key); w.Write(x); w.Write(0f); w.Write(5f); w.Write(0f); w.Write(0x20170001u);
                w.Write(256 * 3); w.Write((byte)(i == 0 ? 4 : 0)); w.Write(0); w.Write(0); w.Write((short)0); w.Write((byte)1);
            }
        });

        private static readonly (byte, ushort)[] Two = { (1, 2), (3, 0x2017) };
        private const string On = "{\"overworld_fiends\":true}";

        private static byte[] Challenge(uint id, uint to = 9) => Payload(w => { w.Write((byte)1); w.Write(id); w.Write(to); w.Write((byte)0); w.Write((byte)50); w.Write((byte)1); w.Write((byte)0); w.Write((ushort)0); });
        private static byte[] Invite(uint id, uint to = 9) => Payload(w => { w.Write((byte)1); w.Write(id); w.Write(to); w.Write((byte)1); w.Write((byte)0); w.Write((byte)0); w.Write(new byte[6]); });
        private const uint DuelId = 7 << 16 | 1;

        // ---- the handlers ------------------------------------------------------------------------------------------------------

        [Test]
        public void EachPartHasAFrameHandlerOfItsOwnAndLoadsInItsFirstCall()
        {
            using var p = new Player(_dir, sides: true, connect: false);
            Assert.That(p.Mod.Handlers[(int)ModEvent.Frame].Count, Is.EqualTo(6), "the core's, the fiends', both duels', the scenes' and the duels' windows'");
            Assert.That(p.Lua("X.fiends == nil and X.duels == nil and X.blitz == nil and X.mirror == nil"), Is.EqualTo("true"), "nothing is loaded with the mod");
            p.Frame();
            Assert.That(p.Lua("X.fiends and X.hunt and X.duels and X.blitz and X.mirror and X.possess and true"), Is.EqualTo("true"));
            TestContext.Out.WriteLine("the first calls, core first: " + string.Join(", ", p.Worst.Take(6)) + " steps");
            Assert.That(p.Worst.Max(), Is.LessThan(Most));
            Assert.That(p.Game.Bound, Is.EqualTo(new[] { "lobby=Period" }), "and out of a room no key is taken but the window's");
        }

        [Test]
        public void NoKeyIsAskedForTwice()
        {
            var keys = new List<string>();
            using (var p = new Player(_dir)) { p.Join(); keys.AddRange(p.Game.Bound); }
            Assert.That(keys, Is.EqualTo(new[] { "lobby=Period", "ping=Comma", "waypoint=Semicolon", "follow=F10", "walk_as=Y" }));
            using var q = new Player(_dir, before: g => g.Taken.AddRange(new[] { "Y", "Comma", "Semicolon", "F10" }));
            q.Join();
            Assert.That(q.Game.Bound, Is.EqualTo(new[] { "lobby=Period", "ping=Digit9", "waypoint=Digit0", "follow=Digit8", "walk_as=Equals" }));
            var prefs = new FFXU.Runtime.UserSettings();
            foreach (string key in new[] { "Y", "Equals", "Quote", "Delete" })
                Assert.That(FFXU.Runtime.FfxuKeys.ModConflict(prefs, FFXU.Runtime.ModKeys.Parse(key)), Is.Null, key + " is nobody's by default");
        }

        // ---- room:route ---------------------------------------------------------------------------------------------------------

        [Test]
        public void ARoutedChannelHandsItsBodiesOverAndRaisesNobodyElsesLimit()
        {
            using var p = new Player(_dir);
            p.Join();
            string longest = p.Lua("ROOM.longest");
            p.Do("GOT = {} ROOM:route(77, 9000, function(from, body) GOT[#GOT + 1] = from .. ' ' .. #body end)");
            Assert.That(p.Lua("ROOM.longest"), Is.EqualTo("9000"));
            double ignored = double.Parse(p.Lua("ROOM.ignored"));
            p.Say(p.From(7, 77, new byte[9000 - 27]), p.From(7, 77, new byte[9001 - 27]), p.From(9, 77, new byte[3]), p.From(99, 77, new byte[1]),
                p.From(7, 78, new byte[8000]), p.From(7, 1, new byte[300]), p.From(7, 0xF0, new byte[600]));
            Assert.That(p.Lua("table.concat(GOT, ', ')"), Is.EqualTo("7 9000, 9 30, 99 28"), "to its very length, our own and a stranger's too");
            Assert.That(double.Parse(p.Lua("ROOM.ignored")), Is.EqualTo(ignored + 4), "what is too long for its channel stays so, however long another's may be");
            Assert.That(p.Lua("ROOM:relay(77, 0, 0, 'x') ~= nil"), Is.EqualTo("true"));
            p.Do("ROOM:route(77, 9000, nil)");
            Assert.That(p.Lua("ROOM.longest .. ' ' .. tostring(ROOM:relay(77, 0, 0, 'x'))"), Is.EqualTo(longest + " nil"), "closed again: a duel's records are the longest now");
            p.Do("ROOM:open(78, 1, 40) ROOM:route(78, 50, function() end)");
            Assert.That(p.Lua("tostring(ROOM.opened[78]) .. ' ' .. ROOM.limits[78]"), Is.EqualTo("nil 50"), "a channel is one of the two");
        }

        [Test]
        public void TheLongestOfEachChannelArrives()
        {
            using var p = new Player(_dir, sides: true);
            p.Join(On);
            p.Say(p.From(7, 1, Pose(50, caps: 0x42, caps2: 0x31), 1));
            p.Frames(20, 50);
            Assert.That(Set(32).Length + 27 + 4, Is.EqualTo(931), "with a target it is the longest there is");
            p.Say(p.From(7, 4, Set(32).Concat(BitConverter.GetBytes(9u)).ToArray().Select((b, i) => i == 0 ? (byte)6 : b).ToArray()));
            p.Frames(10);
            Assert.That(p.Lua("X.fiends.set and #X.fiends.set.fiends"), Is.EqualTo("32"));
            p.Say(p.From(7, 7, Scene(1, 40, Enumerable.Range(0, 48).Select(i => ((byte)(i + 1), i == 2 ? (ushort)0x2017 : (ushort)(0x2100 + i))).ToArray())));
            p.Frames(12);
            Assert.That(p.Game.Lent.Keys, Is.EqualTo(new[] { 3 }), "a scene of 48 people was read to its end: 1,908 bytes");
            // a duel's records, and the Start of a blitzball match, each as long as its reader takes it
            p.Do("LONG = {} for _, b in ipairs{ X.duel_box, X.blitz_box } do local put = b.put b.put = function(s, from, body) LONG[#LONG + 1] = #body end end");
            p.Say(p.From(7, 9, new byte[10 + 4096]), p.From(7, 9, new byte[10 + 4097]), p.From(7, 10, new byte[70]), p.From(7, 10, new byte[71]));
            p.Do("X.room:route(10, X.blitz_long, X.blitz_take)");
            p.Say(p.From(7, 10, new byte[298 + 0x8000]));
            Assert.That(p.Lua("table.concat(LONG, ' ')"), Is.EqualTo($"{27 + 10 + 4096} {27 + 70} {27 + 298 + 0x8000}"));
        }

        // ---- channel 4: fiends ----------------------------------------------------------------------------------------------------

        [Test]
        public void TheHostsFiendsAreDrawnAndATouchBeginsABattleOfOurOwn()
        {
            using var p = new Player(_dir);
            p.Join(On);
            Assert.That(p.Lua("X:fiends_walk()"), Is.EqualTo("false"), "before all have said that they can");
            Assert.That(p.Game.Off, Is.False);
            p.Say(p.From(7, 1, Pose(400), 1));
            p.Frames(20, 50);
            Assert.That((p.Lua("X:fiends_walk()"), p.Game.Off), Is.EqualTo(("true", true)), "they stand in for the random battles");
            Assert.That(p.Lua("FOLLOWING:status().reason"), Is.EqualTo("fiends"));
            Assert.That(p.Game.Battle.Calls.Take(3), Is.EqualTo(new[] { "arm 0", "enforce", "hold off" }), "armed as a guest: nothing is held or shared");
            p.Say(p.From(7, 4, Set(3), 1));
            p.Frames(6);
            Assert.That(p.Lua("X.fiends.shown"), Is.EqualTo("3"));
            Assert.That(p.Game.Battle.Begun, Is.Empty);
            p.Say(p.From(7, 4, Set(3, x: 5), 1));
            p.Frames(6);
            Assert.That(p.Game.Battle.Begun.Select(b => b.Label), Is.EqualTo(new[] { BattleSyncFakeGame.KnownLabel }), "one touch, one battle");
        }

        [Test]
        public void ARoomWithoutTheRuleLeavesTheBattleAndTheEncountersAlone()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Say(p.From(7, 1, Pose(400), 1), p.From(7, 4, Set(3, x: 5), 1));
            p.Frames(60, 50);
            Assert.That((p.Game.Off, p.Game.Battle.Calls.Count, p.Host.BattleOwner, p.Lua("X.fiends.shown")), Is.EqualTo((false, 0, (string)null, "0")));
        }

        [Test]
        public void TheBattleIsLentWhileFiendsWalkAndGivenBack()
        {
            using var p = new Player(_dir);
            p.Join(On);
            p.Say(p.From(7, 1, Pose(400), 1));
            p.Frames(20, 50);
            Assert.That(p.Host.BattleOwner, Is.EqualTo(Id));
            p.Say(FakeRelay.RoomUpdated(4, "{}"));
            p.Frames(20, 50);
            Assert.That((p.Host.BattleOwner, p.Game.Off, p.Game.Battle.Armed), Is.EqualTo(((string)null, false, false)), "the rule is off");
            p.Say(FakeRelay.RoomUpdated(4, On));
            p.Frames(20, 50);
            Assert.That((p.Host.BattleOwner, p.Game.Off), Is.EqualTo((Id, true)));
            p.Say(FakeRelay.RoomLeft(4));
            p.Frames(3);
            Assert.That((p.Host.BattleOwner, p.Game.Off), Is.EqualTo(((string)null, false)), "the room is gone");
        }

        /// <summary>The native side looks once more when the battle is about to begin.</summary>
        [Test]
        public void ABattleTheGameDoesNotBeginAfterAllIsNotWaitedFor()
        {
            using var p = new Player(_dir);
            p.Join(On);
            p.Say(p.From(7, 1, Pose(400), 1));
            p.Frames(20, 50);
            p.Game.Battle.LateRefusals.Enqueue(FfxGame.BattleSyncRefusal.InBattle);
            p.Say(p.From(7, 4, Set(1, x: 5), 1));
            p.Frames(8);
            Assert.That(p.Game.Battle.Begun.Count, Is.EqualTo(1));
            Assert.That(p.Lua("X.fiends.touched"), Is.EqualTo("nil"), "it does not wait ten seconds for it");
        }

        // ---- one owner for the battle ------------------------------------------------------------------------------------------------

        /// <summary>We host, Yuna's game can do all that ours can, and her fiends and ours may walk.</summary>
        private static void Hosting(Player p, byte mode)
        {
            p.Say(Player.Room(mode, On, 9), FakeRelay.ReplayDone(0));
            p.Frames(40, 50);
            string announce = p.SentOn(0xF0).FirstOrDefault();
            Assert.That(announce, Is.Not.Null, "what we can");
            p.Say(p.From(7, 0xF0, FakeRelay.FromHex(announce)), p.From(7, 1, Pose(400, caps2: 0x20), 1));
            p.Frames(60, 50);
        }

        private static (string Owner, string Role, bool Off, string Walk) Now(Player p) =>
            (p.Host.BattleOwner, p.Lua("ffxu.battle_sync.status().role"), p.Game.Off, p.Lua("X:fiends_walk()"));

        /// <summary>Lent for the fiends of a Wander room, and lib/battle.lua's as soon as the room shares battles; then lent again.</summary>
        [Test]
        public void TheBattleChangesHandsWithTheRoomsMode()
        {
            using var p = new Player(_dir);
            Hosting(p, 4);
            Assert.That(Now(p), Is.EqualTo((Id, "guest", true, "true")), "everybody fights alone");
            p.Say(FakeRelay.RoomUpdated(1, On));
            p.Frames(80, 50);
            Assert.That(p.Lua("BATTLE.why"), Is.EqualTo("nil"));
            Assert.That(Now(p), Is.EqualTo((Id, "host", true, "true")), "the host's battles are everybody's");
            p.Say(FakeRelay.RoomUpdated(4, On));
            p.Frames(80, 50);
            Assert.That(Now(p), Is.EqualTo((Id, "guest", true, "true")), "and alone again");
            p.Say(FakeRelay.RoomUpdated(1, On));
            p.Frames(80, 50);
            p.Say(FakeRelay.RoomUpdated(1, "{}"));
            p.Frames(80, 50);
            Assert.That(Now(p), Is.EqualTo((Id, "host", false, "false")), "the fiends go, the battles stay shared");
            p.Say(FakeRelay.RoomUpdated(4, "{}"));
            p.Frames(80, 50);
            Assert.That(Now(p), Is.EqualTo(((string)null, "nil", false, "false")), "nobody needs it any more");
        }

        /// <summary>In a room of shared battles a touch begins the host's battle, which all have; and when the game does not begin it
        /// after all the fiends hear of it, though it is lib/battle.lua that asks FFXU what happened.</summary>
        [Test]
        public void ATouchInARoomOfSharedBattlesBeginsTheHostsBattle([Values(1, 2)] int mode, [Values(false, true)] bool refused)
        {
            using var p = new Player(_dir);
            Hosting(p, (byte)mode);
            Assert.That(Now(p), Is.EqualTo((Id, "host", true, "true")));
            if (refused) p.Game.Battle.LateRefusals.Enqueue(FfxGame.BattleSyncRefusal.InBattle);
            Assert.That(p.Lua("X.fiends:fight(" + BattleSyncFakeGame.KnownLabel + ", nil, nil, 9)"), Is.EqualTo("true"));
            Assert.That(p.Lua("X.fiends.touched ~= nil"), Is.EqualTo("true"));
            p.Frames(8);
            Assert.That(p.Game.Battle.Begun.Select(b => b.Label), Is.EqualTo(new[] { BattleSyncFakeGame.KnownLabel }));
            Assert.That(p.Lua("X.fiends.touched ~= nil"), Is.EqualTo(refused ? "false" : "true"), "it does not wait ten seconds for one that was refused");
            Assert.That(p.Host.BattleOwner, Is.EqualTo(Id));
        }

        /// <summary>Whoever joins a room of shared battles while nobody else is there keeps their random battles.</summary>
        [Test]
        public void NoFiendsWalkInARoomOfSharedBattlesBeforeSomebodyIsThere()
        {
            using var p = new Player(_dir);
            p.Say(FakeRelay.RoomJoined("BCDF", "Besaid", 1, 8, 9, 9, On, new[] { new FakeRelay.Member(9, "Tidus", 0x4FC3F7FF) }), FakeRelay.ReplayDone(0));
            p.Frames(80, 50);
            Assert.That(Now(p), Is.EqualTo(((string)null, "nil", false, "false")));
        }

        // ---- one owner for the encounters ---------------------------------------------------------------------------------------------

        [Test]
        public void WhenNetworkModsGoOffAndOnTheFiendsAskAgain()
        {
            using var p = new Player(_dir);
            p.Join(On);
            p.Say(p.From(7, 1, Pose(400), 1));
            p.Frames(20, 50);
            Assert.That(p.Lua("X:fiends_walk()"), Is.EqualTo("true"));
            // the switch alone: with it off FFXU would close the link too, and with it the room
            p.Do("REFUSED = nil");
            p.Mod.EncountersOff = false; // (what the host does to every mod's wish then, without a word)
            p.Frames(60, 50);
            Assert.That(p.Mod.EncountersOff, Is.True, "asked again within two seconds");
        }

        [Test]
        public void NoFiendsWalkWhereTheEncountersAreRefused()
        {
            using var p = new Player(_dir);
            p.Join(On);
            p.Do("local f = X.fiends.api.encounters SET = f.set f.set = function(on) if on then return SET(on) end return false, 'no' end");
            p.Say(p.From(7, 1, Pose(400), 1), p.From(7, 4, Set(2), 1));
            p.Frames(60, 50);
            Assert.That((p.Lua("X:fiends_walk()"), p.Game.Off, p.Lua("X.fiends.shown")), Is.EqualTo(("false", false, "0")));
        }

        // ---- what we claim ---------------------------------------------------------------------------------------------------------------

        private static (int Caps, int Slot, int Key, int Caps2) Claims(string hex)
        {
            int At(int i) => Convert.ToInt32(hex.Substring(2 * i, 2), 16);
            return (At(35), At(36), At(37) | At(38) << 8, At(39));
        }

        [Test]
        public void VisibleFiendsAreClaimedOnlyWhereABattleCanBegin()
        {
            foreach (var (what, before, claim) in new (string, Action<Game>, int)[]
                     {
                         ("all is there", g => { }, 0x60), ("no game runs", g => { g.Valid = false; g.Battle.NoDuels = true; }, 0x40),
                         ("something changes battles", g => g.Changer = "Supercharge is on", 0x40),
                     })
            {
                using var p = new Player(_dir, before: before);
                p.Join();
                p.Stand(5);
                p.Frames(5);
                p.Stand(9);
                p.Frames(5);
                // (beside the rules of shared battles, which this FFXU knows whatever its game does now; and then a duel can be fought as well)
                bool able = (claim & 0x20) != 0;
                Assert.That(Claims(p.SentOn(1).Last()), Is.EqualTo((able ? 0x46 : 0x06, 0xFF, 0, claim)), what);
                Assert.That(p.Lua("X:fiends_able()"), Is.EqualTo(able ? "true" : "false"), what + ": may we host such a room?");
            }
        }

        [Test]
        public void AnotherClaimGoesOutAtOnce()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(100);
            p.Sent();
            p.Game.Changer = "Supercharge is on";
            p.Frames(75);
            var said = p.SentOn(1).Select(h => Claims(h).Caps2).ToList();
            Assert.That(said, Does.Contain(0x40), "we stand still, and nobody waits for the next second's Pose");
        }

        /// <summary>This game can neither fight a duel nor hold the script machine: nothing is claimed, read, sent or answered.</summary>
        [Test]
        public void WithoutTheGamesSideDuelsAreDroppedAsBefore()
        {
            using var p = new Player(_dir, before: g => g.Battle.NoDuels = true);
            p.Join();
            p.Say(p.From(7, 1, Pose(30, caps: 0x42, caps2: 0x31), 1));
            p.Sent();
            double dropped = double.Parse(p.Lua("ROOM.dropped"));
            p.Say(p.From(7, 9, Challenge(DuelId)), p.From(7, 10, Invite(DuelId)));
            p.Frames(100, 300);
            Assert.That(double.Parse(p.Lua("ROOM.dropped")), Is.EqualTo(dropped + 2));
            Assert.That(p.Sent().Where(s => s.StartsWith("9:", StringComparison.Ordinal) || s.StartsWith("10:", StringComparison.Ordinal)), Is.Empty, "a desktop player's challenge times out");
            Assert.That(p.Lua("ROOM:relay(9, 0, 0, 'x') == nil and ROOM:relay(10, 0, 0, 'x') == nil"), Is.EqualTo("true"));
            Assert.That(p.Lua("X.duels:caps() == 0 and X.blitz == nil"), Is.EqualTo("true"));
        }

        [Test]
        public void WithTheGamesSideBothAreClaimedBesideTheRestOfTheMods()
        {
            using var p = new Player(_dir, sides: true);
            p.Do("CLAIMS = { 6, 0x50 }");
            p.Join();
            p.Stand(5);
            p.Frames(8);
            Assert.That(Claims(p.SentOn(1).Last()), Is.EqualTo((0x46, 0xFF, 0, 0x71)));
        }

        // ---- channels 9 and 10 --------------------------------------------------------------------------------------------------------------

        [Test]
        public void AChallengeIsAskedAndTimesOutWithANo()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Join();
            p.Say(p.From(7, 1, Pose(30, caps: 0x42, caps2: 0x31), 1), p.From(7, 9, Challenge(DuelId)), p.From(7, 10, Invite(DuelId)));
            p.Frames(4);
            Assert.That(p.Lua("X.duels.duel.phase .. ' ' .. X.blitz.match.phase"), Is.EqualTo("asked asked"));
            p.Sent();
            p.Frames(70, 300);
            var no = p.Sent();
            Assert.That(no, Does.Contain("9:030100070001").And.Contain("10:030100070001"), "nobody answered: a no goes out, with the reason");
            Assert.That(p.Lua("tostring(X.duels.duel) .. tostring(X.blitz.match)"), Is.EqualTo("nilnil"));
        }

        [Test]
        public void ADuelGoesAsFarAsTheTeamsAndTheirRecordsArrive()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Join();
            p.Say(p.From(7, 1, Pose(30, caps: 0x42), 1), p.From(7, 9, Challenge(DuelId)));
            p.Frames(3);
            Assert.That(p.Lua("X.duels:accept(" + DuelId + ")"), Is.EqualTo("true"));
            p.Frames(3);
            Assert.That(p.Lua("X.duels.duel.phase"), Is.EqualTo("draft"));
            p.Do("MADE['1 2 5'] = TEAM{ 1, 2, 5 }"); // (the game's work, which the mod does not pay for)
            void Theirs(int seq, int chr) { p.Say(p.From(7, 9, Payload(w => { w.Write((byte)4); w.Write(DuelId); w.Write((byte)seq); w.Write((byte)chr); }))); p.Frames(2); }
            void Ours(int chr) { Assert.That(p.Lua("X.duels:pick(" + chr + ")"), Is.EqualTo("true")); p.Frames(3); }
            Theirs(0, 0); Ours(1); Ours(2); Theirs(3, 3); Theirs(4, 4); Ours(5);
            Assert.That(p.Lua("X.duels.duel.phase"), Is.EqualTo("records"));
            byte[] records = p.Bytes("(function() local D = require('lib.duels') return D.encode{ kind = D.RECORDS, id = " + DuelId + ", n = 3, team = assert(D.encode_team(TEAM{ 0, 3, 4 })) } end)()");
            TestContext.Out.WriteLine("records of " + records.Length + " bytes");
            p.Say(p.From(7, 9, records));
            p.Frames(12);
            Assert.That(p.Lua("X.duels.duel.phase"), Is.EqualTo("preview"), "both teams are there to look at");
            Assert.That(p.Worst.Max(), Is.LessThan(Most));
        }

        /// <summary>The save block of a Start packs to 3 to 9 KB, more than anything else a room says.</summary>
        [Test]
        public void AStartOfTenKilobytesIsLoaded()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Join();
            p.Say(p.From(7, 1, Pose(30, caps2: 0x31), 1), p.From(7, 10, Invite(DuelId)));
            p.Frames(3);
            Assert.That(p.Lua("X.blitz:accept(" + DuelId + ", 2)"), Is.EqualTo("true"));
            p.Frames(3);
            Assert.That(p.Lua("X.blitz.match.phase"), Is.EqualTo("preview"));
            Assert.That(p.Lua("X.blitz:confirm(" + DuelId + ")"), Is.EqualTo("true"));
            p.Say(p.From(7, 10, Payload(w => { w.Write((byte)11); w.Write(DuelId); })));
            p.Frames(3);
            Assert.That(p.Lua("X.blitz.match.phase"), Is.EqualTo("armed"));
            var random = new System.Random(1);
            var save = new byte[0x68C0];
            for (int i = 0x260; i < 0x260 + 9900; i++) save[i] = (byte)random.Next(256);
            p.Mod.Script.Globals.Set("SAVED", DynValue.NewString(FakeRelay.Text(save)));
            byte[] start = p.Bytes("(function() local B = require('lib.blitz') return B.encode{ kind = B.START, id = " + DuelId + ", event = 0, team_b_source = 0, opp_team = 2, seed = ('s'):rep(282), save = SAVED } end)()");
            Assert.That(start.Length, Is.InRange(8 * 1024 + 1, 298 + 0x2800));
            p.Say(p.From(7, 10, start));
            p.Frames(6);
            Assert.That(p.Lua("LOADED .. ' ' .. X.blitz.match.phase"), Is.EqualTo(0x68C0 + " loading"));
            Assert.That(p.Lua("ROOM.limits[10]"), Is.EqualTo("97"), "and nothing so long is looked at any more");
            TestContext.Out.WriteLine($"a Start of {start.Length} bytes; each handler's worst: " + string.Join(", ", p.Worst.Take(6)));
            Assert.That(p.Worst.Max(), Is.LessThan(Most));
        }

        /// <summary>
        /// The core queues who comes and goes and reads that later, while a relay is handed over as it comes. A challenge counts
        /// once its sender is here, and not when it was said before the replay was over.
        /// </summary>
        [Test]
        public void MessagesCountInTheRelaysOrderWithWhoComesAndGoes()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Say(Player.Room(), p.From(7, 9, Challenge(DuelId)), FakeRelay.ReplayDone(0));
            p.Frames(5);
            Assert.That(p.Lua("X.duels.duel"), Is.EqualTo("nil"), "of the replay");
            uint theirs = 12u << 16 | 1;
            p.Say(FakeRelay.MemberJoined(new FakeRelay.Member(12, "Auron")), p.From(12, 9, Challenge(theirs)));
            p.Frames(5);
            Assert.That(p.Lua("X.duels.duel and X.duels.duel.other"), Is.EqualTo("12"), "they came and asked in one frame");
            p.Say(FakeRelay.MemberLeft(12, 0), FakeRelay.MemberJoined(new FakeRelay.Member(12, "Auron")), p.From(12, 9, Challenge(theirs + 1)));
            p.Frames(5);
            Assert.That(p.Lua("X.duels.duel and X.duels.duel.id"), Is.EqualTo((theirs + 1).ToString()), "the first ended with them, the second is of their next stay");
        }

        /// <summary>
        /// The same with the core far behind: it has read up to message 10, the bodies came after 9, 10, 12 and 12, and a leave
        /// was number 12. Nothing overtakes the core, and a leave stands between what was said before and after it.
        /// </summary>
        [Test]
        public void ABodyWaitsForTheCoreAndALeaveKeepsItsPlace()
        {
            using var p = new Player(_dir, sides: true);
            p.Join();
            p.Do(@"CAME, READ, SAID = 0, 0, {}
                PART = { on_wire = function(_, from, payload) SAID[#SAID + 1] = from .. payload end, on_left = function(_, id) SAID[#SAID + 1] = 'left' .. id end }
                B = X.duel_box B:clear() B.came, B.done = function() return CAME end, function() return READ end B:ready()
                function PUT(at, from, text) CAME = at B:put(from, ('h'):rep(27) .. text) end
                PUT(9, 7, 'a') PUT(10, 12, 'b') PUT(12, 12, 'c') PUT(12, 7, 'd')");
            string Read(int core) { p.Do("SAID, READ = {}, " + core + " B:read(PART, 1e6)"); return p.Lua("table.concat(SAID, ' ')"); }
            Assert.That(Read(8), Is.Empty);
            Assert.That(Read(10), Is.EqualTo("7a 12b"));
            Assert.That(Read(11), Is.Empty, "the leave before them is not read yet");
            p.Do("READ = 12 B:leaves(12)");
            Assert.That(Read(12), Is.EqualTo("left12 12c 7d"), "what came behind the leave is of the next stay");
        }

        /// <summary>What is lost of a match's two would part the games, so it ends; nobody else can do that to it.</summary>
        [Test]
        public void AQueueThatIsFullEndsTheMatchAndNeverGrows()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Join("{}", 7, new FakeRelay.Member(12, "Auron"));
            p.Say(p.From(7, 1, Pose(30, caps: 0x42), 1), p.From(7, 9, Challenge(DuelId)));
            p.Frames(3);
            Assert.That(p.Lua("X.duels.duel.phase"), Is.EqualTo("asked"));
            string put = "for i = 1, 400 do X.duel_box:put({0}, ('x'):rep(40)) end";
            p.Do(put.Replace("{0}", "12"));
            Assert.That(p.Lua("X.duel_box.last - X.duel_box.first + 1 .. ' ' .. tostring(X.duel_box.burst ~= false)"), Is.EqualTo("8 false"), "of a third player eight wait");
            p.Do("for id = 100, 200 do X.duel_box:put(id, ('x'):rep(40)) end");
            Assert.That(p.Lua("X.duel_box.senders"), Is.EqualTo("16"));
            p.Frames(4);
            Assert.That(p.Lua("X.duels.duel.phase"), Is.EqualTo("asked"), "and the duel goes on");
            p.Do(put.Replace("{0}", "7"));
            Assert.That(p.Lua("X.duel_box.last - X.duel_box.first + 1 .. ' ' .. tostring(X.duel_box.burst ~= false)"), Is.EqualTo("256 true"));
            p.Frame();
            Assert.That(p.Lua("X.duels.duel"), Is.EqualTo("nil"));
        }

        // ---- channel 7, and whom the others walk as ------------------------------------------------------------------------------------------

        [Test]
        public void AFriendsSceneIsPlayedByThePeopleOfOurRoomAndGivenBack()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Say(p.From(7, 1, Pose(30), 1), p.From(7, 7, Scene(1, 40, Two)));
            p.Frames(4);
            Assert.That(p.Game.Lent.Keys, Is.EqualTo(new[] { 3 }));
            Assert.That((p.Game.Poses[0].X, p.Game.Poses[0].Motion, p.Game.Poses[0].Frame), Is.EqualTo((40f, 0x20170001u, 3 * 256)));
            p.Frames(3);
            p.Game.Poses.Clear();
            p.Dialer.Say(p.Link, p.From(7, 7, Scene(2, 50, Two)));
            p.Frames(20);
            var xs = p.Game.Poses.Select(a => a.X).ToList();
            Assert.That(xs, Is.Ordered.And.Some.InRange(41f, 49f), "they walk there, a little in every update");
            Assert.That(xs.Last(), Is.EqualTo(50f));
            Assert.That(p.Game.Poses.Count(a => (a.Flags & ActorPoseFlags.Frame) != 0), Is.InRange(1, 3), "the motion's place is said with a new frame of the scene only");
            p.Say(p.From(7, 7, Payload(w => { w.Write((byte)1); w.Write(3u); w.Write((ushort)7); w.Write((byte)1); w.Write((byte)0); })));
            p.Frames(3);
            Assert.That((p.Game.Lent.Count, p.Game.AllBack), Is.EqualTo((0, 0)), "each by its own slot, never all at once");
        }

        [Test]
        public void AMemberWhoWalksAsAPersonOfTheRoomIsThatPersonHere()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Say(p.From(7, 1, Pose(30), 1));
            p.Frames(3);
            Assert.That(p.Lua("AVATARS.figures[7].drawn ~= false"), Is.EqualTo("true"));
            p.Say(p.From(7, 1, Pose(35, slot: 4, key: 0x2018), 1));
            p.Frames(4);
            Assert.That(p.Game.Lent.Keys, Is.EqualTo(new[] { 4 }));
            Assert.That(p.Lua("tostring(AVATARS.figures[7].drawn ~= false) .. ' ' .. tostring(AVATARS.figures[7].visible)"), Is.EqualTo("false true"), "no second figure, but still on the map");
            p.Say(p.From(7, 1, Pose(35), 1));
            p.Frames(4);
            Assert.That((p.Game.Lent.Count, p.Lua("AVATARS.figures[7].drawn ~= false")), Is.EqualTo((0, "true")));
        }

        /// <summary>In a Hunt the prey may not see where the hunter is: no name, no arrow, no place, nowhere to follow to.</summary>
        [Test]
        public void WhosePlaceIsASecretHasNoNameNoArrowAndNoPlace()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Say(p.From(7, 1, Pose(30), 1));
            p.Frames(5);
            string Seen() => p.Lua("AVATARS.figures[7].name .. ' ' .. tostring(AVATARS.figures[7].visible) .. ' ' .. (ROOM and tostring(AVATARS.secret[7]))");
            Assert.That((Seen(), p.Host.Markers.CountForMod(Id)), Is.EqualTo(("Yuna true nil", 1)));
            p.Do("AVATARS:apart({}, { [7] = true })");
            p.Frames(5);
            Assert.That((Seen(), p.Host.Markers.CountForMod(Id)), Is.EqualTo((" false true", 0)));
            p.Do("AVATARS:apart({}, {})");
            p.Frames(5);
            Assert.That((Seen(), p.Host.Markers.CountForMod(Id)), Is.EqualTo(("Yuna true nil", 1)));
        }

        [Test]
        public void OurKeyWalksAsTheNearestPersonAndBack()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Stand(12);
            p.Frames(5);
            p.Sent();
            p.Host.Fire(ModEvent.Key, "walk_as");
            Assert.That(p.Mod.Budget.Steps, Is.LessThan(Most));
            p.Frame();
            Assert.That((p.Game.Lent.Keys.Single(), p.Game.Hidden), Is.EqualTo((3, true)));
            p.Frames(5);
            Assert.That(p.Game.Poses.Last().X, Is.EqualTo(12f), "they stand where we do");
            Assert.That(Claims(p.SentOn(1).First()), Is.EqualTo((0x46, 3, 0x2017, 0x60)), "and the others hear it at once");
            p.Host.Fire(ModEvent.Key, "walk_as");
            p.Frames(5);
            Assert.That((p.Game.Lent.Count, p.Game.Hidden, Claims(p.SentOn(1).Last()).Slot), Is.EqualTo((0, false, 0xFF)));
        }

        // ---- on the way out ----------------------------------------------------------------------------------------------------------------------

        /// <summary>The others hear that our scene is over before the LeaveRoom; after it nothing is sent or borrowed.</summary>
        [Test]
        public void LeavingEndsWhatTheOthersSeeFirstAndThenNothingIsSaid()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Join(On);
            p.Say(p.From(7, 1, Pose(400, caps: 0x42, caps2: 0x31), 1), p.From(7, 9, Challenge(DuelId)));
            p.Frames(20, 50);
            Assert.That((p.Lua("X:fiends_walk()"), p.Lua("X.duels.duel ~= nil")), Is.EqualTo(("true", "true")));
            p.Stand(0, bits: 4);
            p.Frames(12);
            Assert.That(p.SentOn(7), Is.Not.Empty, "our own scene goes to the others");
            p.Do("LEAVE('bye')");
            p.Frames(3);
            var said = p.Sent();
            int left = said.IndexOf("05");
            Assert.That(left, Is.GreaterThan(0));
            Assert.That(said.FindIndex(s => s.StartsWith("7:", StringComparison.Ordinal) && s.Substring(2 + 14, 2) == "01"), Is.InRange(0, left - 1), "the scene's end");
            Assert.That(said.FindIndex(s => s.StartsWith("9:03", StringComparison.Ordinal)), Is.InRange(0, left - 1), "the duel's no");
            Assert.That(said.Skip(left + 1), Is.Empty);
            Assert.That((p.Game.Off, p.Host.BattleOwner), Is.EqualTo((false, (string)null)));
            int asked = p.Game.Asked;
            p.Stand(12);
            p.Dialer.Say(p.Link, p.From(7, 7, Scene(9, 40, Two)), p.From(7, 1, Pose(35, slot: 4, key: 0x2018), 1), p.From(7, 9, Challenge(DuelId + 1)), p.From(7, 4, Set(2, x: 5), 1));
            p.Frames(40, 50);
            p.Host.Fire(ModEvent.Key, "walk_as");
            p.Frames(4);
            Assert.That(p.Sent(), Is.Empty, "the relay has not answered yet");
            Assert.That((p.Game.Asked, p.Game.Lent.Count, p.Game.Battle.Begun.Count), Is.EqualTo((asked, 0, 0)));
        }

        /// <summary>The relay keeps the last Set for whoever comes later: who hosts takes theirs back before they go.</summary>
        [Test]
        public void AHostWhoLeavesTakesTheirFiendsBackFirst()
        {
            using var p = new Player(_dir);
            p.Join(On, host: 9);
            p.Say(p.From(7, 1, Pose(400), 1));
            p.Frames(20, 50);
            Assert.That(p.Lua("X:fiends_walk() and X.fiends.field ~= nil"), Is.EqualTo("true"), "we move them");
            Assert.That(p.SentOn(4), Is.Not.Empty, "the zone at least is told");
            p.Do("LEAVE('bye')");
            p.Frames(3);
            var said = p.Sent();
            Assert.That(said.IndexOf("4:01070000"), Is.InRange(0, said.IndexOf("05") - 1), string.Join(" ", said));
            Assert.That(said.Last(), Is.EqualTo("05"));
        }

        [Test]
        public void AnotherRoomBeginsAnew()
        {
            using var p = new Player(_dir, sides: true) { Echo = true };
            p.Join(On);
            for (int round = 1; round <= 3; round++)
            {
                p.Say(p.From(7, 1, Pose(400, caps: 0x42, slot: 4, key: 0x2018), 1), p.From(7, 9, Challenge(DuelId + (uint)round)));
                p.Frames(20, 50);
                Assert.That((p.Lua("X:fiends_walk()"), p.Lua("X.duels.duel ~= nil"), p.Game.Lent.Count), Is.EqualTo(("true", "true", 1)), "round " + round);
                p.Say(FakeRelay.RoomLeft(0));
                p.Frames(3);
                Assert.That((p.Lua("X:fiends_walk()"), p.Lua("X.duels.duel"), p.Game.Lent.Count, p.Game.Off, p.Lua("X.fiends.shown")), Is.EqualTo(("false", "nil", 0, false, "0")), "round " + round);
                p.Join(On);
            }
            Assert.That(p.Game.AllBack, Is.Zero);
        }

        [Test]
        public void AModThatStopsLeavesNothingBehind()
        {
            var p = new Player(_dir);
            p.Join(On);
            p.Say(p.From(7, 1, Pose(400, slot: 4, key: 0x2018), 1));
            p.Frames(20, 50);
            Assert.That((p.Game.Lent.Count, p.Game.Off, p.Host.BattleOwner), Is.EqualTo((1, true, Id)));
            p.Dispose();
            Assert.That((p.Game.Lent.Count, p.Game.Off, p.Host.BattleOwner), Is.EqualTo((0, false, (string)null)));
        }

        // ---- what each thing takes -----------------------------------------------------------------------------------------------------------------

        /// <summary>The steps of <paramref name="code"/> in a call of the mod's, less those of an empty one.</summary>
        private static long Steps(Player p, string code)
        {
            p.Do("if not PROBING then PROBING = true ffxu.on('key', function(name) if name == 'probe' then PROBE() end end) end");
            long Run(string body)
            {
                p.Do("PROBE = function() " + body + " end");
                p.Host.Fire(ModEvent.Key, "probe");
                Assert.That(p.Mod.Running, Is.True, p.Mod.Error);
                // over the free steps the 4 ms of a key's call would decide, and with them how busy the machine is
                Assert.That(p.Mod.Budget.Steps, Is.LessThan(Most), "too much for one call: " + body);
                return p.Mod.Budget.Steps;
            }
            return Run(code) - Run("");
        }

        /// <summary>A handler fills its frame by these prices, so none may be under what the thing takes.</summary>
        [Test]
        public void NothingCostsMoreThanItIsCountedFor()
        {
            const int people = 24; // (48 who turn are more than the free steps of one call)
            using var p = new Player(_dir, sides: true) { Echo = true };
            for (int i = 1; i <= people; i++) p.Game.People[i] = 0x2000 + i;
            p.Join("{}", 7, Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "P" + i)).ToArray());
            p.Say(p.From(7, 1, Pose(30, caps: 0x42, caps2: 0x31), 1));
            List<string> prices = new List<string>(), over = new List<string>();
            void Costs(string name, double each, long steps, int n)
            {
                prices.Add($"{name}: {(double)steps / n:0} of {each}");
                if ((double)steps / n > each) over.Add(name);
            }
            double Price(string name) => double.Parse(p.Lua("X.PRICES." + name));
            p.Do("for i = 1, " + people + " do ffxu.field.borrow_actor(i, 0x2000 + i) X.people:go(i, { x = 0, y = 0, z = 0, yaw = 0, t = 0, motion = 5, hidden = false, frame = 3, clip_start = 1, clip_end = 9, loops = 1 }) end");
            p.Do("function GO(t) for i = 1, " + people + " do X.people:go(i, { x = 9, y = 0, z = t % 7, yaw = 1, t = t, motion = 5, hidden = false, frame = 3, clip_start = 1, clip_end = 9, loops = 1 }) end end X.people:tick(1e6) GO(100)");
            p.State.Update++;
            p.Now += 10;
            Costs("a person who turns", Price("GLIDING") + Price("TURNING"), Steps(p, "X.people:tick(1e6)"), people);
            Costs("a person who has been moved on already", Price("PASSING"), Steps(p, "X.people:tick(1e6)"), people);
            p.State.Update++;
            Costs("a person moved on", Price("GLIDING"), Steps(p, "X.people:tick(1e6)"), people);
            p.Do("H = {} for i = 1, 14 do H[19 + i] = AVATARS.last[7] end");
            Costs("a pose passed on", Price("HEARING"), Steps(p, "for id, q in pairs(H) do X.heard[id] = q X.possess:heard(id, q) end"), 14);
            p.Do("X.hunt.hunter = 7");
            Costs("who is hidden", Price("SIFTING") + 16 * Price("SIFTING_EACH"), Steps(p, "X:sift()"), 1);
            p.Do("X.hunt.hunter = nil");
            p.Do("BODY = '\\137' .. ('x'):rep(66)");
            // (what main.lua's loop takes around the look is in its price for a message that is dropped, 188)
            double around = 188 - Steps(p, "for i = 1, 8 do ROOM:skim(BODY, 0x89, 20, 0, 0, 0, 3) end") / 8.0;
            void Routed(string name, string body, int channel, string from) =>
                Costs(name, Price("ROUTED") - Math.Ceiling(around), Steps(p, "local b = " + body + " for i = 1, 8 do ROOM:skim(b, 0x89, " + from + ", 0, 0, 0, " + channel + ") end"), 8);
            Routed("a message put away", "BODY:sub(1, 42)", 9, "20");
            Routed("the first of each", "BODY:sub(1, 42)", 9, "20 + i");
            Routed("one that is too much", "BODY", 9, "20");
            Routed("one on channel 4", "BODY", 4, "20");
            Routed("a Set, the first of each", "('x'):rep(27 + 4 + 56)", 4, "20 + i");
            p.Do("X.duel_box:clear() X.duel_box:ready() for i = 1, 64 do X.duel_box:put(20 + i % 8, BODY:sub(1, 42)) end NOBODY = { on_wire = function() end, on_left = function() end }");
            Costs("a message handed over", Price("HANDING") + 42 / 8.0, Steps(p, "X.duel_box:read(NOBODY, 1e6)"), 64);
            p.Do("X.duel_box:clear() for i = 1, 20 do X.duel_box:leaves(100 + i) end");
            Costs("who left", Price("PARTING"), Steps(p, "X.duel_box:read(X.duels, 1e6)"), 20);
            TestContext.Out.WriteLine(string.Join("; ", prices));
            Assert.That(over, Is.Empty, string.Join("; ", prices));
        }

        /// <summary>
        /// The scenes' two libraries count their own work, by what API 69 and an adapter of a test took. With the mod's own
        /// adapter each tick may take no more than it says either.
        /// </summary>
        [Test]
        public void TheScenesTicksTakeNoMoreThanTheySayWithTheModsOwnAdapter([Values("scene", "walkers")] string what)
        {
            using var p = new Player(_dir);
            for (int i = 1; i <= 48; i++) p.Game.People[i] = 0x2000 + i;
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "P" + i)).ToArray();
            p.Join("{}", 7, more);
            p.Do(@"COUNTED, TOOK = {}, {}
                ffxu.on('key', function(name)
                  if name == 'scene' then COUNTED[#COUNTED + 1] = X.mirror:tick(ffxu.state, 6000)
                  elseif name == 'walkers' then
                    for id, q in pairs(AVATARS.last) do if X.heard[id] ~= q then X.heard[id] = q X.possess:heard(id, q) end end
                    HEARD = true
                  elseif name == 'walk' then COUNTED[#COUNTED + 1] = X.possess:tick(ffxu.state, 6200) end
                end)
                X.parts[4].of = { tick = function() end, holds = function() return false end }");
            double over = double.NegativeInfinity, most = 0;
            for (int i = 0; i < 80; i++)
            {
                if (what == "scene") p.Dialer.Say(p.Link, p.From(7, 7, Scene((uint)i, i % 50, Enumerable.Range(1, 48).Select(k => ((byte)k, (ushort)(0x2000 + k))).ToArray())));
                else p.Dialer.Say(p.Link, more.Select((m, k) => p.From(m.Id, 1, Pose(i, slot: (byte)(1 + (k + i / 9) % 48), key: (ushort)(0x2001 + (k + i / 9) % 48)), 1)).ToArray());
                p.Frame(66);
                if (what == "walkers") p.Host.Fire(ModEvent.Key, "walkers");
                p.Host.Fire(ModEvent.Key, what == "scene" ? "scene" : "walk");
                long steps = p.Mod.Budget.Steps;
                Assert.That(p.Mod.Running, Is.True, p.Mod.Error);
                over = Math.Max(over, steps - double.Parse(p.Lua("COUNTED[#COUNTED]")));
                most = Math.Max(most, steps);
            }
            TestContext.Out.WriteLine($"{what}: at most {most} steps, {over} beside what was counted; {p.Game.Lent.Count} people");
            Assert.That(p.Game.Lent.Count, Is.GreaterThan(10));
            Assert.That(over, Is.LessThanOrEqualTo(60), "(the key's handlers themselves, some fifty steps)");
        }

        // ---- floods --------------------------------------------------------------------------------------------------------------------------------

        private static readonly string[] Floods = { "sets", "scenes", "walkers", "duel noise", "duel challenges", "records", "invites", "hashes", "starts", "all" };

        /// <summary>
        /// A room of sixteen in which three members send all the relay lets them (300 messages and 1 MiB a second each) on one
        /// channel, or on all: every handler stays under its budget, the link stays open, and the frame after it is quiet.
        /// </summary>
        [Test]
        public void AFloodStaysUnderTheStepsInEveryHandler([ValueSource(nameof(Floods))] string flood, [Values] bool sides, [Values(16, 50)] int ms)
        {
            using var p = new Player(_dir, sides) { Echo = true };
            uint[] others = Enumerable.Range(20, 14).Select(i => (uint)i).ToArray();
            p.Game.People.Clear();
            for (int i = 1; i < 60; i++) p.Game.People[i] = 0x2000 + i;
            p.Join(On, 7, others.Select(i => new FakeRelay.Member(i, "P" + i, spectator: (byte)(i > 25 ? 1 : 0))).ToArray());
            p.Say(others.Concat(new[] { 7u }).Select(i => p.From(i, 1, Pose(100 + i, caps: 0x42, caps2: 0x31), 1)).ToArray());
            p.Frames(20, 50);
            Assert.That(p.Lua("X:fiends_walk()"), Is.EqualTo("true"));
            if (sides) { p.Say(p.From(7, 9, Challenge(DuelId)), p.From(7, 10, Invite(DuelId))); p.Frames(3); }
            Array.Clear(p.Worst, 0, p.Worst.Length);
            int n = 0;
            byte[] One(uint from)
            {
                n++;
                switch (flood == "all" ? Floods[n % (Floods.Length - 1)] : flood)
                {
                    case "sets": return p.From(from, 4, Set(32 - n % 3, x: 60 + n % 7), 1);
                    case "scenes": return p.From(from, 7, Scene((uint)n, n % 50, Enumerable.Range(1, 48).Select(i => ((byte)i, (ushort)(0x2000 + i))).ToArray()));
                    case "walkers": return p.From(from, 1, Pose(n % 90, caps2: 0x30, slot: (byte)(1 + n % 50), key: (ushort)(0x2001 + n % 50)), 1);
                    case "duel noise": return p.From(from, 9, Payload(w => { w.Write((byte)(n % 8)); w.Write(DuelId); w.Write(new byte[n % 12]); }));
                    case "duel challenges": return p.From(from, 9, Challenge(from << 16 | (uint)(n & 0xFFFF)));
                    case "records": return p.From(from, 9, Payload(w => { w.Write((byte)5); w.Write(DuelId); w.Write(new byte[4000]); }));
                    case "invites": return p.From(from, 10, Invite(from << 16 | (uint)(n & 0xFFFF)));
                    case "hashes": return p.From(from, 10, Payload(w => { w.Write((byte)9); w.Write(DuelId); w.Write((uint)n); w.Write(1u); }));
                    default: return p.From(from, 10, new byte[298 + 9000]);
                }
            }
            double messages = 0, bytes = 0;
            var random = new System.Random(5);
            if (sides && flood == "starts") p.Do("X.room:route(10, X.blitz_long, X.blitz_take)"); // as while one is awaited
            p.Frames(3000 / ms, ms, i =>
            {
                messages += 0.9 * ms;
                bytes += 3 * 1048.576 * ms;
                while (messages >= 1 && bytes > 0)
                {
                    byte[] body = One(new[] { 7u, 20u, 21u }[random.Next(3)]);
                    messages--;
                    bytes -= body.Length;
                    p.Dialer.Say(p.Link, body);
                }
            });
            TestContext.Out.WriteLine($"{flood}, {n} messages: core {p.Worst[0]}, fiends {p.Worst[1]}, blitz {p.Worst[2]}, duels {p.Worst[3]}, scenes {p.Worst[4]} steps");
            Assert.That(p.Worst.Max(), Is.LessThan(Most), string.Join(", ", p.Worst.Take(6)));
            Assert.That(p.Link.State, Is.EqualTo(NetState.Up));
            p.Frames(120, 16);
            Assert.That(p.Lua("X.fiends.broken"), Is.EqualTo("nil"));
        }
    }
}
