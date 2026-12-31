// FFXU (lane mp-crossimpl-test-rig): the bundled multiplayer mod's messages against another client's own code. What the
// mod's Lua writes in FFXU's MoonSharp goes to the web client's codecs and back, and what they write comes here. The web
// client is AGPL: it runs as a program of its own (tools/tests/mp_cross_peer.mjs, in Node), from the folder that
// FFXU_TEST_WEB_MP_DIR names, and nothing of it is in this repository. Without that variable these tests skip.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerCrossCodecTests
    {
        private const string FolderVariable = "FFXU_TEST_WEB_MP_DIR";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-cross-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        // ---- the web client, as a program ----------------------------------------------------------------------------

        /// <summary>tools/tests/mp_cross_peer.mjs, above the project: a mirror of it is deeper in the repository.</summary>
        private static string Peer()
        {
            for (var at = new DirectoryInfo(Application.dataPath); at != null; at = at.Parent)
            {
                string path = Path.Combine(at.FullName, "tools", "tests", "mp_cross_peer.mjs");
                if (File.Exists(path)) return path;
            }
            throw new FileNotFoundException("tools/tests/mp_cross_peer.mjs is not above " + Application.dataPath);
        }

        /// <summary>One question to the web client's codecs. Where the folder is named, no Node or no answer is a failure:
        /// a run that checked nothing must not look like one that did.</summary>
        private static JObject Web(JObject ask)
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(FolderVariable)))
                Assert.Ignore(FolderVariable + " is unset (the web client's ffx-mp folder)");
            string node = Environment.GetEnvironmentVariable("FFXU_TEST_NODE");
            using var process = Process.Start(new ProcessStartInfo(string.IsNullOrEmpty(node) ? "node" : node, "\"" + Peer() + "\" codec")
            { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true });
            var said = process.StandardOutput.ReadToEndAsync();
            var wrong = process.StandardError.ReadToEndAsync();
            process.StandardInput.Write(ask.ToString(Formatting.None));
            process.StandardInput.Close();
            if (!process.WaitForExit(60000)) { process.Kill(); Assert.Fail("the web client's codecs took over a minute"); }
            Assert.That(process.ExitCode, Is.Zero, wrong.Result);
            return JObject.Parse(said.Result);
        }

        private static JObject Case(string name, string kind, byte[] payload) =>
            new JObject { ["name"] = name, ["kind"] = kind, ["hex"] = FakeRelay.Hex(payload) };

        // ---- FFXU's side: the mod's own Lua, and StartCodec for the battle Start -------------------------------------

        /// <summary>Each kind's reader and writer by the name the peer gives it. A battle Start is C#'s.</summary>
        private const string Codecs = @"
local pose, marks, fiends, mirror = require('lib.pose'), require('lib.marks'), require('lib.fiends'), require('lib.scene_mirror')
local battle, overdrive, duels = require('lib.battle_proto'), require('lib.overdrive'), require('lib.duels')
READ = { pose = pose.decode, mark = marks.decode, fiend = fiends.decode, scene = mirror.decode, battle = battle.decode,
  limit = overdrive.decode_limit, reel = overdrive.decode_reel, duel = duels.decode, block = duels.decode_block }
WRITE = { pose = function(p) return pose.encode(p, p.caps, p.caps2, p.slot, p.key) end, mark = marks.encode, fiend = fiends.encode,
  scene = mirror.encode, battle = battle.encode, limit = overdrive.encode_limit, reel = overdrive.encode_reel, duel = duels.encode,
  block = duels.encode_block }
local function run(n, from) local t = {} for i = 1, n do t[i] = string.char((from + i * 7) % 256) end return table.concat(t) end
local function record(chr, weapons, armours)
  local worn = string.char(weapons > 0 and chr or 255, armours > 0 and chr + 100 or 255)
  local w, a = run(22 * weapons, chr), run(22 * armours, chr + 90)
  return { chr = chr, ply_save = run(45, chr) .. worn .. run(101, chr), weapon = weapons > 0 and w:sub(1, 22) or ('\0'):rep(22),
    armour = armours > 0 and a:sub(1, 22) or ('\0'):rep(22), abi_map = run(12, 3), name = run(20, 4), hp = 9999 + chr, mp = 999,
    stats = { 1, 2, 3, 4, 5, 6, 7, 255 }, weapons = w, armours = a }
