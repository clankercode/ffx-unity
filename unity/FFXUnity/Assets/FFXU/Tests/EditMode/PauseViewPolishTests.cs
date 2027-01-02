using FFXU.Api;
using FFXU.Runtime.UI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace FFXU.Tests
{
    /// <summary>
    /// Lane B418 (pause-menu-polish): the Quit page's "Quit to Start Screen" row, the game's own pause card (its title,
    /// Confirm on Resume) and its fade with the game's pause transition.
    /// </summary>
    public sealed class PauseViewPolishTests
    {
        private GameObject _host;
        private PauseView _view;

        private void Build(bool open = true)
        {
            PauseView.PauseGlassEnabled = false; // no look pass in EditMode
            _host = new GameObject("pause-polish-test");
            var ui = _host.AddComponent<Ui>();
            _view = new PauseView(new VisualElement(), ui);
            if (open) _view.OpenForTest();
        }

        [TearDown]
        public void TearDown()
        {
            _view?.Dispose(); _view = null;
            if (_host != null) Object.DestroyImmediate(_host);
            PauseView.PauseGlassEnabled = true;
        }

        private static Snapshot Field() => new Snapshot { World = new World { Map = 70, PlayerControl = true } };

        // ---- Quit to Start Screen ----

        [Test]
        public void QuitToStartScreenSitsBetweenKeepPlayingAndQuitToDesktop()
        {
            Assert.That(PauseView.QuitRows, Is.EqualTo(new[] { "Keep playing", "Quit to Start Screen", "Quit to desktop" }));
            Assert.That(PauseView.QuitRowsWithSave,
                Is.EqualTo(new[] { "Keep playing", "Quit to Start Screen", "Quit to desktop", "Quick save and quit" }));
            Assert.That(PauseView.QuitRows[PauseView.QuitTitleRow], Is.EqualTo("Quit to Start Screen"));
            Assert.That(PauseView.QuitRows[PauseView.QuitDesktopRow], Is.EqualTo("Quit to desktop"));
        }

        [Test]
        public void TheHomeQuitRowNamesThePageNotOneOfItsChoices()
        {
            // the Home row opens a page that also offers Quit to Start Screen: it is not "Quit to desktop"
            Assert.That(PauseView.HomeLabels[(int)PauseView.HomeRow.Quit], Is.EqualTo("Quit…"));
            Assert.That(PauseView.HomeLabels.Length, Is.EqualTo((int)PauseView.HomeRow.Quit + 1), "Quit stays last");
        }

        [Test]
        public void QuitToStartScreenIsRefusedDuringASaveOrLoadAndWhereTheGameRefusesALoad()
        {
            Assert.That(PauseView.TitleRefusalFor(false, 1, false), Is.Empty, "field");
            Assert.That(PauseView.TitleRefusalFor(false, 3, false), Is.Empty, "battle (left first, as a load is)");
            Assert.That(PauseView.TitleRefusalFor(false, 7, false), Is.Empty, "cutscene");
            Assert.That(PauseView.TitleRefusalFor(false, 5, false), Is.Empty, "a map change (waited out)");
            Assert.That(PauseView.TitleRefusalFor(true, 1, false), Is.EqualTo(PauseView.TitleBusy), "a save or load is writing");
            Assert.That(PauseView.TitleRefusalFor(false, 1, true), Is.EqualTo(PauseView.TitleHere), "at the title");
            foreach (int code in new[] { 8, 9, 10, 11, 0, 2 })
                Assert.That(PauseView.TitleRefusalFor(false, code, false), Is.Not.Empty, $"code {code}");
        }

        [Test]
        public void QuitToStartScreenWaitsForTheGamesOwnPauseToEnd()
        {
            // the game's jump to the title keeps g_PauseOn and the timers and sounds its pause stopped
            foreach (int code in new[] { 1, 3, 7 })
                Assert.That(PauseView.TitleRefusalFor(false, code, false, gamePaused: true),
                    Is.EqualTo(PauseView.TitleGamePaused), $"code {code}, the game paused");
            Assert.That(PauseView.TitleRefusalFor(true, 1, false, gamePaused: true), Is.EqualTo(PauseView.TitleBusy),
                "a write in progress is named first");
            Assert.That(PauseView.TitleRefusalFor(false, 1, true, gamePaused: true), Is.EqualTo(PauseView.TitleHere));
        }

        [Test]
        public void ARepeatQuitSaysTheFirstIsOnItsWayNotThatASaveIsWriting()
        {
            // a pending quit counts as busy in SaveController (Busy includes it): name it, not a save or load
            Assert.That(PauseView.TitleRefusalFor(true, 1, false, titleWaiting: true), Is.EqualTo(PauseView.TitleOnItsWay));
            Assert.That(PauseView.TitleRefusalFor(true, 3, false, gamePaused: true, titleWaiting: true),
                Is.EqualTo(PauseView.TitleOnItsWay), "before the pause and the place");
            Assert.That(PauseView.TitleRefusalFor(true, 1, false), Is.EqualTo(PauseView.TitleBusy), "a real save or load");
            Assert.That(PauseView.TitleBusy, Does.Not.Contain("written"), "a load waiting its moment is not written");
        }

        [Test]
        public void ASharedBattleCanBeLeftFromTheQuitPage()
        {
            Build();
            bool shared = true;
            int left = 0;
            _view.CanQuickSave = () => true;
            _view.QuickSaveAndQuit = () => { Assert.Fail("a save in a shared battle"); return false; };
            PauseView.SharedBattleRuns = () => shared;
            PauseView.LeaveSharedBattle = () => { left++; return shared; };
            try
            {
                _view.SelectHome(PauseView.HomeRow.Quit);
                _view.TickOpen(Field(), false);
                Assert.That(_view.RowCountForTest, Is.EqualTo(PauseView.QuitRowsShared.Length));
                Assert.That(PauseView.QuitRowsShared[PauseView.QuitAfterSaveRow], Is.EqualTo("Leave the shared battle"));
                _view.SelectRow(PauseView.QuitAfterSaveRow);
                Assert.That((left, _view.Screen), Is.EqualTo((1, "")), "left, and the menu is closed");
            }
            finally { PauseView.SharedBattleRuns = PauseView.LeaveSharedBattle = null; }
        }

        [Test]
        public void ARefusedTitleRowIsGreyedWithItsReasonAndTheCursorSkipsIt()
        {
            Build();
            string refusal = PauseView.TitleBusy;
            int asked = 0;
            _view.TitleRefusal = () => refusal;
            _view.QuitToTitle = () => { asked++; return true; };
            _view.SelectHome(PauseView.HomeRow.Quit);
            _view.TickOpen(Field(), false);
            Assert.That(_view.QuitRowEnabledForTest(PauseView.QuitTitleRow), Is.False);
            Assert.That(_view.NoteForTest, Is.EqualTo(PauseView.TitleBusy), "the reason is shown");
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            Assert.That(_view.Cursor, Is.EqualTo(PauseView.QuitDesktopRow), "Down skips the greyed row");
            _view.SelectRow(PauseView.QuitTitleRow);
            Assert.That(asked, Is.Zero, "a greyed row never goes");
            Assert.That(_view.Screen, Is.EqualTo("Quit"));

            refusal = ""; // the write ended
            _view.TickOpen(Field(), false);
            Assert.That(_view.QuitRowEnabledForTest(PauseView.QuitTitleRow), Is.True);
            Assert.That(_view.NoteForTest, Is.Empty);
        }

        [Test]
        public void ConfirmingQuitToStartScreenAsksForTheTitleAndClosesTheMenu()
        {
            Build();
            int asked = 0;
            _view.TitleRefusal = () => "";
            _view.QuitToTitle = () => { asked++; return true; };
            _view.SelectHome(PauseView.HomeRow.Quit);
            _view.TickOpen(Field(), false);
            _view.HandleOpenInput(new PauseView.MenuKeys { Down = true });
            Assert.That(_view.Cursor, Is.EqualTo(PauseView.QuitTitleRow));
            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
            Assert.That(asked, Is.EqualTo(1));
            Assert.That(_view.Blocking, Is.False, "the game runs again to leave a battle or a scene");
        }

        [Test]
        public void ATitleJumpThatCannotStartKeepsTheMenuWithANote()
        {
            Build();
            _view.TitleRefusal = () => "";
            _view.QuitToTitle = () => false;
            _view.SelectHome(PauseView.HomeRow.Quit);
            _view.TickOpen(Field(), false);
            _view.SelectRow(PauseView.QuitTitleRow);
            Assert.That(_view.Screen, Is.EqualTo("Quit"));
            _view.TickOpen(Field(), false);
            Assert.That(_view.NoteForTest, Is.Not.Empty);
        }

        [Test]
        public void KeepPlayingConfirmsByClosingTheMenu()
        {
            Build();
            int left = 0;
            _view.LeftQuit = () => left++;
            _view.SelectHome(PauseView.HomeRow.Quit);
            Assert.That(_view.Screen, Is.EqualTo("Quit"));
            Assert.That(_view.Cursor, Is.EqualTo(PauseView.QuitKeepRow));
            _view.HandleOpenInput(new PauseView.MenuKeys { Confirm = true });
            Assert.That(left, Is.EqualTo(1), "closing clears a quit that was to follow a save");
            Assert.That(_view.Blocking, Is.False, "Keep playing resumes, it does not step back to Home");
        }

        [Test]
        public void ARefusedQuickSaveAndQuitDoesNotLeaveAQuitArmed()
        {
            bool quit = true;
            Assert.That(Ui.ArmQuitAfterSave(started: false, alreadyWriting: false, ref quit), Is.False);
            Assert.That(quit, Is.False, "a refused start must not quit on a later quick save");

            quit = true;
            Assert.That(Ui.ArmQuitAfterSave(started: false, alreadyWriting: true, ref quit), Is.False);
            Assert.That(quit, Is.True, "a save already writing keeps the quit the player asked for");

            quit = false;
            Assert.That(Ui.ArmQuitAfterSave(started: true, alreadyWriting: false, ref quit), Is.True);
            Assert.That(quit, Is.True);
        }

        // ---- the pause card ----

        [Test]
        public void ThePauseCardSaysCutscenePausedOnlyInAnEvent()
        {
            Assert.That(PauseView.PauseTitle(playerControl: true, battle: false), Is.EqualTo("Paused"), "field (the owner's 2211)");
            Assert.That(PauseView.PauseTitle(playerControl: false, battle: true), Is.EqualTo("Paused"), "battle");
            Assert.That(PauseView.PauseTitle(playerControl: false, battle: false), Is.EqualTo("Cutscene paused"), "event");
        }

        [Test]
        public void TheShownCardTakesItsTitleFromTheGamesMode()
        {
            Build(open: false);
            _view.ApplyPauseCard(true, false, PauseCardFade.FullDepth, 1, 1, playerControl: true, battle: false);
            Assert.That(_view.CardTitle, Is.EqualTo("Paused"));
            _view.ApplyPauseCard(true, false, PauseCardFade.FullDepth, 1, 1, playerControl: false, battle: false);
            Assert.That(_view.CardTitle, Is.EqualTo("Cutscene paused"));
        }

        [Test]
        public void ConfirmOnTheCardResumesAsAClickDoesOnceTheGameIsFullyPaused()
        {
            Build(open: false);
            _view.ApplyPauseCard(true, false, 32, 1, 1.0 / 60, true, false);
            Assert.That(_view.ConfirmOnCardForTest(), Is.False, "still fading in: the game reads no Start yet");
            _view.ApplyPauseCard(true, false, PauseCardFade.FullDepth, 1, 1, true, false);
            Assert.That(_view.CardShown, Is.True);
            Assert.That(_view.ConfirmOnCardForTest(), Is.True);
            Assert.That(_view.CardResumes, Is.EqualTo(1));
            _view.ApplyPauseCard(false, false, 0, 1, 1, true, false);
            Assert.That(_view.ConfirmOnCardForTest(), Is.False, "no card, no Confirm");
        }

        // ---- the fade ----

        [Test]
        public void TheFadeLastsTheGamesSixteenUpdatesAtEverySpeed()
        {
            Assert.That(PauseCardFade.Updates, Is.EqualTo(16), "0x80 to 0x40 by 4 (ffx-rust pause_update)");
            Assert.That(PauseCardFade.Seconds(1), Is.EqualTo(16 / 30.0).Within(1e-9));
            Assert.That(PauseCardFade.Seconds(2), Is.EqualTo(8 / 30.0).Within(1e-9));
            Assert.That(PauseCardFade.Seconds(4), Is.EqualTo(4 / 30.0).Within(1e-9));
        }

        [Test]
        public void TheCardFollowsTheGamesDepthWithoutPopOrFlash([Values(1, 2, 4)] int speed)
        {
            // the game: 4 a step at 30 × speed updates a second; the screen: 60 fps
            var fade = new PauseCardFade();
            double updateDt = 1 / (30.0 * speed), frame = 1 / 60.0, t = 0, nextUpdate = updateDt;
            int depth = 0;
            float last = 0, maxStep = 0;
            int frames = 0;
            // in
            while (fade.Alpha < 1 && frames < 600)
            {
                t += frame; frames++;
                while (t >= nextUpdate && depth < 64) { depth += 4; nextUpdate += updateDt; }
                float a = fade.Tick(depth, true, speed, frame);
                maxStep = Mathf.Max(maxStep, a - last);
                Assert.That(a, Is.GreaterThanOrEqualTo(last), "never darker then lighter (no flash)");
                Assert.That(a, Is.LessThanOrEqualTo(depth / 64f + 1e-5f), "never ahead of the game");
                last = a;
            }
            double inSeconds = frames * frame;
            Assert.That(inSeconds, Is.EqualTo(PauseCardFade.Seconds(speed)).Within(2.5 * frame), "in over the game's own time");
            Assert.That(maxStep, Is.LessThan(0.5f), "no pop");
            Assert.That(fade.Settled, Is.True);
            // out: the game steps back up; the world stays paused until the fade is back
            frames = 0; t = 0; nextUpdate = updateDt;
            while (fade.Alpha > 0 && frames < 600)
            {
                t += frame; frames++;
                while (t >= nextUpdate && depth > 0) { depth -= 4; nextUpdate += updateDt; }
                float a = fade.Tick(depth, depth > 0, speed, frame);
                Assert.That(a, Is.LessThanOrEqualTo(last), "out without a flash back up");
                Assert.That(last - a, Is.LessThan(0.5f), "no pop on the way out");
                last = a;
            }
            Assert.That(frames * frame, Is.EqualTo(PauseCardFade.Seconds(speed)).Within(2.5 * frame), "out over the game's own time");
        }

        [Test]
        public void WithoutTheGamesDepthTheCardTimesTheSixteenUpdatesItself()
        {
            var fade = new PauseCardFade();
            int frames = 0;
            while (fade.Alpha < 1 && frames < 600) { fade.Tick(-1, true, 1, 1 / 60.0); frames++; }
            Assert.That(frames / 60.0, Is.EqualTo(PauseCardFade.Seconds(1)).Within(2 / 60.0));
            Assert.That(fade.Settled, Is.True);
        }

        [Test]
        public void TheLayerFadesWithTheCardAndIsWholeAgainForTheEscMenu()
        {
            Build(open: false);
            _view.ApplyPauseCard(true, false, 16, 1, 1, true, false);
            Assert.That(_view.LayerOpacity, Is.EqualTo(0.25f).Within(1e-4f), "a quarter of the way in");
            Assert.That(_view.CardShown, Is.True);
            _view.ApplyPauseCard(false, false, 0, 1, 1, true, false);
            Assert.That(_view.CardShown, Is.False);
            Assert.That(_view.LayerOpacity, Is.EqualTo(1f), "whole again for the next menu");
        }
    }
}
