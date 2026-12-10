// FFXU (lane B194, hd-sleeves): a C# cloth for the cloth surfaces the game leaves unsimulated in an update.
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B194: drives a character's cloth surface (<see cref="ClothView.Binding"/>) when the game's cloth frame has no
    /// segment for it, so the surface would otherwise draw in its bind pose (Yuna's sleeves stick straight out, skirts
    /// flare). Two cases: a character FFXU shows but the game hid for its own camera (<see cref="GameStateView.Shows"/> in
    /// Third/First/Free person, or B159's wider frustum): <c>Ch_DrawMain</c>'s <c>show()</c> copies the hide byte into the
    /// cloth (<c>Ch_UpdateClothHideFlag</c>) and the game runs none of its cloth; and a high-detail <c>c10x</c> cloth part
    /// with no <c>c00x</c> counterpart (six on Yuna, two on Kimahri), which the transfer cannot drive.
    /// <para>
    /// Position-based cloth on the drawn game clock (paused with the game, ×1/×2/×4 alike, substeps of at most 1/60 s):
    /// the surface's pinned slots (vertex colour red ≤ 0.3, as the exporter marks the PS2 skinned rows) follow the skin;
    /// the rest fall under gravity, keep their bind-pose edge lengths, stay within their path length of the nearest pin
    /// (a long-range tether, so no stretch and no wild vertex at any frame rate), and are pushed out of capsules fitted to
    /// the body's own vertices. Damping is relative to the anchor's motion, so cloth swings with the body and settles.
    /// The output is the atlas's world positions with weight 1 (free) or 0 (pinned: the shader keeps its skin).
    /// </para>
    /// </summary>
    internal static class ClothFallback
    {
        /// <summary>Off with <c>--no-cloth-fallback</c> (the old behaviour: such surfaces draw skinned in bind pose).</summary>
        internal static bool Enabled = !GameSettings.Flag("no-cloth-fallback");

        /// <summary>
        /// For the checks: game models (<c>--cloth-fallback-force=c001,c005</c>) whose cloth ignores the game's frame and is
        /// driven by the fallback (or, with the fallback off, drawn skinned: what a camera-culled character looked like).
        /// </summary>
        internal static readonly HashSet<string> Forced = ParseForced(GameSettings.Arg("cloth-fallback-force"));

        // ---- tuning (model bind units: a party member is ~16-22 units tall, so 10 units ≈ 1 m) ----------------------
        /// <summary>Gravity in bind units per s² (9.8 m/s² at 10 units a metre).</summary>
        internal const float GravityBind = 98f;
        /// <summary>Damping of motion relative to the anchoring pin (1/s): swings settle in about a second.</summary>
        internal const float FollowDamping = 2.6f;
        /// <summary>Damping of the absolute motion (1/s): a little trailing when the body walks.</summary>
        internal const float AirDamping = 0.35f;
        internal const float MaxSubstep = 1f / 60f;
        internal const int MaxSubsteps = 8;
        /// <summary>
        /// Most drawn game time one frame simulates (MaxSubsteps × MaxSubstep): a slow frame below
        /// <see cref="CutSeconds"/> (a host stall, a load) runs the cloth a little slower instead of in substeps longer
        /// than <see cref="MaxSubstep"/>, which overshoot and drape the cloth away from where it hangs.
        /// </summary>
        internal const float MaxStepSeconds = MaxSubstep * MaxSubsteps;

        /// <summary>The drawn game time a frame of <paramref name="dt"/> seconds simulates (see <see cref="MaxStepSeconds"/>).</summary>
        internal static float StepSeconds(float dt) => dt > MaxStepSeconds ? MaxStepSeconds : dt < 0f ? 0f : dt;

        /// <summary>Substeps for a step of <paramref name="dt"/> seconds (already capped by <see cref="StepSeconds"/>).</summary>
        internal static int Substeps(float dt) => Math.Max(1, Math.Min(MaxSubsteps, (int)Math.Ceiling(dt / MaxSubstep - 1e-4f)));
        internal const int Iterations = 6;
        /// <summary>A free slot may be this much farther from its pin than its path length along the cloth.</summary>
        internal const float TetherSlack = 1.03f;
        /// <summary>A drawn game-time step above this snaps (a cut, a load, a long hitch).</summary>
        internal const float CutSeconds = 0.35f;
        /// <summary>A pin that moved farther than this (bind units) in a paused frame snaps the surface (a warp).</summary>
        internal const float TeleportBind = 40f;
        /// <summary>
        /// A pin faster than this (bind units per second of the frame's elapsed game time, before the
        /// <see cref="StepSeconds"/> cap) snaps the surface: a teleport. Game time, so ×1/×2/×4 alike and a stall's motion
        /// spread over the stall; the same as the free slots' cap <see cref="MaxSpeedBind"/>, so anything slower the
        /// cloth can follow.
        /// </summary>
        internal const float MaxPinSpeedBind = 600f;
        /// <summary>Smallest pin move (bind units) that counts as a warp, so very short frames do not snap on jitter.</summary>
        internal const float PinJumpMinBind = 4f;

        /// <summary>
        /// The frame's game-time step for the C# cloth from the game time elapsed since the last frame. A step over
        /// <see cref="CutSeconds"/> (a load or host stall) or backwards is a cut: 0 and <paramref name="cut"/>, so the
        /// surface restarts from this frame's skin like a cut before any solver runs (and before the warp rule, which on
        /// a 2 s stall would allow a 1,200-unit jump). ClothView's clock uses it.
        /// </summary>
        internal static float ClockStep(double delta, out bool cut)
        {
            cut = delta < -0.001 || delta > CutSeconds;
            return cut ? 0f : (float)Math.Max(0.0, delta);
        }

        /// <summary>
        /// Advances ClothView's drawn game clock for one rendered frame: a cut snaps once on the first frame of that
        /// update and holds at <paramref name="nowTime"/> while <paramref name="viewCut"/> stays set on later frames of
        /// the same update, instead of interpolating backwards toward <paramref name="prevTime"/>.
        /// </summary>
        internal static float StepClock(
            bool viewCut, long decoded, bool paused, bool roomChanged,
            bool hasPrevSameLevel, double prevTime, double nowTime, float alpha,
            ref bool clockSet, ref double clockLast, ref long clockDecoded,
            out bool cut)
        {
            cut = viewCut && decoded != clockDecoded || roomChanged;
            clockDecoded = decoded;
            double gameTime = !viewCut && !roomChanged && hasPrevSameLevel
                ? prevTime + (nowTime - prevTime) * Mathf.Clamp01(alpha)
                : nowTime;
            float dt = 0f;
            if (!clockSet || cut) { }
            else if (!paused)
            {
                dt = ClockStep(gameTime - clockLast, out bool stall);
                cut |= stall;
            }
            clockLast = gameTime;
            clockSet = true;
            return dt;
        }

        /// <summary>
        /// The warp rule: a frame of <paramref name="gameDt"/> seconds of game time (uncapped) snaps when a pin moved more
        /// than max(<see cref="PinJumpMinBind"/>, <see cref="MaxPinSpeedBind"/> × gameDt) bind units; paused (0), more
        /// than <see cref="TeleportBind"/>.
        /// </summary>
        internal static float PinJumpBind(float gameDt) =>
            gameDt > 0f ? Math.Max(PinJumpMinBind, MaxPinSpeedBind * gameDt) : TeleportBind;
        /// <summary>
        /// Edges shorter than this (bind units) are left out of the stretch measure (the solver keeps them): welded pairs
        /// (some meshes join two vertices at one point, and a 0.003-unit gap there read as 1000×) and near-welds (c106
        /// has a 0.0053 edge). Even 3× of such an edge is a 0.02-unit gap, not a visible stretch. The census prints, per
        /// model, how many edges this leaves out and the shortest measured edge (0.020, c006).
        /// </summary>
        internal const float WeldedBind = 0.01f;
        /// <summary>Steps of 1/30 s that settle a surface started from its bind pose before it is first drawn.</summary>
        internal const int SettleSteps = 36;
        /// <summary>Largest speed of a free slot (bind units/s).</summary>
        internal const float MaxSpeedBind = 600f;
        /// <summary>Kept away from a body capsule (bind units).</summary>
        internal const float CollisionMargin = 0.08f;
        /// <summary>An edge longer than this times its rest (or skinned) length counts as stretched in the diagnostics.</summary>
        internal const float StretchedRatio = 1.3f;

        private static HashSet<string> ParseForced(string? arg)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(arg)) return set;
            foreach (var s in arg!.Split(',')) if (s.Trim().Length > 0) set.Add(s.Trim());
            return set;
        }

        // ---- topology (per mesh, submesh and surface; cached) ------------------------------------------------------

        /// <summary>A body collider in bind space, rigid with one bone.</summary>
        internal readonly struct Capsule
        {
            public readonly int Bone;
            public readonly Vector3 A, B;
            public readonly float Radius;
            public Capsule(int bone, Vector3 a, Vector3 b, float radius) { Bone = bone; A = a; B = b; Radius = radius; }
        }

        /// <summary>One cloth surface's slots, edges and tethers (bind space).</summary>
        internal sealed class Topology
        {
            public int Count;
            /// <summary>Representative mesh vertex per slot (-1: no vertex of the submesh uses the slot).</summary>
            public int[] Rep = Array.Empty<int>();
            public bool[] Pinned = Array.Empty<bool>();
            public Vector3[] Rest = Array.Empty<Vector3>();
            public BoneWeight[] Weights = Array.Empty<BoneWeight>();
            public int[] EdgeA = Array.Empty<int>(), EdgeB = Array.Empty<int>();
            public float[] EdgeLen = Array.Empty<float>();
            /// <summary>The pin a free slot hangs from (-1 for pinned and unused slots).</summary>
            public int[] Anchor = Array.Empty<int>();
            public float[] TetherLen = Array.Empty<float>();
            public int Used, Free, Pins, AutoPins;
            /// <summary>Distinct bones the slots are skinned to.</summary>
            public int[] Bones = Array.Empty<int>();
            /// <summary>Per slot for the Burst step: bit 0 used, bit 1 pinned (built once).</summary>
            internal byte[]? Flags;
        }

        internal static byte[] Flags(Topology t)
        {
            if (t.Flags != null && t.Flags.Length == t.Count) return t.Flags;
            var f = new byte[t.Count];
            for (int i = 0; i < t.Count; i++) f[i] = (byte)((t.Rep[i] >= 0 ? 1 : 0) | (t.Pinned[i] ? 2 : 0));
            return t.Flags = f;
        }

        /// <summary>
        /// Builds a surface's topology from mesh data: <paramref name="clothU"/> is the cloth UV channel's x per vertex
        /// (<c>first + slot</c>), <paramref name="pinR"/> the vertex colour's red (null: none pinned), <paramref name="tris"/>
        /// the submesh's triangles. A connected piece with no pinned slot gets the slots nearest the bone that carries it
        /// pinned (<paramref name="boneOrigins"/>, bind space), or its top rows without them (bind space has −Y up).
        /// Null when no vertex maps into the surface.
        /// </summary>
        internal static Topology? Build(IReadOnlyList<Vector3> verts, IReadOnlyList<float> clothU, IReadOnlyList<float>? pinR,
            IReadOnlyList<int> tris, BoneWeight[]? weights, int first, int count, Vector3[]? boneOrigins = null)
        {
            if (count <= 0 || verts.Count == 0 || clothU.Count != verts.Count) return null;
            var t = new Topology { Count = count };
            t.Rep = new int[count];
            t.Pinned = new bool[count];
            t.Rest = new Vector3[count];
            t.Weights = new BoneWeight[count];
            t.Anchor = new int[count];
            t.TetherLen = new float[count];
            for (int i = 0; i < count; i++) { t.Rep[i] = -1; t.Anchor[i] = -1; }
            var slotOf = new Dictionary<int, int>(tris.Count / 2);
            var edges = new HashSet<long>();
            var ea = new List<int>(tris.Count);
            var eb = new List<int>(tris.Count);
            int Slot(int v)
            {
                if (slotOf.TryGetValue(v, out int s)) return s;
                s = Mathf.RoundToInt(clothU[v]) - first;
                if (s < 0 || s >= count || !Finite(verts[v])) s = -1;
                slotOf[v] = s;
                if (s < 0) return s;
                bool pin = pinR != null && v < pinR.Count && pinR[v] <= 0.3f;
                if (t.Rep[s] < 0)
                {
                    t.Rep[s] = v;
                    t.Rest[s] = verts[v];
                    if (weights != null && v < weights.Length) t.Weights[s] = weights[v];
                }
                if (pin) t.Pinned[s] = true;
                return s;
            }
            void Edge(int a, int b)
            {
                if (a < 0 || b < 0 || a == b) return;
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!edges.Add(key)) return;
                ea.Add(a); eb.Add(b);
            }
            for (int i = 0; i + 2 < tris.Count; i += 3)
            {
                int a = Slot(tris[i]), b = Slot(tris[i + 1]), c = Slot(tris[i + 2]);
                Edge(a, b); Edge(b, c); Edge(c, a);
            }
            for (int s = 0; s < count; s++) if (t.Rep[s] >= 0) t.Used++;
            if (t.Used == 0) return null;
            t.EdgeA = ea.ToArray();
            t.EdgeB = eb.ToArray();
            t.EdgeLen = new float[t.EdgeA.Length];
            for (int e = 0; e < t.EdgeA.Length; e++) t.EdgeLen[e] = Vector3.Distance(t.Rest[t.EdgeA[e]], t.Rest[t.EdgeB[e]]);
            PinUnanchoredPieces(t, boneOrigins);
            Tethers(t);
            var bones = new HashSet<int>();
            for (int s = 0; s < count; s++)
            {
                if (t.Rep[s] < 0) continue;
                if (t.Pinned[s]) t.Pins++; else t.Free++;
                var w = t.Weights[s];
                if (w.weight0 > 0) bones.Add(w.boneIndex0);
                if (w.weight1 > 0) bones.Add(w.boneIndex1);
                if (w.weight2 > 0) bones.Add(w.boneIndex2);
                if (w.weight3 > 0) bones.Add(w.boneIndex3);
            }
            t.Bones = new int[bones.Count];
            bones.CopyTo(t.Bones);
            Array.Sort(t.Bones);
            return t;
        }

        /// <summary>
        /// Each connected piece with no pinned slot gets its tenth nearest the bone that carries it pinned (the strap's
        /// root), or its top tenth when the bones are unknown (−Y is up in bind space).
        /// </summary>
        private static void PinUnanchoredPieces(Topology t, Vector3[]? boneOrigins)
        {
            int n = t.Count;
            var adj = Adjacency(t);
            var piece = new int[n];
            for (int i = 0; i < n; i++) piece[i] = -1;
            var stack = new Stack<int>();
            var members = new List<int>();
            var boneWeight = new Dictionary<int, float>();
            int id = 0;
            for (int s = 0; s < n; s++)
            {
                if (t.Rep[s] < 0 || piece[s] >= 0) continue;
                members.Clear();
                bool pinned = false;
                stack.Push(s);
                piece[s] = id;
                while (stack.Count > 0)
                {
                    int u = stack.Pop();
                    members.Add(u);
                    pinned |= t.Pinned[u];
                    foreach (int v in adj[u]) if (piece[v] < 0) { piece[v] = id; stack.Push(v); }
                }
                id++;
                if (pinned) continue;
                boneWeight.Clear();
                foreach (int u in members)
                {
                    var w = t.Weights[u];
                    Add(boneWeight, w.boneIndex0, w.weight0); Add(boneWeight, w.boneIndex1, w.weight1);
                    Add(boneWeight, w.boneIndex2, w.weight2); Add(boneWeight, w.boneIndex3, w.weight3);
                }
                int bone = -1;
                float best = 0f;
                foreach (var kv in boneWeight) if (kv.Value > best) { best = kv.Value; bone = kv.Key; }
                bool byBone = boneOrigins != null && bone >= 0 && bone < boneOrigins.Length && Finite(boneOrigins[bone]);
                float lo = float.MaxValue, hi = float.MinValue;
                foreach (int u in members)
                {
                    float d = byBone ? (t.Rest[u] - boneOrigins![bone]).sqrMagnitude : t.Rest[u].y;
                    lo = Mathf.Min(lo, d); hi = Mathf.Max(hi, d);
                }
                float cut = byBone
                    ? Mathf.Pow(Mathf.Sqrt(lo) + Mathf.Max(0.1f * (Mathf.Sqrt(hi) - Mathf.Sqrt(lo)), 1e-4f), 2)
                    : lo + Mathf.Max(0.1f * (hi - lo), 1e-4f);
                foreach (int u in members)
                {
                    float d = byBone ? (t.Rest[u] - boneOrigins![bone]).sqrMagnitude : t.Rest[u].y;
                    if (d <= cut) { t.Pinned[u] = true; t.AutoPins++; }
                }
            }
        }

        private static void Add(Dictionary<int, float> map, int bone, float w)
        {
            if (w <= 0f) return;
            map.TryGetValue(bone, out float v);
            map[bone] = v + w;
        }

        private static List<int>[] Adjacency(Topology t)
        {
            var adj = new List<int>[t.Count];
            for (int i = 0; i < t.Count; i++) adj[i] = new List<int>(6);
            for (int e = 0; e < t.EdgeA.Length; e++) { adj[t.EdgeA[e]].Add(t.EdgeB[e]); adj[t.EdgeB[e]].Add(t.EdgeA[e]); }
            return adj;
        }

        /// <summary>Path length along the cloth from every free slot to its nearest pin (multi-source Dijkstra).</summary>
        private static void Tethers(Topology t)
        {
            int n = t.Count;
            var adjE = new List<int>[n];
            for (int i = 0; i < n; i++) adjE[i] = new List<int>(6);
            for (int e = 0; e < t.EdgeA.Length; e++) { adjE[t.EdgeA[e]].Add(e); adjE[t.EdgeB[e]].Add(e); }
            var dist = new float[n];
            var done = new bool[n];
            for (int i = 0; i < n; i++)
            {
                dist[i] = float.MaxValue;
                if (t.Rep[i] >= 0 && t.Pinned[i]) { dist[i] = 0; t.Anchor[i] = i; }
            }
            // n is a few hundred: an O(n²) Dijkstra is cheaper than a heap and runs once per mesh.
            while (true)
            {
                int u = -1;
                float best = float.MaxValue;
                for (int i = 0; i < n; i++) if (!done[i] && dist[i] < best) { best = dist[i]; u = i; }
                if (u < 0) break;
                done[u] = true;
                foreach (int e in adjE[u])
                {
                    int v = t.EdgeA[e] == u ? t.EdgeB[e] : t.EdgeA[e];
                    float d = dist[u] + t.EdgeLen[e];
                    if (d < dist[v]) { dist[v] = d; t.Anchor[v] = t.Anchor[u]; }
                }
            }
            for (int i = 0; i < n; i++)
            {
                if (t.Rep[i] < 0 || t.Pinned[i]) { if (!(t.Rep[i] >= 0 && t.Pinned[i])) t.Anchor[i] = -1; t.TetherLen[i] = 0; continue; }
                if (dist[i] == float.MaxValue) { t.Pinned[i] = true; t.AutoPins++; t.Anchor[i] = i; t.TetherLen[i] = 0; continue; }
                t.TetherLen[i] = dist[i];
            }
            // a pinned slot is its own anchor; only free slots use the tether
            for (int i = 0; i < n; i++) if (t.Rep[i] >= 0 && t.Pinned[i]) t.Anchor[i] = -1;
        }

        /// <summary>
        /// Capsules fitted to the body's own vertices (those of <paramref name="body"/>), one per bone that dominates at
        /// least <paramref name="minVerts"/> of them: the vertices' principal axis between its 8th and 92nd percentiles,
        /// the median distance from it as the radius.
        /// </summary>
        internal static Capsule[] FitBody(IReadOnlyList<Vector3> verts, BoneWeight[] weights, bool[] body, int boneCount, int minVerts = 24)
        {
            if (weights.Length != verts.Count || boneCount <= 0) return Array.Empty<Capsule>();
            var byBone = new List<int>?[boneCount];
            for (int v = 0; v < verts.Count; v++)
            {
                if (v >= body.Length || !body[v]) continue;
                var w = weights[v];
                // the bone that carries the vertex (the weights are not sorted)
                int bone = w.boneIndex0;
                float best = w.weight0;
                if (w.weight1 > best) { best = w.weight1; bone = w.boneIndex1; }
                if (w.weight2 > best) { best = w.weight2; bone = w.boneIndex2; }
                if (w.weight3 > best) { best = w.weight3; bone = w.boneIndex3; }
                if (best < 0.6f || bone < 0 || bone >= boneCount) continue;
                (byBone[bone] ??= new List<int>()).Add(v);
            }
            var result = new List<Capsule>();
            var proj = new List<float>();
            var perp = new List<float>();
            for (int b = 0; b < boneCount; b++)
            {
                var list = byBone[b];
                if (list == null || list.Count < minVerts) continue;
                Vector3 c = Vector3.zero;
                foreach (int v in list) c += verts[v];
                c /= list.Count;
                // covariance and its principal axis by power iteration
                float xx = 0, xy = 0, xz = 0, yy = 0, yz = 0, zz = 0;
                foreach (int v in list)
                {
                    Vector3 d = verts[v] - c;
                    xx += d.x * d.x; xy += d.x * d.y; xz += d.x * d.z; yy += d.y * d.y; yz += d.y * d.z; zz += d.z * d.z;
                }
                Vector3 axis = new Vector3(1, 1, 1).normalized;
                for (int it = 0; it < 24; it++)
                {
                    var na = new Vector3(xx * axis.x + xy * axis.y + xz * axis.z,
                        xy * axis.x + yy * axis.y + yz * axis.z,
                        xz * axis.x + yz * axis.y + zz * axis.z);
                    if (na.sqrMagnitude < 1e-12f) break;
                    axis = na.normalized;
                }
                proj.Clear(); perp.Clear();
                foreach (int v in list)
                {
                    Vector3 d = verts[v] - c;
                    float p = Vector3.Dot(d, axis);
                    proj.Add(p);
                    perp.Add((d - axis * p).magnitude);
                }
                proj.Sort(); perp.Sort();
                float lo = proj[(int)(0.08f * (proj.Count - 1))], hi = proj[(int)(0.92f * (proj.Count - 1))];
                float r = perp[perp.Count / 2];
                if (!(r > 1e-3f) || !float.IsFinite(lo) || !float.IsFinite(hi)) continue;
                // a limb is a tube: most of its vertices lie near the median radius. A bone that carries scattered parts
                // (a root holding a belt and a hem) would make a capsule that swallows the cloth: none for it.
                if (perp[(int)(0.85f * (perp.Count - 1))] > 1.6f * r) continue;
                // the capsule's caps reach the ends: shorten the segment by the radius (a sphere when too short)
                float half = 0.5f * (hi - lo), mid = 0.5f * (hi + lo);
                float seg = Mathf.Max(0f, half - r);
                result.Add(new Capsule(b, c + axis * (mid - seg), c + axis * (mid + seg), r));
            }
            return result.ToArray();
        }

        // ---- state (per binding) -----------------------------------------------------------------------------------

        internal sealed class State
        {
            public Topology? Topo;
            public object? Source;
            public Transform[]? Bones;
            public Matrix4x4[]? Bindposes;
            public Transform? Rigid;
            public Capsule[] Capsules = Array.Empty<Capsule>();
            /// <summary>Per capsule, the radius this surface collides with (shrunk to clear its free slots' bind pose; 0: none).</summary>
            public float[] CapsuleRadius = Array.Empty<float>();
            public Vector3[] X = Array.Empty<Vector3>(), V = Array.Empty<Vector3>(), P = Array.Empty<Vector3>();
            public Vector3[] Skin = Array.Empty<Vector3>(), SkinPrev = Array.Empty<Vector3>();
            public Matrix4x4[] SkinM = Array.Empty<Matrix4x4>();
            public int[] SkinBones = Array.Empty<int>();
            public Vector3[] CapA = Array.Empty<Vector3>(), CapB = Array.Empty<Vector3>();
            public float[] CapR = Array.Empty<float>();
            public int CapCount;
            public float Scale = 1f;
            public bool Running, Broken, HasSkinPrev;
            /// <summary>Skipped last update: off screen (ClothView); the next stepped frame starts again.</summary>
            public bool OffScreen;
            public int LastFrame = int.MinValue;
            // the game's own last texels of this surface (prev, cur): to start from where the game left it, and to blend
            // back into the game's cloth (the hand-off) when it simulates the surface again
            public Vector4[] GamePrev = Array.Empty<Vector4>(), GameCur = Array.Empty<Vector4>();
            public uint GameUpdate;
            public int GameRoom;
            public bool HasGame;
            /// <summary>The game update the hand-off back to the game's cloth last counted down at.</summary>
            public uint HandoffUpdate;
            /// <summary>Each free slot's place relative to its skin when the game took the surface back.</summary>
            public Vector3[] Offset = Array.Empty<Vector3>();
            // diagnostics of the last step
            public float MaxStretch, MaxSpeed;
            /// <summary>
            /// Fastest free slot relative to its anchor pin's skin (bind units/s) at the end of the last simulated step: a
            /// slot whipping round its pin. 0 after a start or a paused frame. Body motion (a run, a turn) is not slip.
            /// </summary>
            public float MaxSlip;
            /// <summary>Farthest a pin moved in the last frame (bind units; see <see cref="PinJumpBind"/>).</summary>
            public float PinMove;
            /// <summary>Edges measured in the last step and how many were over <see cref="StretchedRatio"/> (diagnostics).</summary>
            public int Edges, Stretched;
            public bool Snapped;
            /// <summary>The last restart began from the game's own cloth texels (not from this frame's skin).</summary>
            public bool StartedFromGame;
        }

        /// <summary>Keeps the game's texels of this surface (<paramref name="at"/>: where they are in the atlas).</summary>
        internal static void RecordGame(ClothView.Binding item, uint update, Vector4[] texels, int at, int count, int room = 0)
        {
            var st = item.Fallback ??= new State();
            if (st.GameCur.Length != count) { st.GameCur = new Vector4[count]; st.GamePrev = new Vector4[count]; }
            for (int i = 0; i < count; i++) { st.GamePrev[i] = texels[2 * (at + i)]; st.GameCur[i] = texels[2 * (at + i) + 1]; }
            st.GameUpdate = update;
            st.GameRoom = room;
            st.HasGame = true;
        }

        /// <summary>
        /// The game wrote its texels of <paramref name="item"/>'s surface (at <paramref name="at"/>) this update. When the
        /// C# cloth drove it until now (<paramref name="frame"/>: this frame), blends from where the C# cloth left it into
        /// the game's over <see cref="HandoffUpdates"/> updates; the game restarts its cloth from the bind pose, so its
        /// texels are kept for a later cull only once it has held the surface through the whole hand-off (a re-cull before
        /// then settles from the skin, not from the game's bind-pose restart). True when it blended this update.
        /// </summary>
        internal static bool GameDrew(ClothView.Binding item, uint update, Vector4[] texels, int at, int count, int frame, int room = 0)
        {
            var st = item.Fallback;
            if (!Enabled)
            {
                item.Handoff = 0;
                if (st != null) { st.Running = false; st.OffScreen = false; }
                return false;
            }
            if (st == null)
            {
                item.Handoff = 0;
                RecordGame(item, update, texels, at, count, room);
                return false;
            }
            st.OffScreen = false;
            if (st.Running && st.Topo != null && st.LastFrame >= frame - 1)
            {
                st.HasGame = false;
                if (SkinNow(st) && BeginHandoff(st, count))
                {
                    item.Handoff = HandoffUpdates;
                    st.HandoffUpdate = update;
                }
                else { st.Running = false; item.Handoff = 0; }
            }
            else
            {
                st.Running = false;
                if (item.Handoff > 0 && st.HandoffUpdate != update)
                {
                    item.Handoff--;
                    st.HandoffUpdate = update;
                }
            }
            bool blended = false;
            if (item.Handoff > 0 && st.Topo != null && st.Topo.Count == count && SkinNow(st))
            {
                BlendInto(st, texels, at, item.Handoff);
                blended = true;
            }
            if (item.Handoff == 0) RecordGame(item, update, texels, at, count, room);
            return blended;
        }

        internal static void Stop(ClothView.Binding item)
        {
            if (item.Fallback == null) return;
            item.Fallback.Running = false;
            item.Fallback.OffScreen = false;
            item.Handoff = 0;
        }

        // ---- the Unity side: topology from the renderer's mesh, skin from its bones ---------------------------------

        private static readonly Dictionary<(Mesh Mesh, int Submesh, int Uv, int First, int Count), Topology?> Topologies = new();
        private static readonly Dictionary<(Mesh Mesh, ulong ClothMask), Capsule[]> Bodies = new();
        private static readonly List<Vector3> VertScratch = new();
        private static readonly List<Vector2> UvScratch = new();
        private static readonly List<Color> ColourScratch = new();
        private static readonly List<int> TriScratch = new();
        private static readonly HashSet<Mesh> WarnedUnreadable = new();

        /// <summary>
        /// The state that drives <paramref name="item"/> this frame, built or rebuilt when the renderer's mesh changed;
        /// null when the surface cannot be driven (no readable mesh, or no free slot).
        /// </summary>
        internal static State? Prepare(ClothView.Binding item, List<ClothView.Binding> modelCloth)
        {
            var renderer = item.Renderer;
            if (renderer == null) return null;
            var smr = renderer as SkinnedMeshRenderer;
            Mesh? mesh = smr != null ? smr.sharedMesh : renderer.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
            var st = item.Fallback ??= new State();
            if (mesh == null) return null;
            if (ReferenceEquals(st.Source, mesh) && st.Topo != null && !st.Broken) return st;
            if (ReferenceEquals(st.Source, mesh) && st.Broken) return null;
            st.Source = mesh;
            st.Running = false;
            st.Broken = true;
            st.Topo = null;
            if (!mesh.isReadable)
            {
                if (WarnedUnreadable.Add(mesh)) Debug.LogWarning($"ffx cloth fallback: {mesh.name} is not readable; its cloth stays skinned");
                return null;
            }
            if (item.Submesh < 0 || item.Submesh >= mesh.subMeshCount) return null;
            var key = (mesh, item.Submesh, item.Surface.UV, item.Surface.First, item.Surface.Count);
            if (!Topologies.TryGetValue(key, out var topo))
            {
                topo = BuildFromMesh(mesh, item.Submesh, item.Surface);
                if (Topologies.Count > 512) Prune();
                Topologies[key] = topo;
            }
            if (topo == null || topo.Free == 0) return null;
            st.Topo = topo;
            if (smr != null)
            {
                st.Bones = smr.bones;
                st.Bindposes = mesh.bindposes;
                st.Rigid = null;
                if (st.Bones.Length == 0 || st.Bindposes.Length != st.Bones.Length) { st.Bones = null; st.Rigid = renderer.transform; }
            }
            else
            {
                st.Bones = null;
                st.Bindposes = null;
                st.Rigid = renderer.transform;
            }
            st.Capsules = st.Bones != null ? BodyOf(mesh, renderer, modelCloth) : Array.Empty<Capsule>();
            Allocate(st);
            st.Broken = false;
            return st;
        }

        internal static void Prune()
        {
            var dead = new List<(Mesh, int, int, int, int)>();
            foreach (var k in Topologies.Keys) if (k.Mesh == null) dead.Add(k);
            foreach (var k in dead) Topologies.Remove(k);
            var deadB = new List<(Mesh, ulong)>();
            foreach (var k in Bodies.Keys) if (k.Mesh == null) deadB.Add(k);
            foreach (var k in deadB) Bodies.Remove(k);
            var deadW = new List<Mesh>();
            foreach (var m in WarnedUnreadable) if (m == null) deadW.Add(m);
            foreach (var m in deadW) WarnedUnreadable.Remove(m);
            if (dead.Count > 0) ClothFallbackJob.ClearPacked();
        }

        internal static (int Topologies, int Bodies, int Warned) CacheCounts() =>
            (Topologies.Count, Bodies.Count, WarnedUnreadable.Count);

        internal static void ClearCaches()
        {
            Topologies.Clear();
            Bodies.Clear();
            WarnedUnreadable.Clear();
            ClothFallbackJob.Dispose();
        }

        private static Topology? BuildFromMesh(Mesh mesh, int submesh, ClothView.Surface s)
        {
            VertScratch.Clear(); UvScratch.Clear(); ColourScratch.Clear(); TriScratch.Clear();
            mesh.GetVertices(VertScratch);
            mesh.GetUVs(s.UV, UvScratch);
            mesh.GetColors(ColourScratch);
            mesh.GetTriangles(TriScratch, submesh);
            if (UvScratch.Count != VertScratch.Count) return null;
            var u = new float[UvScratch.Count];
            for (int i = 0; i < u.Length; i++) u[i] = UvScratch[i].x;
            float[]? red = null;
            if (ColourScratch.Count == VertScratch.Count)
            {
                red = new float[ColourScratch.Count];
                for (int i = 0; i < red.Length; i++) red[i] = ColourScratch[i].r;
            }
            var weights = mesh.boneWeights;
            // each bone's origin in bind space: a piece with no pinned slot hangs from the end nearest its bone
            var bind = mesh.bindposes;
            var origins = new Vector3[bind.Length];
            for (int b = 0; b < bind.Length; b++) origins[b] = bind[b].inverse.MultiplyPoint3x4(Vector3.zero);
            return Build(VertScratch, u, red, TriScratch, weights.Length == VertScratch.Count ? weights : null, s.First, s.Count,
                origins.Length != 0 ? origins : null);
        }

        private static Capsule[] BodyOf(Mesh mesh, Renderer renderer, List<ClothView.Binding> modelCloth)
        {
            ulong mask = 0;
            foreach (var b in modelCloth)
                if (b.Renderer == renderer && b.Submesh >= 0 && b.Submesh < 64) mask |= 1UL << b.Submesh;
            if (Bodies.TryGetValue((mesh, mask), out var caps)) return caps;
            VertScratch.Clear();
            mesh.GetVertices(VertScratch);
            var weights = mesh.boneWeights;
            var body = new bool[VertScratch.Count];
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                if (sm < 64 && (mask & (1UL << sm)) != 0) continue;
                TriScratch.Clear();
                mesh.GetTriangles(TriScratch, sm);
                foreach (int v in TriScratch) if (v < body.Length) body[v] = true;
            }
            caps = FitBody(VertScratch, weights, body, mesh.bindposeCount);
            Bodies[(mesh, mask)] = caps;
            return caps;
        }

        internal static void Allocate(State st)
        {
            var t = st.Topo!;
            int n = t.Count;
            st.X = new Vector3[n]; st.V = new Vector3[n]; st.P = new Vector3[n];
            st.Skin = new Vector3[n]; st.SkinPrev = new Vector3[n]; st.Offset = new Vector3[n];
            st.HasSkinPrev = false;
            // the bones the slots and the capsules ride on
            var used = new HashSet<int>(t.Bones);
            foreach (var c in st.Capsules) used.Add(c.Bone);
            st.SkinBones = new int[used.Count];
            used.CopyTo(st.SkinBones);
            Array.Sort(st.SkinBones);
            st.SkinM = new Matrix4x4[st.Bones != null ? st.Bones.Length : 0];
            st.CapA = new Vector3[st.Capsules.Length];
            st.CapB = new Vector3[st.Capsules.Length];
            st.CapR = new float[st.Capsules.Length];
            st.CapsuleRadius = SurfaceRadii(t, st.Capsules);
        }

        /// <summary>
        /// Each capsule's radius for this surface: shrunk so that no free slot of the bind pose is inside it (a sleeve
        /// modelled against its forearm is not pushed off it); 0 when it would shrink below a fifth.
        /// </summary>
        internal static float[] SurfaceRadii(Topology t, Capsule[] caps)
        {
            var r = new float[caps.Length];
            for (int c = 0; c < caps.Length; c++)
            {
                float rad = caps[c].Radius;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    float d = DistanceToSegment(t.Rest[i], caps[c].A, caps[c].B);
                    if (d < rad / 0.95f) rad = Mathf.Min(rad, 0.95f * d);
                }
                r[c] = rad >= 0.2f * caps[c].Radius ? rad : 0f;
            }
            return r;
        }

        /// <summary>
        /// The Burst step's half of <see cref="SkinNow"/>: the skin matrices, scale and capsules of this frame, without
        /// skinning the slots (the job does). False when the surface has no usable skin.
        /// </summary>
        internal static bool PoseNow(State st)
        {
            var t = st.Topo!;
            if (st.Bones != null && st.Bindposes != null)
            {
                SkinMatrices(st);
                float scale = 0f;
                int k = 0;
                for (int i = 0; i < t.Count && k < 4; i++)
                {
                    if (t.Rep[i] < 0) continue;
                    var w = t.Weights[i];
                    if (w.weight0 <= 0 || (uint)w.boneIndex0 >= (uint)st.SkinM.Length) continue;
                    var m = st.SkinM[w.boneIndex0];
                    scale += new Vector3(m.m00, m.m10, m.m20).magnitude;
                    k++;
                }
                st.Scale = k > 0 ? scale / k : 1f;
                SkinCapsules(st);
            }
            else if (st.Rigid != null)
            {
                var m = st.Rigid.localToWorldMatrix;
                if (st.SkinM.Length < 1) st.SkinM = new Matrix4x4[1];
                st.SkinM[0] = m;
                st.Scale = new Vector3(m.m00, m.m10, m.m20).magnitude;
                st.CapCount = 0;
            }
            else return false;
            return st.Scale > 1e-6f && float.IsFinite(st.Scale);
        }

        private static void SkinMatrices(State st)
        {
            foreach (int b in st.SkinBones)
            {
                if ((uint)b >= (uint)st.Bones!.Length) continue;
                var bone = st.Bones[b];
                st.SkinM[b] = bone != null ? bone.localToWorldMatrix * st.Bindposes![b] : Matrix4x4.identity;
            }
        }

        private static void SkinCapsules(State st)
        {
            st.CapCount = 0;
            for (int c = 0; c < st.Capsules.Length; c++)
            {
                if (st.CapsuleRadius[c] <= 0f) continue;
                var m = st.SkinM[st.Capsules[c].Bone];
                st.CapA[st.CapCount] = m.MultiplyPoint3x4(st.Capsules[c].A);
                st.CapB[st.CapCount] = m.MultiplyPoint3x4(st.Capsules[c].B);
                st.CapR[st.CapCount] = st.CapsuleRadius[c] * st.Scale;
                st.CapCount++;
            }
        }

        /// <summary>Skins the surface's slots (and the capsules) with the bones as drawn this frame.</summary>
        internal static bool SkinNow(State st)
        {
            var t = st.Topo!;
            if (st.Bones != null && st.Bindposes != null)
            {
                SkinMatrices(st);
                float scale = 0f;
                int k = 0;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0) continue;
                    var w = t.Weights[i];
                    Vector3 r = t.Rest[i];
                    Vector3 p = Vector3.zero;
                    float sum = 0f;
                    if (w.weight0 > 0 && (uint)w.boneIndex0 < (uint)st.SkinM.Length) { p += st.SkinM[w.boneIndex0].MultiplyPoint3x4(r) * w.weight0; sum += w.weight0; }
                    if (w.weight1 > 0 && (uint)w.boneIndex1 < (uint)st.SkinM.Length) { p += st.SkinM[w.boneIndex1].MultiplyPoint3x4(r) * w.weight1; sum += w.weight1; }
                    if (w.weight2 > 0 && (uint)w.boneIndex2 < (uint)st.SkinM.Length) { p += st.SkinM[w.boneIndex2].MultiplyPoint3x4(r) * w.weight2; sum += w.weight2; }
                    if (w.weight3 > 0 && (uint)w.boneIndex3 < (uint)st.SkinM.Length) { p += st.SkinM[w.boneIndex3].MultiplyPoint3x4(r) * w.weight3; sum += w.weight3; }
                    st.Skin[i] = sum > 1e-4f ? p / sum : st.SkinM.Length > 0 ? p : r;
                    if (k < 4 && w.weight0 > 0 && (uint)w.boneIndex0 < (uint)st.SkinM.Length) { scale += new Vector3(st.SkinM[w.boneIndex0].m00, st.SkinM[w.boneIndex0].m10, st.SkinM[w.boneIndex0].m20).magnitude; k++; }
                }
                st.Scale = k > 0 ? scale / k : 1f;
                st.CapCount = 0;
                for (int c = 0; c < st.Capsules.Length; c++)
                {
                    if (st.CapsuleRadius[c] <= 0f) continue;
                    var m = st.SkinM[st.Capsules[c].Bone];
                    st.CapA[st.CapCount] = m.MultiplyPoint3x4(st.Capsules[c].A);
                    st.CapB[st.CapCount] = m.MultiplyPoint3x4(st.Capsules[c].B);
                    st.CapR[st.CapCount] = st.CapsuleRadius[c] * st.Scale;
                    st.CapCount++;
                }
            }
            else if (st.Rigid != null)
            {
                var m = st.Rigid.localToWorldMatrix;
                for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0) st.Skin[i] = m.MultiplyPoint3x4(t.Rest[i]);
                st.Scale = new Vector3(m.m00, m.m10, m.m20).magnitude;
                st.CapCount = 0;
            }
            else return false;
            if (!(st.Scale > 1e-6f) || !float.IsFinite(st.Scale)) return false;
            for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0 && !Finite(st.Skin[i])) return false;
            return true;
        }

        // ---- the step (pure: positions in, positions out) ----------------------------------------------------------

        /// <summary>
        /// Advances <paramref name="st"/> by <paramref name="dt"/> seconds of drawn game time, with <see cref="State.Skin"/>
        /// already the skin of this frame (and <see cref="State.SkinPrev"/> the last frame's). A stopped state, a snap, a
        /// warp or a non-finite result starts again: from the game's last positions when they are at most
        /// <paramref name="gameGap"/> updates old, otherwise from the bind pose settled under gravity.
        /// </summary>
        internal static void Advance(State st, float dt, bool snap, uint update = 0, uint gameGap = 3)
        {
            var t = st.Topo!;
            st.Snapped = false;
            if (!st.HasSkinPrev) { Array.Copy(st.Skin, st.SkinPrev, t.Count); st.HasSkinPrev = true; }
            st.PinMove = 0f;
            st.MaxSlip = 0f;
            if (!snap && st.Running)
            {
                float pin2 = 0f;
                for (int i = 0; i < t.Count; i++)
                    if (t.Rep[i] >= 0 && t.Pinned[i]) pin2 = Mathf.Max(pin2, (st.Skin[i] - st.SkinPrev[i]).sqrMagnitude);
                st.PinMove = st.Scale > 0f ? Mathf.Sqrt(pin2) / st.Scale : 0f;
                if (st.PinMove > PinJumpBind(dt)) snap = true;
            }
            if (snap || !st.Running)
            {
                Start(st, update, gameGap);
                st.Snapped = true;
            }
            else if (dt > 0f)
            {
                Integrate(st, StepSeconds(dt), false);
                if (!AllFinite(st)) { Start(st, update, 0); st.Snapped = true; }
            }
            else
            {
                // paused: the pins keep to the skin (a look or detail switch re-poses), the rest holds
                for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0 && t.Pinned[i]) st.X[i] = st.Skin[i];
            }
            Array.Copy(st.Skin, st.SkinPrev, t.Count);
            Measure(st);
        }

        /// <summary>
        /// After <see cref="ClothFallbackJob.Run"/> skinned (and, unless it had to start, stepped) the surface: a start
        /// (first frame, cut, warp, non-finite) runs here as in <see cref="Advance"/>; otherwise the job's diagnostics.
        /// </summary>
        internal static void AfterJob(State st, ClothFallbackJob.Result r, bool start, uint update, bool fresh = false, int room = 0)
        {
            var t = st.Topo!;
            st.Snapped = false;
            st.MaxSlip = 0f;
            if (start || (r.Status & (ClothFallbackJob.NeedsStart | ClothFallbackJob.NotFinite)) != 0)
            {
                st.PinMove = r.PinMove;
                // fresh: the surface comes back from off screen; the game's texels may be from long ago and elsewhere,
                // so only this update's are used (otherwise it settles from the skin of this frame)
                Start(st, update, (r.Status & ClothFallbackJob.NotFinite) != 0 || fresh ? 0u : 3u, room);
                st.Snapped = true;
                st.HasSkinPrev = true;
                Array.Copy(st.Skin, st.SkinPrev, t.Count);
                Measure(st);
                return;
            }
            Array.Copy(st.Skin, st.SkinPrev, t.Count);
            st.MaxStretch = r.MaxStretch; st.MaxSpeed = r.MaxSpeed; st.MaxSlip = r.MaxSlip; st.Edges = r.Edges; st.Stretched = r.Stretched;
            st.PinMove = r.PinMove;
        }

        private static void Start(State st, uint update, uint gameGap, int room = 0)
        {
            var t = st.Topo!;
            bool fromGame = st.HasGame && st.GameRoom == room && st.GameCur.Length == t.Count && update >= st.GameUpdate
                && update - st.GameUpdate <= gameGap;
            st.StartedFromGame = fromGame;
            for (int i = 0; i < t.Count; i++)
            {
                st.V[i] = Vector3.zero;
                Vector4 g = fromGame ? st.GameCur[i] : Vector4.zero;
                st.X[i] = fromGame && !t.Pinned[i] && g.w > 0.5f && Finite(g) ? new Vector3(g.x, g.y, g.z) : st.Skin[i];
            }
            Array.Copy(st.Skin, st.SkinPrev, t.Count);
            st.Running = true;
            // from the game's positions a few steps reconcile them; from the bind pose the cloth must fall first
            int steps = fromGame ? 4 : SettleSteps;
            for (int s = 0; s < steps; s++) Integrate(st, 1f / 30f, true);
            for (int i = 0; i < t.Count; i++) st.V[i] = Vector3.zero;
            if (!AllFinite(st)) { for (int i = 0; i < t.Count; i++) { st.X[i] = st.Skin[i]; st.V[i] = Vector3.zero; } }
        }

        private static void Integrate(State st, float dt, bool settle)
        {
            var t = st.Topo!;
            int n = t.Count;
            float scale = st.Scale;
            int steps = Substeps(dt);
            float h = dt / steps;
            Vector3 g = Vector3.down * (GravityBind * scale);
            float follow = Mathf.Exp(-(settle ? 12f : FollowDamping) * h);
            float air = Mathf.Exp(-AirDamping * h);
            float maxSpeed = MaxSpeedBind * scale;
            float invDt = settle ? 0f : 1f / dt;
            for (int s = 0; s < steps; s++)
            {
                float a = settle ? 1f : (s + 1f) / steps;
                for (int i = 0; i < n; i++)
                {
                    if (t.Rep[i] < 0) continue;
                    if (t.Pinned[i]) { st.P[i] = Vector3.LerpUnclamped(st.SkinPrev[i], st.Skin[i], a); continue; }
                    int an = t.Anchor[i];
                    Vector3 va = an >= 0 ? (st.Skin[an] - st.SkinPrev[an]) * invDt : Vector3.zero;
                    Vector3 v = st.V[i] + g * h;
                    v = (va + (v - va) * follow) * air;
                    float sp = v.sqrMagnitude;
                    if (sp > maxSpeed * maxSpeed) v *= maxSpeed / Mathf.Sqrt(sp);
                    st.V[i] = v;
                    st.P[i] = st.X[i] + v * h;
                }
                for (int it = 0; it < Iterations; it++)
                {
                    Edges(st);
                    Tether(st, a);
                }
                Collide(st);
                Edges(st);
                Tether(st, a);
                float invH = 1f / h;
                for (int i = 0; i < n; i++)
                {
                    if (t.Rep[i] < 0) continue;
                    if (!t.Pinned[i]) st.V[i] = (st.P[i] - st.X[i]) * invH;
                    st.X[i] = st.P[i];
                }
            }
            if (settle) return;
            // slip: each free slot's velocity against its anchor pin's skin velocity (the same va the step follows)
            float slip2 = 0f;
            for (int i = 0; i < n; i++)
            {
                if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                int an = t.Anchor[i];
                Vector3 va = an >= 0 ? (st.Skin[an] - st.SkinPrev[an]) * invDt : Vector3.zero;
                slip2 = Mathf.Max(slip2, (st.V[i] - va).sqrMagnitude);
            }
            st.MaxSlip = scale > 0f ? Mathf.Sqrt(slip2) / scale : Mathf.Sqrt(slip2);
        }

        private static void Edges(State st)
        {
            var t = st.Topo!;
            float scale = st.Scale;
            for (int e = 0; e < t.EdgeA.Length; e++)
            {
                int ia = t.EdgeA[e], ib = t.EdgeB[e];
                float wa = t.Pinned[ia] ? 0f : 1f, wb = t.Pinned[ib] ? 0f : 1f;
                float wsum = wa + wb;
                if (wsum <= 0f) continue;
                Vector3 d = st.P[ib] - st.P[ia];
                float len = d.magnitude;
                if (len < 1e-7f) continue;
                float k = (len - t.EdgeLen[e] * scale) / (len * wsum);
                st.P[ia] += d * (wa * k);
                st.P[ib] -= d * (wb * k);
            }
        }

        private static void Tether(State st, float a)
        {
            var t = st.Topo!;
            for (int i = 0; i < t.Count; i++)
            {
                int an = t.Anchor[i];
                if (an < 0 || t.Pinned[i]) continue;
                Vector3 pin = Vector3.LerpUnclamped(st.SkinPrev[an], st.Skin[an], a);
                Vector3 d = st.P[i] - pin;
                float max = t.TetherLen[i] * st.Scale * TetherSlack;
                float len2 = d.sqrMagnitude;
                if (len2 > max * max) st.P[i] = pin + d * (max / Mathf.Sqrt(len2));
            }
        }

        private static void Collide(State st)
        {
            if (st.CapCount == 0) return;
            var t = st.Topo!;
            float margin = CollisionMargin * st.Scale;
            for (int c = 0; c < st.CapCount; c++)
            {
                Vector3 a = st.CapA[c], b = st.CapB[c];
                float r = st.CapR[c] + margin;
                Vector3 ab = b - a;
                float ab2 = ab.sqrMagnitude;
                // a quick box test against the capsule
                Vector3 lo = Vector3.Min(a, b) - Vector3.one * r, hi = Vector3.Max(a, b) + Vector3.one * r;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    Vector3 p = st.P[i];
                    if (p.x < lo.x || p.y < lo.y || p.z < lo.z || p.x > hi.x || p.y > hi.y || p.z > hi.z) continue;
                    float u = ab2 > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
                    Vector3 q = a + ab * u;
                    Vector3 d = p - q;
                    float d2 = d.sqrMagnitude;
                    if (d2 >= r * r) continue;
                    float len = Mathf.Sqrt(d2);
                    st.P[i] = len > 1e-6f ? q + d * (r / len) : q + Vector3.forward * r;
                }
            }
        }

        private static void Measure(State st)
        {
            var t = st.Topo!;
            float stretch = 0f;
            int edges = 0, over = 0;
            for (int e = 0; e < t.EdgeA.Length; e++)
            {
                // an edge between two pins follows the skin, not the cloth; a welded pair has no rest length
                if (t.Pinned[t.EdgeA[e]] && t.Pinned[t.EdgeB[e]] || t.EdgeLen[e] < WeldedBind) continue;
                // against the longer of its rest length and the skinned mesh's own edge this frame: the skin stretches
                // in some poses (shoulders), and cloth that follows it is not over-stretched
                float rest = Mathf.Max(t.EdgeLen[e] * st.Scale,
                    Vector3.Distance(st.Skin[t.EdgeA[e]], st.Skin[t.EdgeB[e]]));
                if (rest <= 1e-6f) continue;
                float r = Vector3.Distance(st.X[t.EdgeA[e]], st.X[t.EdgeB[e]]) / rest;
                stretch = Mathf.Max(stretch, r);
                edges++;
                if (r > StretchedRatio) over++;
            }
            st.Edges = edges; st.Stretched = over;
            float speed = 0f;
            for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0 && !t.Pinned[i]) speed = Mathf.Max(speed, st.V[i].magnitude);
            st.MaxStretch = stretch;
            st.MaxSpeed = st.Scale > 0 ? speed / st.Scale : speed;
        }

        /// <summary>For the self-test trace: the most stretched edge of the last step (ratio, length, rest, skin length, pins).</summary>
        internal static string WorstEdge(State st)
        {
            var t = st.Topo!;
            int worst = -1; float best = 0f;
            for (int e = 0; e < t.EdgeA.Length; e++)
            {
                int a = t.EdgeA[e], b = t.EdgeB[e];
                if (t.Pinned[a] && t.Pinned[b] || t.EdgeLen[e] < WeldedBind) continue;
                float rest = Mathf.Max(t.EdgeLen[e] * st.Scale, Vector3.Distance(st.Skin[a], st.Skin[b]));
                if (rest <= 1e-6f) continue;
                float r = Vector3.Distance(st.X[a], st.X[b]) / rest;
                if (r > best) { best = r; worst = e; }
            }
            int fast = -1; float vmax = 0f;
            for (int i = 0; i < t.Count; i++)
                if (t.Rep[i] >= 0 && !t.Pinned[i] && st.V[i].magnitude > vmax) { vmax = st.V[i].magnitude; fast = i; }
            string fastText = fast < 0 ? "" : $"; fastest slot {fast} {vmax / Mathf.Max(st.Scale, 1e-6f):F0}/s x-skin " +
                $"{Vector3.Distance(st.X[fast], st.Skin[fast]):F2} anchor {t.Anchor[fast]}";
            if (worst < 0) return "no edge" + fastText;
            int ea = t.EdgeA[worst], eb = t.EdgeB[worst];
            return $"edge {ea}-{eb} ratio {best:F1} len {Vector3.Distance(st.X[ea], st.X[eb]):F3} restLen {t.EdgeLen[worst] * st.Scale:F4} " +
                $"skinLen {Vector3.Distance(st.Skin[ea], st.Skin[eb]):F4} pinned {t.Pinned[ea]}/{t.Pinned[eb]} rep {t.Rep[ea]}/{t.Rep[eb]} " +
                $"xa-skin {Vector3.Distance(st.X[ea], st.Skin[ea]):F2} xb-skin {Vector3.Distance(st.X[eb], st.Skin[eb]):F2} scale {st.Scale:F3}" + fastText;
        }

        private static bool AllFinite(State st)
        {
            var t = st.Topo!;
            for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0 && !Finite(st.X[i])) return false;
            return true;
        }

        /// <summary>Writes the surface's slots into the atlas at <paramref name="at"/>: free slots at their place (weight 1), pins skinned (0).</summary>
        internal static void Write(State st, Vector4[] texels, int at)
        {
            var t = st.Topo!;
            for (int i = 0; i < t.Count; i++)
            {
                Vector4 v = t.Rep[i] < 0 || t.Pinned[i] ? new Vector4(st.Skin[i].x, st.Skin[i].y, st.Skin[i].z, 0f)
                    : new Vector4(st.X[i].x, st.X[i].y, st.X[i].z, 1f);
                if (!Finite(v)) v = Vector4.zero;
                texels[2 * (at + i)] = v;
                texels[2 * (at + i) + 1] = v;
            }
        }

        /// <summary>Game updates over which a surface goes from the C# cloth back to the game's.</summary>
        internal const int HandoffUpdates = 6;

        /// <summary>
        /// The game drives the surface again: keeps where the C# cloth left each free slot, relative to its skin, for
        /// the hand-off (<see cref="BlendInto"/>). False when there is nothing to hand off.
        /// </summary>
        internal static bool BeginHandoff(State st, int count)
        {
            if (!st.Running) return false;
            st.Running = false;
            var t = st.Topo;
            if (t == null || t.Count != count || st.Offset.Length != count) return false;
            for (int i = 0; i < count; i++) st.Offset[i] = t.Rep[i] >= 0 && !t.Pinned[i] ? st.X[i] - st.Skin[i] : Vector3.zero;
            return true;
        }

        /// <summary>
        /// Blends the game's texels of the surface (at <paramref name="at"/>) toward where the C# cloth had it, from
        /// <paramref name="left"/> / <see cref="HandoffUpdates"/> at the previous texel down to
        /// (<paramref name="left"/> − 1) / <see cref="HandoffUpdates"/> at the current, so the weight falls continuously
        /// from 1 down to 0 across the hand-off updates with no step at the end. Exact against the shader's
        /// <c>lerp(skin, c.xyz, c.w)</c>: the result is <c>lerp(game, target, k)</c>.
        /// </summary>
        internal static void BlendInto(State st, Vector4[] texels, int at, int left)
        {
            var t = st.Topo;
            if (t == null || left <= 0) return;
            float kc = Mathf.Clamp01((left - 1) / (float)HandoffUpdates), kp = Mathf.Clamp01(left / (float)HandoffUpdates);
            for (int i = 0; i < t.Count; i++)
            {
                if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                Vector3 target = st.Skin[i] + st.Offset[i];
                if (!Finite(target)) continue;
                texels[2 * (at + i)] = Mix(texels[2 * (at + i)], target, kp);
                texels[2 * (at + i) + 1] = Mix(texels[2 * (at + i) + 1], target, kc);
            }
        }

        /// <summary><c>lerp(lerp(skin, g, g.w), target, k)</c> as one texel <c>lerp(skin, c, c.w)</c>.</summary>
        internal static Vector4 Mix(Vector4 g, Vector3 target, float k)
        {
            float gw = Mathf.Clamp01(g.w);
            float w = gw + (1f - gw) * k;
            if (w <= 1e-6f) return g;
            Vector3 c = (new Vector3(g.x, g.y, g.z) * (gw * (1f - k)) + target * k) / w;
            return new Vector4(c.x, c.y, c.z, w);
        }

        internal static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float u = ab2 > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            return Vector3.Distance(p, a + ab * u);
        }

        private static bool Finite(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
        private static bool Finite(Vector4 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z) && float.IsFinite(p.w);
    }
}
