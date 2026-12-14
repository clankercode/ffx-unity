#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;
using FFXU.Runtime.Media;

namespace FFXU.Runtime
{
    [DefaultExecutionOrder(300)]
    internal sealed class MediaSelfTest : MonoBehaviour
    {
        internal const int Sea = 0xc355;
        /// <summary>Unity frames traced after a skip press.</summary>
        private const int TraceFrames = 10;
        /// <summary>Seconds a natural end may take to reach the next map (healthy runs: well under a minute).</summary>
        private const double NaturalEndWait = 120;
        private const string StallIssue = "docs/lanes/known-issues/movie-natural-end-voice-stall.md";
        private bool _audio, _movie, _natural, _done;
        private double _started, _warmup, _maxMix, _skipAt, _endedAt;
        private double _pictureAt;
        private long _videoFrame = -1, _maxPictureStep, _firstVideoFrame, _startNativeFrame, _lastNativeFrame;
        private double _heldSeconds, _clipLength, _lastPictureAt;
        private int _largePictureSteps, _excusedPictureSteps;
        /// <summary>The longest wall time the decoder's frame stood still while the game's movie went on (not paused, the
        /// native frame advancing): a hold because the picture ran ahead, or a seek in flight.</summary>
        private double _stillSince = -1, _longestStill, _longestStillAt;
        /// <summary>The sound's lead on the picture while the movie plays (B18): wall seconds and the mix seconds heard
        /// minus the native movie's seconds, sampled each Unity frame.</summary>
        private readonly List<(double at, double lead)> _soundLead = new();
        /// <summary>The heard sound less the picture shown (movie seconds, from the first sample): lip-sync as seen.</summary>
        private readonly List<(double at, double lead)> _lipSync = new();
        private double _lip0 = double.NaN, _lipShown0;
        /// <summary>The drawn game time less the heard mix time (game seconds), from the audio sample's start.</summary>
        private readonly List<(double at, double gap)> _drawnGap = new();
        private double _drawn0 = double.NaN, _heard0;
        /// <summary>Half-second trace of the movie's sync: (wall time, sound lead on the picture, game updates less the movie
        /// frame times two-ish, stretch rate, game less sound clock in ms): which clock left which.</summary>
        private readonly List<(double at, double lead, double gameLead, double rate, double gap, string timing)> _syncTrace = new();
        /// <summary>Per Unity frame (B18 slice 3's stall profile): wall time, heard less shown (ms), the decoder's speed,
        /// the frame's own time (ms), the decoder frame.</summary>
        private readonly List<(double at, double lip, float speed, float dt, long frame, bool held, double target, double clock, double rate)> _lipTrace = new();
        private double _syncTraceAt = double.NegativeInfinity;
        private long _syncUpdates0 = -1, _syncFrame0;
        private double _syncHeard0;
        private long _stillNativeFrom;
        private long _maxUnexplainedStep;
        private bool _speedCheck, _liveSpeed;
        private double _nextSpeed, _pauseAt;
        private bool _pauseCheck;
        private int _pausePhase;
        private long _pausedFrame;
        private string _misuse = "";
        /// <summary>Native movie seconds at which the catch-up check registers the stock movie as its own replacement
        /// (the decoder starts again at frame 0), and at which it removes it again (back to the stock decode).</summary>
        private const double CatchUpAppear = 5, CatchUpGo = 12;
        /// <summary>Most a restarted picture may take, from its first frame back, to come within
        /// <see cref="CatchUpNear"/> of the game's movie time.</summary>
        private const double CatchUpLimit = 1, CatchUpNear = .25;
        private bool _catchUp, _catchCleared;
        private int _catchPhase, _catchSeeks;
        private double _catchAt, _catchMovieTime, _catchBackAt, _catchBackLead, _catchWorstSettle, _catchTraceAt;
        /// <summary>The longest wall time the picture stood still after it came back while the game's movie went on (a seek
        /// in flight, or a hold after aiming ahead), over the whole catch-up check.</summary>
        private double _catchStillSince = -1, _catchLongestStill;
        private long _catchStillFrame = -1, _catchStillNative;
        private string _catchWhat = "";
        private System.Threading.Tasks.Task<string>? _catchImport;
        private IDisposable? _catchRegistration;
        private readonly StringBuilder _catchReport = new();
        /// <summary>Esc for the movie checks, through the shared self-test keys (their device ignores the window's focus, lane B212).</summary>
        private readonly SelfTestInput _keys = new();
        private readonly SelfTestProgress _stall = new("Media");
        /// <summary>--media-menu-pause: the step, its start, the output peaks before, in and after the menu, the counters at
        /// its start, and the report.</summary>
        private bool _menuPause, _menuOk;
        /// <summary>--movie-from-title (with --skip-intro=off): a new game from the title, to the opening story movie
        /// (OPN, the one movie no developer save reaches).</summary>
        private bool _fromTitle;
        /// <summary>The speed the game ran at at each lip sample (a capped movie runs below the request). Unity's picture
        /// is about a second behind the game, so its last samples come after the game's movie ended and the request is back:
        /// the median, not the highest, is the speed the movie ran at.</summary>
        private readonly List<double> _movieRan = new();
        /// <summary>The lip figures had no running-speed samples to be scored at: the speed check fails.</summary>
        private bool _lipUnscored;
        private double _titleTap;
        private int _titleKey;
        private int _menuStep;
        private double _menuAt;
        private float _menuPeakBefore, _menuPeakIn, _menuPeakAfter;
        private long _menuPulled, _menuMixed, _menuQueued;
        private string _menuIn = "", _menuReport = "";
        /// <summary>The owner's build-020 steps (--movie-owner-steps): their step, its start, the open, the decoder frame
        /// held in the menu, and the longest still picture since a step (a stall).</summary>
        private bool _ownerSteps;
        private int _ownerStep;
        private double _ownerAt, _ownerOpenAt, _ownerTraceAt, _ownerStill = -1, _ownerLongestStill;
        private long _ownerFrame = -1, _ownerPausedFrame;
        private int _moviePhase, _requestFrame, _traced;
        private long _requestUpdate;
        private long _pulled, _underruns, _dropped, _firstFrame, _stretchIn, _stretchOut, _switches;
        // lane B24 (--media-buses): the music bus's frames mixed at the sample's start, and when it first played
        private bool _buses;
        private long _musicMixed0 = -1, _ambienceMixed0 = -1, _musicPulled0, _ambiencePulled0;
        private double _musicAt0, _ambienceAt0;
        /// <summary>--media-stall: a stall in play (B18), the game parked for <see cref="StallSeconds"/> halfway through
        /// the sample: 0 not yet, 1 parked, 2 resumed.</summary>
        private int _stallPhase;
        private double _stallFrom;
        private const double StallSeconds = .4;
        /// <summary>(wall seconds, mixed frames, played frames) each Unity frame of the audio sample: the sound's steady
        /// speed over its last seconds (B18).</summary>
        private readonly List<(double at, long mixed, long played)> _stretchTrace = new();
        private uint _initialMap, _skippedSeq;
        private float _readPeakAfter, _readPeakBefore;
        private string _skippedName = "", _secondMovie = "";
        private readonly StringBuilder _trace = new();
        private IDisposable? _registration;
        private AudioClip? _tone;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            bool audio = GameSettings.Flag("selftest-audio"), movie = GameSettings.Flag("selftest-movie");
            if (!audio && !movie) return;
            var test = new GameObject("MediaSelfTest").AddComponent<MediaSelfTest>();
            test._audio = audio;
            test._movie = movie;
            test._natural = GameSettings.Flag("movie-natural");
            test._speedCheck = GameSettings.Flag("movie-speed-check");
            test._liveSpeed = GameSettings.Flag("movie-speed-live");
            test._pauseCheck = GameSettings.Flag("movie-speed-pause");
            test._catchUp = GameSettings.Flag("movie-catch-up");
            test._ownerSteps = GameSettings.Flag("movie-owner-steps");
            test._menuPause = GameSettings.Flag("media-menu-pause");
            test._fromTitle = GameSettings.Flag("movie-from-title");
            // Without --movie-natural the movie is skipped in the press frame, before the pause check's steps run; the
            // catch-up check restarts the decoder on purpose, which the cadence check would count as a jump.
            if (test._pauseCheck && (!test._speedCheck || !test._natural))
                test._misuse = "--movie-speed-pause needs --movie-speed-check and --movie-natural";
            else if (test._menuPause && (!test._natural || test._pauseCheck || test._ownerSteps))
                test._misuse = "--media-menu-pause needs --movie-natural, without the pause or owner steps";
            else if (test._ownerSteps && (!test._natural || test._pauseCheck || test._liveSpeed || test._catchUp))
                test._misuse = "--movie-owner-steps needs --movie-natural, without the pause, live or catch-up checks";
            else if (test._catchUp && (!test._natural || test._speedCheck))
                test._misuse = "--movie-catch-up needs --movie-natural and runs without --movie-speed-check";
            test._started = Time.realtimeSinceStartupAsDouble;
            // the baseline without the mix's time-stretch (B18): the mix as it is at every speed
            if (GameSettings.Flag("media-no-stretch")) Interop.FfxGame.SetAudioStretch(false);
            // B24: the whole mix stretched as one (slice 2's way), the A/B baseline for the buses
            if (GameSettings.Flag("media-whole-mix")) Interop.FfxGame.SetAudioBuses(false);
            test._buses = GameSettings.Flag("media-buses");
            // B24: keep the game's own sea loop (an ambience loop) instead of the synthetic stand-in, so the ambience
            // bus has sound to check
            if (!audio || GameSettings.Flag("media-battle") || GameSettings.Flag("media-keep-sea")) return;
            test._tone = AudioClip.Create("Synthetic sea stand-in", 48000, 1, 48000, false);
            var samples = new float[48000];
            for (int i = 0; i < samples.Length; i++) samples[i] = .08f * Mathf.Sin(2 * Mathf.PI * 140 * i / 48000);
            test._tone.SetData(samples, 0);
            test._registration = AudioReplacements.Register(AudioKind.Sfx, Sea, test._tone, loop: true);
        }

