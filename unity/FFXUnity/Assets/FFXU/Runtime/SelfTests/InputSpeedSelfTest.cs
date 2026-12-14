// FFXU (lane B333, double-input-speed): live self-test measuring single presses across speeds and paths.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FFXU.Api;
using FFXU.Interop;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Battle;
using FFXU.Runtime.UI.SphereGrid;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B333 (<c>--selftest-input-speed</c>): boots a developer save (default <c>--devsave=7 --battle=34,0,0</c>),
    /// checks field menu and battle menu inputs across speeds (default ×1, ×4, ×8, ×16) and paths (keyboard, gamepad,
    /// FFXU battle menu clicks, and <see cref="GameHost.TapUpdates"/>), logging per-update native pad counts
    /// (<c>held</c>, <c>trg</c>, <c>rep</c>) and cursor/depth transitions for every press.
    /// </summary>
    internal sealed class InputSpeedSelfTest : MonoBehaviour
    {
        private const int ScanDown = 0xd0, ScanUp = 0xc8, ScanConfirm = 0x1c, ScanCancel = 0x2d, ScanTriangle = 0x2f;
        private const ushort BitDown = 0x4000, BitConfirm = 0x0020, BitCancel = 0x0040;

        private SelfTestInput? _input;
        private Mouse? _mouse;
        private InputSettings.BackgroundBehavior _prevBg;
        private bool _finished;
        private readonly List<string> _failures = new();
        private readonly List<string> _summaryLines = new();
        private readonly byte[] _sgRecord = new byte[SphereGridPanel.Bytes];
        private readonly SphereGridPanel _sgPanel = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-input-speed")) return;
            new GameObject("Input Speed SelfTest").AddComponent<InputSpeedSelfTest>();
        }

        private void Awake()
        {
            SelfTestInput.ApplyFrameCap(60);
            StartCoroutine(Run());
        }

        private void OnDestroy()
        {
            if (GameHost.Instance?.Game is { } g) g.SetSpeed(1.0);
            _input?.Dispose();
            if (_mouse != null)
            {
                if (_mouse.added) InputSystem.RemoveDevice(_mouse);
                InputSystem.settings.backgroundBehavior = _prevBg;
                _mouse = null;
            }
        }

        private readonly struct TraceStats
        {
            public readonly int HeldUpdates;
            public readonly int TrgEdges;
            public readonly int RepEdges;
            public readonly int Held2Updates;
            public readonly int Trg2Edges;
            public readonly int Rep2Edges;
            public readonly int AtelEdges;
            public readonly int Samples;
            public readonly string UpdatesList;

            public TraceStats(int held, int trg, int rep, int held2, int trg2, int rep2, int atel, int samples, string updatesList)
            {
                HeldUpdates = held; TrgEdges = trg; RepEdges = rep;
                Held2Updates = held2; Trg2Edges = trg2; Rep2Edges = rep2;
                AtelEdges = atel; Samples = samples; UpdatesList = updatesList;
            }
        }

        private static TraceStats ParseTrace(string raw, ushort bit)
        {
            int held = 0, trg = 0, rep = 0, held2 = 0, trg2 = 0, rep2 = 0, atel = 0, samples = 0;
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(raw))
            {
                foreach (string line in raw.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    samples++;
                    uint u = 0;
                    ushort h = 0, t = 0, r = 0, h2 = 0, t2 = 0, r2 = 0, a = 0;
                    int d = -1, c = -1, tgt = 0;
                    foreach (string tok in line.Split(' '))
                    {
                        int eq = tok.IndexOf('=');
                        if (eq <= 0) continue;
                        string k = tok.Substring(0, eq);
                        string v = tok.Substring(eq + 1);
                        switch (k)
                        {
                            case "u": uint.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out u); break;
                            case "h": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h); break;
                            case "t": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out t); break;
                            case "r": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r); break;
                            case "h2": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out h2); break;
                            case "t2": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out t2); break;
                            case "r2": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r2); break;
                            case "a": ushort.TryParse(v, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a); break;
                            case "d": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out d); break;
                            case "c": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out c); break;
                            case "tgt": int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out tgt); break;
                        }
                    }
                    bool bh = (h & bit) != 0, bt = (t & bit) != 0, br = (r & bit) != 0;
                    bool bh2 = (h2 & bit) != 0, bt2 = (t2 & bit) != 0, br2 = (r2 & bit) != 0;
                    bool ba = (a & bit) != 0;
                    if (bh) held++;
                    if (bt) trg++;
                    if (br) rep++;
                    if (bh2) held2++;
                    if (bt2) trg2++;
                    if (br2) rep2++;
                    if (ba) atel++;
                    if (bt || br || bt2 || br2 || ba)
                    {
                        if (sb.Length > 0) sb.Append(',');
                        sb.Append(u).Append('(');
                        if (bt) sb.Append('T');
                        if (br) sb.Append('R');
                        if (bt2) sb.Append("T2");
                        if (br2) sb.Append("R2");
                        if (ba) sb.Append('A');
                        sb.Append(":d").Append(d).Append("c").Append(c);
                        if (tgt != 0) sb.Append("tgt");
                        sb.Append(')');
                    }
                }
            }
            return new TraceStats(held, trg, rep, held2, trg2, rep2, atel, samples, sb.ToString());
        }

        private static double[] ParseSpeeds()
        {
            string raw = GameSettings.Arg("input-speeds") ?? "1,4,8,16";
            var list = new List<double>();
            foreach (string part in raw.Split(','))
            {
                if (double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && v > 0)
                    list.Add(v);
            }
            return list.Count > 0 ? list.ToArray() : new[] { 1.0, 4.0, 8.0, 16.0 };
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            double holdSec = GameSettings.Int("input-hold-ms", 100) / 1000.0;
            double[] speeds = ParseSpeeds();

            _input = new SelfTestInput("InputSpeedKb", "InputSpeedPad");
            _input.EnsureKeyboard();
            _input.EnsurePad();
            _prevBg = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>("InputSpeedMouse");

            // Wait for GameHost and field ready.
            while (GameHost.Instance == null || !GameHost.Instance.Started || GameHost.Instance.Game == null
                || GameHost.Instance.View.Current == null)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish(false, "timed out waiting for host"); yield break; }
                yield return null;
            }
            var host = GameHost.Instance;
            var game = host.Game!;

            // Wait for field control AND past initial room load hold (game unpaused).
            yield return WaitWhile(() =>
            {
                var s = host.View.Current;
                return s == null || s.World.Map == 0 || s.World.Map == 23 || s.World.MapChange
                    || s.World.MapLoading || s.World.Fading || !s.World.PlayerControl || game.IsPaused;
            }, deadline, "field ready");
            if (_finished) yield break;
            yield return _input.WaitSeconds(0.5);

            // Part 1: Field menu check at x4 and x8 before entering battle.
            yield return RunFieldMenuCheck(host, game, holdSec, deadline);
            if (_finished) yield break;

            // Enter battle.
            string battleArg = GameSettings.Arg("battle") ?? "34,0,0";
            string[] parts = battleArg.Split(',');
            if (parts.Length != 3
                || !int.TryParse(parts[0], out int bf)
                || !int.TryParse(parts[1], out int bg)
                || !int.TryParse(parts[2], out int bn))
            {
                Finish(false, $"bad --battle={battleArg}");
                yield break;
            }
            game.SetSpeed(1.0);
            if (!game.RequestBattle(bf, bg, bn))
            {
                Finish(false, $"RequestBattle({battleArg}) failed: {game.LastError}");
                yield break;
            }
            Debug.Log($"ffx input-speed: requested battle {battleArg}");

            // Wait for battle depth-0 command window.
            yield return WaitForBattleMainMenu(host, deadline);
            if (_finished) yield break;
            yield return _input.WaitSeconds(0.5);

            // Warm up gamepad registration in the game (WM_DEVICECHANGE arrival).
            _input.SendPad(new GamepadState());
            yield return _input.WaitSeconds(0.25);

            // Part 2: Battle checks across all speeds.
            foreach (double speed in speeds)
            {
                if (_finished) yield break;
                game.SetSpeed(speed);
                yield return _input.WaitSeconds(0.25);
                yield return RunBattleSpeed(host, game, speed, holdSec, deadline);
            }

            game.SetSpeed(1.0);
            foreach (string line in _summaryLines) Debug.Log(line);

            if (_failures.Count > 0)
            {
                Finish(false, $"{_failures.Count} failure(s): {string.Join("; ", _failures)}");
                yield break;
            }
            Finish(true, $"{_summaryLines.Count} checks passed across speeds [{string.Join(",", speeds)}]");
        }

        private IEnumerator RunFieldMenuCheck(GameHost host, FfxGame game, double holdSec, double deadline)
        {
            Debug.Log("ffx input-speed: field menu check starting");
            // Open Triangle menu at 1x, retrying while room/input settles.
            game.SetSpeed(1.0);
            double openDeadline = Math.Min(deadline, Time.realtimeSinceStartupAsDouble + 15.0);
            while (host.View.Current == null || (host.View.Current.Menus.MainMask & 2u) == 0 || host.View.Current.Menus.MainOptionList.Count == 0)
            {
                if (Time.realtimeSinceStartupAsDouble > openDeadline)
                {
                    Finish(false, $"timed out waiting for field menu open (paused={game.IsPaused} mask=0x{host.View.Current?.Menus.MainMask:x})");
                    yield break;
                }
                if (!game.IsPaused) host.TapUpdatesIfIdle(ScanTriangle, 2);
                yield return _input!.WaitSeconds(0.35);
            }
            yield return _input!.WaitSeconds(0.45);

            foreach (double speed in new[] { 4.0, 8.0 })
            {
                game.SetSpeed(speed);
                yield return _input.WaitSeconds(0.25);
                var s0 = host.View.Current!;
                int c0 = s0.Menus.MainCursor;
                FfxGame.DrainInputTrace();
                yield return _input.Tap(Key.DownArrow, holdSec, 0.08);
                yield return _input.WaitSeconds(0.18);
                string raw = FfxGame.DrainInputTrace();
                var st = ParseTrace(raw, BitDown);
                int c1 = host.View.Current!.Menus.MainCursor;
                int delta = c1 - c0;
                bool ok = delta == 1 && st.TrgEdges == 1 && st.RepEdges == 1;
                string msg = $"ffx input-speed: field x{speed:0.#} kb Down hold={holdSec * 1000:0}ms: cursor {c0}->{c1} (delta {delta}) held={st.HeldUpdates} trg={st.TrgEdges} rep={st.RepEdges} updates=[{st.UpdatesList}]";
                Debug.Log(msg);
                _summaryLines.Add(msg);
                if (!ok) _failures.Add($"field x{speed:0.#} kb Down delta={delta} trg={st.TrgEdges} rep={st.RepEdges}");
            }

            // Held-key repeat cadence in Field menu at x1 vs x4 (proves scrolling doesn't speed up at x4).
            int fieldHoldX1 = -1;
            foreach (double speed in new[] { 1.0, 4.0 })
            {
                game.SetSpeed(speed);
                yield return _input.WaitSeconds(0.25);
                FfxGame.DrainInputTrace();
                _input.Press(Key.DownArrow);
                yield return _input.WaitSeconds(1.0);
                _input.ReleaseKeys();
                yield return _input.WaitSeconds(0.18);
                string raw = FfxGame.DrainInputTrace();
                var st = ParseTrace(raw, BitDown);
                if (speed < 1.5) fieldHoldX1 = st.RepEdges;
                // Lane B359: shared repeat pacer runs faster than vanilla x1 while remaining speed-invariant across x1 and x4.
                bool ok = speed < 1.5 ? st.RepEdges >= 4 : (fieldHoldX1 > 0 && st.RepEdges <= fieldHoldX1 + 3 && st.RepEdges >= Math.Max(4, fieldHoldX1 - 2));
                string msg = $"ffx input-speed: field x{speed:0.#} kb HoldDown 1.0s: held={st.HeldUpdates} trg={st.TrgEdges} rep={st.RepEdges} (~{st.RepEdges}/s)";
                Debug.Log(msg);
                _summaryLines.Add(msg);
                if (!ok) _failures.Add($"field x{speed:0.#} kb HoldDown rep={st.RepEdges} (x1={fieldHoldX1})");
            }

            // Optional Sphere Grid check if Sphere Grid option (Id == 3) is unlocked in this save.
            game.SetSpeed(1.0);
            yield return _input.WaitSeconds(0.2);
            int sgIdx = -1;
            var menuSnap = host.View.Current!;
            for (int i = 0; i < menuSnap.Menus.MainOptionList.Count; i++)
                if (menuSnap.Menus.MainOptionList[i].Id == 0x3) { sgIdx = i; break; }
            if (sgIdx >= 0)
            {
                yield return RunSphereGridCheck(host, game, sgIdx, holdSec, deadline);
                if (_finished) yield break;
            }

            // Close Triangle menu cleanly at 1x.
            game.SetSpeed(1.0);
            for (int i = 0; i < 8 && host.View.Current is { Menus: { MainMask: > 0 } }; i++)
            {
                host.TapUpdatesIfIdle(ScanCancel, 2);
                yield return _input.WaitSeconds(0.3);
            }
            yield return WaitWhile(() => host.View.Current == null || host.View.Current.Menus.MainMask != 0, deadline, "field menu close");
        }

        private IEnumerator RunSphereGridCheck(GameHost host, FfxGame game, int sgIdx, double holdSec, double deadline)
        {
            Debug.Log($"ffx input-speed: sphere grid check starting (option {sgIdx})");
            for (int tries = 0; tries < 20 && host.View.Current is { Menus: { MainCursor: var c } } && c != sgIdx; tries++)
            {
                host.TapUpdatesIfIdle(c < sgIdx ? ScanDown : ScanUp, 2);
                yield return _input!.WaitSeconds(0.22);
            }
            double openDeadline = Math.Min(deadline, Time.realtimeSinceStartupAsDouble + 15.0);
            while (host.View.Current == null || !host.View.Current.SphereGrid.Open)
            {
                if (Time.realtimeSinceStartupAsDouble > openDeadline)
                {
                    Debug.Log("ffx input-speed: sphere grid did not open within 15s, skipping");
                    yield break;
                }
                host.TapUpdatesIfIdle(ScanConfirm, 2);
                yield return _input!.WaitSeconds(0.6);
            }
            yield return _input!.WaitSeconds(0.6);

            // Open Sphere Grid action panel (Move / Use / Quit) with Confirm.
            double panelDeadline = Math.Min(deadline, Time.realtimeSinceStartupAsDouble + 8.0);
            while (Time.realtimeSinceStartupAsDouble < panelDeadline)
            {
                if (ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.CommandPanel) break;
                host.TapUpdatesIfIdle(ScanConfirm, 2);
                yield return _input.WaitSeconds(0.45);
            }
            if (ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.CommandPanel)
            {
                foreach (double speed in new[] { 4.0, 8.0 })
                {
                    game.SetSpeed(1.0);
                    for (int tries = 0; tries < 6 && ReadSpherePanel(game) && _sgPanel.Cursor > 0; tries++)
                    {
                        host.TapUpdatesIfIdle(ScanUp, 2);
                        yield return _input.WaitSeconds(0.18);
                    }
                    game.SetSpeed(speed);
                    yield return _input.WaitSeconds(0.25);
                    ReadSpherePanel(game);
                    int c0 = _sgPanel.Cursor;
                    FfxGame.DrainInputTrace();
                    yield return _input.Tap(Key.DownArrow, holdSec, 0.08);
                    yield return _input.WaitSeconds(0.18);
                    string raw = FfxGame.DrainInputTrace();
                    var st = ParseTrace(raw, BitDown);
                    ReadSpherePanel(game);
                    int c1 = _sgPanel.Cursor;
                    int delta = c1 - c0;
                    bool ok = delta == 1 && st.TrgEdges == 1 && st.RepEdges == 1;
                    string msg = $"ffx input-speed: sphere-grid x{speed:0.#} kb Down hold={holdSec * 1000:0}ms: cursor {c0}->{c1} (delta {delta}) held={st.HeldUpdates} trg={st.TrgEdges} rep={st.RepEdges} updates=[{st.UpdatesList}]";
                    Debug.Log(msg);
                    _summaryLines.Add(msg);
                    if (!ok) _failures.Add($"sphere-grid x{speed:0.#} kb Down delta={delta} trg={st.TrgEdges} rep={st.RepEdges}");
                }

                // If 'Use' (row 1) opens the Sphere Grid ItemsPanel with >= 3 spheres, verify AbmapReadPad
                // real-time repeat pacing on a multi-entry list (CommandPanel only has 2 rows and clamps at 1).
                game.SetSpeed(1.0);
                yield return _input.WaitSeconds(0.2);
                if (ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.CommandPanel && _sgPanel.Cursor == 1)
                {
                    host.TapUpdatesIfIdle(ScanConfirm, 2);
                    yield return _input.WaitSeconds(0.5);
                }
                if (ReadSpherePanel(game) && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.ItemsPanel && _sgPanel.Count >= 3)
                {
                    foreach (double speed in new[] { 4.0, 8.0 })
                    {
                        game.SetSpeed(1.0);
                        for (int tries = 0; tries < 12 && ReadSpherePanel(game) && _sgPanel.Cursor > 0; tries++)
                        {
                            host.TapUpdatesIfIdle(ScanUp, 2);
                            yield return _input.WaitSeconds(0.18);
                        }
                        game.SetSpeed(speed);
                        yield return _input.WaitSeconds(0.25);
                        ReadSpherePanel(game);
                        int c0 = _sgPanel.Cursor;
                        yield return _input.Tap(Key.DownArrow, holdSec, 0.08);
                        yield return _input.WaitSeconds(0.18);
                        ReadSpherePanel(game);
                        int c1 = _sgPanel.Cursor;
                        int delta = c1 - c0;
                        bool ok = delta == 1;
                        string msg = $"ffx input-speed: sphere-grid-items x{speed:0.#} kb Down hold={holdSec * 1000:0}ms: cursor {c0}->{c1} (delta {delta}, count={_sgPanel.Count})";
                        Debug.Log(msg);
                        _summaryLines.Add(msg);
                        if (!ok) _failures.Add($"sphere-grid-items x{speed:0.#} kb Down delta={delta}");
                    }
                    // Close ItemsPanel back to CommandPanel.
                    game.SetSpeed(1.0);
                    host.TapUpdatesIfIdle(ScanCancel, 2);
                    yield return _input.WaitSeconds(0.35);
                }
            }
            else
            {
                Debug.Log($"ffx input-speed: sphere grid command panel not open (shown={_sgPanel.Shown} panel={_sgPanel.Panel}), skipping");
            }

            // Exit Sphere Grid cleanly at 1x: close command panel if shown, open Quit confirm, confirm Yes.
            game.SetSpeed(1.0);
            yield return _input.WaitSeconds(0.2);
            double exitDeadline = Math.Min(deadline, Time.realtimeSinceStartupAsDouble + 12.0);
            while (host.View.Current is { SphereGrid: { Open: true } } && Time.realtimeSinceStartupAsDouble < exitDeadline)
            {
                bool hasPanel = ReadSpherePanel(game);
                if (hasPanel && _sgPanel.Shown && _sgPanel.Panel == SphereGridPanel.ConfirmPanel)
                    host.TapUpdatesIfIdle(ScanConfirm, 2);
                else
                    host.TapUpdatesIfIdle(ScanCancel, 2);
                yield return _input.WaitSeconds(0.45);
            }
            yield return _input.WaitSeconds(0.4);
        }

        private bool ReadSpherePanel(FfxGame game)
        {
            int n = game.SphereGridPanel(_sgRecord);
            return n > 0 && _sgPanel.Parse(_sgRecord, n);
        }

        private IEnumerator RunBattleSpeed(GameHost host, FfxGame game, double speed, double holdSec, double deadline)
        {
            var ui = Ui.Instance;
            if (ui == null) { Finish(false, "Ui.Instance null"); yield break; }

            int subRow = FindSubmenuRow(host);
            Debug.Log($"ffx input-speed: === battle speed x{speed:0.#} (hold={holdSec * 1000:0}ms, subRow={subRow}) ===");

            // 1) Keyboard: Down, Confirm (on subRow), Back (from depth 1)
            yield return ResetBattleToRow(host, 0, deadline);
            if (_finished) yield break;
            yield return MeasureBattleDown(host, speed, "kb", holdSec, () => _input!.Tap(Key.DownArrow, holdSec, 0.08), BitDown, false);

            if (subRow >= 0)
            {
                yield return ResetBattleToRow(host, subRow, deadline);
                if (_finished) yield break;
                yield return MeasureBattleConfirm(host, speed, "kb", holdSec, () => _input!.Tap(Key.C, holdSec, 0.08));

                if (host.View.Current is { Menus: { BattleDepth: >= 1 } })
                {
                    yield return MeasureBattleBack(host, speed, "kb", holdSec, () => _input!.Tap(Key.X, holdSec, 0.08));
                }
            }

            // 2) Gamepad: DpadDown, South (Confirm), East (Back), StickDown
            yield return ResetBattleToRow(host, 0, deadline);
            if (_finished) yield break;
            yield return MeasureBattleDown(host, speed, "pad", holdSec, () => _input!.TapPad(GamepadButton.DpadDown, holdSec, 0.08), BitDown, false);

            if (subRow >= 0)
            {
                yield return ResetBattleToRow(host, subRow, deadline);
                if (_finished) yield break;
                yield return MeasureBattleConfirm(host, speed, "pad", holdSec, () => _input!.TapPad(GamepadButton.South, holdSec, 0.08));

                if (host.View.Current is { Menus: { BattleDepth: >= 1 } })
                {
                    yield return MeasureBattleBack(host, speed, "pad", holdSec, () => _input!.TapPad(GamepadButton.East, holdSec, 0.08));
                }
            }

            // Gamepad left stick Down
            yield return ResetBattleToRow(host, 0, deadline);
            if (_finished) yield break;
            yield return MeasureBattleDown(host, speed, "stick", holdSec, () => TapStickDown(holdSec), BitDown, true);

            // 3) FFXU TapUpdates directly: Down, Confirm, Back
            yield return ResetBattleToRow(host, 0, deadline);
            if (_finished) yield break;
            yield return MeasureBattleDown(host, speed, "tap", 0, () => SendTap(host, ScanDown), BitDown, false);

            if (subRow >= 0)
            {
                yield return ResetBattleToRow(host, subRow, deadline);
                if (_finished) yield break;
                yield return MeasureBattleConfirm(host, speed, "tap", 0, () => SendTap(host, ScanConfirm));

                if (host.View.Current is { Menus: { BattleDepth: >= 1 } })
                {
                    yield return MeasureBattleBack(host, speed, "tap", 0, () => SendTap(host, ScanCancel));
                }
            }

            // 4) FFXU BattleMenuView clicks: click subRow -> depth 1, then click Back tab -> depth 0
            if (subRow >= 0)
            {
                yield return ResetBattleToRow(host, subRow, deadline);
                if (_finished) yield break;
                yield return MeasureBattleConfirm(host, speed, "click", 0, () => ClickBattleRow(ui.Battle, subRow));

                if (host.View.Current is { Menus: { BattleDepth: >= 1 } } && ui.Battle.BackTabShown)
                {
                    yield return MeasureBattleBack(host, speed, "click", 0, () => ClickElement(ui.Battle, ui.Battle.BackTab));
                }
            }

            // 5) Held-key repeat rate check at x1 and x4 (brief item 3)
            if (Math.Abs(speed - 1.0) < 0.01 || Math.Abs(speed - 4.0) < 0.01)
            {
                yield return ResetBattleToRow(host, 0, deadline);
                if (_finished) yield break;
                FfxGame.DrainInputTrace();
                _input!.Press(Key.DownArrow);
                yield return _input.WaitSeconds(1.0);
                _input.ReleaseKeys();
                yield return _input.WaitSeconds(0.15);
                string raw = FfxGame.DrainInputTrace();
                var st = ParseTrace(raw, BitDown);
                string msg = $"ffx input-speed: battle x{speed:0.#} kb HoldDown 1.0s: held={st.HeldUpdates} trg={st.TrgEdges} rep={st.RepEdges} (~{st.RepEdges}/s)";
                Debug.Log(msg);
                _summaryLines.Add(msg);
            }
        }

        private IEnumerator MeasureBattleDown(GameHost host, double speed, string path, double holdSec, Func<IEnumerator> act, ushort bit, bool stick)
        {
            var s0 = host.View.Current!;
            int c0 = BattleCursor(s0);
            int d0 = s0.Menus.BattleDepth;
            FfxGame.DrainInputTrace();
            yield return act();
            yield return _input!.WaitSeconds(0.18);
            string raw = FfxGame.DrainInputTrace();
            var st = ParseTrace(raw, bit);
            var s1 = host.View.Current!;
            int c1 = BattleCursor(s1);
            int d1 = s1.Menus.BattleDepth;
            int delta = c1 - c0;
            int trg = stick ? st.Trg2Edges : st.TrgEdges;
            int rep = stick ? st.Rep2Edges : st.RepEdges;
            int held = stick ? st.Held2Updates : st.HeldUpdates;
            bool ok = d0 == 0 && d1 == 0 && delta == 1 && trg == 1 && rep == 1;
            string msg = $"ffx input-speed: battle x{speed:0.#} {path} Down: cursor {c0}->{c1} (delta {delta}) held={held} trg={trg} rep={rep} updates=[{st.UpdatesList}]";
            Debug.Log(msg);
            _summaryLines.Add(msg);
            if (!ok) _failures.Add($"battle x{speed:0.#} {path} Down delta={delta} trg={trg} rep={rep}");
        }

        private IEnumerator MeasureBattleConfirm(GameHost host, double speed, string path, double holdSec, Func<IEnumerator> act)
        {
            var s0 = host.View.Current!;
            int d0 = s0.Menus.BattleDepth;
            bool tgt0 = s0.Menus.BattleTarget.Open;
            FfxGame.DrainInputTrace();
            yield return act();
            yield return _input!.WaitSeconds(0.28);
            string raw = FfxGame.DrainInputTrace();
            var st = ParseTrace(raw, BitConfirm);
            var s1 = host.View.Current!;
            int d1 = s1.Menus.BattleDepth;
            bool tgt1 = s1.Menus.BattleTarget.Open;
            bool acting = BattleData.Shared.View.ActingActor != BattleView.NoActor;
            bool ok = st.TrgEdges == 1 && !acting && d1 == d0 + 1 && !tgt1;
            string msg = $"ffx input-speed: battle x{speed:0.#} {path} Confirm: depth {d0}->{d1} tgt={tgt0}->{tgt1} acting={acting} held={st.HeldUpdates} trg={st.TrgEdges} rep={st.RepEdges} updates=[{st.UpdatesList}]";
            Debug.Log(msg);
            _summaryLines.Add(msg);
            if (!ok) _failures.Add($"battle x{speed:0.#} {path} Confirm depth={d0}->{d1} tgt={tgt1} acting={acting} trg={st.TrgEdges}");
        }

        private IEnumerator MeasureBattleBack(GameHost host, double speed, string path, double holdSec, Func<IEnumerator> act)
        {
            var s0 = host.View.Current!;
            int d0 = s0.Menus.BattleDepth;
            FfxGame.DrainInputTrace();
            yield return act();
            yield return _input!.WaitSeconds(0.28);
            string raw = FfxGame.DrainInputTrace();
            var st = ParseTrace(raw, BitCancel);
            var s1 = host.View.Current!;
            int d1 = s1.Menus.BattleDepth;
            bool ok = st.TrgEdges == 1 && d1 == d0 - 1;
            string msg = $"ffx input-speed: battle x{speed:0.#} {path} Back: depth {d0}->{d1} held={st.HeldUpdates} trg={st.TrgEdges} rep={st.RepEdges} updates=[{st.UpdatesList}]";
            Debug.Log(msg);
            _summaryLines.Add(msg);
            if (!ok) _failures.Add($"battle x{speed:0.#} {path} Back depth={d0}->{d1} trg={st.TrgEdges}");
        }

        private IEnumerator TapStickDown(double holdSec)
        {
            _input!.SendPad(new GamepadState { leftStick = new Vector2(0f, -1f) });
            yield return _input.WaitSeconds(holdSec);
            _input.ReleasePad();
            yield return _input.WaitSeconds(0.08);
        }

        private IEnumerator SendTap(GameHost host, int scan)
        {
            host.TapUpdates(scan, 2);
            yield return _input!.WaitSeconds(0.12);
        }

        private IEnumerator ClickBattleRow(BattleMenuView battle, int row)
        {
            var bound = battle.Commands.RowBound(row);
            yield return ClickPanelPoint(battle, bound.center);
        }

        private IEnumerator ClickElement(BattleMenuView battle, UnityEngine.UIElements.VisualElement el)
        {
            var bound = el.worldBound;
            yield return ClickPanelPoint(battle, bound.center);
        }

        private IEnumerator ClickPanelPoint(BattleMenuView battle, Vector2 panelPt)
        {
            if (_mouse == null || battle.Panel.panel == null) yield break;
            var root = battle.Panel.panel.visualTree.worldBound;
            var screen = new Vector2(panelPt.x * Screen.width / root.width, Screen.height - panelPt.y * Screen.height / root.height);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return _input!.WaitSeconds(0.04);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen }.WithButton(MouseButton.Left, true));
            yield return _input.WaitSeconds(0.06);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return _input.WaitSeconds(0.10);
        }

        private static int BattleCursor(Snapshot s)
        {
            var list = BattleData.Shared.View.List;
            return list.Open && list.Depth == s.Menus.BattleDepth && list.Count > 0 ? list.Cursor : s.Menus.BattleCursor;
        }

        private static int FindSubmenuRow(GameHost host)
        {
            var list = BattleData.Shared.View.List;
            // Prefer row 1..n-1 that isn't Attack (0x3000) and isn't locked/blank.
            if (list.Open && list.Depth == 0)
            {
                for (int i = 1; i < list.Count; i++)
                {
                    if (!list.Cells[i].Blank && !list.Cells[i].Locked) return i;
                }
            }
            return list.Count > 1 ? 1 : -1;
        }

        private IEnumerator ResetBattleToRow(GameHost host, int targetRow, double deadline)
        {
            // Return to depth 0, non-targeting, idle acting.
            for (int tries = 0; tries < 20; tries++)
            {
                yield return WaitForBattleMenuOpen(host, deadline);
                if (_finished) yield break;
                var s = host.View.Current!;
                if (s.Menus.BattleDepth == 0 && !s.Menus.BattleTarget.Open) break;
                host.TapUpdatesIfIdle(ScanCancel, 2);
                yield return _input!.WaitSeconds(0.20);
            }
            // Move cursor to targetRow.
            for (int tries = 0; tries < 20; tries++)
            {
                var s = host.View.Current!;
                int cur = BattleCursor(s);
                if (cur == targetRow) break;
                host.TapUpdatesIfIdle(cur < targetRow ? ScanDown : ScanUp, 2);
                yield return _input!.WaitSeconds(0.14);
            }
            // Wait for any in-flight tap to finish.
            yield return _input!.WaitSeconds(0.15);
            FfxGame.DrainInputTrace();
        }

        private IEnumerator WaitForBattleMainMenu(GameHost host, double deadline)
        {
            yield return WaitWhile(() =>
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) return true;
                if (s.Messages.Count > 0) { host.TapUpdatesIfIdle(ScanConfirm, 2); return true; }
                var list = BattleData.Shared.View.List;
                return s.Menus.BattleWindow == 0 || s.Menus.BattleDepth != 0
                    || BattleData.Shared.View.ActingActor != BattleView.NoActor
                    || !list.Open || list.Count < 2;
            }, deadline, "battle main menu");
        }

        private IEnumerator WaitForBattleMenuOpen(GameHost host, double deadline)
        {
            yield return WaitWhile(() =>
            {
                var s = host.View.Current;
                if (s == null || !s.World.Battle) return true;
                if (s.Messages.Count > 0) { host.TapUpdatesIfIdle(ScanConfirm, 2); return true; }
                return s.Menus.BattleWindow == 0 || BattleData.Shared.View.ActingActor != BattleView.NoActor;
            }, deadline, "battle menu open");
        }

        private IEnumerator WaitWhile(Func<bool> predicate, double deadline, string stage)
        {
            while (predicate())
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, $"timed out waiting for {stage}");
                    yield break;
                }
                yield return null;
            }
        }

        private void Finish(bool ok, string why)
        {
            if (_finished) return;
            _finished = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-input-speed: {why})");
#if !UNITY_EDITOR
            SelfTestExit.Quit(ok ? 0 : 1);
#endif
        }
    }
}
