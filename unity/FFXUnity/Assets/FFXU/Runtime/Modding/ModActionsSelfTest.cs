// FFXU (lane B290, mod-actions; B415 grant-spheres): live self-check for mod API 12: the Mods page from Esc and from
// F10 with 31 mods, the bundled grant-ap mod refused with "Allow cheat mods" off (and its sections drawn collapsed
// and greyed, expansion refused) and paid with it on at once, sphere groups granting x1/x99 of Warp, Teleport,
// Friend and Blk Magic Spheres with the inventory counts logged (and no label of the mod cut by the host, its rows
// being split by label width), the grant seen on the Triangle status page, and the closed menu's cost.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-mod-actions --devsave=N --mods --assume-focus [--mod-actions-shots=DIR] [--mod-actions-cost=S]</c>:
    /// writes 30 throwaway mods of 10 actions each into the run's own mods folder and the bundled <c>grant-ap</c>
    /// (switched on in the copy) into its own bundled folder, then, in the field:
    /// <list type="bullet">
    /// <item>Esc › Mods (real keys): 31 mods listed, a filter box; 25 rows down scrolls (<c>01-esc-mods</c>,
    /// <c>02-scrolled</c>);</item>
    /// <item>with Settings › Mods › "Allow cheat mods" off the filter offers none of the grant-ap mod's rows, every
    /// section of it being locked (<c>03-filter</c>); the mod's page shows its seven sections collapsed and greyed
    /// with a "Cheats off" badge, and Enter on a header is refused with the reason on the status line
    /// (<c>05b-cheats-off-locked</c>); called straight from its published action, the grant is refused with the
    /// reason and one log line, the AP unchanged; with cheat mods on the grant is paid: Tidus's S.Lv +1, one log
    /// line (<c>05-granted</c>);</item>
    /// <item>F10 › Mods › "Mod actions" opens the same page (<c>06-f10-settings</c>, <c>07-f10-mods</c>);</item>
    /// <item>Triangle › Status on Tidus shows the snapshot's S.Lv (<c>08-status</c>);</item>
    /// <item><c>--mod-actions-cost=S</c>: S seconds each of all 31 mods off, on, off, on, the menu shut: the mods' own
    /// main-thread time and allocations, the frame's main-thread work minus waits, render thread and GPU.</item>
    /// </list>
    /// </summary>
    internal sealed class ModActionsSelfTest : MonoBehaviour
    {
        private const string GrantAp = "grant-ap";
        private const int Mods = 30, ActionsEach = 10;
        private const int StatusId = 4, StatusSection = 6;
        private const int TriangleScan = 0x2f, ConfirmScan = 0x1c, CancelScan = 0x2d, DownScan = 0xd0, R1Scan = 0x20;
        private const double StallSeconds = 6.0;

        private string _folder = "", _bundled = "", _shots = "";
        private int _costSeconds;
        private bool _started, _done;
        private readonly SelfTestInput _input = new SelfTestInput("FFXU virtual mod-actions keyboard");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-mod-actions") && GameSettings.Arg("selftest-mod-actions") == null) return;
            var test = new GameObject("Mod actions check").AddComponent<ModActionsSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            test._folder = Path.Combine(Paths.Data, "selftest-mod-actions-mods");
            test._bundled = Path.Combine(Paths.Data, "selftest-mod-actions-bundled");
            string shots = GameSettings.Arg("mod-actions-shots");
            test._shots = string.IsNullOrEmpty(shots) ? Path.Combine(Paths.Data, "mod-actions-shots")
                : Path.IsPathRooted(shots) ? shots : Path.Combine(Paths.Data, shots);
            test._costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("mod-actions-cost", 0)));
            try { test.Prepare(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the mods folders: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = test._folder;
            ModRuntime.BundledOverride = test._bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-mod-actions-stores");
        }

        /// <summary>The run's own folders, fresh: 30 throwaway mods and a switched-on copy of the bundled grant-ap.</summary>
        private void Prepare()
        {
            foreach (var dir in new[] { _folder, _bundled, Path.Combine(Paths.Data, "selftest-mod-actions-stores") })
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(_shots);
            for (int i = 0; i < Mods; i++)
            {
                string nn = i.ToString("00", CultureInfo.InvariantCulture);
                string dir = Path.Combine(_folder, "test-mod-" + nn);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "mod.toml"),
                    $"id = \"test-mod-{nn}\"\nname = \"Test mod {nn}\"\nversion = \"1.0.0\"\napi = 12\n");
                File.WriteAllText(Path.Combine(dir, "main.lua"),
                    $"for i = 1, {ActionsEach} do\n"
                    + $"  ffxu.menu.action('a' .. i, 'Test action ' .. i, function() ffxu.log('ran ' .. i) end,\n"
                    + $"    'Throwaway action ' .. i .. ' of test mod {nn}')\nend\n");
            }
            string src = Path.Combine(Application.streamingAssetsPath, "mods", GrantAp);
            if (!Directory.Exists(src)) throw new IOException("no bundled mod folder " + src);
            string dst = Path.Combine(_bundled, GrantAp);
            Directory.CreateDirectory(dst);
            foreach (var file in Directory.GetFiles(src))
                if (!file.EndsWith(".meta", StringComparison.Ordinal)) File.Copy(file, Path.Combine(dst, Path.GetFileName(file)));
            string toml = Path.Combine(dst, "mod.toml");
            string text = File.ReadAllText(toml);
            if (!text.Contains("enabled = false")) throw new IOException("the bundled grant-ap's mod.toml lacks 'enabled = false'");
            File.WriteAllText(toml, text.Replace("enabled = false", "enabled = true"));
        }

        private void OnDestroy() => _input.Dispose();

        private void Update()
        {
            if (_started || _done || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 300);
            bool savedAllow = UserSettings.Current.AllowCheatMods;
            UserSettings.Current.AllowCheatMods = false;

            // 1. The field, and the 31 mods' actions published.
            Ui ui = null;
            double since = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "no field control"); yield break; }
                ui = Ui.Instance;
                bool ready = ui != null && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading && s.Menus.MainMask == 0 && !s.Menus.EscMenu
                    && ui.Pause.Warm && ModActions.Groups.Count == Mods + 1;
                if (ready) { if (since < 0) since = now; if (now - since > 1.0) break; }
                else since = -1;
                yield return null;
            }
            var mods = ModRuntime.Instance;
            if (mods == null || mods.Host.Find(GrantAp) is not { Running: true }) { Finish(false, "grant-ap is not running"); yield break; }
            Log($"field ready: map {host.View.Current.World.Map}, {ModActions.Groups.Count} mods with {ModActions.Count} actions, "
                + $"{Screen.width}x{Screen.height}");

            // 2. Esc › Mods with real keys.
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Blocking, 5.0);
            if (!ui.Pause.Blocking) { Finish(false, "Escape did not open the menu"); yield break; }
            for (int i = 0; i < 12 && ui.Pause.Cursor != (int)PauseView.HomeRow.Mods; i++) yield return _input.Tap(Key.UpArrow);
            if (ui.Pause.Cursor != (int)PauseView.HomeRow.Mods) { Finish(false, $"the Mods row is not reachable (cursor {ui.Pause.Cursor})"); yield break; }
            yield return _input.TapAndWait(Key.Enter, () => ui.Pause.Screen == "Mods", 3.0);
            var page = ui.Pause.ModsViewForTest;
            if (ui.Pause.Screen != "Mods") { Finish(false, "Enter on Mods did not open the Mods page: " + ui.Pause.Screen); yield break; }
            // the Mods page lists every mod with actions plus the always-last Logs row (B396):
            // derive the count, so the next always-present row can't stale this check again
            if (page.RowCount != ModActions.Groups.Count + 1 || !page.FilterShown || page.Current != ModActionsView.Level.Mods)
            { Finish(false, $"Mods page: {page.RowCount} rows, filter {page.FilterShown}, level {page.Current}"); yield break; }
            yield return Shot("01-esc-mods");
            if (page.FilterFocused || page.FilterFocusable) { Finish(false, "the filter box holds the keys before it was asked"); yield break; }
            // 15 keyboard downs, then 10 on the pad's D-pad
            for (int i = 0; i < 15; i++) yield return _input.Tap(Key.DownArrow);
            for (int i = 0; i < 10; i++) yield return _input.TapPad(GamepadButton.DpadDown);
            if (page.Cursor != 25) { Finish(false, $"15 key + 10 pad downs left the cursor on {page.Cursor}"); yield break; }
            yield return Shot("02-scrolled");
            // the filter box takes the keys only when asked: Tab and the pad's North hand it the keys, Esc and the
            // pad's East leave it (and only it: the page stays open, the cursor where it was)
            Log($"filter box before Tab: {page.FocusReport()}; window focused {Application.isFocused}");
            yield return _input.TapAndWait(Key.Tab, () => page.FilterFocused, 2.0);
            if (!page.FilterFocused) { Finish(false, "Tab did not put the keys in the filter box: " + page.FocusReport()); yield break; }
            yield return _input.TapAndWait(Key.Escape, () => !page.FilterFocused, 2.0);
            yield return WaitFrames(3);
            if (page.FilterFocused || ui.Pause.Screen != "Mods" || !ui.Pause.Blocking || page.Current != ModActionsView.Level.Mods)
            { Finish(false, $"Esc in the filter box: focused {page.FilterFocused}, screen {ui.Pause.Screen}, level {page.Current}"); yield break; }
            yield return _input.TapPad(GamepadButton.North);
            yield return Wait(() => page.FilterFocused, 2.0);
            if (!page.FilterFocused) { Finish(false, "the pad's North did not put the keys in the filter box: " + page.FocusReport()); yield break; }
            yield return _input.TapPad(GamepadButton.East);
            yield return Wait(() => !page.FilterFocused, 2.0);
            yield return WaitFrames(3);
            if (page.FilterFocused || ui.Pause.Screen != "Mods" || !ui.Pause.Blocking)
            { Finish(false, $"the pad's East in the filter box: focused {page.FilterFocused}, screen {ui.Pause.Screen}"); yield break; }
            Log($"filter box: Tab/North in, Esc/East out; page still open, cursor {page.Cursor}");
            // a rebuild of the whole list (the filter's cost per keystroke)
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) page.SetFilter(i % 2 == 0 ? "test action 7" : "");
            watch.Stop();
            Log($"10 filter rebuilds over {ModActions.Count} actions: {watch.Elapsed.TotalMilliseconds / 10:F3} ms each");

            // 3. While "Allow cheat mods" is off the filter offers none of the grant-ap mod's rows: the page lists
            // nothing of a locked section (the rule B416 landed first). The grant called straight from the published
            // action is still refused by the gate: nothing reaches the game.
            uint total0 = TotalAp(host), ap0 = Ap(host);
            byte level0 = Level(host);
            int logs0 = CountLogs(mods, "cheat grant");
            page.TypeFilter("tidus next");
            yield return null;
            if (page.Current != ModActionsView.Level.Filter || page.RowCount != 0)
            { Finish(false, $"with cheat mods off the filter offers {page.RowCount} of the mod's rows: '{page.RowText(0)}'"); yield break; }
            Log("cheats off: the filter offers none of the mod's rows ('tidus next' finds 0)");
            yield return Shot("03-filter");
            // The action's own word is the reason short (the toast says the same, on one line)
            string refusal = RefusedNextLevel();
            if (refusal != ModHost.CheatsOff)
            { Finish(false, $"with cheat mods off the grant answered '{refusal}', wanted '{ModHost.CheatsOff}'"); yield break; }
            Log("refused: Grant AP & Spheres: Tidus: +1 S.Lv: " + refusal);
            LogToasts(ui);
            if (CountLogs(mods, "cheat grant") != logs0 + 1)
            { Finish(false, $"the refusal wrote {CountLogs(mods, "cheat grant") - logs0} log lines, wanted 1"); yield break; }

            // 3b. Lane B415: with cheats still off, the mod's page draws every section collapsed and greyed, each badge
            // reading "Cheats off", and a press on a header is refused with the reason on the status line.
            page.TypeFilter("");
            yield return null;
            int grantIdx = -1;
            for (int i = 0; i < page.RowCount; i++)
                if (page.RowText(i).Contains("Grant AP")) { grantIdx = i; break; }
            if (grantIdx < 0) { Finish(false, "Grant AP & Spheres mod row not found"); yield break; }
            page.Select(grantIdx, true);
            yield return null;
            if (!page.IsRichActions) { Finish(false, "Grant AP did not open its rich page while cheats are off"); yield break; }
            // Lane B422: row 0 is the status-window checkbox (no cheat: never locked), then the seven headers
            if (page.RowCount != 8)
            { Finish(false, $"the locked page shows {page.RowCount} rows, wanted the status-window checkbox and 7 section headers"); yield break; }
            bool allLocked = true, allCollapsed = true;
            foreach (string id in new[] { "party-ap", "members", "sph-basic", "sph-magic", "sph-key", "sph-stat", "sph-travel" })
                allLocked &= page.IsSectionLocked(id);
            if (page.RowText(0) != "[ ] Show party status window")
            { Finish(false, $"row 0 is not the status-window checkbox: '{page.RowText(0)}'"); yield break; }
            for (int i = 1; i < page.RowCount; i++)
            {
                allCollapsed &= page.RowText(i).Contains("▸");
                allLocked &= Badge(page, i).Contains("Cheats off")
                    && page.RowElementForTest(i).ClassListContains("pc-mod-section-locked");
            }
            if (!allLocked || !allCollapsed)
            { Finish(false, $"the locked page: every section locked+badged {allLocked}, every header collapsed {allCollapsed}"); yield break; }
            page.SetSectionCollapsedForTest("sph-basic", false);
            if (!page.IsSectionCollapsed("sph-basic") || page.RowCount != 8)
            { Finish(false, "expanding a locked section was not refused"); yield break; }
            // a player's press on the first header: refused, the reason once on the status line (the cursor opens on
            // the checkbox row, lane B422: one down to the header)
            ModActions.SetNote("");
            yield return _input.Tap(Key.DownArrow);
            yield return _input.Tap(Key.Enter);
            yield return Wait(() => ModActions.Note.Contains("cheat mods are off"), 3.0);
            const string why = "Grant AP & Spheres: Party AP: cheat mods are off (Settings › Mods › Allow cheat mods)";
            if (ModActions.Note != why || page.RowCount != 8 || !page.IsSectionCollapsed("party-ap"))
            { Finish(false, $"Enter on a locked header: {page.RowCount} rows, note '{ModActions.Note}', wanted '{why}'"); yield break; }
            Log("cheats off: 7 sections collapsed and greyed, badges 'Cheats off'; Enter on a header refused: " + ModActions.Note);
            yield return Shot("05b-cheats-off-locked");

            // 4. Cheats on: the group republishes unlocked and the page is usable at once, without a mod reload.
            UserSettings.Current.AllowCheatMods = true;
            yield return Wait(() => page.RowCount == 9 && !page.IsSectionCollapsed("party-ap"), 5.0);
            if (page.RowCount != 9 || page.IsSectionCollapsed("party-ap"))
            { Finish(false, $"after cheats on: {page.RowCount} rows, party-ap collapsed={page.IsSectionCollapsed("party-ap")}"); yield break; }
            int logs1 = CountLogs(mods, "cheat grant");
            if (logs1 != logs0 + 1) { Finish(false, $"with cheats off {logs1 - logs0} grant lines were written, wanted the one refusal"); yield break; }

            // 4a. Lane B422: the checkbox row (row 0) opens the Party Status window over the menu, seven rows from the
            // game's own party data. It stays open for the grant: 4c reads it again.
            ModWindow StatusWindow()
            {
                foreach (var w in mods.Host.Windows) if (w.Id == "party") return w;
                return null;
            }
            string Cells(ModTableRow r)
            {
                var parts = new List<string>();
                foreach (var c in r.Cells) parts.Add(c.Text);
                return string.Join(" | ", parts);
            }
            page.HoverRowForTest(0); // the cursor on the checkbox row: the one Enter below is the press (Select's confirm would run it twice)
            yield return _input.Tap(Key.Enter);
            yield return Wait(() => StatusWindow() != null || ModActions.Note.Contains("stopped"), 3.0);
            var pwin = StatusWindow();
            if (pwin == null) { Finish(false, "the checkbox did not open the Party Status window: '" + ModActions.Note + "'"); yield break; }
            var ptable = pwin.Items.Count > 0 ? pwin.Items[0].Table : null;
            if (ptable == null || ptable.Count != 7 || ptable[0].Cells.Count != 4)
            { Finish(false, $"the window's grid has {ptable?.Count ?? 0} rows, wanted 7 of 4 cells"); yield break; }
            var rowTexts = new List<string>();
            foreach (var r in ptable) rowTexts.Add(Cells(r));
            Log("party status window: " + string.Join("; ", rowTexts));
            string tidusBefore = Cells(ptable[0]);
            yield return Shot("05a-party-window");

            // Party row is row 2 (the status-window checkbox, the Party AP header, the Party row); button 2 is "+1 S.Lv"
            if (!page.ClickButtonForTest(2, 2)) { Finish(false, "failed to click the party +1 S.Lv button"); yield break; }
            yield return Wait(() => ModActions.Note.Contains("S.Lv") || ModActions.Note.Contains("refused"), 5.0);
            if (!ModActions.Note.Contains("S.Lv")) { Finish(false, "the grant did not answer: '" + ModActions.Note + "'"); yield break; }
            if (CountLogs(mods, "cheat grant") != logs1 + 1) { Finish(false, "the grant did not write exactly one log line"); yield break; }
            Log("granted: " + ModActions.Note);
            LogToasts(ui);
            yield return Shot("05-granted");

            // 4c. Lane B422: the grant's result is in the mod's page's Output box, whole (a toast's row would cut it), and
            // the open window shows the party again by itself (ffxu.party.progress on party_changed): Tidus's row moved.
            if (!page.OutputShown || page.OutputLineCount < 1 || !page.OutputLineText(page.OutputLineCount - 1).Contains("S.Lv"))
            { Finish(false, $"the grant's result is not in the Output box: shown {page.OutputShown}, {page.OutputLineCount} lines"); yield break; }
            Log($"output box: {page.OutputLineCount} line(s); the last: {page.OutputLineText(page.OutputLineCount - 1)}");
            yield return Wait(() => StatusWindow() is { } sw && sw.Items.Count > 0 && Cells(sw.Items[0].Table[0]) != tidusBefore, 5.0);
            pwin = StatusWindow();
            if (pwin == null || Cells(pwin.Items[0].Table[0]) == tidusBefore)
            { Finish(false, $"the window did not follow the grant: Tidus's row still '{tidusBefore}'"); yield break; }
            Log("party status window after the grant: " + Cells(pwin.Items[0].Table[0]) + " (was " + tidusBefore + ")");

            // 4d. Dragged (lane B409's drag, by the call the pointer makes) the window moves and stays inside the screen;
            // closed by its [×] (the host's call the button makes) and opened again from the checkbox, it is where it was
            // left.
            yield return WaitFrames(3);
            if (!mods.DragWindowForTest(GrantAp, "party", -360, 180)) { Finish(false, "the Party Status window did not drag"); yield break; }
            yield return WaitFrames(3);
            float leftX = pwin.DragX, leftY = pwin.DragY;
            Log($"party status window dragged to {leftX:0}, {leftY:0}");
            yield return Shot("05f-party-window-dragged");
            mods.Host.CloseByPlayer(pwin);
            yield return Wait(() => StatusWindow() == null && page.RowText(0) == "[ ] Show party status window", 3.0);
            if (StatusWindow() != null || page.RowText(0) != "[ ] Show party status window")
            { Finish(false, $"the window's [×]: row 0 reads '{page.RowText(0)}'"); yield break; }
            page.HoverRowForTest(0); // the cursor on the checkbox row: the one Enter below is the press (Select's confirm would run it twice)
            yield return _input.Tap(Key.Enter);
            yield return Wait(() => StatusWindow() != null, 3.0);
            yield return WaitFrames(3);
            pwin = StatusWindow();
            if (pwin == null || !pwin.HasDragPos || System.Math.Abs(pwin.DragX - leftX) > 0.5f || System.Math.Abs(pwin.DragY - leftY) > 0.5f)
            { Finish(false, $"reopened at {pwin?.DragX:0}, {pwin?.DragY:0} (it was dragged to {leftX:0}, {leftY:0})"); yield break; }
            if (page.RowText(0) != "[x] Show party status window") { Finish(false, "the checkbox does not read on: '" + page.RowText(0) + "'"); yield break; }
            Log("party status window: closed by its [×] and opened again where it was left; the checkbox reads on");
            yield return Shot("05g-party-window-reopened");
            mods.Host.CloseByPlayer(StatusWindow());
            yield return Wait(() => StatusWindow() == null && page.RowText(0) == "[ ] Show party status window", 3.0);

            // 4b. Sphere groups: expand Basic, Magic & Skill and Travel; grant ×1 and ×99 of Warp, Teleport, Friend
            // and Blk Magic Spheres with the inventory counts logged before and after each grant.
            page.SetSectionCollapsedForTest("sph-basic", false);
            page.SetSectionCollapsedForTest("sph-magic", false);
            page.SetSectionCollapsedForTest("sph-travel", false);
            yield return WaitFrames(3);
            System.Func<string, int> findRow = text =>
            {
                for (int i = 0; i < page.RowCount; i++)
                    if (page.RowText(i).Contains(text)) return i;
                return -1;
            };
            if (findRow("Warp") < 0 || findRow("Blk Magic") < 0)
            { Finish(false, $"expanded sphere rows missing: {page.RowCount} rows"); yield break; }
            // the review's rule, live in this game's language: the host cuts a label that is too long, and the mod's
            // rows are split so it never has to (the native pin holds every other language)
            {
                int labels = 0;
                string cut = null;
                foreach (var g in ModActions.Groups)
                {
                    if (g.ModId != GrantAp) continue;
                    foreach (var a in g.Actions)
                    {
                        labels++;
                        if (a.Label.EndsWith("…", StringComparison.Ordinal)) cut = $"{a.Id}: '{a.Label}'";
                        foreach (var b in a.Buttons)
                        {
                            labels++;
                            if (b.Label.EndsWith("…", StringComparison.Ordinal) && cut == null) cut = $"{a.Id}/{b.Id}: '{b.Label}'";
                        }
                    }
                }
                if (cut != null) { Finish(false, "a label of the grant-ap mod is cut by the host: " + cut); yield break; }
                Log($"grant-ap in this game's language: {labels} labels, none cut by the host");
            }
            yield return Shot("05c-cheats-on-spheres");
            yield return GrantSphere(host, page, findRow, "Warp", 0, 0x2063);                       // travel row 2, ×1
            yield return GrantSphere(host, page, findRow, "Warp", 1, 0x2063);                       // travel row 2, ×99
            yield return GrantSphere(host, page, findRow, "Clear · Return · Friend · Teleport", 6, 0x2062); // Teleport ×1
            yield return GrantSphere(host, page, findRow, "Clear · Return · Friend · Teleport", 7, 0x2062); // Teleport ×99
            yield return GrantSphere(host, page, findRow, "Clear · Return · Friend · Teleport", 4, 0x2061); // Friend ×1
            yield return GrantSphere(host, page, findRow, "Clear · Return · Friend · Teleport", 5, 0x2061); // Friend ×99
            yield return GrantSphere(host, page, findRow, "Skill · Wht Magic · Blk Magic · Master", 4, 0x204f); // Blk ×1
            yield return GrantSphere(host, page, findRow, "Skill · Wht Magic · Blk Magic · Master", 5, 0x204f); // Blk ×99
            Log("inventory now: Warp " + ItemCount(host, 0x2063) + ", Teleport " + ItemCount(host, 0x2062)
                + ", Friend " + ItemCount(host, 0x2061) + ", Blk Magic " + ItemCount(host, 0x204f));
            // The classic "All 4 ×99" still grants Power, Mana, Speed and Ability at once
            int all4 = findRow("All 4 ×99");
            if (all4 < 0 || !page.ClickButtonForTest(all4, 0)) { Finish(false, "failed to click All 4 ×99"); yield break; }
            yield return Wait(() => ModActions.Note.Contains("Power Sphere") || ModActions.Note.Contains("refused"), 5.0);
            if (!ModActions.Note.Contains("Power Sphere"))
            { Finish(false, "the all-4 grant did not answer: '" + ModActions.Note + "'"); yield break; }
            Log("spheres granted: " + ModActions.Note);
            LogToasts(ui);
            yield return Shot("05d-spheres-granted");

            // 5. Close; the snapshot shows both the AP grant and all 4 spheres at 99.
            yield return CloseMenu(ui);
            if (_done) yield break;
            yield return WaitUpdates(host, 4);
            uint total1 = TotalAp(host), ap1 = Ap(host);
            byte level1 = Level(host);
            Log($"Tidus: total AP {total0} -> {total1}, AP {ap0} -> {ap1}, S.Lv {level0} -> {level1}");
            // "AP for the next S.Lv" pays exactly one sphere level (below 99), as the battle results would
            if (total1 <= total0) { Finish(false, $"Tidus's total AP {total0} -> {total1}: nothing paid"); yield break; }
            if (level0 < 99 && level1 != level0 + 1) { Finish(false, $"S.Lv {level0} -> {level1}, not one more"); yield break; }
            foreach (ushort sphereId in new ushort[] { 0x2046, 0x2047, 0x2048, 0x2049 })
            {
                int held = ItemCount(host, sphereId);
                if (held != 99) { Finish(false, $"sphere 0x{sphereId:x4} count is {held}, expected 99"); yield break; }
            }
            Log("inventory verified: Power/Mana/Speed/Ability Spheres all at 99");

            // 6. F10 › Settings › Mods › Mod actions opens the same page; back returns to Settings.
            yield return _input.TapAndWait(Key.F10, () => ui.Pause.Blocking && ui.Pause.Screen == "Options", 5.0);
            if (ui.Pause.Screen != "Options") { Finish(false, "F10 did not open Settings: " + ui.Pause.Screen); yield break; }
            ui.Pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            ui.Pause.Options.FocusAndStepRowForTest(OptionsPanel.ModsPageIndex, "Mod actions", 0);
            yield return WaitFrames(4);
            if (!ui.Pause.Options.TryRowTextForTest(OptionsPanel.ModsPageIndex, "Allow cheat mods", out string allow) || !allow.Contains("On") || allow.Contains("Off"))
            { Finish(false, "Settings › Mods has no 'Allow cheat mods' row reading On: " + allow); yield break; }
            yield return Shot("06-f10-settings");
            yield return _input.TapAndWait(Key.Enter, () => ui.Pause.Screen == "Mods", 3.0);
            if (ui.Pause.Screen != "Mods") { Finish(false, "Enter on 'Mod actions' did not open the Mods page: " + ui.Pause.Screen); yield break; }
            if (page.RowCount != ModActions.Groups.Count + 1 || page.Current != ModActionsView.Level.Mods)
            { Finish(false, $"the Mods page from F10: {page.RowCount} rows, level {page.Current}"); yield break; }
            yield return Shot("07-f10-mods");
            yield return _input.TapAndWait(Key.Escape, () => ui.Pause.Screen == "Options", 3.0);
            if (ui.Pause.Screen != "Options" || ui.Pause.SettingsCategory != OptionsPanel.ModsPageIndex)
            { Finish(false, $"back from the Mods page left {ui.Pause.Screen} (category {ui.Pause.SettingsCategory})"); yield break; }
            yield return CloseMenu(ui);
            if (_done) yield break;

            // 7. Triangle › Status on Tidus: the S.Lv the grant left.
            var status = FindPage<StatusPage>(ui);
            if (status == null) { Finish(false, "no Status page"); yield break; }
            yield return OpenMainOption(host, ui, StatusId, "Status", StatusSection);
            if (_done) yield break;
            yield return Wait(() => status.Open && status.State.InputReady, StallSeconds);
            for (int i = 0; i < 8 && status.State.ChrId != 0; i++)
            {
                byte before = status.State.ChrId;
                host.TapUpdates(R1Scan);
                yield return Wait(() => status.State.ChrId != before, 2.0);
            }
            if (status.State.ChrId != 0) { Finish(false, "Status never showed Tidus"); yield break; }
            yield return WaitSeconds(0.4);
            Log($"Status: Tidus S.Lv {status.State.SlvAvailable}, AP to next {status.State.NextSlvRemaining}");
            if (status.State.SlvAvailable != Level(host)) { Finish(false, $"Status shows S.Lv {status.State.SlvAvailable}, the save {Level(host)}"); yield break; }
            yield return Shot("08-status");
            double close = Time.realtimeSinceStartupAsDouble + 10;
            while (((host.View.Current?.Menus.MainMask ?? 0) != 0) && Time.realtimeSinceStartupAsDouble < close)
            {
                host.TapUpdates(CancelScan);
                yield return WaitUpdates(host, 8);
            }

            // 8. The shut menu's cost with the 31 mods' actions loaded vs. none.
            var lines = new List<string>();
            if (_costSeconds > 0) yield return MeasureCost(mods, _costSeconds, lines);
            if (_done) yield break;
            UserSettings.Current.AllowCheatMods = savedAllow;
            Finish(true, $"Esc + F10 Mods page with {Mods + 1} mods, refusal, grant next S.Lv (S.Lv {level0} -> {level1}), Status S.Lv {level1}"
                + (lines.Count > 0 ? "; cost: " + string.Join(" | ", lines) : ""));
        }

        private static uint TotalAp(GameHost host) => host.View.Current is { } s && s.Save.Members.Count > 0 ? s.Save.Members[0].TotalAp : 0;
        private static uint Ap(GameHost host) => host.View.Current is { } s && s.Save.Members.Count > 0 ? s.Save.Members[0].Ap : 0;
        private static byte Level(GameHost host) => host.View.Current is { } s && s.Save.Members.Count > 0 ? s.Save.Members[0].SphereLevels : (byte)0;
        private static int ItemCount(GameHost host, ushort id)
        {
            if (host.View.Current is not { } s) return 0;
            for (int i = 0; i < s.Save.Items.Count; i++)
                if (s.Save.Items[i].Id == id) return s.Save.Items[i].Count;
            return 0;
        }

        private static int CountLogs(ModRuntime mods, string what)
        {
            int n = 0;
            foreach (var line in mods.Logs) if (line.StartsWith(GrantAp + ": ", StringComparison.Ordinal) && line.Contains(what)) n++;
            return n;
        }

        /// <summary>Lane B415: clicks one ×1/×99 sphere button, logs the inventory count before and after, and checks
        /// the count moved by the asked amount (capped at 99).</summary>
        private IEnumerator GrantSphere(GameHost host, ModActionsView page, System.Func<string, int> findRow,
            string rowText, int button, ushort id)
        {
            int row = findRow(rowText);
            if (row < 0) { Finish(false, $"no row '{rowText}' on the sphere page"); yield break; }
            string name = rowText.Contains("·") ? SphereName(id) : rowText;
            int before = ItemCount(host, id);
            Log($"sphere grant ({rowText} button {button}): {name} count before {before}");
            if (!page.ClickButtonForTest(row, button))
            { Finish(false, $"click '{rowText}' button {button} failed"); yield break; }
            yield return Wait(() => ModActions.Note.Contains(name) || ModActions.Note.Contains("refused"), 5.0);
            if (!ModActions.Note.Contains(name))
            { Finish(false, $"{name} grant did not answer: '{ModActions.Note}'"); yield break; }
            yield return WaitUpdates(host, 2);
            int after = ItemCount(host, id);
            int want = Math.Min(99, before + (button % 2 == 0 ? 1 : 99));
            Log($"sphere grant {name} ×{(button % 2 == 0 ? 1 : 99)}: note '{ModActions.Note}'; count {before} -> {after}");
            if (after != want) { Finish(false, $"{name}: count {before} -> {after}, wanted {want}"); yield break; }
        }

        private static string SphereName(ushort id) => id switch
        {
            0x204f => "Blk Magic Sphere",
            0x2061 => "Friend Sphere",
            0x2062 => "Teleport Sphere",
            0x2063 => "Warp Sphere",
            _ => $"sphere 0x{id:x4}",
        };

        /// <summary>Lane B415: Tidus's "+1 S.Lv" grant, called straight from its published button (with cheat mods off
        /// the page offers none of the locked rows to press): what the gate answered.</summary>
        private static string RefusedNextLevel()
        {
            foreach (var g in ModActions.Groups)
            {
                if (g.ModId != GrantAp) continue;
                foreach (var a in g.Actions)
                {
                    if (a.Id != "member-0" || a.SectionId != "members") continue;
                    foreach (var b in a.Buttons)
                        if (b.Id == "next") return b.Run?.Invoke();
                }
            }
            return "grant-ap published no 'next' button on Tidus's row";
        }

        /// <summary>What the badge of section header row <paramref name="row"/> reads (the count's place).</summary>
        private static string Badge(ModActionsView page, int row)
        {
            // UQueryExtensions.Q is an extension method of UnityEngine.UIElements, which this file does not import
            var e = page.RowElementForTest(row);
            if (e == null) return "";
            var badge = UnityEngine.UIElements.UQueryExtensions.Q<UnityEngine.UIElements.Label>(e,
                className: "pc-mod-section-count");
            return badge != null ? badge.text : "";
        }

        private IEnumerator CloseMenu(Ui ui)
        {
            for (int i = 0; i < 6 && ui.Pause.Blocking; i++) yield return _input.Tap(Key.Escape);
            yield return Wait(() => !ui.Pause.Blocking, 3.0);
            if (ui.Pause.Blocking) Finish(false, "the menu did not close");
            yield return WaitSeconds(0.5);
        }

        private static T FindPage<T>(Ui ui) where T : class, IFieldMenuPage
        {
            var pages = ui.Field.Pages;
            for (int i = 0; i < pages.Count; i++) if (pages[i] is T found) return found;
            return null;
        }

        /// <summary>Triangle, the cursor to <paramref name="optionId"/>, Confirm, until its section bit is up (as
        /// StatusPageSelfTest does).</summary>
        private IEnumerator OpenMainOption(GameHost host, Ui ui, int optionId, string label, int sectionBit)
        {
            host.TapUpdates(TriangleScan);
            yield return Wait(() => ((host.View.Current?.Menus.MainMask ?? 0) & 2u) != 0 && (host.View.Current?.Menus.MainOptionList.Count ?? 0) > 0, StallSeconds);
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            var snap = host.View.Current;
            int target = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
                if (snap.Menus.MainOptionList[i].Id == optionId && snap.Menus.MainOptionList[i].Enabled) { target = i; break; }
            if (target < 0) { Finish(false, $"no enabled Triangle option {label}"); yield break; }
            double start = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var cur = host.View.Current;
                if (cur == null || (cur.Menus.MainMask & 2u) == 0) { Finish(false, "the Triangle menu closed"); yield break; }
                if (cur.Menus.MainCursor == target) break;
                if (Time.realtimeSinceStartupAsDouble - start > StallSeconds) { Finish(false, "the Triangle cursor stalled"); yield break; }
                int scan = ItemsDriver.StepVerticalWrap(cur.Menus.MainCursor, target, cur.Menus.MainOptionList.Count);
                host.TapUpdates(scan == 0 ? DownScan : scan);
                yield return WaitUpdates(host, 6);
            }
            yield return WaitUpdates(host, 6);
            host.TapUpdates(ConfirmScan);
            double open = Time.realtimeSinceStartupAsDouble, last = open;
            while (!_done && ((host.View.Current?.Menus.MainMask ?? 0) & (1u << sectionBit)) == 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - open > StallSeconds * 2) { Finish(false, "timed out opening " + label); yield break; }
                if (now - last > 0.65 && (!ui.Field.PickerOpen || ui.Field.Picker.State.InputReady)) { host.TapUpdates(ConfirmScan); last = now; }
                yield return null;
            }
            yield return WaitSeconds(0.35);
        }

        private IEnumerator MeasureCost(ModRuntime mods, int seconds, List<string> lines)
        {
            var ids = new List<string> { GrantAp };
            for (int i = 0; i < Mods; i++) ids.Add("test-mod-" + i.ToString("00", CultureInfo.InvariantCulture));
            var main = Recorder("CPU Main Thread Frame Time");
            var wait = Recorder("CPU Main Thread Present Wait Time");
            var gfxWait = Recorder("Gfx.WaitForPresentOnGfxThread");
            var render = Recorder("CPU Render Thread Frame Time");
            var gpu = Recorder("GPU Frame Time");
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            try
            {
                foreach (var (name, on) in new[] { ("off-1", false), ("on-1", true), ("off-2", false), ("on-2", true) })
                {
                    foreach (var id in ids) mods.Host.SetEnabled(id, on);
                    double warm = Time.realtimeSinceStartupAsDouble + 1.5;
                    while (Time.realtimeSinceStartupAsDouble < warm) yield return null;
                    int expect = on ? Mods + 1 : 0;
                    if (ModActions.Groups.Count != expect) { Finish(false, $"cost {name}: {ModActions.Groups.Count} mods with actions, not {expect}"); yield break; }
                    var work = new List<double>(4096); var renderMs = new List<double>(4096); var gpuMs = new List<double>(4096);
                    var modMs = new List<double>(4096); var gcBytes = new List<double>(4096); var gap = new List<double>(4096);
                    double end = Time.realtimeSinceStartupAsDouble + seconds;
                    gcLast = AllocCounter.TotalBytes();
                    while (Time.realtimeSinceStartupAsDouble < end)
                    {
                        yield return null;
                        gap.Add(Time.unscaledDeltaTime * 1000.0);
                        double m = Ms(main);
                        if (m > 0) work.Add(Math.Max(0, m - Math.Max(Math.Max(Ms(wait), 0), Math.Max(Ms(gfxWait), 0))));
                        double r = Ms(render); if (r > 0) renderMs.Add(r);
                        double g = Ms(gpu); if (g > 0) gpuMs.Add(g);
                        modMs.Add(mods.LastFrameTicks * 1000.0 / Stopwatch.Frequency);
                        if (gcKnown)
                        {
                            long now = AllocCounter.TotalBytes();
                            if (now >= gcLast) { gcBytes.Add(now - gcLast); gcLast = now; } else gcKnown = false;
                        }
                    }
                    string line = $"{name} ({expect} mods, {ModActions.Count} actions, frames {gap.Count}): mods {Stat(modMs, "ms")}, "
                        + (gcKnown ? $"frame GC alloc {Stat(gcBytes, "B")}" : AllocCounter.NotMeasurable)
                        + $", mainWork {Stat(work, "ms")}, render {Stat(renderMs, "ms")}, gpu {Stat(gpuMs, "ms")}; gap {Stat(gap, "ms")}";
                    lines.Add(line);
                    Log("cost " + line);
                }
            }
            finally
            {
                foreach (var id in ids) mods.Host.SetEnabled(id, true);
                if (main.Valid) main.Dispose();
                if (wait.Valid) wait.Dispose();
                if (gfxWait.Valid) gfxWait.Dispose();
                if (render.Valid) render.Dispose();
                if (gpu.Valid) gpu.Dispose();
            }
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

        private IEnumerator Shot(string name)
        {
            yield return WaitFrames(3);
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            if (File.Exists(file)) File.Delete(file); // an old picture is not this run's
            ScreenCapture.CaptureScreenshot(file);
            yield return WaitFrames(4);
            Log($"picture {name}: {file}");
        }

        private static IEnumerator WaitFrames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static IEnumerator Wait(Func<bool> done, double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (!done() && Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private static void Log(string text) => Debug.Log("ffx selftest mod-actions: " + text);

        /// <summary>Logs every row the pickup feed shows now with its width as the row draws it (a reviewer cannot read
        /// the pictures).</summary>
        private static void LogToasts(Ui ui)
        {
            var rows = new List<string>();
            for (int i = 0; i < ui.Pickups.Count; i++)
                rows.Add($"[{i}] '{ui.Pickups.RowText(i)}' {ui.Pickups.RowTextWidth(i):0.0} px");
            Log($"toast rows now ({ui.Pickups.Count}): " + string.Join(" | ", rows));
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-mod-actions: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1.5f);
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
