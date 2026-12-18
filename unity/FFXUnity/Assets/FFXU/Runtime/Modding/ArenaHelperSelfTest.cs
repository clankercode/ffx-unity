// FFXU (lane B506, arena-helper): live self-check for the bundled arena-helper Lua mod (API 52: lane B537's
// completion rule — a region is done only when every fiend is at the arena's max — and the names of the three
// areas no keeper screen lists).
// <c>--selftest-arena-helper=window|counter --devsave=82 --mods --assume-focus [--arena-shots=DIR]
// [--arena-shot-tag=NAME] [--arena-classic] [--arena-cost=S]</c>: isolates the mod (copied with
// <c>enabled = true</c>), starts on developer save 82 (the save B289's arena checks use), and:
// <list type="bullet">
// <item><c>window</c>: turns "Arena window" on, warps to the Monster Arena (map 307 — the proven
// hop of the <c>--selftest-arena</c> checks) and checks the resizable window: drawn at its
// remembered place, its cards lists filling the room the window leaves under the tabs at every size
// (lane B537: the list's box ends at the panel's content bottom and its cards are whole inside it; the
// list scrolled to its end shows the last area; Species and Creations the same), resized through the
// host (460x420, then 220x120, which clamps to its 200x260 minimum, 200x320 while a card carries an
// "N unknown" line, with three full card rows inside), the Species and Creations tabs switching (each
// Active after its click), every Regions card at once in a window as tall as the screen (lane B537:
// the three census names are among them and no row is cut off), that a fold at a size the player left
// is the title bar alone (it comes back folded from a close and expands to that size; lane B538), and
// the first Regions card opening a fiend list at the minimum with three whole cards kept above it.
// Pictures <c>TAG-window-regions-default</c>, <c>-regions-bottom</c>, <c>-large</c>, <c>-small2</c>,
// <c>-open</c>, <c>-collapsed</c>, <c>-reopened</c>, <c>-expanded</c>, <c>-regions</c>, <c>-species</c>,
// <c>-creations</c>, <c>-region</c>.</item>
// <item><c>counter</c>: turns "Region counter" on and checks the chip against the C# truth at each
// room — hidden where the room lies outside the Area Conquest regions, else drawn with the
// region's game name (keeper screens or room census) and its count by the completion rule
// ("done/total", and " · N unknown" while fiends were never met): at the start room, at Mi'ihen
// Highroad (map 120, a region room), and hidden again at the Monster Arena (map 307, outside the
// regions). Pictures
// <c>TAG-counter-start</c>, <c>-region</c>, <c>-agency</c>, <c>-arena</c>.</item>
// <item><c>--arena-cost=S</c> (either mode, after the first room's checks): S seconds each of the
// mode's setting off, on, off, on — main-thread work minus waits, render thread and GPU (mean,
// p95, p99), the mod's own frame time and allocations, and frame GC bytes. A/B/A/B lines to the log.</item>
// </list>
// Waits tap Confirm through open plain messages (arrival scenes' dialogs) and log where they are
// every 5 s, so a room that holds the player past a scene says so instead of timing out blind.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using Unity.Profiling;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    internal sealed class ArenaHelperSelfTest : MonoBehaviour
    {
        private const string ModId = "arena-helper";
        private const string WindowId = "arena";
        private const string CounterId = "arena-counter";
        // Mi'ihen Highroad rooms that may hold an Area Conquest region, most likely first
        // (mihn05 Oldroad bridge, mihn00, mihn06, mihn04, mihn07). Run 2's lesson: map 120 (mihn07)
        // resolves with NO arena-fiend fields — its read succeeds with an empty union, area 0 — so the
        // counter leg probes these until one reports a real area (2..14) and logs what each read.
        private static readonly int[] RegionProbeMaps = { 116, 95, 59, 115, 120 };
        private const int ArenaMap = 307;   // nagi07 (the Monster Arena; B289's proven warp target)

        private string _mode = "";
        private string _folder = "", _bundled = "", _stores = "", _shots = "", _shotTag = "";
        private int _costSeconds;
        private bool _forceClassic, _started, _finish;
        private int minRows; // card rows that fit at the window's minimum (the window leg's clamp check)
        private readonly SelfTestInput _input = new SelfTestInput();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Arg("selftest-arena-helper") is not { Length: > 0 } mode) return;
            var test = new GameObject("Arena helper check").AddComponent<ArenaHelperSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._mode = mode.Trim().ToLowerInvariant();
            test._folder = Path.Combine(Paths.Data, "selftest-arena-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-arena-bundled");
            test._stores = Path.Combine(Paths.Data, "selftest-arena-stores");
            string shotsArg = GameSettings.Arg("arena-shots");
            test._shots = string.IsNullOrEmpty(shotsArg)
                ? Path.Combine(Paths.Data, "arena-shots")
                : Path.IsPathRooted(shotsArg) ? shotsArg : Path.Combine(Paths.Data, shotsArg);
            test._shotTag = GameSettings.Arg("arena-shot-tag") ?? "";
            test._costSeconds = GameSettings.Int("arena-cost", 0);
            test._forceClassic = GameSettings.HasFlag(Environment.GetCommandLineArgs(), "arena-classic");
            try { test.PrepareFolders(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the arena-helper mod folder: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = test._stores;
        }

        private static void CopyDir(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal))
                    File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
            foreach (var sub in Directory.GetDirectories(src))
                CopyDir(sub, Path.Combine(dst, Path.GetFileName(sub)));
        }

        private void PrepareFolders()
        {
            foreach (var dir in new[] { _folder, _bundled, _stores })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_folder);
            Directory.CreateDirectory(_shots);
            string src = Path.Combine(Application.streamingAssetsPath, "mods", ModId);
            if (!Directory.Exists(src)) throw new IOException($"missing bundled mod folder {src}");
            CopyDir(src, Path.Combine(_bundled, ModId));
            string toml = Path.Combine(_bundled, ModId, "mod.toml");
            string text = File.ReadAllText(toml);
            if (!text.Contains("enabled = false"))
                throw new IOException($"the bundled {ModId}'s mod.toml lacks 'enabled = false'");
            File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
        }

        private void Update()
        {
            if (_started || _finish || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private void OnDestroy() => _input.Dispose();

        private string Tag => string.IsNullOrEmpty(_shotTag) ? _mode : _shotTag;

        private static string Describe(ModRuntime mods)
        {
            var w = mods.Window(ModId, WindowId);
            var c = mods.Window(ModId, CounterId);
            return $"map={GameHost.Instance?.View.Current?.World.Map ?? -1} arenaKnown={mods.State.ArenaKnown} "
                + $"shown={mods.WindowsShown} win={(w == null ? "none" : $"{w.CurrentWidth:F0}x{w.CurrentHeight:F0} at {w.X:F0},{w.Y:F0}")} "
                + $"counter={(mods.DrawnTitle(ModId, CounterId) ?? "hidden")}";
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            for (int i = 0; i < 6; i++) yield return null;
            Debug.Log($"ffx selftest arena-helper: picture {name}: {file}");
        }

        private void Finish(bool pass, string why)
        {
            if (_finish) return;
            _finish = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-arena-helper: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }

        /// <summary>Field control with the room loaded (optionally the map expected after a warp).
        /// Taps Confirm through open plain messages (arrival dialogs) and logs the state every 5 s.</summary>
        private IEnumerator WaitForField(ModRuntime mods, double deadline, int expectedMap)
        {
            double readySince = -1;
            uint lastUpdate = 0;
            double lastUpdateAt = Time.realtimeSinceStartupAsDouble;
            double lastSay = 0, lastTap = 0;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, $"the field with player control never came: {Describe(mods)}"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                var fs = GameHost.Instance?.View.Current;
                if (fs != null)
                {
                    if (fs.Update != lastUpdate) { lastUpdate = fs.Update; lastUpdateAt = now; }
                    else if (now - lastUpdateAt > 5.0) { Finish(false, $"field wait stalled: no game update for 5 s (update {lastUpdate})"); yield break; }
                }
                bool ready = fs != null && fs.World.Map != 0 && !fs.World.MapChange && !fs.World.Battle
                    && fs.World.PlayerControl && !fs.Menus.EscMenu && fs.Messages.Count == 0
                    && (expectedMap < 0 || fs.World.Map == expectedMap);
                if (ready)
                {
                    if (readySince < 0) readySince = now;
                    if (now - readySince > 1.2) yield break;
                }
                else
                {
                    readySince = -1;
                    if (fs != null && SelfTestProgress.HasOpenMessage(fs) && now - lastTap > 0.5)
                    { lastTap = now; StartCoroutine(_input.Tap(UnityEngine.InputSystem.Key.Enter, 0.05)); }
                    if (now - lastSay > 5.0)
                    {
                        lastSay = now;
                        Debug.Log($"ffx selftest arena-helper: waiting for the field (map={fs?.World.Map ?? -1} "
                            + $"control={fs?.World.PlayerControl} msgs={fs?.Messages.Count} battle={fs?.World.Battle} update={lastUpdate})");
                    }
                }
                yield return null;
            }
        }

        /// <summary>Waits for a mod window's drawn title (it appears on a later update after the region event).</summary>
        private IEnumerator WaitForDrawn(ModRuntime mods, string windowId, double deadline)
        {
            double until = Time.realtimeSinceStartupAsDouble + deadline;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                if (mods.DrawnTitle(ModId, windowId) is { Length: > 0 }) yield break;
                yield return null;
            }
            Finish(false, $"{windowId} never drew: {Describe(mods)}");
        }

        /// <summary>Waits until the room's region state has stopped moving (the version quiet for 1 s),
        /// so the chip has had its arena_region_changed event by the time the check reads it.</summary>
        private IEnumerator WaitForRegionSettled(ModRuntime mods)
        {
            int version = -1;
            double changedAt = 0;
            double until = Time.realtimeSinceStartupAsDouble + 15;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                int v = mods.State.ArenaRegionVersion;
                if (v != version) { version = v; changedAt = Time.realtimeSinceStartupAsDouble; }
                else if (Time.realtimeSinceStartupAsDouble - changedAt > 1.0) yield break;
                yield return null;
            }
            Finish(false, $"the region state never settled: {Describe(mods)}");
        }

        /// <summary>The chip must match the C# truth at the current room: hidden where the room lies
        /// outside the Area Conquest regions (or the arena list is unread), else drawn with the
        /// region's game name and its completion-rule count — the same rules counter.lua draws by.</summary>
        private IEnumerator CheckCounter(ModRuntime mods, string where, string picture)
        {
            var st = mods.State;
            int area = st.ArenaRegionArea;
            string truth = st.ArenaKnown && st.ArenaRegionKnown && area >= 2 ? RegionName(st, area) : null;
            string drawn = mods.DrawnTitle(ModId, CounterId);
            if (truth == null && drawn != null)
            { Finish(false, $"the counter drew '{drawn}' {where} where the state has no region: {Describe(mods)}"); yield break; }
            if (truth != null && truth != drawn)
            { Finish(false, $"the counter shows '{drawn}' {where}, the state says '{truth}': {Describe(mods)}"); yield break; }
            if (truth != null)
            {
                // Lane B537: the count under the name is the completion rule's, unknown fiends apart.
                string want = CountText(st.AreaCompletion(area));
                // the chip may have been created this very frame (the room's region was already read when the
                // setting turned on): its rows are laid out on a later tick, so wait for them, briefly
                double rowsBy = Time.realtimeSinceStartupAsDouble + 2;
                while (mods.DrawnRows(ModId, CounterId) is not { Count: > 0 } && Time.realtimeSinceStartupAsDouble < rowsBy)
                    yield return null;
                var texts = mods.DrawnRows(ModId, CounterId);
                string got = texts is { Count: > 0 } ? texts[texts.Count - 1] : null;
                if (got != want)
                { Finish(false, $"the counter's drawn rows are [{string.Join(" | ", texts ?? new List<string>())}] {where}, the completion rule says '{want}': {Describe(mods)}"); yield break; }
            }
            Debug.Log($"ffx selftest arena-helper: counter {where}: {(drawn ?? "hidden")} "
                + $"(area {st.ArenaRegionArea}, region known {st.ArenaRegionKnown}): {Describe(mods)}");
            if (drawn != null)
            {
                var bound = mods.DrawnWorldBound(ModId, CounterId);
                Debug.Log($"ffx selftest arena-helper: counter chip '{drawn}' is {(bound?.width ?? 0f):F0} px wide (sizes to its text)");
            }
            yield return Shot(picture);
        }

        /// <summary>The area's game name, or the mod's structural "Area N" — counter.lua's rule.</summary>
        private static string RegionName(ModState st, int area)
        {
            string? n = area >= 0 && area < st.ArenaAreaNames.Length ? st.ArenaAreaNames[area] : null;
            return string.IsNullOrEmpty(n) ? $"Area {area}" : n;
        }

        /// <summary>The count as counter.lua words it: "done/total", and " · N unknown" while some are.</summary>
        private static string CountText((int Done, int Total, int Unknown) c) =>
            c.Done + "/" + c.Total + (c.Unknown > 0 ? " · " + c.Unknown + " unknown" : "");

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            if (_mode != "window" && _mode != "counter")
            { Finish(false, $"unknown mode '{_mode}' (use window or counter)"); yield break; }
            if (_forceClassic) FFXU.Runtime.Looks.LiveLook.Set(true, "selftest-arena-helper");

            ModRuntime mods = null;
            double modWait = Time.realtimeSinceStartupAsDouble;
            while (mods == null || !mods.On || mods.Host.Find(ModId) == null)
            {
                if (Time.realtimeSinceStartupAsDouble - modWait > 15)
                { Finish(false, $"arena-helper never loaded (loader on: {mods?.On})"); yield break; }
                yield return null;
                mods = ModRuntime.Instance;
            }
            var mod = mods.Host.Find(ModId);
            if (!mod.Running) { Finish(false, "arena-helper failed: " + mod.Error); yield break; }
            Debug.Log("ffx selftest arena-helper: mod loaded and running");

            yield return WaitForField(mods, deadline, -1);
            if (_finish) yield break;
            if (FFXU.Interop.FfxGame.MissingNative is { Length: > 0 } missing) { Finish(false, missing); yield break; }
            int startMap = GameHost.Instance?.View.Current?.World.Map ?? -1;
            Debug.Log($"ffx selftest arena-helper: start field ready (map {startMap}, {Describe(mods)})");

            // The choice is the player's setting: written as Settings › Mods writes it.
            string key = _mode == "window" ? "window" : "counter";
            if (!mods.Host.SetModSettingValue(ModId, key, true))
            { Finish(false, $"arena-helper has no '{key}' setting"); yield break; }
            Debug.Log($"ffx selftest arena-helper: '{key}' set on ({mods.Host.FormatModSetting(ModId, key)})");

            if (_mode == "counter")
            {
                // The chip must match the C# truth at the start room (hidden outside the regions).
                yield return WaitForRegionSettled(mods);
                if (_finish) yield break;
                yield return CheckCounter(mods, "at the start room", Tag + "-counter-start");
                if (_finish) yield break;
                string startState = mods.DrawnTitle(ModId, CounterId) ?? "hidden";

                // Probe the road rooms until one resolves to a real area (2..14): a room whose read
                // succeeds but holds no arena fiends reports area 0 (mihn07 does) and is not a region stop.
                int regionMap = -1;
                var probeLog = new System.Text.StringBuilder();
                foreach (int map in RegionProbeMaps)
                {
                    yield return Warp(mods, host, deadline, map, "a Mi'ihen room");
                    if (_finish) yield break;
                    yield return WaitForRegionSettled(mods);
                    if (_finish) yield break;
                    int area = mods.State.ArenaRegionArea;
                    probeLog.Append($" map {map}=area {area}");
                    if (area < 2) mods.RegionProbe(map); // B506 diagnostic: what the room, the arena list and btl.bin hold here
                    if (area >= 2) { regionMap = map; break; }
                }
                if (regionMap < 0)
                { Finish(false, $"no Mi'ihen room resolves to an area 2..14, what each read:{probeLog}: {Describe(mods)}"); yield break; }
                Debug.Log($"ffx selftest arena-helper: region room is map {regionMap}, what each probe read:{probeLog}");
                yield return CheckCounter(mods, "at the region room", Tag + "-counter-region");
                if (_finish) yield break;
                string atRegion = mods.DrawnTitle(ModId, CounterId) ?? "";
                int regionArea = mods.State.ArenaRegionArea;
                var (done, total, unknown) = mods.State.AreaCompletion(regionArea);
                if (string.Equals(atRegion, startState, StringComparison.Ordinal) && regionArea >= 2)
                { Finish(false, $"the counter's title did not change across the warp ('{atRegion}' both): {Describe(mods)}"); yield break; }

                if (_costSeconds > 0)
                {
                    yield return MeasureCost(mods, Math.Max(2, _costSeconds), CounterId);
                    if (_finish) yield break;
                }

                // The maca01 report (2026-12-17): the indoor agency's read holds no arena fiends
                // at all (no btl.bin field is named maca01), so its region resolves with area 0
                // and the chip must hide there — rule (b) picked: no-encounter indoor rooms show
                // no capture window.
                yield return Warp(mods, host, deadline, 215, "the Lake Macalania agency (maca01)");
                if (_finish) yield break;
                yield return WaitForRegionSettled(mods);
                if (_finish) yield break;
                mods.RegionProbe(215);
                yield return CheckCounter(mods, "at the Lake Macalania agency (map 215 maca01)", Tag + "-counter-agency");
                if (_finish) yield break;

                yield return Warp(mods, host, deadline, ArenaMap, "the Monster Arena");
                if (_finish) yield break;
                yield return WaitForRegionSettled(mods);
                if (_finish) yield break;
                yield return CheckCounter(mods, "at the Monster Arena", Tag + "-counter-arena");
                if (_finish) yield break;
                string arenaState = mods.DrawnTitle(ModId, CounterId) ?? "hidden";
                Finish(true, $"counter '{startState}' at the start (map {startMap}), '{atRegion}' (area {regionArea}, {CountText((done, total, unknown))}) "
                    + $"at the region room (map {regionMap}), hidden at the agency (map 215 maca01), '{arenaState}' at the Monster Arena (map {ArenaMap}) — each matches the state");
                yield break;
            }

            // Window mode: over the Monster Arena (the B289-proven hop; no room region is marked there,
            // so the Regions cards sort plainly and row 1 is the first area's card).
            yield return Warp(mods, host, deadline, ArenaMap, "the Monster Arena");
            if (_finish) yield break;
            yield return WaitForDrawn(mods, WindowId, 15);
            if (_finish) yield break;
            var win = mods.Window(ModId, WindowId);
            if (win == null) { Finish(false, "the window object is gone: " + Describe(mods)); yield break; }
            float w0 = win.CurrentWidth, h0 = win.CurrentHeight, x0 = win.X, y0 = win.Y;
            Debug.Log($"ffx selftest arena-helper: window drawn '{mods.DrawnTitle(ModId, WindowId)}' {w0:F0}x{h0:F0} at {x0:F0},{y0:F0} rows {win.Count}");
            // Lane B537 (the lead's review of the stills): at the default size the Regions list fills the panel under
            // the tabs, and scrolled to its end it shows the last area
            yield return FillLeg(mods, 260, 420, "window-regions-default", "Regions", 6, true);
            if (_finish) yield break;
            yield return BottomLeg(mods);
            if (_finish) yield break;

            if (_costSeconds > 0)
            {
                yield return MeasureCost(mods, Math.Max(2, _costSeconds), WindowId);
                if (_finish) yield break;
            }

            // The host's own resize path (the grip's clamp + save), twice: big, then below the minimum —
            // which must clamp to the window's own minimum and still fit three full card rows.
            yield return Resize(mods, 460, 420);
            if (_finish) yield break;
            yield return Settle(mods);
            yield return Shot(Tag + "-window-large");
            if (_finish) yield break;
            yield return ResizeClamped(mods, 220, 120);
            if (_finish) yield break;

            // Lane B538 (the owner, build 243): a window with a height of its own (the spec's 420, or a size the player
            // dragged it to) kept that height with its body hidden when folded: an empty frame. Folded, it is its title
            // bar alone, it stays so while the mod runs, it comes back folded from a close, and it expands to the size
            // the player left.
            yield return FoldLeg(mods, 380, 520);
            if (_finish) yield break;
            // Lane B537: every region card at once in a window as tall as the screen, the three census names among
            // them; Species and Creations fill the same
            yield return FillLeg(mods, 380, 820, "window-regions", "Regions", 8, true);
            if (_finish) yield break;
            yield return TabsLeg(mods);
            if (_finish) yield break;
            // back at the minimum for the opened fiend list below
            yield return ResizeClamped(mods, 220, 120);
            if (_finish) yield break;

            // Back on Regions (TabsLeg left it there): open the first area's card (row 1, like the EditMode tests). At
            // the minimum too, three whole cards stay above the fiends.
            win = mods.Window(ModId, WindowId);
            if (win == null) { Finish(false, "the window object is gone before the card click: " + Describe(mods)); yield break; }
            mods.Host.ClickCard(win, 1, 1);
            yield return Settle(mods);
            win = mods.Window(ModId, WindowId);
            if (win == null) { Finish(false, "the window object is gone after the card click: " + Describe(mods)); yield break; }
            int fiends = 0;
            for (int i = 0; i < win.Count; i++)
                if (win.Items[i].Id is { Length: >0 } id && id.StartsWith("fiend", StringComparison.Ordinal)) fiends++;
            if (fiends == 0)
            { Finish(false, $"the first region card's fiend list never opened ({win.Count} rows): " + Describe(mods)); yield break; }
            int above = mods.VisibleCardRows(win, 1);
            string minimum = $"{win.CurrentWidth:F0}x{win.CurrentHeight:F0}";
            Debug.Log($"ffx selftest arena-helper: region card opened at {minimum}, {fiends} fiend rows, {above} cards whole above them: {Describe(mods)}");
            yield return Shot(Tag + "-window-region");
            if (_finish) yield break;
            if (above < 3)
            { Finish(false, $"only {above} card rows stay whole above the opened fiend list at the minimum {minimum}: " + Describe(mods)); yield break; }
            var winMin = mods.Window(ModId, WindowId);
            Finish(true, $"window {w0:F0}x{h0:F0} → 460x420 → clamped 220x120 at ({x0:F0},{y0:F0}), "
                + $"{minRows} card rows fit at the minimum {winMin?.MinWidth:F0}x{winMin?.MinHeight:F0}, "
                + $"tabs species+creations active, first region card {fiends} fiend rows at the minimum with {above} whole cards above; "
                + $"{foldNote}; {fillNote}; {bottomNote}; {tabsNote}");
        }

        private string foldNote = "fold not checked";
        private string fillNote = "the lists' fill not checked";
        private string bottomNote = "the list's end not checked";
        private string tabsNote = "the other tabs' lists not checked";

        /// <summary>The areas no keeper screen lists: only the room census names them (lane B537).</summary>
        private static readonly int[] CensusAreas = { 11, 13, 14 };

        /// <summary>A gap in panel units as screen pixels: the panel maps onto the screen with a scale factor (its
        /// visible height in panel units is the screen's height); NaN where neither is drawn.</summary>
        private static float ScreenPx(ModRuntime mods, float panelUnits)
        {
            var vis = mods.DrawnVisibleBound(ModId, WindowId);
            return vis is { } v && v.height > 1f && Screen.height > 0 ? panelUnits * Screen.height / v.height : float.NaN;
        }

        /// <summary>Waits until the window's size has stopped changing, then two frames more: the room a list is given is
        /// read from the layout of the frame before (ModWindows.FitRoomItems).</summary>
        private IEnumerator Settle(ModRuntime mods)
        {
            double until = Time.realtimeSinceStartupAsDouble + 2;
            float last = -1f;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                var win = mods.Window(ModId, WindowId);
                if (win == null || Mathf.Abs(win.CurrentHeight - last) < 0.5f) break;
                last = win.CurrentHeight;
                yield return null;
            }
            yield return null;
            yield return null;
        }

        /// <summary>
        /// Lane B537 (the lead's review of the stills): at a size the player drags the window to, its cards list takes
        /// the room the window leaves under the tabs — the list's box ends at the panel's content bottom (8 screen px
        /// at most short of it) and its cards are counted whole inside that box. A list three cards tall in a tall panel
        /// once read as "13 of 13 cards show": the cards were inside the window, not inside the list. At least
        /// <paramref name="least"/> cards show without scrolling. With <paramref name="census"/>, the three areas only the
        /// room census names are on cards, each under the game's own name. Picture <c>TAG-<paramref name="shot"/></c>.
        /// </summary>
        private IEnumerator FillLeg(ModRuntime mods, float tw, float th, string shot, string tab, int least, bool census)
        {
            if (!mods.ResizeWindowForTest(ModId, WindowId, tw, th))
            { Finish(false, $"ResizeWindowForTest({tw:F0}x{th:F0}) refused: {Describe(mods)}"); yield break; }
            yield return Settle(mods);
            // the picture first: a failed count below leaves the window at that size to measure
            yield return Shot(Tag + "-" + shot);
            if (_finish) yield break;
            var win = mods.Window(ModId, WindowId);
            if (win == null) { Finish(false, $"the window object is gone at {shot}: {Describe(mods)}"); yield break; }
            if (win.Count < 2 || win.Items[1].Kind != ModItemKind.Cards || win.Items[1].Cards.Count == 0)
            { Finish(false, $"the {tab} tab's card list is not the window's second item: {Describe(mods)}"); yield break; }
            var cards = win.Items[1].Cards;
            int shown = mods.VisibleCardRows(win, 1);
            float gap = mods.CardsFillGap(win, 1);
            string size = $"{win.CurrentWidth:F0}x{win.CurrentHeight:F0}";
            string shortBy = $"{gap:F0} panel units ({ScreenPixels(mods, gap)})";
            var lines = new List<string>();
            foreach (var c in cards)
                lines.Add(c.Title + " " + c.Badge + (string.IsNullOrEmpty(c.Sub) ? "" : " · " + c.Sub));
            Debug.Log($"ffx selftest arena-helper: {tab} at {size}: {shown} of {cards.Count} cards whole inside the list, "
                + $"the list ending {shortBy} short of the panel's content bottom: " + string.Join(" | ", lines));
            string note = $"{tab} at {size}: {shown} of {cards.Count} cards whole, the list {shortBy} short of the panel's content bottom";
            if (census)
            {
                string missing = "", named = "";
                var names = mods.State.ArenaAreaNames;
                foreach (int area in CensusAreas)
                {
                    string name = area < names.Length ? names[area] : null;
                    if (string.IsNullOrEmpty(name)) { missing += $" area {area} (its name is not read)"; continue; }
                    bool has = false;
                    foreach (var c in cards) if (c.Title == name) { has = true; break; }
                    if (has) named += (named.Length > 0 ? ", " : "") + name;
                    else missing += $" area {area} ('{name}' has no card)";
                }
                if (missing.Length > 0)
                { Finish(false, $"the census names are not all on the Regions tab —{missing}: {Describe(mods)}"); yield break; }
                note += $", the census names {named} among them";
            }
            if (float.IsNaN(gap) || gap < -1f || ScreenPx(mods, gap) > 8f)
            {
                Finish(false, $"{tab} at {size}: the list ends {shortBy} short of the panel's content bottom (8 px at most): "
                    + Describe(mods));
                yield break;
            }
            if (shown < Math.Min(least, cards.Count))
            {
                Finish(false, $"{tab} at {size}: only {shown} of {cards.Count} cards show whole inside the list ({least} expected): "
                    + Describe(mods));
                yield break;
            }
            fillNote = (fillNote == "the lists' fill not checked" ? "" : fillNote + "; ") + note;
        }

        /// <summary>
        /// Lane B537: the Regions list scrolled to its end (as the wheel scrolls it) stops there and shows its last
        /// card whole — the last area's, under the name the room census gives it (area 14) — then goes back to its top.
        /// Picture <c>TAG-window-regions-bottom</c>.
        /// </summary>
        private IEnumerator BottomLeg(ModRuntime mods)
        {
            var win = mods.Window(ModId, WindowId);
            if (win == null || win.Count < 2 || win.Items[1].Kind != ModItemKind.Cards || win.Items[1].Cards.Count == 0)
            { Finish(false, "the Regions tab's card list is not the window's second item: " + Describe(mods)); yield break; }
            var cards = win.Items[1].Cards;
            string last = cards[cards.Count - 1].Title;
            var names = mods.State.ArenaAreaNames;
            string named = 14 < names.Length ? names[14] : null;
            if (!mods.ScrollCards(win, 1, 1e6f))
            { Finish(false, "the Regions list does not scroll: " + Describe(mods)); yield break; }
            yield return Settle(mods);
            yield return Shot(Tag + "-window-regions-bottom");
            if (_finish) yield break;
            win = mods.Window(ModId, WindowId);
            if (win == null) { Finish(false, "the window object is gone at the list's end: " + Describe(mods)); yield break; }
            float left = mods.CardsScrollRemain(win, 1);
            var titles = mods.VisibleCardTitles(win, 1) ?? new List<string>();
            bool whole = titles.IndexOf(last) >= 0;
            Debug.Log($"ffx selftest arena-helper: the Regions list scrolled to its end at {win.CurrentWidth:F0}x{win.CurrentHeight:F0}: "
                + $"{left:F0} panel units left, showing " + string.Join(" | ", titles));
            if (left > 1f || !whole || last != named)
            {
                Finish(false, $"scrolled to its end the Regions list has {left:F0} panel units left and shows "
                    + $"'{string.Join("', '", titles)}' — its last card is '{last}' (the census names area 14 '{named}'), "
                    + $"{(whole ? "whole" : "cut or gone")}: {Describe(mods)}");
                yield break;
            }
            bottomNote = $"scrolled to its end at {win.CurrentWidth:F0}x{win.CurrentHeight:F0} the Regions list shows '{last}' whole, "
                + $"{left:F0} panel units left";
            if (!mods.ScrollCards(win, 1, -1e6f))
            { Finish(false, "the Regions list does not scroll back: " + Describe(mods)); yield break; }
            yield return null;
        }

        /// <summary>
        /// Lane B537: Species and Creations share the Regions layout. Host clicks on the tabs (like Settings › Mods rows):
        /// each is Active after its click, and its list fills the room at the size the window has — the list's box ends at
        /// the panel's content bottom, its cards whole inside it, eight at least where it has them. Leaves Regions active.
        /// Pictures <c>TAG-window-species</c>, <c>TAG-window-creations</c>.
        /// </summary>
        private IEnumerator TabsLeg(ModRuntime mods)
        {
            var notes = new List<string>();
            foreach (var (tab, at) in new[] { ("species", 1), ("creations", 2) })
            {
                var win = mods.Window(ModId, WindowId);
                if (win == null || win.Count < 1 || win.Items[0].Kind != ModItemKind.Tabs)
                { Finish(false, "the window has no tabs item first: " + Describe(mods)); yield break; }
                mods.Host.ClickTab(win, 0, tab);
                yield return Settle(mods);
                win = mods.Window(ModId, WindowId);
                if (win == null || win.Items[0].Tabs[at].Id != tab || !win.Items[0].Tabs[at].Active)
                { Finish(false, $"the {tab} tab is not active after its click: {Describe(mods)}"); yield break; }
                if (mods.ScreenPoint(win, 0, at, out var point))
                    Debug.Log($"ffx selftest arena-helper: {tab} tab at {point} picked '{mods.PickedAt(point)}'");
                yield return Shot(Tag + "-window-" + tab);
                if (_finish) yield break;
                win = mods.Window(ModId, WindowId);
                if (win == null) { Finish(false, $"the window object is gone on the {tab} tab: {Describe(mods)}"); yield break; }
                if (win.Count < 2 || win.Items[1].Kind != ModItemKind.Cards || win.Items[1].Cards.Count == 0)
                { Finish(false, $"the {tab} tab's card list is not the window's second item: {Describe(mods)}"); yield break; }
                var cards = win.Items[1].Cards;
                int shown = mods.VisibleCardRows(win, 1);
                float gap = mods.CardsFillGap(win, 1);
                string size = $"{win.CurrentWidth:F0}x{win.CurrentHeight:F0}";
                string shortBy = $"{gap:F0} panel units ({ScreenPixels(mods, gap)})";
                Debug.Log($"ffx selftest arena-helper: {tab} at {size}: {shown} of {cards.Count} cards whole inside the list, "
                    + $"the list ending {shortBy} short of the panel's content bottom");
                notes.Add($"{tab} {shown} of {cards.Count} cards whole, the list {shortBy} short of the panel's content bottom");
                if (float.IsNaN(gap) || gap < -1f || ScreenPx(mods, gap) > 8f)
                {
                    Finish(false, $"{tab} at {size}: the list ends {shortBy} short of the panel's content bottom (8 px at most): "
                        + Describe(mods));
                    yield break;
                }
                if (shown < Math.Min(8, cards.Count))
                {
                    Finish(false, $"{tab} at {size}: only {shown} of {cards.Count} cards show whole inside the list: "
                        + Describe(mods));
                    yield break;
                }
            }
            var back = mods.Window(ModId, WindowId);
            if (back != null) mods.Host.ClickTab(back, 0, "regions");
            yield return null;
            tabsNote = $"the other lists fill the same ({string.Join("; ", notes)})";
        }

        /// <summary>
        /// Lane B538 (the owner's report on build 243): at a size the player left (380x520 here), the title's fold is
        /// the title bar alone — no card row shows, the drawn height is a fraction of the open one, and the window does
        /// not move — and it stays so for half a second of frames while the mod runs (nothing re-asserts the height).
        /// The window closed by its setting (what its [×] turns off) and turned on again comes back the bar the player
        /// left; the player's click then expands it to the size and place it had. Pictures <c>TAG-window-open</c>,
        /// <c>-collapsed</c>, <c>-reopened</c>, <c>-expanded</c>.
        /// </summary>
        private IEnumerator FoldLeg(ModRuntime mods, float tw, float th)
        {
            yield return Resize(mods, tw, th);
            if (_finish) yield break;
            var win = mods.Window(ModId, WindowId);
            if (win == null || win.Collapsed)
            { Finish(false, $"the window is not drawn unfolded before the fold: {Describe(mods)}"); yield break; }
            if (mods.DrawnWorldBound(ModId, WindowId) is not { } openBound || openBound.height < 1f)
            { Finish(false, $"the window has no drawn height before the fold: {Describe(mods)}"); yield break; }
            Rect open = openBound;
            yield return Shot(Tag + "-window-open");
            if (_finish) yield break;

            // the player's click on the title, through the host's own path
            mods.Host.ToggleFold(win);
            yield return WaitDrawn(mods, h => h < open.height * 0.25f, 2, "the fold did not make the window its title bar");
            if (_finish) yield break;
            win = mods.Window(ModId, WindowId);
            int rows = mods.VisibleCardRows(win, 1);
            if (rows != 0) { Finish(false, $"{rows} card rows still show on the folded window: {Describe(mods)}"); yield break; }
            if (mods.DrawnFold(ModId, WindowId) != false)
            { Finish(false, "the fold mark does not show the window folded: " + Describe(mods)); yield break; }
            Rect bar = mods.DrawnWorldBound(ModId, WindowId) ?? default;
            if (Mathf.Abs(bar.width - open.width) > 0.5f || Mathf.Abs(bar.xMax - open.xMax) > 0.5f || Mathf.Abs(bar.yMin - open.yMin) > 0.5f)
            { Finish(false, $"the fold moved or resized the window: open {open}, folded {bar}: {Describe(mods)}"); yield break; }
            string px = ScreenPixels(mods, bar.height);
            Debug.Log($"ffx selftest arena-helper: folded at {tw:F0}x{th:F0}: drawn {bar.width:F0}x{bar.height:F0} panel units "
                + $"({px}) of the open {open.width:F0}x{open.height:F0} panel units ({ScreenPixels(mods, open.height)}), 0 card rows, "
                + $"size kept {win.CurrentWidth:F0}x{win.CurrentHeight:F0}");
            // ...and it stays that bar while the game runs on
            double until = Time.realtimeSinceStartupAsDouble + 0.5;
            int frames = 0;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                yield return null;
                if (mods.DrawnWorldBound(ModId, WindowId) is not { } now || Mathf.Abs(now.height - bar.height) > 0.5f)
                { Finish(false, $"the folded window did not stay its title bar (frame {frames}): {Describe(mods)}"); yield break; }
                frames++;
            }
            yield return Shot(Tag + "-window-collapsed");
            if (_finish) yield break;

            // what the [×] does to this window (its setting off), then on again from Settings: the bar the player left
            if (!mods.Host.SetModSettingValue(ModId, "window", false))
            { Finish(false, "the window's setting did not turn off: " + Describe(mods)); yield break; }
            double goneBy = Time.realtimeSinceStartupAsDouble + 2;
            while (mods.DrawnWorldBound(ModId, WindowId) != null)
            {
                if (Time.realtimeSinceStartupAsDouble > goneBy)
                { Finish(false, "the window did not close with its setting: " + Describe(mods)); yield break; }
                yield return null;
            }
            if (!mods.Host.SetModSettingValue(ModId, "window", true))
            { Finish(false, "the window's setting did not turn back on: " + Describe(mods)); yield break; }
            yield return WaitDrawn(mods, h => Mathf.Abs(h - bar.height) <= 0.5f, 5, "opened again, the window did not come back the folded bar");
            if (_finish) yield break;
            win = mods.Window(ModId, WindowId);
            if (win == null || !win.Collapsed) { Finish(false, "opened again, the window is not folded: " + Describe(mods)); yield break; }
            if (mods.VisibleCardRows(win, 1) != 0) { Finish(false, "opened again folded, card rows show: " + Describe(mods)); yield break; }
            Rect again = mods.DrawnWorldBound(ModId, WindowId) ?? default;
            if (Mathf.Abs(again.height - bar.height) > 0.5f || Mathf.Abs(again.xMax - bar.xMax) > 0.5f || Mathf.Abs(again.yMin - bar.yMin) > 0.5f)
            { Finish(false, $"opened again, the bar is not where it was: {bar} then {again}: {Describe(mods)}"); yield break; }
            yield return Shot(Tag + "-window-reopened");
            if (_finish) yield break;

            // the player's click again: the size and the place they left
            mods.Host.ToggleFold(win);
            yield return WaitDrawn(mods, h => Mathf.Abs(h - open.height) <= 0.5f, 2, "expanded, the window is not the height the player left");
            if (_finish) yield break;
            win = mods.Window(ModId, WindowId);
            Rect back = mods.DrawnWorldBound(ModId, WindowId) ?? default;
            if (Mathf.Abs(back.width - open.width) > 0.5f || Mathf.Abs(back.xMax - open.xMax) > 0.5f || Mathf.Abs(back.yMin - open.yMin) > 0.5f)
            { Finish(false, $"expanded, the window is not where it was: open {open}, expanded {back}: {Describe(mods)}"); yield break; }
            int backRows = mods.VisibleCardRows(win, 1);
            if (backRows < 3) { Finish(false, $"expanded, only {backRows} card rows show: {Describe(mods)}"); yield break; }
            foldNote = $"folded at {tw:F0}x{th:F0} to its title bar ({bar.height:F0} panel units, {px}; 0 card rows; {frames} frames), "
                + $"back folded after a close, expanded to {back.width:F0}x{back.height:F0} panel units with {backRows} card rows";
            Debug.Log("ffx selftest arena-helper: " + foldNote);
            yield return Shot(Tag + "-window-expanded");
        }

        /// <summary>Waits for the window's drawn height (panel units) to meet <paramref name="ok"/>, for
        /// <paramref name="seconds"/> at most; then <see cref="Finish"/>(false) names what it drew instead.</summary>
        private IEnumerator WaitDrawn(ModRuntime mods, Func<float, bool> ok, double seconds, string what)
        {
            Rect? last = mods.DrawnWorldBound(ModId, WindowId);
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                if (last is { } got && got.height > 0f && ok(got.height)) yield break;
                yield return null;
                last = mods.DrawnWorldBound(ModId, WindowId);
            }
            if (last is { } done && done.height > 0f && ok(done.height)) yield break;
            Finish(false, $"{what}: drawn {last?.width.ToString("F0", CultureInfo.InvariantCulture) ?? "no"}x"
                + $"{last?.height.ToString("F0", CultureInfo.InvariantCulture) ?? "thing"} panel units: {Describe(mods)}");
        }

        /// <summary>A drawn height in panel units as screen pixels (the panel maps onto the screen with a scale
        /// factor: its visible height in panel units is the screen's height).</summary>
        private string ScreenPixels(ModRuntime mods, float panelUnits)
        {
            var vis = mods.DrawnVisibleBound(ModId, WindowId);
            return vis is { } v && v.height > 1f && Screen.height > 0
                ? (panelUnits * Screen.height / v.height).ToString("F0", CultureInfo.InvariantCulture) + " px"
                : "? px";
        }

        /// <summary>Resizes below the minimum through the host's grip path: the size must land on the
        /// window's own minimum, and three full card rows must fit inside it (the minimum grew to keep
        /// every tab at three rows).</summary>
        private IEnumerator ResizeClamped(ModRuntime mods, float tw, float th)
        {
            if (!mods.ResizeWindowForTest(ModId, WindowId, tw, th))
            { Finish(false, $"ResizeWindowForTest({tw:F0}x{th:F0}) refused: {Describe(mods)}"); yield break; }
            var win = mods.Window(ModId, WindowId);
            double until = Time.realtimeSinceStartupAsDouble + 2;
            while (Time.realtimeSinceStartupAsDouble < until && win != null)
            {
                if (Mathf.Abs(win.CurrentHeight - win.MinHeight) < 0.5f) break;
                yield return null;
            }
            if (win == null) { Finish(false, "the window object is gone during resize: " + Describe(mods)); yield break; }
            if (Mathf.Abs(win.CurrentHeight - win.MinHeight) > 0.5f)
            {
                Finish(false, $"the below-minimum resize landed at {win.CurrentWidth:F0}x{win.CurrentHeight:F0}, "
                    + $"not the {win.MinWidth:F0}x{win.MinHeight:F0} minimum: {Describe(mods)}");
                yield break;
            }
            yield return null; // one frame for the layout to settle
            // the picture first: a run that fails the count below leaves the smallest window to measure
            yield return Shot(Tag + "-window-small2");
            if (_finish) yield break;
            int rows = mods.VisibleCardRows(win, 1);
            if (rows < 3)
            {
                Finish(false, $"only {rows} card rows fit at the minimum {win.CurrentWidth:F0}x{win.CurrentHeight:F0}: "
                    + Describe(mods));
                yield break;
            }
            minRows = rows;
            Debug.Log($"ffx selftest arena-helper: {rows} card rows fit at the minimum {win.CurrentWidth:F0}x{win.CurrentHeight:F0}");
        }

        /// <summary>One host map jump, then field control again on the map it should land on.</summary>
        private IEnumerator Warp(ModRuntime mods, GameHost host, double deadline, int map, string name)
        {
            if (!host.Game.RequestMapJump(map, 0))
            { Finish(false, $"the warp to {name} (map {map}) was refused from map {GameHost.Instance?.View.Current?.World.Map}"); yield break; }
            Debug.Log($"ffx selftest arena-helper: warping to {name} (map {map})");
            yield return WaitForField(mods, deadline, map);
        }

        /// <summary>Resizes through the host's grip path and waits for the size to settle.</summary>
        private IEnumerator Resize(ModRuntime mods, float tw, float th)
        {
            if (!mods.ResizeWindowForTest(ModId, WindowId, tw, th))
            { Finish(false, $"ResizeWindowForTest({tw:F0}x{th:F0}) refused: {Describe(mods)}"); yield break; }
            var win = mods.Window(ModId, WindowId);
            double until = Time.realtimeSinceStartupAsDouble + 2;
            float last = -1;
            while (Time.realtimeSinceStartupAsDouble < until)
            {
                if (win == null) { Finish(false, "the window object is gone during resize: " + Describe(mods)); yield break; }
                if (Mathf.Abs(win.CurrentWidth - last) < 0.5f) break;
                last = win.CurrentWidth;
                yield return null;
            }
            if (Mathf.Abs(win.CurrentWidth - tw) > 10 || Mathf.Abs(win.CurrentHeight - th) > 10)
            { Finish(false, $"resize landed at {win.CurrentWidth:F0}x{win.CurrentHeight:F0}, wanted {tw:F0}x{th:F0}: {Describe(mods)}"); yield break; }
            Debug.Log($"ffx selftest arena-helper: resized to {win.CurrentWidth:F0}x{win.CurrentHeight:F0} at {win.X:F0},{win.Y:F0}");
        }

        private static ProfilerRecorder Recorder(string name)
        {
            try { return ProfilerRecorder.StartNew(ProfilerCategory.Render, name); }
            catch (ArgumentException) { return default; }
        }

        private static double Ms(ProfilerRecorder r) => r.Valid && r.Count > 0 && r.LastValue > 0 ? r.LastValue * 1e-6 : -1;

        private static string Stat(List<double> values, string unit)
        {
            if (values.Count == 0) return "n/a";
            values.Sort();
            double sum = 0;
            foreach (var v in values) sum += v;
            double p95 = values[Math.Min(values.Count - 1, (int)(values.Count * .95))];
            double p99 = values[Math.Min(values.Count - 1, (int)(values.Count * .99))];
            string f = unit == "ms" ? "F3" : "F0";
            return $"mean {(sum / values.Count).ToString(f, CultureInfo.InvariantCulture)} {unit} / p95 {p95.ToString(f, CultureInfo.InvariantCulture)} / p99 {p99.ToString(f, CultureInfo.InvariantCulture)}";
        }

        /// <summary>A/B/A/B of the mode's own setting off/on: its drawn UI is the difference.</summary>
        private IEnumerator MeasureCost(ModRuntime mods, int seconds, string windowId)
        {
            string key = _mode == "window" ? "window" : "counter";
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            try
            {
                // Only the setting goes off and on (the loader and the mod keep running): the difference is this UI's own.
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    mods.Host.SetModSettingValue(ModId, key, on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    string drawn = mods.DrawnTitle(ModId, windowId);
                    if (on && drawn == null) { Finish(false, $"cost {name}: {windowId} not drawn: {Describe(mods)}"); yield break; }
                    if (!on && drawn != null) { Finish(false, $"cost {name}: {windowId} still drawn: {Describe(mods)}"); yield break; }
                    var gap = new List<double>(8192); var work = new List<double>(8192); var renderMs = new List<double>(8192);
                    var gpuMs = new List<double>(8192); var modMs = new List<double>(8192); var modBytes = new List<double>(8192);
                    var gcBytes = new List<double>(8192);
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render);
                        if (r > 0) renderMs.Add(r);
                        double gg = Ms(gpu);
                        if (gg > 0) gpuMs.Add(gg);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                        if (mods.LastFrameBytes >= 0) modBytes.Add(mods.LastFrameBytes);
                        if (gcKnown)
                        {
                            long gcNow = AllocCounter.TotalBytes();
                            if (gcNow >= gcLast) { gcBytes.Add(gcNow - gcLast); gcLast = gcNow; }
                            else gcKnown = false;
                        }
                    }
                    string line = $"{name} (frames {gap.Count}, drawn {drawn ?? "none"}): mods {Stat(modMs, "ms")}, mods alloc {Stat(modBytes, "B")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")} "
                        + $"({Screen.width}x{Screen.height} {SystemInfo.graphicsDeviceType})";
                    Debug.Log("ffx selftest arena-helper: cost " + line);
                }
            }
            finally
            {
                mods.Host.SetModSettingValue(ModId, key, true);
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
                Application.targetFrameRate = 60;
            }
        }
    }
}
