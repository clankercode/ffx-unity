// FFXU (lane B62, lua-mods): the mod loader, its sandbox and API version 1, without the game.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFXU.Api;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.RoomMap;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed partial class ModdingTests
    {
        /// <summary>Records what the mods asked for, in order.</summary>
        private partial class Services : IModServices
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<string> Errors = new List<string>();
            public readonly Dictionary<string, string> Panels = new Dictionary<string, string>();
            public string SpeedRefusal;
            public string PauseRefusal;

            public void Log(string modId, string text, bool error)
            {
                Calls.Add("log " + modId + ": " + text);
                if (error) Errors.Add(modId + ": " + text);
            }

            public void Toast(string modId, string text, bool error) => Calls.Add("toast " + modId + ": " + text);

            public void SetPanel(string modId, string title, IReadOnlyList<string> lines)
            {
                if (title == null) Panels.Remove(modId);
                else Panels[modId] = title + "|" + string.Join("|", lines);
            }

            public string RequestSpeed(double speed) { Calls.Add("speed " + speed); return SpeedRefusal; }
            public string RequestPause(object owner, bool on) { Calls.Add("pause " + on); return PauseRefusal; }
            public string RequestQuickSave() { Calls.Add("save"); return "no saving here"; }
            public readonly Dictionary<string, string> Keys = new Dictionary<string, string>();
            public string BindKey(string modId, string modName, string name, string key, string label)
            {
                if (key == "F7") return "FFXU (reserved)";
                foreach (var kv in Keys) if (kv.Value == key && kv.Key != modId + "/" + name) return "held by " + kv.Key;
                Keys[modId + "/" + name] = key;
                return null;
            }
            public void ReleaseKeys(string modId)
            {
                foreach (var k in new List<string>(Keys.Keys)) if (k.StartsWith(modId + "/", StringComparison.Ordinal)) Keys.Remove(k);
            }

            public readonly Dictionary<string, string> FileOverrides = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<int, string> MonsterJson = new Dictionary<int, string>();

            public int MonsterReads;
            public string ReadMonsterJson(int id)
            {
                MonsterReads++;
                return MonsterJson.TryGetValue(id, out var json) ? json : null;
            }
            public readonly Dictionary<string, string> KernelJson = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<string, string> Messages = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly List<string> EditorReads = new List<string>();

            public string ReadKernelJson(string table, int id, out string error)
            {
                EditorReads.Add($"kernel {table} {id}");
                error = KernelJson.ContainsKey(table + "/" + id) ? null : $"{table} has no record {id}";
                return KernelJson.TryGetValue(table + "/" + id, out var json) ? json : null;
            }

            public string ReadMessage(string document, string key, out string error)
            {
                EditorReads.Add($"message {document} {key}");
                error = Messages.ContainsKey(document + "#" + key) ? null : $"{document} has no line {key}";
                return Messages.TryGetValue(document + "#" + key, out var text) ? text : null;
            }

            public string RegisterFileOverride(string modId, string archivePath, string hostPath)
            {
                FileOverrides[modId + "|" + archivePath] = hostPath;
                return null;
            }

            public bool ClearFileOverride(string modId, string archivePath) =>
                FileOverrides.Remove(modId + "|" + archivePath);

            public void ClearFileOverrides(string modId)
            {
                foreach (var k in new List<string>(FileOverrides.Keys))
                    if (k.StartsWith(modId + "|", StringComparison.Ordinal)) FileOverrides.Remove(k);
            }

            public ModFireState FireState = new ModFireState(true, true, 4, 1, 1.0f, 1.0f);
            public readonly Dictionary<string, (float? B, float? W, bool? Wep)> FireTunings = new Dictionary<string, (float? B, float? W, bool? Wep)>(StringComparer.Ordinal);

            public ModFireState ReadFireState() => FireState;

            public FFXU.Runtime.UI.Blitz.BlitzState Blitz;
            public FFXU.Runtime.UI.Blitz.BlitzState ReadBlitzState() => Blitz;

            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState Extra;
            public FFXU.Runtime.UI.FieldMenu.ExtraMenusState ReadExtraMenusState() => Extra;

            public string SetFireTuning(string modId, float? brightness, float? warmth, bool? weaponFire, bool? bladeFire = null, bool? gearFire = null,
                string bladeStyle = null)
            {
                FireTunings[modId] = (brightness, warmth, weaponFire);
                FireState = new ModFireState(
                    FireState.Enabled,
                    weaponFire ?? FireState.WeaponFire,
                    FireState.Active,
                    FireState.WeaponActive,
                    brightness ?? FireState.Brightness,
                    warmth ?? FireState.Warmth,
                    bladeFire ?? FireState.BladeFire,
                    gearFire ?? FireState.GearFire,
                    bladeStyle ?? FireState.BladeStyle);
                return null;
            }

            public void ClearFireTuning(string modId)
            {
                if (FireTunings.Remove(modId))
                    FireState = new ModFireState(FireState.Enabled, true, FireState.Active, FireState.WeaponActive, 1.0f, 1.0f);
            }

            // ---- API 6 (lane B172): the real clip parser and registry behind the recorded calls ----
            public string ClipRefusal;

            public int RegisterClipOverride(string modId, ModClipRequest request, out string error)
            {
                Calls.Add($"clip {modId} {request.Model}:0x{request.Number:x4} {Path.GetFileName(request.Path)} blend {request.Blend}");
                if (ClipRefusal != null) { error = ClipRefusal; return 0; }
                var clip = FFXU.Runtime.Animation.AnimClip.Parse(File.ReadAllText(request.Path), Path.GetFileName(request.Path), out error);
                if (clip == null) return 0;
                return FFXU.Runtime.Animation.ClipOverrides.Register(modId, request.Model, (ushort)request.Number, clip,
                    request.Loop ?? clip.Loop, request.Blend, request.Mask, out error);
            }

            public bool ClearClipOverride(string modId, int id) => FFXU.Runtime.Animation.ClipOverrides.Clear(modId, id);

            public void ClearClipOverrides(string modId) => FFXU.Runtime.Animation.ClipOverrides.ClearOwner(modId);

            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            {
                error = null; kind = "person";
                bones = new[] { "Hips", "Spine", "Head" };
                sockets = new[] { "Head", "Hand.R" };
                if (model == "c001") return true;
                bones = sockets = null; error = model + " has no rig map";
                return false;
            }

            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            {
                frame = new ModSocket { X = 1, Y = 2, Z = 3, Qw = 1 };
                error = slot == 1 && name == "Hand.R" ? null : "no socket";
                return error == null;
            }

            public List<string> Logs(string modId)
            {
                var list = new List<string>();
                string prefix = "log " + modId + ": ";
                foreach (var c in Calls) if (c.StartsWith(prefix, StringComparison.Ordinal)) list.Add(c.Substring(prefix.Length));
                return list;
            }
        }

        private string _dir;
        private Services _services;
        private ModState _state;

        [SetUp]
        public void MakeFolder()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ffxu-mod-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _services = new Services();
            _state = new ModState { Map = 7, MapName = "Besaid", Update = 1 };
            _state.Party.Add(new ModPartyMember { Index = 0, Name = "Tidus", Hp = 520, MaxHp = 520, Mp = 12, MaxMp = 12 });
        }

        [TearDown]
        public void RemoveFolder()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
            FFXU.Runtime.Animation.ClipOverrides.ResetForTest();
        }

        private static string Toml(string id, int api = 1, string extra = "") =>
            $"id = \"{id}\"\nname = \"Mod {id}\"\nversion = \"1.0\"\napi = {api}\n{extra}";

        private void Write(string id, string lua, string toml = null)
        {
            string folder = Path.Combine(_dir, id);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "mod.toml"), toml ?? Toml(id));
            if (lua != null) File.WriteAllText(Path.Combine(folder, "main.lua"), lua);
        }

        private ModHost Load(Func<string, bool?> choice = null)
        {
            var host = new ModHost(_services, _state, choice, () => 0); // one log second: the rate limit is exact
            host.LoadAll(_dir);
            return host;
        }

        // ---- mod.toml ---------------------------------------------------------------------------------------------

        [Test]
        public void TomlReadsTheSubsetModsUse()
        {
            var t = MiniToml.Parse(
                "# a comment\n" +
                "name = \"Hello \\\"FFXU\\\"\" # after\n" +
                "path = 'C:\\raw'\n" +
                "count = 42\nneg = -3\nratio = 1.5\non = true\noff = false\n" +
                "list = [1, 2,\n  3, ] \n" +
                "a.b = \"dotted\"\n" +
                "[settings]\nspeed = 2\n\"quoted key\" = \"x\"\n");
            Assert.That(t["name"], Is.EqualTo("Hello \"FFXU\""));
            Assert.That(t["path"], Is.EqualTo("C:\\raw"));
            Assert.That(t["count"], Is.EqualTo(42L));
            Assert.That(t["neg"], Is.EqualTo(-3L));
            Assert.That(t["ratio"], Is.EqualTo(1.5));
            Assert.That(t["on"], Is.EqualTo(true));
            Assert.That(t["off"], Is.EqualTo(false));
            Assert.That(t["list"], Is.EqualTo(new List<object> { 1L, 2L, 3L }));
            Assert.That(((Dictionary<string, object>)t["a"])["b"], Is.EqualTo("dotted"));
            var settings = (Dictionary<string, object>)t["settings"];
            Assert.That(settings["speed"], Is.EqualTo(2L));
            Assert.That(settings["quoted key"], Is.EqualTo("x"));
        }

        [TestCase("a = 1\na = 2\n", 2)]
        [TestCase("a = bare\n", 1)]
        [TestCase("[t]\nx = 1\n[t]\n", 3)]
        [TestCase("a = { b = 1 }\n", 1)]
        [TestCase("a = \"open\n", 1)]
        public void TomlErrorsNameTheLine(string text, int line)
        {
            var e = Assert.Throws<MiniToml.ParseError>(() => MiniToml.Parse(text));
            Assert.That(e.Line, Is.EqualTo(line), e.Message);
        }

        [Test]
        public void AGoodManifestReadsEveryField()
        {
            var m = ModManifest.Parse(Toml("hello", 1, "entry = \"src/start.lua\"\nenabled = false\n[settings]\ntitle = \"Hi\"\n"), "hello", out string error);
            Assert.That(error, Is.Null);
            Assert.That(m.Id, Is.EqualTo("hello"));
            Assert.That(m.Name, Is.EqualTo("Mod hello"));
            Assert.That(m.Version, Is.EqualTo("1.0"));
            Assert.That(m.Api, Is.EqualTo(1));
            Assert.That(m.Entry, Is.EqualTo("src/start.lua"));
            Assert.That(m.Enabled, Is.False);
            Assert.That(m.Settings["title"], Is.EqualTo("Hi"));
            var defaults = ModManifest.Parse(Toml("hello"), "hello", out error);
            Assert.That(defaults.Entry, Is.EqualTo("main.lua"));
            Assert.That(defaults.Enabled, Is.True);
        }

        [TestCase("name = \"x\"\nversion = \"1\"\napi = 1\n", "id")]
        [TestCase("id = \"m\"\nversion = \"1\"\napi = 1\n", "name")]
        [TestCase("id = \"m\"\nname = \"x\"\napi = 1\n", "version")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\n", "api")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = 99\n", "API 99")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = 0\n", "api")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = \"1\"\n", "api")]
        [TestCase("id = \"other\"\nname = \"x\"\nversion = \"1\"\napi = 1\n", "folder")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = 1\nentry = \"../up.lua\"\n", "entry")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = 1\nentry = \"main.luac\"\n", "entry")]
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = 1\nenabled = \"yes\"\n", "enabled")]
        [TestCase("id = \"m\"\nname = x\n", "line 2")]
        public void ABadManifestSaysWhy(string text, string mentions)
        {
            Assert.That(ModManifest.Parse(text, "m", out string error), Is.Null);
            Assert.That(error, Does.Contain(mentions));
        }

        [Test]
        public void IdsAndScriptPathsAreChecked()
        {
            Assert.That(ModManifest.ValidId("battle-log"), Is.True);
            Assert.That(ModManifest.ValidId("a_1"), Is.True);
            Assert.That(ModManifest.ValidId("Battle"), Is.False);
            Assert.That(ModManifest.ValidId("-x"), Is.False);
            Assert.That(ModManifest.ValidId("a/b"), Is.False);
            Assert.That(ModManifest.SafeScriptPath("lib/util.lua"), Is.True);
            Assert.That(ModManifest.SafeScriptPath("/etc/x.lua"), Is.False);
            Assert.That(ModManifest.SafeScriptPath("a/../../x.lua"), Is.False);
            Assert.That(ModManifest.SafeScriptPath("C:x.lua"), Is.False);
            Assert.That(ModManifest.SafeScriptPath("x.txt"), Is.False);
        }

        // ---- the sandbox --------------------------------------------------------------------------------------------

        [Test]
        public void TheBlockedLibrariesAreAbsent()
        {
            Write("probe", @"
local names = { 'io', 'debug', 'load', 'loadfile', 'loadstring', 'dofile', 'collectgarbage', 'dynamic', 'json',
  'os.execute', 'os.exit', 'os.getenv', 'os.remove', 'os.rename', 'os.tmpname', 'string.dump' }
for _, n in ipairs(names) do
  local v = _G
  for part in string.gmatch(n, '[^.]+') do v = v and v[part] end
  ffxu.log(n .. '=' .. tostring(v))
end
ffxu.log('clock=' .. type(os.clock()))");
            Load();
            var logs = _services.Logs("probe");
            foreach (var line in logs)
                if (!line.StartsWith("clock", StringComparison.Ordinal) && !line.StartsWith("loaded", StringComparison.Ordinal))
                    Assert.That(line, Does.EndWith("=nil"), line);
            Assert.That(logs, Does.Contain("clock=number"), "time reading stays");
            Assert.That(logs.Count, Is.GreaterThanOrEqualTo(17));
        }

        [Test]
        public void RequireLoadsOnlyLuaInsideTheMod()
        {
            Write("req", "local u = require('lib.util') ffxu.log('util ' .. u.n) ffxu.log(tostring(pcall(require, '../x')))" +
                " ffxu.log(tostring(pcall(require, 'missing')))");
            Directory.CreateDirectory(Path.Combine(_dir, "req", "lib"));
            File.WriteAllText(Path.Combine(_dir, "req", "lib", "util.lua"), "return { n = 5 }");
            var host = Load();
            Assert.That(host.Find("req").Running, Is.True, host.Find("req").Error);
            var logs = _services.Logs("req");
            Assert.That(logs, Does.Contain("util 5"));
            Assert.That(logs, Does.Contain("false"));
            Assert.That(logs.FindAll(l => l == "false").Count, Is.EqualTo(2));
        }

        [DllImport("libc", EntryPoint = "symlink", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern int UnixSymlink([MarshalAs(UnmanagedType.LPUTF8Str)] string target, [MarshalAs(UnmanagedType.LPUTF8Str)] string linkpath);

        [Test]
        public void SymlinksOutsideTheModFolderAreRefused()
        {
            if (Path.DirectorySeparatorChar != '/') Assert.Ignore("Unix symlink test");
            string outside = Path.Combine(Path.GetTempPath(), "ffxu-mod-outside-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(outside);
            try
            {
                string outsideLua = Path.Combine(outside, "secret.lua");
                string outsideToml = Path.Combine(outside, "ext.toml");
                string outsideSettings = Path.Combine(outside, "settings.toml");
                File.WriteAllText(outsideLua, "return { secret = 'leaked' }");
                File.WriteAllText(outsideToml, Toml("sym-toml"));
                File.WriteAllText(outsideSettings, "leaked = true\n");

                // 1. Entry script symlink pointing outside
                Write("sym-entry", null);
                Assert.That(UnixSymlink(outsideLua, Path.Combine(_dir, "sym-entry", "main.lua")), Is.EqualTo(0));

                // 2. mod.toml symlink pointing outside
                Directory.CreateDirectory(Path.Combine(_dir, "sym-toml"));
                Assert.That(UnixSymlink(outsideToml, Path.Combine(_dir, "sym-toml", "mod.toml")), Is.EqualTo(0));
                File.WriteAllText(Path.Combine(_dir, "sym-toml", "main.lua"), "ffxu.log('should not run')");

                // 3. settings.toml symlink pointing outside
                Write("sym-settings", "ffxu.log('should not run')");
                Assert.That(UnixSymlink(outsideSettings, Path.Combine(_dir, "sym-settings", ModHost.SettingsFile)), Is.EqualTo(0));

                // 4. require() of a file symlink pointing outside
                Write("sym-req-file", "local s = require('lib.secret') ffxu.log('LEAK ' .. s.secret)");
                Directory.CreateDirectory(Path.Combine(_dir, "sym-req-file", "lib"));
                Assert.That(UnixSymlink(outsideLua, Path.Combine(_dir, "sym-req-file", "lib", "secret.lua")), Is.EqualTo(0));

                // 5. require() through a directory symlink pointing outside
                Write("sym-req-dir", "local s = require('ext.secret') ffxu.log('LEAK ' .. s.secret)");
                Assert.That(UnixSymlink(outside, Path.Combine(_dir, "sym-req-dir", "ext")), Is.EqualTo(0));

                // 6. Symlink to another file INSIDE the same mod folder stays allowed
                Write("sym-inside", "local u = require('alias') ffxu.log('inside ' .. u.n)");
                string innerLua = Path.Combine(_dir, "sym-inside", "inner.lua");
                File.WriteAllText(innerLua, "return { n = 7 }");
                Assert.That(UnixSymlink(innerLua, Path.Combine(_dir, "sym-inside", "alias.lua")), Is.EqualTo(0));

                var host = Load();
                foreach (var bad in new[] { "sym-entry", "sym-toml", "sym-settings", "sym-req-file", "sym-req-dir" })
                {
                    Assert.That(host.Find(bad).Running, Is.False, bad + " must be disabled");
                    Assert.That(host.Find(bad).Error, Does.Contain("outside"), bad + " error: " + host.Find(bad).Error);
                }
                Assert.That(host.Find("sym-inside").Running, Is.True, host.Find("sym-inside").Error);
                Assert.That(_services.Logs("sym-inside"), Does.Contain("inside 7"));

                // FolderStamp does not follow a symlinked directory outside the mod folder
                long stampBefore = ModRuntime.FolderStamp(Path.Combine(_dir, "sym-req-dir"));
                File.WriteAllText(Path.Combine(outside, "extra.txt"), "new outside file");
                long stampAfter = ModRuntime.FolderStamp(Path.Combine(_dir, "sym-req-dir"));
                Assert.That(stampAfter, Is.EqualTo(stampBefore), "FolderStamp must ignore symlinked subdirs");
            }
            finally
            {
                if (Directory.Exists(outside)) Directory.Delete(outside, true);
            }
        }

        [Test]
        public void TheStateIsReadOnly()
        {
            Write("ro", @"
ffxu.log(tostring(pcall(function() ffxu.state.map = 3 end)))
ffxu.log(tostring(pcall(function() ffxu.state.party[1].hp = 1 end)))
ffxu.log(tostring(pcall(rawset, ffxu.state, 'map', 3)))
ffxu.log(tostring(pcall(setmetatable, ffxu.state, {})))
ffxu.log(tostring(pcall(function() ffxu.ui.panel = nil end)))
ffxu.log(tostring(getmetatable(ffxu.state)))
ffxu.log(tostring(pcall(table.insert, ffxu.state.party, 1, { hp = 9999 })))
ffxu.log(tostring(pcall(table.remove, ffxu.state.party, 1)))
ffxu.log(tostring(pcall(table.sort, ffxu.state.party)))
ffxu.log(tostring(pcall(function() ffxu.settings.list[1] = 'z' end)))
ffxu.log('map ' .. ffxu.state.map .. ' ' .. ffxu.state.map_name .. ' ' .. ffxu.state.party[1].name .. ' ' .. #ffxu.state.party)",
                Toml("ro", 1, "[settings]\nlist = [\"a\", \"b\"]\n"));
            Load();
            var logs = _services.Logs("ro");
            Assert.That(logs.GetRange(0, 10), Is.EqualTo(new[] { "false", "false", "false", "false", "false", "false", "false", "false", "false", "false" }));
            Assert.That(logs, Does.Contain("map 7 Besaid Tidus 1"));
        }

        [Test]
        public void AnEndlessLoopIsStoppedWithinItsBudget()
        {
            Write("loop", "ffxu.on('update', function() while true do end end)");
            Write("pcall-loop", "ffxu.on('update', function() while true do pcall(function() while true do end end) end end)");
            Write("zz-fine", "ffxu.on('update', function() ffxu.log('still here') end)");
            var host = Load();
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("loop").Running, Is.False);
            Assert.That(host.Find("loop").Error, Does.Contain("budget"));
            Assert.That(host.Find("pcall-loop").Running, Is.False, "a pcall doesn't catch the budget");
            Assert.That(host.Find("pcall-loop").Error, Does.Contain("budget"));
            Assert.That(host.Find("zz-fine").Running, Is.True);
            Assert.That(_services.Logs("zz-fine"), Does.Contain("still here"));
            // lane B91: counted in steps, not wall-clock time (a loaded machine stretched the clock and failed it).
            // lane B592: stopped by its time or by the cap, whichever comes first (AssertStoppedByBudgetOrCap)
            AssertStoppedByBudgetOrCap(host.Find("loop"));
            AssertStoppedByBudgetOrCap(host.Find("pcall-loop"));
        }

        /// <summary>
        /// Lane B592: a runaway mod was stopped by its budget, by its time or by the instruction cap, and a Lua loop
        /// (counted one instruction at a time) never ran past the cap: a limit stop comes at exactly
        /// <see cref="ModBudget.MostInstructions"/>, a time stop before it. Why no step count below the cap is asserted:
        /// a tight Lua loop runs about 100 million instructions a second in the editor, half a second for the cap, and
        /// which of the two stops a runaway is then the machine's speed (the CPU's clock, JIT warmth, load), not a
        /// property of the code. While a test's load budget was 500 ms, <c>Is.LessThan(MostInstructions)</c> failed
        /// releases 277, 283 and 284 with exactly 50,000,000. Under today's
        /// (<see cref="RealDataIsolation.TestLoadBudgetMs"/>) it is the cap. The clock's own stop, far from the cap, is
        /// pinned by <see cref="TheClockAloneStopsAnEndlessLoop"/>.
        /// </summary>
        private static void AssertStoppedByBudgetOrCap(ModHost.Mod mod)
        {
            var budget = mod.Budget;
            Assert.That(budget.Tripped, Is.True, mod.Id + ": stopped by its budget");
            if (budget.TrippedByLimit)
                Assert.That(budget.Steps, Is.EqualTo(ModBudget.MostInstructions), mod.Id + ": the cap stops a call exactly at its limit");
            else
                Assert.That(budget.Steps, Is.LessThan(ModBudget.MostInstructions), mod.Id + ": stopped by its time, before the cap");
        }

        [Test]
        public void TheClockAloneStopsAnEndlessLoop()
        {
            // lane B592: the time budget's own stop, pinned where the cap cannot be the one that stops the call. Under the
            // test assembly's load budget a tight Lua loop reaches ModBudget.MostInstructions first
            // (AnEndlessLoopIsStoppedWithinItsBudget), so these mods get a budget that has already run out: a call
            // may always do FreeSteps of work, and the next read of the clock (one every ClockEvery instructions) stops
            // it. So it ends a few hundred instructions past FreeSteps, 2,500x under the cap, by the clock, pcall or not.
            double loadBudget = ModHost.LoadBudgetMs, eventBudget = ModHost.EventBudgetMs;
            ModHost.LoadBudgetMs = 0;
            ModHost.EventBudgetMs = 0;
            try
            {
                Write("loop", "ffxu.on('update', function() while true do end end)");
                Write("pcall-loop", "ffxu.on('update', function() while true do pcall(function() while true do end end) end end)");
                var host = Load();
                host.Fire(ModEvent.Update);
                foreach (var id in new[] { "loop", "pcall-loop" })
                {
                    var budget = host.Find(id).Budget;
                    Assert.That(host.Find(id).Running, Is.False, id);
                    Assert.That(host.Find(id).Error, Does.Contain("budget"), id);
                    Assert.That(budget.Tripped, Is.True, id);
                    Assert.That(budget.TrippedByLimit, Is.False, id + ": stopped by its clock, not by the cap");
                    Assert.That(budget.Steps, Is.InRange(ModBudget.FreeSteps, ModBudget.FreeSteps + ModBudget.ClockEvery), id);
                }
            }
            finally { ModHost.LoadBudgetMs = loadBudget; ModHost.EventBudgetMs = eventBudget; }
        }

        [Test]
        public void HugeStringsAreRefused()
        {
            Write("big", "ffxu.log(tostring(pcall(string.rep, 'x', 1e9)))" +
                " ffxu.log(tostring(pcall(string.rep, 'x', 1/0)))" +
                " ffxu.log(tostring(pcall(string.rep, 'x', 0/0)))" +
                " ffxu.log(#string.rep('ab', 3, ','))");
            Load();
            Assert.That(_services.Logs("big"), Is.EqualTo(new[] { "false", "false", "false", "8", "loaded Mod big 1.0 (mod API 1)" }));
        }

        [Test]
        public void WarmUpCallsGetTheLoadBudgetThenTheEventBudget()
        {
            // lane B91: a mod's first calls after loading also pay one-time warm-up; they get the load budget, then 4 ms
            Write("slowish", @"
local n = 0
ffxu.on('update', function()
  n = n + 1
  local t, i = os.clock(), 0
  -- 20 ms and real work (past ModBudget.FreeSteps): over an event's budget, under the load budget
  while os.clock() - t < 0.02 or i < 30000 do i = i + 1 end
  ffxu.log('call ' .. n)
end)");
            // a roomy load budget: a loaded test box can take over 100 ms for the 30,000 steps; the switch is the check
            double loadBudget = ModHost.LoadBudgetMs;
            ModHost.LoadBudgetMs = 2000;
            try
            {
                var host = Load();
                for (int i = 0; i < ModHost.WarmUpCalls; i++) host.Fire(ModEvent.Update);
                Assert.That(host.Find("slowish").Running, Is.True, host.Find("slowish").Error);
                Assert.That(_services.Logs("slowish"), Does.Contain("call " + ModHost.WarmUpCalls));
                host.Fire(ModEvent.Update);
                Assert.That(host.Find("slowish").Running, Is.False, "past the warm-up the event budget applies");
                Assert.That(host.Find("slowish").Error, Does.Contain("budget"));
            }
            finally { ModHost.LoadBudgetMs = loadBudget; }
        }

        [Test]
        public void AHostPauseAloneDoesNotStopACall()
        {
            // lane B91: a call whose time ran out while it had done little work was held up by the host (a GC pause, a
            // loaded CPU), not by itself: it is not stopped; past FreeSteps of work the clock is the budget again
            var budget = new ModBudget();
            budget.Begin(0); // the deadline has already passed
            long n = 0;
            while (n < ModBudget.FreeSteps - ModBudget.ClockEvery) { Assert.That(budget.IsPauseRequested(), Is.False); n++; }
            Assert.That(budget.Tripped, Is.False, "a little work over the clock is let through");
            Assert.Throws<MoonSharp.Interpreter.ScriptRuntimeException>(() => { for (int i = 0; i < 2 * ModBudget.ClockEvery; i++) budget.IsPauseRequested(); });
            Assert.That(budget.Tripped, Is.True, "past FreeSteps the budget's clock stops it");
            budget.End();
        }

        [Test]
        public void SlowNativeCallsCannotHideUnderFreeSteps()
        {
            // A mod calling heavy string ops or large UI specs in a short loop (< FreeSteps Lua instructions) must still
            // count its native work and stop once its time budget expires.
            Write("rep-loop", "local s = string.rep('a', 400000) ffxu.on('update', function() for i = 1, 2000 do local _ = string.rep('x', 400000) end end)", Toml2("rep-loop"));
            Write("cat-loop", "local s = string.rep('a', 400000) ffxu.on('update', function() for i = 1, 2000 do local _ = s .. s end end)", Toml2("cat-loop"));
            Write("up-loop", "local s = string.rep('a', 400000) ffxu.on('update', function() for i = 1, 2000 do local _ = string.upper(s) end end)", Toml2("up-loop"));
            Write("ui-big", @"
local rows = {} for i = 1, 64 do rows[i] = 'row ' .. i end
local items = {} for i = 1, 48 do items[i] = {'list', rows} end
ffxu.on('update', function() for i = 1, 200 do ffxu.ui.window('w', { items = items }) end end)", Toml2("ui-big"));
            var host = Load();
            // Spend warm-up calls so the normal event budget applies (tight budgets keep the test fast).
            double prevLoad = ModHost.LoadBudgetMs, prevEvent = ModHost.EventBudgetMs;
            ModHost.LoadBudgetMs = 50;
            ModHost.EventBudgetMs = 1;
            try
            {
                for (int i = 0; i < ModHost.WarmUpCalls + 1; i++)
                {
                    host.BeginFrame();
                    host.Fire(ModEvent.Update);
                }
            }
            finally { ModHost.LoadBudgetMs = prevLoad; ModHost.EventBudgetMs = prevEvent; }
            foreach (var id in new[] { "rep-loop", "cat-loop", "up-loop", "ui-big" })
            {
                Assert.That(host.Find(id).Running, Is.False, id + " must be stopped by its budget");
                Assert.That(host.Find(id).Error, Does.Contain("budget"), id + ": " + host.Find(id).Error);
            }
        }

        [Test]
        public void NativeCapsStopHugeAllocations()
        {
            // the size caps alone must stop these, so they get a roomy time budget (their first call after loading gets
            // the load budget): under machine load a 200,000-character gsub can take over the normal 100 ms, and the
            // time budget then stopped it before the 1 MiB cap did (failed 6+ times in full EditMode runs, 2026-12-06..09)
            double loadBudget = ModHost.LoadBudgetMs;
            ModHost.LoadBudgetMs = 10_000;
            try
            {
                Write("concat", "local s = string.rep('x', 500000); ffxu.on('update', function() local _ = table.concat({s, s, s}) end)");
                Write("unpack", "ffxu.on('update', function() local _ = table.unpack({}, 1, 200000) end)");
                Write("gsub", "local s = string.rep('a', 200000); ffxu.on('update', function() local _ = string.gsub(s, 'a+', '%0%0%0%0%0%0') end)");
                Write("doubling", "ffxu.on('update', function() local s = 'x'; for i = 1, 25 do s = s .. s end end)");
                Write("zz-ok", "ffxu.on('update', function() ffxu.log('still alive') end)");
                var host = Load();
                host.Fire(ModEvent.Update);
                Assert.That(host.Find("concat").Running, Is.False);
                Assert.That(host.Find("concat").Error, Does.Contain("1 MiB"));
                Assert.That(host.Find("unpack").Running, Is.False);
                Assert.That(host.Find("unpack").Error, Does.Contain("unpack"));
                Assert.That(host.Find("gsub").Running, Is.False);
                Assert.That(host.Find("gsub").Error, Does.Contain("1 MiB"));
                Assert.That(host.Find("doubling").Running, Is.False);
                Assert.That(host.Find("doubling").Error, Does.Contain("1 MiB"));
                Assert.That(host.Find("zz-ok").Running, Is.True);
                Assert.That(_services.Logs("zz-ok"), Does.Contain("still alive"));
            }
            finally { ModHost.LoadBudgetMs = loadBudget; }
        }

        [Test]
        public void NativeCapsStopPatternDos()
        {
            Write("pattern", "local s = string.rep('(', 15000); ffxu.on('frame', function() string.find(s, '%b()') end)");
            Write("recurse", "ffxu.on('update', function() local function f(n) return f(n + 1) + 1 end; f(1) end)");
            Write("coro", "ffxu.on('update', function() local co = coroutine.create(function() while true do end end); coroutine.resume(co) end)");
            Write("zz-ok", "ffxu.on('update', function() ffxu.log('still alive') end)");
            var host = Load();
            // The pattern runs on a budget that has already run out, so whatever the machine's speed it is the clock that
            // stops it: read by the native checks inside string.find, at the first one past the work a call may always
            // do. Without those checks the one call would walk all 112 million steps of the match and stop nowhere.
            double loadBudget = ModHost.LoadBudgetMs, frameBudget = ModHost.FrameBudgetMs;
            ModHost.LoadBudgetMs = 0;
            ModHost.FrameBudgetMs = 0;
            try { host.Fire(ModEvent.Frame); }
            finally { ModHost.LoadBudgetMs = loadBudget; ModHost.FrameBudgetMs = frameBudget; }
            var pattern = host.Find("pattern");
            Assert.That(pattern.Running, Is.False);
            Assert.That(pattern.Error, Does.Contain("budget"));
            Assert.That(pattern.Budget.Tripped, Is.True);
            Assert.That(pattern.Budget.TrippedByLimit, Is.False, "stopped by its clock, not by the cap");
            Assert.That(pattern.Budget.Steps, Is.InRange(ModBudget.FreeSteps, ModBudget.FreeSteps + ModBudget.ClockEvery));

            host.Fire(ModEvent.Update);
            Assert.That(host.Find("recurse").Running, Is.False);
            Assert.That(host.Find("coro").Running, Is.False);
            Assert.That(host.Find("coro").Error, Does.Contain("budget"));
            Assert.That(host.Find("zz-ok").Running, Is.True);
            Assert.That(_services.Logs("zz-ok"), Does.Contain("still alive"));
            // lane B91: the work each runaway did, counted in steps (Lua instructions + native checks × 256), not wall-clock
            // time, so a loaded machine can't fail it. lane B592: of `coro`'s tight loop only what the budget guarantees is
            // asserted (AssertStoppedByBudgetOrCap); `recurse` is stopped by its depth
            AssertStoppedByBudgetOrCap(host.Find("coro"));
        }

        [Test]
        public void ReentrantNativeCallbacksAreCappedWithoutStackOverflow()
        {
            Write("sort-cmp", @"
ffxu.on('update', function()
  local function boom() table.sort({1, 2}, function() boom(); return false end) end
  boom()
end)");
            Write("sort-lt", @"
ffxu.on('update', function()
  local mt = {}
  local a, b = setmetatable({}, mt), setmetatable({}, mt)
  mt.__lt = function() table.sort({a, b}); return false end
  table.sort({a, b})
end)");
            Write("gsub-fn", @"
ffxu.on('update', function()
  local function boom() return string.gsub('a', 'a', boom) end
  boom()
end)");
            Write("len-meta", @"
ffxu.on('update', function()
  local t = {}
  setmetatable(t, { __len = function() return #table.concat(t) end })
  table.concat(t)
end)");
            Write("xpcall-err", @"
ffxu.on('update', function()
  local function handler() return xpcall(function() error('x') end, handler) end
  xpcall(function() error('x') end, handler)
end)");
            Write("for-iter", @"
ffxu.on('update', function()
  local iter = {}
  setmetatable(iter, { __iterator = function() for _ in iter do end end })
  for _ in iter do end
end)");
            Write("coro-nest", @"
local cos = {}
for i = 1, 35 do
  cos[i] = coroutine.create(function()
    if cos[i + 1] then
      local ok, err = coroutine.resume(cos[i + 1])
      if not ok then error(err) end
    end
  end)
end
ffxu.on('update', function()
  local ok, err = coroutine.resume(cos[1])
  if not ok then error(err) end
end)");
            Write("mixed", @"
ffxu.on('update', function()
  local function step()
    table.sort({1, 2}, function() string.gsub('a', 'a', step); return false end)
  end
  step()
end)");
            Write("zz-ok", @"
ffxu.on('update', function()
  local t = {3, 1, 2}
  table.sort(t, function(a, b) return a < b end)
  local s = string.gsub('ab', '%a', function(c) return string.upper(c) end)
  ffxu.log(table.concat(t, ',') .. ':' .. s)
end)");

            // the caps under test are depth caps: on a busy machine the 100 ms load budget and the 4 ms event budget
            // must not trip first (coro-nest's 35 coroutines tripped each once under load); the budgets have their own
            // tests, which count steps
            double loadBudget = ModHost.LoadBudgetMs, eventBudget = ModHost.EventBudgetMs;
            ModHost.LoadBudgetMs = 2000;
            ModHost.EventBudgetMs = 2000;
            ModHost host;
            try
            {
                host = Load();
                host.Fire(ModEvent.Update);
            }
            finally { ModHost.LoadBudgetMs = loadBudget; ModHost.EventBudgetMs = eventBudget; }

            Assert.That(host.Find("sort-cmp").Running, Is.False);
            Assert.That(host.Find("sort-cmp").Error, Does.Contain("too deeply nested"));
            Assert.That(host.Find("sort-lt").Running, Is.False);
            Assert.That(host.Find("sort-lt").Error, Does.Contain("too deeply nested"));
            Assert.That(host.Find("gsub-fn").Running, Is.False);
            Assert.That(host.Find("gsub-fn").Error, Does.Contain("depth limit"));
            Assert.That(host.Find("len-meta").Running, Is.False);
            Assert.That(host.Find("len-meta").Error, Does.Contain("depth limit"));
            Assert.That(host.Find("xpcall-err").Running, Is.False);
            Assert.That(host.Find("xpcall-err").Error, Does.Contain("depth limit"));
            Assert.That(host.Find("for-iter").Running, Is.False);
            Assert.That(host.Find("for-iter").Error, Does.Contain("depth limit"));
            Assert.That(host.Find("coro-nest").Running, Is.False);
            Assert.That(host.Find("coro-nest").Error, Does.Contain("depth limit"));
            Assert.That(host.Find("mixed").Running, Is.False);
            Assert.That(host.Find("mixed").Error, Does.Contain("too deeply nested").Or.Contain("depth limit"));
            Assert.That(host.Find("zz-ok").Running, Is.True, host.Find("zz-ok").Error);
            Assert.That(_services.Logs("zz-ok"), Does.Contain("1,2,3:AB"));
        }

        // ---- running ------------------------------------------------------------------------------------------------

        [Test]
        public void HandlersRunInLoadOrderThenRegistrationOrder()
        {
            Write("b-second", "ffxu.on('update', function() ffxu.log('b1') end)");
            Write("a-first", "ffxu.on('update', function() ffxu.log('a1') end) ffxu.on('update', function() ffxu.log('a2') end)" +
                " ffxu.on('frame', function() ffxu.log('frame') end)");
            var host = Load();
            Assert.That(host.Mods[0].Id, Is.EqualTo("a-first"));
            _services.Calls.Clear();
            host.Fire(ModEvent.Update);
            Assert.That(_services.Calls, Is.EqualTo(new[] { "log a-first: a1", "log a-first: a2", "log b-second: b1" }));
            Assert.That(host.Handles(ModEvent.Frame), Is.True);
            Assert.That(host.Handles(ModEvent.MenuOpened), Is.False);
        }

        [Test]
        public void EventsPassTheirArgumentsAndOffRemovesAHandler()
        {
            Write("args", @"
local function once(seconds) ffxu.log('end ' .. seconds) ffxu.off('battle_end', once) end
ffxu.on('battle_end', once)
ffxu.on('map_loaded', function(map, name) ffxu.log('map ' .. map .. ' ' .. name) end)
ffxu.on('menu_opened', function(which) ffxu.log('menu ' .. which) end)
ffxu.log(tostring(pcall(ffxu.on, 'no_such_event', print)))");
            var host = Load();
            host.Fire(ModEvent.BattleEnd, 12.5);
            host.Fire(ModEvent.BattleEnd, 3);
            host.Fire(ModEvent.MapLoaded, 8, "Besaid Village");
            host.Fire(ModEvent.MenuOpened, "pc");
            var logs = _services.Logs("args");
            Assert.That(logs, Does.Contain("false"));
            Assert.That(logs.FindAll(l => l.StartsWith("end", StringComparison.Ordinal)), Is.EqualTo(new[] { "end 12.5" }));
            Assert.That(logs, Does.Contain("map 8 Besaid Village"));
            Assert.That(logs, Does.Contain("menu pc"));
            Assert.That(host.Find("args").HandlerCount, Is.EqualTo(2));
        }

        /// <summary>
        /// B522 review: a handler of one event may remove a handler of another (here battle_end removes the update
        /// poll). ffxu.off empties the slot and sets the mod's "dirty" flag, but the flag was cleared at the end of
        /// the battle_end dispatch while the empty slot stayed in the update list. So Handles(update) answered true
        /// for good and every game update pushed the state to a mod that had no handler to call.
        /// </summary>
        [Test]
        public void AHandlerRemovedFromAnotherEventsHandlerIsDroppedOnTheNextDispatch()
        {
            Write("off-cross", @"
                local function tick() ffxu.log('tick') end
                ffxu.on('update', tick)
                ffxu.on('battle_end', function() ffxu.log('off ' .. tostring(ffxu.off('update', tick))) end)
            ", Toml("off-cross", 46));
            var host = Load();
            var mod = host.Find("off-cross");
            Assert.That(mod.Running, Is.True, mod.Error);
            host.Fire(ModEvent.Update);
            host.Fire(ModEvent.BattleEnd, 12.0, "won");
            host.Fire(ModEvent.Update); // the dispatch that steps over the emptied slot drops it
            Assert.That(host.Handles(ModEvent.Update), Is.False, "the slot emptied from battle_end is gone");
            host.Fire(ModEvent.Update);
            host.Fire(ModEvent.BattleEnd, 3.0, "won");
            var logs = _services.Logs("off-cross");
            Assert.That(logs.FindAll(l => l == "tick"), Is.EqualTo(new[] { "tick" }), "one tick: the updates after the removal ran nothing");
            Assert.That(logs, Does.Contain("off true"));
            Assert.That(logs, Does.Contain("off false"), "a second removal finds nothing");
        }

        [Test]
        public void TheStateFollowsTheGame()
        {
            Write("watch", "ffxu.on('update', function() local p = ffxu.state.party ffxu.log(ffxu.state.update .. ' ' .. #p .. ' ' .. " +
                "(p[1] and p[1].hp or -1) .. ' ' .. tostring(ffxu.state.battle) .. ' ' .. tostring(ffxu.state.leader.x)) end)");
            var host = Load();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            _state.Update = 3;
            _state.Battle = true;
            _state.HasLeader = true;
            _state.LeaderX = 1.5f;
            _state.Party[0] = new ModPartyMember { Index = 0, Name = "Tidus", Hp = 100, MaxHp = 520 };
            _state.Party.Add(new ModPartyMember { Index = 1, Name = "Yuna", Hp = 400, MaxHp = 400 });
            host.Fire(ModEvent.Update);
            _state.Update = 4;
            _state.Party.Clear();
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("watch").GetRange(1, 3), Is.EqualTo(new[] { "2 1 520 false nil", "3 2 100 true 1.5", "4 0 -1 true 1.5" }));
        }

        [Test]
        public void ReloadReplacesHandlersWithoutLeaking()
        {
            Write("live", "ffxu.on('update', function() ffxu.log('old') end) ffxu.ui.panel('Old', {'a'})");
            Write("other", "ffxu.on('update', function() ffxu.log('other') end) ffxu.ui.panel('Other', 'b')");
            var host = Load();
            Assert.That(_services.Panels["live"], Is.EqualTo("Old|a"));
            File.WriteAllText(Path.Combine(_dir, "live", "main.lua"), "ffxu.on('update', function() ffxu.log('new') end)");
            for (int i = 0; i < 3; i++) host.Reload("live");
            Assert.That(host.Find("live").HandlerCount, Is.EqualTo(1));
            Assert.That(_services.Panels.ContainsKey("live"), Is.False, "the old panel went with the old script");
            Assert.That(_services.Panels["other"], Is.EqualTo("Other|b"), "the other mod is untouched");
            _services.Calls.Clear();
            host.Fire(ModEvent.Update);
            Assert.That(_services.Calls, Is.EqualTo(new[] { "log live: new", "log other: other" }));
            Assert.That(host.Mods.Count, Is.EqualTo(2));
        }

        [Test]
        public void ReloadingFixesABrokenModAndAGoneFolderDropsIt()
        {
            Write("fixme", "this is not lua");
            var host = Load();
            Assert.That(host.Find("fixme").Running, Is.False);
            Assert.That(host.Find("fixme").Error, Is.Not.Empty);
            File.WriteAllText(Path.Combine(_dir, "fixme", "main.lua"), "ffxu.log('fixed')");
            Assert.That(host.Reload("fixme").Running, Is.True);
            Assert.That(host.Find("fixme").Error, Is.Empty);
            Directory.Delete(Path.Combine(_dir, "fixme"), true);
            Assert.That(host.Reload("fixme"), Is.Null);
            Assert.That(host.Mods, Is.Empty);
        }

        [Test]
        public void TwentyReloadsHalfWritesAndRenamedManifestDoNotLeak()
        {
            Write("cycle", "ffxu.on('update', function() ffxu.log('v0') end) ffxu.ui.panel('P', {'0'})");
            Write("steady", "ffxu.on('update', function() ffxu.log('steady') end) ffxu.ui.panel('S', {'ok'})");
            var host = Load();
            string main = Path.Combine(_dir, "cycle", "main.lua");
            string manifest = Path.Combine(_dir, "cycle", "mod.toml");
            string renamed = Path.Combine(_dir, "cycle", "mod.toml.bak");
            for (int i = 1; i <= 20; i++)
            {
                File.WriteAllText(main, $"ffxu.on('update', function() ffxu.log('v{i}') end) ffxu.ui.panel('P', {{'{i}'}})");
                host.Reload("cycle");
            }
            Assert.That(host.Find("cycle").HandlerCount, Is.EqualTo(1));
            Assert.That(_services.Panels.Count, Is.EqualTo(2));
            Assert.That(_services.Panels["cycle"], Is.EqualTo("P|20"));
            _services.Calls.Clear();
            host.Fire(ModEvent.Update);
            Assert.That(_services.Calls, Is.EqualTo(new[] { "log cycle: v20", "log steady: steady" }));

            // Half-written file stops the mod with an error and removes its panel; finishing the write restores it.
            File.WriteAllText(main, "ffxu.on('update', function(");
            host.Reload("cycle");
            Assert.That(host.Find("cycle").Running, Is.False);
            Assert.That(host.Find("cycle").Error, Is.Not.Empty);
            Assert.That(_services.Panels.ContainsKey("cycle"), Is.False);
            File.WriteAllText(main, "ffxu.on('update', function() ffxu.log('back') end)");
            host.Reload("cycle");
            Assert.That(host.Find("cycle").Running, Is.True);

            // Poll stamp detects renamed mod.toml and same-timestamp size changes.
            long beforeRename = ModRuntime.FolderStamp(Path.Combine(_dir, "cycle"));
            File.Move(manifest, renamed);
            long afterRename = ModRuntime.FolderStamp(Path.Combine(_dir, "cycle"));
            Assert.That(afterRename, Is.Not.EqualTo(beforeRename), "poll stamp must catch renamed mod.toml");
            host.Reload("cycle");
            Assert.That(host.Find("cycle").Running, Is.False);
            Assert.That(host.Find("cycle").Error, Does.Contain("mod.toml"));
            File.Move(renamed, manifest);
            var stampTime = File.GetLastWriteTimeUtc(main);
            long beforeEdit = ModRuntime.FolderStamp(Path.Combine(_dir, "cycle"));
            File.WriteAllText(main, "ffxu.on('update', function() ffxu.log('same-tick-longer') end)");
            File.SetLastWriteTimeUtc(main, stampTime);
            Assert.That(ModRuntime.FolderStamp(Path.Combine(_dir, "cycle")), Is.Not.EqualTo(beforeEdit), "poll stamp must catch same-tick size change");
            host.Reload("cycle");
            Assert.That(host.Find("cycle").Running, Is.True);
        }

        [Test]
        public void AnErrorStopsOnlyItsMod()
        {
            Write("a-bad", "ffxu.on('update', function() error('boom') end) ffxu.ui.panel('Bad', 'x') ffxu.request.pause(true)");
            Write("b-api2", "", Toml("b-api2", ModManifest.CurrentApi + 1));
            Write("c-syntax", "this is not lua");
            Write("d-good", "ffxu.on('update', function() ffxu.log('ok') end)");
            Write("e-nomain", null);
            var host = Load();
            host.Fire(ModEvent.Update);
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("a-bad").Running, Is.False);
            Assert.That(host.Find("a-bad").Error, Does.Contain("boom"));
            Assert.That(_services.Panels.ContainsKey("a-bad"), Is.False, "its panel went");
            Assert.That(_services.Calls, Does.Contain("pause False"), "its pause was let go");
            Assert.That(host.Find("b-api2").Error, Does.Contain("API " + (ModManifest.CurrentApi + 1)));
            Assert.That(host.Find("c-syntax").Running, Is.False);
            Assert.That(host.Find("e-nomain").Error, Does.Contain("main.lua"));
            Assert.That(host.Find("d-good").Running, Is.True);
            Assert.That(_services.Logs("d-good").FindAll(l => l == "ok").Count, Is.EqualTo(2));
            Assert.That(_services.Calls.FindAll(c => c.StartsWith("toast a-bad: Mod Mod a-bad stopped", StringComparison.Ordinal)).Count,
                Is.EqualTo(1), "one toast for the error");
            Assert.That(_services.Errors.Count, Is.EqualTo(4));
        }

        [Test]
        public void ThePlayersChoiceWinsOverTheManifest()
        {
            Write("off-by-default", "ffxu.log('ran')", Toml("off-by-default", 1, "enabled = false\n"));
            Write("switched-off", "ffxu.log('ran')");
            var host = Load(id => id == "switched-off" ? false : (bool?)null);
            Assert.That(host.Find("off-by-default").Running, Is.False);
            Assert.That(host.Find("switched-off").Running, Is.False);
            Assert.That(host.Find("switched-off").Error, Is.Empty);
            Assert.That(_services.Logs("switched-off"), Is.Empty);
            host.SetEnabled("switched-off", true);
            Assert.That(host.Find("switched-off").Running, Is.False, "the choice still says off");
        }

        [Test]
        public void SettingsComeFromTheManifestAndTheModsOwnFile()
        {
            Write("cfg", "ffxu.log(ffxu.settings.title .. ' ' .. ffxu.settings.n .. ' ' .. tostring(ffxu.settings.list[2]))",
                Toml("cfg", 1, "[settings]\ntitle = \"From toml\"\nn = 1\nlist = [\"a\", \"b\"]\n"));
            File.WriteAllText(Path.Combine(_dir, "cfg", ModHost.SettingsFile), "n = 2\n");
            Load();
            Assert.That(_services.Logs("cfg")[0], Is.EqualTo("From toml 2 b"));
        }

        [Test]
        public void RequestsAnswerTrueOrFalseWithAReason()
        {
            _services.SpeedRefusal = "not in battle";
            Write("ask", "local ok, why = ffxu.request.speed(2) ffxu.log(tostring(ok) .. ' ' .. tostring(why))" +
                " ffxu.log(tostring(ffxu.request.pause(true))) ffxu.log(tostring(ffxu.request.pause(false)))" +
                " local s, r = ffxu.request.quick_save() ffxu.log(tostring(s) .. ' ' .. r)");
            Load();
            Assert.That(_services.Logs("ask").GetRange(0, 4), Is.EqualTo(new[] { "false not in battle", "true", "true", "false no saving here" }));
            Assert.That(_services.Calls, Does.Contain("speed 2"));
        }

        [Test]
        public void DisabledModReleasesPauseAndRefusedPauseDoesNotStick()
        {
            Write("pauser", "ffxu.request.pause(true)");
            var host = Load();
            Assert.That(_services.Calls, Does.Contain("pause True"));
            host.SetEnabled("pauser", false);
            Assert.That(_services.Calls, Does.Contain("pause False"), "disabling a mod releases its pause hold");

            _services.Calls.Clear();
            _services.PauseRefusal = "busy";
            Write("refused", "local ok, why = ffxu.request.pause(true) ffxu.log(tostring(ok) .. ' ' .. tostring(why))");
            host.Reload("refused");
            Assert.That(_services.Logs("refused"), Does.Contain("false busy"));
            _services.Calls.Clear();
            host.UnloadAll();
            Assert.That(_services.Calls, Does.Not.Contain("pause False"), "a refused pause was never held");
        }

        [Test]
        public void PanelsAndLogsAreKeptSmall()
        {
            Write("chatty", "local t = {} for i = 1, 40 do t[i] = string.rep('x', 300) end ffxu.ui.panel(string.rep('T', 100), t)" +
                " for i = 1, 80 do ffxu.log('line ' .. i) end");
            Load(); // 50 lines a second, then one line saying the rest were dropped
            string[] panel = _services.Panels["chatty"].Split('|');
            Assert.That(panel.Length, Is.EqualTo(1 + ModHost.PanelLines + 1), "the title, the lines kept, and the one that says what was cut (lane B610)");
            Assert.That(panel[1 + ModHost.PanelLines], Does.StartWith("24 more lines are not shown"));
            Assert.That(panel[0].Length, Is.EqualTo(ModHost.TitleLength));
            Assert.That(panel[1].Length, Is.EqualTo(ModHost.PanelLineLength));
            Assert.That(_services.Logs("chatty").Count, Is.LessThanOrEqualTo(ModHost.LogLinesPerSecond + 2));
        }

        [Test]
        public void UnloadingStopsEverything()
        {
            Write("p", "ffxu.ui.panel('P', 'x') ffxu.on('update', function() ffxu.log('tick') end)");
            var host = Load();
            host.UnloadAll();
            Assert.That(_services.Panels, Is.Empty);
            Assert.That(host.Mods, Is.Empty);
            Assert.That(host.Handles(ModEvent.Update), Is.False);
        }

        // ---- API version 2 (lane B91) -------------------------------------------------------------------------------

        // ---- API 9 (lane B248, thunder-plains) ----

        [Test]
        public void TheLightningCountersReachModsReadOnlyAndOnlyWhenTheyChange()
        {
            Write("lt", @"
ffxu.on('update', function()
  local l = ffxu.state.lightning
  ffxu.log(tostring(l.known) .. ' ' .. tostring(l.strikes) .. ' ' .. tostring(l.dodged) .. ' ' .. tostring(l.best) .. ' ' .. tostring(l.streak))
  ffxu.log(tostring(pcall(function() l.dodged = 1 end)))
end)", Toml("lt", 9));
            var host = Load();
            _state.LightningKnown = true; _state.LightningStrikes = 15; _state.LightningDodged = 7;
            _state.LightningBest = 5; _state.LightningStreak = 3;
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("lt");
            Assert.That(logs[0], Does.StartWith("loaded"));
            Assert.That(logs[1], Is.EqualTo("true 15 7 5 3"));
            Assert.That(logs[2], Is.EqualTo("false"), "the table is read-only");
            // a bolt dodged: the run in progress and the total go on
            _state.LightningDodged = 8; _state.LightningStreak = 4;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("lt")[3], Is.EqualTo("true 15 8 5 4"), "the next update shows the new counters");
            // outside the plains: not known, all zero
            _state.LightningKnown = false; _state.LightningStrikes = _state.LightningDodged = _state.LightningBest = _state.LightningStreak = 0;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("lt")[4], Is.EqualTo("false"), "still read-only");
            Assert.That(_services.Logs("lt")[5], Is.EqualTo("false 0 0 0 0"));
        }

        [Test]
        public void AModBeforeApi9HasNoLightningTableAndTheAnchorIsApi9()
        {
            Write("old", "ffxu.on('update', function() ffxu.log(tostring(ffxu.state.lightning)) end)", Toml2("old"));
            Write("um", "ffxu.ui.window('w', { anchor = 'under_minimap', items = { {'text', 'under'} } })", Toml("um", 9));
            var host = Load();
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("old"), Does.Contain("nil"), "API 2 does not publish it");
            Assert.That(Window(host, "um", "w").Anchor, Is.EqualTo(ModAnchor.UnderMinimap));
        }

        [Test]
        public void BundledLightningDodgesShowsTheCountersInThePlainsOnly()
        {
            string bundledRoot = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "lightning-dodges"))) Assert.Ignore("StreamingAssets/mods/lightning-dodges not present");
            var host = new ModHost(_services, _state, id => id == "encounters" ? true : (bool?)null, () => 0);
            host.LoadAll(_dir, bundledRoot);
            var mod = host.Find("lightning-dodges");
            Assert.That(mod.Running, Is.True, mod.Error);
            _state.LightningKnown = true; _state.LightningStrikes = 9; _state.LightningDodged = 4;
            _state.LightningBest = 4; _state.LightningStreak = 4;
            // the Agency's room: no bolts fall there, no window (the first update draws what is there)
            _state.Level = "/map/ka/kami0100/";
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(Window(host, "lightning-dodges", "dodges"), Is.Null, "not in the Agency");
            // review B248: after its first update the mod has no update handler left (no per-update work, no garbage)
            Assert.That(mod.HandlerCount, Is.EqualTo(2), "the update handler goes after the first draw (room_enter and lightning stay)");
            // the south plains: the counters, under the minimap
            _state.Level = "/map/ka/kami00/";
            _state.Update = 3;
            host.Fire(ModEvent.RoomEnter, 1, 0, "");
            var w = Window(host, "lightning-dodges", "dodges");
            Assert.That(w, Is.Not.Null);
            Assert.That(w.Anchor, Is.EqualTo(ModAnchor.UnderMinimap));
            Assert.That(w.Items[0].Value, Is.EqualTo("4"), "dodged");
            Assert.That(w.Items[1].Value, Is.EqualTo("4"), "in a row");
            Assert.That(w.Items[2].Value, Is.EqualTo("4"), "best run");
            Assert.That(w.Items[3].Value, Is.EqualTo("9"), "bolts so far");
            // a bolt hits: the run is over, the window says so
            _state.LightningStrikes = 10; _state.LightningStreak = 0;
            _state.Update = 4;
            host.Fire(ModEvent.Lightning);
            Assert.That(Window(host, "lightning-dodges", "dodges").Items[1].Value, Is.EqualTo("0"));
            // the north plains too, another room not
            _state.Level = "/map/ka/kami03/";
            _state.Update = 5;
            host.Fire(ModEvent.RoomEnter, 1, 0, "");
            Assert.That(Window(host, "lightning-dodges", "dodges"), Is.Not.Null);
            _state.Level = "/map/ka/kami0200/";
            _state.Update = 6;
            host.Fire(ModEvent.RoomEnter, 1, 0, "");
            Assert.That(Window(host, "lightning-dodges", "dodges"), Is.Null, "elsewhere the window is closed");
        }

        /// <summary>Lane B526: a field event takes control (talks, lightning, cutscenes) without leaving the field:
        /// the passive minimap picture stays where it was, even though opening the room map still needs control.</summary>
        [Test]
        public void TheMinimapPictureStaysDuringAFieldEvent()
        {
            Snapshot FieldSnapshot()
            {
                var s = new Snapshot();
                s.World.Level = "/map/azit/azit03/";
                s.World.Map = 280;
                s.World.PlayerControl = true;
                return s;
            }
            var s = FieldSnapshot();
            s.World.PlayerControl = false;
            Assert.That(MapView.ShowsMinimap(s, false, hasPlayer: true, settingsOn: true), Is.True,
                "a field event has no control, but the room and player are still there");
            Assert.That(MapView.ShowsMinimap(s, false, hasPlayer: false, settingsOn: true), Is.False,
                "with no player found there is no place to draw");
            Assert.That(MapView.ShowsMinimap(s, false, hasPlayer: true, settingsOn: false), Is.False,
                "the minimap setting still turns the picture off");
            Assert.That(MapView.ShowsMinimap(s, false, hasPlayer: true, settingsOn: true, sceneHeld: true), Is.False,
                "a scene the game holds through a hidden walker hides the minimap on purpose");
            Assert.That(MapView.ShowsMinimap(s, true, hasPlayer: true, settingsOn: true), Is.False, "a menu hides it");
            var battle = FieldSnapshot(); battle.World.PlayerControl = false; battle.World.Battle = true;
            Assert.That(MapView.ShowsMinimap(battle, false, hasPlayer: true, settingsOn: true), Is.False,
                "no field room, no minimap");
        }

        /// <summary>
        /// Lane B547 (B526): the place an <c>under_minimap</c> window remembers is its room's. A new room (another map
        /// number, or another level name) starts over: the window takes the top left corner until the new room's minimap
        /// gives a place, instead of standing where the old room's minimap was. The same room keeps it.
        /// </summary>
        [Test]
        public void AnUnderMinimapWindowForgetsItsPlaceOnARoomChange()
        {
            Write("um", "ffxu.ui.window('w', { anchor = 'under_minimap', width = 190, items = { {'row', 'Dodged', '4'} } })", Toml("um", 9));
            var host = Load();
            var w = Window(host, "um", "w");
            Assert.That(w, Is.Not.Null);
            var layer = new UnityEngine.UIElements.VisualElement();
            var views = new ModWindows(host);
            views.AttachForTest(layer);
            var snap = new FFXU.Api.Snapshot();
            snap.World.Map = 62;
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
            var root = views.RootOfForTest(w);
            Assert.That(root, Is.Not.Null);
            views.PlaceUnderMinimapForTest(w, 100f, 40f);
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(100f).Within(0.01f), "the room's minimap place");
            Assert.That(root.style.top.value.value, Is.EqualTo(46f).Within(0.01f));

            // the same room, a later frame (the minimap not drawn this frame): the place is kept
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.2, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(100f).Within(0.01f), "the same room keeps it");

            // a new room by its map number, its minimap not drawn yet: the old room's place is not this room's
            snap.World.Map = 82;
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.3, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(16f).Within(0.01f), "a new room: top left, until its minimap speaks");
            Assert.That(root.style.top.value.value, Is.EqualTo(16f).Within(0.01f));

            // the new room's minimap gives its own place; another level name is another room, the same map number or not
            views.PlaceUnderMinimapForTest(w, 200f, 60f);
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.4, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(200f).Within(0.01f));
            snap.World.Level = "besaid1000";
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.5, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(16f).Within(0.01f), "another level name is another room");
        }

        /// <summary>
        /// Lane B547 review: a battle arena is not a room. A window under the minimap keeps its place through a battle
        /// that returns into the room it was fought in, and forgets it when the battle ends in another room.
        /// </summary>
        [Test]
        public void AnUnderMinimapWindowKeepsItsPlaceThroughABattleIntoTheSameRoom()
        {
            Write("um", "ffxu.ui.window('w', { anchor = 'under_minimap', width = 190, items = { {'row', 'Dodged', '4'} } })", Toml("um", 9));
            var host = Load();
            var w = Window(host, "um", "w");
            Assert.That(w, Is.Not.Null);
            var layer = new UnityEngine.UIElements.VisualElement();
            var views = new ModWindows(host);
            views.AttachForTest(layer);
            var snap = new FFXU.Api.Snapshot();
            snap.World.Map = 62;
            snap.World.Level = "/map/besaid";
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
            var root = views.RootOfForTest(w);
            Assert.That(root, Is.Not.Null);
            views.PlaceUnderMinimapForTest(w, 100f, 40f);
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(100f).Within(0.01f), "the room's minimap place");

            // the arena is loaded before the battle starts (the level name says so, the snapshot does not yet)
            snap.World.Level = "/btlmap/besaid_btl";
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.2, paused: false);
            // and the battle runs (the snapshot says so)
            snap.World.Battle = true;
            views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.3, paused: false);

            // victory: back in the room the battle was fought in
            snap.World.Battle = false;
            snap.World.Level = "/map/besaid";
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.4, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(100f).Within(0.01f), "the same room keeps it through a battle");
            Assert.That(root.style.top.value.value, Is.EqualTo(46f).Within(0.01f));

            // a battle that ends in another room: the new room's top left, until its minimap speaks
            snap.World.Level = "/btlmap/other_btl";
            snap.World.Battle = true;
            views.TickAnchored(snap, hidden: false, battle: true, gameMenu: false, now: 1.5, paused: false);
            snap.World.Battle = false;
            snap.World.Map = 83;
            snap.World.Level = "/map/other";
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.6, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(16f).Within(0.01f), "another room after the battle");
        }

        /// <summary>Lane B526: an <c>under_minimap</c> window keeps the last minimap place when the minimap is briefly
        /// gone (a lightning strike takes control), instead of jumping to the top-left corner.</summary>
        [Test]
        public void AnUnderMinimapWindowRemembersItsPlaceWhenTheMinimapGoes()
        {
            Write("um", "ffxu.ui.window('w', { anchor = 'under_minimap', width = 190, items = { {'row', 'Dodged', '4'} } })", Toml("um", 9));
            var host = Load();
            var w = Window(host, "um", "w");
            Assert.That(w, Is.Not.Null);
            var layer = new UnityEngine.UIElements.VisualElement();
            var views = new ModWindows(host);
            views.AttachForTest(layer);
            var snap = new FFXU.Api.Snapshot();

            // no minimap has been seen yet: the corner is the only place it has
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.0, paused: false);
            var root = views.RootOfForTest(w);
            Assert.That(root, Is.Not.Null);
            Assert.That(root.style.left.value.value, Is.EqualTo(16f).Within(0.01f), "before any minimap, top left");
            Assert.That(root.style.top.value.value, Is.EqualTo(16f).Within(0.01f));

            // the minimap is found at (100, 40): the window moves under it (6 below), and remembers the place
            views.PlaceUnderMinimapForTest(w, 100f, 40f);
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.1, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(100f).Within(0.01f), "under the minimap's left edge");
            Assert.That(root.style.top.value.value, Is.EqualTo(46f).Within(0.01f), "under its bottom edge");

            // the minimap goes (the strike): the window stays where it was, it does not jump to the corner
            views.TickAnchored(snap, hidden: false, battle: false, gameMenu: false, now: 1.2, paused: false);
            Assert.That(root.style.left.value.value, Is.EqualTo(100f).Within(0.01f), "the remembered place, not top left");
            Assert.That(root.style.top.value.value, Is.EqualTo(46f).Within(0.01f));
        }

        [Test]
        public void TheLightningEventIsApi9()
        {
            Write("l9", "ffxu.on('lightning', function() ffxu.log('bolt ' .. tostring(ffxu.state.lightning.strikes)) end)", Toml("l9", 9));
            Write("l2", "ffxu.on('lightning', function() end)", Toml2("l2"));
            var host = Load();
            Assert.That(host.Find("l2").Running, Is.False, "an API 2 mod cannot handle it");
            Assert.That(host.Find("l2").Error, Does.Contain("mod API 9"));
            _state.LightningKnown = true; _state.LightningStrikes = 3;
            host.Fire(ModEvent.Lightning);
            Assert.That(_services.Logs("l9"), Does.Contain("bolt 3"));
        }

        [Test]
        public void Api10ExposesKimahriAndEnemyRonsoRageReadOnly()
        {
            _state.Battle = true;
            _state.KimahriJoined = true;
            _state.KimahriInBattle = false;
            _state.KimahriRages.Add(0x3068); // the Rage he starts with
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "P0", Enemy = false, Revealed = true, RonsoRage = 0x3069 });
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "E20", Enemy = true, RonsoRage = 0x3069 });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "E21", Enemy = true, RonsoRage = 0 });
            Write("r10", @"
                ffxu.on('update', function()
                  local k = ffxu.state.kimahri
                  local e1 = ffxu.state.enemies[1]
                  local e2 = ffxu.state.enemies[2]
                  local p1 = ffxu.state.battlers[1]
                  ffxu.log(string.format('%s %s %d %x %s %s %s',
                    tostring(k.joined), tostring(k.in_battle), #k.rages, k.rages[1],
                    tostring(e1.ronso_rage), tostring(e2.ronso_rage), tostring(p1.ronso_rage)))
                  local ok1 = pcall(function() k.joined = false end)
                  local ok2 = pcall(function() k.rages[1] = 0 end)
                  ffxu.log('ro ' .. tostring(ok1) .. ' ' .. tostring(ok2))
                end)
                ffxu.on('rage_learnt', function(cmd)
                  ffxu.log(string.format('learnt %x count %d', cmd, #ffxu.state.kimahri.rages))
                end)
                ffxu.on('enemies_changed', function()
                  ffxu.log('enemies ' .. #ffxu.state.enemies)
                end)", Toml("r10", 10));
            Write("r9", @"
                ffxu.on('update', function()
                  local e1 = ffxu.state.enemies[1]
                  ffxu.log(tostring(ffxu.state.kimahri) .. ' ' .. tostring(e1.ronso_rage))
                end)", Toml("r9", 9));
            Write("r9ev", "ffxu.on('rage_learnt', function() end)", Toml("r9ev", 9));
            Write("r9ec", "ffxu.on('enemies_changed', function() end)", Toml("r9ec", 9));

            var host = Load();
            Assert.That(host.Find("r10").Running, Is.True, host.Find("r10").Error);
            Assert.That(host.Find("r9").Running, Is.True, host.Find("r9").Error);
            Assert.That(host.Find("r9ev").Running, Is.False, "API 9 cannot handle rage_learnt");
            Assert.That(host.Find("r9ev").Error, Does.Contain("mod API 10"));
            Assert.That(host.Find("r9ec").Running, Is.False, "API 9 cannot handle enemies_changed");
            Assert.That(host.Find("r9ec").Error, Does.Contain("mod API 10"));

            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("r10"), Does.Contain("true false 1 3068 12393 nil nil"), "enemy 20 teaches 0x3069 (12393), non-teacher and party are nil");
            Assert.That(_services.Logs("r10"), Does.Contain("ro false false"), "kimahri and rages are read-only");
            Assert.That(_services.Logs("r9"), Does.Contain("nil nil"), "API 9 does not see kimahri or ronso_rage");

            _state.KimahriInBattle = true;
            _state.KimahriRages.Add(0x3069);
            host.Fire(ModEvent.RageLearnt, 0x3069);
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(_services.Logs("r10"), Does.Contain("learnt 3069 count 2"));
            Assert.That(_services.Logs("r10"), Does.Contain("enemies 2"));
        }

        [Test]
        public void Api10BareWindowOptionIsApi10Only()
        {
            Write("b10", "ffxu.ui.window('w', { bare = true, items = { {'text', 'x'} } })", Toml("b10", 10));
            Write("b9", "ffxu.ui.window('w', { bare = true, items = { {'text', 'x'} } })", Toml("b9", 9));
            var host = Load();
            Assert.That(Window(host, "b10", "w").Bare, Is.True);
            Assert.That(Window(host, "b9", "w").Bare, Is.False, "bare is API 10 only");
        }

        [Test]
        public void Api10BareWindowTakesNoClicksOrKeys()
        {
            // review B270: a bare window draws no box, so a button, list or on_key in it would catch the pointer or keys
            // over the game with nothing on screen to say so
            Write("bb", @"
                ffxu.log('button ' .. tostring(pcall(ffxu.ui.window, 'a', { bare = true, items = { {'button', 'x', on_click = function() end} } })))
                ffxu.log('list ' .. tostring(pcall(ffxu.ui.window, 'b', { bare = true, items = { {'list', {'x'}, on_select = function() end} } })))
                ffxu.log('key ' .. tostring(pcall(ffxu.ui.window, 'c', { bare = true, on_key = function() end, items = { {'text', 'x'} } })))
                ffxu.log('image ' .. tostring(pcall(ffxu.ui.window, 'd', { bare = true, items = { {'text', 'x'} } })))", Toml("bb", 10));
            var host = Load();
            Assert.That(host.Find("bb").Running, Is.True, host.Find("bb").Error);
            var logs = _services.Logs("bb");
            Assert.That(logs, Does.Contain("button false"));
            Assert.That(logs, Does.Contain("list false"));
            Assert.That(logs, Does.Contain("key false"));
            Assert.That(logs, Does.Contain("image true"));
            Assert.That(Window(host, "bb", "d").Interactive, Is.False);
            foreach (var id in new[] { "a", "b", "c" })
                if (Window(host, "bb", id) is { } w) Assert.That(w.Interactive || w.WantsKeys, Is.False, id + " must take nothing");
        }

        [Test]
        public void BundledRonsoHintMarksOnlyLivingUnlearntTeachingEnemiesWhenKimahriJoined()
        {
            string bundledRoot = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "ronso-hint"))) Assert.Ignore("StreamingAssets/mods/ronso-hint not present");
            var host = new ModHost(_services, _state, id => id == "ronso-hint" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledRoot);
            var mod = host.Find("ronso-hint");
            Assert.That(mod, Is.Not.Null);
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Bundled, Is.True);
            Assert.That(mod.Manifest.Enabled, Is.True, "on by default");

            // First update syncs and drops its update handler (event-driven: no per-update work).
            _state.Battle = true;
            _state.KimahriJoined = false;
            _state.KimahriRages.Add(0x3068); // the Rage he starts with
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "E20", Enemy = true, RonsoRage = 0x3069 });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "E21", Enemy = true, RonsoRage = 0x3069 });
            _state.Battlers.Add(new ModBattler { Index = 22, Name = "E22", Enemy = true, RonsoRage = 0x306a });
            _state.Battlers.Add(new ModBattler { Index = 23, Name = "E21", Enemy = true, RonsoRage = 0 });
            _state.Battlers.Add(new ModBattler { Index = 24, Name = "E24", Enemy = true, RonsoRage = 0x3068 });
            _state.Update = 2;
            host.Fire(ModEvent.Update);

            // Before Kimahri joins: no badges at all, and update handler removed.
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(0), "no badges before Kimahri joins");
            Assert.That(mod.OpenWindows.Count, Is.EqualTo(0), "ronso-hint uses badge registry, not separate windows");
            Assert.That(host.Handles(ModEvent.Update), Is.False, "update handler removed after first draw");
            Assert.That(host.Handles(ModEvent.Frame), Is.False, "no frame handler");

            // Kimahri joins: only enemies 20, 21 (both 0x3069) and 22 (0x306a) get badges;
            // 23 (teaches none) and 24 (0x3068, already learnt) get none.
            _state.KimahriJoined = true;
            host.Fire(ModEvent.BattleStart);
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(3));
            var b20 = host.Badges.Find("ronso-hint", 20, "ronso");
            var b21 = host.Badges.Find("ronso-hint", 21, "ronso");
            var b22 = host.Badges.Find("ronso-hint", 22, "ronso");
            Assert.That(b20, Is.Not.Null);
            Assert.That(b21, Is.Not.Null);
            Assert.That(b22, Is.Not.Null);
            Assert.That(host.Badges.Find("ronso-hint", 23, "ronso"), Is.Null, "non-teaching enemy gets no badge");
            Assert.That(host.Badges.Find("ronso-hint", 24, "ronso"), Is.Null, "already-learnt rage gets no badge");
            Assert.That(b20.Bare, Is.True);
            Assert.That(b20.Show, Is.EqualTo(ModShow.Battle));
            Assert.That(b20.IconPath, Does.EndWith("icon.png"));

            // room_enter firing mid-battle (e.g. a --battle= jump finishing map load) must keep active badges.
            host.Fire(ModEvent.RoomEnter, 30, 0, "Arena");
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(3), "mid-battle room_enter preserves active badges");

            // Kimahri learns 0x3069 by Lancet: both enemies that teach it lose their badges; 22 keeps its own.
            _state.KimahriRages.Add(0x3069);
            host.Fire(ModEvent.RageLearnt, 0x3069);
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(1));
            Assert.That(host.Badges.Find("ronso-hint", 20, "ronso"), Is.Null);
            Assert.That(host.Badges.Find("ronso-hint", 21, "ronso"), Is.Null);
            Assert.That(host.Badges.Find("ronso-hint", 22, "ronso"), Is.Not.Null);

            // Enemy 22 dies -> enemies_changed removes her badge.
            var dead22 = _state.Battlers[2];
            dead22.Dead = true;
            _state.Battlers[2] = dead22;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(0), "dead enemy loses its badge");

            // A reinforcement spawns teaching 0x306d -> badge appears.
            _state.Battlers.Add(new ModBattler { Index = 25, Name = "E25", Enemy = true, RonsoRage = 0x306d });
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(1));
            Assert.That(host.Badges.Find("ronso-hint", 25, "ronso"), Is.Not.Null);

            // Reinforcement leaves the battle -> badge closes.
            _state.Battlers.RemoveAt(_state.Battlers.Count - 1);
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(0), "departed enemy loses its badge");

            // Battle ends with a badge still up -> battle_end clears all badges.
            _state.Battlers.Add(new ModBattler { Index = 26, Name = "E26", Enemy = true, RonsoRage = 0x306b });
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(1));
            _state.Battle = false;
            host.Fire(ModEvent.BattleEnd, 12.0, "won");
            Assert.That(host.Badges.CountForMod("ronso-hint"), Is.EqualTo(0), "battle_end clears all badges");
        }

        [Test]
        public void Api10RonsoTrackerFiresRageLearntOnlyInBattleAndEnemiesChangedOnlyOnChanges()
        {
            Write("tr", @"
                ffxu.on('rage_learnt', function(cmd) ffxu.log(string.format('rage %x', cmd)) end)
                ffxu.on('enemies_changed', function() ffxu.log('ec ' .. #ffxu.state.enemies) end)", Toml("tr", 10));
            var host = Load();
            _services.Calls.Clear();
            var tracker = new RonsoTracker();

            // Loading a save outside battle with existing rages must NOT fire rage_learnt or enemies_changed.
            _state.Battle = false;
            _state.KimahriJoined = true;
            _state.KimahriRages.Add(0x3068);
            tracker.Update(_state, false, host);
            _state.KimahriRages.Add(0x3069); // e.g., loading a later save
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("tr").Count, Is.EqualTo(0), "loading rages outside battle never fires rage_learnt");

            // Battle starts with enemy 20: enemies_changed fires once, not rage_learnt.
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "E20", Enemy = true, RonsoRage = 0x306a });
            tracker.Update(_state, true, host);
            Assert.That(_services.Logs("tr").Count, Is.EqualTo(1));
            Assert.That(_services.Logs("tr")[0], Is.EqualTo("ec 1"));

            // Unchanged battle update: zero events fired.
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("tr").Count, Is.EqualTo(1));

            // Lancet teaches 0x306a mid-battle: rage_learnt fires once.
            _state.KimahriRages.Add(0x306a);
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("tr").Count, Is.EqualTo(2));
            Assert.That(_services.Logs("tr")[1], Is.EqualTo("rage 306a"));

            // Next unchanged update: does not refire rage_learnt.
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("tr").Count, Is.EqualTo(2));

            // Enemy dies -> enemies_changed fires.
            var dead = _state.Battlers[0];
            dead.Dead = true;
            _state.Battlers[0] = dead;
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("tr").Count, Is.EqualTo(3));
        }

        // ---- API 13 (lane B291): the monster arena and Capture weapons ------------------------------------------------

        /// <summary>A known arena list of <paramref name="rows"/> fiends in areas 2.. (two per area), all captures 0.</summary>
        private void ArenaList(int rows = 6)
        {
            _state.ArenaKnown = true;
            for (int i = 0; i < _state.ArenaAreas.Length; i++)
            {
                _state.ArenaAreas[i] = i < rows ? 2 + i / 2 : 0;
                _state.ArenaSpecies[i] = i < rows ? 1000 + i % 3 : 0;
                _state.ArenaCaptures[i] = 0;
            }
            _state.ArenaVersion++;
        }

        [Test]
        public void Api13ExposesArenaCapturesAreaProgressAndEnemyArenaFieldsReadOnly()
        {
            ArenaList();
            _state.ArenaCaptures[0] = 3; _state.ArenaCaptures[1] = 10; _state.ArenaCaptures[3] = 1;
            _state.ArenaVersion++;
            _state.CaptureReady = true;
            _state.CaptureMembers[0] = 0; _state.CaptureMembers[1] = 4; _state.CaptureMembers[2] = -1;
            _state.CaptureWeapons[1] = true;
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "P0", Revealed = true, ArenaId = -1 });
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "E20", Enemy = true, ArenaId = 0, Captures = 3 });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "E21", Enemy = true, ArenaId = -1 });
            Write("c13", @"
                ffxu.on('update', function()
                  local a, c = ffxu.state.arena, ffxu.state.capture
                  local d2, t2 = ffxu.area_progress(2)
                  local d3, t3 = ffxu.area_progress(3)
                  local d9, t9 = ffxu.area_progress(9)
                  ffxu.log(string.format('%s %d %d %d %d %d %d', tostring(a.known), #a.captures, a.captures[1], a.captures[2],
                    a.areas[3], a.species[2], a.max))
                  ffxu.log(string.format('area %d/%d %d/%d %d/%d', d2, t2, d3, t3, d9, t9))
                  ffxu.log(string.format('cap %s %s %s %s %s %s', tostring(c.ready), tostring(c.members[1]),
                    tostring(c.members[2]), tostring(c.members[3]), tostring(c.weapons[1]), tostring(c.weapons[2])))
                  local e1, e2, p1 = ffxu.state.enemies[1], ffxu.state.enemies[2], ffxu.state.battlers[1]
                  ffxu.log(string.format('enemy %s %s %s %s %s', tostring(e1.arena_id), tostring(e1.captures),
                    tostring(e2.arena_id), tostring(e2.captures), tostring(p1.arena_id)))
                  local ok1 = pcall(function() a.captures[1] = 9 end)
                  local ok2 = pcall(function() c.ready = false end)
                  ffxu.log('ro ' .. tostring(ok1) .. ' ' .. tostring(ok2))
                end)
                ffxu.on('captures_changed', function() ffxu.log('changed ' .. ffxu.state.arena.captures[1]) end)", Toml("c13", 13));
            Write("c12", @"
                ffxu.on('update', function()
                  local e1 = ffxu.state.enemies[1]
                  ffxu.log(tostring(ffxu.state.arena) .. ' ' .. tostring(ffxu.state.capture) .. ' ' .. tostring(ffxu.area_progress)
                    .. ' ' .. tostring(e1.arena_id) .. ' ' .. tostring(e1.captures))
                end)", Toml("c12", 12));
            Write("c12ev", "ffxu.on('captures_changed', function() end)", Toml("c12ev", 12));

            var host = Load();
            Assert.That(host.Find("c13").Running, Is.True, host.Find("c13").Error);
            Assert.That(host.Find("c12").Running, Is.True, host.Find("c12").Error);
            Assert.That(host.Find("c12ev").Running, Is.False, "API 12 cannot handle captures_changed");
            Assert.That(host.Find("c12ev").Error, Does.Contain("mod API 13"));

            _state.Update = 2;
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("c13");
            Assert.That(logs, Does.Contain("true 139 3 10 3 1001 10"), "139 rows; captures, areas and species by row");
            Assert.That(logs, Does.Contain("area 2/2 1/2 0/0"), "area 2: row 1 at 3 and row 2 at 10, area 3: row 4 at 1");
            Assert.That(logs, Does.Contain("cap true 0 4 false false true"), "members by character, false for an empty slot");
            Assert.That(logs, Does.Contain("enemy 0 3 nil nil nil"), "an arena fiend's row and count; others nil");
            Assert.That(logs, Does.Contain("ro false false"), "arena and capture tables are read-only");
            Assert.That(_services.Logs("c12"), Does.Contain("nil nil nil nil nil"), "API 12 sees none of API 13");

            _state.ArenaCaptures[0] = 4;
            _state.ArenaVersion++;
            _state.Update = 3;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(_services.Logs("c13"), Does.Contain("changed 4"), "the arrays follow ArenaVersion");
        }

        [Test]
        public void AreaProgressCountsTheAreasFiendsCapturedAtLeastOnce()
        {
            Assert.That(_state.AreaProgress(2), Is.EqualTo((0, 0)), "nothing before the list is known");
            ArenaList();
            Assert.That(_state.AreaProgress(2), Is.EqualTo((0, 2)));
            _state.ArenaCaptures[0] = 1;
            Assert.That(_state.AreaProgress(2), Is.EqualTo((1, 2)), "one capture is enough (Area Conquest's rule)");
            _state.ArenaCaptures[1] = 10;
            Assert.That(_state.AreaProgress(2), Is.EqualTo((2, 2)));
            Assert.That(_state.AreaProgress(4), Is.EqualTo((0, 2)), "rows 4 and 5");
            Assert.That(_state.AreaProgress(0), Is.EqualTo((0, 0)), "rows past the list are no area");
        }

        // Lane B537: the completion rule on numbers only — a region is done only when every fiend is at the arena's
        // max (10). A fiend at 9 is not done; one never captured is counted apart as unknown and never makes the
        // region done; the arena's own creations count by their beaten flag and are never unknown.
        [Test]
        public void AreaCompletionCountsFiendsAtTheMaxAndTheUnknownApart()
        {
            Assert.That(_state.AreaCompletion(2), Is.EqualTo((0, 0, 0)), "nothing before the list is known");
            _state.ArenaKnown = true;
            // the owner's reports as numbers: one fiend at 10, one at 9, one at 8, one never met
            int[] captures = { 10, 9, 8, 0 };
            for (int i = 0; i < _state.ArenaAreas.Length; i++)
            {
                _state.ArenaAreas[i] = i < 4 ? 2 : i < 6 ? 3 : i == 104 || i == 105 ? 100 : 0;
                _state.ArenaCaptures[i] = i < 4 ? captures[i] : i == 4 ? 10 : i == 5 ? 1 : i == 104 ? 1 : 0;
            }
            Assert.That(_state.AreaCompletion(2), Is.EqualTo((1, 4, 1)), "only the fiend at 10 is done; the one never met is unknown");
            Assert.That(_state.AreaProgress(2), Is.EqualTo((3, 4)), "the game's own Area Conquest count stays caught-at-least-once");
            Assert.That(_state.AreaCompletion(3), Is.EqualTo((1, 2, 0)), "a fiend at 1 is known but not done");
            Assert.That(_state.AreaCompletion(100), Is.EqualTo((1, 2, 0)), "creations count by their beaten flag, never unknown");
            Assert.That(_state.AreaCompletion(0), Is.EqualTo((0, 0, 0)), "rows past the list are no area");
            Assert.That(_state.AreaCompletion(-1), Is.EqualTo((0, 0, 0)));
            _state.ArenaCaptures[1] = 10; _state.ArenaCaptures[2] = 10; _state.ArenaCaptures[3] = 10;
            Assert.That(_state.AreaCompletion(2), Is.EqualTo((4, 4, 0)), "every fiend at the max: done");
            _state.ArenaKnown = false;
            Assert.That(_state.AreaCompletion(2), Is.EqualTo((0, 0, 0)), "an unread list counts nothing");
        }

        // Lane B537 (API 52): ffxu.area_completion(area) gives (done, total, unknown) by the completion rule; a mod
        // written for API 51 does not have it.
        [Test]
        public void Api52ExposesAreaCompletionAndApi51DoesNot()
        {
            ArenaList();
            _state.ArenaCaptures[0] = 10; _state.ArenaCaptures[1] = 9;
            _state.ArenaVersion++;
            Write("c52", @"
                ffxu.on('update', function()
                  local d, t, u = ffxu.area_completion(2)
                  local d3, t3, u3 = ffxu.area_completion(3)
                  local d0, t0, u0 = ffxu.area_completion(0)
                  ffxu.log(string.format('done %d/%d unknown %d; %d/%d unknown %d; %d/%d unknown %d', d, t, u, d3, t3, u3, d0, t0, u0))
                end)", Toml("c52", 52));
            Write("c51", "ffxu.on('update', function() ffxu.log('area_completion ' .. tostring(ffxu.area_completion)) end)", Toml("c51", 51));
            var host = Load();
            Assert.That(host.Find("c52").Running, Is.True, host.Find("c52").Error);
            Assert.That(host.Find("c51").Running, Is.True, host.Find("c51").Error);
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("c52"), Does.Contain("done 1/2 unknown 0; 0/2 unknown 2; 0/0 unknown 0"),
                "a fiend at 9 is not done and is not unknown; never-captured fiends are unknown; no area is 0/0/0");
            Assert.That(_services.Logs("c51"), Does.Contain("area_completion nil"), "an API 51 mod does not see API 52");
            host.UnloadAll();
        }

        [Test]
        public void CaptureTrackerCopiesTheReadAndSaysChangedOnlyOnChanges()
        {
            var t = new CaptureTracker();
            var b = new FFXU.Interop.FfxGame.CaptureBuffers();
            for (int i = 0; i < 4; i++) { b.Areas[i] = (byte)(2 + i / 2); b.Species[i] = (ushort)(1000 + i); }
            b.Captures[0] = 2;
            b.Party[0] = 0; b.Party[1] = 2; b.Party[2] = 0xff;
            b.PartyCapture[1] = 1;
            var rec = new FFXU.Interop.FfxGame.CaptureRecord { Valid = 1, CaptureReady = 1, Rows = 139 };
            t.Read(_state, rec, b);
            Assert.That(_state.ArenaKnown, Is.True);
            Assert.That(_state.ArenaCaptures[0], Is.EqualTo(2));
            Assert.That(_state.ArenaAreas[3], Is.EqualTo(3));
            Assert.That(_state.ArenaSpecies[3], Is.EqualTo(1003));
            Assert.That(_state.CaptureReady, Is.True);
            Assert.That(_state.CaptureMembers, Is.EqualTo(new[] { 0, 2, -1 }));
            Assert.That(_state.CaptureWeapons, Is.EqualTo(new[] { false, true, false }));
            Assert.That(t.Changed(_state), Is.False, "the first look seeds, it never fires");

            int v = _state.ArenaVersion;
            t.Read(_state, rec, b);
            Assert.That(_state.ArenaVersion, Is.EqualTo(v), "the same read keeps the version");
            Assert.That(t.Changed(_state), Is.False);

            b.Captures[0] = 3;
            t.Read(_state, rec, b);
            Assert.That(_state.ArenaVersion, Is.EqualTo(v + 1));
            Assert.That(t.Changed(_state), Is.True, "a capture");
            Assert.That(t.Changed(_state), Is.False, "once");

            b.PartyCapture[1] = 0;
            rec.CaptureReady = 0;
            t.Read(_state, rec, b);
            Assert.That(t.Changed(_state), Is.True, "the weapon came off");

            t.Clear(_state);
            Assert.That(_state.ArenaKnown, Is.False);
            Assert.That(_state.ArenaCaptures[0], Is.EqualTo(0));
            Assert.That(_state.CaptureMembers, Is.EqualTo(new[] { -1, -1, -1 }));
            Assert.That(t.Changed(_state), Is.True, "losing the list is a change");
        }

        [Test]
        public void EnemiesChangedFiresWhenAnEnemysCapturesChange()
        {
            Write("ec", "ffxu.on('enemies_changed', function() ffxu.log('ec') end)", Toml("ec", 13));
            var host = Load();
            _services.Calls.Clear();
            var tracker = new RonsoTracker();
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "E20", Enemy = true, ArenaId = 5, Captures = 2 });
            tracker.Update(_state, true, host);
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("ec").Count, Is.EqualTo(1));
            var e = _state.Battlers[0];
            e.Captures = 3;
            _state.Battlers[0] = e;
            tracker.Update(_state, false, host);
            Assert.That(_services.Logs("ec").Count, Is.EqualTo(2), "a capture mid-battle redraws the labels");
        }

        [Test]
        public void BundledCaptureHelperLabelsArenaFiendsUnderTenOnlyWithACaptureWeapon()
        {
            string bundledRoot = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "capture-helper"))) Assert.Ignore("StreamingAssets/mods/capture-helper not present");
            var off = new ModHost(_services, _state, id => null, () => 0);
            off.LoadAll(_dir, bundledRoot);
            Assert.That(off.Find("capture-helper").Manifest.Enabled, Is.False, "off by default");
            Assert.That(off.Find("capture-helper").Running, Is.False);
            off.UnloadAll();

            var host = new ModHost(_services, _state, id => id == "capture-helper" ? true : (bool?)false, () => 0);
            host.LoadAll(_dir, bundledRoot);
            var mod = host.Find("capture-helper");
            Assert.That(mod.Running, Is.True, mod.Error);
            Assert.That(mod.Bundled, Is.True);

            ArenaList();
            _state.Battle = true;
            _state.CaptureReady = false;
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "E20", Enemy = true, ArenaId = 0, Captures = 0 });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "E21", Enemy = true, ArenaId = 1, Captures = 7 });
            _state.Battlers.Add(new ModBattler { Index = 22, Name = "E22", Enemy = true, ArenaId = 2, Captures = 10 });
            _state.Battlers.Add(new ModBattler { Index = 23, Name = "E23", Enemy = true, ArenaId = -1 });
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(0), "no badges without a Capture weapon");
            Assert.That(mod.OpenWindows.Count, Is.EqualTo(0), "capture-helper uses badge registry, not separate windows");
            Assert.That(host.Handles(ModEvent.Update), Is.False, "the update handler goes after the first sync");
            Assert.That(host.Handles(ModEvent.Frame), Is.False);

            _state.CaptureReady = true;
            _state.Update = 3;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(2), "20 and 21; 22 is at 10, 23 isn't an arena fiend");
            var b20 = host.Badges.Find("capture-helper", 20, "capture");
            var b21 = host.Badges.Find("capture-helper", 21, "capture");
            Assert.That(b20, Is.Not.Null);
            Assert.That(b21, Is.Not.Null);
            Assert.That(b20.Show, Is.EqualTo(ModShow.Battle));
            Assert.That(b20.Text, Is.EqualTo("C 0/10"));
            Assert.That(b21.Text, Is.EqualTo("C 7/10"));
            Assert.That(host.Badges.Find("capture-helper", 22, "capture"), Is.Null, "fiend at 10 gets no badge");
            Assert.That(host.Badges.Find("capture-helper", 23, "capture"), Is.Null, "non-arena enemy gets no badge");

            // 21 is captured: its badge counts up; at 10 it drops
            var e21 = _state.Battlers[1];
            e21.Captures = 8; _state.Battlers[1] = e21;
            _state.Update = 4;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.Find("capture-helper", 21, "capture")?.Text, Is.EqualTo("C 8/10"));
            e21.Captures = 10; _state.Battlers[1] = e21;
            _state.Update = 5;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(1), "a fiend at 10 drops its badge");

            // a dead enemy drops its badge; the weapon coming off clears the rest
            var e20 = _state.Battlers[0];
            e20.Dead = true; _state.Battlers[0] = e20;
            _state.Update = 6;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(0));
            e20.Dead = false; _state.Battlers[0] = e20;
            _state.Update = 7;
            host.Fire(ModEvent.EnemiesChanged);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(1));
            _state.CaptureReady = false;
            _state.Update = 8;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(0), "badges clear once the Capture weapon is gone");

            _state.CaptureReady = true;
            _state.Update = 9;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(1));
            _state.Battle = false;
            host.Fire(ModEvent.BattleEnd, 3.0, "won");
            Assert.That(host.Badges.CountForMod("capture-helper"), Is.EqualTo(0), "battle_end clears badges");
        }

        private static string Toml2(string id, string extra = "") => Toml(id, 2, extra);

        private ModWindow Window(ModHost host, string mod, string id)
        {
            foreach (var w in host.Find(mod).OpenWindows) if (w.Id == id) return w;
            return null;
        }

        [Test]
        public void AnApi1ModKeepsApi1()
        {
            Write("old", "ffxu.log(tostring(ffxu.ui.window) .. ' ' .. tostring(ffxu.store) .. ' ' .. tostring(ffxu.keys) .. ' ' .. tostring(ffxu.state.story) .. ' ' .. tostring(ffxu.state.enemies) .. ' ' .. type(ffxu.state.battlers))" +
                " ffxu.log(tostring(pcall(ffxu.on, 'turn', print)))" +
                " ffxu.on('battle_end', function(...) ffxu.log('end ' .. select('#', ...) .. ' ' .. tostring(select(1, ...))) end)" +
                " ffxu.ui.panel('Old', {'still here'})");
            var host = Load();
            Assert.That(host.Find("old").Running, Is.True, host.Find("old").Error);
            host.Fire(ModEvent.BattleEnd, 9.5, "won");
            var logs = _services.Logs("old");
            // API 2's calls and fields (including enemies) are not there; ffxu.state.battlers is (lane B92 gave it to API 1)
            Assert.That(logs[0], Is.EqualTo("nil nil nil nil nil table"));
            Assert.That(logs[1], Is.EqualTo("false"), "an API 1 mod can't take API 2 events");
            Assert.That(logs, Does.Contain("end 1 9.5"), "API 1 battle_end receives only seconds");
            Assert.That(_services.Panels["old"], Is.EqualTo("Old|still here"));
            Assert.That(ModManifest.CurrentApi, Is.GreaterThanOrEqualTo(55),
                "55 B575 (audit-small-fixes); 54 B580 (endgame-battle-ui); 53 B564 (autorun-item-stop); 52 B537 (arena-region-counts); 51 B524 (auto-run-until); 50 is arena-helper (B506); 47 is save-editor-5 (B518); 46 is magic-urn-helper (B516); 43 is save-editor-3 (B499); 49 B400 (completionist); 48 B464 is in flight; 42 is jecht-sphere-ten (B485); 41 is mods-requests-2 (B473); 40 is mod-authors (B487); 39 is save-editor-2 (B484); 38 walk-model-mod (B483); 37 is jecht-sphere-map (B436); 36 save-editor-4 (B457); 35 grant-party-window (B422);" +
                " 34 room-flags (B445); 33 auto-sale-marks (B449); 32 capture-float (B412);" +
                " 31 smart-autobattle (B432); 27 B399, 28 B421, 29 B415, 30 B431");
        }

        [Test]
        public void AWindowHoldsEveryKindOfElement()
        {
            Write("ui", @"
ffxu.ui.window('main', {
  title = 'Encounters', anchor = 'top_left', x = 10, y = 20, width = 240, show = {'field', 'battle'},
  items = {
    {'text', 'Hello', size = 18, color = 'gold', bold = true, align = 'center'},
    {'row', 'Battles', '3', id = 'count'},
    {'bar', 0.5, label = 'HP', value = '260/520', color = '#ff8800'},
    {'button', 'Reset', on_click = function() ffxu.log('clicked') end},
    {'list', {'one', 'two', 'three'}, selected = 2, on_select = function(i) ffxu.log('picked ' .. i) end},
    {'space', 6},
  },
})", Toml2("ui"));
            var host = Load();
            Assert.That(host.Find("ui").Running, Is.True, host.Find("ui").Error);
            var w = Window(host, "ui", "main");
            Assert.That(w, Is.Not.Null);
            Assert.That(w.Title, Is.EqualTo("Encounters"));
            Assert.That(w.Anchor, Is.EqualTo(ModAnchor.TopLeft));
            Assert.That((w.X, w.Y, w.Width), Is.EqualTo((10f, 20f, 240f)));
            Assert.That(w.Show, Is.EqualTo(ModShow.Field | ModShow.Battle));
            Assert.That(w.Count, Is.EqualTo(6));
            Assert.That(w.Interactive, Is.True);
            Assert.That(w.Items[0].Kind, Is.EqualTo(ModItemKind.Text));
            Assert.That((w.Items[0].Size, w.Items[0].Bold, w.Items[0].Align, w.Items[0].Color), Is.EqualTo((18, true, 1, 0xffe1aaffu)));
            Assert.That((w.Items[1].Text, w.Items[1].Value, w.Items[1].Id), Is.EqualTo(("Battles", "3", "count")));
            Assert.That((w.Items[2].Number, w.Items[2].Value, w.Items[2].Color), Is.EqualTo((0.5, "260/520", 0xff8800ffu)));
            Assert.That(w.Items[4].Rows, Is.EqualTo(new[] { "one", "two", "three" }));
            Assert.That(w.Items[4].Selected, Is.EqualTo(2));
            Assert.That(w.Items[5].Number, Is.EqualTo(6));
            host.Click(w, 3);
            host.Click(w, 4, 3);
            Assert.That(_services.Logs("ui"), Does.Contain("clicked"));
            Assert.That(_services.Logs("ui"), Does.Contain("picked 3"));
            Assert.That(w.Items[4].Selected, Is.EqualTo(3), "a click selects the row");
            host.Click(w, 4, 9); // no such row: nothing
            Assert.That(_services.Logs("ui").FindAll(l => l.StartsWith("picked", StringComparison.Ordinal)).Count, Is.EqualTo(1));
        }

        [Test]
        public void OnlyChangedElementsAreMarked()
        {
            Write("diff", @"
local n = 0
local function draw()
  ffxu.ui.window('w', { items = { {'text', 'Title'}, {'row', 'Count', tostring(n), id = 'n'} } })
end
draw()
ffxu.on('update', function() draw() end)
ffxu.on('battle_start', function() n = n + 1 draw() end)
ffxu.on('map_loaded', function() ffxu.ui.set('w', 'n', 'set ' .. n) end)", Toml2("diff"));
            var host = Load();
            var w = Window(host, "diff", "w");
            // the view drew it: clear the marks as ModWindows does
            w.LayoutDirty = w.Dirty = false;
            foreach (var it in w.Items) it.Dirty = false;
            host.Fire(ModEvent.Update);
            Assert.That(w.Dirty || w.LayoutDirty || w.Items[0].Dirty || w.Items[1].Dirty, Is.False, "the same spec changes nothing");
            host.Fire(ModEvent.BattleStart);
            Assert.That(w.Dirty, Is.True);
            Assert.That(w.LayoutDirty, Is.False, "same kinds: no relayout");
            Assert.That(w.Items[0].Dirty, Is.False);
            Assert.That(w.Items[1].Dirty, Is.True);
            Assert.That(w.Items[1].Value, Is.EqualTo("1"));
            w.Dirty = false; w.Items[1].Dirty = false;
            host.Fire(ModEvent.MapLoaded, 7, "Besaid");
            Assert.That(w.Items[1].Value, Is.EqualTo("set 1"));
            Assert.That(w.Items[1].Dirty, Is.True);
            // Calling SetItemValue with the same value leaves the item clean and allocates 0 B on the C# side.
            w.Dirty = false; w.Items[1].Dirty = false;
            var mod = host.Find("diff");
            var same = MoonSharp.Interpreter.DynValue.NewString("set 1");
            Allocations.None("ModHost.SetItemValue unchanged", () => host.SetItemValue(mod, "w", "n", same));
            Assert.That(w.Dirty || w.Items[1].Dirty, Is.False, "unchanged set leaves window clean");
        }

        [Test]
        public void WindowSpecsAreChecked()
        {
            Write("bad", @"
local function try(f) local ok, e = pcall(f) ffxu.log(tostring(ok) .. ' ' .. tostring(e)) end
try(function() ffxu.ui.window('a', { anchor = 'middle' }) end)
try(function() ffxu.ui.window('a', { items = { {'blink', 'x'} } }) end)
try(function() ffxu.ui.window('a', { items = { {'text', 'x', color = 'plaid'} } }) end)
try(function() ffxu.ui.window('a', { show = 'cutscenes' }) end)
try(function() ffxu.ui.window('a', { items = { {'image', '../../etc/x.png'} } }) end)
try(function() ffxu.ui.window('a', { items = { {'image', 'missing.png'} } }) end)
try(function() ffxu.ui.window('a', { items = { {'image', 'notes.txt'} } }) end)
local items = {} for i = 1, 49 do items[i] = {'text', 'x'} end
try(function() ffxu.ui.window('a', { items = items }) end)
for i = 1, 16 do ffxu.ui.window('w' .. i, {}) end
try(function() ffxu.ui.window('w17', {}) end)
ffxu.log('close ' .. tostring(ffxu.ui.close('w1')) .. ' ' .. tostring(ffxu.ui.close('w1')))
ffxu.log('set ' .. tostring(ffxu.ui.set('nope', 'x', 1)))", Toml2("bad"));
            var host = Load();
            Assert.That(host.Find("bad").Running, Is.True, host.Find("bad").Error);
            var logs = _services.Logs("bad");
            string[] want = { "anchor must be", "no kind 'blink'", "color must be", "show must be", "not a .png file inside", "missing.png is missing",
                "not a .png file inside", "48 items at most", "16 windows at most" };
            for (int i = 0; i < want.Length; i++)
            {
                Assert.That(logs[i], Does.StartWith("false"), logs[i]);
                Assert.That(logs[i], Does.Contain(want[i]), logs[i]);
            }
            Assert.That(logs, Does.Contain("close true false"));
            Assert.That(logs, Does.Contain("set false"));
            Assert.That(host.Find("bad").OpenWindows.Count, Is.EqualTo(15));
        }

        private static byte[] PngHeader(int width, int height) => new byte[]
        {
            0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a,
            0x00, 0x00, 0x00, 0x0d, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width,
            (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height,
        };

        [Test]
        public void AnImageMustStayInsideTheModsFolder()
        {
            if (Path.DirectorySeparatorChar != '/') Assert.Ignore("Unix symlink test");
            string outside = Path.Combine(Path.GetTempPath(), "ffxu-mod-png-" + Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(outside, PngHeader(16, 16));
            try
            {
                Write("pic", "ffxu.log(tostring(pcall(ffxu.ui.window, 'a', { items = { {'image', 'leak.png'} } })))" +
                    " ffxu.log(tostring(pcall(ffxu.ui.window, 'c', { items = { {'image', 'junk.png'} } })))" +
                    " ffxu.log(tostring(pcall(ffxu.ui.window, 'd', { items = { {'image', 'bomb.png'} } })))" +
                    " ffxu.ui.window('b', { items = { {'image', 'icon.png'} } })", Toml2("pic"));
                File.WriteAllBytes(Path.Combine(_dir, "pic", "icon.png"), PngHeader(32, 32));
                File.WriteAllBytes(Path.Combine(_dir, "pic", "junk.png"), new byte[] { 0xff, 0xd8, 0xff, 0xe0, 0, 0, 0, 0 });
                File.WriteAllBytes(Path.Combine(_dir, "pic", "bomb.png"), PngHeader(4096, 4096));
                Assert.That(UnixSymlink(outside, Path.Combine(_dir, "pic", "leak.png")), Is.EqualTo(0));
                var host = Load();
                Assert.That(host.Find("pic").Running, Is.True, host.Find("pic").Error);
                var logs = _services.Logs("pic");
                Assert.That(logs.GetRange(0, 3), Is.EqualTo(new[] { "false", "false", "false" }), "symlink, non-PNG and >1024 px bomb refused");
                Assert.That(Window(host, "pic", "b").Items[0].ImagePath, Is.EqualTo(Path.Combine(_dir, "pic", "icon.png")));
            }
            finally { File.Delete(outside); }
        }

        [Test]
        public void TheUiBudgetStopsAModThatFloodsIt()
        {
            Write("flood", "ffxu.on('update', function() for i = 1, 1000 do pcall(ffxu.ui.window, 'w', {}) end end)", Toml2("flood"));
            Write("coro-flood", "ffxu.on('update', function() local co = coroutine.create(function() for i = 1, 500 do ffxu.ui.window('w', {}) end end) coroutine.resume(co) end)", Toml2("coro-flood"));
            Write("toast-flood", "ffxu.on('update', function() for i = 1, 500 do ffxu.ui.toast('x') end end)", Toml2("toast-flood"));
            Write("zz-fine", "ffxu.on('update', function() ffxu.ui.window('w', { items = { {'text', 'ok'} } }) end)", Toml2("zz-fine"));
            var host = Load();
            host.BeginFrame();
            host.Fire(ModEvent.Update);
            Assert.That(host.Find("flood").Running, Is.False, "a pcall doesn't catch the UI budget");
            Assert.That(host.Find("flood").Error, Does.Contain("UI budget"));
            Assert.That(host.Find("flood").OpenWindows, Is.Empty, "its windows went with it");
            Assert.That(host.Find("coro-flood").Running, Is.False, "coroutine.resume must not swallow the UI budget");
            Assert.That(host.Find("coro-flood").Error, Does.Contain("UI budget"));
            Assert.That(host.Find("toast-flood").Running, Is.False, "ffxu.ui.toast counts against the API 2 UI budget");
            Assert.That(host.Find("toast-flood").Error, Does.Contain("UI budget"));
            Assert.That(host.Find("zz-fine").Running, Is.True);
            // the budget is per frame: the next frame starts again
            for (int f = 0; f < 3; f++)
            {
                host.BeginFrame();
                for (int i = 0; i < 100; i++) host.Fire(ModEvent.Update);
                Assert.That(host.Find("zz-fine").Running, Is.True, host.Find("zz-fine").Error);
            }
        }

        [Test]
        public void TheStoreSurvivesReloadsAndBrokenScripts()
        {
            Write("keep", @"
ffxu.store.count = (ffxu.store.count or 0) + 1
ffxu.store.best = ffxu.store.best or { name = 'Tidus', list = {1, 2, 3} }
ffxu.store.fn = function() end
ffxu.log('count ' .. ffxu.store.count .. ' ' .. ffxu.store.best.name .. ' ' .. #ffxu.store.best.list .. ' ' .. tostring(ffxu.store.fn ~= nil))",
                Toml2("keep"));
            var host = Load();
            host.Reload("keep");
            host.Reload("keep");
            var logs = _services.Logs("keep").FindAll(l => l.StartsWith("count", StringComparison.Ordinal));
            Assert.That(logs, Is.EqualTo(new[] { "count 1 Tidus 3 true", "count 2 Tidus 3 true", "count 3 Tidus 3 true" }));
            // a broken script keeps the store for the fixed one
            File.WriteAllText(Path.Combine(_dir, "keep", "main.lua"), "this is not lua");
            host.Reload("keep");
            File.WriteAllText(Path.Combine(_dir, "keep", "main.lua"), "ffxu.log('after ' .. ffxu.store.count)");
            host.Reload("keep");
            Assert.That(_services.Logs("keep"), Does.Contain("after 3"));
        }

        [Test]
        public void TheStoreHasACapAndCanBeSavedAcrossARestart()
        {
            string stores = Path.Combine(_dir, ".stores");
            Write("big", "ffxu.store.n = (ffxu.store.n or 0) + 1 ffxu.log('n ' .. ffxu.store.n)" +
                " if ffxu.store.n == 2 then for i = 1, 5000 do ffxu.store['k' .. i] = string.rep('x', 20) end end", Toml2("big"));
            Write("saved", "ffxu.store.runs = (ffxu.store.runs or 0) + 1 ffxu.store.name = 'Yuna \"the summoner\"'" +
                " ffxu.log('runs ' .. ffxu.store.runs .. ' ' .. ffxu.store.name)", Toml2("saved", "keep_store = true\n"));
            var host = new ModHost(_services, _state, null, () => 0) { StoreFolder = stores };
            host.LoadAll(_dir);
            host.Reload("big");   // n 2, then over the cap
            host.Reload("big");   // the oversized store wasn't kept: n starts again
            Assert.That(_services.Logs("big").FindAll(l => l.StartsWith("n ", StringComparison.Ordinal)), Is.EqualTo(new[] { "n 1", "n 2", "n 1" }));
            Assert.That(_services.Errors.Exists(e => e.Contains("ffxu.store not kept")), Is.True);
            host.UnloadAll();
            Assert.That(File.Exists(Path.Combine(stores, "saved" + ModHost.StoreFileSuffix)), Is.True);
            Assert.That(File.Exists(Path.Combine(stores, "big" + ModHost.StoreFileSuffix)), Is.False, "only keep_store mods write a file");
            // a new host is a restart: the saved store comes back from the file
            var again = new ModHost(_services, _state, null, () => 0) { StoreFolder = stores };
            again.LoadAll(_dir);
            Assert.That(_services.Logs("saved"), Does.Contain("runs 2 Yuna \"the summoner\""));
        }

        [Test]
        public void TheStoreRefusesCyclesDeepNestingAndCorruptFiles()
        {
            string stores = Path.Combine(_dir, ".stores");
            Directory.CreateDirectory(stores);
            // 1. Cycle + metatable __pairs on ffxu.store (raw pairs only; cycle hits depth cap, keep_store starts empty on reload)
            Write("cyc", @"
ffxu.store.runs = (ffxu.store.runs or 0) + 1
ffxu.log('runs ' .. ffxu.store.runs)
setmetatable(ffxu.store, { __pairs = function() while true do end end })
if ffxu.store.runs == 2 then ffxu.store.loop = ffxu.store end", Toml2("cyc", "keep_store = true\n"));
            // 2. Corrupt / hostile store files on disk: n:NaN, over entry cap, too deep, trailing garbage
            Write("nan-file", "ffxu.log('nan ' .. tostring(ffxu.store.ok))", Toml2("nan-file", "keep_store = true\n"));
            File.WriteAllText(Path.Combine(stores, "nan-file" + ModHost.StoreFileSuffix), "{\"n:NaN\":1,\"s:ok\":true}");
            Write("many-file", "ffxu.log('many ' .. tostring(ffxu.store[1]))", Toml2("many-file", "keep_store = true\n"));
            var sb = new System.Text.StringBuilder("{");
            for (int i = 1; i <= ModHost.StoreEntries + 5; i++) { if (i > 1) sb.Append(','); sb.Append("\"n:").Append(i).Append("\":1"); }
            sb.Append('}');
            File.WriteAllText(Path.Combine(stores, "many-file" + ModHost.StoreFileSuffix), sb.ToString());
            Write("deep-file", "ffxu.log('deep ' .. tostring(ffxu.store.a))", Toml2("deep-file", "keep_store = true\n"));
            File.WriteAllText(Path.Combine(stores, "deep-file" + ModHost.StoreFileSuffix),
                "{\"s:a\":{\"s:a\":{\"s:a\":{\"s:a\":{\"s:a\":{\"s:a\":{\"s:a\":{\"s:a\":{\"s:a\":1}}}}}}}}}");

            var host = new ModHost(_services, _state, null, () => 0) { StoreFolder = stores };
            host.LoadAll(_dir);
            Assert.That(host.Find("nan-file").Running, Is.True, "n:NaN key ignored without crashing Load");
            Assert.That(_services.Logs("nan-file"), Does.Contain("nan true"));
            Assert.That(host.Find("many-file").Running, Is.True);
            Assert.That(_services.Logs("many-file"), Does.Contain("many nil"), "over-cap store file refused cleanly");
            Assert.That(host.Find("deep-file").Running, Is.True);
            Assert.That(_services.Logs("deep-file"), Does.Contain("deep nil"), "over-depth store file refused cleanly");

            host.Reload("cyc"); // runs 1 -> saved to disk -> runs 2 sets cycle
            host.Reload("cyc"); // cycle refused -> starts empty (does not re-read old disk file)
            Assert.That(_services.Logs("cyc").FindAll(l => l.StartsWith("runs ", StringComparison.Ordinal)),
                Is.EqualTo(new[] { "runs 1", "runs 2", "runs 1" }));
            // Standard JSON escapes round-trip cleanly too.
            int at = 0;
            var esc = (Dictionary<object, object>)ModHost.ReadJson("{\"s:x\":\"a\\nb\\tc\\/d\"}", ref at, 0);
            Assert.That(esc["x"], Is.EqualTo("a\nb\tc/d"));
        }

        [Test]
        public void KeyBindsGoThroughFfxuAndGoWithTheMod()
        {
            Write("keys", @"
ffxu.log(tostring(ffxu.keys.bind('toggle', 'H', 'Show the counter')))
ffxu.log(table.concat({tostring(ffxu.keys.bind('look', 'F7'))}, ' '))
local ok, why = ffxu.keys.bind('look', 'F7') ffxu.log(tostring(ok) .. ' ' .. why)
ffxu.log(tostring(pcall(ffxu.keys.bind, 'Bad Name', 'J')))
ffxu.on('key', function(name) ffxu.log('key ' .. name) end)", Toml2("keys", "[settings.keys]\nmoved = \"K\"\n"));
            var host = Load();
            Assert.That(host.Find("keys").Running, Is.True, host.Find("keys").Error);
            Assert.That(_services.Keys["keys/toggle"], Is.EqualTo("H"));
            var logs = _services.Logs("keys");
            Assert.That(logs[0], Is.EqualTo("true"));
            Assert.That(logs[2], Is.EqualTo("false FFXU (reserved)"));
            Assert.That(logs[3], Is.EqualTo("false"));
            host.BoundKey("keys", "toggle");
            Assert.That(_services.Logs("keys"), Does.Contain("key toggle"));
            host.SetEnabled("keys", false);
            Assert.That(_services.Keys.ContainsKey("keys/toggle"), Is.False, "a stopped mod's keys go");
        }

        [Test]
        public void ThePlayersOwnKeyComesFromSettings()
        {
            Write("mine", "ffxu.keys.bind('toggle', 'H') ffxu.keys.bind('other', 'K')",
                Toml2("mine", "[settings.keys]\ntoggle = \"J\"\nother = \"L\"\n"));
            File.WriteAllText(Path.Combine(_dir, "mine", ModHost.SettingsFile), "[keys]\ntoggle = \"O\"\n");
            Load();
            Assert.That(_services.Keys["mine/toggle"], Is.EqualTo("O"), "settings.toml [keys] overrides mod.toml");
            Assert.That(_services.Keys["mine/other"], Is.EqualTo("L"), "deep merge keeps sibling keys from mod.toml");
        }

        [Test]
        public void TheBattlersAreReadOnlyAndHideUnscannedEnemies()
        {
            Write("bt", @"
ffxu.on('update', function()
  local s = ffxu.state
  local parts = { tostring(s.turn), #s.battlers, #s.enemies, s.look, s.story, s.gil, s.play_time, s.room_code, s.entrance }
  for _, b in ipairs(s.battlers) do
    parts[#parts + 1] = b.name .. ':' .. tostring(b.hp) .. ':' .. tostring(b.revealed) .. ':' .. tostring(b.acting) .. ':' .. tostring(b.x)
  end
  ffxu.log(table.concat(parts, ' '))
  ffxu.log(tostring(pcall(function() s.battlers[1].hp = 1 end)) .. ' ' .. tostring(pcall(table.insert, s.enemies, {})))
end)", Toml2("bt"));
            var host = Load();
            _state.Story = 120; _state.Gil = 950; _state.PlayTime = 61; _state.RoomCode = "bs/bsil0300"; _state.Entrance = 2; _state.Classic = true;
            _state.Battle = true; _state.Turn = 0;
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "Tidus", Hp = 400, MaxHp = 520, Acting = true, OnScreen = true, X = 0.25f, Y = 0.5f });
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Condor", Hp = 100, MaxHp = 100, Enemy = true });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "Dingo", Hp = 80, MaxHp = 125, Enemy = true, Revealed = true });
            _state.Update = 2;
            host.Fire(ModEvent.Update);
            var logs = _services.Logs("bt");
            Assert.That(logs[0], Does.StartWith("loaded"));
            Assert.That(logs[1], Is.EqualTo("0 3 2 classic 120 950 61 bs/bsil0300 2 Tidus:400:true:true:0.25 Condor:nil:false:false:nil Dingo:80:true:false:nil"));
            Assert.That(logs[2], Is.EqualTo("false false"));
            _state.Battlers.RemoveAt(1);
            _state.Battle = false; _state.Turn = -1;
            _state.Battlers.Clear();
            host.Fire(ModEvent.Update);
            Assert.That(_services.Logs("bt")[3], Does.StartWith("nil 0 0 classic"));
        }

        [Test]
        public void Api2EventsPassTheirArguments()
        {
            Write("ev", @"
ffxu.on('battle_end', function(sec, result) ffxu.log('end ' .. sec .. ' ' .. tostring(result)) end)
ffxu.on('turn', function(i, name) ffxu.log('turn ' .. i .. ' ' .. name) end)
ffxu.on('damage', function(i, amount, kind) ffxu.log('damage ' .. i .. ' ' .. amount .. ' ' .. kind) end)
ffxu.on('room_enter', function(map, entrance, name) ffxu.log('room ' .. map .. ' ' .. entrance .. ' ' .. name) end)
ffxu.on('look_changed', function(look) ffxu.log('look ' .. look) end)
ffxu.on('menu_open', function(w) ffxu.log('open ' .. w) end)
ffxu.on('menu_close', function(w) ffxu.log('close ' .. w) end)
ffxu.on('item_got', function(name, count, kind) ffxu.log('item ' .. name .. ' ' .. count .. ' ' .. kind) end)", Toml2("ev"));
            var host = Load();
            host.Fire(ModEvent.BattleEnd, 12.5, "won");
            host.Fire(ModEvent.Turn, 1, "Yuna");
            host.Fire(ModEvent.Damage, 20, 133, "hp");
            host.Fire(ModEvent.RoomEnter, 17, 2, "Besaid Village");
            host.Fire(ModEvent.LookChanged, "classic");
            host.Fire(ModEvent.MenuOpen, "main");
            host.Fire(ModEvent.MenuClose, "main");
            host.Fire(ModEvent.ItemGot, "Potion ×2", 2, "item");
            Assert.That(_services.Logs("ev").GetRange(1, 8), Is.EqualTo(new[]
            {
                "end 12.5 won", "turn 1 Yuna", "damage 20 133 hp", "room 17 2 Besaid Village", "look classic", "open main",
                "close main", "item Potion ×2 2 item",
            }));
        }

        [Test]
        public void BattleOutcomeReadsWonFledAndLost()
        {
            var o = new BattleOutcome();
            // won: the last monster falls and leaves the battlers before the battle ends (as a dying monster does)
            o.Battler(0, false, false); o.Battler(20, true, false); o.Battler(21, true, false); o.EndUpdate(false);
            o.Battler(0, false, false); o.Battler(20, true, true); o.Battler(21, true, false); o.EndUpdate(false);
            o.Battler(0, false, false); o.Battler(21, true, true); o.EndUpdate(false);
            o.Battler(0, false, false); o.EndUpdate(false);
            o.EndUpdate(false); // the list empties as the battle tears down
            Assert.That(o.Take(), Is.EqualTo("won"));
            // won: the killed monsters leave the list while still listed standing (a death pattern)
            o.Battler(0, false, false); o.Battler(20, true, false); o.Battler(21, true, false); o.EndUpdate(false);
            o.Battler(0, false, false); o.Battler(21, true, false); o.EndUpdate(false);
            o.Battler(0, false, false); o.EndUpdate(false);
            o.EndUpdate(false);
            Assert.That(o.Take(), Is.EqualTo("won"));
            // fled: the battle ends with the monsters still listed standing; the list then empties at once
            o.Battler(0, false, false); o.Battler(20, true, false); o.EndUpdate(false);
            o.Battler(0, false, false); o.Battler(20, true, false); o.EndUpdate(false);
            o.EndUpdate(false);
            Assert.That(o.Take(), Is.EqualTo("fled"));
            // a monster raised again after it fell has not fallen
            o.Battler(0, false, false); o.Battler(20, true, true); o.EndUpdate(false);
            o.Battler(0, false, false); o.Battler(20, true, false); o.EndUpdate(false);
            Assert.That(o.Take(), Is.EqualTo("fled"));
            // lost: the whole party down, kept through the empty tear-down update
            o.Battler(0, false, true); o.Battler(1, false, true); o.Battler(20, true, false); o.EndUpdate(false);
            o.EndUpdate(false);
            Assert.That(o.Take(), Is.EqualTo("lost"));
            // won by the results screen, whatever the list says (even if party is already cleared)
            o.Battler(0, false, false); o.Battler(20, true, false); o.EndUpdate(true);
            Assert.That(o.Take(), Is.EqualTo("won"));
            // fled: party escapes one by one and leaves the list while enemies are still listed standing (must not read "lost")
            o.Battler(0, false, false); o.Battler(1, false, false); o.Battler(20, true, false); o.EndUpdate(false);
            o.Battler(1, false, false); o.Battler(20, true, false); o.EndUpdate(false);
            o.Battler(20, true, false); o.EndUpdate(false); // all allies fled, enemy still listed
            o.EndUpdate(false);
            Assert.That(o.Take(), Is.EqualTo("fled"));
            // won with a results screen even if party fell on tear-down
            o.Battler(0, false, true); o.Battler(20, true, true); o.EndUpdate(true);
            Assert.That(o.Take(), Is.EqualTo("won"));
            // nothing seen: fled (Take started each one clean)
            Assert.That(o.Take(), Is.EqualTo("fled"));
        }

        [Test]
        public void MenuTrackerFiresOpenAndCloseForPcEscAndMain()
        {
            Write("m", @"
ffxu.on('menu_open', function(w) ffxu.log('open ' .. w) end)
ffxu.on('menu_close', function(w) ffxu.log('close ' .. w) end)", Toml2("m"));
            var host = Load();
            var tracker = new ModMenuTracker();
            tracker.Seed(false, false, false);
            tracker.Update(true, false, false, host);  // PC menu opens (even while updates pause)
            tracker.Update(true, false, false, host);  // steady: no repeat
            tracker.Update(false, false, false, host); // PC menu closes
            tracker.Update(false, false, true, host);  // main menu opens
            tracker.Update(true, false, true, host);   // PC menu opens over main
            tracker.Update(false, false, true, host);  // PC menu closes back to main
            tracker.Update(false, false, false, host); // main closes
            tracker.Update(false, true, false, host);  // esc opens
            tracker.Update(false, false, false, host); // esc closes
            Assert.That(_services.Logs("m").GetRange(1, 8), Is.EqualTo(new[]
            {
                "open pc", "close pc", "open main", "open pc", "close pc", "close main", "open esc", "close esc",
            }));
        }

        [Test]
        public void DamageTrackerSpotsDuplicateHitsAndHighSpeedNumbers()
        {
            var d = new ModDamageTracker();
            // Seed empty frame
            d.BeginUpdate(); d.EndUpdate();
            // First 9999 hit at age 0
            d.BeginUpdate();
            Assert.That(d.Observe(20, 9999, 0, 0, 0, 1), Is.True, "first hit fires");
            d.EndUpdate();
            // Next update: first hit ages to 1 (does not refire)
            d.BeginUpdate();
            Assert.That(d.Observe(20, 9999, 0, 0, 1, 1), Is.False, "continuing hit does not refire");
            d.EndUpdate();
            // Multi-hit: first hit ages to 3, second identical 9999 hit appears at age 0
            d.BeginUpdate();
            Assert.That(d.Observe(20, 9999, 0, 0, 3, 2), Is.False, "first hit continues");
            Assert.That(d.Observe(20, 9999, 0, 0, 0, 2), Is.True, "second identical hit fires");
            d.EndUpdate();
            // High-speed (x8): 8 updates passed in one Unity frame, new hit first seen at age 6
            d.BeginUpdate();
            Assert.That(d.Observe(21, 500, 0, 0, 6, 8), Is.True, "high-speed new hit fires");
            d.EndUpdate();
        }

        [Test]
        public void DamageTrackerKeepsTheLastBattlesNumbersAsThePast()
        {
            // Lane B472: a number alive when the last fight's updates stopped may still be listed when the next begins
            // (a battle begun from the field empties the game's list; an event battle following one may not). The 9,999
            // that ended the last fight must not be news in the next.
            var d = new ModDamageTracker();
            d.BeginUpdate(); d.EndUpdate(); // an empty first update: the first only remembers
            d.BeginUpdate();
            Assert.That(d.Observe(22, 9999, 0, 0, 0, 1), Is.True, "the hit that ends the fight");
            d.EndUpdate();
            d.BeginUpdate();
            Assert.That(d.Observe(22, 9999, 0, 0, 1, 1), Is.False, "the same number, older");
            d.EndUpdate();
            // The field: updates pass and nothing is observed
            for (int i = 0; i < 5; i++) { d.BeginUpdate(); d.EndUpdate(inBattle: false); }
            // The next battle: the same number, older still (it aged in updates the view never saw)
            d.BattleStarted();
            d.BeginUpdate();
            Assert.That(d.Observe(22, 9999, 0, 0, 3, 3), Is.False, "a number carried over from the last battle is no hit of this one");
            d.EndUpdate();
            // Nor is one first seen in these updates: no blow lands while a battle begins
            d.BeginUpdate();
            Assert.That(d.Observe(21, 9999, 0, 0, 0, 1), Is.False, "a battle's first updates announce nothing");
            d.EndUpdate();
            for (int i = 2; i < ModDamageTracker.BattleStartGraceUpdates; i++) { d.BeginUpdate(); d.EndUpdate(); }
            Assert.That(d.InGrace, Is.False, "the fight is under way again");
            d.BeginUpdate();
            Assert.That(d.Observe(22, 9999, 0, 0, 0, 1), Is.True, "a real blow is news again");
            d.EndUpdate();
            d.BeginUpdate();
            Assert.That(d.Observe(22, 9999, 0, 0, 1, 1), Is.False, "the same number, older");
            d.EndUpdate();
        }

        [Test]
        public void DamageTrackerGraceIsCountedInGameUpdatesNotReads()
        {
            // Lane B472's review: the start grace is 30 game updates. At x8 one read can hold several of them, so
            // counted in reads it ran for four times the game's second there (a real blow in it raised no event).
            var d = new ModDamageTracker();
            d.BeginUpdate(); d.Observe(22, 9999, 0, 0, 1, 1); d.EndUpdate();
            d.BattleStarted();
            // 29 reads of one update each: still in the grace
            for (int i = 0; i < ModDamageTracker.BattleStartGraceUpdates - 1; i++)
            {
                d.BeginUpdate(); d.EndUpdate(inBattle: true, updates: 1);
            }
            Assert.That(d.InGrace, Is.True, "one update short of the grace");
            d.BeginUpdate();
            Assert.That(d.Observe(21, 500, 0, 0, 0, 1), Is.False, "in the grace nothing is news");
            d.EndUpdate(inBattle: true, updates: 1);
            Assert.That(d.InGrace, Is.False, "30 game updates: the grace is over");
            d.BeginUpdate();
            Assert.That(d.Observe(22, 777, 0, 0, 0, 1), Is.True, "a blow after it is news");
            d.EndUpdate(inBattle: true, updates: 1);

            // The same 30 game updates in 10 reads of 3 (x3 read at 10 fps): over as the game's time is, not by reads
            var fast = new ModDamageTracker();
            fast.BeginUpdate(); fast.Observe(22, 9999, 0, 0, 1, 1); fast.EndUpdate();
            fast.BattleStarted();
            for (int i = 0; i < ModDamageTracker.BattleStartGraceUpdates / 3; i++)
            {
                fast.BeginUpdate(); fast.EndUpdate(inBattle: true, updates: 3);
            }
            Assert.That(fast.InGrace, Is.False, "10 reads of 3 updates are the grace's 30 game updates");
            fast.BeginUpdate();
            Assert.That(fast.Observe(21, 9999, 0, 0, 0, 3), Is.True, "a young blow after the grace is news at x3");
            fast.EndUpdate(inBattle: true, updates: 3);

            // Out of battle the grace does not run on: the field's reads are not the battle's
            var held = new ModDamageTracker();
            held.BeginUpdate(); held.Observe(22, 9999, 0, 0, 1, 1); held.EndUpdate();
            held.BattleStarted();
            for (int i = 0; i < 100; i++) held.EndUpdate(inBattle: false, updates: 4);
            Assert.That(held.InGrace, Is.True, "100 reads out of battle left the grace where it was");
        }

        [Test]
        public void SlotHoldersTellAnotherMonsterInASlotFromTheSameOne()
        {
            var s = new SlotHolders();
            Assert.That(s.Note(21, 140, false), Is.False, "first seen");
            Assert.That(s.Note(21, 140, false), Is.False, "the same one, alive");
            Assert.That(s.Note(21, 140, true), Is.False, "the same one, dead: its kill float stays");
            Assert.That(s.Note(21, 140, false), Is.True, "back on its feet: a new target");
            Assert.That(s.Note(21, 141, false), Is.True, "another monster in the slot");
            Assert.That(s.Note(21, 141, false), Is.False);
            Assert.That(s.Note(22, 141, false), Is.False, "another slot, first seen");
            Assert.That(s.Note(3, 0, false), Is.False, "the party is not tracked");
            Assert.That(s.Note(400, 5, false), Is.False, "no slot");
            s.Reset();
            Assert.That(s.Note(21, 140, false), Is.False, "a new battle: first seen again");
            s.BeginUpdate();
            Assert.That(s.Note(21, 140, false), Is.False, "the same one, still there");
            s.EndUpdate();
            s.BeginUpdate(); s.EndUpdate(); // it left the list
            s.BeginUpdate();
            Assert.That(s.Note(21, 140, false), Is.True, "the same kind back in the slot after leaving: a new target");
            s.EndUpdate();
        }

        [Test]
        public void ABundledModLoadsAndThePlayersOwnWins()
        {
            string bundled = Path.Combine(_dir, ".bundled");
            Directory.CreateDirectory(Path.Combine(bundled, "shipped"));
            File.WriteAllText(Path.Combine(bundled, "shipped", "mod.toml"), Toml2("shipped"));
            File.WriteAllText(Path.Combine(bundled, "shipped", "main.lua"), "ffxu.log('bundled')");
            Directory.CreateDirectory(Path.Combine(bundled, "both"));
            File.WriteAllText(Path.Combine(bundled, "both", "mod.toml"), Toml2("both"));
            File.WriteAllText(Path.Combine(bundled, "both", "main.lua"), "ffxu.log('the bundled one')");
            Write("both", "ffxu.log('the players one')");
            var host = new ModHost(_services, _state, null, () => 0);
            host.LoadAll(_dir, bundled);
            Assert.That(host.Find("shipped").Running, Is.True, host.Find("shipped").Error);
            Assert.That(host.Find("shipped").Bundled, Is.True);
            Assert.That(host.Find("both").Bundled, Is.False);
            Assert.That(_services.Logs("both"), Does.Contain("the players one"));
            Assert.That(_services.Logs("both"), Does.Not.Contain("the bundled one"));
            File.WriteAllText(Path.Combine(bundled, "shipped", "main.lua"), "ffxu.log('bundled, edited')");
            Assert.That(host.Reload("shipped").Running, Is.True);
            Assert.That(_services.Logs("shipped"), Does.Contain("bundled, edited"));
        }

        [Test]
        public void BundledEncountersCountsMultiTickBattleGilAndIgnoresFledChestGil()
        {
            string bundledRoot = Path.Combine(UnityEngine.Application.streamingAssetsPath, "mods");
            if (!Directory.Exists(Path.Combine(bundledRoot, "encounters"))) Assert.Ignore("StreamingAssets/mods/encounters not present");
            var host = new ModHost(_services, _state, id => id == "encounters" ? true : (bool?)null, () => 0);
            _state.Gil = 665;
            host.LoadAll(_dir, bundledRoot);
            Assert.That(host.Find("encounters").Running, Is.True, host.Find("encounters").Error);
            // Won battle: results screen opens (raising menu_open "main") and ramps gil 665 -> 670 across updates
            _state.Battle = true; _state.GameTime = 10; host.Fire(ModEvent.BattleStart);
            _state.Battle = false; _state.GameTime = 25; host.Fire(ModEvent.BattleEnd, 15.0, "won");
            host.Fire(ModEvent.MenuOpen, "main");
            foreach (long g in new[] { 666L, 667L, 668L, 669L, 670L })
            {
                _state.Gil = g; _state.GameTime += 0.05; host.Fire(ModEvent.Update);
            }
            host.Fire(ModEvent.MenuClose, "main");
            var w = Window(host, "encounters", "counter");
            Assert.That(w.Items[2].Value, Is.EqualTo("5"), "counts the whole results gil ramp (not just the first +1)");
            // After ramp settles (>1 s), field gil gain is ignored
            _state.GameTime += 2.0; host.Fire(ModEvent.Update);
            _state.Gil = 1670; _state.GameTime += 0.1; host.Fire(ModEvent.Update);
            Assert.That(w.Items[2].Value, Is.EqualTo("5"), "post-results chest gil is not counted as battle gil");
            // Fled battle followed by field gil gain is also ignored
            _state.Battle = true; _state.GameTime += 1.0; host.Fire(ModEvent.BattleStart);
            _state.Battle = false; _state.GameTime += 3.0; host.Fire(ModEvent.BattleEnd, 3.0, "fled");
            _state.Gil = 2000; _state.GameTime += 0.1; host.Fire(ModEvent.Update);
            Assert.That(w.Items[2].Value, Is.EqualTo("5"), "fled battle never counts later gil");
        }

        [Test]
        public void TheStoreFileRoundTrips()
        {
            var tree = new Dictionary<object, object> { ["a"] = "x\"y\\z\n", ["n"] = 1.5, [2.0] = true, ["t"] = new Dictionary<object, object> { ["k"] = -3.0 } };
            string json = ModHost.WriteJson(tree);
            int at = 0;
            var back = (Dictionary<object, object>)ModHost.ReadJson(json, ref at, 0);
            Assert.That(back["a"], Is.EqualTo("x\"y\\z\n"));
            Assert.That(back["n"], Is.EqualTo(1.5));
            Assert.That(back[2.0], Is.EqualTo(true));
            Assert.That(((Dictionary<object, object>)back["t"])["k"], Is.EqualTo(-3.0));
            Assert.That(ModColors.TryParse("#abc", out uint c) && c == 0xaabbccffu, Is.True);
            Assert.That(ModColors.TryParse("#11223344", out c) && c == 0x11223344u, Is.True);
            Assert.That(ModColors.TryParse("#12", out _), Is.False);
        }

        [Test]
        public void ModKeysRefuseKeysFfxuOrTheGameUse()
        {
            ModKeys.ClearForTest();
            try
            {
                var prefs = new UserSettings();
                Assert.That(ModKeys.Bind(prefs, "a", "Mod A", "go", "H", "Go"), Is.Null);
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "H", "Go"), Does.Contain("mod Mod A"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "F12", "Go"), Does.Contain("FFXU"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "Minus", "Go"), Does.Contain("FFXU: FPS display"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "C", "Go"), Does.Contain("Gameplay: Confirm"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "W", "Go"), Does.Contain("FFXU"), "a camera key, in any mode");
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "LeftShift", "Go"), Does.Contain("modifier"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "Wibble", "Go"), Does.Contain("not a key name"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "IMESelected", "Go"), Does.Contain("not a key name"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "10", "Go"), Does.Contain("not a key name"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "OEM1", "Go"), Does.Contain("not a key name"));
                Assert.That(ModKeys.Bind(prefs, "b", "Mod B", "go", "J", "Go"), Is.Null);
                // bound mod keys are withheld from the game (GameInput.OwnKey)
                Assert.That(GameInput.OwnKey(UnityEngine.InputSystem.Key.H), Is.True, "mod key H must never reach the game");
                Assert.That(GameInput.OwnKey(UnityEngine.InputSystem.Key.J), Is.True);
                // and FFXU's own rebinds refuse a mod's key
                Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, UnityEngine.InputSystem.Key.H), Does.Contain("mod Mod A"));
                ModKeys.Release("a");
                Assert.That(ModKeys.Entries.Count, Is.EqualTo(1));
                Assert.That(GameInput.OwnKey(UnityEngine.InputSystem.Key.H), Is.False, "released mod key is free again");
                Assert.That(FfxuKeys.Conflict(prefs, FfxuAction.FpsHud, UnityEngine.InputSystem.Key.H), Is.Null.Or.Not.Contain("mod"));

                // Clash after Controls Reset: rebind FPS off Minus -> mod claims Minus -> FfxuKeys.Reset drops Minus, keeps J
                Assert.That(FfxuKeys.Bind(prefs, FfxuAction.FpsHud, UnityEngine.InputSystem.Key.K, out _), Is.True);
                Assert.That(ModKeys.Bind(prefs, "c", "Mod C", "dash", "Minus", "Dash"), Is.Null);
                Assert.That(ModKeys.IsBound(UnityEngine.InputSystem.Key.Minus), Is.True);
                FfxuKeys.Reset(prefs);
                Assert.That(ModKeys.IsBound(UnityEngine.InputSystem.Key.Minus), Is.False, "reset drops clashing mod key");
                Assert.That(ModKeys.IsBound(UnityEngine.InputSystem.Key.J), Is.True, "reset keeps non-clashing mod key");
            }
            finally { ModKeys.ClearForTest(); }
        }

        // ---- the off switch ------------------------------------------------------------------------------------------

        [TestCase(true, "", false, true)]
        [TestCase(false, "", false, false)]
        [TestCase(true, "no-mods", false, false)]
        [TestCase(true, "", true, false)]
        [TestCase(false, "mods", true, true)]
        [TestCase(false, "selftest-mods", true, true)]
        [TestCase(true, "no-mods mods", false, false)]
        public void TheSwitchAndTheCommandLine(bool saved, string flags, bool automated, bool on)
        {
            var set = new HashSet<string>(flags.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            Assert.That(UserSettings.ModsForRun(saved, _ => null, set.Contains, automated), Is.EqualTo(on));
        }

        [Test]
        public void BattlersStateExposesFoesWithLettersAndIsReadOnly()
        {
            _state.Battle = true;
            _state.Battlers.Add(new ModBattler { Index = 0, Name = "Tidus", Letter = "", Enemy = false, Dead = false, Targetable = false });
            _state.Battlers.Add(new ModBattler { Index = 20, Name = "Sinspawn Echuilles", Letter = "", Enemy = true, Dead = false, Targetable = true });
            _state.Battlers.Add(new ModBattler { Index = 21, Name = "Sinscale A", Letter = "A", Enemy = true, Dead = false, Targetable = true });
            _state.Battlers.Add(new ModBattler { Index = 22, Name = "Sinscale B", Letter = "B", Enemy = true, Dead = true, Targetable = false });

            Write("bview", @"
local function dump(tag)
  local parts = { tag .. ':' .. tostring(#ffxu.state.battlers) }
  for _, b in ipairs(ffxu.state.battlers) do
    parts[#parts + 1] = string.format('%d=%s[%s]:e=%s,d=%s,t=%s', b.index, b.name, b.letter, tostring(b.enemy), tostring(b.dead), tostring(b.targetable))
  end
  ffxu.log(table.concat(parts, '|'))
end
dump('init')
local ro1 = pcall(function() ffxu.state.battlers[1].name = 'hack' end)
local ro2 = pcall(function() rawset(ffxu.state.battlers, 99, {}) end)
local ro3 = pcall(function() table.insert(ffxu.state.battlers, {}) end)
ffxu.log('ro=' .. tostring(ro1) .. ',' .. tostring(ro2) .. ',' .. tostring(ro3))
ffxu.on('update', function() dump('upd') end)");

            var host = Load();
            Assert.That(host.Find("bview").Running, Is.True, host.Find("bview").Error);
            var logs = _services.Logs("bview");
            Assert.That(logs, Does.Contain("init:4|0=Tidus[]:e=false,d=false,t=false|20=Sinspawn Echuilles[]:e=true,d=false,t=true|21=Sinscale A[A]:e=true,d=false,t=true|22=Sinscale B[B]:e=true,d=true,t=false"));
            Assert.That(logs, Does.Contain("ro=false,false,false"));

            // Mid-battle change: Sinscale B revives, Sinscale C spawns.
            _state.Battlers[3] = new ModBattler { Index = 22, Name = "Sinscale B", Letter = "B", Enemy = true, Dead = false, Targetable = true };
            _state.Battlers.Add(new ModBattler { Index = 23, Name = "Sinscale C", Letter = "C", Enemy = true, Dead = false, Targetable = true });
            host.Fire(ModEvent.Update);
            logs = _services.Logs("bview");
            Assert.That(logs, Does.Contain("upd:5|0=Tidus[]:e=false,d=false,t=false|20=Sinspawn Echuilles[]:e=true,d=false,t=true|21=Sinscale A[A]:e=true,d=false,t=true|22=Sinscale B[B]:e=true,d=false,t=true|23=Sinscale C[C]:e=true,d=false,t=true"));

            // Battle ends: battlers table shrinks back to 0.
            _state.Battle = false;
            _state.Battlers.Clear();
            host.Fire(ModEvent.Update);
            logs = _services.Logs("bview");
            Assert.That(logs, Does.Contain("upd:0"));
        }

        [Test]
        public void RoomStateExposesIdLevelKeyAndNameReadOnly()
        {
            // Pre-game / title state before a room loads: id -1, empty level/key/name.
            _state.Map = -1;
            _state.MapName = "";
            _state.Level = "";
            Write("room-probe", @"
local function show(tag)
  local r = ffxu.state.room
  ffxu.log(tag .. ':' .. r.id .. '|' .. r.level .. '|' .. r.key .. '|' .. r.name)
end
show('empty')
ffxu.log('ro0=' .. tostring(pcall(function() ffxu.state.room = {} end)))
ffxu.log('ro1=' .. tostring(pcall(function() ffxu.state.room.id = 99 end)))
ffxu.log('ro2=' .. tostring(pcall(function() ffxu.state.room.level = '/x/' end)))
ffxu.log('ro3=' .. tostring(pcall(rawset, ffxu.state.room, 'key', 'hack')))
ffxu.log('ro4=' .. tostring(pcall(table.insert, ffxu.state.room, 'x')))
ffxu.on('update', function() show('upd') end)");
            var host = Load();
            Assert.That(host.Find("room-probe").Running, Is.True, host.Find("room-probe").Error);

            _state.Map = 43;
            _state.MapName = "Kilika - Dock";
            _state.Level = "/map/ptkl/ptkl01/";
            _state.Update = 1;
            host.Fire(ModEvent.Update);

            _state.Map = 53;
            _state.MapName = "Kilika - Ruined Square";
            _state.Level = "/map/ptkl/ptkl10/";
            _state.Update = 2;
            host.Fire(ModEvent.Update);

            // Title return / cleared room state: empty level/key/name.
            _state.Map = -1;
            _state.MapName = "";
            _state.Level = "";
            _state.Update = 3;
            host.Fire(ModEvent.Update);

            var logs = _services.Logs("room-probe");
            Assert.That(logs, Does.Contain("empty:-1|||"));
            Assert.That(logs, Does.Contain("ro0=false"));
            Assert.That(logs, Does.Contain("ro1=false"));
            Assert.That(logs, Does.Contain("ro2=false"));
            Assert.That(logs, Does.Contain("ro3=false"));
            Assert.That(logs, Does.Contain("ro4=false"));
            Assert.That(logs, Does.Contain("upd:43|/map/ptkl/ptkl01/|ptkl01|Kilika - Dock"));
            Assert.That(logs, Does.Contain("upd:53|/map/ptkl/ptkl10/|ptkl10|Kilika - Ruined Square"));
            Assert.That(logs, Does.Contain("upd:-1|||"));
        }

        [Test]
        public void RoomStateAllocatesNothingPerFrameWhenNoModReadsIt()
        {
            _state.Map = 43;
            _state.MapName = "Kilika - Dock";
            _state.Level = "/map/ptkl/ptkl01/";
            Write("room-idle", "ffxu.on('map_loaded', function() end)");
            var host = Load();
            Assert.That(host.Find("room-idle").Running, Is.True, host.Find("room-idle").Error);
            Assert.That(Allocations.Least(() =>
            {
                if (host.Handles(ModEvent.Frame)) host.Fire(ModEvent.Frame, 0.016);
                host.Fire(ModEvent.Update);
            }), Is.EqualTo(0));
        }

        // ---- API version 3 and file mods (lane B134) --------------------------------------------------------------

        [Test]
        public void Api3ReadsMonsterAndRegistersSandboxedFileOverrides()
        {
            _services.MonsterJson[1] =
                "{\"id\":1,\"code\":\"m001\",\"model\":\"m001\",\"values\":{" +
                "\"name\":\"Raldo\",\"scan\":\"Hard shell\",\"stats.hp\":240," +
                "\"elements.weak\":1,\"statuses.poison\":20,\"spoils.gil\":42}}";
            string modDir = Path.Combine(_dir, "pack-api3");
            Directory.CreateDirectory(Path.Combine(modDir, "Overrides"));
            File.WriteAllBytes(Path.Combine(modDir, "Overrides", "M001.bin"), new byte[] { 1, 2, 3, 4 });
            Write("pack-api3",
                "local m = ffxu.data.monster(1)\n" +
                "ffxu.log('mon:' .. m.code .. ':' .. m.name .. ':' .. m.stats.hp .. ':' .. m.elements.weak .. ':' .. m.statuses.poison .. ':' .. m.spoils.gil)\n" +
                "local ok_ro = pcall(function() m.stats.hp = 999 end)\n" +
                "ffxu.log('ro:' .. tostring(ok_ro))\n" +
                "local ok1, err1 = ffxu.data.override_file('ffx_ps2/ffx/master/jppc/battle/mon/_m001/m001.bin', 'Overrides/M001.bin')\n" +
                "ffxu.log('ov1:' .. tostring(ok1))\n" +
                "local ok2, err2 = ffxu.data.override_file('../escape.bin', 'Overrides/M001.bin')\n" +
                "ffxu.log('ov_bad_arc:' .. tostring(ok2))\n" +
                "local ok3, err3 = ffxu.data.override_file('ffx_ps2/a.bin', '../outside.bin')\n" +
                "ffxu.log('ov_bad_rel:' .. tostring(ok3))\n" +
                "local ok4 = ffxu.data.override_file('ffx_ps2/a.bin', '/etc/passwd')\n" +
                "ffxu.log('ov_abs_rel:' .. tostring(ok4))\n" +
                "local ok5 = ffxu.data.override_file('ffx_ps2/a\\0b.bin', 'Overrides/M001.bin')\n" +
                "ffxu.log('ov_nul_arc:' .. tostring(ok5))\n" +
                "local ok6 = ffxu.data.override_file('ffx_ps2/a.bin', 'Overrides/M001\\0.bin')\n" +
                "ffxu.log('ov_nul_rel:' .. tostring(ok6))\n",
                Toml("pack-api3", api: 3));

            var host = Load();
            var m = host.Find("pack-api3");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.Logs("pack-api3");
            Assert.That(logs, Does.Contain("mon:m001:Raldo:240:1:20:42"));
            Assert.That(logs, Does.Contain("ro:false"));
            Assert.That(logs, Does.Contain("ov1:true"));
            Assert.That(logs, Does.Contain("ov_bad_arc:false"));
            Assert.That(logs, Does.Contain("ov_bad_rel:false"));
            Assert.That(logs, Does.Contain("ov_abs_rel:false"));
            Assert.That(logs, Does.Contain("ov_nul_arc:false"));
            Assert.That(logs, Does.Contain("ov_nul_rel:false"));
            Assert.That(_services.FileOverrides.ContainsKey("pack-api3|ffx_ps2/ffx/master/jppc/battle/mon/_m001/m001.bin"), Is.True);

            // Unloading / stopping automatically clears the mod's file overrides
            host.SetEnabled("pack-api3", false);
            Assert.That(_services.FileOverrides.Count, Is.EqualTo(0));
        }

        [Test]
        public void Api3MonsterReadsAreChargedToTheBudget()
        {
            // review B134: each read parses the monster file and kernel tables natively; a loop of reads must use up the
            // budget in steps (not only by the clock), so it is stopped however fast the box is
            _services.MonsterJson[1] = "{\"id\":1,\"code\":\"m001\",\"values\":{\"name\":\"Raldo\",\"stats.hp\":240}}";
            Write("monster-loop", "for i = 1, 100000 do ffxu.data.monster(1) end\nffxu.log('done')", Toml("monster-loop", api: 3));
            ModHost host = null;
            WithTheClockRunOut(() => host = Load());
            var m = host.Find("monster-loop");
            Assert.That(m.Running, Is.False, "an endless loop of native reads is stopped");
            Assert.That(m.Error, Does.Contain("budget"));
            Assert.That(_services.Logs("monster-loop"), Does.Not.Contain("done"));
            Assert.That(m.BudgetSteps, Is.GreaterThanOrEqualTo(ModHost.MonsterReadSteps));
            Assert.That(_services.MonsterReads, Is.InRange(1, ModBudget.FreeSteps / ModHost.MonsterReadSteps + 1),
                "the reads' own steps stopped it, not the loop's");

            // one read must not switch the budget off for the rest of the call (its read-only tables are made inside it)
            Write("read-then-loop", "ffxu.on('update', function() ffxu.data.monster(1); while true do end end)", Toml("read-then-loop", api: 3));
            WithTheClockRunOut(() => { host = Load(); host.Fire(ModEvent.Update); });
            var loop = host.Find("read-then-loop");
            Assert.That(loop.Running, Is.False, "a loop after a monster read is still stopped");
            Assert.That(loop.Error, Does.Contain("budget"));
        }

        [Test]
        public void FileModManifestRejectsScriptEntryAndFutureApiAndSupportsDottedIds()
        {
            string dotted = Path.Combine(_dir, "dotted-folder");
            Directory.CreateDirectory(Path.Combine(dotted, "files", "ffx_ps2"));
            File.WriteAllText(Path.Combine(dotted, "mod.toml"), "id = \"com.example.hp-mod\"\nname = \"Dotted\"\nversion = \"1.0\"\n");
            File.WriteAllBytes(Path.Combine(dotted, "files", "ffx_ps2", "m001.bin"), new byte[] { 1 });

            string futureApi = Path.Combine(_dir, "future-api-file");
            Directory.CreateDirectory(Path.Combine(futureApi, "files", "ffx_ps2"));
            File.WriteAllText(Path.Combine(futureApi, "mod.toml"), "id = \"future-api-file\"\nname = \"Future\"\nversion = \"1.0\"\napi = 99\n");
            File.WriteAllBytes(Path.Combine(futureApi, "files", "ffx_ps2", "m001.bin"), new byte[] { 1 });

            string scriptEntry = Path.Combine(_dir, "missing-script-file");
            Directory.CreateDirectory(Path.Combine(scriptEntry, "files", "ffx_ps2"));
            File.WriteAllText(Path.Combine(scriptEntry, "mod.toml"), "id = \"missing-script-file\"\nname = \"Missing\"\nversion = \"1.0\"\napi = 2\nentry = \"main.lua\"\n");
            File.WriteAllBytes(Path.Combine(scriptEntry, "files", "ffx_ps2", "m001.bin"), new byte[] { 1 });

            var host = Load();
            var dm = host.Find("dotted-folder");
            Assert.That(dm, Is.Not.Null);
            Assert.That(dm.Running, Is.True, dm.Error);
            Assert.That(dm.HasFiles, Is.True);
            Assert.That(dm.Manifest.Id, Is.EqualTo("com.example.hp-mod"));

            var fm = host.Find("future-api-file");
            Assert.That(fm, Is.Not.Null);
            Assert.That(fm.Running, Is.False);
            Assert.That(fm.Error, Does.Contain("API 99"));

            var sm = host.Find("missing-script-file");
            Assert.That(sm, Is.Not.Null);
            Assert.That(sm.Running, Is.False);
            Assert.That(sm.Error, Does.Contain("entry").Or.Contain("main.lua"));
        }

        // ---- API version 4: kernel records and messages (lane B138) ----------------------------------------------

        [Test]
        public void Api4ReadsKernelRecordsAndMessagesReadOnly()
        {
            _services.KernelJson["item/0"] = "{\"id\":0,\"name\":\"Potion\",\"power\":11,\"mp_cost\":0}";
            _services.Messages["scene:bsil0000#3"] = "{c:01}Wakka{01}Hey!";
            Write("pack-api4",
                "local p = ffxu.data.kernel('item', 0)\n" +
                "ffxu.log('item:' .. p.name .. ':' .. p.power)\n" +
                "ffxu.log('ro:' .. tostring(pcall(function() p.power = 99 end)))\n" +
                "local none, why = ffxu.data.kernel('item', 9999)\n" +
                "ffxu.log('missing:' .. tostring(none) .. ':' .. why)\n" +
                "ffxu.log('badtable:' .. tostring((ffxu.data.kernel('../item', 0))))\n" +
                "ffxu.log('badid:' .. tostring((ffxu.data.kernel('item', -1))))\n" +
                "ffxu.log('msg:' .. ffxu.data.message('scene:bsil0000', 3))\n" +
                "ffxu.log('msgmissing:' .. tostring((ffxu.data.message('scene:bsil0000', 4))))\n" +
                "ffxu.log('baddoc:' .. tostring((ffxu.data.message('/etc/passwd', 1))))\n" +
                "ffxu.log('badkeyfrac:' .. tostring((ffxu.data.message('scene:bsil0000', 1.5))))\n" +
                "ffxu.log('badkeyneg:' .. tostring((ffxu.data.message('scene:bsil0000', -1))))\n" +
                "ffxu.log('badkeynan:' .. tostring((ffxu.data.message('scene:bsil0000', 0/0))))\n" +
                "ffxu.log('monster:' .. type(ffxu.data.monster))\n",
                Toml("pack-api4", api: 4));
            var host = Load();
            var m = host.Find("pack-api4");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.Logs("pack-api4");
            Assert.That(logs, Does.Contain("item:Potion:11"));
            Assert.That(logs, Does.Contain("ro:false"));
            Assert.That(logs, Does.Contain("missing:nil:item has no record 9999"));
            Assert.That(logs, Does.Contain("badtable:nil"));
            Assert.That(logs, Does.Contain("badid:nil"));
            Assert.That(logs, Does.Contain("msg:{c:01}Wakka{01}Hey!"));
            Assert.That(logs, Does.Contain("msgmissing:nil"));
            Assert.That(logs, Does.Contain("baddoc:nil"));
            Assert.That(logs, Does.Contain("badkeyfrac:nil"));
            Assert.That(logs, Does.Contain("badkeyneg:nil"));
            Assert.That(logs, Does.Contain("badkeynan:nil"));
            Assert.That(logs, Does.Contain("monster:function"), "API 4 keeps API 3's reads");
            // the refused calls never reached the game
            Assert.That(_services.EditorReads, Is.EqualTo(new[] { "kernel item 0", "kernel item 9999", "message scene:bsil0000 3", "message scene:bsil0000 4" }));
        }

        [Test]
        public void Api4ReadsAreChargedAndApi3DoesNotSeeThem()
        {
            _services.KernelJson["item/0"] = "{\"id\":0,\"name\":\"Potion\"}";
            Write("kernel-loop", "for i = 1, 100000 do ffxu.data.kernel('item', 0) end\nffxu.log('done')", Toml("kernel-loop", api: 4));
            Write("kernel-after", "local p = ffxu.data.kernel('item', 0)\nwhile true do end", Toml("kernel-after", api: 4));
            Write("api3-kernel", "ffxu.log('k3:' .. tostring(ffxu.data.kernel) .. ':' .. tostring(ffxu.data.message))", Toml("api3-kernel", api: 3));
            ModHost host = null;
            WithTheClockRunOut(() => host = Load());
            var loop = host.Find("kernel-loop");
            Assert.That(loop.Running, Is.False, "an endless loop of kernel reads is stopped");
            Assert.That(loop.Error, Does.Contain("budget"));
            Assert.That(loop.BudgetSteps, Is.GreaterThanOrEqualTo(ModHost.KernelReadSteps));
            // (kernel-after's one read is among them)
            Assert.That(_services.EditorReads.Count, Is.InRange(2, ModBudget.FreeSteps / ModHost.KernelReadSteps + 2),
                "the reads' own steps stopped it, not the loop's");
            var after = host.Find("kernel-after");
            Assert.That(after.Running, Is.False, "a loop after one kernel read is still stopped by the budget");
            Assert.That(after.Error, Does.Contain("budget"));
            Assert.That(host.Find("api3-kernel").Running, Is.True);
            Assert.That(_services.Logs("api3-kernel"), Does.Contain("k3:nil:nil"));
        }

        [Test]
        public void Api1AndApi2DoNotSeeApi3DataTable()
        {
            Write("api1-check", "ffxu.log('d1:' .. tostring(ffxu.data))", Toml("api1-check", api: 1));
            Write("api2-check", "ffxu.log('d2:' .. tostring(ffxu.data))", Toml("api2-check", api: 2));
            var host = Load();
            Assert.That(host.Find("api1-check").Running, Is.True);
            Assert.That(host.Find("api2-check").Running, Is.True);
            Assert.That(_services.Logs("api1-check"), Does.Contain("d1:nil"));
            Assert.That(_services.Logs("api2-check"), Does.Contain("d2:nil"));
        }

        // ---- API version 5: Remastered fire state and tuning (lane B161) -----------------------------------------

        [Test]
        public void Api5ReadsAndTunesRemasteredFireAndResetsOnUnload()
        {
            Write("fire-tuner",
                "local st = ffxu.fire.state()\n" +
                "ffxu.log('st:' .. tostring(st.enabled) .. ':' .. st.active .. ':' .. st.weapon_active .. ':' .. st.brightness)\n" +
                "ffxu.log('ro:' .. tostring(pcall(function() st.brightness = 9 end)))\n" +
                "local ok, err = ffxu.fire.tune({ brightness = 1.25, warmth = 1.125, weapon_fire = false })\n" +
                "ffxu.log('tune:' .. tostring(ok) .. ':' .. tostring(err))\n" +
                "local st2 = ffxu.fire.state()\n" +
                "ffxu.log('st2:' .. tostring(st2.weapon_fire) .. ':' .. st2.brightness .. ':' .. st2.warmth)\n" +
                "local bad1, e1 = ffxu.fire.tune({ brightness = 99 })\n" +
                "ffxu.log('bad1:' .. tostring(bad1) .. ':' .. tostring(e1))\n" +
                "local bad2, e2 = ffxu.fire.tune({ unknown = 1 })\n" +
                "ffxu.log('bad2:' .. tostring(bad2) .. ':' .. tostring(e2))\n" +
                "ffxu.log('kinds:' .. tostring(st2.blade_fire) .. ':' .. tostring(st2.gear_fire))\n" +
                "local ok3 = ffxu.fire.tune({ gear_fire = false })\n" +
                "local st3 = ffxu.fire.state()\n" +
                "ffxu.log('gear:' .. tostring(ok3) .. ':' .. tostring(st3.blade_fire) .. ':' .. tostring(st3.gear_fire))\n" +
                "local bad3, e3 = ffxu.fire.tune({ blade_fire = 1 })\n" +
                "ffxu.log('bad3:' .. tostring(bad3) .. ':' .. tostring(e3))\n" +
                "ffxu.log('style:' .. st3.blade_style)\n" +
                "local ok4 = ffxu.fire.tune({ blade_style = 'plumes' })\n" +
                "ffxu.log('plumes:' .. tostring(ok4) .. ':' .. ffxu.fire.state().blade_style)\n" +
                "local bad4, e4 = ffxu.fire.tune({ blade_style = 'cones' })\n" +
                "ffxu.log('bad4:' .. tostring(bad4) .. ':' .. tostring(e4))\n",
                Toml("fire-tuner", api: 5));
            Write("api4-check", "ffxu.log('f4:' .. tostring(ffxu.fire))", Toml("api4-check", api: 4));

            var host = Load();
            var m = host.Find("fire-tuner");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.Logs("fire-tuner");
            Assert.That(logs, Does.Contain("st:true:4:1:1"));
            Assert.That(logs, Does.Contain("ro:false"));
            Assert.That(logs, Does.Contain("tune:true:nil"));
            Assert.That(logs, Does.Contain("st2:false:1.25:1.125"));
            Assert.That(logs, Does.Contain("bad1:false:brightness must be a number in 0.5..1.5"));
            Assert.That(logs, Does.Contain("bad2:false:unknown fire option 'unknown'"));
            // lane B178: per kind, Remastered flames or the game's own sprites
            Assert.That(logs, Does.Contain("kinds:true:true"));
            Assert.That(logs, Does.Contain("gear:true:true:false"));
            Assert.That(logs, Does.Contain("bad3:false:blade_fire must be true or false"));
            // lane B253: how a blade burns
            Assert.That(logs, Does.Contain("style:sheet"));
            Assert.That(logs, Does.Contain("plumes:true:plumes"));
            Assert.That(logs, Does.Contain("bad4:false:blade_style must be \"sheet\" or \"plumes\""));
            Assert.That(_services.FireTunings.ContainsKey("fire-tuner"), Is.True);

            // Disabling the mod clears its tuning back to defaults.
            host.SetEnabled("fire-tuner", false);
            Assert.That(_services.FireTunings.ContainsKey("fire-tuner"), Is.False);
            Assert.That(_services.FireState.Brightness, Is.EqualTo(1.0f));
            Assert.That(_services.FireState.WeaponFire, Is.True);

            // API 4 mods do not see ffxu.fire.
            Assert.That(host.Find("api4-check").Running, Is.True);
            Assert.That(_services.Logs("api4-check"), Does.Contain("f4:nil"));
        }

        // ---- API version 7: ffxu.blitz (lane B180) -------------------------------------------------------------

        [Test]
        public void Api7ReadsTheBlitzMatchAndTeamMenusReadOnlyAndAnApi6ModHasNoBlitz()
        {
            var st = new FFXU.Runtime.UI.Blitz.BlitzState();
            st.Flags = FFXU.Runtime.UI.Blitz.BlitzState.FlagActive | FFXU.Runtime.UI.Blitz.BlitzState.FlagBall
                | FFXU.Runtime.UI.Blitz.BlitzState.FlagPassMenu | FFXU.Runtime.UI.Blitz.BlitzState.FlagActionMenu;
            st.ScoreA = 1; st.ScoreB = 2; st.Clock = 120; st.HalfLength = 300; st.Holder = 1; st.PassTarget = 3;
            st.BallX = 4; st.BallY = -1; st.BallZ = 8;
            st.SlotMask = (1 << 1) | (1 << 3) | (1 << 9);
            st.X[3] = 10; st.Y[3] = -2; st.Z[3] = 5;
            st.YawMask = 1 << 3; st.Yaw[3] = 1.5f;
            st.Status[3] = FFXU.Runtime.UI.Blitz.BlitzState.StatusAsleep; st.Sleep[3] = 800; // lane B362
            st.HolderHp = 119; st.TechCount = 2;
            st.TechId[0] = 40; st.TechCost[0] = 30; st.TechFlags[0] = FFXU.Runtime.UI.Blitz.BlitzState.TechShoot;
            st.TechId[1] = 41; st.TechCost[1] = 4;
            st.TechFlags[1] = FFXU.Runtime.UI.Blitz.BlitzState.TechShoot | FFXU.Runtime.UI.Blitz.BlitzState.TechAffordable;
            _services.Blitz = st;
            Write("blitz-read",
                "local s = ffxu.blitz.state()\n" +
                "ffxu.log('m:' .. tostring(s.match) .. ':' .. s.score_ours .. '-' .. s.score_theirs .. ':' .. s.seconds_left .. ':' .. s.menu .. ':' .. s.pass_target .. ':b=' .. s.ball.x .. ',' .. s.ball.z)\n" +
                "ffxu.log('w:' .. #s.swimmers .. ':' .. s.swimmers[2].slot .. ':' .. s.swimmers[2].x .. ':' .. s.swimmers[2].facing .. ':' .. tostring(s.swimmers[3].ours) .. ':' .. tostring(s.swimmers[1].facing))\n" +
                "ffxu.log('z:' .. tostring(s.swimmers[2].asleep) .. ':' .. s.swimmers[2].sleep" +
                " .. ':' .. tostring(s.swimmers[3].asleep) .. ':' .. s.swimmers[3].sleep)\n" +
                "ffxu.log('t:' .. s.holder_hp .. ':' .. #s.techs .. ':' .. s.techs[1].cost .. ':' .. tostring(s.techs[1].offered) .. ':' .. tostring(s.techs[2].offered) .. ':' .. s.techs[2].kind)\n" +
                "ffxu.log('ro:' .. tostring(pcall(function() s.score_ours = 9 end)) .. ':' .. tostring(pcall(function() s.techs[1].cost = 0 end)))\n" +
                "ffxu.log('p:' .. tostring(s.players))",
                Toml("blitz-read", api: 7));
            Write("api6-check", "ffxu.log('b6:' .. tostring(ffxu.blitz))", Toml("api6-check", api: 6));
            var host = Load();
            Assert.That(host.Find("blitz-read").Running, Is.True, host.Find("blitz-read").Error);
            var logs = _services.Logs("blitz-read");
            Assert.That(logs, Does.Contain("m:true:1-2:180:pass:3:b=4,8"));
            Assert.That(logs, Does.Contain("w:3:3:10:1.5:false:nil"), "slot order, ours, a facing only where the game gave one");
            Assert.That(logs, Does.Contain("z:true:800:false:0"), "lane B362: each swimmer's sleep state and ticks");
            Assert.That(logs, Does.Contain("t:119:2:30:false:true:shoot"), "the technique the game leaves off is not offered");
            Assert.That(logs, Does.Contain("ro:false:false"));
            Assert.That(logs, Does.Contain("p:nil"));
            Assert.That(_services.Logs("api6-check"), Does.Contain("b6:nil"), "API 1-6 mods see no ffxu.blitz");

            // our holder with 0 techniques equipped still exposes holder_hp and an empty read-only techs table;
            // without FlagBall, ball is nil
            st.Flags = FFXU.Runtime.UI.Blitz.BlitzState.FlagActive;
            st.HolderHp = 86; st.TechCount = 0;
            File.WriteAllText(Path.Combine(_dir, "blitz-read", "main.lua"),
                "local s = ffxu.blitz.state()\n" +
                "ffxu.log('z:' .. s.holder_hp .. ':' .. #s.techs .. ':' .. tostring(s.ball) .. ':' .. tostring(pcall(function() s.techs[1] = 1 end)))");
            host.Reload("blitz-read");
            Assert.That(_services.Logs("blitz-read"), Does.Contain("z:86:0:nil:false"));

            // the team menus: players with their marks and stat rows, no match fields; outside both, nil
            var menus = new FFXU.Runtime.UI.Blitz.BlitzState();
            menus.Flags = FFXU.Runtime.UI.Blitz.BlitzState.FlagSetUp;
            menus.Player[0] = 7; menus.Mark[0] = 9; menus.Player[9] = 30;
            menus.Setup[(int)FFXU.Runtime.UI.Blitz.BlitzState.SetupStat.EN * 16 + 0] = 12;
            menus.Setup[(int)FFXU.Runtime.UI.Blitz.BlitzState.SetupStat.AT * 16 + 9] = 15;
            _services.Blitz = menus;
            File.WriteAllText(Path.Combine(_dir, "blitz-read", "main.lua"),
                "local s = ffxu.blitz.state()\n" +
                "ffxu.log('s:' .. tostring(s.team_menus) .. ':' .. tostring(s.match) .. ':' .. #s.players .. ':' .. s.players[1].player .. ':' .. s.players[1].mark .. ':' .. s.players[1].en .. ':' .. s.players[2].slot .. ':' .. s.players[2].at .. ':' .. tostring(s.players[2].mark) .. ':' .. tostring(s.swimmers))");
            host.Reload("blitz-read");
            Assert.That(_services.Logs("blitz-read"), Does.Contain("s:true:false:2:7:9:12:9:15:nil:nil"));
            _services.Blitz = new FFXU.Runtime.UI.Blitz.BlitzState();
            File.WriteAllText(Path.Combine(_dir, "blitz-read", "main.lua"), "ffxu.log('n:' .. tostring(ffxu.blitz.state()))");
            host.Reload("blitz-read");
            Assert.That(_services.Logs("blitz-read"), Does.Contain("n:nil"));
        }

        [Test]
        public void Api7ExposesBlitzMovementModeAndCameraYawReadOnly()
        {
            var st = new FFXU.Runtime.UI.Blitz.BlitzState();
            st.Flags = FFXU.Runtime.UI.Blitz.BlitzState.FlagActive;
            st.Movement = FFXU.Runtime.UI.Blitz.BlitzState.MovementManualB;
            st.CameraYaw = 1.25f;
            _services.Blitz = st;

            Write("blitz-mode",
                "local s = ffxu.blitz.state()\n" +
                "ffxu.log('mb:' .. tostring(s.movement) .. ':' .. tostring(s.camera_yaw) .. ':' .. tostring(pcall(function() s.movement = 'auto' end)) .. ':' .. tostring(pcall(function() s.camera_yaw = 0 end)))",
                Toml("blitz-mode", api: 7));
            var host = Load();
            Assert.That(host.Find("blitz-mode").Running, Is.True, host.Find("blitz-mode").Error);
            Assert.That(_services.Logs("blitz-mode"), Does.Contain("mb:manual_b:1.25:false:false"));

            // Auto and Manual A, plus absent camera_yaw (NaN -> nil)
            st.Movement = FFXU.Runtime.UI.Blitz.BlitzState.MovementAuto;
            st.CameraYaw = float.NaN;
            File.WriteAllText(Path.Combine(_dir, "blitz-mode", "main.lua"),
                "local s = ffxu.blitz.state()\n" +
                "ffxu.log('ma:' .. tostring(s.movement) .. ':' .. tostring(s.camera_yaw))");
            host.Reload("blitz-mode");
            Assert.That(_services.Logs("blitz-mode"), Does.Contain("ma:auto:nil"));

            st.Movement = FFXU.Runtime.UI.Blitz.BlitzState.MovementManualA;
            st.CameraYaw = -0.5f;
            host.Reload("blitz-mode");
            Assert.That(_services.Logs("blitz-mode"), Does.Contain("ma:manual_a:-0.5"));

            // Tutorial omits movement (v215 is absent in bltz0005)
            st.Flags = FFXU.Runtime.UI.Blitz.BlitzState.FlagActive | FFXU.Runtime.UI.Blitz.BlitzState.FlagTutorial;
            st.Movement = FFXU.Runtime.UI.Blitz.BlitzState.MovementManualB;
            host.Reload("blitz-mode");
            Assert.That(_services.Logs("blitz-mode"), Does.Contain("ma:nil:-0.5"));

            // Team menus (not in a match) omit both movement and camera_yaw
            st.Flags = FFXU.Runtime.UI.Blitz.BlitzState.FlagSetUp;
            st.Movement = FFXU.Runtime.UI.Blitz.BlitzState.MovementManualB;
            st.CameraYaw = 1.25f;
            host.Reload("blitz-mode");
            Assert.That(_services.Logs("blitz-mode"), Does.Contain("ma:nil:nil"));

            // Outside a match and team menus: ffxu.blitz.state() returns nil
            st.Clear();
            File.WriteAllText(Path.Combine(_dir, "blitz-mode", "main.lua"),
                "ffxu.log('out:' .. tostring(ffxu.blitz.state()))");
            host.Reload("blitz-mode");
            Assert.That(_services.Logs("blitz-mode"), Does.Contain("out:nil"));
        }

        // ---- API version 8: ffxu.menus (lane B211) --------------------------------------------------------------

        [Test]
        public void Api8ReadsTheAeonsAndCustomizeRecordReadOnlyAndAnApi7ModHasNoMenus()
        {
            var st = new FFXU.Runtime.UI.FieldMenu.ExtraMenusState();
            st.Flags = FFXU.Runtime.UI.FieldMenu.ExtraMenusState.FlagOpen;
            st.Slot = FFXU.Runtime.UI.FieldMenu.ExtraMenusState.SlotAeons;
            st.Focus = FFXU.Runtime.UI.FieldMenu.ExtraMenusState.FocusAeonStats;
            st.Update = 77; st.Aeon = 8; st.AeonModel = 0x1234; st.AeonCount = 2; st.Roster[0] = 8; st.Roster[1] = 9;
            st.GrowMask = 1u << 2; // strength grows, hp does not
            st.Window[3] = new FFXU.Runtime.UI.FieldMenu.ExtraMenusWindow { Present = true, Cursor = 2, Rows = 10 };
            st.StatInfo[0] = new FFXU.Runtime.UI.FieldMenu.ExtraMenusStat { Value = 300, Limit = 400 };
            st.StatInfo[2] = new FFXU.Runtime.UI.FieldMenu.ExtraMenusStat
            {
                Value = 11, Item = 0x2001, Need = 3, Rise = 1, Owned = 2,
                Flags = FFXU.Runtime.UI.FieldMenu.ExtraMenusStat.FlagKnown | FFXU.Runtime.UI.FieldMenu.ExtraMenusStat.FlagGrows,
            };
            st.CommandIdCount = 2; st.CommandIds[0] = 0x3001; st.CommandIds[1] = 0x3002;
            st.OverdriveIdCount = 1; st.OverdriveIds[0] = 0x3100;
            st.RowCount = 1; st.RowBase = 4;
            st.Rows[0] = new FFXU.Runtime.UI.FieldMenu.ExtraMenusRow
            {
                Id = 0x3010, Kind = FFXU.Runtime.UI.FieldMenu.ExtraMenusRow.GrowLearnable, Item = 0x2002, Need = 5,
                Flags = FFXU.Runtime.UI.FieldMenu.ExtraMenusRow.FlagItem,
            };
            var ext = FFXU.Runtime.UI.FieldMenu.ExtraMenusRowExt.Empty; ext.Owned = 7; st.RowExt[0] = ext;
            _services.Extra = st;
            Write("menus-read",
                "local s = ffxu.menus.extra()\n" +
                "ffxu.log('a:' .. s.slot .. ':' .. s.focus .. ':' .. s.cursor .. ':' .. s.update .. ':' .. tostring(s.tutorial) .. ':' .. s.aeon.id .. ':' .. s.aeon.model .. ':' .. #s.roster .. ':' .. s.roster[2] .. ':' .. tostring(s.aeon.can_learn))\n" +
                "local hp, str = s.aeon.stats.hp, s.aeon.stats.strength\n" +
                "ffxu.log('s:' .. hp.value .. '/' .. hp.limit .. ':' .. tostring(hp.grows) .. ':' .. tostring(hp.item) .. ':' .. str.value .. ':' .. tostring(str.grows) .. ':' .. str.item .. 'x' .. str.need .. ':' .. str.owned .. ':' .. tostring(str.enough))\n" +
                "ffxu.log('c:' .. #s.aeon.commands .. ':' .. s.aeon.commands[2] .. ':' .. s.aeon.overdrives[1])\n" +
                "local r = s.rows[1]\n" +
                "ffxu.log('r:' .. #s.rows .. ':' .. r.index .. ':' .. r.id .. ':' .. tostring(r.usable) .. ':' .. r.item .. 'x' .. r.need .. ':' .. r.owned .. ':' .. tostring(s.piece) .. ':' .. tostring(s.dialog))\n" +
                "ffxu.log('ro:' .. tostring(pcall(function() s.slot = 'x' end)) .. ':' .. tostring(pcall(function() s.aeon.stats.hp.value = 1 end)) .. ':' .. tostring(pcall(function() s.rows[1] = 1 end)))",
                Toml("menus-read", api: 8));
            Write("api7-check", "ffxu.log('m7:' .. tostring(ffxu.menus))", Toml("api7-check", api: 7));
            var host = Load();
            Assert.That(host.Find("menus-read").Running, Is.True, host.Find("menus-read").Error);
            var logs = _services.Logs("menus-read");
            Assert.That(logs, Does.Contain("a:aeons:aeon_attributes:2:77:false:8:4660:2:9:true"));
            Assert.That(logs, Does.Contain("s:300/400:false:nil:11:true:8193x3:2:false"), "GrowMask and the sphere price");
            Assert.That(logs, Does.Contain("c:2:12290:12544"));
            Assert.That(logs, Does.Contain("r:1:4:12304:true:8194x5:7:nil:nil"), "game index = RowBase + i");
            Assert.That(logs, Does.Contain("ro:false:false:false"));
            Assert.That(_services.Logs("api7-check"), Does.Contain("m7:nil"), "API 1-7 mods see no ffxu.menus");

            // Customize: gear rows, the chosen piece and the game's yes/no
            var cz = new FFXU.Runtime.UI.FieldMenu.ExtraMenusState();
            cz.Flags = FFXU.Runtime.UI.FieldMenu.ExtraMenusState.FlagOpen | FFXU.Runtime.UI.FieldMenu.ExtraMenusState.FlagTutorial;
            cz.Slot = FFXU.Runtime.UI.FieldMenu.ExtraMenusState.SlotCustomize;
            cz.Focus = FFXU.Runtime.UI.FieldMenu.ExtraMenusState.FocusCustomizeGear;
            cz.RowCount = 1;
            cz.Rows[0] = new FFXU.Runtime.UI.FieldMenu.ExtraMenusRow { Id = 12, Flags = FFXU.Runtime.UI.FieldMenu.ExtraMenusRow.FlagGear };
            var g = FFXU.Runtime.UI.FieldMenu.ExtraMenusRowExt.Empty; g.A0 = 0x8001; g.Slots = 2; g.EquippedBy = 1; cz.RowExt[0] = g;
            cz.GearValid = true; cz.GearKind = 1; cz.GearId = 12; cz.GearExt = g;
            cz.SetDialog(new byte[] { 1 }, new byte[] { 2 }, new byte[] { 3 }, 0);
            _services.Extra = cz;
            File.WriteAllText(Path.Combine(_dir, "menus-read", "main.lua"),
                "local s = ffxu.menus.extra()\n" +
                "local r, p = s.rows[1], s.piece\n" +
                "ffxu.log('g:' .. s.slot .. ':' .. tostring(s.tutorial) .. ':' .. s.focus .. ':' .. tostring(s.aeon) .. ':' .. r.id .. ':' .. #r.abilities .. ':' .. r.abilities[1] .. ':' .. r.slots .. ':' .. r.worn_by .. ':' .. p.kind .. ':' .. p.id .. ':' .. tostring(s.dialog.choices) .. ':' .. tostring(s.dialog.yes) .. ':' .. tostring(r.customizable))");
            host.Reload("menus-read");
            Assert.That(_services.Logs("menus-read"), Does.Contain("g:customize:true:customize_gear:nil:12:1:32769:2:1:armor:12:true:true:true"));

            // shut (or no record): nil
            _services.Extra = null;
            File.WriteAllText(Path.Combine(_dir, "menus-read", "main.lua"), "ffxu.log('n:' .. tostring(ffxu.menus.extra()))");
            host.Reload("menus-read");
            Assert.That(_services.Logs("menus-read"), Does.Contain("n:nil"));
        }

        [Test]
        public void FileOnlyAndHybridModsLoadWithoutError()
        {
            // Pure file mod with mod.toml and files/ (no main.lua)
            string fdir = Path.Combine(_dir, "my-file-mod");
            Directory.CreateDirectory(Path.Combine(fdir, "files", "ffx_ps2"));
            File.WriteAllText(Path.Combine(fdir, "mod.toml"), Toml("my-file-mod", api: 2));
            File.WriteAllBytes(Path.Combine(fdir, "files", "ffx_ps2", "m001.bin"), new byte[] { 1, 2 });

            // Hybrid mod (main.lua + files/)
            string hdir = Path.Combine(_dir, "my-hybrid-mod");
            Directory.CreateDirectory(Path.Combine(hdir, "files", "ffx_ps2"));
            File.WriteAllText(Path.Combine(hdir, "mod.toml"), Toml("my-hybrid-mod", api: 2));
            File.WriteAllText(Path.Combine(hdir, "main.lua"), "ffxu.log('hybrid-ok')");
            File.WriteAllBytes(Path.Combine(hdir, "files", "ffx_ps2", "m002.bin"), new byte[] { 3, 4 });

            var host = Load();
            var fm = host.Find("my-file-mod");
            Assert.That(fm.Error, Is.EqualTo(""));
            Assert.That(fm.Running, Is.True);
            Assert.That(fm.HasFiles, Is.True);
            Assert.That(fm.HasScript, Is.False);
            Assert.That(fm.FileCount, Is.EqualTo(1));

            var hm = host.Find("my-hybrid-mod");
            Assert.That(hm.Error, Is.EqualTo(""));
            Assert.That(hm.Running, Is.True);
            Assert.That(hm.HasFiles, Is.True);
            Assert.That(hm.HasScript, Is.True);
            Assert.That(hm.FileCount, Is.EqualTo(1));
            Assert.That(_services.Logs("my-hybrid-mod"), Does.Contain("hybrid-ok"));
        }

        // ---- API 6 (lane B172): ffxu.anim ----

        /// <summary>A small original clip (a wave of the right arm, made here, no game data).</summary>
        internal static string WaveClip(int frames = 4, string bone = "RightUpperArm", float fps = 30f)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("{\"format\":1,\"rig\":\"person\",\"fps\":").Append(fps.ToString(System.Globalization.CultureInfo.InvariantCulture))
              .Append(",\"frames\":").Append(frames).Append(",\"loop\":true,\"tracks\":[{\"bone\":\"").Append(bone).Append("\",\"rotations\":[");
            for (int f = 0; f < frames; f++)
            {
                double a = Math.PI * 0.25 * Math.Sin(2 * Math.PI * f / frames);
                if (f > 0) sb.Append(',');
                sb.Append(FormattableString.Invariant($"0,0,{Math.Sin(a / 2):0.######},{Math.Cos(a / 2):0.######}"));
            }
            return sb.Append("]}]}").ToString();
        }

        private void WriteClip(string id, string name, string json)
        {
            string folder = Path.Combine(_dir, id, "clips");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name), json);
        }

        [Test]
        public void Api6RegistersAClipForAGameMotionAndClearsIt()
        {
            Write("wave", @"
                local id = ffxu.anim.override('c001:0x1040', { asset = 'clips/wave.clip.json', blend = 6, mask = { 'RightUpperArm' } })
                ffxu.log('id ' .. tostring(id))
                local again = ffxu.anim.override(0x00011093, { asset = 'clips/wave.clip.json', loop = false })
                ffxu.log('again ' .. tostring(again))
                ffxu.log('cleared ' .. tostring(ffxu.anim.clear(again)))
                ffxu.log('twice ' .. tostring(ffxu.anim.clear(again)))", Toml("wave", 6));
            WriteClip("wave", "wave.clip.json", WaveClip());
            var host = Load();
            Assert.That(host.Find("wave").Running, Is.True, host.Find("wave").Error);
            var logs = _services.Logs("wave");
            Assert.That(logs, Does.Contain("id 1"));
            Assert.That(logs, Does.Contain("cleared true"));
            Assert.That(logs, Does.Contain("twice false"));
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Count, Is.EqualTo(1));
            var r = FFXU.Runtime.Animation.ClipOverrides.For(0x00011040u);
            Assert.IsNotNull(r);
            Assert.That(r!.Blend, Is.EqualTo(6));
            Assert.That(r.Mask, Is.EquivalentTo(new[] { "RightUpperArm" }));
            Assert.IsNull(FFXU.Runtime.Animation.ClipOverrides.For(0x00011093u), "cleared");
            Assert.IsNull(FFXU.Runtime.Animation.ClipOverrides.For(0x60041040u), "another character's 0x1040 is not Tidus's");
        }

        [TestCase("ffxu.anim.override('c001:0x1040', { asset = 'clips/nope.clip.json' })", "missing")]
        [TestCase("ffxu.anim.override('x001:0x1040', { asset = 'clips/wave.clip.json' })", "model name")]
        [TestCase("ffxu.anim.override('c001:0x10000', { asset = 'clips/wave.clip.json' })", "motion number")]
        [TestCase("ffxu.anim.override(0x7f001040, { asset = 'clips/wave.clip.json' })", "names no character")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = '../other/wave.clip.json' })", "relative path")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = '/etc/passwd' })", "relative path")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = 'clips/badbone.clip.json' })", "canonical person bone")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = 'clips/big.clip.json' })", "MiB")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = 'clips/wave.clip.json', mask = { 'Tail' } })", "no track")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = 'clips/wave.clip.json', blend = -1 })", "blend")]
        [TestCase("ffxu.anim.override('c001:0x1040', { asset = 'clips/wave.clip.json', speed = 2 })", "unknown option")]
        public void Api6RefusesABadRegistrationWithAnOverlayErrorAndRunsOn(string call, string why)
        {
            Write("bad", $"local id, err = {call} ffxu.log('got ' .. tostring(id) .. ' ' .. tostring(err))", Toml("bad", 6));
            WriteClip("bad", "wave.clip.json", WaveClip());
            WriteClip("bad", "badbone.clip.json", WaveClip(bone: "Tentacle"));
            File.WriteAllText(Path.Combine(_dir, "bad", "clips", "big.clip.json"), new string(' ', (int)ModHost.MaxClipBytes + 1));
            Directory.CreateDirectory(Path.Combine(_dir, "other"));
            File.WriteAllText(Path.Combine(_dir, "other", "wave.clip.json"), WaveClip());
            var host = Load();
            Assert.That(host.Find("bad").Running, Is.True, "a refusal does not stop the mod: " + host.Find("bad").Error);
            var got = _services.Logs("bad").Find(l => l.StartsWith("got ", StringComparison.Ordinal));
            Assert.That(got, Does.StartWith("got nil "));
            Assert.That(got, Does.Contain(why));
            Assert.That(_services.Errors.Exists(e => e.Contains("ffxu.anim.override") && e.Contains(why)), Is.True, "logged as an error");
            // Shown over the game: the toast names the refused call. One row of the pickup feed has no room for most of
            // these reasons after it, so the toast is cut at a word's end there (lane B379); the whole reason is in the
            // log line above and kept for the Esc › Mods page's note
            Assert.That(_services.Calls.Exists(c => c.StartsWith("toast bad: Mod " + host.Find("bad").Name + ": ffxu.anim.override", StringComparison.Ordinal)),
                Is.True, "shown over the game");
            Assert.That(host.ToastWhole("bad"), Does.Contain(why), "the whole reason is kept");
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Count, Is.EqualTo(0));
        }

        [Test]
        public void Api6RefusesAClipReachedThroughALink()
        {
            if (Path.DirectorySeparatorChar != '/') Assert.Ignore("symbolic links: Linux only here");
            Write("linked", "local id, err = ffxu.anim.override('c001:0x1040', { asset = 'clips/inside.clip.json' }) ffxu.log(tostring(id) .. ' ' .. tostring(err))", Toml("linked", 6));
            WriteClip("linked", "real.clip.json", WaveClip());
            using (var ln = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ln",
                $"-s \"{Path.Combine(_dir, "linked", "clips", "real.clip.json")}\" \"{Path.Combine(_dir, "linked", "clips", "inside.clip.json")}\"")
                { UseShellExecute = false }))
                ln!.WaitForExit();
            Assert.IsTrue(File.Exists(Path.Combine(_dir, "linked", "clips", "inside.clip.json")), "the link was made");
            Load();
            Assert.That(_services.Logs("linked")[0], Does.Contain("outside the mod's folder"), "a link is refused even when it points inside");
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Count, Is.EqualTo(0));
        }

        [Test]
        public void Api6AnotherModsMotionIsRefusedAndAnApi5ModHasNoAnim()
        {
            Write("a-first", "ffxu.anim.override('c001:0x1040', { asset = 'clips/w.clip.json' })", Toml("a-first", 6));
            WriteClip("a-first", "w.clip.json", WaveClip());
            Write("b-second", "local id, err = ffxu.anim.override('c001:0x1040', { asset = 'clips/w.clip.json' }) ffxu.log(tostring(err))", Toml("b-second", 6));
            WriteClip("b-second", "w.clip.json", WaveClip());
            Write("c-old", "ffxu.log(tostring(ffxu.anim)) ffxu.log(tostring(pcall(ffxu.on, 'motion', function() end)))", Toml("c-old", 5));
            Load();
            Assert.That(_services.Logs("b-second")[0], Does.Contain("already replaced by mod a-first"));
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.For(0x00011040u)!.Owner, Is.EqualTo("a-first"));
            Assert.That(_services.Logs("c-old")[0], Is.EqualTo("nil"), "API 1-5 mods see no ffxu.anim");
            Assert.That(_services.Logs("c-old")[1], Is.EqualTo("false"), "nor the motion event");
        }

        [Test]
        public void Api6AReloadClearsTheModsRegistrationsFirstAndSwapsTheClip()
        {
            Write("swap", "ffxu.anim.override('c001:0x1093', { asset = 'clips/a.clip.json' })", Toml("swap", 6));
            WriteClip("swap", "a.clip.json", WaveClip(4));
            WriteClip("swap", "b.clip.json", WaveClip(8));
            var host = Load();
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.For(0x00011093u)!.Clip.Frames, Is.EqualTo(4));
            int version = FFXU.Runtime.Animation.ClipOverrides.Version;
            // the live edit: the script now names the other clip
            File.WriteAllText(Path.Combine(_dir, "swap", "main.lua"), "ffxu.anim.override('c001:0x1093', { asset = 'clips/b.clip.json' })");
            host.Reload("swap");
            Assert.That(host.Find("swap").Running, Is.True, host.Find("swap").Error);
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Count, Is.EqualTo(1), "the old registration went first");
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.For(0x00011093u)!.Clip.Frames, Is.EqualTo(8), "the new clip plays");
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Version, Is.GreaterThan(version));
            // a reload that registers nothing leaves nothing; a stopped mod too
            File.WriteAllText(Path.Combine(_dir, "swap", "main.lua"), "-- nothing");
            host.Reload("swap");
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Count, Is.EqualTo(0));
        }

        [Test]
        public void Api6AModReplacesItsOwnRegistrationUnderTheSameId()
        {
            // a mod that swaps its clip (from a later event) must not spend a new one of its 64 registrations each time,
            // and must clear what it holds with the id it kept
            Write("swap", @"
                local id
                for i = 1, 70 do
                  id = ffxu.anim.override('c001:0x1040', { asset = i % 2 == 0 and 'clips/a.clip.json' or 'clips/b.clip.json' })
                  if not id then ffxu.log('refused at ' .. i) break end
                end
                ffxu.log('ids ' .. tostring(id))
                ffxu.log('cleared ' .. tostring(ffxu.anim.clear(id)))
                local other = ffxu.anim.override('c001:0x1093', { asset = 'clips/a.clip.json' })
                ffxu.log('other ' .. tostring(other))", Toml("swap", 6));
            WriteClip("swap", "a.clip.json", WaveClip(4));
            WriteClip("swap", "b.clip.json", WaveClip(8));
            var host = Load();
            Assert.That(host.Find("swap").Running, Is.True, host.Find("swap").Error);
            var logs = _services.Logs("swap");
            Assert.That(logs.Exists(l => l.StartsWith("refused", StringComparison.Ordinal)), Is.False, "70 swaps, never over the cap: " + string.Join(" | ", logs));
            Assert.That(logs, Does.Contain("ids 1"));
            Assert.That(logs, Does.Contain("cleared true"));
            Assert.IsNull(FFXU.Runtime.Animation.ClipOverrides.For(0x00011040u), "cleared by the id it kept");
            Assert.That(logs, Does.Contain("other 2"), "a new key takes a new id");
        }

        private static class Pipe
        {
            [System.Runtime.InteropServices.DllImport("libc", SetLastError = true)]
            internal static extern int mkfifo(string path, uint mode);
        }

        [Test]
        public void Api6APipeInTheModsFolderIsRefusedNotRead()
        {
            if (Path.DirectorySeparatorChar != '/') Assert.Ignore("named pipes: Linux only here");
            Write("pipe", "local id, err = ffxu.anim.override('c001:0x1040', { asset = 'clips/pipe.clip.json' }) ffxu.log(tostring(id) .. ' ' .. tostring(err))", Toml("pipe", 6));
            Directory.CreateDirectory(Path.Combine(_dir, "pipe", "clips"));
            string fifo = Path.Combine(_dir, "pipe", "clips", "pipe.clip.json");
            Assert.AreEqual(0, Pipe.mkfifo(fifo, 0x1a4), "the pipe was made");
            // the check first: loading with it broken would hold this thread at the open
            Assert.That(File.Exists(fifo), Is.True, "File.Exists says yes to a pipe");
            Assert.That(ModHost.RegularFile(fifo, out _), Is.False, "it is not a regular file");
            Load();
            Assert.That(_services.Logs("pipe")[0], Does.Contain("not a regular file"));
            Assert.That(FFXU.Runtime.Animation.ClipOverrides.Count, Is.EqualTo(0));
        }

        [Test]
        public void Api6RigSocketMotionFieldsAndTheMotionEvent()
        {
            _state.PartyMotion.Add(new ModMotion { Has = true, Slot = 1, Motion = 0x00011040, Frame = 12.5f, Speed = 1f, Done = true });
            Write("look", @"
                local rig = ffxu.anim.rig('c001')
                ffxu.log(rig.kind .. ' ' .. #rig.bones .. ' ' .. rig.bones[1] .. ' ' .. rig.sockets[2])
                local none, err = ffxu.anim.rig('m999') ffxu.log(tostring(none) .. ' ' .. err)
                local s = ffxu.anim.socket(1, 'Hand.R') ffxu.log(s.x .. ' ' .. s.y .. ' ' .. s.z .. ' ' .. s.qw)
                ffxu.log(tostring(ffxu.anim.socket(2, 'Hand.R')))
                ffxu.on('update', function()
                  local p = ffxu.state.party[1]
                  ffxu.log(string.format('%x %.1f %.1f %s %d', p.motion, p.motion_frame, p.motion_speed, tostring(p.motion_done), p.slot))
                end)
                ffxu.on('motion', function(slot, motion, frame) ffxu.log(string.format('motion %d %x %.0f', slot, motion, frame)) end)
                ok = pcall(function() ffxu.anim.rig = nil end) ffxu.log('write ' .. tostring(ok))", Toml("look", 6));
            var host = Load();
            Assert.That(host.Find("look").Running, Is.True, host.Find("look").Error);
            host.Fire(ModEvent.Update);
            host.Fire(ModEvent.Motion, 1, 0x00011093, 0);
            var logs = _services.Logs("look");
            Assert.That(logs[0], Is.EqualTo("person 3 Hips Hand.R"));
            Assert.That(logs[1], Does.StartWith("nil m999 has no rig map"));
            Assert.That(logs[2], Is.EqualTo("1 2 3 1"));
            Assert.That(logs[3], Is.EqualTo("nil"));
            Assert.That(logs[4], Is.EqualTo("write false"), "ffxu.anim is read-only");
            Assert.That(logs, Does.Contain("11040 12.5 1.0 true 1"));
            Assert.That(logs, Does.Contain("motion 1 11093 0"));
        }

        [Test]
        public void Api6MotionFrameMovesWithoutRewritingThePartyTableEachUpdate()
        {
            // bench B172: the frame moves every update; writing it (and its neighbours) into the table each time cost
            // +0.2 KB a frame. Now it is read on demand and the other fields are written only when they change.
            _state.PartyMotion.Add(new ModMotion { Has = true, Slot = 1, Motion = 0x00011040, Frame = 1f, Speed = 1f });
            Write("frames", @"
                n = 0
                ffxu.on('update', function() n = n + 1 end)
                ffxu.on('frame', function()
                  local p = ffxu.state.party[1]
                  if p.motion_frame == nil then ffxu.log('none ' .. tostring(p.motion)) return end
                  ffxu.log(string.format('%.2f %x', p.motion_frame, p.motion))
                end)", Toml("frames", 6));
            var host = Load();
            Assert.That(host.Find("frames").Running, Is.True, host.Find("frames").Error);
            for (int i = 0; i < 50; i++) host.Fire(ModEvent.Update); // warm
            long Run(bool moving)
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 400; i++)
                {
                    if (moving) _state.PartyMotion[0] = new ModMotion { Has = true, Slot = 1, Motion = 0x00011040, Frame = 2f + i * 0.25f, Speed = 1f };
                    host.Fire(ModEvent.Update);
                }
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }
            long still = Run(false), moving = Run(true);
            Assert.That(moving - still, Is.LessThan(400 * 16), $"a moving frame allocates per update: {moving} vs {still} bytes");
            host.Fire(ModEvent.Frame);
            Assert.That(_services.Logs("frames"), Does.Contain("101.75 11040"), "motion_frame reads the current frame");
            // a change of motion still lands, and a member with no drawn character reads nil
            _state.PartyMotion[0] = new ModMotion { Has = true, Slot = 1, Motion = 0x00011093, Frame = 3f, Speed = 1f };
            host.Fire(ModEvent.Frame);
            Assert.That(_services.Logs("frames"), Does.Contain("3.00 11093"));
            _state.PartyMotion[0] = default;
            host.Fire(ModEvent.Frame);
            var logs = _services.Logs("frames");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("none nil"), "no frame and no motion without a drawn character");
        }

        [Test]
        public void ARebuiltNameArrayIsTheSameName()
        {
            var kept = new byte[] { 0x54, 0x69, 0x64, 0x75, 0x73 };
            var rebuilt = new byte[] { 0x54, 0x69, 0x64, 0x75, 0x73 };
            Assert.That(ModRuntime.NameBytesSame(kept, rebuilt), Is.True, "a new array of the same bytes is the same name");
            Assert.That(ReferenceEquals(kept, rebuilt), Is.False);
            rebuilt[0] = 0x59;
            Assert.That(ModRuntime.NameBytesSame(kept, rebuilt), Is.False, "a changed byte is a new name");
            Assert.That(ModRuntime.NameBytesSame(kept, new byte[] { 0x54 }), Is.False);
            Assert.That(ModRuntime.NameBytesSame(null, kept), Is.False);
            Assert.That(ModRuntime.NameBytesSame(Array.Empty<byte>(), Array.Empty<byte>()), Is.True);
        }
    }
}
