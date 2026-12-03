using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class OpeningView
    {
        private readonly VisualElement _notice, _autosave;
        private readonly Label _noticeText;
        private bool _finished;
        private double _since = -1;
        internal OpeningView(VisualElement root)
        {
            _notice = new VisualElement { name = "opening", pickingMode = PickingMode.Ignore };
            _notice.AddToClassList("ui-dimmer");
            _notice.style.backgroundColor = Color.black;
            root.Add(_notice);
            var box = Ui.Panel(_notice, "opening-notice", 560); Ui.Center(box); box.style.top = Length.Percent(42);
            _noticeText = Ui.Label(box);
            _autosave = Ui.Panel(root, "autosave");
            _autosave.style.right = 32; _autosave.style.bottom = 28;
            Ui.Label(_autosave, "ui-copy", "Autosaving…");
            Ui.Show(_notice, false); Ui.Show(_autosave, false);
        }

        internal void Tick(FfxGame game, FlashScreens flash, double now)
        {
            Ui.Show(_autosave, now < flash.AutosaveUntil);
            if (_finished) return;
            var state = game.OpeningState();
            if (state.Ended || state.FinishSent) { _finished = true; Ui.Show(_notice, false); return; }
            if (!state.Waiting) return;
            if (_since < 0)
            {
                _since = now;
                Ui.Text(_noticeText, game.FlashLines(0x1f9, "us"));
            }
            if (now >= _since + (OptionsPanel.SkipIntro || GameSettings.Int("devsave", 0) != 0 ? 0 : 2.0))
            {
                game.OpeningFinish();
                _finished = true;
                Debug.Log("ffx: opening: logos skipped; Finish asked");
            }
            Ui.Show(_notice, !_finished);
        }
    }
}
