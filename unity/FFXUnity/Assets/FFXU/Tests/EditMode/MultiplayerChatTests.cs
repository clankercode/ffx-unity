// FFXU (lane B608, mp-plugin-chat): the multiplayer mod's chat, against the relay's own vectors and against bytes written
// here, apart from the mod's Lua. No socket.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FFXU.Modding;
using FFXU.Modding.Net;
using FFXU.Runtime.Field;
using MoonSharp.Interpreter;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests
{
    public sealed class MultiplayerChatTests
    {
        private const string Id = "multiplayer";
        private string _dir;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-b608-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            RemoteFigures.ResetForTest();
        }

        [TearDown]
        public void RemoveFolder()
        {
            RemoteFigures.ResetForTest();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private static string Bundled => Path.Combine(Application.streamingAssetsPath, "mods");

        /// <summary>The mod's libraries in a mod's sandbox with <paramref name="main"/> in place of its main.lua.</summary>
        private Script Libraries(string main = "", ModNetServices services = null, ModState state = null)
        {
            string folder = Path.Combine(_dir, "mods", Id);
            Directory.CreateDirectory(Path.Combine(folder, "lib"));
            foreach (string file in Directory.GetFiles(Path.Combine(Bundled, Id, "lib"), "*.lua"))
                File.Copy(file, Path.Combine(folder, "lib", Path.GetFileName(file)), true);
            File.Copy(Path.Combine(Bundled, Id, ModManifest.FileName), Path.Combine(folder, ModManifest.FileName), true);
            File.WriteAllText(Path.Combine(folder, "main.lua"), main);
            var host = new ModHost(services ?? new ModNetServices(), state ?? new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0);
            host.LoadAll(Path.Combine(_dir, "mods"));
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            return host.Find(Id).Script;
        }

        /// <summary>The relay's docs/chat-vectors.json, read where it is (a copy here would go stale unseen), or the test is skipped.</summary>
        private static JObject Vectors()
        {
            string path = Environment.GetEnvironmentVariable("FFXU_TEST_CHAT_VECTORS");
            if (string.IsNullOrEmpty(path)) Assert.Ignore("FFXU_TEST_CHAT_VECTORS is unset (the relay's docs/chat-vectors.json)");
            return JObject.Parse(File.ReadAllText(path));
        }

        // ---- lib/chat.lua, the messages ------------------------------------------------------------------------------

        private static readonly Dictionary<int, string> Names = new Dictionary<int, string>
        {
            [0x12] = "Say", [0x13] = "ChatSub", [0x14] = "Who", [0x15] = "Block", [0x95] = "Said", [0x96] = "ChatRefused",
            [0x97] = "WhoList", [0x98] = "ContactState", [0x99] = "ChatHistoryDone",
        };
        private static readonly HashSet<string> U64 = new HashSet<string> { "mid", "seq", "server_ms", "have_world", "have_region" };

        private static DynValue Decode(Script lua, byte[] body) =>
            lua.Call(lua.DoString("return require('lib.chat').decode"), DynValue.NewString(FakeRelay.Text(body)));

        private static DynValue Encode(Script lua, DynValue message) =>
            lua.Call(lua.DoString("return require('lib.chat').encode"), message);

        private static void Same(JToken expected, DynValue actual, string name)
        {
            switch (expected.Type)
            {
                case JTokenType.Object:
                    Assert.That(actual.Type, Is.EqualTo(DataType.Table), name);
                    foreach (var f in (JObject)expected)
                        if (f.Key != "count") Same(f.Value, U64.Contains(f.Key) ? DynValue.NewNumber(double.Parse(actual.Table.Get(f.Key).String)) : actual.Table.Get(f.Key), name + "." + f.Key);
                    break;
                case JTokenType.Array:
                    Assert.That(actual.Table.Length, Is.EqualTo(expected.Count()), name);
                    for (int i = 0; i < actual.Table.Length; i++) Same(expected[i], actual.Table.Get(i + 1), name + "[" + i + "]");
                    break;
                case JTokenType.String: Assert.That(actual.String, Is.EqualTo((string)expected), name); break;
                default: Assert.That(actual.Number, Is.EqualTo((double)expected), name); break;
            }
        }

        [Test]
        public void TheRelaysChatVectorsReadAndWriteBitForBit()
        {
            var lua = Libraries();
            int read = 0, admin = 0;
            foreach (var m in Vectors()["messages"])
            {
                string name = (string)m["name"], hex = (string)m["hex"];
                var got = Decode(lua, FakeRelay.FromHex(hex));
                if (name.StartsWith("Admin", StringComparison.Ordinal))
                {
                    // the relay operator's own: FFXU's link refuses to send one, and this mod has no use for it
                    Assert.That((got.Tuple[0].IsNil(), got.Tuple[1].String), Is.EqualTo((true, "unknown")), name);
                    admin++;
                    continue;
                }
                Assert.That(got.Type, Is.EqualTo(DataType.Table), name);
                Assert.That(got.Table.Get("type").String, Is.EqualTo(Names[Convert.ToInt32(hex.Substring(0, 2), 16)]), name);
                Same(m["fields"], got, name);
                Assert.That(FakeRelay.Hex(Encode(lua, got).String), Is.EqualTo(hex), name);
                read++;
            }
            Assert.That((read, admin), Is.EqualTo((47, 5)));
        }

        /// <summary>A Said as the relay writes it.</summary>
        internal static byte[] Said(byte scope, ulong mid, string text, uint from = 7, string handle = "Yuna", byte flags = 0, ulong seq = 1, uint to = 0,
            uint cid = 1, byte region = 0, uint color = 0xBA68C8FF, Action<BinaryWriter> tail = null) =>
            FakeRelay.Body(0x95, w =>
            {
                w.Write(scope); w.Write(flags); w.Write(mid); w.Write(seq); w.Write(5000ul); w.Write(from); w.Write(to); w.Write(cid); w.Write(region);
                FakeRelay.Str(w, handle); w.Write(color); FakeRelay.Str(w, text); tail?.Invoke(w);
            });

        private static Action<BinaryWriter> Spot(float x = 1, float y = 2, float z = 3) => w => { w.Write((ushort)7); w.Write(x); w.Write(y); w.Write(z); };

        [Test]
        public void AMessageThatBreaksARuleIsDroppedAndNeverAnError()
        {
            var lua = Libraries();
            byte[] good = Said(1, 5, "hi", flags: 2, tail: Spot());
            Assert.That(Decode(lua, good).Type, Is.EqualTo(DataType.Table));
            foreach (var (what, body) in new[]
                     {
                         ("scope 4", Said(4, 1, "x")), ("an unknown flag", Said(0, 1, "x", flags: 16)), ("a target in party chat", Said(0, 1, "x", to: 9)),
                         ("a spot in party chat", Said(0, 1, "x", flags: 2, tail: Spot())), ("a spot in history", Said(1, 1, "x", flags: 3, tail: Spot())),
                         ("a spot too far", Said(1, 1, "x", flags: 2, tail: Spot(100001))), ("a NaN", Said(1, 1, "x", flags: 2, tail: Spot(0, float.NaN))),
                         ("an infinity", Said(1, 1, "x", flags: 2, tail: Spot(0, 0, float.NegativeInfinity))), ("no spot", Said(1, 1, "x", flags: 2)),
                         ("a spot nobody spoke of", Said(1, 1, "x", tail: Spot())), ("region 32", Said(1, 1, "x", region: 32)),
                         ("a long handle", Said(0, 1, "x", handle: new string('h', 129))), ("a long text", Said(0, 1, new string('t', 1025))),
                         ("nobody's", Said(0, 1, "x", from: 0)), ("a player's system line", Said(2, 1, "x", flags: 8)),
                         ("refused, short", FakeRelay.Body(0x96, w => w.Write(1u))), ("a contact state 3", FakeRelay.Body(0x98, w => { w.Write(1u); w.Write((byte)3); })),
                         ("party history's end", FakeRelay.Body(0x99, w => { w.Write((byte)0); w.Write((byte)0); w.Write(1ul); })),
                         ("a DM history's end", FakeRelay.Body(0x99, w => { w.Write((byte)3); w.Write((byte)0); w.Write(1ul); })),
                         ("51 rows", FakeRelay.Body(0x97, w => { w.Write((ushort)51); w.Write((byte)51); })),
                         ("a count that lies", FakeRelay.Body(0x97, w => { w.Write((ushort)50); w.Write((byte)50); })),
                         ("not UTF-8", FakeRelay.Body(0x14, w => { w.Write((ushort)1); w.Write((byte)0xFF); w.Write((byte)0); })), ("nothing", new byte[0]),
                     })
            {
                var got = Decode(lua, body);
                Assert.That(got.Type == DataType.Tuple && got.Tuple[0].IsNil() && got.Tuple[1].Type == DataType.String, Is.True, what);
            }
            for (int n = 0; n < good.Length; n++) Assert.That(Decode(lua, good.Take(n).ToArray()).Tuple[0].IsNil(), Is.True, n + " bytes");
            Assert.That(Decode(lua, good.Concat(new byte[1]).ToArray()).Tuple[0].IsNil(), Is.True, "a byte too many");
        }

        [Test]
        public void WhatWeWouldSayAgainstARuleIsNotSent()
        {
            var lua = Libraries();
            string Say(string fields) => "{ type = 'Say', scope = 0, to = 0, cid = 1, flags = 0, text = 'x'" + (fields == "" ? "" : ", ") + fields + " }";
            Assert.That(Encode(lua, lua.DoString("return " + Say(""))).Type, Is.EqualTo(DataType.String));
            foreach (string bad in new[]
                     {
                         Say("scope = 4"), Say("cid = 0"), Say("cid = 4294967296"), Say("cid = 1.5"), Say("to = 9"), Say("flags = 4"), Say("text = ''"), Say("text = 5"),
                         Say("text = ('x'):rep(201)"), Say("text = ('\\u{62E1}'):rep(201)"), Say("flags = 1, spot = { room = 7, x = 1, y = 2, z = 3 }"),
                         Say("scope = 1, flags = 1"), Say("scope = 1, spot = { room = 7, x = 1, y = 2, z = 3 }"),
                         Say("scope = 1, flags = 1, spot = { room = 7, x = 100000.5, y = 2, z = 3 }"), Say("scope = 1, flags = 1, spot = { room = 7, x = 0/0, y = 2, z = 3 }"),
                         Say("scope = 1, flags = 1, spot = { room = 7, x = 1/0, y = 2, z = 3 }"), Say("flags = 2, quick = { template = 65536, noun_kind = 0, noun_id = 0 }"),
                         "{ type = 'ChatSub', listen = 16, region = 0, room = 0, have_world = '0', have_region = '0' }",
                         "{ type = 'ChatSub', listen = 1, region = 32, room = 0, have_world = '0', have_region = '0' }",
                         "{ type = 'ChatSub', listen = 1, region = 0, room = 0, have_world = '18446744073709551616', have_region = '0' }",
                         "{ type = 'ChatSub', listen = 1, region = 0, room = 0, have_world = 3, have_region = '0' }",
                         "{ type = 'Who', prefix = ('x'):rep(97), region = 0 }", "{ type = 'Who', prefix = '', region = 32 }",
                         "{ type = 'Block', id = 0, on = 1 }", "{ type = 'Block', id = 7, on = 2 }", "{ type = 'Block', id = 7, on = true }", "{ type = 'Admin' }",
                     })
            {
                // a later key of the same name wins, so each case is a good Say with one thing wrong
                var got = Encode(lua, lua.DoString("return " + bad));
                Assert.That(got.Type == DataType.Tuple && got.Tuple[0].IsNil() && got.Tuple[1].Type == DataType.String, Is.True, bad);
            }
            foreach (string good in new[] { "scope = 1, flags = 1, spot = { room = 0, x = 100000, y = -100000, z = 0 }", "text = ('x'):rep(200)", "text = ('\\u{1F600}'):rep(200)" })
                Assert.That(Encode(lua, lua.DoString("return " + Say(good))).Type, Is.EqualTo(DataType.String), good);
        }

        [Test]
        public void TheLimitsAreTheRelaysOwn()
        {
            var limits = Vectors()["limits"];
            var lua = Libraries();
            foreach (var (key, name) in new[]
                     {
                         ("text_max_scalars", "TEXT_MOST"), ("text_max_bytes", "TEXT_BYTES"), ("text_max_codec_bytes", "WIRE_BYTES"), ("handle_max_bytes", "HANDLE_BYTES"),
                         ("prefix_max_bytes", "PREFIX_BYTES"), ("spot_max_abs", "SPOT_MOST"), ("max_region", "REGION_MOST"),
                     })
                Assert.That(lua.DoString("return require('lib.chat')." + name).Number, Is.EqualTo((double)limits[key]), key);
        }

        // ---- and a line's text. The vectors' skeletons, look-alikes and handles are the relay's alone: it names the players
        // and folds a Who's prefix itself, and folding needs Unicode's NFKD, which a mod's Lua has not.

        private static DynValue Normalize(Script lua, string text) =>
            lua.Call(lua.DoString("return require('lib.chat').normalize"), DynValue.NewString(text));

        [Test]
        public void TheRelaysTextPolicyIsOurs()
        {
            var lua = Libraries();
            int cases = 0;
            foreach (var c in Vectors()["normalize"])
            {
                string name = (string)c["name"];
                var got = Normalize(lua, (string)c["in"]);
                if (c["out"] != null) Assert.That(got.Type == DataType.String ? got.String : "refused", Is.EqualTo((string)c["out"]), name);
                else Assert.That(got.Type == DataType.Tuple ? got.Tuple[1].String : "kept", Is.EqualTo((string)c["refuse"]), name);
                cases++;
            }
            Assert.That(cases, Is.EqualTo(51));
        }

        /// <summary>Everything between the accents, spaces and joiners written out here, so that the rules hold without the vectors at hand.</summary>
        [TestCase("  a \t b  ", "a b")]
        [TestCase("hello", "hello")]
        [TestCase("a\u0000\u0007b\u200bc", "abc")]
        [TestCase("e\u0301\u0302\u0303x", "e\u0301\u0302x")]
        [TestCase("a\u200db", "ab")]
        [TestCase("\U0001f469\u200d\U0001f4bb!", "\U0001f469\u200d\U0001f4bb!")]
        [TestCase("\U0001f469\u200d", "\U0001f469")]
        [TestCase(" \u3000\u200b ", null)]
        [TestCase("", null)]
        public void ALineIsTidiedBeforeItIsSent(string text, string line)
        {
            var got = Normalize(Libraries(), text);
            if (line == null) Assert.That((got.Tuple[0].IsNil(), got.Tuple[1].String), Is.EqualTo((true, "empty")));
            else Assert.That(got.String, Is.EqualTo(line));
        }

        // ---- lib/regions.lua -----------------------------------------------------------------------------------------

        /// <summary>Services that know the macro dictionary and the place names, each in two languages.</summary>
        private sealed class Dictionary : ModNetServices, IModServices, IModPlaces
        {
            public string Language = "us";
            public bool Game = true;
            public int Asked;
            string IModServices.ReadMessage(string document, string key, out string error)
            {
                Asked++;
                error = Game ? null : "the game folder is unknown";
                return Game && document == "macro:macrodic" ? "{c:41}Region{03}" + key + "{raw:ff} " + Language : null;
            }
            public string PlaceName(int index) => Game ? "place " + index + " " + Language : null;
            public string PlaceLanguage => Language;
        }

        [Test]
        public void EveryPlaceIsInTheRegionOfTheRelaysTable()
        {
            var vectors = Vectors()["regions"];
            var services = new Dictionary();
            var lua = Libraries(services: services);
            var of = lua.DoString("return require('lib.regions').of");
            var places = vectors["by_place"].Select(x => (int)x).ToList();
            Assert.That(places.Count, Is.EqualTo(349));
            for (int i = 0; i < places.Count; i++) Assert.That(lua.Call(of, i).Number, Is.EqualTo(places[i]), "place " + i);
            foreach (var none in new[] { DynValue.Nil, DynValue.NewNumber(-1), DynValue.NewNumber(349), DynValue.NewNumber(1023) })
                Assert.That(lua.Call(of, none).Number, Is.EqualTo(0), none.ToString());
            var name = lua.DoString("return require('lib.regions').name");
            var names = vectors["names"].Select(x => (int)x[0] + "." + (int)x[1]).ToList();
            Assert.That(names.Count, Is.EqualTo(27));
            for (int i = 1; i < names.Count; i++) Assert.That(lua.Call(name, i).ToScalar().String, Is.EqualTo("Region " + names[i] + " us"), "region " + i);
        }

        [Test]
        public void ARegionsNameIsTheGamesOwnReadOnceInEachLanguage()
        {
            var services = new Dictionary { Game = false };
            var lua = Libraries(services: services);
            var name = lua.DoString("return require('lib.regions').name");
            var none = lua.Call(name, 1);
            Assert.That((none.Tuple[0].IsNil(), none.Tuple[1].String), Is.EqualTo((true, "the game folder is unknown")));
            foreach (int no in new[] { 0, 27, 31 }) Assert.That(lua.Call(name, no).Tuple[0].IsNil(), Is.True, "region " + no);
            services.Game = true;
            services.Asked = 0;
            foreach (string language in new[] { "us", "us", "jp", "us", "jp" })
            {
                services.Language = language;
                Assert.That(lua.Call(name, 1).ToScalar().String, Is.EqualTo("Region 13.1 " + language));
            }
            Assert.That(services.Asked, Is.EqualTo(2));
        }

        [Test]
        public void ARegionHoldsThroughBattlesLoadsAndPlacesOfNone()
        {
            // places 1 to 8 are region 1, 9 to 18 region 2, 0 none
            var lua = Libraries();
            lua.DoString("t = require('lib.regions').tracker() function at(now, place, bits) return t:tick(now, { place = place, scene = { bits = bits } }) end");
            (bool, int) At(int now, int? place, int bits = 0)
            {
                bool changed = lua.Call(lua.Globals["at"], now, place, bits).Boolean;
                return (changed, (int)lua.DoString("return t.region").Number);
            }
            Assert.That(At(0, null), Is.EqualTo((false, 0)), "no game yet");
            Assert.That(At(1000, 3), Is.EqualTo((false, 0)));
            Assert.That(At(3999, 4), Is.EqualTo((false, 0)), "another place of the same region does not start the wait again");
            Assert.That(At(4000, 4), Is.EqualTo((true, 1)));
            Assert.That(At(4016, 4), Is.EqualTo((false, 1)));
            Assert.That(At(5000, 9, 16), Is.EqualTo((false, 1)), "a load");
            Assert.That(At(9000, 9, 16), Is.EqualTo((false, 1)), "however long");
            Assert.That(At(9100, 9), Is.EqualTo((false, 1)));
            Assert.That(At(10000, 3), Is.EqualTo((false, 1)), "and back through the door");
            Assert.That(At(20000, 3), Is.EqualTo((false, 1)));
            Assert.That(At(20100, 0, 1), Is.EqualTo((false, 1)), "a battle");
            Assert.That(At(40000, null, 1), Is.EqualTo((false, 1)));
            Assert.That(At(40100, 0), Is.EqualTo((false, 1)), "a place of no region");
            Assert.That(At(60000, 0), Is.EqualTo((false, 1)));
            Assert.That(At(60100, null), Is.EqualTo((false, 1)));
            Assert.That(At(60200, 9), Is.EqualTo((false, 1)));
            Assert.That(At(63200, 9), Is.EqualTo((true, 2)));
        }

        [Test]
        public void WithoutThePlaceRegionChatSaysWhatItNeeds()
        {
            var lua = Libraries();
            var missing = lua.DoString("return require('lib.regions').missing");
            string Why(string state) => lua.Call(missing, lua.DoString("return " + state)).String;
            Assert.That(Why("{ place = 3 }"), Is.Null);
            Assert.That(Why("{}"), Is.EqualTo(lua.DoString("return ffxu.api").Number < 65 ? "Region chat needs a newer FFXU" : null));
        }
    }
}
