#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B48: renders Sensor details in the aiming help box (elemental affinities, active statuses, Sensor help
    /// line) and the full Scan (Libra) popup window in both Remastered and Classic looks. Lane B319 adds the
    /// fiend's overkill threshold to both. Lane B387 puts the Doom countdown on the box's Doom chip and an X (the
    /// game's Confirm) at the top right of the Scan window.
    /// </summary>
    internal sealed class SensorView
    {
        private readonly VisualElement _helpBox;
        private readonly Label _helpLabel;
        private readonly VisualElement _metaBox;
        private readonly VisualElement _overkillRow;
        private readonly Label _overkillTag, _overkillVal;
        private readonly VisualElement _elemRow;
        private readonly VisualElement _statusPillRow;
        private readonly Label _statusLabel;
        private readonly VisualElement _enemyOdRow, _enemyOdFill;
        private readonly List<VisualElement> _elemPills = new List<VisualElement>();
        private readonly List<Label> _statusPills = new List<Label>();
        private readonly List<BattleStatusDef> _statusScratch = new List<BattleStatusDef>(16);

        // Scan (Libra) popup panel
        private readonly VisualElement? _scanLayer;
        private readonly VisualElement _scanPanel;
        private readonly Label _scanName;
        private readonly Button _scanClose;
        private readonly Label _scanHp;
        private readonly VisualElement _scanHpFill;
        private readonly Label _scanStr;
        private readonly Label _scanMag;
        private readonly VisualElement _scanOverkillBox;
        private readonly Label _scanOverkill;
        private readonly VisualElement[][] _scanLamps = new VisualElement[4][];
        private readonly VisualElement _scanImmunityBox;
        private readonly Label _scanImmunities;
        private readonly Label _scanHelp;

        private bool _classic;
        private int _metaKey = -1;
        private bool _aiming;
        private string _statusCache = "";
        private ulong _statusMaskCache = ulong.MaxValue;
        private bool _useMaskCache;
        // lane B387: the Doom count the status pills were last drawn with (-1 none): the pills are keyed on it too
        private int _doomCountCache = -1;
        private bool _odShownCache, _odFullCache, _odBrightCache;
        private int _odLimitCache = -1, _odMaxCache = -1;
        // lane B319: the overkill line's number last drawn (its text is built only when it changes)
        private int _overkillCache = int.MinValue;
        private string _overkillText = "";
        private string _helpCache = "";
        private bool _scanShown;
        private int _scanKey = -1;
        private string _scanNameCache = "", _scanHelpCache = "", _scanImmCache = "", _scanOverkillText = "";
        // the decoded texts and the native arrays they came from (SensorState keeps an array while its bytes stay)
        private string? _textLanguage;
        private byte[]? _helpSrc;
        private string _helpText = "";
        private readonly List<byte[]> _statusSrc = new List<byte[]>();
        private bool _statusSrcValid;
        private string _statusText = "";
        private byte[]? _scanNameSrc, _scanHelpSrc;
        private int _scanNameActor = -1;
        private string _scanNameText = "", _scanHelpText = "";
        private readonly List<byte[]> _scanImmSrc = new List<byte[]>();
        private bool _scanImmSrcValid;
        private string _scanImmText = "";
        private readonly byte[] _scanMasks = new byte[4];

        /// <summary>For checks: the aiming Sensor help text shown right now ("" none).</summary>
        internal string ShownHelp => _helpCache;
        /// <summary>For checks: the aiming Sensor affinity/status summary shown right now ("" none).</summary>
        internal string ShownMeta { get; private set; } = "";
        /// <summary>
        /// For checks (lane B319): the overkill line the aiming box shows right now ("Overkill 1234"; "" when the
        /// box shows no Sensor info or the fiend has no threshold).
        /// </summary>
        internal string ShownOverkill => _overkillText.Length == 0 ? "" : SensorModel.OverkillLabel + " " + _overkillText;
        /// <summary>For checks (lane B319): the Scan popup's overkill stat ("Overkill 1234"; "" when it shows none).</summary>
        internal string ShownScanOverkill => _scanOverkillText.Length == 0
            ? ""
            : SensorModel.OverkillLabel + " " + _scanOverkillText;
        /// <summary>For checks (lane B272): the active displayed status mask shown in the aiming strip.</summary>
        internal ulong ShownStatusMask { get; private set; }
        /// <summary>For checks (lane B272): whether the enemy Overdrive gauge is currently shown in the aiming strip.</summary>
        internal bool EnemyOdShown => _odShownCache;
        /// <summary>For checks (lane B272): current fill ratio (0..1) of the aiming enemy Overdrive gauge.</summary>
        internal float EnemyOdFill { get; private set; }
        /// <summary>For checks: whether the Scan (Libra) popup is currently shown.</summary>
        internal bool ScanShown => _scanShown;
        internal VisualElement ScanPanel => _scanPanel;

        /// <summary>For checks (lane B387): the Confirms the X sent, and the scan code of the last one (-1 none).</summary>
        internal static int ScanCloseClicks;
        internal static int LastScanCloseTap = -1;

        // lane B387: the X's one close per showing of the Scan window, by the game's own state machine for it
        // (TOBtlCtrlLibraWindow). State 2 slides the window in (20 frames) and 3 is one update: neither reads a key. 4 is
        // the only state that reads Confirm, and that starts the slide-out (5, 6). FFXU shows the window from 2 to 6, and
        // a Confirm sent in any other state is not the window's: whatever the battle shows once it is gone may take it.
        private const int ScanSlidingIn = 2, ScanListening = 4, ScanSlidingOut = 5;
        /// <summary>
        /// How long the X stays quiet after its Confirm while the window is still up. The game closes the window on its
        /// next update, so it is still there after this only when that tap never reached it (the window lost the focus in
        /// between, which clears queued taps): then the X answers again.
        /// </summary>
        private const double ScanCloseGuardSeconds = 1.0;
        /// <summary>The X was clicked while the window slides in: its Confirm is sent once the game reads keys.</summary>
        private bool _scanCloseAsked;
        /// <summary>The X's Confirm was sent for this showing: no second one while the window is still up.</summary>
        private bool _scanCloseSent;
        private double _scanCloseSentAt;
        private int _scanState;

        /// <summary>
        /// Lane B387: the Scan window's X: the game's own Confirm, the key that closes the window (its footer says
        /// "Confirm to close"), once per showing of the window and only in the state the game reads it in. A click while
        /// the window slides in is kept and answered when the game reads keys; one while it slides out does nothing.
        /// </summary>
        internal void ClickScanClose() => ClickScanCloseAt(Time.realtimeSinceStartupAsDouble);

        /// <summary><see cref="ClickScanClose"/> at a given time, for checks.</summary>
        internal void ClickScanCloseAt(double now)
        {
            if (!_scanShown) return;
            if (_scanCloseSent)
            {
                if (now - _scanCloseSentAt < ScanCloseGuardSeconds) return;
                _scanCloseSent = false;
            }
            if (_scanState == ScanListening)
            {
                SendScanClose(now);
            }
            else
            {
                // sliding out (a key or auto-battle already closed it): nothing to add
                _scanCloseAsked = _scanState >= ScanSlidingIn && _scanState < ScanListening;
            }
        }

        private void SendScanClose(double now)
        {
            _scanCloseAsked = false;
            _scanCloseSent = true;
            _scanCloseSentAt = now;
            ScanCloseClicks++;
            LastScanCloseTap = GameInput.ConfirmAction;
            GameHost.Instance?.TapUpdates(GameInput.ConfirmAction, 2);
        }

        /// <summary>Lane B67: the look's colours (the game's plainer ones in Classic), switched live.</summary>
        internal void SetClassic(bool classic)
        {
            _classic = classic;
            _helpBox.EnableInClassList("sensor-classic", classic);
            _scanPanel.EnableInClassList("scan-classic", classic);
        }

        internal SensorView(VisualElement safe, VisualElement helpBox, Label helpLabel, bool classic, VisualElement? scanHost = null)
        {
            _classic = classic;
            _helpBox = helpBox;
            _helpLabel = helpLabel;
            _helpBox.EnableInClassList("sensor-classic", classic);

            // Sensor meta strip inside the help box, above the help label (hidden unless aiming with Sensor/Scan info,
            // lasting statuses on party/enemy, or an enemy overdrive gauge).
            _metaBox = new VisualElement { name = "sensor-meta", pickingMode = PickingMode.Ignore };
            _metaBox.AddToClassList("sensor-meta");
            // lane B319: the overkill line is the strip's first row. It is laid out whenever Sensor info shows,
            // blank when the fiend has no threshold, so the box keeps its height from fiend to fiend.
            _overkillRow = Box(_metaBox, "sensor-overkill");
            _overkillTag = Ui.Label(_overkillRow, "sensor-overkill-tag");
            _overkillVal = Ui.Label(_overkillRow, "sensor-overkill-val");
            Ui.Show(_overkillRow, false);
            _enemyOdRow = Box(_metaBox, "sensor-od");
            Ui.Label(_enemyOdRow, "sensor-od-tag", "OVERDRIVE");
            var odTrack = Box(_enemyOdRow, "sensor-od-meter");
            _enemyOdFill = Box(odTrack, "sensor-od-fill");
            Ui.Show(_enemyOdRow, false);
            _elemRow = new VisualElement { name = "sensor-elems", pickingMode = PickingMode.Ignore };
            _elemRow.AddToClassList("sensor-elems");
            _metaBox.Add(_elemRow);
            _statusPillRow = new VisualElement { name = "sensor-status-pills", pickingMode = PickingMode.Ignore };
            _statusPillRow.AddToClassList("status-pills");
            _metaBox.Add(_statusPillRow);
            Ui.Show(_statusPillRow, false);
            _statusLabel = Ui.Label(_metaBox, "sensor-statuses");
            Ui.Show(_metaBox, false);
            _helpBox.Insert(0, _metaBox);

            // Scan (Libra) popup window: centered in the battle safe area, hosted on the dedicated modal-game-window
            // layer when provided so every battle overlay, mod bar, damage pop and target mark stays underneath it.
            _scanLayer = scanHost;
            _scanPanel = new VisualElement { name = "battle-scan", pickingMode = PickingMode.Ignore };
            _scanPanel.AddToClassList("scan-panel");
            _scanPanel.EnableInClassList("scan-classic", classic);
            (scanHost ?? safe).Add(_scanPanel);

            var head = Box(_scanPanel, "scan-head");
            Ui.Label(head, "scan-badge", "SCAN");
            _scanName = Ui.Label(head, "scan-name");
            // lane B387: the X at the right end of the head row, for the mouse. Its click taps the game's own Confirm,
            // the key the footer names, once per showing of the window (ClickScanCloseAt: the game reads that key in one
            // state of the window's own); it takes no focus and no key, and keeps a click on it off the battle beneath.
            // Wired through the Button's own Clickable (left button only, pointer captured), as the other windows' X are
            // (B31): in Unity 6000.3 a Clickable runs its action on pointer-up and sends no ClickEvent itself (those
            // come from a live panel, which the EditMode checks do not have).
            _scanClose = new Button(ClickScanClose) { name = "scan-close", text = "×", focusable = false, usageHints = UsageHints.DynamicColor };
            _scanClose.AddToClassList("scan-close");
            head.Add(_scanClose);

            var body = Box(_scanPanel, "scan-body");
            var left = Box(body, "scan-left");
            var right = Box(body, "scan-right");

            var hpHead = Box(left, "scan-hp-head");
            Ui.Label(hpHead, "scan-tag", "HP");
            _scanHp = Ui.Label(hpHead, "scan-hp-val");
            var hpMeter = Box(left, "scan-hp-meter");
            _scanHpFill = Box(hpMeter, "scan-hp-fill");

            var stats = Box(left, "scan-stats");
            var strBox = Box(stats, "scan-stat");
            Ui.Label(strBox, "scan-tag", "STR");
            _scanStr = Ui.Label(strBox, "scan-stat-val");
            var magBox = Box(stats, "scan-stat");
            Ui.Label(magBox, "scan-tag", "MAG");
            _scanMag = Ui.Label(magBox, "scan-stat-val");
            // lane B319: the same line next to Strength and Magic, for a monster with a threshold
            _scanOverkillBox = Box(stats, "scan-stat");
            _scanOverkillBox.AddToClassList("scan-stat-last");
            Ui.Label(_scanOverkillBox, "scan-tag", SensorModel.OverkillLabel.ToUpperInvariant());
            _scanOverkill = Ui.Label(_scanOverkillBox, "scan-stat-val");
            Ui.Show(_scanOverkillBox, false);

            var elems = Box(left, "scan-elem-table");
            string[] rowNames = { "Weak", "Absorb", "Immune", "Half" };
            for (int r = 0; r < 4; r++)
            {
                var row = Box(elems, "scan-elem-row");
                Ui.Label(row, "scan-elem-cat", rowNames[r]);
                _scanLamps[r] = new VisualElement[4];
                for (int e = 0; e < 4; e++)
                {
                    var chip = Ui.Label(row, "scan-elem-chip", SensorModel.Elements[e].Label);
                    chip.AddToClassList(SensorModel.Elements[e].Css);
                    _scanLamps[r][e] = chip;
                }
            }

            _scanImmunityBox = Box(left, "scan-imm-box");
            Ui.Label(_scanImmunityBox, "scan-tag", "TRAITS / IMMUNITIES");
            _scanImmunities = Ui.Label(_scanImmunityBox, "scan-imm-text");

            _scanHelp = Ui.Label(right, "scan-help");
            Ui.Label(_scanPanel, "scan-foot", "Confirm to close");

            Ui.Show(_scanPanel, false);
        }

        private static VisualElement Box(VisualElement parent, string cls)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(cls);
            parent.Add(e);
            return e;
        }

        /// <summary>Resets the help box back to normal command-help mode when not targeting.</summary>
        internal void ClearTargetHelp()
        {
            // the aim's own state is undone once, whatever the aim showed: an aim that showed nothing hid the help
            // label too (its "nothing" key is not "never aimed"), so leaving it must show the label again
            if (!_aiming) return;
            _aiming = false;
            _helpCache = "";
            ShownMeta = "";
            ShownStatusMask = 0;
            _metaKey = -1;
            _statusCache = "";
            _statusMaskCache = ulong.MaxValue;
            _useMaskCache = false;
            _doomCountCache = -1;
            _odShownCache = _odFullCache = _odBrightCache = false;
            _odLimitCache = _odMaxCache = -1;
            EnemyOdFill = 0f;
            Ui.Show(_overkillRow, false);
            Ui.Show(_enemyOdRow, false);
            Ui.Show(_statusPillRow, false);
            Ui.Show(_metaBox, false);
            _overkillCache = int.MinValue;
            _overkillText = "";
            Ui.Show(_helpLabel, true);
            _helpBox.EnableInClassList("battle-help-sensor", false);
            _helpLabel.EnableInClassList("battle-help-sensor-text", false);
        }

        /// <summary>Pulses the aiming enemy overdrive gauge when it is full (called alongside party gauge pulse).</summary>
        internal void PulseEnemyOd(bool bright)
        {
            bright &= _odShownCache && _odFullCache;
            if (bright != _odBrightCache)
            {
                _odBrightCache = bright;
                _enemyOdRow.EnableInClassList("party-od-bright", bright);
            }
        }

        /// <summary>
        /// Populates the aiming help box from <paramref name="sensor"/>: elemental badges, active statuses, and the
        /// fiend's Sensor help text. Returns true if the box has anything to show.
        /// </summary>
        internal bool RenderTargetHelp(UiText text, SensorState sensor) =>
            RenderTargetHelp(text, sensor, null, false, 0);

        /// <summary>
        /// Lane B272: populates the aiming help box for any single target (party or enemy): active lasting status pills
        /// from <paramref name="aimed"/>'s battle actor fields (falling back to Sensor status text when unavailable),
        /// enemy overdrive gauge when <see cref="EnemyLimitRules.ShouldShow"/> holds, plus Sensor affinities and help.
        /// </summary>
        internal bool RenderTargetHelp(UiText text, SensorState sensor, BattlerInfo? aimed, bool battleActive, int magicId)
        {
            _aiming = true;
            bool showInfo = sensor.ShowInfo;
            // SensorState keeps the same arrays while the bytes don't change: decode and join only when one did (or
            // the language did), not each frame of an aim
            if (!ReferenceEquals(_textLanguage, text.Language))
            {
                _textLanguage = text.Language;
                _helpSrc = null;
                _statusSrc.Clear();
                _statusSrcValid = false;
            }
            byte[] helpBytes = sensor.ShowHelp ? sensor.TargetHelp : Array.Empty<byte>();
            if (!ReferenceEquals(helpBytes, _helpSrc))
            {
                _helpSrc = helpBytes;
                _helpText = helpBytes.Length > 0 ? text.Raw(helpBytes) : "";
            }
            string help = _helpText;
            _helpCache = help;

            bool useMask = aimed is { HasStatusMask: true };
            ulong statusMask = useMask ? (aimed!.StatusMask & BattleStatuses.DisplayMask) : 0UL;
            // lane B387: the Doom chip carries its countdown, the count B375's over-head badge reads
            int doomCount = useMask ? BattleStatuses.DoomChipCount(aimed) : 0;
            ShownStatusMask = statusMask;

            string statuses = "";
            if (!useMask)
            {
                var statusBytes = showInfo ? sensor.TargetStatuses : (IReadOnlyList<byte[]>)Array.Empty<byte[]>();
                if (!_statusSrcValid || !SameArrays(statusBytes, _statusSrc))
                {
                    _statusSrcValid = true;
                    _statusSrc.Clear();
                    string joined = "";
                    for (int i = 0; i < statusBytes.Count; i++)
                    {
                        _statusSrc.Add(statusBytes[i]);
                        string s = text.Raw(statusBytes[i]);
                        if (s.Length == 0) continue;
                        joined = joined.Length == 0 ? s : joined + "  ·  " + s;
                    }
                    _statusText = joined;
                }
                statuses = _statusText;
            }

            bool showOd = EnemyLimitRules.ShouldShow(aimed, battleActive, magicId);
            int odLimit = showOd ? aimed!.Limit : 0;
            int odMax = showOd ? aimed!.LimitMax : 0;
            if (showOd != _odShownCache || odLimit != _odLimitCache || odMax != _odMaxCache)
            {
                _odShownCache = showOd;
                _odLimitCache = odLimit;
                _odMaxCache = odMax;
                Ui.Show(_enemyOdRow, showOd);
                float ratio = showOd ? EnemyLimitRules.Fill(aimed) : 0f;
                EnemyOdFill = ratio;
                _enemyOdFill.style.width = Length.Percent(ratio * 100f);
                bool full = showOd && aimed!.LimitFull;
                if (full != _odFullCache)
                {
                    _odFullCache = full;
                    _enemyOdRow.EnableInClassList("party-od-full", full);
                    if (!full && _odBrightCache)
                    {
                        _odBrightCache = false;
                        _enemyOdRow.EnableInClassList("party-od-bright", false);
                    }
                }
            }

            // lane B319: the overkill line follows the HP's rule (Sensor or Scan info shows). Its number is read
            // with the HP and is 0 when there is none (NO_OVERKILL or threshold <= 0); hidden when 0 so no blank
            // gap or phantom empty box appears. The text is built only when the number changes.
            int overkill = showInfo && !sensor.NoOverkill && sensor.TargetOverkill > 0 ? sensor.TargetOverkill : 0;
            bool hasOverkill = overkill > 0;
            if (overkill != _overkillCache)
            {
                _overkillCache = overkill;
                _overkillText = hasOverkill ? SensorModel.FormatNumber(overkill) : "";
                Ui.Text(_overkillTag, hasOverkill ? SensorModel.OverkillLabel : "");
                Ui.Text(_overkillVal, _overkillText);
                Ui.Show(_overkillRow, hasOverkill);
            }

            int elemBits = showInfo
                ? (sensor.TargetWeak | (sensor.TargetAbsorb << 4) | (sensor.TargetImmune << 8) | (sensor.TargetHalf << 12))
                : 0;
            bool hasElems = elemBits != 0;
            bool hasMaskStatuses = useMask && statusMask != 0;
            bool hasTextStatuses = !useMask && statuses.Length > 0;
            bool hasMeta = showOd || hasOverkill || hasElems || hasMaskStatuses || hasTextStatuses;
            bool visible = hasMeta || help.Length > 0;

            int key = (visible ? 1 : 0) | (showOd ? 2 : 0) | (hasOverkill ? 4 : 0) | (elemBits << 3);
            if (key != _metaKey || useMask != _useMaskCache
                || (useMask ? statusMask != _statusMaskCache : statuses != _statusCache))
            {
                _metaKey = key;
                _useMaskCache = useMask;
                _statusMaskCache = statusMask;
                _statusCache = statuses;
                ShownMeta = hasElems
                    ? SensorModel.FormatAffinitySummary(sensor.TargetWeak, sensor.TargetAbsorb, sensor.TargetImmune, sensor.TargetHalf)
                    : "";
                string metaStatuses = useMask ? BattleStatuses.FormatLabels(statusMask) : statuses;
                if (metaStatuses.Length > 0)
                    ShownMeta = ShownMeta.Length == 0 ? metaStatuses : ShownMeta + " | " + metaStatuses;

                RebuildElemPills(showInfo ? sensor.TargetWeak : (byte)0, showInfo ? sensor.TargetAbsorb : (byte)0,
                    showInfo ? sensor.TargetImmune : (byte)0, showInfo ? sensor.TargetHalf : (byte)0);
                Ui.Show(_elemRow, hasElems);
                if (hasMaskStatuses) RebuildStatusPills(statusMask, doomCount);
                Ui.Show(_statusPillRow, hasMaskStatuses);
                Ui.Show(_statusLabel, hasTextStatuses);
                if (hasTextStatuses) Ui.Text(_statusLabel, statuses);
                Ui.Show(_metaBox, hasMeta);
                _doomCountCache = doomCount;
            }
            // lane B387: the Doom count moved under the same mask (one tick): only the pills are redrawn, and with no
            // allocation (their texts are a table made once)
            else if (hasMaskStatuses && doomCount != _doomCountCache)
            {
                _doomCountCache = doomCount;
                RebuildStatusPills(statusMask, doomCount);
            }

            _helpBox.EnableInClassList("battle-help-sensor", visible);
            _helpLabel.EnableInClassList("battle-help-sensor-text", visible);
            Ui.Show(_helpLabel, help.Length > 0);
            Ui.Text(_helpLabel, help);
            return visible;
        }

        /// <summary>
        /// The lasting-status pills. <paramref name="doomCount"/> (lane B387) is the aimed battler's Doom countdown: the
        /// Doom pill then reads "Doom (N)"; 0 or without it the pill keeps its plain label.
        /// </summary>
        private void RebuildStatusPills(ulong mask, int doomCount)
        {
            int count = BattleStatuses.Collect(mask, _statusScratch);
            for (int i = 0; i < count; i++)
            {
                Label pill;
                if (i < _statusPills.Count)
                {
                    pill = _statusPills[i];
                }
                else
                {
                    pill = Ui.Label(_statusPillRow, "status-pill");
                    _statusPills.Add(pill);
                }
                var def = _statusScratch[i];
                Ui.Show(pill, true);
                Ui.Text(pill, BattleStatuses.ChipText(def, def.Label, doomCount));
                string wantCss = def.CssClass;
                for (int c = 0; c < BattleStatuses.AllCssClasses.Length; c++)
                    pill.EnableInClassList(BattleStatuses.AllCssClasses[c], BattleStatuses.AllCssClasses[c] == wantCss);
            }
            for (int i = count; i < _statusPills.Count; i++) Ui.Show(_statusPills[i], false);
        }

        private void RebuildElemPills(byte weak, byte absorb, byte immune, byte half)
        {
            int used = 0;
            AddAffinityGroup("Weak", weak, ref used);
            AddAffinityGroup("Absorb", absorb, ref used);
            AddAffinityGroup("Immune", immune, ref used);
            AddAffinityGroup("Half", half, ref used);
            for (int i = used; i < _elemPills.Count; i++) Ui.Show(_elemPills[i], false);
        }

        private void AddAffinityGroup(string cat, byte mask, ref int used)
        {
            if ((mask & 0x0f) == 0) return;
            EnsurePill(used++, cat + ":", "sensor-cat", null);
            for (int i = 0; i < SensorModel.Elements.Length; i++)
            {
                if ((mask & SensorModel.Elements[i].Bit) == 0) continue;
                EnsurePill(used++, SensorModel.Elements[i].Label, "sensor-chip", SensorModel.Elements[i].Css);
            }
        }

        private void EnsurePill(int index, string text, string kindCls, string? elemCls)
        {
            Label pill;
            if (index < _elemPills.Count)
            {
                pill = (Label)_elemPills[index];
            }
            else
            {
                pill = Ui.Label(_elemRow, "sensor-pill");
                _elemPills.Add(pill);
            }
            Ui.Show(pill, true);
            Ui.Text(pill, text);
            pill.EnableInClassList("sensor-cat", kindCls == "sensor-cat");
            pill.EnableInClassList("sensor-chip", kindCls == "sensor-chip");
            for (int i = 0; i < SensorModel.Elements.Length; i++)
                pill.EnableInClassList(SensorModel.Elements[i].Css, elemCls == SensorModel.Elements[i].Css);
        }

        /// <summary>Moves the dedicated Scan layer off screen while the Esc menu covers battle (same pattern as BattleHudView.Cover).</summary>
        internal void Cover(bool covered)
        {
            if (_scanLayer == null) return;
            var at = covered ? new Translate(-100000, 0) : new Translate(0, 0);
            if (_scanLayer.style.translate.value.x.value != at.x.value) _scanLayer.style.translate = at;
        }

        /// <summary>Renders the Scan (Libra) popup window whenever the game's Scan window is open.</summary>
        internal void RenderScan(Snapshot s, UiText text, SensorState sensor) =>
            RenderScanAt(s, text, sensor, Time.realtimeSinceStartupAsDouble);

        /// <summary><see cref="RenderScan"/> at a given time, for checks: the frame that answers the X's early click.</summary>
        internal void RenderScanAt(Snapshot s, UiText text, SensorState sensor, double now)
        {
            bool open = s.World.Battle && !s.Menus.EscMenu && !s.Menus.BattleEnd.Open && sensor.ScanOpen;
            if (open != _scanShown)
            {
                _scanShown = open;
                Ui.Show(_scanPanel, open);
            }
            // lane B387: the X's close belongs to one showing of the window. A window that is down or sliding out, or
            // whose state went back (it only rises within a showing), takes nothing along from the one before.
            int scanState = open ? sensor.ScanState : 0;
            if (!open || scanState < _scanState || scanState >= ScanSlidingOut) _scanCloseAsked = _scanCloseSent = false;
            _scanState = scanState;
            if (!open) return;
            // the X was clicked while the window slid in: now the game reads keys
            if (_scanCloseAsked && scanState == ScanListening) SendScanClose(now);

            // decode and join only when the native arrays (or the language) changed, not each frame the popup is up
            if (!ReferenceEquals(_textLanguage, text.Language))
            {
                _textLanguage = text.Language;
                _helpSrc = null;
                _statusSrcValid = false;
                _scanNameSrc = _scanHelpSrc = null;
                _scanImmSrcValid = false;
            }
            if (!ReferenceEquals(sensor.ScanName, _scanNameSrc) || sensor.ScanActor != _scanNameActor)
            {
                _scanNameSrc = sensor.ScanName;
                _scanNameActor = sensor.ScanActor;
                _scanNameText = sensor.ScanName.Length > 0
                    ? text.Raw(sensor.ScanName)
                    : BattleHudView.Name(s, text, sensor.ScanActor);
            }
            if (!ReferenceEquals(sensor.ScanHelp, _scanHelpSrc))
            {
                _scanHelpSrc = sensor.ScanHelp;
                _scanHelpText = sensor.ScanHelp.Length > 0 ? text.Raw(sensor.ScanHelp) : "";
            }
            if (!_scanImmSrcValid || !SameArrays(sensor.ScanImmunities, _scanImmSrc))
            {
                _scanImmSrcValid = true;
                _scanImmSrc.Clear();
                string joined = "";
                for (int i = 0; i < sensor.ScanImmunities.Count; i++)
                {
                    _scanImmSrc.Add(sensor.ScanImmunities[i]);
                    string line = text.Raw(sensor.ScanImmunities[i]);
                    if (line.Length == 0) continue;
                    joined = joined.Length == 0 ? line : joined + "  ·  " + line;
                }
                _scanImmText = joined;
            }
            string name = _scanNameText, help = _scanHelpText, imm = _scanImmText;

            int scanOverkill = !sensor.NoOverkill && sensor.ScanOverkill > 0 ? sensor.ScanOverkill : 0;
            int key = HashCode.Combine(
                HashCode.Combine(sensor.ScanActor, sensor.ScanHp, sensor.ScanMaxHp, sensor.ScanStr, sensor.ScanMag,
                    sensor.ScanWeak, sensor.ScanAbsorb, (sensor.ScanImmune << 4) | sensor.ScanHalf),
                scanOverkill);
            if (key == _scanKey && name == _scanNameCache && help == _scanHelpCache && imm == _scanImmCache)
                return;
            _scanKey = key;
            _scanNameCache = name;
            _scanHelpCache = help;
            _scanImmCache = imm;

            Ui.Text(_scanName, name);
            Ui.Text(_scanHp, sensor.ScanHp + " / " + sensor.ScanMaxHp);
            float ratio = sensor.ScanMaxHp <= 0 ? 0f : Mathf.Clamp01((float)sensor.ScanHp / sensor.ScanMaxHp);
            _scanHpFill.style.width = Length.Percent(ratio * 100f);
            Ui.Text(_scanStr, sensor.ScanStr.ToString());
            Ui.Text(_scanMag, sensor.ScanMag.ToString());
            // lane B319: no stat for a party member, a battle without overkills or a threshold of 0
            bool hasOverkill = scanOverkill > 0;
            _scanOverkillText = hasOverkill ? SensorModel.FormatNumber(scanOverkill) : "";
            Ui.Text(_scanOverkill, _scanOverkillText);
            Ui.Show(_scanOverkillBox, hasOverkill);

            _scanMasks[0] = sensor.ScanWeak; _scanMasks[1] = sensor.ScanAbsorb;
            _scanMasks[2] = sensor.ScanImmune; _scanMasks[3] = sensor.ScanHalf;
            for (int r = 0; r < 4; r++)
            {
                for (int e = 0; e < 4; e++)
                {
                    bool lit = (_scanMasks[r] & SensorModel.Elements[e].Bit) != 0;
                    _scanLamps[r][e].EnableInClassList("scan-elem-on", lit);
                }
            }

            Ui.Show(_scanImmunityBox, imm.Length > 0);
            Ui.Text(_scanImmunities, imm);
            Ui.Text(_scanHelp, help);
        }

        /// <summary>The same arrays (by reference) in the same order: SensorState kept every one of them.</summary>
        private static bool SameArrays(IReadOnlyList<byte[]> now, List<byte[]> was)
        {
            if (now.Count != was.Count) return false;
            for (int i = 0; i < now.Count; i++)
                if (!ReferenceEquals(now[i], was[i])) return false;
            return true;
        }
    }
}
