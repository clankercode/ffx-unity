#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Lulu's Fury (lane B28): the gauge the game fills as the stick turns (or Left and Right are pressed in turn), the
    /// number of casts it has reached, the direction last read and the time, drawn by FFXU from the game's window record
    /// (<see cref="OverdriveWindow"/>). The game reads the turns at its own frame and casts that many times; this only
    /// shows it. Built once; a render sets sizes, classes and text only when they change.
    /// </summary>
    internal sealed class FuryView
    {
        private readonly VisualElement _root, _fill;
        private readonly Label _time, _level, _hint;
        private readonly VisualElement[] _arrows = new VisualElement[4];
        private int _levelShown = -1, _dirShown = -1;
        private bool _stick, _known;
        private float _fillShown = -1;
        private short _state = -1;
        private int _timeShown = -1;
        internal bool Visible { get; private set; }
        /// <summary>For the checks: the casts shown and the gauge drawn (0..1).</summary>
        internal int LevelShown => _levelShown;
        internal float FillShown => _fillShown;
        internal VisualElement Root => _root;

        /// <summary>Lane B67: the look's colours (<c>.od-classic</c>), switched live.</summary>
        internal void SetClassic(bool classic) => _root.EnableInClassList("od-classic", classic);

        internal FuryView(VisualElement parent, bool classic)
        {
            _root = new VisualElement { name = "od-fury", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("od-panel");
            _root.EnableInClassList("od-classic", classic);
            parent.Add(_root);
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("od-head");
            _root.Add(head);
            Ui.Label(head, "od-title", "Fury");
            _time = Ui.Label(head, "od-time");
            var body = new VisualElement { pickingMode = PickingMode.Ignore };
            body.AddToClassList("od-fury-body");
            _root.Add(body);
            var ring = new VisualElement { pickingMode = PickingMode.Ignore };
            ring.AddToClassList("od-ring");
            body.Add(ring);
            string[] names = { "od-arrow-right", "od-arrow-down", "od-arrow-left", "od-arrow-up" };
            for (int i = 0; i < 4; i++)
            {
                _arrows[i] = new VisualElement { pickingMode = PickingMode.Ignore };
                _arrows[i].AddToClassList("od-arrow");
                _arrows[i].AddToClassList(names[i]);
                ring.Add(_arrows[i]);
            }
            var right = new VisualElement { pickingMode = PickingMode.Ignore };
            right.AddToClassList("od-fury-side");
            body.Add(right);
            var track = new VisualElement { pickingMode = PickingMode.Ignore };
            track.AddToClassList("od-track");
            right.Add(track);
            _fill = new VisualElement { pickingMode = PickingMode.Ignore };
            _fill.AddToClassList("od-fill");
            track.Add(_fill);
            _level = Ui.Label(right, "od-level");
            _hint = Ui.Label(_root, "od-hint");
            Ui.Show(_root, false);
        }

        internal void Render(OverdriveWindow w)
        {
            bool show = w.Kind == OverdriveWindow.Fury && w.State >= 3 && w.State <= 8;
            Visible = show;
            Ui.Show(_root, show);
            if (!show) { _state = -1; _levelShown = _dirShown = -1; _fillShown = -1; _known = false; return; }
            float fill = w.GaugeWidth <= 0 ? 0 : Mathf.Clamp01(w.Gauge / (float)w.GaugeWidth);
            if (Mathf.Abs(fill - _fillShown) > 1e-4f)
            {
                _fillShown = fill;
                _fill.style.width = Length.Percent(100 * fill);
            }
            if (w.Level != _levelShown)
            {
                _levelShown = w.Level;
                Ui.Text(_level, w.Level == 1 ? "1 hit" : w.Level + " hits");
            }
            // the direction last read: 4 right, 5 down, 6 left, 7 up
            int dir = w.DirCount > 0 ? w.Dirs[w.DirCount - 1] - 4 : -1;
            if (dir != _dirShown)
            {
                _dirShown = dir;
                for (int i = 0; i < 4; i++) _arrows[i].EnableInClassList("od-arrow-on", i == dir);
            }
            if (!_known || w.Stick != _stick || w.State != _state)
            {
                _known = true; _stick = w.Stick; _state = w.State;
                bool over = w.State >= 6;
                _root.EnableInClassList("od-hit", over);
                Ui.Hint(_hint, over ? $"{w.Level} hit{(w.Level == 1 ? "" : "s")}!" : w.Stick ? "Turn the stick round and round" : "Press [←] and [→] in turn");
            }
            // the game's own shown time (its hundredths flicker by design), formatted only when it changes
            int time = w.ShownHundredths;
            if (time != _timeShown) { _timeShown = time; Ui.Text(_time, OverdriveWindow.TimeText(time)); }
        }
    }
}
