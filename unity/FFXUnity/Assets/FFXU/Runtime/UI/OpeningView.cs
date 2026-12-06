using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class OpeningView
    {
        internal const int ProjectLogoMap = 0x15c;
        private const int NoticeLine = 0x1f9;
        private readonly VisualElement _curtain, _notice, _autosave;
        private readonly Label _noticeText;
        private bool _finished, _revealed, _passedLogo;
        private double _noticeSince = -1, _nextNotice, _nextStart;

        internal OpeningView(VisualElement root)
        {
            _curtain = new VisualElement { name = "opening", pickingMode = PickingMode.Ignore };
            _curtain.AddToClassList("ui-dimmer");
            _curtain.style.backgroundColor = Color.black;
            root.Add(UiOrder.MarkFront(_curtain));
            _notice = Ui.Panel(_curtain, "opening-notice", 560); Ui.Center(_notice); _notice.style.top = Length.Percent(42);
            _noticeText = Ui.Label(_notice, "ui-copy");
            _autosave = Ui.Panel(Ui.Safe(root), "autosave"); // lane B11
            _autosave.style.right = 32; _autosave.style.bottom = 28;
            Ui.Label(_autosave, "ui-copy", "Autosaving…");
            Ui.Show(_curtain, Paths.Game != null && !GameSettings.Flag("no-game"));
            Ui.Show(_notice, false); Ui.Show(_autosave, false);
        }

        internal void Tick(GameHost host, FfxGame game, FlashScreens flash, double now)
        {
            Ui.Show(_autosave, now < flash.AutosaveUntil);
            if (_revealed) return;
            var s = host.View.Current;
            if (s?.World.Map == ProjectLogoMap)
            {
                _passedLogo = true;
                if (!host.BootsToDevSave && !host.StartupPackPending && now >= _nextStart)
                {
                    // memochek owns the transition. Use its normal Start path, not a map jump.
                    host.TapUpdates(0x30, 3);
                    _nextStart = now + 0.6;
                }
            }
            if (s != null && (_passedLogo || s.World.Map != 0x17)
                && s.World.Map != ProjectLogoMap && s.World.Level.Length > 0
                && s.World.Level != "/map/titl/titl02/" && StateView3D.Instance?.MapLevel == s.World.Level)
            {
                _revealed = true;
                Ui.Show(_curtain, false);
                return;
            }
            UiOrder.Forward(_curtain); // (lane B123: only when something came after it; never every frame)
            Ui.Show(_curtain, true);
            if (!host.NativeOpening || _finished) return;
            var state = game.OpeningState();
            if (state.Ended || state.FinishSent) { _finished = true; Ui.Show(_notice, false); return; }
            if (!state.Waiting) return;
            if (_noticeSince < 0 && now >= _nextNotice)
            {
                _nextNotice = now + 0.1;
                string text = game.FlashLines(NoticeLine, "us");
                if (!string.IsNullOrWhiteSpace(text))
                {
                    Ui.Text(_noticeText, text);
                    Ui.Show(_notice, true);
                    _noticeSince = now;
                    Debug.Log("ffx: opening: autosave notice shown");
                }
            }
            if (_noticeSince >= 0 && now >= _noticeSince + 2.0)
            {
                game.OpeningFinish();
                _finished = true;
                Ui.Show(_notice, false);
                Debug.Log("ffx: opening: Finish asked");
            }
        }
    }
}