        /// <summary>Notes where the music and ambience buses start playing (their frames mixed then, and when), once each.</summary>
        private void TrackBuses(Interop.GameState s, double now)
        {
            if (s.AudioBusMixed.Length < 2 || s.AudioBusLevelIn.Length < 2) return;
            long pulled = GameHost.Instance?.AudioFrames ?? 0;
            if (_musicMixed0 < 0 && s.AudioBusLevelIn[0] > 1e-4) (_musicMixed0, _musicAt0, _musicPulled0) = (s.AudioBusMixed[0], now, pulled);
            if (_ambienceMixed0 < 0 && s.AudioBusLevelIn[1] > 1e-4) (_ambienceMixed0, _ambienceAt0, _ambiencePulled0) = (s.AudioBusMixed[1], now, pulled);
        }

        /// <summary>
        /// B24's checks: the mix came one bus at a time; the music (and the ambience, when there is some) mixed 48,000
        /// frames a wall second within 0.5 % while its setting is Normal, or the game's speed while it is Game speed; no
        /// bus went silent while it had sound; no bus dropped frames; the 1× blocks summed to their buses.
        /// </summary>
        private bool BusVerdict(Interop.GameState s, double now, double speed, out string note)
        {
            var sb = new StringBuilder();
            bool ok = s.AudioBusMode;
            if (!ok) sb.Append("not one bus at a time; ");
            bool[] settings = s.AudioBusSettings;
            // the bus's frames mixed for each frame the device played (the wall clock at the device's own rate), over at
            // least 3 s from when it was first heard: a real-time bus mixes up to its reserve (640 frames) ahead, which a
            // shorter span would read as a percent off
            long pulledNow = GameHost.Instance?.AudioFrames ?? 0;
            double Pace(long mixed0, double at0, long pulled0, int bus) =>
                mixed0 < 0 || now - at0 < 3 || pulledNow - pulled0 <= 0 ? double.NaN
                    : (double)(s.AudioBusMixed[bus] - mixed0) / (pulledNow - pulled0);
            double music = Pace(_musicMixed0, _musicAt0, _musicPulled0, 0), ambience = Pace(_ambienceMixed0, _ambienceAt0, _ambiencePulled0, 1);
            bool Check(string name, double pace, bool realtime)
            {
                if (double.IsNaN(pace)) { sb.Append(name).Append(" not heard for 3 s; "); return true; }
                // Normal: 1× within 0.5 %; Game speed: above 1× when the game is (the stretch follows the game's measured
                // speed, which is below the request on a slow box)
                bool good = realtime ? Math.Abs(pace - 1) <= .005 : speed <= 1 || pace > 1.05;
                sb.Append(FormattableString.Invariant($"{name} ×{pace:F4} of the frames played ({(realtime ? "Normal" : "Game speed")}{(good ? "" : ", WRONG")}); "));
                return good;
            }
            ok &= Check("music", music, settings.Length > 1 ? settings[1] : true);
            ok &= Check("ambience", ambience, settings.Length > 2 ? settings[2] : true);
            // one of them must have been measured: with neither heard (every voice tagged another bus, say) the pace
            // checks above prove nothing
            if (double.IsNaN(music) && double.IsNaN(ambience)) { ok = false; sb.Append("neither music nor ambience measured, WRONG; "); }
            string[] names = { "music", "ambience", "voice", "effects", "movie" };
            for (int b = 0; b < s.AudioBusWorstQuiet.Length && b < names.Length; b++)
            {
                if (s.AudioBusWorstQuiet[b] > 0) { ok = false; sb.Append(names[b]).Append(FormattableString.Invariant($" went silent with sound in for {s.AudioBusWorstQuiet[b]} blocks; ")); }
                if (b < s.AudioBusDropped.Length && s.AudioBusDropped[b] > 0) { ok = false; sb.Append(names[b]).Append(FormattableString.Invariant($" dropped {s.AudioBusDropped[b]} frames; ")); }
            }
            // at 1× the blocks must have been checked at all (none checked would pass on nothing)
            bool sum = s.AudioBusSumWorst <= 1e-6 && (speed != 1 || s.AudioBusSumChecked > 0);
            ok &= sum;
            sb.Append(FormattableString.Invariant($"1× sum checked on {s.AudioBusSumChecked} blocks, worst {s.AudioBusSumWorst:G3}{(sum ? "" : " WRONG")}"));
            note = sb.ToString();
            return ok;
        }

