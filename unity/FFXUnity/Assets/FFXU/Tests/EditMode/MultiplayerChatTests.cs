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
        [TestCase("a\u202Eb", "ab")] // no other odd one: a pattern of Lua's sees the low byte alone, a full stop here
        [TestCase("a\u000b\u007fb\r\nc", "ab c")]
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

        /// <summary>A tracker of its own: At(now, place, bits) is a frame's tick, whether the region changed and which it is.</summary>
        private Func<int, int?, int, (bool, int)> Tracker()
        {
            var lua = Libraries();
            lua.DoString("t = require('lib.regions').tracker() function at(now, place, bits) return t:tick(now, { place = place, scene = { bits = bits } }) end");
            return (now, place, bits) =>
            {
                bool changed = lua.Call(lua.Globals["at"], now, place, bits).Boolean;
                return (changed, (int)lua.DoString("return t.region").Number);
            };
        }

        // places 1 to 8 are region 1, 9 to 18 region 2, 19 to 24 region 3, 25 to 48 region 4, 0 none
        private const int Fight = 1, Load = 16;

        [Test]
        public void ARegionHoldsThroughABattleAndNoneCountsLikeAnother()
        {
            var at = Tracker();
            Assert.That(at(0, null, 0), Is.EqualTo((false, 0)), "no game yet");
            Assert.That(at(1000, 3, 0), Is.EqualTo((false, 0)));
            Assert.That(at(3999, 4, 0), Is.EqualTo((false, 0)), "another place of the same region does not start the wait again");
            Assert.That(at(4000, 4, 0), Is.EqualTo((true, 1)));
            Assert.That(at(4016, 4, 0), Is.EqualTo((false, 1)), "said once");
            foreach (int? place in new int?[] { 9, 0, null })
            {
                Assert.That(at(5000, place, Fight), Is.EqualTo((false, 1)), "a battle");
                Assert.That(at(65000, place, Fight), Is.EqualTo((false, 1)), "however long");
            }
            Assert.That(at(70000, 0, 0), Is.EqualTo((false, 1)), "a place of no region");
            Assert.That(at(72999, null, 0), Is.EqualTo((false, 1)), "or no place at all, which is the same");
            Assert.That(at(73000, null, 0), Is.EqualTo((true, 0)));
            Assert.That(at(99000, 0, 0), Is.EqualTo((false, 0)));
            Assert.That(at(100000, 9, 0), Is.EqualTo((false, 0)));
            Assert.That(at(103000, 9, 0), Is.EqualTo((true, 2)));
        }

        [Test]
        public void ALoadThatPassesThroughOtherPlacesIsOneChangeAfterItsEnd()
        {
            var at = Tracker();
            at(0, 20, 0);
            Assert.That(at(3000, 20, 0), Is.EqualTo((true, 3)));
            // the game sets the place while the old room still stands, then the room loads: 26, 25, 26, a place of none and no place
            int now = 4000;
            foreach (var (place, bits) in new (int?, int)[] { (26, 0), (26, Load), (25, Load), (0, Load), (null, Load), (26, Load) })
                for (int i = 0; i < 90; i++) Assert.That(at(now += 30, place, bits), Is.EqualTo((false, 3)), "at " + now);
            // it stood there for 2,670 ms before the load, which count; the load itself does not, and 25 is of the same region
            Assert.That(at(now += 30, 26, 0), Is.EqualTo((false, 3)), "not where the load ends");
            Assert.That(at(now + 329, 25, 0), Is.EqualTo((false, 3)));
            Assert.That(at(now + 330, 26, 0), Is.EqualTo((true, 4)));
            // without the loading bit too, a place of none on the way is not sent
            now += 4000;
            foreach (int? place in new int?[] { 0, 20, null, 26 })
                for (int i = 0; i < 90; i++) Assert.That(at(now += 30, place, 0), Is.EqualTo((false, 4)), place + " at " + now);
        }

        /// <summary>A battle or a load began the three seconds again, so with one every 2.9 s a region never counted.</summary>
        [Test]
        public void ShortStaysBetweenBattlesAndLoadsAddUp([Values(Fight, Load)] int away)
        {
            var at = Tracker();
            at(0, 20, 0);
            Assert.That(at(3000, 20, 0), Is.EqualTo((true, 3)));
            // region 4 for 2.9 s, then 4 s away, and the rest of the three seconds after it
            int now = 10000;
            Assert.That(at(now, 26, 0), Is.EqualTo((false, 3)));
            Assert.That(at(now += 2900, 26, 0), Is.EqualTo((false, 3)));
            for (int i = 0; i < 40; i++) Assert.That(at(now += 100, 26, away), Is.EqualTo((false, 3)), "it does not count while away");
            Assert.That(at(now += 100, 26, 0), Is.EqualTo((false, 3)));
            Assert.That(at(now + 99, 27, 0), Is.EqualTo((false, 3)));
            Assert.That(at(now + 100, 27, 0), Is.EqualTo((true, 4)));
            // out of it into another region: that one starts from nothing
            now += 10000;
            at(now, 9, 0);
            at(now += 2900, 9, 0);
            at(now += 100, 9, away);
            Assert.That(at(now += 100, 3, 0), Is.EqualTo((false, 4)));
            Assert.That(at(now += 2999, 3, 0), Is.EqualTo((false, 4)), "another region");
            // and back where we count: what was held of the other is forgotten
            at(now += 100, 3, away);
            Assert.That(at(now += 100, 26, 0), Is.EqualTo((false, 4)));
            Assert.That(at(now += 100, 3, 0), Is.EqualTo((false, 4)));
            Assert.That(at(now + 2999, 3, 0), Is.EqualTo((false, 4)));
            Assert.That(at(now + 3000, 3, 0), Is.EqualTo((true, 1)));
        }

        [Test]
        public void ABorderWalkedBackAndForthIsNoChangeUntilOneSideHolds()
        {
            var at = Tracker();
            at(0, 8, 0);
            Assert.That(at(3000, 8, 0), Is.EqualTo((true, 1)));
            int now = 4000;
            for (int i = 0; i < 20; i++, now += 2900) Assert.That(at(now, i % 2 == 0 ? 9 : 8, 0), Is.EqualTo((false, 1)), "crossing " + i);
            Assert.That(at(now, 9, 0), Is.EqualTo((false, 1)));
            Assert.That(at(now + 2999, 10, 0), Is.EqualTo((false, 1)));
            Assert.That(at(now + 3000, 10, 0), Is.EqualTo((true, 2)));
        }

        // ---- the whole mod with a relay that chats -------------------------------------------------------------------

        private static readonly byte[] Token = Enumerable.Range(0xA0, 16).Select(i => (byte)i).ToArray();

        private static byte[] Welcome(uint id, ulong boot, uint features, string handle = "Tidus") => FakeRelay.Body(0x81, w =>
        {
            w.Write((ushort)2); w.Write(id); w.Write(50000ul); FakeRelay.Str(w, "hi"); w.Write(Token); w.Write(30000u); w.Write(features);
            FakeRelay.Str(w, handle);
            if ((features & 2) != 0) w.Write(boot);
        });

        private static byte[] HistoryDone(byte scope, ulong seq, byte region = 0) =>
            FakeRelay.Body(0x99, w => { w.Write(scope); w.Write(region); w.Write(seq); });

        /// <summary>A ChatSub as hex, for comparing with what was sent.</summary>
        private static string Sub(byte listen, byte region = 0, ushort room = 7, ulong world = 0, ulong haveRegion = 0) =>
            FakeRelay.Hex(FakeRelay.Body(0x13, w => { w.Write(listen); w.Write(region); w.Write(room); w.Write(world); w.Write(haveRegion); }));

        /// <summary>The bundled mod as it is, connected to a relay that is this test.</summary>
        private sealed class Player : IDisposable
        {
            public readonly ModNetServices Services;
            public readonly ModNetFakeDialer Dialer = new ModNetFakeDialer();
            public readonly ModState State = new ModState { Map = 7, Update = 1 };
            public readonly ModHost Host;
            public NetLink Link;
            public NetHello Hello;
            public double Now = 1000;
            public long MostSteps;
            private long _linkMs = 1000, _heardMs;
            private int _read;

            public Player(string dir, uint features = 7, ulong boot = 99, bool connect = true, bool chat = true, ModNetServices services = null, string settings = null)
            {
                Services = services ?? new ModNetServices();
                RemoteFigures.ClockForTest = () => Now;
                Host = new ModHost(Services, State, id => id == Id, () => Now / 1000)
                { StoreFolder = Path.Combine(dir, "stores"), SettingsFolder = settings, MonotonicMs = () => Now };
                Host.NetOpen = (address, hello) => { Hello = hello; return Link = new NetLink(Dialer, hello, () => _linkMs, () => 0.5, false); };
                Host.LoadAll(Path.Combine(dir, "mods"), Bundled);
                Assert.That(Mod.Running, Is.True, Mod.Error);
                Assert.That(Host.RunAction(Id, "window"), Is.Null);
                if (chat) Assert.That(Host.StepModSetting(Id, "chat", 1), Is.True);
                Frame(250);
                if (!connect) return;
                Click("lobby", "Connect");
                Frame();
                Greet(9, boot, features);
                Frame();
            }

            public ModHost.Mod Mod => Host.Find(Id);
            public ModWindow Window(string id) => Mod.OpenWindows.FirstOrDefault(w => w.Id == id);
            public string Text(string id) => Window(id) == null ? "" : string.Join("\n", Enumerable.Range(0, Window(id).Count).Select(i => Window(id).Items[i]).Select(Show));
            private static string Show(ModItem x) => x.Kind == ModItemKind.Table
                ? string.Join("\n", x.Columns.Select(c => "Head " + c.Label).Concat(x.Table.Select(r => "Line " + r.Cells[0].Text)))
                : x.Kind == ModItemKind.Tabs ? "Tabs " + string.Join(" | ", x.Tabs.Select(t => t.Label)) : x.Kind + " " + x.Text;

            /// <summary>The newest connection opens and the relay answers its Hello (or its Resume, refused first).</summary>
            public void Greet(uint id, ulong boot, uint features, bool refuse = false)
            {
                Dialer.Last.Events.Opened(Dialer.Last);
                Link.Pump();
                if (refuse) Dialer.Say(Link, new byte[] { NetType.ResumeFailed, 2 });
                Dialer.Say(Link, Welcome(id, boot, features));
                Frame();
                Frame();
            }

            public void Cut()
            {
                int dialled = Dialer.All.Count;
                Dialer.Last.Events.Lost(Dialer.Last, "cut");
                Link.Pump();
                Frame();
                // (a link that was lost within seconds of the last one is dialled again only after a wait)
                for (int i = 0; i < 200 && Dialer.All.Count == dialled; i++) Frame();
            }

            /// <summary>The link is back in the same session; nothing was lost on the way.</summary>
            public void Resume(uint id = 9)
            {
                Dialer.Last.Events.Opened(Dialer.Last);
                Link.Pump();
                Dialer.Say(Link, FakeRelay.Body(NetType.Resumed, w => { w.Write(id); w.Write(0ul); w.Write((ulong)Counted); w.Write((ulong)Heard + 1); w.Write(0u); }));
                Dialer.Say(Link, FakeRelay.Body(NetType.ResumeDone, w => w.Write((ulong)Heard)));
                Frame();
                Assert.That(Link.State, Is.EqualTo(NetState.Up));
            }

            /// <summary>What each side has counted in this session.</summary>
            private int Counted => Dialer.All.SelectMany(c => c.Written).Count(b => NetType.ClientCounted(b[0]));
            public int Heard;

            public void Say(params byte[][] bodies)
            {
                Dialer.Say(Link, bodies);
                Heard += bodies.Count(b => NetType.ServerCounted(b[0]));
                Frame();
                Frame();
            }

            public static byte[] Room(string code = "BCDF", params FakeRelay.Member[] more) => FakeRelay.RoomJoined(code, "Besaid", 4, 8, 7, 9, "{}",
                new[] { new FakeRelay.Member(7, "Yuna", 0xBA68C8FF), new FakeRelay.Member(9, "Tidus") }.Concat(more).ToArray());

            public void Join(string code = "BCDF", params FakeRelay.Member[] more) => Say(Room(code, more), FakeRelay.ReplayDone(0));

            public void Frame(double ms = 16)
            {
                Now += ms;
                _linkMs = 1000 + (long)Now;
                Link?.Pump();
                if (Link != null && _linkMs - _heardMs >= 1000)
                {
                    // the relay speaks every second (an empty LinkTable), or the link takes it for lost
                    _heardMs = _linkMs;
                    if (Dialer.All.Count > 0 && Link.State == NetState.Up) Dialer.Say(Link, FakeRelay.Body(0x94, w => w.Write((byte)0)));
                }
                Host.BeginFrame(); // as the player does: the count of UI calls starts again
                Host.PollNet();
                MostSteps = Math.Max(MostSteps, ModFrames.Fire(Host, Mod));
                Assert.That(Mod.Running, Is.True, Mod.Error);
            }

            public void Frames(int count, double ms = 16) { for (int i = 0; i < count; i++) Frame(ms); }

            /// <summary>The game's place, 0 for none; what FFXU gives a mod as ffxu.state.place.</summary>
            public void Place(int place, bool loading = false) => (State.Place, State.SceneBits) = (place, loading ? Load : 0);

            public void Click(string window, string button)
            {
                var w = Window(window);
                for (int i = 0; i < w.Count; i++)
                    if (w.Items[i].Kind == ModItemKind.Button && w.Items[i].Text == button) { Host.Click(w, i); return; }
                Assert.Fail("no button " + button + " in:\n" + Text(window));
            }

            private int Index(string id)
            {
                var w = Window("chat");
                for (int i = 0; w != null && i < w.Count; i++) if (w.Items[i].Id == id) return i;
                return -1;
            }
            public ModItem Item(string id) => Index(id) < 0 ? null : Window("chat").Items[Index(id)];
            public void Pick(string tabs, string tab) => Count(() => Host.ClickTab(Window("chat"), Index(tabs), tab));
            public void Card(int row) => Count(() => Host.ClickCard(Window("chat"), Index("players"), row));
            public string Field => Item("line")?.Input.Text;
            public void Type(string text) => Count(() => Host.InputChanged(Window("chat"), Item("line").Input, text));
            public void Enter() => Count(() => Host.InputSubmitted(Window("chat"), Item("line").Input));
            public void Key() => Count(() => Host.BoundKey(Id, "chat"));
            /// <summary>A handler that is not the frame's: its steps count too, and it must not stop the mod.</summary>
            private void Count(Action handler)
            {
                handler();
                MostSteps = Math.Max(MostSteps, Mod.Budget.Steps);
                Assert.That(Mod.Running, Is.True, Mod.Error);
            }
            /// <summary>The state byte of the newest Pose sent.</summary>
            public byte PoseState()
            {
                Link.Pump();
                return Dialer.All.SelectMany(c => c.Written).Last(b => b[0] == 0x06 && b[1] == 1)[11 + 28];
            }
            public void Stand()
            {
                State.HasLeader = true;
                State.LeaderModel = "c001"; State.LeaderKey = 1;
            }

            /// <summary>The mod's own chat messages since the last call, as hex.</summary>
            public List<string> Chat()
            {
                Link.Pump();
                var all = Dialer.All.SelectMany(c => c.Written).Where(b => b[0] >= 0x12 && b[0] <= 0x15).Select(FakeRelay.Hex).ToList();
                var fresh = all.Skip(_read).ToList();
                _read = all.Count;
                return fresh;
            }

            /// <summary>What the mod keeps of a scope, a line each: "Yuna: hello", or "* words" for a line of nobody's.</summary>
            public string[] Kept(int scope)
            {
                var list = Mod.Script.Call(Mod.Script.DoString("return function(s) local out = {} for i, l in ipairs(s) do out[i] = l.handle and l.handle .. ': ' .. l.text or '* ' .. l.text end return out end"),
                    Talk.Get("lines").Table.Get(DynValue.NewNumber(scope))).Table;
                return list.Values.Select(v => v.String).ToArray();
            }
            public Table Talk => Mod.Script.DoString("return require('lib.chat').talk").Table;

            public void Dispose() { Host.UnloadAll(); Host.WaitNetEnd(ModNetTestRelay.LimitMs); }
        }

        private const byte World = 2, Region = 1, Party = 0;
        /// <summary>The listen bit of who may write DMs, as the setting is until the player opens them.</summary>
        private const byte Dms = 0;

        [Test]
        public void ARelayThatDoesNotChatIsNeverSentChat()
        {
            using var p = new Player(_dir, features: 6);
            p.Join();
            p.Place(3);
            p.Frames(400);
            Assert.That(p.Host.StepModSetting(Id, "chat_world", 1), Is.True);
            p.Say(Said(World, 1, "who hears this"));
            Assert.That(p.Chat(), Is.Empty);
            Assert.That(p.Kept(World), Is.Empty);
        }

        [Test]
        public void TheSubscriptionSaysWhatIsHeardAndWhere()
        {
            using var p = new Player(_dir);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(1 + 2) }), "World and Region at once, and DMs from nobody until the player opens them");
            p.Frames(20);
            Assert.That(p.Chat(), Is.Empty, "once");
            Assert.That(p.Host.StepModSetting(Id, "chat_world", 1), Is.True);
            p.Frame();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(2) }));
            p.Host.StepModSetting(Id, "chat_region", 1);
            p.Frame();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(0) }));
            p.Host.StepModSetting(Id, "chat_dms", 1);
            p.Frame();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(8) }), "from the room");
            p.Host.StepModSetting(Id, "chat_dms", 1);
            p.Frame();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(4) }), "from anyone");
            p.Host.StepModSetting(Id, "chat_dms", 1);
            p.Frame();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(0) }), "from nobody");
            p.State.Map = 300;
            p.Frame();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(0, room: 300) }), "another room of the game");
            p.Place(3);
            p.Frames(200);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(0, 1, 300) }), "another region");
        }

        [Test]
        public void HistoryThenLiveComesOnceAcrossAResumeAndAReconnect()
        {
            using var p = new Player(_dir);
            p.Say(Said(World, 11, "one", flags: 1, seq: 4), Said(World, 12, "two", flags: 1, seq: 5), HistoryDone(World, 5));
            p.Say(Said(World, 12, "two", seq: 5), Said(World, 13, "three", seq: 6));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Yuna: one", "Yuna: two", "Yuna: three" }), "a line that came live too is one line");
            p.Chat();

            // a short outage: the relay catches us up by itself, and nothing fell out of its history
            p.Cut();
            p.Resume();
            p.Say(Said(World, 13, "three", flags: 1, seq: 6), Said(World, 14, "four", flags: 1, seq: 7), HistoryDone(World, 7));
            Assert.That(p.Kept(World).Skip(2), Is.EqualTo(new[] { "Yuna: three", "Yuna: four" }));
            Assert.That(p.Chat(), Is.Empty, "a resumed session is still subscribed");

            // a new session with the same relay: we say what we hold
            p.Cut();
            p.Greet(21, 99, 7, refuse: true);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, world: 7) }));
            p.Say(Said(World, 15, "five", flags: 1, seq: 8), HistoryDone(World, 8));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Yuna: one", "Yuna: two", "Yuna: three", "Yuna: four", "Yuna: five" }));
        }

        private const string Missed = "* Earlier messages were missed.";

        [Test]
        public void AGapIsSaidOnce()
        {
            using var p = new Player(_dir);
            p.Say(Said(World, 11, "old", flags: 1, seq: 40), HistoryDone(World, 40));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Yuna: old" }), "the first history begins where it begins");
            p.Cut();
            p.Resume();
            p.Say(Said(World, 12, "later", flags: 1, seq: 43), Said(World, 13, "and", flags: 1, seq: 50), HistoryDone(World, 50));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Yuna: old", Missed, "Yuna: later", "Yuna: and" }));
            p.Say(HistoryDone(World, 50));
            Assert.That(p.Kept(World).Length, Is.EqualTo(4));
            p.Say(HistoryDone(World, 60));
            Assert.That(p.Kept(World).Last(), Is.EqualTo(Missed), "lines too old to send again");
            // leaving World and coming back is a first subscription again
            p.Host.StepModSetting(Id, "chat_world", 1);
            p.Frame();
            p.Host.StepModSetting(Id, "chat_world", 1);
            p.Frame();
            Assert.That(p.Chat().Last(), Is.EqualTo(Sub(3, world: 60)));
            p.Say(Said(World, 14, "back", flags: 1, seq: 90), HistoryDone(World, 90));
            Assert.That(p.Kept(World).Skip(4), Is.EqualTo(new[] { Missed, "Yuna: back" }));
        }

        [Test]
        public void EachRegionHasItsOwnPlaceInItsHistory()
        {
            using var p = new Player(_dir);
            p.Place(3);
            p.Frames(200);
            Assert.That(p.Chat().Last(), Is.EqualTo(Sub(3, 1)));
            p.Say(Said(Region, 11, "besaid", region: 1, seq: 30), HistoryDone(Region, 30, 1));
            p.Place(9);
            p.Frames(200);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, 2) }), "what we hold of region 1 says nothing of region 2");
            p.Say(Said(Region, 12, "kilika", flags: 1, region: 2, seq: 5), HistoryDone(Region, 5, 2));
            p.Place(3);
            p.Frames(200);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, 1, haveRegion: 30) }));
            p.Say(Said(Region, 13, "again", flags: 1, region: 1, seq: 77), HistoryDone(Region, 77, 1));
            Assert.That(p.Kept(Region), Is.EqualTo(new[] { "Yuna: besaid", "Yuna: kilika", "Yuna: again" }), "a region left and joined again has no gap");
        }

        [TestCase(100ul, 7u)]
        [TestCase(0ul, 5u)]
        public void AnotherRelayStartsFromNothing(ulong boot, uint features)
        {
            using var p = new Player(_dir);
            p.Join();
            p.Say(Said(World, 11, "old", seq: 40), HistoryDone(World, 40), Said(Party, 12, "ours", seq: 3));
            p.Chat();
            p.Cut();
            p.Greet(21, boot, features, refuse: true);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3) }), "all of the history is asked for");
            p.Say(Said(World, 11, "new", flags: 1, seq: 9), HistoryDone(World, 9));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Yuna: old", "Yuna: new" }), "the same mid is another line there, and no gap is said");
            p.Join();
            Assert.That(p.Kept(Party), Is.Empty, "a room of the same code is another room");
        }

        [Test]
        public void ThePartysLinesAreTheRoomsOwn()
        {
            using var p = new Player(_dir);
            p.Say(Player.Room(), Said(Party, 21, "before you", flags: 1, seq: 1), FakeRelay.ReplayDone(0));
            p.Say(Said(Party, 22, "welcome", seq: 2));
            p.Say(FakeRelay.RoomLeft(0));
            Assert.That(p.Kept(Party), Is.EqualTo(new[] { "Yuna: before you", "Yuna: welcome" }), "still to be read");
            // the same room: its history has what we hold
            p.Say(Player.Room(), Said(Party, 21, "before you", flags: 1, seq: 1), Said(Party, 22, "welcome", flags: 1, seq: 2), FakeRelay.ReplayDone(0));
            Assert.That(p.Kept(Party).Length, Is.EqualTo(2));
            p.Say(FakeRelay.RoomLeft(0));
            p.Say(Player.Room("WXYZ"), Said(Party, 30, "other", flags: 1, seq: 1), FakeRelay.ReplayDone(0));
            p.Frame(); // a join waits for a frame that does not draw the chat's window: the two together are over the budget
            Assert.That(p.Kept(Party), Is.EqualTo(new[] { "Yuna: other" }));
            p.Say(FakeRelay.RoomLeft(0));
            p.Say(Player.Room(), Said(Party, 21, "before you", flags: 1, seq: 1), FakeRelay.ReplayDone(0));
            Assert.That(p.Kept(Party), Is.EqualTo(new[] { "Yuna: before you" }), "and back: what we let go of is taken again");
        }

        [Test]
        public void TwoHundredLinesOfAScopeAreKept()
        {
            using var p = new Player(_dir);
            for (int i = 1; i <= 260; i += 5) p.Say(Enumerable.Range(i, 5).Select(n => Said(World, (ulong)n, "line " + n, seq: (ulong)n)).ToArray());
            p.Frames(60);
            Assert.That(p.Kept(World).Length, Is.EqualTo(200));
            Assert.That((p.Kept(World).First(), p.Kept(World).Last()), Is.EqualTo(("Yuna: line 61", "Yuna: line 260")));
        }

        // ---- the window ----------------------------------------------------------------------------------------------

        private static string SayHex(byte scope, uint cid, string text, uint to = 0) =>
            FakeRelay.Hex(FakeRelay.Body(0x12, w => { w.Write(scope); w.Write(to); w.Write(cid); w.Write((byte)0); FakeRelay.Str(w, text); }));
        private static byte[] Refused(uint cid, byte reason, uint retry = 0) =>
            FakeRelay.Body(0x96, w => { w.Write(cid); w.Write(reason); w.Write(retry); });

        /// <summary>Loading has 100 ms, and past the free steps a busy machine alone can stop the mod there. What can wait is worked out at its first use.</summary>
        [Test]
        public void LoadingTheModStaysUnderTheFreeSteps()
        {
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0) { StoreFolder = Path.Combine(_dir, "stores") };
            host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            long steps = host.Find(Id).Budget.Steps;
            host.UnloadAll();
            TestContext.Out.WriteLine($"the mod loads in {steps} steps");
            Assert.That(steps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        /// <summary>Blocks as many names as the list takes less <paramref name="room"/>, without a word in a scope.</summary>
        private static void BlockMany(Player p, int room = 0) => p.Mod.Script.DoString(
            "local t = require('lib.chat').talk for i = 1, 256 - " + room + " do local why = t:block('Somebody number ' .. i, true) if why then error(why) end end");

        /// <summary>Loading read every stored name: 26,349 steps with a full list. All of them count from the first line on.</summary>
        [Test]
        public void LoadingWithAFullBlockListStaysUnderTheFreeSteps()
        {
            using (var p = new Player(_dir)) BlockMany(p);
            var host = new ModHost(new ModNetServices(), new ModState { Map = 7, Update = 1 }, id => id == Id, () => 0) { StoreFolder = Path.Combine(_dir, "stores") };
            host.LoadAll(Path.Combine(_dir, "mods"), Bundled);
            Assert.That(host.Find(Id).Running, Is.True, host.Find(Id).Error);
            long steps = host.Find(Id).Budget.Steps;
            host.UnloadAll();
            TestContext.Out.WriteLine($"with 256 names blocked the mod loads in {steps} steps");
            using (var p = new Player(_dir))
            {
                p.Say(Enumerable.Range(1, 256).Select(i => Said(World, (ulong)i, "hello", (uint)(100 + i), (i % 2 == 0 ? "Somebody number " : "SOMEBODY number ") + i, seq: (ulong)i)).ToArray());
                p.Frames(80);
                Assert.That(p.Kept(World), Is.Empty, "none was forgotten, the first line of each");
                Assert.That(p.Chat().Count(h => h.StartsWith("15", StringComparison.Ordinal)), Is.EqualTo(256), "and the relay is told of each");
                p.Say(Said(World, 1000, "me too", 7, seq: 1000));
                p.Key();
                Submit(p, "/block yuna");
                Assert.That(p.Kept(World).Last(), Is.EqualTo("* Your block list is full."));
                Submit(p, "/block somebody number 9");
                Assert.That(p.Kept(World).Last(), Is.EqualTo("* Blocked SOMEBODY number 9."), "a name that is on it takes no more room");
                Submit(p, "/unblock somebody number 9");
                Submit(p, "/block yuna");
                Assert.That(p.Kept(World).Last(), Is.EqualTo("* Blocked Yuna."), "room again");
                p.Frames(5);
                Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            }
            Assert.That(steps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        [Test]
        public void ChatIsAskedForOnlyWhenThePlayerTurnedItOn()
        {
            using (var p = new Player(_dir, chat: false, features: 6))
            {
                Assert.That(p.Hello.Features, Is.EqualTo(6u));
                p.Host.BoundKey(Id, "chat");
                p.Frames(30);
                Assert.That(p.Window("chat"), Is.Null, "no chat, no window");
            }
            using (var p = new Player(_dir))
            {
                Assert.That(p.Hello.Features, Is.EqualTo(7u));
                p.Frames(20);
                Assert.That(p.Window("chat"), Is.Not.Null);
            }
        }

        /// <summary>Off is off at once: the relay is told, the window and the lines over the heads go, and nothing brings chat back but the setting.</summary>
        [Test]
        public void TurningChatOffEndsItAtOnce()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Place(20);
            p.Join();
            p.Say(PoseOf(7, 1));
            p.Frames(220);
            p.Key();
            p.Say(Said(Party, 1, "hello"));
            Assert.That(Tags(), Does.Contain("hello"));
            p.Type(new string('\u62E1', 200)); // one that is still being tidied
            p.Enter();
            p.Chat();
            Assert.That(p.Host.StepModSetting(Id, "chat", 1), Is.True);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(0, 0, 0) }), "hears nothing, is nowhere, takes no DMs");
            Assert.That((p.Window("chat"), Tags()), Is.EqualTo(((ModWindow)null, "Yuna")));
            p.Place(30);
            p.State.Map = 300;
            p.Key();
            p.Say(Said(Party, 2, "still there?"), Said(World, 3, "anybody", seq: 9));
            p.Host.StepModSetting(Id, "chat_world", 1);
            p.Frames(300);
            Assert.That(p.Chat(), Is.Empty);
            Assert.That((p.Window("chat"), Tags()), Is.EqualTo(((ModWindow)null, "Yuna")));
            Assert.That(p.Kept(World), Is.Empty);
            // the link makes a new session by itself, with what it was opened with
            p.Cut();
            p.Greet(21, 99, 7, refuse: true);
            p.Frames(300);
            Assert.That(p.Chat(), Is.Empty);
            Assert.That(p.Window("chat"), Is.Null);
            // on again: this session may chat, so it does, at once
            p.Host.StepModSetting(Id, "chat_world", 1);
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(20);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub((byte)(1 + 2 + Dms), 4, 300) }));
            Assert.That(p.Window("chat"), Is.Not.Null);
        }

        /// <summary>Turned off while the link is away, the relay hears of it when the same session is back.</summary>
        [Test]
        public void TurningChatOffReachesTheRelayAfterAnOutageToo()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Chat();
            p.Cut();
            p.Host.StepModSetting(Id, "chat", 1);
            p.Resume();
            p.Frames(20);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(0, 0, 0) }), "once");
            p.Host.StepModSetting(Id, "chat", 1);
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(20);
            Assert.That(p.Chat(), Is.Empty, "on and off within a frame is nothing new");
        }

        /// <summary>Without chat asked for, a Welcome that says it all the same starts none.</summary>
        [Test]
        public void ChatThatNobodyAskedForIsNotTaken()
        {
            using var p = new Player(_dir, chat: false, features: 7);
            Assert.That(p.Hello.Features, Is.EqualTo(6u));
            p.Place(20);
            p.Say(Said(World, 1, "who asked"));
            p.Frames(300);
            Assert.That((p.Chat().Count, p.Window("chat"), p.Kept(World).Length), Is.EqualTo((0, (ModWindow)null, 0)));
            // turned on now: the relay was not asked for chat on this link, so it counts from the next Connect
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(300);
            Assert.That(p.Chat(), Is.Empty);
            Assert.That(p.Text("chat"), Does.Contain("Chat starts with your next connection."), "and the window says so (lane B621)");
            Assert.That(p.Item("todo"), Is.Null, "nothing to write with");
        }

        // ---- lane B621: asked for, the window is there, and without chat it says what is missing -----------------------

        /// <summary>The box of "Show the chat window" on the mod's page.</summary>
        private static bool Ticked(Player p) => p.Mod.Actions.Single(a => a.Id == "chat").Checked;
        private static void Tick(Player p) { Assert.That(p.Host.RunAction(Id, "chat"), Is.Null); p.Frames(20); }
        private static void NoStrayFields(Player p) => Assert.That(p.Services.Logs.Where(l => l.Contains("unknown field")), Is.Empty);

        /// <summary>The box came ticked while there was no window: the first press took the tick away, the second changed nothing to be seen.</summary>
        [Test]
        public void TheBoxIsTickedOnlyWhileThereIsAWindow()
        {
            using (var p = new Player(_dir, chat: false, features: 6))
            {
                p.Frames(30);
                Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "nobody asked");
                Tick(p);
                Assert.That((p.Window("chat") != null, Ticked(p)), Is.EqualTo((true, true)), "one press brings it");
                Tick(p);
                Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "and one takes it away");
                Tick(p);
                p.Host.CloseByPlayer(p.Window("chat"));
                p.Frames(100);
                Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "so does its [x]");
                NoStrayFields(p);
            }
            using (var p = new Player(_dir))
            {
                p.Frames(20);
                Assert.That((p.Window("chat") != null, Ticked(p)), Is.EqualTo((true, true)), "with chat it is there by itself");
                p.Host.StepModSetting(Id, "chat", 1);
                p.Frames(20);
                Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "Chat off takes both");
            }
        }

        [Test]
        public void AskedForWithoutALinkTheWindowSaysWhatIsMissing([Values] bool chat)
        {
            using var p = new Player(_dir, connect: false, chat: false);
            if (chat) p.Host.StepModSetting(Id, "chat", 1); else Tick(p);
            p.Frames(20);
            string text = p.Text("chat");
            if (chat) Assert.That(text, Does.Contain("Not connected to a relay.").And.Contain("press Connect").IgnoreCase);
            else Assert.That(text, Does.Contain("Chat is off.").And.Contain("Settings \u203a Mods \u203a Multiplayer").And.Contain("Connect"));
            Assert.That((p.Window("chat").Show & (ModShow.Field | ModShow.PcMenu)), Is.EqualTo(ModShow.Field | ModShow.PcMenu),
                "over the Esc menu too: both switches are in there");
            Assert.That((p.Item("todo"), p.Item("line"), p.Item("scope")), Is.EqualTo(((ModItem)null, (ModItem)null, (ModItem)null)), "no chat to work with");
            Assert.That(p.Hello, Is.Null, "asking opens no link");
            NoStrayFields(p);
        }

        /// <summary>The way to Connect is one press away when the multiplayer window is closed.</summary>
        [Test]
        public void TheWindowBringsTheMultiplayerWindowBack()
        {
            using var p = new Player(_dir, connect: false);
            p.Frames(20);
            const string button = "Show the multiplayer window";
            Assert.That(p.Text("chat"), Does.Not.Contain(button), "it is open");
            Assert.That(p.Host.RunAction(Id, "window"), Is.Null);
            p.Frames(20);
            Assert.That(p.Window("lobby"), Is.Null);
            p.Click("chat", button);
            p.Frames(20);
            Assert.That(p.Window("lobby"), Is.Not.Null);
            Assert.That(p.Mod.Actions.Single(a => a.Id == "window").Checked, Is.True);
            Assert.That(p.Text("chat"), Does.Not.Contain(button));
        }

        /// <summary>The owner's report of 2027-01-01: in a room, Chat off in Settings, and the option showed nothing.</summary>
        [Test]
        public void AskedForInARoomWithChatOffTheWindowSaysWhereToTurnItOn()
        {
            using var p = new Player(_dir, chat: false, features: 7);
            p.Stand();
            p.Place(20);
            p.Join();
            Tick(p);
            Assert.That(p.Text("chat"), Does.Contain("Chat is off.").And.Contain("Settings \u203a Mods \u203a Multiplayer").And.Contain("Connect again"));
            p.Say(Said(World, 1, "who asked"));
            p.Key();
            p.Place(30);
            p.State.Map = 300;
            p.Frames(300);
            Assert.That((p.Chat().Count, p.Kept(World).Length, p.Field), Is.EqualTo((0, 0, (string)null)), "nothing of chat goes out or comes in");
            // a battle and a scene take it away as they do the chat itself
            p.State.SceneBits = Fight;
            p.Frames(20);
            Assert.That(p.Window("chat"), Is.Null);
            p.State.SceneBits = 0;
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("Chat is off."));
            Assert.That(p.MostSteps, Is.LessThan(ModFrames.Most));
        }

        /// <summary>Turned on over a link that did not ask for chat: the window comes by itself, and the next Connect makes it the chat.</summary>
        [Test]
        public void TurnedOnWhileConnectedTheWindowSaysConnectAgainAndThenItIsTheChat()
        {
            using var p = new Player(_dir, chat: false, features: 7);
            p.Join();
            p.Frames(20);
            Assert.That(p.Window("chat"), Is.Null);
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("Chat starts with your next connection.").And.Contain("Disconnect"));
            Assert.That(Ticked(p), Is.True);
            p.Frames(300);
            Assert.That(p.Chat(), Is.Empty, "not a word of chat on this link");
            p.Click("lobby", "Disconnect");
            p.Frames(20, 100);
            Assert.That(p.Text("chat"), Does.Contain("Not connected to a relay."), "the window follows the link by itself");
            p.Click("lobby", "Connect");
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("Connecting"));
            Assert.That(p.Hello.Features, Is.EqualTo(7u));
            p.Greet(21, 99, 7);
            p.Frames(20);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(1 + 2) }));
            Assert.That(p.Text("chat"), Does.Contain("Tabs Party | Region | World | DM").And.Contain("Nothing said here yet.").And.Not.Contain("relay"));
            Assert.That((p.Item("todo") != null, Ticked(p)), Is.EqualTo((true, true)));
            // off and on again in this session, which may chat
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(20);
            Tick(p);
            Assert.That(p.Text("chat"), Does.Contain("Chat is off.").And.Contain("at once").And.Not.Contain("Connect"));
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(20);
            Assert.That(p.Item("todo"), Is.Not.Null);
            NoStrayFields(p);
        }

        /// <summary>Chat on, and a relay without it: said once in a run, and its [x] does not hide the chat of another relay.</summary>
        [Test]
        public void ARelayWithoutChatIsSaidOnceAndClosingThatHidesNoChat()
        {
            string settings = Path.Combine(_dir, "settings");
            using (var first = new Player(_dir, connect: false, settings: settings)) first.Frames(5);
            using var p = new Player(_dir, connect: false, chat: false, settings: settings);
            p.Frames(30);
            Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "Chat was on already: a start alone asks for nothing");
            void Connect(uint id, uint features)
            {
                p.Frames(20, 100);
                p.Click("lobby", "Connect");
                p.Frame();
                p.Greet(id, 99, features);
                p.Frames(20);
            }
            Connect(9, 6);
            Assert.That(p.Hello.Features, Is.EqualTo(7u));
            Assert.That(p.Text("chat"), Does.Contain("This relay has no chat."));
            p.Host.CloseByPlayer(p.Window("chat"));
            p.Frames(20);
            p.Click("lobby", "Disconnect");
            Connect(10, 6);
            Assert.That((p.Window("chat"), p.Chat().Count), Is.EqualTo(((ModWindow)null, 0)), "once is enough");
            Tick(p);
            Assert.That(p.Text("chat"), Does.Contain("This relay has no chat."), "whoever asks is told again");
            p.Host.CloseByPlayer(p.Window("chat"));
            p.Click("lobby", "Disconnect");
            Connect(11, 7);
            Assert.That(p.Item("todo"), Is.Not.Null, "a relay that chats: the chat is there");
        }

        /// <summary>Hidden by the player it stays hidden over a restart; turning Chat on or writing brings it back.</summary>
        [Test]
        public void AHiddenChatStaysHiddenUntilItIsAskedFor([Values("box", "key", "setting")] string by)
        {
            string settings = Path.Combine(_dir, "settings");
            using (var first = new Player(_dir, settings: settings))
            {
                first.Frames(20);
                first.Host.CloseByPlayer(first.Window("chat"));
                first.Frames(20);
                Assert.That((first.Window("chat"), Ticked(first)), Is.EqualTo(((ModWindow)null, false)));
            }
            using var p = new Player(_dir, chat: false, settings: settings);
            p.Frames(50);
            Assert.That((p.Hello.Features, p.Window("chat"), Ticked(p)), Is.EqualTo((7u, (ModWindow)null, false)));
            if (by == "box") Tick(p);
            else if (by == "key") p.Key();
            else { p.Host.StepModSetting(Id, "chat", 1); p.Host.StepModSetting(Id, "chat", 1); }
            p.Frames(20);
            Assert.That((p.Item("todo") != null, Ticked(p)), Is.EqualTo((true, true)));
        }

        /// <summary>Turning Chat on is the wish to see it, also where an old "hidden" is stored and there is no chat yet (lane B621, M1).</summary>
        [Test]
        public void ChatTurnedOnBeforeTheLinkIsSeenThoughItWasHidden([Values("close", "restart")] string then)
        {
            string settings = Path.Combine(_dir, "settings");
            using (var first = new Player(_dir, settings: settings))
            {
                first.Frames(20);
                first.Host.CloseByPlayer(first.Window("chat"));
                first.Host.StepModSetting(Id, "chat", 1);
                first.Frames(20);
                Assert.That(first.Mod.Script.DoString("return ffxu.store.chat_shown").Boolean, Is.False, "hidden is kept");
            }
            var p = new Player(_dir, connect: false, chat: false, settings: settings);
            try
            {
                p.Frames(20);
                Assert.That(p.Window("chat"), Is.Null);
                p.Host.StepModSetting(Id, "chat", 1);
                p.Frames(20);
                Assert.That(p.Text("chat"), Does.Contain("Not connected to a relay."));
                if (then == "close") p.Host.CloseByPlayer(p.Window("chat"));
                else
                {
                    p.Dispose();
                    p = new Player(_dir, connect: false, chat: false, settings: settings);
                }
                p.Frames(20);
                Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "no notice now");
                p.Click("lobby", "Connect");
                p.Frame();
                p.Greet(9, 99, 7);
                p.Frames(20);
                Assert.That(p.Hello.Features, Is.EqualTo(7u));
                Assert.That((p.Item("todo") != null, Ticked(p)), Is.EqualTo((true, true)), "the chat is there");
            }
            finally { p.Dispose(); }
        }

        /// <summary>A relay that was asked and has no chat is not worth another Connect, with Chat off as well (lane B621, m2).</summary>
        [Test]
        public void WithChatOffARelayKnownToHaveNoneIsSaidToHaveNone()
        {
            using var p = new Player(_dir, features: 6);
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("This relay has no chat."));
            p.Host.StepModSetting(Id, "chat", 1);
            p.Frames(20);
            Assert.That((p.Window("chat"), Ticked(p)), Is.EqualTo(((ModWindow)null, false)), "Chat off takes the window");
            Tick(p);
            Assert.That(p.Text("chat"), Does.Contain("This relay has no chat.").And.Not.Contain("Connect again"));
            p.Click("lobby", "Disconnect");
            p.Frames(20, 100);
            Assert.That(p.Text("chat"), Does.Contain("Chat is off.").And.Contain("then press Connect"), "another relay may have it");
            Assert.That(p.Chat(), Is.Empty);
        }

        /// <summary>On a real panel: whole on the screen where it comes up, and where it comes back after a drag and on a smaller screen.</summary>
        [Test]
        public void TheWindowIsNeverOffTheScreen([Values] bool granted)
        {
            using var p = new Player(_dir, features: granted ? 7u : 6u);
            using var panel = new BattleMenuListFitTests.LayoutHost();
            var layer = new UnityEngine.UIElements.VisualElement();
            panel.Root.Add(layer);
            var views = new ModWindows(p.Host);
            try
            {
                views.AttachForTest(layer);
                void Whole(int width, int height, string what)
                {
                    layer.style.width = width; layer.style.height = height;
                    for (int i = 0; i < 8; i++)
                    {
                        p.Frame(250);
                        views.TickAnchored(new FFXU.Api.Snapshot(), hidden: false, battle: false, gameMenu: false, now: p.Now / 1000, paused: false);
                        panel.LayoutAt(width, height, 1f);
                    }
                    var root = views.RootOfForTest(p.Window("chat"));
                    var (at, all) = (root.worldBound, layer.worldBound);
                    TestContext.Out.WriteLine($"{what}: {at} in {all}");
                    Assert.That(root.resolvedStyle.display, Is.EqualTo(UnityEngine.UIElements.DisplayStyle.Flex), what);
                    Assert.That(at.width > 100f && at.height > 40f, Is.True, what + ": " + at);
                    Assert.That(at.xMin >= all.xMin && at.yMin >= all.yMin && at.xMax <= all.xMax && at.yMax <= all.yMax, Is.True, what + ": " + at);
                }
                void Again() { Tick(p); Assert.That(p.Window("chat"), Is.Null); Tick(p); }
                p.Frames(20); // (it stood there before the link did: the chat takes its place with the next drawing, 200 ms at most)
                Assert.That(p.Item("todo") != null, Is.EqualTo(granted));
                Whole(1600, 900, "first");
                Assert.That(views.DragWindowForTest(p.Window("chat"), 5000, 5000), Is.True);
                Whole(1600, 900, "dragged to the corner");
                Again();
                Whole(1600, 900, "opened again");
                Again();
                Whole(1000, 600, "opened again on a smaller screen");
            }
            finally { views.Dispose(); }
        }

        /// <summary>Both switches are in the Esc menu, and a window of the field alone is hidden there: the answer has to stand over it.</summary>
        [Test]
        public void WhatIsMissingStandsOverTheEscMenu()
        {
            using var p = new Player(_dir, chat: false, features: 7);
            using var panel = new BattleMenuListFitTests.LayoutHost();
            UnityEngine.UIElements.VisualElement Layer()
            {
                var made = new UnityEngine.UIElements.VisualElement();
                made.style.position = UnityEngine.UIElements.Position.Absolute;
                made.style.width = 1600; made.style.height = 900;
                panel.Root.Add(made);
                return made;
            }
            UnityEngine.UIElements.VisualElement field = Layer(), menu = Layer();
            var views = new ModWindows(p.Host);
            try
            {
                views.AttachForTest(field, menu);
                (bool Shown, bool OverTheMenu) Look(bool open)
                {
                    p.State.SceneBits = open ? Menu : 0;
                    for (int i = 0; i < 4; i++)
                    {
                        p.Frame(250);
                        views.SetPcMenu(open, false);
                        views.TickAnchored(new FFXU.Api.Snapshot(), hidden: open, battle: false, gameMenu: false, now: p.Now / 1000, paused: false);
                        panel.LayoutAt(1600, 900, 1f);
                    }
                    var root = views.RootOfForTest(p.Window("chat"));
                    return (root.resolvedStyle.display == UnityEngine.UIElements.DisplayStyle.Flex && root.worldBound.height > 40f, root.parent == menu);
                }
                p.State.SceneBits = Menu; // the player is in the menu, and ticks the box there
                Assert.That(p.Host.RunAction(Id, "chat"), Is.Null);
                Assert.That(Look(open: true), Is.EqualTo((true, true)), "at once, over the menu");
                Assert.That(Look(open: false), Is.EqualTo((true, false)), "and on the field after it");
            }
            finally { views.Dispose(); }
        }

        private const int Menu = 2, Cutscene = 4, Dialog = 8, Nobody = 32;

        /// <summary>In a scene the window stood on FFXU's own Skip cutscene button (both in the lower left). A subtitle turns the cutscene bit off.</summary>
        [Test]
        public void TheWindowIsAwayInCutscenesAndBattles()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join();
            void Now(int bits, bool control) { p.State.SceneBits = bits; p.State.Control = control; p.Frame(); }
            p.Place(20);
            Now(0, true);
            p.Frames(20);
            Assert.That(p.Window("chat"), Is.Not.Null);
            foreach (var (what, begins, during) in new[]
                     {
                         ("a scene", Cutscene, new[] { Cutscene, Dialog, Cutscene, Cutscene + Load, Load, Dialog, Cutscene + Menu, Menu, Cutscene }),
                         ("a scene that begins with words", Dialog, new[] { Cutscene, Dialog }), ("one without the player's character", Nobody, new[] { Nobody + Dialog, Nobody }),
                         ("a battle", Fight, new[] { Fight + Dialog, Fight, Menu + Nobody }), // (the results page)
                     })
            {
                p.Key();
                p.Type("half a li");
                Now(begins, false);
                Assert.That(p.Window("chat"), Is.Null, what + ": at once");
                foreach (int bits in during)
                {
                    Now(bits, false);
                    p.Key();
                    p.Say(Said(World, (ulong)p.Now, "still here", seq: (ulong)p.Now));
                    p.Frames(20);
                    Assert.That(p.Window("chat"), Is.Null, $"{what}, {bits}");
                }
                Assert.That(p.PoseState() & 64, Is.EqualTo(0), "and nobody is told that we type");
                Now(0, true);
                p.Frames(20);
                Assert.That(p.Window("chat"), Is.Not.Null, what + ": back after it");
                Assert.That(p.Text("chat"), Does.Contain("still here"));
                Assert.That(p.Field, Is.Null, "without a field nobody asked for");
                p.Key();
                Assert.That(p.Field, Is.EqualTo("half a li"), "what was begun is not lost");
            }
            // what is no scene: a sign read with the control, a load on the way, the menu (FFXU hides the window there by itself)
            foreach (int bits in new[] { Dialog, Load, Cutscene + Load, Menu })
            {
                Now(bits, bits == Dialog);
                p.Frames(20);
                Assert.That((p.Window("chat") != null, p.Field), Is.EqualTo((true, "half a li")), "bits " + bits);
            }
        }

        /// <summary>Bits that say nothing of their own go by what came before, and that is noted with the chat hidden too (lane B621, m1).</summary>
        [TestCase(Fight, Menu + Nobody, TestName = "TheKeyOpensNoHiddenChatOnTheResultsPage")]
        [TestCase(Cutscene, Cutscene + Load, TestName = "TheKeyOpensNoHiddenChatInALoadOfAScene")]
        [TestCase(Cutscene, Cutscene + Menu, TestName = "TheKeyOpensNoHiddenChatInAMenuOfAScene")]
        public void TheKeyOpensNoHiddenChat(int begins, int then)
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join();
            p.Frames(20);
            p.Host.CloseByPlayer(p.Window("chat"));
            p.Frames(20);
            p.State.SceneBits = begins;
            p.Frames(20); // (no key here: a press looks for itself where we are, and would note it)
            p.State.SceneBits = then;
            p.Frames(20);
            p.Key();
            p.Frames(20);
            Assert.That((p.Window("chat"), Ticked(p), p.PoseState() & 64), Is.EqualTo(((ModWindow)null, false, 0)));
            p.State.SceneBits = 0;
            p.Frames(20);
            Assert.That(p.Window("chat"), Is.Null, "still hidden after it");
            p.Key();
            p.Frames(20);
            Assert.That((p.Field != null, Ticked(p)), Is.EqualTo((true, true)), "on the field the key brings it");
        }

        /// <summary>The key was heard in a battle, where the window is not to be seen, and opened a field for later.</summary>
        [Test]
        public void TheKeyDoesNothingInABattleOrAScene([Values(Fight, Cutscene, Fight + Cutscene)] int bits)
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join();
            p.Frames(20);
            p.State.SceneBits = bits;
            p.Key(); // before any frame saw it
            p.Frames(20);
            p.Key();
            p.Frames(20);
            Assert.That((p.Window("chat"), p.PoseState() & 64), Is.EqualTo(((ModWindow)null, 0)));
            p.State.SceneBits = 0;
            p.Frames(20);
            Assert.That((p.Window("chat") != null, p.Field), Is.EqualTo((true, (string)null)));
            Assert.That(p.Item("todo").Tabs.First(t => t.Id == "write").Active, Is.False);
        }

        [Test]
        public void WhatIsWrittenIsSaidInTheScopeThatIsOpen()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(20);
            p.Chat();
            Assert.That(p.Field, Is.Null, "no field before it is asked for");
            p.Host.BoundKey(Id, "chat");
            Assert.That(p.Field, Is.EqualTo("/"), "the key itself, for a command");
            p.Type("  hello   there ");
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(World, 1, "hello there") }));
            Assert.That(p.Field, Is.EqualTo(""), "and the field is ready for the next");
            p.Say(Said(World, 50, "hello there", from: 9, handle: "Tidus", cid: 1));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Tidus: hello there" }), "it stands there when the relay says it");
            p.Pick("scope", "0");
            p.Type("to the party");
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(Party, 2, "to the party") }));
            p.Type("   ");
            p.Enter();
            Assert.That(p.Field, Is.Null, "an empty line closes it");
            Assert.That(p.Chat(), Is.Empty);
            p.Host.WindowKey(p.Window("chat"), "Enter");
            Assert.That(p.Field, Is.Null, "Enter over the window does not open it: the game gets the same press as its Confirm");
        }

        /// <summary>The key that opens the field is not typed, so "/block yuna" went out as "block yuna", for everybody to read.</summary>
        [Test]
        public void TheSlashThatOpensTheFieldStandsInIt()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(20);
            p.Chat();
            void TypeOn(string more) => p.Type(p.Field + more);
            p.Key();
            TypeOn("block yuna");
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Block(7, 1) }), "a command, and nothing said");
            Assert.That((p.Kept(World).Last(), p.Field), Is.EqualTo(("* Blocked Yuna.", "")));
            // the field is there without the keys (Esc, a click elsewhere)
            p.Key();
            Assert.That(p.Field, Is.EqualTo("/"));
            p.Type("");
            p.Key();
            Assert.That(p.Field, Is.EqualTo("/"), "the player took it out before");
            p.Frames(20);
            Assert.That(p.Field, Is.EqualTo("/"));
            // what is being written stays as it is
            p.Type("half a li");
            p.Key();
            Assert.That(p.Field, Is.EqualTo("half a li"));
            p.Type("/");
            p.Key();
            Assert.That(p.Field, Is.EqualTo("/"), "one is enough");
            // alone it is an empty line
            p.Enter();
            Assert.That((p.Field, p.Chat().Count, p.Kept(World).Last()), Is.EqualTo(((string)null, 0, "* Blocked Yuna.")));
            // a button types nothing, and what is written after one is a line
            p.Pick("todo", "write");
            Assert.That(p.Field, Is.EqualTo(""));
            p.Key();
            p.Pick("todo", "who");
            p.Say(WhoList(1, (12, "Auron", 0, 2)));
            p.Frames(20);
            p.Card(1);
            p.Pick("player", "dm");
            Assert.That(p.Field, Is.EqualTo(""));
            TypeOn("hello you");
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { Who(""), SayHex(3, 1, "hello you", to: 12) }));
            p.Pick("scope", "2");
            // a line that is to be said and kept the slash is not lost, and the way out is named
            p.Key();
            TypeOn("hello there");
            p.Enter();
            Assert.That((p.Field, p.Chat().Count), Is.EqualTo(("/hello there", 0)));
            Assert.That(p.Kept(World).Last(), Does.StartWith("* There are /who").And.Contain("take the / away"));
        }

        private sealed class SlashIsTaken : ModNetServices, IModServices
        {
            string IModServices.BindKey(string modId, string modName, string name, string key, string label) => key == "Slash" ? "Slash is held by another mod" : null;
        }

        /// <summary>With / in another mod's hands the field opens with L, which begins no command.</summary>
        [Test]
        public void AnotherKeyThatOpensTheFieldPutsNothingInIt()
        {
            using var p = new Player(_dir, services: new SlashIsTaken());
            p.Frames(20);
            Assert.That(p.Item("todo").Tabs[0].Label, Is.EqualTo("Write (L)"));
            p.Key();
            Assert.That(p.Field, Is.EqualTo(""));
        }

        private const string Sentence = "I am at the travel agency by the lake now, come over when you are done with the temple and bring the others along, "
            + "we can go on to the woods together after that if nobody has to leave early tonight, ok?";

        /// <summary>What a field can hold when Enter is pressed: a line in letters, 256 units of emoji, and what takes most work a character.</summary>
        private static readonly string[] LongLines =
        {
            Sentence.Substring(0, 199) + "!", string.Concat(Enumerable.Repeat("\U0001F600", 128)), new string('\u62E1', 200),
            string.Concat(Enumerable.Repeat("\U0001F469\u200d", 85)), string.Concat(Enumerable.Repeat("e\u0301\u200d ", 64)), string.Concat(Enumerable.Repeat("a\u200b", 128)),
            "/dm " + string.Concat(Enumerable.Repeat("a ", 126)), "/dm " + string.Concat(Enumerable.Repeat("\u00e9 ", 126)), "/block " + new string('\u62E1', 249),
        };

        /// <summary>Enter on a long line did all its tidying at once, went over the budget of its handler and stopped the mod.</summary>
        [Test]
        public void EnterOnALongLineStaysUnderTheFreeSteps([Values(0, 1, 2, 3, 4, 5, 6, 7, 8)] int which)
        {
            string text = LongLines[which];
            using var p = new Player(_dir);
            p.Join("BCDF", Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray());
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            p.Chat();
            p.MostSteps = 0;
            p.Type(text);
            p.Enter();
            long enter = p.MostSteps;
            p.Frames(40);
            TestContext.Out.WriteLine($"Enter on {text.Length} units, no. {which}: {enter} steps, the most in a handler or frame after it {p.MostSteps}");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps / 2), "far from the free steps, whatever else a frame does");
            if (text[0] == '/') return;
            var line = Normalize(p.Mod.Script, text);
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(Party, 1, line.String) }));
            Assert.That(p.Field, Is.EqualTo(""));
        }

        [Test]
        public void LinesThatTakeFramesToTidyGoOutInTheOrderTheyWereWritten()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            p.Chat();
            string[] lines = { new string('\u62E1', 200), "plain", "\u00e9t\u00e9" };
            foreach (string line in lines) { p.Type(line); p.Enter(); }
            p.Type("the next");
            p.Pick("scope", "2");
            p.Frames(40);
            Assert.That(p.Chat(), Is.EqualTo(lines.Select((line, i) => SayHex(Party, (uint)i + 1, line))), "to the scope that was open at each Enter");
            Assert.That(p.Field, Is.EqualTo("the next"), "what is written meanwhile stays");
            // one that cannot go comes back
            p.Type("");
            p.Type(new string('\u62E1', 201));
            p.Enter();
            p.Frames(40);
            Assert.That(p.Chat(), Is.Empty);
            Assert.That((p.Field, p.Kept(World).Last()), Is.EqualTo((new string('\u62E1', 201), "* That line is too long.")));
            p.Type("\u3000\u200b");
            p.Enter();
            p.Frames(40);
            Assert.That(p.Field, Is.Null, "nothing in it closes the field");
        }

        /// <summary>Everybody walks and talks, history comes in, and the player writes long lines all the while.</summary>
        [Test]
        public void LongLinesWrittenInAFloodStayUnderTheFreeSteps()
        {
            using var p = new Player(_dir);
            p.Stand();
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray();
            p.Join("BCDF", more);
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            p.Chat();
            p.MostSteps = 0;
            ulong seq = 1;
            for (int i = 0; i < 400; i++)
            {
                p.Dialer.Say(p.Link, more.Select(m => PoseOf(m.Id, seq++)).Concat(Enumerable.Range(0, 3).Select(n => Said(i % 2 == 0 ? World : Party, seq, "a line of words", more[n].Id, more[n].Name, seq: seq++))).ToArray());
                if (i % 25 == 0) { p.Type(LongLines[i / 25 % 6]); p.Enter(); }
                if (i % 25 == 20) { p.Type((i % 50 == 20 ? "/block " : "/unblock ") + more[1].Name); p.Enter(); }
                p.Frame(33);
            }
            p.Frames(60);
            TestContext.Out.WriteLine($"long lines and blocks written in a flood: most {p.MostSteps} steps");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            Assert.That(p.Chat().Count(h => h.StartsWith("12", StringComparison.Ordinal)), Is.EqualTo(16), "each of them went out");
        }

        /// <summary>The most the relay lets a room say at once (its party and region bursts, 5 and 3 lines a member, and World's 10), everybody walking on.</summary>
        private static byte[][] Burst(FakeRelay.Member[] more, ref ulong seq)
        {
            ulong q = seq;
            byte[] Line(byte scope, int n) => Said(scope, q, "a line of words", more[n % more.Length].Id, more[n % more.Length].Name, region: scope == Region ? (byte)3 : (byte)0, seq: q++);
            var all = Enumerable.Range(0, 5 * more.Length).Select(n => Line(Party, n)).Concat(Enumerable.Range(0, 10).Select(n => Line(World, n)))
                .Concat(Enumerable.Range(0, 3 * more.Length).Select(n => Line(Region, n))).ToArray();
            seq = q;
            return all;
        }

        /// <summary>
        /// A /dm that takes frames to tidy, to somebody met, drew the window in the step that finished it, which nothing
        /// counted: 20,170 steps in a full room, and the mod was stopped. <paramref name="extra"/>: poses one member sends a frame besides.
        /// <paramref name="lines"/>: so many written one after another, each to somebody else (18,528 steps before taking held the chat's part back).
        /// </summary>
        [Test]
        public void ALongDmWrittenInAFullRoomsBurstsStaysUnderTheFreeSteps([Values(1, 2, 3)] int lines, [Values(0, 9)] int extra, [Values(16, 33, 66, 100)] int ms)
        {
            using var p = new Player(_dir);
            p.Stand();
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray();
            p.Join("BCDF", more);
            p.Place(20);
            p.Frames(220);
            ulong seq = 1;
            for (int i = 0; i < 28; i++) p.Say(Enumerable.Range(0, 8).Select(n => Said(3, seq, "see you by the lake at noon", more[(i + n) % 6].Id, more[(i + n) % 6].Name, seq: seq++, to: 9)).ToArray());
            p.Frames(40);
            p.Key();
            p.Chat();
            p.MostSteps = 0;
            var sent = new List<string>();
            double walked = 0;
            for (int i = 0; i < 40 * 16; i++)
            {
                var bodies = new List<byte[]>();
                if ((walked += ms * 15 / 1000.0) >= 1) { walked--; bodies.AddRange(more.Select(m => PoseOf(m.Id, seq++))); }
                bodies.AddRange(Enumerable.Range(0, extra).Select(_ => PoseOf(more[0].Id, seq++)));
                if (i % 40 == 0) bodies.AddRange(Burst(more, ref seq));
                int round = i / 40;
                if (i % 40 == 1 + round % 8) p.Pick("scope", "0");
                for (int n = 0; i % 40 == 1 + round % 8 && n < lines; n++)
                {
                    var to = more[(round + n) % 6];
                    string text = string.Concat(Enumerable.Repeat("\u00e9 ", 30 + 2 * round));
                    p.Type("/dm " + to.Name + " " + text);
                    p.Enter();
                    sent.Add(SayHex(3, (uint)sent.Count + 1, text.TrimEnd(), to.Id));
                }
                p.Dialer.Say(p.Link, bodies.ToArray());
                p.Frame(ms);
            }
            p.Frames(60);
            TestContext.Out.WriteLine($"long /dm lines in bursts, {lines} at once, 16 in the room, {extra} poses more, {ms} ms: most {p.MostSteps} steps");
            Assert.That(p.Chat().Where(h => h.StartsWith("12", StringComparison.Ordinal)), Is.EqualTo(sent), "each went out, to the one it names");
            Assert.That(p.Item("head").Text, Does.StartWith("With " + more[(15 + lines - 1) % 6].Name), "and the DM page is open");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        /// <summary>A bucket of the relay's: it refills at a rate and holds its burst.</summary>
        private sealed class Bucket
        {
            private readonly double _rate, _most;
            private double _has;
            public Bucket(double rate, double most) { _rate = rate; _most = _has = most; }
            public void Pass(double seconds) => _has = Math.Min(_most, _has + _rate * seconds);
            public bool Has(double n = 1) => _has >= n;
            public bool Take(double n = 1) { if (_has < n) return false; _has -= n; return true; }
        }

        /// <summary>What a room may say, by the relay's chat buckets (its document, 6.6): party, region and World a member, and World's own.</summary>
        private sealed class Talkers
        {
            private readonly FakeRelay.Member[] _who;
            private readonly Bucket[] _party, _region, _world;
            private readonly Bucket _all = new Bucket(5, 10);
            private int _said;
            public Talkers(FakeRelay.Member[] who)
            {
                _who = who;
                Bucket[] Each(double rate, double most) => who.Select(_ => new Bucket(rate, most)).ToArray();
                (_party, _region, _world) = (Each(2, 5), Each(1, 3), Each(1 / 3.0, 2));
            }
            public void Pass(double seconds) { foreach (var b in _party.Concat(_region).Concat(_world).Append(_all)) b.Pass(seconds); }
            /// <summary>All that they may say now, every line another one.</summary>
            public IEnumerable<byte[]> All(ulong seq)
            {
                byte[] Line(byte scope, int k) => Said(scope, seq, "a line of words " + ++_said, _who[k].Id, _who[k].Name, region: scope == Region ? (byte)3 : (byte)0, seq: seq++);
                for (int k = 0; k < _who.Length; k++)
                {
                    while (_party[k].Take()) yield return Line(Party, k);
                    while (_region[k].Take()) yield return Line(Region, k);
                    while (_all.Has() && _world[k].Take()) { _all.Take(); yield return Line(World, k); }
                }
            }
        }

        /// <summary>
        /// The same as MultiplayerModTests' OneSenderAtTheRelaysLimitsNeitherStopsTheModNorClosesTheLink with chat, everybody walking and
        /// saying all the relay lets them, at once every <paramref name="pause"/> seconds or as soon as they may. Taking messages came
        /// to 17,600 steps where 15,775 were counted, the chat's own part of the frame came on top, and at 20,000 the mod was stopped (review 3).
        /// </summary>
        [Test]
        public void OneSenderAtTheRelaysLimitsWithChatNeitherStopsTheModNorClosesTheLink(
            [Values("relays of 3,000 bytes", "SetState", "small relays and one of 64 KiB", "leaving and joining")] string what,
            [Values(10, 30)] int fps, [Values(8, 16)] int count, [Values(0, 3)] int pause)
        {
            using var p = new Player(_dir);
            p.Stand();
            var more = Enumerable.Range(20, count - 2).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray();
            p.Join("BCDF", more);
            p.Place(20);
            p.Frames(220);
            p.Key();
            p.Pick("scope", "0");
            p.Chat();
            var flooder = more[0];
            ulong seq = 1;
            byte[] State(int i) => FakeRelay.MemberUpdated(new FakeRelay.Member(flooder.Id, flooder.Name) { Ready = (byte)(i % 2) });
            byte[] Of(int bytes) => FakeRelay.Relayed(flooder.Id, 1, 0, seq++, new byte[bytes]);
            byte[] One(int i) => what switch
            {
                "relays of 3,000 bytes" => Of(3000),
                "SetState" => State(i),
                "leaving and joining" => (i % 3) switch
                {
                    0 => FakeRelay.MemberLeft(flooder.Id, 0),
                    1 => FakeRelay.MemberJoined(flooder),
                    _ => FakeRelay.Relayed(flooder.Id, 0xF0, 1, seq++, new byte[20]),
                },
                _ => i % 40 == 0 ? Of(65000) : i % 2 == 0 ? State(i) : Of(2700),
            };
            Bucket messages = new Bucket(300, 600), bytes = new Bucket(1 << 20, 2 << 20);
            var talkers = new Talkers(more);
            // at 10 frames a second the first burst takes its time: long enough to see that what waits goes down
            int next = 0, early = 0, own = 0, seconds = fps == 10 ? 55 : 25;
            double walked = 0;
            byte[] waiting = One(0);
            p.MostSteps = 0;
            for (int frame = 0; frame < seconds * fps; frame++)
            {
                var bodies = new List<byte[]>();
                while (bytes.Has(waiting.Length) && messages.Take())
                {
                    bytes.Take(waiting.Length);
                    bodies.Add(waiting);
                    waiting = One(++next);
                }
                for (walked += 15.0 / fps; walked >= 1; walked--) bodies.AddRange(more.Skip(1).Select(m => PoseOf(m.Id, seq++)));
                if (pause == 0 || frame % (pause * fps) == 0) { var said = talkers.All(seq).ToArray(); seq += (ulong)said.Length; bodies.AddRange(said); }
                if (frame % (5 * fps) == 2 * fps) bodies.Add(Said(Party, seq, "our own line " + ++own, 9, "Tidus", seq: seq++));
                messages.Pass(1.0 / fps);
                bytes.Pass(1.0 / fps);
                talkers.Pass(1.0 / fps);
                p.Dialer.Say(p.Link, bodies.ToArray());
                p.Frame(1000.0 / fps);
                Assert.That(p.Link.Over, Is.False, "frame " + frame + ": the link closed (" + p.Link.Why + "), most " + p.MostSteps + " steps");
                if (frame == 5 * fps) early = p.Link.Stats().Waiting;
            }
            int late = p.Link.Stats().Waiting;
            TestContext.Out.WriteLine($"{what} and chat, all of it every {pause} s, {fps} fps, room of {count}: {next} messages, most {p.MostSteps} steps, waiting {early} after 5 s, {late} after {seconds} s");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            Assert.That(late, Is.LessThanOrEqualTo(Math.Max(early, 100)), "what waits grows until the link closes");
            // the flood over, all that is said is read again
            p.Frames(300, 33);
            p.Say(Enumerable.Range(1, 20).Select(n => Said(Party, seq, "after it " + n, more[1].Id, more[1].Name, seq: seq++)).ToArray());
            p.Frames(20, 33);
            Assert.That(p.Kept(Party).Reverse().Take(20).Reverse(), Is.EqualTo(Enumerable.Range(1, 20).Select(n => more[1].Name + ": after it " + n)));
            Assert.That(p.Kept(Party).Where(l => l.StartsWith("Tidus", StringComparison.Ordinal)), Is.Not.Empty.And.EqualTo(
                Enumerable.Range(1, own).Select(n => "Tidus: our own line " + n).Reverse().Take(p.Kept(Party).Count(l => l.StartsWith("Tidus", StringComparison.Ordinal))).Reverse()), "none of ours was let go");
        }

        /// <summary>Without a flood nothing is let go: a full room that says all it may, at once every 3 s or as soon as it may, and nobody misses a line.</summary>
        [Test]
        public void AFullRoomThatSaysAllItMayIsReadWhole([Values(30, 60)] int fps, [Values(0, 3)] int pause)
        {
            using var p = new Player(_dir);
            p.Stand();
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray();
            p.Join("BCDF", more);
            p.Place(20);
            p.Frames(220);
            var talkers = new Talkers(more);
            ulong seq = 1, first = 1;
            double walked = 0;
            p.MostSteps = 0;
            for (int frame = 0; frame < 20 * fps; frame++)
            {
                var bodies = new List<byte[]>();
                for (walked += 15.0 / fps; walked >= 1; walked--) bodies.AddRange(more.Select(m => PoseOf(m.Id, seq++)));
                if (pause == 0 || frame % (pause * fps) == 0) { var said = talkers.All(seq).ToArray(); seq += (ulong)said.Length; bodies.AddRange(said); first += (ulong)said.Length; }
                talkers.Pass(1.0 / fps);
                p.Dialer.Say(p.Link, bodies.ToArray());
                p.Frame(1000.0 / fps);
            }
            p.Frames(60);
            Assert.That(first, Is.GreaterThan(600), "they talk");
            foreach (int scope in new[] { Party, Region, World }) Assert.That(p.Kept(scope), Has.None.EqualTo(Missed));
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        /// <summary>
        /// More lines at once than are let wait (a game that stood still): those that find no room are let go, their scope says so once
        /// where they are missing, and what is said later is read. Our own line is never let go: the field waits for it.
        /// </summary>
        [Test]
        public void LinesThatFindNoRoomAreLetGoAndTheWindowSaysSo()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            Submit(p, "is this seen");
            Assert.That(p.Kept(Party), Is.Empty);
            p.MostSteps = 0;
            var all = Enumerable.Range(1, 600).Select(n => Said(n % 3 == 0 ? World : Party, (ulong)n, "line " + n, seq: (ulong)n)).ToList();
            all.Insert(590, Said(Party, 1000, "is this seen", from: 9, handle: "Tidus", cid: 1, seq: 1000));
            p.Dialer.Say(p.Link, all.ToArray());
            p.Frames(400, 33);
            p.Say(Said(Party, 1001, "line 601", seq: 1001), Said(World, 1002, "line 602", seq: 1002));
            p.Frames(5);
            foreach (byte scope in new[] { Party, World })
            {
                var kept = p.Kept(scope);
                int step = scope == World ? 3 : 1, last = 0;
                bool missed = false;
                foreach (string line in kept.Where(l => !l.StartsWith("Tidus", StringComparison.Ordinal)))
                {
                    if (line == Missed) { Assert.That(missed, Is.False, "once for all that go together"); missed = true; continue; }
                    int n = int.Parse(line.Substring("Yuna: line ".Length));
                    int next = last == 0 || n > 600 ? n : scope == World ? last + step : last % 3 == 1 ? last + 1 : last + 2;
                    Assert.That(n, Is.GreaterThan(last));
                    if (n <= 600) Assert.That(missed, Is.EqualTo(n != next), "said where lines are missing, and only there: " + n);
                    (last, missed) = (n, false);
                }
                Assert.That(kept, Has.Some.EqualTo(Missed));
                Assert.That(kept.Last(), Is.EqualTo("Yuna: line " + (scope == World ? 602 : 601)));
            }
            Assert.That(p.Kept(Party).Count(l => l == "Tidus: is this seen"), Is.EqualTo(1));
            Assert.That(p.Mod.Script.DoString("return next(require('lib.chat').talk.pending) == nil").Boolean, Is.True, "answered");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        /// <summary>
        /// The window is drawn a moment after a queued /dm turned to the DM page, and after a join emptied the party's: a click on
        /// Earlier in between counted from a line of the page still on the screen, and the mod stopped at a line that is not there.
        /// </summary>
        [Test]
        public void EarlierOnAPageThatIsAboutToChangeTurnsNoFurtherThanItsLines([Values] bool join)
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            for (int i = 0; i < 60; i++) p.Say(Said(Party, (ulong)i + 1, "line " + i));
            p.Frames(20);
            if (join) p.Dialer.Say(p.Link, Player.Room("BCDG"), FakeRelay.ReplayDone(0));
            else
            {
                p.Type("/dm Yuna " + string.Concat(Enumerable.Repeat("\u00e9 ", 30)));
                p.Enter();
            }
            var tabs = p.Item("todo").Tabs;
            Assert.That(tabs.Select(t => t.Id), Does.Contain("earlier"));
            int frames = 0;
            string Scope() => p.Mod.Script.DoString("local t = require('lib.chat').talk return (t.partner and 'dm' or '') .. (#t.lines[0] == 0 and 'empty' or '')").String;
            while (Scope() == "" && frames++ < 60) p.Frame(1);
            Assert.That(frames, Is.LessThan(60));
            Assert.That(p.Item("todo").Tabs, Is.SameAs(tabs), "not drawn yet");
            p.Pick("todo", "earlier");
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("Nothing said here yet."));
        }

        /// <summary>Still being tidied when the session ends: it is not sent in the next one, where a DM's id may be somebody else's.</summary>
        [Test]
        public void ALineThatWaitsIsNotSentInAnotherSession()
        {
            using var p = new Player(_dir);
            p.Say(Said(3, 1, "psst", to: 9));
            p.Frames(20);
            p.Key();
            p.Pick("scope", "3");
            p.Chat();
            string line = new string('\u62E1', 200);
            p.Type(line);
            p.Enter();
            Assert.That(p.Field, Is.EqualTo(""));
            p.Cut();
            p.Greet(21, 100, 7, refuse: true);
            p.Frames(40);
            Assert.That(p.Chat().Where(h => h.StartsWith("12", StringComparison.Ordinal)), Is.Empty);
            Assert.That((p.Field, p.Kept(3).Last()), Is.EqualTo((line, "* The connection was lost: that line may not have arrived.")));
        }

        [Test]
        public void ARefusedLineIsExplainedAndKept()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Host.BoundKey(Id, "chat");
            p.Type("quick");
            p.Enter();
            p.Say(Refused(1, 1, 2400));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "* Too fast: wait 3 s." }));
            Assert.That(p.Field, Is.EqualTo("quick"));
            p.Enter();
            p.Type("next");
            p.Say(Refused(2, 7));
            Assert.That(p.Kept(World).Last(), Is.EqualTo("* You said that already. (quick)"));
            Assert.That(p.Field, Is.EqualTo("next"), "what is being written stays");
            p.Say(Refused(77, 1));
            Assert.That(p.Kept(World).Length, Is.EqualTo(2), "nobody asked");
            // never sent at all
            p.Chat();
            p.Type(new string('x', 201));
            p.Enter();
            p.Pick("scope", "0");
            p.Type("anybody?");
            p.Enter();
            Assert.That(p.Chat(), Is.Empty);
            Assert.That(p.Kept(World).Last(), Is.EqualTo("* That line is too long."));
            Assert.That(p.Kept(Party), Is.EqualTo(new[] { "* Join a room to talk to your party." }));
            Assert.That(p.Field, Is.EqualTo("anybody?"));
        }

        [Test]
        public void EveryReasonHasItsWords()
        {
            var lua = Libraries();
            var words = Enumerable.Range(0, 12).Select(r => lua.DoString($"return require('lib.chat_ui').refusal({r}, 61000, 2)").String).ToList();
            Assert.That(words.Distinct().Count(), Is.EqualTo(12), string.Join("\n", words));
            Assert.That(words[5], Does.Contain("61 s"));
            Assert.That(lua.DoString("return require('lib.chat_ui').refusal(5, 3600000, 2)").String, Does.Contain("60 min"));
            Assert.That(lua.DoString("return require('lib.chat_ui').refusal(99, 0, 2)").String, Is.EqualTo("The relay did not take that line."));
        }

        [Test]
        public void ALineTheLinkLostIsNotForgotten()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Host.BoundKey(Id, "chat");
            p.Type("are you there");
            p.Enter();
            p.Cut();
            p.Greet(21, 99, 7, refuse: true);
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "* The connection was lost: that line may not have arrived." }));
            Assert.That(p.Field, Is.EqualTo("are you there"));
        }

        [Test]
        public void ThePoseSaysThatWeWrite()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join();
            p.Frames(20);
            Assert.That(p.PoseState() & 64, Is.EqualTo(0));
            p.Host.BoundKey(Id, "chat");
            p.Frames(10);
            Assert.That(p.PoseState() & 64, Is.EqualTo(64));
            p.Enter();
            p.Frames(10);
            Assert.That(p.PoseState() & 64, Is.EqualTo(0), "closed");
            p.Host.BoundKey(Id, "chat");
            p.Type("hm");
            p.Frames(110, 100);
            Assert.That(p.PoseState() & 64, Is.EqualTo(0), "left alone: a mod is not told of an Esc");
            Assert.That(p.Field, Is.EqualTo("hm"));
            p.Type("hmm");
            p.Frames(10);
            Assert.That(p.PoseState() & 64, Is.EqualTo(64));
        }

        [Test]
        public void TheWindowShowsTheNewestLinesAndTurnsBack()
        {
            using var p = new Player(_dir);
            p.Say(Enumerable.Range(1, 40).Select(n => Said(World, (ulong)n, "line " + n, seq: (ulong)n)).ToArray());
            p.Frames(60);
            Assert.That(p.Text("chat"), Does.Contain("Text Yuna").And.Contain("Text line 40").And.Not.Contain("line 20\n"));
            var name = p.Window("chat").Items.First(i => i.Text == "Yuna");
            Assert.That(name.Color, Is.EqualTo(0xBA68C8FFu), "in the colour the relay gives");
            p.Pick("todo", "earlier");
            Assert.That(p.Text("chat"), Does.Not.Contain("line 40"));
            string page = p.Text("chat");
            p.Say(Said(World, 90, "line 41", seq: 41));
            p.Frames(20);
            Assert.That(p.Text("chat"), Is.EqualTo(page), "a new line does not move what is being read");
            p.Pick("todo", "latest");
            Assert.That(p.Text("chat"), Does.Contain("line 41"));
            // long lines: fewer of them, and each whole
            string emoji = string.Concat(Enumerable.Repeat("\U0001F600", 200));
            p.Say(Said(World, 91, emoji, seq: 42));
            p.Frames(20);
            var w = p.Window("chat");
            Assert.That(string.Concat(Enumerable.Range(0, w.Count).Select(i => w.Items[i].Text).Where(t => t.StartsWith("\U0001F600", StringComparison.Ordinal))), Is.EqualTo(emoji));
            Assert.That(w.Count, Is.LessThan(ModHost.MaxItems));
        }

        /// <summary>An honest relay has taken these out already. From another one they could turn a line around, or make one line look like three.</summary>
        [Test]
        public void WhatTheRelaySendsIsShownWithoutControlOrDirectionCharacters()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join();
            p.Say(PoseOf(7, 1));
            p.Pick("scope", "0");
            string odd = "\u202E\u202D\u2066\u2069\u200E\u200F\u061C\u0007\u0085\u009F\u0000";
            p.Say(Said(Party, 1, "one\nYuna\r\n" + odd + "two\u2028three\u2029four\tfive", handle: "Yu" + odd + "na\nx"));
            p.Say(Said(Party, 2, "\u0416\u2026 \u3002 \u201Cok\u201D \U0001F469\u200d\U0001F4bb e\u0301", handle: "Yuna"));
            p.Say(Said(Party, 3, new string('\n', 1024), handle: "Yuna"), Said(Party, 4, string.Concat(Enumerable.Repeat("\u202E", 341)), handle: "\u202E"));
            p.Say(Said(Party, 5, string.Concat(Enumerable.Repeat("\u2028x", 256)), handle: string.Concat(Enumerable.Repeat("\u202E", 42))));
            p.Frames(20);
            Assert.That(p.Kept(Party).Take(2), Is.EqualTo(new[] { "Yuna x: one Yuna two three four five", "Yuna: \u0416\u2026 \u3002 \u201Cok\u201D \U0001F469\u200d\U0001F4bb e\u0301" }));
            p.Key();
            Submit(p, "/who");
            p.Say(WhoList(1, (30, "A\u202E\na", 0, 2)));
            p.Frames(20);
            Assert.That(p.Item("players").Cards[0].Title, Is.EqualTo("A a"));
            p.Pick("scope", "0");
            foreach (string text in p.Window("chat").Items.Take(p.Window("chat").Count).Select(i => i.Text ?? "").Concat(RemoteFigures.All.Select(f => f.Name)))
                Assert.That(text.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029' || c != '\u200d' && char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format), Is.False, text);
        }

        /// <summary>The longest texts of a bad relay, all of them odd, as fast as one frame takes them.</summary>
        [Test]
        public void OddTextFromTheRelayStaysUnderTheFreeSteps()
        {
            using var p = new Player(_dir);
            p.Join("BCDF", Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray());
            p.Frames(20);
            p.Pick("scope", "2");
            p.Key();
            p.MostSteps = 0;
            ulong mid = 1;
            foreach (string text in new[] { new string('\n', 1024), string.Concat(Enumerable.Repeat("\u202E", 341)), string.Concat(Enumerable.Repeat("\u2028x", 256)), new string('\u62E1', 341), string.Concat(Enumerable.Repeat("a\u0007 ", 341)) })
            {
                p.Say(Enumerable.Range(0, 100).Select(_ => Said(World, mid, text, handle: string.Concat(Enumerable.Repeat("\u202Ea", 32)), seq: mid++)).ToArray());
                p.Frames(80);
                Submit(p, "/who");
                p.Say(WhoList(50, Enumerable.Range(100, 50).Select(i => ((uint)i, string.Concat(Enumerable.Repeat("\n\u202Ea ", 18)) + i, (byte)(i % 28 + 1), (byte)3)).ToArray()));
                p.Frames(60);
                Assert.That(p.Item("players").Cards.Count, Is.EqualTo(50));
                p.Pick("scope", "2");
            }
            TestContext.Out.WriteLine($"odd text from the relay: most {p.MostSteps} steps");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        [Test]
        public void ANewLineElsewhereIsCountedOnItsTab()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Say(Said(Party, 1, "psst"), Said(3, 2, "you there?", to: 9), Said(Party, 3, "old", flags: 1));
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("Tabs Party (1) | Region | World | DM (1)"));
            p.Pick("scope", "3");
            Assert.That(p.Text("chat"), Does.Contain("Tabs Party (1) | Region | World | DM\n").And.Contain("Text Yuna (to you)").And.Contain("Text With Yuna: online"));
            p.Host.BoundKey(Id, "chat");
            p.Chat();
            p.Type("yes");
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(3, 1, "yes", to: 7) }));
            p.Say(Said(3, 4, "yes", from: 9, handle: "Tidus", to: 7, cid: 1));
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Contain("Text To Yuna"));
        }

        [Test]
        public void RegionChatFollowsTheGamesPlace()
        {
            const string nowhere = "You are in no region now: nobody would hear you here.";
            using var p = new Player(_dir);
            p.Frames(20);
            p.Chat();
            Assert.That(p.Item("scope").Tabs.Any(t => t.Disabled), Is.False);
            p.Pick("scope", "1");
            Assert.That(p.Item("head").Text, Is.EqualTo(nowhere));
            p.Host.BoundKey(Id, "chat");
            Submit(p, "anybody?");
            Assert.That(p.Chat(), Is.Empty, "with no place there is no region to talk to");
            Assert.That((p.Kept(Region).Length, p.Field), Is.EqualTo((0, "anybody?")), "the head line says why already, and goes when a region is there");
            Assert.That(p.Text("chat").Split('\n').Count(l => l.Contains(nowhere)), Is.EqualTo(1));
            p.Place(20);
            p.Frames(220);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, 3) }));
            Assert.That(p.Text("chat"), Does.Not.Contain(nowhere), "the open window follows by itself");
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(Region, 1, "anybody?") }));
            // the load that was seen, and by way of a place of none: the relay hears of one region, once the player stands in it
            foreach (int place in new[] { 26, 25, 0, 26 }) { p.Place(place, loading: true); p.Frames(220); }
            Assert.That(p.Chat(), Is.Empty);
            p.Place(26);
            p.Frames(180);
            Assert.That(p.Chat(), Is.Empty, "not at once");
            p.Frames(20);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, 4) }));
            // a place of no region: the relay is told, and the tab says why nothing goes out
            p.Place(0);
            p.Frames(180);
            Assert.That(p.Chat(), Is.Empty);
            p.Frames(40);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3) }));
            Assert.That(p.Item("head").Text, Is.EqualTo(nowhere));
            Submit(p, "still there?");
            Assert.That(p.Chat(), Is.Empty);
            Assert.That((p.Kept(Region).Length, p.Field), Is.EqualTo((0, "still there?")));
            // and switched off, that is what it says
            p.Host.StepModSetting(Id, "chat_region", 1);
            p.Frames(30);
            Assert.That(p.Item("head").Text, Is.EqualTo("Region chat is off in Settings, Mods."));
        }

        /// <summary>A load every 2.9 s and battles right after a border: the relay hears of the region all the same.</summary>
        [Test]
        public void ARegionIsToldThoughLoadsAndBattlesComeEveryThreeSeconds()
        {
            using var p = new Player(_dir);
            p.Place(20);
            p.Frames(220);
            p.Chat();
            p.Place(30);
            p.Frames(180);
            p.Place(30, loading: true);
            p.Frames(30);
            Assert.That(p.Chat(), Is.Empty, "2.9 s");
            p.Place(30);
            p.Frames(180);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, 4) }), "3 s of standing there in all");
            p.Place(20);
            p.Frames(170);
            p.State.SceneBits = Fight;
            p.Frames(2000);
            Assert.That(p.Chat(), Is.Empty, "a battle keeps the region");
            p.State.SceneBits = 0;
            p.Frames(40);
            Assert.That(p.Chat(), Is.EqualTo(new[] { Sub(3, 3) }));
        }

        [Test]
        public void TheModsPageSaysThatChatIsOffUntilTurnedOn()
        {
            var manifest = ModManifest.Parse(File.ReadAllText(Path.Combine(Bundled, Id, ModManifest.FileName)), Id, out string error);
            Assert.That(manifest, Is.Not.Null, error);
            Assert.That(manifest.Description, Does.Contain("chat (off until you turn it on)"));
            Assert.That(manifest.Description, Does.EndWith("a relay address."), "whole: FFXU cuts a description at 200 letters");
        }

        /// <summary>The buttons came with the pick, moved the list up and lay where the row had been: a click for one could hit the other.</summary>
        [Test]
        public void PickingAPlayerMovesNothingInTheWindow()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Host.BoundKey(Id, "chat");
            Submit(p, "/who");
            p.Say(WhoList(2, (9, "Tidus", 0, 2), (7, "Yuna", 0, 3)));
            p.Frames(30);
            string[] Kinds() => Enumerable.Range(0, p.Window("chat").Count).Select(i => p.Window("chat").Items[i].Kind + " " + p.Window("chat").Items[i].Id).ToArray();
            string[] before = Kinds();
            p.Chat();
            Assert.That(p.Item("player").Tabs.Select(t => (t.Label, t.Disabled)), Is.EqualTo(new[] { ("Write to them", true), ("Block", true) }));
            p.Pick("player", "block");
            Assert.That(p.Chat(), Is.Empty, "nobody is picked");
            p.Card(1);
            Assert.That(p.Item("player").Tabs.All(t => t.Disabled), Is.True, "nobody blocks themselves");
            p.Card(2);
            Assert.That(p.Item("player").Tabs.Any(t => t.Disabled), Is.False);
            Assert.That(Kinds(), Is.EqualTo(before));
            p.Pick("player", "block");
            Assert.That(p.Chat(), Is.EqualTo(new[] { Block(7, 1) }));
            Assert.That((p.Item("player").Tabs[1].Label, string.Join("|", Kinds())), Is.EqualTo(("Unblock", string.Join("|", before))));
        }

        /// <summary>Sixteen in the room, the window open, and at once all the history the relay keeps.</summary>
        [Test]
        public void AJoinWithAllItsHistoryStaysUnderTheFreeSteps()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray();
            string text = string.Concat(Enumerable.Repeat("a line of words ", 12));
            string[] codes = { "BCDF", "BCDG", "BCDH" };
            int round = 0;
            foreach (string words in new[] { "short", text, string.Concat(Enumerable.Repeat("\U0001F600", 200)) })
            {
                string code = codes[round++];
                p.Say(FakeRelay.RoomLeft(0));
                p.Frames(20);
                p.MostSteps = 0;
                ulong at = (ulong)words.Length * 1000;
                var history = Enumerable.Range(1, 50).Select(n => Said(Party, at + (ulong)n, words, flags: 1, seq: (ulong)n));
                var world = Enumerable.Range(1, 50).Select(n => Said(World, at + 100 + (ulong)n, words, flags: 1, seq: at + (ulong)n));
                p.Say(new[] { Player.Room(code, more) }.Concat(history).Append(FakeRelay.ReplayDone(0)).Concat(world).Append(HistoryDone(World, at + 50)).ToArray());
                p.Pick("scope", "0");
                p.Frames(120);
                Assert.That(p.Kept(Party).Length, Is.EqualTo(50));
                TestContext.Out.WriteLine($"history of {words.Length} letters a line, 16 in the room: most {p.MostSteps} steps");
                Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            }
        }

        /// <summary>
        /// A full room left and joined again with all its history, both windows open and everybody walking and talking, with
        /// each amount of traffic before the join: whichever of the windows is due then, and however much one frame reads,
        /// no frame comes near the free steps. (The presence tests do the same with a relay that does not chat.)
        /// </summary>
        [Test]
        public void AFullRoomJoinedAgainWithItsHistoryNeverStopsTheMod([Values(16, 250, 1100)] int ms, [Values(5, 192)] int letters)
        {
            using var p = new Player(_dir);
            p.Stand();
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray();
            uint[] ids = more.Select(m => m.Id).Append(7u).ToArray();
            string words = new string('w', letters);
            ulong mid = 1, seq = 1;
            byte[] Line(byte scope, byte flags, uint from) => Said(scope, mid++, words, from, "Player number " + from, flags, seq++);
            byte[] Walk(int n) => PoseOf(ids[n % ids.Length], seq++, model: (ushort)(n % 7 + 1));
            p.Join("BCDF", more);
            p.Frames(20);
            long most = 0;
            int at = 0;
            for (int before = 0; before < 60; before++)
            {
                p.Say(FakeRelay.RoomLeft(0));
                p.Frames(before % 4 * 5);
                p.MostSteps = 0;
                p.Dialer.Say(p.Link, Enumerable.Range(0, before).Select(n => n % 3 == 0 ? Line(World, 0, 20) : Walk(n)).ToArray());
                p.Dialer.Say(p.Link, new[] { Player.Room(before % 2 == 0 ? "BCDG" : "BCDF", more) }
                    .Concat(Enumerable.Range(0, 50).Select(_ => Line(Party, 1, 20))).Append(FakeRelay.ReplayDone(0))
                    .Concat(Enumerable.Range(0, 50).Select(_ => Line(World, 1, 20))).Append(HistoryDone(World, seq))
                    .Concat(Enumerable.Range(0, 30).Select(Walk)).Concat(ids.Select(id => Line(Party, 0, id))).ToArray());
                p.Frame(ms);
                p.Frames(80);
                if (p.MostSteps > most) (most, at) = (p.MostSteps, before);
                Assert.That(p.Kept(Party).Length, Is.EqualTo(50 + ids.Length), "every line, once");
                Assert.That(RemoteFigures.All.Count, Is.EqualTo(8), "as many as a mod may show, seen again");
            }
            TestContext.Out.WriteLine($"joined again with history, {letters} letters a line, {ms} ms: most {most} steps (after {at} messages)");
            Assert.That(most, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        /// <summary>
        /// The same with as many party lines held as are kept, a line over every head and another region that counts in one of
        /// the frames around the join: letting go of the old room's lines took work for each of them, which nothing counted.
        /// </summary>
        [Test]
        public void AJoinWithAllTheLinesOfAnotherRoomHeldStaysUnderTheFreeSteps([Values(16, 1100)] int ms, [Values] bool leftInTheSameFrame)
        {
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player with a long name " + i)).ToArray();
            uint[] ids = more.Select(m => m.Id).Append(7u).ToArray();
            string words = new string('w', 192);
            long most = 0;
            string at = "";
            for (int off = 0; off < 7; off++)
            {
                using var p = new Player(_dir);
                p.Stand();
                ulong mid = 1, seq = 1;
                byte[] Line(byte scope, byte flags, uint from, string text) => Said(scope, mid++, text, from, "Player with a long name " + from, flags, seq++);
                p.Join("BCDF", more);
                p.Frames(20);
                p.Key();
                p.Pick("scope", "0");
                for (int round = 0; round < 8; round++)
                {
                    for (int i = 0; i < 200; i += 8) { p.Say(Enumerable.Range(0, 8).Select(_ => Line(Party, 0, 20, "w")).ToArray()); p.Frames(2); }
                    p.Say(ids.Select(id => PoseOf(id, seq++)).ToArray());
                    p.Frames(20);
                    Assert.That(p.Kept(Party).Length, Is.EqualTo(200));
                    p.Place(round % 2 == 0 ? 20 : 30);
                    p.Frame();
                    double since = p.Now;
                    while (p.Now < since + 1500) p.Frame();
                    p.Say(ids.Select(id => Line(Party, 0, id, "over the head")).ToArray());
                    if (!leftInTheSameFrame) p.Say(FakeRelay.RoomLeft(0));
                    while (p.Now + 16 < since + 3000 - off * 16 - (ms - 16)) p.Frame();
                    p.MostSteps = 0;
                    p.Dialer.Say(p.Link, Enumerable.Range(0, round * 3).Select(n => n % 3 == 0 ? Line(World, 0, 20, words) : PoseOf(ids[n % ids.Length], seq++)).ToArray());
                    if (leftInTheSameFrame) p.Dialer.Say(p.Link, FakeRelay.RoomLeft(0));
                    p.Dialer.Say(p.Link, new[] { Player.Room(round % 2 == 0 ? "BCDG" : "BCDF", more) }
                        .Concat(Enumerable.Range(0, 50).Select(_ => Line(Party, 1, 20, words))).Append(FakeRelay.ReplayDone(0))
                        .Concat(Enumerable.Range(0, 50).Select(_ => Line(World, 1, 20, words)))
                        .Concat(Enumerable.Range(0, 60).Select(i => PoseOf(ids[i % ids.Length], seq++, model: (ushort)(i % 7 + 1)))).ToArray());
                    p.Frame(ms);
                    p.Frames(80);
                    if (p.MostSteps > most) (most, at) = (p.MostSteps, $"region {off} frames later, round {round}");
                    Assert.That(p.Kept(Party).Length, Is.EqualTo(50), "the new room's lines alone");
                }
            }
            TestContext.Out.WriteLine($"joined with 200 lines held, {ms} ms, left in the same frame {leftInTheSameFrame}: most {most} steps ({at})");
            Assert.That(most, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        // ---- over the heads ------------------------------------------------------------------------------------------

        private static byte[] PoseOf(uint member, ulong seq, byte state = 0, ushort model = 2) => FakeRelay.Relayed(member, 1, 1, seq, FakeRelay.Body(1, w =>
        {
            w.Write((uint)seq); w.Write((ushort)7);
            for (int i = 0; i < 5; i++) w.Write(0f);
            w.Write((byte)0); w.Write(state); w.Write(model); w.Write(-1f); w.Write((byte)0); w.Write((byte)0xFF); w.Write((ushort)0); w.Write((byte)0);
        }));
        private static string Tags() => string.Join(" | ", RemoteFigures.All.Select(f => f.Name));

        [Test]
        public void WhatIsSaidStandsOverTheSpeakersHeadForSixSeconds()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join("BCDF", new FakeRelay.Member(12, "Auron"));
            p.Say(PoseOf(7, 1), PoseOf(12, 2, model: 3));
            Assert.That(Tags(), Is.EqualTo("Yuna | Auron"));
            p.Say(Said(Party, 1, "hello"));
            Assert.That(Tags(), Is.EqualTo("\"hello\" | Auron"));
            p.Frames(29, 100);
            p.Say(Said(Party, 2, "this one is longer than a tag can be"));
            Assert.That(Tags(), Is.EqualTo("\"this one is longer th…\" | Auron"), "the newest wins");
            p.Frames(58, 100);
            Assert.That(Tags(), Does.StartWith("\"this one"), "with six seconds of its own");
            // a new model sets the name again: the line stays over it
            p.Say(PoseOf(7, 3, model: 5));
            Assert.That(Tags(), Does.StartWith("\"this one"));
            p.Frames(3, 100);
            Assert.That(Tags(), Is.EqualTo("Yuna | Auron"), "then the name is back");
        }

        /// <summary>A line stands where the name does, in the name's colour: said as it is, "Auron" made another Auron of Yuna.</summary>
        [Test]
        public void WhatIsSaidCannotPassForAName()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join("BCDF", new FakeRelay.Member(12, "Auron"));
            p.Say(PoseOf(7, 1), PoseOf(12, 2, model: 3));
            ulong mid = 1;
            foreach (var (said, tag) in new[]
                     {
                         ("Auron", "\"Auron\""), ("\"Auron", "\"\"Auron\""), ("a line of 22 letters..", "\"a line of 22 letters..\""),
                         ("a line of 23 letters...", "\"a line of 23 letters.…\""), ("Auron                        x", "\"Auron                …\""),
                     })
            {
                p.Say(Said(Party, mid++, said));
                Assert.That(RemoteFigures.All.Select(f => f.Name), Is.EqualTo(new[] { tag, "Auron" }), said);
                Assert.That(tag.Length, Is.LessThanOrEqualTo(RemoteFigures.MaxNameLetters), "both marks are there, however long the line");
            }
        }

        [Test]
        public void OnlyAVisibleSpeakersNewLineOfThePartyOrTheRegionStandsThere()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join();
            p.Say(PoseOf(7, 1));
            p.Say(Said(Party, 1, "old", flags: 1), Said(World, 2, "to the world"), Said(3, 3, "to you", to: 9), Said(Party, 4, "mine", from: 9, handle: "Tidus", cid: 1),
                Said(Party, 5, "a stranger", from: 77, handle: "Seymour"));
            Assert.That(Tags(), Is.EqualTo("Yuna"));
            p.Say(Said(Party, 6, "\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600\U0001F600"));
            Assert.That(Tags(), Is.EqualTo("\"" + string.Concat(Enumerable.Repeat("\U0001F600", 10)) + "…\""), "no half of an emoji");
            p.Say(PoseOf(7, 2, state: 1)); // in a battle
            Assert.That((Tags(), RemoteFigures.All.Single().Visible), Is.EqualTo(("Yuna", false)), "it ends with the figure's hiding");
            p.Say(Said(Party, 7, "unseen"));
            p.Say(PoseOf(7, 3));
            Assert.That((Tags(), RemoteFigures.All.Single().Visible), Is.EqualTo(("Yuna", true)), "and does not come late");
            p.Say(Said(Party, 8, "bye"));
            p.Say(FakeRelay.MemberLeft(7, 0));
            p.Frames(5);
            Assert.That(RemoteFigures.All, Is.Empty);
        }

        // ---- the colours players pick --------------------------------------------------------------------------------

        /// <summary>Relative luminance as WCAG has it, of an RRGGBBAA number; and its contrast on the window's ground (ModWindows.BackOpaque).</summary>
        private static double Luminance(uint rgba)
        {
            double Linear(uint v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * Linear(rgba >> 24) + 0.7152 * Linear(rgba >> 16 & 255) + 0.0722 * Linear(rgba >> 8 & 255);
        }
        private static double OnTheWindow(uint rgba) => (Luminance(rgba) + 0.05) / (Luminance(0x0D242DFF) + 0.05);
        private static uint Rgba(Color32 c) => (uint)(c.r << 24 | c.g << 16 | c.b << 8 | c.a);

        private static readonly uint[] DarkColours = { 0x101010FF, 0x3A2A6AFF, 0x000000FF, 0x0000FFFF, 0x800000FF, 0x10101000 };
        private static readonly uint[] Palette = { 0x4FC3F7FF, 0xFFB74DFF, 0xBA68C8FF, 0x81C784FF, 0xF06292FF, 0xFFF176FF, 0x4DB6ACFF, 0xE57373FF };

        /// <summary>A name in near black or deep purple could not be read, in the window or over a head at night.</summary>
        [Test]
        public void ANameCanBeReadWhateverColourItsOwnerPicked()
        {
            foreach (uint color in DarkColours.Concat(Palette))
            {
                using var p = new Player(_dir);
                p.Stand();
                p.Join("BCDF", new FakeRelay.Member(12, "Auron", color));
                p.Say(PoseOf(12, 1, model: 3));
                p.Say(Said(World, 1, "hello", from: 12, handle: "Auron", color: color));
                p.Frames(20);
                uint name = p.Window("chat").Items.First(i => i.Text == "Auron").Color;
                uint tag = Rgba(RemoteFigures.All.Single().Color);
                p.Key();
                Submit(p, "/who");
                p.Say(FakeRelay.Body(0x97, w => { w.Write((ushort)1); w.Write((byte)1); w.Write(12u); FakeRelay.Str(w, "Auron"); w.Write(color); w.Write((byte)0); w.Write((byte)3); }));
                p.Frames(20);
                uint badge = p.Item("players").Cards[0].BadgeColor;
                foreach (var (where, shown) in new[] { ("the window", name), ("over the head", tag), ("in Who's list", badge) })
                {
                    string what = $"{color:x8} {where}: {shown:x8}";
                    if (Palette.Contains(color)) Assert.That(shown, Is.EqualTo(color), what + ", a colour of the relay's own stays as it is");
                    Assert.That(OnTheWindow(shown), Is.GreaterThanOrEqualTo(4.5), what);
                    Assert.That(shown & 255, Is.EqualTo(255u), what + ", not see-through");
                }
                Assert.That((tag, badge), Is.EqualTo((name, name)), "the same everywhere");
                if (color == 0x0000FFFF) Assert.That(name >> 8 & 255, Is.GreaterThan(name >> 24), "still a blue");
            }
        }

        /// <summary>Colours all over the cube and those next to the least brightness, where next to no white is mixed in.</summary>
        [Test]
        public void EveryColourIsLiftedJustEnough()
        {
            var of = Libraries().DoString("return function(list) local ink, out = require('lib.ink'), {} for i, c in ipairs(list) do out[i] = ink.of(c) end return out end").Function;
            var colours = new List<uint>();
            for (uint r = 0; r < 256; r += 15)
                for (uint g = 0; g < 256; g += 15)
                    for (uint b = 0; b < 256; b += 51) colours.Add(r << 24 | g << 16 | b << 8 | 0xFF);
            for (uint r = 0; r < 256; r++) // the last green for this red that is under the floor
                for (uint g = 255; g > 0; g--)
                    if (OnTheWindow(r << 24 | g << 16 | 0xFF) < 4.5) { colours.Add(r << 24 | g << 16 | 0xFF); break; }
            var list = new Table(of.OwnerScript);
            foreach (uint c in colours) list.Append(DynValue.NewNumber(c));
            var got = of.Call(DynValue.NewTable(list)).Table;
            for (int i = 0; i < colours.Count; i++)
            {
                uint color = colours[i], lifted = (uint)got.Get(i + 1).Number;
                string what = $"{color:x8} to {lifted:x8}";
                Assert.That(OnTheWindow(lifted), Is.GreaterThanOrEqualTo(4.5), what);
                if (OnTheWindow(color) >= 4.51) Assert.That(lifted, Is.EqualTo(color), what);
                else Assert.That(OnTheWindow(lifted), Is.LessThan(4.62), what + ", no more than it takes");
                for (int shift = 8; shift < 32; shift += 8) Assert.That(lifted >> shift & 255, Is.GreaterThanOrEqualTo(color >> shift & 255), what);
            }
        }

        /// <summary>Sixteen in the room with a dark colour of their own each, new ones at each join, all walking, talking and in Who's list.</summary>
        [Test]
        public void ARoomOfNewDarkColoursStaysUnderTheFreeSteps()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Frames(20);
            p.Key();
            uint next = 0x01010100;
            ulong mid = 1, seq = 1;
            for (int round = 0; round < 30; round++)
            {
                var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i, next += 0x00010100)).ToArray();
                p.Say(FakeRelay.RoomLeft(0));
                p.Pick("scope", "0");
                p.Dialer.Say(p.Link, new[] { Player.Room(round % 2 == 0 ? "BCDG" : "BCDF", more), FakeRelay.ReplayDone(0) }
                    .Concat(more.Select(m => PoseOf(m.Id, seq++))).Concat(more.Select(m => Said(Party, mid++, "a line", m.Id, m.Name, color: m.Color ^ 0x02000000, seq: seq++)))
                    .Concat(Enumerable.Range(0, round)
                        .Select(n => PoseOf(more[n % 14].Id, seq++))).ToArray());
                p.Frame(round % 3 == 0 ? 250 : 16);
                p.Frames(30);
                Submit(p, "/who");
                p.Say(FakeRelay.Body(0x97, w =>
                {
                    w.Write((ushort)50); w.Write((byte)50);
                    for (uint i = 0; i < 50; i++) { w.Write(100 + i); FakeRelay.Str(w, "Somebody " + i); w.Write(next += 0x00010100); w.Write((byte)0); w.Write((byte)3); }
                }));
                p.Frames(20);
            }
            TestContext.Out.WriteLine($"new dark colours, 16 in the room: most {p.MostSteps} steps");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        // ---- who is there, blocks, DMs -------------------------------------------------------------------------------

        private static string Who(string prefix) => FakeRelay.Hex(FakeRelay.Body(0x14, w => { FakeRelay.Str(w, prefix); w.Write((byte)0); }));
        private static string Block(uint id, byte on) => FakeRelay.Hex(FakeRelay.Body(0x15, w => { w.Write(id); w.Write(on); }));
        private static byte[] WhoList(int total, params (uint Id, string Handle, byte Region, byte Flags)[] rows) => FakeRelay.Body(0x97, w =>
        {
            w.Write((ushort)total); w.Write((byte)rows.Length);
            // (over 100: a dark colour of their own each, which takes work to make readable)
            foreach (var r in rows) { w.Write(r.Id); FakeRelay.Str(w, r.Handle); w.Write(r.Id < 100 ? 0xBA68C8FFu : r.Id << 9 | 0xFF); w.Write(r.Region); w.Write(r.Flags); }
        });
        private static byte[] Contact(uint id, byte state) => FakeRelay.Body(0x98, w => { w.Write(id); w.Write(state); });
        private static void Submit(Player p, string text) { p.Type(text); p.Enter(); }

        [Test]
        public void WhoListsThePlayersAndARowStartsADm()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Chat();
            p.Host.BoundKey(Id, "chat");
            Submit(p, "/who yu");
            Assert.That(p.Chat(), Is.EqualTo(new[] { Who("yu") }));
            Assert.That(p.Text("chat"), Does.Contain("Looking"));
            p.Say(WhoList(60, (7, "Yuna", 3, 1 + 2), (8, "Yunalesca", 0, 0), (9, "Yu", 0, 2)));
            p.Frames(30);
            Assert.That(p.Item("found").Text, Does.StartWith("3 of 60 players"));
            var rows = p.Item("players").Cards;
            Assert.That(rows.Select(r => r.Title + ":" + r.Mark), Is.EqualTo(new[] { "Yuna:", "Yunalesca:no DMs", "Yu:you" }));
            Assert.That(rows[0].Sub, Is.Not.Empty, "the region has its line");
            Assert.That(p.Item("player").Tabs.All(t => t.Disabled), Is.True);
            p.Card(1);
            p.Pick("player", "dm");
            Submit(p, "hello you");
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(3, 1, "hello you", to: 7) }));
            p.Pick("todo", "who");
            Assert.That(p.Chat(), Is.EqualTo(new[] { Who("") }), "the button asks for everybody");
            p.Say(FakeRelay.Error(9, "chat: too many Who requests"));
            Assert.That(p.Kept(3).Last(), Is.EqualTo("* Too many searches: wait a second."));
        }

        /// <summary>Two searches in a row: a row picked in the first list stayed picked by its number, and Block went to another player.</summary>
        [Test]
        public void ANewListHasNobodyPicked()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Key();
            Submit(p, "/who");
            Submit(p, "/who y");
            p.Say(WhoList(2, (30, "Aa", 0, 2), (31, "Bb", 0, 2)));
            p.Frames(20);
            p.Card(2);
            Assert.That((p.Item("players").Selected, p.Item("player").Tabs[1].Disabled), Is.EqualTo((2, false)));
            p.Say(WhoList(2, (40, "Yuna", 0, 2), (41, "Yunalesca", 0, 2)));
            p.Frames(20);
            p.Chat();
            Assert.That((p.Item("players").Selected, p.Item("player").Tabs[1].Disabled), Is.EqualTo((0, true)));
            p.Pick("player", "block");
            Assert.That(p.Chat(), Is.Empty);
        }

        /// <summary>A WhoList is not sent again, so one the link lost left "Looking..." there for good.</summary>
        [Test]
        public void ASearchEndsWithTheSession()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Key();
            // an answer that was on its way when the link went, and the same session comes back
            Submit(p, "/who");
            p.Cut();
            p.Resume();
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Not.Contain("Looking"));
            // another session
            Submit(p, "/who");
            Assert.That(p.Text("chat"), Does.Contain("Looking"));
            p.Cut();
            p.Greet(21, 99, 7, refuse: true);
            p.Frames(20);
            Assert.That(p.Text("chat"), Does.Not.Contain("Looking").And.Contain("Nothing said here yet."));
            // a list that is there goes too: its ids are the old session's
            Submit(p, "/who");
            p.Say(WhoList(1, (30, "Aa", 0, 2)));
            p.Frames(20);
            Assert.That(p.Item("players"), Is.Not.Null);
            p.Cut();
            p.Greet(22, 99, 7, refuse: true);
            p.Frames(20);
            Assert.That(p.Item("players"), Is.Null);
        }

        /// <summary>One view is open at a time, and one button of the window says which.</summary>
        [Test]
        public void OnlyWhoIsLitWhileItsListIsOpen()
        {
            using var p = new Player(_dir);
            p.Frames(20);
            p.Key();
            string Lit() => string.Join(" ", p.Item("scope").Tabs.Concat(p.Item("todo").Tabs).Where(t => t.Active).Select(t => t.Label));
            Assert.That(Lit(), Is.EqualTo("World Write (/)"));
            Submit(p, "/who");
            Assert.That(Lit(), Is.EqualTo("Who"));
            p.Say(WhoList(1, (30, "Aa", 0, 2)));
            p.Frames(20);
            Assert.That((Lit(), p.Field), Is.EqualTo(("Who", "")), "the field itself shows that one writes");
            p.Pick("scope", "0");
            Assert.That(Lit(), Is.EqualTo("Party Write (/)"));
        }

        [Test]
        public void ASlashDmGoesToTheNameAndNoCommandIsSaid()
        {
            using var p = new Player(_dir);
            p.Join("BCDF", new FakeRelay.Member(12, "Sir Auron"), new FakeRelay.Member(13, "Sir"));
            p.Frames(20);
            p.Chat();
            p.Host.BoundKey(Id, "chat");
            Submit(p, "/dm sir auron two words");
            Submit(p, "/DM Sir you");
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(3, 1, "two words", to: 12), SayHex(3, 2, "you", to: 13) }), "the longest name that fits");
            Submit(p, "/dance");
            Assert.That(p.Chat(), Is.Empty);
            Assert.That(p.Kept(3).Last(), Does.StartWith("* There are /who"));
            Submit(p, "/dm Seymour good evening");
            Assert.That(p.Chat(), Is.EqualTo(new[] { Who("Seymour") }), "a name not met is looked for");
            Assert.That(p.Field, Is.EqualTo("/dm Seymour good evening"));
            p.Say(WhoList(1, (30, "Seymour", 0, 2)));
            p.Frames(20);
            p.Card(1);
            p.Pick("player", "dm");
            Assert.That(p.Field, Is.EqualTo("good evening"));
            p.Enter();
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(3, 3, "good evening", to: 30) }));
        }

        [Test]
        public void ABlockIsKeptByNameAndToldToEachSession()
        {
            using (var p = new Player(_dir))
            {
                p.Join();
                p.Frames(20);
                p.Host.BoundKey(Id, "chat");
                Submit(p, "/who");
                p.Say(WhoList(1, (7, "Yuna", 0, 3)));
                p.Frames(20);
                p.Chat();
                p.Card(1);
                p.Pick("player", "block");
                Assert.That(p.Chat(), Is.EqualTo(new[] { Block(7, 1) }));
                Assert.That(p.Item("players").Cards[0].Mark, Is.EqualTo("blocked"));
                p.Say(Said(Party, 1, "do you hear me"), Said(World, 2, "and here", seq: 5));
                Assert.That((p.Kept(Party).Length, p.Kept(World).Length), Is.EqualTo((0, 0)));
                Assert.That(p.Chat(), Is.Empty, "told once");
                // another session, where the name has another id
                p.Cut();
                p.Greet(21, 99, 7, refuse: true);
                Assert.That(p.Chat().Where(h => h.StartsWith("15", StringComparison.Ordinal)), Is.Empty, "no old id is sent");
                p.Say(Said(World, 3, "again", from: 70, seq: 6));
                Assert.That(p.Chat(), Does.Contain(Block(70, 1)));
                Assert.That(p.Kept(World), Is.Empty);
            }
            using (var p = new Player(_dir)) // the next start
            {
                p.Chat();
                p.Join();
                Assert.That(p.Chat(), Does.Contain(Block(7, 1)));
                p.Frames(20);
                p.Host.BoundKey(Id, "chat");
                Submit(p, "/unblock yuna");
                Assert.That(p.Chat(), Does.Contain(Block(7, 0)));
                p.Say(Said(Party, 1, "at last"));
                Assert.That(p.Kept(Party), Is.EqualTo(new[] { "Yuna: at last" }));
            }
        }

        /// <summary>A block takes what the name said already too: from every scope, and from over the head.</summary>
        [Test]
        public void ABlockTakesAwayWhatWasSaid()
        {
            using var p = new Player(_dir);
            p.Stand();
            p.Join("BCDF", new FakeRelay.Member(12, "Auron"));
            p.Say(PoseOf(7, 1), PoseOf(12, 2, model: 3));
            p.Say(Said(Party, 1, "nasty"), Said(Region, 2, "nasty", region: 1), Said(World, 3, "nasty", seq: 2), Said(3, 4, "nasty", to: 9));
            p.Say(Said(Party, 5, "fine", from: 12, handle: "Auron"), Said(World, 6, "fine", from: 13, handle: "Yuna#2", seq: 3), Said(World, 7, "nasty", handle: "YUNA", seq: 4));
            Assert.That(Tags(), Does.Contain("nasty"));
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            Submit(p, "/block yuna");
            Assert.That(p.Kept(Party), Is.EqualTo(new[] { "Auron: fine", "* Blocked Yuna." }));
            Assert.That(Tags(), Does.Not.Contain("nasty").And.Contain("Yuna"), "at once, not after its six seconds");
            Assert.That(p.Text("chat"), Does.Not.Contain("nasty"));
            p.Frames(4); // the scopes that are not on the screen, one a frame
            Assert.That((p.Kept(Region).Length, p.Kept(3).Length), Is.EqualTo((0, 0)));
            Assert.That(p.Kept(World), Is.EqualTo(new[] { "Yuna#2: fine" }), "whole names, in either case");
            // the lines of the relay's history that come again stay away, and an undo brings only what is said from then on
            p.Say(Said(World, 3, "nasty", flags: 1, seq: 2));
            Submit(p, "/unblock Yuna");
            p.Say(Said(Party, 9, "sorry"));
            Assert.That(p.Kept(Party).Last(), Is.EqualTo("Yuna: sorry"));
        }

        /// <summary>A slip in the name said "Blocked", and the one who was meant talked on.</summary>
        [Test]
        public void ABlockOfANameNobodyHasSaysSo()
        {
            using var p = new Player(_dir);
            p.Join();
            p.Frames(20);
            p.Key();
            p.Pick("scope", "0");
            p.Chat();
            foreach (string name in new[] { "Yun", "Yuna please" })
            {
                Submit(p, "/block " + name);
                Assert.That(p.Kept(Party).Last(), Is.EqualTo("* Nobody named " + name + " was met yet: nobody is blocked. Who lists the players."));
                Assert.That(p.Field, Is.EqualTo("/block " + name), "to be put right");
            }
            Assert.That(p.Chat(), Is.Empty);
            p.Say(Said(Party, 1, "still here"));
            Assert.That(p.Kept(Party).Last(), Is.EqualTo("Yuna: still here"));
            Submit(p, "/block YUNA");
            Assert.That((p.Kept(Party).Last(), p.Field), Is.EqualTo(("* Blocked Yuna.", "")));
            Submit(p, "/unblock Yun");
            Assert.That(p.Kept(Party).Last(), Is.EqualTo("* Yun is not blocked."));
            Submit(p, "/unblock yuna");
            Assert.That(p.Kept(Party).Last(), Is.EqualTo("* No longer blocked: yuna."));
        }

        /// <summary>
        /// The store's file can be edited by hand. What is no name in the list of blocks counts for nothing: a /block of such a one ended
        /// in "attempt to index a boolean value", and the mod stopped. And how many there are is counted, not believed.
        /// </summary>
        [Test]
        public void WhatIsNoNameInTheStoredBlockListIsIgnored([Values("true", "42", "{}", "{ 'Yuna' }")] string entry)
        {
            using (var p = new Player(_dir))
            {
                p.Mod.Script.DoString("ffxu.store.chat_blocked = { yuna = " + entry + ", auron = 'Auron', [1] = 'Wakka' } ffxu.store.chat_blocked_count = 99999");
                p.Frames(5);
            }
            using (var p = new Player(_dir))
            {
                object Of(string lua) => p.Mod.Script.DoString("local t = require('lib.chat').talk return " + lua).ToObject();
                Assert.That((Of("t:heard_of('Yuna')"), Of("t:is_blocked('Yuna')")), Is.EqualTo(((object)null, (object)false)));
                Assert.That((Of("t:heard_of('AURON')"), Of("t:is_blocked('AURON')")), Is.EqualTo(((object)"Auron", (object)true)));
                p.Frames(20);
                p.Key();
                p.Pick("scope", "0");
                Submit(p, "/block yuna");
                Assert.That(p.Mod.Running, Is.True, p.Mod.Error);
                Assert.That(p.Kept(World).Concat(p.Kept(Party)).Last(), Is.EqualTo("* Nobody named yuna was met yet: nobody is blocked. Who lists the players."));
                p.Join();
                p.Say(Said(Party, 1, "hello"));
                Assert.That(p.Kept(Party).Last(), Is.EqualTo("Yuna: hello"), "not blocked");
                Submit(p, "/block yuna");
                Assert.That(p.Kept(Party).Last(), Is.EqualTo("* Blocked Yuna."), "the list is not full");
                Submit(p, "/unblock yuna");
                Submit(p, "/unblock auron");
                Assert.That(p.Kept(Party).Last(), Is.EqualTo("* No longer blocked: auron."));
                // and the room that is left is the list's own
                BlockMany(p, room: 1);
                Submit(p, "/block yuna");
                Assert.That(p.Kept(Party).Last(), Is.EqualTo("* Blocked Yuna."), "the 256th");
                p.Say(Said(World, 2, "me", from: 30, handle: "Rikku"));
                Submit(p, "/block rikku");
                Assert.That(p.Kept(Party).Last(), Is.EqualTo("* Your block list is full."));
            }
        }

        /// <summary>A stored list of any length is counted a part a frame, a block made in the meantime included.</summary>
        [Test]
        public void ALongStoredBlockListIsCountedOverFrames([Values(0, 1, 2)] int blockedAfter)
        {
            using (var p = new Player(_dir))
            {
                p.Mod.Script.DoString("local t = {} for i = 1, 1500 do t['n' .. i] = i % 6 == 0 and 'N' .. i or i % 2 == 0 end ffxu.store.chat_blocked, ffxu.store.chat_blocked_count = t, -5");
                p.Frames(5);
            }
            using (var p = new Player(_dir))
            {
                var talk = "local t = require('lib.chat').talk ";
                p.Mod.Script.DoString(talk + "for i = 1, " + blockedAfter + " do local why = t:block('Early ' .. i, true) if why then error(why) end end");
                p.Join("BCDF", Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray());
                p.Frames(80);
                int left = 256 - 250 - blockedAfter;
                Assert.That(p.Mod.Script.DoString(talk + "for i = 1, 300 do if t:block('Late ' .. i, true) then return i - 1 end end").Number, Is.EqualTo(left));
                Assert.That(p.Mod.Script.DoString(talk + "local n = 0 for _, name in pairs(t.blocked) do n = n + (type(name) == 'string' and 1 or 1000) end return n").Number, Is.EqualTo(256));
                Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            }
        }

        /// <summary>All four scopes full: what a block looks through is over 800 lines.</summary>
        [Test]
        public void ABlockWithAllScopesFullStaysUnderTheFreeSteps()
        {
            using var p = new Player(_dir);
            p.Join("BCDF", Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray());
            ulong mid = 1;
            for (int i = 0; i < 50; i++)
                foreach (byte scope in new byte[] { Party, Region, World, 3 })
                {
                    p.Say(Enumerable.Range(0, 4).Select(n => Said(scope, mid, "words", (uint)(20 + n % 2), "Player number " + (20 + n % 2), seq: mid++, to: scope == 3 ? 9u : 0u)).ToArray());
                    p.Frame();
                }
            p.Frames(20);
            p.Key();
            foreach (int scope in new[] { 0, 1, 2, 3 }) Assert.That(p.Kept(scope).Length, Is.EqualTo(200));
            p.Pick("scope", "0");
            p.MostSteps = 0;
            Submit(p, "/block Player number 20");
            long enter = p.MostSteps;
            Assert.That(p.Text("chat"), Does.Not.Contain("Player number 20\n"), "not on the screen in the meantime");
            p.Pick("scope", "2");
            Assert.That(p.Text("chat"), Does.Not.Contain("Player number 20\n").And.Contain("Player number 21"), "nor in another scope opened at once");
            p.Frames(20);
            TestContext.Out.WriteLine($"a block with 800 lines held: {enter} steps, the most in a handler or frame after it {p.MostSteps}");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
            foreach (int scope in new[] { 0, 1, 2, 3 }) Assert.That(p.Kept(scope).Count(l => l.StartsWith("Player number 20", StringComparison.Ordinal)), Is.EqualTo(0));
            Assert.That(p.Kept(World).Length, Is.EqualTo(100));
        }

        /// <summary>
        /// A /block that takes frames to tidy, with a list that is full but for one name and everybody walking and talking: it walked
        /// the whole list in a step that is counted as one line, and the mod was stopped. The same for /unblock, with all of them met.
        /// </summary>
        [Test]
        public void ABlockWithALongBlockListStaysUnderTheFreeSteps([Values] bool met)
        {
            using var p = new Player(_dir);
            p.Stand();
            string name = string.Concat(Enumerable.Repeat("\u00e9 ", 15)) + "x";
            var more = Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, i == 20 ? name : "Player number " + i)).ToArray();
            p.Join("BCDF", more);
            p.Frames(60);
            BlockMany(p, room: 1);
            ulong seq = 1;
            for (int i = 1; met && i < 256; i += 5)
            {
                p.Say(Enumerable.Range(i, 5).Select(n => Said(World, seq, "x", (uint)(1000 + n), "Somebody number " + n, seq: seq++)).ToArray());
                p.Frames(3);
            }
            p.Key();
            Assert.That(p.Chat().Count(h => h.StartsWith("15", StringComparison.Ordinal)), Is.EqualTo(met ? 255 : 0));
            // in a quiet room, where nothing else hides what they take (the least of a few rounds: once a second a table of pings is read)
            long quiet = long.MaxValue;
            for (int round = 0; round < 6; round++)
            {
                p.Frames(20);
                p.MostSteps = 0;
                foreach (string command in new[] { "/block ", "/unblock " }) { Submit(p, command + name); p.Frames(12); }
                quiet = Math.Min(quiet, p.MostSteps);
                Assert.That(p.Chat(), Is.EqualTo(new[] { Block(20, 1), Block(20, 0) }));
            }
            p.MostSteps = 0;
            for (int i = 0; i < 400; i++)
            {
                p.Dialer.Say(p.Link, more.Select(m => PoseOf(m.Id, seq++)).Concat(Enumerable.Range(0, 3 + i % 4).Select(n => Said(n % 2 == 0 ? World : Party, seq, "a line of words", more[n + 1].Id, more[n + 1].Name, seq: seq++))).ToArray());
                if (i % 10 == 5) Submit(p, (i % 20 == 5 ? "/block " : "/unblock ") + name);
                p.Frame(33);
            }
            p.Frames(60);
            TestContext.Out.WriteLine($"/block and /unblock in a flood, 255 names blocked, met {met}: most {p.MostSteps} steps, in a quiet room {quiet}");
            Assert.That(quiet, Is.LessThan(6000), "as with nobody blocked");
            Assert.That(p.Chat().Where(h => h.StartsWith("15", StringComparison.Ordinal)), Is.EqualTo(Enumerable.Range(0, 40).Select(i => Block(20, (byte)(1 - i % 2)))), "each was done");
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }

        [Test]
        public void ADmPartnersStateIsShownAndAnotherDmDoesNotTakeTheLine()
        {
            using var p = new Player(_dir);
            p.Say(Said(3, 1, "psst", to: 9), Said(3, 2, "me too", from: 12, handle: "Auron", to: 9));
            p.Frames(20);
            p.Pick("scope", "3");
            Assert.That(p.Item("head").Text, Is.EqualTo("With Yuna: online"));
            p.Say(Contact(7, 0));
            p.Frames(20);
            Assert.That(p.Item("head").Text, Is.EqualTo("With Yuna: offline"));
            Assert.That(p.Item("partner").Tabs.Select(t => t.Label), Is.EqualTo(new[] { "Yuna (offline)", "Auron" }));
            p.Say(Contact(7, 2));
            p.Frames(20);
            Assert.That(p.Item("head").Text, Is.EqualTo("With Yuna: reconnecting"));
            p.Host.BoundKey(Id, "chat");
            p.Chat();
            Submit(p, "are you there");
            p.Pick("partner", "2");
            p.Say(Refused(1, 4));
            Assert.That(p.Field, Is.EqualTo(""), "a line for one is not put in the field to another");
            Assert.That(p.Kept(3).Last(), Is.EqualTo("* They are not online. (are you there)"));
            Submit(p, "hello");
            Assert.That(p.Chat(), Is.EqualTo(new[] { SayHex(3, 1, "are you there", to: 7), SayHex(3, 2, "hello", to: 12) }));
        }

        [Test]
        public void AFullWhoListStaysUnderTheFreeSteps()
        {
            using var p = new Player(_dir);
            p.Join("BCDF", Enumerable.Range(20, 14).Select(i => new FakeRelay.Member((uint)i, "Player number " + i)).ToArray());
            p.Frames(20);
            p.Host.BoundKey(Id, "chat");
            Submit(p, "/who");
            p.MostSteps = 0;
            p.Say(WhoList(500, Enumerable.Range(100, 50).Select(i => ((uint)i, "A player with a rather long name " + i, (byte)(i % 28 + 1), (byte)3)).ToArray()));
            TestContext.Out.WriteLine($"a list of 50 read: {p.MostSteps} steps");
            p.Frames(500);
            TestContext.Out.WriteLine($"a list of 50, 16 in the room: most {p.MostSteps} steps");
            Assert.That(p.Item("players").Cards.Count, Is.EqualTo(50));
            Assert.That(p.MostSteps, Is.LessThan(ModBudget.FreeSteps * 9 / 10));
        }
    }
}
