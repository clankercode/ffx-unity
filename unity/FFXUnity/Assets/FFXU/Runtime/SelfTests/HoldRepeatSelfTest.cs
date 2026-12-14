// FFXU (lane B359, hold-repeat): live self-test measuring directional hold-repeat delay, rate,
// acceleration, and single-tap invariance across every menu kind (Shop, Items, Abilities, Equipment,
// Sphere Grid list, Settings, Battle command/target lists, and Name entry grid).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.Field.ClickToMove;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.Battle.Overdrive;
using FFXU.Runtime.UI.FieldMenu;
using FFXU.Runtime.UI.Shop;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B359 (<c>--selftest-hold-repeat</c>): measures delay before first repeat, steady repeat rate,
    /// and total rows moved over a scripted hold (<c>--hold-seconds=2.0</c>) at ×1 and ×4 across every menu kind,
    /// plus single-tap invariance at ×8 (and optional 60 fps shop clip via <c>--hold-repeat-clip=DIR</c>).
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class HoldRepeatSelfTest : MonoBehaviour
    {
        private const int ScanUp = 0xc8;
        private const int ScanDown = 0xd0;
        private const int ScanConfirm = 0x1c;
        private const int ScanCancel = 0x2d;
        private const int ScanTalk = 0x2e;
        private const int ScanTriangle = 0x2f;
        private const int ScanR1 = 0x20;
        private const int ItemsOptionId = 0;
        private const int AbilitiesOptionId = 1;
        private const int EquipmentOptionId = 2;
        private const int SphereGridOptionId = 3;
        private const double StallSeconds = 5.0;

        private SelfTestInput? _input;
        private bool _done;
        private double _deadline;
        private double _holdSeconds = 2.0;
        private int _warpMap = -1;
        private int _actorId = -1;
        private int[] _shopChoices = new int[] { 1 };
        private int _battleField = 3, _battleGroup = 0, _battleForm = 0;
        private bool _walkCheck;
        private string? _clipDir;
        private double _clipSpeed = 4.0;
        private bool _clipOnly;
        private FrameClip? _clip;
        private bool _recording;
        private readonly List<string> _summary = new List<string>();
        private readonly List<string> _failures = new List<string>();
        private readonly byte[] _sgRecord = new byte[SphereGridPanel.Bytes];
        private readonly SphereGridPanel _sgPanel = new SphereGridPanel();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-hold-repeat") && GameSettings.Arg("selftest-hold-repeat") == null)
                return;
            new GameObject("HoldRepeat SelfTest").AddComponent<HoldRepeatSelfTest>();
        }

        private void Awake()
        {
            SelfTestInput.ApplyFrameCap(60);
            string? mode = GameSettings.Arg("selftest-hold-repeat");
            _clipOnly = string.Equals(mode, "clip", StringComparison.OrdinalIgnoreCase);
            if (double.TryParse(GameSettings.Arg("hold-seconds"), NumberStyles.Float, CultureInfo.InvariantCulture, out double hs) && hs > 0.2)
                _holdSeconds = hs;
            _warpMap = GameSettings.Int("shop-warp", -1);
            _actorId = GameSettings.Int("shop-actor", -1);
            _walkCheck = GameSettings.Flag("hold-repeat-walk");
            string? battleArg = GameSettings.Arg("battle");
            if (!string.IsNullOrEmpty(battleArg))
            {
                string[] bparts = battleArg!.Split(',');
                if (bparts.Length == 3
                    && int.TryParse(bparts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bf)
                    && int.TryParse(bparts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bg)
                    && int.TryParse(bparts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int bn))
                {
                    _battleField = bf; _battleGroup = bg; _battleForm = bn;
                }
            }
            string? ch = GameSettings.Arg("shop-choice");
            if (!string.IsNullOrEmpty(ch))
            {
                var list = new List<int>();
                foreach (string part in ch!.Split(','))
                    if (int.TryParse(part.Trim(), out int v) && v >= 0) list.Add(v);
                if (list.Count > 0) _shopChoices = list.ToArray();
            }
            string? clipRaw = GameSettings.Arg("hold-repeat-clip");
            if (!string.IsNullOrEmpty(clipRaw))
                _clipDir = Path.IsPathRooted(clipRaw) ? clipRaw : Path.Combine(Paths.Data, clipRaw);
            if (double.TryParse(GameSettings.Arg("hold-repeat-clip-speed"), NumberStyles.Float, CultureInfo.InvariantCulture, out double cs) && cs > 0)
                _clipSpeed = cs;
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            if (GameHost.Instance?.Game is { } g) g.SetSpeed(1.0);
            _input?.Dispose();
            _input = null;
        }

        private IEnumerator Run()
        {
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 240);
            _input = new SelfTestInput("HoldRepeatKb", "HoldRepeatPad");
            _input.EnsureKeyboard();
            _input.EnsurePad();

            // Wait for field control + warm PC menu.
            GameHost? host = null;
            Ui? ui = null;
            while (true)
            {
                host = GameHost.Instance;
                ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl
                    && !s.World.Battle && !s.World.MapLoading && !s.World.Fading
                    && s.Menus.MainMask == 0 && !s.Menus.EscMenu && !host.Game.IsPaused && ui.Pause.Warm)
                    break;
                if (Time.realtimeSinceStartupAsDouble > _deadline) { Finish(false, "timed out waiting for field ready"); yield break; }
                yield return null;
            }
            var game = host!.Game!;
            yield return _input.WaitSeconds(0.45);
            // Warm up gamepad registration.
            _input.SendPad(new GamepadState());
            yield return _input.WaitSeconds(0.2);

            // 0. Optional field walk check at x4 (verifies field walking is unaffected by menu repeat hooks)
            if (_walkCheck)
            {
                yield return MeasureFieldWalkAt4x(host, game);
                if (_done) yield break;
            }

            // 1. Shop Buy list (and optional 60 fps clip)
            if (_warpMap >= 0 || _actorId >= 0)
            {
                yield return MeasureShop(host, game, ui!);
                if (_done) yield break;
                if (_clipOnly)
                {
                    Finish(_failures.Count == 0, _failures.Count == 0 ? "shop clip captured" : string.Join("; ", _failures));
                    yield break;
                }
            }

            // 2-5. Triangle menu pages: Items, Abilities, Equipment, Sphere Grid list
            yield return MeasureTriangleMenus(host, game, ui!);
            if (_done) yield break;

            // 6. Settings (Esc > Settings > Graphics)
            yield return MeasureSettings(host, game, ui!);
            if (_done) yield break;

            // 7. Name entry grid (Gamepad D-pad Down on OSK)
            yield return MeasureNameEntry(host, game, ui!);
            if (_done) yield break;

            // 8. Battle command / submenu / target lists
            yield return MeasureBattle(host, game, ui!);
            if (_done) yield break;

            game.SetSpeed(1.0);
            foreach (string line in _summary) Debug.Log(line);
            if (_failures.Count > 0)
                Finish(false, $"{_failures.Count} failure(s): {string.Join("; ", _failures)}");
            else
                Finish(true, $"{_summary.Count} measurements recorded");
        }

        // ---- Measurement core ----

        private readonly struct HoldResult
        {
            public readonly int Steps;
            public readonly int Count;
            public readonly double FirstDelayMs;
            public readonly double SteadyHz;
            public readonly double AccelHz;
            public readonly double ClampedMs;
            public readonly string StepsMs;

            public HoldResult(int steps, int count, double firstDelayMs, double steadyHz, double accelHz, double clampedMs, string stepsMs)
            {
                Steps = steps; Count = count; FirstDelayMs = firstDelayMs;
                SteadyHz = steadyHz; AccelHz = accelHz; ClampedMs = clampedMs; StepsMs = stepsMs;
            }
        }

        private IEnumerator MeasureHold(
            string label,
            double speed,
            Func<int> readCursor,
            Func<int> readCount,
            bool usePad,
            bool isDown,
            int maxIndex,
            bool expectWraps) =>
            MeasureHoldCore(label, speed, readCursor, readCount, usePad, isDown, isDown ? Key.DownArrow : Key.UpArrow, maxIndex, expectWraps);

        private IEnumerator MeasureHoldKey(
            string label,
            double speed,
            Func<int> readCursor,
            Func<int> readCount,
            Key key,
            int maxIndex,
            bool expectWraps) =>
            MeasureHoldCore(label, speed, readCursor, readCount, usePad: false, isDown: true, key, maxIndex, expectWraps);

        private IEnumerator MeasureHoldCore(
            string label,
            double speed,
            Func<int> readCursor,
            Func<int> readCount,
            bool usePad,
            bool isDown,
            Key key,
            int maxIndex,
            bool expectWraps)
        {
            int startCursor = readCursor();
            int count = readCount();
            var stepTimesMs = new List<double>(64);
            var stepValues = new List<int>(64);
            int lastCursor = startCursor;
            double clampedMs = -1;

            double t0 = Time.realtimeSinceStartupAsDouble;
            if (usePad)
                _input!.SendPad(new GamepadState().WithButton(isDown ? GamepadButton.DpadDown : GamepadButton.DpadUp, true));
            else
                _input!.Press(key);

            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                double elapsedMs = (now - t0) * 1000.0;
                int cur = readCursor();
                if (cur != lastCursor)
                {
                    stepTimesMs.Add(elapsedMs);
                    stepValues.Add(cur);
                    lastCursor = cur;
                    if (!expectWraps && maxIndex > 0 && cur >= maxIndex && clampedMs < 0)
                        clampedMs = elapsedMs;
                }
                yield return null;
                if (Time.realtimeSinceStartupAsDouble - t0 >= _holdSeconds) break;
            }

            if (usePad) _input!.ReleasePad();
            else _input!.ReleaseKeys();

            // Settle 120 ms to catch any final in-flight tick.
            double settleUntil = Time.realtimeSinceStartupAsDouble + 0.12;
            while (Time.realtimeSinceStartupAsDouble < settleUntil)
                yield return null;

            int steps = stepTimesMs.Count;
            double firstDelayMs = steps >= 2 ? stepTimesMs[1] - stepTimesMs[0] : -1;
            double steadyHz = 0;
            double accelHz = 0;
            if (steps >= 3)
            {
                // Steady rate from first repeat (index 1) to last step before 1.0s (or end).
                int midEnd = steps - 1;
                for (int i = 2; i < steps; i++)
                {
                    if (stepTimesMs[i] > 1050.0) { midEnd = i - 1; break; }
                }
                if (midEnd >= 2)
                {
                    double dt = (stepTimesMs[midEnd] - stepTimesMs[1]) / 1000.0;
                    if (dt > 0.01) steadyHz = (midEnd - 1) / dt;
                }
                // Overall repeat rate from first repeat to final step.
                double totalDt = (stepTimesMs[steps - 1] - stepTimesMs[1]) / 1000.0;
                if (totalDt > 0.01 && steadyHz <= 0) steadyHz = (steps - 2) / totalDt;

                // Post-1.0s rate (acceleration window).
                int postStart = -1;
                for (int i = 1; i < steps; i++)
                    if (stepTimesMs[i] >= 1000.0) { postStart = i; break; }
                if (postStart >= 0 && steps - 1 > postStart)
                {
                    double postDt = (stepTimesMs[steps - 1] - stepTimesMs[postStart]) / 1000.0;
                    if (postDt > 0.05) accelHz = (steps - 1 - postStart) / postDt;
                }
            }

            var sb = new StringBuilder();
            for (int i = 0; i < Math.Min(steps, 16); i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(stepTimesMs[i].ToString("0", CultureInfo.InvariantCulture));
            }
            if (steps > 16) sb.Append(",...");

            string line = string.Format(
                CultureInfo.InvariantCulture,
                "ffx hold-repeat: {0} x{1:0.#} count={2} start={3} end={4} steps={5} first_ms={6:0.0} steady_hz={7:0.00} accel_hz={8:0.00} clamped_ms={9:0.0} t=[{10}]",
                label, speed, count, startCursor, lastCursor, steps, firstDelayMs, steadyHz, accelHz, clampedMs, sb);
            Debug.Log(line);
            _summary.Add(line);
        }

        private IEnumerator MeasureSingleTap(string label, double speed, FfxGame game, Func<int> readCursor, int expectedDelta = 1)
        {
            game.SetSpeed(speed);
            yield return _input!.WaitSeconds(0.2);
            int c0 = readCursor();
            yield return _input.Tap(Key.DownArrow, 0.10, 0.08);
            yield return _input.WaitSeconds(0.18);
            int c1 = readCursor();
            int delta = c1 - c0;
            bool ok = delta == expectedDelta;
            string line = string.Format(
                CultureInfo.InvariantCulture,
                "ffx hold-repeat: tap {0} x{1:0.#} 100ms: cursor {2}->{3} delta={4} (want {5}) {6}",
                label, speed, c0, c1, delta, expectedDelta, ok ? "OK" : "FAIL");
            Debug.Log(line);
            _summary.Add(line);
            if (!ok) _failures.Add($"tap {label} x{speed:0.#} delta={delta} want={expectedDelta}");
        }

        // ---- 1. Shop ----

        private IEnumerator MeasureShop(GameHost host, FfxGame game, Ui ui)
        {
            var snap = host.View.Current!;
            if (_warpMap >= 0 && snap.World.Map != _warpMap)
            {
                if (!game.RequestMapJump(_warpMap, 0))
                { Finish(false, $"RequestMapJump({_warpMap}) failed: {game.LastError}"); yield break; }
                double warpDeadline = Time.realtimeSinceStartupAsDouble + 16.0;
                while (!WarpWait.IsReady(host, _warpMap, requireControl: true)
                    || host.View.Current is not { } ws || !ws.Save.Valid || ws.World.Fading)
                {
                    if (Time.realtimeSinceStartupAsDouble > warpDeadline) { Finish(false, $"warp {_warpMap} timed out"); yield break; }
                    yield return null;
                }
                yield return _input!.WaitSeconds(0.45);
                snap = host.View.Current!;
            }

            if (_actorId >= 0)
            {
                yield return WalkToActor(host, snap, _actorId);
                if (_done) yield break;
            }

            yield return OpenShop(host, ui);
            if (_done) yield break;

            var shop = ui.Shop;
            // Enter Buy list.
            yield return TapUntil(host, ScanConfirm, "enter shop BuyList",
                () => shop.State.Page == ShopPage.BuyList && shop.State.InputReady);
            if (_done) yield break;
            yield return _input!.WaitSeconds(0.25);

            if (_clipOnly && !string.IsNullOrEmpty(_clipDir))
            {
                yield return ResetCursorToZero(host, game, () => shop.State.ListCursor, () => shop.State.InputReady && !shop.State.ListScrolling);
                game.SetSpeed(_clipSpeed);
                yield return _input.WaitSeconds(0.25);
                StartRecording(host, _clipDir!, 360);
                yield return _input.WaitSeconds(0.3);
                yield return MeasureHold("shop-buy-clip", _clipSpeed, () => shop.State.ListCursor, () => shop.State.Buy.Count, false, true, shop.State.Buy.Count - 1, false);
                yield return _input.WaitSeconds(0.3);
                yield return MeasureHold("shop-buy-clip-up", _clipSpeed, () => shop.State.ListCursor, () => shop.State.Buy.Count, false, false, 0, false);
                yield return StopRecording();
                Debug.Log($"ffx hold-repeat: clip frames={_clip?.Frames} skipped={_clip?.Skipped} dir={_clipDir}");
                game.SetSpeed(1.0);
                yield return CloseShop(host, ui);
                yield break;
            }

            foreach (double speed in new[] { 1.0, 4.0 })
            {
                yield return ResetCursorToZero(host, game, () => shop.State.ListCursor, () => shop.State.InputReady && !shop.State.ListScrolling);
                game.SetSpeed(speed);
                yield return _input.WaitSeconds(0.25);
                yield return MeasureHold("shop-buy", speed, () => shop.State.ListCursor, () => shop.State.Buy.Count, false, true, shop.State.Buy.Count - 1, false);
            }

            // Single tap at x8 in shop.
            yield return ResetCursorToZero(host, game, () => shop.State.ListCursor, () => shop.State.InputReady && !shop.State.ListScrolling);
            yield return MeasureSingleTap("shop-buy", 8.0, game, () => shop.State.ListCursor, 1);

            // Optional clip if requested alongside full run.
            if (!string.IsNullOrEmpty(_clipDir))
            {
                yield return ResetCursorToZero(host, game, () => shop.State.ListCursor, () => shop.State.InputReady && !shop.State.ListScrolling);
                game.SetSpeed(_clipSpeed);
                yield return _input.WaitSeconds(0.25);
                StartRecording(host, _clipDir!, 360);
                yield return _input.WaitSeconds(0.25);
                yield return MeasureHold("shop-buy-clip", _clipSpeed, () => shop.State.ListCursor, () => shop.State.Buy.Count, false, true, shop.State.Buy.Count - 1, false);
                yield return StopRecording();
                Debug.Log($"ffx hold-repeat: clip frames={_clip?.Frames} skipped={_clip?.Skipped} dir={_clipDir}");
            }

            game.SetSpeed(1.0);
            yield return CloseShop(host, ui);
        }

        // ---- 2-5. Triangle menus ----

        private IEnumerator MeasureTriangleMenus(GameHost host, FfxGame game, Ui ui)
        {
            game.SetSpeed(1.0);
            yield return TapUntil(host, ScanTriangle, "open Triangle menu",
                () => ui.Field.MainOpen && (host.View.Current?.Menus.MainOptionList.Count ?? 0) > 0);
            if (_done) yield break;
            yield return _input!.WaitSeconds(0.35);

            // 2. Items
            yield return SelectMainOption(host, ItemsOptionId, "open Items", () => ui.Field.ItemsPage.Open && ui.Field.ItemsPage.State.InputReady);
            if (!_done && ui.Field.ItemsPage.Open)
            {
                var items = ui.Field.ItemsPage;
                // Enter Use list from top bar.
                if (items.State.Focus == ItemsFocus.Bar)
                    yield return TapUntil(host, ScanConfirm, "enter Items Use list", () => items.State.Focus == ItemsFocus.ItemListUse && items.State.InputReady);
                if (!_done && items.State.Focus == ItemsFocus.ItemListUse && items.State.ListTotal >= 4)
                {
                    foreach (double speed in new[] { 1.0, 4.0 })
                    {
                        yield return ResetCursorToZero(host, game, () => items.State.ListCursor, () => items.State.InputReady && !items.State.ListScrolling);
                        game.SetSpeed(speed);
                        yield return _input.WaitSeconds(0.25);
                        int maxDown = items.State.ListTotal - 2;
                        yield return MeasureHold("items", speed, () => items.State.ListCursor, () => items.State.ListTotal, false, true, maxDown, false);
                    }
                    // Single tap at x8 (2-column list: Down moves by +2).
                    yield return ResetCursorToZero(host, game, () => items.State.ListCursor, () => items.State.InputReady && !items.State.ListScrolling);
                    yield return MeasureSingleTap("items", 8.0, game, () => items.State.ListCursor, 2);
                }
                game.SetSpeed(1.0);
                yield return BackToMainMenu(host, ui);
                if (_done) yield break;
            }

            // 3. Abilities
            AbilitiesPage? abil = null;
            for (int i = 0; i < ui.Field.Pages.Count; i++)
                if (ui.Field.Pages[i] is AbilitiesPage ap) { abil = ap; break; }
            if (abil != null)
            {
                yield return SelectMainOption(host, AbilitiesOptionId, "open Abilities",
                    () => (ui.Field.Picker.CardsOpen && ui.Field.Picker.State.InputReady) || (abil.Open && abil.State.ListReady));
                if (!_done && ui.Field.Picker.CardsOpen)
                {
                    yield return TapUntil(host, ScanConfirm, "pick character for Abilities", () => abil.Open && abil.State.ListReady);
                }
                if (!_done && abil.Open)
                {
                    // Cycle with R1 if current member has few abilities.
                    int bestCount = abil.State.RowCount;
                    for (int k = 0; k < 6 && bestCount < 16; k++)
                    {
                        host.TapUpdatesIfIdle(ScanR1, 2);
                        yield return _input.WaitSeconds(0.35);
                        if (abil.State.RowCount > bestCount) bestCount = abil.State.RowCount;
                    }
                    if (abil.State.RowCount >= 4)
                    {
                        foreach (double speed in new[] { 1.0, 4.0 })
                        {
                            yield return ResetCursorToZero(host, game, () => abil.State.Cursor, () => abil.State.ListReady);
                            game.SetSpeed(speed);
                            yield return _input.WaitSeconds(0.25);
                            yield return MeasureHold("abilities", speed, () => abil.State.Cursor, () => abil.State.RowCount, false, true, abil.State.RowCount - 2, false);
                        }
                    }
                    game.SetSpeed(1.0);
                    yield return BackToMainMenu(host, ui);
                    if (_done) yield break;
                }
            }

            // 4. Equipment
            var equip = ui.Field.Equipment;
            yield return SelectMainOption(host, EquipmentOptionId, "open Equipment",
                () => (ui.Field.Picker.CardsOpen && ui.Field.Picker.State.InputReady) || (equip.Open && equip.State.InputReady));
            if (!_done && ui.Field.Picker.CardsOpen)
                yield return TapUntil(host, ScanConfirm, "pick character for Equipment", () => equip.Open && equip.State.InputReady);
            if (!_done && equip.Open)
            {
                // Open Weapon list.
                yield return TapUntil(host, ScanConfirm, "open Equipment Weapon list", () => equip.State.ListOpen && equip.State.InputReady);
                if (!_done && equip.State.ListOpen && equip.State.ListCount >= 3)
                {
                    foreach (double speed in new[] { 1.0, 4.0 })
                    {
                        yield return ResetCursorToZero(host, game, () => equip.State.ListCursor, () => equip.State.InputReady && !equip.State.ListScrolling);
                        game.SetSpeed(speed);
                        yield return _input.WaitSeconds(0.25);
                        yield return MeasureHold("equipment", speed, () => equip.State.ListCursor, () => equip.State.ListCount, false, true, equip.State.ListCount - 1, false);
                    }
                }
                game.SetSpeed(1.0);
                yield return BackToMainMenu(host, ui);
                if (_done) yield break;
            }

            // 5. Sphere Grid list (ItemsPanel)
            bool hasSg = false;
            var menuSnap = host.View.Current!;
            for (int i = 0; i < menuSnap.Menus.MainOptionList.Count; i++)
                if (menuSnap.Menus.MainOptionList[i].Id == SphereGridOptionId) { hasSg = true; break; }
            if (hasSg)
            {
                yield return SelectMainOption(host, SphereGridOptionId, "open Sphere Grid",
                    () => host.View.Current is { SphereGrid: { Open: true } });
                if (!_done && host.View.Current is { SphereGrid: { Open: true } })
                {
                    yield return _input.WaitSeconds(0.5);
                    yield return TapUntil(host, ScanConfirm, "open SG CommandPanel",
                        () => ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.CommandPanel);
                    if (!_done && ReadSpherePanel(game) && _sgPanel.Panel == SphereGridPanel.CommandPanel)
                    {
                        // Move to Use (row 1) and Confirm -> ItemsPanel.
                        if (_sgPanel.Cursor == 0)
                        {
                            host.TapUpdatesIfIdle(ScanDown, 2);
                            yield return _input.WaitSeconds(0.25);
                        }
                        yield return TapUntil(host, ScanConfirm, "open SG ItemsPanel",
                            () => ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.ItemsPanel);
                        if (!_done && ReadSpherePanel(game) && _sgPanel.Panel == SphereGridPanel.ItemsPanel && _sgPanel.Count >= 3)
                        {
                            foreach (double speed in new[] { 1.0, 4.0 })
                            {
                                yield return ResetCursorToZero(host, game, () => { ReadSpherePanel(game); return _sgPanel.Cursor; }, () => true);
                                game.SetSpeed(speed);
                                yield return _input.WaitSeconds(0.25);
                                yield return MeasureHold("sphere-grid-list", speed, () => { ReadSpherePanel(game); return _sgPanel.Cursor; }, () => { ReadSpherePanel(game); return _sgPanel.Count; }, false, true, _sgPanel.Count - 1, false);
                            }
                        }
                    }
                    // Exit Sphere Grid cleanly.
                    game.SetSpeed(1.0);
                    double exitDeadline = Time.realtimeSinceStartupAsDouble + 12.0;
                    while (host.View.Current is { SphereGrid: { Open: true } } && Time.realtimeSinceStartupAsDouble < exitDeadline)
                    {
                        if (ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.ConfirmPanel)
                            host.TapUpdatesIfIdle(ScanConfirm, 2);
                        else
                            host.TapUpdatesIfIdle(ScanCancel, 2);
                        yield return _input.WaitSeconds(0.4);
                    }
                    yield return _input.WaitSeconds(0.35);
                }
            }

            // Close Triangle menu cleanly back to field.
            game.SetSpeed(1.0);
            double closeDeadline = Time.realtimeSinceStartupAsDouble + 10.0;
            while (host.View.Current is { Menus: { MainMask: > 0 } } && Time.realtimeSinceStartupAsDouble < closeDeadline)
            {
                host.TapUpdatesIfIdle(ScanCancel, 2);
                yield return _input.WaitSeconds(0.3);
            }
            yield return _input.WaitSeconds(0.3);
        }

        // ---- 6. Settings (OptionsPanel) ----

        private IEnumerator MeasureSettings(GameHost host, FfxGame game, Ui ui)
        {
            foreach (double speed in new[] { 1.0, 4.0 })
            {
                game.SetSpeed(speed);
                ui.Pause.Open(host, game, settings: true);
                yield return _input!.WaitSeconds(0.15);
                ui.Pause.SetCategoryForTest(OptionsPanel.GraphicsPage);
                yield return _input.WaitSeconds(0.1);
                // Enter rows with Right.
                yield return _input.Tap(Key.RightArrow, 0.06, 0.08);
                yield return _input.WaitSeconds(0.1);
                yield return MeasureHold("settings", speed,
                    () => ui.Pause.Options.SelectedRowForTest,
                    () => ui.Pause.Options.RowCountForTest,
                    false, true, ui.Pause.Options.RowCountForTest - 1, expectWraps: true);
                ui.Pause.Resume();
                yield return _input.WaitSeconds(0.2);
            }
            game.SetSpeed(1.0);
        }

        // ---- 7. Name Entry Grid ----

        private IEnumerator MeasureNameEntry(GameHost host, FfxGame game, Ui ui)
        {
            var chars = new string[48];
            for (int i = 0; i < 26; i++) chars[i] = ((char)('A' + i)).ToString();
            for (int i = 0; i < 22; i++) chars[26 + i] = ((char)('a' + i)).ToString();
            var session = new NameEntrySession
            {
                target = 0,
                max_chars = 8,
                language = "us",
                default_name = "Tidus",
                current_name = "Tidus",
                pages = new[] { new NameEntryPage { label = "ABC", chars = chars } },
            };
            foreach (double speed in new[] { 1.0, 4.0 })
            {
                game.SetSpeed(speed);
                ui.NameEntry.OpenManual(host, session, (uint _, string _, out string err) => { err = ""; return false; });
                yield return _input!.WaitSeconds(0.15);
                // First tap enters pad mode at row 0 -> row 1; start measuring directly from initial Down hold.
                yield return MeasureHold("name-entry", speed,
                    () => ui.NameEntry.KeyIndexForTest,
                    () => ui.NameEntry.KeyCountForTest,
                    usePad: true, isDown: true, maxIndex: ui.NameEntry.KeyCountForTest - 1, expectWraps: true);
                ui.NameEntry.CancelManual();
                yield return _input.WaitSeconds(0.2);
            }
            game.SetSpeed(1.0);
        }

        private static bool TryPlayerPoint(Snapshot s, out Vector3 point)
        {
            for (int i = 0; i < s.Actors.Count; i++)
            {
                if (s.Actors[i].Player) { point = GameStateView.FieldPoint(s.Actors[i].Position); return true; }
            }
            point = Vector3.zero;
            return false;
        }

        private IEnumerator MeasureFieldWalkAt4x(GameHost host, FfxGame game)
        {
            var s0 = host.View.Current!;
            if (!TryPlayerPoint(s0, out Vector3 p0))
            { Finish(false, "field-walk x4: player actor not found"); yield break; }
            game.SetSpeed(4.0);
            yield return _input!.WaitSeconds(0.2);

            double t0 = Time.realtimeSinceStartupAsDouble;
            _input.Press(Key.UpArrow);
            double dist = 0;
            Vector3 prev = p0;
            int movedFrames = 0;
            while (Time.realtimeSinceStartupAsDouble - t0 < 1.2)
            {
                var s = host.View.Current;
                if (s != null && TryPlayerPoint(s, out Vector3 cur))
                {
                    double step = Vector3.Distance(prev, cur);
                    if (step > 0.001) { dist += step; movedFrames++; prev = cur; }
                }
                yield return null;
            }
            _input.ReleaseKeys();
            yield return _input.WaitSeconds(0.2);
            game.SetSpeed(1.0);
            yield return _input.WaitSeconds(0.2);

            bool ok = dist >= 5.0 && movedFrames >= 10;
            string line = string.Format(
                CultureInfo.InvariantCulture,
                "ffx hold-repeat: field-walk x4 1.2s: dist={0:0.00} moved_frames={1} map={2} {3}",
                dist, movedFrames, s0.World.Map, ok ? "OK" : "FAIL");
            Debug.Log(line);
            _summary.Add(line);
            if (!ok) _failures.Add($"field-walk x4 dist={dist:0.00} moved_frames={movedFrames}");
        }

        // ---- 8. Battle command & target lists ----

        private IEnumerator MeasureBattle(GameHost host, FfxGame game, Ui ui)
        {
            game.SetSpeed(1.0);
            if (!game.RequestBattle(_battleField, _battleGroup, _battleForm))
            { Finish(false, $"RequestBattle({_battleField},{_battleGroup},{_battleForm}) failed: {game.LastError}"); yield break; }

            double btlDeadline = Time.realtimeSinceStartupAsDouble + 25.0;
            while (true)
            {
                var s = host.View.Current;
                if (s != null && s.World.Battle)
                {
                    if (s.Messages.Count > 0) host.TapUpdatesIfIdle(ScanConfirm, 2);
                    var list = BattleData.Shared.View.List;
                    if (s.Menus.BattleWindow != 0 && s.Menus.BattleDepth == 0
                        && BattleData.Shared.View.ActingActor == BattleView.NoActor
                        && list.Open && list.Count >= 2)
                        break;
                }
                if (Time.realtimeSinceStartupAsDouble > btlDeadline) { Finish(false, "timed out waiting for battle menu"); yield break; }
                yield return null;
            }
            yield return _input!.WaitSeconds(0.4);

            // Battle depth-0 command list (wraps around).
            foreach (double speed in new[] { 1.0, 4.0 })
            {
                yield return ResetCursorToZero(host, game, () => BattleCursor(host.View.Current!), () => true);
                game.SetSpeed(speed);
                yield return _input.WaitSeconds(0.2);
                yield return MeasureHold("battle-cmd", speed,
                    () => BattleCursor(host.View.Current!),
                    () => BattleData.Shared.View.List.Count,
                    false, true, BattleData.Shared.View.List.Count - 1, expectWraps: true);
            }

            // Single tap at x8 on battle command list.
            yield return ResetCursorToZero(host, game, () => BattleCursor(host.View.Current!), () => true);
            yield return MeasureSingleTap("battle-cmd", 8.0, game, () => BattleCursor(host.View.Current!), 1);

            // Enter Attack -> Target list (depth 0 row 0 -> Confirm).
            game.SetSpeed(1.0);
            yield return ResetCursorToZero(host, game, () => BattleCursor(host.View.Current!), () => true);
            yield return TapUntil(host, ScanConfirm, "open battle target",
                () => host.View.Current is { Menus: { BattleTarget: { Open: true } } });
            if (!_done && host.View.Current is { Menus: { BattleTarget: { Open: true } } })
            {
                // Detect which axis cycles targets for this battle camera (Down for kind 0/1, Right for kind 2/3).
                Key targetKey = Key.DownArrow;
                int cBefore = host.View.Current?.Menus.BattleTarget.Cursor ?? -1;
                yield return _input.Tap(Key.DownArrow, 0.08, 0.08);
                yield return _input.WaitSeconds(0.15);
                if ((host.View.Current?.Menus.BattleTarget.Cursor ?? -1) == cBefore)
                    targetKey = Key.RightArrow;

                foreach (double speed in new[] { 1.0, 4.0 })
                {
                    game.SetSpeed(speed);
                    yield return _input.WaitSeconds(0.2);
                    yield return MeasureHoldKey("battle-target", speed,
                        () => host.View.Current?.Menus.BattleTarget.Cursor ?? -1,
                        () => 3,
                        targetKey, 2, expectWraps: true);
                }
                game.SetSpeed(1.0);
                yield return TapUntil(host, ScanCancel, "close battle target",
                    () => host.View.Current is { Menus: { BattleTarget: { Open: false } } });
            }

            // Also measure a depth-1 submenu (e.g. Skill / Magic / Item) if present.
            int subRow = FindBattleSubmenuRow();
            if (subRow >= 1)
            {
                game.SetSpeed(1.0);
                yield return ResetCursorToZero(host, game, () => BattleCursor(host.View.Current!), () => true);
                for (int r = 0; r < subRow; r++)
                {
                    host.TapUpdatesIfIdle(ScanDown, 2);
                    yield return _input.WaitSeconds(0.18);
                }
                yield return TapUntil(host, ScanConfirm, "open battle submenu",
                    () => host.View.Current is { Menus: { BattleDepth: >= 1 } } && BattleData.Shared.View.List.Count >= 2);
                if (!_done && host.View.Current is { Menus: { BattleDepth: >= 1 } })
                {
                    foreach (double speed in new[] { 1.0, 4.0 })
                    {
                        yield return ResetCursorToZero(host, game, () => BattleCursor(host.View.Current!), () => true);
                        game.SetSpeed(speed);
                        yield return _input.WaitSeconds(0.2);
                        yield return MeasureHold("battle-sub", speed,
                            () => BattleCursor(host.View.Current!),
                            () => BattleData.Shared.View.List.Count,
                            false, true, BattleData.Shared.View.List.Count - 1, expectWraps: true);
                    }
                }
            }
        }

        // ---- Navigation helpers ----

        private static int BattleCursor(Snapshot s)
        {
            var list = BattleData.Shared.View.List;
            return list.Open && list.Depth == s.Menus.BattleDepth && list.Count > 0 ? list.Cursor : s.Menus.BattleCursor;
        }

        private static int FindBattleSubmenuRow()
        {
            var list = BattleData.Shared.View.List;
            if (!list.Open || list.Depth != 0) return -1;
            for (int i = 1; i < list.Count; i++)
                if (!list.Cells[i].Blank && !list.Cells[i].Locked) return i;
            return -1;
        }

        private bool ReadSpherePanel(FfxGame game)
        {
            int n = game.SphereGridPanel(_sgRecord);
            return n > 0 && _sgPanel.Parse(_sgRecord, n);
        }

        private IEnumerator ResetCursorToZero(GameHost host, FfxGame game, Func<int> readCursor, Func<bool> ready)
        {
            game.SetSpeed(1.0);
            yield return _input!.WaitSeconds(0.15);
            double limit = Time.realtimeSinceStartupAsDouble + 10.0;
            while (readCursor() > 0 && Time.realtimeSinceStartupAsDouble < limit)
            {
                if (ready())
                {
                    host.TapUpdatesIfIdle(ScanUp, 2);
                    yield return _input.WaitSeconds(0.08);
                }
                else yield return null;
            }
            yield return _input.WaitSeconds(0.22);
        }

        private IEnumerator SelectMainOption(GameHost host, int optionId, string what, Func<bool> opened)
        {
            var snap = host.View.Current;
            if (snap == null) yield break;
            int idx = -1;
            for (int i = 0; i < snap.Menus.MainOptionList.Count; i++)
                if (snap.Menus.MainOptionList[i].Id == optionId) { idx = i; break; }
            if (idx < 0) { Debug.Log($"ffx hold-repeat: option id {optionId} not unlocked, skipping {what}"); yield break; }

            double moveDeadline = Time.realtimeSinceStartupAsDouble + 8.0;
            while (host.View.Current is { Menus: { MainCursor: var c } } && c != idx)
            {
                if (Time.realtimeSinceStartupAsDouble > moveDeadline) { Finish(false, $"stuck moving to option {optionId}"); yield break; }
                host.TapUpdatesIfIdle(c < idx ? ScanDown : ScanUp, 2);
                yield return _input!.WaitSeconds(0.18);
            }
            yield return TapUntil(host, ScanConfirm, what, opened);
            yield return _input!.WaitSeconds(0.25);
        }

        private IEnumerator BackToMainMenu(GameHost host, Ui ui)
        {
            double limit = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ui.Field.MainOpen || ui.Field.AnyPageOpen || ui.Field.Picker.CardsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble > limit) { Finish(false, "timed out returning to Triangle main menu"); yield break; }
                host.TapUpdatesIfIdle(ScanCancel, 2);
                yield return _input!.WaitSeconds(0.32);
            }
            yield return _input!.WaitSeconds(0.25);
        }

        private IEnumerator TapUntil(GameHost host, int scan, string what, Func<bool> done)
        {
            double limit = Math.Min(_deadline, Time.realtimeSinceStartupAsDouble + 12.0);
            double nextTap = 0;
            while (!done())
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > limit) { Finish(false, $"timed out waiting for {what}"); yield break; }
                if (now >= nextTap && host.TapUpdatesIfIdle(scan, 2))
                    nextTap = now + 0.35;
                yield return null;
            }
        }

        private IEnumerator WalkToActor(GameHost host, Snapshot s0, int actorId)
        {
            var ctrl = ClickToMoveController.Instance;
            if (ctrl == null) { Finish(false, "ClickToMoveController null"); yield break; }
            ctrl.WarmUpNow();
            double navUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (!ctrl.HasNav && Time.realtimeSinceStartupAsDouble < navUntil) yield return null;
            if (!ctrl.HasNav) { Finish(false, $"walk mesh not loaded for {s0.World.Level}"); yield break; }
            ctrl.WarmUpNow();

            int targetSlot = -1;
            Vector3 goal = Vector3.zero;
            for (int i = 0; i < s0.Actors.Count; i++)
            {
                if (s0.Actors[i].Id == actorId)
                {
                    targetSlot = s0.Actors[i].Slot;
                    goal = GameStateView.FieldPoint(s0.Actors[i].Position);
                    break;
                }
            }
            if (targetSlot < 0) { Finish(false, $"actor {actorId} not found in {s0.World.Level}"); yield break; }

            bool hasTalk = false;
            TalkTargetInfo bestTalk = default;
            for (int i = 0; i < ctrl.TalkTargetCount; i++)
            {
                var t = ctrl.GetTalkTarget(i);
                if (t.ActorSlot == targetSlot) { bestTalk = t; hasTalk = true; break; }
            }
            bool started = hasTalk ? ctrl.StartWalkToTalkTarget(bestTalk) : ctrl.StartWalkToWorldPoint(goal);
            if (!started) { Finish(false, $"walk to actor {actorId} failed to start"); yield break; }

            double walkDeadline = Time.realtimeSinceStartupAsDouble + 20.0;
            while (ctrl.IsWalking)
            {
                if (Time.realtimeSinceStartupAsDouble > walkDeadline) { ctrl.StopWalk(WalkCancelReason.Stuck); Finish(false, "walk to actor timed out"); yield break; }
                yield return null;
            }
            yield return _input!.WaitSeconds(0.3);
        }

        private IEnumerator OpenShop(GameHost host, Ui ui)
        {
            double limit = Math.Min(_deadline, Time.realtimeSinceStartupAsDouble + 25.0);
            double nextTap = 0;
            bool choiceWasShown = false;
            double choiceReadyAt = 0;
            int choiceStep = 0;
            string lastSig = "";

            while (!ui.Shop.Open || !ui.Shop.State.Ready)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > limit) { Finish(false, "shop did not open"); yield break; }
                var snap = host.View.Current;
                if (snap == null) { yield return null; continue; }

                var choices = ui.Messages.Choices;
                if (choices != null && choices.Shown && choices.Cursor >= 0)
                {
                    var sb = new StringBuilder();
                    for (int i = 0; i < choices.ShownRows; i++) sb.Append('[').Append(i).Append("]=").Append(choices.RowText(i)).Append(' ');
                    string sig = sb.ToString();
                    if (!choiceWasShown || sig != lastSig)
                    {
                        if (choiceWasShown) choiceStep++;
                        choiceWasShown = true;
                        lastSig = sig;
                        choiceReadyAt = now + 0.45;
                    }
                    if (now >= choiceReadyAt && now >= nextTap)
                    {
                        int want = choiceStep < _shopChoices.Length ? _shopChoices[choiceStep] : _shopChoices[_shopChoices.Length - 1];
                        if (want >= choices.ShownRows) want = Math.Max(0, choices.ShownRows - 1);
                        if (choices.Cursor < want) { if (SelfTestInput.TapIfIdle(host, ScanDown, 2)) nextTap = now + 0.25; }
                        else if (choices.Cursor > want) { if (SelfTestInput.TapIfIdle(host, ScanUp, 2)) nextTap = now + 0.25; }
                        else { if (SelfTestInput.TapIfIdle(host, ScanConfirm, 2)) nextTap = now + 0.55; }
                    }
                }
                else
                {
                    if (choiceWasShown) { choiceWasShown = false; lastSig = ""; choiceStep++; }
                    if (now >= nextTap && SelfTestInput.TapIfIdle(host, snap.Messages.Count > 0 ? ScanConfirm : ScanTalk, 2))
                        nextTap = now + 0.4;
                }
                yield return null;
            }
            double readyLimit = Time.realtimeSinceStartupAsDouble + StallSeconds;
            while (!ui.Shop.State.InputReady && Time.realtimeSinceStartupAsDouble < readyLimit) yield return null;
        }

        private IEnumerator CloseShop(GameHost host, Ui ui)
        {
            double start = Time.realtimeSinceStartupAsDouble;
            double nextTap = 0;
            while (ui.Shop.Open || ((host.View.Current?.Menus.MainMask ?? 0) & ShopState.ShopMask) != 0)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now - start > 8.0) { Finish(false, "shop did not close"); yield break; }
                if (now >= nextTap && (!ui.Shop.Open || ui.Shop.State.InputReady) && SelfTestInput.TapIfIdle(host, ScanCancel, 2))
                    nextTap = now + 0.35;
                yield return null;
            }
            yield return _input!.WaitSeconds(0.25);
            // Dismiss any post-shop NPC dialogue/choice menu (e.g. Monster Arena Keeper) until field control returns.
            double ctrlStart = Time.realtimeSinceStartupAsDouble;
            double nextDismiss = 0;
            while (Time.realtimeSinceStartupAsDouble - ctrlStart < 10.0)
            {
                var snap = host.View.Current;
                if (snap != null && snap.World.PlayerControl && snap.Messages.Count == 0 && (ui.Messages.Choices == null || !ui.Messages.Choices.Shown))
                    break;
                double now = Time.realtimeSinceStartupAsDouble;
                if (now >= nextDismiss)
                {
                    var choices = ui.Messages.Choices;
                    if (choices != null && choices.Shown && choices.ShownRows > 0)
                    {
                        int lastRow = choices.ShownRows - 1;
                        if (choices.Cursor < lastRow) { if (SelfTestInput.TapIfIdle(host, ScanDown, 2)) nextDismiss = now + 0.18; }
                        else { if (SelfTestInput.TapIfIdle(host, ScanConfirm, 2)) nextDismiss = now + 0.35; }
                    }
                    else if (SelfTestInput.TapIfIdle(host, ScanCancel, 2))
                    {
                        nextDismiss = now + 0.30;
                    }
                }
                yield return null;
            }
            yield return _input.WaitSeconds(0.25);
        }

        private void StartRecording(GameHost host, string dir, int maxFrames)
        {
            _clip = new FrameClip(dir, maxFrames);
            _recording = true;
            StartCoroutine(RecordLoop(host));
        }

        private IEnumerator RecordLoop(GameHost host)
        {
            var eof = new WaitForEndOfFrame();
            while (_recording && _clip != null && !_done)
            {
                yield return eof;
                if (_recording && _clip != null)
                    _clip.Frame(host.View.Current?.Update ?? 0);
            }
        }

        private IEnumerator StopRecording()
        {
            _recording = false;
            if (_clip == null) yield break;
            double waitUntil = Time.realtimeSinceStartupAsDouble + 10.0;
            while (_clip.Pending > 0 && Time.realtimeSinceStartupAsDouble < waitUntil)
                yield return null;
            _clip.Close();
        }

        private void Finish(bool ok, string why)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-hold-repeat: {why})");
#if !UNITY_EDITOR
            SelfTestExit.Quit(ok ? 0 : 1);
#endif
        }
    }
}
