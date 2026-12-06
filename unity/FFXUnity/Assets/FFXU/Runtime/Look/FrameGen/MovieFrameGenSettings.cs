#nullable enable
using System;

namespace FFXU.Runtime.Looks.FrameGen
{
    /// <summary>Live movie frame-generation mode (lane B119, movie-fsr3).</summary>
    public enum MovieFrameGenMode
    {
        Off = 0,
        Fsr3 = 1,
        /// <summary>Spike-only diagnostic: stock AMD FSR 3 computeInterpolatedColor with zero game motion vectors.</summary>
        Fsr3StockFi = 2,
    }

    /// <summary>
    /// Pure C# rules for live 30 -> 60 fps movie frame generation: CLI parsing, activation gating
    /// (Remastered only, 1x speed only), scene-cut detection rule, midpoint presentation timing, and
    /// adaptive frame-budget fallback. No Unity GPU dependencies so every rule is unit-tested in EditMode.
    /// </summary>
    public static class MovieFrameGenSettings
    {
        /// <summary>AMD FSR 3 Optical Flow SCD KL-divergence threshold (CrossedSceneChangeThreshold).</summary>
        public const float DefaultScdThreshold = 0.45f;

        /// <summary>
        /// Minimum normalized luma MAD required alongside AMD's histogram KL divergence so highlight-bin
        /// fluctuations (e.g. ocean spray clipping white) do not trigger false-positive cuts.
        /// </summary>
        public const float DefaultScdMadMinThreshold = 0.15f;

        /// <summary>
        /// Standalone normalized frame-to-frame luma MAD threshold (0..1) that catches hard cuts even when
        /// two shots share similar luminance histograms.
        /// </summary>
        public const float DefaultMadThreshold = 0.24f;

        /// <summary>Parses <c>--movie-fg=</c>: off, fsr3 (or on), or fsr3-stock (spike diagnostic). Null if absent/unknown.</summary>
        public static MovieFrameGenMode? ParseOverride(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            switch (arg.Trim().ToLowerInvariant())
            {
                case "off":
                case "false":
                case "0":
                case "none":
                    return MovieFrameGenMode.Off;
                case "fsr3":
                case "on":
                case "true":
                case "1":
                    return MovieFrameGenMode.Fsr3;
                case "fsr3-stock":
                case "stock":
                    return MovieFrameGenMode.Fsr3StockFi;
                default:
                    return null;
            }
        }

        /// <summary>
        /// Effective mode for the current run: Classic look always forces Off (Classic plays the game's 30 fps
        /// exactly). In Remastered, a CLI override wins over the saved toggle.
        /// </summary>
        public static MovieFrameGenMode EffectiveMode(bool classicLook, bool savedEnabled, MovieFrameGenMode? cliOverride)
        {
            if (classicLook) return MovieFrameGenMode.Off;
            if (cliOverride.HasValue) return cliOverride.Value;
            return savedEnabled ? MovieFrameGenMode.Fsr3 : MovieFrameGenMode.Off;
        }

        /// <summary>
        /// Whether live frame generation should run for the current update. Falls back to plain 30 fps in Classic,
        /// when Off, at any game speed other than 1x, for movies already at &gt;= 45 fps, while paused, while seeking,
        /// when compute shaders are unavailable, or when the frame-budget guard has tripped.
        /// </summary>
        public static bool ShouldGenerate(
            bool classicLook,
            MovieFrameGenMode mode,
            double runningSpeed,
            bool paused,
            bool seeking,
            bool gpuSupported,
            bool budgetFallback,
            double sourceFrameRate = 30.0)
        {
            if (classicLook || mode == MovieFrameGenMode.Off) return false;
            if (!gpuSupported || budgetFallback) return false;
            if (paused || seeking) return false;
            if (!double.IsFinite(runningSpeed) || Math.Abs(runningSpeed - 1.0) > 0.01) return false;
            if (double.IsFinite(sourceFrameRate) && sourceFrameRate >= 45.0) return false;
            return true;
        }

        /// <summary>
        /// Scene-cut rule: returns true when the transition from <paramref name="prevFrame"/> to
        /// <paramref name="currFrame"/> must NOT be interpolated (repeat the source frame instead).
        /// Non-consecutive frames (first frame, seek, loop wrap, dropped frame) and transitions whose
        /// AMD SCD histogram divergence or normalized luma MAD exceed their thresholds are treated as cuts.
        /// </summary>
        public static bool IsCut(
            long prevFrame,
            long currFrame,
            float scdDivergence,
            float lumaMad,
            float scdThreshold = DefaultScdThreshold,
            float madThreshold = DefaultMadThreshold,
            float scdMadMinThreshold = DefaultScdMadMinThreshold)
        {
            if (prevFrame < 0 || currFrame != prevFrame + 1) return true;
            if (float.IsNaN(scdDivergence) || float.IsNaN(lumaMad)) return true;
            return (scdDivergence > scdThreshold && lumaMad > scdMadMinThreshold) || lumaMad > madThreshold;
        }

