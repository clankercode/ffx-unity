#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.Looks;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.PartyPicker;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Triangle › Status and Overdrive pages self-check (lane B162):
    /// <c>--selftest-status-page --devsave=N [--status-shots=DIR] [--status-cost=S]</c>.
    /// <para>
    /// Opens Status and Overdrive from the Triangle menu, verifies panel bounds (no clipping), Remastered and
    /// Classic looks (fixing B150 follow-up 3), member switching via L1/R1, Status sub-pages via Confirm/Back,
    /// Overdrive mode selection via click-driven game inputs (verifying live save/mode state changes), other
    /// Triangle pages unaffected, and shut vs open main-thread cost. Enforces a 5 s no-progress stall check and a
    /// 45 s stage limit on every step (matching <see cref="UI.Cloister.CloisterSelfTest"/>).
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class StatusPageSelfTest : MonoBehaviour
    {
        private const int ItemsId = 0, StatusId = 4, OverdriveId = 15;
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const int LeftScan = 0xcb;
        private const int RightScan = 0xcd;
        private const int L1Scan = 0x1f;
        private const int R1Scan = 0x20;
        internal const double StallSeconds = 5.0;
        internal const double StageLimitSeconds = 45.0;

        private string? _shotsDir;
        private double _costSeconds;
        private bool _done;
        private readonly SelfTestProgress _stall = new("StatusPage");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-status-page") || GameSettings.Arg("selftest-status-page") != null)
                new GameObject("StatusPage self-check").AddComponent<StatusPageSelfTest>();
        }

        private void Awake()
        {
            _shotsDir = ResolvePath(GameSettings.Arg("status-shots"));
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("status-cost", 0)));
        }

        private static string? ResolvePath(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            return Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
        }

        private static T? FindPage<T>(Ui ui) where T : class, IFieldMenuPage
        {
            var pages = ui.Field.Pages;
            for (int i = 0; i < pages.Count; i++)
                if (pages[i] is T found) return found;
            return null;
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
            yield return WaitSeconds(0.5);

            var statusPage = FindPage<StatusPage>(ui!);
            var overdrivePage = FindPage<OverdrivePage>(ui!);
            if (statusPage == null || overdrivePage == null)
            {
                Finish(false, "StatusPage or OverdrivePage missing from FieldMenuView.Pages");
                yield break;
            }

            var initSnap = host!.View.Current!;
            Debug.Log($"ffx selftest status-page: field ready map={initSnap.World.Map} screen={Screen.width}x{Screen.height} members={initSnap.Save.Members.Count}");

            // Shut cost check (both pages closed -> 0 ticks).
            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", statusPage, overdrivePage, _costSeconds, false, false);
                if (_done) yield break;
            }

            // ---- 1. Open Triangle › Status ----
            yield return OpenMainOption(host, ui!, StatusId, "Status", 6);
            if (_done) yield break;

            if (!statusPage.Open || !ui!.MenuUpForTest)
            {
                Finish(false, $"StatusPage did not open cleanly (open={statusPage.Open} menuUp={ui!.MenuUpForTest})");
                yield break;
            }
            if (statusPage.State.IsFallback)
            {
                Finish(false, "StatusPage fell back instead of reading native FXST state");
                yield break;
            }
            CheckBounds("Status", statusPage.PanelBounds, statusPage.BackButton.panel);
            if (_done) yield break;

            Debug.Log($"ffx selftest status-page: Status open chr={statusPage.State.ChrId} ({statusPage.Model.MemberName}) "
                + $"hp={statusPage.State.Hp}/{statusPage.State.MaxHp} baseHp={statusPage.State.BaseMaxHp} "
                + $"slv={statusPage.State.SlvAvailable} nextAp={statusPage.State.NextSlvRemaining} "
                + $"mode='{statusPage.Model.ModeName}' weapon='{statusPage.Model.Weapon.Name}' armor='{statusPage.Model.Armor.Name}' "
                + $"compact={statusPage.CompactClassActive}");

            // Remastered & Classic pictures + Classic class check (B150 follow-up 3).
            bool savedClassic = LiveLook.Classic;
            LiveLook.Set(false, "status selftest");
            yield return WaitSeconds(0.25);
            if (statusPage.ClassicClassActive) { Finish(false, "so-classic active in Remastered on Status"); yield break; }
            yield return Capture("01-status-remastered.png");

            LiveLook.Set(true, "status selftest");
            yield return WaitSeconds(0.25);
            if (!statusPage.ClassicClassActive) { Finish(false, "so-classic inactive in Classic on Status"); yield break; }
            yield return Capture("02-status-classic.png");
            LiveLook.Set(false, "status selftest");
            yield return WaitSeconds(0.2);

            // Switch member via R1 if > 1 member.
            if (statusPage.State.MemberCount > 1)
            {
                yield return WaitUntil(host, "status input ready", () => statusPage.State.InputReady);
                if (_done) yield break;
                byte beforeChr = statusPage.State.ChrId;
                yield return TapUntil(host, R1Scan, "status R1 switch", () => statusPage.State.ChrId != beforeChr);
                if (_done) yield break;
                Debug.Log($"ffx selftest status-page: Status switched member {beforeChr} -> {statusPage.State.ChrId} ({statusPage.Model.MemberName})");
                CheckBounds("Status-Member2", statusPage.PanelBounds, statusPage.BackButton.panel);
                if (_done) yield break;
            }

            // Open Status sub-page via Confirm (Auto-Abilities), verify InSubPage, test window scroll, then Back to main Status.
            yield return TapUntil(host, ConfirmScan, "status sub-page open", () => statusPage.State.InSubPage);
            if (_done) yield break;
            Debug.Log($"ffx selftest status-page: Status sub-page {statusPage.State.SubPage} '{statusPage.Model.SubPageTitle}' "
                + $"cmds={statusPage.Model.SubCommands.Count} scroll={statusPage.SubWindowForTest.CanScroll}");
            yield return WaitSeconds(0.25);
            if (statusPage.SubWindowForTest.CanScroll)
            {
                int first0 = statusPage.SubWindowForTest.FirstLine;
                statusPage.ScrollSubForTest(1);
                yield return WaitSeconds(0.15);
                if (statusPage.SubWindowForTest.FirstLine <= first0)
                {
                    Finish(false, $"Status sub-page did not scroll (first0={first0}, now={statusPage.SubWindowForTest.FirstLine})");
                    yield break;
                }
                statusPage.SeekSubForTest(0);
                yield return WaitSeconds(0.15);
            }
            yield return Capture("03-status-subpage.png");

            // lane B373 (owner report 2249): Next Page, three times, with the panel's size on every frame between
            yield return WalkNextPages(host, statusPage, 3);
            if (_done) yield break;

            yield return TapUntil(host, CancelScan, "status sub-page back", () => statusPage.Open && !statusPage.State.InSubPage && statusPage.State.InputReady);
            if (_done) yield break;

            // Measure open cost on Status.
            if (_costSeconds > 0)
            {
                yield return MeasureCost("status-open", statusPage, overdrivePage, _costSeconds, true, false);
                if (_done) yield break;
            }

            // Close Status back to Triangle main menu.
            yield return TapUntil(host, CancelScan, "status close", () => !statusPage.Open && ((host.View.Current?.Menus.MainMask ?? 0) & (1u << 6)) == 0);
            if (_done) yield break;
            yield return WaitSeconds(0.35);

            // ---- 2. Open Triangle › Overdrive ----
            yield return OpenMainOption(host, ui!, OverdriveId, "Overdrive", 21);
            if (_done) yield break;

            if (!overdrivePage.Open || !ui!.MenuUpForTest)
            {
                Finish(false, $"OverdrivePage did not open cleanly (open={overdrivePage.Open} menuUp={ui!.MenuUpForTest})");
                yield break;
            }
            if (overdrivePage.State.IsFallback)
            {
                Finish(false, "OverdrivePage fell back instead of reading native FXOL state");
                yield break;
            }
            CheckBounds("Overdrive", overdrivePage.PanelBounds, overdrivePage.BackButton.panel);
            if (_done) yield break;

            Debug.Log($"ffx selftest status-page: Overdrive open chr={overdrivePage.State.ChrId} ({overdrivePage.Model.MemberName}) "
                + $"focus={overdrivePage.State.Focus} bar={overdrivePage.State.BarCursor} "
                + $"modes={overdrivePage.State.LearnedModeCount}/{overdrivePage.State.ModeCount} "
                + $"selected={overdrivePage.State.SelectedMode} ('{overdrivePage.Model.SelectedModeName}') "
                + $"techs={overdrivePage.State.TechCount}");

            // Capture Tab 0 (Overdrives) in Remastered.
            yield return WaitSeconds(0.2);
            yield return Capture("04-overdrive-techs-remastered.png");

            // Switch to Tab 1 (Overdrive Modes) via click-driven input!
            overdrivePage.ClickTabForTest(1);
            yield return WaitUntil(host, "overdrive tab 1", () => overdrivePage.State.BarCursor == 1 || overdrivePage.State.Focus == OverdriveFocus.ModesList);
            if (_done) yield break;
            yield return WaitSeconds(0.25);
            CheckBounds("Overdrive-Modes", overdrivePage.PanelBounds, overdrivePage.BackButton.panel);
            if (_done) yield break;

            // Capture Overdrive Modes in Remastered & Classic.
            LiveLook.Set(false, "overdrive selftest");
            yield return WaitSeconds(0.25);
            if (overdrivePage.ClassicClassActive) { Finish(false, "so-classic active in Remastered on Overdrive"); yield break; }
            yield return Capture("05-overdrive-modes-remastered.png");
            if (overdrivePage.WindowForTest.CanScroll)
            {
                int first0 = overdrivePage.WindowForTest.FirstLine;
                overdrivePage.ScrollForTest(1);
                yield return WaitSeconds(0.15);
                if (overdrivePage.WindowForTest.FirstLine <= first0)
                {
                    Finish(false, $"Overdrive modes window did not scroll (first0={first0}, now={overdrivePage.WindowForTest.FirstLine})");
                    yield break;
                }
                overdrivePage.SeekForTest(0);
                yield return WaitSeconds(0.15);
                Debug.Log($"ffx selftest status-page: Overdrive modes scroll OK ({overdrivePage.WindowForTest.TotalLines} lines, vis={overdrivePage.WindowForTest.VisibleLines})");
            }

            LiveLook.Set(true, "overdrive selftest");
            yield return WaitSeconds(0.25);
            if (!overdrivePage.ClassicClassActive) { Finish(false, "so-classic inactive in Classic on Overdrive"); yield break; }
            yield return Capture("06-overdrive-modes-classic.png");
            LiveLook.Set(savedClassic, "overdrive selftest restore");
            yield return WaitSeconds(0.2);

            // Cycle party members to verify Kimahri / Yuna (Aeons) / multi-mode selection, and select a learned mode via ClickModeForTest.
            int memberChecks = Math.Max(1, (int)overdrivePage.State.MemberCount);
            bool testedModeSwitch = false;
            bool sawKimahri = false, sawYuna = false;
            for (int m = 0; m < memberChecks; m++)
            {
                var ost = overdrivePage.State;
                if (ost.ChrId == 3)
                {
                    sawKimahri = true;
                    Debug.Log($"ffx selftest status-page: Overdrive Kimahri cat='{overdrivePage.Model.CategoryName}' modes={ost.LearnedModeCount}/{ost.ModeCount} techs={ost.TechCount}");
                }
                else if (ost.ChrId == 1)
                {
                    sawYuna = true;
                    Debug.Log($"ffx selftest status-page: Overdrive Yuna cat='{overdrivePage.Model.CategoryName}' isYunaAeons={ost.IsYunaAeons} aeons={ost.TechCount} modes={ost.LearnedModeCount}/{ost.ModeCount}");
                }
                if (!testedModeSwitch && ost.LearnedModeCount >= 2)
                {
                    byte origMode = ost.SelectedMode;
                    int origListIdx = -1;
                    int targetListIdx = -1;
                    byte targetMode = 0;
                    for (int i = 0; i < ost.ModeCount; i++)
                    {
                        var rec = ost.Modes[i];
                        if (!rec.Learned || rec.GameListIndex < 0) continue;
                        if (rec.ModeId == origMode) origListIdx = rec.GameListIndex;
                        else if (targetListIdx < 0) { targetListIdx = rec.GameListIndex; targetMode = rec.ModeId; }
                    }
                    if (targetListIdx >= 0)
                    {
                        byte chr = ost.ChrId;
                        Debug.Log($"ffx selftest status-page: selecting mode {targetMode} (listIdx={targetListIdx}) replacing {origMode} on chr={chr}");
                        if (!overdrivePage.ClickModeForTest(targetListIdx, targetMode))
                        {
                            Finish(false, "ClickModeForTest returned false for a learned mode");
                            yield break;
                        }
                        yield return WaitUntil(host, "mode change", () =>
                            overdrivePage.State.SelectedMode == targetMode
                            && host.View.Current != null && chr < host.View.Current.Save.Members.Count
                            && host.View.Current.Save.Members[chr].OverdriveMode == targetMode);
                        if (_done) yield break;
                        Debug.Log($"ffx selftest status-page: verified live game OverdriveMode changed {origMode} -> {targetMode} on chr={chr}");
                        testedModeSwitch = true;

                        // Restore original mode
                        if (origListIdx >= 0)
                        {
                            yield return WaitSeconds(0.2);
                            overdrivePage.ClickModeForTest(origListIdx, origMode);
                            yield return WaitUntil(host, "mode restore", () => overdrivePage.State.SelectedMode == origMode);
                            if (_done) yield break;
                        }
                    }
                }
                if (m + 1 < memberChecks)
                {
                    byte prev = overdrivePage.State.ChrId;
                    yield return TapUntil(host, R1Scan, $"overdrive R1 switch ({m + 1}/{memberChecks})", () => overdrivePage.State.ChrId != prev);
                    if (_done) yield break;
                    yield return WaitSeconds(0.15);
                }
            }
            Debug.Log($"ffx selftest status-page: overdrive cycle summary members={memberChecks} modeSwitch={testedModeSwitch} kimahri={sawKimahri} yuna={sawYuna}");
            if (!testedModeSwitch)
                Debug.Log("ffx selftest status-page: note: no member had >=2 learned Overdrive modes in this devsave");

            // Measure open cost on Overdrive.
            if (_costSeconds > 0)
            {
                yield return MeasureCost("overdrive-open", statusPage, overdrivePage, _costSeconds, false, true);
                if (_done) yield break;
            }

            // Close Overdrive (back to bar if in list, then close to main menu).
            yield return TapUntil(host, CancelScan, "overdrive close", () => !overdrivePage.Open && ((host.View.Current?.Menus.MainMask ?? 0) & (1u << 21)) == 0);
            if (_done) yield break;

            // ---- 3. Verify another Triangle page (Items) still opens unaffected ----
            yield return WaitSeconds(0.25);
            yield return OpenMainOption(host, ui!, ItemsId, "Items", 3);
            if (_done) yield break;
            Debug.Log("ffx selftest status-page: verified Items page still opens cleanly");
            yield return TapUntil(host, CancelScan, "items close", () => ((host.View.Current?.Menus.MainMask ?? 0) & (1u << 3)) == 0);
            if (_done) yield break;
            // Close Triangle main menu back to field.
            yield return TapUntil(host, CancelScan, "field return", () => (host.View.Current?.Menus.MainMask ?? 0) == 0);
            if (_done) yield break;

            Finish(true, $"PASS status+overdrive modeSwitch={testedModeSwitch}");
        }

        private IEnumerator OpenMainOption(GameHost host, Ui ui, int optionId, string label, int sectionBit)
        {
            if (((host.View.Current?.Menus.MainMask ?? 0) & 2u) == 0)
            {
                host.TapUpdates(TriangleScan);
                double menuStart = Time.realtimeSinceStartupAsDouble;
                double lastTriangle = menuStart;
                while (!_done)
                {
                    var ms = host.View.Current;
                    if (ms != null && (ms.Menus.MainMask & 2u) != 0 && ms.Menus.MainOptionList.Count > 0)
                        break;
                    double now = Time.realtimeSinceStartupAsDouble;
                    if (CheckStageWait(_stall, now, menuStart, "open Triangle menu", ms?.Update ?? 0,
                        StallSeconds, StageLimitSeconds,
                        () => $"Triangle menu open (mask=0x{host.View.Current?.Menus.MainMask:X} opts={host.View.Current?.Menus.MainOptionList.Count ?? 0})"))
                    {
                        Finish(false, _stall.Message);
                        yield break;
                    }
                    // A re-tap only once the last one was played: on a slow box a second queued Triangle would shut
                    // the menu the first one opened (review B310, lane B313).
                    if ((ms?.Menus.MainMask ?? 0) == 0 && now - lastTriangle > 1.5
                        && SelfTestInput.TapIfIdle(host, TriangleScan))
                    {
                        lastTriangle = now;
                    }
                    yield return null;
                }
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
            string walkStage = $"walk Triangle cursor to {label}";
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
                double now = Time.realtimeSinceStartupAsDouble;
                if (CheckStageWait(_stall, now, walkStart, walkStage, curSnap.Update,
                    StallSeconds, StageLimitSeconds,
                    () => $"main cursor {cur} -> {targetRow} ({label})"))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                int count = curSnap.Menus.MainOptionList.Count;
                int scan = ItemsDriver.StepVerticalWrap(cur, targetRow, count);
                if (scan == 0) scan = DownScan;
                host.TapUpdates(scan);
                yield return WaitUpdates(host, 6);
            }
            if (_done) yield break;

            yield return WaitUpdates(host, 6);
            host.TapUpdates(ConfirmScan);
            double openStart = Time.realtimeSinceStartupAsDouble;
            double lastConfirm = openStart;
            string openStage = $"open {label}";
            while (!_done)
            {
                var openSnap = host.View.Current;
                if (((openSnap?.Menus.MainMask ?? 0) & (1u << sectionBit)) != 0) break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (CheckStageWait(_stall, now, openStart, openStage, openSnap?.Update ?? 0,
                    StallSeconds, StageLimitSeconds,
                    () => $"{label} page open (mask=0x{host.View.Current?.Menus.MainMask:X} pickerOpen={ui.Field.PickerOpen})"))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                if (now - lastConfirm > 0.65
                    && (!ui.Field.PickerOpen || ui.Field.Picker.State.InputReady)
                    && SelfTestInput.TapIfIdle(host, ConfirmScan))
                {
                    lastConfirm = now;
                }
                yield return null;
            }
            if (_done) yield break;
            yield return WaitSeconds(0.35);
        }

        /// <summary>
        /// Lane B373: presses Next Page (Confirm on a sub-page) <paramref name="presses"/> times and records the
        /// panel's laid-out height on every frame. A frame between two settled pages may show either page's height,
        /// never a third one (the bigger box the owner saw for a frame). The first frames after each press are
        /// pictured (<c>04-next-P-fF.png</c>).
        /// </summary>
        private IEnumerator WalkNextPages(GameHost host, StatusPage page, int presses)
        {
            var log = new System.Text.StringBuilder();
            var frames = new List<(uint Ctrl, sbyte Sub, float H, bool Settled)>();
            for (int p = 0; p < presses && !_done; p++)
            {
                yield return WaitUntil(host, $"next page {p} ready", () => page.State.Settled && page.State.InputReady);
                if (_done) yield break;
                yield return null;
                float before = page.PanelBounds.height;
                uint ctrlBefore = page.State.CtrlState;
                frames.Clear();
                frames.Add((ctrlBefore, page.State.SubPage, before, true));
                SelfTestInput.TapIfIdle(host, ConfirmScan);
                double deadline = Time.realtimeSinceStartupAsDouble + 6.0;
                int shots = 0, settledRun = 0;
                bool left = false;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    yield return new WaitForEndOfFrame();
                    var st = page.State;
                    float h = page.PanelBounds.height;
                    frames.Add((st.CtrlState, st.SubPage, h, st.Settled));
                    if (st.CtrlState != ctrlBefore) left = true;
                    if (left && shots < 3 && !string.IsNullOrEmpty(_shotsDir))
                    {
                        Directory.CreateDirectory(_shotsDir!);
                        ScreenCapture.CaptureScreenshot(Path.Combine(_shotsDir!, $"04-next-{p}-f{shots}.png"));
                        shots++;
                    }
                    settledRun = left && st.Settled ? settledRun + 1 : 0;
                    if (settledRun >= 12) break;
                }
                if (!left) { Finish(false, $"Next Page {p}: the game stayed at ctrl {ctrlBefore}"); yield break; }
                float after = frames[frames.Count - 1].H;
                log.Clear();
                int odd = 0;
                foreach (var f in frames)
                {
                    log.Append(f.Ctrl).Append('/').Append(f.Sub).Append(':')
                        .Append(f.H.ToString("0.0", CultureInfo.InvariantCulture)).Append(' ');
                    if (Math.Abs(f.H - before) > 1f && Math.Abs(f.H - after) > 1f) odd++;
                }
                Debug.Log($"ffx selftest status-page: next page {p} ctrl {ctrlBefore} -> {frames[frames.Count - 1].Ctrl} "
                    + $"height {before:0.0} -> {after:0.0}, odd frames {odd}, per frame (ctrl/sub:height): {log}");
                if (odd > 0) { Finish(false, $"Next Page {p}: {odd} frame(s) drew a panel size neither page has ({log})"); yield break; }
            }
        }

        private IEnumerator TapUntil(GameHost host, int scan, string label, Func<bool> done)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            while (!_done && !done())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (CheckStageWait(_stall, now, start, label, host.View.Current?.Update ?? 0,
                    StallSeconds, StageLimitSeconds, () => label))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                SelfTestInput.TapIfIdle(host, scan);
                yield return WaitUpdates(host, 8);
            }
        }

        private static IEnumerator WaitUpdates(GameHost host, uint delta)
        {
            uint start = host.View.Current?.Update ?? 0;
            uint lastUpdate = start;
            double lastProgress = Time.realtimeSinceStartupAsDouble;
            while (unchecked((host.View.Current?.Update ?? start) - start) < delta)
            {
                uint cur = host.View.Current?.Update ?? start;
                double now = Time.realtimeSinceStartupAsDouble;
                if (cur != lastUpdate) { lastUpdate = cur; lastProgress = now; }
                else if (now - lastProgress >= StallSeconds) yield break;
                yield return null;
            }
        }

        private void CheckBounds(string tag, Rect bounds, IPanel? panel)
        {
            Rect tree = panel != null ? panel.visualTree.worldBound : new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.width <= 0 || bounds.height <= 0
                || bounds.xMin < tree.xMin - 2f || bounds.yMin < tree.yMin - 2f
                || bounds.xMax > tree.xMax + 2f || bounds.yMax > tree.yMax + 2f)
            {
                Finish(false, $"{tag} panel clipped/out of bounds: panel={bounds} tree={tree}");
            }
        }

        private IEnumerator MeasureCost(string label, StatusPage st, OverdrivePage od, double seconds, bool expectStOpen, bool expectOdOpen)
        {
            int savedCap = Application.targetFrameRate;
            int savedVsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);

            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var pageMs = new List<double>(4096);
            var pickerMs = new List<double>(4096);
            long pageTicks = 0, pickerTicks = 0;
            StatusPage.RenderCost = t => pageTicks += t;
            StatusPage.PumpCost = t => pageTicks += t;
            OverdrivePage.RenderCost = t => pageTicks += t;
            OverdrivePage.PumpCost = t => pageTicks += t;
            PartyPickerView.RenderCost = t => pickerTicks += t;
            PartyPickerView.PumpCost = t => pickerTicks += t;

            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);

            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes(), gcBytes = 0;
            int frames = 0, gcFrames = 0;
            double end = Time.realtimeSinceStartupAsDouble + seconds;
            double ticksToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            bool ok = true;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < end && !_done)
            {
                pageTicks = 0;
                pickerTicks = 0;
                yield return null;
                frames++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long nowBytes = AllocCounter.TotalBytes();
                    if (nowBytes >= gcLast) { gcBytes += nowBytes - gcLast; if (nowBytes > gcLast) gcFrames++; gcLast = nowBytes; }
                    else gcKnown = false;
                }
                pageMs.Add(pageTicks * ticksToMs);
                pickerMs.Add(pickerTicks * ticksToMs);
                ok &= (st.Open == expectStOpen) && (od.Open == expectOdOpen);
            }

            StatusPage.RenderCost = null;
            StatusPage.PumpCost = null;
            OverdrivePage.RenderCost = null;
            OverdrivePage.PumpCost = null;
            PartyPickerView.RenderCost = null;
            PartyPickerView.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = savedCap;
            QualitySettings.vSyncCount = savedVsync;

            double maxPage = 0;
            for (int i = 0; i < pageMs.Count; i++) if (pageMs[i] > maxPage) maxPage = pageMs[i];
            Debug.Log($"ffx selftest status-page: cost {label} frames={frames} main-work {Dist(work)} render {Dist(render)} "
                + $"gpu {Dist(gpu)} status-page {Dist(pageMs)} b150-picker {Dist(pickerMs)} "
                + (gcKnown ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)" : AllocCounter.NotMeasurable)
                + $" stateOk={ok}");
            if (label == "shut" && maxPage > 0.001)
                Finish(false, $"shut cost non-zero: max={maxPage:F4}ms");
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})", sum / v.Count, At(.95), At(.99), v.Count);
        }

        private IEnumerator Capture(string filename)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            Directory.CreateDirectory(_shotsDir!);
            yield return new WaitForEndOfFrame();
            string path = Path.Combine(_shotsDir!, filename);
            ScreenCapture.CaptureScreenshot(path);
            yield return WaitSeconds(0.25);
            Debug.Log($"ffx selftest status-page: shot {filename}");
        }

        /// <summary>
        /// Two-tier stage wait (lane B310, matching <see cref="UI.Cloister.CloisterSelfTest"/>): fails after
        /// <paramref name="stallSeconds"/> without game-update progress, or after <paramref name="stageLimitSeconds"/>
        /// total in the stage even while updates keep ticking. Both failures name <paramref name="stage"/>.
        /// </summary>
        internal static bool CheckStageWait(
            SelfTestProgress progress,
            double now,
            double stageStart,
            string stage,
            long motion,
            double stallSeconds,
            double stageLimitSeconds,
            Func<string> waiting)
        {
            return progress.Check(now, stage, motion, stallSeconds, waiting)
                || progress.CheckElapsed(now - stageStart, stage, stageLimitSeconds, waiting);
        }

        private IEnumerator WaitUntil(GameHost host, string label, Func<bool> cond)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            while (!cond())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (CheckStageWait(_stall, now, start, label, host.View.Current?.Update ?? 0,
                    StallSeconds, StageLimitSeconds, () => label))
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
            StatusPage.RenderCost = null;
            StatusPage.PumpCost = null;
            OverdrivePage.RenderCost = null;
            OverdrivePage.PumpCost = null;
            Debug.Log($"ffx selftest status-page: {(pass ? "PASS" : "FAIL")} {message}");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
