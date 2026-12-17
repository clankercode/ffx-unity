// FFXU (lane B524, auto-run-until): EditMode tests for mod API 51 (`ffxu.loop`: the field
// auto-run circle a mod drives, the `loop_changed` event) and the bundled Smarter Autobattle
// "Auto-run Until" field window (lib/autorun.lua): the window in the field while F4 is on, the
// Start/Stop button, the None/Captured-all condition, and a stop when the region is fully captured.
using System;
using System.Collections.Generic;
using System.IO;
using FFXU.Modding;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Blitz;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class AutoRunUntilTests
    {
        private string _root;
        private string _modsDir;
        private string _dataDir;
        private string _storeDir;
        private string _settingsDir;
        private ModState _state;
        private FakeLoopServices _services;

        private static string BundledModRoot =>
            Path.GetFullPath(Path.Combine(Application.streamingAssetsPath, "mods"));

        [SetUp]
        public void SetUp()
        {
            _root = Path.Combine(Path.GetTempPath(), "ffxu-b524-" + Guid.NewGuid().ToString("N"));
            _modsDir = Path.Combine(_root, "mods");
            _dataDir = Path.Combine(_root, "mod-data");
            _storeDir = Path.Combine(_root, "mod-stores");
            _settingsDir = Path.Combine(_root, "mod-settings");
            Directory.CreateDirectory(_modsDir);
            Directory.CreateDirectory(_dataDir);
            Directory.CreateDirectory(_storeDir);
            Directory.CreateDirectory(_settingsDir);
            _state = new ModState
            {
                Map = 138, Battle = false, MapName = "Bikanel", Level = "/map/bika/bika03/",
                AutoBattle = true, Control = true, HasLeader = true,
                LeaderX = 10f, LeaderY = 0f, LeaderZ = 20f,
            };
            _services = new FakeLoopServices();
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }

        private ModHost CreateHost(bool includeBundled = true, Func<string, bool?> choice = null)
        {
            var host = new ModHost(_services, _state, choice ?? (id => id == "smart-autobattle" ? (bool?)true : null), () => 10.0)
            {
                DataFolder = _dataDir,
                StoreFolder = _storeDir,
                SettingsFolder = _settingsDir,
            };
            host.LoadAll(_modsDir, includeBundled ? BundledModRoot : null);
            return host;
        }

        private void WriteMod(string id, int api, string lua)
        {
            string dir = Path.Combine(_modsDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        /// <summary>gives the test region 2 fiends (rows 5 and 6, area 2) with <paramref name="captures"/> captures each.</summary>
        private void SeedRegion(int c0, int c1)
        {
            _state.ArenaRegionKnown = true;
            _state.ArenaRegionArea = 2;
            _state.ArenaKnown = true;
            _state.ArenaRegionRows.Clear();
            _state.ArenaRegionRows.Add(5);
            _state.ArenaRegionRows.Add(6);
            _state.ArenaRegionNames.Clear();
            _state.ArenaRegionNames.Add("Fiend A");
            _state.ArenaRegionNames.Add("Fiend B");
            _state.ArenaRegionVersion++;
            _state.ArenaCaptures[5] = c0;
            _state.ArenaCaptures[6] = c1;
            _state.ArenaVersion++;
        }

        private static ModWindow FindWindow(ModHost.Mod m, string id)
        {
            foreach (var w in m.OpenWindows) if (w.Id == id) return w;
            return null;
        }

        private static int FindItem(ModWindow w, string id)
        {
            for (int i = 0; i < w.Items.Count; i++) if (w.Items[i].Id == id) return i;
            return -1;
        }

        /// <summary>the (label, text) of the window's item with this id, read fresh from its spec.</summary>
        private static (string Label, string Text) ItemText(ModWindow w, string id)
        {
            int i = FindItem(w, id);
            if (i < 0) return (null, null);
            return (w.Items[i].Text, w.Items[i].Value); // ModItem: Text = the label (row/button), Value = the row value
        }

        // ---- API 51 isolation -----------------------------------------------------------------------------------------

        [Test]
        public void Api50ModCannotSeeLoopTableOrEvent()
        {
            WriteMod("old50", 50, @"
ffxu.log(tostring(ffxu.loop))
local ok = pcall(function() ffxu.on('loop_changed', function() end) end)
ffxu.log(tostring(ok))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var m = host.Find("old50");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.Logs("old50");
            Assert.That(logs[0], Is.EqualTo("nil"));
            Assert.That(logs[1], Is.EqualTo("false"));
        }

        // ---- ffxu.loop: start/stop, exclusivity, gates ---------------------------------------------------------------

        private const string LoopProbe = @"
local ok, why = ffxu.loop.start()
ffxu.log('start:' .. tostring(ok) .. ':' .. tostring(why))
local s = ffxu.loop.state()
ffxu.log('state:' .. tostring(s.running))
local ok2, why2 = ffxu.loop.stop()
ffxu.log('stop:' .. tostring(ok2) .. ':' .. tostring(why2))
ffxu.log('state2:' .. tostring(ffxu.loop.state().running))
";

        [Test]
        public void LoopStartStopAndStateRoundTrip()
        {
            WriteMod("looper", 51, LoopProbe);
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var m = host.Find("looper");
            Assert.That(m.Running, Is.True, m.Error);
            var logs = _services.Logs("looper");
            Assert.That(logs[0], Is.EqualTo("start:true:nil"));
            Assert.That(logs[1], Is.EqualTo("state:true"));
            Assert.That(logs[2], Is.EqualTo("stop:true:nil"));
            Assert.That(logs[3], Is.EqualTo("state2:false"));
            Assert.That(host.LoopOwner, Is.Null);
            Assert.That(host.LoopActive, Is.False);
        }

        [Test]
        public void LoopStartRefusedWhileAnotherModRuns()
        {
            WriteMod("a-loop", 51, @"
local ok, why = ffxu.loop.start()
ffxu.log('a:' .. tostring(ok) .. ':' .. tostring(why))
");
            WriteMod("b-loop", 51, @"
local ok, why = ffxu.loop.start()
ffxu.log('b:' .. tostring(ok) .. ':' .. tostring(why))
function sab_test_retry_start()
  local ok, why = ffxu.loop.start()
  ffxu.log('b:' .. tostring(ok) .. ':' .. tostring(why))
end
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(_services.Logs("a-loop")[0], Is.EqualTo("a:true:nil"));
            Assert.That(_services.Logs("b-loop")[0], Does.StartWith("b:false:a-loop"));
            Assert.That(host.LoopOwner, Is.EqualTo("a-loop"));

            host.StopModForTest("a-loop");
            Assert.That(host.LoopOwner, Is.Null, "stopping the owner releases the loop");

            host.CallModForTest(host.Find("b-loop"), "sab_test_retry_start", null);
            Assert.That(_services.Logs("b-loop")[2], Is.EqualTo("b:true:nil"));
        }

        [Test]
        public void LoopStartRadiusClampedAndReportedInState()
        {
            WriteMod("looper", 51, @"
local ok, why = ffxu.loop.start({ radius = 5000 })
ffxu.log('start:' .. tostring(ok) .. ':' .. tostring(why))
ffxu.log('radius:' .. tostring(ffxu.loop.state().radius))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var logs = _services.Logs("looper");
            Assert.That(logs[0], Is.EqualTo("start:true:nil"));
            Assert.That(logs[1], Is.EqualTo($"radius:{ModHost.MaxLoopRadius}"));
        }

        [Test]
        public void LoopStartRefusedInBattleAndWhileMenuOpen()
        {
            _state.Battle = true;
            WriteMod("looper", 51, @"
local ok, why = ffxu.loop.start()
ffxu.log('start:' .. tostring(ok) .. ':' .. tostring(why))
function sab_test_retry_start()
  local ok, why = ffxu.loop.start()
  ffxu.log('start:' .. tostring(ok) .. ':' .. tostring(why))
end
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(_services.Logs("looper")[0], Does.Contain("battle"));
            Assert.That(host.LoopActive, Is.False);

            _state.Battle = false;
            _state.Menu = true;
            host.Find("looper");
            host.CallModForTest(host.Find("looper"), "sab_test_retry_start", null);
            Assert.That(_services.Logs("looper")[2], Does.Contain("menu"));
            Assert.That(host.LoopActive, Is.False);
        }

        [Test]
        public void LoopStartRefusedWithoutPlayerControl()
        {
            _state.Control = false;
            WriteMod("looper", 51, @"
local ok, why = ffxu.loop.start()
ffxu.log('start:' .. tostring(ok) .. ':' .. tostring(why))
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(_services.Logs("looper")[0], Does.Contain("control"));
            Assert.That(host.LoopActive, Is.False);
        }

        [Test]
        public void LoopEventFiresOnTransitionsOnly()
        {
            WriteMod("watcher", 51, @"
ffxu.loop.start()
ffxu.on('loop_changed', function(on, why) ffxu.log('ev:' .. tostring(on) .. ':' .. tostring(why)) end)
ffxu.loop.stop()
ffxu.loop.stop()
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var logs = _services.Logs("watcher");
            Assert.That(logs, Has.Count.EqualTo(2), string.Join("|", logs)); // the ev line, then the host's "loaded" line
            Assert.That(logs[0], Does.Contain("ev:false"));
            Assert.That(logs[0], Does.Contain("stopped"));
        }

        // ---- the bundled mod's field window ---------------------------------------------------------------------------

        [Test]
        public void FieldWindowShowsWhileAutoBattleOnInField()
        {
            SeedRegion(3, 10);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null, "the auto-run window is up in the field with F4 on");
            Assert.That(w.Title, Does.Contain("Auto-run Until"));
            var (_, statusText) = ItemText(w, "ar-status");
            Assert.That(statusText, Does.Contain("Fiend B"), "the second fiend is at 10/10, so the status names the captured fiend");
            var (btnLabel, _) = ItemText(w, "ar-toggle");
            Assert.That(btnLabel, Is.EqualTo("Start"));
            int cond = FindItem(w, "ar-condition");
            Assert.That(cond, Is.GreaterThanOrEqualTo(0), "the condition choice is in the window");
            Assert.That(w.Items[cond].Kind, Is.EqualTo(ModItemKind.List));
            Assert.That(w.Items[cond].Rows.Count, Is.EqualTo(2));
            Assert.That(w.Items[cond].Rows[0], Does.Contain("None"));
            Assert.That(w.Items[cond].Rows[1], Does.Contain("Captured all"));
        }

        [Test]
        public void FieldWindowAbsentInBattleAndWithF4Off()
        {
            SeedRegion(0, 0);
            _state.Battle = true;
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);
            Assert.That(FindWindow(m, "autorun"), Is.Null, "no field window in battle");

            _state.Battle = false;
            _state.AutoBattle = false;
            host.Fire(ModEvent.AutoBattleChanged, false);
            var m2 = host.Find("smart-autobattle");
            Assert.That(FindWindow(m2, "autorun"), Is.Null, "no field window with F4 off");

            _state.AutoBattle = true;
            host.Fire(ModEvent.AutoBattleChanged, true);
            Assert.That(FindWindow(m2, "autorun"), Is.Not.Null, "the window returns when F4 comes back on");
        }

        [Test]
        public void StartButtonRunsAndStopButtonEndsTheLoop()
        {
            SeedRegion(0, 0);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);

            int toggle = FindItem(w, "ar-toggle");
            host.Click(w, toggle);
            Assert.That(host.LoopActive, Is.True, "Start runs the loop");
            Assert.That(host.LoopOwner, Is.EqualTo("smart-autobattle"));
            var (_, statusText) = ItemText(w, "ar-status");
            Assert.That(statusText, Does.Contain("Running"));
            Assert.That(ItemText(w, "ar-toggle").Label, Is.EqualTo("Stop"));

            host.Click(w, toggle);
            Assert.That(host.LoopActive, Is.False, "Stop ends the loop");
            Assert.That(host.LoopOwner, Is.Null);
            var (_, after) = ItemText(w, "ar-status");
            Assert.That(after, Does.Contain("Stopped"));
            Assert.That(ItemText(w, "ar-toggle").Label, Is.EqualTo("Start"));
        }

        [Test]
        public void CapturedAllConditionStopsTheLoop()
        {
            SeedRegion(9, 10);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);

            int cond = FindItem(w, "ar-condition");
            host.Click(w, cond, 2); // Captured all in this region
            host.Click(w, FindItem(w, "ar-toggle")); // Start
            Assert.That(host.LoopActive, Is.True);

            _state.ArenaCaptures[5] = 10; // the last fiend reaches 10
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.LoopActive, Is.False, "the loop stops once the region is fully captured");
            var (_, status) = ItemText(w, "ar-status");
            Assert.That(status, Does.Contain("Captured all"));
            Assert.That(ItemText(w, "ar-toggle").Label, Is.EqualTo("Start"));
        }

        [Test]
        public void F4OffStopsTheLoopAndTheWindow()
        {
            SeedRegion(0, 0);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.True);

            _state.AutoBattle = false;
            host.Fire(ModEvent.AutoBattleChanged, false);
            Assert.That(host.LoopActive, Is.False, "F4 off stops the loop");
            Assert.That(host.LoopOwner, Is.Null);
            Assert.That(FindWindow(m, "autorun"), Is.Null, "F4 off closes the field window");
        }

        [Test]
        public void MenuOpenStopsTheLoop()
        {
            SeedRegion(0, 0);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.True);

            _state.Menu = true;
            host.Fire(ModEvent.MenuOpen);
            Assert.That(host.LoopActive, Is.False, "a menu stops the loop");
            Assert.That(host.LoopOwner, Is.Null);
        }

        [Test]
        public void RoomChangeStopsTheLoop()
        {
            SeedRegion(0, 0);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.True);

            _state.Map = 139;
            host.Fire(ModEvent.RoomEnter, 139.0, "Sanubia Desert East");
            Assert.That(host.LoopActive, Is.False, "a room change stops the loop");
            Assert.That(host.LoopOwner, Is.Null);
        }

        [Test]
        public void LoopWasNotHandlePoppedOnIdleFrames()
        {
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.Handles(ModEvent.Frame), Is.False);
            Assert.That(host.Handles(ModEvent.Update), Is.False);
            Assert.That(host.Handles(ModEvent.LoopChanged), Is.False);
        }

        [Test]
        public void BundledModRegistersNoFrameOrUpdateHandlers()
        {
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            Assert.That(m.Running, Is.True, m.Error);
            // Per-mod, not host-wide: other bundled mods register `update`, and that is fine.
            Assert.That(host.Handles("smart-autobattle", ModEvent.Frame), Is.False, "no frame handler (the 0 B/frame rule)");
            Assert.That(host.Handles("smart-autobattle", ModEvent.Update), Is.False, "no update handler (the 0 B/frame rule)");

            for (int i = 0; i < 5; i++) host.BeginFrame();

            long alloc = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 60; i++) host.BeginFrame();
                return AllocCounter.Since(before);
            });
            Assert.That(alloc, Is.EqualTo(0), "the bundled mod must allocate 0 B/frame when idle");
        }

        // The SmartAutobattleTests fake, copied: this file's host drives the bundled mod, which uses
        // ffxu.autobattle, and every bundled mod's log lines are recorded here.
        private sealed class FakeLoopServices : IModServices, IModAutoBattle
        {
            public int OwnerChanged;
            public void AutoBattleOwnerChanged() { OwnerChanged++; }
            public bool HoldOn;
            public bool SetAutoBattleHold(bool on) { HoldOn = on; return true; }
            public readonly AutoBattleState AbState = new AutoBattleState { InBattle = true, AutoBattle = true };
            public bool OverrideOn;
            public readonly List<(uint Seq, int Actor, int Mode, int Parent, int CmdId, int Target)> Submissions =
                new List<(uint, int, int, int, int, int)>();
            private readonly Dictionary<int, string> _cmdNames = new Dictionary<int, string>();
            private readonly Dictionary<string, List<string>> _logs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            private uint _update;

            public List<string> Logs(string id) => _logs.TryGetValue(id, out var l) ? l : new List<string>();

            public void SetTurn(uint seq, int actor, (AutoBattleCommand cmd, string name)[] cmds,
                bool swapAllowed = false, AutoBattleReserve[] reserve = null, int actorStr = 35, int actorMag = 20)
            {
                AbState.Update = ++_update;
                AbState.TurnSeq = seq;
                AbState.Actor = actor;
                AbState.InBattle = true;
                AbState.AutoBattle = true;
                AbState.OverrideActive = OverrideOn;
                AbState.TurnReady = true;
                AbState.InFlight = false;
                AbState.SwapAllowed = swapAllowed;
                AbState.ActorStr = actorStr;
                AbState.ActorMag = actorMag;
                AbState.CommandCount = cmds.Length;
                for (int i = 0; i < cmds.Length; i++)
                {
                    AbState.Commands[i] = cmds[i].cmd;
                    _cmdNames[cmds[i].cmd.Id] = cmds[i].name;
                }
                AbState.ReserveCount = reserve?.Length ?? 0;
                if (reserve != null)
                    for (int i = 0; i < reserve.Length; i++) AbState.Reserve[i] = reserve[i];
            }

            public AutoBattleState ReadAutoBattleState() => AbState;
            public string ResolveCommandName(int id) => _cmdNames.TryGetValue(id, out var n) ? n : "";
            public bool SetAutoBattleOverride(bool on) { OverrideOn = on; AbState.OverrideActive = on; return true; }
            public bool SubmitAutoBattle(uint turnSeq, int actor, int mode, int parentId, int cmdId, int targetActor)
            {
                if (!OverrideOn || !AbState.TurnReady || AbState.TurnSeq != turnSeq) return false;
                AbState.TurnReady = false;
                AbState.InFlight = true;
                Submissions.Add((turnSeq, actor, mode, parentId, cmdId, targetActor));
                return true;
            }

            public void Log(string modId, string text, bool error)
            {
                if (!_logs.TryGetValue(modId, out var l)) _logs[modId] = l = new List<string>();
                l.Add(text);
            }
            public void Toast(string modId, string text, bool error) { }
            public void SetPanel(string modId, string title, IReadOnlyList<string> lines) { }
            public string RequestSpeed(double speed) => null;
            public string RequestPause(object owner, bool on) => null;
            public string RequestQuickSave() => null;
            public string BindKey(string modId, string modName, string name, string key, string label) => null;
            public void ReleaseKeys(string modId) { }
            public string ReadMonsterJson(int id) => null;
            public string RegisterFileOverride(string modId, string archivePath, string hostPath) => null;
            public bool ClearFileOverride(string modId, string archivePath) => false;
            public void ClearFileOverrides(string modId) { }
            public string ReadKernelJson(string table, int id, out string error) { error = "none"; return null; }
            public string ReadMessage(string document, string key, out string error) { error = "none"; return null; }
            public ModFireState ReadFireState() => default;
            public BlitzState ReadBlitzState() => null;
            public ExtraMenusState ReadExtraMenusState() => null;
            public string SetFireTuning(string modId, float? b, float? w, bool? wf, bool? bf = null, bool? gf = null, string bs = null) => null;
            public void ClearFireTuning(string modId) { }
            public int RegisterClipOverride(string modId, ModClipRequest req, out string error) { error = "none"; return 0; }
            public bool ClearClipOverride(string modId, int id) => false;
            public void ClearClipOverrides(string modId) { }
            public bool ReadRig(string model, out IReadOnlyList<string> bones, out IReadOnlyList<string> sockets, out string kind, out string error)
            { bones = null; sockets = null; kind = null; error = "none"; return false; }
            public bool ReadSocket(int slot, string name, out ModSocket frame, out string error)
            { frame = default; error = "none"; return false; }
        }
    }
}