        /// <summary>
        /// Computes the decoder target lead (in movie seconds) that cancels the 1-source-frame interpolation
        /// pipeline delay so the shown picture stays locked to the heard sound clock (B18 lip sync).
        /// </summary>
        public static double DecoderLeadSeconds(bool fgActive, double frameRate)
        {
            if (!fgActive) return 0.0;
            double fps = double.IsFinite(frameRate) && frameRate > 1.0 ? frameRate : 30000.0 / 1001.0;
            return 1.0 / fps;
        }
    }

    /// <summary>Which texture slot <see cref="MidpointSchedule"/> selects for the current Unity frame.</summary>
    public enum MovieFrameSlot
    {
        /// <summary>Show the current decoded frame directly (first frame, last frame tail, cut/non-consecutive, or FG off).</summary>
        Current = 0,
        /// <summary>Show the previous source frame (first half of the 33.4 ms source interval).</summary>
        Previous = 1,
        /// <summary>Show the generated midpoint frame between previous and current (second half of the interval).</summary>
        Midpoint = 2,
    }

    /// <summary>Output of <see cref="MidpointSchedule.Update"/> for one Unity display frame.</summary>
    public readonly struct MidpointDecision
    {
        public readonly MovieFrameSlot Slot;
        public readonly long SourceFrame;
        public readonly long DisplayKey;
        public readonly double ShownMovieTime;
        public readonly bool IsGenerated;
        public readonly bool NeedsMidpointCompute;
        public readonly bool IsConsecutivePair;

        public MidpointDecision(
            MovieFrameSlot slot,
            long sourceFrame,
            long displayKey,
            double shownMovieTime,
            bool isGenerated,
            bool needsMidpointCompute,
            bool isConsecutivePair)
        {
            Slot = slot;
            SourceFrame = sourceFrame;
            DisplayKey = displayKey;
            ShownMovieTime = shownMovieTime;
            IsGenerated = isGenerated;
            NeedsMidpointCompute = needsMidpointCompute;
            IsConsecutivePair = isConsecutivePair;
        }
    }

    /// <summary>
    /// Pure C# state machine that schedules 1-source-frame-buffered midpoint presentation between consecutive
    /// 30 fps source frames (33.367 ms period -> 16.683 ms source + 16.683 ms generated midpoint).
    /// Handles first frame, consecutive pairs, non-consecutive jumps (seeks/loops), and the last frame cleanly.
    /// </summary>
    public sealed class MidpointSchedule
    {
        private long _prevFrame = -1;
        private long _currFrame = -1;
        private double _pairArrivedAt;
        private bool _hasPair;
        private bool _midpointComputed;
        private bool _midpointShown;

        /// <summary>True if the previous consecutive pair never had a chance to display its midpoint before the next source frame arrived.</summary>
        public bool LastPairMissedMidpoint { get; private set; }

        public void Reset()
        {
            _prevFrame = -1;
            _currFrame = -1;
            _pairArrivedAt = 0.0;
            _hasPair = false;
            _midpointComputed = false;
            _midpointShown = false;
            LastPairMissedMidpoint = false;
        }

        /// <summary>
        /// Nearest-refresh midpoint flip test: returns true when the center of the current display refresh
        /// (<paramref name="elapsed"/> + 0.5 * clamped <paramref name="dt"/>) has reached or passed half a source frame.
        /// Prevents 60 Hz aliasing where 16.67 ms refresh arrives 0.01 ms before the 16.68 ms half-frame mark.
        /// </summary>
        public static bool ShouldShowMidpoint(double elapsed, double dt, double sourcePeriod)
        {
            if (sourcePeriod <= 0.0) return false;
            double half = 0.5 * sourcePeriod;
            double clampedDt = double.IsFinite(dt) && dt > 0.0 ? Math.Min(dt, half) : 0.0;
            return elapsed + 0.5 * clampedDt >= half;
        }

