#nullable enable
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Tidus's Swordplay (lane B28): the timing bar drawn by FFXU from the game's own window record
    /// (<see cref="OverdriveWindow"/>). The game moves the marker, reads the press (confirm, at its own frame) and
    /// applies the hit or miss; this only shows them. Built once; each frame moves the marker and sets the time.
    /// Both looks use it: the classic look gets the game's plainer colours (<c>.od-classic</c>).
    /// </summary>
    internal sealed class SwordplayView
    {
        private readonly VisualElement _root, _track, _zone, _marker, _flash;
        private readonly Label _title, _time, _hint;
        private short _shownState = -1;
        private int _earlier, _later;
        private uint _laterUpdate;
        private int _timeShown = -1;
        /// <summary>For the checks: the marker as last drawn (a share of the bar), the zone's ends, and the state shown.</summary>
        internal float MarkerShown { get; private set; }
        internal float ZoneFrom { get; private set; }
        internal float ZoneTo { get; private set; }
        internal short StateShown => _shownState;
        internal bool Visible { get; private set; }
        internal VisualElement Root => _root;

        /// <summary>Lane B67: the look's colours (<c>.od-classic</c>), switched live.</summary>
        internal void SetClassic(bool classic) => _root.EnableInClassList("od-classic", classic);

        internal SwordplayView(VisualElement parent, bool classic)
        {
            _root = new VisualElement { name = "od-swordplay", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("od-panel");
            _root.EnableInClassList("od-classic", classic);
            _root.usageHints = UsageHints.DynamicTransform;
            parent.Add(_root);
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("od-head");
            _root.Add(head);
            _title = Ui.Label(head, "od-title", "Swordplay");
            _time = Ui.Label(head, "od-time");
            _track = new VisualElement { pickingMode = PickingMode.Ignore };
            _track.AddToClassList("od-track");
            _root.Add(_track);
            _zone = new VisualElement { pickingMode = PickingMode.Ignore };
            _zone.AddToClassList("od-zone");
            _track.Add(_zone);
            _marker = new VisualElement { pickingMode = PickingMode.Ignore };
            _marker.AddToClassList("od-marker");
            _marker.usageHints = UsageHints.DynamicTransform;
            _track.Add(_marker);
            _flash = new VisualElement { pickingMode = PickingMode.Ignore };
            _flash.AddToClassList("od-flash");
            _track.Add(_flash);
            _hint = Ui.Label(_root, "od-hint", "Confirm in the bright part");
            Ui.Show(_root, false);
        }

        /// <summary>Once per decoded update: what the game's window holds now.</summary>
        internal void Render(OverdriveWindow w)
        {
            bool show = w.Kind == OverdriveWindow.Swordplay && w.State >= 3 && w.State <= OverdriveWindow.Last - 1 && w.Length > 0;
            Visible = show;
            Ui.Show(_root, show);
            if (!show) { _shownState = -1; return; }
            if (w.Update != _laterUpdate)
            {
                _earlier = _shownState == -1 ? w.Marker : _later;
                _later = w.Marker;
                _laterUpdate = w.Update;
            }
            ZoneFrom = w.Along(w.ZoneFirst);
            ZoneTo = w.Along(w.ZoneLast + 1);
            _zone.style.left = Length.Percent(100 * ZoneFrom);
            _zone.style.width = Length.Percent(100 * Mathf.Max(0, ZoneTo - ZoneFrom));
            if (w.State != _shownState)
            {
                _shownState = w.State;
                bool hit = w.State == OverdriveWindow.Hit || w.State == OverdriveWindow.HitScene || w.Result == 1 && w.State > OverdriveWindow.Running;
                bool up = w.State == OverdriveWindow.TimeUp || w.State >= OverdriveWindow.Closing && w.Result == 0;
                _root.EnableInClassList("od-hit", hit);
                _root.EnableInClassList("od-missed", up);
                Ui.Text(_hint, hit ? "Hit!" : up ? "Time's up" : "Confirm in the bright part");
            }
            // the game's own shown time (its hundredths flicker by design), formatted only when it changes
            int time = w.ShownHundredths;
            if (time != _timeShown) { _timeShown = time; Ui.Text(_time, OverdriveWindow.TimeText(time)); }
            _w = w;
        }

        private OverdriveWindow? _w;

        /// <summary>Every frame: the marker between the last two updates' positions, as the world between snapshots.</summary>
        internal void Place(float alpha)
        {
            if (!Visible || _w == null) return;
            float at = _w.State == OverdriveWindow.Running
                ? _w.Along(OverdriveWindow.Between(_earlier, _later, _w.Step, alpha))
                : _w.Along(_later);
            MarkerShown = at;
            _marker.style.left = Length.Percent(100 * at);
        }
    }
}
