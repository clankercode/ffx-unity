#nullable enable
using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Wakka's Slots Overdrive screen (Element Reels, Attack Reels, Status Reels, Aurochs Reels): three mechanical
    /// scrolling drums drawn from the game's own "FXOD" v3 window record (<see cref="OverdriveWindow"/>) using lazy HD
    /// textures packed from <c>FFX_Data.vbf</c> (<see cref="SlotsAtlas"/>) with a procedural fallback while decoding.
    /// Strict B29: read-only presentation, never intercepts input or writes game memory; every element ignores pointer
    /// picking. Built once; zero per-frame heap allocations on <see cref="Render"/>, <see cref="Place"/>, and mesh
    /// generation.
    /// </summary>
    internal sealed class SlotsView
    {
        private static readonly string[] ReelHeaders = new string[] { "REEL 1", "REEL 2", "REEL 3" };

        private static readonly string[] LockedBadgeLabels = new string[]
        {
            "✓ Fire",
            "✓ Ice",
            "✓ Water",
            "✓ Lightning",
            "✓ Miss",
            "✓ 1 Hit",
            "✓ 2 Hit",
            "✓ Skull",
            "✓ Hourglass",
            "✓ Down",
            "✓ Aurochs",
        };

        private static readonly string[] PairTensionLabels = new string[]
        {
            "2× Fire — match 3rd for Fire Fury!",
            "2× Ice — match 3rd for Ice Fury!",
            "2× Water — match 3rd for Water Fury!",
            "2× Lightning — match 3rd for Thunder Fury!",
            "",
            "2× 1 Hit — match 3rd for 6 Hits!",
            "2× 2 Hit — match 3rd for 12 Hits!",
            "2× Skull — match 3rd for All Foes!",
            "2× Hourglass — match 3rd for Petrify!",
            "2× Down — match 3rd for Full Break!",
            "2× Aurochs — match 3rd for Aurochs Reels!",
        };

        private const string BadgeStop = "STOP";
        private const string BadgeWait = "WAIT";
        private const string BadgeLocking = "LOCKING";
        private const string BadgeLocked = "✓ Locked";

        private readonly VisualElement _root;
        private readonly Label _title;
        private readonly Label _time;
        private readonly VisualElement[] _statusPills = new VisualElement[OverdriveWindow.SlotsReels];
        private readonly Label[] _statusBadges = new Label[OverdriveWindow.SlotsReels];
        private readonly SlotsReelCanvas _canvas;
        private readonly VisualElement _fallbackRow;
        private readonly Label[] _fallbackLabels = new Label[OverdriveWindow.SlotsReels];
        private readonly Label _outcome;
        private readonly Label _hint;
        private readonly SlotsAtlas _atlas = new SlotsAtlas();

        private readonly int[] _earlierPos = new int[OverdriveWindow.SlotsReels];
        private readonly int[] _laterPos = new int[OverdriveWindow.SlotsReels];
        private readonly byte[] _reelState = new byte[OverdriveWindow.SlotsReels];
        private readonly byte[] _stripLen = new byte[OverdriveWindow.SlotsReels];
        private readonly sbyte[] _shimmer = new sbyte[OverdriveWindow.SlotsReels];
        private readonly byte[] _centerSymbol = new byte[OverdriveWindow.SlotsReels];
        private readonly byte[] _strips = new byte[OverdriveWindow.SlotsReels * OverdriveWindow.SlotsStripMax];
        private readonly float[] _displayPos = new float[OverdriveWindow.SlotsReels];
        private readonly float[] _lockFlash = new float[OverdriveWindow.SlotsReels];

        private readonly int[] _pillCache = new int[] { -1, -1, -1 };
        private readonly int[] _fallbackCache = new int[] { -1, -1, -1 };

        private bool _classic;
        private bool _hasEarlier;
        private uint _laterUpdate;
        private int _maxVel = SlotsLogic.DefaultMaxVel;
        private int _reelKindShown = -1;
        private int _timeShown = -1;
        private int _timeUrgency; // 0 normal, 1 warn, 2 crit
        private short _shownState = -1;
        private long _outcomeKey = -1;
        private int _hintStateKey = -1;
        private int _glyphsVersion = -1;
        private int _atlasVersion = -1;
        private bool _matchedShown;
        private bool _canvasDirty;

        internal bool Visible { get; private set; }
        internal VisualElement Root => _root;
        internal SlotsAtlas Atlas => _atlas;
        internal VisualElement Canvas => _canvas;
        internal bool IsClassic => _classic;
        internal string TitleShown { get; private set; } = "";
        internal string OutcomeShown { get; private set; } = "";
        internal string HintShown => _hint.text;
        internal int ActiveReelShown { get; private set; } = -1;
        internal int StoppedCountShown { get; private set; }
        internal bool AtlasReady => _atlas.Ready;

        internal SlotsView(VisualElement parent, bool classic)
        {
            _classic = classic;
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++) _centerSymbol[k] = SlotsLogic.SymbolEmpty;
            for (int i = 0; i < _strips.Length; i++) _strips[i] = SlotsLogic.SymbolEmpty;

            _root = new VisualElement { name = "od-slots", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("od-panel");
            _root.AddToClassList("od-slots-panel");
            _root.EnableInClassList("od-classic", classic);
            _root.usageHints = UsageHints.DynamicTransform;
            parent.Add(_root);

            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("od-head");
            _root.Add(head);
            _title = Ui.Label(head, "od-title", "Slots");
            _time = Ui.Label(head, "od-time");

            var statusRow = new VisualElement { pickingMode = PickingMode.Ignore };
            statusRow.AddToClassList("od-slots-status-row");
            _root.Add(statusRow);
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                var pill = new VisualElement { pickingMode = PickingMode.Ignore };
                pill.AddToClassList("od-slots-pill");
                if (k == 0) pill.AddToClassList("od-slots-pill-first");
                else if (k == OverdriveWindow.SlotsReels - 1) pill.AddToClassList("od-slots-pill-last");
                statusRow.Add(pill);
                Ui.Label(pill, "od-slots-pill-num", ReelHeaders[k]);
                _statusBadges[k] = Ui.Label(pill, "od-slots-pill-badge", BadgeWait);
                _statusPills[k] = pill;
            }

            var drumBox = new VisualElement { pickingMode = PickingMode.Ignore };
            drumBox.AddToClassList("od-slots-drums");
            _root.Add(drumBox);

            _canvas = new SlotsReelCanvas(_atlas, _strips, _stripLen, _displayPos, _reelState, _shimmer, _lockFlash, classic);
            drumBox.Add(_canvas);

            _fallbackRow = new VisualElement { pickingMode = PickingMode.Ignore };
            _fallbackRow.AddToClassList("od-slots-fallback-row");
            drumBox.Add(_fallbackRow);
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                var label = Ui.Label(_fallbackRow, "od-slots-fallback-label");
                if (k == 0) label.AddToClassList("od-slots-fallback-first");
                else if (k == OverdriveWindow.SlotsReels - 1) label.AddToClassList("od-slots-fallback-last");
                _fallbackLabels[k] = label;
            }
            Ui.Show(_fallbackRow, false);

            _outcome = Ui.Label(_root, "od-slots-outcome");
            Ui.Show(_outcome, false);

            _hint = Ui.Label(_root, "od-hint");
            Ui.Show(_root, false);
        }

        /// <summary>Lane B67: switches Remastered vs Classic colours live.</summary>
        internal void SetClassic(bool classic)
        {
            if (_classic == classic) return;
            _classic = classic;
            _root.EnableInClassList("od-classic", classic);
            _canvas.SetClassic(classic);
            if (Visible) _canvasDirty = true;
        }

        /// <summary>Current interpolated 16.16 fixed-point display position for reel <paramref name="reel"/> (<c>0..2</c>).</summary>
        internal float GetReelDisplayPos(int reel) =>
            (uint)reel < (uint)_displayPos.Length ? _displayPos[reel] : 0f;

        /// <summary>Releases any owned HD atlas texture (safe to call from tests or teardown).</summary>
        internal void Dispose() => _atlas.Dispose();

        /// <summary>Once per decoded game update: synchronizes reel data, header, pills, outcome, and hint.</summary>
        internal void Render(OverdriveWindow w)
        {
            bool show = w.Kind == OverdriveWindow.Slots
                && w.State >= OverdriveWindow.SlotsSlideIn
                && w.State <= OverdriveWindow.SlotsSlideOut
                && w.SlotsSpinVisible != 0;

            bool wasVisible = Visible;
            Visible = show;
            Ui.Show(_root, show);

            if (!show)
            {
                if (wasVisible) ResetShownState();
                return;
            }

            int language = GameHost.Instance?.View.Current is { } snap && snap.World.Language != LocalizedAssets.UnknownLanguage
                ? snap.World.Language
                : 1;
            _atlas.EnsureLoading(w.SlotsMagicId, language);
            if (_atlas.Poll() || _atlas.Version != _atlasVersion)
            {
                _atlasVersion = _atlas.Version;
                _canvasDirty = true;
            }

            bool newUpdate = !wasVisible || !_hasEarlier || w.Update != _laterUpdate;
            int maxVel = w.SlotsMaxVel > 0 ? w.SlotsMaxVel : SlotsLogic.DefaultMaxVel;
            if (maxVel != _maxVel) _maxVel = maxVel;

            bool anyReelMoving = false;
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                var r = w.Reels[k];
                byte prevState = _reelState[k];
                int prevLater = _laterPos[k];
                if (r.ReelState != SlotsLogic.ReelStopped) anyReelMoving = true;

                if (newUpdate)
                {
                    _earlierPos[k] = !wasVisible || !_hasEarlier ? r.Pos : prevLater;
                    _laterPos[k] = r.Pos;
                }
                else if (r.Pos != prevLater)
                {
                    _laterPos[k] = r.Pos;
                    _canvasDirty = true;
                }

                if (r.Pos != prevLater || r.ReelState != prevState || r.StripLen != _stripLen[k] || r.Shimmer != _shimmer[k])
                    _canvasDirty = true;

                // Trigger a brief warm lock flash when a reel settles onto its stopped symbol.
                if (wasVisible && prevState != SlotsLogic.ReelStopped && r.ReelState == SlotsLogic.ReelStopped
                    && w.State >= OverdriveWindow.SlotsSpinning)
                {
                    _lockFlash[k] = 1f;
                    _canvasDirty = true;
                }

                _reelState[k] = r.ReelState;
                _stripLen[k] = r.StripLen;
                _shimmer[k] = r.Shimmer;
                _centerSymbol[k] = r.CenterSymbol;

                int dstBase = k * OverdriveWindow.SlotsStripMax;
                for (int j = 0; j < OverdriveWindow.SlotsStripMax; j++)
                {
                    byte sym = r.Strip[j];
                    if (_strips[dstBase + j] != sym)
                    {
                        _strips[dstBase + j] = sym;
                        _canvasDirty = true;
                    }
                }

                if (!wasVisible || r.ReelState == SlotsLogic.ReelStopped)
                    _displayPos[k] = SlotsLogic.WrapPos(r.Pos, r.StripLen);
            }

            if (newUpdate)
            {
                if (!wasVisible || !_hasEarlier || anyReelMoving)
                    _canvasDirty = true;
                _hasEarlier = true;
                _laterUpdate = w.Update;
            }

            // Title (Element Reels / Attack Reels / Status Reels / Aurochs Reels)
            if (w.SlotsReelKind != _reelKindShown)
            {
                _reelKindShown = w.SlotsReelKind;
                TitleShown = SlotsLogic.ReelTitle(w.SlotsReelKind);
                Ui.Text(_title, TitleShown);
            }

            // Shared Overdrive countdown timer + urgency colouring (< 5s warn, < 2s crit)
            int time = w.ShownHundredths;
            if (time != _timeShown)
            {
                _timeShown = time;
                Ui.Text(_time, OverdriveWindow.TimeText(time));
            }
            bool timerRunning = w.Timer == 2 && w.State == OverdriveWindow.SlotsSpinning;
            float rem = w.Left > 0f ? w.Left : w.Shown;
            int urgency = !timerRunning || rem <= 0f ? 0 : rem < 2.0f ? 2 : rem < 5.0f ? 1 : 0;
            if (urgency != _timeUrgency)
            {
                _timeUrgency = urgency;
                _time.EnableInClassList("od-time-warn", urgency == 1);
                _time.EnableInClassList("od-time-crit", urgency == 2);
            }

            // Active reel, locked reel count, and settled payline symbols
            int activeReel = w.SlotsActiveReel;
            bool matched = w.SlotsMatched != 0;
            int stoppedCount = 0;
            byte s0 = SlotsLogic.SymbolEmpty, s1 = SlotsLogic.SymbolEmpty, s2 = SlotsLogic.SymbolEmpty;
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                bool locked = IsReelLocked(w, k);
                if (locked) stoppedCount++;
                byte sym = ResolveCenterSymbol(w.Reels[k]);
                if (k == 0) s0 = sym;
                else if (k == 1) s1 = sym;
                else s2 = sym;
                UpdateStatusPill(k, w, locked, matched, sym);
            }

            if (activeReel != ActiveReelShown || matched != _matchedShown || w.State != _shownState)
            {
                ActiveReelShown = activeReel;
                _matchedShown = matched;
                _shownState = w.State;
                int highlightReel = w.State >= OverdriveWindow.SlotsSpinning ? activeReel : -1;
                _canvas.SetHighlight(highlightReel, matched, w.State >= OverdriveWindow.SlotsResultHold);
                _canvasDirty = true;
            }
            StoppedCountShown = stoppedCount;

            bool timedOut = w.Timer == 2 && w.Limit > 0f && w.Left <= 0f
                && (stoppedCount < OverdriveWindow.SlotsReels || w.State >= OverdriveWindow.SlotsResultHold);

            UpdateOutcome(w, stoppedCount, matched, s0, s1, s2);
            UpdateHint(w, activeReel, stoppedCount, matched, timedOut);
            UpdateFallbackLabels();

            if (_canvasDirty)
            {
                _canvasDirty = false;
                _canvas.MarkDirtyRepaint();
            }
        }

        /// <summary>Every Unity frame: interpolates spinning drums smoothly at 60+ FPS and repaints only when changed.</summary>
        internal void Place(float alpha)
        {
            if (!Visible) return;

            bool dirty = _canvasDirty;
            if (_atlas.Poll() || _atlas.Version != _atlasVersion)
            {
                _atlasVersion = _atlas.Version;
                dirty = true;
                UpdateFallbackLabels();
            }

            float dt = Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f);
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                float pos = SlotsLogic.InterpolatePos(_earlierPos[k], _laterPos[k], _stripLen[k], _maxVel, _reelState[k], alpha);
                if (Math.Abs(pos - _displayPos[k]) > 1e-2f)
                {
                    _displayPos[k] = pos;
                    dirty = true;
                }
                if (_lockFlash[k] > 0f && dt > 0f)
                {
                    _lockFlash[k] = Math.Max(0f, _lockFlash[k] - dt * 3.5f);
                    dirty = true;
                }
            }

            if (dirty)
            {
                _canvasDirty = false;
                UpdateFallbackLabels();
                _canvas.MarkDirtyRepaint();
            }
        }

        private static bool IsReelLocked(OverdriveWindow w, int k)
        {
            if (w.State <= OverdriveWindow.SlotsSlideIn) return false;
            var r = w.Reels[k];
            if (r.ReelState != SlotsLogic.ReelStopped) return false;
            return k < w.SlotsActiveReel || w.SlotsActiveReel >= OverdriveWindow.SlotsReels || w.State >= OverdriveWindow.SlotsResultHold;
        }

        private static byte ResolveCenterSymbol(SlotsReelData r)
        {
            if (r.CenterSymbol < SlotsLogic.SymbolCount) return r.CenterSymbol;
            return SlotsLogic.PaylineSymbol(r.Strip, r.StripLen, r.Pos);
        }

        private void UpdateStatusPill(int k, OverdriveWindow w, bool locked, bool matched, byte sym)
        {
            int mode; // 0 wait, 1 active, 2 locking (align/bounce), 3 locked, 4 matched
            if (matched && (locked || w.State >= OverdriveWindow.SlotsResultHold))
                mode = 4;
            else if (locked)
                mode = 3;
            else if (w.State == OverdriveWindow.SlotsSpinning && k < w.SlotsActiveReel)
                mode = 2;
            else if (w.State == OverdriveWindow.SlotsSpinning && k == w.SlotsActiveReel)
                mode = 1;
            else
                mode = 0;

            int key = (mode << 8) | (mode >= 3 ? sym : 0xff);
            if (key == _pillCache[k]) return;
            _pillCache[k] = key;

            var pill = _statusPills[k];
            pill.EnableInClassList("od-slots-pill-wait", mode == 0);
            pill.EnableInClassList("od-slots-pill-active", mode == 1);
            pill.EnableInClassList("od-slots-pill-locked", mode == 2 || mode == 3);
            pill.EnableInClassList("od-slots-pill-matched", mode == 4);

            string badge;
            if (mode == 1) badge = BadgeStop;
            else if (mode == 2) badge = BadgeLocking;
            else if (mode >= 3) badge = sym < LockedBadgeLabels.Length ? LockedBadgeLabels[sym] : BadgeLocked;
            else badge = BadgeWait;

            Ui.Text(_statusBadges[k], badge);
        }

        private void UpdateOutcome(OverdriveWindow w, int stoppedCount, bool matched, byte s0, byte s1, byte s2)
        {
            bool allStopped = stoppedCount >= OverdriveWindow.SlotsReels || w.State >= OverdriveWindow.SlotsResultHold;
            long key = (allStopped ? 1L : 0L)
                | ((long)stoppedCount << 1)
                | (matched ? 8L : 0L)
                | ((long)s0 << 4)
                | ((long)s1 << 12)
                | ((long)s2 << 20);
            if (key == _outcomeKey) return;
            _outcomeKey = key;

            if (allStopped)
            {
                var outcome = SlotsLogic.EvaluateOutcome(s0, s1, s2);
                bool good = matched || outcome.TripleMatch;
                bool miss = outcome.Kind == 16;
                string text = outcome.Kind != 0
                    ? (good ? "GOOD!  " + outcome.Label : outcome.Label)
                    : "";

                OutcomeShown = text;
                bool showOutcome = text.Length > 0;
                Ui.Show(_outcome, showOutcome);
                if (showOutcome) Ui.Text(_outcome, text);
                _outcome.EnableInClassList("od-slots-outcome-good", good);
                _outcome.EnableInClassList("od-slots-outcome-miss", miss);
                _root.EnableInClassList("od-hit", good);
                _root.EnableInClassList("od-missed", miss);
                return;
            }

            _root.EnableInClassList("od-hit", false);
            _root.EnableInClassList("od-missed", false);
            _outcome.EnableInClassList("od-slots-outcome-good", false);
            _outcome.EnableInClassList("od-slots-outcome-miss", false);

            if (stoppedCount == 2 && s0 == s1 && s0 < PairTensionLabels.Length && PairTensionLabels[s0].Length > 0)
            {
                OutcomeShown = PairTensionLabels[s0];
                Ui.Show(_outcome, true);
                Ui.Text(_outcome, OutcomeShown);
            }
            else
            {
                OutcomeShown = "";
                Ui.Show(_outcome, false);
            }
        }

        private void UpdateHint(OverdriveWindow w, int activeReel, int stoppedCount, bool matched, bool timedOut)
        {
            int stateKind;
            if (matched && (stoppedCount >= OverdriveWindow.SlotsReels || w.State >= OverdriveWindow.SlotsResultHold))
                stateKind = 10; // 3-of-a-kind bonus!
            else if (timedOut)
                stateKind = 11; // Time's up
            else if (stoppedCount >= OverdriveWindow.SlotsReels || w.State >= OverdriveWindow.SlotsResultHold)
                stateKind = 12; // All reels locked
            else if (w.State == OverdriveWindow.SlotsSpinning && activeReel >= 0 && activeReel < OverdriveWindow.SlotsReels)
                stateKind = 1 + activeReel; // Press {confirm} to stop Reel N of 3
            else
                stateKind = 0; // Get ready...

            int gv = Text.ButtonGlyphs.Version;
            if (stateKind == _hintStateKey && gv == _glyphsVersion) return;
            _hintStateKey = stateKind;
            _glyphsVersion = gv;

            string text;
            if (stateKind >= 1 && stateKind <= OverdriveWindow.SlotsReels)
            {
                string confirm = Text.ButtonGlyphs.Label(Text.GameButton.Circle);
                text = $"Press {confirm} to stop Reel {stateKind} of 3";
            }
            else if (stateKind == 10) text = "3-of-a-kind bonus!";
            else if (stateKind == 11) text = "Time's up";
            else if (stateKind == 12) text = "All reels locked";
            else text = "Get ready...";

            Ui.Text(_hint, text);
        }

        private void UpdateFallbackLabels()
        {
            bool anyFallback = false;
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                byte sym = SlotsLogic.SymbolEmpty;
                int len = _stripLen[k];
                if (len > 0)
                {
                    int top = ((int)Math.Floor(_displayPos[k] / 65536.0) % len + len) % len;
                    sym = _strips[k * OverdriveWindow.SlotsStripMax + ((top + 1) % len)];
                }
                else if (_centerSymbol[k] < SlotsLogic.SymbolCount)
                {
                    sym = _centerSymbol[k];
                }

                bool needLabel = sym < SlotsLogic.SymbolCount && !_atlas.HasGlyph(sym);
                if (needLabel) anyFallback = true;
                int cacheKey = needLabel ? sym : 0x100;
                if (cacheKey != _fallbackCache[k])
                {
                    _fallbackCache[k] = cacheKey;
                    Ui.Text(_fallbackLabels[k], needLabel ? SlotsLogic.SymbolShortTag(sym) : "");
                }
            }
            Ui.Show(_fallbackRow, anyFallback);
        }

        private void ResetShownState()
        {
            _hasEarlier = false;
            _laterUpdate = 0;
            _maxVel = SlotsLogic.DefaultMaxVel;
            _reelKindShown = -1;
            _timeShown = -1;
            _timeUrgency = 0;
            _shownState = -1;
            _outcomeKey = -1;
            _hintStateKey = -1;
            _matchedShown = false;
            _canvasDirty = false;
            TitleShown = "";
            OutcomeShown = "";
            ActiveReelShown = -1;
            StoppedCountShown = 0;
            _time.EnableInClassList("od-time-warn", false);
            _time.EnableInClassList("od-time-crit", false);
            _root.EnableInClassList("od-hit", false);
            _root.EnableInClassList("od-missed", false);
            _outcome.EnableInClassList("od-slots-outcome-good", false);
            _outcome.EnableInClassList("od-slots-outcome-miss", false);
            Ui.Show(_outcome, false);
            Ui.Show(_fallbackRow, false);
            _canvas.SetHighlight(-1, false, false);
            _canvas.SetLockFlash(0f, 0f, 0f);
            _atlas.ResetFailedForRetry();
            for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
            {
                _earlierPos[k] = 0;
                _laterPos[k] = 0;
                _displayPos[k] = 0f;
                _reelState[k] = 0;
                _stripLen[k] = 0;
                _shimmer[k] = 0;
                _centerSymbol[k] = SlotsLogic.SymbolEmpty;
                _pillCache[k] = -1;
                _fallbackCache[k] = -1;
            }
            for (int i = 0; i < _strips.Length; i++) _strips[i] = SlotsLogic.SymbolEmpty;
        }

        /// <summary>
        /// Custom zero-allocation UI Toolkit mesh canvas rendering all 3 mechanical slot drums, clipped HD sprites
        /// (in one single textured batch), procedural fallback tiles, cylindrical 3D drum shadow vignettes, payline
        /// guide rails + inward golden carets, and active/lock/match spotlight borders.
        /// </summary>
        private sealed class SlotsReelCanvas : VisualElement
        {
            private const float PadX = 4f;
            private const float PadY = 2f;
            private const float DrumGap = 12f;

            // Remastered palette
            private static readonly Color32 RemWellBg = new Color32(0x07, 0x16, 0x1e, 0xf2);
            private static readonly Color32 RemCenterBg = new Color32(0x12, 0x30, 0x3a, 0xb8);
            private static readonly Color32 RemRailHi = new Color32(0x52, 0x8e, 0x90, 0x55);
            private static readonly Color32 RemDivider = new Color32(0x42, 0x6a, 0x70, 0x96);
            private static readonly Color32 RemPaylineRail = new Color32(0xf3, 0xc7, 0x87, 0xb8);
            private static readonly Color32 RemBorderWait = new Color32(0x38, 0x5c, 0x64, 0xff);
            private static readonly Color32 RemBorderLocked = new Color32(0x84, 0xc8, 0xba, 0xff);
            private static readonly Color32 RemBorderActive = new Color32(0xff, 0xd2, 0x7a, 0xff);

            // Classic palette
            private static readonly Color32 ClsWellBg = new Color32(0x06, 0x09, 0x1e, 0xf5);
            private static readonly Color32 ClsCenterBg = new Color32(0x16, 0x20, 0x52, 0xc0);
            private static readonly Color32 ClsRailHi = new Color32(0x9a, 0xa4, 0xd8, 0x55);
            private static readonly Color32 ClsDivider = new Color32(0x64, 0x6c, 0x9e, 0x96);
            private static readonly Color32 ClsPaylineRail = new Color32(0xc9, 0xcd, 0xe8, 0xc8);
            private static readonly Color32 ClsBorderWait = new Color32(0x5a, 0x5f, 0x88, 0xff);
            private static readonly Color32 ClsBorderLocked = new Color32(0xc9, 0xcd, 0xe8, 0xff);
            private static readonly Color32 ClsBorderActive = new Color32(0xff, 0xf2, 0x7a, 0xff);

            // Shared & look-specific accents
            private static readonly Color32 RemMatchGoldBorder = new Color32(0xff, 0xe4, 0x8a, 0xff);
            private static readonly Color32 RemMatchGoldSheen = new Color32(0xff, 0xe4, 0x8a, 0x38);
            private static readonly Color32 ClsMatchGoldBorder = new Color32(0xff, 0xf2, 0x7a, 0xff);
            private static readonly Color32 ClsMatchGoldSheen = new Color32(0xff, 0xf2, 0x7a, 0x38);
            private static readonly Color32 CaretGold = new Color32(0xff, 0xd2, 0x7a, 0xf0);
            private static readonly Color32 CaretClassic = new Color32(0xff, 0xf2, 0x7a, 0xf0);
            private static readonly Color32 ShadeDark = new Color32(0x00, 0x00, 0x00, 0x90);
            private static readonly Color32 ShadeClear = new Color32(0x00, 0x00, 0x00, 0x00);
            private static readonly Color32 CellHairline = new Color32(0x00, 0x00, 0x00, 0x5a);
            private static readonly Color32 FallbackFrame = new Color32(0x08, 0x12, 0x18, 0xdc);

            private readonly SlotsAtlas _atlas;
            private readonly byte[] _strips;
            private readonly byte[] _stripLen;
            private readonly float[] _displayPos;
            private readonly byte[] _reelState;
            private readonly sbyte[] _shimmer;
            private readonly float[] _lockFlash;

            private bool _classic;
            private int _activeReel = -1;
            private bool _matched;
            private bool _resultHold;

            internal SlotsReelCanvas(
                SlotsAtlas atlas,
                byte[] strips,
                byte[] stripLen,
                float[] displayPos,
                byte[] reelState,
                sbyte[] shimmer,
                float[] lockFlash,
                bool classic)
            {
                _atlas = atlas;
                _strips = strips;
                _stripLen = stripLen;
                _displayPos = displayPos;
                _reelState = reelState;
                _shimmer = shimmer;
                _lockFlash = lockFlash;
                _classic = classic;
                pickingMode = PickingMode.Ignore;
                AddToClassList("od-slots-canvas");
                generateVisualContent += OnGenerateVisualContent;
            }

            internal void SetClassic(bool classic) => _classic = classic;

            internal void SetHighlight(int activeReel, bool matched, bool resultHold)
            {
                _activeReel = activeReel;
                _matched = matched;
                _resultHold = resultHold;
            }

            internal void SetLockFlash(float f0, float f1, float f2)
            {
                _lockFlash[0] = f0;
                _lockFlash[1] = f1;
                _lockFlash[2] = f2;
            }

            private float LockFlashStrength(int k)
            {
                float f = _lockFlash[k];
                if (_reelState[k] == SlotsLogic.ReelBouncing && f < 0.35f) f = 0.35f;
                return f > 0.001f ? f : 0f;
            }

            private void OnGenerateVisualContent(MeshGenerationContext context)
            {
                var r = contentRect;
                if (r.width < 12f || r.height < 12f) return;

                float wellW = (r.width - 2f * PadX - 2f * DrumGap) / OverdriveWindow.SlotsReels;
                float wellTop = r.yMin + PadY;
                float wellBot = r.yMax - PadY;
                float wellH = wellBot - wellTop;
                if (wellW < 4f || wellH < 12f) return;

                float cellH = wellH / 3f;
                float innerPadX = Math.Max(2f, (wellW - cellH * 2.0f) * 0.5f);
                if (wellW - 2f * innerPadX < 8f) innerPadX = 2f;

                DrawLayer1Wells(context, r.xMin, wellW, wellTop, wellBot, cellH);
                DrawLayer2Symbols(context, r.xMin, wellW, wellTop, wellBot, cellH, innerPadX);
                DrawLayer3Chrome(context, r, wellW, wellTop, wellBot, cellH, innerPadX);
            }

            private void DrawLayer1Wells(MeshGenerationContext context, float xMin, float wellW, float wellTop, float wellBot, float cellH)
            {
                var wellBg = _classic ? ClsWellBg : RemWellBg;
                var centerBg = _classic ? ClsCenterBg : RemCenterBg;
                var railHi = _classic ? ClsRailHi : RemRailHi;
                var divider = _classic ? ClsDivider : RemDivider;

                // 3 drums * (well + center band + 2 vertical specular rails) + 2 inter-drum dividers = 14 quads.
                var mesh = context.Allocate(14 * 4, 14 * 6);
                int v = 0;

                for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                {
                    float wx0 = xMin + PadX + k * (wellW + DrumGap);
                    float wx1 = wx0 + wellW;
                    WriteQuad(mesh, v, wx0, wellTop, wx1, wellBot, wellBg); v += 4;
                    WriteQuad(mesh, v, wx0 + 2f, wellTop + cellH, wx1 - 2f, wellTop + 2f * cellH, centerBg); v += 4;
                    WriteQuad(mesh, v, wx0 + 2f, wellTop + 2f, wx0 + 3.5f, wellBot - 2f, railHi); v += 4;
                    WriteQuad(mesh, v, wx1 - 3.5f, wellTop + 2f, wx1 - 2f, wellBot - 2f, railHi); v += 4;
                }

                for (int d = 0; d < OverdriveWindow.SlotsReels - 1; d++)
                {
                    float dx = xMin + PadX + (d + 1) * wellW + d * DrumGap + DrumGap * 0.5f;
                    WriteQuad(mesh, v, dx - 1f, wellTop + 6f, dx + 1f, wellBot - 6f, divider); v += 4;
                }
            }

            private void DrawLayer2Symbols(MeshGenerationContext context, float xMin, float wellW, float wellTop, float wellBot, float cellH, float innerPadX)
            {
                var atlasTex = _atlas.Texture;
                int hdQuads = 0;
                int shimmerQuads = 0;
                int fallbackQuads = 0;

                // Pass 1: count visible clipped quads per batch with zero allocations.
                for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                {
                    int len = _stripLen[k];
                    if (len <= 0) continue;
                    double posSym = _displayPos[k] / 65536.0;
                    int top = ((int)Math.Floor(posSym) % len + len) % len;
                    float frac = (float)(posSym - Math.Floor(posSym));
                    int stripBase = k * OverdriveWindow.SlotsStripMax;
                    float shimmerPulse = SlotsLogic.ShimmerPulse(_shimmer[k]);

                    for (int slot = 0; slot < 4; slot++)
                    {
                        byte glyph = _strips[stripBase + ((top + slot) % len)];
                        if (glyph >= SlotsLogic.SymbolCount) continue;
                        float rawTop = wellTop + (slot - frac) * cellH;
                        float drawTop = Math.Max(rawTop, wellTop);
                        float drawBot = Math.Min(rawTop + cellH, wellBot);
                        if (drawBot <= drawTop + 0.5f) continue;

                        if (atlasTex != null && _atlas.HasGlyph(glyph))
                        {
                            hdQuads++;
                            if (glyph == SlotsLogic.SymbolAurochs && shimmerPulse > 0.01f)
                                shimmerQuads++;
                        }
                        else
                        {
                            fallbackQuads++;
                        }
                    }
                }

                float wellMid = wellTop + 1.5f * cellH;

                // Pass 2a: Aurochs golden shimmer backlight behind HD Aurochs symbols.
                if (shimmerQuads > 0)
                {
                    var smesh = context.Allocate(shimmerQuads * 4, shimmerQuads * 6);
                    int sv = 0;
                    for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                    {
                        int len = _stripLen[k];
                        if (len <= 0) continue;
                        float shimmerPulse = SlotsLogic.ShimmerPulse(_shimmer[k]);
                        if (shimmerPulse <= 0.01f) continue;

                        double posSym = _displayPos[k] / 65536.0;
                        int top = ((int)Math.Floor(posSym) % len + len) % len;
                        float frac = (float)(posSym - Math.Floor(posSym));
                        int stripBase = k * OverdriveWindow.SlotsStripMax;
                        float wx0 = xMin + PadX + k * (wellW + DrumGap);
                        float wx1 = wx0 + wellW;

                        for (int slot = 0; slot < 4; slot++)
                        {
                            byte glyph = _strips[stripBase + ((top + slot) % len)];
                            if (glyph != SlotsLogic.SymbolAurochs || atlasTex == null || !_atlas.HasGlyph(glyph)) continue;
                            float rawTop = wellTop + (slot - frac) * cellH;
                            float rawBot = rawTop + cellH;
                            float drawTop = Math.Max(rawTop, wellTop);
                            float drawBot = Math.Min(rawBot, wellBot);
                            if (drawBot <= drawTop + 0.5f) continue;

                            float dist = Math.Abs(0.5f * (rawTop + rawBot) - wellMid) / cellH;
                            float rowAlpha = RowAlpha(dist);
                            byte a = (byte)Mathf.RoundToInt(110f * shimmerPulse * rowAlpha);
                            WriteQuad(smesh, sv, wx0 + 4f, drawTop, wx1 - 4f, drawBot, new Color32(0xff, 0xdf, 0x70, a));
                            sv += 4;
                        }
                    }
                }

                // Pass 2b: All visible HD sprites in ONE single textured draw call.
                if (hdQuads > 0 && atlasTex != null)
                {
                    var tmesh = context.Allocate(hdQuads * 4, hdQuads * 6, atlasTex);
                    int tv = 0;
                    for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                    {
                        int len = _stripLen[k];
                        if (len <= 0) continue;
                        double posSym = _displayPos[k] / 65536.0;
                        int top = ((int)Math.Floor(posSym) % len + len) % len;
                        float frac = (float)(posSym - Math.Floor(posSym));
                        int stripBase = k * OverdriveWindow.SlotsStripMax;
                        float wx0 = xMin + PadX + k * (wellW + DrumGap);
                        float wx1 = wx0 + wellW;
                        float shimmerPulse = SlotsLogic.ShimmerPulse(_shimmer[k]);

                        for (int slot = 0; slot < 4; slot++)
                        {
                            byte glyph = _strips[stripBase + ((top + slot) % len)];
                            if (glyph >= SlotsLogic.SymbolCount || !_atlas.HasGlyph(glyph)) continue;
                            float rawTop = wellTop + (slot - frac) * cellH;
                            float rawBot = rawTop + cellH;
                            float drawTop = Math.Max(rawTop, wellTop);
                            float drawBot = Math.Min(rawBot, wellBot);
                            if (drawBot <= drawTop + 0.5f) continue;

                            float dist = Math.Abs(0.5f * (rawTop + rawBot) - wellMid) / cellH;
                            float rowAlpha = RowAlpha(dist);
                            float sx0 = wx0 + innerPadX;
                            float sx1 = wx1 - innerPadX;
                            if (sx1 <= sx0 + 2f) { sx0 = wx0 + 2f; sx1 = wx1 - 2f; }

                            Rect uv = SlotsAtlas.GlyphUv(glyph);
                            float tTop = (drawTop - rawTop) / cellH;
                            float tBot = (drawBot - rawTop) / cellH;
                            // Element Y runs down, Texture2D V runs up.
                            float vTop = uv.yMax - (uv.yMax - uv.yMin) * tTop;
                            float vBot = uv.yMax - (uv.yMax - uv.yMin) * tBot;

                            byte alpha = (byte)Mathf.RoundToInt(255f * rowAlpha);
                            Color32 tint;
                            if (glyph == SlotsLogic.SymbolAurochs)
                            {
                                byte rCh = (byte)Mathf.RoundToInt(Mathf.Lerp(220f, 255f, shimmerPulse));
                                byte gCh = (byte)Mathf.RoundToInt(Mathf.Lerp(206f, 255f, shimmerPulse));
                                byte bCh = (byte)Mathf.RoundToInt(Mathf.Lerp(168f, 240f, shimmerPulse));
                                tint = new Color32(rCh, gCh, bCh, alpha);
                            }
                            else
                            {
                                tint = new Color32(255, 255, 255, alpha);
                            }

                            WriteTexturedQuad(tmesh, tv, sx0, drawTop, sx1, drawBot, uv.xMin, vTop, uv.xMax, vBot, tint);
                            tv += 4;
                        }
                    }
                }

                // Pass 2c: Procedural colored tiles + bevel borders while HD sheets decode or in EditMode tests.
                if (fallbackQuads > 0)
                {
                    var fmesh = context.Allocate(fallbackQuads * 3 * 4, fallbackQuads * 3 * 6);
                    int fv = 0;
                    for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                    {
                        int len = _stripLen[k];
                        if (len <= 0) continue;
                        double posSym = _displayPos[k] / 65536.0;
                        int top = ((int)Math.Floor(posSym) % len + len) % len;
                        float frac = (float)(posSym - Math.Floor(posSym));
                        int stripBase = k * OverdriveWindow.SlotsStripMax;
                        float wx0 = xMin + PadX + k * (wellW + DrumGap);
                        float wx1 = wx0 + wellW;
                        float shimmerPulse = SlotsLogic.ShimmerPulse(_shimmer[k]);

                        for (int slot = 0; slot < 4; slot++)
                        {
                            byte glyph = _strips[stripBase + ((top + slot) % len)];
                            if (glyph >= SlotsLogic.SymbolCount || (atlasTex != null && _atlas.HasGlyph(glyph))) continue;
                            float rawTop = wellTop + (slot - frac) * cellH;
                            float rawBot = rawTop + cellH;
                            float drawTop = Math.Max(rawTop, wellTop);
                            float drawBot = Math.Min(rawBot, wellBot);
                            if (drawBot <= drawTop + 0.5f) continue;

                            float dist = Math.Abs(0.5f * (rawTop + rawBot) - wellMid) / cellH;
                            float rowAlpha = RowAlpha(dist);
                            float tileX0 = wx0 + 6f;
                            float tileX1 = wx1 - 6f;
                            if (tileX1 <= tileX0 + 6f) { tileX0 = wx0 + 4f; tileX1 = wx1 - 4f; }

                            float padTop = Math.Max(drawTop, rawTop + 5f);
                            float padBot = Math.Min(drawBot, rawBot - 5f);
                            if (padBot < padTop) padBot = padTop;

                            byte frameA = (byte)Mathf.RoundToInt(FallbackFrame.a * rowAlpha);
                            WriteQuad(fmesh, fv, tileX0, padTop, tileX1, padBot, new Color32(FallbackFrame.r, FallbackFrame.g, FallbackFrame.b, frameA));
                            fv += 4;

                            Color32 baseCol = SlotsLogic.SymbolColor(glyph);
                            if (glyph == SlotsLogic.SymbolAurochs)
                            {
                                baseCol = new Color32(
                                    (byte)Math.Min(255, baseCol.r + (int)(20f * shimmerPulse)),
                                    (byte)Math.Min(255, baseCol.g + (int)(26f * shimmerPulse)),
                                    (byte)Math.Min(255, baseCol.b + (int)(45f * shimmerPulse)),
                                    255);
                            }
                            byte bodyA = (byte)Mathf.RoundToInt(228f * rowAlpha);
                            float inTop = Math.Min(padBot, padTop + 2f);
                            float inBot = Math.Max(inTop, padBot - 2f);
                            WriteQuad(fmesh, fv, tileX0 + 2f, inTop, tileX1 - 2f, inBot, new Color32(baseCol.r, baseCol.g, baseCol.b, bodyA));
                            fv += 4;

                            float sheenBot = Math.Min(inBot, inTop + Math.Max(0f, (inBot - inTop) * 0.28f));
                            byte sheenA = (byte)Mathf.RoundToInt(70f * rowAlpha);
                            WriteQuad(fmesh, fv, tileX0 + 4f, inTop, tileX1 - 4f, sheenBot, new Color32(255, 255, 255, sheenA));
                            fv += 4;
                        }
                    }
                }
            }

            private void DrawLayer3Chrome(MeshGenerationContext context, Rect r, float wellW, float wellTop, float wellBot, float cellH, float innerPadX)
            {
                var atlasTex = _atlas.Texture;
                int hairlineQuads = 0;
                int aurochsFrameQuads = 0;
                int lockFlashQuads = 0;

                for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                {
                    if (LockFlashStrength(k) > 0f)
                        lockFlashQuads += 6;

                    int len = _stripLen[k];
                    if (len <= 0) continue;

                    double posSym = _displayPos[k] / 65536.0;
                    int top = ((int)Math.Floor(posSym) % len + len) % len;
                    float frac = (float)(posSym - Math.Floor(posSym));
                    int stripBase = k * OverdriveWindow.SlotsStripMax;
                    float shimmerPulse = SlotsLogic.ShimmerPulse(_shimmer[k]);

                    for (int slot = 0; slot < 4; slot++)
                    {
                        byte glyph = _strips[stripBase + ((top + slot) % len)];
                        if (glyph >= SlotsLogic.SymbolCount) continue;
                        float rawTop = wellTop + (slot - frac) * cellH;
                        float rawBot = rawTop + cellH;

                        if (atlasTex != null && _atlas.HasGlyph(glyph) && rawTop > wellTop + 1f && rawTop < wellBot - 1f)
                            hairlineQuads++;

                        if (glyph == SlotsLogic.SymbolAurochs && shimmerPulse > 0.01f)
                        {
                            float drawTop = Math.Max(rawTop, wellTop);
                            float drawBot = Math.Min(rawBot, wellBot);
                            if (drawBot > drawTop + 0.5f)
                                aurochsFrameQuads += 4;
                        }
                    }
                }

                // hairlineQuads + 6 vignettes + aurochsFrameQuads + 6 payline rails + (matched ? 3 : 0) match sheen + lockFlashQuads + 12 outer border edges + 2 caret triangles.
                int totalQuads = hairlineQuads + 6 + aurochsFrameQuads + 6 + (_matched ? 3 : 0) + lockFlashQuads + 12;
                var mesh = context.Allocate(totalQuads * 4 + 6, totalQuads * 6 + 6);
                int v = 0;

                float shadeH = cellH * 0.92f;
                float wellMid = wellTop + 1.5f * cellH;
                float payTop = wellTop + cellH;
                float payBot = wellTop + 2f * cellH;
                var matchBorder = _classic ? ClsMatchGoldBorder : RemMatchGoldBorder;
                var matchSheen = _classic ? ClsMatchGoldSheen : RemMatchGoldSheen;
                var payRail = _matched ? matchBorder : (_classic ? ClsPaylineRail : RemPaylineRail);

                for (int k = 0; k < OverdriveWindow.SlotsReels; k++)
                {
                    float wx0 = r.xMin + PadX + k * (wellW + DrumGap);
                    float wx1 = wx0 + wellW;
                    float sx0 = wx0 + innerPadX;
                    float sx1 = wx1 - innerPadX;
                    if (sx1 <= sx0 + 2f) { sx0 = wx0 + 2f; sx1 = wx1 - 2f; }

                    int len = _stripLen[k];
                    double posSym = len > 0 ? _displayPos[k] / 65536.0 : 0.0;
                    int top = len > 0 ? ((int)Math.Floor(posSym) % len + len) % len : 0;
                    float frac = len > 0 ? (float)(posSym - Math.Floor(posSym)) : 0f;
                    int stripBase = k * OverdriveWindow.SlotsStripMax;
                    float shimmerPulse = len > 0 ? SlotsLogic.ShimmerPulse(_shimmer[k]) : 0f;

                    // Subtle 1px dark hairline dividers between scrolling HD cells (under vignettes & payline rails).
                    if (len > 0 && atlasTex != null)
                    {
                        for (int slot = 0; slot < 4; slot++)
                        {
                            byte glyph = _strips[stripBase + ((top + slot) % len)];
                            if (glyph >= SlotsLogic.SymbolCount || !_atlas.HasGlyph(glyph)) continue;
                            float rawTop = wellTop + (slot - frac) * cellH;
                            if (rawTop > wellTop + 1f && rawTop < wellBot - 1f)
                            {
                                WriteQuad(mesh, v, sx0, rawTop - 0.5f, sx1, rawTop + 0.5f, CellHairline);
                                v += 4;
                            }
                        }
                    }

                    // Cylindrical 3D drum top & bottom shadow vignettes.
                    WriteVGradientQuad(mesh, v, wx0, wellTop, wx1, wellTop + shadeH, ShadeDark, ShadeClear); v += 4;
                    WriteVGradientQuad(mesh, v, wx0, wellBot - shadeH, wx1, wellBot, ShadeClear, ShadeDark); v += 4;

                    // Clipped 2.5px golden luminous inner border frame over visible shimmering Aurochs tiles.
                    if (len > 0 && shimmerPulse > 0.01f)
                    {
                        const float ab = 2.5f;
                        float leftX1 = Math.Min(sx1, sx0 + ab);
                        float rightX0 = Math.Max(leftX1, sx1 - ab);
                        for (int slot = 0; slot < 4; slot++)
                        {
                            byte glyph = _strips[stripBase + ((top + slot) % len)];
                            if (glyph != SlotsLogic.SymbolAurochs) continue;
                            float rawTop = wellTop + (slot - frac) * cellH;
                            float rawBot = rawTop + cellH;
                            float drawTop = Math.Max(rawTop, wellTop);
                            float drawBot = Math.Min(rawBot, wellBot);
                            if (drawBot <= drawTop + 0.5f) continue;

                            float dist = Math.Abs(0.5f * (rawTop + rawBot) - wellMid) / cellH;
                            float rowAlpha = RowAlpha(dist);
                            byte sa = (byte)Mathf.RoundToInt(225f * shimmerPulse * rowAlpha);
                            var aurochsCol = _classic
                                ? new Color32(0xff, 0xf2, 0x7a, sa)
                                : new Color32(0xff, 0xdf, 0x70, sa);

                            float topY0 = drawTop;
                            float topY1 = Math.Max(drawTop, Math.Min(rawTop + ab, drawBot));
                            float botY1 = drawBot;
                            float botY0 = Math.Min(drawBot, Math.Max(rawBot - ab, topY1));

                            WriteQuad(mesh, v, sx0, topY0, sx1, topY1, aurochsCol); v += 4;
                            WriteQuad(mesh, v, sx0, botY0, sx1, botY1, aurochsCol); v += 4;
                            WriteQuad(mesh, v, sx0, topY1, leftX1, botY0, aurochsCol); v += 4;
                            WriteQuad(mesh, v, rightX0, topY1, sx1, botY0, aurochsCol); v += 4;
                        }
                    }

                    // Center payline top & bottom horizontal guide rails.
                    WriteQuad(mesh, v, wx0 + 1f, payTop - 1f, wx1 - 1f, payTop + 0.5f, payRail); v += 4;
                    WriteQuad(mesh, v, wx0 + 1f, payBot - 0.5f, wx1 - 1f, payBot + 1f, payRail); v += 4;

                    if (_matched)
                    {
                        WriteQuad(mesh, v, wx0 + 2f, payTop, wx1 - 2f, payBot, matchSheen); v += 4;
                    }

                    // Crisp lock flash: 3px luminous inner gold frame + 2px specular payline rails (zero center washout).
                    float flash = LockFlashStrength(k);
                    if (flash > 0f)
                    {
                        const float fb = 3f;
                        byte fa = (byte)Mathf.RoundToInt(235f * flash);
                        byte specA = (byte)Mathf.RoundToInt(200f * flash);
                        var frameCol = new Color32(matchBorder.r, matchBorder.g, matchBorder.b, fa);
                        var specCol = _classic
                            ? new Color32(0xff, 0xfb, 0xc8, specA)
                            : new Color32(0xff, 0xf8, 0xd8, specA);

                        float midTop = Math.Min(payBot, payTop + fb);
                        float midBot = Math.Max(midTop, payBot - fb);
                        float fLeftX1 = Math.Min(sx1, sx0 + fb);
                        float fRightX0 = Math.Max(fLeftX1, sx1 - fb);

                        WriteQuad(mesh, v, sx0, payTop, sx1, midTop, frameCol); v += 4;
                        WriteQuad(mesh, v, sx0, midBot, sx1, payBot, frameCol); v += 4;
                        WriteQuad(mesh, v, sx0, midTop, fLeftX1, midBot, frameCol); v += 4;
                        WriteQuad(mesh, v, fRightX0, midTop, sx1, midBot, frameCol); v += 4;
                        WriteQuad(mesh, v, wx0 + 1f, payTop - 1f, wx1 - 1f, payTop + 1f, specCol); v += 4;
                        WriteQuad(mesh, v, wx0 + 1f, payBot - 1f, wx1 - 1f, payBot + 1f, specCol); v += 4;
                    }

                    // Per-drum frame border: active spotlight, celebratory match gold, locked accent, or muted wait.
                    bool isActive = !_resultHold && k == _activeReel && _reelState[k] != SlotsLogic.ReelStopped;
                    bool isLocked = _reelState[k] == SlotsLogic.ReelStopped
                        && ((_activeReel >= 0 && k < _activeReel) || _activeReel >= OverdriveWindow.SlotsReels || _resultHold);
                    Color32 borderCol;
                    float bw;
                    if (_matched)
                    {
                        borderCol = matchBorder;
                        bw = 3f;
                    }
                    else if (isActive)
                    {
                        borderCol = _classic ? ClsBorderActive : RemBorderActive;
                        bw = 2.5f;
                    }
                    else if (isLocked)
                    {
                        borderCol = _classic ? ClsBorderLocked : RemBorderLocked;
                        bw = 2f;
                    }
                    else
                    {
                        borderCol = _classic ? ClsBorderWait : RemBorderWait;
                        bw = 1.5f;
                    }

                    WriteQuad(mesh, v, wx0, wellTop, wx1, wellTop + bw, borderCol); v += 4;
                    WriteQuad(mesh, v, wx0, wellBot - bw, wx1, wellBot, borderCol); v += 4;
                    WriteQuad(mesh, v, wx0, wellTop, wx0 + bw, wellBot, borderCol); v += 4;
                    WriteQuad(mesh, v, wx1 - bw, wellTop, wx1, wellBot, borderCol); v += 4;
                }

                // Left & right inward golden triangle carets marking the center payline.
                float midY = wellTop + 1.5f * cellH;
                var caretCol = _matched ? matchBorder : (_classic ? CaretClassic : CaretGold);
                WriteTriangle(mesh, v,
                    r.xMin + 0.5f, midY - 8f,
                    r.xMin + 9.5f, midY,
                    r.xMin + 0.5f, midY + 8f,
                    caretCol);
                v += 3;
                WriteTriangle(mesh, v,
                    r.xMax - 0.5f, midY - 8f,
                    r.xMax - 0.5f, midY + 8f,
                    r.xMax - 9.5f, midY,
                    caretCol);
            }

            private static float RowAlpha(float distCells) =>
                distCells <= 0.35f ? 1f : Mathf.Lerp(1f, 0.74f, Mathf.Clamp01((distCells - 0.35f) / 0.65f));

            private static void WriteQuad(MeshWriteData mesh, int baseV, float x0, float y0, float x1, float y1, Color32 tint)
            {
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = tint });
                ushort v0 = (ushort)baseV;
                ushort v1 = (ushort)(baseV + 1);
                ushort v2 = (ushort)(baseV + 2);
                ushort v3 = (ushort)(baseV + 3);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v1); mesh.SetNextIndex(v2);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v2); mesh.SetNextIndex(v3);
            }

            private static void WriteVGradientQuad(MeshWriteData mesh, int baseV, float x0, float y0, float x1, float y1, Color32 topTint, Color32 botTint)
            {
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = topTint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = topTint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = botTint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = botTint });
                ushort v0 = (ushort)baseV;
                ushort v1 = (ushort)(baseV + 1);
                ushort v2 = (ushort)(baseV + 2);
                ushort v3 = (ushort)(baseV + 3);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v1); mesh.SetNextIndex(v2);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v2); mesh.SetNextIndex(v3);
            }

            private static void WriteTexturedQuad(MeshWriteData mesh, int baseV, float x0, float y0, float x1, float y1,
                float u0, float vTop, float u1, float vBot, Color32 tint)
            {
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = tint, uv = new Vector2(u0, vTop) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y0, Vertex.nearZ), tint = tint, uv = new Vector2(u1, vTop) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = tint, uv = new Vector2(u1, vBot) });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y1, Vertex.nearZ), tint = tint, uv = new Vector2(u0, vBot) });
                ushort v0 = (ushort)baseV;
                ushort v1 = (ushort)(baseV + 1);
                ushort v2 = (ushort)(baseV + 2);
                ushort v3 = (ushort)(baseV + 3);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v1); mesh.SetNextIndex(v2);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v2); mesh.SetNextIndex(v3);
            }

            private static void WriteTriangle(MeshWriteData mesh, int baseV, float x0, float y0, float x1, float y1, float x2, float y2, Color32 tint)
            {
                mesh.SetNextVertex(new Vertex { position = new Vector3(x0, y0, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x1, y1, Vertex.nearZ), tint = tint });
                mesh.SetNextVertex(new Vertex { position = new Vector3(x2, y2, Vertex.nearZ), tint = tint });
                ushort v0 = (ushort)baseV;
                ushort v1 = (ushort)(baseV + 1);
                ushort v2 = (ushort)(baseV + 2);
                mesh.SetNextIndex(v0); mesh.SetNextIndex(v1); mesh.SetNextIndex(v2);
            }
        }
    }
}
