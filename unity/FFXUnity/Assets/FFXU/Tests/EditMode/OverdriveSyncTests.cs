// FFXU (lane mp-overdrive, mod API 64): an Overdrive's result on the wire, and ffxu.overdrive_sync as a mod sees it.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using FFXU.Interop;
using FFXU.Modding;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class OverdriveSyncTests
    {
        // ---- the codec ----------------------------------------------------------------------------------------------

        private static OverdriveLimit Limit(byte chr = 5, int count = 7) =>
            new OverdriveLimit { Battle = 0x00030001, Chr = chr, Seq = 2, Count = count, X = 1.5f, Y = 4f };

        private static OverdriveReel Reel()
        {
            var words = new uint[68];
            for (int i = 0; i < words.Length; i++) words[i] = 0x01020304u * (uint)(i + 1);
            return new OverdriveReel
            {
                Battle = 0x00030001, Seq = 1, Time = 7.5f, Start = 20f, Brnd = words,
                Symbols = new byte[] { 2, 3, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255 },
            };
        }

        /// <summary>What the game gives for each of Wakka's reels: 0 Element, 1 Attack, 2 Status, 3 Aurochs. Each has a spin of
        /// its own among the four; the others did not run.</summary>
        private static readonly byte[][] FourReels =
        {
            Spins(0, 2, 2, 0), Spins(1, 6, 6, 5), Spins(2, 9, 8, 8), Spins(3, 9, 8, 9),
        };

        private static byte[] Spins(int kind, params byte[] spin)
        {
            byte[] all = Enumerable.Repeat((byte)255, 12).ToArray();
            spin.CopyTo(all, 3 * kind);
            return all;
        }

        private static byte[] Bytes(in OverdriveLimit l) => OverdriveSyncCodec.Write(l, out string why) ?? throw new AssertionException(why);
        private static byte[] Bytes(in OverdriveReel r) => OverdriveSyncCodec.Write(r, out string why) ?? throw new AssertionException(why);

        [Test]
        public void ALimitIsTheseBytes()
        {
            Assert.That(Bytes(Limit()), Is.EqualTo(new byte[]
            {
                11, 1, 0, 3, 0, 5, 2, 0, 0, 0, 7, 0, 0, 0, 0, 0, 0xC0, 0x3F, 0, 0, 0x80, 0x40,
            }));
            foreach (byte chr in new byte[] { 0, 2, 5 })
                foreach (int count in new[] { 0, 1, 16 })
                {
                    Assert.That(OverdriveSyncCodec.TryRead(Bytes(Limit(chr, count)), out OverdriveLimit back, out string why), Is.True, why);
                    Assert.That(back, Is.EqualTo(Limit(chr, count)));
                }
        }

        [Test]
        public void AReelIsTheseBytes()
        {
            byte[] b = Bytes(Reel());
            Assert.That(b.Length, Is.EqualTo(302));
            Assert.That(b.Take(34), Is.EqualTo(new byte[]
            {
                12, 1, 0, 3, 0, 4, 1, 0, 0, 0, 2, 3, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255,
                0, 0, 0xF0, 0x40, 0, 0, 0xA0, 0x41, 4, 3, 2, 1,
            }));
            Assert.That(OverdriveSyncCodec.TryRead(b, out OverdriveReel back, out string why), Is.True, why);
            Assert.That((back.Battle, back.Seq, back.Time, back.Start), Is.EqualTo((0x00030001u, 1, 7.5f, 20f)));
            Assert.That(back.Symbols, Is.EqualTo(Reel().Symbols));
            Assert.That(back.Brnd, Is.EqualTo(Reel().Brnd));
            Assert.That(Bytes(back), Is.EqualTo(b));
        }

        private static byte[] With(byte[] body, int at, params byte[] bytes)
        {
            body = (byte[])body.Clone();
            bytes.CopyTo(body, at);
            return body;
        }

        private static void Refused(byte[] body, string what)
        {
            Assert.That(OverdriveSyncCodec.TryRead(body, out OverdriveLimit _, out string why), Is.False, what + " as a limit");
            Assert.That(why, Is.Not.Null.And.Not.Empty, what);
            Assert.That(OverdriveSyncCodec.TryRead(body, out OverdriveReel _, out why), Is.False, what + " as a reel");
            Assert.That(why, Is.Not.Null.And.Not.Empty, what);
        }

        private static readonly byte[][] NotNumbers =
        {
            BitConverter.GetBytes(float.NaN), BitConverter.GetBytes(float.PositiveInfinity),
            BitConverter.GetBytes(float.NegativeInfinity), new byte[] { 1, 0, 0x80, 0x7F },
        };

        [Test]
        public void ABodyOfAnotherLengthIsRefused()
        {
            Refused(null, "null");
            foreach (byte[] whole in new[] { Bytes(Limit()), Bytes(Reel()) })
            {
                for (int n = 0; n < whole.Length; n++) Refused(whole.Take(n).ToArray(), n + " bytes");
                Refused(whole.Concat(new byte[1]).ToArray(), "one more byte");
                Refused(whole.Concat(whole).ToArray(), "two in one");
            }
        }

        [Test]
        public void ALimitNoWindowGivesIsRefused()
        {
            byte[] good = Bytes(Limit());
            for (int kind = 0; kind < 256; kind++) if (kind != 11) Refused(With(good, 0, (byte)kind), "kind " + kind);
            for (int chr = 0; chr < 256; chr++)
                Assert.That(OverdriveSyncCodec.TryRead(With(good, 5, (byte)chr), out OverdriveLimit _, out _), Is.EqualTo(chr is 0 or 2 or 5), "chr " + chr);
            foreach (int count in new[] { -1, 17, int.MinValue, int.MaxValue, 0x100, 0x10000 })
                Refused(With(good, 10, BitConverter.GetBytes(count)), "count " + count);
            foreach (byte[] f in NotNumbers) { Refused(With(good, 14, f), "x"); Refused(With(good, 18, f), "y"); }
        }

        [Test]
        public void AReelThatWouldCrashAPeerIsRefused()
        {
            byte[] good = Bytes(Reel());
            for (int chr = 0; chr < 256; chr++) if (chr != 4) Refused(With(good, 5, (byte)chr), "chr " + chr);
            // one symbol changed: a spin runs whole or not at all
            for (int k = 0; k < 12; k++)
                for (int symbol = 0; symbol < 256; symbol++)
                    Assert.That(OverdriveSyncCodec.TryRead(With(good, 10 + k, (byte)symbol), out OverdriveReel _, out _),
                        Is.EqualTo(k < 3 ? symbol <= 10 : symbol == 255), $"symbol {symbol} at {k}");
            Refused(With(good, 10, Spins(0)), "no spin at all");
            Refused(With(good, 10, Spins(1, 1, 255, 2)), "half a spin");
            Refused(With(good, 10, Spins(3, 9, 11, 9)), "symbol 11");
            foreach (byte[] f in NotNumbers) { Refused(With(good, 22, f), "time"); Refused(With(good, 26, f), "start"); }
        }

        [Test]
        public void EveryKindOfReelsIsAccepted()
        {
            foreach (byte[] symbols in FourReels.Append(new byte[] { 1, 1, 1, 255, 255, 255, 5, 5, 5, 255, 255, 255 }).Append(new byte[12]))
            {
                var r = Reel(); r.Symbols = symbols;
                Assert.That(OverdriveSyncCodec.TryRead(Bytes(r), out OverdriveReel back, out string why), Is.True, why);
                Assert.That(back.Symbols, Is.EqualTo(symbols));
            }
        }

        [Test]
        public void WhatIsReadIsWhatWasSentAndNoiseNeverThrows()
        {
            var random = new Random(64);
            int limits = 0, reels = 0;
            for (int i = 0; i < 20000; i++)
            {
                byte[] body;
                switch (i % 4)
                {
                    case 0: body = new byte[random.Next(0, 330)]; random.NextBytes(body); break;
                    case 1: body = new byte[22]; random.NextBytes(body); body[0] = 11; break;
                    case 2: body = With(Bytes(Limit()), random.Next(1, 22), (byte)random.Next(256)); break;
                    default: body = With(Bytes(Reel()), random.Next(1, 302), (byte)random.Next(256)); break;
                }
                if (OverdriveSyncCodec.TryRead(body, out OverdriveLimit l, out _)) { limits++; Assert.That(Bytes(l), Is.EqualTo(body)); }
                if (OverdriveSyncCodec.TryRead(body, out OverdriveReel r, out _)) { reels++; Assert.That(Bytes(r), Is.EqualTo(body)); }
            }
            Assert.That(limits, Is.GreaterThan(1000));
            Assert.That(reels, Is.GreaterThan(1000));
        }

        [Test]
        public void AResultNoMiniGameGivesIsNotWritten()
        {
            string why;
            Assert.That(OverdriveSyncCodec.Write(Limit(4), out why), Is.Null);
            Assert.That(OverdriveSyncCodec.Write(Limit(5, 17), out why), Is.Null);
            var l = Limit(); l.Y = float.NaN;
            Assert.That(OverdriveSyncCodec.Write(l, out why), Is.Null);
            foreach (Func<OverdriveReel, OverdriveReel> bad in new Func<OverdriveReel, OverdriveReel>[]
                     {
                         r => { r.Symbols = null; return r; }, r => { r.Brnd = null; return r; },
                         r => { r.Symbols = new byte[11]; return r; }, r => { r.Brnd = new uint[69]; return r; },
                         r => { r.Symbols[2] = 255; return r; }, r => { r.Symbols[7] = 11; return r; },
                         r => { r.Start = float.PositiveInfinity; return r; },
                     })
            {
                Assert.That(OverdriveSyncCodec.Write(bad(Reel()), out why), Is.Null);
                Assert.That(why, Is.Not.Empty);
            }
        }

        [Test]
        public void TheStructsHaveTheNativeSizes()
        {
            Assert.That(Marshal.SizeOf<FfxGame.OverdriveSyncEvent>(), Is.EqualTo(336));
            Assert.That(Marshal.SizeOf<FfxGame.OverdriveSyncState>(), Is.EqualTo(48));
        }

        // ---- ffxu.overdrive_sync --------------------------------------------------------------------------------------

        /// <summary>The native side as the host sees it: what it was told, and events made up by the test.</summary>
        private sealed class FakeGame : IOverdriveSyncGame
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<FfxGame.OverdriveSyncEvent> Told = new List<FfxGame.OverdriveSyncEvent>();
            public FfxGame.OverdriveSyncState Now = new FfxGame.OverdriveSyncState { Chr = -1 };
            public FfxGame.OverdriveInjected Says = FfxGame.OverdriveInjected.Taken;
            public int Beats, EventReads;
            public bool Runs = true;

            public bool Running => Runs;
            public bool Arm(bool on, uint timeoutMs)
            {
                Calls.Add(on ? "arm " + timeoutMs : "disarm");
                if (on && timeoutMs != 0 && (timeoutMs < 1000 || timeoutMs > 600000)) return false;
                Now.Armed = on ? 1u : 0;
                if (!on) Now.Running = 0;
                return true;
            }
            public bool Actors(uint mask) { Calls.Add("actors " + mask); return mask < 128; }
            public void Heartbeat() => Beats++;
            public bool State(out FfxGame.OverdriveSyncState state) { state = Now; return true; }
            public bool Event(ulong after, out FfxGame.OverdriveSyncEvent one, out ulong lost)
            {
                EventReads++;
                lost = 0;
                foreach (var e in Told) if (e.Id > after) { one = e; return true; }
                one = default;
                return false;
            }
            public FfxGame.OverdriveInjected Limit(uint battle, in OverdriveLimit l)
            { Calls.Add($"limit {battle} {l.Chr} {l.Seq} {l.Count} {l.X} {l.Y}"); return Says; }
            public FfxGame.OverdriveInjected Reel(uint battle, in OverdriveReel r)
            { Calls.Add($"reel {battle} {r.Seq} {string.Join(",", r.Symbols)} {r.Time} {r.Start} {r.Brnd[67]}"); return Says; }

            public void Battle() { Now.Battle++; Now.Running = 1; }
            public void Tell(FfxGame.OverdriveSyncEvent e)
            {
                e.Id = (ulong)Told.Count + 1;
                e.Battle = Now.Battle;
                e.Symbols ??= new byte[12];
                e.Brnd ??= new uint[68];
                Told.Add(e);
                Now.Events = (uint)e.Id;
            }
        }

        private sealed class Services : ModNetServices, IModOverdrives
        {
            public readonly FakeGame Game = new FakeGame();
            public bool None;
            public IOverdriveSyncGame OverdriveGame => None ? null : Game;
        }

        private string _dir;
        private Services _services;
        private ModHost _host;
        private readonly Dictionary<string, bool> _choice = new Dictionary<string, bool>();

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-od-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _choice.Clear();
            Fresh(new Services());
        }

        private void Fresh(Services services)
        {
            _services = services;
            _host = new ModHost(services, new ModState { Map = 7, Update = 1 }, id => _choice.TryGetValue(id, out bool on) ? on : (bool?)null, () => 0);
        }

        [TearDown]
        public void Clean()
        {
            _host.UnloadAll();
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        private FakeGame Game => _services.Game;
        /// <summary>What the mods logged, without the host's own line for each it loaded.</summary>
        private List<string> Said => _services.Logs.Where(l => !l.StartsWith("loaded ", StringComparison.Ordinal)).ToList();
        private string Last => Said.Last();
        private ModHost.Mod Mod(string id = "od") => _host.Find(id);

        private void Write(string lua, string id = "od", int api = 64, string keys = Keys)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0\"\napi = {api}\n{keys}");
            File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private const string Keys = "net = true\nshared_battle = true\n";
        private const string Say = "od, bs = ffxu.overdrive_sync, ffxu.battle_sync\n"
            + "function say(...) local t = {...} for i = 1, select('#', ...) do t[i] = tostring(t[i]) end ffxu.log(table.concat(t, ' ')) end\n";
        /// <summary>Armed for Tidus, and on each update what <c>poll</c> gives.</summary>
        private const string Armed = Say + "say('arm', od.arm{ actors = { 0 }, battle = 77 })\n"
            + "ffxu.on('update', function() for _, e in ipairs(od.poll()) do say(e.kind, e.battle, e.chr, e.seq, e.remote, e.from, e.count, e.x, e.y, e.send, e.body and #e.body) last = e end end)\n";

        private void Load(string lua, string id = "od") { Write(lua, id); _host.LoadAll(_dir); Runs(id); }
        private void Runs(string id = "od") => Assert.That(Mod(id).Running, Is.True, Mod(id).Error);
        private void Update() { _host.PollOverdrives(); _host.Fire(ModEvent.Update); Runs(); }

        /// <summary>Lua's text of a body.</summary>
        private static string Quote(byte[] body) => "'" + string.Concat(body.Select(b => "\\" + b.ToString("000"))) + "'";

        [Test]
        public void ArmPlayAndTellTheResult()
        {
            Load(Armed);
            Assert.That(Last, Is.EqualTo("arm true"));
            Assert.That(Game.Calls, Is.EqualTo(new[] { "actors 1", "arm 0" }), "the seats before the first window can open");
            Assert.That(_host.OverdriveOwner, Is.EqualTo("od"));
            Game.Battle();
            Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 1, Chr = 0, Seq = 1 });
            Update();
            Assert.That(Last, Is.EqualTo("overdrive_open 77 0 1 false nil nil nil nil nil nil"));
            Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 2, Chr = 0, Seq = 1, From = 1, Count = 1, X = 2.5f, Y = 3 });
            Update();
            Assert.That(Last, Is.EqualTo("overdrive_result 77 0 1 false player 1 2.5 3 true 22"));
            int said = Said.Count, reads = Game.EventReads;
            for (int i = 0; i < 5; i++) Update();
            Assert.That((Said.Count, Game.EventReads), Is.EqualTo((said, reads)), "nothing new, nothing read");
        }

        [Test]
        public void TheBodyOfAResultIsTheWires()
        {
            Load(Armed + "ffxu.on('frame', function() local r = od.decode_reel(last.body) say(r.battle, r.seq, r.symbols[1], r.symbols[12], r.time, r.start, r.brnd[68], #r.brnd) end)");
            Game.Battle();
            var reel = Reel();
            Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 2, Chr = 4, Seq = 3, From = 1, X = 7.5f, Y = 20, Symbols = reel.Symbols, Brnd = reel.Brnd });
            Update();
            Assert.That(Last, Is.EqualTo("overdrive_result 77 4 3 false player 0 7.5 20 true 302"));
            _host.Fire(ModEvent.Frame);
            Assert.That(Last, Is.EqualTo($"77 3 2 255 7.5 20 {reel.Brnd[67]} 68"));
        }

        [Test]
        public void EveryKindOfReelsIsSentAndApplied()
        {
            Load(Armed + "ffxu.on('frame', function() say(od.apply_result(last.body)) end)");
            Game.Battle();
            foreach (byte[] symbols in FourReels)
            {
                Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 2, Chr = 4, Seq = 1, From = 1, X = 17.8f, Y = 20, Symbols = symbols });
                Update();
                Assert.That(Last, Does.EndWith(" true 302"), string.Join(",", symbols));
                _host.Fire(ModEvent.Frame);
                Assert.That(Last, Is.EqualTo("true"));
                Assert.That(Game.Calls.Last(), Is.EqualTo($"reel 1 1 {string.Join(",", symbols)} 17.8 20 0"));
            }
        }

        [Test]
        public void OnlyThisGamesResultsAreItsToSend()
        {
            Load(Armed);
            Game.Battle();
            foreach (var (from, name, send) in new[] { (2u, "owner", false), (3u, "timeout", false), (4u, "release", false), (5u, "handover", true) })
            {
                Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 2, Chr = 2, Seq = 1, Remote = 1, From = from, Y = 4 });
                Update();
                Assert.That(Last, Is.EqualTo($"overdrive_result 77 2 1 true {name} 0 0 4 {(send ? "true 22" : "false nil")}"));
            }
        }

        [Test]
        public void AnotherPlayersResultIsApplied()
        {
            var l = Limit(); l.Battle = 77;
            var r = Reel(); r.Battle = 77;
            var other = Limit();
            Load(Armed + "ffxu.on('frame', function() for _, b in ipairs{ " + string.Join(", ", new[] { Bytes(l), Bytes(r), Bytes(other), new byte[] { 11 }, new byte[0] }.Select(Quote))
                + ", '\\11\u0100' } do say(od.apply_result(b)) end end)");
            Game.Battle();
            Game.Calls.Clear();
            _services.Logs.Clear();
            _host.Fire(ModEvent.Frame);
            Runs();
            Assert.That(Said[0], Is.EqualTo("true"));
            Assert.That(Said[1], Is.EqualTo("true"));
            Assert.That(Said[2], Is.EqualTo("false " + ModHost.OverdriveNoBattle));
            Assert.That(Said.Skip(3), Has.All.StartsWith("false "));
            Assert.That(Said.Count, Is.EqualTo(6));
            Assert.That(Game.Calls, Is.EqualTo(new[] { "limit 1 5 2 7 1.5 4", $"reel 1 1 {string.Join(",", r.Symbols)} 7.5 20 {r.Brnd[67]}" }));
            foreach (var no in new[] { FfxGame.OverdriveInjected.Late, FfxGame.OverdriveInjected.NotRemote, FfxGame.OverdriveInjected.TooEarly, FfxGame.OverdriveInjected.NotNow, FfxGame.OverdriveInjected.Invalid })
            {
                Game.Says = no;
                _services.Logs.Clear();
                _host.Fire(ModEvent.Frame);
                Assert.That(Said[0], Does.StartWith("false ").And.Length.GreaterThan(10), no.ToString());
            }
        }

        /// <summary><c>bs.overdrive_result</c> is <c>od.apply_result</c> beside the other calls of a battle: the same answers, and
        /// the game is told the same.</summary>
        [Test]
        public void BattleSyncTakesAResultToo()
        {
            var l = Limit(); l.Battle = 77;
            var r = Reel(); r.Battle = 77;
            byte[] tooMany = Bytes(l);
            tooMany[10] = 17; // hits
            var bodies = new[] { Bytes(l), Bytes(r), Bytes(Limit()), tooMany, new byte[] { 11 }, new byte[0], new byte[400] };
            Load(Armed + "bodies = { " + string.Join(", ", bodies.Select(Quote)) + ", '\\11\u0100' }\n"
                + "function all(take) local t = {} for i, b in ipairs(bodies) do local ok, why = take(b) t[i] = tostring(ok) .. ' ' .. tostring(why) end say(table.concat(t, '|')) end\n"
                + "ffxu.on('frame', function() all(od.apply_result) end) ffxu.on('room_enter', function() all(bs.overdrive_result) end)");
            Game.Battle();
            (string[] Said, string[] Told) Run(Action fire)
            {
                _services.Logs.Clear();
                Game.Calls.Clear();
                fire();
                Runs();
                return (Last.Split('|'), Game.Calls.ToArray());
            }
            foreach (FfxGame.OverdriveInjected says in Enum.GetValues(typeof(FfxGame.OverdriveInjected)))
            {
                Game.Says = says;
                var old = Run(() => _host.Fire(ModEvent.Frame));
                var got = Run(() => _host.Fire(ModEvent.RoomEnter, 1, 0, "x"));
                Assert.That(got.Said, Is.EqualTo(old.Said), says.ToString());
                Assert.That(got.Told, Is.EqualTo(old.Told), says.ToString());
                Assert.That(got.Said.Length, Is.EqualTo(8));
                Assert.That(got.Told, Is.EqualTo(new[] { "limit 1 5 2 7 1.5 4", $"reel 1 1 {string.Join(",", r.Symbols)} 7.5 20 {r.Brnd[67]}" }), "only the two good ones reach the game");
                bool taken = says == FfxGame.OverdriveInjected.Taken;
                Assert.That(got.Said.Take(2).All(l => taken ? l == "true nil" : l.StartsWith("false ", StringComparison.Ordinal)), Is.True, $"{says}: {got.Said[0]}, {got.Said[1]}");
                Assert.That(got.Said[2], Is.EqualTo("false " + ModHost.OverdriveNoBattle));
                Assert.That(got.Said.Skip(3), Has.All.StartsWith("false "));
            }
        }

        [Test]
        public void BattleSyncTakesAStringFromTheModThatHoldsTheOverdrives()
        {
            Load(Say + "say(bs.overdrive_result('x')) say(pcall(bs.overdrive_result)) say(pcall(bs.overdrive_result, {}))\n"
                + "od.arm{ actors = {}, battle = 77 } od.disarm() say(bs.overdrive_result('x'))");
            Assert.That(Said[0], Is.EqualTo("false " + ModHost.OverdriveNotHeld));
            Assert.That(Said[1], Does.StartWith("false ").And.Contains("overdrive_result"));
            Assert.That(Said[2], Does.StartWith("false ").And.Contains("overdrive_result"));
            Assert.That(Said[3], Is.EqualTo("false " + ModHost.OverdriveNotHeld));
        }

        [Test]
        public void ABattlesNumberIsTheRoomsForTheOneRunningOrTheNext()
        {
            Load(Say + "ffxu.on('update', function() step = (step or 0) + 1 say(od.arm{ actors = {}, battle = 100 + step }) end)\n"
                + "ffxu.on('frame', function() for _, e in ipairs(od.poll()) do say(e.battle) end end)");
            void Opened(string battle)
            {
                Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 1, Chr = 0, Seq = 1, Remote = 1 });
                _host.Fire(ModEvent.Frame);
                Assert.That(Last, Is.EqualTo(battle));
            }
            Update();                 // 101, before the first battle starts
            Game.Battle();
            Opened("101");
            Game.Now.Running = 0;
            Game.Battle();
            Opened("nil");            // the mod has not said which one this is
            Update();                 // 102, in the middle of it
            Opened("102");
            Assert.That(Game.Calls.Count(c => c.StartsWith("arm")), Is.EqualTo(1), "armed once");
        }

        [Test]
        public void EncodeAndDecodeGoRound()
        {
            Load(Say
                + "local b = od.encode_limit{ battle = 7, chr = 5, seq = 1, count = 16, x = 0, y = 4 }\n"
                + "local l = od.decode_limit(b) say('limit', #b, l.battle, l.chr, l.seq, l.count, l.x, l.y)\n"
                + "local s, w = {}, {} for i = 1, 12 do s[i] = i <= 3 and 10 or 255 end for i = 1, 68 do w[i] = 4294967295 end\n"
                + "local r = od.encode_reel{ battle = 7, chr = 4, seq = 1, symbols = s, time = 0.5, start = 20, brnd = w }\n"
                + "local d = od.decode_reel(r) say('reel', #r, d.chr, d.symbols[3], d.symbols[4], d.time, d.brnd[1])\n"
                + "s[1] = 255 say('bad', od.encode_reel{ battle = 7, chr = 4, seq = 1, symbols = s, time = 0.5, start = 20, brnd = w })\n"
                + "say('bad', od.encode_limit{ battle = 7, chr = 1, seq = 1, count = 0, x = 0, y = 4 })\n"
                + "say('bad', od.encode_limit{ battle = 7, chr = 0, seq = 1, count = 0, x = 0/0, y = 1e300 })\n"
                + "say('bad', od.decode_limit(r)) say('bad', od.decode_reel(b)) say('bad', od.decode_limit(''))\n"
                + "say('error', pcall(od.encode_limit, { battle = 7, chr = 0, seq = 1.5, count = 0, x = 0, y = 0 }))\n"
                + "say('error', pcall(od.encode_reel, { battle = 7, chr = 4, seq = 1, symbols = { 1 }, time = 0, start = 0, brnd = w }))\n");
            Assert.That(Said[0], Is.EqualTo("limit 22 7 5 1 16 0 4"));
            Assert.That(Said[1], Is.EqualTo("reel 302 4 10 255 0.5 4294967295"));
            Assert.That(Said.Skip(2).Take(6), Has.All.StartsWith("bad nil "));
            Assert.That(Said.Count, Is.EqualTo(10));
            Assert.That(Said.Skip(8), Has.All.StartsWith("error false "));
        }

        [Test]
        public void WrongCallsAreErrorsAndChangeNothing()
        {
            Load(Say + "for _, a in ipairs{ {}, { actors = 3 }, { actors = { 7 } }, { actors = { -1 } }, { actors = { 0.5 } }, { actors = {}, battle = -1 },\n"
                + "  { actors = {}, timeout = 'x' }, { actors = {}, other = 1 } } do say(pcall(od.arm, a)) end\n"
                + "say(od.arm{ actors = {}, timeout = 0.2 })\nsay(pcall(function() od.arm = 1 end))");
            Assert.That(Said.Take(8), Has.All.StartsWith("false "));
            Assert.That(Said[8], Does.StartWith("false "), "a timeout the native side refuses");
            Assert.That(Said[9], Does.StartWith("false ").And.Contains("read-only"));
            Assert.That(_host.OverdriveOwner, Is.Null);
        }

        // ---- the gate -------------------------------------------------------------------------------------------------

        private void GateRefuses(string why, string keys = Keys)
        {
            Write(Say + "say(od.arm{ actors = { 0 } }) say(od.apply_result('')) say(bs.overdrive_result('')) say(od.encode_limit{}) say(od.decode_reel('')) say(#od.poll()) say(od.status().armed)", keys: keys);
            _host.LoadAll(_dir);
            Runs();
            Assert.That(Said, Is.EqualTo(new[] { "false " + why, "false " + why, "false " + why, "nil " + why, "nil " + why, "0", "false" }));
            Assert.That(Game.Calls, Is.Empty);
        }

        [Test] public void AModThatDoesNotAskIsRefused([Values("", "net = true\n", "net = true\nshared_battle = false\n")] string keys) => GateRefuses(ModHost.SharedNotAsked, keys);
        [Test] public void ThePlayersSwitchOffRefuses() { _services.Allowed = false; GateRefuses(ModHost.NetOff); }

        /// <summary>A runtime with all that APIs 61, 63 and 64 ask for.</summary>
        private sealed class Everything : ModBattleSyncServices, IModEncounters, IModOverdrives
        {
            public readonly FakeGame Overdrives = new FakeGame();
            public IOverdriveSyncGame OverdriveGame => Overdrives;
            public ModEncounterSwitches Encounters() => new ModEncounterSwitches { Valid = true, Game = true, Gear = true, Mode = 1 };
            public void WantEncounters(bool off, bool hold) { }
            public FfxGame.EncounterZone EncounterZone(int room, out string why) { why = null; return null; }
            public string FieldWarp(int room, int entrance) => null;
        }

        /// <summary>One gate for whatever changes battles for players together: the same mod gets the same word everywhere.</summary>
        [Test]
        public void TheGateIsTheOneOfApis61And63()
        {
            void Says(IModServices services, List<string> logs, string keys, string battle, string encounters, string overdrives)
            {
                _host.UnloadAll();
                logs.Clear();
                _host = new ModHost(services, new ModState { Map = 7, Update = 1 }, null, () => 0);
                Write(Say + "say('61', bs.acquire()) say('63', ffxu.encounters.hold(true)) say('64', od.arm{ actors = {} })", keys: keys);
                _host.LoadAll(_dir);
                Runs();
                string Of(string why) => why == null ? "true" : "false " + why;
                Assert.That(logs.Where(l => l.StartsWith("6", StringComparison.Ordinal)), Is.EqualTo(new[] { "61 " + Of(battle), "63 " + Of(encounters), "64 " + Of(overdrives) }), keys);
            }
            var all = new Everything();
            Says(all, all.Logs, Keys, null, null, null);
            foreach (string keys in new[] { "", "net = true\n" }) Says(all, all.Logs, keys, ModHost.SharedNotAsked, ModHost.SharedNotAsked, ModHost.SharedNotAsked);
            all.Allowed = false;
            Says(all, all.Logs, Keys, ModHost.NetOff, ModHost.NetOff, ModHost.NetOff);
            // a runtime without a network, and one with nothing but that
            var plain = new ModNetPlainServices();
            Says(plain, plain.Logs, Keys, ModHost.NetMissing, ModHost.NetMissing, ModHost.NetMissing);
            var net = new ModNetServices();
            Says(net, net.Logs, Keys, ModHost.BattleMissing, ModHost.EncountersMissing, ModHost.OverdriveMissing);
        }

        [Test]
        public void WithoutAGameNothingIsArmed()
        {
            _services.None = true;
            Load(Say + "say(od.arm{ actors = { 0 } })");
            Assert.That(Last, Is.EqualTo("false " + ModHost.OverdriveNoGame));
            Game.Runs = _services.None = false;
            _host.Reload("od");
            Assert.That(Last, Is.EqualTo("false " + ModHost.OverdriveNoGame));
            Assert.That(_host.OverdriveOwner, Is.Null);
        }

        [Test]
        public void AnOlderModDoesNotSeeIt()
        {
            Write("ffxu.log(tostring(ffxu.overdrive_sync) .. ' ' .. tostring(ffxu.battle_sync.overdrive_result))", api: 63);
            _host.LoadAll(_dir);
            Runs();
            Assert.That(Last, Is.EqualTo("nil nil"));
        }

        [Test]
        public void OneModHoldsThem()
        {
            Write(Say + "say('a', od.arm{ actors = { 0 } })", "a");
            Write(Say + "say('b', od.arm{ actors = { 1 } }) say('b', od.disarm()) say('b', od.apply_result('x')) say('b', #od.poll())", "b");
            _host.LoadAll(_dir);
            Assert.That(Said[0], Is.EqualTo("a true"));
            Assert.That(Said[1], Does.StartWith("b false").And.Contains(" a"));
            Assert.That(Said[2], Is.EqualTo("b false " + ModHost.OverdriveNotHeld));
            Assert.That(Said[3], Is.EqualTo("b false " + ModHost.OverdriveNotHeld));
            Assert.That(Said[4], Is.EqualTo("b 0"));
            Assert.That(Game.Calls, Is.EqualTo(new[] { "actors 1", "arm 0" }));
        }

        // ---- letting go -----------------------------------------------------------------------------------------------

        private void LetGo(string what)
        {
            Assert.That(Game.Calls.Last(), Is.EqualTo("disarm"), what);
            Assert.That(Game.Now.Armed, Is.Zero, what);
            Assert.That(_host.OverdriveOwner, Is.Null, what);
            int beats = Game.Beats;
            _host.PollOverdrives();
            Assert.That(Game.Beats, Is.EqualTo(beats), what + ": nobody speaks for it");
        }

        [Test]
        public void EveryWayAModStopsLetsGo()
        {
            foreach (var (what, stop) in new (string, Action)[]
                     {
                         ("disarm", () => _host.Fire(ModEvent.Frame)),
                         ("an error", () => _host.Fire(ModEvent.RoomEnter, 1, 0, "x")),
                         ("off", () => { _choice["od"] = false; _host.LoadAll(_dir); }),
                         ("unload", () => _host.UnloadAll()),
                         ("the player's switch", () => { _services.Allowed = false; _host.PollOverdrives(); }),
                     })
            {
                Clean();
                MakeFolder();
                Load(Armed + "ffxu.on('frame', function() say(od.disarm()) end) ffxu.on('room_enter', function() error('x') end)");
                Game.Battle();
                Assert.That(Game.Now.Armed, Is.EqualTo(1), what);
                stop();
                LetGo(what);
            }
        }

        [Test]
        public void AReloadLetsGoAndArmsAgain()
        {
            Load(Armed);
            Game.Battle();
            _host.Reload("od");
            Runs();
            Assert.That(Game.Calls, Is.EqualTo(new[] { "actors 1", "arm 0", "disarm", "actors 1", "arm 0" }));
            Assert.That(_host.OverdriveOwner, Is.EqualTo("od"));
        }

        [Test]
        public void TheHostSpeaksForItEveryFrame()
        {
            Load(Armed);
            for (int i = 0; i < 3; i++) _host.PollOverdrives();
            Assert.That(Game.Beats, Is.EqualTo(3));
        }

        [Test]
        public void AModHearsThatTheNativeSideStopped()
        {
            Load(Armed);
            Game.Now.Armed = 0; // silent for too long, or another game
            Update();
            Assert.That(Last, Does.StartWith("overdrive_off"));
            Assert.That(_host.OverdriveOwner, Is.Null);
            int said = Said.Count;
            Update();
            Assert.That(Said.Count, Is.EqualTo(said), "once");
        }

        [Test]
        public void StatusSaysWhatIsHeld()
        {
            Load(Armed + "ffxu.on('frame', function() local s = od.status() say(s.owner, s.armed, s.battle, s.chr, s.seq, s.remote, s.open, s.queued) end)");
            _host.Fire(ModEvent.Frame);
            Assert.That(Last, Is.EqualTo("od true nil nil nil nil nil 0"));
            Game.Battle();
            Game.Now.Chr = 5; Game.Now.Seq = 2; Game.Now.Remote = 1; Game.Now.OpenMs = 1500; Game.Now.Queued = 1;
            _host.Fire(ModEvent.Frame);
            Assert.That(Last, Is.EqualTo("od true 77 5 2 true 1.5 1"));
        }

        [Test]
        public void TheExampleInTheDocsRuns()
        {
            string docs = null;
            // tools/unity.sh runs the tests in a mirror under .scratch, so the repository's root is at no fixed depth
            for (var up = new DirectoryInfo(UnityEngine.Application.dataPath); up != null && docs == null; up = up.Parent)
            {
                string at = Path.Combine(up.FullName, "docs", "modding.md");
                if (File.Exists(at)) docs = File.ReadAllText(at).Replace("\r\n", "\n");
            }
            Assert.That(docs, Is.Not.Null, "docs/modding.md above the project");
            int from = docs.IndexOf("\n## API version 64\n", StringComparison.Ordinal);
            Assert.That(from, Is.GreaterThan(0), "docs/modding.md has no API 64");
            from = docs.IndexOf("```lua\n", from, StringComparison.Ordinal) + 7;
            string example = docs.Substring(from, docs.IndexOf("```", from, StringComparison.Ordinal) - from);
            Assert.That(example, Does.Contain("net = true").And.Contain("shared_battle = true"), "the keys it needs");
            Load(example
                + "\nshared_battle_begins(77, { 0, 4 })\nffxu.on('room_enter', function() from_peer(" + Quote(Bytes(new OverdriveLimit { Battle = 77, Chr = 5, Seq = 1, Count = 3, Y = 4 })) + ") end)");
            Assert.That(Game.Calls, Is.EqualTo(new[] { "actors 17", "arm 0" }));
            Game.Battle();
            Game.Tell(new FfxGame.OverdriveSyncEvent { Kind = 2, Chr = 0, Seq = 1, From = 1, Count = 1, X = 1, Y = 3 });
            _host.PollOverdrives();
            _host.Fire(ModEvent.Frame);
            Runs();
            Assert.That(Said, Does.Contain("to the others: 22 bytes"));
            _host.Fire(ModEvent.RoomEnter, 1, 0, "x");
            Runs();
            Assert.That(Game.Calls.Last(), Is.EqualTo("limit 1 5 1 3 0 4"));
        }
    }
}
