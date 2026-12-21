// FFXU (lane B433, frame-telemetry): interactive Frame Telemetry overlay panel (Shift+F9 / Debug Launcher).
// Stacked per-frame Unity main-thread bars, 30 Hz game-thread update lane (red on missed deadline), verdict line,
// per-part & per-mod stats table (last/mean/p95/p99/max), hover/click freeze, pause/resume, 0.5/2/10 s windows,
// CSV export, draggable with persisted position, both Classic & Remastered looks, mouse/keys/pad, DevPanelScale.
#nullable enable
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FFXU.Runtime.UI;
using Unity.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(210)] // after FrameTelemetryCollector (200)
    public sealed class FrameTelemetryView : MonoBehaviour
    {
        public static FrameTelemetryView? Instance { get; private set; }
        public static readonly double[] WindowOptions = { 0.5, 2.0, 10.0 };
        public static readonly string[] WindowLabels = { "0.5s", "2s", "10s" };

        private const float PanelWidth = 688f;
        private const float DisplayPlotHeight = 96f;
        private const float GamePlotHeight = 56f;
        private const int MaxDisplayQuads = DisplayFrameRing.DefaultCapacity * TelemetryPartInfo.WorkPartCount + 8;
        private const int MaxGameQuads = GameUpdateRing.DefaultCapacity * 4 + 8;
        private const int MaxModRows = 6;
        private const double PlotIntervalSeconds = 0.05; // 20 Hz mesh repaint
        private const double TextIntervalSeconds = 0.25; // 4 Hz text refresh

        // Game-thread lane colours (met deadline vs missed deadline).
        private static readonly Color32 ColGameUpdate = new Color32(0x38, 0xb2, 0xac, 0xff);
        private static readonly Color32 ColGameRender = new Color32(0xf6, 0xad, 0x55, 0xff);
        private static readonly Color32 ColGameOther = new Color32(0x9f, 0x7a, 0xea, 0xff);
        private static readonly Color32 ColGameSleep = new Color32(0x4a, 0x55, 0x68, 0xb0);
        private static readonly Color32 ColMissedUpdate = new Color32(0xf5, 0x55, 0x55, 0xff);
        private static readonly Color32 ColMissedRender = new Color32(0xb8, 0x26, 0x26, 0xff);
        private static readonly Color32 ColMissedOther = new Color32(0x7a, 0x1a, 0x1a, 0xff);
        private static readonly Color32 ColGuide = new Color32(0x9a, 0xa8, 0xb6, 0x60);
        private static readonly Color32 ColDeadlineGuide = new Color32(0xff, 0x6b, 0x6b, 0xbb);
        private static readonly Color32 ColCursor = new Color32(0xff, 0xf3, 0x80, 0xdd);

        // Verdict status tints.
        private static readonly Color VerdictGood = new Color32(0x7e, 0xe3, 0xa6, 0xff);
        private static readonly Color VerdictWarn = new Color32(0xff, 0xd0, 0x67, 0xff);
        private static readonly Color VerdictBad = new Color32(0xff, 0x71, 0x6c, 0xff);

        // Look palettes (Remastered teal-slate glass vs Classic PS2 navy).
        private static readonly Color RemasteredBg = new Color(16f / 255f, 44f / 255f, 56f / 255f, 0.94f);
        private static readonly Color RemasteredHeaderBg = new Color(20f / 255f, 57f / 255f, 68f / 255f, 0.96f);
        private static readonly Color RemasteredPlotBg = new Color(9f / 255f, 24f / 255f, 32f / 255f, 0.92f);
        private static readonly Color RemasteredBorder = new Color32(0x4c, 0x77, 0x7a, 0xff);
        private static readonly Color RemasteredAccent = new Color32(0x87, 0xce, 0xc0, 0xff);
        private static readonly Color RemasteredText = new Color32(0xf1, 0xe9, 0xcd, 0xff);
        private static readonly Color RemasteredSubText = new Color32(0xac, 0xe0, 0xd4, 0xff);
        private static readonly Color RemasteredBtnBg = new Color32(0x1c, 0x41, 0x4b, 0xff);
        private static readonly Color RemasteredBtnActive = new Color32(0x2c, 0x67, 0x73, 0xff);

        private static readonly Color ClassicBg = new Color(14f / 255f, 24f / 255f, 56f / 255f, 0.95f);
        private static readonly Color ClassicHeaderBg = new Color(20f / 255f, 36f / 255f, 82f / 255f, 0.97f);
        private static readonly Color ClassicPlotBg = new Color(8f / 255f, 14f / 255f, 36f / 255f, 0.94f);
        private static readonly Color ClassicBorder = new Color32(0x5a, 0x77, 0xb5, 0xff);
        private static readonly Color ClassicAccent = new Color32(0xa8, 0xc4, 0xff, 0xff);
        private static readonly Color ClassicText = new Color32(0xf2, 0xf5, 0xff, 0xff);
        private static readonly Color ClassicSubText = new Color32(0xb8, 0xcc, 0xf5, 0xff);
        private static readonly Color ClassicBtnBg = new Color32(0x1c, 0x2f, 0x66, 0xff);
        private static readonly Color ClassicBtnActive = new Color32(0x32, 0x52, 0xa3, 0xff);

        private PanelSettings? _settings;
        private VisualElement? _safe, _card, _titleRow, _displayPlot, _gamePlot, _modsSection;
        private Label? _titleLabel, _verdictLabel, _inspectLabel, _displayAxisLabel, _gameHeaderLabel, _exportNote;
        private readonly Button?[] _winButtons = new Button?[3];
        private Button? _pauseButton, _exportButton, _closeButton;
        private readonly Button?[] _toolbarButtons = new Button?[6];
        private WindowDrag.Controller? _drag;

        private struct StatRowView
        {
            internal VisualElement Row;
            internal VisualElement Swatch;
            internal Label Name, Last, Mean, P95, P99, Max;
        }

        // 4 summary rows (MainWork, RenderThread, Gpu, Gap) + 10 parts = 14 display rows; 6 game-thread rows; 6 mod rows.
        private readonly StatRowView[] _summaryRows = new StatRowView[4];
        private readonly StatRowView[] _partRows = new StatRowView[TelemetryPartInfo.PartCount];
        private readonly StatRowView[] _gameRows = new StatRowView[6];
        private readonly StatRowView[] _modRows = new StatRowView[MaxModRows];

        private readonly DisplayFrameSample[] _dispBuf = new DisplayFrameSample[DisplayFrameRing.DefaultCapacity];
        private readonly GameUpdateSample[] _gameBuf = new GameUpdateSample[GameUpdateRing.DefaultCapacity];
        private readonly float[] _scratch = new float[DisplayFrameRing.DefaultCapacity];
        private readonly StringBuilder _sb = new StringBuilder(256);
        private int _dispCount, _gameCount;
        private double _snapshotNow;
        private float _displayPlotMax = 16.7f;
        private float _gamePlotMax = 50f;

        private NativeArray<Vertex> _dispVerts, _gameVerts;
        private NativeArray<ushort> _dispIndices, _gameIndices;
        private bool _meshesAllocated;

        private bool _visible;
        private bool _suppressedByModal;
        private bool _paused;
        private int _windowIdx = 1; // default 2s
        private int _hoverDisp = -1, _pinnedDisp = -1;
        private int _hoverGame = -1, _pinnedGame = -1;
        private bool _padFocus;
        private int _toolbarCursor;
        private bool _wasClassic;
        private int _lookRev = -1;
        private double _nextPlot, _nextText, _exportNoteUntil;
        private Vector2 _pos = new Vector2(16f, 16f);
        private bool _hasPos;

        // Self-cost timing (main-thread work of Update + DrawPlot).
        private double _selfCostEmaMs;
        public double SelfCostMs => _selfCostEmaMs;
        public bool IsShowing => _visible;
        public bool IsSuppressedByModal => _suppressedByModal;
        public bool IsPaused => _paused;
        public int WindowIndex => _windowIdx;
        public double WindowSeconds => WindowOptions[_windowIdx];
        internal VisualElement? CardRoot => _card;
        internal string VerdictText => _verdictLabel?.text ?? "";
        internal string InspectText => _inspectLabel?.text ?? "";
        internal bool AppliedClassicLook => _wasClassic;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance is not { } host || GameSettings.Flag("no-game")
                || GameSettings.Arg("shot") != null || GameSettings.Arg("bench") != null)
                return;
            if (host.GetComponent<FrameTelemetryView>() != null) return;
            var view = host.gameObject.AddComponent<FrameTelemetryView>();
            DebugTools.LauncherEntries.Toggle(
                "frame-telemetry",
                "Frame telemetry (Shift+F9)",
                "Per-frame Unity + native game-thread timings, 30 Hz tick lane, per-mod Lua costs, CSV export.",
                () => view._visible,
                _ => view.Toggle());
            if (GameSettings.Flag("telemetry"))
                view.SetVisible(true);
        }

        private void Awake() => Instance = this;

        /// <summary>True when a modal overlay (Bug Report dialog or Esc pause menu) must own visuals and focus.</summary>
        internal static bool ShouldSuppressForModal(bool bugReportsActive, bool pauseBlocking) =>
            bugReportsActive || pauseBlocking;

        /// <summary>Returns true if screen point (Input System bottom-left y-up) hits the visible panel.</summary>
        internal static bool ClaimsPress(Vector2 screenPos)
        {
            var inst = Instance;
            if (inst == null || !inst._visible || inst._suppressedByModal
                || ShouldSuppressForModal(BugReports.Active, Ui.Instance?.Pause?.Blocking == true)
                || inst._card == null || inst._card.panel is not { } panel) return false;
            var at = RuntimePanelUtils.ScreenToPanel(panel, new Vector2(screenPos.x, Screen.height - screenPos.y));
            return inst._card.worldBound.Contains(at);
        }

        /// <summary>Maps a local x coordinate inside a plot of <paramref name="width"/> to a bar index in [0, count).</summary>
        public static int PickBarIndex(float localX, float width, int count)
        {
            if (count <= 0 || width <= 0f || !float.IsFinite(localX)) return -1;
            int idx = Mathf.FloorToInt(localX / width * count);
            return Mathf.Clamp(idx, 0, count - 1);
        }

        public void Toggle() => SetVisible(!_visible);

        internal void SyncModalSuppression(bool suppressed)
        {
            if (!_visible || _card == null) return;
            if (suppressed == _suppressedByModal) return;
            _suppressedByModal = suppressed;
            _card.style.display = suppressed ? DisplayStyle.None : DisplayStyle.Flex;
            if (suppressed && _padFocus)
            {
                _padFocus = false;
                SyncToolbarStyles();
            }
        }

        internal void EnsureCollectorAcquired()
        {
            if (!_visible) return;
            var collector = FrameTelemetryCollector.Ensure() ?? GetComponent<FrameTelemetryCollector>();
            collector?.Acquire(this);
        }

        public void SetVisible(bool on)
        {
            if (_visible == on) return;
            _visible = on;
            if (on)
            {
                AllocateMeshes();
                if (_card == null) CreatePanel();
                _suppressedByModal = ShouldSuppressForModal(BugReports.Active, Ui.Instance?.Pause?.Blocking == true);
                if (_card != null) _card.style.display = _suppressedByModal ? DisplayStyle.None : DisplayStyle.Flex;
                RestorePosition();
                SyncLook(force: true);
                EnsureCollectorAcquired();
                _nextPlot = _nextText = 0.0;
                _pinnedDisp = _pinnedGame = _hoverDisp = _hoverGame = -1;
                _paused = false;
                SyncToolbarStyles();
            }
            else
            {
                _suppressedByModal = false;
                if (_card != null) _card.style.display = DisplayStyle.None;
                _padFocus = false;
                (FrameTelemetryCollector.Instance ?? GetComponent<FrameTelemetryCollector>())?.Release(this);
                DisposeMeshes();
            }
        }

        public void SetWindowIndex(int index)
        {
            int clamped = Mathf.Clamp(index, 0, WindowOptions.Length - 1);
            if (_windowIdx == clamped) return;
            _windowIdx = clamped;
            _hoverDisp = _pinnedDisp = _hoverGame = _pinnedGame = -1;
            SyncToolbarStyles();
            _nextPlot = _nextText = 0.0;
        }

        public void SetPaused(bool paused)
        {
            if (_paused == paused) return;
            _paused = paused;
            if (!paused) { _pinnedDisp = -1; _pinnedGame = -1; }
            SyncToolbarStyles();
            RefreshInspectionText();
        }

        public string ExportNow()
        {
            var collector = FrameTelemetryCollector.Instance;
            if (collector == null) return "";
            string level = GameHost.Instance?.View.Current?.World.Level ?? "unknown";
            string shortLevel = ShortLevelSlug(level);
            string dir = Path.Combine(Paths.Data, "telemetry");
            string file = $"telemetry_{DateTime.Now:yyyy-MM-dd_HHmmss}_{shortLevel}.csv";
            if (!TelemetryCsv.TryResolveCsvPath(file, dir, allowAbsolute: false, out string path))
            {
                SetExportNote("Export refused (invalid path)");
                return "";
            }
            int rows = collector.ExportCsv(path, WindowSeconds);
            if (rows >= 0)
            {
                SetExportNote($"Saved {file} ({rows} rows)");
                Debug.Log($"ffx telemetry: exported {rows} rows to {path}");
                return path;
            }
            SetExportNote("Export failed (see player log)");
            return "";
        }

        private void SetExportNote(string msg)
        {
            if (_exportNote == null) return;
            _exportNote.text = msg;
            _exportNote.style.display = DisplayStyle.Flex;
            _exportNoteUntil = Time.realtimeSinceStartupAsDouble + 4.0;
        }

        private void Update()
        {
            var host = GameHost.Instance;
            if (host == null || !host.Started) return;
            var keys = Keyboard.current;
            if (!BugReports.Active)
            {
                bool shift = keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed);
                if (shift && FfxuKeys.PressedFree(host, FfxuAction.FrameTimes))
                {
                    Toggle();
                    return;
                }
            }
            if (!_visible || _card == null) return;
            EnsureCollectorAcquired();
            bool suppressed = ShouldSuppressForModal(BugReports.Active, Ui.Instance?.Pause?.Blocking == true);
            SyncModalSuppression(suppressed);
            if (suppressed) return;

            long selfStart = Stopwatch.GetTimestamp();
            HandleControls(keys, Gamepad.current, host);
            DevPanelScale.Apply(_settings, Screen.width, Screen.height);
            if (_lookRev != Looks.LiveLook.Revision) SyncLook(force: false);

            double now = Time.realtimeSinceStartupAsDouble;
            if (_exportNote != null && _exportNoteUntil > 0 && now >= _exportNoteUntil)
            {
                _exportNote.style.display = DisplayStyle.None;
                _exportNoteUntil = 0;
            }

            if (!_paused && now >= _nextPlot)
            {
                _nextPlot = now + PlotIntervalSeconds;
                PullWindowData(now);
                _displayPlot?.MarkDirtyRepaint();
                _gamePlot?.MarkDirtyRepaint();
            }

            if (now >= _nextText)
            {
                _nextText = now + TextIntervalSeconds;
                if (!_paused) PullWindowData(now);
                RefreshText();
            }

            double selfMs = (Stopwatch.GetTimestamp() - selfStart) * 1000.0 / Stopwatch.Frequency;
            _selfCostEmaMs = _selfCostEmaMs <= 0.0 ? selfMs : _selfCostEmaMs + (selfMs - _selfCostEmaMs) * 0.05;
        }

        private void HandleControls(Keyboard? keys, Gamepad? pad, GameHost host)
        {
            if (!FfxuKeys.HotkeysFree(host)) return;
            bool shift = keys != null && (keys.leftShiftKey.isPressed || keys.rightShiftKey.isPressed);
            if (keys != null && shift)
            {
                if (keys.pKey.wasPressedThisFrame) SetPaused(!_paused);
                else if (keys.digit1Key.wasPressedThisFrame) SetWindowIndex(0);
                else if (keys.digit2Key.wasPressedThisFrame) SetWindowIndex(1);
                else if (keys.digit3Key.wasPressedThisFrame) SetWindowIndex(2);
                else if (keys.eKey.wasPressedThisFrame) ExportNow();
                else if (keys.tabKey.wasPressedThisFrame) { _padFocus = !_padFocus; SyncToolbarStyles(); }
            }
            if (pad != null && pad.leftShoulder.isPressed && pad.rightShoulder.wasPressedThisFrame)
            {
                _padFocus = !_padFocus;
                SyncToolbarStyles();
            }
            if (_paused && !_padFocus)
            {
                int step = 0;
                if (keys != null)
                {
                    if (keys.leftArrowKey.wasPressedThisFrame) step = -1;
                    else if (keys.rightArrowKey.wasPressedThisFrame) step = 1;
                }
                if (step != 0) StepFrozenBar(step);
            }
            if (!_padFocus) return;

            int move = 0;
            bool activate = false, exit = false;
            if (keys != null)
            {
                if (keys.leftArrowKey.wasPressedThisFrame) move = -1;
                else if (keys.rightArrowKey.wasPressedThisFrame) move = 1;
                if (keys.enterKey.wasPressedThisFrame || keys.spaceKey.wasPressedThisFrame) activate = true;
                if (keys.escapeKey.wasPressedThisFrame) exit = true;
            }
            if (pad != null)
            {
                if (pad.dpad.left.wasPressedThisFrame) move = -1;
                else if (pad.dpad.right.wasPressedThisFrame) move = 1;
                if (pad.buttonSouth.wasPressedThisFrame) activate = true;
                if (pad.buttonEast.wasPressedThisFrame) exit = true;
            }
            if (exit) { _padFocus = false; SyncToolbarStyles(); return; }
            if (move != 0)
            {
                _toolbarCursor = (_toolbarCursor + move + _toolbarButtons.Length) % _toolbarButtons.Length;
                SyncToolbarStyles();
            }
            if (activate) ActivateToolbar(_toolbarCursor);
        }

        private void ActivateToolbar(int idx)
        {
            switch (idx)
            {
                case 0: SetWindowIndex(0); break;
                case 1: SetWindowIndex(1); break;
                case 2: SetWindowIndex(2); break;
                case 3: SetPaused(!_paused); break;
                case 4: ExportNow(); break;
                case 5: SetVisible(false); break;
            }
        }

        private void StepFrozenBar(int delta)
        {
            if (_pinnedGame >= 0 && _gameCount > 0)
            {
                _pinnedGame = Mathf.Clamp(_pinnedGame + delta, 0, _gameCount - 1);
                _gamePlot?.MarkDirtyRepaint();
                RefreshInspectionText();
            }
            else if (_dispCount > 0)
            {
                int cur = _pinnedDisp >= 0 ? _pinnedDisp : _dispCount - 1;
                _pinnedDisp = Mathf.Clamp(cur + delta, 0, _dispCount - 1);
                _displayPlot?.MarkDirtyRepaint();
                RefreshInspectionText();
            }
        }

        private void PullWindowData(double now)
        {
            var collector = FrameTelemetryCollector.Instance;
            if (collector == null) { _dispCount = _gameCount = 0; return; }
            _snapshotNow = now;
            double win = WindowSeconds;
            _dispCount = collector.DisplayRing.CopyWindow(now, win, _dispBuf);
            _gameCount = collector.GameRing.CopyWindow(now, win, _gameBuf);
            // Auto-scale display plot ceiling cleanly (16.7 / 33.3 / 50 ms).
            float maxWork = 0f;
            for (int i = 0; i < _dispCount; i++)
                if (_dispBuf[i].MainWorkMs > maxWork) maxWork = _dispBuf[i].MainWorkMs;
            _displayPlotMax = maxWork > 30f ? 50f : maxWork > 15f ? 33.33f : 16.7f;

            float maxGame = 0f;
            for (int i = 0; i < _gameCount; i++)
            {
                float tot = _gameBuf[i].FrameMs + _gameBuf[i].SleepMs;
                if (tot > maxGame) maxGame = tot;
            }
            _gamePlotMax = maxGame > 66f ? 100f : maxGame > 45f ? 66.7f : 50f;
        }

        private void RefreshText()
        {
            var collector = FrameTelemetryCollector.Instance;
            var game = GameHost.Instance?.Game;
            float speed = game != null ? (float)game.RunningSpeed : 1f;
            float tickRate = collector != null ? collector.Ticks.RateOver((float)Math.Min(WindowSeconds, 2.0)) : 0f;
            var verdict = TelemetryMath.SummarizeVerdict(tickRate, speed, _dispBuf, _dispCount, _gameBuf, _gameCount);

            if (_verdictLabel != null)
            {
                _sb.Clear();
                verdict.AppendLine(_sb);
                _verdictLabel.text = _sb.ToString();
                if (verdict.ExpectedTicksPerSecond >= 1f)
                {
                    float ratio = verdict.TicksPerSecond / verdict.ExpectedTicksPerSecond;
                    _verdictLabel.style.color = ratio >= 0.90f ? VerdictGood : ratio >= 0.70f ? VerdictWarn : VerdictBad;
                }
                else
                {
                    _verdictLabel.style.color = _wasClassic ? ClassicText : RemasteredText;
                }
            }

            if (_displayAxisLabel != null)
            {
                _sb.Clear();
                _sb.Append("DISPLAY FRAME WORK (").Append(_dispCount).Append(" frames · top ")
                   .Append(_displayPlotMax.ToString("F1", CultureInfo.InvariantCulture)).Append(" ms · guides 6.25 / 10 / 16.7)");
                _displayAxisLabel.text = _sb.ToString();
            }

            if (_gameHeaderLabel != null)
            {
                float dl = TelemetryMath.DeadlineMs(speed);
                _sb.Clear();
                _sb.Append("GAME THREAD 30 Hz LANE (").Append(_gameCount).Append(" updates · deadline ")
                   .Append(dl > 0f ? dl.ToString("F1", CultureInfo.InvariantCulture) + " ms" : "paused")
                   .Append(" at ×").Append(speed.ToString("0.##", CultureInfo.InvariantCulture))
                   .Append(" · top ").Append(_gamePlotMax.ToString("F0", CultureInfo.InvariantCulture)).Append(" ms · red = missed)");
                _gameHeaderLabel.text = _sb.ToString();
            }

            // Summary rows: MainWork, RenderThread, Gpu, FrameGap
            FillDisplayStatRow(_summaryRows[0], 0);
            FillDisplayStatRow(_summaryRows[1], 1);
            FillDisplayStatRow(_summaryRows[2], 2);
            FillDisplayStatRow(_summaryRows[3], 3);

            // 10 main-thread parts
            for (int p = 0; p < TelemetryPartInfo.PartCount; p++)
            {
                var part = (TelemetryPart)p;
                int n = 0;
                float last = 0f;
                for (int i = 0; i < _dispCount; i++)
                {
                    float v = _dispBuf[i].PartMs(part);
                    _scratch[n++] = v;
                    last = v;
                }
                SetRowStats(_partRows[p], TelemetryMath.ComputeStats(_scratch, n, last), null);
            }

            // 6 game-thread rows: Frame, UpdateFFX, GameRender, Boundary, Flip, Sleep
            for (int g = 0; g < 6; g++)
            {
                int n = 0;
                float last = 0f;
                for (int i = 0; i < _gameCount; i++)
                {
                    float v = GameField(_gameBuf[i], g);
                    _scratch[n++] = v;
                    last = v;
                }
                SetRowStats(_gameRows[g], TelemetryMath.ComputeStats(_scratch, n, last), "inactive");
            }

            // Per-mod Lua rows
            if (collector != null && _modsSection != null)
            {
                int mods = Math.Min(collector.ModRing.ModCount, MaxModRows);
                _modsSection.style.display = mods > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                for (int i = 0; i < MaxModRows; i++)
                {
                    if (i < mods)
                    {
                        _modRows[i].Row.style.display = DisplayStyle.Flex;
                        _modRows[i].Name.text = collector.ModRing.ModId(i);
                        var ms = collector.ModRing.ComputeStats(i, _snapshotNow, WindowSeconds, _scratch);
                        SetRowStats(_modRows[i], ms, null);
                    }
                    else
                    {
                        _modRows[i].Row.style.display = DisplayStyle.None;
                    }
                }
            }

            RefreshInspectionText();
        }

        private void FillDisplayStatRow(in StatRowView row, int kind)
        {
            int n = 0;
            float last = -1f;
            for (int i = 0; i < _dispCount; i++)
            {
                float v = kind switch
                {
                    0 => _dispBuf[i].MainWorkMs,
                    1 => _dispBuf[i].RenderThreadMs,
                    2 => _dispBuf[i].GpuMs,
                    _ => _dispBuf[i].GapMs,
                };
                if (kind == 0 ? v < 0f : v <= 0f) continue;
                _scratch[n++] = v;
                last = v;
            }
            string? unavail = kind == 2 ? FrameTimeSnapshot.GpuUnavailableLabel(SystemInfo.graphicsDeviceType) : "unavailable";
            SetRowStats(row, TelemetryMath.ComputeStats(_scratch, n, last), unavail);
        }

        private static float GameField(in GameUpdateSample u, int field) => field switch
        {
            0 => u.FrameMs,
            1 => u.UpdateMs,
            2 => u.GameRenderMs,
            3 => u.BoundaryMs,
            4 => u.FlipMs,
            _ => u.SleepMs,
        };

        private void SetRowStats(in StatRowView row, in TelemetryStats s, string? unavailableLabel)
        {
            var ci = CultureInfo.InvariantCulture;
            if (!s.Available)
            {
                row.Last.text = unavailableLabel ?? "-";
                row.Mean.text = "-";
                row.P95.text = "-";
                row.P99.text = "-";
                row.Max.text = "-";
                return;
            }
            row.Last.text = s.Last.ToString("F2", ci);
            row.Mean.text = s.Mean.ToString("F2", ci);
            row.P95.text = s.P95.ToString("F2", ci);
            row.P99.text = s.P99.ToString("F2", ci);
            row.Max.text = s.Max.ToString("F2", ci);
        }

        private void RefreshInspectionText()
        {
            if (_inspectLabel == null) return;
            var ci = CultureInfo.InvariantCulture;
            int gIdx = _pinnedGame >= 0 ? _pinnedGame : _hoverGame;
            int dIdx = _pinnedDisp >= 0 ? _pinnedDisp : _hoverDisp;
            if (gIdx >= 0 && gIdx < _gameCount)
            {
                ref readonly var u = ref _gameBuf[gIdx];
                _sb.Clear();
                _sb.Append(_pinnedGame >= 0 ? "[FROZEN] " : "[HOVER] ")
                   .Append("Update #").Append(u.Seq)
                   .Append(" · frame ").Append(u.FrameMs.ToString("F2", ci)).Append(" ms");
                if (u.MissedDeadline)
                    _sb.Append(" (MISSED >").Append(TelemetryMath.DeadlineMs(u.Speed).ToString("F1", ci)).Append(')');
                _sb.Append(" · updateFFX ").Append(u.UpdateMs.ToString("F2", ci))
                   .Append(" · render ").Append(u.GameRenderMs.ToString("F2", ci))
                   .Append(" · boundary ").Append(u.BoundaryMs.ToString("F2", ci))
                   .Append(" · flip ").Append(u.FlipMs.ToString("F2", ci))
                   .Append(" · sleep ").Append(u.SleepMs.ToString("F2", ci))
                   .Append(" · ticks ").Append(u.Ticks)
                   .Append(" · CanSpeedUp ").Append(u.SpeedUpYes).Append('/').Append(u.SpeedUpNo);
                _inspectLabel.text = _sb.ToString();
                return;
            }
            if (dIdx >= 0 && dIdx < _dispCount)
            {
                ref readonly var d = ref _dispBuf[dIdx];
                _sb.Clear();
                _sb.Append(_pinnedDisp >= 0 ? "[FROZEN] " : "[HOVER] ")
                   .Append("Frame #").Append(d.FrameNumber)
                   .Append(" · main ").Append(d.MainWorkMs.ToString("F2", ci)).Append(" ms (")
                   .Append("Host ").Append(d.GameHostMs.ToString("F2", ci))
                   .Append(" · World ").Append(d.WorldMs.ToString("F2", ci))
                   .Append(" · FX ").Append(d.EffectsMs.ToString("F2", ci))
                   .Append(" · Pose ").Append(d.PoseClothMs.ToString("F2", ci))
                   .Append(" · Cam ").Append(d.CamerasMs.ToString("F2", ci))
                   .Append(" · UI ").Append(d.UiMs.ToString("F2", ci))
                   .Append(" · Mods ").Append(d.ModsMs.ToString("F2", ci))
                   .Append(" · Render ").Append(d.RenderRecordMs.ToString("F2", ci))
                   .Append(" · Other ").Append(d.OtherMs.ToString("F2", ci))
                   .Append(") · Waits ").Append(d.WaitsMs.ToString("F2", ci))
                   .Append(" · RT ").Append(d.RenderThreadMs > 0f ? d.RenderThreadMs.ToString("F2", ci) : "n/a")
                   .Append(" · GPU ").Append(d.GpuMs > 0f ? d.GpuMs.ToString("F2", ci) : "n/a");
                _inspectLabel.text = _sb.ToString();
                return;
            }
            _inspectLabel.text = _paused
                ? "Paused · Click or use ←/→ to inspect a bar · Shift+P Resume"
                : "Hover or click a bar to freeze & inspect · Drag title to move · Shift+P Pause · Shift+1/2/3 Window · Shift+E CSV · LB+RB Pad focus";
        }

        // ---- UI construction ---------------------------------------------------------------------------------------

        private void CreatePanel()
        {
            AllocateMeshes();
            _settings = ScriptableObject.CreateInstance<PanelSettings>();
            DevPanelScale.Apply(_settings, Screen.width, Screen.height);
            _settings.sortingOrder = FFXU.Runtime.UI.PanelSortOrder.DevOverlay;
            _settings.themeStyleSheet = Resources.Load<ThemeStyleSheet>("StateOverlayTheme");

            var layer = new GameObject("Frame-telemetry panel");
            layer.SetActive(false);
            layer.transform.SetParent(transform, false);
            var doc = layer.AddComponent<UIDocument>();
            doc.panelSettings = _settings;
            layer.SetActive(true);

            var root = doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            _safe = UI.SafeArea.Create(root);
            _safe.pickingMode = PickingMode.Ignore;

            _card = new VisualElement { name = "frame-telemetry-card", pickingMode = PickingMode.Position };
            _card.style.position = Position.Absolute;
            _card.style.width = PanelWidth;
            _card.style.paddingLeft = _card.style.paddingRight = 10;
            _card.style.paddingTop = 6;
            _card.style.paddingBottom = 8;
            _card.style.borderTopWidth = 2;
            _card.style.borderBottomWidth = _card.style.borderLeftWidth = _card.style.borderRightWidth = 1;
            _card.style.borderTopLeftRadius = _card.style.borderTopRightRadius =
                _card.style.borderBottomLeftRadius = _card.style.borderBottomRightRadius = 4;
            _card.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) GameInput.WithholdMouseButton(0); });

            // Title & toolbar row (drag handle)
            _titleRow = new VisualElement { name = "telemetry-title-row", pickingMode = PickingMode.Position };
            _titleRow.style.flexDirection = FlexDirection.Row;
            _titleRow.style.alignItems = Align.Center;
            _titleRow.style.paddingLeft = _titleRow.style.paddingRight = 6;
            _titleRow.style.paddingTop = _titleRow.style.paddingBottom = 4;
            _titleRow.style.marginBottom = 4;
            _titleRow.style.borderBottomWidth = 1;
            _titleLabel = MakeLabel("FRAME TELEMETRY  ·  Shift+F9  ⋮⋮", 12, FontStyle.Bold);
            _titleLabel.style.flexGrow = 1;
            _titleRow.Add(_titleLabel);

            for (int i = 0; i < 3; i++)
            {
                int captured = i;
                var b = MakeToolbarButton(WindowLabels[i], () => SetWindowIndex(captured));
                _winButtons[i] = b;
                _toolbarButtons[i] = b;
                _titleRow.Add(b);
            }
            _pauseButton = MakeToolbarButton("Pause", () => SetPaused(!_paused));
            _toolbarButtons[3] = _pauseButton;
            _titleRow.Add(_pauseButton);

            _exportButton = MakeToolbarButton("Export CSV", () => ExportNow());
            _toolbarButtons[4] = _exportButton;
            _titleRow.Add(_exportButton);

            _closeButton = MakeToolbarButton("×", () => SetVisible(false));
            _closeButton.style.minWidth = 22;
            _toolbarButtons[5] = _closeButton;
            _titleRow.Add(_closeButton);
            _card.Add(_titleRow);

            // Verdict banner
            _verdictLabel = MakeLabel("Collecting frame telemetry…", 11, FontStyle.Bold);
            _verdictLabel.style.marginBottom = 4;
            _verdictLabel.style.whiteSpace = WhiteSpace.Normal;
            _card.Add(_verdictLabel);

            // Display frame plot
            _displayAxisLabel = MakeLabel("DISPLAY FRAME WORK", 9, FontStyle.Bold);
            _displayAxisLabel.style.marginBottom = 2;
            _card.Add(_displayAxisLabel);

            _displayPlot = new VisualElement { name = "telemetry-display-plot", pickingMode = PickingMode.Position };
            _displayPlot.style.height = DisplayPlotHeight;
            _displayPlot.style.borderTopWidth = _displayPlot.style.borderBottomWidth =
                _displayPlot.style.borderLeftWidth = _displayPlot.style.borderRightWidth = 1;
            _displayPlot.generateVisualContent += DrawDisplayPlot;
            _displayPlot.RegisterCallback<PointerMoveEvent>(OnDisplayHover);
            _displayPlot.RegisterCallback<PointerLeaveEvent>(_ => { _hoverDisp = -1; _displayPlot.MarkDirtyRepaint(); RefreshInspectionText(); });
            _displayPlot.RegisterCallback<PointerDownEvent>(OnDisplayClick);
            _card.Add(_displayPlot);

            // Legend row
            var legend = new VisualElement { pickingMode = PickingMode.Ignore };
            legend.style.flexDirection = FlexDirection.Row;
            legend.style.flexWrap = Wrap.Wrap;
            legend.style.marginTop = 3;
            legend.style.marginBottom = 4;
            for (int p = 0; p < TelemetryPartInfo.WorkPartCount; p++)
            {
                var item = new VisualElement { pickingMode = PickingMode.Ignore };
                item.style.flexDirection = FlexDirection.Row;
                item.style.alignItems = Align.Center;
                item.style.marginRight = 8;
                var sw = new VisualElement { pickingMode = PickingMode.Ignore };
                sw.style.width = sw.style.height = 8;
                sw.style.marginRight = 3;
                sw.style.backgroundColor = (Color)TelemetryPartInfo.Colors[p];
                item.Add(sw);
                item.Add(MakeLabel(TelemetryPartInfo.ShortNames[p], 9, FontStyle.Normal));
                legend.Add(item);
            }
            _card.Add(legend);

            // 30 Hz game-thread lane
            _gameHeaderLabel = MakeLabel("GAME THREAD 30 Hz LANE", 9, FontStyle.Bold);
            _gameHeaderLabel.style.marginBottom = 2;
            _card.Add(_gameHeaderLabel);

            _gamePlot = new VisualElement { name = "telemetry-game-plot", pickingMode = PickingMode.Position };
            _gamePlot.style.height = GamePlotHeight;
            _gamePlot.style.borderTopWidth = _gamePlot.style.borderBottomWidth =
                _gamePlot.style.borderLeftWidth = _gamePlot.style.borderRightWidth = 1;
            _gamePlot.generateVisualContent += DrawGamePlot;
            _gamePlot.RegisterCallback<PointerMoveEvent>(OnGameHover);
            _gamePlot.RegisterCallback<PointerLeaveEvent>(_ => { _hoverGame = -1; _gamePlot.MarkDirtyRepaint(); RefreshInspectionText(); });
            _gamePlot.RegisterCallback<PointerDownEvent>(OnGameClick);
            _card.Add(_gamePlot);

            // Inspect strip + export confirmation
            _inspectLabel = MakeLabel("Hover or click a bar to freeze & inspect", 9, FontStyle.Normal);
            _inspectLabel.style.marginTop = 3;
            _inspectLabel.style.marginBottom = 4;
            _inspectLabel.style.whiteSpace = WhiteSpace.Normal;
            _card.Add(_inspectLabel);

            _exportNote = MakeLabel("", 9, FontStyle.Bold);
            _exportNote.style.display = DisplayStyle.None;
            _exportNote.style.color = VerdictGood;
            _exportNote.style.marginBottom = 3;
            _card.Add(_exportNote);

            // Two-column tables: Left = Display parts; Right = Summary + Game Thread + Lua Mods
            var tables = new VisualElement { pickingMode = PickingMode.Ignore };
            tables.style.flexDirection = FlexDirection.Row;
            var leftCol = new VisualElement { pickingMode = PickingMode.Ignore };
            leftCol.style.flexGrow = 1;
            leftCol.style.flexBasis = 0;
            leftCol.style.marginRight = 8;

            var rightCol = new VisualElement { pickingMode = PickingMode.Ignore };
            rightCol.style.flexGrow = 1;
            rightCol.style.flexBasis = 0;

            leftCol.Add(MakeTableHeader("MAIN THREAD PARTS (ms)"));
            for (int p = 0; p < TelemetryPartInfo.PartCount; p++)
            {
                _partRows[p] = MakeStatRow(TelemetryPartInfo.Names[p], TelemetryPartInfo.Colors[p]);
                leftCol.Add(_partRows[p].Row);
            }

            rightCol.Add(MakeTableHeader("FRAME TOTALS (ms)"));
            string[] summaryNames = { "Main Work", "Render Thread", "GPU", "Frame Gap" };
            Color32[] summaryCols =
            {
                new Color32(0x87, 0xce, 0xc0, 0xff),
                new Color32(0x63, 0xb3, 0xed, 0xff),
                new Color32(0x9a, 0xe6, 0xb4, 0xff),
                new Color32(0xa0, 0xae, 0xc0, 0xff),
            };
            for (int i = 0; i < 4; i++)
            {
                _summaryRows[i] = MakeStatRow(summaryNames[i], summaryCols[i]);
                rightCol.Add(_summaryRows[i].Row);
            }

            rightCol.Add(MakeTableHeader("GAME THREAD (ms)", marginTop: 4));
            string[] gameNames = { "Game Frame", "updateFFX", "Game Render", "Boundary", "Flip", "Sleep/Out" };
            Color32[] gameCols =
            {
                new Color32(0xe2, 0xe8, 0xf0, 0xff),
                ColGameUpdate, ColGameRender, ColGameOther, ColGameOther, ColGameSleep,
            };
            for (int i = 0; i < 6; i++)
            {
                _gameRows[i] = MakeStatRow(gameNames[i], gameCols[i]);
                rightCol.Add(_gameRows[i].Row);
            }

            _modsSection = new VisualElement { pickingMode = PickingMode.Ignore };
            _modsSection.style.display = DisplayStyle.None;
            _modsSection.Add(MakeTableHeader("LUA MODS (ms)", marginTop: 4));
            for (int i = 0; i < MaxModRows; i++)
            {
                _modRows[i] = MakeStatRow("", TelemetryPartInfo.Colors[(int)TelemetryPart.Mods]);
                _modRows[i].Row.style.display = DisplayStyle.None;
                _modsSection.Add(_modRows[i].Row);
            }
            rightCol.Add(_modsSection);

            tables.Add(leftCol);
            tables.Add(rightCol);
            _card.Add(tables);

            _safe.Add(_card);
            _drag = WindowDrag.Attach(
                _titleRow, _card, () => _safe, () => _visible,
                onMove: pos => { _pos = pos; _hasPos = true; WindowDrag.ApplyTopLeft(_card, pos); },
                onDrop: SavePosition);
            _safe.RegisterCallback<GeometryChangedEvent>(_ => ClampPositionToSafeArea());
            _card.RegisterCallback<GeometryChangedEvent>(_ => ClampPositionToSafeArea());
        }

        private void OnDisplayHover(PointerMoveEvent e)
        {
            if (_displayPlot == null || _dispCount <= 0) return;
            int idx = PickBarIndex(e.localPosition.x, _displayPlot.contentRect.width, _dispCount);
            if (idx != _hoverDisp)
            {
                _hoverDisp = idx;
                _hoverGame = -1;
                _displayPlot.MarkDirtyRepaint();
                RefreshInspectionText();
            }
        }

        private void OnDisplayClick(PointerDownEvent e)
        {
            if (e.button != 0 || _displayPlot == null || _dispCount <= 0) return;
            GameInput.WithholdMouseButton(0);
            int idx = PickBarIndex(e.localPosition.x, _displayPlot.contentRect.width, _dispCount);
            if (_pinnedDisp == idx && _paused)
            {
                SetPaused(false);
            }
            else
            {
                _pinnedDisp = idx;
                _pinnedGame = -1;
                _paused = true;
                SyncToolbarStyles();
                _displayPlot.MarkDirtyRepaint();
                _gamePlot?.MarkDirtyRepaint();
                RefreshInspectionText();
            }
            e.StopPropagation();
        }

        private void OnGameHover(PointerMoveEvent e)
        {
            if (_gamePlot == null || _gameCount <= 0) return;
            int idx = PickBarIndex(e.localPosition.x, _gamePlot.contentRect.width, _gameCount);
            if (idx != _hoverGame)
            {
                _hoverGame = idx;
                _hoverDisp = -1;
                _gamePlot.MarkDirtyRepaint();
                RefreshInspectionText();
            }
        }

        private void OnGameClick(PointerDownEvent e)
        {
            if (e.button != 0 || _gamePlot == null || _gameCount <= 0) return;
            GameInput.WithholdMouseButton(0);
            int idx = PickBarIndex(e.localPosition.x, _gamePlot.contentRect.width, _gameCount);
            if (_pinnedGame == idx && _paused)
            {
                SetPaused(false);
            }
            else
            {
                _pinnedGame = idx;
                _pinnedDisp = -1;
                _paused = true;
                SyncToolbarStyles();
                _gamePlot.MarkDirtyRepaint();
                _displayPlot?.MarkDirtyRepaint();
                RefreshInspectionText();
            }
            e.StopPropagation();
        }

        // ---- Mesh drawing (zero-allocation NativeArray bulk upload) ------------------------------------------------

        private void AllocateMeshes()
        {
            if (_meshesAllocated) return;
            _dispVerts = new NativeArray<Vertex>(MaxDisplayQuads * 4, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _dispIndices = new NativeArray<ushort>(MaxDisplayQuads * 6, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            FillQuadIndices(_dispIndices, MaxDisplayQuads);
            _gameVerts = new NativeArray<Vertex>(MaxGameQuads * 4, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            _gameIndices = new NativeArray<ushort>(MaxGameQuads * 6, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            FillQuadIndices(_gameIndices, MaxGameQuads);
            _meshesAllocated = true;
        }

        private static void FillQuadIndices(NativeArray<ushort> indices, int quads)
        {
            for (int q = 0; q < quads; q++)
            {
                int i = q * 6;
                ushort v = (ushort)(q * 4);
                indices[i] = v;
                indices[i + 1] = (ushort)(v + 1);
                indices[i + 2] = (ushort)(v + 2);
                indices[i + 3] = (ushort)(v + 2);
                indices[i + 4] = (ushort)(v + 3);
                indices[i + 5] = v;
            }
        }

        private void DrawDisplayPlot(MeshGenerationContext ctx)
        {
            if (!_meshesAllocated || _displayPlot == null) return;
            long t0 = Stopwatch.GetTimestamp();
            var rect = _displayPlot.contentRect;
            if (rect.width <= 1f || rect.height <= 1f) return;
            float w = rect.width, h = rect.height, maxMs = _displayPlotMax;
            int q = 0;

            // Guide lines: 6.25, 10, 16.7 ms
            EmitGuide(ref _dispVerts, ref q, MaxDisplayQuads, w, h, 6.25f, maxMs, ColGuide);
            EmitGuide(ref _dispVerts, ref q, MaxDisplayQuads, w, h, 10f, maxMs, ColGuide);
            EmitGuide(ref _dispVerts, ref q, MaxDisplayQuads, w, h, 16.7f, maxMs, ColGuide);

            if (_dispCount > 0)
            {
                float dx = w / _dispCount;
                float gap = dx > 3f ? 0.5f : 0f;
                for (int i = 0; i < _dispCount; i++)
                {
                    ref readonly var s = ref _dispBuf[i];
                    float x0 = i * dx;
                    float x1 = x0 + Math.Max(1f, dx - gap);
                    float yBottom = h;
                    for (int p = 0; p < TelemetryPartInfo.WorkPartCount; p++)
                    {
                        float ms = s.PartMs((TelemetryPart)p);
                        if (ms <= 0.01f) continue;
                        float segH = ms / maxMs * h;
                        float yTop = Math.Max(0f, yBottom - segH);
                        if (yBottom - yTop >= 0.4f && q < MaxDisplayQuads)
                            EmitQuad(ref _dispVerts, q++, x0, yTop, x1, yBottom, TelemetryPartInfo.Colors[p]);
                        yBottom = yTop;
                        if (yBottom <= 0f) break;
                    }
                }
                int activeBar = _pinnedDisp >= 0 ? _pinnedDisp : _hoverDisp;
                if (activeBar >= 0 && activeBar < _dispCount && q < MaxDisplayQuads)
                {
                    float cx = (activeBar + 0.5f) * dx;
                    EmitQuad(ref _dispVerts, q++, cx - 0.75f, 0f, cx + 0.75f, h, ColCursor);
                }
            }
            if (q > 0)
            {
                var mesh = ctx.Allocate(q * 4, q * 6);
                mesh.SetAllVertices(new NativeSlice<Vertex>(_dispVerts, 0, q * 4));
                mesh.SetAllIndices(new NativeSlice<ushort>(_dispIndices, 0, q * 6));
            }
            double msDraw = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            _selfCostEmaMs += msDraw * 0.05;
        }

        private void DrawGamePlot(MeshGenerationContext ctx)
        {
            if (!_meshesAllocated || _gamePlot == null) return;
            var rect = _gamePlot.contentRect;
            if (rect.width <= 1f || rect.height <= 1f) return;
            float w = rect.width, h = rect.height, maxMs = _gamePlotMax;
            int q = 0;

            float speed = GameHost.Instance?.Game is { } gm ? (float)gm.RunningSpeed : 1f;
            float deadline = TelemetryMath.DeadlineMs(speed);
            if (deadline > 0f && deadline < maxMs)
                EmitGuide(ref _gameVerts, ref q, MaxGameQuads, w, h, deadline, maxMs, ColDeadlineGuide);

            if (_gameCount > 0)
            {
                float dx = w / _gameCount;
                float gap = dx > 3f ? 0.6f : 0f;
                for (int i = 0; i < _gameCount; i++)
                {
                    ref readonly var u = ref _gameBuf[i];
                    float x0 = i * dx;
                    float x1 = x0 + Math.Max(1f, dx - gap);
                    float y = h;
                    bool miss = u.MissedDeadline;
                    y = StackSeg(ref _gameVerts, ref q, MaxGameQuads, x0, x1, y, u.UpdateMs, maxMs, h, miss ? ColMissedUpdate : ColGameUpdate);
                    y = StackSeg(ref _gameVerts, ref q, MaxGameQuads, x0, x1, y, u.GameRenderMs, maxMs, h, miss ? ColMissedRender : ColGameRender);
                    y = StackSeg(ref _gameVerts, ref q, MaxGameQuads, x0, x1, y, u.BoundaryMs + u.FlipMs, maxMs, h, miss ? ColMissedOther : ColGameOther);
                    StackSeg(ref _gameVerts, ref q, MaxGameQuads, x0, x1, y, u.SleepMs, maxMs, h, ColGameSleep);
                }
                int activeBar = _pinnedGame >= 0 ? _pinnedGame : _hoverGame;
                if (activeBar >= 0 && activeBar < _gameCount && q < MaxGameQuads)
                {
                    float cx = (activeBar + 0.5f) * dx;
                    EmitQuad(ref _gameVerts, q++, cx - 0.75f, 0f, cx + 0.75f, h, ColCursor);
                }
            }
            if (q > 0)
            {
                var mesh = ctx.Allocate(q * 4, q * 6);
                mesh.SetAllVertices(new NativeSlice<Vertex>(_gameVerts, 0, q * 4));
                mesh.SetAllIndices(new NativeSlice<ushort>(_gameIndices, 0, q * 6));
            }
        }

        private static float StackSeg(
            ref NativeArray<Vertex> verts, ref int q, int maxQ,
            float x0, float x1, float yBottom, float ms, float maxMs, float h, Color32 color)
        {
            if (ms <= 0.01f || yBottom <= 0f || q >= maxQ) return yBottom;
            float yTop = Math.Max(0f, yBottom - ms / maxMs * h);
            if (yBottom - yTop >= 0.4f) EmitQuad(ref verts, q++, x0, yTop, x1, yBottom, color);
            return yTop;
        }

        private static void EmitGuide(
            ref NativeArray<Vertex> verts, ref int q, int maxQ,
            float w, float h, float ms, float maxMs, Color32 color)
        {
            if (ms <= 0f || ms >= maxMs || q >= maxQ) return;
            float y = h - ms / maxMs * h;
            EmitQuad(ref verts, q++, 0f, y, w, y + 1f, color);
        }

        private static void EmitQuad(ref NativeArray<Vertex> verts, int index, float l, float t, float r, float b, Color32 tint)
        {
            int i = index * 4;
            var v = new Vertex { tint = tint, position = new Vector3(l, t, Vertex.nearZ) };
            verts[i] = v;
            v.position.x = r; verts[i + 1] = v;
            v.position.y = b; verts[i + 2] = v;
            v.position.x = l; verts[i + 3] = v;
        }

        // ---- Look & position helpers -------------------------------------------------------------------------------

        internal void SyncLook(bool force)
        {
            bool classic = Looks.LiveLook.Classic;
            _lookRev = Looks.LiveLook.Revision;
            if (!force && classic == _wasClassic) return;
            _wasClassic = classic;
            ApplyLook(classic);
        }

        internal void ApplyLook(bool classic)
        {
            if (_card == null) return;
            Color bg = classic ? ClassicBg : RemasteredBg;
            Color hdr = classic ? ClassicHeaderBg : RemasteredHeaderBg;
            Color plot = classic ? ClassicPlotBg : RemasteredPlotBg;
            Color border = classic ? ClassicBorder : RemasteredBorder;
            Color accent = classic ? ClassicAccent : RemasteredAccent;
            Color text = classic ? ClassicText : RemasteredText;
            Color sub = classic ? ClassicSubText : RemasteredSubText;

            _card.style.backgroundColor = bg;
            _card.style.borderTopColor = accent;
            _card.style.borderBottomColor = _card.style.borderLeftColor = _card.style.borderRightColor = border;
            _card.style.color = text;
            if (_titleRow != null)
            {
                _titleRow.style.backgroundColor = hdr;
                _titleRow.style.borderBottomColor = border;
            }
            if (_titleLabel != null) _titleLabel.style.color = accent;
            if (_displayAxisLabel != null) _displayAxisLabel.style.color = sub;
            if (_gameHeaderLabel != null) _gameHeaderLabel.style.color = sub;
            if (_inspectLabel != null) _inspectLabel.style.color = sub;
            if (_displayPlot != null)
            {
                _displayPlot.style.backgroundColor = plot;
                _displayPlot.style.borderTopColor = _displayPlot.style.borderBottomColor =
                    _displayPlot.style.borderLeftColor = _displayPlot.style.borderRightColor = border;
            }
            if (_gamePlot != null)
            {
                _gamePlot.style.backgroundColor = plot;
                _gamePlot.style.borderTopColor = _gamePlot.style.borderBottomColor =
                    _gamePlot.style.borderLeftColor = _gamePlot.style.borderRightColor = border;
            }
            SyncToolbarStyles();
        }

        private void SyncToolbarStyles()
        {
            Color btnBg = _wasClassic ? ClassicBtnBg : RemasteredBtnBg;
            Color btnActive = _wasClassic ? ClassicBtnActive : RemasteredBtnActive;
            Color border = _wasClassic ? ClassicBorder : RemasteredBorder;
            Color text = _wasClassic ? ClassicText : RemasteredText;
            Color focusRing = new Color32(0xf3, 0xc7, 0x87, 0xff);

            if (_pauseButton != null) _pauseButton.text = _paused ? "Resume" : "Pause";
            for (int i = 0; i < _toolbarButtons.Length; i++)
            {
                var b = _toolbarButtons[i];
                if (b == null) continue;
                bool active = (i < 3 && i == _windowIdx) || (i == 3 && _paused);
                bool focused = _padFocus && i == _toolbarCursor;
                b.style.backgroundColor = active ? btnActive : btnBg;
                b.style.color = text;
                b.style.borderTopColor = b.style.borderBottomColor =
                    b.style.borderLeftColor = b.style.borderRightColor = focused ? focusRing : border;
            }
        }

        private void RestorePosition()
        {
            if (_card == null) return;
            var s = UserSettings.Current;
            if (s.TelemetryPanelX >= 0f && s.TelemetryPanelY >= 0f)
            {
                _pos = new Vector2(s.TelemetryPanelX, s.TelemetryPanelY);
                _hasPos = true;
            }
            else if (!_hasPos)
            {
                _pos = new Vector2(16f, 16f);
            }
            ClampPositionToSafeArea();
        }

        private void ClampPositionToSafeArea()
        {
            if (_card == null || _safe == null) return;
            var bounds = _safe.contentRect.size;
            var size = _card.layout.size;
            if (size.x <= 1f) size = new Vector2(PanelWidth, 420f);
            Vector2 clamped = bounds.x > 1f && bounds.y > 1f
                ? WindowDrag.Clamp(_pos, size, bounds)
                : _pos;
            _pos = clamped;
            WindowDrag.ApplyTopLeft(_card, clamped);
        }

        private void SavePosition(Vector2 pos)
        {
            _pos = pos;
            _hasPos = true;
            var s = UserSettings.Current;
            s.TelemetryPanelX = pos.x;
            s.TelemetryPanelY = pos.y;
#if UNITY_EDITOR
            if (UserSettings.RealDataGuard) return;
#endif
            if (!UserSettings.Automated)
                s.Save(Paths.Data);
        }

        // ---- Element builders --------------------------------------------------------------------------------------

        private static Label MakeLabel(string text, float fontSize, FontStyle style)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.style.fontSize = fontSize;
            l.style.unityFontStyleAndWeight = style;
            l.style.marginTop = l.style.marginBottom = l.style.marginLeft = l.style.marginRight = 0;
            l.style.paddingTop = l.style.paddingBottom = l.style.paddingLeft = l.style.paddingRight = 0;
            return l;
        }

        private static Button MakeToolbarButton(string text, Action onClick)
        {
            var b = new Button(onClick) { text = text, focusable = false };
            b.style.fontSize = 10;
            b.style.height = 20;
            b.style.marginLeft = 4;
            b.style.marginTop = b.style.marginBottom = b.style.marginRight = 0;
            b.style.paddingLeft = b.style.paddingRight = 6;
            b.style.paddingTop = b.style.paddingBottom = 0;
            b.style.borderTopWidth = b.style.borderBottomWidth = b.style.borderLeftWidth = b.style.borderRightWidth = 1;
            b.style.borderTopLeftRadius = b.style.borderTopRightRadius =
                b.style.borderBottomLeftRadius = b.style.borderBottomRightRadius = 3;
            b.RegisterCallback<PointerDownEvent>(e => { if (e.button == 0) { GameInput.WithholdMouseButton(0); e.StopPropagation(); } });
            return b;
        }

        private static VisualElement MakeTableHeader(string title, float marginTop = 0f)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.marginTop = marginTop;
            row.style.marginBottom = 2;
            var name = MakeLabel(title, 9, FontStyle.Bold);
            name.style.flexGrow = 1;
            row.Add(name);
            string[] cols = { "Last", "Mean", "P95", "P99", "Max" };
            for (int i = 0; i < cols.Length; i++)
            {
                var c = MakeLabel(cols[i], 9, FontStyle.Bold);
                c.style.width = 40;
                c.style.unityTextAlign = TextAnchor.MiddleRight;
                row.Add(c);
            }
            return row;
        }

        private static StatRowView MakeStatRow(string label, Color32 swatchColor)
        {
            var row = new VisualElement { pickingMode = PickingMode.Ignore };
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.height = 14;
            var sw = new VisualElement { pickingMode = PickingMode.Ignore };
            sw.style.width = sw.style.height = 7;
            sw.style.marginRight = 4;
            sw.style.backgroundColor = (Color)swatchColor;
            row.Add(sw);
            var name = MakeLabel(label, 9.5f, FontStyle.Normal);
            name.style.flexGrow = 1;
            row.Add(name);
            Label Cell()
            {
                var c = MakeLabel("-", 9.5f, FontStyle.Normal);
                c.style.width = 40;
                c.style.unityTextAlign = TextAnchor.MiddleRight;
                row.Add(c);
                return c;
            }
            return new StatRowView
            {
                Row = row,
                Swatch = sw,
                Name = name,
                Last = Cell(),
                Mean = Cell(),
                P95 = Cell(),
                P99 = Cell(),
                Max = Cell(),
            };
        }

        private static string ShortLevelSlug(string level)
        {
            if (string.IsNullOrWhiteSpace(level)) return "room";
            string trimmed = level.Trim().Trim('/');
            int slash = trimmed.LastIndexOf('/');
            string s = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '-') sb.Append(ch);
            }
            return sb.Length > 0 ? sb.ToString() : "room";
        }

        private void DisposeMeshes()
        {
            if (!_meshesAllocated) return;
            _meshesAllocated = false;
            if (_dispVerts.IsCreated) _dispVerts.Dispose();
            if (_dispIndices.IsCreated) _dispIndices.Dispose();
            if (_gameVerts.IsCreated) _gameVerts.Dispose();
            if (_gameIndices.IsCreated) _gameIndices.Dispose();
        }

        private void OnDisable()
        {
            SetVisible(false);
        }

        private void OnDestroy()
        {
            SetVisible(false);
            DisposeMeshes();
            _drag?.Dispose();
            _drag = null;
            if (_settings != null) Destroy(_settings);
            if (Instance == this) Instance = null;
        }
    }
}
