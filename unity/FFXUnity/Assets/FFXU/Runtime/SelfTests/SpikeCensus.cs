// FFXU (lane B160, battle-fixes): monsters' bones that jump out and back for a frame.
#nullable enable
using System.Collections.Generic;
using System.Text;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// Lane B160's census for "vertices go nuts for a frame" (owner klyt00_a, the Dinonix). Each game update it reads
    /// every monster's bones as the game holds them (<see cref="Actor.Bones"/>, the element matrices) and, every drawn
    /// frame, as FFXU poses them (the bone transforms). It reports two kinds of fault:
    /// <list type="bullet">
    /// <item><b>game</b>: a bone's matrix collapses (determinant near 0) or mirrors (sign flips) for an update and comes
    /// back, or its place jumps out and back by more than <see cref="JumpShare"/> of the model's size: the game's own
    /// data does it (the game shows it too, or the PS2's skinning hides it).</item>
    /// <item><b>drawn</b>: a drawn bone does the same between frames while the game's did not: FFXU's blend makes it.</item>
    /// <item><b>turn</b> (either side): a probe half the model's size off the bone, along its own axes, jumps out
    /// and back, so a bone that spins, shrinks or mirrors for a frame counts even when its own place holds.</item>
    /// </list>
    /// Pure rules are static (<see cref="IsSpike"/>, <see cref="Flips"/>) for the EditMode tests.
    /// </summary>
    internal sealed class SpikeCensus
    {
        /// <summary>A jump counts when a bone leaves its neighbours' line by more than this share of the model's size.</summary>
        internal const float JumpShare = 0.25f;

        private sealed class Track
        {
            public string Model = "";
            public Vector3[] GameA = System.Array.Empty<Vector3>(), GameB = System.Array.Empty<Vector3>();
            public float[] DetA = System.Array.Empty<float>(), DetB = System.Array.Empty<float>();
            public Vector3[] DrawnA = System.Array.Empty<Vector3>(), DrawnB = System.Array.Empty<Vector3>();
            // probes: a point half the model's size off each bone, in the bone's own axes, so a bone that turns,
            // shrinks or mirrors for a frame moves its probe even when the bone's own place holds still
            public Vector3[] GameProbeA = System.Array.Empty<Vector3>(), GameProbeB = System.Array.Empty<Vector3>();
            public Vector3[] DrawnProbeA = System.Array.Empty<Vector3>(), DrawnProbeB = System.Array.Empty<Vector3>();
            public float[] DrawnDetA = System.Array.Empty<float>(), DrawnDetB = System.Array.Empty<float>();
            public float[] GameUnit = System.Array.Empty<float>(), DrawnUnit = System.Array.Empty<float>();
            public int GameSeen, DrawnSeen;
            public float Size;
            // B203 review: per drawn bone, within the current game update, whether its game element moved between the two
            // updates blended and whether the drawn bone held still on a frame while the drawn moment advanced (a step)
            public bool[] WinMoving = System.Array.Empty<bool>(), WinHeld = System.Array.Empty<bool>();
            public bool[] WinDrawnMoved = System.Array.Empty<bool>(), WinGame = System.Array.Empty<bool>();
            public uint StepUpdate = uint.MaxValue;
            public float StepAlpha = -1f;
        }

        private readonly Dictionary<ushort, Track> _tracks = new();
        private readonly List<Transform> _bones = new();
        private readonly List<int> _parents = new(), _elements = new();
        private readonly List<Matrix4x4> _rests = new();
        // one sample's working arrays, reused (grown to the largest skeleton): no allocation per update or frame
        private Vector3[] _now = System.Array.Empty<Vector3>(), _axes = System.Array.Empty<Vector3>(), _probe = System.Array.Empty<Vector3>();
        private float[] _det = System.Array.Empty<float>();
        private uint _lastUpdate = uint.MaxValue;
        private string _lastLevel = "";
        private float _alpha = -1f;
        internal int GameUpdates, DrawnFrames, GameFaults, DrawnFaults, GameSwitches;
        /// <summary>
        /// Lane B191: drawn faults split by the game's own two poses of the element: hidden when either has a determinant
        /// near zero (the game shows the element at size 0 for an update, so it is drawn so too), the rest blending's own.
        /// Counted in full, unlike the at most 60 lines printed.
        /// </summary>
        internal int DrawnHidden, DrawnOwn;
        /// <summary>
        /// B203 review: bone-updates in which a drawn bone moved, and those in which it also held still on another frame
        /// of the same update (a 30 Hz step instead of a blend): <see cref="StepGame"/> where the game switched the hand
        /// of, or collapsed, the bone's element or an ancestor's between the two updates (the snap rule's own cases),
        /// <see cref="StepOwn"/> otherwise (an over-snap: the owner wants every animation smooth).
        /// </summary>
        internal int MovingBoneUpdates, StepGame, StepOwn, MaxDrawnBones;
        private int _stepLines;
        private int _handLines;
        /// <summary>Lane B191: the models with a drawn fault (the census's count of affected models).</summary>
        internal readonly SortedSet<string> DrawnModels = new(System.StringComparer.Ordinal);
        internal readonly HashSet<string> Models = new();
        internal readonly List<string> Lines = new();
        // per model and kind ("m022 game turn"), and the motions the game faults fell in
        private readonly SortedDictionary<string, int> _counts = new(System.StringComparer.Ordinal);
        private readonly SortedDictionary<string, int> _motions = new(System.StringComparer.Ordinal);
        private void Count(string key) => _counts[key] = _counts.TryGetValue(key, out int n) ? n + 1 : 1;

        /// <summary>Whether <paramref name="b"/> left the line from <paramref name="a"/> to <paramref name="c"/> by more than <paramref name="limit"/>.</summary>
        internal static bool IsSpike(Vector3 a, Vector3 b, Vector3 c, float limit)
        {
            var mid = (a + c) * 0.5f;
            float out_ = (b - mid).magnitude, step = (c - a).magnitude;
            return out_ > limit && out_ > 2f * step;
        }

        /// <summary>
        /// B203 review: a drawn bone held still between two frames although the drawn moment advanced by at least a tenth
        /// of an update (<paramref name="dt"/>, in updates) and its game element moved (more than 1e-3 of the model's size
        /// between the two updates blended): a blended bone moves by about <c>dt</c> of that, a snapped one not at all.
        /// </summary>
        internal static bool HeldStep(float dt, float gameMoved, float gameSize, float drawnMoved, float drawnSize) =>
            dt >= 0.1f && dt <= 2f && gameMoved > 1e-3f * gameSize && drawnMoved < 1e-5f * drawnSize;

        /// <summary>Lane B191: either of the game's two poses of an element is collapsed (determinant under 1e-6).</summary>
        internal static bool GameHidden(float detA, float detB) => Mathf.Abs(detA) < 1e-6f || Mathf.Abs(detB) < 1e-6f;

        /// <summary>
        /// Lane B191 review: a drawn fault is excused as a game-collapsed element ONLY when it is a collapse/dip
        /// whose drawn determinant itself stayed near zero (&lt; 1e-6) on a game-collapsed element. Position jumps,
        /// rotation turns, and scale explosions (e.g. det 546 or -8150) are always FFXU's own faults.
        /// </summary>
        internal static bool IsGameCollapsedFault(bool isFlip, float drawnDet, float gameDetA, float gameDetB) =>
            isFlip && Mathf.Abs(drawnDet) < 1e-6f && GameHidden(gameDetA, gameDetB);

        /// <summary>
        /// Lane B191: the census's verdict. Requires more than 30 game updates first (otherwise FAIL, so a battle that
        /// stalled or exited before spawning monsters cannot hide as SKIP). A battle that ran &gt;30 updates with no
        /// monster model (Sin's fins, the Calm Lands sets) is SKIP; otherwise PASS.
        /// </summary>
        internal static string Verdict(int models, int updates) => updates <= 30 ? "FAIL" : models == 0 ? "SKIP" : "PASS";

        /// <summary>Whether a bone matrix's determinant went through a collapse or a mirror at <paramref name="b"/> and came back.</summary>
        internal static bool Flips(float a, float b, float c)
        {
            static int Kind(float d) => Mathf.Abs(d) < 1e-6f ? 0 : d > 0 ? 1 : -1;
            int ka = Kind(a), kb = Kind(b), kc = Kind(c);
            return ka != 0 && ka == kc && kb != ka;
        }

        /// <summary>A collapse counts when the size in the middle falls under this share of the smaller one around it.</summary>
        internal const float DipShare = 0.05f;

        /// <summary>
        /// Lane B191: whether a bone's determinant fell towards zero at <paramref name="b"/> against both sides, whatever their
        /// signs (relative, so a model drawn at any size counts the same). <see cref="Flips"/> wants the same sign on both
        /// sides, so it misses the collapse a blend draws between a bone and its mirror image (+ to - through 0).
        /// </summary>
        internal static bool Dips(float a, float b, float c)
        {
            float lo = Mathf.Min(Mathf.Abs(a), Mathf.Abs(c));
            return lo > 0f && float.IsFinite(b) && Mathf.Abs(b) < DipShare * lo;
        }

        /// <summary>Lane B191: whether a bone's matrix turned into its mirror image (or back) between two updates.</summary>
        internal static bool SwitchesHand(float a, float b) =>
            Mathf.Abs(a) > 1e-12f && Mathf.Abs(b) > 1e-12f && (a < 0f) != (b < 0f);

        /// <summary>Lane B191: a new battle starts: forget every slot's last frames (a slot's next monster starts afresh).</summary>
        internal void NewScene() { _tracks.Clear(); _lastUpdate = uint.MaxValue; }

        /// <summary>One frame: the game's bones when the update is new, FFXU's drawn bones always.</summary>
        internal void Sample(StateView3D world, Snapshot s, float alpha = -1f, bool allActors = false)
        {
            _alpha = alpha;
            if (!allActors && !s.World.Battle) return;
            if (allActors && s.World.Level != _lastLevel)
            {
                _lastLevel = s.World.Level;
                NewScene();
            }
            bool newUpdate = s.Update != _lastUpdate;
            _lastUpdate = s.Update;
            if (newUpdate) GameUpdates++;
            DrawnFrames++;
            foreach (var a in s.Actors)
            {
                if ((!allActors && a.Kind != 1) || !GameStateView.Drawn(a) || a.Bones.Count == 0) continue;
                if (!_tracks.TryGetValue(a.Slot, out var t) || t.Model != a.Model)
                    _tracks[a.Slot] = t = new Track { Model = a.Model };
                Models.Add(a.Model);
                if (newUpdate) SampleGame(t, a, s.Update);
                if ((world.RigView(a.Slot)?.Skeleton(_bones, _parents, _elements, _rests) ?? false)
                    || world.Skeleton(a.Slot, _bones, _parents, _elements, _rests))
                    SampleDrawn(t, a, s.Update);
            }
        }

        private void SampleGame(Track t, Actor a, uint update)
        {
            int n = a.Bones.Count;
            if (t.GameA.Length != n)
            {
                t.GameA = new Vector3[n]; t.GameB = new Vector3[n]; t.DetA = new float[n]; t.DetB = new float[n];
                t.GameProbeA = new Vector3[n]; t.GameProbeB = new Vector3[n]; t.GameUnit = new float[n]; t.GameSeen = 0;
            }
            Scratch(n);
            var now = _now; var det = _det; var axes = _axes; var probe = _probe;
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            for (int i = 0; i < n; i++)
            {
                var m = a.Bones[i].Matrix;
                now[i] = new Vector3(m[12], m[13], m[14]) * 1000f;
                det[i] = m[0] * (m[5] * m[10] - m[6] * m[9]) - m[1] * (m[4] * m[10] - m[6] * m[8]) + m[2] * (m[4] * m[9] - m[5] * m[8]);
                // the bone's (1,1,1) direction in model units: rows 0-2 are its axes
                axes[i] = new Vector3(m[0] + m[4] + m[8], m[1] + m[5] + m[9], m[2] + m[6] + m[10]) * 1000f;
                lo = Vector3.Min(lo, now[i]); hi = Vector3.Max(hi, now[i]);
            }
            float size = (hi - lo).magnitude;
            if (size > t.Size) t.Size = size;
            for (int i = 0; i < n; i++)
            {
                float len = axes[i].magnitude;
                if (t.GameUnit[i] <= 0f && len > 1e-6f && Mathf.Abs(det[i]) >= 1e-6f) t.GameUnit[i] = 0.5f * t.Size / len;
                probe[i] = now[i] + axes[i] * t.GameUnit[i];
            }
            if (t.GameSeen >= 2)
                for (int i = 0; i < n; i++)
                {
                    bool flip = Flips(t.DetA[i], t.DetB[i], det[i]);
                    bool jump = IsSpike(t.GameA[i], t.GameB[i], now[i], JumpShare * t.Size);
                    bool turn = !flip && !jump && t.GameUnit[i] > 0f
                        && IsSpike(t.GameProbeA[i], t.GameProbeB[i], probe[i], JumpShare * t.Size);
                    if (!flip && !jump && !turn) continue;
                    GameFaults++;
                    Count($"{t.Model} game {(flip ? "flip" : jump ? "jump" : "turn")}");
                    if (!flip)
                    {
                        string motion = $"{t.Model} motion 0x{a.Motion:x}";
                        _motions[motion] = _motions.TryGetValue(motion, out int m) ? m + 1 : 1;
                    }
                    // the collapses of rigid parts the game hides are many and alike: keep the lines for the rest
                    if (Lines.Count < 60 && (!flip || GameFaults < 20))
                        Lines.Add($"game {t.Model}#{a.Slot} update {update - 1} element {i} motion 0x{a.Motion:x} frame {a.MotionFrame:F1}: {(flip ? $"det {t.DetA[i]:G3} -> {t.DetB[i]:G3} -> {det[i]:G3}" : "")}{(jump ? $" jump {(t.GameB[i] - (t.GameA[i] + now[i]) * 0.5f).magnitude:F1} of size {t.Size:F1}" : "")}{(turn ? $" turn {(t.GameProbeB[i] - (t.GameProbeA[i] + probe[i]) * 0.5f).magnitude:F1} of size {t.Size:F1}" : "")}");
                }
            if (t.GameSeen >= 1)
                for (int i = 0; i < n; i++)
                {
                    if (!SwitchesHand(t.DetB[i], det[i])) continue;
                    GameSwitches++;
                    Count($"{t.Model} game hand");
                    if (Lines.Count < 60 && _handLines++ < 12)
                        Lines.Add($"hand {t.Model}#{a.Slot} update {update} element {i} motion 0x{a.Motion:x} frame {a.MotionFrame:F1}: det {t.DetB[i]:G3} -> {det[i]:G3}");
                }
            System.Array.Copy(t.GameB, t.GameA, n); System.Array.Copy(now, t.GameB, n);
            System.Array.Copy(t.GameProbeB, t.GameProbeA, n); System.Array.Copy(probe, t.GameProbeB, n);
            System.Array.Copy(t.DetB, t.DetA, n); System.Array.Copy(det, t.DetB, n);
            t.GameSeen++;
        }

        private void SampleDrawn(Track t, Actor a, uint update)
        {
            int n = _bones.Count;
            if (n == 0) return;
            if (n > MaxDrawnBones) MaxDrawnBones = n;
            if (t.DrawnA.Length != n)
            {
                t.DrawnA = new Vector3[n]; t.DrawnB = new Vector3[n]; t.DrawnProbeA = new Vector3[n]; t.DrawnProbeB = new Vector3[n];
                t.DrawnDetA = new float[n]; t.DrawnDetB = new float[n]; t.DrawnUnit = new float[n]; t.DrawnSeen = 0;
            }
            var root = _bones[0] != null ? _bones[0].root : null;
            var toRoot = root != null ? root.worldToLocalMatrix : Matrix4x4.identity;
            Scratch(n);
            var now = _now; var probe = _probe; var det = _det;
            Vector3 lo = Vector3.positiveInfinity, hi = Vector3.negativeInfinity;
            for (int i = 0; i < n; i++)
            {
                if (_bones[i] == null) return;
                var m = toRoot * _bones[i].localToWorldMatrix;
                now[i] = m.MultiplyPoint3x4(Vector3.zero);
                probe[i] = m.MultiplyVector(Vector3.one);
                det[i] = m.determinant;
                lo = Vector3.Min(lo, now[i]); hi = Vector3.Max(hi, now[i]);
            }
            float size = (hi - lo).magnitude;
            for (int i = 0; i < n; i++)
            {
                float len = probe[i].magnitude;
                if (t.DrawnUnit[i] <= 0f && len > 1e-6f && Mathf.Abs(det[i]) >= 1e-6f) t.DrawnUnit[i] = 0.5f * size / len;
                probe[i] = now[i] + probe[i] * t.DrawnUnit[i];
            }
            if (t.DrawnSeen >= 2)
                for (int i = 0; i < n; i++)
                {
                    bool jump = IsSpike(t.DrawnA[i], t.DrawnB[i], now[i], JumpShare * size);
                    bool flip = !jump && (Flips(t.DrawnDetA[i], t.DrawnDetB[i], det[i]) || Dips(t.DrawnDetA[i], t.DrawnDetB[i], det[i]));
                    bool turn = !jump && !flip && t.DrawnUnit[i] > 0f
                        && IsSpike(t.DrawnProbeA[i], t.DrawnProbeB[i], probe[i], JumpShare * size);
                    if (!jump && !flip && !turn) continue;
                    DrawnFaults++;
                    float gDetA = _elements[i] >= 0 && _elements[i] < t.DetB.Length ? t.DetA[_elements[i]] : 1f;
                    float gDetB = _elements[i] >= 0 && _elements[i] < t.DetB.Length ? t.DetB[_elements[i]] : 1f;
                    if (IsGameCollapsedFault(flip, t.DrawnDetB[i], gDetA, gDetB)) DrawnHidden++;
                    else DrawnOwn++;
                    DrawnModels.Add(t.Model);
                    Count($"{t.Model} drawn {(flip ? "flip" : jump ? "jump" : "turn")}");
                    if (Lines.Count < 60)
                        Lines.Add($"drawn {t.Model}#{a.Slot} at update {update} bone {i} ({_bones[i].name}, element {_elements[i]}): "
                            + (jump ? $"out {(t.DrawnB[i] - (t.DrawnA[i] + now[i]) * 0.5f).magnitude:F3}"
                                : flip ? $"det {t.DrawnDetA[i]:G3} -> {t.DrawnDetB[i]:G3} -> {det[i]:G3}"
                                : $"turn {(t.DrawnProbeB[i] - (t.DrawnProbeA[i] + probe[i]) * 0.5f).magnitude:F3}")
                            + $" of size {size:F3}"
                            + (_elements[i] >= 0 && _elements[i] < t.DetB.Length
                                ? $"; game det {t.DetA[_elements[i]]:G3} -> {t.DetB[_elements[i]]:G3}" : "")
                            + $"; alpha {_alpha:F2}, frame {t.DrawnSeen}");
                }
            if (t.DrawnSeen >= 1) SampleSteps(t, a, update, n, size);
            System.Array.Copy(t.DrawnB, t.DrawnA, n); System.Array.Copy(now, t.DrawnB, n);
            System.Array.Copy(t.DrawnProbeB, t.DrawnProbeA, n); System.Array.Copy(probe, t.DrawnProbeB, n);
            System.Array.Copy(t.DrawnDetB, t.DrawnDetA, n); System.Array.Copy(det, t.DrawnDetB, n);
            t.DrawnSeen++;
        }

        /// <summary>
        /// B203 review: within one game update, a drawn bone whose game element moved between the two updates blended but
        /// which held still from one frame to the next while the drawn moment advanced steps at the update rate. Counted
        /// once per bone and update; a step is the game's own (<see cref="StepGame"/>) when the element or an ancestor's
        /// switched hand or collapsed between the two updates, else FFXU's (<see cref="StepOwn"/>).
        /// </summary>
        private void SampleSteps(Track t, Actor a, uint update, int n, float size)
        {
            if (t.WinMoving.Length != n)
            {
                t.WinMoving = new bool[n]; t.WinHeld = new bool[n]; t.WinDrawnMoved = new bool[n]; t.WinGame = new bool[n];
                t.StepUpdate = uint.MaxValue;
            }
            if (update != t.StepUpdate)
            {
                CloseStepWindow(t, n);
                t.StepUpdate = update;
                t.StepAlpha = _alpha;
                return;
            }
            float dt = _alpha - t.StepAlpha;
            t.StepAlpha = _alpha;
            if (t.GameSeen < 2 || dt < 0.1f) return;
            var now = _now; var probe = _probe;
            for (int i = 0; i < n; i++)
            {
                int e = _elements[i];
                if (e < 0 || e >= t.GameA.Length) continue;
                float gameMoved = (t.GameB[e] - t.GameA[e]).magnitude;
                if (t.GameUnit[e] > 0f) gameMoved = Mathf.Max(gameMoved, (t.GameProbeB[e] - t.GameProbeA[e]).magnitude);
                float drawnMoved = Mathf.Max((now[i] - t.DrawnB[i]).magnitude, (probe[i] - t.DrawnProbeB[i]).magnitude);
                if (gameMoved <= 1e-3f * t.Size) continue;
                t.WinMoving[i] = true;
                if (drawnMoved >= 1e-5f * size) { t.WinDrawnMoved[i] = true; continue; }
                if (!HeldStep(dt, gameMoved, t.Size, drawnMoved, size) || t.WinHeld[i]) continue;
                t.WinHeld[i] = true;
                t.WinGame[i] = GameCausedStep(t, i);
                if (!t.WinGame[i] && _stepLines < 12 && Lines.Count < 60)
                {
                    _stepLines++;
                    Lines.Add($"step {t.Model}#{a.Slot} update {update} bone {i} ({_bones[i].name}, element {e}): held at dt {dt:F2}"
                        + $" while the game moved {gameMoved / Mathf.Max(t.Size, 1e-6f):P1} of its size; game det {t.DetA[e]:G3} -> {t.DetB[e]:G3}");
                }
            }
        }

        private void CloseStepWindow(Track t, int n)
        {
            for (int i = 0; i < n; i++)
            {
                if (t.WinMoving[i]) MovingBoneUpdates++;
                // a step: held still on one frame and moved on another of the same update (a bone the shown rig never
                // moves is not a step)
                if (t.WinHeld[i] && t.WinDrawnMoved[i]) { if (t.WinGame[i]) StepGame++; else StepOwn++; }
                t.WinMoving[i] = false; t.WinHeld[i] = false; t.WinDrawnMoved[i] = false; t.WinGame[i] = false;
            }
        }

        /// <summary>Whether the game switched the hand of, or collapsed, bone <paramref name="i"/>'s element or an ancestor's.</summary>
        private bool GameCausedStep(Track t, int i)
        {
            for (int b = i, guard = 0; b >= 0 && guard < 512; b = _parents[b], guard++)
            {
                int e = _elements[b];
                if (e < 0 || e >= t.DetA.Length) continue;
                if (GameHidden(t.DetA[e], t.DetB[e]) || SwitchesHand(t.DetA[e], t.DetB[e])) return true;
            }
            return false;
        }

        /// <summary>The working arrays hold at least <paramref name="n"/> bones (grown only, so a sample allocates nothing).</summary>
        internal void Scratch(int n)
        {
            if (_now.Length >= n) return;
            _now = new Vector3[n]; _axes = new Vector3[n]; _probe = new Vector3[n]; _det = new float[n];
        }

        /// <summary>For the checks: the working arrays (they only grow; the same arrays sample after sample).</summary>
        internal Vector3[] ScratchArray => _now;

        internal string Summary()
        {
            var sb = new StringBuilder();
            sb.Append($"{Models.Count} monster model(s) [{string.Join(",", Models)}], {GameUpdates} update(s), {DrawnFrames} frame(s): ");
            sb.Append($"{GameFaults} game fault(s), {DrawnFaults} drawn fault(s) ({DrawnHidden} on a game-hidden element, {DrawnOwn} other) in {DrawnModels.Count} model(s)");
            if (DrawnModels.Count > 0) sb.Append($" [{string.Join(",", DrawnModels)}]");
            sb.Append($", {GameSwitches} game hand switch(es)");
            sb.Append($", steps {StepGame + StepOwn} in {MovingBoneUpdates} moving bone-update(s) ({StepGame} game hand/collapse, {StepOwn} other), largest skeleton {MaxDrawnBones} bones");
            if (_counts.Count > 0)
            {
                sb.Append(" [");
                bool first = true;
                foreach (var kv in _counts) { if (!first) sb.Append(", "); first = false; sb.Append(kv.Key).Append(' ').Append(kv.Value); }
                sb.Append(']');
            }
            if (_motions.Count > 0)
            {
                sb.Append(" in [");
                bool first = true;
                foreach (var kv in _motions) { if (!first) sb.Append(", "); first = false; sb.Append(kv.Key).Append(" x").Append(kv.Value); }
                sb.Append(']');
            }
            return sb.ToString();
        }
    }
}
