using System;
using FFXU.Runtime;
using FFXU.Runtime.Allocation;
using FFXU.Runtime.UI;
using FFXU.Runtime.UI.Text;
using NUnit.Framework;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>Lane B323 (intro-skip-hint): phase rules, input classification, timing/fade, leak guard, looks, and 0 B/frame allocs.</summary>
    public sealed class IntroSkipHintTests
    {
        [TearDown]
        public void TearDown()
        {
            ButtonGlyphs.UseForTest(PromptDevice.Keyboard);
            GameInput.ResetBindings();
            FfxuKeys.Reset(UserSettings.Current);
        }

        [Test]
        public void DetectPhaseMatchesIntroMapsNoticeAndSkippableMoviesOnly()
        {
            Assert.That(IntroSkipRules.DetectPhase(
                startupNoticeShowing: true, autoSkippingLogo: false, movieActive: false, movieSkippable: false,
                map: 0, battle: false, mapChange: false, uiBlocked: false),
                Is.EqualTo(IntroSkipPhase.StartupNotice), "startup autosave notice is skippable");

            Assert.That(IntroSkipRules.DetectPhase(
                startupNoticeShowing: false, autoSkippingLogo: false, movieActive: false, movieSkippable: false,
                map: OpeningView.ProjectLogoMap, battle: false, mapChange: false, uiBlocked: false),
                Is.EqualTo(IntroSkipPhase.IntroMap), "map 0x15c (memochek) is skippable");

            Assert.That(IntroSkipRules.DetectPhase(
                startupNoticeShowing: false, autoSkippingLogo: false, movieActive: false, movieSkippable: false,
                map: OpeningView.LoopDemoMap, battle: false, mapChange: false, uiBlocked: false),
                Is.EqualTo(IntroSkipPhase.IntroMap), "map 0x15d (loopdemo) is skippable");

            // Never skippable on Title (0x17), New Game campfire (0x84 = 132), field (70), battle, mapChange, autoSkip, or UI blocked.
            Assert.That(IntroSkipRules.DetectPhase(false, false, false, false, PcMenuRouting.TitleMap, false, false, false),
                Is.EqualTo(IntroSkipPhase.None), "Title menu must never show skip hint");
            Assert.That(IntroSkipRules.DetectPhase(false, false, false, false, 0x84, false, false, false),
                Is.EqualTo(IntroSkipPhase.None), "New Game campfire znkd0600 (0x84) is not loopdemo");
            Assert.That(IntroSkipRules.DetectPhase(false, false, false, false, 70, false, false, false),
                Is.EqualTo(IntroSkipPhase.None), "field room is not intro");
            Assert.That(IntroSkipRules.DetectPhase(false, false, false, false, OpeningView.LoopDemoMap, battle: true, false, false),
                Is.EqualTo(IntroSkipPhase.None), "battle flag suppresses intro phase");
            Assert.That(IntroSkipRules.DetectPhase(false, false, false, false, OpeningView.LoopDemoMap, false, mapChange: true, false),
                Is.EqualTo(IntroSkipPhase.None), "pending map jump suppresses intro phase");
            Assert.That(IntroSkipRules.DetectPhase(false, autoSkippingLogo: true, false, false, OpeningView.ProjectLogoMap, false, false, false),
                Is.EqualTo(IntroSkipPhase.None), "auto-skipping logo with Skip intro ON shows no hint");
            Assert.That(IntroSkipRules.DetectPhase(false, false, false, false, OpeningView.LoopDemoMap, false, false, uiBlocked: true),
                Is.EqualTo(IntroSkipPhase.None), "blocking UI hides intro phase");

            // Movies take priority over intro maps; unskippable movies suppress hints rather than falling through.
            Assert.That(IntroSkipRules.DetectPhase(false, false, movieActive: true, movieSkippable: true, map: 371, false, false, false),
                Is.EqualTo(IntroSkipPhase.Movie), "skippable FMV (e.g. OPN_us) is Movie phase");
            Assert.That(IntroSkipRules.DetectPhase(false, false, movieActive: true, movieSkippable: false, map: OpeningView.LoopDemoMap, false, false, false),
                Is.EqualTo(IntroSkipPhase.None), "unskippable FMV must not fall through to IntroMap");
        }

        [Test]
        public void OpeningViewAutoSkipAndRevealRespectSkipIntroSetting()
        {
            Assert.That(OpeningView.ShouldAutoSkipLogo(bootsToDevSave: false, startupPackPending: false, skipIntro: false), Is.False,
                "normal launch with Skip intro OFF plays the logo and opening");
            Assert.That(OpeningView.ShouldAutoSkipLogo(bootsToDevSave: false, startupPackPending: false, skipIntro: true), Is.True,
                "Skip intro ON or automated run auto-skips memochek");
            Assert.That(OpeningView.ShouldAutoSkipLogo(bootsToDevSave: true, startupPackPending: false, skipIntro: true), Is.False,
                "devsave owns its boot");
            Assert.That(OpeningView.ShouldAutoSkipLogo(bootsToDevSave: false, startupPackPending: true, skipIntro: true), Is.False,
                "loadpack owns its own Start tap");

            Assert.That(OpeningView.ShouldRevealMap(passedLogo: true, OpeningView.ProjectLogoMap, "/map/titl/titl02/", "/map/titl/titl02/", hideLogoMap: true),
                Is.False, "auto-skipping keeps titl02 covered so it never flashes");
            Assert.That(OpeningView.ShouldRevealMap(passedLogo: true, OpeningView.ProjectLogoMap, "/map/titl/titl02/", "/map/titl/titl02/", hideLogoMap: false),
                Is.True, "Skip intro OFF lifts curtain once titl02 is loaded");
            Assert.That(OpeningView.ShouldRevealMap(passedLogo: false, 0x17, "/map/titl/titl00/", "/map/titl/titl00/", hideLogoMap: false),
                Is.False, "first test20 visit before memochek stays covered");
            Assert.That(OpeningView.ShouldRevealMap(passedLogo: true, OpeningView.LoopDemoMap, "/map/znkd/znkd06/", "/map/znkd/znkd06/", hideLogoMap: false),
                Is.True, "loopdemo reveals cleanly");
        }

        [Test]
        public void InputClassificationDistinguishesSkipNonSkipAndIgnoredControls()
        {
            const int defaultStart = IntroSkipRules.StartScan; // 0x30 (B)
            const int defaultStartPad = IntroSkipRules.StartPadBit; // 0x10

            // IntroMap keyboard
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.B, 0x30, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.Skip), "default Start key B skips IntroMap");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.StartupNotice, Key.B, 0x30, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.Skip), "default Start key B skips StartupNotice");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.Space, 0x39, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.NonSkip), "Space is non-skip during IntroMap");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.Enter, 0x1c, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.NonSkip), "Enter is non-skip during IntroMap");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.Escape, 0x01, defaultStart, Key.End, isWithheldFfxuKey: true, false),
                Is.EqualTo(IntroInputKind.Ignore), "withheld FFXU system keys (Esc, F7, F10, F11) are ignored");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.LeftShift, 0x2a, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.Ignore), "modifiers alone are ignored");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.RightArrow, 0xcd, defaultStart, Key.End, false, isSpeedChordArrow: true),
                Is.EqualTo(IntroInputKind.Ignore), "Ctrl+Shift+Arrow speed/skip chord is ignored");

            // Rebound Start key (e.g. Space = 0x39)
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.Space, 0x39, 0x39, Key.End, false, false),
                Is.EqualTo(IntroInputKind.Skip), "rebound Start key skips");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.IntroMap, Key.B, 0x30, 0x39, Key.End, false, false),
                Is.EqualTo(IntroInputKind.NonSkip), "old Start key becomes non-skip after rebind");

            // Movie keyboard
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.Movie, Key.End, 0xcf, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.Skip), "End (SkipMovie) skips Movie");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.Movie, Key.B, 0x30, defaultStart, Key.End, false, false),
                Is.EqualTo(IntroInputKind.NonSkip), "B does not skip Movie on keyboard");
            Assert.That(IntroSkipRules.ClassifyKey(IntroSkipPhase.Movie, Key.K, 0x25, defaultStart, Key.K, false, false),
                Is.EqualTo(IntroInputKind.Skip), "rebound SkipMovie key skips Movie");

            // Gamepad
            Assert.That(IntroSkipRules.ClassifyPadButton(IntroSkipPhase.IntroMap, 0x10, defaultStartPad, opensPcMenu: false),
                Is.EqualTo(IntroInputKind.Skip), "Start skips on pad");
            Assert.That(IntroSkipRules.ClassifyPadButton(IntroSkipPhase.Movie, 0x10, defaultStartPad, opensPcMenu: false),
                Is.EqualTo(IntroInputKind.Skip), "Start skips Movie on pad");
            Assert.That(IntroSkipRules.ClassifyPadButton(IntroSkipPhase.IntroMap, 0x1000, defaultStartPad, opensPcMenu: false),
                Is.EqualTo(IntroInputKind.NonSkip), "South (A/Cross) shows hint on pad");
            Assert.That(IntroSkipRules.ClassifyPadButton(IntroSkipPhase.IntroMap, 0x20, defaultStartPad, opensPcMenu: true),
                Is.EqualTo(IntroInputKind.Ignore), "Select/View opening PC menu is ignored");

            // Mouse
            Assert.That(IntroSkipRules.ClassifyMouseClick(IntroSkipPhase.IntroMap, overSkipFmvButton: false),
                Is.EqualTo(IntroInputKind.NonSkip), "mouse click during IntroMap shows hint");
            Assert.That(IntroSkipRules.ClassifyMouseClick(IntroSkipPhase.Movie, overSkipFmvButton: false),
                Is.EqualTo(IntroInputKind.NonSkip), "mouse click outside Skip FMV shows hint");
            Assert.That(IntroSkipRules.ClassifyMouseClick(IntroSkipPhase.Movie, overSkipFmvButton: true),
                Is.EqualTo(IntroInputKind.Ignore), "click on Skip FMV button is left to SkipFmvButton");
            Assert.That(IntroSkipRules.ClassifyMouseClick(IntroSkipPhase.None, overSkipFmvButton: false),
                Is.EqualTo(IntroInputKind.Ignore), "mouse click outside skippable phase is ignored");
        }

        [Test]
        public void SkipBadgeLabelFollowsDeviceAndRebinds()
        {
            var prefs = new UserSettings();
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.IntroMap, PromptDevice.Keyboard, Key.End), Is.EqualTo("B"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.StartupNotice, PromptDevice.Keyboard, Key.End), Is.EqualTo("B"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.IntroMap, PromptDevice.Xbox, Key.End), Is.EqualTo("Menu"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.IntroMap, PromptDevice.PlayStation, Key.End), Is.EqualTo("Options"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.Movie, PromptDevice.Keyboard, Key.End), Is.EqualTo("End"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.Movie, PromptDevice.Xbox, Key.End), Is.EqualTo("Menu"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.Movie, PromptDevice.PlayStation, Key.End), Is.EqualTo("Options"));

            // Rebind Start on keyboard to Space (0x39) and on pad to East (0x2000).
            GameInput.Bind(prefs, IntroSkipRules.StartScan, 0x39, false);
            GameInput.Bind(prefs, IntroSkipRules.StartPadBit, 0x2000, true);
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.IntroMap, PromptDevice.Keyboard, Key.End), Is.EqualTo("Space"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.IntroMap, PromptDevice.Xbox, Key.End), Is.EqualTo("B"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.IntroMap, PromptDevice.PlayStation, Key.End), Is.EqualTo("○"));

            // Rebound SkipMovie key on keyboard.
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.Movie, PromptDevice.Keyboard, Key.K), Is.EqualTo("K"));
            Assert.That(IntroSkipRules.SkipBadgeLabel(prefs, IntroSkipPhase.Movie, PromptDevice.Keyboard, Key.None), Is.EqualTo(""));
        }

        [Test]
        public void ControllerFadesInHoldsFadesOutRefreshesAndHidesOnPhaseExit()
        {
            var c = new IntroSkipHintController();

            // Hidden when no skippable phase is active; presses do nothing.
            c.NotifyNonSkip(1.0);
            Assert.That(c.Tick(1.0), Is.EqualTo(0f));
            Assert.That(c.Visible, Is.False);
            Assert.That(c.ShowCount, Is.EqualTo(0));

            // Enter IntroMap (0x15c): stays hidden until a non-skip press arrives.
            Assert.That(c.SyncPhase(IntroSkipPhase.IntroMap, OpeningView.ProjectLogoMap), Is.False);
            Assert.That(c.Tick(2.0), Is.EqualTo(0f));
            Assert.That(c.Visible, Is.False);

            // Non-skip press at t = 10.0 starts fade-in.
            const double t0 = 10.0;
            c.NotifyNonSkip(t0);
            Assert.That(c.ShowCount, Is.EqualTo(1));
            Assert.That(c.CurrentStage, Is.EqualTo(IntroSkipHintController.Stage.FadeIn));
            float aMid = c.Tick(t0 + IntroSkipHintController.FadeInSeconds * 0.5);
            Assert.That(aMid, Is.InRange(0.2f, 0.95f));
            Assert.That(c.Visible, Is.True);

            // Full opacity after FadeInSeconds.
            Assert.That(c.Tick(t0 + IntroSkipHintController.FadeInSeconds), Is.EqualTo(1f).Within(1e-4f));
            Assert.That(c.CurrentStage, Is.EqualTo(IntroSkipHintController.Stage.Hold));

            // Pressing again during Hold refreshes deadline without stacking.
            double tRefresh = t0 + 3.0;
            c.NotifyNonSkip(tRefresh);
            Assert.That(c.ShowCount, Is.EqualTo(1), "refreshing does not stack or recount as a new show");
            Assert.That(c.RefreshCount, Is.EqualTo(1));
            Assert.That(c.Tick(t0 + IntroSkipHintController.FadeInSeconds + IntroSkipHintController.HoldSeconds + 0.5),
                Is.EqualTo(1f).Within(1e-4f), "still held past original expiry after refresh");

            // Enters FadeOut after refreshed hold expires.
            double fadeStart = tRefresh + IntroSkipHintController.HoldSeconds;
            float aFade = c.Tick(fadeStart + IntroSkipHintController.FadeOutSeconds * 0.5);
            Assert.That(c.CurrentStage, Is.EqualTo(IntroSkipHintController.Stage.FadeOut));
            Assert.That(aFade, Is.InRange(0.05f, 0.6f));

            // Pressing during FadeOut smoothly ramps back up from current alpha without popping to 1.
            c.NotifyNonSkip(fadeStart + IntroSkipHintController.FadeOutSeconds * 0.5);
            Assert.That(c.CurrentStage, Is.EqualTo(IntroSkipHintController.Stage.FadeIn));
            float aRamp = c.Tick(fadeStart + IntroSkipHintController.FadeOutSeconds * 0.5 + 0.01);
            Assert.That(aRamp, Is.GreaterThanOrEqualTo(aFade).And.LessThan(0.95f));
            Assert.That(c.Tick(fadeStart + IntroSkipHintController.FadeOutSeconds * 0.5 + IntroSkipHintController.FadeInSeconds),
                Is.EqualTo(1f).Within(1e-4f));

            // Fades all the way back to hidden when left alone.
            double endAt = fadeStart + IntroSkipHintController.FadeOutSeconds * 0.5
                + IntroSkipHintController.FadeInSeconds + IntroSkipHintController.HoldSeconds + IntroSkipHintController.FadeOutSeconds + 0.05;
            Assert.That(c.Tick(endAt), Is.EqualTo(0f));
            Assert.That(c.Visible, Is.False);
            Assert.That(c.CurrentStage, Is.EqualTo(IntroSkipHintController.Stage.Hidden));

            // Leaving IntroMap into Title (None) hides immediately and reports leftSkippable = true for BlockHeldInput.
            c.NotifyNonSkip(endAt + 1.0);
            c.Tick(endAt + 1.5);
            Assert.That(c.Visible, Is.True);

            // Entering loopdemo (0x15d) from memochek (0x15c) while visible refreshes the hold timer.
            int refreshesBeforeMapSwitch = c.RefreshCount;
            Assert.That(c.SyncPhase(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, endAt + 4.0), Is.False);
            Assert.That(c.RefreshCount, Is.EqualTo(refreshesBeforeMapSwitch + 1), "0x15c -> 0x15d restarts hold while visible");
            Assert.That(c.Tick(endAt + 4.0 + IntroSkipHintController.HoldSeconds - 0.1), Is.EqualTo(1f).Within(1e-4f));

            bool left = c.SyncPhase(IntroSkipPhase.None, PcMenuRouting.TitleMap, endAt + 5.0);
            Assert.That(left, Is.True, "leaving skippable phase signals held-input barrier");
            Assert.That(c.Visible, Is.False, "hint never lingers into Title");
            Assert.That(c.Alpha, Is.EqualTo(0f));
        }

        [Test]
        public void ViewAppliesBothLooksRegistersFrontLayerAndAllocatesZeroBytesPerFrame()
        {
            Assert.That(UiOrder.FrontNames.Contains(IntroSkipHintView.LayerName), Is.True,
                "intro-skip-hint-safe must be registered in UiOrder.FrontNames");

            var root = new VisualElement();
            var view = new IntroSkipHintView(root);

            // Remastered look with keyboard on IntroMap.
            view.TickForTest(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, nonSkipPress: true, mouseFmvHint: false,
                PromptDevice.Keyboard, Key.End, classic: false, now: 10.0);
            view.TickForTest(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, nonSkipPress: false, mouseFmvHint: false,
                PromptDevice.Keyboard, Key.End, classic: false, now: 10.3);
            Assert.That(view.Visible, Is.True);
            Assert.That(view.BadgeText, Is.EqualTo("B"));
            Assert.That(view.SuffixLabelText, Is.EqualTo("to skip"));
            Assert.That(view.ClassicLook, Is.False);
            Assert.That(view.Box.ClassListContains("intro-skip-classic"), Is.False);

            // Switch to Classic look and PlayStation pad.
            view.TickForTest(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, nonSkipPress: false, mouseFmvHint: false,
                PromptDevice.PlayStation, Key.End, classic: true, now: 10.4);
            Assert.That(view.BadgeText, Is.EqualTo("Options"));
            Assert.That(view.ClassicLook, Is.True);
            Assert.That(view.Box.ClassListContains("intro-skip-classic"), Is.True);

            // Mouse click during FMV shows End + Skip FMV suffix.
            view.TickForTest(IntroSkipPhase.Movie, 371, nonSkipPress: true, mouseFmvHint: true,
                PromptDevice.Keyboard, Key.End, classic: false, now: 11.0);
            view.TickForTest(IntroSkipPhase.Movie, 371, nonSkipPress: false, mouseFmvHint: true,
                PromptDevice.Keyboard, Key.End, classic: false, now: 11.3);
            Assert.That(view.BadgeText, Is.EqualTo("End"));
            Assert.That(view.SuffixLabelText, Does.Contain("Skip FMV"));

            // Zero per-frame allocations during steady visible hold and steady hidden frames.
            if (AllocCounter.TotalBytes() < 0) Assert.Ignore(AllocCounter.NotMeasurable);
            view.TickForTest(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, nonSkipPress: true, mouseFmvHint: false,
                PromptDevice.Keyboard, Key.End, classic: false, now: 20.0);
            view.TickForTest(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, nonSkipPress: false, mouseFmvHint: false,
                PromptDevice.Keyboard, Key.End, classic: false, now: 20.5);

            long bestHold = long.MaxValue;
            for (int r = 0; r < 5; r++)
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 60; i++)
                    view.TickForTest(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap, nonSkipPress: false, mouseFmvHint: false,
                        PromptDevice.Keyboard, Key.End, classic: false, now: 20.6 + i * 0.016);
                bestHold = Math.Min(bestHold, AllocCounter.Since(before));
            }
            Assert.That(bestHold, Is.EqualTo(0L), "steady visible hold must allocate 0 B/frame");

            view.TickForTest(IntroSkipPhase.None, PcMenuRouting.TitleMap, nonSkipPress: false, mouseFmvHint: false,
                PromptDevice.Keyboard, Key.End, classic: false, now: 30.0);
            long bestHidden = long.MaxValue;
            for (int r = 0; r < 5; r++)
            {
                long before = AllocCounter.TotalBytes();
                for (int i = 0; i < 60; i++)
                    view.TickForTest(IntroSkipPhase.None, PcMenuRouting.TitleMap, nonSkipPress: false, mouseFmvHint: false,
                        PromptDevice.Keyboard, Key.End, classic: false, now: 30.1 + i * 0.016);
                bestHidden = Math.Min(bestHidden, AllocCounter.Since(before));
            }
            Assert.That(bestHidden, Is.EqualTo(0L), "steady hidden frames must allocate 0 B/frame");
        }

        [Test]
        public void CurtainAndSkipHintDoNotPingPongAndStayBelowBugReports()
        {
            var root = new VisualElement();
            var curtain = UiOrder.MarkFront(new VisualElement { name = "opening" });
            var menu = UiOrder.MarkFront(new VisualElement { name = "pause-layer" });
            var hint = UiOrder.MarkFront(new VisualElement { name = IntroSkipHintView.LayerName });
            root.Add(curtain);
            root.Add(menu);
            root.Add(hint);

            // Frame 1: curtain rises behind intro-skip-hint-safe; hint stays immediately after curtain.
            Assert.That(UiOrder.ForwardUnder(curtain, IntroSkipHintView.LayerName), Is.True);
            Assert.That(UiOrder.PlaceAfter(hint, curtain), Is.False, "hint is already immediately after curtain");
            Assert.That(root.IndexOf(curtain), Is.LessThan(root.IndexOf(hint)), "hint paints above boot curtain");

            // Frame 2..N: zero moves on either side (no BringToFront ping-pong).
            Assert.That(UiOrder.ForwardUnder(curtain, IntroSkipHintView.LayerName), Is.False);
            Assert.That(UiOrder.PlaceAfter(hint, curtain), Is.False);

            // When BugReports opens on top, PlaceAfter(hint, curtain) keeps hint under BugReports.
            var report = UiOrder.AddFront(root, new VisualElement { name = "pc-report-layer" });
            Assert.That(UiOrder.PlaceAfter(hint, curtain), Is.False);
            Assert.That(root.IndexOf(hint), Is.LessThan(root.IndexOf(report)), "hint never climbs over BugReports");
        }

        [Test]
        public void QueuedStartTapIsClearedImmediatelyOnPhaseExitAndNeverLeaksToTitle()
        {
            using var input = new GameInput();
            var controller = new IntroSkipHintController();

            // Enter IntroMap (0x15d) and queue a Start skip tap via TapUpdatesIfIdle.
            Assert.That(controller.SyncPhase(IntroSkipPhase.IntroMap, OpeningView.LoopDemoMap), Is.False);
            Assert.That(input.TapUpdatesIfIdle(IntroSkipRules.StartScan, 3, 10.0), Is.True);
            // Spamming Start again before the tap completes must not stack a second tap.
            Assert.That(input.TapUpdatesIfIdle(IntroSkipRules.StartScan, 3, 10.01), Is.False);

            // While still on IntroMap (update 100), Start is held down.
            Assert.That(input.StepPacedTap(IntroSkipRules.StartScan, 100, 10.02, focused: true, paused: false), Is.True);

            // Phase ends (MapChange or arrival at Title 0x17) before the 3-update hold expires (update 101):
            // SyncPhase signals phase exit, ClearTap drops the Start tap immediately so Title never sees Start.
            bool left = controller.SyncPhase(IntroSkipPhase.None, PcMenuRouting.TitleMap);
            Assert.That(left, Is.True);
            input.ClearTap(IntroSkipRules.StartScan);

            for (long u = 101; u <= 110; u++)
            {
                Assert.That(input.StepPacedTap(IntroSkipRules.StartScan, u, 10.02 + (u - 100) * 0.03, focused: true, paused: false),
                    Is.False, $"cleared Start tap must never leak into Title at update {u}");
            }
        }
    }
}
