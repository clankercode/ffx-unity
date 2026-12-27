// FFXU (lane B524, auto-run-until): EditMode tests for mod API 51 (`ffxu.loop`: the field
// auto-run circle a mod drives, the `loop_changed` event) and the bundled Smarter Autobattle
// "Auto-run Until" field window (lib/autorun.lua): the window in the field while F4 is on, the
// Start/Stop button, the None/Captured-all condition, and a stop when the region is fully captured.
// Lane B553 (auto-run-after-battle) and its review: the pause through a battle and its results page, the
// battle-map tail, the end's reason in the log, the toast and the window, and the rules as pure functions.
// Lane B564 (autorun-item-stop): the condition list's third row (Item count is AutoRunItemStopTests') and
// a condition that holds when Start is pressed.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Modding;
using FFXU.Runtime;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Blitz;
using FFXU.Runtime.UI.FieldMenu;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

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
            return host.BundledRunning();
        }

        private void WriteMod(string id, int api, string lua)
        {
            string dir = Path.Combine(_modsDir, id);
            Directory.CreateDirectory(dir);
            File.WriteAllText(Path.Combine(dir, "mod.toml"),
                $"id = \"{id}\"\nname = \"{id}\"\nversion = \"1.0.0\"\napi = {api}\nenabled = true\n");
            File.WriteAllText(Path.Combine(dir, "main.lua"), lua);
        }

        /// <summary>gives the test region 2 fiends (rows 5 and 6, area 2) with <paramref name="c0"/> and <paramref name="c1"/> captures.</summary>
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

        /// <summary>The index of the item with this id, or -1. Only the window's first <see cref="ModWindow.Count"/> items are live: the host
        /// keeps the rest of its pooled list from a larger redraw, and this window shrinks when the condition
        /// leaves Item count (lane B564).</summary>
        private static int FindItem(ModWindow w, string id)
        {
            for (int i = 0; i < w.Count; i++) if (w.Items[i].Id == id) return i;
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
        public void ScriptedSceneEndsLoopAtOnceWithCutsceneWhy()
        {
            _state.Update = 100;
            WriteMod("watcher", 51, @"
ffxu.loop.start()
ffxu.log('paused0:' .. tostring(ffxu.loop.state().paused))
ffxu.on('loop_changed', function(on, why) ffxu.log('ev:' .. tostring(on) .. ':' .. tostring(why)) end)
function sab_test_retry_start()
  local ok, why = ffxu.loop.start()
  ffxu.log('again:' .. tostring(ok) .. ':' .. tostring(why))
end
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.LoopActive, Is.True);
            Assert.That(_services.Logs("watcher")[0], Is.EqualTo("paused0:false"));

            _state.Scripted = true;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False, "a scripted scene (messages up) ends the run at once, not after any grace");
            var logs = _services.Logs("watcher");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("ev:false:cutscene"), string.Join("|", logs));

            var watcher = host.Find("watcher");
            host.CallModForTest(watcher, "sab_test_retry_start", null);
            logs = _services.Logs("watcher");
            Assert.That(logs[logs.Count - 1], Does.Contain("cutscene"), "starting inside a scripted scene is refused as a cutscene");
            Assert.That(host.LoopActive, Is.False);
        }

        [Test]
        public void BattleThenResultsPauseThenResumeNeverEnds()
        {
            // Lane B553 (the owner report, nagi05): after a won battle the results page is up
            // (Scripted) while the game has already handed control back. The run must pause through
            // battle AND results, then resume — never end as a cutscene, and never arm the
            // lost-control grace. Sequence, number facts only: field → battle → results → field, ×3.
            _state.Update = 100;
            WriteMod("watcher", 51, @"
ffxu.loop.start()
ffxu.on('loop_changed', function(on, why) ffxu.log('ev:' .. tostring(on) .. ':' .. tostring(why)) end)
function sab_test_probe()
  local s = ffxu.loop.state()
  ffxu.log('probe:' .. tostring(s.running) .. ':' .. tostring(s.paused))
end
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var watcher = host.Find("watcher");
            Assert.That(host.LoopActive, Is.True);
            for (int cycle = 0; cycle < 3; cycle++)
            {
                _state.Battle = true; _state.Control = false; _state.Scripted = true;
                host.PollLoop();
                Assert.That(host.LoopActive, Is.True, $"cycle {cycle}: a battle pauses the run, it does not end it");
                Assert.That(host.LoopPaused, Is.True, $"cycle {cycle}: the battle pause is reported");

                // The battle is won: the results page is up, control is back, messages still show.
                _state.Battle = false; _state.Control = true; _state.Scripted = true; _state.Results = true;
                host.PollLoop();
                _state.Update += 200; // the results outlast any flicker debounce
                host.PollLoop();
                Assert.That(host.LoopActive, Is.True, $"cycle {cycle}: the results page pauses the run, it must not end it as a cutscene");
                Assert.That(host.LoopPaused, Is.True, $"cycle {cycle}: the results pause is reported");

                _state.Scripted = false; _state.Results = false;
                host.PollLoop();
                Assert.That(host.LoopActive, Is.True, $"cycle {cycle}: the run survives the battle");
                Assert.That(host.LoopPaused, Is.False, $"cycle {cycle}: the run resumes in the field");
                _state.Update += 100;
            }
            host.CallModForTest(watcher, "sab_test_probe", null);
            var logs = _services.Logs("watcher");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("probe:true:false"), string.Join("|", logs));
            Assert.That(logs.Exists(l => l == "ev:false:cutscene"), Is.False, "no cycle ended as a cutscene: " + string.Join("|", logs));
            Assert.That(logs.Exists(l => l == "ev:true:resumed"), Is.True, string.Join("|", logs));
        }

        [Test]
        public void ResultsOpenAloneDoesNotEndAsCutscene()
        {
            // A results page with no battle before it (the run was started, then the page appears —
            // or a capture toast rides the same messages): still a pause, not a cutscene end.
            _state.Update = 100;
            WriteMod("watcher", 51, @"
ffxu.loop.start()
ffxu.on('loop_changed', function(on, why) ffxu.log('ev:' .. tostring(on) .. ':' .. tostring(why)) end)
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            Assert.That(host.LoopActive, Is.True);
            _state.Scripted = true; _state.Results = true;
            host.PollLoop();
            _state.Update += 500;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True, "the results page alone pauses the run");
            Assert.That(host.LoopPaused, Is.True);
            _state.Scripted = false; _state.Results = false;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True);
            Assert.That(host.LoopPaused, Is.False, "the run resumes when the results close");
            var logs = _services.Logs("watcher");
            Assert.That(logs.Exists(l => l.StartsWith("ev:false")), Is.False, string.Join("|", logs));
        }

        [Test]
        public void EndReasonReachesTheModWindowAndToast()
        {
            // Lane B553: when a run does end, the reason is shown — the mod's status line and a toast —
            // never a silent stop. The lost-control grace end is the fixture: the window stays open
            // (a menu end closes it, so it cannot show the reason while the menu is up).
            SeedRegion(0, 0);
            _state.Update = 100;
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.True);

            _state.Control = false;
            host.PollLoop(); // arms the grace
            _state.Update += 2000; // well past the 900-update grace
            _state.HasLeader = true;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False, "the long lost control ends the run");
            var (_, status) = ItemText(w, "ar-status");
            Assert.That(status, Does.Contain("no player control"), "the window names the reason: " + status);
            // Review: the toast is the host's own form (the mod's name, then "auto-run: <why>") and the reason
            // comes out whole. The review's first wording, "auto-run stopped (<why>)", was wider than the pickup
            // feed's row leaves beside a name, and the feed cut the reason itself off: "auto-run stopped (no…".
            Assert.That(_services.Toasts.Exists(t => t.StartsWith("Smarter", StringComparison.Ordinal)
                && t.EndsWith("auto-run: no player control", StringComparison.Ordinal)), Is.True,
                "a toast names the reason too: " + string.Join("|", _services.Toasts));
        }

        [Test]
        public void ShortLostControlJustPausesAndReportsPaused()
        {
            _state.Update = 100;
            WriteMod("watcher", 51, @"
ffxu.loop.start()
ffxu.on('loop_changed', function(on, why) ffxu.log('ev:' .. tostring(on) .. ':' .. tostring(why)) end)
function sab_test_probe()
  local s = ffxu.loop.state()
  ffxu.log('probe:' .. tostring(s.running) .. ':' .. tostring(s.paused))
end
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var watcher = host.Find("watcher");
            Assert.That(host.LoopActive, Is.True);

            _state.Control = false;
            host.PollLoop();
            _state.Update = 200; // 100 updates lost: past the 30-update report debounce, far inside the 900 grace
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True, "a short scripted beat pauses the run instead of ending it");
            Assert.That(host.LoopPaused, Is.True);
            host.CallModForTest(watcher, "sab_test_probe", null);
            var logs = _services.Logs("watcher");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("probe:true:true"), string.Join("|", logs));
            Assert.That(logs.Exists(l => l == "ev:true:paused"), Is.True, string.Join("|", logs));

            _state.Control = true;
            host.PollLoop();
            Assert.That(host.LoopPaused, Is.False);
            host.CallModForTest(watcher, "sab_test_probe", null);
            logs = _services.Logs("watcher");
            Assert.That(logs[logs.Count - 1], Is.EqualTo("probe:true:false"), string.Join("|", logs));
            Assert.That(logs.Exists(l => l == "ev:true:resumed"), Is.True, string.Join("|", logs));
        }

        [Test]
        public void GraceTimestampDoesNotCarryIntoTheNextRun()
        {
            _state.Update = 100;
            WriteMod("watcher", 51, @"
ffxu.loop.start()
function sab_test_restart()
  ffxu.loop.stop()
  local ok, why = ffxu.loop.start()
  ffxu.log('restart:' .. tostring(ok) .. ':' .. tostring(why))
end
");
            var host = CreateHost(includeBundled: false, choice: _ => true);
            var watcher = host.Find("watcher");
            Assert.That(host.LoopActive, Is.True);

            // Arm the lost-control grace, then end the run by menu while it is armed.
            _state.Control = false;
            host.PollLoop();
            _state.Menu = true;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False, "the menu ended the first run");

            // A fresh run later: PollLoop with nothing running must not resurrect the old timestamp,
            // and the new run gets its own full grace.
            _state.Menu = false;
            _state.Control = true;
            _state.Update = 5000;
            host.PollLoop();
            host.CallModForTest(watcher, "sab_test_restart", null);
            Assert.That(host.LoopActive, Is.True);
            _state.Control = false;
            host.PollLoop();
            Assert.That(host.LoopActive, Is.True, "the new run's grace starts now, not at the previous run's loss");
        }

        [Test]
        public void WindowShowsPausedWhileControlIsLost()
        {
            SeedRegion(0, 0);
            _state.Update = 100;
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(w, Is.Not.Null);
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.True);

            _state.Control = false;
            host.PollLoop();
            _state.Update = 200;
            host.PollLoop();
            var (_, status) = ItemText(w, "ar-status");
            Assert.That(status, Does.Contain("Paused"), "the window says Paused, not Running, while steering is off");
            Assert.That(ItemText(w, "ar-toggle").Label, Is.EqualTo("Stop"));

            _state.Control = true;
            host.PollLoop();
            var (_, back) = ItemText(w, "ar-status");
            Assert.That(back, Does.Contain("Running"), "the window says Running again when control returns");
        }

        // ---- the ring/leg planner on a synthetic walk mesh (no game data) ----------------------------------------------

        private static WalkMesh GridMesh(int cols, int rows, float step)
        {
            int vx = cols + 1, vz = rows + 1;
            var verts = new float[vx * vz * 3];
            for (int r = 0; r < vz; r++)
                for (int c = 0; c < vx; c++)
                {
                    int idx = (r * vx + c) * 3;
                    verts[idx] = c * step; verts[idx + 1] = 0f; verts[idx + 2] = r * step;
                }
            var tris = new List<int>();
            var cellA = new int[cols, rows]; var cellB = new int[cols, rows];
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    int v00 = r * vx + c, v10 = r * vx + c + 1, v11 = (r + 1) * vx + c + 1, v01 = (r + 1) * vx + c;
                    cellA[c, r] = tris.Count / 7;
                    tris.Add(v00); tris.Add(v10); tris.Add(v11); tris.Add(-1); tris.Add(-1); tris.Add(-1); tris.Add(0);
                    cellB[c, r] = tris.Count / 7;
                    tris.Add(v00); tris.Add(v11); tris.Add(v01); tris.Add(-1); tris.Add(-1); tris.Add(-1); tris.Add(0);
                }
            var edges = new Dictionary<(int, int), (int Tri, int Edge)>();
            for (int t = 0; t < tris.Count / 7; t++)
                for (int k = 0; k < 3; k++)
                {
                    int a = tris[t * 7 + k], b = tris[t * 7 + (k + 1) % 3];
                    var key = a < b ? (a, b) : (b, a);
                    if (edges.TryGetValue(key, out var other))
                    {
                        tris[t * 7 + 3 + k] = other.Tri;
                        tris[other.Tri * 7 + 3 + other.Edge] = t;
                    }
                    else edges[key] = (t, k);
                }
            return new WalkMesh { Vertices = verts, Triangles = tris.ToArray() };
        }

        private static float DistXZ(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return (float)Math.Sqrt(dx * dx + dz * dz);
        }

        [Test]
        public void PlannerPlansARingOnOpenFloorClearOfExits()
        {
            var nav = new WalkMeshNav(GridMesh(30, 30, 10f));
            var exits = new[] { new MapExit(new Vector3(-50f, 0f, 0f), new Vector3(350f, 0f, 0f), new[] { 1 }) };
            var player = new Vector3(150f, 0f, 150f);
            bool ok = FieldLoopPlanner.TryPlan(nav, exits, player, 60.0, out var ring, out bool isLeg, out float radius, out Vector3 centre);
            Assert.That(ok, Is.True);
            Assert.That(isLeg, Is.False, "open floor takes a ring, not the leg");
            Assert.That(ring.Count, Is.EqualTo(12));
            Assert.That(radius, Is.InRange(59f, 61f));
            var path = new List<Vector3>();
            for (int i = 0; i < ring.Count; i++)
            {
                Assert.That(DistXZ(ring[i], centre), Is.InRange(53f, 67f), $"ring point {i} stays a snapped radius from the centre");
                Assert.That(DistXZ(ring[i], new Vector3(150f, 0f, 0f)), Is.GreaterThanOrEqualTo(25f - 0.01f), $"ring point {i} clear of the exit line");
                Assert.That(nav.FindPath(ring[i], ring[(i + 1) % ring.Count], path), Is.True, $"consecutive ring points {i} join on the mesh");
            }
        }

        [Test]
        public void PlannerFallsBackToALegWhenNoRingFits()
        {
            // A 300x20 corridor: even the smallest ring puts its cardinal points off the mesh, so the leg must serve.
            var nav = new WalkMeshNav(GridMesh(30, 2, 10f));
            var exits = new[] { new MapExit(new Vector3(290f, 0f, -100f), new Vector3(290f, 0f, 130f), new[] { 1 }) };
            var player = new Vector3(150f, 0f, 10f);
            bool ok = FieldLoopPlanner.TryPlan(nav, exits, player, 60.0, out var ring, out bool isLeg, out float radius, out Vector3 centre);
            Assert.That(ok, Is.True, "the corridor still gets a there-and-back leg");
            Assert.That(isLeg, Is.True);
            Assert.That(ring.Count, Is.EqualTo(2));
            Assert.That(radius, Is.InRange(40f, 240f));
            var path = new List<Vector3>();
            Assert.That(nav.FindPath(player, ring[1], path), Is.True, "the leg's far point is reachable on the mesh");
            foreach (var p in path)
                Assert.That(DistXZ(p, new Vector3(290f, 0f, p.z)), Is.GreaterThanOrEqualTo(25f - 0.01f), "the leg path stays clear of the exit line");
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
            Assert.That(w.Items[cond].Rows.Count, Is.EqualTo(3));
            Assert.That(w.Items[cond].Rows[0], Does.Contain("None"));
            Assert.That(w.Items[cond].Rows[1], Does.Contain("Captured all"));
            Assert.That(w.Items[cond].Rows[2], Does.Contain("Item count"), "lane B564: the third condition");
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

        [Test]
        public void BattleMapTailIsNotARoomChange()
        {
            // Lane B553 (live, devsave 64): the battle flag falls a beat BEFORE the field reloads,
            // while the level is still the battle map (/btlmap/...). Room tracking must stay frozen
            // through that tail — the returned-to field compares against the pre-battle room (same
            // room: no change), while a genuinely different field room still reports a change.
            string last = "/map/bika/bika02/";
            int lastMap = 137;
            Assert.That(SceneHold.RoomAdvance("/map/bika/bika02/", 137, ref last, ref lastMap, false, false, false), Is.False,
                "the same field room is not a change");
            Assert.That(SceneHold.RoomAdvance("/btlmap/bika/bika01_a/", 137, ref last, ref lastMap, true, false, false), Is.False,
                "the battle map during the battle is frozen");
            Assert.That(last, Is.EqualTo("/map/bika/bika02/"), "frozen frames never advance the tracked room");
            Assert.That(SceneHold.RoomAdvance("/btlmap/bika/bika01_a/", 137, ref last, ref lastMap, false, false, false), Is.False,
                "the battle-map tail after the flag falls is still frozen (the live bug)");
            Assert.That(SceneHold.RoomAdvance("/map/bika/bika02/", 137, ref last, ref lastMap, false, false, false), Is.False,
                "returning to the pre-battle room is not a room change");
            Assert.That(SceneHold.RoomAdvance("/map/bika/bika03/", 138, ref last, ref lastMap, false, false, false), Is.True,
                "a genuine different field room still ends the run");
        }

        // ---- lane B553 review ------------------------------------------------------------------------------------------

        /// <summary>a snapshot with the game's results screen open (<paramref name="mask"/> its menu bits); made-up values only.</summary>
        private static Snapshot ResultsScreen(BattleEnd end, uint mask = SceneHold.BattleResultsMask)
        {
            var s = new Snapshot();
            s.Menus.BattleEnd = end;
            s.Menus.MainMask = mask;
            return s;
        }

        [Test]
        public void DriverStandsStillOnTheResultsPage()
        {
            // The results page is a battle's tail, so the driver must stand still through it as through the
            // battle. The field facts of a live results page (devsave 64): the battle flag is off, control is
            // back. A driver that steers there reads the Confirm the player presses on a waited-for page as
            // "player took over" and ends the run, and its stick reaches a gear exchange's list. The last
            // argument says the level is a field room.
            Assert.That(SceneHold.LoopMaySteer(true, false, true, false, false, false, 1, true), Is.False,
                "a results page (its windows are messages) is no frame to steer");
            Assert.That(SceneHold.LoopMaySteer(true, false, true, false, false, false, 0, true), Is.False,
                "nor a frame of it without a message window up");
            Assert.That(SceneHold.LoopMaySteer(true, false, false, false, false, false, 1, true), Is.False, "a message: a scripted beat");
            Assert.That(SceneHold.LoopMaySteer(false, false, false, false, false, false, 0, true), Is.False, "no control");
            Assert.That(SceneHold.LoopMaySteer(true, true, false, false, false, false, 0, true), Is.False, "the battle");
            Assert.That(SceneHold.LoopMaySteer(true, false, false, true, false, false, 0, true), Is.False, "paused");
            Assert.That(SceneHold.LoopMaySteer(true, false, false, false, true, false, 0, true), Is.False, "a map change");
            Assert.That(SceneHold.LoopMaySteer(true, false, false, false, false, true, 0, true), Is.False, "a scene load");
            Assert.That(SceneHold.LoopMaySteer(true, false, false, false, false, false, 0, true), Is.True, "the open field");
            Assert.That(SceneHold.LoopMaySteer(true, false, false, false, false, false, 0, false), Is.False,
                "the battle map of the battle's tail (the flag is off, the field is not back yet)");
        }

        [Test]
        public void ResultsRuleCoversEveryBattleTailAndOnlyThose()
        {
            // The one rule every reader shares (SceneHold.BattleResultsOpen): the game's results screen is open and a
            // battle is behind it. By what it carries first (BattleEndView.IsBattleResults, lane B461).
            SceneHold.Clear();
            var won = new BattleEnd { Open = true, State = 0x1a, GilWon = 120 };
            won.Items.Add(new ItemStack { Id = 0x2000, Count = 1 });
            Assert.That(SceneHold.BattleResultsOpen(ResultsScreen(won)), Is.True, "a won battle's results");

            var flee = new BattleEnd { Open = true, State = 0x13 }; // the owner's Calm Lands flee (B402): three rows, nothing won
            for (short c = 0; c < 3; c++) flee.Rows.Add(new BattleEndRow { Character = c, Kind = 2, InParty = true });
            Assert.That(SceneHold.BattleResultsOpen(ResultsScreen(flee)), Is.True, "a flee's results carry the party's rows");

            var chest = new BattleEnd { Open = true, State = 0x20, GearFull = true };
            Assert.That(SceneHold.BattleResultsOpen(ResultsScreen(chest)), Is.False, "a chest's gear exchange: no battle behind it");
            var bitOff = new BattleEnd { Open = true, State = 0x1a, GilWon = 120 };
            Assert.That(SceneHold.BattleResultsOpen(ResultsScreen(bitOff, 0)), Is.False, "the screen's menu bit is off: the game's screen is not up");
            var shut = new BattleEnd { State = 0x1a, GilWon = 120 };
            Assert.That(SceneHold.BattleResultsOpen(ResultsScreen(shut)), Is.False, "the screen is closed");

            // And by the battle behind it: a battle no party member took a turn in, or one that gives nothing at all,
            // carries none of the three (lane B461), and the snapshot has no other word for a chest. The lane's rule
            // read such a page as a menu: a won battle ended the run as "cutscene".
            var nothing = new BattleEnd { Open = true, State = 0x13 };
            uint gap = SceneHold.BattleTailUpdates;
            var battle = new Snapshot { Update = 10 };
            battle.World.Battle = true;
            battle.World.Level = "/btlmap/btl_123/";
            SceneHold.Tick(battle, 0);
            var tail = ResultsScreen(nothing);
            tail.Update = 20;
            tail.World.Level = "/btlmap/btl_123/";
            Assert.That(SceneHold.BattleResultsOpen(tail), Is.True, "a results page that carries nothing is still a battle's tail");

            tail.Update = 20 + gap + 50; // the page is still up, waited for: past the gap from the battle itself
            SceneHold.Tick(tail, 0);
            Assert.That(SceneHold.BattleResultsOpen(tail), Is.True, "a page waited for stays that battle's tail");

            // The memory is bounded: a screen that opens more than the gap after the battle, or the screen, was last
            // seen is judged by what it carries. A chest's exchange then is no battle's results.
            var onField = ResultsScreen(chest);
            onField.Update = tail.Update + gap + 1;
            Assert.That(SceneHold.BattleResultsOpen(onField), Is.False, "a chest's gear exchange on the field, long after");
            SceneHold.Clear();
        }

        [Test]
        public void ModMenuRuleResultsIsNoMenuButTheEscMenuOverItIs()
        {
            Assert.That(SceneHold.ModMenu(false, false, true, true), Is.False, "the results page alone is no menu to mods");
            Assert.That(SceneHold.ModMenu(false, false, true, false), Is.True, "a menu screen of the game's own");
            Assert.That(SceneHold.ModMenu(false, true, true, true), Is.True, "the Esc menu over the results page is a menu");
            Assert.That(SceneHold.ModMenu(true, false, true, true), Is.True, "the PC menu (a pause) over it");
            Assert.That(SceneHold.ModMenu(false, false, false, true), Is.False, "nothing open");
        }

        [Test]
        public void PauseAndResumeAreLoggedWithTheirReason()
        {
            // The brief: "Log each pause/resume/end with its reason". The lane logged the end only, so a run
            // that came back from a battle left no line that said so. One line per pause, per change of what
            // holds the run, and per resume.
            _state.Update = 100;
            WriteMod("watcher", 51, "ffxu.loop.start()");
            var host = CreateHost(includeBundled: false, choice: _ => true);

            LogAssert.Expect(LogType.Log, new Regex(@"^ffx auto-run: paused \(battle\) update=100$"));
            _state.Battle = true; _state.Control = false; _state.Scripted = true;
            host.PollLoop();
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx auto-run: still paused \(results\) update=300$"));
            _state.Battle = false; _state.Results = true;
            _state.Update = 300;
            host.PollLoop();
            host.PollLoop(); // the same hold, the same facts: no third line
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx auto-run: resumed update=400 \(after battle, 300 updates\)$"));
            _state.Results = false; _state.Scripted = false; _state.Control = true;
            _state.Update = 400;
            host.PollLoop();

            LogAssert.Expect(LogType.Log, new Regex(@"^ffx auto-run: paused \(no player control\) update=470$"));
            _state.Control = false;
            _state.Update = 470;
            host.PollLoop(); // arms the grace
            _state.Update = 501;
            host.PollLoop(); // 31 updates lost: past the report debounce; the line names where the loss began
            Assert.That(host.LoopPaused, Is.True);
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx auto-run: resumed update=600 \(after no player control, 130 updates\)$"));
            _state.Control = true;
            _state.Update = 600;
            host.PollLoop();
            Assert.That(host.LoopPaused, Is.False);
        }

        [Test]
        public void EndToastNamesTheModAndIsBuiltOnlyAtTheEnd()
        {
            // The host is every mod's: its toast names the mod whose loop ended ("<mod>: auto-run: <why>"),
            // not one bundled mod's window. And nothing is built while the run runs or pauses.
            SeedRegion(0, 0);
            _state.Update = 100;
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.True);
            host.PollLoop(); // the start's loop_changed lands here; its allocations are not the poll's own

            long running = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 50; i++) { _state.Update++; host.PollLoop(); }
                return AllocCounter.Since(before);
            });
            Assert.That(running, Is.EqualTo(0), "a running loop's poll allocates nothing");
            _state.Battle = true; _state.Control = false; _state.Scripted = true;
            host.PollLoop(); host.PollLoop(); // the pause is told once, on the first
            long paused = Allocations.LeastBytes(() =>
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 50; i++) { _state.Update++; host.PollLoop(); }
                return AllocCounter.Since(before);
            });
            Assert.That(paused, Is.EqualTo(0), "a paused loop's poll allocates nothing");
            Assert.That(_services.Toasts, Is.Empty, "no toast before any end");

            _state.Battle = false; _state.Scripted = false; _state.Menu = true;
            LogAssert.Expect(LogType.Log, new Regex(@"^ffx auto-run: ended \(menu\) for smart-autobattle$"));
            host.PollLoop();
            Assert.That(host.LoopActive, Is.False);
            Assert.That(_services.Toasts, Has.Count.EqualTo(1), string.Join("|", _services.Toasts));
            Assert.That(_services.Toasts[0], Is.EqualTo("Smarter Autobattle: auto-run: menu"),
                "the toast names the mod and the reason, both whole while the row has room: " + _services.Toasts[0]);
        }

        [Test]
        public void EveryEndReasonReachesTheToastWhole()
        {
            // Review: the pickup feed shows a toast on one row (376 px as the host measures it) and cuts what is
            // too wide (ModHost.FitToast: what matters more than who). The review's first host wording,
            // "auto-run stopped (<why>)", was wider than the row leaves beside a mod's name for five of the eight
            // reasons, and the reason was what got cut ("Smarter Autobattle: auto-run stopped (no…"): an end
            // that does not say why. The toast says "auto-run: <why>": every reason but the driver's longest
            // comes out whole, and the mod's name is what gives when the row is short.
            SeedRegion(0, 0);
            _state.Update = 100;
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");

            string ToastOf(Action end)
            {
                _services.Toasts.Clear();
                host.Click(w, FindItem(w, "ar-toggle"));
                Assert.That(host.LoopActive, Is.True, "the run starts");
                end();
                Assert.That(host.LoopActive, Is.False, "the run ends");
                host.PollLoop(); // the loop_changed echo lands, as it does in the game
                Assert.That(_services.Toasts, Has.Count.EqualTo(1), string.Join("|", _services.Toasts));
                return _services.Toasts[0];
            }

            // The driver's ends
            Assert.That(ToastOf(() => host.LoopDriverStopped("player took over")), Does.EndWith("auto-run: player took over"));
            Assert.That(ToastOf(() => host.LoopDriverStopped("stuck")), Is.EqualTo("Smarter Autobattle: auto-run: stuck"));
            Assert.That(ToastOf(() => host.LoopDriverStopped("no safe loop here")), Does.EndWith("auto-run: no safe loop here"));
            // The one reason too wide for the row beside any name: the feed cuts it, marked with its ellipsis.
            // The window's line and the log say it whole.
            string long_ = ToastOf(() => host.LoopDriverStopped("no path around the circle"));
            Assert.That(long_, Does.Contain("auto-run: no path").And.Contain("…"), long_);
            // The host's ends
            Assert.That(ToastOf(() => host.LoopRoomChanged()), Is.EqualTo("Smarter Autobattle: auto-run: room change"));
            string lost = ToastOf(() =>
            {
                _state.Control = false;
                host.PollLoop(); // arms the grace
                _state.Update += 2000; // well past the 900-update grace
                host.PollLoop();
                _state.Control = true;
            });
            Assert.That(lost, Does.EndWith("auto-run: no player control"));
            string scene = ToastOf(() => { _state.Scripted = true; host.PollLoop(); _state.Scripted = false; });
            Assert.That(scene, Is.EqualTo("Smarter Autobattle: auto-run: cutscene"));
            // Last: a menu closes the window, and nothing starts after it.
            Assert.That(ToastOf(() => { _state.Menu = true; host.PollLoop(); }), Is.EqualTo("Smarter Autobattle: auto-run: menu"));
        }

        [Test]
        public void WindowSaysPlainStoppedBeforeAnyRun()
        {
            // The lead's finding (both live stills): the window read "Stopped: room change" before Start was
            // ever pressed. The save's own room_enter at load stopped a run that never was.
            SeedRegion(0, 0);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            Assert.That(ItemText(w, "ar-status").Text, Is.EqualTo("Stopped"));
            host.Fire(ModEvent.RoomEnter, 139.0, "Sanubia Desert East");
            Assert.That(ItemText(w, "ar-status").Text, Is.EqualTo("Stopped"), "a room change with no run on is not news");
            host.Fire(ModEvent.MenuOpen);
            Assert.That(ItemText(w, "ar-status").Text, Is.EqualTo("Stopped"), "nor a menu with no run on");
        }

        [Test]
        public void ModStopsKeepTheirReasonAfterTheHostEcho()
        {
            // The mod stops the loop itself on menu_open, room_enter and its condition, noting why; the
            // host's echo of that stop (loop_changed false, "stopped") then wrote "Stopped: stopped" over it
            // — one frame later in the game, which is why no test saw it.
            SeedRegion(0, 0);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            int toggle = FindItem(w, "ar-toggle");

            host.Click(w, toggle);
            Assert.That(host.LoopActive, Is.True);
            host.Fire(ModEvent.MenuOpen);
            Assert.That(host.LoopActive, Is.False);
            host.PollLoop(); // the echo lands here, as it does in the game
            Assert.That(ItemText(w, "ar-status").Text, Is.EqualTo("Stopped: menu opened"));

            host.Click(w, toggle);
            Assert.That(host.LoopActive, Is.True);
            host.Fire(ModEvent.RoomEnter, 139.0, "Sanubia Desert East");
            Assert.That(host.LoopActive, Is.False);
            host.PollLoop();
            Assert.That(ItemText(w, "ar-status").Text, Is.EqualTo("Stopped: room change"));

            host.Click(w, FindItem(w, "ar-condition"), 2); // Captured all in this region
            host.Click(w, toggle);
            Assert.That(host.LoopActive, Is.True);
            _state.ArenaCaptures[5] = 10;
            _state.ArenaCaptures[6] = 10; // the region's two fiends, both at the max: "captured all"
            _state.ArenaVersion++;
            host.Fire(ModEvent.CapturesChanged);
            Assert.That(host.LoopActive, Is.False);
            host.PollLoop();
            Assert.That(ItemText(w, "ar-status").Text, Does.StartWith("Stopped: Captured all in this region"));

            // The Stop button's own plain stop, and a refused start, read as before
            _state.ArenaCaptures[5] = 0;
            _state.ArenaCaptures[6] = 0;
            _state.ArenaVersion++;
            host.Click(w, toggle);
            Assert.That(host.LoopActive, Is.True);
            host.Click(w, toggle);
            host.PollLoop();
            Assert.That(ItemText(w, "ar-status").Text, Is.EqualTo("Stopped"));
        }

        [Test]
        public void ConditionMetAtStartEndsTheRunAtOnce()
        {
            // Lane B564: Start pressed while the condition already holds ends the run at once, with its
            // line and toast — nothing else will change to end it. Before, the run walked on until the
            // next captures event; for a stock that is already full (AutoRunItemStopTests) it never ended.
            SeedRegion(10, 10);
            var host = CreateHost();
            var m = host.Find("smart-autobattle");
            var w = FindWindow(m, "autorun");
            host.Click(w, FindItem(w, "ar-condition"), 2); // Captured all in this region
            host.Click(w, FindItem(w, "ar-toggle"));
            Assert.That(host.LoopActive, Is.False, "the region is captured: no run starts");
            host.PollLoop(); // the loop_changed echo, as in the game
            Assert.That(ItemText(w, "ar-status").Text, Does.StartWith("Stopped: Captured all in this region"));
            Assert.That(_services.Toasts, Does.Contain("Auto-run Until: captured all in this region"));
            Assert.That(ItemText(w, "ar-toggle").Label, Is.EqualTo("Start"));
        }

        // The SmartAutobattleTests fake, copied: this file's host drives the bundled mod, which uses
        // ffxu.autobattle, and every bundled mod's log lines are recorded here. Not sealed (lane B564):
        // AutoRunItemStopTests derives one with the API 28 bag.
        internal class FakeLoopServices : IModServices, IModAutoBattle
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
            public readonly List<string> Toasts = new List<string>();
            public void Toast(string modId, string text, bool error) { Toasts.Add(text); }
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

        // Lane B588: an idle driver gives back only a stick it set, so another walker's stick reaches the game.
        /// <summary>Lane B588 (the class): the real idle path, not just the rule. The old driver zeroed any stick every
        /// LateUpdate with no loop running, so every self-test walker (the showcase walk, the walk-model clips) travelled
        /// 0 units; this fails on that code. The loop's own stick must still be given back when it ends or the driver goes.</summary>
        [Test]
        public void IdleDriverLateUpdateKeepsAWalkersStickButReleasesItsOwn()
        {
            var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var late = typeof(FieldLoopDriver).GetMethod("LateUpdate", flags);
            var destroy = typeof(FieldLoopDriver).GetMethod("OnDestroy", flags);
            var steered = typeof(FieldLoopDriver).GetField("_steered", flags);
            Assert.IsNotNull(late); Assert.IsNotNull(destroy); Assert.IsNotNull(steered);
            Assert.IsNull(ModRuntime.Instance, "no mod runtime: LateUpdate takes the idle path");
            var go = new GameObject("b588-loop-driver");
            var before = GameInput.SyntheticStick;
            try
            {
                var driver = go.AddComponent<FieldLoopDriver>();
                var walker = new Vector2(0.2f, 1f);
                GameInput.SyntheticStick = walker;
                for (int i = 0; i < 3; i++) late!.Invoke(driver, null);
                Assert.AreEqual(walker, GameInput.SyntheticStick, "an idle driver leaves a self-test walker's stick alone");

                GameInput.SyntheticStick = new Vector2(0.5f, 0.5f);
                steered!.SetValue(driver, true);
                late!.Invoke(driver, null);
                Assert.AreEqual(Vector2.zero, GameInput.SyntheticStick, "the loop ended: its own stick is given back");
                GameInput.SyntheticStick = walker;
                late!.Invoke(driver, null);
                Assert.AreEqual(walker, GameInput.SyntheticStick, "given back once, not every frame");

                GameInput.SyntheticStick = new Vector2(-1f, 0f);
                steered!.SetValue(driver, true);
                destroy!.Invoke(driver, null);
                Assert.AreEqual(Vector2.zero, GameInput.SyntheticStick, "a driver torn down mid-run leaves no stuck stick");
            }
            finally
            {
                GameInput.SyntheticStick = before;
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void IdleDriverLeavesAStickItDidNotSet()
        {
            bool steered = false;
            var walker = new Vector2(0f, 1f);
            Assert.AreEqual(walker, FieldLoopDriver.ReleasedStick(walker, ref steered), "a walker's stick survives");
            Assert.IsFalse(steered);
            steered = true;
            Assert.AreEqual(Vector2.zero, FieldLoopDriver.ReleasedStick(new Vector2(.5f, .5f), ref steered), "its own stick is cleared");
            Assert.IsFalse(steered, "once");
            Assert.AreEqual(walker, FieldLoopDriver.ReleasedStick(walker, ref steered), "then no longer");
        }
    }
}
