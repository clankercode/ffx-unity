#nullable enable
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI.Battle.Overdrive
{
    /// <summary>
    /// Auron's Bushido (lane B28): the button sequence the game asks for, drawn by FFXU from the game's window record
    /// (<see cref="OverdriveWindow"/>): each button, the ones pressed so far lit, the next one marked, and the time the
    /// game shows. The game reads each press at its own frame (a wrong one sends it back to the start) and applies the
    /// result; this only shows it. Built once; a render sets classes and text only when they change.
    /// </summary>
    internal sealed class BushidoView
    {
        private readonly VisualElement _root, _row;
        private readonly Label _time, _hint;
        private int _glyphs = -1;
        private readonly Label[] _keys = new Label[OverdriveWindow.Sequence];
        private int _count = -1, _done = -1;
        private short _state = -1;
        private int _timeShown = -1;
        internal bool Visible { get; private set; }
        /// <summary>For the checks: the buttons drawn lit.</summary>
        internal int DoneShown => _done;
        internal int CountShown => _count;
        internal VisualElement Root => _root;

        /// <summary>Lane B67: the look's colours (<c>.od-classic</c>), switched live.</summary>
        internal void SetClassic(bool classic) => _root.EnableInClassList("od-classic", classic);

        internal BushidoView(VisualElement parent, bool classic)
        {
            _root = new VisualElement { name = "od-bushido", pickingMode = PickingMode.Ignore };
            _root.AddToClassList("od-panel");
            _root.EnableInClassList("od-classic", classic);
            parent.Add(_root);
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("od-head");
            _root.Add(head);
            Ui.Label(head, "od-title", "Bushido");
            _time = Ui.Label(head, "od-time");
            _row = new VisualElement { pickingMode = PickingMode.Ignore };
            _row.AddToClassList("od-keys");
            _root.Add(_row);
            for (int i = 0; i < _keys.Length; i++)
            {
                _keys[i] = Ui.Label(_row, "od-key");
                Ui.Show(_keys[i], false);
            }
            _hint = Ui.Label(_root, "od-hint", "Press the buttons in order");
            Ui.Show(_root, false);
        }

        internal void Render(OverdriveWindow w)
        {
            bool show = w.Kind == OverdriveWindow.Bushido && w.State >= 3 && w.State < OverdriveWindow.Last && w.ButtonCount > 0;
            Visible = show;
            Ui.Show(_root, show);
            if (!show) { _state = -1; _count = _done = -1; return; }
            // the prompts are the device's own (the bound key, or the pad's button), redrawn when the device or a binding changes
            if (w.ButtonCount != _count || Text.ButtonGlyphs.Version != _glyphs)
            {
                _count = w.ButtonCount;
                _glyphs = Text.ButtonGlyphs.Version;
                for (int i = 0; i < _keys.Length; i++)
                {
                    Ui.Show(_keys[i], i < _count);
                    if (i < _count) Ui.Text(_keys[i], OverdriveWindow.Prompt(w.Buttons[i]));
                }
                _done = -1;
            }
            bool hit = w.Result == 1 || w.State == OverdriveWindow.Hit || w.State == OverdriveWindow.HitScene;
            int done = hit ? _count : System.Math.Max(0, System.Math.Min(_count, (int)w.ButtonsDone));
            if (done != _done)
            {
                _done = done;
                for (int i = 0; i < _count; i++)
                {
                    _keys[i].EnableInClassList("od-key-done", i < done);
                    _keys[i].EnableInClassList("od-key-next", i == done);
                }
            }
            if (w.State != _state)
            {
                _state = w.State;
                bool up = w.State == OverdriveWindow.TimeUp || w.State >= OverdriveWindow.Closing && w.Result == 0;
                _root.EnableInClassList("od-hit", hit);
                _root.EnableInClassList("od-missed", up);
                Ui.Text(_hint, hit ? "Complete!" : up ? "Time's up" : "Press the buttons in order");
            }
            // the game's own shown time (its hundredths flicker by design), formatted only when it changes
            int time = w.ShownHundredths;
            if (time != _timeShown) { _timeShown = time; Ui.Text(_time, OverdriveWindow.TimeText(time)); }
        }
    }
}