        /// <summary>
        /// Advances the schedule for a Unity frame at wall time <paramref name="now"/> with delta <paramref name="dt"/>
        /// while the decoder holds <paramref name="videoFrame"/> at <paramref name="frameRate"/> fps.
        /// </summary>
        public MidpointDecision Update(long videoFrame, double frameRate, double now, double dt, bool atEnd, bool fgActive)
        {
            double fps = double.IsFinite(frameRate) && frameRate > 1.0 ? frameRate : 30000.0 / 1001.0;
            double period = 1.0 / fps;
            LastPairMissedMidpoint = false;

            if (!fgActive || videoFrame < 0)
            {
                if (_currFrame != videoFrame)
                {
                    _prevFrame = _currFrame;
                    _currFrame = videoFrame;
                    _pairArrivedAt = now;
                    _hasPair = false;
                    _midpointComputed = false;
                    _midpointShown = false;
                }
                double t = videoFrame >= 0 ? videoFrame / fps : 0.0;
                return new MidpointDecision(MovieFrameSlot.Current, videoFrame, videoFrame * 2, t, false, false, false);
            }

            if (videoFrame != _currFrame)
            {
                if (_hasPair && !_midpointShown)
                    LastPairMissedMidpoint = true;

                bool consecutive = _currFrame >= 0 && videoFrame == _currFrame + 1;
                _prevFrame = _currFrame;
                _currFrame = videoFrame;
                _pairArrivedAt = now;
                _hasPair = consecutive;
                _midpointComputed = false;
                _midpointShown = false;
            }

            if (!_hasPair)
            {
                // First frame or post-seek/loop: display current directly until the next consecutive frame arrives.
                return new MidpointDecision(
                    MovieFrameSlot.Current,
                    _currFrame,
                    _currFrame * 2,
                    _currFrame / fps,
                    false,
                    false,
                    false);
            }

            double elapsed = Math.Max(0.0, now - _pairArrivedAt);
            double clampedDt = double.IsFinite(dt) && dt > 0.0 ? Math.Min(dt, 0.5 * period) : 0.0;

            // At the final frame of a non-looping movie, play prev -> mid -> curr so the true last frame is shown and held.
            if (atEnd && elapsed + 0.5 * clampedDt >= period)
            {
                return new MidpointDecision(
                    MovieFrameSlot.Current,
                    _currFrame,
                    _currFrame * 2,
                    _currFrame / fps,
                    false,
                    false,
                    true);
            }

            if (ShouldShowMidpoint(elapsed, dt, period))
            {
                bool needsCompute = !_midpointComputed;
                _midpointComputed = true;
                _midpointShown = true;
                return new MidpointDecision(
                    MovieFrameSlot.Midpoint,
                    _prevFrame,
                    _prevFrame * 2 + 1,
                    (_prevFrame + 0.5) / fps,
                    true,
                    needsCompute,
                    true);
            }

            return new MidpointDecision(
                MovieFrameSlot.Previous,
                _prevFrame,
                _prevFrame * 2,
                _prevFrame / fps,
                false,
                false,
                true);
        }
    }

    /// <summary>
    /// Guards against stuttering when a GPU/system cannot sustain 60 fps: trips fallback to plain 30 fps
    /// if several consecutive frames exceed the budget or miss their midpoint window, recovers with
    /// exponential backoff after transient spikes, and latches fallback for the rest of the movie after
    /// <see cref="MaxTripsBeforeLatch"/> trips so a genuinely slow box never enters a stutter loop.
    /// </summary>
    public sealed class FrameBudgetGuard
    {
        public const double OverBudgetMs = 24.0;
        public const double RecoverMs = 18.0;
        public const int TripCount = 8;
        public const int RecoverCount = 120;
        public const int MaxTripsBeforeLatch = 3;

        private int _overStreak;
        private int _goodStreak;
        private int _missedMidpointStreak;

        public bool FallbackActive { get; private set; }
        public bool Latched { get; private set; }
        public int TripEvents { get; private set; }

        public void Reset()
        {
            _overStreak = 0;
            _goodStreak = 0;
            _missedMidpointStreak = 0;
            FallbackActive = false;
            Latched = false;
            TripEvents = 0;
        }

        public void Observe(double frameWorkMs, bool missedMidpoint, bool pairCompleted = true)
        {
            if (pairCompleted)
            {
                if (missedMidpoint) _missedMidpointStreak++;
                else _missedMidpointStreak = 0;
            }

            if (!FallbackActive)
            {
                if (frameWorkMs > OverBudgetMs) _overStreak++;
                else _overStreak = Math.Max(0, _overStreak - 1);

                if (_overStreak >= TripCount || _missedMidpointStreak >= TripCount)
                {
                    FallbackActive = true;
                    TripEvents++;
                    if (TripEvents >= MaxTripsBeforeLatch)
                        Latched = true;
                    _overStreak = 0;
                    _missedMidpointStreak = 0;
                    _goodStreak = 0;
                }
            }
            else if (!Latched)
            {
                if (frameWorkMs > 0.0 && frameWorkMs < RecoverMs) _goodStreak++;
                else _goodStreak = 0;

                int needed = RecoverCount << Math.Min(Math.Max(0, TripEvents - 1), 2);
                if (_goodStreak >= needed)
                {
                    FallbackActive = false;
                    _goodStreak = 0;
                }
            }
        }
    }
}