end
local function team(...) return { records = { ... }, shared = run(32, 1), bag_ids = run(224, 2), bag_counts = run(112, 3) } end
local words, order = {}, run(71, 9)
for i = 1, 68 do words[i] = 0xFFFFFFFF - i * 0x01010101 % 0x100000000 end
ONE = assert(duels.encode_team(team(record(6, 0, 0))))
THREE, LONGEST = assert(duels.encode_team(team(record(1, 2, 1), record(3, 1, 0), record(5, 16, 16)))),
  assert(duels.encode_team(team(record(0, 16, 16), record(2, 16, 16), record(4, 16, 16))))
OURS = {
  { 'pose', 'a pose with everything', { tick = 0xFFFFFFFF, room = 133, x = 1.5, y = -2.25, z = 99999, facing = -3.140625, speed = 120.5, anim = 0,
    state = 0x45, model = 0x20FA, gait = 60.25, caps = 0x46, caps2 = 0x70 } },
  { 'pose', 'a pose as FFXU sends it', { tick = 5, room = 7, x = 0, y = 0, z = 0, facing = 0, speed = 0, anim = 0, state = 0, model = 1, gait = -1, caps = 0,
    caps2 = 0x20 } },
  { 'pose', 'a model nobody has', { tick = 8, room = 133, x = 1, y = 2, z = 3, facing = 1, speed = 10, anim = 0, state = 0, model = 0x2001, gait = 5, caps = 0,
    caps2 = 0x20 }, 'the web client writes 0 for a model that is not in its roster', { model = 0 } },
  { 'pose', 'a pose that claims nothing', { tick = 6, room = 65535, x = -100000, y = 100000, z = 0.5, facing = 3, speed = 2000, anim = 0, state = 127, model = 0x20EE,
    gait = 200, caps = 0, caps2 = 0 }, 'FFXU writes the empty tails too' },
  { 'pose', 'walking as somebody', { tick = 7, room = 9, x = 1, y = 2, z = 3, facing = 1, speed = 10, anim = 0, state = 0, model = 2, gait = 5, caps = 0,
    caps2 = 0x20, slot = 127, key = 0x201A }, 'the web client never walks as somebody' },
  { 'mark', 'a ping', { op = 0, style = 1, seq = 65535, room = 133, x = -1.5, y = 2.5, z = 100000, snap_kind = 1, snap_id = 0x1234 } },
  { 'mark', 'a waypoint', { op = 1, seq = 1, room = 0, x = 0.25, y = 0, z = 0 } },
  { 'mark', 'a waypoint taken away', { op = 2, seq = 0, room = 65535, x = 0, y = 0, z = 0 } },
  { 'fiend', 'a Set', { kind = 1, room = 133, fiends = {
    { id = 65535, label = 0x00460005, x = 10.5, y = -4, z = 1000, facing = 0.25, mood = 2, hunter = 0xFFFFFFFE, hidden = false },
    { id = 0, label = 0xFFFFFFFF, x = 0, y = 0, z = 0, facing = -3, mood = 4, hunter = 0, hidden = true } } } },
  { 'fiend', 'a targeted Set', { kind = 6, room = 1, target = 7, fiends = { { id = 3, label = 7, x = 1, y = 2, z = 3, facing = 1.5, mood = 0, hunter = 9, hidden = false } } } },
  { 'fiend', 'an empty Set', { kind = 1, room = 9, fiends = {} } },
  { 'fiend', 'a Spawn', { kind = 3, id = 0xABCD }, 'the web client writes a Spawn only inside its fiend host' },
  { 'fiend', 'a Zone', { kind = 4, room = 133, map = 70, formations = { { formation = 5, weight = 255 }, { formation = 0, weight = 1 } } } },
  { 'fiend', 'a Carry', { kind = 5, formation = 255 } },
  { 'scene', 'a scene', { tick = 1234567, room = 133, ended = false, rows = {
    { slot = 0, id = 1, x = 1.5, y = 2.5, z = -3.5, yaw = 0.75, motion = 0x10011040, frame = 12.5, hidden = false, clip = true, lead = true, held = false, clip_start = 0, clip_end = 40, loops = 3, serial = 255 },
    { slot = 127, id = 0x20F8, x = -99999, y = 0, z = 0, yaw = -8, motion = 0xFFFFFFFF, frame = 0, hidden = true, clip = false, lead = false, held = false, serial = 0 },
    { slot = 9, id = 5, x = 0, y = 0, z = 0, yaw = 0, motion = 7, frame = 29, hidden = false, clip = true, lead = false, held = true, clip_start = 10, clip_end = 30, loops = 0, serial = 1 } } } },
  { 'scene', 'the end of a scene', { tick = 0, room = 0, ended = true, rows = {} } },
  { 'battle', 'Ready', { kind = 'ready', battle = 0xFFFFFFFF } },
  { 'battle', 'Go', { kind = 'go', battle = 1 } },
  { 'battle', 'Hash', { kind = 'hash', battle = 7, turn = 300, hash = 0xDEADBEEF } },
  { 'battle', 'End', { kind = 'end', battle = 7, result = 1, hash = 0x80000000 } },
  { 'battle', 'Dropped', { kind = 'dropped', battle = 7, reason = 9, detail = 0 } },
  { 'battle', 'Seat', { kind = 'seat', battle = 7, from = 12, to = 0xFFFFFFFE } },
  { 'battle', 'a command', { kind = 'command', battle = 7, turn = 65536, actor = 6, block = '\6\0\0\3' .. order:sub(1, 68), gil = -0x7FFFFFFF } },
  { 'battle', 'a fiend left to instinct', { kind = 'command', battle = 7, turn = 1, actor = 0x1B, plain = true } },
  { 'limit', 'an Overdrive', { battle = 9, chr = 5, seq = 77, count = 16, x = 3.25, y = -1.5 } },
  { 'reel', 'the reels', { battle = 9, chr = 4, seq = 2, symbols = { 0, 1, 2, 3, 4, 5, 10, 10, 10, 255, 255, 255 }, time = 12.5, start = 20, brnd = words } },
  { 'duel', 'Challenge', { kind = 1, id = 0xFFFF0001, to = 0xFFFFFFFE, mode = 0, bracket = 50, flags = 1, starter = 255, recipe = 65535 } },
  { 'duel', 'Accept', { kind = 2, id = 1, starter = 3, recipe = 0x0102 } },
  { 'duel', 'Decline', { kind = 3, id = 1, reason = 8 } },
  { 'duel', 'Pick', { kind = 4, id = 1, seq = 5, chr = 6 } },
  { 'duel', 'a pass', { kind = 4, id = 1, seq = 0, chr = 255 } },
  { 'duel', 'Records of one', { kind = 5, id = 1, n = 1, team = ONE }, 'two deflaters' },
  { 'duel', 'Records of three', { kind = 5, id = 1, n = 3, team = THREE }, 'two deflaters' },
  { 'duel', 'the longest Records', { kind = 5, id = 1, n = 3, team = LONGEST }, 'two deflaters' },
  { 'duel', 'Rematch', { kind = 6, id = 1 } },
  { 'duel', 'Ready', { kind = 7, id = 0xFFFFFFFF } },
  { 'block', 'the opponent block', { mode = 0, bracket = 100, id = 0x70001, chars = { 0, 2, 4 }, flags = 0, sums = {
    { hp = 0x7FFFFFFF, mp = 0, stats = { 0, 1, 2, 3, 4, 5, 6, 255 } }, { hp = 1, mp = 2, stats = { 9, 9, 9, 9, 9, 9, 9, 9 } }, { hp = 0, mp = 0, stats = { 0, 0, 0, 0, 0, 0, 0, 0 } } },
    team = duels.decode_team(THREE) } },
}";

        private Script _lua;
        private Script Lua
        {
            get
            {
                if (_lua != null) return _lua;
                _lua = MultiplayerDuelsTests.Sandbox(_dir, "").Find("multiplayer").Script;
                _lua.DoString(Codecs);
                return _lua;
            }
        }

        [TearDown]
        public void ForgetLua() => _lua = null;

        /// <summary>What the mod reads in a payload, or nil with why.</summary>
        private DynValue Read(string kind, byte[] payload, out string why)
        {
            var both = Lua.Call(Lua.Globals.Get("READ").Table.Get(kind), DynValue.NewString(FakeRelay.Text(payload)));
            why = both.Type == DataType.Tuple && both.Tuple.Length > 1 ? both.Tuple[1].CastToString() : null;
            return both.ToScalar();
        }

        private byte[] Write(string kind, DynValue message, string name)
        {
            var both = Lua.Call(Lua.Globals.Get("WRITE").Table.Get(kind), message);
            Assert.That(both.ToScalar().Type, Is.EqualTo(DataType.String), name + ": " + (both.Type == DataType.Tuple ? both.Tuple[1].CastToString() : "not written"));
            return both.ToScalar().String.Select(c => (byte)c).ToArray();
        }

        /// <summary>The parts that are bytes: the peer says them in hex, and Lua has a character for each.</summary>
        private static readonly HashSet<string> Raw = new HashSet<string> { "block", "team" };

        /// <summary>Every field of the web client's reading is ours too: the same number to the last bit (or within
        /// <paramref name="slack"/>), the same text, the same list. <paramref name="partly"/>: ours may leave fields out.</summary>
        private static void Same(JToken web, DynValue ours, string what, double slack = 0, bool partly = false)
        {
            switch (web.Type)
            {
                case JTokenType.Null: Assert.That(ours.IsNil(), Is.True, what + " is " + ours); break;
                case JTokenType.Integer:
                case JTokenType.Float:
                    Assert.That(ours.Type, Is.EqualTo(DataType.Number), what);
                    Assert.That(ours.Number, Is.EqualTo((double)web).Within(slack), what);
                    break;
                case JTokenType.Boolean: Assert.That((ours.Type, ours.CastToBool()), Is.EqualTo((DataType.Boolean, (bool)web)), what); break;
                case JTokenType.String:
                    Assert.That(ours.Type, Is.EqualTo(DataType.String), what);
                    Assert.That(Raw.Contains(what.Substring(what.LastIndexOf('.') + 1)) ? FakeRelay.Hex(ours.String) : ours.String, Is.EqualTo((string)web), what);
                    break;
                case JTokenType.Array:
                    Assert.That(ours.Type, Is.EqualTo(DataType.Table), what);
                    Assert.That(ours.Table.Length, Is.EqualTo(web.Count()), what);
                    for (int i = 0; i < web.Count(); i++) Same(web[i], ours.Table.Get(i + 1), what + "[" + i + "]", slack, partly);
                    break;
                default:
                    Assert.That(ours.Type, Is.EqualTo(DataType.Table), what);
                    foreach (var f in (JObject)web)
                    {
                        if (f.Key == "raw" || partly && ours.Table.Get(f.Key).IsNil()) continue; // (raw: the web client's own bytes for it)
                        Same(f.Value, ours.Table.Get(f.Key), what + "." + f.Key, slack, partly);
                    }
                    break;
            }
        }

        private static void SameStart(JToken web, BattleStart s, string name)
        {
            var seed = new NetWriter(0);
            foreach (uint word in s.Brnd) seed.U32(word);
            using var sha = SHA256.Create();
            Assert.That(((uint)web["battle"], (uint)web["label"], (int)web["flags"], (int)web["rules"], (int)web["a"], (int)web["b"]),
                Is.EqualTo((s.Battle, s.Label, (int)s.Flags, (int)s.Rules, (int)s.A, (int)s.B)), name);
            Assert.That(web["seats"].Select(v => (uint)v), Is.EqualTo(s.Seats), name + ".seats");
            Assert.That((string)web["seed"], Is.EqualTo(FakeRelay.Hex(seed.U32(s.Rnd).U32(s.Rnd2).U16(s.RandFixed).Body().Skip(1).ToArray())), name + ".seed");
            Assert.That((string)web["save"], Is.EqualTo(FakeRelay.Hex(sha.ComputeHash(s.Save))), name + ".save");
            Assert.That((string)web["opponent"], Is.EqualTo(s.Opponent == null ? "" : FakeRelay.Hex(PvpSamples.Written(s.Opponent))), name + ".opponent");
        }

        // ---- there and back ------------------------------------------------------------------------------------------

        /// <summary>Why a message with a deflated part may come back as other bytes: each side packs it itself.</summary>
        private const string Deflaters = "two deflaters";

        [Test]
        public void WhatFfxuWritesTheWebClientReadsAndWritesBackTheSame()
        {
            var ours = Lua.Globals.Get("OURS").Table.Values.Select(v => v.Table)
                .Select(t => (Kind: t.Get(1).String, Name: t.Get(2).String, Message: t.Get(3), Other: t.Get(4).CastToString(), Instead: t.Get(5))).ToList();
            var payloads = ours.Select(o => Write(o.Kind, o.Message, o.Name)).ToList();
            // a shared battle's Start, with every rule that FFXU's hosts set, and a duel's
            var starts = new[] { ("a Start", StartCodecTests.Sample(BattleStart.ParityV1 | BattleStart.ParityV2 | BattleStart.HashNoCues | BattleStart.NoGameOver)),
                ("a duel's Start", DuelSamples.Start()) };
            string bad = null;
            var bodies = starts.Select(s => StartCodec.Write(s.Item2, out bad) ?? throw new InvalidOperationException(bad)).ToArray();

            var cases = new JArray(ours.Select((o, i) => Case(o.Name, o.Kind, payloads[i])).Concat(starts.Select((s, i) => Case(s.Item1, "start", bodies[i]))));
            var read = (JArray)Web(new JObject { ["cases"] = cases, ["samples"] = false })["read"];
            Assert.That(read.Count, Is.EqualTo(ours.Count + starts.Length));

            int same = 0;
            var differ = new List<string>();
            for (int i = 0; i < ours.Count; i++)
            {
                var (kind, name, message, other, instead) = ours[i];
                var web = read[i]["fields"];
                Assert.That(web.Type, Is.EqualTo(JTokenType.Object), name + ": the web client drops " + FakeRelay.Hex(payloads[i]));
                Same(web, message, name, 1e-4, true); // what was meant (a fiend's facing is turned on the way, and rounded)
                Same(web, Read(kind, payloads[i], out _), name); // and what FFXU itself reads there
                string back = (string)read[i]["hex"];
                if (back == FakeRelay.Hex(payloads[i]))
                {
                    // (two deflaters may well agree on a stream: that is no news)
                    Assert.That(other, Is.Null.Or.EqualTo(Deflaters), name + " comes back byte for byte now");
                    same++;
                    continue;
                }
                Assert.That(other, Is.Not.Null, name + " comes back as other bytes: " + back + ", not " + FakeRelay.Hex(payloads[i]));
                differ.Add(name + " (" + other + ")");
                if (back == null) continue; // it has no writer for it
                var wanted = web.DeepClone();
                if (instead.Type == DataType.Table) foreach (var f in instead.Table.Pairs) wanted[f.Key.String] = (int)f.Value.Number;
                Same(wanted, Read(kind, FakeRelay.FromHex(back), out string why), name + ", back (" + why + ")");
            }
            for (int i = 0; i < starts.Length; i++)
            {
                var (name, start) = starts[i];
                var webStart = read[ours.Count + i]["fields"];
                Assert.That(webStart.Type, Is.EqualTo(JTokenType.Object), "the web client drops FFXU's: " + name);
                SameStart(webStart, start, name);
                var again = StartCodec.Read(FakeRelay.FromHex((string)webStart["raw"]), out bad);
                Assert.That(again, Is.Not.Null, bad);
                SameStart(webStart, again, name + ", back");
                if ((string)webStart["raw"] == FakeRelay.Hex(bodies[i])) same++; else differ.Add(name + " (" + Deflaters + ")");
            }
            TestContext.Out.WriteLine($"FFXU to web and back: {ours.Count + starts.Length} payloads, {same} byte for byte, the others by their fields: {string.Join("; ", differ)}");
        }

        [Test]
        public void WhatTheWebClientWritesFfxuReadsAndWritesBackTheSame()
        {
            var wrote = (JArray)Web(new JObject())["wrote"];
            var back = new JArray();
            int same = 0;
            var others = new List<string>();
            int duels = 0;
            foreach (var w in wrote)
            {
                string kind = (string)w["kind"], name = (string)w["name"], hex = (string)w["hex"];
                byte[] payload = FakeRelay.FromHex(hex), again;
                Assert.That(w["fields"].Type, Is.EqualTo(JTokenType.Object), name + ": the web client does not read its own");
                if (kind == "start")
                {
                    var start = StartCodec.Read(payload, out string bad);
                    Assert.That(start, Is.Not.Null, name + ": " + bad);
                    if (PvpRules.IsDuel(start.Rules)) duels++;
                    SameStart(w["fields"], start, name);
                    again = StartCodec.Write(start, out bad);
                    Assert.That(again, Is.Not.Null, name + ": " + bad);
                }
                else
                {
                    var got = Read(kind, payload, out string why);
                    Assert.That(got.IsNil(), Is.False, name + ": FFXU drops " + hex + ": " + why);
                    Same(w["fields"], got, name);
                    again = Write(kind, got, name);
                }
                if (FakeRelay.Hex(again) == hex) same++; else others.Add(name);
                back.Add(Case(name, kind, again));
            }
            var read = (JArray)Web(new JObject { ["cases"] = back, ["samples"] = false })["read"];
            var fields = wrote.ToDictionary(w => (string)w["name"], w => w["fields"]);
            foreach (var r in read)
            {
                foreach (var side in new[] { r["fields"], fields[(string)r["name"]] }) (side as JObject)?.Remove("raw"); // (its own deflated bytes)
                Assert.That(JToken.DeepEquals(r["fields"], fields[(string)r["name"]]), Is.True, r["name"] + ", back at the web client: " + r["fields"]);
            }
            Assert.That(read.Count, Is.GreaterThanOrEqualTo(30));
            Assert.That(duels, Is.EqualTo(1), "a duel's Start is among them");
            // a Pose has its empty tails here, and what is deflated may come out as other bytes from another deflater
            Assert.That(others.Select(n => n.Split(' ')[0]).Distinct(), Is.SubsetOf(new[] { "pose", "duel", "start" }));
            Assert.That(others.Count, Is.LessThanOrEqualTo(4), string.Join(", ", others));
            TestContext.Out.WriteLine($"web to FFXU and back: {read.Count} payloads, {same} byte for byte, by their fields: {string.Join(", ", others)}");
        }

        /// <summary>One command that FFXU reads and would not write: the least i32 as its gil. No menu gives that, so it is
        /// kept here as it is, and not asked for on the way back.</summary>
        [Test]
        public void TheLeastGilThereIsReadsAndIsNotWritten()
        {
            byte[] block = new byte[72];
            string hex = "04" + "07000000" + "01000000" + "00" + FakeRelay.Hex(block) + "00000080";
            var web = Web(new JObject { ["samples"] = false, ["cases"] = new JArray(Case("least", "battle", FakeRelay.FromHex(hex))) })["read"][0];
            Assert.That(((double)web["fields"]["gil"], (string)web["hex"]), Is.EqualTo((-2147483648.0, hex)));
            var ours = Read("battle", FakeRelay.FromHex(hex), out string why);
            Assert.That(ours.IsNil(), Is.False, why);
            Same(web["fields"], ours, "least");
            var both = Lua.Call(Lua.Globals.Get("WRITE").Table.Get("battle"), ours);
            Assert.That((both.ToScalar().IsNil(), both.Tuple[1].String), Is.EqualTo((true, "gil is not an i32")));
        }

        // ---- the rules that differ -----------------------------------------------------------------------------------

        /// <summary>
        /// Where the two clients are known to decide differently (.scratch: the interoperability report's P4): FFXU refuses a
        /// Start with an empty party seat, and the web client takes it. No host makes one, but for a duel. A lane that makes it the same takes it out of this list; a rule that is not in it has to be the same, as
        /// R1, R2 and R7 are since lane mp-coop-rules-parity.
        /// </summary>
        private static readonly HashSet<string> Known = new HashSet<string>
        {
            "P4 a party seat that is nobody's",
        };

        /// <summary>A Reel's payload with these twelve symbols, byte by byte. No writer of FFXU's makes it: one that refuses
        /// what the reader is asked about would end the test before the question.</summary>
        private static byte[] Reel(params byte[] symbols)
        {
            // battle 9, Wakka, his first reels; 1 s, 2 s; the random numbers
            var w = new NetWriter(12).U32(9).U8(4).U32(1).Raw(symbols).U32(0x3F800000).U32(0x40000000);
            for (uint i = 1; i <= 68; i++) w.U32(i * 0x01010101);
            byte[] body = w.Body();
            Assert.That((symbols.Length, body.Length), Is.EqualTo((12, 302)));
            return body;
        }

        [Test]
        public void TheRulesThatDifferAreTheKnownOnes()
        {
            // two players, 7 the host: the characters dealt round, no fiends seated; and a duel's, where a seat is empty
            uint[] dealt = Enumerable.Range(0, 31).Select(i => i <= 6 ? (i % 2 == 0 ? 7u : 9u) : i == 7 ? 7u : i <= 0x11 ? 9u : 0u).ToArray();
            uint[] duel = Enumerable.Range(0, 31).Select(i => i == 1 || i == 2 ? 7u : i == 0 || i == 3 ? 9u : 0u).ToArray();
            var asks = new (int Actor, uint From)[] { (0, 7), (1, 9), (1, 11), (0, 9), (0x14, 7), (0x14, 9), (1, 7) };
            var plain = new[] { (1, 0), (2, 1), (3, 2), (4, 0) };
            var second = new[] { (1, 0), (2, 1), (2, 1), (3, 2), (4, 0) };
            // the capability bytes of the others in a room whose host knows both parity rules (lane mp-crossimpl-coop-open)
            var rooms = Enumerable.Range(0, 256).Select(caps => new[] { caps }).Concat(new[] { new int[0], new[] { 6, 6 }, new[] { 6, 2 }, new[] { 2, 6, 0 }, new[] { 6, 4 } }).ToArray();
            JObject Rules(uint[] seats, bool turns, (int, int)[] points) => new JObject
            {
                ["seats"] = new JArray(seats), ["host"] = 7, ["me"] = 7, ["take_turns"] = turns,
                ["asks"] = new JArray(asks.Select(a => new JArray(a.Actor, a.From))), ["points"] = new JArray(points.Select(p => new JArray(p.Item1, p.Item2))),
            };
            // the same three spins, and the kind of reels that did not run is the last one or the first
            byte[] spun = Reel(1, 2, 3, 4, 5, 6, 7, 8, 9, 255, 255, 255), unspun = Reel(255, 255, 255, 1, 2, 3, 4, 5, 6, 7, 8, 9);
            var answer = Web(new JObject
            {
                ["samples"] = false,
                ["cases"] = new JArray(Case("spun", "reel", spun), Case("unspun", "reel", unspun)),
                ["rules"] = new JArray(Rules(dealt, false, plain), Rules(dealt, true, plain), Rules(dealt, true, second), Rules(duel, false, plain)),
                ["rooms"] = new JArray(rooms.Select(others => new JArray(others.Cast<object>().ToArray()))),
            });

            string Lua1(string code) => Lua.DoString(code).CastToString();
            string Seats(uint[] seats, bool turns) => "local o = {} for i, id in ipairs{" + string.Join(",", seats) + "} do o[i - 1] = id end " +
                "local s, why = require('lib.seats').new(o, " + (turns ? "true" : "false") + ", true) ";
            string May(uint[] seats, bool turns, (int Actor, uint From) a) =>
                Lua1(Seats(seats, turns) + $"return tostring(s:may({a.From}, {a.Actor}, 7))");
            string Points(uint[] seats, bool turns, (int, int)[] points) =>
                Lua1(Seats(seats, turns) + "local t = {} " + string.Concat(points.Select(p => $"t[#t + 1] = s:point({p.Item1}, {p.Item2}) ")) + "return table.concat(t, ' ')");
            string WebMay(int rules, int ask) => (bool)answer["rules"][rules]["may"][ask] ? "true" : "false";
            string Takes(byte[] payload) => Read("reel", payload, out _).IsNil() ? "dropped" : "read";
            string WebTakes(int at) => answer["read"][at]["fields"].Type == JTokenType.Object ? "read" : "dropped";
            string Common(int[] others) => Lua1("local P, all = require('lib.battle_proto'), 3 " +
                string.Concat(others.Select(caps => $"all = bit32.band(all, P.rules_of({caps})) ")) + "return tostring(all)");
            string WebPoints(int rules) => string.Join(" ", answer["rules"][rules]["whose"].Select(v => (string)v));

            var asked = new List<(string Name, string Ours, string Web)>
            {
                ("a player for their own character", May(dealt, false, asks[1]), WebMay(0, 1)),
                ("the host for their own character", May(dealt, false, asks[0]), WebMay(0, 0)),
                ("a stranger", May(dealt, false, asks[2]), WebMay(0, 2)),
                ("a guest for the host's character", May(dealt, false, asks[3]), WebMay(0, 3)),
                ("the host for a fiend nobody has", May(dealt, false, asks[4]), WebMay(0, 4)),
                ("a guest for a fiend nobody has", May(dealt, false, asks[5]), WebMay(0, 5)),
                ("R1 the host commands for a silent player", May(dealt, false, asks[6]), WebMay(0, 6)),
                ("a guest for any character, taking turns", May(dealt, true, asks[3]), WebMay(1, 3)),
                ("a stranger, taking turns", May(dealt, true, asks[2]), WebMay(1, 2)),
                ("whose turns they are", Points(dealt, false, plain), WebPoints(0)),
                ("whose turns they are, taking turns", Points(dealt, true, plain), WebPoints(1)),
                ("R2 a second menu point in one turn, taking turns", Points(dealt, true, second), WebPoints(2)),
                ("reels whose last spin did not run", Takes(spun), WebTakes(0)),
                ("R7 reels whose first spin did not run", Takes(unspun), WebTakes(1)),
                // (their turns are the owners' of the four seats that are asked for)
                ("the parity rules of a room, by what the others know", string.Join(" ", rooms.Select(Common)), string.Join(" ", answer["rooms"].Select(v => (string)v))),
                ("P4 a party seat that is nobody's", Lua1(Seats(duel, false) + "return s and 'taken' or why"), WebPoints(3) == "9 7 7 9" ? "taken" : WebPoints(3)),
            };
            foreach (var (name, ours, web) in asked) TestContext.Out.WriteLine($"{(ours == web ? "same" : "DIFFERENT")}: {name}: FFXU {ours}, web {web}");
            Assert.That(Known, Is.SubsetOf(asked.Select(a => a.Name)), "a name in Known that no question has");
            Assert.That(asked.Where(a => a.Ours != a.Web && !Known.Contains(a.Name)).Select(a => $"{a.Name}: FFXU {a.Ours}, web {a.Web}"), Is.Empty,
                "a rule that was the same is another now");
            Assert.That(asked.Where(a => a.Ours == a.Web && Known.Contains(a.Name)).Select(a => a.Name), Is.Empty,
                "a known difference is gone: take it out of Known, so that it stays gone");
        }
    }
}
