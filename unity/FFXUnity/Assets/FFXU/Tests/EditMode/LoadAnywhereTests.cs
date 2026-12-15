using FFXU.Runtime.Saves;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>Lane B148 (load anywhere): the route a load takes from each place, its wait, its prompt and its cover.</summary>
    public sealed class LoadAnywhereTests
    {
        [TestCase(1, (int)LoadStep.Load, TestName = "Anywhere: free control or the title loads now")]
        [TestCase(7, (int)LoadStep.Load, TestName = "Anywhere: a cutscene, dialogue, movie or menu loads now")]
        [TestCase(3, (int)LoadStep.LeaveBattle, TestName = "Anywhere: a battle is left first")]
        [TestCase(5, (int)LoadStep.Wait, TestName = "Anywhere: a map change is waited out")]
        [TestCase(6, (int)LoadStep.Wait, TestName = "Anywhere: the title on its way in is waited out")]
        [TestCase(8, (int)LoadStep.Refuse, TestName = "Anywhere: the game's save screen refuses")]
        [TestCase(9, (int)LoadStep.Refuse, TestName = "Anywhere: name entry refuses")]
        [TestCase(10, (int)LoadStep.Refuse, TestName = "Anywhere: a blitzball match refuses")]
        [TestCase(11, (int)LoadStep.Refuse, TestName = "Anywhere: a battle's game over refuses")]
        [TestCase(2, (int)LoadStep.Refuse, TestName = "Anywhere: no event yet refuses")]
        [TestCase(0, (int)LoadStep.Refuse, TestName = "Anywhere: before the game answers refuses")]
        public void EveryPlaceHasARoute(int code, int step) => Assert.That((int)LoadRoute.Step(code), Is.EqualTo(step));

        [Test]
        public void ThePromptSaysWhatTheLoadLeaves()
        {
            Assert.That(LoadRoute.Leaves(1, false, false), Is.Empty, "free control: nothing left");
            Assert.That(LoadRoute.Leaves(3, false, false), Is.EqualTo("this battle"));
            Assert.That(LoadRoute.Leaves(7, false, false), Is.EqualTo("this cutscene"));
            Assert.That(LoadRoute.Leaves(7, true, true), Is.EqualTo("this movie"), "a movie before a menu");
            Assert.That(LoadRoute.Leaves(7, false, true), Is.EqualTo("this menu"));
            Assert.That(LoadRoute.Leaves(5, false, false), Is.EqualTo("this scene"));
            Assert.That(SaveRules.LoadPrompt("Save 2", true, true, LoadRoute.Leaves(7, false, false)),
                Is.EqualTo("Load Save 2? Leaves this cutscene; progress since your last save is lost."),
                "no quick save is promised where none can be made");
            Assert.That(SaveRules.LoadPrompt("Save 2", true, true, LoadRoute.Leaves(1, false, false)),
                Is.EqualTo("Load Save 2? Your current progress is kept as a quick save first."));
        }

        [Test]
        public void ALoadInFreeControlFiresAtOnce()
        {
            var w = new LoadWait();
            Assert.That(w.Tick(1, 0), Is.EqualTo(LoadWait.Act.Fire));
            Assert.That(new LoadWait().Tick(7, 0), Is.EqualTo(LoadWait.Act.Fire), "a cutscene: the load takes control");
        }

        [Test]
        public void ABattleIsLeftOnceThenTheLoadWaitsForTheFieldToSettle()
        {
            var w = new LoadWait();
            Assert.That(w.Tick(3, 0), Is.EqualTo(LoadWait.Act.Leave));
            Assert.That(w.Left, Is.True);
            Assert.That(w.Tick(3, 0.1), Is.EqualTo(LoadWait.Act.None), "asked once a while");
            Assert.That(w.Tick(3, LoadWait.LeaveAgainSeconds), Is.EqualTo(LoadWait.Act.Leave), "a battle still opening is asked again");
            Assert.That(w.Tick(3, LoadWait.LeaveAgainSeconds + 0.1), Is.EqualTo(LoadWait.Act.None));
            Assert.That(w.Tick(2, 0.5), Is.EqualTo(LoadWait.Act.None), "between the battle and the field: no event yet");
            Assert.That(w.Tick(5, 0.8), Is.EqualTo(LoadWait.Act.None), "the field's map jump");
            Assert.That(w.Tick(7, 1.0), Is.EqualTo(LoadWait.Act.None), "allowed, settling");
            Assert.That(w.Tick(5, 1.1), Is.EqualTo(LoadWait.Act.None), "not allowed again: the settle starts over");
            Assert.That(w.Tick(1, 1.2), Is.EqualTo(LoadWait.Act.None));
            Assert.That(w.Tick(1, 1.2 + LoadWait.SettleSeconds), Is.EqualTo(LoadWait.Act.Fire));
        }

        [Test]
        public void AMapChangeIsWaitedOut()
        {
            var w = new LoadWait();
            Assert.That(w.Tick(5, 0), Is.EqualTo(LoadWait.Act.None));
            Assert.That(w.Tick(6, 1), Is.EqualTo(LoadWait.Act.None));
            Assert.That(w.Tick(1, 2), Is.EqualTo(LoadWait.Act.Fire), "no battle was left: no settle");
        }

        [Test]
        public void AMovieIsSkippedUntilItClosesThenTheLoadSettles()
        {
            var w = new LoadWait();
            Assert.That(w.Tick(7, 0, moviePlaying: true), Is.EqualTo(LoadWait.Act.SkipMovie), "a load under a movie leaves its player running");
            Assert.That(w.Tick(7, 0.1, moviePlaying: true), Is.EqualTo(LoadWait.Act.SkipMovie), "asked until the game takes it");
            Assert.That(w.Tick(7, 0.5, moviePlaying: false), Is.EqualTo(LoadWait.Act.None), "closed: the scene settles first");
            Assert.That(w.Tick(7, 0.5 + LoadWait.SettleSeconds, moviePlaying: false), Is.EqualTo(LoadWait.Act.Fire));
            var stuck = new LoadWait();
            stuck.Tick(7, 0, moviePlaying: true);
            Assert.That(stuck.Tick(7, LoadWait.LimitSeconds + 1, moviePlaying: true), Is.EqualTo(LoadWait.Act.Fail));
            Assert.That(stuck.Reason, Is.EqualTo("The movie did not end, so nothing was loaded."));
        }

        [Test]
        public void TheGamesMenuIsClosedThenTheLoadSettles()
        {
            var w = new LoadWait();
            Assert.That(w.Tick(7, 0, menuOpen: true), Is.EqualTo(LoadWait.Act.CloseMenu), "its map jump would wait behind the menu");
            Assert.That(w.Tick(7, 0.6, menuOpen: true), Is.EqualTo(LoadWait.Act.CloseMenu), "a level at a time");
            Assert.That(w.Tick(1, 1.0), Is.EqualTo(LoadWait.Act.None), "closed: settling");
            Assert.That(w.Tick(1, 1.0 + LoadWait.SettleSeconds), Is.EqualTo(LoadWait.Act.Fire));
            var stuck = new LoadWait();
            stuck.Tick(7, 0, menuOpen: true);
            Assert.That(stuck.Tick(7, LoadWait.LimitSeconds + 1, menuOpen: true), Is.EqualTo(LoadWait.Act.Fail));
            Assert.That(stuck.Reason, Is.EqualTo("The game's menu did not close, so nothing was loaded."));
        }

        [Test]
        public void TheResultsGoOnWithConfirmOtherMenusBackOutWithCancel()
        {
            Assert.That(LoadRoute.CloseKey(LoadRoute.ResultsMask), Is.EqualTo(LoadRoute.ConfirmScan), "a battle left as an escape can still show its results");
            Assert.That(LoadRoute.CloseKey(1u), Is.EqualTo(LoadRoute.CancelScan), "the Triangle menu");
            Assert.That(LoadRoute.CloseKey(1u << 0xd), Is.EqualTo(LoadRoute.CancelScan), "a shop");
        }

        [Test]
        public void UnsafePlacesAndLongWaitsGiveUpWithTheReason()
        {
            var w = new LoadWait();
            Assert.That(w.Tick(8, 0), Is.EqualTo(LoadWait.Act.Fail));
            Assert.That(w.Reason, Is.EqualTo("Loading is off here: not while the game's save screen is open."));
            var ne = new LoadWait();
            Assert.That(ne.Tick(9, 0), Is.EqualTo(LoadWait.Act.Fail));
            Assert.That(ne.Reason, Is.EqualTo("Loading is off here: not during name entry."));
            var bz = new LoadWait();
            Assert.That(bz.Tick(10, 0), Is.EqualTo(LoadWait.Act.Fail));
            Assert.That(bz.Reason, Is.EqualTo("Loading is off here: not during a blitzball match."));
            var go = new LoadWait();
            Assert.That(go.Tick(11, 0), Is.EqualTo(LoadWait.Act.Fail));
            Assert.That(go.Reason, Is.EqualTo("Loading is off here: not during game over."));
            var left = new LoadWait();
            left.Tick(3, 0);
            Assert.That(left.Tick(3, LoadWait.LimitSeconds + 1), Is.EqualTo(LoadWait.Act.Fail), "even its forced end refused");
            Assert.That(left.Reason, Is.EqualTo("The battle did not end, so nothing was loaded."));
            // Once a battle has been left and the field is loadable, timeout still fires rather than leaving the battle skipped
            var leftEnded = new LoadWait();
            leftEnded.Tick(3, 0);
            Assert.That(leftEnded.Tick(8, 1), Is.EqualTo(LoadWait.Act.CloseSaveScreen), "post-battle save screen is closed");
            Assert.That(leftEnded.Tick(7, LoadWait.LimitSeconds + 1, menuOpen: true), Is.EqualTo(LoadWait.Act.Fire));
            Assert.That(LoadRoute.ValidDevSave(0), Is.False);
            Assert.That(LoadRoute.ValidDevSave(1), Is.True);
            Assert.That(LoadRoute.ValidDevSave(110), Is.True);
            Assert.That(LoadRoute.ValidDevSave(111), Is.False);
            Assert.That(LoadRoute.IsTransientLoadError(5, "Not while the map is changing."), Is.True);
            Assert.That(LoadRoute.IsTransientLoadError(3, "Not in battle: leave the battle first."), Is.True);
            Assert.That(LoadRoute.IsTransientLoadError(1, "Save CRC does not match."), Is.False);
            var stuck = new LoadWait();
            stuck.Tick(5, 0);
            Assert.That(stuck.Tick(5, LoadWait.LimitSeconds + 1), Is.EqualTo(LoadWait.Act.Fail));
        }

        [Test]
        public void ABattleThatStaysBusyIsEndedAfterTheBoundNotAbandoned()
        {
            // lane B434: the owner's Evrae summon held the battle busy; the load failed after 30 s
            var w = new LoadWait();
            Assert.That(w.Tick(3, 0), Is.EqualTo(LoadWait.Act.Leave));
            for (double t = 0.1; t < LoadWait.ForceEndSeconds; t += 0.1)
            {
                var act = w.Tick(3, t);
                Assert.That(act == LoadWait.Act.Leave || act == LoadWait.Act.None, Is.True, $"{t:0.0} s: a busy battle is asked to leave, not {act}");
            }
            Assert.That(w.Tick(3, LoadWait.ForceEndSeconds + 0.05), Is.EqualTo(LoadWait.Act.ForceEnd), "past the bound: ended");
            Assert.That(w.Tick(3, LoadWait.ForceEndSeconds + 0.1), Is.EqualTo(LoadWait.Act.None), "asked once a while");
            Assert.That(w.Tick(3, LoadWait.ForceEndSeconds + 0.05 + LoadWait.LeaveAgainSeconds), Is.EqualTo(LoadWait.Act.ForceEnd),
                "asked again while the game's soft-reset gates refuse it");
            Assert.That(w.Tick(2, LoadWait.ForceEndSeconds + 1), Is.EqualTo(LoadWait.Act.None), "freed: back to the field");
            Assert.That(w.Tick(1, LoadWait.ForceEndSeconds + 2), Is.EqualTo(LoadWait.Act.None), "settling");
            Assert.That(w.Tick(1, LoadWait.ForceEndSeconds + 2 + LoadWait.SettleSeconds + 0.01), Is.EqualTo(LoadWait.Act.Fire), "the load goes on");
            // the bound counts from the first leave, not from the press (a load that waited out a map change first)
            var late = new LoadWait();
            late.Tick(5, 0);
            Assert.That(late.Tick(3, 10), Is.EqualTo(LoadWait.Act.Leave));
            Assert.That(late.Tick(3, 10 + LoadWait.ForceEndSeconds - 0.1), Is.Not.EqualTo(LoadWait.Act.ForceEnd));
            Assert.That(late.Tick(3, 10 + LoadWait.ForceEndSeconds + 0.05), Is.EqualTo(LoadWait.Act.ForceEnd));
            // a battle that ends as asked is never forced
            var ends = new LoadWait();
            ends.Tick(3, 0);
            Assert.That(ends.Tick(2, 0.5), Is.EqualTo(LoadWait.Act.None));
            Assert.That(ends.Tick(5, LoadWait.ForceEndSeconds + 1), Is.EqualTo(LoadWait.Act.None));
        }

        [Test]
        public void CancelNeverStrandsThePlayerPastABattleItsLeaveEnded()
        {
            // lane B434 review: Cancel after the leave took (the escape or END_KIND 5 under way) dropped the load and
            // left the player in the field past a battle it had ended (a no-escape battle skipped)
            var before = new LoadWait();
            before.Tick(5, 0);
            Assert.That(before.AskCancel(0.5), Is.EqualTo(LoadWait.CancelAnswer.Drop), "nothing asked of the battle yet: dropped at once");

            var ending = new LoadWait();
            Assert.That(ending.Tick(3, 0), Is.EqualTo(LoadWait.Act.Leave));
            ending.Tick(3, 0.2, battleActive: false); // the escape took: STATUS 2
            Assert.That(ending.CanCancel, Is.False, "the battle is ending: Cancel can no longer stay in it");
            Assert.That(ending.AskCancel(1.5), Is.EqualTo(LoadWait.CancelAnswer.Refused));
            Assert.That(ending.Tick(1, 2), Is.EqualTo(LoadWait.Act.None), "the load goes on");
            Assert.That(ending.Tick(1, 2 + LoadWait.SettleSeconds + 0.01), Is.EqualTo(LoadWait.Act.Fire));

            // a leave may still be on its way to the boundary: Cancel asks nothing more and waits it out
            var racing = new LoadWait();
            racing.Tick(3, 0);
            racing.Tick(3, 1.2);
            Assert.That(racing.CanCancel, Is.True);
            Assert.That(racing.AskCancel(1.5), Is.EqualTo(LoadWait.CancelAnswer.Pending));
            Assert.That(racing.Tick(3, 1.6), Is.EqualTo(LoadWait.Act.None), "no new leave while Cancel waits");
            racing.Tick(3, 1.7, battleActive: false); // the leave asked at 0 s landed after all
            Assert.That(racing.Tick(2, 1.8), Is.Not.EqualTo(LoadWait.Act.Cancelled), "too late to stay: the load goes on");
            Assert.That(racing.CancelRefused, Is.True);

            // still the same running battle after the wait: dropped, the battle as it was
            var stays = new LoadWait();
            stays.Tick(3, 0);
            Assert.That(stays.AskCancel(LoadWait.ForceEndSeconds + 1), Is.EqualTo(LoadWait.CancelAnswer.Pending));
            Assert.That(stays.Tick(3, LoadWait.ForceEndSeconds + 1.1), Is.EqualTo(LoadWait.Act.None), "no forced end while Cancel waits");
            Assert.That(stays.Tick(3, LoadWait.ForceEndSeconds + 1 + LoadWait.CancelSettleSeconds), Is.EqualTo(LoadWait.Act.Cancelled));

            Assert.That(LoadWait.ScreenTitle("The battle is ending…", canCancel: false), Is.EqualTo("The battle is ending…"));
        }

        [Test]
        public void TheLoadingScreenSaysWhatTheLoadWaitsOn()
        {
            var w = new LoadWait();
            w.Tick(3, 0);
            Assert.That(w.Note, Is.Empty, "a quick leave says nothing");
            w.Tick(3, LoadWait.NoteSeconds + 0.1);
            Assert.That(w.Note, Is.EqualTo("Waiting for the battle to end…"));
            w.Tick(3, LoadWait.ForceEndSeconds + 0.1);
            Assert.That(w.Note, Is.EqualTo("The battle is stuck: ending it…"));
            w.Tick(5, LoadWait.ForceEndSeconds + 1);
            Assert.That(w.Note, Is.EqualTo("Waiting for the map change…"));
            var m = new LoadWait();
            m.Tick(7, 0, moviePlaying: true);
            m.Tick(7, LoadWait.NoteSeconds + 0.1, moviePlaying: true);
            Assert.That(m.Note, Is.EqualTo("Waiting for the movie to close…"));
            var menu = new LoadWait();
            menu.Tick(7, 0, menuOpen: true);
            menu.Tick(7, LoadWait.NoteSeconds + 0.1, menuOpen: true);
            Assert.That(menu.Note, Is.EqualTo("Waiting for the game's menu to close…"));
            Assert.That(LoadWait.ScreenTitle(""), Is.EqualTo("Preparing the next area…"));
            Assert.That(LoadWait.ScreenTitle("Waiting for the battle to end…"), Is.EqualTo("Waiting for the battle to end…  Cancel: stay here"));
        }

        [Test]
        public void TheCoverHoldsFromThePressToTheLoadedRoom()
        {
            var c = new LoadCoverRule();
            Assert.That(c.Holding(0, "/map/a", "/map/a", false, false, 10), Is.False, "nothing asked");
            c.Begin(0);
            Assert.That(c.DuckAudio, Is.False, "a normal title/field load never ducks sound");
            Assert.That(c.Holding(1, "/map/a", "/map/a", false, false, 20), Is.True, "the press: the file is read");
            Assert.That(c.Holding(5, "/btlmap/x", "/btlmap/x", false, false, 30), Is.True, "waiting");
            c.Queued(6);
            Assert.That(c.Immediate, Is.True, "once queued, cover shows immediately with no old-room flash");
            Assert.That(c.DuckAudio, Is.False, "snapping the visual cover on Queued must not duck sound on a normal load");
            Assert.That(c.Holding(6, "/map/a", "/map/a", false, false, 40), Is.True, "the game took the load: nothing moved yet");
            Assert.That(c.Holding(7, "/map/b", "/map/a", true, false, 0), Is.True, "the jump");
            Assert.That(c.Holding(8, "/map/b", "/map/b", false, true, 3), Is.True, "B95's room hold holds the game");
            Assert.That(c.Holding(9, "/map/b", "/map/b", false, false, 6), Is.False, "the loaded room is shown");
            Assert.That(c.Active || c.Immediate || c.DuckAudio, Is.False);
        }

        [Test]
        public void LeavingABattleOrSceneDucksOnlyUntilTheLoadedRoomMapJumpBegins()
        {
            var c = new LoadCoverRule();
            c.Begin(0);
            Assert.That(c.DuckAudio, Is.False);
            c.Leaving();
            Assert.That(c.Immediate && c.DuckAudio, Is.True, "SaveController.Load Begin()+Leaving() ducks the abandoned scene's audio");
            Assert.That(c.Holding(1, "/btlmap/x", "/btlmap/x", false, false, 30), Is.True);
            Assert.That(c.DuckAudio, Is.True);
            c.Queued(2);
            Assert.That(c.Holding(2, "/map/a", "/map/a", false, false, 40), Is.True);
            Assert.That(c.DuckAudio, Is.True, "still before the loaded room's map change starts");
            Assert.That(c.Holding(3, "/map/b", "/map/a", true, false, 0), Is.True);
            Assert.That(c.DuckAudio, Is.False, "once the loaded room begins loading, its audio plays on");
            Assert.That(c.Holding(4, "/map/b", "/map/b", false, true, 3), Is.True);
            Assert.That(c.DuckAudio, Is.False, "room-load hold keeps loaded room audio playing");
            Assert.That(c.Holding(5, "/map/b", "/map/b", false, false, 6), Is.False);
            Assert.That(c.Active || c.Immediate || c.DuckAudio, Is.False);

            // Leaving a battle/scene into the same room (no mapChange): unducks when the loaded event starts.
            c.Begin(10, immediate: true);
            c.Queued(11);
            Assert.That(c.Holding(11, "/map/a", "/map/a", false, false, 500), Is.True);
            Assert.That(c.DuckAudio, Is.True);
            Assert.That(c.Holding(12, "/map/a", "/map/a", false, false, 2), Is.False);
            Assert.That(c.Active || c.Immediate || c.DuckAudio, Is.False);
        }

        [Test]
        public void ALoadIntoTheSameRoomEndsWhenTheEventStartsAgain()
        {
            var c = new LoadCoverRule();
            c.Begin(0);
            c.Queued(1);
            Assert.That(c.Holding(1, "/map/a", "/map/a", false, false, 500), Is.True);
            Assert.That(c.Holding(2, "/map/a", "/map/a", false, false, 510), Is.True, "the old event still runs");
            Assert.That(c.Holding(3, "/map/a", "/map/a", false, false, 2), Is.False, "the loaded event started");
        }

        [Test]
        public void TheCoverNeverHoldsForever()
        {
            var c = new LoadCoverRule();
            c.Begin(0, immediate: true);
            Assert.That(c.DuckAudio, Is.True);
            Assert.That(c.Holding(LoadCoverRule.AskLimit + 1, "/map/a", "/map/a", false, false, 1), Is.False);
            Assert.That(c.DuckAudio, Is.False, "AskLimit timeout clears DuckAudio");
            c.Begin(0, immediate: true);
            c.Queued(1);
            Assert.That(c.Holding(1 + LoadCoverRule.RoomLimit + 1, "/map/a", "/map/a", false, false, 1), Is.False);
            Assert.That(c.DuckAudio, Is.False, "RoomLimit timeout clears DuckAudio");
            c.Begin(0, immediate: true);
            Assert.That(c.Immediate && c.DuckAudio, Is.True);
            c.Fail();
            Assert.That(c.Active || c.Immediate || c.DuckAudio, Is.False, "a refused load leaves no cover or duck");
        }
    }
}
