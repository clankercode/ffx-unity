// FFXU (lane B467, selftest-rates): how fast the player was running, said once by every failing check.
#nullable enable
using System;
using System.Collections;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The arithmetic of the rates line, with no Unity in it. <see cref="Start"/> takes the first reading and
    /// <see cref="Sample"/> adds one whenever at least <see cref="Interval"/> seconds have passed since the last,
    /// into a fixed ring: nothing is allocated after construction. The queries (<see cref="Recent"/>,
    /// <see cref="SinceStart"/>, <see cref="Line"/>) take "now" as arguments and keep nothing. A reading is the
    /// player's wall clock, Unity's frame count and the game's update number.
    /// </summary>
    internal sealed class RateMeter
    {
        /// <summary>The least time between two readings.</summary>
        public const double Interval = 1.0;

        /// <summary>How far back the recent rates reach: past a slow stretch or a room load, short enough to differ
        /// from the whole run.</summary>
        public const double Window = 10.0;

        // The readings younger than the window are at most ten (one a second); the next older one is where a window
        // begins, and one more is spare.
        public const int Capacity = 12;

        private struct Reading
        {
            public double Time;
            public long Frames;
            public long Updates; // counted on past a load, where the game's update number begins again
        }

        private readonly Reading[] _readings = new Reading[Capacity];
        private Reading _first, _last;
        private long _updateBase;
        private long _lastUpdates; // the game's own update number at the last reading
        private int _count;
        private int _next; // where the next reading goes
        private bool _started;

        public int Count => _count;

        public void Start(double now, long frames, long updates)
        {
            _started = true;
            _count = 0;
            _next = 0;
            _updateBase = 0;
            _lastUpdates = updates;
            _first = _last = new Reading { Time = now, Frames = frames, Updates = updates };
            Keep(_last);
        }

        /// <summary>Keeps a reading when <see cref="Interval"/> seconds have passed since the last one; says
        /// whether it did.</summary>
        public bool Sample(double now, long frames, long updates)
        {
            if (!_started || !(now - _last.Time >= Interval)) return false;
            if (updates < _lastUpdates) _updateBase += _lastUpdates; // a load: the update number began again
            _lastUpdates = updates;
            _last = new Reading { Time = now, Frames = frames, Updates = _updateBase + updates };
            Keep(_last);
            return true;
        }

        /// <summary>The rates over the whole run, from the first reading.</summary>
        public Rates SinceStart(double now, long frames, long updates)
        {
            if (!_started) return default;
            return Rate(_first, At(now, frames, updates));
        }

        /// <summary>The rates over the last <see cref="Window"/> seconds; a run younger than that measures from its
        /// first reading.</summary>
        public Rates Recent(double now, long frames, long updates)
        {
            if (!_started) return default;
            // The newest reading Window seconds old or more.
            int i = 0;
            while (i < _count - 1 && !(now - _readings[Slot(i)].Time >= Window)) i++;
            return Rate(_readings[Slot(i)], At(now, frames, updates));
        }

        public string Line(double now, long frames, long updates)
            => SelfTestRates.Prefix + SelfTestRates.Text(
                Recent(now, frames, updates), SinceStart(now, frames, updates));

        /// <summary>Rates over <see cref="Seconds"/>: zero seconds when nothing was measured.</summary>
        public readonly struct Rates
        {
            public readonly double Seconds, UpdatesPerSecond, FramesPerSecond;

            public Rates(double seconds, double updatesPerSecond, double framesPerSecond)
            {
                Seconds = seconds;
                UpdatesPerSecond = updatesPerSecond;
                FramesPerSecond = framesPerSecond;
            }
        }

        private void Keep(Reading reading)
        {
            _readings[_next] = reading;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        // The ring slot of the reading `age` places from the newest (0).
        private int Slot(int age) => (_next + Capacity - 1 - age) % Capacity;

        // The reading a query ends at. A load that began the update number again counts here as Sample counts it,
        // and nothing is kept: the next Sample finds it again.
        private Reading At(double now, long frames, long updates) => new Reading
        {
            Time = now,
            Frames = frames,
            Updates = (updates < _lastUpdates ? _updateBase + _lastUpdates : _updateBase) + updates
        };

        private static Rates Rate(Reading begin, Reading end)
        {
            double seconds = end.Time - begin.Time;
            if (!(seconds > 0)) return default;
            return new Rates(seconds, (end.Updates - begin.Updates) / seconds, (end.Frames - begin.Frames) / seconds);
        }
    }

    /// <summary>
    /// Lane B467 (selftest-rates): the one <see cref="RateMeter"/> of a check run, and the line it writes when the
    /// run fails. The B456 review: the save 72 skip self-test timed out on wall time while the player drew at about
    /// 1.3 fps on a busy box, and its FAIL line gave no hint that the box, not the game, had stalled. So
    /// <see cref="SelfTestExit.Quit"/> with a non-zero code logs
    /// <c>ffx selftest rates: updates/s N, fps N, over the last S s (and since start: updates/s N, fps N over S s)</c>
    /// before the player quits: one place, so every failing self-test, bench and shot has it.
    /// <para>A coroutine on the game host takes a reading once a second. It runs only in a check run
    /// (<see cref="IsCheckRun"/>): a player's own launch runs nothing of this.</para>
    /// </summary>
    internal static class SelfTestRates
    {
        /// <summary>Not <c>ffx selftest: </c>, which the release and sweep tools grep for PASS and FAIL
        /// verdicts.</summary>
        internal const string Prefix = "ffx selftest rates: ";

        private static RateMeter? _meter;
        private static bool _logged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            GameHost? host = GameHost.Instance;
            if (!IsCheckRun(Environment.GetCommandLineArgs()) || host == null) return;
            Start(Time.realtimeSinceStartupAsDouble, Time.frameCount, Updates());
            host.StartCoroutine(EverySecond());
        }

        private static IEnumerator EverySecond()
        {
            var wait = new WaitForSecondsRealtime((float)RateMeter.Interval);
            while (true)
            {
                yield return wait;
                Sample(Time.realtimeSinceStartupAsDouble, Time.frameCount, Updates());
            }
        }

        // The game's update number; 0 until the game runs (the native side answers -1 without a game).
        private static long Updates() => Math.Max(0, GameHost.Instance?.Game?.SnapshotUpdate ?? -1);

        /// <summary>
        /// The line of a failing run, for <see cref="SelfTestExit.Quit"/>. Once per process (a fallback's second
        /// failing quit does not repeat it), and it must never keep a failing run from quitting: what goes wrong
        /// here is said in the line, not thrown.
        /// </summary>
        internal static void LogFailingRun()
        {
            try
            {
                LogFailingRun(Time.realtimeSinceStartupAsDouble, Time.frameCount, Updates());
            }
            catch (Exception e)
            {
                Debug.Log(Prefix + "not measured (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        internal static void LogFailingRun(double now, long frames, long updates)
        {
            if (_logged) return;
            _logged = true;
            Debug.Log(FailingLine(now, frames, updates));
        }

        internal static string FailingLine(double now, long frames, long updates)
            => _meter != null ? _meter.Line(now, frames, updates) : Prefix + "not measured (this run kept no readings)";

        /// <summary>The line without its prefix, whatever the culture.</summary>
        internal static string Text(RateMeter.Rates recent, RateMeter.Rates whole) => FormattableString.Invariant(
            $"updates/s {recent.UpdatesPerSecond:F1}, fps {recent.FramesPerSecond:F1}, over the last {recent.Seconds:F1} s")
            + FormattableString.Invariant(
            $" (and since start: updates/s {whole.UpdatesPerSecond:F1}, fps {whole.FramesPerSecond:F1} over {whole.Seconds:F1} s)");

        /// <summary>
        /// Whether a command line runs a check: a run that ends the player itself, through <see cref="SelfTestExit.Quit"/>.
        /// Boot's one list of them and the picture and timing checks <see cref="BackgroundPolicy.IsCheckRun"/> names with it
        /// (<see cref="BackgroundPolicy.CheckFlags"/>, <see cref="Setup.LoadingScreen.PictureFlags"/>), and
        /// <see cref="OwnFlagChecks"/>: the checks that end the player but start with a flag of their own, read as the
        /// player reads a flag (<see cref="IsFlag"/>). A player's own launch has none of these, and keeps no readings.
        /// </summary>
        internal static bool IsCheckRun(string[] args)
        {
            if (BackgroundPolicy.IsCheckRun(args)) return true;
            foreach (string arg in args)
                foreach (string flag in OwnFlagChecks)
                    if (IsFlag(arg, flag)) return true;
            return false;
        }

        /// <summary>
        /// Whether <paramref name="arg"/> is the flag <paramref name="flag"/> itself, alone (<c>--shadow</c>,
        /// <c>GameSettings.Flag</c>) or with a value (<c>--loading-check=DIR</c>, <c>GameSettings.Arg</c>), and not one
        /// that only begins with its name: <c>--shadows-keep-cards</c> is an option a developer may give an ordinary run,
        /// and <c>--shadow-cost</c> one of the shadow self-test, which <c>--selftest-shadows</c> starts. A match by
        /// prefix took those for the harness and ran the meter in a run that is no check.
        /// </summary>
        private static bool IsFlag(string arg, string flag) =>
            arg.StartsWith(flag, StringComparison.Ordinal)
            && (arg.Length == flag.Length || (arg.Length > flag.Length && arg[flag.Length] == '='));

        /// <summary>
        /// Checks that end the player themselves, through <see cref="SelfTestExit.Quit"/>, but start with a flag of their own:
        /// <c>--selftest-firstrun</c>, left out of Boot's list because it drives the real setup flow (GameHost.IsToolRun says the
        /// same), and five that are in none of the three lists (the last, B587's airship top-menu mouse). Before the review
        /// of lane B467 the meter knew Boot's list only,
        /// so a failing run of one of these said "not measured". A source test keeps the class whole: a start-up hook that
        /// starts a check with a flag the meter does not know fails it.
        /// </summary>
        private static readonly string[] OwnFlagChecks =
            { "--selftest-firstrun", "--farplane-probe", "--falling-water-probe", "--shadow", "--loading-check",
              "--airship-top-mouse" };

        internal static void Start(double now, long frames, long updates)
        {
            _meter = new RateMeter();
            _meter.Start(now, frames, updates);
        }

        internal static void Sample(double now, long frames, long updates) => _meter?.Sample(now, frames, updates);

        /// <summary>For the tests.</summary>
        internal static void ResetForTests()
        {
            _meter = null;
            _logged = false;
        }
    }
}