        private void Update()
        {
            if (_done) return;
            if (_misuse.Length > 0) { Finish(false, _misuse); return; }
            double now = Time.realtimeSinceStartupAsDouble;
            int seconds = Math.Max(2, GameSettings.Int("media-seconds", 5));
            // From the title the prologue's scenes (campfire, Zanarkand) play out at ×1 before the opening movie.
            double limit = _movie ? (_fromTitle ? 1200 : _natural ? 300 : 180) : seconds + 90;
            if (now - _started > limit) { Finish(false, $"timed out (movie phase {_moviePhase})"); return; }
            var host = GameHost.Instance;
            var game = host?.Game;
            var world = host?.View.Current?.World;
            if (host == null || game == null || world == null) return;
            if (_audio)
            {
                bool battle = GameSettings.Flag("media-battle");
                var view = AudioReplacementView.Instance;
                if (battle && !world.Battle && world.PlayerControl && _moviePhase == 0)
                {
                    _moviePhase = 1;
                    if (!game.RequestBattle(3, 0, 0)) Finish(false, "battle request rejected");
                }
                bool keepSea = GameSettings.Flag("media-keep-sea");
                if (battle ? !world.Battle : world.Map != 70 || view == null || !keepSea && !view.TryGetSfx(Sea, out _)) return;
                if (_stall.Check(now, $"media audio phase {_stallPhase}", host.AudioFrames, "the audio mix to keep pulling"))
                { Finish(false, _stall.Message); return; }
                if (_buses && _warmup == 0 && now - _started > 20 && !game.State.AudioBusMode && game.State.AudioRunning)
                { Finish(false, "--media-buses: the mix never came one bus at a time (an old plug-in, or the buses are off)"); return; }
                if (_warmup == 0)
                {
                    var s = game.State;
                    _warmup = now;
                    (_pulled, _underruns, _dropped) = (host.AudioFrames, s.AudioUnderruns, s.AudioDropped);
                    (_stretchIn, _stretchOut, _switches) = (s.AudioStretchIn, s.AudioStretchOut, s.AudioStretchSwitches);
                    _ = game.Timing(); // opens the host's timing window on the sample
                    // B24: the buses' own sound over the sample, for the pitch and tempo checks (into the run's data folder)
                    if (GameSettings.Arg("audio-bus-dump") is string dumpSeconds && double.TryParse(dumpSeconds,
                        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ds))
                        Debug.Log($"ffx: media bus dump {(Interop.FfxGame.AudioBusDump(System.IO.Path.Combine(Paths.Data, "bus-dump"), ds) ? "started" : "FAILED")}");
                }
                _maxMix = Math.Max(_maxMix, game.AudioMixLevel());
                if (GameSettings.Flag("media-stall"))
                {
                    if (_stallPhase == 0 && now - _warmup >= seconds / 2) { game.SetPaused(true); (_stallPhase, _stallFrom) = (1, now); }
                    else if (_stallPhase == 1 && now - _stallFrom >= StallSeconds) { game.SetPaused(false); _stallPhase = 2; }
                }
                {
                    var t = game.State;
                    _stretchTrace.Add((now, t.AudioStretchIn, t.AudioStretchOut));
                    // the drawn game time (Unity draws the previous update and Alpha of the way to the current one) less
                    // the heard mix time, from the sample's start; a stall's frames and a cut are left out
                    var v = host.View;
                    if (v.Current != null && _stallPhase != 1 && !game.IsPaused)
                    {
                        // a snapshot's Update counts host frames (one or more game ticks each): the drawn game time is the
                        // ticks at the previous and current snapshots, Alpha of the way between
                        if (DrawnTicks(t, v.Previous?.Update, v.Current.Update, v.Alpha) is double ticks)
                        {
                            double drawn = ticks / 30.0, heard = t.AudioHeardFrames / 48000.0;
                            if (double.IsNaN(_drawn0)) (_drawn0, _heard0) = (drawn, heard);
                            else _drawnGap.Add((now, (drawn - _drawn0) - (heard - _heard0)));
                        }
                    }
                }
                if (_buses) TrackBuses(game.State, now);
                if (now - _warmup < seconds || _stallPhase == 1) return;
                var state = game.State;
                AudioSettings.GetDSPBufferSize(out int frames, out int buffers);
                double dsp = 1000.0 * frames * buffers / Math.Max(1, AudioSettings.outputSampleRate);
                float volume = 0;
                // with the game's own sea (--media-keep-sea) the ambience bus carries it instead of a replacement; the
                // whole mix (--media-whole-mix, the A/B baseline) has no buses, so there the mix's own level stands in
                bool sea = view != null && view.TryGetSfx(Sea, out volume)
                    || keepSea && state.AudioBusLevelIn.Length > 1 && state.AudioBusLevelIn[1] > 1e-4 && (volume = 1) > 0
                    || keepSea && !state.AudioBusMode && _maxMix > 1e-4 && (volume = 1) > 0;
                long pulled = host.AudioFrames - _pulled;
                long underruns = state.AudioUnderruns - _underruns;
                string scene = battle ? "battle" : "Besaid";
                // the stretch (B18): mixed frames in for each played frame out is the sound's speed
                long stretchIn = state.AudioStretchIn - _stretchIn, stretchOut = state.AudioStretchOut - _stretchOut;
                double soundSpeed = stretchOut > 0 ? (double)stretchIn / stretchOut : 0;
                // the steady speed: the last 3 s (or what there is after the first second), past any start-up
                var last = _stretchTrace[^1];
                var from = _stretchTrace.Find(x => x.at >= Math.Max(last.at - 3, _warmup + 1));
                long steadyIn = last.mixed - from.mixed, steadyOut = last.played - from.played;
                double steady = steadyOut > 0 ? (double)steadyIn / steadyOut : 0;
                // the stretch turned off (--media-no-stretch, the baseline): the mix as it is at every speed
                bool stretched = !state.AudioStretchEnabled || game.Speed == 1 ? Math.Abs(soundSpeed - 1) < .001
                    : game.Speed > 1 ? soundSpeed > 1.05 : soundSpeed < .95;
                // a stall at a speed other than 1× switches the stretch off and back on, each without a click: the step across a
                // switch's join no larger than twice the largest across any other join
                long switches = state.AudioStretchSwitches - _switches;
                // (the stretch off: nothing to switch, and nothing may)
                bool stall = _stallPhase != 2 || game.Speed == 1 ? true
                    : !state.AudioStretchEnabled ? switches == 0
                    : switches >= 2 && state.AudioStretchSwitchStep <= 2 * Math.Max(1, state.AudioStretchJoinStep);
                for (int i = 0; i < state.AudioUnderrunMs.Length; i++)
                    Debug.Log(FormattableString.Invariant($"ffx: media underrun {i + 1}: game update {state.AudioUnderrunUpdates[i]}, {(state.AudioClockMs - state.AudioUnderrunMs[i]) / 1000.0:F2} s before the verdict (the sample's start {(state.AudioClockMs - state.AudioUnderrunMs[i]) / 1000.0 - (now - _warmup):F2} s before it); stretch {(state.AudioStretchEnabled ? "on" : "off")}{UnderrunDetail(state, i)}"));
                // the sound against what is drawn: the range of the drawn-less-heard gap over the sample after 2 s (its
                // level is the queue and the stretch's delay, the same at every speed: the range is what moves), in wall ms
                {
                    var g = _drawnGap.FindAll(x => x.at >= _warmup + 2).ConvertAll(x => x.gap);
                    if (g.Count > 1)
                    {
                        g.Sort();
                        double sp = Math.Max(1, game.Speed), med = g[g.Count / 2];
                        double lo = g[(int)(g.Count * .01)], hi = g[(int)(g.Count * .99)];
                        Debug.Log(FormattableString.Invariant($"ffx: media drawn sync: {g.Count} frames, drawn game (ticks) less heard sound from its median: 1st percentile {(lo - med) * 1000 / sp:F1} ms, 99th {(hi - med) * 1000 / sp:F1} ms, extremes {(g[0] - med) * 1000 / sp:F1} to {(g[^1] - med) * 1000 / sp:F1} ms (wall, over the game's speed {sp:G}); raw update-count gap worst {state.AudioStretchWorstGapMs:F1} ms"));
                    }
                }
                // what holds the game's speed: the main thread's time per update over the sample
                Debug.Log($"ffx: media host timing over the sample: {game.Timing()}");
                for (int i = 0; i < state.AudioStretchStartMs.Length; i++)
                    Debug.Log(FormattableString.Invariant($"ffx: media stretch start {i + 1}: game update {state.AudioStretchStartUpdates[i]}, {(state.AudioClockMs - state.AudioStretchStartMs[i]) / 1000.0:F2} s before the verdict, {state.AudioStretchStartQueued[i]} frames queued after it"));
                if (_stallPhase == 2)
                    Debug.Log(FormattableString.Invariant($"ffx: media stall: parked {StallSeconds:F1} s at ×{game.Speed:G}; {switches} stretch switches, largest step across a switch {state.AudioStretchSwitchStep:F2}, across any other join {state.AudioStretchJoinStep:F2} (second difference over the block's mean)"));
                string busNote = "";
                bool busesOk = !_buses || BusVerdict(state, now, game.Speed, out busNote);
                if (_buses) Debug.Log("ffx: media buses: " + busNote);
                Finish(pulled > 0 && _maxMix > 1e-4 && underruns == 0 && (battle || sea && volume > .05f) && stretched && stall && busesOk,
                    FormattableString.Invariant($"{(_buses ? busNote + "; " : "")}{scene}, {seconds}s, {pulled} pulled frames, {underruns} underruns, {state.AudioDropped - _dropped} dropped frames, mix peak {_maxMix:F5} RMS, native mean queue {state.AudioMeanQueuedMs:F2} ms; Unity DSP capacity {dsp:F2} ms ({frames} x {buffers} @ {AudioSettings.outputSampleRate} Hz; not measured device latency); speed ×{game.Speed:G}, sound ×{soundSpeed:F3} ({stretchIn} mixed / {stretchOut} played frames; steady ×{steady:F3} over the last {last.at - from.at:F1} s), game less sound clock {state.AudioStretchGapMs:F1} ms (worst {state.AudioStretchWorstGapMs:F1} ms), stretch rate {state.AudioStretchRate:F3}, delay {state.AudioStretchMs:F1} ms (bound {state.AudioStretchMaxMs:F1}), {state.AudioStretchBlocks} blocks at {state.AudioStretchMeanUs:F1} µs mean, {state.AudioStretchWorstUs:F1} µs worst"));
                return;
            }
            var movie = MovieView.Instance;
            if (movie == null) return;
            if (_fromTitle && _moviePhase == 0 && !movie.PictureVisible && !FromTitle(game, world, now)) return;
            var playback = movie.Playback;
            double stallLimit = _moviePhase == 0 ? (_fromTitle ? limit : 60) : 30;
            if (_stall.Check(now, $"media movie phase {_moviePhase}", playback.frame, stallLimit, "the movie to advance"))
            { Finish(false, _stall.Message); return; }
            // the native state itself (MovieView resets its copy when it closes)
            var native = _moviePhase >= 2 ? game.MovieState() : playback;
            if (_requestFrame > 0) TraceSkip(movie, game, native);
            if (_speedCheck && movie.PictureVisible && _moviePhase < 3)
            {
                var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
                if (_videoFrame < 0)
                {
                    _pictureAt = now;
                    _firstVideoFrame = video.frame;
                    _startNativeFrame = playback.frame;
                    _clipLength = video.length;
                }
                else
                {
                    long step = Math.Abs(video.frame - _videoFrame);
                    _maxPictureStep = Math.Max(_maxPictureStep, step);
                    if (step > 2)
                    {
                        double gap = now - _lastPictureAt;
                        // MovieView applies its rate in LateUpdate, after this probe's prior Update.
                        float intervalRate = video.playbackSpeed;
                        double due = gap * intervalRate * video.frameRate;
                        // Allow the unknown fractional source timestamp, but only after a gap longer than two frames.
                        bool excused = video.frame > _videoFrame && due > 2 && step <= Math.Ceiling(due);
                        if (excused) _excusedPictureSteps++;
                        else _maxUnexplainedStep = Math.Max(_maxUnexplainedStep, step);
                        if (_largePictureSteps++ < 8 || !excused)
                            Debug.Log(FormattableString.Invariant($"ffx: movie display gap: {_videoFrame}→{video.frame} after {gap * 1000:F1}ms, native {playback.frame}, decoder {intervalRate:F3}×, frames due {due:F2}, excused {excused}"));
                    }
                }
                if (video.frame != _videoFrame || game.IsPaused || playback.paused) _stillSince = -1;
                else if (_stillSince < 0) (_stillSince, _stillNativeFrom) = (now, playback.frame);
                else if (playback.frame > _stillNativeFrom && now - _stillSince > _longestStill)
                    (_longestStill, _longestStillAt) = (now - _stillSince, playback.frame * 1001.0 / 30000);
                _lastPictureAt = now;
                _videoFrame = video.frame;
                _lastNativeFrame = playback.frame;
                if (!game.IsPaused && !playback.paused) SampleSoundLead(game, playback.frame, now, video);
            }
            if (_pauseCheck && _moviePhase == 2 && movie.PictureVisible && !CheckMoviePause(game, movie, now)) return;
            if (_ownerSteps && _moviePhase < 3) OwnerSteps(game, movie, playback, now);
            if (_catchUp && _moviePhase >= 1 && _moviePhase != 3 && !CheckCatchUp(game, movie, playback, now)) return;
            switch (_moviePhase)
            {
                case 0 when movie.PictureVisible && playback.frame > 2:
                    _firstFrame = playback.frame;
                    _initialMap = world.Map;
                    _moviePhase++;
                    break;
                case 1 when movie.PictureVisible && playback.frame > _firstFrame + 12:
                    if (GameSettings.Flag("movie-speed-check"))
                    {
                        var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
                        // at 1× the decoder follows the heard sound: near 1×, trimmed against its lead (B18)
                        if (game.Speed == 1 && Math.Abs(video.playbackSpeed - 1) > .5)
                        {
                            Finish(false, $"movie decoder speed {video.playbackSpeed:G}× at normal game speed");
                            break;
                        }
                        Debug.Log($"ffx: movie speed check: requested {game.Speed:G}×, decoder {video.playbackSpeed:G}×");
                        double liveTo = double.TryParse(GameSettings.Arg("movie-speed-live-to"), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out var to) ? to : 2;
                        if (_liveSpeed) _nextSpeed = game.SetSpeed(game.Speed == 1 ? liveTo : 1);
                    }
                    var shot = GameSettings.Arg("movie-screenshot");
                    if (!string.IsNullOrEmpty(shot)) ScreenCapture.CaptureScreenshot(Path.GetFullPath(shot));
                    _moviePhase = 4;
                    break;
                case 4:
                    if (_speedCheck && _nextSpeed != 0)
                    {
                        var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
                        if (game.Speed != _nextSpeed || !movie.PictureVisible)
                        {
                            Finish(false, $"live change to {_nextSpeed:G}× interrupted the movie");
                            break;
                        }
                        Debug.Log($"ffx: movie speed check: live request {_nextSpeed:G}×, decoder {video.playbackSpeed:G}× (follows measured native rate)");
                    }
                    _moviePhase = 2;
                    _skippedSeq = playback.seq;
                    if (_natural) break;
                    _readPeakBefore = playback.read_level;
                    if (!movie.Skip()) { Finish(false, "skip request rejected"); break; }
                    _requestFrame = Time.frameCount;
                    _requestUpdate = game.SnapshotUpdate;
                    _skippedName = movie.MovieName;
                    _skipAt = now;
                    if (movie.PictureVisible) { Finish(false, "the picture was still visible in the press frame"); break; }
                    break;
                case 2 when !movie.PictureVisible && (!playback.playing || playback.ended || movie.MovieName.Length == 0):
                    if (_speedCheck)
                    {
                        double visible = now - _pictureAt - _heldSeconds;
                        ReportSoundSync(game);
                        Debug.Log(FormattableString.Invariant($"ffx: movie speed check: active picture {visible:F3}s (clip {_clipLength:F3}s; ideal {(_liveSpeed ? "variable" : FormattableString.Invariant($"{_clipLength / game.Speed:F3}s"))}), native {(_lastNativeFrame - _startNativeFrame) / Math.Max(.001, visible):F2} frames/s, decoder frames {_firstVideoFrame}–{_videoFrame}, largest display step {_maxPictureStep} frames, excused steps {_excusedPictureSteps}/{_largePictureSteps}, longest still picture while the movie ran {_longestStill:F3}s (at movie {_longestStillAt:F2}s)"));
                    }
                    if (_speedCheck && _lipUnscored)
                    {
                        Finish(false, "lip sync unscored: no running-speed samples while the movie played");
                        break;
                    }
                    if (_speedCheck && (_maxUnexplainedStep > 2 || _pauseCheck && _pausePhase != 4))
                    {
                        Finish(false, $"movie cadence: largest step {_maxPictureStep}, largest unexplained step {_maxUnexplainedStep}, pause phase {_pausePhase}");
                        break;
                    }
                    if (_catchUp && _catchPhase != CatchDone)
                    {
                        Finish(false, $"the movie ended before the catch-up check finished (step {_catchPhase}; {_catchReport})");
                        break;
                    }
                    if (!_natural)
                        Debug.Log($"ffx: movie selftest: native end observed after {game.SnapshotUpdate - _requestUpdate} game update(s), {Time.frameCount - _requestFrame} Unity frame(s)");
                    _moviePhase++;
                    break;
                case 3:
                    // A later movie (a new open on the manager) must not read as ended at its start.
                    if (native.seq != _skippedSeq && native.seq != 0 && native.playing && _secondMovie.Length == 0)
                        _secondMovie = $"id {native.id} (open {native.seq}, frame {native.frame}, ended={native.ended})";
                    if (_endedAt == 0) _endedAt = now;
                    if (world.Map == _initialMap && !world.PlayerControl)
                    {
                        // The scene goes on to a new map after the movie; when it does not, it is the known stall (the
                        // first voice line after the movie never served), which this check is the detector for.
                        if (_natural && now - _endedAt > NaturalEndWait)
                            Finish(false, $"no map change within {NaturalEndWait:F0} s after the movie's natural end: see {StallIssue}");
                        break;
                    }
                    if (_menuPause && !MenuPauseDone(game, now)) break;
                    string second = _secondMovie.Length == 0 ? "no later movie reached" : "later movie " + _secondMovie;
                    if (_secondMovie.Contains("ended=True")) { Finish(false, "a later movie read as ended at its start: " + _secondMovie); break; }
                    if (_menuPause && _menuReport.Length > 0) Debug.Log("ffx: media menu pause: " + _menuReport);
                    if (_menuPause && !_menuOk) { Finish(false, "the Esc menu did not hold the game's sound: " + _menuReport); break; }
                    if (_natural)
                        Finish(true, $"movie advanced from frame {_firstFrame}, cleared its picture after its natural end, and game continued on map {world.Map}{(_catchUp ? FormattableString.Invariant($"; catch-up at {game.Speed:G}×: {_catchReport}, worst {_catchWorstSettle:F2} s, longest still picture after it came back {_catchLongestStill:F3} s") : "")}");
                    else if (_readPeakAfter > 0)
                        Finish(false, FormattableString.Invariant($"the movie's reads were not silent after the press (peak RMS {_readPeakAfter:F5})"));
                    else
                        Finish(true, FormattableString.Invariant($"movie advanced from frame {_firstFrame}, skip silenced and cleared its picture in press frame {_requestFrame}, movie reads after the press peak RMS {_readPeakAfter:F5} (before {_readPeakBefore:F5}), game continued on map {world.Map}; {second}"));
                    break;
            }
        }

