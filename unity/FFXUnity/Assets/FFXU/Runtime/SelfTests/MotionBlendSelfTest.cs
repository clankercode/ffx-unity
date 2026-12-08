// FFXU (lane B157, anim-snapshot): diagnostic self-test (--selftest-motion-blend) for actor motion
// blend (hokan), live clip frame range, and loop counts across a stand -> walk -> stand transition.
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
                "{0} u={1} phase={2} slot={3} model={4} mot=0x{5:x8} frame={6:F2} speed={7:F2} hokan={8} next={9} left={10} clip=[{11:F2}..{12:F3} len={13:F2}] loops_left={14} loop=0x{15:x4}",
                tag, update, phase, a.Slot, a.Model, a.Motion, a.MotionFrame, a.MotionSpeed,
                a.MotionHokan, a.MotionNextHokan, a.MotionHokanLeft,
                a.MotionStart, a.MotionEnd, a.MotionLength, a.MotionLoopsLeft, a.MotionLoop);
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
            if (lenDiff > 0.02f)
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

            var stats = new BlendStats();
            uint lastUpdate = initial.Update;

            yield return SamplePhase(host, deadline, "stand1", Stand1Updates, leaderSlot, npcSlot, npcModel, stats, () => lastUpdate, u => lastUpdate = u);
            if (_finished) yield break;

            Walk(true);
            yield return SamplePhase(host, deadline, "walk", WalkUpdates, leaderSlot, npcSlot, npcModel, stats, () => lastUpdate, u => lastUpdate = u);
            Walk(false);
            if (_finished) yield break;

            yield return SamplePhase(host, deadline, "stand2", Stand2Updates, leaderSlot, npcSlot, npcModel, stats, () => lastUpdate, u => lastUpdate = u);
            if (_finished) yield break;

            Say(stats.Summary());

            if (stats.LeaderSamples == 0)
            {
                Finish(false, "no leader samples recorded");
                yield break;
            }
            if (stats.NpcSamples == 0)
            {
                Finish(false, "no NPC samples recorded");
                yield break;
            }
            if (stats.DistinctLeaderMotions.Count < 2)
            {
                Finish(false, $"leader did not change motion across stand -> walk -> stand (saw only {stats.DistinctLeaderMotions.Count} motion id)");
                yield break;
            }
            if (stats.MaxHokanSeen == 0)
            {
                Finish(false, "leader MotionHokan stayed 0 across all samples");
                yield break;
            }
            if (stats.HokanCountdownSteps == 0)
            {
                Finish(false, $"leader MotionHokanLeft never counted down across a motion change (max left seen: {stats.MaxHokanLeftSeen})");
                yield break;
            }
            if (!stats.ReachedSteadyStateAfterBlend)
            {
                Finish(false, "leader MotionHokanLeft never reached steady state (<= 1) after counting down");
                yield break;
            }
            if (stats.ActiveClipSamples == 0)
            {
                Finish(false, "no active clip (MotionLength > 0) observed on leader");
                yield break;
            }
            if (stats.ClipRangeFailure != null)
            {
                Finish(false, $"clip range check failed: {stats.ClipRangeFailure}");
                yield break;
            }

            Finish(true, stats.Summary());
        }

        private IEnumerator SamplePhase(
            GameHost host,
            double deadline,
            string phase,
            int targetUpdates,
            ushort leaderSlot,
            ushort npcSlot,
            string npcModel,
            BlendStats stats,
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
                        if (leader != null)
                            stats.RecordLeader(s.Update, phase, collected, leader);
                        if (npc != null && npc.Model == npcModel)
                            stats.RecordNpc(s.Update, phase, collected, npc);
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
            Application.Quit(ok ? 0 : 1);
        }

        private sealed class BlendStats
        {
            public int LeaderSamples;
            public int NpcSamples;
            public int MotionChanges;
            public int HokanCountdownSteps;
            public int ActiveClipSamples;
            public ushort MaxHokanSeen;
            public ushort MaxHokanLeftSeen;
            public bool ReachedSteadyStateAfterBlend;
            public string? ClipRangeFailure;
            public readonly HashSet<uint> DistinctLeaderMotions = new();
            private readonly List<string> _countdownTrace = new();

            private uint _prevLeaderMotion;
            private ushort _prevLeaderLeft;
            private bool _hasPrevLeader;
            private uint _prevNpcMotion;
            private ushort _prevNpcLeft;
            private bool _hasPrevNpc;

            public void RecordLeader(uint update, string phase, int phaseStep, Actor a)
            {
                LeaderSamples++;
                DistinctLeaderMotions.Add(a.Motion);
                if (a.MotionHokan > MaxHokanSeen) MaxHokanSeen = a.MotionHokan;
                if (a.MotionHokanLeft > MaxHokanLeftSeen) MaxHokanLeftSeen = a.MotionHokanLeft;
                if (a.MotionLength > 0f) ActiveClipSamples++;

                if (ClipRangeFailure == null && !ClipRangeMatches(a, out string clipErr))
                    ClipRangeFailure = $"leader u={update} ({a.Model} mot=0x{a.Motion:x8}): {clipErr}";

                bool motionChanged = _hasPrevLeader && a.Motion != _prevLeaderMotion;
                bool leftChanged = _hasPrevLeader && a.MotionHokanLeft != _prevLeaderLeft;
                if (motionChanged) MotionChanges++;

                if (_hasPrevLeader && _prevLeaderLeft > 1 && a.MotionHokanLeft < _prevLeaderLeft)
                {
                    HokanCountdownSteps++;
                    if (a.MotionHokanLeft <= 1) ReachedSteadyStateAfterBlend = true;
                    if (_countdownTrace.Count < 16)
                        _countdownTrace.Add($"{phase}@u{update}:{_prevLeaderLeft}->{a.MotionHokanLeft}");
                }

                bool log = phaseStep <= 2 || motionChanged || leftChanged || a.MotionHokanLeft > 1 || (phaseStep % 15 == 0);
                if (log)
                    Say(FormatActor("leader", update, phase, a));

                _prevLeaderMotion = a.Motion;
                _prevLeaderLeft = a.MotionHokanLeft;
                _hasPrevLeader = true;
            }

            public void RecordNpc(uint update, string phase, int phaseStep, Actor a)
            {
                NpcSamples++;
                if (ClipRangeFailure == null && !ClipRangeMatches(a, out string clipErr))
                    ClipRangeFailure = $"npc u={update} ({a.Model} mot=0x{a.Motion:x8}): {clipErr}";

                bool motionChanged = _hasPrevNpc && a.Motion != _prevNpcMotion;
                bool leftChanged = _hasPrevNpc && a.MotionHokanLeft != _prevNpcLeft;
                bool log = phaseStep == 1 || motionChanged || leftChanged || (phaseStep % 20 == 0);
                if (log)
                    Say(FormatActor("npc", update, phase, a));

                _prevNpcMotion = a.Motion;
                _prevNpcLeft = a.MotionHokanLeft;
                _hasPrevNpc = true;
            }

            public string Summary()
            {
                string trace = _countdownTrace.Count > 0 ? string.Join(",", _countdownTrace) : "none";
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "leader_samples={0} npc_samples={1} distinct_motions={2} changes={3} max_hokan={4} max_left={5} countdown_steps={6} reached_steady={7} active_clips={8} trace=[{9}]",
                    LeaderSamples, NpcSamples, DistinctLeaderMotions.Count, MotionChanges,
                    MaxHokanSeen, MaxHokanLeftSeen, HokanCountdownSteps, ReachedSteadyStateAfterBlend,
                    ActiveClipSamples, trace);
            }
        }
    }
}
