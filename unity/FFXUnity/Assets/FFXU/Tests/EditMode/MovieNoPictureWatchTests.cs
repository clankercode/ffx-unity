// FFXU (lane B223, movie-black; lane B226, movie-watch): MovieView's watch over a movie whose picture has not come or
// stood still, its one ask at a time and its still (their rules, no Unity objects).
#nullable enable
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using FFXU.Interop;
using FFXU.Runtime;
using FFXU.Runtime.Media;
using FFXU.Runtime.UI;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    /// <summary>
    /// The rule of lane B223: while the game's movie runs and FFXU's picture has not come, the missing picture is said
    /// from 3 s, a decoder that gives no first frame within 3 s is started again (at most twice), and 10 s in the movie is
    /// ended. Time is the movie's running wall seconds, the same at every game speed; a pause, a hold and a hidden window
    /// take none. Lane B226: the stock file's read is told slow from lost by its bytes (one that brought none for 4 s is
    /// ended and asked for again, once; one that keeps bringing them is waited for, its seconds not counting), a picture
    /// that stands still for 2 s is lost and its decoder started again, and a still shows (a kept frame at once, else the
    /// card from the first second without one).
    /// </summary>
    public class MovieNoPictureWatchTests
    {
        private const MovieView.NoPictureStep None = MovieView.NoPictureStep.None;
        private const MovieView.NoPictureStep Say = MovieView.NoPictureStep.Say;
        private const MovieView.NoPictureStep Stop = MovieView.NoPictureStep.StopRead;
        private const MovieView.NoPictureStep Restart = MovieView.NoPictureStep.RestartDecoder;
        private const MovieView.NoPictureStep GiveUp = MovieView.NoPictureStep.GiveUp;
        private const double Step = 1 / 60.0; // the simulation's Unity frames
        private const double At = .06; // nearer than this to a limit counts as on it

        /// <summary>The game's movie as LateUpdate sees it: a frame that moves so many frames a wall second (0: the movie
        /// is paused or held), looked at 60 times a second, with the stock file's ask (<see cref="Importing"/>, its read's
        /// bytes growing <see cref="BytesPerSecond"/>).</summary>
        private sealed class Sim
        {
            internal readonly MovieView.NoPictureWatch Watch = new();
            /// <summary>Wall times at which the watch said the picture missing, told the read ended, and started the decoder again.</summary>
            internal readonly List<double> Said = new(), Stopped = new(), Restarted = new();
            /// <summary>The whole step at the tick that gave the movie up (null: it has not).</summary>
            internal MovieView.NoPictureStep? GaveUp { get; private set; }
            /// <summary>An ask for the stock file goes on: begun, it gives its read its time (<see cref="MovieView.NoPictureWatch.Asked"/>).
            /// <see cref="BytesPerSecond"/>: the bytes its read brings a running second.</summary>
            internal bool Importing
            {
                get => _importing;
                set
                {
                    if (value && !_importing) Watch.Asked();
                    _importing = value;
                    if (!value) _bytes = 0;
                }
            }
            internal double BytesPerSecond;
            /// <summary>The picture is up (the view then runs no watch: <see cref="NoPictureWatch.Tick"/> is not called).</summary>
            internal bool PictureUp;
            internal double Into => Watch.Into;
            /// <summary>The wall time reached so far.</summary>
            internal double Time => _time;
            private double _time, _frames;
            private bool _importing;
            private ulong _bytes;

            /// <summary>As MovieView asks for the stock file (<see cref="MovieView.ImportStock"/>): the ask before is over.</summary>
            internal void Ask() { Importing = false; Importing = true; }

            /// <summary>LateUpdate until wall time <paramref name="to"/>. The decoder never gives a frame unless
            /// <see cref="PictureUp"/>. As MovieView does after a restart, the decoder is stopped, prepared and told to play
            /// again at once.</summary>
            internal MovieView.NoPictureStep Run(double to, double framesPerSecond = 30, bool importing = false,
                bool prepared = false, bool wanted = true, double bytesPerSecond = 0)
            {
                var all = None;
                Importing |= importing;
                BytesPerSecond = bytesPerSecond;
                while (_time + Step < to - 1e-9)
                {
                    _time += Step;
                    _frames += Step * framesPerSecond;
                    Watch.Look((long)Math.Floor(_frames + 1e-9), _time, wanted);
                    if (!wanted || PictureUp) continue; // as MovieView: a hidden window's movie is not watched, nor a picture that is up
                    _bytes += (ulong)(Step * BytesPerSecond);
                    var step = Watch.Tick(Importing, _bytes, prepared, _time);
                    if ((step & Say) != 0) Said.Add(_time);
                    if ((step & Stop) != 0) Stopped.Add(_time);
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
                Stopped.Clear();
                GaveUp = null;
                Importing = false;
            }

            /// <summary>The picture's source changes while the movie plays (the view's ClearPicture): what was said and
            /// tried for the last source is not the new one's.</summary>
            internal void OtherSource()
            {
                Said.Clear();
                Restarted.Clear();
                Stopped.Clear();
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
            // a picture that stood for the stall's limit leaves the restarted decoder its full time too
            Assert.That(MovieView.FrameStallLimit, Is.InRange(1, MovieView.FirstFrameLimit));
            Assert.That(MovieView.NoPictureLimit - MovieView.FrameStallLimit, Is.GreaterThanOrEqualTo(MovieView.MaxRestarts * MovieView.FirstFrameLimit));
        }

        [Test]
        public void ADecoderWithAFrameIsLeftAlone()
        {
            var watch = new MovieView.NoPictureWatch();
            watch.Started();
            watch.Picture(0); // the view's FirstPicture
            for (int k = 1; k <= 1200; k++)
            {
                watch.Look(k / 2, k * Step, true);
                Assert.That(watch.Tick(true, 0, true, k * Step), Is.EqualTo(None), $"twenty seconds of picture, tick {k}");
            }
            Assert.That(watch.Restarts, Is.Zero, "a decoder that shows its picture is never started again by the watch");
            Assert.That(watch.Retried, Is.False, "nor is the stock file's read ended while the picture is up");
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

        // lane B226: slow from lost

        [Test]
        public void AReadThatBringsNoByteForFourSecondsIsEndedAndAskedForAgainOnce()
        {
            var sim = new Sim();
            Assert.That(sim.Run(MovieView.ImportLimit - At, importing: true) & Stop, Is.EqualTo(None));
            Assert.That(sim.Run(MovieView.ImportLimit + At) & Stop, Is.EqualTo(Stop), "a lost read: nothing for four seconds");
            Assert.That(sim.Watch.Retried, Is.True, "the file is asked for again");
            Assert.That(sim.Stopped.Count, Is.EqualTo(1));
            // asked again at once: the second read has its own four seconds for a first byte
            sim.Ask();
            Assert.That(sim.Run(8 - At) & (Stop | GiveUp), Is.EqualTo(None));
            // ... and no third ask: the movie is ended at ten seconds, as one whose file never came
            Assert.That(sim.Run(MovieView.NoPictureLimit - At) & (Stop | GiveUp), Is.EqualTo(None));
            Assert.That(sim.Run(MovieView.NoPictureLimit + At) & GiveUp, Is.EqualTo(GiveUp));
            Assert.That(sim.Stopped.Count, Is.EqualTo(1), "ended once");
        }

        [Test]
        public void ASlowReadThatKeepsBringingBytesIsWaitedForAndItsSecondsDoNotCount()
        {
            var sim = new Sim();
            // the owner's read of 2026-12-10: 74 MB in 24 s, a block many times a second; here thirty seconds of it
            Assert.That(sim.Run(30, importing: true, bytesPerSecond: 1000) & (Stop | GiveUp), Is.EqualTo(None),
                "not ended, not asked for again, and the movie not given up while its bytes grow");
            Assert.That(sim.Watch.Retried, Is.False);
            Assert.That(sim.Watch.Tried, Is.LessThanOrEqualTo(MovieView.ImportLimit), "only the time before its first byte counts");
            Assert.That(sim.Watch.Spared, Is.GreaterThan(25), "the rest of the movie's running seconds are the read's");
            Assert.That(sim.Said.Count, Is.EqualTo(6), "the missing picture is still said at 3 s and every five: 3, 8, 13, 18, 23, 28");
        }

        [Test]
        public void AReadThatStopsBringingBytesIsEndedFourSecondsLater()
        {
            var sim = new Sim();
            sim.Run(6, importing: true, bytesPerSecond: 1000);
            Assert.That(sim.Watch.Retried, Is.False, "a read that brings bytes is left alone past four seconds");
            sim.BytesPerSecond = 0; // the disk stands still from here
            Assert.That(sim.Run(10 - At) & Stop, Is.EqualTo(None));
            Assert.That(sim.Run(10 + At) & Stop, Is.EqualTo(Stop), "four running seconds after its last byte");
            Assert.That(sim.Stopped[0], Is.EqualTo(10).Within(.1));
            // the four seconds waited for a byte count again (they were no progress), so the movie is given up at the six
            // seconds of real progress and ten more: the second read brings nothing
            sim.Ask();
            Assert.That(sim.Watch.Spared, Is.EqualTo(6).Within(.2));
            Assert.That(sim.Run(15.5) & GiveUp, Is.EqualTo(None), "not at the ten seconds of the movie: four of them were progress");
            Assert.That(sim.Run(16.5) & GiveUp, Is.EqualTo(GiveUp), "ten seconds after the read stopped bringing bytes");
        }

        [Test]
        public void AFailedReadIsAskedForAgainOnceOnly()
        {
            var watch = new MovieView.NoPictureWatch();
            Assert.That(watch.AskAgain(), Is.True, "the first failure: once more");
            Assert.That(watch.AskAgain(), Is.False, "the second: the movie is ended");
            watch.Again();
            Assert.That(watch.AskAgain(), Is.True, "another source: its file may be asked for twice too");
        }

        [Test]
        public void AStockFileAlreadyInIsNotAskedForAgain()
        {
            var sim = new Sim();
            Assert.That(sim.Run(MovieView.NoPictureLimit + At) & Stop, Is.EqualTo(None));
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
            Assert.That(watch.Tick(false, 0, true, 7), Is.EqualTo(Say), "the first line came at 7 s");
            for (int k = 15; k <= MovieView.NoPictureLimit * 2 - 1; k++)
            {
                watch.Look(k, k * .5, true);
                Assert.That(watch.Tick(false, 0, true, k * .5) & GiveUp, Is.EqualTo(None));
            }
            watch.Look(1000, MovieView.NoPictureLimit, true);
            // the stock file counts as being read from now: its ask and the decoder's restart both fall due on this tick
            watch.Asked();
            var step = watch.Tick(true, 0, true, MovieView.NoPictureLimit);
            Assert.That(step, Is.EqualTo(GiveUp), "the give-up alone: nothing else is tried any more");
            Assert.That(watch.Retried, Is.False);
            Assert.That(watch.Restarts, Is.Zero);
            Assert.That(watch.Tick(true, 0, true, 40), Is.EqualTo(GiveUp), "and only that from then on");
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
            Assert.That(sim.Watch.Tick(false, 0, true, sim.Time), Is.EqualTo(None));
            sim.Run(sim.Time + 3 + At, importing: true, prepared: true);
            Assert.That(sim.Said.Count, Is.EqualTo(1));
            Assert.That(sim.Watch.Retried, Is.False, "the stock file's read is ended at four seconds, not at three");
            sim.Run(sim.Time + 1 + At, prepared: true);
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
            // the stock movie takes a replacement's place (the view's ClearPicture) and is asked for at once: every stage is
            // watched again
            sim.Watch.Again();
            sim.Ask();
            Assert.That(sim.Into, Is.EqualTo(into).Within(1e-9), "the movie's own time goes on");
            Assert.That(sim.Watch.Tried, Is.Zero, "the new source's time starts here");
            Assert.That(sim.Watch.StartedAt, Is.EqualTo(-1), "its decoder is not started yet");
            Assert.That(sim.Watch.Restarts, Is.Zero);
            Assert.That(sim.Watch.Retried, Is.False, "its stock file may be asked for again");
            sim.Watch.Started();
            Assert.That(sim.Run(at + MovieView.FirstFrameLimit - At, importing: true, prepared: true) & (Restart | Stop | GiveUp), Is.EqualTo(None),
                "nothing at once: the time the first source took counts for nothing");
            Assert.That(sim.Run(at + MovieView.FirstFrameLimit + At, importing: true, prepared: true) & (Restart | Stop | GiveUp), Is.EqualTo(Restart),
                "its decoder is started again three seconds after its start");
            Assert.That(sim.Watch.Retried, Is.False, "its stock file's read is not ended before four seconds");
            Assert.That(sim.Run(at + MovieView.ImportLimit + At, importing: true, prepared: true) & (Restart | Stop | GiveUp), Is.EqualTo(Stop),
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

        // lane B226 (c): a picture that stands still

        [Test]
        public void AMovingPictureIsNeverAStall()
        {
            var stall = new MovieView.StallWatch();
            for (int k = 1; k <= 60 * 60; k++)
                Assert.That(stall.Stalled(k, false, false, k / 60.0 * 2), Is.False, $"frame {k}"); // ×2: a frame every 60 ms of the movie
            Assert.That(stall.FrameAt, Is.EqualTo(120).Within(1e-9));
        }

        [Test]
        public void ADecoderWithNoNewFrameForTwoSecondsOfTheMovieIsAStall()
        {
            var stall = new MovieView.StallWatch();
            Assert.That(stall.Stalled(600, false, false, 20), Is.False, "a first frame is no stall");
            for (int k = 1; k < 120; k++)
                Assert.That(stall.Stalled(600, false, false, 20 + k * (1 / 60.0) - 1e-9), Is.False, "not before two seconds");
            Assert.That(stall.Stalled(600, false, false, 22), Is.True, "two running seconds after its last frame");
            Assert.That(stall.Stalled(601, false, false, 22.5), Is.False, "a new frame ends it");
            Assert.That(stall.Stalled(601, false, false, 24.5), Is.True, "and the next two seconds without one are a stall again");
        }

        [Test]
        public void AHeldPictureIsNotAStallWhileItIsHeldAndCountsAsNewFromWhenTheHoldEnds()
        {
            var stall = new MovieView.StallWatch();
            stall.Stalled(300, false, false, 10);
            // a pause (the Esc menu) of a minute: the frame does not move, and that is not the decoder's doing
            Assert.That(stall.Stalled(300, true, false, 70), Is.False, "the hold's seconds are not the decoder's");
            // resumed: the decoder needs a moment for its next frame, and gets the limit's two seconds for it
            Assert.That(stall.Stalled(300, false, false, 70.5), Is.False, "not at once after the hold");
            Assert.That(stall.Stalled(300, false, false, 72 - 1e-9), Is.False);
            Assert.That(stall.Stalled(300, false, false, 72), Is.True, "two seconds after the hold, with no frame: a stall");
        }

        [Test]
        public void ANewDecoderStartsItsStallClockWithItsFirstFrame()
        {
            var stall = new MovieView.StallWatch();
            stall.Stalled(900, false, false, 30);
            stall.Reset(); // the view starts the decoder again: its first frame is not this one's
            Assert.That(stall.FrameAt, Is.EqualTo(-1));
            Assert.That(stall.Stalled(0, false, false, 32), Is.False, "the restarted decoder's frame 0 is a new frame");
            Assert.That(stall.FrameAt, Is.EqualTo(32).Within(1e-9));
        }

        [Test]
        public void ASeekInFlightHoldsTheStallClockForOneSeekSTimeInAllAndNoLonger()
        {
            var stall = new MovieView.StallWatch();
            stall.Stalled(600, false, false, 20);
            // the view keeps asking for seeks and the decoder answers none with a frame: the frame number the seek leaves
            // is no decoded frame, so the seeks may hold the clock for one seek's time in all, not for as long as they come
            double t = 20;
            for (int k = 0; k < 179; k++) // 2.98 s, a call a frame
            {
                t += 1 / 60.0;
                Assert.That(stall.Stalled(600, false, true, t), Is.False, $"at {t:F2} s");
            }
            Assert.That(stall.Stalled(600, false, true, 22.99), Is.False, "not before two seconds and the one a seek may hold");
            Assert.That(stall.Stalled(600, false, true, 23.01), Is.True, "two seconds after the one a seek may hold");
        }

        [Test]
        public void ASeekThatEndsHeldTheStallClockForTheTimeItWasInFlight()
        {
            var stall = new MovieView.StallWatch();
            stall.Stalled(600, false, false, 20);
            double t = 20;
            for (int k = 0; k < 30; k++) { t += 1 / 60.0; stall.Stalled(600, false, false, t); } // 0.5 s, no seek
            for (int k = 0; k < 12; k++) { t += 1 / 60.0; stall.Stalled(600, false, true, t); } // a seek 0.2 s in flight
            Assert.That(stall.Stalled(600, false, false, 22.19), Is.False, "held for the seek's 0.2 s");
            Assert.That(stall.Stalled(600, false, false, 22.21), Is.True, "then two seconds without a frame are a stall");
            double fresh = 22.21 + 1 / 60.0;
            Assert.That(stall.Stalled(601, false, true, fresh), Is.False, "a new frame ends it");
            Assert.That(stall.FrameAt, Is.EqualTo(fresh).Within(1e-9));
        }

        [Test]
        public void AStillPictureIsLostAndTheMovieEndsTenSecondsAfterTheFrameStood()
        {
            var sim = new Sim();
            sim.Watch.Started();
            sim.Run(1, prepared: true);
            sim.Watch.Picture(sim.Into); // the picture came at one second and plays
            sim.PictureUp = true;
            sim.Run(20);
            sim.PictureUp = false;
            Assert.That(sim.Watch.Restarts, Is.Zero);
            Assert.That(sim.Watch.Stalled(sim.Into), Is.True, "the decoder is started again");
            Assert.That(sim.Watch.Restarts, Is.EqualTo(1), "which counts as its first start again");
            Assert.That(sim.Watch.Without, Is.EqualTo(MovieView.FrameStallLimit).Within(1e-9), "the limit's clock starts at the still frame");
            Assert.That(sim.Watch.StartedAt, Is.EqualTo(-1), "and the decoder is not started until told to play");
            // the restarted decoder gives no first frame: started again at three and six seconds, then the movie is ended
            sim.Watch.Started();
            Assert.That(sim.Run(22.5, prepared: true) & (Restart | GiveUp), Is.EqualTo(None));
            Assert.That(sim.Run(23.5, prepared: true) & Restart, Is.EqualTo(Restart), "the second start again, three seconds after the first");
            Assert.That(sim.Run(26.5, prepared: true) & (Restart | GiveUp), Is.EqualTo(None), "no third: twice is the most");
            Assert.That(sim.Run(27.5, prepared: true) & GiveUp, Is.EqualTo(None));
            Assert.That(sim.Run(28.5, prepared: true) & GiveUp, Is.EqualTo(GiveUp), "ten seconds after the frame stood");
            Assert.That(sim.Said.Count, Is.EqualTo(2), "the missing picture is said at 20 s and 25 s, not more often");
        }

        [Test]
        public void AStillPictureIsStartedAgainTwiceSinceItsPictureCameAndNoMore()
        {
            var sim = new Sim();
            sim.Watch.Started();
            sim.Run(1, prepared: true);
            sim.Watch.Picture(sim.Into);
            sim.PictureUp = true;
            sim.Run(20);
            sim.PictureUp = false;
            Assert.That(sim.Watch.Stalled(sim.Into), Is.True);
            Assert.That(sim.Watch.Restarts, Is.EqualTo(1));
            sim.PictureUp = true; // back, but for four seconds only
            sim.Run(22);
            sim.Watch.Picture(sim.Into);
            sim.Run(26);
            sim.PictureUp = false;
            Assert.That(sim.Watch.Stalled(sim.Into), Is.True, "the second");
            Assert.That(sim.Watch.Restarts, Is.EqualTo(2));
            sim.PictureUp = true;
            sim.Run(28);
            sim.Watch.Picture(sim.Into);
            sim.Run(31);
            sim.PictureUp = false;
            Assert.That(sim.Watch.Stalled(sim.Into), Is.False, "the third within ten seconds of the picture's coming: no start again");
            Assert.That(sim.Watch.Restarts, Is.EqualTo(2));
            Assert.That(sim.Watch.Without, Is.EqualTo(MovieView.FrameStallLimit).Within(1e-9), "but the movie is still ended ten seconds after the frame stood");
        }

        [Test]
        public void APictureThatRanTenSecondsStartsTheCountOver()
        {
            var watch = new MovieView.NoPictureWatch();
            watch.Picture(1);
            Assert.That(watch.Stalled(20), Is.True);
            Assert.That(watch.Restarts, Is.EqualTo(1));
            watch.Picture(22);
            Assert.That(watch.Stalled(31.9), Is.True, "the second, ten seconds short of a fresh count");
            Assert.That(watch.Restarts, Is.EqualTo(2));
            watch.Picture(33);
            Assert.That(watch.Stalled(43), Is.True, "ten seconds of picture later: the count starts over");
            Assert.That(watch.Restarts, Is.EqualTo(1));
        }

        // lane B226 (a): the still

        [Test]
        public void TheStillIsAKeptFrameAtOnceElseTheCardFromTheFirstSecond()
        {
            Assert.That(MovieView.StillShowsAfter, Is.EqualTo(1).Within(1e-9));
            Assert.That(MovieView.StillFor(without: .99, picture: false, skipping: false, hasFrame: false), Is.EqualTo(MovieView.StillKind.None),
                "a movie whose picture comes at once never shows it");
            Assert.That(MovieView.StillFor(0, false, false, true), Is.EqualTo(MovieView.StillKind.Frame),
                "a frame kept from the picture shows at once: a decoder started again never flashes black");
            Assert.That(MovieView.StillFor(30, false, false, true), Is.EqualTo(MovieView.StillKind.Frame), "and for as long as the picture is missing");
            Assert.That(MovieView.StillFor(.99, false, false, false), Is.EqualTo(MovieView.StillKind.None), "no frame decoded: nothing for the first second");
            Assert.That(MovieView.StillFor(1, false, false, false), Is.EqualTo(MovieView.StillKind.Card), "then the card with the movie's name");
            Assert.That(MovieView.StillFor(30, true, false, true), Is.EqualTo(MovieView.StillKind.None), "the picture is up");
            Assert.That(MovieView.StillFor(30, true, false, false), Is.EqualTo(MovieView.StillKind.None));
            Assert.That(MovieView.StillFor(30, false, true, true), Is.EqualTo(MovieView.StillKind.None), "skipped: black until the game ends it");
            Assert.That(MovieView.StillFor(30, false, true, false), Is.EqualTo(MovieView.StillKind.None));
        }

        [Test]
        public void TheReadsBytesAreSaidInMB()
        {
            const double mb = 1048576.0;
            Assert.That(MovieView.ReadText(default), Is.EqualTo("no byte yet"));
            Assert.That(MovieView.ReadText(new MovieReadProgress { Done = (ulong)(12.3 * mb), Total = (ulong)(73.8 * mb) }), Is.EqualTo("12.3 of 73.8 MB"));
            Assert.That(MovieView.ReadText(new MovieReadProgress { Done = (ulong)(73.8 * mb), Total = (ulong)(73.8 * mb) }), Is.EqualTo("the whole 73.8 MB"));
        }

        [Test]
        public void ASpanIsFromAndUntilSecondsOrFromAlone()
        {
            Assert.That(MovieView.ParseSpan(null), Is.EqualTo((0d, 0d)));
            Assert.That(MovieView.ParseSpan(""), Is.EqualTo((0d, 0d)));
            Assert.That(MovieView.ParseSpan("x"), Is.EqualTo((0d, 0d)));
            Assert.That(MovieView.ParseSpan("8"), Is.EqualTo((8d, 0d)));
            Assert.That(MovieView.ParseSpan("8:12.5"), Is.EqualTo((8d, 12.5)));
            Assert.That(MovieView.ParseSpan("8:x"), Is.EqualTo((8d, 0d)));
        }

        // lane B226 (b, e): never two reads of one file at a time

        [Test]
        public void TheStockFileIsAskedForOnceAtATime()
        {
            var asks = new MovieView.OneAsk();
            Assert.That(asks.TakeTurn(), Is.False, "nobody asked for the file");
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True, "the first ask begins now");
            Assert.That(asks.Live, Is.True);
            asks.Want(); // the read is told to end: the file is wanted again
            Assert.That(asks.TakeTurn(), Is.False, "but not while that ask's thread has not ended");
            Assert.That(asks.TakeTurn(), Is.False);
            asks.Ended(again: false); // its thread ended (the want stays: the file is still wanted)
            Assert.That(asks.Live, Is.False);
            Assert.That(asks.TakeTurn(), Is.True, "the next ask begins once the first has ended");
            Assert.That(asks.Count, Is.EqualTo(2));
            asks.Ended(again: true); // a failed read
            Assert.That(asks.TakeTurn(), Is.True, "asked for again");
            Assert.That(asks.Count, Is.EqualTo(3));
            asks.Ended(again: false);
            Assert.That(asks.TakeTurn(), Is.False, "and no more than wanted");
        }

        [Test]
        public void AMovieThatEndsWhileItsFileIsReadLeavesNoSecondReadToTheNext()
        {
            var asks = new MovieView.OneAsk();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.NewMovie(); // the view closed over a movie whose read still goes on
            Assert.That(asks.Live, Is.True, "the read is live until its thread ends, whatever the view wants");
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.False, "so the next movie's file is not read beside it");
            asks.Ended(again: false);
            Assert.That(asks.TakeTurn(), Is.True, "but right after");
            Assert.That(asks.Count, Is.EqualTo(1), "counted in the next movie");
        }

        // lane B347 (movie-ask-stuck): a movie closed while its file was read (a quick load over SIN_us at 0.5 s) left the
        // gate shut for the rest of the session: every later movie showed its name card and was ended at 10 s

        [Test]
        public void AMovieClosedWhileItsFileIsReadLetsTheNextAskOnceThatReadEnds()
        {
            var asks = new MovieView.OneAsk();
            var read = new TaskCompletionSource<string>();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.Park(read.Task, "SIN_us"); // the view closed over the read: it hands the read to the gate
            asks.NewMovie();
            asks.Want(); // the next movie, BMB_us
            Assert.That(asks.TakeTurn(), Is.False, "not beside the read still going on");
            read.SetResult("cache path");
            Assert.That(asks.TakeTurn(), Is.True, "the first turn after the parked read ended");
            Assert.That(asks.Count, Is.EqualTo(1));
            asks.Ended(again: false);
            asks.NewMovie();
            asks.Want(); // and every movie after it
            Assert.That(asks.TakeTurn(), Is.True);
        }

        [Test]
        public void TwoClosesInARowKeepTheReadParkedAndThenLetGo()
        {
            var asks = new MovieView.OneAsk();
            var read = new TaskCompletionSource<string>();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.Park(read.Task, "SIN_us");
            asks.NewMovie();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.False);
            asks.Park(null, "BMB_us"); // closed again before its own read could begin
            asks.NewMovie();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.False, "the second close does not drop the first read");
            read.SetResult("cache path");
            Assert.That(asks.TakeTurn(), Is.True);
        }

        [Test]
        public void AParkedReadThatThrowsStillLetsTheNextAsk()
        {
            var asks = new MovieView.OneAsk();
            var read = new TaskCompletionSource<string>();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.Park(read.Task, "SIN_us");
            asks.NewMovie();
            asks.Want();
            read.SetException(new OperationCanceledException("cancelled: the read was stopped"));
            Assert.That(asks.TakeTurn(), Is.True, "a read that failed has ended as well");
        }

        [Test]
        public void ACloseWithNoReadRunningLeavesTheGateOpen()
        {
            var asks = new MovieView.OneAsk();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.Park(null, "SIN_us"); // the view closes holding no read (one that dropped it without Ended)
            asks.NewMovie();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True, "nothing runs, so nothing may hold the next movie back");
        }

        [Test]
        public void TheWatchdogFreesAGateNoReadHoldsButNeverStartsASecondRead()
        {
            var asks = new MovieView.OneAsk();
            var read = new TaskCompletionSource<string>();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.Park(read.Task, "SIN_us");
            asks.NewMovie();
            asks.Want();
            Assert.That(asks.WaitsOnParked, Is.True, "a long parked read is a right wait: the watchdog holds off");
            Assert.That(asks.Unstick(out string waiting), Is.False, "a read still runs: no second one beside it");
            StringAssert.Contains("SIN_us", waiting);
            Assert.That(asks.TakeTurn(), Is.False);
            read.SetResult("cache path");
            Assert.That(asks.WaitsOnParked, Is.False);
            Assert.That(asks.TakeTurn(), Is.True, "the watchdog's ask goes as soon as that read has ended");
            // a gate shut with nothing behind it (a path that took its turn and never began or ended a read)
            asks.NewMovie();
            Assert.That(asks.Unstick(out string state), Is.True);
            StringAssert.Contains("live", state);
            Assert.That(asks.TakeTurn(), Is.True, "asked within the same frame");
            Assert.That(asks.Live, Is.True);
        }

        [Test]
        public void AStockReadThatFailsToStartTwiceFailsTheMovieAndLeavesTheGateOpen()
        {
            var asks = new MovieView.OneAsk();
            var watch = new MovieView.NoPictureWatch();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            Assert.That(MovieView.StockStartFailed(asks, watch), Is.False, "first failure retries once");
            Assert.That(asks.Live, Is.False);
            Assert.That(asks.TakeTurn(), Is.True, "second attempt takes its turn");
            Assert.That(MovieView.StockStartFailed(asks, watch), Is.True, "second failure marks the movie failed");
            Assert.That(asks.Live, Is.False, "gate is open");
            Assert.That(asks.TakeTurn(), Is.False, "no third ask for the same movie");
            asks.NewMovie();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True, "next movie asks freely");
        }

        [Test]
        public void MovieCloseTestZeroStockAsksBlamesTheGateNotTheRead()
        {
            string afterReload = MovieCloseTest.StockAskFault("LCI_us.webm", slowImport: true, reloaded: true, asks: 0, stops: 0);
            Assert.That(afterReload, Does.Contain("gate").And.Contain("never asked"));
            Assert.That(afterReload, Does.Not.Contain("read was slow").And.Not.Contain("left alone"));
            string reloadOnly = MovieCloseTest.StockAskFault("LCI_us.webm", slowImport: false, reloaded: true, asks: 0, stops: 0);
            Assert.That(reloadOnly, Does.Contain("gate").And.Contain("never asked"));
            string slowOnly = MovieCloseTest.StockAskFault("LCI_us.webm", slowImport: true, reloaded: false, asks: 0, stops: 0);
            Assert.That(slowOnly, Does.Contain("gate").And.Contain("never asked"));
            string interrupted = MovieCloseTest.StockAskFault("LCI_us.webm", slowImport: true, reloaded: false, asks: 2, stops: 1);
            Assert.That(interrupted, Does.Contain("read was slow").And.Contain("left alone"));
            Assert.That(MovieCloseTest.StockAskFault("LCI_us.webm", slowImport: true, reloaded: true, asks: 1, stops: 0), Is.Empty);
            Assert.That(MovieCloseTest.StockAskFault("LCI_us.webm", slowImport: false, reloaded: false, asks: 0, stops: 0), Is.Empty);
        }

        [Test]
        public void ASuccessfulReadSatisfiesAnyQueuedWantInsteadOfStartingARedundantRead()
        {
            var asks = new MovieView.OneAsk();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True);
            asks.Want(); // e.g. skip refused or replacement fallback while this movie's read still runs
            Assert.That(asks.TakeTurn(), Is.False);
            asks.Satisfied(); // the running read delivered the stock file
            Assert.That(asks.Live, Is.False);
            Assert.That(asks.TakeTurn(), Is.False, "no redundant second read once the file arrived");
            Assert.That(asks.Count, Is.EqualTo(1));
            asks.NewMovie();
            asks.Want();
            Assert.That(asks.TakeTurn(), Is.True, "next movie asks freely");
        }

        // lane B226: what the native side tells of a read

        [Test]
        public void TheReadsTextIsParsed()
        {
            byte[] Text(string s) => Encoding.ASCII.GetBytes(s);
            var read = MovieReadProgress.Parse(Text("1234567,89101112,1,1,2"), "1234567,89101112,1,1,2".Length);
            Assert.That(read.Done, Is.EqualTo(1234567UL));
            Assert.That(read.Total, Is.EqualTo(89101112UL));
            Assert.That(read.Going, Is.True);
            Assert.That((read.Running, read.Most), Is.EqualTo((1, 2)));
            var over = MovieReadProgress.Parse(Text("99,100,0,0,1"), "99,100,0,0,1".Length);
            Assert.That((over.Done, over.Total, over.Going, over.Running, over.Most), Is.EqualTo((99UL, 100UL, false, 0, 1)));
            Assert.That(over.Empty, Is.False);
            Assert.That(MovieReadProgress.Parse(Text("0,0,0,0,0"), 9), Is.EqualTo(default(MovieReadProgress)));
            Assert.That(default(MovieReadProgress).Empty, Is.True);
            foreach (string bad in new[] { "", "1,2,3", "1,2,3,4,5,6", "a,2,3,4,5", "1;2,3,4,5", "1,2,3,4,x" })
                Assert.That(MovieReadProgress.Parse(Text(bad), bad.Length), Is.EqualTo(default(MovieReadProgress)), $"'{bad}' reads as no read");
            Assert.That(read.ToString(), Is.EqualTo("1234567,89101112,1,1,2"));
        }

        // lane B226: the still card's colours (bytes through Color32) and the reading of the card off the window

        private const int Wide = 1280, High = 720;
        private static readonly Rect CardBox = new Rect(540, 330, 200, 60); // a card's box as the panel gives it
        private static readonly Color32 CardFill = new Color32(13, 36, 45, 242), CardStroke = new Color32(0xf4, 0xf5, 0xec, 255);

        private static Color32[] Window(Color32 fill)
        {
            var pixels = new Color32[Wide * High];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = fill;
            return pixels;
        }

        private static void Put(Color32[] pixels, int x, int y, Color32 colour) => pixels[y * Wide + x] = colour;

        private static void RectOf(Color32[] pixels, int x0, int y0, int x1, int y1, Color32 colour)
        {
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++) Put(pixels, x, y, colour);
        }

        [Test]
        public void TheCardsColoursAreADarkCardLightWritingAndEdgesBetween()
        {
            // in the float colour constructor every byte clamps to 1: a white card with white writing (the lane's first)
            Assert.That(MovieView.CardBack.maxColorComponent, Is.LessThan(.5f));
            Assert.That(MovieView.CardBack.a, Is.GreaterThan(.9f));
            Assert.That(Mathf.Min(MovieView.CardText.r, Mathf.Min(MovieView.CardText.g, MovieView.CardText.b)), Is.GreaterThan(.8f));
            Assert.That(MovieView.CardText.grayscale - MovieView.CardBack.grayscale, Is.GreaterThan(.5f));
            Assert.That(MovieView.CardSide.grayscale, Is.GreaterThan(MovieView.CardBack.grayscale));
            Assert.That(MovieView.CardTop.grayscale, Is.GreaterThan(MovieView.CardSide.grayscale));
        }

        [Test]
        public void AWhiteCardIsReadAsLight()
        {
            var reading = MovieView.CardPicture.Read(Window(new Color32(255, 255, 255, 255)), Wide, High, CardBox);
            Assert.That((reading.Mean, reading.Own, reading.Ink, reading.Black), Is.EqualTo((255f, 255f, 0, false)));
            Assert.That(MovieView.CardPicture.Fault("LCI_us.webm", reading), Does.Contain("light"));
        }

        [Test]
        public void ADarkCardWithoutWritingIsReadAsUnwritten()
        {
            var reading = MovieView.CardPicture.Read(Window(CardFill), Wide, High, CardBox);
            Assert.That(reading.Mean, Is.LessThan(MovieView.CardPicture.MeanMost));
            Assert.That(reading.Ink, Is.EqualTo(0));
            Assert.That(MovieView.CardPicture.Fault("LCI_us.webm", reading), Does.Contain("no writing"));
        }

        [Test]
        public void ADarkCardWithItsNameIsReadAsAFineCard()
        {
            var pixels = Window(new Color32(0, 0, 0, 255));
            // the card, and on it eleven standing strokes for the name's letters
            RectOf(pixels, 540, 330, 740, 390, CardFill);
            for (int letter = 0; letter < 11; letter++) RectOf(pixels, 560 + letter * 14, 352, 566 + letter * 14, 368, CardStroke);
            var reading = MovieView.CardPicture.Read(pixels, Wide, High, CardBox);
            Assert.That(reading.Ink, Is.EqualTo(11 * 6 * 16));
            Assert.That(reading.Black, Is.False);
            Assert.That(MovieView.CardPicture.Fault("LCI_us.webm", reading), Is.EqualTo(""));
        }

        [Test]
        public void TheCardsBoxIsReadTheRightWayUp()
        {
            // a box near the top of the window: the panel counts from the top, the picture from the bottom
            var box = new Rect(540, 100, 200, 60);
            var pixels = Window(new Color32(0, 0, 0, 255));
            RectOf(pixels, 540, 560, 740, 620, CardFill); // the card: picture rows 720 - 160 to 720 - 100
            RectOf(pixels, 600, 570, 610, 586, CardStroke);
            RectOf(pixels, 540, 100, 740, 160, CardStroke); // a light patch where the box would be read the wrong way up
            var reading = MovieView.CardPicture.Read(pixels, Wide, High, box);
            Assert.That(reading.Ink, Is.EqualTo(10 * 16));
            Assert.That(reading.Mean, Is.LessThan(MovieView.CardPicture.MeanMost), "the dark card was read, not the light patch");
        }

        [Test]
        public void TheWritingIsCountedInsideTheCardOnlyAndNotOnItsEdge()
        {
            var pixels = Window(new Color32(0, 0, 0, 255));
            // the card with a light top edge 3 px wide, as its own edge is, and light pixels all round it outside the box
            RectOf(pixels, 540, 330, 740, 390, CardFill);
            RectOf(pixels, 540, 330, 740, 333, CardStroke);
            RectOf(pixels, 530, 320, 750, 330, CardStroke);
            RectOf(pixels, 530, 390, 750, 400, CardStroke);
            var reading = MovieView.CardPicture.Read(pixels, Wide, High, CardBox);
            Assert.That(reading.Ink, Is.EqualTo(0), "the edge and what lies outside the box are not writing");
            Assert.That(reading.Own, Is.EqualTo((13f + 36 + 45) / 3).Within(.01f));
        }

        [Test]
        public void AnEmptyNameIsNoCard()
        {
            var reading = MovieView.CardPicture.Read(Window(CardFill), Wide, High, CardBox);
            Assert.That(MovieView.CardPicture.Fault("", reading), Does.Contain("no name"));
        }

        [Test]
        public void ABlackPictureIsAlwaysAFault()
        {
            var black = MovieView.CardPicture.Read(Window(new Color32(0, 0, 0, 255)), Wide, High, CardBox);
            Assert.That(black.Black, Is.True);
            Assert.That(MovieView.CardPicture.Fault("LCI_us.webm", black), Does.Contain("black"));
        }

        [Test]
        public void ASeekIsInFlightFromWhenItWasAskedForUntilItsOwnTimeIsOver()
        {
            double gate = MovieView.SeekGate.InFlight;
            Assert.That(MovieView.SeekInFlight(10, 10), Is.True, "asked for this very moment");
            Assert.That(MovieView.SeekInFlight(10, 10 + gate / 2), Is.True);
            Assert.That(MovieView.SeekInFlight(10, 10 + gate - .001), Is.True);
            Assert.That(MovieView.SeekInFlight(10, 10 + gate), Is.False, "its own time is over, landed or not");
            Assert.That(MovieView.SeekInFlight(10, 10 + gate * 2), Is.False);
        }

        [Test]
        public void NoSeekAskedForIsNeverInFlight()
        {
            double none = double.NegativeInfinity;
            Assert.That(MovieView.SeekInFlight(none, 0), Is.False);
            Assert.That(MovieView.SeekInFlight(none, 1e9), Is.False);
            Assert.That(MovieView.SeekInFlight(none, double.NaN), Is.False, "no wall time is no seek");
        }

        [Test]
        public void ASeekThatLandedIsNotInFlightHoweverSoonThePlayerQuits()
        {
            // the view forgets the time of a seek once the decoder reports it landed
            double issued = 10;
            Assert.That(MovieView.SeekInFlight(issued, 10.05), Is.True);
            issued = double.NegativeInfinity;
            Assert.That(MovieView.SeekInFlight(issued, 10.05), Is.False);
            // a later seek asked for is in flight by its own time
            issued = 10.06;
            Assert.That(MovieView.SeekInFlight(issued, 10.10), Is.True);
        }

        /// <summary>A quit over a movie as <c>MovieView.QuitOverMovie</c> goes it, frame by frame, on the view's own
        /// <see cref="MovieView.QuitWait"/>: asked at <paramref name="asked"/> while the seek asked for at
        /// <paramref name="issued"/> is unlanded (negative infinity: none), which the decoder reports landed at
        /// <paramref name="landed"/> (infinity: never, as when the movie went meanwhile and stopped the decoder with
        /// it). Says when the decoder is stopped, how long the player runs on after that stop, and whether a seek was
        /// asked for when the quit was.</summary>
        private static (double StoppedAt, double Settle, bool Sought) QuitOver(double asked, double issued, double landed)
        {
            long lands = 0;
            var wait = new MovieView.QuitWait(issued, lands, asked);
            double now = asked;
            while (wait.Waiting(now, lands))
            {
                now += Step;
                if (now >= landed) lands++; // the decoder reports that the seek landed
            }
            return (now, wait.Settle(lands), wait.Sought);
        }

        [Test]
        public void ASeekInFlightWhenThePlayerQuitsIsWaitedForAndTheQuitFollowsTheNextFrame()
        {
            // the lane's runs: the seek waited for, the decoder stopped, the quit on the next frame, 5 of 5 ended
            foreach (double landsIn in new[] { .05, .4, .8 })
            {
                var (stoppedAt, settle, sought) = QuitOver(asked: 100, issued: 99.9, landed: 100 + landsIn);
                Assert.That(sought, Is.True);
                Assert.That(stoppedAt, Is.EqualTo(100 + landsIn).Within(Step + 1e-9), $"a seek landing after {landsIn} s");
                Assert.That(settle, Is.Zero, "the stop every movie's end makes: nothing waits after it");
            }
        }

        [Test]
        public void ASlowSeekIsWaitedForPastItsOwnSecondUntilItLands()
        {
            // lane B229: a slow machine's seek lands after its own second. Before, the quit gave up on it there: the
            // decoder was stopped with it still in flight, the way that did not end the player (0 of 4). The seek is
            // waited for until it lands or `QuitSeekMost` after it was asked.
            double gate = MovieView.SeekGate.InFlight, most = MovieView.QuitSeekMost;
            Assert.That(most, Is.GreaterThan(gate), "a slow seek is waited for past its own second");
            // (when it was asked for, when it lands): 0.8 s old at the quit, landing 1.5 s after it was asked;
            // young, landing 2.7 s after it was asked; landing a frame before the cap
            foreach (var (issued, lands) in new[] { (99.2, 100.7), (99.9, 102.6), (99.99, 102.98) })
            {
                var (stoppedAt, settle, sought) = QuitOver(asked: 100, issued, landed: lands);
                Assert.That(sought, Is.True);
                Assert.That(stoppedAt, Is.EqualTo(lands).Within(Step + 1e-9), $"a seek asked at {issued}, landing at {lands}");
                Assert.That(settle, Is.Zero, "the seek landed: the stop every movie's end makes, nothing waits after it");
            }
        }

        [Test]
        public void ASeekTheDecoderNeverReportsLandedEndsTheWaitAtItsCapAndThePlayerSettlesAfterTheStop()
        {
            double gate = MovieView.SeekGate.InFlight, most = MovieView.QuitSeekMost, settle = MovieView.QuitSettle;
            Assert.That(settle, Is.InRange(.2, .5), "the wait lane B226 measured: stopped and quit on the next frame 0 of 4 ended, this much later 10 of 10");
            foreach (double before in new[] { .05, .3, .9 })
            {
                // asked for `before` seconds before the quit; it never lands, or lands only once its cap is over
                foreach (double landsAt in new[] { double.PositiveInfinity, 100 - before + most + .5 })
                {
                    var (stoppedAt, settleFor, _) = QuitOver(asked: 100, issued: 100 - before, landed: landsAt);
                    Assert.That(stoppedAt, Is.EqualTo(100 - before + most).Within(Step + 1e-9), "the wait is the seek's cap, none longer");
                    Assert.That(settleFor, Is.EqualTo(settle), "the decoder is stopped with the seek never reported landed");
                }
            }
            // so a quit holds the player no longer than the cap and the settle
            Assert.That(most + settle, Is.LessThanOrEqualTo(MovieView.QuitBound));
        }

        [Test]
        public void ASeekOlderThanItsOwnTimeWhenThePlayerQuitsIsNotWaitedForOnlySettled()
        {
            double settle = MovieView.QuitSettle;
            // asked 2 s before the quit and never reported landed: given up on at once, as before lane B229 (the
            // view would be asking for another seek by then)
            var (atOnce, settleStale, soughtStale) = QuitOver(asked: 100, issued: 98, landed: double.PositiveInfinity);
            Assert.That(soughtStale, Is.True);
            Assert.That(atOnce, Is.EqualTo(100));
            Assert.That(settleStale, Is.EqualTo(settle));
        }

        [Test]
        public void WithNoSeekAskedForTheDecoderIsStoppedAtOnce()
        {
            double none = double.NegativeInfinity;
            var (stoppedAt, settle, sought) = QuitOver(asked: 100, issued: none, landed: none);
            Assert.That(sought, Is.False);
            Assert.That(stoppedAt, Is.EqualTo(100), "no frame is waited");
            Assert.That(settle, Is.Zero);
            Assert.That(new MovieView.QuitWait(double.NaN, 0, 100).Settle(0), Is.Zero, "no wall time is no seek");
        }

        [Test]
        public void ASecondQuitIsLeftToTheFirstForAsLongAsItsWaitCanLastAndNoLonger()
        {
            double asked = 100;
            double limit = MovieView.QuitBound; // the seek's cap, the settle and a tenth of a second for the frames
            // a second coroutine would find the seek forgotten and quit on the next frame, inside the first one's settle
            Assert.That(MovieView.QuitUnderWay(asked, asked), Is.True);
            Assert.That(MovieView.QuitUnderWay(asked, asked + limit - .001), Is.True);
            Assert.That(MovieView.QuitUnderWay(asked, asked + limit + .001), Is.False, "no wait of the first lasts this long");
            Assert.That(MovieView.QuitUnderWay(double.NegativeInfinity, asked), Is.False, "never asked");
            // so the limit covers the whole wait of a quit whose seek never lands
            var (stoppedAt, settleFor, _) = QuitOver(asked, asked - .001, double.PositiveInfinity);
            Assert.That(stoppedAt + settleFor, Is.LessThanOrEqualTo(asked + limit - .08), "a frame step of margin at least");
            Assert.That(stoppedAt + settleFor + 2 * Step, Is.LessThan(asked + limit), "frames of margin");
        }

        [Test]
        public void AQuitRightAfterADecoderWasStoppedWithASeekInFlightWaitsTheRestOfTheSettle()
        {
            // lane B226's review, follow-up 3: a movie that closed by itself with a seek in flight, and a quit within
            // 0.25 s of it. The decoder is no longer busy, but the settle since that stop is not over.
            double settle = MovieView.QuitSettle, none = double.NegativeInfinity;
            Assert.That(MovieView.SettleLeft(none, 0), Is.Zero, "never stopped so");
            Assert.That(MovieView.SettleLeft(none, 1e9), Is.Zero);
            Assert.That(MovieView.SettleLeft(10, 10), Is.EqualTo(settle).Within(1e-9), "at the stop: the whole settle");
            Assert.That(MovieView.SettleLeft(10, 10 + settle / 2), Is.EqualTo(settle / 2).Within(1e-9));
            Assert.That(MovieView.SettleLeft(10, 10 + settle), Is.Zero, "the settle is over");
            Assert.That(MovieView.SettleLeft(10, 10 + 5), Is.Zero);
        }

        [Test]
        public void AStopWithAnyUnlandedSeekHoweverOldIsWaitedForByAQuitRightAfterIt()
        {
            // lane B229's review: the view's stop (a skip, the movie's end, a stalled decoder) noted a seek only while it
            // was in flight by its own time (under SeekGate.InFlight). The quit's own settle judges a seek by its landing
            // alone, so on a slow machine a seek older than that second was stopped with and not noted: a quit within
            // QuitSettle of that stop went at once (lane B226: stopped so and quit on the next frame, 0 of 4 ended)
            double none = double.NegativeInfinity, settle = MovieView.QuitSettle;
            // a young seek: as before
            Assert.That(MovieView.SeekStoppedAt(9.95, 10), Is.EqualTo(10));
            // a slow machine's: asked 2 s before the stop and never reported landed. Its own time is over, and the
            // quit's own settle still counts it in flight at its stop
            Assert.That(MovieView.SeekInFlight(8, 10), Is.False, "the gate's time is over");
            Assert.That(new MovieView.QuitWait(8, 0, 9).Settle(0), Is.EqualTo(settle), "the quit's own settle waits");
            Assert.That(MovieView.SeekStoppedAt(8, 10), Is.EqualTo(10), "so another hand's stop is noted too, and a quit right after it waits");
            double stoppedAt = MovieView.SeekStoppedAt(8, 10);
            Assert.That(MovieView.SettleLeft(stoppedAt, 10), Is.EqualTo(settle).Within(1e-9));
            Assert.That(MovieView.SettleLeft(stoppedAt, 10 + settle / 2), Is.EqualTo(settle / 2).Within(1e-9));
            Assert.That(MovieView.SettleLeft(stoppedAt, 10 + settle), Is.Zero, "the settle is over");
            // no seek unlanded at the stop (none asked for, or the last one landed): nothing to wait for
            Assert.That(MovieView.SeekStoppedAt(none, 10), Is.EqualTo(none));
            Assert.That(MovieView.SeekStoppedAt(double.NaN, 10), Is.EqualTo(none), "no wall time is no seek");
            Assert.That(MovieView.SettleLeft(MovieView.SeekStoppedAt(none, 10), 10), Is.Zero);
            // and the hook's judgement of a quit from outside at such a stop: refused, not at once
            Assert.That(MovieView.OutsideQuit(decoderBusy: false, stoppedAt, askedAt: none, attempts: 0, canWait: true, hookOff: false, now: 10 + settle / 4), Is.Empty);
        }

        [Test]
        public void TheViewsOwnQuitIsLetThroughForTwoFramesAndNoLonger()
        {
            // lane B229's review: the player raises the hook for the view's own Application.Quit off the script's stack,
            // so the hook lets that call through by a flag. It is judged again from the third frame: should another hook
            // have refused the quit, the player still runs, and a later ask from outside must not be let through for good
            Assert.That(MovieView.OwnQuitBeingAsked(10, 10), Is.True, "asked this frame");
            Assert.That(MovieView.OwnQuitBeingAsked(10, 11), Is.True, "or the frame after");
            Assert.That(MovieView.OwnQuitBeingAsked(10, 12), Is.False, "two frames later the player still runs: another hook refused it");
            Assert.That(MovieView.OwnQuitBeingAsked(10, 1000), Is.False);
            Assert.That(MovieView.OwnQuitBeingAsked(10, 9), Is.False, "no frame runs backwards");
        }

        [Test]
        public void AQuitFromOutsideWithNoMovieGoesThroughAtOnce()
        {
            // lane B229: with no movie, quitting is exactly as before the lane
            double none = double.NegativeInfinity;
            string why = MovieView.OutsideQuit(decoderBusy: false, stoppedAt: none, askedAt: none, attempts: 0, canWait: true, hookOff: false, now: 100);
            Assert.That(why, Does.StartWith("let through at once"));
            // whatever else is true of the view: quits already begun, one under way
            Assert.That(MovieView.OutsideQuit(false, none, 99.5, 5, false, false, 100), Does.StartWith("let through at once"));
            // the check's A/B: with the hook off every quit goes through as it is
            Assert.That(MovieView.OutsideQuit(true, none, none, 0, true, hookOff: true, 100), Does.Contain("--movie-quit-hook=off"));
        }

        [Test]
        public void AQuitFromOutsideOverAMovieIsRefusedAndAGameQuitUnderWayIsLeftToIt()
        {
            double none = double.NegativeInfinity;
            Assert.That(MovieView.OutsideQuit(true, none, none, 0, true, false, 100), Is.Empty, "refused: a quit over the movie is begun");
            // a decoder stopped with a seek in flight a moment ago is a movie's decoder still
            Assert.That(MovieView.OutsideQuit(false, 99.9, none, 0, true, false, 100), Is.Empty);
            Assert.That(MovieView.OutsideQuit(false, 99.7, none, 0, true, false, 100), Does.StartWith("let through"), "the settle is over");
            // a second ask while the first is under way: refused again, begun nothing
            Assert.That(MovieView.OutsideQuit(true, none, 99.5, 1, true, false, 100), Is.Empty);
        }

        [Test]
        public void TheHookNeverRefusesForGood()
        {
            double none = double.NegativeInfinity, asked = 100;
            // after the most quits begun over one movie the next ask goes through as it is
            for (int attempts = 0; attempts < MovieView.QuitAttemptsMost; attempts++)
                Assert.That(MovieView.OutsideQuit(true, none, none, attempts, true, false, asked), Is.Empty, $"attempt {attempts}");
            string last = MovieView.OutsideQuit(true, none, none, MovieView.QuitAttemptsMost, true, false, asked);
            Assert.That(last, Does.StartWith("let through as it is").And.Contain($"{MovieView.QuitAttemptsMost} quits"));
            // a view that cannot run the wait lets the quit go
            Assert.That(MovieView.OutsideQuit(true, none, none, 0, canWait: false, false, asked), Does.StartWith("let through as it is"));
            // a quit is under way only for as long as its wait can last
            double bound = MovieView.QuitBound;
            Assert.That(MovieView.QuitUnderWay(asked, asked + bound - .001), Is.True);
            Assert.That(MovieView.QuitUnderWay(asked, asked + bound + .001), Is.False, "no wait of the first lasts this long");
            // and the bound covers the longest wait: the seek's cap, the settle and the frames' tenth
            Assert.That(MovieView.QuitBound, Is.EqualTo(MovieView.QuitSeekMost + MovieView.QuitSettle + .1).Within(1e-9));
        }

        [Test]
        public void AQuitTheHookBeganEndsWith1WhenTheRunLoggedAFailingSelfTestElse0()
        {
            // lane B229: a script's raw Application.Quit over a movie is begun again by the hook, and the code it asked
            // for is gone (measured: asked 1, ended 0). A failing check must never end with 0.
            Assert.That(MovieView.OutsideExitCode(failed: true), Is.EqualTo(1));
            Assert.That(MovieView.OutsideExitCode(failed: false), Is.EqualTo(0), "a window's close: the code it had before");
        }

        [Test]
        public void AFailingVerdictLineIsKnownWhateverItsKindAndAPassingOneIsNot()
        {
            // the self-tests' own forms: Debug.LogError($"ffx selftest: FAIL ({why})") and a message with a name in front
            Assert.That(MovieView.IsFailVerdict("ffx selftest: FAIL (selftest-movie-close: the player was still running)"), Is.True);
            Assert.That(MovieView.IsFailVerdict("ffx selftest: FAIL"), Is.True, "no why");
            Assert.That(MovieView.IsFailVerdict("[ffx selftest: FAIL] x=1"), Is.True, "only contained");
            Assert.That(MovieView.IsFailVerdict("selftest movie: ffx selftest: FAIL (x)"), Is.True);
            // not verdicts: a passing line, a line that only says fail in other words, and one that says a FAIL line was
            // looked for (the check's own text) but has none in the verdict's own words
            Assert.That(MovieView.IsFailVerdict("ffx selftest: PASS (42 checks)"), Is.False);
            Assert.That(MovieView.IsFailVerdict("ffx: the game thread ended: failed"), Is.False);
            Assert.That(MovieView.IsFailVerdict(""), Is.False);
            Assert.That(MovieView.IsFailVerdict("ffx selftest failed"), Is.False);
            Assert.That(MovieView.IsFailVerdict("ffx selftest: failed (x)"), Is.False);
            Assert.That(MovieView.IsFailVerdict("ffx selftest: Fail (x)"), Is.False, "a verdict is upper case");
            Assert.That(MovieView.IsFailVerdict("ffx selftest: FAILED (x)"), Is.False, "and on its own");
            Assert.That(MovieView.IsFailVerdict("FFXU SELFTEST first-run FAIL (x)"), Is.True, "the player's other name, in upper case");
        }

        [Test]
        public void AFailingVerdictIsKnownByItsWordsWhateverTheCheckCallsItself()
        {
            // lane B229's review: the rule knew one spelling (ffx selftest: FAIL), and 53 of the 107 files that keep a raw
            // Application.Quit write their failing verdict another way: these are the checks' own forms
            string[] failing =
            {
                "ffx selftest room-warp FAIL: map 12 refused",
                "ffx selftest: msg-skip FAIL: 3 of 9 held",
                "ffx selftest kernel-text-editor: FAIL (a pin was not bounded)",
                "ffx selftest blitz: FAIL (why)",
                "ffx selftest model-closeups: FAIL (why)",
                "ffx selftest operations-layout: FAIL 3 rows",
                "ffx map: FAIL (why)",
                "ffx click-move FAIL: Tidus stood still",
                "ffx pc-menu bench: FAIL (p99 9.4 ms)",
                "ffx alloc-counter: planted-check FAIL (1,968 B)",
                "ffx sandbox: FAIL (note)",
                "FFXU ssao self-test: FAIL (why)",
                "FFXU SELFTEST first-run FAIL (why)",
                "ffx fx: 2 checks\n  FAIL: a burst was not drawn\nFAIL (note)",
                "ffx selftest: FAIL (a report)\n  FAIL: timed out entering battle (in a room)",
            };
            foreach (string line in failing) Assert.That(MovieView.IsFailVerdict(line), Is.True, line);
            // passing lines pass whatever they say after their verdict: a picture named for a failing one, a summary
            string[] passing =
            {
                "ffx selftest room-warp PASS: 12 maps",
                "ffx selftest: msg-skip PASS: 9 of 9 held",
                "ffx selftest overdrive: PASS (pictures in /tmp/gear-od-FAIL-Remastered.png)",
                "ffx selftest: PASS (3 PASS, 0 FAIL)",
                "ffx census: PASS 329 FAIL 0",
                "ffx fx: 2 checks\n  OK: every burst drawn\nPASS (note)",
                "ffx: movies: quit asked from outside (close): refused: a movie's decoder is busy (a failing self-test line was logged: no)",
            };
            foreach (string line in passing) Assert.That(MovieView.IsFailVerdict(line), Is.False, line);
            Assert.That(MovieView.IsFailVerdict("FAIL: room never changed (another tool's line)"), Is.False, "not the player's line");
            Assert.That(MovieView.IsFailVerdict(null), Is.False);
        }

        [Test]
        public void ARawQuitOverAMovieIsRefusedAndBegunAgainWithTheRunsOwnExitCode()
        {
            // the chain of the hook at a script's raw quit over a movie: refused, and begun with the code of the verdict
            double none = double.NegativeInfinity, now = 100;
            bool decoderBusy = true;
            bool failed = MovieView.IsFailVerdict("ffx selftest: FAIL (a check: it failed)");
            string why = MovieView.OutsideQuit(decoderBusy, none, none, 0, canWait: true, hookOff: false, now);
            Assert.That(why, Is.Empty, "refused: the quit over the movie is begun");
            Assert.That(MovieView.OutsideExitCode(failed), Is.EqualTo(1));
            failed = MovieView.IsFailVerdict("ffx selftest: PASS (a check)");
            Assert.That(MovieView.OutsideExitCode(failed), Is.EqualTo(0));
            // with the hook off the raw quit goes through as it is, on its own code, as before the lane
            Assert.That(MovieView.OutsideQuit(decoderBusy, none, none, 0, true, hookOff: true, now), Does.Contain("let through as it is"));
            // and with no busy decoder it is let through at once, on its own code
            Assert.That(MovieView.OutsideQuit(false, none, none, 0, true, false, now), Does.StartWith("let through at once"));
        }

        [Test]
        public void BootCurtainYieldsToAShowingMovie()
        {
            Assert.That(OpeningView.ShouldShowCurtain(revealed: false, movieShowing: false), Is.True, "unrevealed room without a movie stays covered");
            Assert.That(OpeningView.ShouldShowCurtain(revealed: false, movieShowing: true), Is.False, "a showing movie or still card must not be hidden behind the boot curtain");
            Assert.That(OpeningView.ShouldShowCurtain(revealed: true, movieShowing: false), Is.False, "revealed room stays uncovered");
            Assert.That(OpeningView.ShouldShowCurtain(revealed: true, movieShowing: true), Is.False);
        }

        [Test]
        public void FrameWorkersDefaultCountIsBounded()
        {
            Assert.That(FrameWorkers.DefaultWorkerCount(1), Is.EqualTo(2));
            Assert.That(FrameWorkers.DefaultWorkerCount(2), Is.EqualTo(2));
            Assert.That(FrameWorkers.DefaultWorkerCount(4), Is.EqualTo(2));
            Assert.That(FrameWorkers.DefaultWorkerCount(6), Is.EqualTo(3));
            Assert.That(FrameWorkers.DefaultWorkerCount(8), Is.EqualTo(4));
            Assert.That(FrameWorkers.DefaultWorkerCount(32), Is.EqualTo(4));
        }

        [Test]
        public void FrameWorkersRunOffTheDotNetThreadPoolEvenWhenItIsStarved()
        {
            using var pool = new FrameWorkerPool(2, "test frame worker");
            // Saturate the .NET ThreadPool with blocking tasks; never dispose the gate in case a queued task wakes late.
            var release = new ManualResetEventSlim(false);
            try
            {
                for (int i = 0; i < 64; i++)
                    Task.Run(() => release.Wait());

                bool ranOnThreadPool = true;
                var work = pool.Run(() =>
                {
                    ranOnThreadPool = Thread.CurrentThread.IsThreadPoolThread;
                    return 42;
                });
                Assert.That(work.Wait(2000), Is.True, "FrameWorkerPool must finish promptly even while the .NET ThreadPool is saturated");
                Assert.That(work.Result, Is.EqualTo(42));
                Assert.That(ranOnThreadPool, Is.False, "FrameWorkerPool work must run on a dedicated thread, not a ThreadPool thread");
            }
            finally
            {
                release.Set();
            }
        }

        [Test]
        public void FrameWorkersRunInParallelAndPropagateExceptionsAndCancellation()
        {
            using var pool = new FrameWorkerPool(2, "test frame worker");
            using var barrier = new Barrier(2);
            var a = pool.Run(() => { barrier.SignalAndWait(2000); return 1; });
            var b = pool.Run(() => { barrier.SignalAndWait(2000); return 2; });
            Assert.That(Task.WaitAll(new Task[] { a, b }, 3000), Is.True, "two workers must run concurrently");
            Assert.That(a.Result + b.Result, Is.EqualTo(3));

            var faulted = pool.Run<int>(() => throw new InvalidOperationException("boom"));
            var ex = Assert.Throws<AggregateException>(() => faulted.Wait(2000));
            Assert.That(ex!.InnerException, Is.TypeOf<InvalidOperationException>());

            using var preCancelled = new CancellationTokenSource();
            preCancelled.Cancel();
            var cancelled = pool.Run(() => 99, preCancelled.Token);
            Assert.That(cancelled.IsCanceled, Is.True);

            // An unrelated OperationCanceledException (not matching this task's token) faults the task, matching Task.Run.
            using var other = new CancellationTokenSource();
            other.Cancel();
            var unrelatedOce = pool.Run<int>(() => { other.Token.ThrowIfCancellationRequested(); return 0; });
            var oceEx = Assert.Throws<AggregateException>(() => unrelatedOce.Wait(2000));
            Assert.That(oceEx!.InnerException, Is.TypeOf<OperationCanceledException>());
            Assert.That(unrelatedOce.IsFaulted, Is.True);
        }

        [Test]
        public void FrameWorkersDoNotCompleteRunningTaskOnCancelAndCancelQueuedTasksPromptly()
        {
            // Single worker so we can deterministically hold one task running while another waits in the queue.
            using var pool = new FrameWorkerPool(1, "test frame worker");
            using var entered = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            using var runningCts = new CancellationTokenSource();
            using var queuedCts = new CancellationTokenSource();

            var running = pool.Run(() =>
            {
                entered.Set();
                release.Wait(2000);
                runningCts.Token.ThrowIfCancellationRequested();
                return 7;
            }, runningCts.Token);

            Assert.That(entered.Wait(2000), Is.True, "first task must start running");

            bool queuedRan = false;
            var queued = pool.Run(() => { queuedRan = true; return 11; }, queuedCts.Token);

            // Canceling the queued task completes it immediately without running its delegate.
            queuedCts.Cancel();
            Assert.That(queued.IsCanceled, Is.True, "queued task must cancel promptly");

            // Canceling the already-running task must NOT mark it completed while its delegate is still executing
            // (callers such as FoliageRuntime.DisposeStaged rely on IsCompleted meaning the worker has exited).
            runningCts.Cancel();
            Assert.That(running.IsCompleted, Is.False, "running task must stay incomplete until its delegate exits");

            release.Set();
            try { running.Wait(2000); } catch (AggregateException) { }
            Assert.That(running.IsCanceled, Is.True, "running task transitions to Canceled once it throws OCE for its token");
            Assert.That(queuedRan, Is.False, "canceled queued delegate must never run");

            // A running task that does not throw on cancellation finishes with its result, matching Task.Run.
            entered.Reset();
            release.Reset();
            using var ignoreCts = new CancellationTokenSource();
            var nonCooperative = pool.Run(() =>
            {
                entered.Set();
                release.Wait(2000);
                return 123;
            }, ignoreCts.Token);
            Assert.That(entered.Wait(2000), Is.True);
            ignoreCts.Cancel();
            Assert.That(nonCooperative.IsCompleted, Is.False);
            release.Set();
            Assert.That(nonCooperative.Wait(2000), Is.True);
            Assert.That(nonCooperative.IsCompletedSuccessfully, Is.True);
            Assert.That(nonCooperative.Result, Is.EqualTo(123));
        }

        [Test]
        public void FrameWorkerPoolDisposeCancelsUnstartedQueuedItems()
        {
            var pool = new FrameWorkerPool(1, "test frame worker");
            using var entered = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);
            var blocker = pool.Run(() => { entered.Set(); release.Wait(2000); return 3; });
            Assert.That(entered.Wait(2000), Is.True);

            bool pendingRan = false;
            var pending = pool.Run(() => { pendingRan = true; return 4; });

            var disposeTask = Task.Run(() => pool.Dispose());
            // Pending item is canceled as soon as Dispose drains the queue (before blocker exits).
            Assert.That(SpinWait.SpinUntil(() => pending.IsCanceled, 2000), Is.True, "Dispose must cancel unstarted queued items");
            release.Set();
            Assert.That(disposeTask.Wait(2000), Is.True, "Dispose must join active worker cleanly");
            Assert.That(blocker.IsCompletedSuccessfully, Is.True);
            Assert.That(pendingRan, Is.False, "canceled queued item must not run");
            Assert.That(pool.Run(() => 5).IsCanceled, Is.True, "submitting after Dispose returns a canceled task");
        }
    }
}
