// FFXU (lane B293, menu-lines): live player verification for single-line Triangle menu headers across
// 16:9 / 21:9 / 32:9 (both looks) and live arrow-key walk of Triangle › Overdrive › Set Mode.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Live self-check for lane B293 (<c>--selftest-menu-lines --devsave=N [--menu-lines-shots=DIR]
    /// [--menu-lines-label=TAG] [--menu-lines-overdrive]</c>).
    /// Opens the Sphere Grid (checking live single-line layout of its header, party pills, sphere stock chips and
    /// stats row in both Remastered and Classic looks and capturing screenshots) and, when
    /// <c>--menu-lines-overdrive</c> is passed, opens Triangle › Overdrive › Set Mode, captures both looks, and
    /// performs a live virtual-keyboard arrow-key walk logging every move against FFXU's 17-mode layout.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class MenuLinesSelfTest : MonoBehaviour
    {
        private const int SphereGridOptionId = 3;
        private const int OverdriveOptionId = 15;
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const int R1Scan = 0x20;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private string _label = "run";
        private bool _walkOverdrive;
        private bool _done;
        private int _waitSerial;
        private readonly SelfTestProgress _stall = new("MenuLines");
        private readonly byte[] _sgRecord = new byte[SphereGridPanel.Bytes];
        private readonly SphereGridPanel _sgPanel = new();
        private SelfTestInput? _input;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-menu-lines") || GameSettings.Arg("selftest-menu-lines") != null)
                new GameObject("MenuLines self-check").AddComponent<MenuLinesSelfTest>();
        }

        private void Awake()
        {
            string? raw = GameSettings.Arg("menu-lines-shots");
            _shotsDir = string.IsNullOrEmpty(raw) ? null : (Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw));
            _label = GameSettings.Arg("menu-lines-label") ?? "run";
            _walkOverdrive = GameSettings.Flag("menu-lines-overdrive");
        }

        private void OnDestroy()
        {
            _input?.Dispose();
            _input = null;
        }

        private IEnumerator Start()
        {
            double bootDeadline = Time.realtimeSinceStartupAsDouble + 90.0;
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu)
                {
                    break;
                }
                if (Time.realtimeSinceStartupAsDouble > bootDeadline)
                {
                    Finish(false, "timed out waiting for field control");
                    yield break;
                }
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.4);

            Debug.Log($"ffx selftest menu-lines: ready label={_label} screen={Screen.width}x{Screen.height} "
                + $"uiScale={UserSettings.Current.UiScale:F2} panelScale={InterfaceScale.Current:F3} map={host!.View.Current!.World.Map}");

            bool savedClassic = LiveLook.Classic;

            // ---- 1. Sphere Grid top bar check & pictures (Remastered + Classic) ----
            yield return OpenMainOption(host, ui!, SphereGridOptionId, "Sphere Grid", FieldMenuView.SphereGridBit);
            if (_done) yield break;
            yield return WaitSeconds(0.4);

            var root = ui!.OverlayRoot!;
            var topBar = root.Q<VisualElement>("sphere-topbar");
            var sgHeader = topBar?.Q(className: "sg-topbar-header");
            var sgParty = topBar?.Q(className: "sg-party-bar");
            var sgStock = topBar?.Q(className: "sg-stock-bar");
            var sgStats = root.Q<VisualElement>("sphere-stats");

            LiveLook.Set(false, "menu-lines selftest");
            yield return WaitSeconds(0.25);
            string density = topBar == null ? "none"
                : topBar.ClassListContains("sg-topbar-tight") ? "tight"
                : topBar.ClassListContains("sg-topbar-compact") ? "compact" : "normal";
            Debug.Log($"ffx selftest menu-lines: SphereGrid topBar={topBar?.worldBound} density={density}");
            CheckSingleLine(sgHeader, "SphereGrid-Remastered header");
            CheckSingleLine(sgParty, "SphereGrid-Remastered partyBar");
            CheckSingleLine(sgStock, "SphereGrid-Remastered stockBar");
            if (sgStats != null && sgStats.resolvedStyle.display != DisplayStyle.None)
                CheckSingleLine(sgStats, "SphereGrid-Remastered stats");
            if (_done) yield break;
            yield return Capture($"{_label}-sphere-grid-remastered.png");

            LiveLook.Set(true, "menu-lines selftest");
            yield return WaitSeconds(0.25);
            CheckSingleLine(sgHeader, "SphereGrid-Classic header");
            CheckSingleLine(sgParty, "SphereGrid-Classic partyBar");
            CheckSingleLine(sgStock, "SphereGrid-Classic stockBar");
            if (sgStats != null && sgStats.resolvedStyle.display != DisplayStyle.None)
                CheckSingleLine(sgStats, "SphereGrid-Classic stats");
            if (_done) yield break;
            yield return Capture($"{_label}-sphere-grid-classic.png");

            LiveLook.Set(savedClassic, "menu-lines selftest restore");
            yield return WaitSeconds(0.2);

            // Close Sphere Grid back to Triangle main menu (X opens quit confirmation with cursor on Yes; C confirms Yes).
            yield return CloseSphereGrid(host);
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            // ---- 2. Overdrive Set Mode pictures + live arrow-key walk ----
            if (_walkOverdrive)
            {
                yield return OpenMainOption(host, ui, OverdriveOptionId, "Overdrive", 21);
                if (_done) yield break;

                var od = ui.Field.OverdrivePage;
                if (!od.Open || od.State.IsFallback)
                {
                    Finish(false, $"OverdrivePage failed to open (open={od.Open}, fallback={od.State.IsFallback})");
                    yield break;
                }

                Debug.Log($"ffx selftest menu-lines: Overdrive opened chr={od.State.ChrId} focus={od.State.Focus} bar={od.State.BarCursor} learned={od.State.LearnedModeCount}");

                // Return to Bar if OpenMainOption's confirm entered OverdrivesList, then switch to Tab 1 (Set Mode).
                if (od.State.Focus != OverdriveFocus.ModesList)
                {
                    if (od.State.Focus != OverdriveFocus.Bar || od.State.BarCursor != 1)
                    {
                        od.ClickTabForTest(1);
                        yield return WaitUntil("overdrive tab 1", () =>
                            (od.State.Focus == OverdriveFocus.Bar && od.State.BarCursor == 1 && od.State.InputReady)
                            || (od.State.Focus == OverdriveFocus.ModesList && od.State.InputReady), StallSeconds);
                        if (_done) yield break;
                        yield return WaitSeconds(0.2);
                    }
                }

                // While on the bar, scan party members with R1 to pick the member with the most learned modes (>= 4 preferred, e.g. Kimahri 5/17 on devsave 95).
                if (od.State.Focus == OverdriveFocus.Bar && od.State.LearnedModeCount < 4)
                {
                    int members = Math.Max(1, (int)od.State.MemberCount);
                    int bestCount = od.State.LearnedModeCount;
                    byte bestChr = od.State.ChrId;
                    for (int tries = 0; tries < members; tries++)
                    {
                        Debug.Log($"ffx selftest menu-lines: member scan chr={od.State.ChrId} ({od.Model.MemberName}) learned={od.State.LearnedModeCount}");
                        if (od.State.LearnedModeCount > bestCount)
                        {
                            bestCount = od.State.LearnedModeCount;
                            bestChr = od.State.ChrId;
                        }
                        if (bestCount >= 4) break;
                        byte prev = od.State.ChrId;
                        yield return TapUntil(host, R1Scan, "overdrive switch member", () => od.State.ChrId != prev);
                        if (_done) yield break;
                        yield return WaitSeconds(0.18);
                    }
                    for (int tries = 0; tries < members && od.State.ChrId != bestChr; tries++)
                    {
                        byte prev = od.State.ChrId;
                        yield return TapUntil(host, R1Scan, "overdrive restore best member", () => od.State.ChrId != prev);
                        if (_done) yield break;
                        yield return WaitSeconds(0.18);
                    }
                }

                // Confirm into ModesList (ClickTabForTest(1) when already on BarCursor == 1 confirms cleanly).
                if (od.State.Focus != OverdriveFocus.ModesList)
                {
                    if (od.State.Focus != OverdriveFocus.Bar || od.State.BarCursor != 1)
                    {
                        od.ClickTabForTest(1);
                        yield return WaitUntil("overdrive tab 1 reselect", () =>
                            (od.State.Focus == OverdriveFocus.Bar && od.State.BarCursor == 1)
                            || od.State.Focus == OverdriveFocus.ModesList, StallSeconds);
                        if (_done) yield break;
                        yield return WaitSeconds(0.18);
                    }
                    if (od.State.Focus != OverdriveFocus.ModesList)
                    {
                        od.ClickTabForTest(1);
                        yield return WaitUntil("overdrive modes list", () =>
                            od.State.Focus == OverdriveFocus.ModesList && od.State.InputReady, StallSeconds);
                        if (_done) yield break;
                    }
                }
                yield return WaitSeconds(0.25);

                var odHeader = root.Q<VisualElement>("overdrive-header");
                CheckSingleLine(odHeader?.Q(className: "so-title-row"), "Overdrive titleRow");
                CheckSingleLine(odHeader?.Q(className: "so-od-gauge-row"), "Overdrive gaugeRow");
                CheckSingleLine(root.Q<VisualElement>("overdrive-tabs"), "Overdrive tabs");
                if (_done) yield break;

                LiveLook.Set(false, "menu-lines selftest");
                yield return WaitSeconds(0.25);
                yield return Capture($"{_label}-overdrive-remastered.png");

                LiveLook.Set(true, "menu-lines selftest");
                yield return WaitSeconds(0.25);
                yield return Capture($"{_label}-overdrive-classic.png");

                LiveLook.Set(savedClassic, "menu-lines selftest restore");
                yield return WaitSeconds(0.2);

                // Log all learned modes and their drawn (row, col) vs gameListIndex.
                var st = od.State;
                Debug.Log($"ffx selftest menu-lines: Overdrive chr={st.ChrId} ({od.Model.MemberName}) "
                    + $"focus={st.Focus} learned={st.LearnedModeCount}/{st.ModeCount} cursor={st.ListCursor}");
                for (int i = 0; i < od.Model.Modes.Count; i++)
                {
                    var m = od.Model.Modes[i];
                    if (m.Learned)
                        Debug.Log($"ffx selftest menu-lines:   learned display={i} (row={i / 2},col={i % 2}) gameIdx={m.GameListIndex} name='{m.Name}'");
                }

                if (st.LearnedModeCount < 2)
                {
                    Finish(false, $"member {od.Model.MemberName} has only {st.LearnedModeCount} learned mode(s); need >= 2 for arrow walk");
                    yield break;
                }

                // Live arrow-key walk using a real virtual keyboard (exercises full GameInput -> SyncLayoutNav -> OverdriveDriver path).
                _input = new SelfTestInput("menu-lines-kb");
                _input.EnsureKeyboard();
                yield return WaitSeconds(0.15);

                MenuNavDirection[] sequence =
                {
                    MenuNavDirection.Down,
                    MenuNavDirection.Down,
                    MenuNavDirection.Right,
                    MenuNavDirection.Down,
                    MenuNavDirection.Left,
                    MenuNavDirection.Up,
                    MenuNavDirection.Up,
                    MenuNavDirection.Right,
                    MenuNavDirection.Left,
                };
                int movesVerified = 0;
                for (int sIdx = 0; sIdx < sequence.Length; sIdx++)
                {
                    var dir = sequence[sIdx];
                    int before = od.State.ListCursor;
                    int expected = OverdrivePage.ResolveLayoutMove(od.State, before, dir);
                    string beforeDesc = DescribeMode(od, before);
                    Key key = KeyFor(dir);

                    yield return _input.Tap(key, 0.06, 0.06);

                    if (expected >= 0)
                    {
                        yield return WaitUntil($"arrow {dir} {before}->{expected}",
                            () => od.State.ListCursor == expected && !od.Driver.Busy, StallSeconds);
                        if (_done) yield break;
                        yield return WaitSeconds(0.12);
                        int after = od.State.ListCursor;
                        string afterDesc = DescribeMode(od, after);
                        Debug.Log($"ffx selftest menu-lines: walk[{sIdx}] {dir}: {beforeDesc} -> {afterDesc} (expected gameIdx={expected}) OK");
                        movesVerified++;
                    }
                    else
                    {
                        yield return WaitSeconds(0.35);
                        int after = od.State.ListCursor;
                        if (after != before)
                        {
                            Finish(false, $"walk[{sIdx}] {dir} from {beforeDesc} expected stay-put (-1) but cursor moved to {DescribeMode(od, after)}");
                            yield break;
                        }
                        Debug.Log($"ffx selftest menu-lines: walk[{sIdx}] {dir}: {beforeDesc} -> stayed put (no learned mode in {dir}) OK");
                    }
                }

                if (movesVerified < 2)
                {
                    Finish(false, $"arrow walk only verified {movesVerified} real moves (expected >= 2)");
                    yield break;
                }

                // B293 review: Confirm pressed while a two-step walk is still in flight must equip the
                // mode the page lights (the walk's target), not the one the game cursor passes through.
                yield return ConfirmDuringWalk(od);
                if (_done) yield break;

                // Sample 1.0 s of steady-state Overdrive Set Mode frame cost (with SyncLayoutNav active).
                {
                    long pageTicks = 0;
                    OverdrivePage.RenderCost = t => pageTicks += t;
                    OverdrivePage.PumpCost = t => pageTicks += t;
                    var samples = new List<double>(128);
                    double ticksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    bool gcKnown = AllocCounter.Available;
                    long gcStart = gcKnown ? AllocCounter.TotalBytes() : 0;
                    double endCost = Time.realtimeSinceStartupAsDouble + 1.0;
                    yield return null;
                    while (Time.realtimeSinceStartupAsDouble < endCost && !_done)
                    {
                        pageTicks = 0;
                        yield return null;
                        samples.Add(pageTicks * ticksToMs);
                    }
                    OverdrivePage.RenderCost = null;
                    OverdrivePage.PumpCost = null;
                    long gcDelta = gcKnown ? Math.Max(0, AllocCounter.TotalBytes() - gcStart) : -1;
                    samples.Sort();
                    double mean = 0;
                    for (int i = 0; i < samples.Count; i++) mean += samples[i];
                    if (samples.Count > 0) mean /= samples.Count;
                    double p95 = samples.Count > 0 ? samples[Math.Min(samples.Count - 1, (int)(samples.Count * 0.95))] : 0;
                    Debug.Log($"ffx selftest menu-lines: overdrive-modes cost frames={samples.Count} page_mean={mean:F4}ms page_p95={p95:F4}ms gc_bytes={gcDelta}");
                }

                // Close Overdrive back to main menu.
                yield return TapUntil(host, CancelScan, "overdrive close",
                    () => !od.Open && ((host.View.Current?.Menus.MainMask ?? 0) & (1u << 21)) == 0);
                if (_done) yield break;
            }

            // Close Triangle main menu back to field.
            yield return TapUntil(host, CancelScan, "field return", () => (host.View.Current?.Menus.MainMask ?? 0) == 0);
            if (_done) yield break;

            Finish(true, $"PASS label={_label} overdriveWalk={_walkOverdrive}");
        }

        private static Key KeyFor(MenuNavDirection dir) => dir switch
        {
            MenuNavDirection.Up => Key.UpArrow,
            MenuNavDirection.Down => Key.DownArrow,
            MenuNavDirection.Left => Key.LeftArrow,
            MenuNavDirection.Right => Key.RightArrow,
            _ => Key.None,
        };

        private IEnumerator ConfirmDuringWalk(OverdrivePage od)
        {
            int start = od.State.ListCursor;
            MenuNavDirection dir = MenuNavDirection.Down;
            int mid = OverdrivePage.ResolveLayoutMove(od.State, start, dir);
            int target = mid >= 0 ? OverdrivePage.ResolveLayoutMove(od.State, mid, dir) : -1;
            if (target < 0)
            {
                dir = MenuNavDirection.Up;
                mid = OverdrivePage.ResolveLayoutMove(od.State, start, dir);
                target = mid >= 0 ? OverdrivePage.ResolveLayoutMove(od.State, mid, dir) : -1;
            }
            int modeId = -1;
            for (int i = 0; i < Math.Min((int)od.State.ModeCount, OverdriveMenuState.MaxModes); i++)
            {
                var r = od.State.Modes[i];
                if (r.Learned && r.GameListIndex == target) modeId = r.ModeId;
            }
            if (target < 0 || modeId < 0)
            {
                Debug.Log($"ffx selftest menu-lines: confirm-mid-walk skipped (no two-step target from {DescribeMode(od, start)})");
                yield break;
            }

            Key key = KeyFor(dir);
            yield return _input!.Tap(key, 0.03, 0.03);
            yield return _input.Tap(key, 0.03, 0.0);
            bool inFlight = od.Driver.FocusedModeTarget == target;
            yield return _input.Tap(Key.Enter, 0.06, 0.06);
            yield return WaitUntil($"confirm-mid-walk equips {DescribeMode(od, target)}",
                () => od.State.SelectedMode == modeId && od.State.ListCursor == target && !od.Driver.Busy,
                StallSeconds);
            if (_done) yield break;
            yield return WaitSeconds(0.3);
            if (od.State.SelectedMode != modeId || od.State.ListCursor != target)
            {
                Finish(false, $"confirm-mid-walk: selected={od.State.SelectedMode} cursor={DescribeMode(od, od.State.ListCursor)}"
                    + $" expected mode {modeId} at {DescribeMode(od, target)}");
                yield break;
            }
            Debug.Log($"ffx selftest menu-lines: confirm-mid-walk {dir}x2 {DescribeMode(od, start)} -> {DescribeMode(od, target)}"
                + $" equipped mode={modeId} walkInFlightAtConfirm={inFlight} OK");
        }

        private static string DescribeMode(OverdrivePage od, int gameIdx)
        {
            for (int i = 0; i < od.Model.Modes.Count; i++)
            {
                var m = od.Model.Modes[i];
                if (m.Learned && m.GameListIndex == gameIdx)
                    return $"'{m.Name}'(r{i / 2},c{i % 2},g{gameIdx})";
            }
            return $"gameIdx={gameIdx}";
        }

        private void CheckSingleLine(VisualElement? container, string label)
        {
            if (container == null)
            {
                Finish(false, $"{label}: container not found");
                return;
            }
            Rect box = container.worldBound;
            if (box.width <= 10f)
            {
                Finish(false, $"{label}: container not laid out (box={box})");
                return;
            }
            var visible = new List<VisualElement>();
            for (int i = 0; i < container.childCount; i++)
            {
                var c = container[i];
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                Rect r = c.worldBound;
                if (r.width <= 0.1f && r.height <= 0.1f) continue;
                visible.Add(c);
            }
            if (visible.Count < 2)
            {
                Debug.Log($"ffx selftest menu-lines: {label} box={box} visible={visible.Count} (<=1, single line)");
                return;
            }
            Rect first = visible[0].worldBound;
            for (int i = 1; i < visible.Count; i++)
            {
                Rect r = visible[i].worldBound;
                if (r.yMin >= first.yMax - 1f || Mathf.Abs(r.center.y - first.center.y) > 6f)
                {
                    Finish(false, $"{label}: wrapped! child[{i}] '{visible[i].name}' first={first} child={r} box={box}");
                    return;
                }
                if (r.xMax > box.xMax + 1.5f)
                {
                    Finish(false, $"{label}: overflowed right edge! child[{i}] '{visible[i].name}' child={r} box={box}");
                    return;
                }
            }
            Debug.Log($"ffx selftest menu-lines: {label} single-line OK ({visible.Count} items, box={box.width:F1}x{box.height:F1}, y=[{first.yMin:F1}..{first.yMax:F1}])");
        }

        private IEnumerator OpenMainOption(GameHost host, Ui ui, int optionId, string label, int sectionBit)
        {
            if (((host.View.Current?.Menus.MainMask ?? 0) & 2u) == 0)
            {
                host.TapUpdates(TriangleScan);
                yield return WaitUntil("main menu open", () => ((host.View.Current?.Menus.MainMask ?? 0) & 2u) != 0
                    && (host.View.Current?.Menus.MainOptionList.Count ?? 0) > 0, StallSeconds);
                if (_done) yield break;
                yield return WaitSeconds(0.3);
            }

            var snap = host.View.Current!;
            int targetRow = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
            {
                var opt = snap.Menus.MainOptionList[i];
                if (opt.Id == optionId && opt.Enabled) { targetRow = i; break; }
            }
            if (targetRow < 0)
            {
                Finish(false, $"could not find enabled Triangle menu option '{label}' (id={optionId})");
                yield break;
            }

            double walkStart = Time.realtimeSinceStartupAsDouble;
            while (!_done)
            {
                var curSnap = host.View.Current;
                if (curSnap == null || (curSnap.Menus.MainMask & 2u) == 0)
                {
                    Finish(false, $"main menu closed while walking to {label}");
                    yield break;
                }
                int cur = curSnap.Menus.MainCursor;
                if (cur == targetRow) break;
                if (Time.realtimeSinceStartupAsDouble - walkStart > StallSeconds)
                {
                    Finish(false, $"stalled walking main cursor from {cur} to {targetRow} ({label})");
                    yield break;
                }
                int scan = ItemsDriver.StepVerticalWrap(cur, targetRow, curSnap.Menus.MainOptionList.Count);
                host.TapUpdates(scan != 0 ? scan : DownScan);
                yield return WaitUpdates(host, 6);
            }
            if (_done) yield break;

            yield return WaitUpdates(host, 6);
            host.TapUpdates(ConfirmScan);
            double openStart = Time.realtimeSinceStartupAsDouble;
            double lastConfirm = openStart;
            while (!_done)
            {
                if (((host.View.Current?.Menus.MainMask ?? 0) & (1u << sectionBit)) != 0) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - openStart > StallSeconds * 2.0)
                {
                    Finish(false, $"timed out opening {label} (mask=0x{host.View.Current?.Menus.MainMask:X} pickerOpen={ui.Field.PickerOpen})");
                    yield break;
                }
                if (now - lastConfirm > 0.65 && (!ui.Field.PickerOpen || ui.Field.Picker.State.InputReady)
                    && SelfTestInput.TapIfIdle(host, ConfirmScan))
                {
                    lastConfirm = now;
                }
                yield return null;
            }
            if (_done) yield break;
            yield return WaitSeconds(0.35);
        }

        private IEnumerator CloseSphereGrid(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds * 2.0;
            bool openedConfirm = false;
            while (!_done)
            {
                var snap = host.View.Current;
                if (snap != null && !snap.SphereGrid.Open && (snap.Menus.MainMask & (1u << FieldMenuView.SphereGridBit)) == 0)
                    yield break;
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, $"stalled waiting for sphere grid close (mask=0x{snap?.Menus.MainMask:X} open={snap?.SphereGrid.Open} panel={_sgPanel.Panel})");
                    yield break;
                }
                int n = host.Game != null ? host.Game.SphereGridPanel(_sgRecord) : 0;
                bool hasPanel = n >= SphereGridPanel.Bytes && _sgPanel.Parse(_sgRecord, n) && _sgPanel.Open;
                if (hasPanel && _sgPanel.Panel == SphereGridPanel.ConfirmPanel && _sgPanel.Handler == SphereGridBoard.HandlerQuit)
                {
                    openedConfirm = true;
                    if (_sgPanel.Cursor != 0)
                    {
                        host.TapUpdates(UpScan);
                        yield return WaitUpdates(host, 6);
                    }
                    host.TapUpdates(ConfirmScan);
                    yield return WaitUpdates(host, 12);
                }
                else if (!openedConfirm)
                {
                    host.TapUpdates(CancelScan);
                    yield return WaitUpdates(host, 14);
                }
                else
                {
                    yield return WaitUpdates(host, 6);
                }
            }
        }

        private IEnumerator TapUntil(GameHost host, int scan, string label, Func<bool> done)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            while (!_done && !done())
            {
                if (Time.realtimeSinceStartupAsDouble - start > StallSeconds)
                {
                    Finish(false, $"stalled waiting for {label} after {StallSeconds:F1}s");
                    yield break;
                }
                SelfTestInput.TapIfIdle(host, scan);
                yield return WaitUpdates(host, 8);
            }
        }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            double deadline = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta
                && Time.realtimeSinceStartupAsDouble < deadline)
                yield return null;
        }

        private IEnumerator Capture(string filename)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            Directory.CreateDirectory(_shotsDir!);
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_shotsDir!, filename);
            ScreenCapture.CaptureScreenshot(path);
            yield return WaitSeconds(0.25);
            Debug.Log($"ffx selftest menu-lines: shot {filename}");
        }

        private IEnumerator WaitUntil(string label, Func<bool> cond, double timeoutSeconds)
        {
            int serial = ++_waitSerial;
            double deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
            while (!cond())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, $"stalled waiting for {label} after {timeoutSeconds:F1}s");
                    yield break;
                }
                if (_stall.Check(now, label, serial, timeoutSeconds, label))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                yield return null;
            }
        }

        private static IEnumerator WaitSeconds(double seconds)
        {
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < end) yield return null;
        }

        private void Finish(bool pass, string message)
        {
            if (_done) return;
            _done = true;
            _input?.Dispose();
            _input = null;
            Debug.Log($"ffx selftest menu-lines: {(pass ? "PASS" : "FAIL")} {message}");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
