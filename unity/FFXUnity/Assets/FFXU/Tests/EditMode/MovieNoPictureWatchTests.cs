// FFXU (lane B223, movie-black): MovieView's watch over a movie whose picture has not come (its rules, no Unity objects).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Media;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// The rule of lane B223: while the game's movie runs and FFXU's picture has not come, the missing picture is said
    /// from 3 s, a stock file still not in at 4 s is asked for again, a decoder that gives no first frame within 3 s is
    /// started again (at most twice), and 10 s in the movie is ended. Time is the movie's running wall seconds, the same
    /// at every game speed; a pause, a hold and a hidden window take none.
    /// </summary>
    public class MovieNoPictureWatchTests
    {
        private const MovieView.NoPictureStep None = MovieView.NoPictureStep.None;
        private const MovieView.NoPictureStep Say = MovieView.NoPictureStep.Say;
        private const MovieView.NoPictureStep Retry = MovieView.NoPictureStep.RetryImport;
        private const MovieView.NoPictureStep Restart = MovieView.NoPictureStep.RestartDecoder;
        private const MovieView.NoPictureStep GiveUp = MovieView.NoPictureStep.GiveUp;
        private const double Step = 1 / 60.0; // the simulation's Unity frames
        private const double At = .06; // nearer than this to a limit counts as on it

        /// <summary>The game's movie as LateUpdate sees it: a frame that moves so many frames a wall second (0: the movie
        /// is paused or held), looked at 60 times a second.</summary>
        private sealed class Sim
        {
            internal readonly MovieView.NoPictureWatch Watch = new();
            /// <summary>Wall times at which the watch said the picture missing, and started the decoder again.</summary>
            internal readonly List<double> Said = new(), Restarted = new();
            /// <summary>The whole step at the tick that gave the movie up (null: it has not).</summary>
            internal MovieView.NoPictureStep? GaveUp { get; private set; }
            internal double Into => Watch.Into;
            /// <summary>The wall time reached so far.</summary>
            internal double Time => _time;
            private double _time, _frames;

            /// <summary>LateUpdate until wall time <paramref name="to"/>. The decoder never gives a frame. As MovieView
            /// does after a restart, the decoder is stopped, prepared and told to play again at once.</summary>
            internal MovieView.NoPictureStep Run(double to, double framesPerSecond = 30, bool importing = false,
                bool prepared = false, bool wanted = true)
            {
                var all = None;
                while (_time + Step < to - 1e-9)
                {
                    _time += Step;
                    _frames += Step * framesPerSecond;
                    Watch.Look((long)Math.Floor(_frames + 1e-9), _time, wanted);
                    if (!wanted) continue; // as MovieView: a hidden window's movie is not watched
                    var step = Watch.Tick(importing, prepared, -1, _time);
                    if ((step & Say) != 0) Said.Add(_time);
                    if ((step & Restart) != 0)
                    {
                        Restarted.Add(_time);
                        Watch.NotStarted();
                        Watch.Started();
                    }
                    if ((step & GiveUp) != 0 && GaveUp == null) GaveUp = step;
                    all |= step;
                }
                return all;
            }

            /// <summary>Another movie opens after the last one closed.</summary>
            internal void NewMovie()
            {
                Watch.Reset();
                Said.Clear();
                Restarted.Clear();
                GaveUp = null;
            }

            /// <summary>The picture's source changes while the movie plays (the view's ClearPicture): what was said and
            /// tried for the last source is not the new one's.</summary>
            internal void OtherSource()
            {
                Said.Clear();
                Restarted.Clear();
                GaveUp = null;
            }
        }

        [Test]
        public void TheLimitsKeepTheirOrder()
        {
            Assert.That(MovieView.ImportLimit, Is.InRange(2, 6));
            Assert.That(MovieView.FirstFrameLimit, Is.InRange(1, 4));
            Assert.That(MovieView.NoPictureLimit, Is.InRange(8, 15));
            Assert.That(MovieView.MaxRestarts, Is.InRange(1, 3));
            // a stock file asked for again at its limit still gets its decoder's full time ...
            Assert.That(MovieView.ImportLimit + MovieView.FirstFrameLimit, Is.LessThanOrEqualTo(MovieView.NoPictureLimit));
            // ... and every start of the decoder gets its full time before the movie is given up
            Assert.That((MovieView.MaxRestarts + 1) * MovieView.FirstFrameLimit, Is.LessThanOrEqualTo(MovieView.NoPictureLimit));
        }

        [Test]
        public void ADecoderWithAFrameIsLeftAlone()
        {
            var watch = new MovieView.NoPictureWatch();
            watch.Started();
            for (int k = 1; k <= 1200; k++)
            {
                watch.Look(k / 2, k * Step, true);
                Assert.That(watch.Tick(importing: true, prepared: true, decoderFrame: 0, now: k * Step), Is.EqualTo(None));
            }
        }

        [Test]
        public void TheTimeIsTheMoviesRunningWallSecondsAtEverySpeed()
        {
            foreach (double speed in new[] { 0.5, 1, 2, 4 })
            {
                var sim = new Sim();
                // ten wall seconds of movie at every speed: not five at ×2, not twenty at ×0.5
                Assert.That(sim.Run(MovieView.NoPictureLimit - At, 30 * speed) & GiveUp, Is.EqualTo(None), $"×{speed}");
                Assert.That(sim.Run(MovieView.NoPictureLimit + 2 * At, 30 * speed) & GiveUp, Is.EqualTo(GiveUp), $"×{speed}");
            }
        }

        [Test]
        public void APauseOrAHoldTakesNoTime()
        {
            var sim = new Sim();
            sim.Run(4);
            double into = sim.Into;
            Assert.That(sim.Run(64, framesPerSecond: 0), Is.EqualTo(None), "a minute without a frame");
            Assert.That(sim.Into, Is.EqualTo(into), "the pause took none of the movie's time");
            double resume = 64;
            Assert.That(sim.Run(resume + (MovieView.NoPictureLimit - into) - At) & GiveUp, Is.EqualTo(None));
            Assert.That(sim.Run(resume + (MovieView.NoPictureLimit - into) + At) & GiveUp, Is.EqualTo(GiveUp),
                "the limit comes the rest of the ten seconds after the resume, not at once");
        }

        [Test]
        public void AHiddenWindowTakesNoTime()
        {
            var sim = new Sim();
            sim.Run(4);
            double into = sim.Into;
            Assert.That(sim.Said.Count, Is.EqualTo(1), "said at three seconds, before the window was hidden");
            sim.Run(64, wanted: false); // a minute of movie in a hidden window
            Assert.That(sim.Into, Is.EqualTo(into));
            double shown = 64;
            Assert.That(sim.Run(shown + (MovieView.NoPictureLimit - into) - At) & GiveUp, Is.EqualTo(None));
            Assert.That(sim.Run(shown + (MovieView.NoPictureLimit - into) + At) & GiveUp, Is.EqualTo(GiveUp));
        }

        [Test]
        public void OnlyTimeInWhichTheFrameMovesCounts()
        {
            var watch = new MovieView.NoPictureWatch();
            watch.Look(10, 100, true);
            watch.Look(11, 100.8, true);
            Assert.That(watch.Into, Is.EqualTo(.5).Within(1e-9), "a hitch of 0.8 s counts as half a second");
            watch.Look(12, 103, true);
            Assert.That(watch.Into, Is.EqualTo(.5).Within(1e-9), "two moves further apart than a second have a pause between");
            watch.Look(13, 103.1, false);
            Assert.That(watch.Into, Is.EqualTo(.5).Within(1e-9), "not while the window is hidden");
        }

        [Test]
        public void NothingHappensBeforeThreeSeconds()
        {
            var sim = new Sim();
            sim.Watch.Started();
            Assert.That(sim.Run(3 - At, importing: true, prepared: true), Is.EqualTo(None));
        }

        [Test]
        public void APausedMovieIsNotSaidEveryFiveSeconds()
        {
            var sim = new Sim();
            sim.Watch.Started();
            sim.Run(9.5, prepared: true);
            Assert.That(sim.Said.Count, Is.EqualTo(2), "said at 3 s and at 8 s");
            // paused for a minute with the decoder started again 2.9 s ago: no third line, no restart, until the resume
            Assert.That(sim.Run(70, framesPerSecond: 0, prepared: true), Is.EqualTo(None));
            Assert.That(sim.Said.Count, Is.EqualTo(2));
            Assert.That(sim.Restarted.Count, Is.EqualTo(MovieView.MaxRestarts), "started again at 3 s and 6 s, before the pause");
        }

        [Test]
        public void TheMissingPictureIsSaidAtThreeSecondsThenEveryFive()
        {
            var sim = new Sim();
            sim.Run(18.5);
            Assert.That(sim.Said.Count, Is.EqualTo(4));
            Assert.That(sim.Said[0], Is.EqualTo(3).Within(At));
            for (int k = 1; k < sim.Said.Count; k++)
                Assert.That(sim.Said[k] - sim.Said[k - 1], Is.EqualTo(5).Within(At));
        }

        [Test]
        public void AStockFileNotInAfterFourSecondsIsAskedForAgainOnce()
        {
            var sim = new Sim();
            Assert.That(sim.Run(MovieView.ImportLimit - At, importing: true) & Retry, Is.EqualTo(None));
            Assert.That(sim.Run(MovieView.ImportLimit + At, importing: true) & Retry, Is.EqualTo(Retry));
            Assert.That(sim.Watch.Retried, Is.True);
            Assert.That(sim.Run(MovieView.NoPictureLimit - At, importing: true) & Retry, Is.EqualTo(None), "once");
        }

        [Test]
        public void AStockFileAlreadyInIsNotAskedForAgain()
        {
            var sim = new Sim();
            Assert.That(sim.Run(MovieView.NoPictureLimit - At) & Retry, Is.EqualTo(None));
            Assert.That(sim.Watch.Retried, Is.False);
        }

        [Test]
        public void AStartedDecoderWithoutItsFirstFrameIsStartedAgainUntilTheLimit()
        {
            var sim = new Sim();
            sim.Watch.Started();
            double due = MovieView.FirstFrameLimit;
            for (int n = 1; n <= MovieView.MaxRestarts; n++)
            {
                Assert.That(sim.Run(due - At, prepared: true) & Restart, Is.EqualTo(None), $"restart {n} not early");
                Assert.That(sim.Run(due + 2 * At, prepared: true) & Restart, Is.EqualTo(Restart), $"restart {n}");
                Assert.That(sim.Restarted[sim.Restarted.Count - 1], Is.EqualTo(due).Within(.1));
                Assert.That(sim.Watch.Restarts, Is.EqualTo(n));
                due += MovieView.FirstFrameLimit;
            }
            Assert.That(sim.Run(MovieView.NoPictureLimit - At, prepared: true) & Restart, Is.EqualTo(None), "no start past the limit");
            Assert.That(sim.Restarted.Count, Is.EqualTo(MovieView.MaxRestarts));
        }

        [Test]
        public void AnUnpreparedOrUnstartedDecoderIsNotStartedAgain()
        {
            var sim = new Sim();
            sim.Watch.Started();
            Assert.That(sim.Run(MovieView.NoPictureLimit - At, prepared: false) & Restart, Is.EqualTo(None), "told to play, never prepared");
            var other = new Sim();
            Assert.That(other.Run(MovieView.NoPictureLimit - At, prepared: true) & Restart, Is.EqualTo(None), "prepared, never told to play");
        }

        [Test]
        public void TenSecondsInWithNoPictureTheMovieIsGivenUpAndNothingElseIsTried()
        {
            var sim = new Sim();
            Assert.That(sim.Run(MovieView.NoPictureLimit - At) & GiveUp, Is.EqualTo(None));
            // the frame moves twice a second; the decoder starts at 7 s, so its restart falls due with the limit
            var watch = new MovieView.NoPictureWatch();
            for (int k = 0; k <= 14; k++) watch.Look(k, k * .5, true);
            watch.Started();
            Assert.That(watch.Tick(importing: false, prepared: true, decoderFrame: -1, now: 7), Is.EqualTo(Say), "the first line came at 7 s");
            for (int k = 15; k <= MovieView.NoPictureLimit * 2 - 1; k++)
            {
                watch.Look(k, k * .5, true);
                Assert.That(watch.Tick(importing: false, prepared: true, decoderFrame: -1, now: k * .5) & GiveUp, Is.EqualTo(None));
            }
            watch.Look(1000, MovieView.NoPictureLimit, true);
            // the stock file counts as being read from now: its ask and the decoder's restart both fall due on this tick
            var step = watch.Tick(importing: true, prepared: true, decoderFrame: -1, now: MovieView.NoPictureLimit);
            Assert.That(step, Is.EqualTo(GiveUp), "the give-up alone: nothing else is tried any more");
            Assert.That(watch.Retried, Is.False);
            Assert.That(watch.Restarts, Is.Zero);
            Assert.That(watch.Tick(importing: true, prepared: true, decoderFrame: -1, now: 40), Is.EqualTo(GiveUp), "and only that from then on");
        }

        [Test]
        public void ANewMovieIsWatchedAgain()
        {
            var sim = new Sim();
            sim.Watch.Started();
            sim.Run(MovieView.NoPictureLimit + At, importing: true, prepared: true);
            Assert.That(sim.GaveUp, Is.Not.Null);
            sim.NewMovie();
            sim.Watch.Started();
            Assert.That(sim.Into, Is.Zero);
            Assert.That(sim.Watch.Tick(importing: true, prepared: true, decoderFrame: -1, now: sim.Time), Is.EqualTo(None));
            sim.Run(sim.Time + 3 + At, importing: true, prepared: true);
            Assert.That(sim.Said.Count, Is.EqualTo(1));
            Assert.That(sim.Watch.Retried, Is.False, "the stock file is asked for again at four seconds, not at three");
            sim.Run(sim.Time + 1 + At, importing: true, prepared: true);
            Assert.That(sim.Watch.Retried, Is.True);
            Assert.That(sim.Restarted.Count, Is.EqualTo(1), "and the decoder is started again at three seconds");
            Assert.That(sim.GaveUp, Is.Null, "until ten seconds");
        }

        // the review of lane B223

        [Test]
        public void AStartedAgainDecoderPlaysWhatTheMoviePlays()
        {
            // the replacement when the movie has one, its stock file in or not; else the stock file; nothing before that came
            Assert.That(MovieView.NoPictureWatch.SourceToStart(replacement: true, stockFile: false), Is.EqualTo(MovieView.DecoderSource.Replacement));
            Assert.That(MovieView.NoPictureWatch.SourceToStart(replacement: true, stockFile: true), Is.EqualTo(MovieView.DecoderSource.Replacement));
            Assert.That(MovieView.NoPictureWatch.SourceToStart(replacement: false, stockFile: true), Is.EqualTo(MovieView.DecoderSource.Stock));
            Assert.That(MovieView.NoPictureWatch.SourceToStart(replacement: false, stockFile: false), Is.EqualTo(MovieView.DecoderSource.None));
        }

        [Test]
        public void AtTheLimitAReplacementGivesWayToTheStockMovieAndTheGameIsAskedOnlyForAStockOne()
        {
            Assert.That(MovieView.NoPictureWatch.EndOf(replacement: true), Is.EqualTo(MovieView.NoPictureEnd.StockInstead));
            Assert.That(MovieView.NoPictureWatch.EndOf(replacement: false), Is.EqualTo(MovieView.NoPictureEnd.AskTheGame));
        }

        [Test]
        public void ASecondSourceIsWatchedAgainFromItsOwnBegin()
        {
            var sim = new Sim();
            sim.Watch.Started();
            sim.Run(MovieView.NoPictureLimit + At, importing: true, prepared: true);
            Assert.That(sim.GaveUp, Is.Not.Null, "the first source gave no picture in ten seconds");
            Assert.That(sim.Restarted.Count, Is.EqualTo(MovieView.MaxRestarts));
            double into = sim.Into, at = sim.Time;
            sim.OtherSource();
            // the stock movie takes a replacement's place (the view's ClearPicture): every stage is watched again
            sim.Watch.Again();
            Assert.That(sim.Into, Is.EqualTo(into).Within(1e-9), "the movie's own time goes on");
            Assert.That(sim.Watch.Tried, Is.Zero, "the new source's time starts here");
            Assert.That(sim.Watch.StartedAt, Is.EqualTo(-1), "its decoder is not started yet");
            Assert.That(sim.Watch.Restarts, Is.Zero);
            Assert.That(sim.Watch.Retried, Is.False, "its stock file may be asked for again");
            sim.Watch.Started();
            Assert.That(sim.Run(at + MovieView.FirstFrameLimit - At, importing: true, prepared: true) & (Restart | Retry | GiveUp), Is.EqualTo(None),
                "nothing at once: the time the first source took counts for nothing");
            Assert.That(sim.Run(at + MovieView.FirstFrameLimit + At, importing: true, prepared: true) & (Restart | Retry | GiveUp), Is.EqualTo(Restart),
                "its decoder is started again three seconds after its start");
            Assert.That(sim.Watch.Retried, Is.False, "its stock file is not asked for again before four seconds");
            Assert.That(sim.Run(at + MovieView.ImportLimit + At, importing: true, prepared: true) & (Restart | Retry | GiveUp), Is.EqualTo(Retry),
                "and is at four");
            Assert.That(sim.Restarted.Count, Is.EqualTo(1));
            Assert.That(sim.GaveUp, Is.Null, "not given up with what is left of the first source's time");
            Assert.That(sim.Run(at + MovieView.NoPictureLimit - At, importing: true, prepared: true) & GiveUp, Is.EqualTo(None));
            Assert.That(sim.Run(at + MovieView.NoPictureLimit + At, importing: true, prepared: true) & GiveUp, Is.EqualTo(GiveUp),
                "ten seconds after the second source began, not before");
            Assert.That(sim.Said.Count, Is.EqualTo(2), "the missing picture is still said every five seconds of the movie");
            Assert.That(sim.Said[1] - sim.Said[0], Is.EqualTo(5).Within(At));
        }

        [Test]
        public void TheGameIsAskedToEndTheMovieAtOnceThenEachSecondWhileItRefuses()
        {
            var watch = new MovieView.NoPictureWatch();
            for (int k = 0; k <= MovieView.NoPictureLimit * 2 - 2; k++) watch.Look(k, k * .5, true); // nine seconds
            Assert.That(watch.Into, Is.EqualTo(9).Within(1e-9));
            Assert.That(watch.EndDue(9), Is.False, "not before the limit");
            watch.Look(19, 9.5, true);
            watch.Look(20, MovieView.NoPictureLimit, true);
            Assert.That(watch.Into, Is.EqualTo(MovieView.NoPictureLimit).Within(1e-9));
            Assert.That(watch.EndDue(MovieView.NoPictureLimit), Is.True, "at once at the limit");
            Assert.That(watch.RefusedEnd(), Is.True, "the first refusal is news");
            Assert.That(watch.RefusedEnd(), Is.False, "the next ones are not");
            Assert.That(watch.EndDue(MovieView.NoPictureLimit + .5), Is.False, "not twice within a second");
            Assert.That(watch.EndDue(MovieView.NoPictureLimit + MovieView.NoPictureWatch.AskAgainEvery), Is.True, "asked again a second later");
            Assert.That(watch.EndDue(MovieView.NoPictureLimit + 2.3), Is.True);
            Assert.That(watch.Refused, Is.True);
            watch.Again();
            Assert.That(watch.Refused, Is.False, "another source: the asking starts over");
            Assert.That(watch.EndDue(MovieView.NoPictureLimit + 3), Is.False, "and not before its own ten seconds");
            watch.Reset();
            Assert.That(watch.Refused, Is.False, "nor in the next movie");
        }
    }
}
