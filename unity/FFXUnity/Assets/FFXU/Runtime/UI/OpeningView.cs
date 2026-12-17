using FFXU.Interop;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Runtime.UI
{
    internal sealed class OpeningView
    {
        internal const int ProjectLogoMap = 0x15c;
        internal const int LoopDemoMap = 0x15d;
        private const int NoticeLine = 0x1f9;
        private readonly VisualElement _curtain, _notice;
        private readonly AutosaveChocobo _autosave;
        private readonly Label _noticeText;
        private bool _finished, _revealed, _passedLogo;
        private double _noticeSince = -1, _nextNotice, _nextStart;

        private readonly bool _skipIntro;

        internal AutosaveChocobo Autosave => _autosave;
        internal VisualElement Curtain => _curtain;
        /// <summary>True while the start-up autosave notice (<c>OpeningScreen.swf</c>) is visible behind the curtain.</summary>
        internal bool NoticeShowing => !_revealed && !_finished && _noticeSince >= 0;
        /// <summary>True while <see cref="OpeningView"/> will auto-skip the project logo map (<c>0x15c</c>) on cold boot.
        /// Computed directly so pre-poll callers (<see cref="GameHost.Update"/>) never see a 1-frame stale value.</summary>
        internal bool WillAutoSkipLogo(GameHost host) =>
            !_revealed && host != null && ShouldAutoSkipLogo(host.BootsToDevSave, host.StartupPackPending, _skipIntro);

        internal OpeningView(VisualElement root)
        {
            _skipIntro = OptionsPanel.SkipIntro;
            _curtain = new VisualElement { name = "opening", pickingMode = PickingMode.Ignore };
            _curtain.AddToClassList("ui-dimmer");
            _curtain.style.backgroundColor = Color.black;
            root.Add(UiOrder.MarkFront(_curtain));
            _notice = Ui.Panel(_curtain, "opening-notice", 560); Ui.Center(_notice); _notice.style.top = Length.Percent(42);
            _noticeText = Ui.Label(_notice, "ui-copy");
            _autosave = new AutosaveChocobo(root); // lane B11 / B217
            Ui.Show(_curtain, Paths.Game != null && !GameSettings.Flag("no-game"));
            Ui.Show(_notice, false);
        }

        /// <summary>Lane B332: the logo's Start taps are FFXU's own input, sent seconds after launch with nobody at the
        /// window: while the view sends them it holds the host's auto-input, so they go in an unfocused window too.</summary>
        private readonly AutoInputHold _input = new("the opening's logo skip");
        internal void Dispose() { _input.Release(); _autosave.Dispose(); }
        /// <summary>
        /// Lane B332 review: a tick this view does not get (the PC menu is up: <c>Ui</c> keeps the view from ticking
        /// while <c>Pause.Blocking</c>) lets the logo skip's hold go: nothing would send the logo's Start until the menu
        /// closes. The view's next tick takes the hold again if the logo is still being skipped.
        /// </summary>
        internal void NotTicked() => _input.Release();

        /// <summary>Lane B235: whether the boot curtain should cover the window. The curtain lives on Ui's panel
        /// (sort order 10), above MovieView (5) and SkipFmvButton (7): while a movie is showing its picture or still
        /// (<see cref="Media.MovieView.Showing"/>), the curtain yields so a slow or loading room behind the movie never
        /// hides the movie or its still card behind solid black.</summary>
        internal static bool ShouldShowCurtain(bool revealed, bool movieShowing) => !revealed && !movieShowing;

        /// <summary>Lane B323: whether <see cref="OpeningView"/> should auto-skip the project logo map (<c>0x15c</c>)
        /// via Start on cold boot. Only when Skip intro is active (saved setting, <c>--skip-intro=on</c>,
        /// <c>--skip-opening</c>, or automated runs) and neither a devsave nor a startup loadpack owns boot.</summary>
        internal static bool ShouldAutoSkipLogo(bool bootsToDevSave, bool startupPackPending, bool skipIntro) =>
            !bootsToDevSave && !startupPackPending && skipIntro;
        /// <summary>Lane B332: the view sends Start while the project logo is up and being skipped, and only then holds the
        /// host's auto-input (the window's focus is not an input to this rule).</summary>
        internal static bool HoldsInputForLogo(bool onProjectLogo, bool autoSkipLogo) => onProjectLogo && autoSkipLogo;

        /// <summary>Lane B323: whether the boot curtain may lift for the loaded room. When the logo is auto-skipped
        /// (or a devsave / loadpack boots directly), <c>0x15c</c> (<c>/map/titl/titl02/</c>) stays covered so it never
        /// flashes; otherwise it reveals cleanly so the player sees the logo and opening sequence.</summary>
        internal static bool ShouldRevealMap(bool passedLogo, int map, string level, string loadedLevel, bool hideLogoMap)
        {
            if (level.Length == 0 || loadedLevel != level) return false;
            if (!passedLogo && map == 0x17) return false;
            if (hideLogoMap && (map == ProjectLogoMap || level == "/map/titl/titl02/")) return false;
            return true;
        }

        /// <summary>Lane B323: finishes the start-up autosave notice early when the player presses Start.</summary>
        internal bool SkipNotice(FfxGame game)
        {
            if (game == null || !NoticeShowing) return false;
            game.OpeningFinish();
            _finished = true;
            Ui.Show(_notice, false);
            Debug.Log("ffx: opening: Finish asked (skipped by player)");
            return true;
        }

        internal void Tick(GameHost host, FfxGame game, FlashScreens flash, double now)
        {
            _autosave.SetLevelForTest(host.View.Current?.World.Level);
            _autosave.Tick(now, flash.AutosaveUntil);
            if (_revealed) return;
            var s = host.View.Current;
            bool onProjectLogo = s?.World.Map == ProjectLogoMap;
            bool autoSkipLogo = ShouldAutoSkipLogo(host.BootsToDevSave, host.StartupPackPending, _skipIntro);
            // Lane B332: held while the logo is up and being skipped (until the map leaves it), let go by every later tick
            _input.Sync(host, HoldsInputForLogo(onProjectLogo, autoSkipLogo));
            if (onProjectLogo)
            {
                _passedLogo = true;
                if (autoSkipLogo && now >= _nextStart)
                {
                    // memochek owns the transition. Use its normal Start path, not a map jump.
                    host.TapUpdates(0x30, 3);
                    _nextStart = now + 0.6;
                }
            }
            bool hideLogoMap = _skipIntro || host.BootsToDevSave || host.StartupPackPending;
            if (s != null && ShouldRevealMap(_passedLogo, s.World.Map, s.World.Level, StateView3D.Instance?.MapLevel, hideLogoMap))
            {
                _input.Release(); // revealed: nothing more is sent
                _revealed = true;
                Ui.Show(_curtain, false);
                return;
            }
            if (!ShouldShowCurtain(_revealed, Media.MovieView.Instance is { Showing: true }))
            {
                Ui.Show(_curtain, false);
                return;
            }
            UiOrder.ForwardUnder(_curtain, IntroSkipHintView.LayerName); // (lane B123: never ping-pong with intro-skip-hint-safe)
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
