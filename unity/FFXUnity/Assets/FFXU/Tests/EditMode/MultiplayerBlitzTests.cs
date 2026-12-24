// FFXU (lane mp-plugin-blitz): blitzball duels, channel 10 of the relay. The multiplayer mod's lib/blitz.lua (its messages, the
// way from an invite to the match, the lockstep of the two games) against bytes written here, apart from the mod's own Lua.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using FFXU.Modding;
using FFXU.Modding.Net;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerBlitzTests
    {
        private const string Id = "multiplayer";
        private const uint Match = 0x23450007;
        private const int SaveSize = 0x68C0, SeedSize = 282, StartHead = 298, MostPacked = 0x8000, Movement = 0x254;
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-blitz-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>A mod host with the mod's libraries in the mod's sandbox, and <paramref name="main"/> in place of its main.lua.</summary>
        private static ModHost Sandbox(string dir, string main)
        {
            string folder = Path.Combine(dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host;
        }

        private Script Libraries() => Sandbox(_dir, "").Find(Id).Script;

        private static string Hex(byte[] b) => FakeRelay.Hex(b);

        private static byte[] Bytes(Action<BinaryWriter> write)
        {
            var stream = new MemoryStream();
            using (var w = new BinaryWriter(stream)) write(w);
            return stream.ToArray();
        }

        private static byte[] Raw(string text) => text.Select(c => (byte)c).ToArray();

        /// <summary>A raw deflate stream, as another client's library makes it.</summary>
        private static byte[] Deflate(byte[] raw)
        {
            var packed = new MemoryStream();
            using (var d = new DeflateStream(packed, System.IO.Compression.CompressionLevel.Optimal, true)) d.Write(raw, 0, raw.Length);
            return packed.ToArray();
        }

        /// <summary>lib/blitz.lua's decode on a payload: what it gives, and why not. It must never raise.</summary>
        private static (DynValue Got, string Why) Read(Script lua, byte[] payload)
        {
            var both = lua.Call(lua.DoString("return require('lib.blitz').decode"), DynValue.NewString(FakeRelay.Text(payload)));
            var got = both.ToScalar();
            string why = both.Type == DataType.Tuple && both.Tuple.Length > 1 ? both.Tuple[1].CastToString() : null;
            if (got.IsNil()) Assert.That(why, Is.Not.Null.And.Not.Empty, "it says why: " + Hex(payload.Take(40).ToArray()));
            else Assert.That(got.Type, Is.EqualTo(DataType.Table));
            return (got, why);
        }

        private static (byte[] Bytes, string Why) Write(Script lua, DynValue message)
        {
            var both = lua.Call(lua.DoString("return require('lib.blitz').encode"), message);
            var got = both.ToScalar();
            return got.IsNil() ? (null, both.Tuple[1].String) : (Raw(got.String), null);
        }

        private static double N(DynValue table, string key) => table.Table.Get(key).Number;

        // ---- channel 10, the messages ----------------------------------------------------------------------------------

        private static byte[] Head(byte kind, uint id, Action<BinaryWriter> rest = null) =>
            Bytes(w => { w.Write(kind); w.Write(id); rest?.Invoke(w); });
        private static byte[] Invite(uint id = Match, uint to = 9, byte version = 1, byte mode = 0, byte flags = 0, byte[] levels = null) =>
            Head(1, id, w => { w.Write(to); w.Write(version); w.Write(mode); w.Write(flags); w.Write(levels ?? new byte[] { 12, 3, 5, 7, 9, 11 }); });
        private static byte[] Accept(uint id = Match, byte version = 1, byte team = 3) => Head(2, id, w => { w.Write(version); w.Write(team); });
        private static byte[] Decline(uint id = Match, byte reason = 0) => Head(3, id, w => w.Write(reason));
        private static byte[] Ready(uint id = Match) => Head(5, id);
        private static byte[] Go(uint id = Match) => Head(6, id);
        private static byte[] Decide(uint id, uint tick, params (int Site, int Var, int Value)[] choices) =>
            Head(7, id, w =>
            {
                w.Write(tick);
                w.Write((byte)choices.Length);
                foreach (var c in choices) { w.Write((byte)c.Site); w.Write((ushort)c.Var); w.Write((short)c.Value); }
            });
        private static byte[] Aim(uint id, uint tick, params (int X, int Y)[] shots) =>
            Head(8, id, w => { w.Write(tick); w.Write((byte)shots.Length); foreach (var s in shots) { w.Write((sbyte)s.X); w.Write((sbyte)s.Y); } });
        private static byte[] HashOf(uint id, uint tick, uint h) => Head(9, id, w => { w.Write(tick); w.Write(h); });
        private static byte[] End(uint id = Match, byte a = 0, byte b = 0, byte reason = 0) => Head(10, id, w => { w.Write(a); w.Write(b); w.Write(reason); });
        private static byte[] Confirm(uint id = Match) => Head(11, id);

        private static byte[] Seed() => Enumerable.Range(0, SeedSize).Select(i => (byte)(i * 13 + 5)).ToArray();
        /// <summary>A save block of made-up bytes that packs to a few KiB, with Movement on Auto.</summary>
        private static byte[] Save(int salt = 0)
        {
            var save = Enumerable.Range(0, SaveSize).Select(i => (byte)(i % 7 == 0 ? i * 31 + salt : 0)).ToArray();
            Array.Clear(save, Movement, 4);
            return save;
        }
        private static byte[] Start(uint id, byte[] packed, byte ev = 0, byte source = 0, byte team = 3, uint size = SaveSize, uint? length = null) =>
            Head(4, id, w =>
            {
                w.Write(ev); w.Write(source); w.Write(team); w.Write(Seed()); w.Write(size); w.Write(length ?? (uint)packed.Length); w.Write(packed);
            });

        /// <summary>Every short message, its bytes and the table it is in Lua.</summary>
        private static readonly (string Name, byte[] Payload, string Lua)[] Messages =
        {
            ("invite", Invite(0xFFFF0102, 0xFFFFFFFE, 2, 3, 0x81), "{ kind = 1, id = 0xFFFF0102, to = 0xFFFFFFFE, version = 2, mode = 3, flags = 0x81, levels = { 12, 3, 5, 7, 9, 11 } }"),
            ("accept", Accept(0x80000001, 1, 4), "{ kind = 2, id = 0x80000001, version = 1, opp_team = 4 }"),
            ("decline", Decline(reason: 6), "{ kind = 3, id = 0x23450007, reason = 6 }"),
            ("ready", Ready(), "{ kind = 5, id = 0x23450007 }"),
            ("go", Go(), "{ kind = 6, id = 0x23450007 }"),
            ("decide, one", Decide(Match, 1018, (1, 257, -1)), "{ kind = 7, id = 0x23450007, tick = 1018, choices = { { site = 1, var = 257, value = -1 } } }"),
            ("decide, four", Decide(Match, 0xFFFFFFFE, (1, 257, 0), (2, 0xFFFF, 32767), (3, 202, -32768), (8, 0, 2)),
                "{ kind = 7, id = 0x23450007, tick = 0xFFFFFFFE, choices = { { site = 1, var = 257, value = 0 }, { site = 2, var = 0xFFFF, value = 32767 }, " +
                "{ site = 3, var = 202, value = -32768 }, { site = 8, var = 0, value = 2 } } }"),
            ("aim", Aim(Match, 300, (0, -128), (127, 5), (-6, 0)), "{ kind = 8, id = 0x23450007, tick = 300, shots = { { x = 0, y = -128 }, { x = 127, y = 5 }, { x = -6, y = 0 } } }"),
            ("hash", HashOf(Match, 2970, 0xDEADBEEF), "{ kind = 9, id = 0x23450007, tick = 2970, h = 0xDEADBEEF }"),
            ("end", End(Match, 3, 255, 2), "{ kind = 10, id = 0x23450007, score_a = 3, score_b = 255, reason = 2 }"),
            ("confirm", Confirm(), "{ kind = 11, id = 0x23450007 }"),
        };

        private static void Same(DynValue got, DynValue expected, string what)
        {
            Assert.That(got.Type, Is.EqualTo(expected.Type), what);
            if (expected.Type != DataType.Table) { Assert.That(got.ToObject(), Is.EqualTo(expected.ToObject()), what); return; }
            Assert.That(got.Table.Pairs.Count(), Is.EqualTo(expected.Table.Pairs.Count()), what + ": nothing more, nothing less");
            foreach (var field in expected.Table.Pairs) Same(got.Table.Get(field.Key), field.Value, what + "." + field.Key.ToPrintString());
        }

        [Test]
        public void EveryShortMessageIsWrittenAndReadByteForByte()
        {
            var lua = Libraries();
            foreach (var (name, payload, text) in Messages)
            {
                var message = lua.DoString("return " + text);
                var (raw, why) = Write(lua, message);
                Assert.That(raw, Is.Not.Null, name + ": " + why);
                Assert.That(Hex(raw), Is.EqualTo(Hex(payload)), name);
                Same(Read(lua, payload).Got, message, name);
            }
            Assert.That(Messages.Select(m => m.Payload.Length), Is.EqualTo(new[] { 18, 7, 6, 5, 5, 15, 30, 16, 13, 8, 5 }));
        }

        [Test]
        public void AStartCarriesTheSeedAndTheWholeSaveBlock()
        {
            var lua = Libraries();
            byte[] save = Save(), payload = Start(Match, Deflate(save), team: 2);
            var (got, why) = Read(lua, payload);
            Assert.That(got.IsNil(), Is.False, why);
            Assert.That((N(got, "kind"), N(got, "id"), N(got, "event"), N(got, "team_b_source"), N(got, "opp_team")), Is.EqualTo((4.0, (double)Match, 0.0, 0.0, 2.0)));
            Assert.That(Raw(got.Table.Get("seed").String), Is.EqualTo(Seed()));
            Assert.That(Raw(got.Table.Get("save").String), Is.EqualTo(save));
            var (again, whyNot) = Write(lua, got);
            Assert.That(again, Is.Not.Null, whyNot);
            Assert.That(Hex(again.Take(StartHead - 4).ToArray()), Is.EqualTo(Hex(payload.Take(StartHead - 4).ToArray())), "all but the packed block");
            Assert.That(BitConverter.ToUInt32(again, StartHead - 4), Is.EqualTo(again.Length - StartHead), "its length, which ends the message");
            var back = new MemoryStream();
            using (var d = new DeflateStream(new MemoryStream(again, StartHead, again.Length - StartHead), CompressionMode.Decompress)) d.CopyTo(back);
            Assert.That(back.ToArray(), Is.EqualTo(save));
        }

        [Test]
        public void AMessageThatIsNotExactlyItsLengthIsRefused()
        {
            var lua = Libraries();
            foreach (var (name, payload, _) in Messages)
            {
                for (int size = 0; size < payload.Length; size++)
                    Assert.That(Read(lua, payload.Take(size).ToArray()).Got.IsNil(), Is.True, name + ", " + size + " bytes");
                foreach (byte tail in new byte[] { 0, 1, 0xFF })
                    Assert.That(Read(lua, payload.Append(tail).ToArray()).Got.IsNil(), Is.True, name + " and a byte " + tail);
            }
            byte[] start = Start(Match, Deflate(Save()));
            foreach (int size in new[] { 1, 5, 70, 71, StartHead - 1, StartHead, StartHead + 1, start.Length / 2, start.Length - 1 })
                Assert.That(Read(lua, start.Take(size).ToArray()).Got.IsNil(), Is.True, "a Start of " + size + " bytes");
        }

        [Test]
        public void KindsCountsAndSitesThatDoNotExistAreRefused()
        {
            var lua = Libraries();
            void Refused(byte[] payload, string what) => Assert.That(Read(lua, payload).Got.IsNil(), Is.True, what);
            void Reads(byte[] payload, string what) => Assert.That(Read(lua, payload).Got.IsNil(), Is.False, what);
            for (int kind = 0; kind < 256; kind++)
                if (kind < 1 || kind > 11)
                    foreach (int size in new[] { 1, 5, 6, 7, 8, 13, 15, 18, 400 })
                        Refused(new[] { (byte)kind }.Concat(Enumerable.Repeat((byte)1, size - 1)).ToArray(), "kind " + kind);
            // a count that says one thing and a length that says another, and counts over the limit with all their bytes
            for (int n = 0; n < 256; n++)
            {
                byte[] decide = Decide(Match, 5, Enumerable.Repeat((1, 257, 0), n).ToArray()), aim = Aim(Match, 5, Enumerable.Repeat((1, 2), n).ToArray());
                if (n >= 1 && n <= 4) Reads(decide, n + " choices"); else Refused(decide, n + " choices");
                if (n >= 1 && n <= 30) Reads(aim, n + " shots"); else Refused(aim, n + " shots");
                byte[] lies = Decide(Match, 5, (1, 257, 0), (2, 258, 0));
                lies[9] = (byte)n;
                if (n != 2) Refused(lies, "two choices that say " + n);
            }
            for (int site = 0; site < 256; site++)
                if (site >= 1 && site <= 8) Reads(Decide(Match, 5, (site, 257, 0)), "site " + site); else Refused(Decide(Match, 5, (site, 257, 0)), "site " + site);
        }

        /// <summary>The rules leave these to the player's side of the reader: a reason of a later version still ends the match, and
        /// another version is told so.</summary>
        [Test]
        public void AReasonOrAVersionOfLaterStillReads()
        {
            var lua = Libraries();
            Assert.That(N(Read(lua, Decline(reason: 200)).Got, "reason"), Is.EqualTo(200));
            Assert.That(N(Read(lua, End(reason: 200)).Got, "reason"), Is.EqualTo(200));
            Assert.That(N(Read(lua, Invite(version: 9)).Got, "version"), Is.EqualTo(9));
            Assert.That(N(Read(lua, Accept(team: 200)).Got, "opp_team"), Is.EqualTo(200));
        }

        /// <summary>A deflate stream of empty blocks (ten bits each) that never ends: nothing in it, and all of it work.</summary>
        private static byte[] Hollow(int size)
        {
            var hollow = new byte[size];
            for (int bit = 0; bit + 10 <= size * 8; bit += 10) hollow[(bit + 1) / 8] |= (byte)(1 << ((bit + 1) % 8));
            return hollow;
        }

        [Test]
        public void AStartWhoseBlockIsNotOneWholeSaveIsRefused()
        {
            var lua = Libraries();
            byte[] save = Save(), good = Deflate(save), auto = Save();
            void Refused(byte[] payload, string what) => Assert.That(Read(lua, payload).Got.IsNil(), Is.True, what);
            Assert.That(Read(lua, Start(Match, good)).Got.IsNil(), Is.False);
            foreach (int at in new[] { Movement, Movement + 1, Movement + 3 })
            {
                auto = Save();
                auto[at] = 1;
                Refused(Start(Match, Deflate(auto)), "Movement is not Auto, byte " + at);
            }
            Refused(Start(Match, Deflate(save.Take(SaveSize - 1).ToArray())), "a byte short");
            Refused(Start(Match, Deflate(save.Append((byte)0).ToArray())), "a byte over");
            Refused(Start(Match, Deflate(new byte[1 << 20])), "a bomb");
            Refused(Start(Match, good, size: SaveSize - 1), "another size");
            Refused(Start(Match, good, size: 0), "no size");
            Refused(Start(Match, good, length: (uint)good.Length - 1), "a length that is not the rest");
            Refused(Start(Match, good, length: 0xFFFFFFFF), "a length no message has");
            Refused(Start(Match, good.Append((byte)0).ToArray()), "a byte behind the stream");
            Refused(Start(Match, good.Concat(good).ToArray()), "two streams");
            Refused(Start(Match, good.Take(good.Length - 1).ToArray()), "a stream cut short");
            Refused(Start(Match, new byte[0]), "no stream");
            Refused(Start(Match, Enumerable.Repeat((byte)0xFF, 64).ToArray()), "no deflate");
            Refused(Start(Match, Hollow(MostPacked)), "blocks of nothing");
            Refused(Start(Match, new byte[MostPacked + 1]), "more than a packed block may have");
        }

        [Test]
        public void WhatWouldNotReadIsNotWritten()
        {
            var lua = Libraries();
            foreach (string text in new[]
                     {
                         "{}", "{ kind = 12, id = 1 }", "{ kind = 0, id = 1 }", "{ kind = 5 }", "{ kind = 5, id = -1 }", "{ kind = 5, id = 2^32 }", "{ kind = 5, id = 1.5 }", "{ kind = 5, id = 'x' }",
                         "{ kind = 1, id = 1, to = 2, version = 1, mode = 0, flags = 0, levels = { 1, 2, 3, 4, 5 } }",
                         "{ kind = 1, id = 1, to = 2, version = 1, mode = 0, flags = 0, levels = { 1, 2, 3, 4, 5, 256 } }",
                         "{ kind = 2, id = 1, version = 1 }", "{ kind = 3, id = 1, reason = 256 }",
                         "{ kind = 7, id = 1, tick = 1, choices = {} }", "{ kind = 7, id = 1, tick = 1 }",
                         "{ kind = 7, id = 1, tick = 1, choices = { { site = 9, var = 1, value = 1 } } }", "{ kind = 7, id = 1, tick = 1, choices = { { site = 1, var = 1, value = 40000 } } }",
                         "(function() local t = {} for i = 1, 5 do t[i] = { site = 1, var = 1, value = 1 } end return { kind = 7, id = 1, tick = 1, choices = t } end)()",
                         "{ kind = 8, id = 1, tick = 1, shots = {} }", "{ kind = 9, id = 1, tick = 1 }", "{ kind = 10, id = 1, score_a = 1, score_b = 300, reason = 0 }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(281), save = ('\\0'):rep(0x68C0) }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(282), save = ('\\0'):rep(0x68BF) }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(282), save = ('\\1'):rep(0x68C0) }",
                         "{ kind = 4, id = 1, event = 0, team_b_source = 0, opp_team = 1, seed = ('x'):rep(282) }",
                     })
            {
                var (raw, why) = Write(lua, lua.DoString("return " + text));
                Assert.That(raw, Is.Null, text);
                Assert.That(why, Is.Not.Empty, text);
            }
        }

        [Test]
        public void NoiseNeverRaisesAndWhatReadsIsWrittenTheSame([Values(1, 2, 3)] int seed)
        {
            var lua = Libraries();
            var random = new System.Random(seed);
            int read = 0;
            for (int i = 0; i < 1500; i++)
            {
                byte[] payload;
                if (i % 3 == 0) { payload = new byte[random.Next(0, 80)]; random.NextBytes(payload); if (payload.Length > 0) payload[0] = (byte)random.Next(0, 14); }
                else
                {
                    payload = (byte[])Messages[random.Next(Messages.Length)].Payload.Clone();
                    for (int n = random.Next(0, 3); n > 0; n--) payload[random.Next(payload.Length)] = (byte)random.Next(256);
                }
                var got = Read(lua, payload).Got;
                if (got.IsNil()) continue;
                read++;
                Assert.That(Hex(Write(lua, got).Bytes), Is.EqualTo(Hex(payload)));
            }
            Assert.That(read, Is.GreaterThan(300));
        }

        // ---- from an invite to full time: two games and a relay between them ---------------------------------------------

        /// <summary>What a test's main.lua does with lib/blitz.lua: a real room (lib/room.lua), and a game that really runs ticks. Its
        /// state is a hash over every tick and every variable written, it stops by itself at the decisions of PLAN, and a hold is a
        /// hold: a tick that is held does not run. SPEED ticks a frame, so the two games are never at the same tick by luck.</summary>
        private const string Game = @"
            local Room, Blitz = require('lib.room'), require('lib.blitz')
            B = Blitz
            NOW, OUT, IN, EVENTS, CAPS, BUSY, REFUSE, TICK, SPEED, LOADING, RELEASED, LOADS = 0, {}, {}, {}, {}, false, false, true, 3, 2, 0, 0
            SAVE = ('\1\2\3\4\5\0\0\0'):rep(0x68C0 / 8)
            SAVE = SAVE:sub(1, 0x254) .. '\0\0\0\0' .. SAVE:sub(0x259)
            SEED = ('s'):rep(282)
            room = Room.new{ decode = function() return {} end, on = function(event, a)
                if event == 'member_left' then blitz:on_left(a.id) elseif event == 'left' then blitz:reset() end end }
            GAME = {}
            PLAN = {}
            WROTE = {}
            FULL = 1/0
            local function hash() GAME.hashes[#GAME.hashes + 1] = { GAME.tick, GAME.state } end
            deps = { room = room, clock_ms = function() return NOW end, blitz_supported = true, caps2 = function(id) return CAPS[id] end,
              send = function(channel, target, flags, payload)
                if REFUSE then return false, 'too fast' end
                OUT[#OUT + 1] = { channel, target, flags, payload } return true end,
              busy = function() return BUSY end, levels = function() return { 12, 3, 5, 7, 9, 11 } end,
              make_start = function(team) if NO_START ~= nil then return NO_START, 'no save' end MADE = team return { seed = SEED, save = SAVE } end,
              load_start = function(start) if NO_LOAD then return false, 'no pool' end
                LOADS = LOADS + 1
                GAME = { start = start, loading = LOADING, hashes = {}, hold = GAME.hold, tick = 0, team = start.opp_team } return true end,
              hold_tick = function(tick) if NO_HOLD then return false end GAME.hold = tick return true end,
              release_tick = function() if STUCK then return false end GAME.hold = nil RELEASED = RELEASED + 1 end,
              write_var = function(var, value, site) WROTE[#WROTE + 1] = site .. ':' .. var .. '=' .. value
                GAME.state = ffxu.bytes.fnv1a(var .. '=' .. value, GAME.state) end,
              read_hash = function() if GAME.hashes[1] then local h = table.remove(GAME.hashes, 1) return h[1], h[2] end end,
              on = function(event, a) EVENTS[#EVENTS + 1] = event if event == 'closed' then CLOSED = a end end }
            blitz = Blitz.new(deps)
            -- a decision of team A: a window of the game's; of team B: what its AI picked
            function ROW(site, var, rows, cursor) return { team = 'a', sites = { [site] = { var = var, most = rows - 1, default = cursor } } } end
            function AI(holder, met, brk, action, pass) return { team = 'b', holder = holder, sites = {
              [1] = { var = 257, most = met, default = brk }, [2] = { var = 258, default = action }, [3] = { var = 202, default = pass },
              [4] = { var = 207, most = 3 }, [5] = { var = 210, most = 2 }, [6] = { var = 213, most = 1 } } } end
            local function run()
              if not GAME.hashes then return end
              if GAME.loading then
                GAME.state = GAME.state or ffxu.bytes.fnv1a(GAME.start.seed .. GAME.start.save)
                GAME.loading = GAME.loading - 1
                if GAME.loading <= 0 then GAME.loading = nil blitz:on_seeded() end
                return
              end
              for i = 1, SPEED do
                if GAME.hold and GAME.tick >= GAME.hold then return end
                local d = PLAN[GAME.tick]
                if d and GAME.asked ~= GAME.tick then
                  GAME.asked, GAME.hold, d.tick = GAME.tick, GAME.tick, GAME.tick
                  hash()
                  blitz:on_decision(d)
                  if GAME.hold then return end
                end
                GAME.state = ffxu.bytes.fnv1a('tick', GAME.state)
                if GAME.tick == SPLIT then GAME.state = 1 end
                GAME.tick = GAME.tick + 1
                if GAME.tick % 30 == 0 then hash() end
                if GAME.tick == FULL then blitz:on_full_time(3, 1) end
              end
            end
            function JOIN(me, host, mode, members)
              ME = me
              room:take{ type = 'RoomJoined', code = 'BCDF', name = '', mode = mode, max_players = 8, host = host, you = me, settings = '{}', members = members }
              room:take{ type = 'ReplayDone', seq = '0' }
            end
            OLD = {}
            function GIVE(from, payload, old) local to = old and OLD or IN to[#to + 1] = { from, payload } end
            function FROZEN() return GAME.hold ~= nil and GAME.hashes ~= nil and not GAME.loading end
            ffxu.on('frame', function()
              local list = IN IN = {}
              for i = 1, #list do blitz:on_wire(list[i][1], list[i][2]) end
              while OLD[1] do local old = table.remove(OLD, 1) blitz:on_wire(old[1], old[2], true) end
              if TICK and not APART then blitz:tick() end
            end)
            -- (then Client.Steps are those of tick() alone, the last handler's)
            function OWN_HANDLER() APART = true ffxu.on('frame', function() if TICK then blitz:tick(true) end end) end
            function RUN() run() end";

        private sealed class Client
        {
            public readonly uint Me;
            public readonly ModHost Host;
            public readonly Script Lua;
            public long Steps, Most;
            private int _read;

            public Client(string dir, uint me)
            {
                Me = me;
                Host = Sandbox(Path.Combine(dir, "client" + me), Game);
                Lua = Host.Find(Id).Script;
            }

            /// <summary>What a Lua expression gives, as text: lists as "a b c", nothing as "nil", a refusal as "no: why".</summary>
            public string Say(string expression) => Lua.DoString("local v, why = " + expression + " if v == false and why then return 'no: ' .. tostring(why) end " +
                "if type(v) == 'table' then local t = {} for i = 1, #v do t[i] = tostring(v[i]) end return table.concat(t, ' ') end return tostring(v)").String;
            public void Do(string code) => Lua.DoString(code);
            public string Phase => Say("blitz.match and blitz.match.phase");
            public string Events { get { string e = Say("EVENTS"); Do("EVENTS = {}"); return e; } }
            /// <summary>How the last match ended: the reason, who ended it, the winner, the score.</summary>
            public string Closed => Say("CLOSED and tostring(CLOSED.reason) .. ' by ' .. tostring(CLOSED.by) .. ' winner ' .. tostring(CLOSED.winner) .. (CLOSED.score_a and ' ' .. CLOSED.score_a .. '-' .. CLOSED.score_b or '')");
            public string Frozen => Say("FROZEN()");

            public void Give(uint from, byte[] payload) =>
                Lua.Globals.Get("GIVE").Function.Call(DynValue.NewNumber(from), DynValue.NewString(FakeRelay.Text(payload)));

            public void Frame()
            {
                Host.BeginFrame();
                Host.Fire(ModEvent.Frame, 0.016);
                Assert.That(Host.Find(Id).Running, Is.True, Host.Find(Id).Error);
                Steps = Host.Find(Id).Budget.Steps;
                Most = Math.Max(Most, Steps);
                Lua.Globals.Get("RUN").Function.Call();
            }

            /// <summary>What it sent since the last call.</summary>
            public List<byte[]> Sent()
            {
                var fresh = new List<byte[]>();
                var all = Lua.Globals.Get("OUT").Table;
                for (; _read < all.Length; _read++)
                {
                    var o = all.Get(_read + 1).Table;
                    Assert.That((o.Get(1).Number, o.Get(2).Number, o.Get(3).Number), Is.EqualTo((10.0, 4294967295.0, 0.0)), "channel 10, to everyone, never kept");
                    fresh.Add(Raw(o.Get(4).String));
                }
                return fresh;
            }
        }

        /// <summary>A room of Yuna (7, its host), Tidus (9) and more, and the relay: every message goes to everyone, its sender too, in
        /// one order. Tidus invites: he is A, she is B.</summary>
        private sealed class Players
        {
            public readonly Client[] All;
            public readonly List<(uint From, byte[] Payload)> Log = new List<(uint, byte[])>();
            public double Now;

            public Players(string dir, byte mode = 4, uint[] ids = null, int more = 0)
            {
                ids ??= new uint[] { 7, 9 };
                All = ids.Select(id => new Client(dir, id)).ToArray();
                string members = string.Join(", ", ids.Concat(Enumerable.Range(20, more).Select(i => (uint)i)).Select(id => "{ id = " + id + ", name = 'P" + id + "', color = 0, ready = 0, role = 0, spectator = false, ping_ms = 5 }"));
                foreach (var c in All)
                {
                    c.Do("JOIN(" + c.Me + ", 7, " + mode + ", { " + members + " })");
                    foreach (uint id in ids) c.Do("CAPS[" + id + "] = 0x01");
                }
                this[9].Do("SPEED = 7"); // one game runs faster than the other
            }

            public Client this[uint id] => All.First(c => c.Me == id);

            /// <summary>Lets time pass and everything sent arrive, in the order the games are listed.</summary>
            public void Frame(double ms = 16)
            {
                Now += ms;
                foreach (var c in All) c.Lua.Globals.Set("NOW", DynValue.NewNumber(Now));
                foreach (var c in All) c.Frame();
                Carry();
            }
            public void Frames(int n, double ms = 16) { for (int i = 0; i < n; i++) Frame(ms); }

            public void Carry()
            {
                foreach (var from in All)
                    foreach (byte[] payload in from.Sent())
                    {
                        Log.Add((from.Me, payload));
                        foreach (var to in All) to.Give(from.Me, payload);
                    }
            }

            /// <summary>The kinds sent since the last call but the hashes, each behind its sender.</summary>
            public string Kinds()
            {
                string s = string.Join(" ", Log.Where(l => l.Payload[0] != 9).Select(l => l.From + ":" + l.Payload[0]));
                Log.Clear();
                return s;
            }

            public const string Id = "blitz.match.id";
            public uint MatchId => uint.Parse(All.Select(c => c.Say("blitz.match and " + Id)).First(s => s != "nil"));

            public void Both(string expression, string expected, string what = null)
            {
                foreach (var c in All.Take(2)) Assert.That(c.Say(expression), Is.EqualTo(expected), "player " + c.Me + ": " + (what ?? expression));
            }
            public void Phase(string expected) => Both("blitz.match and blitz.match.phase", expected);
            public void Say(uint who, string expression) { Assert.That(this[who].Say(expression), Is.EqualTo("true"), who + ": " + expression); Carry(); }

            public void Invite(uint from = 9, uint to = 7)
            {
                Assert.That(this[from].Say("blitz:invite(" + to + ")"), Does.Match("^[0-9]+$"));
                Carry();
                Frame();
            }
            public void Agree(int team = 3) { Invite(); Say(7, "blitz:accept(" + Id + ", " + team + ")"); Frame(); Phase("preview"); }
            public void Arm() { Agree(); foreach (var c in All.Take(2)) Say(c.Me, "blitz:confirm(" + Id + ")"); Frame(); Phase("armed"); }
            /// <summary>The countdown, the Start, both loads: until both games run.</summary>
            public void Play(string plan = "")
            {
                Arm();
                foreach (var c in All.Take(2)) c.Do(plan);
                Frame(3000);
                for (int i = 0; i < 30 && All.Take(2).Any(c => c.Phase != "playing"); i++) Frame();
                Phase("playing");
            }
            /// <summary>To one of these phases, in both games.</summary>
            public void To(string phase)
            {
                switch (phase)
                {
                    case "asked": case "offered": Invite(); break;
                    case "preview": Agree(); break;
                    case "armed": Arm(); break;
                    case "loading": Arm(); foreach (var c in All) c.Do("LOADING = 1/0"); Frame(3000); Frames(8); Phase("loading"); break;
                    case "seeded": To("loading"); this[7].Do("GAME.loading = 1"); Frames(3); break;
                    case "playing": Play(); Frames(5); break;
                    // both games stand at a decision of team A's, which is 9's
                    case "held": Play("PLAN = { [20] = ROW(2, 258, 3, 1) }"); Frames(12); Both("FROZEN()", "true"); break;
                    // and at one of team B's, which is 7's
                    case "held b": Play("PLAN = { [20] = AI(10, 2, 0, 0, 8) }"); Frames(12); Both("FROZEN()", "true"); break;
                    default: throw new ArgumentException(phase);
                }
            }
        }

        private const string Id_ = Players.Id;

        [Test]
        public void AMatchGoesFromTheInviteToFullTimeInLockstep()
        {
            var p = new Players(_dir);
            p.Invite();
            Assert.That((p[9].Phase, p[7].Phase, p[7].Events), Is.EqualTo(("offered", "asked", "asked")));
            byte[] invite = p.Log.Single().Payload;
            uint id = p.MatchId;
            Assert.That((id >> 16, Hex(invite)), Is.EqualTo((9u, Hex(Invite(id, 7)))), "the challenger's number is in the id");
            Assert.That(p[7].Say("blitz.match.levels"), Is.EqualTo("12 3 5 7 9 11"), "the card can show them");
            Assert.That(p[7].Say("blitz:accept(" + Id_ + ", 2)"), Is.EqualTo("true"));
            Assert.That(p[7].Phase, Is.EqualTo("asked"), "an answer counts when the relay brings it back");
            p.Carry();
            p.Frame();
            p.Phase("preview");
            p.Both("blitz.match.team", "2");
            p.Say(7, "blitz:confirm(" + Id_ + ")");
            p.Frames(100);
            p.Phase("preview");
            Assert.That(p.Kinds(), Is.EqualTo("9:1 7:2 7:11"), "one Play is no match");
            p.Say(9, "blitz:confirm(" + Id_ + ")");
            p.Frame();
            p.Phase("armed");
            const string plan = "PLAN = { [0] = AI(10, 2, 0, 0, 8), [45] = ROW(1, 257, 3, 0), [46] = ROW(2, 258, 3, 1), [100] = AI(9, 1, 1, 2, 100), [200] = ROW(5, 210, 2, 0) } FULL = 400";
            foreach (var c in p.All) c.Do(plan);
            p.Frame(2900);
            Assert.That(p.Kinds(), Is.EqualTo("9:11"), "three seconds of countdown");
            p.Frame(100);
            p.Frames(3);
            Assert.That(p.Kinds(), Is.EqualTo("9:4"), "the challenger's game makes the Start");
            Assert.That((p[9].Say("MADE"), p[7].Say("RELEASED"), p[9].Say("RELEASED")), Is.EqualTo(("2", "0", "0")));
            for (int i = 0; i < 20 && p[7].Phase != "playing"; i++) p.Frame();
            p.Phase("playing");
            Assert.That(p.Kinds(), Is.EqualTo("7:5 9:5 9:6").Or.EqualTo("9:5 7:5 9:6"), "both Readies, then the challenger's Go");
            p.Both("GAME.team", "2");

            // tick 0: B's, before any tick ran
            p.Frames(3);
            p.Both("GAME.tick", "0");
            p.Both("FROZEN()", "true");
            Assert.That((p[7].Say("blitz.match.hold.mine"), p[9].Say("blitz.match.hold.mine")), Is.EqualTo(("true", "false")));
            Assert.That(p[9].Say("blitz:decide(0, { [1] = 1 })"), Does.StartWith("no: "), "it is not his");
            Assert.That(p[7].Say("blitz:decide(0, { [1] = 1, [2] = 0, [3] = 10 })"), Does.StartWith("no: "), "the holder can't pass to herself");
            Assert.That(p[7].Say("blitz:decide(0, { [1] = 1, [2] = 0, [3] = 12, [5] = 2 })"), Is.EqualTo("true"));
            Assert.That(p[7].Say("blitz:decide(0, { [1] = 1, [2] = 0, [3] = 12 })"), Does.StartWith("no: "), "once");
            p.Both("FROZEN()", "true", "hers too waits for the relay");
            p.Carry();
            Assert.That(Hex(p.Log.Last(l => l.Payload[0] == 7).Payload), Is.EqualTo(Hex(Decide(id, 0, (1, 257, 1), (2, 258, 0), (3, 202, 12), (5, 210, 2)))));
            p.Frames(20);
            p.Both("WROTE", "1:257=1 2:258=0 3:202=12 5:210=2");
            // 45 and 46: A's, one behind the other
            p.Both("GAME.tick", "45");
            p.Say(9, "blitz:decide(45, { [1] = 2 })");
            p.Frames(3);
            p.Both("GAME.tick", "46");
            p.Say(9, "blitz:decide(46, { [2] = 0 })");
            p.Frames(25);
            p.Both("GAME.tick", "100");
            p.Say(7, "blitz:decide(100, { [2] = 1, [3] = 100, [4] = 3 })");
            p.Frames(40);
            p.Both("GAME.tick", "200");
            p.Say(9, "blitz:decide(200, { [5] = 1 })");
            p.Both("table.concat(WROTE, ' ', 5)", "1:257=2 2:258=0 1:257=1 2:258=1 3:202=100 4:207=3", "her Breakthrough is the AI's own");
            p.Frame();
            string state = p[9].Say("GAME.state");
            p.Frames(120);
            Assert.That((p[9].Phase, p[7].Phase), Is.EqualTo(("nil", "nil")));
            p.Both("CLOSED.reason .. ' by ' .. CLOSED.by .. ' winner ' .. CLOSED.winner .. ' ' .. CLOSED.score_a .. '-' .. CLOSED.score_b", "0 by 9 winner 9 3-1");
            p.Both("FROZEN()", "false");
            foreach (var c in p.All) Assert.That(c.Events, Does.Not.Contain("out_of_step"));
            Assert.That(state, Is.Not.EqualTo("nil"));
            Assert.That(p.Log.Count(l => l.Payload[0] == 9), Is.GreaterThan(20), "hashes went both ways");
        }

        [Test]
        public void AnInviteIsNeverAcceptedByItself()
        {
            var p = new Players(_dir);
            p.Invite();
            p.Kinds();
            p.Frames(1200); // 19.2 s
            Assert.That((p[7].Phase, p[9].Phase, p.Kinds()), Is.EqualTo(("asked", "offered", "")));
            uint id = p.MatchId;
            foreach (byte[] m in new[] { Accept(id), Confirm(id), Start(id, Deflate(Save())), Ready(id), Go(id), Decide(id, 0, (1, 257, 1)), Aim(id, 0, (1, 1)), HashOf(id, 0, 1), Invite(id, 7) }) p[7].Give(9, m);
            // nor by an Accept in her own name that she never sent
            p[7].Give(7, Accept(id));
            p[7].Give(7, Confirm(id));
            for (int i = 0; i < 5; i++) p[7].Frame();
            Assert.That((p[7].Phase, p[7].Sent().Count, p[7].Say("LOADS")), Is.EqualTo(("asked", 0, "0")));
            Assert.That(p[9].Say("blitz:accept(" + id + ")"), Does.StartWith("no: "), "the challenger can't answer for her");
            Assert.That(p[7].Say("blitz:accept(" + (id + 1) + ")"), Does.StartWith("no: "), "another match");
            Assert.That(p[7].Say("blitz:accept(" + id + ", 5)"), Does.StartWith("no: "), "no such team");
            Assert.That(p[7].Say("blitz:confirm(" + id + ")"), Does.StartWith("no: "));
            p[7].Do("BUSY = true");
            Assert.That((p[7].Say("blitz:accept(" + id + ")"), p[7].Sent().Count), Is.EqualTo(("no: Not in a battle, a scene or a menu.", 0)));
            p[7].Do("BUSY = false");
            Assert.That(p[7].Say("blitz:accept(" + id + ")"), Is.EqualTo("true"));
            Assert.That(p[7].Say("blitz:accept(" + id + ")"), Does.StartWith("no: "), "once");
        }

        [Test]
        public void AnUnansweredInviteEndsAfterTwentySecondsOnEitherClock()
        {
            var p = new Players(_dir);
            p.Invite();
            p.Kinds();
            p[9].Do("TICK = false"); // his game stands still: hers has its own clock
            p.Frame(19900);
            Assert.That(p[7].Phase, Is.EqualTo("asked"));
            p.Frame(100);
            Assert.That((p[7].Closed, p.Kinds()), Is.EqualTo(("1 by 7 winner nil", "7:3")));
            p[9].Do("TICK = true");
            p.Frame();
            Assert.That(p[9].Closed, Is.EqualTo("1 by 7 winner nil"));
            p.Invite();
            p[7].Do("TICK = false");
            p.Frame(21900);
            Assert.That(p[9].Phase, Is.EqualTo("offered"), "a yes in her last moment has two seconds for its way");
            p.Frame(100);
            Assert.That(p[9].Closed, Is.EqualTo("1 by 9 winner nil"), "his player reads that nobody answered");
            Assert.That(Hex(p.Log.Last().Payload.Skip(5).ToArray()), Is.EqualTo("05"), "the wire says withdrawn");
        }

        [Test]
        public void ANoFromThePlayerClosesBothSides([Values("", "0", "2", "5")] string reason)
        {
            var p = new Players(_dir);
            p.Invite();
            p.Say(7, "blitz:decline(" + Id_ + (reason == "" ? "" : ", " + reason) + ")");
            Assert.That(p[7].Phase, Is.EqualTo("nil"), "a no counts at once");
            p.Frame();
            Assert.That(p[9].Closed, Is.EqualTo((reason == "" ? "0" : reason) + " by 7 winner nil"));
            Assert.That(p[7].Say("blitz:decline(1)"), Does.StartWith("no: "));
            p.Agree(); // and they are free again
        }

        [TestCase("", "invite", 1, 0, 0, -1)]
        [TestCase("ID = 0", "no match has this id", 1, 0, 0, 4)]
        [TestCase("room.mode = 1", "a room of shared battles", 1, 0, 0, 4)]
        [TestCase("room.mode = 2 blitz.blitz_off = true", "the room comes before the switch", 1, 0, 0, 4)]
        [TestCase("room.members[9].spectator = true", "one who watches", 1, 0, 0, 4)]
        [TestCase("room.members[7].spectator = true", "we watch", 1, 0, 0, 4)]
        [TestCase("", "another version", 2, 0, 0, 6)]
        [TestCase("", "another mode", 1, 1, 0, 4)]
        [TestCase("", "a flag of later", 1, 0, 1, 4)]
        [TestCase("blitz.blitz_off = true", "she takes none", 1, 0, 0, 0)]
        [TestCase("blitz.blitz_off = true BUSY = true", "she takes none, and why is hers", 1, 0, 0, 0)]
        [TestCase("BUSY = true", "a battle", 1, 0, 0, 2)]
        public void AnInviteIsAskedOrDeclined(string state, string what, int version, int mode, int flags, int reason)
        {
            var p = new Players(_dir);
            p[7].Do(state);
            uint id = state == "ID = 0" ? 0u : 0x00090005;
            p[7].Give(9, Invite(id, 7, (byte)version, (byte)mode, (byte)flags));
            p[7].Frame();
            p[7].Frame();
            var sent = p[7].Sent();
            Assert.That(p[7].Phase, Is.EqualTo(reason < 0 ? "asked" : "nil"), what);
            Assert.That(sent.Select(Hex), Is.EqualTo(reason < 0 ? new string[0] : new[] { Hex(Decline(id, (byte)reason)) }), what);
            if (reason >= 0) Assert.That(p[7].Events, Is.EqualTo(""), "no card opens");
        }

        [Test]
        public void AnInviteForAnotherOrOutOfNowhereIsNotOurs()
        {
            var p = new Players(_dir, more: 1);
            p[7].Give(9, Invite(0x00090005, 20)); // for another
            p[7].Give(33, Invite(0x00210005, 7)); // nobody in this room
            p[7].Give(20, Invite(0x00090006, 7)); // under another player's number
            p[7].Give(7, Invite(0x00070006, 7)); // of our own
            for (int i = 0; i < 5; i++) p[7].Frame();
            Assert.That((p[7].Phase, p[7].Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [TestCase("CAPS[7] = nil", "a player whose Pose is not in yet")]
        [TestCase("CAPS[7] = 0x40", "one without blitzball")]
        [TestCase("CAPS[7] = 0x02", "the switch without the capability")]
        [TestCase("CAPS[7] = 0x03", "one who takes none")]
        [TestCase("room.mode = 1", "a room of shared battles")]
        [TestCase("BUSY = true", "a battle of ours")]
        [TestCase("room.members[7].spectator = true", "one who watches")]
        [TestCase("room.members[9].spectator = true", "we watch")]
        [TestCase("room.members[7].gone = true", "a lost link")]
        [TestCase("REFUSE = true", "the link takes nothing")]
        [TestCase("room.replaying = true", "still joining")]
        [TestCase("room:clear()", "no room")]
        [TestCase("deps.blitz_supported = false", "a game that can't hold a tick")]
        [TestCase("deps.blitz_supported = nil", "a game that does not say")]
        public void NoInviteGoesOutTo(string state, string what)
        {
            var p = new Players(_dir);
            p[9].Do(state);
            Assert.That(p[9].Say("blitz:invite(7)"), Does.StartWith("no: "), what);
            Assert.That((p[9].Say("blitz:invite(9)"), p[9].Say("blitz:invite(33)")).ToString(), Does.Match(@"^\(no: .*, no: .*\)$"), "ourselves, and nobody");
            Assert.That((p[9].Phase, p[9].Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [Test]
        public void UntilTheGameCanHoldATickNothingIsClaimedReadOrAnswered([Values("false", "nil", "1")] string supported)
        {
            var p = new Players(_dir);
            Assert.That(p[7].Say("blitz:caps2()"), Is.EqualTo("1"));
            p[7].Do("blitz.blitz_off = true");
            Assert.That(p[7].Say("blitz:caps2()"), Is.EqualTo("3"));
            p[7].Do("deps.blitz_supported = " + supported);
            Assert.That(p[7].Say("blitz:caps2()"), Is.EqualTo("0"), "neither bit");
            p[7].Do("blitz.blitz_off = false");
            p[7].Give(9, Invite(0x00090005, 7));
            for (int i = 0; i < 3; i++) p[7].Frame();
            Assert.That((p[7].Phase, p[7].Sent().Count, p[7].Events), Is.EqualTo(("nil", 0, "")));
            p[7].Do("deps.blitz_supported = true");
            for (int i = 0; i < 3; i++) p[7].Frame();
            Assert.That(p[7].Phase, Is.EqualTo("nil"), "what came before was not kept");
        }

        private static readonly string[] Everywhere = { "asked", "preview", "armed", "loading", "seeded", "playing", "held", "held b" };

        /// <summary>Whatever ends a match, neither game stands still after it.</summary>
        [Test]
        public void NoEndLeavesAGameHeld([ValueSource(nameof(Everywhere))] string phase,
            [Values("they leave", "we leave", "room gone", "another room", "silence", "support lost", "back out", "End", "Decline")] string how)
        {
            var p = new Players(_dir);
            p.To(phase);
            uint id = p.MatchId;
            var she = p[7];
            bool fight = phase.StartsWith("held") || phase == "playing";
            switch (how)
            {
                case "they leave": she.Do("room:take{ type = 'MemberLeft', id = 9, reason = 1 }"); break;
                case "we leave": she.Do("blitz:leave()"); break;
                case "room gone": she.Do("room:lost('gone')"); break;
                // even when nobody tells it: the room is another one now, and he is not in it
                case "another room": she.Do("room.on = function() end room:take{ type = 'RoomJoined', code = 'XYZW', name = '', mode = 4, max_players = 8, host = 7, you = 7, settings = '{}', members = { { id = 7, name = 'P7' } } }"); break;
                case "silence": for (int i = 0; i < 30; i++) { she.Do("NOW = NOW + 10000"); she.Frame(); } break;
                case "support lost": she.Do("deps.blitz_supported = false"); break;
                case "back out":
                    Assert.That(she.Say(fight ? "blitz:forfeit()" : "blitz:decline(" + id + ")"), Is.EqualTo("true"));
                    Assert.That((she.Say("GAME.hold"), she.Phase), Is.EqualTo(("nil", fight ? "playing" : "nil")), "let go at once");
                    if (fight) she.Give(7, she.Sent().Last(m => m[0] == 10));
                    break;
                case "End": she.Give(9, End(id, 0, 0, 1)); break;
                case "Decline": she.Give(9, Decline(id, 5)); break;
            }
            she.Frame();
            she.Frame();
            if (how == "End" && (phase == "asked" || phase == "preview"))
            {
                Assert.That(she.Phase, Is.Not.EqualTo("nil"), "not a word for this phase");
                return;
            }
            Assert.That((she.Phase, she.Frozen), Is.EqualTo(("nil", "false")));
            Assert.That(she.Say("GAME.hold"), Is.EqualTo("nil"), "no hold is left for later either");
            // the game that was let go really runs
            if (phase != "asked" && phase != "preview" && phase != "armed" && phase != "loading")
            {
                she.Do("PLAN = {} AT = GAME.tick");
                she.Frame();
                Assert.That(she.Say("GAME.tick > AT"), Is.EqualTo("true"));
            }
            // and a decision it still comes to holds nothing: nobody would answer
            she.Do("GAME.hold = 5 blitz:on_decision(ROW(1, 257, 3, 0))");
            Assert.That(she.Say("GAME.hold"), Is.EqualTo("nil"));
        }

        [Test]
        public void AnOpponentWhoLeavesInAHoldLosesAndTheGameRunsOnTheSameMoment()
        {
            var p = new Players(_dir);
            p.To("held");
            p[7].Do("room:take{ type = 'MemberLeft', id = 9, reason = 1 }");
            Assert.That((p[7].Frozen, p[7].Closed), Is.EqualTo(("false", "2 by 9 winner 7")), "with no frame in between");
        }

        [Test]
        public void AReleaseTheGameDidNotTakeIsAskedForAgain([Values("a decision", "the end")] string when)
        {
            var p = new Players(_dir);
            p.To("held");
            var she = p[7];
            she.Do("STUCK = true");
            if (when == "a decision") she.Give(9, Decide(p.MatchId, 20, (2, 258, 2))); else she.Give(9, End(p.MatchId, 0, 0, 1));
            for (int i = 0; i < 3; i++) she.Frame();
            Assert.That(she.Frozen, Is.EqualTo("true"));
            she.Do("STUCK = false");
            she.Frame();
            Assert.That((she.Frozen, she.Phase), Is.EqualTo(("false", when == "a decision" ? "playing" : "nil")));
        }

        [Test]
        public void ABackOutThatCrossesTheGoEndsItForBoth()
        {
            var p = new Players(_dir);
            p.To("held"); // the Go is out, and his no came right behind it
            p[7].Give(9, Decline(p.MatchId, 5));
            p[7].Frame();
            Assert.That((p[7].Phase, p[7].Frozen, p[7].Closed), Is.EqualTo(("nil", "false", "5 by 9 winner nil")));
        }

        [Test]
        public void NobodyIsHeldLongerThanThirtySecondsByAPlayerWhoOnlyTalks()
        {
            // he sends a hash now and then, so he is not silent, but never his decision
            var p = new Players(_dir);
            p.To("held");
            uint id = p.MatchId;
            p[9].Do("TICK = false");
            p.Kinds();
            p[7].Give(9, HashOf(id, 9000, 1)); // his game is there
            p.Frame(1);
            for (int i = 1; i < 30; i++) { p[7].Give(9, HashOf(id, 9000 + (uint)i, 1)); p.Frame(1000); }
            Assert.That((p[7].Phase, p[7].Frozen), Is.EqualTo(("playing", "true")));
            p[7].Give(9, HashOf(id, 9999, 1));
            p.Frame(1000);
            Assert.That((p[7].Phase, p[7].Frozen, p[7].Closed, p.Kinds()), Is.EqualTo(("nil", "false", "2 by 7 winner 7", "7:10")));
        }

        [Test]
        public void AnOpponentWhoseGameIsSlowIsWaitedForButNotForEver()
        {
            // she stands at tick 200, his decision, and he is still on his way there: his hashes say so
            var p = new Players(_dir);
            p.Play("PLAN = { [200] = ROW(2, 258, 3, 1) }");
            uint id = p.MatchId;
            var she = p[7];
            p[9].Do("TICK, SPEED = false, 0");
            she.Do("SPEED = 200");
            she.Frame();
            she.Frame();
            Assert.That(she.Frozen, Is.EqualTo("true"));
            void Second(uint tick) { she.Give(9, HashOf(id, tick, 1)); she.Do("NOW = NOW + 1000"); she.Frame(); }
            for (uint i = 1; i <= 45; i++) Second(i);
            Assert.That((she.Phase, she.Frozen), Is.EqualTo(("playing", "true")), "he is slow, not gone");
            Second(200); // now he is there, and has his time from now
            for (uint i = 1; i <= 25; i++) Second(200 + i);
            Assert.That(she.Phase, Is.EqualTo("playing"));
            she.Give(9, Decide(id, 200, (2, 258, 0)));
            she.Frame();
            Assert.That((she.Phase, she.Say("WROTE")), Is.EqualTo(("playing", "2:258=0")));
            // and who never comes there is not waited for without end
            she.Do("PLAN = { [400] = ROW(2, 258, 3, 1) }");
            she.Frame();
            Assert.That(she.Frozen, Is.EqualTo("true"));
            int seconds = 0;
            while (she.Phase == "playing" && seconds < 500) { Second((uint)(230 + seconds)); seconds++; }
            Assert.That((seconds, she.Frozen, she.Closed), Is.EqualTo((90, "false", "2 by 7 winner 7")));
        }

        [Test]
        public void TwoWhoInviteEachOtherAtOnceAreBothFreeAgain()
        {
            var p = new Players(_dir);
            foreach (var c in p.All) Assert.That(c.Say("blitz:invite(" + (16 - c.Me) + ")"), Does.Match("^[0-9]+$"));
            p.Carry();
            p.Frames(4);
            Assert.That((p[7].Closed, p[9].Closed, p.Kinds()), Is.EqualTo(("2 by 9 winner nil", "2 by 7 winner nil", "7:1 9:1 7:3 9:3")), "both were busy asking");
            p.Agree();
        }

        [Test]
        public void APlayerWhoFallsSilentLosesAfterThirtySeconds()
        {
            var p = new Players(_dir);
            p.To("playing");
            uint id = p.MatchId;
            p[7].Do("NOW = NOW + 1000");
            p.All[1].Do("TICK = false");
            double quiet = 0;
            while (p[7].Phase == "playing" && quiet < 60000) { p.Frame(500); quiet += 500; }
            Assert.That(quiet, Is.InRange(29000, 31500));
            Assert.That((p[7].Closed, Hex(p.Log.Last().Payload)), Is.EqualTo(("2 by 7 winner 7", Hex(End(id, 0, 0, 2)))));
        }

        [Test]
        public void AfterTwentySecondsTheGamesOwnPickIsSent()
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [20] = ROW(2, 258, 3, 1), [25] = AI(10, 2, 1, 0, 8), [28] = AI(10, 0, 0, 2, 0) }");
            p.Frames(12);
            uint id = p.MatchId;
            p.Kinds();
            p.Frame(19500);
            Assert.That(p.Kinds(), Is.EqualTo(""));
            p.Frame(500);
            Assert.That(Hex(p.Log.Last(l => l.Payload[0] == 7).Payload), Is.EqualTo(Hex(Decide(id, 20, (2, 258, 1)))), "the window's cursor");
            p.Frames(6);
            p.Frame(20000);
            Assert.That(Hex(p.Log.Last(l => l.Payload[0] == 7).Payload), Is.EqualTo(Hex(Decide(id, 25, (1, 257, 1), (2, 258, 0), (3, 202, 8)))), "the AI's own values");
            p.Frames(6);
            p.Frame(20000);
            Assert.That(Hex(p.Log.Last(l => l.Payload[0] == 7).Payload), Is.EqualTo(Hex(Decide(id, 28, (1, 257, 0), (2, 258, 2), (3, 202, 0)))), "a dribble too, with the AI's own Pass to");
            p.Frames(6);
            p.Phase("playing");
            p.Both("FROZEN()", "false");
        }

        [TestCase("AI(10, 1, 3, 9, 77)", "7", "")]
        [TestCase("ROW(2, 258, 3, 200000)", "9", "2:258=200000")]
        public void AnOddPickOfTheGamesOwnIsLeftToTheGame(string decision, string owner, string wrote)
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [20] = " + decision + " }");
            p.Frames(12);
            uint id = p.MatchId;
            p.Kinds();
            p.Frame(20000);
            Assert.That(Hex(p.Log.Single(l => l.Payload[0] == 7).Payload), Is.EqualTo(Hex(owner == "9" ? Decide(id, 20, (2, 258, -1))
                : Decide(id, 20, (1, 257, -1), (2, 258, -1), (3, 202, -1)))), "-1 is legal nowhere, and team B's Decide has its three entries");
            Assert.That(p.Kinds(), Is.EqualTo(owner + ":7"), "it is said all the same: both must go on at once");
            p.Frames(6);
            p.Both("FROZEN()", "false");
            p.Both("WROTE", wrote);
            p.Phase("playing");
        }

        [Test]
        public void ADecisionTheLinkNeverTakesIsGivenUpInTime()
        {
            var p = new Players(_dir);
            p.To("held");
            p[9].Do("REFUSE = true");
            Assert.That(p[9].Say("blitz:decide(20, { [2] = 0 })"), Is.EqualTo("no: too fast"));
            p.Frame(20000);
            Assert.That(p[9].Frozen, Is.EqualTo("true"));
            p.Frame(10000);
            Assert.That((p[9].Phase, p[9].Frozen, p[9].Say("blitz:decide(20, { [2] = 0 })")), Is.EqualTo(("playing", "false", "no: That moment is over.")), "given up, and let go");
            p.Frame();
            foreach (var c in p.All) Assert.That((c.Phase, c.Frozen, c.Closed), Is.EqualTo(("nil", "false", "2 by 7 winner 7")), "she has waited for him as long, and her word came first");
        }

        [Test]
        public void ATickIsDecidedOnceByItsOwner()
        {
            var p = new Players(_dir, more: 1);
            p.To("held");
            uint id = p.MatchId;
            var she = p[7];
            // none of these is the decision: another match, a third player, the other team's owner, another tick, site or variable
            she.Give(9, Decide(id + 1, 20, (2, 258, 2)));
            she.Give(20, Decide(id, 20, (2, 258, 2)));
            she.Give(7, Decide(id, 20, (2, 258, 2)));
            she.Give(9, Decide(id, 19, (2, 258, 2)));
            she.Give(9, Decide(id, 20, (1, 258, 2)));
            she.Give(9, Decide(id, 20, (2, 257, 2)));
            she.Give(9, Decide(id, 20, (2, 258, 2), (2, 258, 1)));
            for (int i = 0; i < 3; i++) she.Frame();
            Assert.That((she.Frozen, she.Say("WROTE")), Is.EqualTo(("true", "")));
            she.Give(9, Decide(id, 20, (2, 258, 2)));
            she.Give(9, Decide(id, 20, (2, 258, 0))); // and again, with another value
            she.Frame();
            Assert.That((she.Frozen, she.Say("WROTE")), Is.EqualTo(("false", "2:258=2")));
            she.Give(9, Decide(id, 20, (2, 258, 0)));
            she.Frame();
            Assert.That(she.Say("WROTE"), Is.EqualTo("2:258=2"), "a tick that ran is not decided again");
        }

        [Test]
        public void ADecisionAheadOfOurHoldWaitsForIt()
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [200] = ROW(2, 258, 3, 1) }");
            uint id = p.MatchId;
            var she = p[7];
            she.Give(7, Decide(id, 200, (2, 258, 1))); // in her own name: not hers to say, and no reason to lose his
            she.Give(9, Decide(id, 200, (2, 258, 2)));
            she.Give(9, Decide(id, 200, (2, 258, 0))); // the first counts
            she.Frame();
            for (uint t = 300; t < 340; t++) { she.Give(9, Decide(id, t, (2, 258, 0))); if (t % 4 == 0) she.Frame(); } // he may not fill us up
            Assert.That(she.Say("(function() local n = 0 for _ in pairs(blitz.match.early) do n = n + 1 end return n end)()"), Is.EqualTo("8"));
            she.Do("SPEED = 200");
            she.Frame();
            Assert.That((she.Say("WROTE"), she.Say("GAME.tick >= 200"), she.Frozen), Is.EqualTo(("2:258=2", "true", "false")), "no frame lost");
        }

        [TestCase("(2, 258, 3)", "ROW", "2:258=1", "a row the window does not have")]
        [TestCase("(2, 258, -1)", "ROW", "2:258=1", "no row")]
        [TestCase("(1, 257, 3) (2, 258, 0) (3, 202, 8)", "AI", "", "more than he met")]
        [TestCase("(1, 257, 0) (2, 258, 0) (3, 202, 10)", "AI", "", "a pass to the holder")]
        [TestCase("(2, 258, 1) (3, 202, 9)", "AI", "", "a shot at a player")]
        [TestCase("(1, 257, 1) (2, 258, 2)", "AI", "", "a dribble past not all")]
        [TestCase("(2, 258, 7)", "AI", "", "no such action")]
        [TestCase("(1, 257, 2) (2, 258, 2) (6, 213, 1)", "AI", "1:257=2 2:258=2 6:213=1", "a dribble past all")]
        [TestCase("(1, 257, 2) (2, 258, 2) (3, 202, 9)", "AI", "1:257=2 2:258=2 3:202=8", "a dribble passes to nobody: the AI's own stays")]
        [TestCase("(1, 257, 0) (2, 258, 1) (3, 202, 100) (4, 207, 4)", "AI", "1:257=0 2:258=1 3:202=100", "a tech he has not")]
        [TestCase("(1, 257, 0) (2, 258, 1) (3, 202, 100) (5, 210, 1)", "AI", "1:257=0 2:258=1 3:202=100", "a pass tech for a shot")]
        public void AnIllegalValueLeavesTheGamesOwnOnEveryGameAlike(string choices, string kind, string wrote, string what)
        {
            var p = new Players(_dir);
            p.To(kind == "ROW" ? "held" : "held b");
            uint owner = kind == "ROW" ? 9u : 7u;
            var list = choices.Split(new[] { ") (" }, StringSplitOptions.None).Select(c => c.Trim('(', ')').Split(',').Select(int.Parse).ToArray()).Select(c => (c[0], c[1], c[2])).ToArray();
            byte[] m = Decide(p.MatchId, 20, list);
            p[owner].Do("blitz.match.hold.sent = true"); // as if its card had let it
            foreach (var c in p.All) c.Give(owner, m);
            p.Frame();
            p.Both("WROTE", wrote, what);
            p.Both("FROZEN()", "false", what);
            p.Frames(20);
            foreach (var c in p.All) Assert.That(c.Events, Does.Not.Contain("out_of_step"));
        }

        [Test]
        public void ASplitIsSaidOnceAndTheMatchGoesOn()
        {
            var p = new Players(_dir);
            p.Arm();
            foreach (var c in p.All) c.Do("FULL = 600");
            p[7].Do("SPLIT = 100"); // her game goes another way at tick 100
            p.Frame(3000);
            p.Frames(300);
            foreach (var c in p.All)
            {
                Assert.That(c.Events.Split(' ').Count(e => e == "out_of_step"), Is.EqualTo(1), "player " + c.Me);
                Assert.That((c.Phase, c.Closed), Is.EqualTo(("nil", "0 by 9 winner 9 3-1")), "the challenger's result counts");
                Assert.That(c.Say("CLOSED.split"), Is.EqualTo("120"), "the first hash after it");
            }
        }

        [Test]
        public void FullTimeIsTheChallengersToSay()
        {
            var p = new Players(_dir);
            p.To("playing");
            uint id = p.MatchId;
            p[9].Give(7, End(id, 0, 200, 0)); // she says she won
            p[9].Frame();
            Assert.That(p[9].Phase, Is.EqualTo("playing"));
            // she saw it herself, and he fell silent: her card shows what she saw
            p[9].Do("TICK = false");
            p.Frame(); // what he sent before
            p[7].Do("blitz:on_full_time(2, 2)");
            Assert.That(p[7].Phase, Is.EqualTo("playing"));
            p.Frame(29000);
            Assert.That(p[7].Phase, Is.EqualTo("playing"));
            p.Frame(1500);
            Assert.That((p[7].Phase, p[7].Closed), Is.EqualTo(("nil", "0 by 7 winner nil 2-2")));
        }

        [Test]
        public void AGameThatCannotLoadHoldOrMakeAStartCallsItOff([Values("NO_LOAD = true", "NO_HOLD = true", "NO_START = false", "SAVE = SAVE:sub(2)", "SEED = 'x'")] string fault)
        {
            var p = new Players(_dir);
            p.Arm();
            p[9].Do(fault);
            p.Frame(3000);
            p.Frames(8);
            foreach (var c in p.All) Assert.That((c.Phase, c.Say("GAME.hold"), c.Say("CLOSED.winner")), Is.EqualTo(("nil", "nil", "nil")), fault);
            Assert.That(p[7].Closed, Does.Contain("by 9"));
        }

        [Test]
        public void AStartThatIsNotWhatWasAgreedIsNotLoaded([Values("team", "event", "source", "another match", "Movement", "broken", "too long", "hollow", "hollow and long", "from her")] string what)
        {
            var p = new Players(_dir);
            p.Arm(); // she picked team 3
            uint id = p.MatchId;
            byte[] bad = Save();
            bad[Movement] = 1;
            byte[] m = what switch
            {
                "another match" => Start(id + 1, Deflate(Save())), "team" => Start(id, Deflate(Save()), team: 2), "event" => Start(id, Deflate(Save()), ev: 1), "source" => Start(id, Deflate(Save()), source: 1),
                "Movement" => Start(id, Deflate(bad)), "broken" => Start(id, Deflate(Save()).Skip(1).ToArray()), "too long" => Start(id, new byte[MostPacked]),
                "hollow" => Start(id, Hollow(0x2800)), "hollow and long" => Start(id, Hollow(MostPacked)), _ => Start(id, Deflate(Save())),
            };
            p[7].Give(what == "from her" ? 7u : 9u, m);
            for (int i = 0; i < 8; i++) p[7].Frame();
            Assert.That(p[7].Say("LOADS"), Is.EqualTo("0"));
            if (what == "from her") { Assert.That(p[7].Phase, Is.EqualTo("armed")); return; }
            Assert.That((p[7].Phase, p[7].Say("CLOSED.by"), p[7].Say("CLOSED.winner")), Is.EqualTo(("nil", "7", "nil")));
            Assert.That(p[7].Sent().Single()[0], Is.EqualTo(3).Or.EqualTo(10), "he hears of it");
            Assert.That(p[7].Most, Is.LessThan(13000), "far from the 20,000 at which the frame's clock may stop the mod");
        }

        [Test]
        public void EveryWaitBeforeTheMatchHasAnEnd([Values("preview", "armed", "loading", "seeded")] string phase)
        {
            var p = new Players(_dir);
            p.To(phase);
            foreach (var c in p.All) c.Do("NO_START = nil make = deps.make_start deps.make_start = function() end"); // his menus never end
            double limit = phase == "preview" ? 30000 : phase == "armed" ? 263000 : 60000, waited = 0;
            while (p[7].Phase != "nil" && waited < 400000) { p.Frame(1000); waited += 1000; }
            Assert.That(waited, Is.InRange(limit - 1500, limit + 1500));
            p.Frame();
            Assert.That((p[9].Phase, p[7].Say("GAME.hold"), p[9].Say("GAME.hold")), Is.EqualTo(("nil", "nil", "nil")));
        }

        /// <summary>What he sends must never cost her her own words, which come back to her among his.</summary>
        [Test]
        public void AnOpponentCannotDrownOurOwnDecision([Values("decisions", "aims", "ends of another", "noise")] string flood)
        {
            var p = new Players(_dir);
            p.To("held b");
            uint id = p.MatchId;
            for (int i = 0; i < 100; i++)
                p[7].Give(9, flood == "decisions" ? Decide(id, 20, (1, 257, 1)) : flood == "aims" ? Aim(id, 20, (1, 1)) : flood == "noise" ? Ready(id) : End(id, 9, 9, 0).Take(7).ToArray());
            p.Say(7, "blitz:decide(20, { [1] = 2, [2] = 0, [3] = 9 })");
            p[7].Frame();
            Assert.That((p[7].Frozen, p[7].Say("WROTE")), Is.EqualTo(("false", "1:257=2 2:258=0 3:202=9")));
        }

        [Test]
        public void AStartInOurNameThatWeNeverSentIsNotLoaded()
        {
            var p = new Players(_dir);
            p.Arm();
            p[9].Give(9, Start(p.MatchId, Deflate(Save())));
            for (int i = 0; i < 4; i++) p[9].Frame();
            Assert.That((p[9].Phase, p[9].Say("LOADS")), Is.EqualTo(("armed", "0")));
        }

        [Test]
        public void EverythingAfterAStallInOneFrameIsReadInItsOrder()
        {
            // her link stood still from the preview on: Confirm, Start and Ready come at once, and later thirty hashes and a decision
            var p = new Players(_dir);
            p.Agree();
            uint id = p.MatchId;
            p.Say(7, "blitz:confirm(" + id + ")");
            p.Frame();
            var she = p[7];
            foreach (byte[] m in new[] { Confirm(id), Start(id, Deflate(Save())), Ready(id) }) she.Give(9, m);
            for (int i = 0; i < 12; i++) she.Frame();
            var sent = she.Sent();
            Assert.That(sent.Select(m => m[0]), Is.EqualTo(new byte[] { 5 }));
            she.Give(7, sent[0]);
            she.Give(9, Go(id));
            she.Do("PLAN = { [200] = ROW(2, 258, 3, 1) }");
            for (uint t = 1; t <= 30; t++) she.Give(9, HashOf(id, 30 * t, t));
            she.Give(9, Decide(id, 200, (2, 258, 2)));
            for (int i = 0; i < 100; i++) she.Frame();
            Assert.That((she.Phase, she.Say("WROTE"), she.Frozen), Is.EqualTo(("playing", "2:258=2", "false")));
        }

        // ---- what small breaks of the library got past ------------------------------------------------------------------

        [Test]
        public void HeCannotDecideHerTickInAdvance()
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [200] = AI(10, 2, 0, 0, 8) }");
            uint id = p.MatchId;
            var she = p[7];
            she.Give(9, Decide(id, 200, (1, 257, 1), (2, 258, 0), (3, 202, 9)));
            // nor can anybody in her own name, before she has decided
            she.Frame();
            she.Do("SPEED = 200");
            she.Frame();
            she.Give(7, Decide(id, 200, (1, 257, 1), (2, 258, 0), (3, 202, 9)));
            she.Frame();
            Assert.That((she.Frozen, she.Say("WROTE"), she.Say("blitz.match.hold.mine")), Is.EqualTo(("true", "", "true")));
        }

        [Test]
        public void DecisionsForTicksThatAreOverTakeNoRoom()
        {
            var p = new Players(_dir);
            p.To("held"); // at 20
            uint id = p.MatchId;
            var she = p[7];
            const string kept = "blitz.match.waiting";
            for (uint t = 1; t < 9; t++) { she.Give(9, Decide(id, t, (2, 258, 0))); if (t % 4 == 0) she.Frame(); }
            Assert.That(she.Say(kept), Is.EqualTo("0"), "behind the hold");
            she.Give(9, Decide(id, 20, (2, 258, 0)));
            she.Frame();
            for (uint t = 1; t < 9; t++) { she.Give(9, Decide(id, t + 10, (2, 258, 0))); if (t % 4 == 0) she.Frame(); }
            Assert.That(she.Say(kept), Is.EqualTo("0"), "decided");
            she.Do("PLAN = { [500] = ROW(2, 258, 3, 1) }");
            she.Give(9, Decide(id, 400, (2, 258, 0)));
            she.Give(9, Decide(id, 600, (2, 258, 0)));
            she.Frame();
            Assert.That(she.Say(kept), Is.EqualTo("2"));
            she.Do("SPEED = 500");
            she.Frame();
            Assert.That((she.Frozen, she.Say(kept)), Is.EqualTo(("true", "1")), "400 never came to be one");
        }

        [Test]
        public void OnlyTheChallengersGoAfterBothReadiesStartsTheMatch()
        {
            var p = new Players(_dir);
            p.Arm();
            uint id = p.MatchId;
            var she = p[7];
            she.Do("LOADING = 1");
            she.Give(9, Ready(id)); // before there is a Start to be ready with
            she.Give(9, Go(id));
            she.Frame();
            she.Give(9, Start(id, Deflate(Save())));
            for (int i = 0; i < 6; i++) she.Frame();
            Assert.That((she.Phase, she.Say("blitz.match.seeded")), Is.EqualTo(("loading", "true")));
            she.Give(7, she.Sent().Last());
            she.Give(9, Go(id));
            she.Give(9, End(id, 5, 0, 0)); // full time of a match that never began
            she.Frame();
            Assert.That(she.Phase, Is.EqualTo("loading"), "he is not ready");
            she.Give(9, Ready(id));
            she.Give(7, Go(id));
            she.Frame();
            Assert.That((she.Phase, she.Say("GAME.hold")), Is.EqualTo(("loading", "0")), "it is his to say");
            she.Do("TICK = false blitz:on_full_time(9, 9)");
            she.Give(9, Go(id));
            she.Frame();
            Assert.That((she.Phase, she.Say("GAME.hold"), she.Say("blitz.match.full")), Is.EqualTo(("playing", "nil", "nil")), "and lets go at once");
        }

        [Test]
        public void TheFirstStartCounts()
        {
            var p = new Players(_dir);
            p.Arm();
            uint id = p.MatchId;
            p[7].Give(9, Start(id, Deflate(Save())));
            p[7].Give(9, Start(id, Deflate(Save()), team: 1));
            for (int i = 0; i < 6; i++) p[7].Frame();
            Assert.That(p[7].Say("LOADS"), Is.EqualTo("1"));
        }

        [TestCase(2, 3, 6)]
        [TestCase(1, 5, 4)]
        public void AnAcceptWeCannotPlayIsANo(int version, int team, int reason)
        {
            var p = new Players(_dir);
            p.Invite();
            p[9].Give(7, Accept(p.MatchId, (byte)version, (byte)team));
            p[9].Frame();
            Assert.That((p[9].Phase, Hex(p[9].Sent().Last().Skip(5).ToArray())), Is.EqualTo(("nil", "0" + reason)));
        }

        [Test]
        public void AYesIsForTheTermsThePlayerSaw()
        {
            var p = new Players(_dir);
            var she = p[7];
            she.Give(9, Invite(0x00090005, 7));
            she.Frame();
            Assert.That(she.Phase, Is.EqualTo("asked"));
            she.Give(9, Decline(0x00090005, 5));
            she.Give(9, Invite(0x00090005, 7, levels: new byte[] { 99, 1, 1, 1, 1, 1 }));
            she.Frame();
            Assert.That((she.Phase, she.Say("blitz:accept(0x90005)")), Is.EqualTo(("nil", "no: That match is over.")));
            // and one taken back before it was looked at is never asked
            she.Give(9, Invite(0x00090006, 7));
            she.Give(9, Decline(0x00090006, 5));
            she.Frame();
            she.Frame();
            Assert.That((she.Phase, she.Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [Test]
        public void AYesInTheLastMomentIsGivenItsWayBack()
        {
            var p = new Players(_dir);
            p.Invite();
            uint id = p.MatchId;
            p[7].Do("NOW = NOW + 19990");
            Assert.That(p[7].Say("blitz:accept(" + id + ")"), Is.EqualTo("true"));
            p[7].Do("NOW = NOW + 1000");
            p[7].Frame();
            Assert.That(p[7].Phase, Is.EqualTo("asked"));
            p[7].Do("NOW = NOW + 9010");
            p[7].Frame();
            Assert.That(p[7].Phase, Is.EqualTo("nil"));
        }

        [Test]
        public void WhoAsksWithoutEndIsHeldInOnePlaceAndToldNoNowAndThen()
        {
            var p = new Players(_dir);
            p[7].Do("blitz.blitz_off = true");
            for (uint i = 0; i < 100; i++)
            {
                p[7].Give(9, Invite(0x00090001 + 2 * i, 7));
                p[7].Give(9, Invite(0x00090002 + 2 * i, 7));
                p[7].Do("NOW = NOW + 16");
                p[7].Frame();
                Assert.That(p[7].Say("#blitz.line"), Is.EqualTo("0"));
            }
            Assert.That(p[7].Sent().Count, Is.InRange(2, 4), "in 1.6 s");
        }

        [Test]
        public void HashesNobodyComparesDoNotPileUp()
        {
            var p = new Players(_dir);
            p.To("playing");
            p[7].Do("SPEED = 0");
            for (uint i = 0; i < 200; i++) { p[7].Give(9, HashOf(p.MatchId, 1000 + 30 * i, i)); if (i % 5 == 4) p[7].Frame(); }
            Assert.That(p[7].Say("blitz.match.hashes.last - blitz.match.hashes.first + 1"), Is.EqualTo("64"));
            string last = p[7].Say("blitz.match.last_hash.theirs");
            p[7].Give(9, HashOf(p.MatchId, 60, 1));
            p[7].Frame();
            Assert.That(p[7].Say("blitz.match.last_hash.theirs"), Is.EqualTo(last), "an old one again says nothing of where he is");
        }

        [Test]
        public void TheOwnersOwnWaitBeginsAtOnce()
        {
            // her decision, a link that takes nothing, and he is far behind: she is not held for his sake
            var p = new Players(_dir);
            p.Play("PLAN = { [200] = AI(10, 2, 0, 0, 8) }");
            uint id = p.MatchId;
            var she = p[7];
            p[9].Do("TICK, SPEED = false, 0");
            she.Do("SPEED, REFUSE = 200, true");
            she.Frame();
            Assert.That(she.Frozen, Is.EqualTo("true"));
            int seconds = 0;
            while (she.Frozen == "true" && seconds < 200) { she.Give(9, HashOf(id, 90 + (uint)seconds, 1)); she.Do("NOW = NOW + 1000"); she.Frame(); seconds++; }
            Assert.That(seconds, Is.InRange(30, 32));
        }

        [Test]
        public void TheGamesOwnPickIsSaidOnce()
        {
            var p = new Players(_dir);
            p.To("held");
            p[9].Do("NOW = NOW + 20000");
            for (int i = 0; i < 5; i++) p[9].Frame();
            Assert.That(p[9].Sent().Count(m => m[0] == 7), Is.EqualTo(1));
        }

        [Test]
        public void ADecisionThatDoesNotGoTogetherIsNotSent()
        {
            var p = new Players(_dir);
            p.To("held b");
            foreach (string picks in new[] { "[2] = 0, [3] = 8, [4] = 1", "[2] = 1, [3] = 100, [4] = 9", "[1] = 2, [2] = 2, [3] = 9", "[7] = 1", "[1] = 0.5", "[2] = 1", "[1] = 3" })
                Assert.That(p[7].Say("blitz:decide(20, { " + picks + " })"), Does.StartWith("no: "), picks);
            Assert.That(p[7].Sent().Count, Is.EqualTo(0));
            Assert.That(p[7].Say("blitz:decide(19, { [2] = 0 })"), Does.StartWith("no: "), "another moment");
        }

        [Test]
        public void AGameThatCannotHoldAtADecisionGivesUp()
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [40] = ROW(2, 258, 3, 1) }");
            p[7].Do("NO_HOLD = true");
            p.Frames(20);
            foreach (var c in p.All) Assert.That((c.Phase, c.Frozen, c.Closed), Is.EqualTo(("nil", "false", "1 by 7 winner 9")));
        }

        [Test]
        public void ALoadThatEndsAfterTheMatchDoesNotStandStill()
        {
            var p = new Players(_dir);
            p.To("loading");
            p.Say(7, "blitz:decline(" + Id_ + ")");
            p[7].Do("GAME.hold = 0 blitz:on_seeded()");
            Assert.That((p[7].Say("GAME.hold"), p[7].Sent().Count), Is.EqualTo(("nil", 0)));
        }

        [Test]
        public void ARoomThatTurnsToSharedBattlesCallsItOff([Values("asked", "preview", "armed")] string phase)
        {
            var p = new Players(_dir);
            p.To(phase);
            p[7].Do("room:take{ type = 'RoomUpdated', mode = 1, settings = '{}' }");
            p[7].Frame();
            Assert.That((p[7].Phase, Hex(p[7].Sent().Single().Skip(5).ToArray())), Is.EqualTo(("nil", "04")));
        }

        [Test]
        public void AnotherNumberInTheRoomIsAnotherPlayer()
        {
            var p = new Players(_dir);
            p.To("held");
            p[7].Do("room.on = function() end JOIN(8, 9, 4, { { id = 8, name = 'P8' }, { id = 9, name = 'P9' } })");
            p[7].Frame();
            Assert.That((p[7].Phase, p[7].Frozen), Is.EqualTo(("nil", "false")));
        }

        [Test]
        public void WhoLeavesTheRoomSaysSo([Values("asked", "preview", "armed", "loading", "playing", "held")] string phase)
        {
            var p = new Players(_dir);
            p.To(phase);
            uint id = p.MatchId;
            p[7].Sent();
            p[7].Do("blitz:leave()");
            Assert.That(Hex(p[7].Sent().Single()), Is.EqualTo(Hex(phase == "playing" || phase == "held" ? End(id, 0, 0, 1) : phase == "loading" ? End(id, 0, 0, 3) : Decline(id, 3))));
        }

        [Test]
        public void NobodyIsTakenOutOfABattleForAMatch()
        {
            var p = new Players(_dir);
            p.Arm();
            foreach (var c in p.All) c.Do("BUSY = true");
            p.Frame(3000);
            p.Frames(5);
            Assert.That((p[9].Say("MADE"), p.Log.Any(l => l.Payload[0] == 4)), Is.EqualTo(("nil", false)));
            p[9].Do("BUSY = false");
            p.Frames(10);
            Assert.That((p[9].Say("LOADS"), p[7].Say("LOADS"), p[7].Phase), Is.EqualTo(("1", "0", "armed")));
            p[7].Do("BUSY = false");
            p.Frames(10);
            p.Phase("playing");
        }

        [Test]
        public void PlayIsPressedOnceAndHerGameSaysNoFullTime()
        {
            var p = new Players(_dir);
            p.Agree();
            p.Say(7, "blitz:confirm(" + Id_ + ")");
            Assert.That(p[7].Say("blitz:confirm(" + Id_ + ")"), Is.EqualTo("no: You said yes."));
            p.Say(9, "blitz:confirm(" + Id_ + ")");
            p.Frame();
            p.Frame(3000);
            for (int i = 0; i < 30 && p[7].Phase != "playing"; i++) p.Frame();
            p.Log.Clear();
            p[7].Do("blitz:on_full_time(1, 0)");
            p.Frames(5);
            Assert.That(p.Log.Any(l => l.Payload[0] == 10), Is.False);
            p.Phase("playing");
        }

        // ---- review 1 ---------------------------------------------------------------------------------------------------

        /// <summary>The desktop mod refuses a Decide of team B's without Breakthrough, Action and Pass to, whatever it is about.</summary>
        [TestCase("AI(10, 2, 0, 0, 8)", "[1] = 1, [2] = 0, [3] = 9", "1:1 2:0 3:9", "a pass")]
        [TestCase("AI(10, 2, 0, 0, 8)", "[2] = 0, [3] = 12, [5] = 2", "1:0 2:0 3:12 5:2", "a pass with a tech")]
        [TestCase("AI(10, 2, 0, 0, 8)", "[2] = 1, [3] = 100", "1:0 2:1 3:100", "a shot")]
        [TestCase("AI(10, 2, 0, 0, 8)", "[1] = 2, [2] = 2", "1:2 2:2 3:8", "a dribble, with the AI's own Pass to")]
        [TestCase("AI(10, 2, 0, 0, 8)", "[1] = 2, [2] = 2, [3] = 8", "1:2 2:2 3:8", "the AI's own, picked")]
        [TestCase("AI(10, 2, 0, 0, 8)", "[1] = 2, [2] = 2, [6] = 1", "1:2 2:2 3:8 6:1", "a dribble with a tech")]
        [TestCase("AI(10, 2, 0, 0, 8)", "", "1:0 2:0 3:8", "twenty seconds, a pass")]
        [TestCase("AI(9, 1, 1, 1, 100)", "", "1:1 2:1 3:100", "twenty seconds, a shot")]
        [TestCase("AI(9, 1, 1, 2, 0)", "", "1:1 2:2 3:0", "twenty seconds, a dribble")]
        [TestCase("AI(9, 1, 1, 2, 200000)", "", "1:1 2:2 3:-1", "a Pass to that no message holds")]
        [TestCase("AI(9, 1, 3, 9, 77)", "", "1:-1 2:-1 3:-1", "twenty seconds, an odd pick")]
        public void EveryDecideOfTeamBHasItsThreeEntries(string decision, string picks, string sent, string what)
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [20] = " + decision + " }");
            p.Frames(12);
            uint id = p.MatchId;
            p.Log.Clear();
            if (picks == "") p.Frame(20000); else p.Say(7, "blitz:decide(20, { " + picks + " })");
            var var = new Dictionary<int, int> { [1] = 257, [2] = 258, [3] = 202, [4] = 207, [5] = 210, [6] = 213 };
            var choices = sent.Split(' ').Select(c => c.Split(':').Select(int.Parse).ToArray()).Select(c => (c[0], var[c[0]], c[1])).ToArray();
            Assert.That(Hex(p.Log.Single(l => l.Payload[0] == 7).Payload), Is.EqualTo(Hex(Decide(id, 20, choices))), what);
            p.Frames(30);
            p.Both("FROZEN()", "false", what);
            Assert.That(p[7].Say("WROTE"), Is.EqualTo(p[9].Say("WROTE")), what);
            foreach (var c in p.All) Assert.That(c.Events, Does.Not.Contain("out_of_step"), what);
        }

        [Test]
        public void AReleaseRefusedWithNobodyToDecideIsAskedForAgain([Values("on_decision(ROW(1, 257, 3, 0))", "on_seeded()")] string call, [Values("idle", "asked", "armed")] string phase)
        {
            var p = new Players(_dir);
            if (phase != "idle") p.To(phase);
            var she = p[7];
            she.Do("local let_go, once = deps.release_tick, true deps.release_tick = function() if once then once = false return false end return let_go() end");
            she.Do("GAME.hold = 5 blitz:" + call);
            Assert.That(she.Say("GAME.hold"), Is.EqualTo("5"));
            she.Frame();
            Assert.That((she.Say("GAME.hold"), she.Say("RELEASED")), Is.EqualTo(("nil", "1")));
            she.Frame();
            Assert.That(she.Say("RELEASED"), Is.EqualTo("1"), "and only until it is done");
        }

        /// <summary>A bystander is not read while a crowd holds the Start up, for a frame. It must not outlast that frame, nor the match.</summary>
        [Test]
        public void NobodyStaysUnreadAfterTheMatch([Values("he leaves", "another room", "at once in another room", "it goes on")] string how)
        {
            var p = new Players(_dir, more: 2);
            p.Arm();
            var she = p[7];
            for (uint i = 0; i < 3; i++) { she.Give(20, Invite((20u << 16) + i + 1, 40)); she.Frame(); } // a word a frame, for another player
            Assert.That(she.Say("blitz.deaf[20]"), Is.EqualTo("true"));
            const string rejoin = "room:lost('gone') JOIN(7, 7, 4, { { id = 7, name = 'P7' }, { id = 20, name = 'P20' } })";
            if (how != "at once in another room") she.Frame();
            if (how == "he leaves") she.Do("room:take{ type = 'MemberLeft', id = 9, reason = 1 }");
            else if (how != "it goes on") she.Do(rejoin);
            she.Sent();
            Assert.That(she.Say("blitz.deaf[20]"), Is.EqualTo("nil"));
            she.Give(20, Invite((20u << 16) + 100, 7));
            she.Frame();
            she.Frame();
            if (how == "it goes on") Assert.That((she.Phase, Hex(she.Sent().Single())), Is.EqualTo(("armed", Hex(Decline((20u << 16) + 100, 2)))));
            else Assert.That(she.Phase, Is.EqualTo("asked"));
        }

        [Test]
        public void WhatIsReplayedOpensNoCard([Values("the room", "the caller")] string who)
        {
            var p = new Players(_dir);
            var she = p[7];
            byte[] invite = Invite(0x00090005, 7);
            if (who == "the room") { she.Do("room.replaying = true"); she.Give(9, invite); }
            else she.Lua.Globals.Get("GIVE").Function.Call(DynValue.NewNumber(9), DynValue.NewString(FakeRelay.Text(invite)), DynValue.True);
            she.Frame();
            she.Do("room.replaying = false");
            for (int i = 0; i < 3; i++) she.Frame();
            Assert.That((she.Phase, she.Events, she.Sent().Count), Is.EqualTo(("nil", "", 0)));
            she.Give(9, invite);
            she.Frame();
            Assert.That(she.Phase, Is.EqualTo("asked"), "a live one does");
        }

        /// <summary>Once the Start is loaded the Go may be on its way, and behind it a desktop game reads no Decline: an End it does.</summary>
        [Test]
        public void ABackOutThatMayCrossTheGoIsAnEnd([Values(7u, 9u)] uint who, [Values("decline", "decline, a reason", "leave", "support lost", "shared battles")] string how)
        {
            var p = new Players(_dir);
            p.To("loading");
            uint id = p.MatchId;
            foreach (var c in p.All) c.Do("GAME.loading = 1");
            for (int i = 0; i < 20 && !p.Log.Any(l => l.Payload[0] == 6); i++) p.Frame(); // his Go is out, and has not come yet
            Assert.That((p[7].Phase, p[9].Phase), Is.EqualTo(("loading", "loading")));
            p[who].Do(how switch
            {
                "decline" => "blitz:decline(" + id + ")", "decline, a reason" => "blitz:decline(" + id + ", 5)", "leave" => "blitz:leave()",
                "support lost" => "deps.blitz_supported = false blitz:tick()", _ => "room:take{ type = 'RoomUpdated', mode = 1, settings = '{}' } blitz:tick()",
            });
            Assert.That((p[who].Phase, p[who].Say("GAME.hold"), p[who].Closed), Is.EqualTo(("nil", "nil", "3 by " + who + " winner nil")));
            Assert.That(p[who].Sent().Select(Hex), Is.EqualTo(new[] { Hex(End(id, 0, 0, 3)) }));
            var other = p[16 - who];
            other.Frame();
            Assert.That(other.Phase, Is.EqualTo("playing"), "the Go came first");
            other.Give(who, End(id, 0, 0, 3));
            other.Frame();
            Assert.That((other.Phase, other.Frozen, other.Closed), Is.EqualTo(("nil", "false", "3 by " + who + " winner nil")));
        }

        [Test]
        public void AForfeitBehindTheFullTimeChangesNothing([Values(7u, 9u)] uint who)
        {
            var p = new Players(_dir);
            p.To("playing");
            uint id = p.MatchId;
            p.Log.Clear();
            Assert.That(p[who].Say("blitz:forfeit()"), Is.EqualTo("true"));
            foreach (var c in p.All) c.Give(9, End(id, 1, 3, 0)); // the relay had his full time first: she won 3 to 1
            p.Carry();
            p.Frame();
            Assert.That(Hex(p.Log.First(l => l.Payload[0] == 10).Payload), Is.EqualTo(Hex(End(id, 0, 0, 1))));
            foreach (var c in p.All) Assert.That((c.Phase, c.Closed), Is.EqualTo(("nil", "0 by 9 winner 7 1-3")), "player " + c.Me);
        }

        [Test]
        public void TheFirstOfTwoForfeitsCounts()
        {
            var p = new Players(_dir);
            p.To("playing");
            foreach (var c in p.All) Assert.That(c.Say("blitz:forfeit()"), Is.EqualTo("true"));
            p.Carry(); // hers first
            p.Frame();
            foreach (var c in p.All) Assert.That((c.Phase, c.Closed), Is.EqualTo(("nil", "1 by 7 winner 9")), "player " + c.Me);
        }

        [Test]
        public void WhoGaveUpIsOutOfTheMatchUntilTheRelaySaysSo()
        {
            var p = new Players(_dir);
            p.To("held b");
            uint id = p.MatchId;
            var she = p[7];
            she.Do("EVENTS = {}");
            Assert.That(she.Say("blitz:forfeit()"), Is.EqualTo("true"));
            Assert.That((she.Phase, she.Frozen, she.Events), Is.EqualTo(("playing", "false", "playing")), "the game goes on at once, and the card hears of it");
            Assert.That(she.Say("blitz:forfeit()"), Is.EqualTo("no: You gave up."));
            Assert.That(she.Say("blitz:decide(20, { [2] = 0 })"), Does.StartWith("no: "));
            she.Do("PLAN = { [30] = AI(10, 2, 0, 0, 8) } blitz:on_full_time(5, 0)");
            for (int i = 0; i < 20; i++) she.Frame();
            Assert.That((she.Say("GAME.tick > 30"), she.Frozen), Is.EqualTo(("true", "false")), "no decision holds it any more");
            Assert.That(she.Sent().Select(Hex), Is.EqualTo(new[] { Hex(End(id, 0, 0, 1)) }), "it said that, once, and nothing after it");
            // it never comes back: she is not kept for that
            she.Do("NOW = NOW + 9000");
            she.Frame();
            Assert.That(she.Phase, Is.EqualTo("playing"));
            she.Do("NOW = NOW + 1000");
            she.Frame();
            Assert.That((she.Phase, she.Closed, she.Sent().Count), Is.EqualTo(("nil", "1 by 7 winner 9", 0)));
        }

        [Test]
        public void AForfeitTheLinkDoesNotTakeGoesOutLater([Values("soon", "after the match", "she leaves")] string when)
        {
            var p = new Players(_dir);
            p.To("held");
            uint id = p.MatchId;
            var she = p[7];
            she.Do("REFUSE = true");
            Assert.That((she.Say("blitz:forfeit()"), she.Frozen), Is.EqualTo(("true", "false")));
            she.Do("blitz:on_full_time(5, 0)"); // her game went on to its end, which is no part of a match she gave up
            she.Frame();
            if (when == "after the match") { she.Do("NOW = NOW + 10000"); she.Frame(); }
            if (when == "she leaves") she.Do("blitz:leave()");
            Assert.That(she.Phase, Is.EqualTo(when == "soon" ? "playing" : "nil"));
            she.Do("REFUSE = false");
            she.Frame();
            she.Frame();
            Assert.That(she.Sent().Select(Hex), Is.EqualTo(new[] { Hex(End(id, 0, 0, 1)) }));
        }

        [Test]
        public void WhoGaveUpAndLeavesSaysItOnce()
        {
            var p = new Players(_dir);
            p.To("playing");
            var she = p[7];
            she.Do("blitz:forfeit() blitz:leave()");
            Assert.That((she.Phase, she.Closed, she.Sent().Count(m => m[0] == 10)), Is.EqualTo(("nil", "1 by 7 winner 9", 1)));
        }

        /// <summary>The card, or the game, may end the match in the very call that tells it of a phase.</summary>
        [Test]
        public void AListenerMayEndTheMatchAsItLoads([Values(7u, 9u)] uint who, [Values("blitz:decline(a.id)", "blitz:leave()", "blitz:reset()", "blitz:reset() blitz:invite(16 - ME)")] string end, [Values("true", "false")] string loads)
        {
            var p = new Players(_dir);
            p.Arm();
            p[who].Do("NO_LOAD = " + loads + " == false local on = deps.on deps.on = function(e, a) on(e, a) if e == 'loading' then " + end + " end end");
            p[who].Do("EVENTS = {}");
            p.Frame(3000);
            for (int i = 0; i < 20 && !p[who].Say("EVENTS").Contains("loading"); i++) p.Frame();
            Assert.That(p[who].Events, Does.StartWith("loading closed"));
            for (int i = 0; i < 5; i++) p[who].Frame();
            Assert.That((p[who].Say("LOADS"), p[who].Say("GAME.hold")), Is.EqualTo(("0", "nil")), "nothing is loaded for a match that is over");
            Assert.That(p[who].Phase, Is.EqualTo(end.Contains("invite") ? "offered" : "nil"), "nor is the next one touched");
        }

        [Test]
        public void AGameThatEndsTheMatchAsItLoadsIsLetGo([Values("load_start", "hold_tick")] string call, [Values("true", "false")] string answer)
        {
            var p = new Players(_dir);
            p.Arm();
            var she = p[7];
            she.Do("local was = deps." + call + " deps." + call + " = function(a) was(a) blitz:leave() return " + answer + " end");
            p.Frame(3000);
            for (int i = 0; i < 20 && she.Phase != "nil"; i++) p.Frame();
            Assert.That((she.Phase, she.Closed), Is.EqualTo(("nil", "3 by 7 winner nil")));
            for (int i = 0; i < 3; i++) she.Frame();
            Assert.That(she.Say("GAME.hold"), Is.EqualTo("nil"));
        }

        [Test]
        public void AListenerMayEndTheMatchAsItSplits()
        {
            // the split shows in a hash of his own, in the very frame his game saw full time
            var p = new Players(_dir);
            p.To("playing");
            var he = p[9];
            he.Do("local on = deps.on deps.on = function(e, a) on(e, a) if e == 'out_of_step' then blitz:leave() end end");
            he.Give(7, HashOf(p.MatchId, 9000, 1));
            he.Do("deps.read_hash = function() return 9000, 2 end blitz:on_full_time(3, 1)");
            he.Frame();
            Assert.That(he.Phase, Is.EqualTo("nil"));
            Assert.That(he.Sent().Select(m => m[0]), Is.EqualTo(new byte[] { 10 }), "his forfeit, and neither a hash nor a full time behind it");
        }

        /// <summary>Made-up bytes that do not pack, so many of them, and nothing else in the block.</summary>
        [TestCase(10000, true)]
        [TestCase(10300, false)]
        [TestCase(15000, false)]
        public void AStartTheOtherGameWouldRefuseIsNeitherSentNorLoaded(int noise, bool sent)
        {
            var p = new Players(_dir);
            p.Arm();
            p[9].Do("local t, x = {}, 7 for i = 1, " + noise + " do x = (x * 16807) % 2147483647 t[i] = string.char(math.floor(x / 64) % 256) end " +
                "SAVE = table.concat(t) .. ('\\0'):rep(0x68C0 - " + noise + ") SAVE = SAVE:sub(1, 0x254) .. '\\0\\0\\0\\0' .. SAVE:sub(0x259)");
            p.Frame(3000);
            p.Frames(20);
            Assert.That(p.Log.Any(l => l.Payload[0] == 4), Is.EqualTo(sent));
            foreach (var c in p.All) Assert.That((c.Say("LOADS"), c.Phase, c.Say("GAME.hold")), Is.EqualTo(sent ? ("1", "playing", "nil") : ("0", "nil", "nil")), "player " + c.Me);
            if (!sent) foreach (var c in p.All) Assert.That(c.Closed, Is.EqualTo("3 by 9 winner nil"));
        }

        /// <summary>A frame that stood still for a minute and more brings all he said in it at once: a hash a second, and then what matters.</summary>
        [Test]
        public void WhatComesBehindALongRunOfHashesIsRead([Values(39, 45, 60, 110)] int hashes, [Values("his decision", "his forfeit")] string what)
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [200] = ROW(2, 258, 3, 1) }");
            uint id = p.MatchId;
            var she = p[7];
            for (uint t = 1; t <= hashes; t++) she.Give(9, t % 5 == 0 ? Aim(id, 30 * t, (1, 1)) : HashOf(id, 30 * t, t));
            she.Give(9, what == "his forfeit" ? End(id, 0, 0, 1) : Decide(id, 200, (2, 258, 2)));
            for (int i = 0; i < 100; i++) she.Frame();
            if (what == "his decision")
                Assert.That(she.Say("blitz.match.last_hash.theirs"), Is.EqualTo((30 * (hashes % 5 == 0 ? hashes - 1 : hashes)).ToString()), "where he is, by the newest");
            Assert.That((she.Phase, she.Say("WROTE"), she.Frozen), Is.EqualTo(what == "his forfeit" ? ("nil", "", "false") : ("playing", "2:258=2", "false")));
        }

        [Test]
        public void HashesTakeNoRoomFromWhatElseHeSays()
        {
            var p = new Players(_dir);
            p.Play("PLAN = { [200] = ROW(2, 258, 3, 1) }");
            uint id = p.MatchId;
            var she = p[7];
            for (uint t = 1; t <= 6; t++) she.Give(9, HashOf(id, 30 * t, t));
            for (uint t = 0; t < 36; t++) she.Give(9, Aim(id, t, (1, 1)));
            she.Give(9, Decide(id, 200, (2, 258, 2)));
            for (int i = 0; i < 100; i++) she.Frame();
            Assert.That(she.Say("WROTE"), Is.EqualTo("2:258=2"));
        }

        [Test]
        public void TheNewestHashIsOnlyComparedWhenItIsOne([Values("another match", "another kind")] string what)
        {
            var p = new Players(_dir);
            p.To("playing");
            uint id = p.MatchId;
            var she = p[7];
            she.Frame(); // what is on its way
            for (uint t = 1; t <= 6; t++) she.Give(9, HashOf(id, 3000 + 30 * t, t));
            byte[] odd = HashOf(what == "another match" ? id + 1 : id, 9000, 1);
            if (what == "another kind") odd[0] = 8;
            she.Give(9, odd);
            she.Frame();
            Assert.That((she.Phase, she.Say("blitz.match.last_hash.theirs")), Is.EqualTo(("playing", "3180")));
        }

        [Test]
        public void AListenerMayEndTheMatchAsTheNewestHashSplits()
        {
            var p = new Players(_dir);
            p.To("playing");
            uint id = p.MatchId;
            var she = p[7];
            she.Do("local on = deps.on deps.on = function(e, a) on(e, a) if e == 'out_of_step' then blitz:leave() end end");
            she.Frame();
            she.Do("deps.read_hash = function() return 9000, 2 end REFUSE = true"); // her own hash of that tick still waits for the link
            she.Frame();
            Assert.That(she.Say("blitz.match.record.tick"), Is.EqualTo("9000"));
            she.Do("REFUSE = false");
            for (uint t = 1; t <= 6; t++) she.Give(9, HashOf(id, 3000 + 30 * t, t));
            she.Give(9, HashOf(id, 9000, 1));
            she.Sent();
            she.Frame();
            Assert.That((she.Phase, she.Closed), Is.EqualTo(("nil", "1 by 7 winner 9")));
            Assert.That(she.Sent().Select(m => m[0]), Is.EqualTo(new byte[] { 10 }), "her forfeit, and no hash behind it");
            she.Frame();
        }

        // The most a frame with work on a Start may take, whoever talks in it.
        private const long StartSteps = 18000;

        /// <summary>The Start that is the most work of all that long: empty blocks, and the whole save block packed to next to nothing.</summary>
        private static byte[] Worst(int size, int cut = 5)
        {
            byte[] save = Deflate(new byte[SaveSize]), hollow = Hollow(size - save.Length - cut);
            return hollow.Take(hollow.Length / 5 * 5).Concat(save).ToArray();
        }

        /// <summary>Review 1's probe: the worst Start, a crowd in every frame, and two words of the opponent's.</summary>
        [Test]
        public void TheWorstStartInACrowdStaysUnderItsSteps([Values(0, 1, 64, 128)] int crowd, [Values(0, 2)] int his)
        {
            long top = 0;
            string at = "", loaded = "";
            for (int cut = 0; cut <= 5; cut++)
            {
                byte[] stream = Worst(0x2800, cut);
                if (stream.Length > 0x2800) continue;
                var p = new Players(Path.Combine(_dir, "c" + cut), more: 14);
                p.Arm();
                uint id = p.MatchId;
                var she = p[7];
                she.Do("LOADING = 1/0");
                she.Give(9, Start(id, stream));
                she.Most = 0;
                void Frame(int i, int strangers)
                {
                    for (uint n = 0; n < strangers; n++) she.Give(20 + n % 14, Invite((20 + n % 14) << 16 | (n + 1), 7));
                    for (int n = 0; n < his; n++) she.Give(9, Invite((9u << 16) + (uint)(i * 2 + n + 1), 7));
                    she.Frame(); // (which fails when the mod was stopped)
                    Assert.That(she.Host.Find(Id).Budget.Tripped, Is.False);
                    if (she.Steps > top) { top = she.Steps; at = stream.Length + " bytes, frame " + i; }
                }
                for (int i = 0; i < 60; i++) Frame(i, crowd);
                loaded += she.Say("LOADS");
                // a crowd that is more than main.lua takes in a frame may put it off, never lose it
                for (int i = 60; i < 70; i++) Frame(i, 0);
                Assert.That((she.Say("LOADS"), she.Phase), Is.EqualTo(("1", "loading")));
            }
            TestContext.Out.WriteLine($"the worst Start, a crowd of {crowd} and {his} of his: most {top} steps in a frame ({at}); loaded in the crowd: {loaded}");
            Assert.That(top, Is.LessThan(StartSteps));
        }

        /// <summary>An ordinary one goes through whoever talks: all that main.lua takes in a frame, in every frame. With tick() in its
        /// own handler no Start waits at all.</summary>
        [TestCase(64, 6100, 0, false)]
        [TestCase(128, 6100, 0, false)]
        [TestCase(128, 6100, 2, false)]
        [TestCase(128, 0x2800, 2, true)]
        public void ACrowdDoesNotKeepARealStartWaiting(int crowd, int size, int his, bool apart)
        {
            var p = new Players(_dir, more: 14);
            p.Arm();
            var she = p[7];
            if (apart) she.Do("OWN_HANDLER()");
            she.Give(9, Start(p.MatchId, Worst(size)));
            int frames = 0;
            for (; she.Say("LOADS") == "0" && frames < 60; frames++)
            {
                for (uint n = 0; n < crowd; n++) she.Give(20 + n % 14, Invite((20 + n % 14) << 16 | (n + 1), 7));
                for (uint n = 0; n < his; n++) she.Give(9, Invite((9u << 16) + (uint)frames * 2 + n + 1, 7));
                she.Frame();
            }
            Assert.That(frames, Is.LessThan(apart ? 5 : 20));
            TestContext.Out.WriteLine($"a Start of {size} bytes in a crowd of {crowd} and {his} of his, apart {apart}: {frames} frames, most {she.Most} steps");
            Assert.That(she.Most, Is.LessThan(StartSteps));
        }

        /// <summary>mp-plugin-integrate runs tick() in a frame handler of its own. What due() says it may take is what it takes at worst.</summary>
        [Test]
        public void DueIsTheMostThatTickTakes([Values(400, 5000, 0x2800)] int size, [Values(0, 128)] int crowd, [Values(0, 60)] int his)
        {
            var p = new Players(_dir, more: 14);
            p.Arm();
            p.All[0].Do("OWN_HANDLER()");
            p.All[1].Do("OWN_HANDLER()");
            var she = p[7];
            she.Do("LOADING = 1/0");
            she.Give(9, Start(p.MatchId, Worst(size)));
            double nearest = double.MaxValue;
            for (int i = 0; i < 40; i++)
            {
                double due = double.Parse(she.Say("blitz:due()"), System.Globalization.CultureInfo.InvariantCulture);
                for (uint n = 0; n < crowd; n++) she.Give(20 + n % 14, Invite((20 + n % 14) << 16 | (n + 1), 7));
                for (uint n = 0; n < his; n++) she.Give(9, n % 6 == 5 ? Confirm(p.MatchId) : HashOf(p.MatchId, (uint)i * 1800 + 30 * n, n));
                she.Frame();
                if (due == 0) { Assert.That(she.Steps, Is.LessThan(double.Parse(she.Say("B.TICK_STEPS"))), "frame " + i); continue; }
                Assert.That(she.Steps, Is.LessThanOrEqualTo(due), "frame " + i);
                if (she.Steps > 6000) nearest = Math.Min(nearest, due - she.Steps);
            }
            TestContext.Out.WriteLine($"tick() in its own handler, a Start of {size} bytes, a crowd of {crowd}, {his} of his: most {she.Most} steps, due() {nearest} over");
            Assert.That((she.Say("blitz:due()"), she.Say("LOADS")), Is.EqualTo(("0", "1")), "a crowd puts nothing off here");
            Assert.That(nearest, Is.LessThan(150), "the unpacking frame, to a hundred steps or so");
            Assert.That(she.Most, Is.LessThan(16500));
        }

        /// <summary>Any other tick() is little work, whatever the frame's messages were.</summary>
        [Test]
        public void ATickWithNoStartToWorkOnIsLittleWork([Values("idle", "asked", "preview", "loading", "playing", "held", "held b")] string phase)
        {
            var p = new Players(_dir, more: 14);
            if (phase != "idle") p.To(phase);
            uint id = phase == "idle" ? 0x00090001 : p.MatchId;
            var she = p[7];
            she.Do("OWN_HANDLER()");
            she.Most = 0;
            for (int frame = 0; frame < 20; frame++)
            {
                for (uint i = 0; i < 120; i++)
                {
                    she.Give(9, i % 2 == 0 ? HashOf(id, (uint)(5000 + frame * 6000 + i * 30), i) : Decide(id, 900 + i, (2, 258, 0)));
                    she.Give(20 + i % 14, Invite((20 + i % 14) << 16 | (uint)(frame * 200) + i + 1, 7));
                }
                Assert.That(she.Say("blitz:due()"), Is.EqualTo("0"));
                she.Frame();
            }
            TestContext.Out.WriteLine($"tick() in its own handler, {phase}, a flood before it: most {she.Most} steps");
            Assert.That(she.Most, Is.LessThan(double.Parse(she.Say("B.TICK_STEPS"))));
        }

        [Test]
        public void DueIsTheMostThatTheChallengersTickTakes()
        {
            var p = new Players(_dir);
            p.Arm();
            var he = p[9];
            he.Do("OWN_HANDLER() local t, x = {}, 7 for i = 1, 10000 do x = (x * 16807) % 2147483647 t[i] = string.char(math.floor(x / 64) % 256) end " +
                "SAVE = table.concat(t) .. ('\\0'):rep(0x68C0 - 10000) SAVE = SAVE:sub(1, 0x254) .. '\\0\\0\\0\\0' .. SAVE:sub(0x259)");
            Assert.That(he.Say("blitz:due()"), Is.EqualTo("0"), "the countdown");
            he.Do("NOW = NOW + 3000");
            string said = "";
            for (int i = 0; i < 10 && he.Phase == "armed"; i++)
            {
                double due = double.Parse(he.Say("blitz:due()"), System.Globalization.CultureInfo.InvariantCulture);
                he.Frame();
                said += $" {he.Steps}/{due}";
                Assert.That(he.Steps, Is.LessThanOrEqualTo(due), "frame " + i);
                foreach (byte[] m in he.Sent()) he.Give(9, m);
            }
            TestContext.Out.WriteLine("the challenger's tick() for his Start, steps/due():" + said);
            Assert.That((he.Phase, he.Say("blitz:due()")), Is.EqualTo(("loading", "0")));
        }

        // ---- the bundled mod, as long as the game cannot hold a tick ------------------------------------------------------

        /// <summary>PLAN 4.5: the mod claims neither BLITZ nor BLITZ_OFF, and answers nothing on the channel, not even a no: a desktop
        /// player's invite then runs out by itself.</summary>
        [Test]
        public void TheBundledModClaimsNoBlitzballAndAnswersNoneOfTheChannel()
        {
            double now = 1000;
            var dialer = new ModNetFakeDialer();
            var state = new ModState { Map = 7, Update = 1, HasLeader = true, LeaderModel = "c001", LeaderKey = 1 };
            NetLink link = null;
            var host = new ModHost(new ModNetServices(), state, id => id == Id, () => now / 1000) { StoreFolder = Path.Combine(_dir, "stores"), MonotonicMs = () => now };
            host.NetOpen = (address, hello) => link = new NetLink(dialer, hello, () => (long)now, () => 0.5, false);
            void Frame(params byte[][] said)
            {
                now += 100;
                state.LeaderX += 1;
                if (said.Length > 0) dialer.Say(link, said);
                link?.Pump();
                host.BeginFrame();
                host.PollNet();
                host.Fire(ModEvent.Frame, 0.1);
                Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            }
            try
            {
                host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
                Assert.That(host.RunAction(Id, "window"), Is.Null);
                Frame();
                Frame();
                var window = host.Find(Id).OpenWindows.First();
                host.Click(window, Enumerable.Range(0, window.Count).First(i => window.Items[i].Kind == ModItemKind.Button && window.Items[i].Text == "Connect"));
                Frame();
                dialer.Welcome(link, 9);
                Frame();
                Frame(FakeRelay.RoomJoined("BCDF", "Besaid", 4, 8, 7, 9, "{}", new FakeRelay.Member(7, "Yuna"), new FakeRelay.Member(9, "Tidus")), FakeRelay.ReplayDone(0));
                ulong seq = 1;
                foreach (byte[] m in Messages.Select(m => m.Payload).Append(Start(0x00070009, Deflate(Save()))).Append(Invite(0x00070009, 9)))
                    Frame(FakeRelay.Relayed(7, 10, 0, seq++, m));
                Frame();
                Frame();
                link.Pump();
                var relays = dialer.All.SelectMany(c => c.Written).Where(b => b[0] == 0x06).ToList();
                Assert.That(relays.Any(b => b[1] == 10), Is.False, "nothing on channel 10");
                var poses = relays.Where(b => b[1] == 1).Select(b => b.Skip(11).ToArray()).ToList();
                Assert.That(poses.Count, Is.GreaterThan(3), "it is there and walks");
                Assert.That(poses.Select(b => b.Length > 39 ? b[39] & 0x03 : 0), Is.All.EqualTo(0), "neither BLITZ nor BLITZ_OFF");
            }
            finally { host.UnloadAll(); host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        // ---- floods, and the frame's budget ----------------------------------------------------------------------------

        private const long FloodSteps = 10000;

        /// <summary>A game in a phase with an opponent, or a crowd, that sends anything at all; what their messages cost it.</summary>
        [Test]
        public void AHundredHostileMessagesStayUnderTheFramesBudget([Values("idle", "asked", "offered", "preview", "armed", "loading", "playing", "held", "held b")] string phase,
            [Values("invites", "one match's", "decisions", "hashes", "Starts", "noise", "a stranger's", "a full room's")] string flood)
        {
            var p = new Players(_dir, ids: new uint[] { 7, 9, 12 }, more: 13);
            if (phase == "offered") p.Invite(7, 9); else if (phase != "idle") p.To(phase);
            uint id = phase == "idle" ? 0x00090001 : p.MatchId;
            var me = p[7];
            var random = new System.Random(5);
            long most = 0;
            string[] kinds = { "invites", "one match's", "decisions", "hashes", "Starts", "noise" };
            byte[] hollow = Start(id, Hollow(0x2800));
            for (int frame = 0; frame < 6; frame++)
            {
                for (int i = 0; i < 120; i++)
                {
                    uint from = flood == "a stranger's" ? 12u : flood == "a full room's" ? (i % 15) switch { 0 => 9u, 1 => 12u, var n => 18u + (uint)n } : 9u;
                    byte[] m;
                    switch (kinds.Contains(flood) ? flood : kinds[i / 15 % kinds.Length])
                    {
                        case "invites": m = Invite((from << 16) + (uint)(frame * 200 + i + 1), 7); break;
                        case "one match's": m = new[] { Accept(id), Confirm(id), Ready(id), Go(id), Aim(id, 5, Enumerable.Repeat((1, 1), 30).ToArray()), Invite(id, 7) }[i % 6]; break;
                        case "decisions": m = Decide(id, (uint)(i % 3 == 0 ? 20 : 1000 + frame * 200 + i), (1, 257, 9), (2, 258, 9), (3, 202, 9), (4, 207, 9)); break;
                        case "hashes": m = HashOf(id, (uint)(5000 + (frame * 200 + i) * 30), (uint)i); break;
                        case "Starts": m = hollow; break;
                        default: m = new byte[random.Next(0, 80)]; random.NextBytes(m); if (m.Length > 4) { m[0] = (byte)random.Next(1, 13); if (m[0] == 3 || m[0] == 10) m[0] = 7; BitConverter.GetBytes(id).CopyTo(m, 1); } break;
                    }
                    me.Give(from, m);
                }
                me.Frame();
                most = Math.Max(most, me.Steps);
            }
            TestContext.Out.WriteLine($"{phase}, {flood}: most {most} steps for 120 messages, then {me.Phase}");
            Assert.That(most, Is.LessThan(FloodSteps * 95 / 100), "steps, a count, not a time");
            Assert.That(me.Sent().Count(m => m[0] != 9), Is.LessThan(12), "and few answers");
            string at = phase == "idle" ? null : phase.StartsWith("held") ? "playing" : phase;
            if (flood == "a stranger's" && at != null) Assert.That(me.Phase, Is.EqualTo(at), "a stranger ends nobody's match");
            // what was put off for the flood is done after it, a piece a frame, and is no more than the frame's clock allows
            for (int i = 0; i < 4; i++) { me.Frame(); Assert.That(me.Steps, Is.LessThan(ModBudget.FreeSteps * 9 / 10)); }
        }

        /// <summary>The most work one Start can make: a whole block, packed to next to nothing, and empty blocks behind it.</summary>
        [Test]
        public void TheWorstStartIsLessWorkThanTheClockStops([Values(0, 64)] int crowd)
        {
            // stored and fixed blocks begin on any bit, so the hollow ones come first and the block's own stream after them, on a byte
            const int size = 0x2800;
            byte[] save = Deflate(new byte[SaveSize]), hollow = Hollow(size - save.Length - 5);
            int whole = hollow.Length / 5 * 5; // four empty blocks take five bytes
            byte[] stream = hollow.Take(whole).Concat(save).ToArray();
            var p = new Players(_dir, more: 14);
            p.Arm();
            p[7].Do("LOADING = 1/0");
            if (crowd > 0) p[7].Do("OWN_HANDLER()"); // with one handler for all it waits for the crowd: TheWorstStartInACrowdStaysUnderItsSteps
            p[7].Give(9, Start(p.MatchId, stream));
            for (int i = 0; i < 40; i++)
            {
                double due = double.Parse(p[7].Say("blitz:due()"));
                // (as many as main.lua takes from the link in a frame)
                for (uint n = 0; n < crowd; n++) p[7].Give(20 + n % 14, Invite((20 + n % 14) << 16 | (n + 1), 7));
                p[7].Frame();
                if (crowd == 0) Assert.That(p[7].Steps, Is.LessThan(1500 + due), "main.lua can leave the room for it, frame " + i);
            }
            Assert.That((p[7].Say("LOADS"), p[7].Say("blitz:due()")), Is.EqualTo(("1", "0")), "it is a Start all the same");
            TestContext.Out.WriteLine($"the worst Start, {crowd} messages of a crowd: most {p[7].Most} steps in a frame");
            Assert.That(p[7].Most, Is.LessThan(ModBudget.FreeSteps));
        }

        [Test]
        public void ACrowdThatFloodsDrownsNoMatch()
        {
            var p = new Players(_dir, more: 14);
            long most = 0, start = 0;
            void Crowd()
            {
                uint id = p.All[0].Phase == "nil" ? Match : p.MatchId;
                foreach (var c in p.All)
                    for (uint i = 0; i < 112; i++)
                        c.Give(20 + i % 14, i % 4 == 0 ? Start(id, new byte[4096]) : i % 4 == 1 ? Decide(id, 20, (2, 258, 0)) : i % 4 == 2 ? End(id) : Invite((20 + i % 14) << 16 | (uint)p.Now + i, i % 2 == 0 ? c.Me : 40));
            }
            void Step(string say = null, uint who = 9, double ms = 16)
            {
                Crowd(); // ahead of the two in the relay's order
                if (say != null) Assert.That(p[who].Say(say), Is.EqualTo("true"), say);
                p.Carry();
                bool loads = p.All.Any(c => c.Phase == "armed");
                p.Frame(ms);
                foreach (var c in p.All) if (loads) start = Math.Max(start, c.Steps); else most = Math.Max(most, c.Steps);
            }
            foreach (var c in p.All) c.Do("PLAN = { [20] = ROW(2, 258, 3, 1), [50] = AI(10, 2, 0, 0, 8) } FULL = 100");
            p.Invite();
            Step("blitz:accept(" + Id_ + ", 1)", 7);
            foreach (var c in p.All) Step("blitz:confirm(" + Id_ + ")", c.Me);
            Step(ms: 3000);
            int frames = 0;
            while (p.All.Any(c => c.Phase != "playing") && frames++ < 200) Step();
            Assert.That(frames, Is.LessThan(60), "a crowd makes the Start slow, under a second");
            for (int i = 0; i < 12; i++) Step();
            p.Both("GAME.tick", "20");
            Step("blitz:decide(20, { [2] = 2 })", 9);
            for (int i = 0; i < 12; i++) Step();
            p.Both("GAME.tick", "50");
            Step("blitz:decide(50, { [2] = 1, [3] = 100 })", 7);
            for (int i = 0; i < 30; i++) Step();
            p.Both("WROTE", "2:258=2 1:257=0 2:258=1 3:202=100");
            p.Both("CLOSED.reason .. ' ' .. CLOSED.winner .. ' ' .. tostring(CLOSED.split)", "0 9 nil");
            TestContext.Out.WriteLine($"a match in a crowd that floods: most {most} steps in a frame, {start} in one that works on the Start");
            Assert.That(most, Is.LessThan(FloodSteps * 95 / 100));
            Assert.That(start, Is.LessThan(ModBudget.FreeSteps * 9 / 10), "a save block unpacked, or packed, besides");
        }

        [Test]
        public void AWholeMatchIsLittleWorkInEveryFrame()
        {
            var p = new Players(_dir);
            p.Arm();
            foreach (var c in p.All) c.Most = 0;
            p.Frame(3000);
            for (int i = 0; i < 30 && p[7].Phase != "playing"; i++)
            {
                var due = p.All.Select(c => double.Parse(c.Say("blitz:due()"))).ToArray();
                p.Frame();
                for (int c = 0; c < 2; c++) Assert.That(p.All[c].Steps, Is.LessThan(1500 + due[c]), "player " + p.All[c].Me + ", frame " + i);
            }
            long start = p.All.Max(c => c.Most);
            foreach (var c in p.All) c.Most = 0;
            p.Frames(200);
            p.Phase("playing");
            TestContext.Out.WriteLine($"a whole match: most {start} steps in a frame for the Start, {p.All.Max(c => c.Most)} while it plays");
            Assert.That(start, Is.LessThan(FloodSteps));
            Assert.That(p.All.Max(c => c.Most), Is.LessThan(2000));
        }

        [Test]
        public void NoiseInEveryPhaseNeverRaisesNorAgreesToAnything([Values(1, 2, 3)] int seed)
        {
            var random = new System.Random(seed);
            foreach (string phase in new[] { "idle", "asked", "preview", "armed", "loading", "playing", "held", "held b" })
            {
                var p = new Players(Path.Combine(_dir, phase.Replace(' ', '-')));
                if (phase != "idle") p.To(phase);
                var she = p[7];
                bool agreed = phase != "idle" && phase != "asked";
                for (int frame = 0; frame < 60; frame++)
                {
                    uint id = uint.Parse(she.Say("blitz.match and blitz.match.id or 0x90001"));
                    for (int i = 0; i < 4; i++)
                    {
                        byte[] m = new[]
                        {
                            Invite(random.Next(2) == 0 ? id : 0x00090000u + (uint)random.Next(1, 9), 7, (byte)random.Next(1, 3), (byte)random.Next(2)), Accept(id), Start(id, random.Next(2) == 0 ? Deflate(Save()) : new byte[80]),
                            Confirm(id), Ready(id), Go(id), Aim(id, 20, (1, 2)), HashOf(id, (uint)random.Next(2000), 1),
                            Decide(id, (uint)random.Next(15, 25), (random.Next(1, 7), 256 + random.Next(4), random.Next(-1, 5))), Decide(id, 20, (2, 258, random.Next(-1, 5))),
                            Decline(id, (byte)random.Next(12)), End(id, 1, 2, (byte)random.Next(5)),
                        }[random.Next(100) < 98 ? random.Next(10) : random.Next(10, 12)];
                        if (random.Next(3) == 0) m[random.Next(Math.Min(m.Length, 20))] = (byte)random.Next(256);
                        she.Give(9, m);
                    }
                    she.Do("NOW = NOW + " + random.Next(0, 200));
                    she.Frame();
                    foreach (byte[] sent in she.Sent())
                        if (!agreed) Assert.That(sent[0], Is.EqualTo(3), "a player who said yes to nothing sends nothing but no");
                    if (!agreed) Assert.That((she.Phase == "nil" || she.Phase == "asked", she.Say("LOADS")), Is.EqualTo((true, "0")));
                    if (she.Phase == "nil") { Assert.That(she.Frozen, Is.EqualTo("false")); agreed = false; she.Do("LOADS = 0"); }
                }
            }
        }

        // ---- the desktop mod's vectors, where they are at hand ----------------------------------------------------------

        private static JObject Vectors()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_BLITZ_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_BLITZ_VECTORS is unset (the desktop mod's docs/blitz-vectors.json)");
            return JObject.Parse(File.ReadAllText(path));
        }

        private static uint Fnv(byte[] data) => data.Aggregate(2166136261u, (h, b) => (h ^ b) * 16777619u);

        [Test]
        public void TheVectorsOfChannelTenReadAndAreWrittenTheSame()
        {
            var root = Vectors();
            var lua = Libraries();
            int same = 0, starts = 0, bad = 0;
            foreach (var c in root["messages"])
            {
                string name = (string)c["name"], hex = ((string)c["hex"])?.ToLowerInvariant();
                if (hex == null)
                {
                    // the head alone, with what the block behind it hashes to: start_full is the whole message
                    byte[] full = FakeRelay.FromHex((string)root["messages"].First(m => (string)m["name"] == "start_full")["hex"]);
                    var got = Read(lua, full).Got;
                    Assert.That(got.IsNil(), Is.False, name);
                    byte[] save = Raw(got.Table.Get("save").String), seed = Raw(got.Table.Get("seed").String);
                    Assert.That((save.Length, Fnv(save)), Is.EqualTo(((int)c["save_len"], (uint)c["save_fnv"])), name);
                    Assert.That((BitConverter.ToUInt32(seed, 0), BitConverter.ToUInt32(seed, 268), BitConverter.ToUInt32(seed, 272), BitConverter.ToUInt32(seed, 276), BitConverter.ToUInt16(seed, 280)),
                        Is.EqualTo(((uint)c["seed"]["brnd0"], (uint)c["seed"]["brnd67"], (uint)c["seed"]["rnd"], (uint)c["seed"]["rnd2"], (ushort)c["seed"]["rand_fixed"])), name);
                    string head = ((string)c["head_hex"]).ToLowerInvariant();
                    Assert.That(Hex(Write(lua, got).Bytes), Does.StartWith(head), name + ", written again");
                    starts++;
                    continue;
                }
                var (message, why) = Read(lua, FakeRelay.FromHex(hex));
                Assert.That(message.IsNil(), Is.False, name + ": " + why);
                if (name.StartsWith("start")) { starts++; continue; }
                Assert.That(Hex(Write(lua, message).Bytes), Is.EqualTo(hex), name);
                same++;
            }
            foreach (var c in root["bad_messages"])
            {
                Assert.That(Read(lua, FakeRelay.FromHex((string)c["hex"])).Got.IsNil(), Is.True, (string)c["name"]);
                bad++;
            }
            Assert.That((same, starts, bad), Is.EqualTo((14, 2, 22)));
        }

        [Test]
        public void TheNumbersOfTheVectorsAreOurs()
        {
            var root = Vectors();
            var lua = Libraries();
            double Ours(string name) => lua.DoString("return require('lib.blitz')." + name).Number;
            Assert.That((int)root["channel"], Is.EqualTo(Ours("CHANNEL")));
            foreach (var r in (JObject)root["decline_reasons"]) Assert.That(Ours(r.Key.ToUpperInvariant()), Is.EqualTo((double)r.Value), r.Key);
            var ends = new Dictionary<string, string> { ["full_time"] = "FULL_TIME", ["forfeit"] = "FORFEIT", ["left"] = "GONE", ["called_off"] = "CALLED_OFF" };
            foreach (var r in (JObject)root["end_reasons"]) Assert.That(Ours(ends[r.Key]), Is.EqualTo((double)r.Value), r.Key);
            var sites = new Dictionary<string, string>
            { ["breakthrough"] = "BREAKTHROUGH", ["action"] = "ACTION", ["pass_to"] = "PASS_TO", ["tech_shot"] = "TECH_SHOT", ["tech_pass"] = "TECH_PASS", ["tech_dribble"] = "TECH_DRIBBLE" };
            foreach (var s in sites) Assert.That(Ours(s.Value), Is.EqualTo((double)root["sites"][s.Key]), s.Key);
            Assert.That((Ours("CAPS2_BLITZ"), Ours("CAPS2_BLITZ_OFF")), Is.EqualTo(((double)root["pose_caps2"]["bits"]["blitz"], (double)root["pose_caps2"]["bits"]["blitz_off"])));
        }

        [Test]
        public void TheVectorsOfTeamBsPicksAreJudgedTheSame()
        {
            var lua = Libraries();
            var legal = lua.DoString("return require('lib.blitz').legal_team_b");
            int cases = 0;
            foreach (var c in Vectors()["legal_team_b"]["cases"])
            {
                var v = c.Take(5).Select(x => DynValue.NewNumber((int)x)).ToArray();
                Assert.That(lua.Call(legal, v).CastToBool(), Is.EqualTo((bool)c[5]), c.ToString());
                cases++;
            }
            Assert.That(cases, Is.EqualTo(960));
        }
    }
}
