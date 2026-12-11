// FFXU (lane B128, selftest-stall): one real-time stall rule for every self-test.
#nullable enable
using System;
using System.Globalization;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// A self-test's progress: its step (a phase, an enum or a named coroutine stage) and whatever moves while that
    /// step runs (a game update, a position, a counter). A change of either restarts the stall window; when neither
    /// changes for the limit (5 s by default, <c>--selftest-stall=S</c>, or a longer per-step limit), the test fails
    /// with the step and what it was waiting for. The overall <c>--selftest-timeout</c> remains the last resort.
    /// </summary>
    internal sealed class SelfTestProgress
    {
        public const double DefaultStallSeconds = 5.0;

        /// <summary>
        /// The limit for a step that waits, with nothing to watch, for the game to boot and a developer save to reach
        /// the field: the boot grace the self-tests had before lane B128 (120 s). A cold start reads the archive for the
        /// first time and a busy box slows it; a release check must not fail there.
        /// </summary>
        public const double BootStallSeconds = 120.0;
        private const double MinimumStallSeconds = 0.001;

        private readonly string _check;
        private readonly double _defaultLimit;
        private string _step = "";
        private long _motion;
        private double _since;
        private double _limit;
        private bool _seen;
        private string _elapsedStep = "";
        private bool _elapsedSeen;

        public SelfTestProgress(string check) : this(check, ConfiguredStallSeconds()) { }

        public SelfTestProgress(string check, double defaultLimitSeconds)
        {
            _check = string.IsNullOrEmpty(check) ? "self-test" : check;
            _defaultLimit = ValidLimit(defaultLimitSeconds, DefaultStallSeconds);
            _limit = _defaultLimit;
        }

        /// <summary>The step currently reported (for a test's own timeout line).</summary>
        public string Step => _step;

        /// <summary>What the step was waiting for, when it stalled.</summary>
        public string Waiting { get; private set; } = "";

        /// <summary>The failure text, or empty while the test is moving.</summary>
        public string Message { get; private set; } = "";

        public bool Stalled => Message.Length != 0;

        /// <summary>
        /// The most real time one still stretch may be excused by <see cref="Held"/>: four of lane B95's 15 s room-load
        /// holds, enough for a cold room import on a busy box, short of every test's overall timeout.
        /// </summary>
        public const double MaxHeldSeconds = 60.0;

        /// <summary>
        /// Whether the game is legitimately still right now, so a still step and motion are not a stall. By default, a
        /// room loading: lane B95's room-load hold (it parks the game update, and so every test whose motion is a game
        /// update, for up to <see cref="RoomLoadHold.DefaultLimitSeconds"/>), the game's map not drawn yet, or its
        /// characters still importing. A stall window that runs out during a load starts again, for at most
        /// <see cref="MaxHeldSeconds"/> of one still stretch, so a load that never ends still fails. Tests replace it.
        /// </summary>
        internal Func<bool> Held = RoomLoading;

        private double _heldFrom = -1;

        private static bool RoomLoading()
        {
            if (StateView3D.Instance is not { } world) return false;
            if (world.LoadHolding || world.ModelsPending > 0) return true;
            string level = GameHost.Instance?.View.Current?.World.Level ?? "";
            return MapPrefetch.IsMapLevel(level) && world.MapLevel != level;
        }

        // The window ran out: a room load restarts it instead of failing, within MaxHeldSeconds of this still stretch.
        private bool Excused(double now, double limit)
        {
            if (_heldFrom < 0) _heldFrom = _since;
            if (now - _heldFrom >= MaxHeldSeconds + limit || !Held()) return false;
            _since = now;
            return true;
        }

        /// <summary>The configured default stall limit: <c>--selftest-stall=S</c>, or 5 s.</summary>
        public static double ConfiguredStallSeconds() => ParseStallSeconds(GameSettings.Arg("selftest-stall"));

        /// <summary>Parses <c>--selftest-stall</c>'s value; missing, malformed and non-positive values keep the default.</summary>
        internal static double ParseStallSeconds(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DefaultStallSeconds;
            return double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                ? ValidLimit(seconds, DefaultStallSeconds)
                : DefaultStallSeconds;
        }

        /// <summary>True for the title, memochek and opening-logo maps, before a developer save lands in play.</summary>
        internal static bool IsTitleOrOpeningMap(int map) => map is 0x17 or 0x15c or 0x15d;

        /// <summary>True when the game currently holds any message or dialogue window open (<c>State != 0</c>).</summary>
        internal static bool HasOpenMessage(Snapshot s)
        {
            if (s == null) return false;
            var messages = s.Messages;
            for (int i = 0; i < messages.Count; i++)
                if (messages[i].State != 0) return true;
            return false;
        }

        /// <summary>
        /// True while a message window is fully open and waits for the player: the game's waiting bit (<c>Mode &amp; 0x10</c>)
        /// or a choice (<c>Mode &amp; 0x22</c>, a cursor). A scene standing there goes no further without a press; a cutscene
        /// whose windows close by themselves, or with no window at all, is still playing and is not waiting.
        /// </summary>
        internal static bool WaitsForPlayer(Snapshot s)
        {
            var messages = s.Messages;
            for (int i = 0; i < messages.Count; i++)
            {
                var m = messages[i];
                if (m.State == 2 && ((m.Mode & 0x32) != 0 || m.Choice >= 0)) return true;
            }
            return false;
        }

        /// <summary>Combines two counters into one motion value (equality only, not ordering).</summary>
        internal static long Combine(int a, int b) => ((long)a << 32) ^ (uint)b;

        /// <summary>Combines two counters into one motion value (equality only, not ordering).</summary>
        internal static long Combine(long a, long b) => unchecked(a * 6364136223846793005L + b);

        /// <summary>
        /// Reports an integer step and its motion. Returns true once the step and motion have both stood still for
        /// the default stall limit; <see cref="Message"/> then names the step and the wait.
        /// </summary>
        public bool Check(double now, int step, long motion, string waiting)
            => Check(now, step.ToString(CultureInfo.InvariantCulture), motion, _defaultLimit, waiting);

        /// <summary>Reports an integer step with a longer limit for this step (a room load, a movie, an import).</summary>
        public bool Check(double now, int step, long motion, double limitSeconds, string waiting)
            => Check(now, step.ToString(CultureInfo.InvariantCulture), motion, limitSeconds, waiting);

        /// <summary>
        /// Reports a named step and its motion. Returns true once both have stood still for
        /// <paramref name="limitSeconds"/>. <paramref name="waiting"/> says what the test needs to see next.
        /// </summary>
        public bool Check(double now, string step, long motion, double limitSeconds, string waiting)
        {
            if (string.IsNullOrEmpty(step)) step = "?";
            if (waiting == null) waiting = "";
            double limit = ValidLimit(limitSeconds, _defaultLimit);
            if (!_seen || !string.Equals(_step, step, StringComparison.Ordinal) || _motion != motion || now < _since)
            {
                _seen = true;
                _step = step;
                _motion = motion;
                _since = now;
                _heldFrom = -1;
                _limit = limit;
                Waiting = "";
                Message = "";
                return false;
            }

            // A per-step limit may differ from the previous call on the same step; use the one the caller gives now.
            _limit = limit;
            if (Message.Length != 0) return true;
            if (now - _since < _limit) return false;
            if (Excused(now, _limit)) return false;

            Waiting = waiting;
            string limitText = _limit.ToString("0.###", CultureInfo.InvariantCulture);
            Message = string.IsNullOrEmpty(waiting)
                ? $"{_check} stalled for {limitText} s in step {step}"
                : $"{_check} stalled for {limitText} s in step {step}: waiting for {waiting}";
            return true;
        }

        public bool Check(double now, string step, long motion, string waiting)
            => Check(now, step, motion, _defaultLimit, waiting);

        public bool Check(double now, string step, long motion, Func<string> waiting)
            => Check(now, step, motion, _defaultLimit, waiting);

        /// <summary>
        /// Reports a named step and its motion, with the wait text supplied only when the test stalls (for a detailed
        /// state dump that would be wasteful to build every frame).
        /// </summary>
        public bool Check(double now, string step, long motion, double limitSeconds, Func<string> waiting)
        {
            if (!_seen || !string.Equals(_step, step, StringComparison.Ordinal) || _motion != motion || now < _since)
                return Check(now, step, motion, limitSeconds, "");
            if (Message.Length != 0) return true;
            if (now - _since < ValidLimit(limitSeconds, _defaultLimit)) return false;
            if (Excused(now, ValidLimit(limitSeconds, _defaultLimit))) return false;
            return Check(now, step, motion, limitSeconds, waiting != null ? waiting() : "");
        }
        /// <summary>
        /// A step that already owns its elapsed clock (for example a test that moves its step start past a deliberate
        /// hold): the same per-step deadline and message, without changing that clock. This is the absolute-step form
        /// of <see cref="Check(double, string, long, double, string)"/>; the overall timeout remains the last resort.
        /// </summary>
        public bool CheckElapsed(double elapsedSeconds, int step, double limitSeconds, string waiting)
            => CheckElapsed(elapsedSeconds, step.ToString(CultureInfo.InvariantCulture), limitSeconds, waiting);

        /// <summary>
        /// Fails when a step's own elapsed time reaches <paramref name="limitSeconds"/>. The step clock resets when
        /// the step changes; callers with a moving step clock keep it (a picture hold that moves the start).
        /// </summary>
        public bool CheckElapsed(double elapsedSeconds, string step, double limitSeconds, string waiting)
        {
            if (string.IsNullOrEmpty(step)) step = "?";
            if (waiting == null) waiting = "";
            double limit = ValidLimit(limitSeconds, _defaultLimit);
            if (!_elapsedSeen || !string.Equals(_elapsedStep, step, StringComparison.Ordinal))
            {
                _elapsedSeen = true;
                _elapsedStep = step;
                Waiting = "";
                Message = "";
            }
            if (Message.Length != 0) return true;
            if (elapsedSeconds < limit) return false;

            Waiting = waiting;
            string limitText = limit.ToString("0.###", CultureInfo.InvariantCulture);
            Message = string.IsNullOrEmpty(waiting)
                ? $"{_check} step {step} took longer than {limitText} s"
                : $"{_check} step {step} took longer than {limitText} s: waiting for {waiting}";
            return true;
        }

        public bool CheckElapsed(double elapsedSeconds, int step, double limitSeconds, Func<string> waiting)
            => CheckElapsed(elapsedSeconds, step.ToString(CultureInfo.InvariantCulture), limitSeconds, waiting);

        public bool CheckElapsed(double elapsedSeconds, string step, double limitSeconds, Func<string> waiting)
        {
            if (!_elapsedSeen || !string.Equals(_elapsedStep, step, StringComparison.Ordinal))
                return CheckElapsed(elapsedSeconds, step, limitSeconds, "");
            if (Message.Length != 0) return true;
            if (elapsedSeconds < ValidLimit(limitSeconds, _defaultLimit)) return false;
            return CheckElapsed(elapsedSeconds, step, limitSeconds, waiting != null ? waiting() : "");
        }

        private static double ValidLimit(double seconds, double fallback)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds <= 0) return fallback;
            return Math.Max(MinimumStallSeconds, seconds);
        }
    }

    /// <summary>
    /// Hidden live proof (<c>--selftest-plant-stall</c>): a check that never moves. It must fail in the configured
    /// stall limit, with the step and wait in the message, instead of reaching the overall timeout.
    /// </summary>
    internal sealed class PlantedStallSelfTest : MonoBehaviour
    {
        // Its stall is planted, not the game's: a room loading at boot does not excuse it (it must fail in the limit).
        private readonly SelfTestProgress _progress = new("PlantedStall") { Held = () => false };
        private bool _done;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-plant-stall")) return;
            var go = new GameObject("FFXU planted stall") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            go.AddComponent<PlantedStallSelfTest>();
        }

        private void LateUpdate()
        {
            if (_done) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (!_progress.Check(now, "planted", 0, "the planted stall to clear")) return;
            _done = true;
            Debug.LogError($"ffx selftest: FAIL ({_progress.Message})");
            SelfTestExit.Quit(1);
        }
    }
}