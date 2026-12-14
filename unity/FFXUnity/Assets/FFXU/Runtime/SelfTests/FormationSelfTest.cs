#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Api;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Formation;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// End-to-end Formation page self-check (lane B117):
    /// <c>--selftest-formation --devsave=N [--party=HEX] [--formation-shots=DIR] [--formation-cost=S]</c>.
    /// <para>
    /// Opens Triangle › Formation, captures Remastered and Classic stills, checks panel bounds, swaps front↔reserve
    /// (when reserve exists) with keyboard and mouse click-pairs, swaps two front members by mouse, tests Back
    /// cancelling a pending pick then closing the page, verifies <c>Snapshot.Save.Frontline</c> matches the drawn
    /// active order after closing, checks another field menu section (Items) is unaffected, and optionally measures
    /// shut vs open main-thread work. Enforces a 5 s stall guard on every step.
    /// </para>
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class FormationSelfTest : MonoBehaviour
    {
        private const int TriangleScan = 0x2f;
        private const int ConfirmScan = 0x1c;
        private const int CancelScan = 0x2d;
        private const int UpScan = 0xc8;
        private const int DownScan = 0xd0;
        private const double StallSeconds = 5.0;

        private string? _shotsDir;
        private string? _partyHex;
        private double _costSeconds;
        private bool _done;
        private int _waitSerial;
        private readonly List<byte> _lastDrawnActive = new List<byte>(3);
        private readonly SelfTestProgress _stall = new("Formation");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-formation") || GameSettings.Arg("selftest-formation") != null)
                new GameObject("Formation self-check").AddComponent<FormationSelfTest>();
        }

        private void Awake()
        {
            _shotsDir = ResolvePath(GameSettings.Arg("formation-shots"));
            _partyHex = GameSettings.Arg("party");
            _costSeconds = Math.Min(30, Math.Max(0, GameSettings.Int("formation-cost", 0)));
        }

        private static string? ResolvePath(string? raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            return Path.IsPathRooted(raw) ? raw : Path.Combine(Paths.Data, raw);
        }

        private IEnumerator Start()
        {
            // Wait for field control (overall boot/devsave load timeout 90 s).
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
                if (_stall.Check(Time.realtimeSinceStartupAsDouble, "formation boot", 0, SelfTestProgress.BootStallSeconds, "field control"))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
            }
            yield return WaitSeconds(0.5);

            // Optional --party=HEX (8 bytes: 3 frontline + 5 backline) for testing arbitrary party sizes.
            if (!string.IsNullOrEmpty(_partyHex))
            {
                if (!TryParseHex8(_partyHex!, out byte[] bytes))
                {
                    Finish(false, $"invalid --party='{_partyHex}' (expected 16 hex chars / 8 bytes)");
                    yield break;
                }
                if (!host!.Game!.SetBattleParty(bytes))
                {
                    Finish(false, "--party write refused");
                    yield break;
                }
                yield return WaitUpdates(host, 6);
                Debug.Log($"ffx selftest formation: applied --party={_partyHex}");
            }

            var initialSnap = host!.View.Current!;
            Debug.Log($"ffx selftest formation: field ready map={initialSnap.World.Map} level={initialSnap.World.Level} "
                + $"screen={Screen.width}x{Screen.height} frontline=[{FormatBytes(initialSnap.Save.Frontline)}] "
                + $"backline=[{FormatBytes(initialSnap.Save.Backline)}]");

            // Optional shut-state cost measurement (Formation closed during field play).
            if (_costSeconds > 0)
            {
                yield return MeasureCost("shut", ui!, _costSeconds);
                if (_done) yield break;
            }

            // 1. Open Triangle menu.
            host.TapUpdates(TriangleScan);
            yield return WaitUntil(
                () => host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0 && cs.Menus.MainOptionList.Count > 0,
                "Triangle main menu open");
            if (_done) yield break;
            yield return WaitSeconds(0.45);

            // 2. Locate Formation (menu option id 6).
            var menuSnap = host.View.Current!;
            int formIdx = -1;
            bool formEnabled = false;
            for (int i = 0; i < menuSnap.Menus.MainOptionList.Count; i++)
            {
                var opt = menuSnap.Menus.MainOptionList[i];
                if (opt.Id == FormationModel.FormationOptionId)
                {
                    formIdx = i;
                    formEnabled = opt.Enabled;
                    break;
                }
            }
            if (formIdx < 0 || !formEnabled)
            {
                // Valid for solo Tidus saves (party size <= 1 disables Formation in FFX).
                int liveParty = CountListedMembers(menuSnap);
                if (liveParty <= 1)
                {
                    yield return Capture("01-solo-menu-disabled.png");
                    host.TapUpdates(CancelScan);
                    yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "close solo menu");
                    Finish(true, $"solo party (size={liveParty}): Formation option correctly disabled/absent");
                    yield break;
                }
                Finish(false, $"Formation option missing or disabled with party size {liveParty} (idx={formIdx}, enabled={formEnabled})");
                yield break;
            }

            // Walk main menu cursor to Formation and confirm.
            yield return WalkMainCursor(host, formIdx);
            if (_done) yield break;
            host.TapUpdates(ConfirmScan);
            yield return WaitUntil(() => ui!.Field.FormationOpen && ui.Field.Formation.State.InputReady, "Formation page open");
            if (_done) yield break;
            yield return WaitSeconds(0.25);

            var form = ui!.Field.Formation;
            var st = form.State;
            int partySize = st.RowCount;
            int activeCount = st.ActiveCount;
            int reserveCount = st.ReserveCount;
            Debug.Log($"ffx selftest formation: opened {FormationModel.Describe(st)}");

            if (partySize < 2)
            {
                Finish(false, $"expected at least 2 rows on Formation page, got {partySize}");
                yield break;
            }
            // Panel bounds must fit inside the panel's visual tree (panel coordinates, 16:9 and 21:9).
            Rect bounds = form.PanelBounds;
            Rect treeBounds = form.BackButton.panel != null
                ? form.BackButton.panel.visualTree.worldBound
                : new Rect(0, 0, Screen.width, Screen.height);
            if (bounds.width <= 0 || bounds.height <= 0
                || bounds.xMin < treeBounds.xMin - 1f || bounds.yMin < treeBounds.yMin - 1f
                || bounds.xMax > treeBounds.xMax + 1f || bounds.yMax > treeBounds.yMax + 1f)
            {
                Finish(false, $"Formation panel out of bounds: panel={bounds} tree={treeBounds} screen={Screen.width}x{Screen.height}");
                yield break;
            }
            // If any story-locked / absent row is listed, verify clicking it is refused.
            for (int i = 0; i < partySize; i++)
            {
                if (st.IsLocked(i) && form.ClickRowForTest(i))
                {
                    Finish(false, $"locked row {i} (chr={st.Players[i]}, flags=0x{st.MemberFlags[i]:x2}) accepted click");
                    yield break;
                }
            }
            // Verify MenuUp keeps cursor visible while Formation is open.
            if (!ui.MenuUpForTest)
            {
                Finish(false, "MenuUpForTest was false while Formation page is open");
                yield break;
            }

            // Capture Remastered & Classic opening stills.
            bool savedClassic = LiveLook.Classic;
            LiveLook.Set(false, "formation selftest");
            yield return WaitSeconds(0.2);
            if (form.ClassicClassActive) { Finish(false, "formation-classic active in Remastered look"); yield break; }
            yield return Capture("01-open-remastered.png");

            LiveLook.Set(true, "formation selftest");
            yield return WaitSeconds(0.2);
            if (!form.ClassicClassActive) { Finish(false, "formation-classic inactive in Classic look"); yield break; }
            yield return Capture("02-open-classic.png");

            LiveLook.Set(false, "formation selftest");
            yield return WaitSeconds(0.2);

            // 3. Keyboard swap: first unlocked active row <-> first unlocked reserve row (or second unlocked active row).
            int kbTargetA = FirstUnlockedRow(st, 0, activeCount);
            int kbTargetB = FirstUnlockedRow(st, activeCount, partySize);
            if (kbTargetB < 0) kbTargetB = FirstUnlockedRow(st, kbTargetA + 1, activeCount);
            if (kbTargetA < 0 || kbTargetB < 0)
            {
                Finish(false, $"fewer than 2 unlocked rows available for keyboard swap ({FormationModel.Describe(st)})");
                yield break;
            }
            byte kbChrA = st.Players[kbTargetA];
            byte kbChrB = st.Players[kbTargetB];

            yield return WalkFormationKeyboard(host, form, kbTargetA);
            if (_done) yield break;
            host.TapUpdates(ConfirmScan);
            yield return WaitUntil(() => form.State.PickingSecond && form.State.PendingPick == kbTargetA && form.State.InputReady,
                "keyboard pick first");
            if (_done) yield break;
            yield return WalkFormationKeyboard(host, form, kbTargetB);
            if (_done) yield break;
            yield return WaitSeconds(0.15);
            yield return Capture("03-kb-picked-remastered.png");
            host.TapUpdates(ConfirmScan);
            yield return WaitUntil(() => !form.State.PickingSecond && form.State.InputReady
                && form.State.Players[kbTargetA] == kbChrB && form.State.Players[kbTargetB] == kbChrA,
                "keyboard swap committed");
            if (_done) yield break;
            yield return WaitSeconds(0.15);
            yield return Capture("04-kb-swapped-remastered.png");
            Debug.Log($"ffx selftest formation: keyboard swap ({kbTargetA}<->{kbTargetB}) OK: {FormationModel.Describe(form.State)}");

            // 4. Mouse click-pair swap: front <-> reserve (when an unlocked reserve exists), then front <-> front.
            int mA = LastUnlockedRow(form.State, activeCount, partySize);
            int mB = LastUnlockedRow(form.State, 0, activeCount);
            if (mA >= 0 && mB >= 0)
            {
                byte chrA = form.State.Players[mA];
                byte chrB = form.State.Players[mB];

                if (!form.ClickRowForTest(mA)) { Finish(false, $"mouse click first row {mA} refused"); yield break; }
                yield return WaitUntil(() => form.State.PickingSecond && form.State.PendingPick == mA && form.State.InputReady,
                    $"mouse pick row {mA}");
                if (_done) yield break;
                yield return WaitSeconds(0.15);
                yield return Capture("05-mouse-picked-remastered.png");

                if (!form.ClickRowForTest(mB)) { Finish(false, $"mouse click second row {mB} refused"); yield break; }
                yield return WaitUntil(() => !form.State.PickingSecond && form.State.InputReady
                    && form.State.Players[mA] == chrB && form.State.Players[mB] == chrA,
                    $"mouse swap {mA}<->{mB}");
                if (_done) yield break;
                yield return WaitSeconds(0.15);
                yield return Capture("06-mouse-swapped-remastered.png");
                Debug.Log($"ffx selftest formation: mouse front<->reserve swap ({mA}<->{mB}) OK: {FormationModel.Describe(form.State)}");
            }

            // Swap two unlocked front members by mouse.
            int fRow0 = FirstUnlockedRow(form.State, 0, activeCount);
            int fRow1 = fRow0 >= 0 ? FirstUnlockedRow(form.State, fRow0 + 1, activeCount) : -1;
            if (fRow0 >= 0 && fRow1 >= 0)
            {
                byte f0 = form.State.Players[fRow0];
                byte f1 = form.State.Players[fRow1];
                if (!form.ClickRowForTest(fRow0)) { Finish(false, $"mouse click front row {fRow0} refused"); yield break; }
                yield return WaitUntil(() => form.State.PickingSecond && form.State.PendingPick == fRow0 && form.State.InputReady,
                    $"mouse pick front {fRow0}");
                if (_done) yield break;
                if (!form.ClickRowForTest(fRow1)) { Finish(false, $"mouse click front row {fRow1} refused"); yield break; }
                yield return WaitUntil(() => !form.State.PickingSecond && form.State.InputReady
                    && form.State.Players[fRow0] == f1 && form.State.Players[fRow1] == f0,
                    $"mouse front swap {fRow0}<->{fRow1}");
                if (_done) yield break;
                LiveLook.Set(true, "formation selftest");
                yield return WaitSeconds(0.2);
                yield return Capture("07-front-swapped-classic.png");
                LiveLook.Set(false, "formation selftest");
                yield return WaitSeconds(0.2);
                Debug.Log($"ffx selftest formation: mouse front<->front swap ({fRow0}<->{fRow1}) OK: {FormationModel.Describe(form.State)}");
            }

            // 5. Cancel pending pick with Back, then measure open cost (optional), then close with Back.
            int cancelRow = FirstUnlockedRow(form.State, 0, partySize);
            if (cancelRow < 0 || !form.ClickRowForTest(cancelRow)) { Finish(false, $"mouse click row {cancelRow} for cancel test refused"); yield break; }
            yield return WaitUntil(() => form.State.PickingSecond && form.State.PendingPick == cancelRow && form.State.InputReady,
                $"pick row {cancelRow} before cancel");
            if (_done) yield break;
            if (!form.ClickBackForTest()) { Finish(false, "Back click to cancel pick refused"); yield break; }
            yield return WaitUntil(() => form.Open && !form.State.PickingSecond && form.State.InputReady,
                "Back cancels pending pick while staying on page");
            if (_done) yield break;
            Debug.Log("ffx selftest formation: Back cancelled pending pick cleanly");

            // Record final drawn active order right before closing.
            _lastDrawnActive.Clear();
            for (int i = 0; i < form.Model.ActiveCount && i < form.Model.Rows.Count; i++)
                _lastDrawnActive.Add(form.Model.Rows[i].CharacterId);

            if (_costSeconds > 0)
            {
                yield return MeasureCost("open", ui, _costSeconds);
                if (_done) yield break;
            }

            // Second Back closes Formation back to main Triangle menu.
            if (!form.ClickBackForTest()) { Finish(false, "Back click to close page refused"); yield break; }
            yield return WaitUntil(() => !form.Open && host.View.Current is { } cs && (cs.Menus.MainMask & 2u) != 0,
                "Back closes Formation to main menu");
            if (_done) yield break;
            yield return WaitUpdates(host, 6);

            // 6. Verify Snapshot.Save.Frontline matches what was drawn!
            var afterSnap = host.View.Current!;
            var actualFront = new List<byte>(3);
            foreach (byte id in afterSnap.Save.Frontline)
                if (id != 0xff && id != 7) actualFront.Add(id);
            if (!ListEquals(_lastDrawnActive, actualFront))
            {
                Finish(false, $"Frontline mismatch after close: drawn=[{string.Join(",", _lastDrawnActive)}] save=[{string.Join(",", actualFront)}]");
                yield break;
            }
            Debug.Log($"ffx selftest formation: Save.Frontline verified=[{string.Join(",", actualFront)}]");

            // 7. Verify other sections (Items id 0 -> bit 3, Config id 8 -> bit 10) still open and close normally.
            int itemsIdx = -1, configIdx = -1;
            for (int i = 0; i < afterSnap.Menus.MainOptionList.Count; i++)
            {
                var opt = afterSnap.Menus.MainOptionList[i];
                if (opt.Id == 0 && opt.Enabled) itemsIdx = i;
                else if (opt.Id == 8 && opt.Enabled) configIdx = i;
            }
            if (itemsIdx >= 0)
            {
                yield return WalkMainCursor(host, itemsIdx);
                if (_done) yield break;
                host.TapUpdates(ConfirmScan);
                yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 3)) != 0 && !form.Open,
                    "Items section opens unaffected");
                if (_done) yield break;
                // Items opens its Use/Sort sub-menu first, so close by sending Cancel until slot 3 clears.
                double closeStart = Time.realtimeSinceStartupAsDouble;
                while (host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 3)) != 0)
                {
                    if (Time.realtimeSinceStartupAsDouble - closeStart > StallSeconds)
                    {
                        Finish(false, "stalled >5s waiting for Items section to close");
                        yield break;
                    }
                    yield return WaitSeconds(0.4);
                    if (host.View.Current is { } cs2 && (cs2.Menus.MainMask & (1u << 3)) != 0)
                        SelfTestInput.TapIfIdle(host, CancelScan);
                }
                yield return WaitUpdates(host, 6);
            }
            if (configIdx >= 0)
            {
                yield return WalkMainCursor(host, configIdx);
                if (_done) yield break;
                host.TapUpdates(ConfirmScan);
                yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 10)) != 0 && !form.Open,
                    "Config section opens unaffected");
                if (_done) yield break;
                yield return WaitSeconds(0.2);
                host.TapUpdates(CancelScan);
                yield return WaitUntil(() => host.View.Current is { } cs && (cs.Menus.MainMask & (1u << 10)) == 0 && (cs.Menus.MainMask & 2u) != 0,
                    "Config section closes back to main menu");
                if (_done) yield break;
                yield return WaitUpdates(host, 6);
            }

            // Close main menu back to field play.
            yield return WaitSeconds(0.25);
            host.TapUpdates(CancelScan);
            yield return WaitUntil(() => host.View.Current is { } cs && cs.Menus.MainMask == 0, "main menu closes to field");
            if (_done) yield break;

            LiveLook.Set(savedClassic, "formation selftest");
            Finish(true, $"party={partySize} (active={activeCount}, reserve={reserveCount}), "
                + $"frontline=[{string.Join(",", actualFront)}], screen={Screen.width}x{Screen.height}, "
                + $"kb+mouse swaps, Back cancel+close, Items unaffected");
        }

        private IEnumerator WalkMainCursor(GameHost host, int target)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                var s = host.View.Current;
                if (s == null || (s.Menus.MainMask & 2u) == 0) { Finish(false, "main menu closed during cursor walk"); yield break; }
                int cur = s.Menus.MainCursor;
                int count = s.Menus.MainOptionList.Count;
                if (cur == target) yield break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                {
                    Finish(false, $"stalled walking main cursor from {cur} to {target}");
                    yield break;
                }
                int scan = FormationDriver.Step(cur, target, count);
                if (scan == 0) scan = DownScan;
                host.TapUpdates(scan);
                yield return WaitUpdates(host, 6);
            }
        }

        private IEnumerator WalkFormationKeyboard(GameHost host, FormationView form, int target)
        {
            double since = Time.realtimeSinceStartupAsDouble;
            while (true)
            {
                var st = form.State;
                if (!form.Open || !st.Open) { Finish(false, "Formation closed during keyboard walk"); yield break; }
                if (st.InputReady && st.ActiveCursor == target) yield break;
                if (Time.realtimeSinceStartupAsDouble - since > StallSeconds)
                {
                    Finish(false, $"stalled walking Formation cursor from {st.ActiveCursor} to {target}");
                    yield break;
                }
                if (st.InputReady)
                {
                    int scan = FormationDriver.Step(st.ActiveCursor, target, st.RowCount);
                    if (scan != 0)
                    {
                        host.TapUpdates(scan);
                        yield return WaitUpdates(host, 6);
                        continue;
                    }
                }
                yield return null;
            }
        }

        private IEnumerator MeasureCost(string label, Ui ui, double seconds)
        {
            int cap = Application.targetFrameRate, vsync = QualitySettings.vSyncCount;
            Application.targetFrameRate = -1;
            QualitySettings.vSyncCount = 0;
            yield return WaitSeconds(0.6);

            var work = new List<double>(4096);
            var render = new List<double>(4096);
            var gpu = new List<double>(4096);
            var formMs = new List<double>(4096);
            long formTicks = 0;
            FormationView.RenderCost = t => formTicks += t;
            FormationView.PumpCost = t => formTicks += t;
            var main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 4);
            var wait = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 4);
            var rt = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "CPU Render Thread Frame Time", 4);
            var gp = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "GPU Frame Time", 4);
            long gcBytes = 0;
            int frames = 0, gcFrames = 0;
            bool gcKnown = AllocCounter.Available;
            long gcLast = AllocCounter.TotalBytes();
            bool stateOk = true;
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            yield return null;
            while (Time.realtimeSinceStartupAsDouble < until && !_done)
            {
                yield return null;
                frames++;
                if (main.Valid && main.Count > 0) work.Add(Math.Max(0, main.LastValue - (wait.Valid ? wait.LastValue : 0)) * 1e-6);
                if (rt.Valid && rt.Count > 0 && rt.LastValue > 0) render.Add(rt.LastValue * 1e-6);
                if (gp.Valid && gp.Count > 0 && gp.LastValue > 0) gpu.Add(gp.LastValue * 1e-6);
                if (gcKnown)
                {
                    long gcNow = AllocCounter.TotalBytes();
                    if (gcNow >= gcLast) { gcBytes += gcNow - gcLast; if (gcNow > gcLast) gcFrames++; gcLast = gcNow; }
                    else gcKnown = false;
                }
                formMs.Add(formTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
                formTicks = 0;
                stateOk &= ui.Field.FormationOpen == (label != "shut");
            }
            FormationView.RenderCost = null;
            FormationView.PumpCost = null;
            main.Dispose(); wait.Dispose(); rt.Dispose(); gp.Dispose();
            Application.targetFrameRate = cap; QualitySettings.vSyncCount = vsync;
            Debug.Log($"ffx selftest formation: cost {label} frames={frames} openOk={stateOk} "
                + $"main-work {Dist(work)} render {Dist(render)} gpu {Dist(gpu)} formation-view {Dist(formMs)} "
                + (gcKnown
                    ? $"gc {(frames > 0 ? gcBytes / (double)frames : 0):F0} B/frame ({gcFrames} frames allocating)"
                    : AllocCounter.NotMeasurable));
        }

        private static string Dist(List<double> v)
        {
            if (v.Count == 0) return "n/a";
            v.Sort();
            double sum = 0;
            foreach (var x in v) sum += x;
            double At(double r) => v[Math.Max(0, (int)Math.Ceiling(r * v.Count) - 1)];
            return string.Format(CultureInfo.InvariantCulture, "mean {0:F4} p95 {1:F4} p99 {2:F4} ms (n={3})",
                sum / v.Count, At(.95), At(.99), v.Count);
        }

        private IEnumerator Capture(string name)
        {
            if (string.IsNullOrEmpty(_shotsDir)) yield break;
            string path = Path.Combine(_shotsDir!, name);
            yield return new WaitForEndOfFrame();
            Texture2D? tex = null, rgb = null;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
                rgb.SetPixels32(tex.GetPixels32());
                rgb.Apply();
                File.WriteAllBytes(path, rgb.EncodeToPNG());
                Debug.Log($"ffx selftest formation: picture {path}");
            }
            finally
            {
                if (tex != null) Destroy(tex);
                if (rgb != null) Destroy(rgb);
            }
        }

        private IEnumerator WaitUntil(Func<bool> predicate, string step)
        {
            int serial = ++_waitSerial;
            while (!predicate())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (_stall.Check(now, step, serial, () =>
                {
                    var ui = Ui.Instance;
                    var f = ui?.Field?.Formation;
                    return $"{step} (open={f?.Open}, {FormationModel.Describe(f?.State!)})";
                }))
                { Finish(false, _stall.Message); yield break; }
                yield return null;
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

        private static IEnumerator WaitSeconds(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        private static bool TryParseHex8(string hex, out byte[] bytes)
        {
            bytes = new byte[8];
            string clean = hex.Trim();
            if (clean.Length != 16) return false;
            for (int i = 0; i < 8; i++)
            {
                if (!byte.TryParse(clean.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
                    return false;
            }
            return true;
        }

        private static int CountListedMembers(Snapshot s)
        {
            int n = 0;
            foreach (byte id in s.Save.Frontline) if (id != 0xff && id != 7) n++;
            foreach (byte id in s.Save.Backline) if (id != 0xff && id != 7) n++;
            return n;
        }

        private static string FormatBytes(byte[] arr)
        {
            var list = new List<string>();
            for (int i = 0; i < arr.Length; i++)
                if (arr[i] != 0xff) list.Add(arr[i].ToString(CultureInfo.InvariantCulture));
            return string.Join(",", list);
        }

        private static int FirstUnlockedRow(FormationState s, int start, int end)
        {
            for (int i = Math.Max(0, start); i < end && i < s.RowCount; i++)
                if (!s.IsLocked(i)) return i;
            return -1;
        }

        private static int LastUnlockedRow(FormationState s, int start, int end)
        {
            for (int i = Math.Min(end, s.RowCount) - 1; i >= Math.Max(0, start); i--)
                if (!s.IsLocked(i)) return i;
            return -1;
        }

        private static bool ListEquals(List<byte> a, List<byte> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private void Finish(bool pass, string why)
        {
            if (_done) return;
            _done = true;
            FormationView.RenderCost = null;
            FormationView.PumpCost = null;
            Debug.Log($"ffx selftest formation: {(pass ? "PASS" : "FAIL")} ({why})");
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return null;
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
