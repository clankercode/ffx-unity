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
    /// line) and the full Scan (Libra) popup window in both Remastered and Classic looks.
    /// </summary>
    internal sealed class SensorView
    {
        private readonly VisualElement _helpBox;
        private readonly Label _helpLabel;
        private readonly VisualElement _metaBox;
        private readonly VisualElement _elemRow;
        private readonly Label _statusLabel;
        private readonly List<VisualElement> _elemPills = new List<VisualElement>();

        // Scan (Libra) popup panel
        private readonly VisualElement _scanPanel;
        private readonly Label _scanName;
        private readonly Label _scanHp;
        private readonly VisualElement _scanHpFill;
        private readonly Label _scanStr;
        private readonly Label _scanMag;
        private readonly VisualElement[][] _scanLamps = new VisualElement[4][];
        private readonly VisualElement _scanImmunityBox;
        private readonly Label _scanImmunities;
        private readonly Label _scanHelp;

        private readonly bool _classic;
        private int _metaKey = -1;
        private string _statusCache = "";
        private string _helpCache = "";
        private bool _scanShown;
        private int _scanKey = -1;
        private string _scanNameCache = "", _scanHelpCache = "", _scanImmCache = "";

        /// <summary>For checks: the aiming Sensor help text shown right now ("" none).</summary>
        internal string ShownHelp => _helpCache;
        /// <summary>For checks: the aiming Sensor affinity/status summary shown right now ("" none).</summary>
        internal string ShownMeta { get; private set; } = "";
        /// <summary>For checks: whether the Scan (Libra) popup is currently shown.</summary>
        internal bool ScanShown => _scanShown;
        internal VisualElement ScanPanel => _scanPanel;

        internal SensorView(VisualElement safe, VisualElement helpBox, Label helpLabel, bool classic)
        {
            _classic = classic;
            _helpBox = helpBox;
            _helpLabel = helpLabel;
            _helpBox.EnableInClassList("sensor-classic", classic);

            // Sensor meta strip inside the help box, above the help label (hidden unless aiming with Sensor/Scan info).
            _metaBox = new VisualElement { name = "sensor-meta", pickingMode = PickingMode.Ignore };
            _metaBox.AddToClassList("sensor-meta");
            _elemRow = new VisualElement { name = "sensor-elems", pickingMode = PickingMode.Ignore };
            _elemRow.AddToClassList("sensor-elems");
            _metaBox.Add(_elemRow);
            _statusLabel = Ui.Label(_metaBox, "sensor-statuses");
            Ui.Show(_metaBox, false);
            _helpBox.Insert(0, _metaBox);

            // Scan (Libra) popup window: centered in the battle safe area.
            _scanPanel = new VisualElement { name = "battle-scan", pickingMode = PickingMode.Ignore };
            _scanPanel.AddToClassList("scan-panel");
            _scanPanel.EnableInClassList("scan-classic", classic);
            safe.Add(_scanPanel);

            var head = Box(_scanPanel, "scan-head");
            Ui.Label(head, "scan-badge", "SCAN");
            _scanName = Ui.Label(head, "scan-name");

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
            _helpCache = "";
            ShownMeta = "";
            if (_metaKey != 0)
            {
                _metaKey = 0;
                _statusCache = "";
                Ui.Show(_metaBox, false);
                Ui.Show(_helpLabel, true);
                _helpBox.EnableInClassList("battle-help-sensor", false);
                _helpLabel.EnableInClassList("battle-help-sensor-text", false);
            }
        }

        /// <summary>
        /// Populates the aiming help box from <paramref name="sensor"/>: elemental badges, active statuses, and the
        /// fiend's Sensor help text. Returns true if the box has anything to show.
        /// </summary>
        internal bool RenderTargetHelp(UiText text, SensorState sensor)
        {
            bool showInfo = sensor.ShowInfo;
            string help = sensor.ShowHelp && sensor.TargetHelp.Length > 0 ? text.Raw(sensor.TargetHelp) : "";
            _helpCache = help;

            string statuses = "";
            if (showInfo && sensor.TargetStatuses.Count > 0)
            {
                for (int i = 0; i < sensor.TargetStatuses.Count; i++)
                {
                    string s = text.Raw(sensor.TargetStatuses[i]);
                    if (s.Length == 0) continue;
                    statuses = statuses.Length == 0 ? s : statuses + "  ·  " + s;
                }
            }

            int elemBits = showInfo
                ? (sensor.TargetWeak | (sensor.TargetAbsorb << 4) | (sensor.TargetImmune << 8) | (sensor.TargetHalf << 12))
                : 0;
            bool hasElems = elemBits != 0;
            bool hasStatuses = statuses.Length > 0;
            bool hasMeta = hasElems || hasStatuses;
            bool visible = hasMeta || help.Length > 0;

            int key = (visible ? 1 : 0) | (elemBits << 1);
            if (key != _metaKey || statuses != _statusCache)
            {
                _metaKey = key;
                _statusCache = statuses;
                ShownMeta = hasElems
                    ? SensorModel.FormatAffinitySummary(sensor.TargetWeak, sensor.TargetAbsorb, sensor.TargetImmune, sensor.TargetHalf)
                    : "";
                if (hasStatuses)
                    ShownMeta = ShownMeta.Length == 0 ? statuses : ShownMeta + " | " + statuses;

                RebuildElemPills(showInfo ? sensor.TargetWeak : (byte)0, showInfo ? sensor.TargetAbsorb : (byte)0,
                    showInfo ? sensor.TargetImmune : (byte)0, showInfo ? sensor.TargetHalf : (byte)0);
                Ui.Show(_elemRow, hasElems);
                Ui.Show(_statusLabel, hasStatuses);
                Ui.Text(_statusLabel, statuses);
                Ui.Show(_metaBox, hasMeta);
            }

            _helpBox.EnableInClassList("battle-help-sensor", visible);
            _helpLabel.EnableInClassList("battle-help-sensor-text", visible);
            Ui.Show(_helpLabel, help.Length > 0);
            Ui.Text(_helpLabel, help);
            return visible;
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

        /// <summary>Renders the Scan (Libra) popup window whenever the game's Scan window is open.</summary>
        internal void RenderScan(Snapshot s, UiText text, SensorState sensor)
        {
            bool open = s.World.Battle && !s.Menus.EscMenu && !s.Menus.BattleEnd.Open && sensor.ScanOpen;
            if (open != _scanShown)
            {
                _scanShown = open;
                Ui.Show(_scanPanel, open);
            }
            if (!open) return;

            string name = sensor.ScanName.Length > 0
                ? text.Raw(sensor.ScanName)
                : BattleHudView.Name(s, text, sensor.ScanActor);
            string help = sensor.ScanHelp.Length > 0 ? text.Raw(sensor.ScanHelp) : "";
            string imm = "";
            for (int i = 0; i < sensor.ScanImmunities.Count; i++)
            {
                string line = text.Raw(sensor.ScanImmunities[i]);
                if (line.Length == 0) continue;
                imm = imm.Length == 0 ? line : imm + "  ·  " + line;
            }

            int key = HashCode.Combine(sensor.ScanActor, sensor.ScanHp, sensor.ScanMaxHp, sensor.ScanStr, sensor.ScanMag,
                sensor.ScanWeak, sensor.ScanAbsorb, (sensor.ScanImmune << 4) | sensor.ScanHalf);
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

            byte[] masks = { sensor.ScanWeak, sensor.ScanAbsorb, sensor.ScanImmune, sensor.ScanHalf };
            for (int r = 0; r < 4; r++)
            {
                for (int e = 0; e < 4; e++)
                {
                    bool lit = (masks[r] & SensorModel.Elements[e].Bit) != 0;
                    _scanLamps[r][e].EnableInClassList("scan-elem-on", lit);
                }
            }

            Ui.Show(_scanImmunityBox, imm.Length > 0);
            Ui.Text(_scanImmunities, imm);
            Ui.Text(_scanHelp, help);
        }
    }
}