        /// <summary>The Unity frames after a skip press: picture, mix and output levels, the movie's reads, and the
        /// native skip's progress in game updates.</summary>
        private void TraceSkip(MovieView movie, Interop.FfxGame game, Interop.MoviePlayback p)
        {
            bool ours = p.seq == _skippedSeq;
            if (ours) _readPeakAfter = Math.Max(_readPeakAfter, p.skip_read_peak);
            if (_traced > TraceFrames) return;
            _trace.Clear();
            _trace.Append(FormattableString.Invariant(
                $"ffx: movie skip trace: unity frame {Time.frameCount} (+{Time.frameCount - _requestFrame}, {1000 * (Time.realtimeSinceStartupAsDouble - _skipAt):F0} ms) picture={(movie.PictureVisible ? "shown" : "gone")}"));
            _trace.Append(FormattableString.Invariant(
                $" press frame {movie.SkipPressFrame} picture-gone frame {movie.SkipPictureFrame} mix={game.AudioMixLevel():F5} output={p.output_level:F5}"));
            if (ours)
                _trace.Append(FormattableString.Invariant(
                    $" read={p.read_level:F5} reads-after-press={p.skip_reads} read-peak={p.skip_read_peak:F5} held={p.skip_held} silenced-after={p.skip_silenced_after} flushed={p.skip_flushed} applied-after={p.skip_applied_after} ended-after={p.skip_ended_after} updates={game.SnapshotUpdate - _requestUpdate}"));
            else
                _trace.Append($" movie {(_skippedName.Length > 0 ? _skippedName : "-")} gone (open now {p.seq}) updates={game.SnapshotUpdate - _requestUpdate}");
            Debug.Log(_trace.ToString());
            _traced++;
        }

