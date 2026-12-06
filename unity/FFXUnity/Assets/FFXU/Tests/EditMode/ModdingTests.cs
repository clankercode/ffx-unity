// FFXU (lane B62, lua-mods): the mod loader, its sandbox and API version 1, without the game.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using FFXU.Modding;
using FFXU.Runtime;
using NUnit.Framework;

namespace FFXU.Tests
{
    public sealed class ModdingTests
    {
        /// <summary>Records what the mods asked for, in order.</summary>
        private sealed class Services : IModServices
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
        [TestCase("id = \"m\"\nname = \"x\"\nversion = \"1\"\napi = 2\n", "API 2")]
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
            var clock = Stopwatch.StartNew();
            host.Fire(ModEvent.Update);
            double ms = clock.Elapsed.TotalMilliseconds;
            Assert.That(host.Find("loop").Running, Is.False);
            Assert.That(host.Find("loop").Error, Does.Contain("budget"));
            Assert.That(host.Find("pcall-loop").Running, Is.False, "a pcall doesn't catch the budget");
            Assert.That(host.Find("pcall-loop").Error, Does.Contain("budget"));
            Assert.That(host.Find("zz-fine").Running, Is.True);
            Assert.That(_services.Logs("zz-fine"), Does.Contain("still here"));
            Assert.That(ms, Is.LessThan(2 * ModHost.EventBudgetMs + 50), "both loops stopped near their 4 ms budgets");
        }

        [Test]
        public void ALoadingLoopIsStoppedToo()
        {
            Write("slow", "while true do end");
            var host = Load();
            Assert.That(host.Find("slow").Running, Is.False);
            Assert.That(host.Find("slow").Error, Does.Contain("loading").And.Contain("budget"));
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
        public void NativeCapsStopHugeAllocationsAndPatternDos()
        {
            Write("concat", "local s = string.rep('x', 500000); ffxu.on('update', function() local _ = table.concat({s, s, s}) end)");
            Write("unpack", "ffxu.on('update', function() local _ = table.unpack({}, 1, 200000) end)");
            Write("gsub", "local s = string.rep('a', 200000); ffxu.on('update', function() local _ = string.gsub(s, 'a+', '%0%0%0%0%0%0') end)");
            Write("doubling", "ffxu.on('update', function() local s = 'x'; for i = 1, 25 do s = s .. s end end)");
            Write("pattern", "local s = string.rep('(', 15000); ffxu.on('update', function() string.find(s, '%b()') end)");
            Write("recurse", "ffxu.on('update', function() local function f(n) return f(n + 1) + 1 end; f(1) end)");
            Write("coro", "ffxu.on('update', function() local co = coroutine.create(function() while true do end end); coroutine.resume(co) end)");
            Write("zz-ok", "ffxu.on('update', function() ffxu.log('still alive') end)");
            var host = Load();
            var clock = Stopwatch.StartNew();
            host.Fire(ModEvent.Update);
            double ms = clock.Elapsed.TotalMilliseconds;
            Assert.That(host.Find("concat").Running, Is.False);
            Assert.That(host.Find("concat").Error, Does.Contain("1 MiB"));
            Assert.That(host.Find("unpack").Running, Is.False);
            Assert.That(host.Find("unpack").Error, Does.Contain("unpack"));
            Assert.That(host.Find("gsub").Running, Is.False);
            Assert.That(host.Find("gsub").Error, Does.Contain("1 MiB"));
            Assert.That(host.Find("doubling").Running, Is.False);
            Assert.That(host.Find("doubling").Error, Does.Contain("1 MiB"));
            Assert.That(host.Find("pattern").Running, Is.False);
            Assert.That(host.Find("pattern").Error, Does.Contain("budget"));
            Assert.That(host.Find("recurse").Running, Is.False);
            Assert.That(host.Find("coro").Running, Is.False);
            Assert.That(host.Find("coro").Error, Does.Contain("budget"));
            Assert.That(host.Find("zz-ok").Running, Is.True);
            Assert.That(_services.Logs("zz-ok"), Does.Contain("still alive"));
            Assert.That(ms, Is.LessThan(100), "all native/budget probes cut off quickly without hanging");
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

            var host = Load();
            host.Fire(ModEvent.Update);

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
            Write("b-api2", "", Toml("b-api2", 2));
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
            Assert.That(host.Find("b-api2").Error, Does.Contain("API 2"));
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
            Assert.That(panel.Length, Is.EqualTo(1 + ModHost.PanelLines));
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
    }
}
