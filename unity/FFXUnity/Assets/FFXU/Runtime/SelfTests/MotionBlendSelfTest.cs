// FFXU (lane B157, anim-snapshot): self-test (--selftest-motion-blend) that checks the actor motion
// blend countdown, clip span and loop counts update by update across stand -> walk -> stand.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.InputSystem;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-motion-blend --devsave=7 --assume-focus --mute</c>: waits for field player control,
    /// records the leader and one NPC across stand -&gt; walk -&gt; stand, logs motion id, frame, speed,
    /// hokan, next hokan, remaining hokan countdown, clip start/end/length and loop counts, and verifies
    /// that the hokan countdown runs down across a motion change and the clip range matches the motion.
    /// Off and zero-cost when <c>--selftest-motion-blend</c> is not passed.
    /// </summary>
    [DefaultExecutionOrder(1115)]
    internal sealed class MotionBlendSelfTest : MonoBehaviour
    {
        private const int Stand1Updates = 15;
        private const int WalkUpdates = 45;
        private const int Stand2Updates = 45;
        private const float FixedStep = 1f / 256f;

        private readonly SelfTestProgress _stall = new("MotionBlend");
        private FfxGame? _game;
        private bool _walking;
        private bool _finished;
        private int _waitSerial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-motion-blend"))
                new GameObject("Motion blend self-test").AddComponent<MotionBlendSelfTest>();
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy()
        {
            Walk(false);
        }

        private static void Say(string what) => Debug.Log($"ffx selftest motion-blend: {what}");

        /// <summary>Formats one actor's motion blend, clip range, and loop fields for diagnostics.</summary>
        internal static string FormatActor(string tag, uint update, string phase, Actor a)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} u={1} phase={2} slot={3} model={4} mot=0x{5:x8} frame={6:F2} speed={7:F2} hokan={8} next={9} left={10} done={11} clip=[{12:F2}..{13:F3} len={14:F2}] loops_left={15} loop=0x{16:x4}",
                tag, update, phase, a.Slot, a.Model, a.Motion, a.MotionFrame, a.MotionSpeed,
                a.MotionHokan, a.MotionNextHokan, a.MotionHokanLeft, BlendDone(a) ? 1 : 0,
                a.MotionStart, a.MotionEnd, a.MotionLength, a.MotionLoopsLeft, a.MotionLoop);
        }

        /// <summary><c>flags</c> bit 16: <c>SG_BlendToTarget</c> made its last (1/1) step; cleared by <c>Ch_SetMotionSeq</c>.</summary>
        internal const uint BlendDoneFlag = 0x10000;

        internal static bool BlendDone(Actor a) => (a.Flags & BlendDoneFlag) != 0;

        /// <summary>
        /// Blend steps still to come, the landing step included: 0 once the done bit is set, else
        /// <see cref="Actor.MotionHokanLeft"/>. The game takes exactly one per applied update.
        /// </summary>
        internal static int StepsLeft(Actor a) => BlendDone(a) ? 0 : a.MotionHokanLeft;

        /// <summary>
        /// The game's weight toward the new clip at this snapshot: <c>1 - left / hokan</c> while blending, 1 once done.
        /// </summary>
        internal static float BlendWeight(Actor a)
        {
            int steps = StepsLeft(a);
            int hokan = Math.Max(1, (int)a.MotionHokan);
            return steps <= 0 ? 1f : Mathf.Clamp01(1f - (float)steps / hokan);
        }

        /// <summary>
        /// Applied motion updates since the clip started (<c>(frame - start) / speed</c>), or -1 when the frame can't
        /// tell (no speed, past the first loop, or not a whole number of steps).
        /// </summary>
        internal static int StepsFromStart(Actor a)
        {
            if (!(a.MotionSpeed > 0.05f) || a.MotionLength <= 0f) return -1;
            float d = a.MotionFrame - a.MotionStart;
            if (d < -1e-3f || d >= a.MotionLength) return -1;
            return WholeSteps(d / a.MotionSpeed);
        }

        /// <summary>
        /// Applied motion updates between two samples of one clip (<c>SG_UpdateMotion</c> moves the frame by the speed,
        /// wrapping by the length, and the blend by one step per applied update), or -1 when the frame can't tell (no
        /// speed, parked on the last loop, or not a whole number of steps).
        /// </summary>
        internal static int StepsBetween(float prevFrame, short prevLoops, Actor a)
        {
            if (!(a.MotionSpeed > 0.05f) || a.MotionLength <= 0f) return -1;
            if (prevLoops == 1 && a.MotionLoopsLeft == 1 && a.MotionFrame == prevFrame) return -1;
            float d = a.MotionFrame - prevFrame;
            if (d < -1e-3f) d += a.MotionLength;
            if (d < -1e-3f) return -1;
            return WholeSteps(d / a.MotionSpeed);
        }

        /// <summary>
        /// The count k applied updates after <c>Ch_SetMotionSeq</c>: <c>hokan - k</c>, or one less when a script set
        /// the motion after that update's frame step but before its blend step (frame still at the start, one step
        /// taken; seen on local-box for a hokan-1 change at frame 0 with the done bit).
        /// </summary>
        internal static bool FirstCountMatches(int hokan, int k, int steps)
            => steps == Math.Max(0, hokan - k) || steps == Math.Max(0, hokan - k - 1);

        private static int WholeSteps(float k)
        {
            int n = Mathf.RoundToInt(k);
            return Mathf.Abs(k - n) < 0.05f ? n : -1;
        }

        /// <summary>The run's verdict: null on a pass, else what failed.</summary>
        internal static string? Verdict(BlendTracker leader, BlendTracker npc)
        {
            if (leader.Failure != null) return leader.Failure;
            if (npc.Failure != null) return npc.Failure;
            if (leader.Samples == 0) return "no leader samples recorded";
            if (npc.Samples == 0) return "no NPC samples recorded";
            if (leader.DistinctMotions.Count < 2)
                return $"leader did not change motion across stand -> walk -> stand ({leader.DistinctMotions.Count} motion id)";
            if (leader.MaxHokanSeen < 2) return $"leader never blended over more than one frame (max hokan {leader.MaxHokanSeen})";
            if (leader.BlendsChecked == 0) return "no leader motion change seen within its clip's first loop";
            if (leader.BlendsCompleted == 0) return "no leader blend ran to the done bit (flags 0x10000)";
            if (leader.ActiveClipSamples == 0) return "no active clip (MotionLength > 0) observed on leader";
            return null;
        }

        /// <summary>
        /// Checks that an actor's active clip range (<see cref="Actor.MotionStart"/>,
        /// <see cref="Actor.MotionEnd"/>, <see cref="Actor.MotionLength"/>) is self-consistent with
        /// <c>Ch_SetMotionSeq</c> (<c>length = end_exclusive - start</c>, <c>stored_end = end_exclusive - 1/256</c>)
        /// and brackets <see cref="Actor.MotionFrame"/>.
        /// </summary>
        internal static bool ClipRangeMatches(Actor a, out string detail)
        {
            if (a.MotionLength <= 0f)
            {
                detail = "inactive clip (length <= 0)";
                return true;
            }
            float expectedLength = (a.MotionEnd + FixedStep) - a.MotionStart;
            float lenDiff = Mathf.Abs(expectedLength - a.MotionLength);
            if (lenDiff > 1e-3f)
            {
                detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "length mismatch: (end+1/256)-start={0:F4} vs len={1:F4} (diff={2:F4})",
                    expectedLength, a.MotionLength, lenDiff);
                return false;
            }
            if (a.MotionFrame < a.MotionStart - 0.05f || a.MotionFrame > a.MotionEnd + 2.0f)
            {
                detail = string.Format(
                    CultureInfo.InvariantCulture,
                    "frame {0:F2} outside clip [{1:F2}..{2:F3}]",
                    a.MotionFrame, a.MotionStart, a.MotionEnd);
                return false;
            }
            detail = "ok";
            return true;
        }

        private void Walk(bool on)
        {
            if (_game == null) return;
            if (on == _walking) return;
            var down = ScanCode.Of(Key.DownArrow);
            var left = ScanCode.Of(Key.LeftArrow);
            if (down.HasValue) _game.ScanInput(down.Value, on);
            if (left.HasValue) _game.ScanInput(left.Value, on);
            _walking = on;
            if (GameHost.Instance is { } host)
                host.Capture(this, on);
        }

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            yield return WaitFor(
                deadline,
                s => s.World.PlayerControl && !s.World.Battle && !s.World.MapChange
                    && s.World.Level.StartsWith("/map/", StringComparison.Ordinal)
                    && StateView3D.Instance is { } w && w.MapLevel == s.World.Level && w.ModelsPending == 0,
                "field with player control",
                SelfTestProgress.BootStallSeconds);
            if (_finished) yield break;

            var host = GameHost.Instance!;
            _game = host.Game!;

            // Brief settle after room load so initial idle motion is steady.
            double settleUntil = Time.realtimeSinceStartupAsDouble + 0.5;
            while (Time.realtimeSinceStartupAsDouble < settleUntil)
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    Finish(false, "timed out during settle");
                    yield break;
                }
                yield return null;
            }

            if (host.View.Current is not { } initial)
            {
                Finish(false, "no current snapshot after settle");
                yield break;
            }

            Actor? initialLeader = FindLeader(initial);
            Actor? initialNpc = FindNpc(initial);
            if (initialLeader == null)
            {
                Finish(false, $"no player actor found in {initial.World.Level} ({initial.Actors.Count} actors)");
                yield break;
            }
            if (initialNpc == null)
            {
                Finish(false, $"no NPC actor found in {initial.World.Level} ({initial.Actors.Count} actors)");
                yield break;
            }

            ushort leaderSlot = initialLeader.Slot;
            ushort npcSlot = initialNpc.Slot;
            string npcModel = initialNpc.Model;
            Say($"started in {initial.World.Level} (map {initial.World.Map}) leader=#{leaderSlot} ({initialLeader.Model}) npc=#{npcSlot} ({npcModel})");

            var leader = new BlendTracker("leader");
            var npc = new BlendTracker("npc");
            uint lastUpdate = initial.Update;

            yield return SamplePhase(host, deadline, "stand1", Stand1Updates, leaderSlot, npcSlot, npcModel, leader, npc, () => lastUpdate, u => lastUpdate = u);
            if (_finished) yield break;

            Walk(true);
            yield return SamplePhase(host, deadline, "walk", WalkUpdates, leaderSlot, npcSlot, npcModel, leader, npc, () => lastUpdate, u => lastUpdate = u);
            Walk(false);
            if (_finished) yield break;

            yield return SamplePhase(host, deadline, "stand2", Stand2Updates, leaderSlot, npcSlot, npcModel, leader, npc, () => lastUpdate, u => lastUpdate = u);
            if (_finished) yield break;

            Say(leader.Summary());
            Say(npc.Summary());

            string? why = Verdict(leader, npc);
            if (why != null)
            {
                Finish(false, why + " | " + leader.Summary() + " | " + npc.Summary());
                yield break;
            }

            Finish(true, leader.Summary() + " | " + npc.Summary());
        }

        private IEnumerator SamplePhase(
            GameHost host,
            double deadline,
            string phase,
            int targetUpdates,
            ushort leaderSlot,
            ushort npcSlot,
            string npcModel,
            BlendTracker leaderTrack,
            BlendTracker npcTrack,
            Func<uint> getLastUpdate,
            Action<uint> setLastUpdate)
        {
            int collected = 0;
            while (collected < targetUpdates)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, $"timed out during phase {phase} ({collected}/{targetUpdates} updates)");
                    yield break;
                }
                if (host.Error is { Length: > 0 } err)
                {
                    Finish(false, $"game error during phase {phase}: {err}");
                    yield break;
                }
                if (host.View.Current is { } s)
                {
                    if (_stall.Check(now, $"phase {phase}", s.Update, SelfTestProgress.DefaultStallSeconds, $"phase {phase} game updates"))
                    {
                        Finish(false, _stall.Message);
                        yield break;
                    }
                    if (s.Update != getLastUpdate())
                    {
                        setLastUpdate(s.Update);
                        collected++;
                        Actor? leader = FindBySlot(s, leaderSlot);
                        Actor? npc = FindBySlot(s, npcSlot);
                        if (leader != null && (leaderTrack.Record(s.Update, leader) || collected <= 2 || collected % 15 == 0))
                            Say(FormatActor("leader", s.Update, phase, leader));
                        if (npc != null && npc.Model == npcModel
                            && (npcTrack.Record(s.Update, npc) || collected == 1 || collected % 20 == 0))
                            Say(FormatActor("npc", s.Update, phase, npc));
                    }
                }
                yield return null;
            }
        }

        private IEnumerator WaitFor(double deadline, Func<Snapshot, bool> ready, string what, double stallSeconds)
        {
            int serial = ++_waitSerial;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline)
                {
                    Finish(false, $"{what} never came");
                    yield break;
                }
                if (GameHost.Instance is { Error: { Length: > 0 } err })
                {
                    Finish(false, $"game failed while waiting for {what}: {err}");
                    yield break;
                }
                if (GameHost.Instance?.View.Current is { } s)
                {
                    if (_stall.Check(now, what, SelfTestProgress.Combine(serial, s.Update), stallSeconds, what))
                    {
                        Finish(false, _stall.Message);
                        yield break;
                    }
                    if (ready(s)) yield break;
                }
                else if (_stall.Check(now, what, serial, stallSeconds, what))
                {
                    Finish(false, _stall.Message);
                    yield break;
                }
                yield return null;
            }
        }

        private static Actor? FindLeader(Snapshot s)
        {
            for (int i = 0; i < s.Actors.Count; i++)
                if (s.Actors[i].Player) return s.Actors[i];
            return null;
        }

        private static Actor? FindNpc(Snapshot s)
        {
            Actor? fallback = null;
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                if (a.Player) continue;
                if (a.Kind == 2 && a.Drawn && a.Motion != 0) return a;
                if (fallback == null && a.Kind == 2 && a.Motion != 0) fallback = a;
            }
            if (fallback != null) return fallback;
            for (int i = 0; i < s.Actors.Count; i++)
            {
                var a = s.Actors[i];
                if (!a.Player && a.Drawn && a.Motion != 0) return a;
            }
            return null;
        }

        private static Actor? FindBySlot(Snapshot s, ushort slot)
        {
            for (int i = 0; i < s.Actors.Count; i++)
                if (s.Actors[i].Slot == slot) return s.Actors[i];
            return null;
        }

        private void Finish(bool ok, string detail)
        {
            if (_finished) return;
            _finished = true;
            Walk(false);
            string line = $"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-motion-blend): {detail}";
            if (ok) Debug.Log(line);
            else Debug.LogError(line);
            SelfTestExit.Quit(ok ? 0 : 1);
        }

        /// <summary>
        /// Checks one actor's motion blend fields update by update against what <c>SG_UpdateMotion</c> does: after a
        /// motion change with hokan H the blend steps left (<see cref="StepsLeft"/>) read H-k after k applied updates and
        /// drop by exactly 1 per applied update to 0 (the done bit, <c>flags</c> 0x10000, set on the update after
        /// <c>left</c> first reads 1). Applied updates are counted from the frame's advance over the speed, so a slow
        /// box that samples two steps in one snapshot update, or skips updates, is still checked exactly; the
        /// clip span of one motion only changes with a new blend; loops_left drops by one per wrap only. Pure, so EditMode tests
        /// can feed it actor sequences.
        /// </summary>
        internal sealed class BlendTracker
        {
            public int Samples;
            public int MotionChanges;
            public int BlendsChecked;
            public int BlendsCompleted;
            public int CountdownSteps;
            public int ActiveClipSamples;
            public int LoopWraps;
            public ushort MaxHokanSeen;
            public string? Failure;
            public readonly HashSet<uint> DistinctMotions = new();
            public readonly List<string> Trace = new();

            private readonly string _tag;
            private bool _has;
            private uint _prevUpdate;
            private uint _prevMotion;
            private int _prevSteps;
            private float _prevFrame;
            private short _prevLoops;
            private float _clipStart, _clipLength;
            private bool _blending;

            public BlendTracker(string tag) { _tag = tag; }

            private void Fail(uint update, Actor a, string what)
            {
                if (Failure == null)
                    Failure = string.Format(CultureInfo.InvariantCulture, "{0} u={1} mot=0x{2:x8}: {3}", _tag, update, a.Motion, what);
            }

            /// <summary>One snapshot of the actor. Returns true when this sample is worth logging.</summary>
            public bool Record(uint update, Actor a)
            {
                Samples++;
                DistinctMotions.Add(a.Motion);
                if (a.MotionHokan > MaxHokanSeen) MaxHokanSeen = a.MotionHokan;
                if (a.MotionLength > 0f) ActiveClipSamples++;
                if (!ClipRangeMatches(a, out string clip)) Fail(update, a, clip);

                int steps = StepsLeft(a);
                bool consecutive = _has && update == _prevUpdate + 1;
                bool motionChanged = _has && a.Motion != _prevMotion;
                bool interesting = !_has || motionChanged || steps > 0 || (_has && steps != _prevSteps);

                if (motionChanged)
                {
                    MotionChanges++;
                    _clipStart = a.MotionStart;
                    _clipLength = a.MotionLength;
                    // Ch_SetMotionSeq loads hokan (0 as 1) at the clip's start frame; each applied update since took
                    // one step and moved the frame by the speed.
                    int hokan = Math.Max(1, (int)a.MotionHokan);
                    int k = StepsFromStart(a);
                    if (k >= 0)
                    {
                        BlendsChecked++;
                        if (!FirstCountMatches(hokan, k, steps))
                            Fail(update, a, string.Format(CultureInfo.InvariantCulture,
                                "first blend steps left after the change {0} (left={1} done={2}) after {3} applied updates, expected hokan-{3}={4} (or {5} when set after the frame step)",
                                steps, a.MotionHokanLeft, BlendDone(a) ? 1 : 0, k, Math.Max(0, hokan - k), Math.Max(0, hokan - k - 1)));
                        _blending = steps > 0;
                        if (Trace.Count < 24)
                            Trace.Add(string.Format(CultureInfo.InvariantCulture, "u{0}:new h={1} s={2}", update, a.MotionHokan, steps));
                    }
                    else
                        _blending = false;
                }
                else if (_has)
                {
                    int hokan = Math.Max(1, (int)a.MotionHokan);
                    int hokan1 = hokan - 1;
                    bool spanChanged = a.MotionLength > 0f
                        && (Mathf.Abs(a.MotionStart - _clipStart) > 1e-3f || Mathf.Abs(a.MotionLength - _clipLength) > 1e-3f);
                    // No motion step this update (SG_UpdateMotion not applied): every field holds.
                    bool held = steps == _prevSteps && a.MotionFrame == _prevFrame && !spanChanged;
                    // Ch_SetMotionSeq started another clip under the same id (a motion script): the blend reloads.
                    int fromStart = StepsFromStart(a);
                    bool restarted = hokan1 > 0 && !held && (spanChanged || steps > _prevSteps || a.MotionFrame < _prevFrame - 1e-3f)
                        && (fromStart >= 0 ? FirstCountMatches(hokan, fromStart, steps) && fromStart < hokan : consecutive && steps == hokan1);
                    if (spanChanged && consecutive && !restarted && steps != hokan1)
                        Fail(update, a, string.Format(CultureInfo.InvariantCulture,
                            "clip span changed [{0:F3}+{1:F3}] -> [{2:F3}+{3:F3}] without a new blend (steps {4}, hokan {5})",
                            _clipStart, _clipLength, a.MotionStart, a.MotionLength, steps, a.MotionHokan));
                    // Applied updates since the last sample, read from the frame's advance: one sampled update may hold
                    // two (a slow box) and samples may skip updates; -1 when the frame can't tell.
                    int applied = spanChanged ? -1 : StepsBetween(_prevFrame, _prevLoops, a);
                    if (restarted)
                    {
                        BlendsChecked++;
                        _blending = true;
                        if (Trace.Count < 24)
                            Trace.Add(string.Format(CultureInfo.InvariantCulture, "u{0}:restart h={1} s={2}", update, a.MotionHokan, steps));
                    }
                    else if (!held && (_prevSteps > 0 || steps > 0))
                    {
                        if (applied >= 0 ? steps != Math.Max(0, _prevSteps - applied) : steps > _prevSteps)
                            Fail(update, a, string.Format(CultureInfo.InvariantCulture,
                                "blend steps left {0} -> {1} (left={2} done={3}) over {4} applied updates (frame {5:F2} -> {6:F2}), expected one step per applied update",
                                _prevSteps, steps, a.MotionHokanLeft, BlendDone(a) ? 1 : 0, applied, _prevFrame, a.MotionFrame));
                        else if (steps < _prevSteps)
                        {
                            CountdownSteps += _prevSteps - steps;
                            if (!_blending) _blending = true; // joined part-way: the first sample was mid-blend
                            if (Trace.Count < 24)
                                Trace.Add(string.Format(CultureInfo.InvariantCulture, "u{0}:{1}->{2}", update, _prevSteps, steps));
                            if (steps == 0)
                            {
                                BlendsCompleted++;
                                _blending = false;
                            }
                        }
                    }

                    // Ch_MotionLoopFrame: under one clip, loops_left only drops by one at a wrap (frame back by the
                    // length); on the last loop (1) it parks the frame on the clip's last whole frame instead.
                    // With hokan 1 a restart of the same clip doesn't show in the steps: a jump back may be one.
                    bool wrappedBack = a.MotionFrame < _prevFrame - 1f;
                    if (consecutive && !spanChanged && !restarted && !(hokan1 == 0 && wrappedBack))
                    {
                        if (a.MotionLoopsLeft != _prevLoops)
                        {
                            if (a.MotionLoopsLeft != _prevLoops - 1 || _prevLoops < 1 || (_prevLoops > 1 && !wrappedBack))
                                Fail(update, a, string.Format(CultureInfo.InvariantCulture,
                                    "loops_left {0} -> {1} with frame {2:F2} -> {3:F2}: expected one off per wrap",
                                    _prevLoops, a.MotionLoopsLeft, _prevFrame, a.MotionFrame));
                            else
                                LoopWraps++;
                        }
                        else if (_prevLoops == 1 && wrappedBack)
                            Fail(update, a, string.Format(CultureInfo.InvariantCulture,
                                "frame wrapped {0:F2} -> {1:F2} on the last loop (loops_left 1 parks on the end)",
                                _prevFrame, a.MotionFrame));
                    }
                    if (spanChanged || restarted)
                    {
                        _clipStart = a.MotionStart;
                        _clipLength = a.MotionLength;
                    }
                }
                else
                {
                    _clipStart = a.MotionStart;
                    _clipLength = a.MotionLength;
                }

                _has = true;
                _prevUpdate = update;
                _prevMotion = a.Motion;
                _prevSteps = steps;
                _prevFrame = a.MotionFrame;
                _prevLoops = a.MotionLoopsLeft;
                return interesting;
            }

            public string Summary() => string.Format(CultureInfo.InvariantCulture,
                "{0}: samples={1} motions={2} changes={3} max_hokan={4} blends_checked={5} completed={6} steps={7} active_clips={8} loop_wraps={9} trace=[{10}]",
                _tag, Samples, DistinctMotions.Count, MotionChanges, MaxHokanSeen, BlendsChecked, BlendsCompleted,
                CountdownSteps, ActiveClipSamples, LoopWraps, Trace.Count > 0 ? string.Join(",", Trace) : "none");
        }
    }
}