        /// <summary>One sample of the sound's lead on the picture: the mixed seconds heard so far
        /// (<see cref="Interop.FfxGame.GameState.AudioHeardFrames"/>) minus the native movie's time. Only its change over
        /// the movie means anything (the mix started before the movie).</summary>
        private void SampleSoundLead(Interop.FfxGame game, long frame, double now, UnityEngine.Video.VideoPlayer video)
        {
            var s = game.State;
            // the played frames mapped back onto the mix push by push (the queue was filled at several rates: one rate
            // for all of it misreads the catch-up's changes as drift)
            double heard = s.AudioHeardFrames / 48000.0;
            _soundLead.Add((now, heard - frame * 1001.0 / 30000));
            // what is seen and heard: the heard sound (mix seconds are movie seconds) less the picture Unity shows, from
            // the first sample (Unity's own DSP buffer is the same throughout); a seek's jump or a restart are left in
            if (video.frame >= 0 && video.frameRate > 0)
            {
                var mv = MovieView.Instance;
                double shown = mv != null && mv.PictureVisible && mv.ShownMovieTime > 0
                    ? mv.ShownMovieTime
                    : video.frame / video.frameRate;
                if (double.IsNaN(_lip0)) (_lip0, _lipShown0) = (heard, shown);
                else
                {
                    _lipSync.Add((now, (heard - _lip0) - (shown - _lipShown0)));
                    _movieRan.Add(game.RunningSpeed);
                    if (_lipTrace.Count < 4000)
                        _lipTrace.Add((now, ((heard - _lip0) - (shown - _lipShown0)) * 1000, video.playbackSpeed, Time.unscaledDeltaTime * 1000, video.frame, mv?.HoldingForTest == true,
                            mv?.TargetTime ?? 0, mv?.HeardForTest ?? 0, mv?.HeardRateForTest ?? 0));
                }
            }
            if (_syncUpdates0 < 0) { _syncUpdates0 = s.Updates; _syncFrame0 = frame; _syncHeard0 = heard; }
            if (now >= _syncTraceAt + .5)
            {
                _syncTraceAt = now;
                // the game's time (updates at 30 a second) and the sound's, each less the movie's, from the first sample
                double movie = (frame - _syncFrame0) * 1001.0 / 30000;
                _syncTrace.Add((now, heard - _syncHeard0 - movie, (s.Updates - _syncUpdates0) / 30.0 - movie, s.AudioStretchRate, s.AudioStretchGapMs, game.Timing()));
            }
        }

        /// <summary>Logs how the sound's lead on the picture moved over the movie: the medians of half-second windows after
        /// the first two seconds (a block is 33 ms of mix, so single samples step), their range and their drift per
        /// minute. Logged for comparison between speeds (a ×1 run is the baseline).</summary>
        private void ReportSoundSync(Interop.FfxGame game)
        {
            if (_soundLead.Count < 2) { Debug.Log("ffx: movie sound sync: no samples"); return; }
            double start = _soundLead[0].at + 2;
            var medians = new List<(double at, double lead)>();
            var window = new List<double>();
            double from = start;
            foreach (var (at, lead) in _soundLead)
            {
                if (at < start) continue;
                if (at >= from + .5 && window.Count > 0)
                {
                    window.Sort();
                    medians.Add((from + .25, window[window.Count / 2]));
                    window.Clear();
                    from += .5 * Math.Floor((at - from) / .5);
                }
                window.Add(lead);
            }
            if (medians.Count < 2) { Debug.Log("ffx: movie sound sync: too short"); return; }
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var (_, lead) in medians) { lo = Math.Min(lo, lead); hi = Math.Max(hi, lead); }
            // least-squares drift
            double n = medians.Count, sx = 0, sy = 0, sxx = 0, sxy = 0;
            foreach (var (at, lead) in medians) { sx += at; sy += lead; sxx += at * at; sxy += at * lead; }
            double slope = (n * sxy - sx * sy) / Math.Max(1e-9, n * sxx - sx * sx);
            double worst = 0;
            foreach (var (at, lead) in medians) worst = Math.Max(worst, Math.Abs(lead - (sy / n + slope * (at - sx / n))));
            var st = game.State;
            if (GameSettings.Flag("movie-lip-trace"))
                foreach (var t in _lipTrace)
                    Debug.Log(FormattableString.Invariant($"ffx: movie lip trace: {t.at:F3} {t.lip:F1} {t.speed:F3} {t.dt:F1} {t.frame} {(t.held ? 1 : 0)} {t.target:F4} {t.clock:F4} {t.rate:F3}"));
            foreach (var t in _syncTrace)
                Debug.Log(FormattableString.Invariant($"ffx: movie sync trace: {t.at:F2} s, sound less movie {t.lead * 1000:F1} ms, game less movie {t.gameLead * 1000:F1} ms, stretch rate {t.rate:F3}, game less sound clock {t.gap:F1} ms; host {t.timing}"));
            {
                var lip = _lipSync.FindAll(x => x.at >= start).ConvertAll(x => x.lead);
                if (lip.Count > 1)
                {
                    lip.Sort();
                    double med = lip[lip.Count / 2];
                    double ran = MedianOf(_movieRan);
                    double pace = LipPace(ran);
                    if (double.IsNaN(pace)) _lipUnscored = true;
                    Debug.Log(FormattableString.Invariant($"ffx: movie lip sync: speed ×{game.Speed:G}, {lip.Count} frames, heard sound less picture shown from its median: 1st percentile {(lip[(int)(lip.Count * .01)] - med) * 1000 / pace:F1} ms, 99th {(lip[(int)(lip.Count * .99)] - med) * 1000 / pace:F1} ms, extremes {(lip[0] - med) * 1000 / pace:F1} to {(lip[^1] - med) * 1000 / pace:F1} ms (wall); picture behind the game's frame {MovieView.Instance?.HeardBehind * 1000:F0} ms (movie, at the end); movie sound slips (reads over a chunk late) {game.State.MovieSlips}; picture holds {MovieView.Instance?.HoldsForTest}; reader gaps {game.State.MovieGapFrames / 48.0:F0} ms in {game.State.MovieShortReads} short reads; game speed asked ×{game.Speed:G}, ran ×{ran:G} in the movie (median); game picture decode {(game.State.MovieUndecodedPackets > 0 ? $"skipped ({game.State.MovieUndecodedPackets} packets, {game.State.MovieUndecodedFrames} frames)" : "on")}"));
                }
            }
            Debug.Log(FormattableString.Invariant($"ffx: movie sound sync: speed ×{game.Speed:G}, {medians.Count} half-second medians over {medians[^1].at - medians[0].at:F1} s, lead range {(hi - lo) * 1000:F1} ms ({lo * 1000:F1} to {hi * 1000:F1} ms from the first sample), drift {slope * 60000:F1} ms a minute, worst off the drift line {worst * 1000:F1} ms; stretch rate {st.AudioStretchRate:F3}, delay {st.AudioStretchMs:F1} ms, {st.AudioStretchBlocks} blocks at {st.AudioStretchMeanUs:F1} µs mean, {st.AudioStretchWorstUs:F1} µs worst"));
        }

        /// <summary>The game ticks Unity draws: the ticks when the previous and current snapshots came, <paramref name="alpha"/>
        /// of the way between (null when either snapshot is no longer in the native record).</summary>
        /// <summary>What a lip figure's movie seconds are divided by to give wall seconds: the speed the game ran at
        /// while the movie played (a capped movie's ×2, not the ×8 asked for), ×1 at least. NaN when no sample saw it run
        /// (0): the figures can't be scored, and the run fails rather than fall back to the speed asked.</summary>
        internal static double LipPace(double ran) => ran > 0 ? Math.Max(1, ran) : double.NaN;

        /// <summary>The median of <paramref name="values"/> (0 when empty).</summary>
        internal static double MedianOf(List<double> values)
        {
            if (values.Count == 0) return 0;
            var sorted = new List<double>(values);
            sorted.Sort();
            return sorted[sorted.Count / 2];
        }

        internal static double? DrawnTicks(Interop.GameState s, uint? previous, uint current, float alpha)
        {
            long? prev = null, cur = null;
            for (int i = 0; i < s.SnapshotUpdates.Length && i < s.SnapshotTicks.Length; i++)
            {
                if (previous is uint p && s.SnapshotUpdates[i] == p) prev = s.SnapshotTicks[i];
                if (s.SnapshotUpdates[i] == current) cur = s.SnapshotTicks[i];
            }
            if (cur is not long c) return null;
            long a = prev ?? c;
            return a + (c - a) * (double)alpha;
        }

        /// <summary>What underrun <paramref name="i"/> found (frames queued and asked, time since the last push), when the
        /// native side recorded it.</summary>
        private static string UnderrunDetail(Interop.GameState s, int i)
        {
            if (i >= s.AudioUnderrunHad.Length || i >= s.AudioUnderrunAsked.Length || i >= s.AudioUnderrunSincePushUs.Length) return "";
            long since = s.AudioUnderrunSincePushUs[i];
            string push = since == long.MaxValue ? "no push yet" : FormattableString.Invariant($"{since / 1000.0:F1} ms after the last push");
            return FormattableString.Invariant($"; {s.AudioUnderrunHad[i]} frames queued, {s.AudioUnderrunAsked[i]} asked, {push}");
        }

        private void Finish(bool pass, string note)
        {
            if (_done) return;
            _done = true;
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} ({(_audio ? "selftest-audio" : "selftest-movie")}: {note})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            int code = pass ? 0 : 1;
            SelfTestExit.Quit(code);
#if !UNITY_EDITOR
            // Lane B236: SelfTestExit.Quit stops any movie (bounded at MovieView.QuitBound, 3.35 s) and Unity's
            // teardown stops the native game (bounded at 2 s). Should the main-thread quit path still stall for 15 s,
            // this background thread cannot call MovieView/Application.Quit (main-thread-only and the main thread is
            // wedged), so it sets Environment.ExitCode and calls Environment.Exit(code), which passes code directly to
            // the OS exit(2) status without re-entering Application.wantsToQuit.
            new Thread(() =>
            {
                Thread.Sleep(15000);
                Environment.ExitCode = code;
                Debug.LogWarning($"ffx selftest: quit took over 15 s; exiting with code {code}");
                Environment.Exit(code);
            }) { IsBackground = true, Name = "ffx selftest exit" }.Start();
#endif
        }

        private bool CheckMoviePause(Interop.FfxGame game, MovieView movie, double now)
        {
            var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
            switch (_pausePhase)
            {
                case 0:
                    _keys.Press(UnityEngine.InputSystem.Key.Escape);
                    _pauseAt = now;
                    _pausePhase++;
                    break;
                case 1:
                    _keys.ReleaseKeys();
                    if (!game.IsPaused || video.isPlaying)
                    {
                        if (now - _pauseAt > 2) Finish(false, "Escape did not hold the movie");
                        break;
                    }
                    _pauseAt = now;
                    _pausedFrame = video.frame;
                    _pausePhase++;
                    break;
                case 2:
                    if (video.frame != _pausedFrame || !game.IsPaused) { Finish(false, "movie advanced in the Esc menu"); break; }
                    if (now - _pauseAt < .5) break;
                    _heldSeconds += now - _pauseAt;
                    _keys.Press(UnityEngine.InputSystem.Key.Escape);
                    _pauseAt = now;
                    _pausePhase++;
                    break;
                case 3:
                    _keys.ReleaseKeys();
                    if (!game.IsPaused && video.frame > _pausedFrame)
                    {
                        if (video.frame - _pausedFrame > 2) { Finish(false, "movie jumped when the Esc menu closed"); break; }
                        Debug.Log($"ffx: movie speed check: Escape paused at {_pausedFrame}; resumed at {video.frame}");
                        _pausePhase++;
                    }
                    else if (now - _pauseAt > 2) Finish(false, "movie did not resume after Escape");
                    break;
            }
            return !_done;
        }

        /// <summary>Restarts the decoder from frame 0 while the game's movie is seconds in, twice, the way a pack or F8 does:
        /// the stock movie's own file registered as its replacement (sound kept on the game's mix), then removed again (back
        /// to the stock decode). Each time the picture must come back and be within <see cref="CatchUpNear"/> s of the
        /// game's movie time no later than <see cref="CatchUpLimit"/> s after its first frame. False once it has failed.</summary>
        private bool CheckCatchUp(Interop.FfxGame game, MovieView movie, Interop.MoviePlayback playback, double now)
        {
            const double secondsPerFrame = 1001.0 / 30000;
            double movieTime = playback.frame * secondsPerFrame;
            var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
            // MovieView's own frame against its own target, both from its last LateUpdate (this Update runs before it).
            double lead = movie.ShownLead;
            // From the picture's return until 5 s of movie after the last restart (not the end-of-movie hold).
            if (_catchPhase is CatchSettle or CatchGo or CatchDone && movie.PictureVisible && !game.IsPaused
                && movieTime < _catchMovieTime + 5)
            {
                if (video.frame != _catchStillFrame) (_catchStillSince, _catchStillFrame, _catchStillNative) = (now, video.frame, playback.frame);
                else if (playback.frame > _catchStillNative) _catchLongestStill = Math.Max(_catchLongestStill, now - _catchStillSince);
            }
            else _catchStillFrame = -1;
            switch (_catchPhase)
            {
                case CatchImport:
                    if (!movie.PictureVisible || movie.MovieName.Length == 0) break;
                    _catchImport = game.ImportMovie(movie.MovieName); // the cache file the stock decode already uses
                    _catchPhase = CatchAppear;
                    break;
                case CatchAppear:
                    if (_catchImport is not { IsCompleted: true } || movieTime < CatchUpAppear) break;
                    if (!_catchImport.IsCompletedSuccessfully) { Finish(false, $"catch-up: no movie file ({_catchImport.Exception?.GetBaseException().Message})"); break; }
                    string file = Path.GetFullPath(_catchImport.Result);
                    try { _catchRegistration = AudioReplacements.RegisterMovieFile(movie.MovieName, file, replaceSound: false, root: Path.GetDirectoryName(file)); }
                    catch (ArgumentException e) { Finish(false, "catch-up: " + e.Message); break; }
                    Restarted("a replacement appeared", movie, movieTime, now);
                    break;
                case CatchBack:
                    if (!movie.PictureVisible) _catchCleared = true;
                    else if (_catchCleared)
                    {
                        _catchBackAt = now;
                        _catchBackLead = lead;
                        _catchTraceAt = 0;
                        _catchPhase = CatchSettle;
                        break;
                    }
                    if (now - _catchAt > 5) Finish(false, $"catch-up: the picture did not come back within 5 s after {_catchWhat} (cleared {_catchCleared})");
                    break;
                case CatchSettle:
                    if (now >= _catchTraceAt)
                    {
                        _catchTraceAt = now + .1;
                        Debug.Log(FormattableString.Invariant(
                            $"ffx: movie catch-up trace: +{now - _catchBackAt:F3}s frame {video.frame} target {movie.TargetTime:F3}s native {movieTime:F3}s lead {lead:+0.000;-0.000} decoder {video.playbackSpeed:F3}× playing {video.isPlaying} seeks {movie.Seeks - _catchSeeks}, last took {movie.LastSeekTook:F3}s"));
                    }
                    if (Math.Abs(lead) <= CatchUpNear)
                    {
                        double settle = now - _catchBackAt;
                        _catchWorstSettle = Math.Max(_catchWorstSettle, settle);
                        string line = FormattableString.Invariant(
                            $"{_catchWhat} at movie {_catchMovieTime:F2} s: picture back {_catchBackAt - _catchAt:F2} s later at {_catchBackLead:+0.00;-0.00} s, within {CatchUpNear:F2} s after {settle:F2} s ({lead:+0.000;-0.000} s), {movie.Seeks - _catchSeeks} seek(s), last took {movie.LastSeekTook:F3} s");
                        Debug.Log("ffx: movie catch-up: " + line);
                        _catchReport.Append(_catchReport.Length > 0 ? "; " : "").Append(line);
                        _catchPhase = _catchRegistration != null ? CatchGo : CatchDone;
                    }
                    else if (now - _catchBackAt > CatchUpLimit)
                        Finish(false, FormattableString.Invariant(
                            $"catch-up: the picture was still {lead:+0.00;-0.00} s off the game's movie time {now - _catchBackAt:F2} s after it came back ({_catchWhat} at movie {_catchMovieTime:F2} s, back at {_catchBackLead:+0.00;-0.00} s, {movie.Seeks - _catchSeeks} seek(s))"));
                    break;
                case CatchGo when movieTime >= CatchUpGo:
                    _catchRegistration!.Dispose();
                    _catchRegistration = null;
                    Restarted("the replacement went", movie, movieTime, now);
                    break;
            }
            return !_done;
        }

        private const int CatchImport = 0, CatchAppear = 1, CatchBack = 2, CatchSettle = 3, CatchGo = 4, CatchDone = 5;

        private void Restarted(string what, MovieView movie, double movieTime, double now)
        {
            _catchWhat = what;
            _catchAt = now;
            _catchMovieTime = movieTime;
            _catchSeeks = movie.Seeks;
            _catchCleared = false;
            _catchPhase = CatchBack;
        }

        /// <summary>The owner's build-020 case (B18): a movie entered at the game's speed (×8 asked), dropped to ×1 mid-movie,
        /// then the Esc menu opened, the speed set to ×2 in it and the menu closed. Each step logs the time to the first
        /// picture, the native queue, the heard sound against the picture shown and the game's frame, and the longest
        /// still picture since the step before (a stall).</summary>
        private void OwnerSteps(Interop.FfxGame game, MovieView movie, Interop.MoviePlayback p, double now)
        {
            var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
            if (_ownerOpenAt == 0 && movie.MovieName.Length > 0) { _ownerOpenAt = now; OwnerLog(game, movie, p, now, "opened"); }
            if (_ownerOpenAt == 0) return;
            bool paused = game.IsPaused || p.paused;
            if (video.frame != _ownerFrame || paused) { _ownerStill = -1; _ownerFrame = video.frame; }
            else if (_ownerStill < 0) _ownerStill = now;
            else _ownerLongestStill = Math.Max(_ownerLongestStill, now - _ownerStill);
            if (now - _ownerTraceAt >= .5) { _ownerTraceAt = now; OwnerLog(game, movie, p, now, "trace"); }
            switch (_ownerStep)
            {
                case 0 when movie.PictureVisible && video.frame >= 0:
                    OwnerLog(game, movie, p, now, FormattableString.Invariant($"first picture {now - _ownerOpenAt:F3} s after the open"));
                    _ownerStep++; _ownerAt = now;
                    break;
                case 1 when now - _ownerAt >= 3:
                    OwnerLog(game, movie, p, now, "step: speed to ×1");
                    game.SetSpeed(1);
                    _ownerStep++; _ownerAt = now; _ownerLongestStill = 0;
                    break;
                case 2 when now - _ownerAt >= 4:
                    OwnerLog(game, movie, p, now, "step: Esc menu open");
                    _keys.Press(UnityEngine.InputSystem.Key.Escape);
                    _ownerStep++; _ownerAt = now;
                    break;
                case 3:
                    _keys.ReleaseKeys();
                    if (!game.IsPaused) { if (now - _ownerAt > 2) Finish(false, "owner steps: Esc did not open the menu over the movie"); break; }
                    _ownerPausedFrame = video.frame;
                    _ownerStep++; _ownerAt = now;
                    break;
                case 4 when now - _ownerAt >= 1:
                    game.SetSpeed(2);
                    OwnerLog(game, movie, p, now, "step: speed set to ×2 in the menu; Esc closes it");
                    _keys.Press(UnityEngine.InputSystem.Key.Escape);
                    _ownerStep++; _ownerAt = now;
                    break;
                case 5:
                    _keys.ReleaseKeys();
                    if (!game.IsPaused && video.frame > _ownerPausedFrame)
                    {
                        OwnerLog(game, movie, p, now, FormattableString.Invariant($"resumed at decoder frame {video.frame} (held at {_ownerPausedFrame}) {now - _ownerAt:F3} s after the close"));
                        _ownerStep++; _ownerAt = now; _ownerLongestStill = 0;
                    }
                    else if (now - _ownerAt > 3) Finish(false, "owner steps: the movie did not resume after the Esc menu");
                    break;
                case 6 when now - _ownerAt >= 4:
                    OwnerLog(game, movie, p, now, "step: 4 s at ×2 after the menu");
                    _ownerStep++;
                    break;
            }
        }

        private void OwnerLog(Interop.FfxGame game, MovieView movie, Interop.MoviePlayback p, double now, string what)
        {
            var video = movie.GetComponent<UnityEngine.Video.VideoPlayer>();
            var s = game.State;
            double heard = Interop.FfxGame.MovieHeard(out double rate);
            double shown = video.frame >= 0 && video.frameRate > 0 ? video.frame / video.frameRate : double.NaN;
            Debug.Log(FormattableString.Invariant($"ffx: movie owner steps: {what}; at {now - _ownerOpenAt:F2} s, speed ×{game.Speed:G}, paused {game.IsPaused}, native frame {p.frame} ({p.frame * 1001.0 / 30000:F2} s), decoder frame {video.frame} at {video.playbackSpeed:F3}×, movie sound heard {heard:F3} s less picture shown {(heard >= 0 ? (heard - shown) * 1000 : double.NaN):F0} ms, picture behind the game's frame {movie.HeardBehind * 1000:F0} ms, queue {s.AudioQueuedMs:F1} ms, stretch rate {rate:F3}, slips {s.MovieSlips}, longest still picture since the last step {_ownerLongestStill:F3} s; {game.Timing()}"));
        }

        /// <summary>--media-menu-pause (B18, the owner's "audio keeps playing" in a paused cutscene): on the scene after the
        /// movie, 2 s in, the Esc menu opens for 2 s and closes. The game's own sound (voices, music through the native
        /// mix) must go silent and hold: no frame pulled past the fade, nothing mixed, the queue kept; and come back
        /// after. Each window logs the output level, the frames pulled and mixed, and the queue. True when done.</summary>
        private bool MenuPauseDone(Interop.FfxGame game, double now)
        {
            var s = game.State;
            float level = game.MovieState().output_level;
            switch (_menuStep)
            {
                case 0:
                    _menuAt = now; _menuStep++;
                    break;
                case 1:
                    _menuPeakBefore = Math.Max(_menuPeakBefore, level);
                    if (now - _menuAt < 2) break;
                    // Esc opens the menu only when it routes there: not while a screen holds the input (the next map's
                    // load, round 11's miss) or a game menu is up. Wait up to 10 s more for it.
                    var route = UI.PcMenuRouting.Route(GameHost.Instance?.View.Current, GameHost.Instance?.Captured ?? true);
                    if (route != UI.EscapeRoute.OpenMenu)
                    {
                        if (now - _menuAt > 12) { _menuReport = $"Esc never routed to the menu (route {route})"; return true; }
                        break;
                    }
                    _keys.Press(UnityEngine.InputSystem.Key.Escape);
                    _menuAt = now; _menuStep++;
                    break;
                case 2:
                    _keys.ReleaseKeys();
                    if (!game.IsPaused)
                    {
                        if (now - _menuAt > 2)
                        {
                            var r = UI.PcMenuRouting.Route(GameHost.Instance?.View.Current, GameHost.Instance?.Captured ?? true);
                            _menuReport = $"the Esc menu did not open (route {r})"; return true;
                        }
                        break;
                    }
                    // past the 5 ms fade (two of Unity's DSP buffers): what is held from here on
                    if (now - _menuAt < .1) break;
                    (_menuPulled, _menuMixed, _menuQueued) = (GameHost.Instance?.AudioFrames ?? 0, s.AudioStretchIn, s.AudioQueued);
                    _menuAt = now; _menuStep++;
                    break;
                case 3:
                    bool pauseAll = UI.OptionsPanel.EscMusicPausedForRun();
                    if (pauseAll)
                    {
                        _menuPeakIn = Math.Max(_menuPeakIn, level);
                    }
                    else
                    {
                        var buses = s.AudioBusLevelOut;
                        if (buses != null)
                            for (int b = 2; b < Math.Min(5, buses.Length); b++)
                                _menuPeakIn = Math.Max(_menuPeakIn, (float)buses[b]);
                    }
                    if (now - _menuAt < 2) break;
                    long pulled = (GameHost.Instance?.AudioFrames ?? 0) - _menuPulled, mixed = s.AudioStretchIn - _menuMixed;
                    _menuIn = FormattableString.Invariant($"in the menu {now - _menuAt:F1} s: {(pauseAll ? "output" : "held-bus")} peak RMS {_menuPeakIn:F5}, {pulled} frames pulled, {mixed} mixed, queue {_menuQueued} → {s.AudioQueued} frames");
                    _menuOk = pauseAll
                        ? _menuPeakIn < 1e-4 && mixed == 0 && Math.Abs(s.AudioQueued - _menuQueued) <= 1
                        : _menuPeakIn < 1e-4 && mixed == 0;
                    _keys.Press(UnityEngine.InputSystem.Key.Escape);
                    _menuAt = now; _menuStep++;
                    break;
                case 4:
                    _keys.ReleaseKeys();
                    if (game.IsPaused) { if (now - _menuAt > 2) { _menuOk = false; _menuReport = "the Esc menu did not close; " + _menuIn; return true; } break; }
                    _menuAt = now; _menuStep++;
                    break;
                case 5:
                    _menuPeakAfter = Math.Max(_menuPeakAfter, level);
                    if (now - _menuAt < 2) break;
                    _menuOk &= _menuPeakAfter > 1e-4;
                    _menuReport = FormattableString.Invariant($"before the menu output peak RMS {_menuPeakBefore:F5}; {_menuIn}; after it 2 s peak RMS {_menuPeakAfter:F5}");
                    _menuStep++;
                    return true;
                default:
                    return true;
            }
            return false;
        }

        /// <summary>The title's way to a new game: Start through the campfire opening, New Game (row 0) on the title,
        /// Confirm on what follows, until the opening movie shows. False while it is still on the way.</summary>
        private bool FromTitle(Interop.FfxGame game, Api.World world, double now)
        {
            const int Confirm = 0x1c, Up = 0xc8, StartButton = 0x30, TitleMap = 0x17, OpeningMap = 0x15d;
            if (_titleKey != 0 && now >= _titleTap - .45) { game.ScanInput(_titleKey, false); _titleKey = 0; }
            if (now < _titleTap) return false;
            if (world.Map == OpeningMap) _titleKey = StartButton;
            else if (world.Map == TitleMap && UI.Ui.Instance?.Messages.TitleChoices is { Cursor: >= 0 } title)
                _titleKey = title.Cursor == 0 ? Confirm : Up;
            else if (game.MovieState().playing) return true;
            else _titleKey = Confirm;
            game.ScanInput(_titleKey, true);
            _titleTap = now + .7;
            return false;
        }


        private void OnDestroy()
        {
            _keys.Dispose();
            _registration?.Dispose();
            _catchRegistration?.Dispose();
            if (_tone != null) Destroy(_tone);
        }
    }
}
