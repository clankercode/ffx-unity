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
        // ---- far characters (lane B241) -------------------------------------------------------------------------------
        /// <summary>
        /// Lane B241: a character small on the drawing camera's screen steps its cloth every <see cref="FarStep"/> seconds of
        /// game time, in substeps of at most that long (the game's own cloth steps at 30 Hz), instead of every frame in
        /// substeps of <see cref="MaxSubstep"/>: half the solver's passes, and half the frames with a surface's work.
        /// Between its steps the cloth is drawn ahead of the last one, at that step's velocity, so it moves every frame:
        /// never a 30 Hz step (the owner's rule for all 3D animation). Near the camera nothing changes:
        /// a character steps at half rate only once its body is under <see cref="FarPixels"/> high on screen, and every
        /// frame again from <see cref="NearPixels"/>. <c>--no-cloth-far</c>: never; <c>--cloth-far=all</c> (checks): always.
        /// </summary>
        internal const float FarStep = 1f / 30f;
        /// <summary>Height of a character's body on screen, in pixels, under which its cloth steps at half rate.</summary>
        internal const float FarPixels = 80f;
        /// <summary>... and over which it steps every frame again (the gap keeps a character at the edge from switching every frame).</summary>
        internal const float NearPixels = 104f;
        /// <summary>A character's height in bind units (a party member is 16-22): what <see cref="FarPixels"/> measures.</summary>
        internal const float BodyBind = 20f;

        /// <summary><c>--no-cloth-far</c>: every character steps every frame, as before the lane (an A/B run).</summary>
        internal static readonly bool FarOff = GameSettings.Flag("no-cloth-far");
        /// <summary><c>--cloth-far=all</c> (checks): every character steps at half rate, near ones and forced ones too.</summary>
        internal static readonly bool FarAll = GameSettings.Arg("cloth-far") == "all";

        /// <summary>
        /// Lane B241: whether a character's cloth steps at half rate this frame. <paramref name="pixels"/> is the height
        /// of its body on the drawing camera's screen (<see cref="BodyPixels"/>; infinite without a camera: never far) and
        /// <paramref name="far"/> whether it did last frame: it starts under <see cref="FarPixels"/> and stops at
        /// <see cref="NearPixels"/>.
        /// </summary>
        internal static bool FarNow(bool far, float pixels) =>
            FarAll || (!FarOff && pixels < (far ? NearPixels : FarPixels));

        /// <summary>
        /// The height in pixels of a body <paramref name="bodyWorld"/> world units tall at <paramref name="distance"/> from
        /// a camera whose half vertical field of view has the tangent <paramref name="tanHalfFov"/>, on a screen
        /// <paramref name="height"/> pixels high. Infinite without a camera or at no distance.
        /// </summary>
        internal static float BodyPixels(float bodyWorld, float distance, float tanHalfFov, float height) =>
            distance > 1e-4f && tanHalfFov > 1e-6f && height > 0f && bodyWorld > 0f
                ? bodyWorld * (0.5f * height) / (distance * tanHalfFov) : float.PositiveInfinity;

        /// <summary>What a cloth surface does in a frame (lane B241; <see cref="StepKindOf"/>).</summary>
        internal enum StepKind
        {
            /// <summary>Steps this frame's game time, substeps of <see cref="MaxSubstep"/> (near the camera; a cut, a first frame, a warp).</summary>
            Full = 0,
            /// <summary>A far character's step: the game time since its last one (<see cref="FarStep"/> at least), substeps of <see cref="FarStep"/>.</summary>
            FarStep = 1,
            /// <summary>A far character's frame between two steps: its state does not move; the cloth is drawn at this frame's pins, its free slots ahead of their last step's places, kept to a step's constraints.</summary>
            FarHold = 2,
            /// <summary>Back near: the step the held frames owed (a far step's time, in substeps of <see cref="MaxSubstep"/>); then every frame again.</summary>
            LeaveFar = 3,
            /// <summary>A character just became far: a full step, then its steps space out.</summary>
            EnterFar = 4,
        }

        /// <summary>
        /// Lane B241: what a surface does this frame. A surface that starts again (<paramref name="start"/>: a cut, a first
        /// frame, a missed frame, a warp) always takes a full step. A far character (<paramref name="far"/>) steps when this
        /// frame's <paramref name="dt"/> of game time brings it to <see cref="FarStep"/> since its last step, and is held
        /// between; a character no longer far takes the step those frames owed, as a far one does, and is near from then on.
        /// </summary>
        internal static StepKind StepKindOf(State st, bool start, bool far, float dt)
        {
            if (start) return StepKind.Full;
            if (far) return !st.Far ? StepKind.EnterFar : st.FarClock + dt >= FarStep - 1e-5f ? StepKind.FarStep : StepKind.FarHold;
            return st.Far ? StepKind.LeaveFar : StepKind.Full;
        }

        /// <summary>
        /// The game time the surface's step simulates this frame: this frame's, or for a far step (and the one back near,
        /// which owes the same) the time since its last step ended. The frames held in between carry none.
        /// </summary>
        internal static float StepTime(State st, StepKind kind, float dt) =>
            kind == StepKind.FarStep || kind == StepKind.LeaveFar ? st.FarClock + dt : dt;

        /// <summary>
        /// Lane B241: on a held frame, the seconds between the surface's state (the end of its last step) and the end of
        /// this frame: the cloth is drawn that far ahead of the state, at the state's velocity. 0 on any frame that steps.
        /// </summary>
        internal static float LagAt(State st, StepKind kind, float dt) => kind == StepKind.FarHold ? st.FarClock + dt : 0f;

        /// <summary>
        /// Lane B241: the surface's far bookkeeping after its step of this frame ran (the job copied its new state back).
        /// Entering far is a full step of this frame's time; the next frame is held and the ones after step every other.
        /// One that began again leaves far mode (the next frame enters afresh).
        /// </summary>
        internal static void StepRan(State st, StepKind kind, float dt, bool began)
        {
            switch (kind)
            {
                case StepKind.EnterFar:
                    st.Far = !began;
                    st.FarClock = 0f;
                    break;
                case StepKind.FarStep:
                    st.FarClock = 0f;
                    if (began) st.Far = false;
                    break;
                case StepKind.LeaveFar:
                    st.Far = false;
                    st.FarClock = 0f;
                    break;
                case StepKind.FarHold:
                    st.FarClock += dt;
                    break;
            }
        }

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
        /// <summary>Lane B208: coincident UV/normal seam vertices closer than this (bind units) are stitched across split components.</summary>
        internal const float SeamWeldBind = 0.02f;
        /// <summary>Lane B208: unpinned sub-components within this gap (bind units) of a pinned component are bridged instead of auto-pinned in mid-air.</summary>
        internal const float SeamBridgeBind = 0.15f;
        /// <summary>Lane B208: continuous pull rate (1/s) toward the skinned pose at full <see cref="ClothParams.SkinRetention"/>.</summary>
        internal const float SkinRetentionRate = 18f;

        /// <summary>
        /// Lane B208: per-surface cloth parameters derived from the game's PS2 <c>.chr</c> strand data
        /// (<see cref="FromStrand"/>) or <see cref="Default"/> when no <c>.chr</c> data is available.
        /// </summary>
        internal struct ClothParams
        {
            /// <summary>Continuous damping rate (1/s) relative to anchor pin: -30 * ln(damp).</summary>
            public float FollowDamping;
            /// <summary>Terminal downward fall speed under gravity (bind units/s): 60 * (grav / 1000) / (1 - damp).</summary>
            public float TerminalGravity;
            /// <summary>Air drag on absolute motion (1/s).</summary>
            public float AirDamping;
            /// <summary>Edge compression stiffness in [0, 1] from (minRods + fixRods) / totalRods.</summary>
            public float CompressStiffness;
            /// <summary>Soft skin-retention factor in [0, 1] from bone anchors and fixed-point fraction.</summary>
            public float SkinRetention;

            internal static readonly ClothParams Default = new ClothParams
            {
                FollowDamping = ClothFallback.FollowDamping,
                TerminalGravity = GravityBind / ClothFallback.FollowDamping,
                AirDamping = ClothFallback.AirDamping,
                CompressStiffness = 1f,
                SkinRetention = 0f,
            };

            internal static ClothParams FromStrand(Interop.ClothStrandParam s)
            {
                float damp = Mathf.Clamp(s.damping, 0.05f, 0.92f);
                float follow = -30f * Mathf.Log(damp);
                // Cap terminal fall speed so PBD does not introduce steady-state gravity sag on long chains while
                // preserving the relative gravity scaling across strands (0 -> weightless, 1000 -> ~24 bind units/s).
                float vTerm = s.gravity <= 0f ? 0f : Mathf.Min(24f, 18f * (s.gravity / 1000f) / Mathf.Max(0.25f, 1f - damp));
                int totalRods = s.maxRods + s.minRods + s.fixRods;
                float compress = totalRods > 0 ? Mathf.Clamp01((s.minRods + s.fixRods) / (float)totalRods) : 0.35f;
                int freePts = Math.Max(1, s.totalPts - s.fixedPts);
                float anchorFrac = Mathf.Clamp01(s.anchors / (float)freePts);
                float fixedFrac = s.totalPts > 0 ? Mathf.Clamp01(s.fixedPts / (float)s.totalPts) : 0f;
                float anchorPull = Mathf.Clamp01((anchorFrac - 0.10f) / 0.40f);
                float fixedPull = Mathf.Clamp01((fixedFrac - 0.55f) / 0.30f);
                return new ClothParams
                {
                    FollowDamping = follow,
                    TerminalGravity = vTerm,
                    AirDamping = ClothFallback.AirDamping,
                    CompressStiffness = compress,
                    SkinRetention = Mathf.Max(anchorPull, fixedPull),
                };
            }
        }

        /// <summary>
        /// Lane B534: the most skin retention a surface of another character's model keeps (the walking model: Yuna's
        /// c102 on Tidus). Its parameters are the other character's low-poly strands, whose pull toward the skin holds the
        /// game's own low-poly cloth near a pose that hangs; the HD mesh's bind pose has the arms out and the sleeves and
        /// skirt skinned stiff to them, so the same pull holds them out like a wing (live: sleeves 0.07 units off their
        /// skin, skirt through the legs). Such a surface hangs from its pins under gravity instead.
        /// <c>--cloth-foreign-skin=F</c> sets it (a check).
        /// </summary>
        internal static readonly float ForeignSkinRetention = ArgFloat("cloth-foreign-skin", 0f);

        /// <summary>
        /// Lane B534 round 3: the most edge compression stiffness a surface of another character's model keeps. The
        /// borrowed strands' min/fix rods (sleeve 0.76) stop the HD sleeve, modelled sticking out from the arm, from
        /// folding down: with its skin pull gone it still stood out 84° standing and 47° walking (live: ~45° behind
        /// her). With none it hangs like real Yuna's. <c>--cloth-foreign-compress=F</c> sets it (a check).
        /// </summary>
        internal static readonly float ForeignCompress = ArgFloat("cloth-foreign-compress", 0f);

        /// <summary>
        /// Lane B534: <paramref name="p"/> for a surface of another character's model (<see cref="ForeignSkinRetention"/>,
        /// <see cref="ForeignCompress"/>).
        /// </summary>
        internal static ClothParams Foreign(ClothParams p)
        {
            p.SkinRetention = Mathf.Min(p.SkinRetention, ForeignSkinRetention);
            p.CompressStiffness = Mathf.Min(p.CompressStiffness, ForeignCompress);
            return p;
        }

        /// <summary>
        /// Lane B534: whether a start ends with the body. A start (a cut, a warp, a load, a room change) ends with a
        /// <see cref="Collide"/> after its last tether pass, so the first frame after it is drawn outside the body; the
        /// start gives every slot speed zero afterwards, so that push is a place, not a speed. The substeps end with the
        /// body as well, always (the lane's order). <c>--no-cloth-body-last</c> ends a start with the tether pass instead
        /// (a check). The job's twin reads the same switch; tests set it.
        /// </summary>
        internal static bool BodyLast = !GameSettings.Flag("no-cloth-body-last");

        private static float ArgFloat(string name, float fallback) =>
            float.TryParse(GameSettings.Arg(name), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v)
            && float.IsFinite(v) ? v : fallback;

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

        /// <summary>
        /// Lane B551: a box collider in bind space, rigid with one bone: the bone's body vertices along their three
        /// principal axes, between their 2nd and 98th percentiles. A slab (a chest, a pelvis, a head, a plate) that no
        /// capsule fits still keeps the cloth off it.
        /// </summary>
        internal readonly struct Box
        {
            public readonly int Bone;
            /// <summary>The fitted centre, in bind space.</summary>
            public readonly Vector3 Center;
            /// <summary>The unit axes, in bind space.</summary>
            public readonly Vector3 U, V, W;
            /// <summary>The half extents along <see cref="U"/>, <see cref="V"/> and <see cref="W"/>.</summary>
            public readonly Vector3 Half;
            public Box(int bone, Vector3 center, Vector3 u, Vector3 v, Vector3 w, Vector3 half)
            {
                Bone = bone; Center = center; U = u; V = v; W = w; Half = half;
            }
        }

        /// <summary>The colliders fitted to one body: a capsule per tube bone, a box per slab bone.</summary>
        internal readonly struct Body
        {
            public readonly Capsule[] Capsules;
            public readonly Box[] Boxes;
            public Body(Capsule[] capsules, Box[] boxes) { Capsules = capsules; Boxes = boxes; }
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
            /// <summary>Lane B208: count of trailing seam-stitch edges appended after triangle edges.</summary>
            public int StitchEdges;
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
            int meshEdges = ea.Count;
            StitchSeams(t, edges, ea, eb);
            t.StitchEdges = ea.Count - meshEdges;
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
        /// Lane B208: reconnects HD cloth submeshes split across UV/normal seams or small chain-link gaps
        /// (e.g. Lulu's 4 long braids, Yuna's tassels, Auron's strap) before <see cref="PinUnanchoredPieces"/> runs,
        /// so split unpinned pieces hang from their true root pins instead of being auto-pinned in mid-air.
        /// </summary>
        private static void StitchSeams(Topology t, HashSet<long> edges, List<int> ea, List<int> eb)
        {
            int n = t.Count;
            var used = new List<int>(t.Used);
            for (int s = 0; s < n; s++) if (t.Rep[s] >= 0) used.Add(s);
            if (used.Count < 2) return;

            void AddEdge(int a, int b)
            {
                if (a == b) return;
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (!edges.Add(key)) return;
                ea.Add(a); eb.Add(b);
            }

            // Pass 1: label initial connected components from triangle edges and weld coincident/near-coincident
            // vertices (< SeamWeldBind) that belong to different components.
            var parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { int ra = Find(a), rb = Find(b); if (ra != rb) parent[ra] = rb; }
            for (int e = 0; e < ea.Count; e++) Union(ea[e], eb[e]);
            var initComp = new int[n];
            for (int i = 0; i < n; i++) initComp[i] = Find(i);

            float weldSq = SeamWeldBind * SeamWeldBind;
            for (int i = 0; i < used.Count; i++)
            {
                int a = used[i];
                int ca = initComp[a];
                Vector3 pa = t.Rest[a];
                for (int j = i + 1; j < used.Count; j++)
                {
                    int b = used[j];
                    if (ca == initComp[b]) continue;
                    if ((pa - t.Rest[b]).sqrMagnitude <= weldSq)
                    {
                        AddEdge(a, b);
                        Union(a, b);
                    }
                }
            }

            // Pass 2: iteratively bridge any remaining unpinned component within SeamBridgeBind of the pinned graph.
            var hasPin = new bool[n];
            for (int i = 0; i < used.Count; i++)
                if (t.Pinned[used[i]]) hasPin[Find(used[i])] = true;
            bool anyPinned = false;
            for (int i = 0; i < used.Count; i++) if (hasPin[Find(used[i])]) { anyPinned = true; break; }
            if (!anyPinned) return;

            var pinnedSlots = new List<int>(used.Count);
            var unpinnedByRoot = new Dictionary<int, List<int>>();
            while (true)
            {
                pinnedSlots.Clear();
                unpinnedByRoot.Clear();
                for (int i = 0; i < used.Count; i++)
                {
                    int s = used[i];
                    int r = Find(s);
                    if (hasPin[r]) pinnedSlots.Add(s);
                    else
                    {
                        if (!unpinnedByRoot.TryGetValue(r, out var list)) unpinnedByRoot[r] = list = new List<int>();
                        list.Add(s);
                    }
                }
                if (unpinnedByRoot.Count == 0) break;

                int bestRoot = -1;
                float bestSq = SeamBridgeBind * SeamBridgeBind;
                foreach (var kv in unpinnedByRoot)
                {
                    var list = kv.Value;
                    float compSq = float.MaxValue;
                    for (int i = 0; i < list.Count; i++)
                    {
                        Vector3 pu = t.Rest[list[i]];
                        for (int j = 0; j < pinnedSlots.Count; j++)
                        {
                            float d2 = (pu - t.Rest[pinnedSlots[j]]).sqrMagnitude;
                            if (d2 < compSq) compSq = d2;
                        }
                    }
                    if (compSq <= bestSq) { bestSq = compSq; bestRoot = kv.Key; }
                }
                if (bestRoot < 0) break;

                float band = Mathf.Max(Mathf.Sqrt(bestSq) * 1.5f, 0.05f);
                float bandSq = band * band;
                var bridgeComp = unpinnedByRoot[bestRoot];
                int added = 0;
                for (int i = 0; i < bridgeComp.Count; i++)
                {
                    int u = bridgeComp[i];
                    Vector3 pu = t.Rest[u];
                    int nearest = -1;
                    float nearSq = bandSq;
                    for (int j = 0; j < pinnedSlots.Count; j++)
                    {
                        int v = pinnedSlots[j];
                        float d2 = (pu - t.Rest[v]).sqrMagnitude;
                        if (d2 <= nearSq) { nearSq = d2; nearest = v; }
                    }
                    if (nearest >= 0) { AddEdge(u, nearest); Union(u, nearest); added++; }
                }
                if (added == 0) break;
                hasPin[Find(bridgeComp[0])] = true;
            }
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
        /// The colliders fitted to the body's own vertices (those of <paramref name="body"/>), one per bone that dominates
        /// at least <paramref name="minVerts"/> of them. A tube (a limb: most of its vertices lie near the median distance
        /// from their principal axis) takes a capsule: the vertices' principal axis between its 8th and 92nd percentiles
        /// (the caps a radius beyond), that median as the radius. Any other bone takes a box (<see cref="FitBox"/>):
        /// lane B551, a chest, a pelvis or a head with no capsule behind the cloth let it sink into the back.
        /// Lane B620: with <paramref name="lines"/> (<see cref="BoneLines"/>), a tube's axis is the bone's own line where its
        /// skin says so (<see cref="AlongBone"/>).
        /// </summary>
        internal static Body FitBody(IReadOnlyList<Vector3> verts, BoneWeight[] weights, bool[] body, int boneCount, int minVerts = 24,
            (Vector3 From, Vector3 To)[]? lines = null)
        {
            if (weights.Length != verts.Count || boneCount <= 0) return new Body(Array.Empty<Capsule>(), Array.Empty<Box>());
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
            var boxes = new List<Box>();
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
                // lane B315: FloatSort gives the same order as List<float>.Sort() without a comparer a call
                FloatSort.Sort(proj); FloatSort.Sort(perp);
                float lo = proj[(int)(0.08f * (proj.Count - 1))], hi = proj[(int)(0.92f * (proj.Count - 1))];
                float r = perp[perp.Count / 2];
                if (!(r > 1e-3f) || !float.IsFinite(lo) || !float.IsFinite(hi)) continue;
                // a limb is a tube: most of its vertices lie near the median radius. Any other bone (a slab, a bone that
                // carries scattered parts) would make a capsule that swallows the cloth: lane B551 gives it a box fitted
                // to its vertices instead of nothing.
                if (perp[(int)(0.85f * (perp.Count - 1))] > 1.6f * r)
                {
                    var box = FitBox(b, c, xx, xy, xz, yy, yz, zz, verts, list, proj);
                    if (box.HasValue) boxes.Add(box.Value);
                    continue;
                }
                // Lane B534: the segment spans the vertices' 8th..92nd percentiles and the caps reach a radius past
                // them, over the joint: a thigh's and a shin's capsules meet at the knee (shortened by the radius, the
                // knee and the hip were bare and a skirt passed through the bent leg there)
                float uneven = perp[(int)(0.85f * (perp.Count - 1))] / r;
                if (lines != null && b < lines.Length && AlongBone(b, lines[b], c, axis, uneven, verts, list, perp) is { } along)
                {
                    result.Add(along);
                    continue;
                }
                float half = 0.5f * (hi - lo), mid = 0.5f * (hi + lo);
                result.Add(new Capsule(b, c + axis * (mid - half), c + axis * (mid + half), r));
            }
            return new Body(result.ToArray(), boxes.ToArray());
        }

        /// <summary>Lane B620: a skin's principal axis within this of its bone's line is the bone's line.</summary>
        internal const float BoneLineDegrees = 10f;
        /// <summary>Lane B620: a bone this many of its skin's radii long is a limb; a shorter one (a pelvis, a chest) has no line.</summary>
        internal const float LimbRadii = 2.5f;

        /// <summary>
        /// Lane B620 (owner report 1725_omeg00: Auron's coat tails through his calves): the capsule of a limb along its bone,
        /// from the joint to the next, or null to keep the one along the skin's principal axis. A bone that alone carries only
        /// a ring or two of a leg (the rest is shared with the knee, the hip and the twist bones) has skin wider than it is
        /// long, so the principal axis runs across the leg: the capsule lay crosswise (84 degrees off on HD Auron's thighs),
        /// stuck out at both sides and left the front and the back of the leg bare. It reaches from joint to joint, not only
        /// over its own skin: on that skin alone the lower half of a shin had none and the hem went in there. The bone's line
        /// is taken when the bone is a limb (<see cref="LimbRadii"/>), the skin goes round it (its centre within half a radius
        /// of the line) and lies more evenly about it than about its principal axis (<paramref name="uneven"/>).
        /// </summary>
        private static Capsule? AlongBone(int bone, (Vector3 From, Vector3 To) line, Vector3 c, Vector3 axis, float uneven,
            IReadOnlyList<Vector3> verts, List<int> list, List<float> perp)
        {
            Vector3 along = line.To - line.From;
            float length = along.magnitude;
            if (!(length > 1e-2f) || !float.IsFinite(length)) return null;
            along /= length;
            if (Mathf.Abs(Vector3.Dot(along, axis)) >= Mathf.Cos(BoneLineDegrees * Mathf.Deg2Rad)) return null;
            perp.Clear();
            foreach (int v in list)
            {
                Vector3 d = verts[v] - line.From;
                perp.Add((d - along * Vector3.Dot(d, along)).magnitude);
            }
            FloatSort.Sort(perp);
            float r = perp[perp.Count / 2], cover = perp[(int)(0.85f * (perp.Count - 1))];
            if (!(r > 1e-3f) || length < LimbRadii * r || cover >= uneven * r) return null;
            Vector3 off = c - line.From;
            if ((off - along * Vector3.Dot(off, along)).magnitude > 0.5f * r) return null;
            // the radius covers the skin (its 85th percentile), not half of it: the cloth between two slots is a chord, which
            // passes nearer the bone than the slots do. A surface modelled closer shrinks it (SurfaceRadii)
            return new Capsule(bone, line.From, line.To, cover);
        }

        /// <summary>
        /// Lane B620: each bone's line in bind space: from its joint to the farthest of the next joints down the skeleton that
        /// carry skin (a shin's ankle, not the twist bone halfway). A bone with none has a line of no length. Joints without
        /// skin (<paramref name="weights"/>) are looked through: the exporter leaves their bind pose at the identity, so
        /// "their place" is the model's origin (Auron's ankle has such a joint above the one his foot is skinned to).
        /// </summary>
        internal static (Vector3 From, Vector3 To)[] BoneLines(Transform[] bones, Matrix4x4[] bind, IReadOnlyList<BoneWeight> weights)
        {
            int n = Math.Min(bones.Length, bind.Length);
            var skinned = new bool[n];
            for (int v = 0; v < weights.Count; v++)
            {
                var w = weights[v];
                if (w.weight0 > 0f && (uint)w.boneIndex0 < (uint)n) skinned[w.boneIndex0] = true;
                if (w.weight1 > 0f && (uint)w.boneIndex1 < (uint)n) skinned[w.boneIndex1] = true;
                if (w.weight2 > 0f && (uint)w.boneIndex2 < (uint)n) skinned[w.boneIndex2] = true;
                if (w.weight3 > 0f && (uint)w.boneIndex3 < (uint)n) skinned[w.boneIndex3] = true;
            }
            var lines = new (Vector3 From, Vector3 To)[n];
            var index = new Dictionary<Transform, int>(n);
            for (int b = 0; b < n; b++)
            {
                Vector3 at = skinned[b] ? bind[b].inverse.MultiplyPoint3x4(Vector3.zero) : Vector3.zero;
                lines[b] = (at, at);
                if (skinned[b] && bones[b] != null && !index.ContainsKey(bones[b])) index[bones[b]] = b;
            }
            for (int b = 0; b < n; b++)
            {
                if (!skinned[b] || bones[b] == null) continue;
                for (var t = bones[b].parent; t != null; t = t.parent)
                {
                    if (!index.TryGetValue(t, out int p)) continue;
                    if ((lines[b].From - lines[p].From).sqrMagnitude > (lines[p].To - lines[p].From).sqrMagnitude) lines[p].To = lines[b].From;
                    break;
                }
            }
            return lines;
        }

        /// <summary>
        /// Lane B551: the box of a bone that is no tube: its body vertices along their three principal axes (Jacobi
        /// rotations on their covariance), each axis between its 2nd and 98th percentile. Null when an extent is
        /// degenerate (the vertices lie in a plane or on a line: nothing to keep the cloth off).
        /// </summary>
        private static Box? FitBox(int bone, Vector3 c, float xx, float xy, float xz, float yy, float yz, float zz,
            IReadOnlyList<Vector3> verts, List<int> list, List<float> proj)
        {
            // the covariance's eigen-decomposition by cyclic Jacobi rotations (a 3x3 symmetric matrix: a few sweeps)
            var a = new float[9] { xx, xy, xz, xy, yy, yz, xz, yz, zz };
            var eig = new float[9] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
            for (int sweep = 0; sweep < 16; sweep++)
            {
                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        float apq = a[p * 3 + q];
                        if (Mathf.Abs(apq) < 1e-12f) continue;
                        float theta = (a[q * 3 + q] - a[p * 3 + p]) / (2f * apq);
                        float t = (theta >= 0 ? 1f : -1f) / (Mathf.Abs(theta) + Mathf.Sqrt(theta * theta + 1f));
                        float cs = 1f / Mathf.Sqrt(t * t + 1f), sn = t * cs;
                        for (int k = 0; k < 3; k++)
                        {
                            float akp = a[k * 3 + p], akq = a[k * 3 + q];
                            a[k * 3 + p] = cs * akp - sn * akq;
                            a[k * 3 + q] = sn * akp + cs * akq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            float apk = a[p * 3 + k], aqk = a[q * 3 + k];
                            a[p * 3 + k] = cs * apk - sn * aqk;
                            a[q * 3 + k] = sn * apk + cs * aqk;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            float vkp = eig[k * 3 + p], vkq = eig[k * 3 + q];
                            eig[k * 3 + p] = cs * vkp - sn * vkq;
                            eig[k * 3 + q] = sn * vkp + cs * vkq;
                        }
                    }
            }
            // the axes, widest spread first (a box has no first axis: the order only makes the three the same for every fit)
            int i0 = 0, i1 = 1, i2 = 2;
            if (a[i1 * 3 + i1] > a[i0 * 3 + i0]) (i0, i1) = (i1, i0);
            if (a[i2 * 3 + i2] > a[i1 * 3 + i1]) (i1, i2) = (i2, i1);
            if (a[i1 * 3 + i1] > a[i0 * 3 + i0]) (i0, i1) = (i1, i0);
            Vector3 center = c;
            Vector3 half = Vector3.zero, u = Vector3.right, v = Vector3.up, w = Vector3.forward;
            for (int k = 0; k < 3; k++)
            {
                int axisIndex = k == 0 ? i0 : k == 1 ? i1 : i2;
                Vector3 axis = new Vector3(eig[axisIndex], eig[3 + axisIndex], eig[6 + axisIndex]).normalized;
                if (axis.sqrMagnitude < 0.5f) return null;
                proj.Clear();
                foreach (int i in list) proj.Add(Vector3.Dot(verts[i] - c, axis));
                FloatSort.Sort(proj);
                float lo = proj[(int)(0.02f * (proj.Count - 1))], hi = proj[(int)(0.98f * (proj.Count - 1))];
                float h = 0.5f * (hi - lo);
                if (!(h > 1e-3f) || !float.IsFinite(h)) return null;
                center += axis * (0.5f * (hi + lo));
                if (k == 0) { u = axis; half.x = h; }
                else if (k == 1) { v = axis; half.y = h; }
                else { w = axis; half.z = h; }
            }
            return new Box(bone, center, u, v, w, half);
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
            /// <summary>Lane B551: the boxes of the bones that are no tube (a chest, a pelvis, a head).</summary>
            public Box[] Boxes = Array.Empty<Box>();
            /// <summary>Lane B551: whether the surface was built with <see cref="BoxesEnabled"/> (a change rebuilds it).</summary>
            public bool BoxesOn = true;
            /// <summary>Per box, the centre and half extents this surface collides with (shrunk to clear its free slots' bind pose; zero: none).</summary>
            public Vector3[] BoxCenter = Array.Empty<Vector3>(), BoxHalf = Array.Empty<Vector3>();
            /// <summary>Lane B208: per-surface simulation parameters from the game's PS2 <c>.chr</c> strand (or <see cref="ClothParams.Default"/>).</summary>
            public ClothParams Params = ClothParams.Default;
            /// <summary>
            /// Lane B243: the surface's simulation state in the job's memory (null: none). The step that finds none
            /// takes it (<see cref="ClothFallbackJob.Acquire"/>); from then on the job keeps the places, velocities and
            /// skin there, and the arrays above are a copy brought up to date for whoever asks
            /// (<c>ClothFallbackJob.ReadState</c>). A surface without it starts again. Given back when the surface
            /// stops, on a room change, on quit and when the cloth view is disposed.
            /// </summary>
            internal ClothFallbackJob.Memory? Mem;
            public Vector3[] X = Array.Empty<Vector3>(), V = Array.Empty<Vector3>(), P = Array.Empty<Vector3>();
            public Vector3[] Skin = Array.Empty<Vector3>(), SkinPrev = Array.Empty<Vector3>();
            public Matrix4x4[] SkinM = Array.Empty<Matrix4x4>();
            public int[] SkinBones = Array.Empty<int>();
            /// <summary>Lane B241: the bones of the renderer as read this frame, shared with its other cloth surfaces (null: none, as a rigid surface or a state built without <see cref="Prepare"/>).</summary>
            public BoneFrame? Frame;
            public Vector3[] CapA = Array.Empty<Vector3>(), CapB = Array.Empty<Vector3>();
            public float[] CapR = Array.Empty<float>();
            public int CapCount;
            /// <summary>Lane B551: the boxes this frame, in world space (centre, unit axes, half extents).</summary>
            public Vector3[] BoxC = Array.Empty<Vector3>(), BoxU = Array.Empty<Vector3>(), BoxV = Array.Empty<Vector3>(),
                BoxW = Array.Empty<Vector3>(), BoxH = Array.Empty<Vector3>();
            public int BoxCount;
            public float Scale = 1f;
            public bool Running, Broken, HasSkinPrev;
            /// <summary>Skipped last update: off screen (ClothView); the next stepped frame starts again.</summary>
            public bool OffScreen;
            public int LastFrame = int.MinValue;
            /// <summary>
            /// Lane B241: steps at half rate (a far character: <see cref="FarStep"/>). <see cref="FarClock"/> is the game time
            /// held since its last far step ended; a held frame draws the cloth that far and this frame's own time ahead of it.
            /// </summary>
            public bool Far;
            /// <summary>Lane B241: the game time held since its last far step ended.</summary>
            public float FarClock;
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
                if (st != null) { st.Running = false; st.OffScreen = false; ClothFallbackJob.Release(st); }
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
                // lane B243: the game's cloth drives the surface from here: its state is the blend's offsets, not the job's
                ClothFallbackJob.Release(st);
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
            ClothFallbackJob.Release(item.Fallback);   // lane B243: it starts again when it comes back
        }

        // ---- the Unity side: topology from the renderer's mesh, skin from its bones ---------------------------------

        private static readonly Dictionary<(Mesh Mesh, int Submesh, int Uv, int First, int Count), Topology?> Topologies = new();
        private static readonly Dictionary<(Mesh Mesh, ulong ClothMask, bool Parts), Body> Bodies = new();
        private static readonly Dictionary<string, Dictionary<(int Model, int Strand), ClothParams>> ModelParams = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<Vector3> VertScratch = new();
        private static readonly List<Vector2> UvScratch = new();
        private static readonly List<Color> ColourScratch = new();
        private static readonly List<int> TriScratch = new();
        private static readonly HashSet<Mesh> WarnedUnreadable = new();

        /// <summary>
        /// Lane B208: resolves the game's per-strand cloth parameters for <paramref name="modelName"/> at
        /// (<paramref name="ps2Model"/>, <paramref name="ps2Piece"/> % 100), cached once per model name.
        /// </summary>
        internal static ClothParams ResolveParams(Interop.FfxGame? game, string? modelName, int ps2Model, int ps2Piece)
        {
            if (game == null || string.IsNullOrEmpty(modelName)) return ClothParams.Default;
            if (!ModelParams.TryGetValue(modelName!, out var byStrand))
            {
                byStrand = new Dictionary<(int, int), ClothParams>();
                var list = game.ClassicClothParams(modelName!);
                for (int i = 0; i < list.Length; i++)
                    byStrand[(list[i].model, list[i].strand)] = ClothParams.FromStrand(list[i]);
                ModelParams[modelName!] = byStrand;
            }
            int strand = ps2Piece >= 0 ? ps2Piece % 100 : ps2Piece;
            return byStrand.TryGetValue((ps2Model, strand), out var p) ? p : ClothParams.Default;
        }

        /// <summary>The mesh a cloth surface's renderer shows (lane B242: the cloth list asks it of a surface the C# cloth keeps driving).</summary>
        internal static Mesh? MeshOf(Renderer renderer)
        {
            var smr = renderer as SkinnedMeshRenderer;
            return smr != null ? smr.sharedMesh : renderer.TryGetComponent<MeshFilter>(out var mf) ? mf.sharedMesh : null;
        }

        /// <summary>
        /// The state that drives <paramref name="item"/> this frame, built or rebuilt when the renderer's mesh changed;
        /// null when the surface cannot be driven (no readable mesh, or no free slot).
        /// </summary>
        internal static State? Prepare(
            ClothView.Binding item,
            List<ClothView.Binding> modelCloth,
            Interop.FfxGame? game = null,
            string? paramModel = null,
            int paramPs2Model = -1,
            int paramPs2Piece = -1,
            IReadOnlyList<ClassicLibrary.Part>? parts = null)
        {
            var renderer = item.Renderer;
            if (renderer == null) return null;
            var smr = renderer as SkinnedMeshRenderer;
            Mesh? mesh = MeshOf(renderer);
            var st = item.Fallback ??= new State();
            if (mesh == null) return null;
            if (ReferenceEquals(st.Source, mesh) && st.Topo != null && !st.Broken && st.BoxesOn == BoxesEnabled)
            {
                if (game != null && !string.IsNullOrEmpty(paramModel))
                    st.Params = ResolveParams(game, paramModel, paramPs2Model >= 0 ? paramPs2Model : item.Surface.Model, paramPs2Piece >= 0 ? paramPs2Piece : item.Surface.Piece);
                return st;
            }
            if (ReferenceEquals(st.Source, mesh) && st.Broken) return null;
            st.Source = mesh;
            st.Running = false;
            st.Broken = true;
            st.Topo = null;
            ClothFallbackJob.Release(st);   // lane B243: built for another mesh: it takes new memory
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
            st.Params = ResolveParams(game, paramModel, paramPs2Model >= 0 ? paramPs2Model : item.Surface.Model, paramPs2Piece >= 0 ? paramPs2Piece : item.Surface.Piece);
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
            var body = st.Bones != null ? BodyOf(mesh, smr!, modelCloth, parts) : new Body(Array.Empty<Capsule>(), Array.Empty<Box>());
            st.Capsules = body.Capsules;
            st.BoxesOn = BoxesEnabled;
            st.Boxes = BoxesEnabled ? body.Boxes : Array.Empty<Box>();
            st.Frame = SharedFrame(st, renderer, modelCloth);
            Allocate(st);
            st.Broken = false;
            return st;
        }

        internal static void Prune()
        {
            var dead = new List<(Mesh, int, int, int, int)>();
            foreach (var k in Topologies.Keys) if (k.Mesh == null) dead.Add(k);
            foreach (var k in dead) Topologies.Remove(k);
            var deadB = new List<(Mesh, ulong, bool)>();
            foreach (var k in Bodies.Keys) if (k.Mesh == null) deadB.Add(k);
            foreach (var k in deadB) Bodies.Remove(k);
            var deadW = new List<Mesh>();
            foreach (var m in WarnedUnreadable) if (m == null) deadW.Add(m);
            foreach (var m in deadW) WarnedUnreadable.Remove(m);
        }

        /// <summary>
        /// Lane B551: the box colliders of the bones that are no tube. On in the game; the self-test turns them off for a
        /// picture of the cloth as it was before them (a surface is rebuilt when this changes).
        /// </summary>
        internal static bool BoxesEnabled = true;

        internal static (int Topologies, int Bodies, int Warned) CacheCounts() =>
            (Topologies.Count, Bodies.Count, WarnedUnreadable.Count);

        internal static void ClearCaches()
        {
            Topologies.Clear();
            Bodies.Clear();
            ModelParams.Clear();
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

        /// <summary>
        /// The body colliders of a cloth renderer, in its bind space: fitted to its own mesh's submeshes that are not
        /// cloth and (lane B534) to the model's other skinned parts on the same bones. The party models keep every
        /// cloth piece in a renderer of its own (the body is another part), so without them the skirt, the sleeves and
        /// the coats had no body to stay out of, and a boot walked through the skirt. Lane B551: a bone that is no tube
        /// takes a box, so that cloth modelled against a chest has something behind it.
        /// </summary>
        private static Body BodyOf(Mesh mesh, SkinnedMeshRenderer renderer, List<ClothView.Binding> modelCloth,
            IReadOnlyList<ClassicLibrary.Part>? parts)
        {
            ulong mask = ClothMask(renderer, modelCloth);
            bool withParts = parts != null && parts.Count > 1;
            if (Bodies.TryGetValue((mesh, mask, withParts), out var fitted)) return fitted;
            var verts = new List<Vector3>();
            mesh.GetVertices(verts);
            var weights = new List<BoneWeight>(mesh.boneWeights);
            if (weights.Count != verts.Count) weights.Clear();
            var body = new List<bool>(new bool[verts.Count]);
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                if (sm < 64 && (mask & (1UL << sm)) != 0) continue;
                TriScratch.Clear();
                mesh.GetTriangles(TriScratch, sm);
                foreach (int v in TriScratch) if (v < body.Count) body[v] = true;
            }
            if (withParts && weights.Count == verts.Count)
                AddOtherParts(renderer, mesh.bindposes, parts!, modelCloth, verts, weights, body);
            fitted = weights.Count == verts.Count
                ? FitBody(verts, weights.ToArray(), body.ToArray(), mesh.bindposeCount, lines: BoneLines(renderer.bones, mesh.bindposes, weights))
                : new Body(Array.Empty<Capsule>(), Array.Empty<Box>());
            Bodies[(mesh, mask, withParts)] = fitted;
            return fitted;
        }

        private static ulong ClothMask(Renderer renderer, List<ClothView.Binding> modelCloth)
        {
            ulong mask = 0;
            foreach (var b in modelCloth)
                if (b.Renderer == renderer && b.Submesh >= 0 && b.Submesh < 64) mask |= 1UL << b.Submesh;
            return mask;
        }

        /// <summary>
        /// Lane B534: appends the vertices of the model's other skinned parts that are not cloth, moved into
        /// <paramref name="renderer"/>'s bind space and weighted on its bone indices (a bone it does not have drops out).
        /// A vertex goes over by its main bone: <c>bind⁻¹(cloth) × bind(part)</c>, the identity when the parts share
        /// bind poses (as the party models' do).
        /// </summary>
        private static void AddOtherParts(SkinnedMeshRenderer renderer, Matrix4x4[] bind, IReadOnlyList<ClassicLibrary.Part> parts,
            List<ClothView.Binding> modelCloth, List<Vector3> verts, List<BoneWeight> weights, List<bool> body)
        {
            var bones = renderer.bones;
            if (bones.Length == 0 || bind.Length != bones.Length) return;
            var index = new Dictionary<Transform, int>(bones.Length);
            for (int b = 0; b < bones.Length; b++) if (bones[b] != null && !index.ContainsKey(bones[b])) index[bones[b]] = b;
            var partVerts = new List<Vector3>();
            foreach (var part in parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer other || other == renderer) continue;
                var m = other.sharedMesh;
                if (m == null || !m.isReadable || m.vertexCount == 0) continue;
                var obones = other.bones;
                var obind = m.bindposes;
                if (obones.Length == 0 || obind.Length != obones.Length) continue;
                // each of the part's bones on the cloth renderer's (-1: none) and the move between their bind spaces
                var map = new int[obones.Length];
                var move = new Matrix4x4[obones.Length];
                bool any = false;
                for (int b = 0; b < obones.Length; b++)
                {
                    map[b] = obones[b] != null && index.TryGetValue(obones[b], out int to) ? to : -1;
                    if (map[b] < 0) continue;
                    any = true;
                    move[b] = bind[map[b]].inverse * obind[b];
                }
                if (!any) continue;
                var ow = m.boneWeights;
                partVerts.Clear();
                m.GetVertices(partVerts);
                if (ow.Length != partVerts.Count) continue;
                var keep = new bool[partVerts.Count];
                ulong clothMask = ClothMask(other, modelCloth);
                var clothFlags = part.ClothSubmeshes;
                for (int sm = 0; sm < m.subMeshCount; sm++)
                {
                    if (sm < 64 && (clothMask & (1UL << sm)) != 0) continue;
                    if (clothFlags != null && sm < clothFlags.Length && clothFlags[sm]) continue;
                    TriScratch.Clear();
                    m.GetTriangles(TriScratch, sm);
                    foreach (int v in TriScratch) if (v < keep.Length) keep[v] = true;
                }
                for (int v = 0; v < partVerts.Count; v++)
                {
                    if (!keep[v]) continue;
                    var w = ow[v];
                    int main = w.boneIndex0;
                    float most = w.weight0;
                    if (w.weight1 > most) { most = w.weight1; main = w.boneIndex1; }
                    if (w.weight2 > most) { most = w.weight2; main = w.boneIndex2; }
                    if (w.weight3 > most) { main = w.boneIndex3; }
                    if ((uint)main >= (uint)map.Length || map[main] < 0) continue;
                    verts.Add(move[main].MultiplyPoint3x4(partVerts[v]));
                    weights.Add(new BoneWeight
                    {
                        boneIndex0 = Remap(map, w.boneIndex0), weight0 = Remap(map, w.boneIndex0) >= 0 ? w.weight0 : 0f,
                        boneIndex1 = Remap(map, w.boneIndex1), weight1 = Remap(map, w.boneIndex1) >= 0 ? w.weight1 : 0f,
                        boneIndex2 = Remap(map, w.boneIndex2), weight2 = Remap(map, w.boneIndex2) >= 0 ? w.weight2 : 0f,
                        boneIndex3 = Remap(map, w.boneIndex3), weight3 = Remap(map, w.boneIndex3) >= 0 ? w.weight3 : 0f,
                    });
                    body.Add(true);
                }
            }
        }

        private static int Remap(int[] map, int bone) => (uint)bone < (uint)map.Length ? map[bone] : -1;

        internal static void Allocate(State st)
        {
            var t = st.Topo!;
            int n = t.Count;
            st.X = new Vector3[n]; st.V = new Vector3[n]; st.P = new Vector3[n];
            st.Skin = new Vector3[n]; st.SkinPrev = new Vector3[n]; st.Offset = new Vector3[n];
            st.HasSkinPrev = false;
            st.Far = false;
            st.FarClock = 0f;
            // the bones the slots and the capsules ride on
            var used = new HashSet<int>(t.Bones);
            foreach (var c in st.Capsules) used.Add(c.Bone);
            foreach (var b in st.Boxes) used.Add(b.Bone);
            st.SkinBones = new int[used.Count];
            used.CopyTo(st.SkinBones);
            Array.Sort(st.SkinBones);
            st.SkinM = new Matrix4x4[st.Bones != null ? st.Bones.Length : 0];
            if (st.Bones != null) FrameOf(st);   // lane B243: its bones' frame, for the job's pack (a shared one replaces it)
            st.CapA = new Vector3[st.Capsules.Length];
            st.CapB = new Vector3[st.Capsules.Length];
            st.CapR = new float[st.Capsules.Length];
            st.CapsuleRadius = SurfaceRadii(t, st.Capsules);
            st.BoxC = new Vector3[st.Boxes.Length];
            st.BoxU = new Vector3[st.Boxes.Length];
            st.BoxV = new Vector3[st.Boxes.Length];
            st.BoxW = new Vector3[st.Boxes.Length];
            st.BoxH = new Vector3[st.Boxes.Length];
            (st.BoxCenter, st.BoxHalf) = SurfaceBoxes(t, st.Boxes);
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
        /// Lane B551: each box's centre and half extents for this surface. The box a free slot collides with is its
        /// faces plus the collision margin; a free slot of the bind pose that lies inside it leaves through the face it
        /// is nearest to (in half extents, as the collision pushes it out through its nearest face): that face comes in
        /// to 0.95 of the slot's distance from the centre less the margin, so no slot of the bind pose is inside the
        /// box it collides with (a hood modelled against the back is not pushed off it, as a sleeve against its forearm
        /// is not). Only that face moves: the far side of the body keeps its collider. The first pass sees every slot
        /// inside the fitted box; a slot can still be inside the shrunk box through another face afterwards, so later
        /// passes look at that box until none is. The box is dropped (zero half extents) when a face would cross the
        /// centre or a half extent shrink below a fifth.
        /// </summary>
        internal static (Vector3[] Centers, Vector3[] Halves) SurfaceBoxes(Topology t, Box[] boxes)
        {
            var centers = new Vector3[boxes.Length];
            var halves = new Vector3[boxes.Length];
            float margin = CollisionMargin;
            for (int c = 0; c < boxes.Length; c++)
            {
                var box = boxes[c];
                Vector3 lo = -box.Half, hi = box.Half;
                bool drop = false;
                // each pass that moves a face leaves fewer slots inside; eight passes settle any part (the census over
                // every party model finds none left inside)
                for (int pass = 0; pass < 8 && !drop; pass++)
                {
                    bool moved = false;
                    // the first pass sees every slot inside the fitted box (so a slot another slot's face already
                    // cleared still gets its own); a later pass only the slots still inside the box as shrunk
                    Vector3 tlo = pass == 0 ? -box.Half : lo, thi = pass == 0 ? box.Half : hi;
                    for (int i = 0; i < t.Count; i++)
                    {
                        if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                        Vector3 d = t.Rest[i] - box.Center;
                        float x = Vector3.Dot(d, box.U), y = Vector3.Dot(d, box.V), z = Vector3.Dot(d, box.W);
                        // outside the box it collides with: nothing to clear
                        if (x <= tlo.x - margin || x >= thi.x + margin || y <= tlo.y - margin || y >= thi.y + margin || z <= tlo.z - margin || z >= thi.z + margin) continue;
                        // it leaves through the face it is nearest to
                        float rx = Mathf.Abs(x) / box.Half.x, ry = Mathf.Abs(y) / box.Half.y, rz = Mathf.Abs(z) / box.Half.z;
                        if (rx >= ry && rx >= rz)
                        {
                            float f = 0.95f * Mathf.Abs(x) - margin;
                            if (f <= 0f) drop = true;
                            else if (x >= 0f) { if (f < hi.x) { hi.x = f; moved = true; } }
                            else if (-f > lo.x) { lo.x = -f; moved = true; }
                        }
                        else if (ry >= rz)
                        {
                            float f = 0.95f * Mathf.Abs(y) - margin;
                            if (f <= 0f) drop = true;
                            else if (y >= 0f) { if (f < hi.y) { hi.y = f; moved = true; } }
                            else if (-f > lo.y) { lo.y = -f; moved = true; }
                        }
                        else
                        {
                            float f = 0.95f * Mathf.Abs(z) - margin;
                            if (f <= 0f) drop = true;
                            else if (z >= 0f) { if (f < hi.z) { hi.z = f; moved = true; } }
                            else if (-f > lo.z) { lo.z = -f; moved = true; }
                        }
                        if (drop) break;
                    }
                    if (!moved) break;
                }
                Vector3 h = 0.5f * (hi - lo);
                bool keep = !drop && h.x >= 0.2f * box.Half.x && h.y >= 0.2f * box.Half.y && h.z >= 0.2f * box.Half.z;
                centers[c] = keep ? box.Center + box.U * (0.5f * (hi.x + lo.x)) + box.V * (0.5f * (hi.y + lo.y)) + box.W * (0.5f * (hi.z + lo.z)) : Vector3.zero;
                halves[c] = keep ? h : Vector3.zero;
            }
            return (centers, halves);
        }

        /// <summary>Lane B551: places this surface's boxes where the bones as drawn this frame put them.</summary>
        private static void PlaceBoxes(State st)
        {
            st.BoxCount = 0;
            for (int c = 0; c < st.Boxes.Length; c++)
            {
                if (st.BoxHalf[c].x <= 0f) continue;
                var m = st.SkinM[st.Boxes[c].Bone];
                int n = st.BoxCount++;
                st.BoxC[n] = m.MultiplyPoint3x4(st.BoxCenter[c]);
                st.BoxU[n] = m.MultiplyVector(st.Boxes[c].U).normalized;
                st.BoxV[n] = m.MultiplyVector(st.Boxes[c].V).normalized;
                st.BoxW[n] = m.MultiplyVector(st.Boxes[c].W).normalized;
                st.BoxH[n] = st.BoxHalf[c] * st.Scale;
            }
        }

        /// <summary>
        /// Lane B241: the bones of one renderer as drawn this frame, shared by every cloth surface the renderer drives.
        /// The first surface to ask for a bone reads it (<c>localToWorldMatrix</c> × its bind pose) into <see cref="M"/>;
        /// the others take the matrix. <see cref="CapA"/>/<see cref="CapB"/> are the capsules' ends likewise (all the
        /// renderer's cloth surfaces fit the same capsules). A stamp per entry says which pose pass filled it.
        /// </summary>
        internal sealed class BoneFrame
        {
            public Transform[] Bones = Array.Empty<Transform>();
            public Matrix4x4[] Bindposes = Array.Empty<Matrix4x4>();
            public Matrix4x4[] M = Array.Empty<Matrix4x4>();
            public Vector3[] CapA = Array.Empty<Vector3>(), CapB = Array.Empty<Vector3>();
            public int[] Stamp = Array.Empty<int>(), CapStamp = Array.Empty<int>();
            /// <summary>
            /// Lane B243: the pose pass whose skin matrices the job's <see cref="ClothFallbackJob"/> copied into its own
            /// memory (<see cref="ClothFallbackJob.Pack"/>), and where they went (<see cref="ClothFallbackJob.Memory"/>:
            /// once a renderer a frame). A frame copied in this pass is not copied again for its renderer's next surface.
            /// </summary>
            internal int Serial, Place;
        }

        /// <summary>
        /// Lane B243: the frame of a surface driven by bones that has none of its own yet (one made by hand for a test):
        /// made here, sized for its bones, and kept (<see cref="State.Frame"/>).
        /// </summary>
        internal static BoneFrame FrameOf(State st)
        {
            var frame = st.Frame ??= new BoneFrame { Bones = st.Bones ?? Array.Empty<Transform>(), Bindposes = st.Bindposes ?? Array.Empty<Matrix4x4>() };
            int bones = frame.Bones.Length;
            if (frame.M.Length < bones) { Array.Resize(ref frame.M, bones); Array.Resize(ref frame.Stamp, bones); }
            return frame;
        }

        /// <summary>Number of the last pose pass (<see cref="Pose"/>): a frame entry filled in another pass is stale.</summary>
        private static int _poseSerial;
        /// <summary>
        /// Lane B243: the number of the next pose pass. The job's (<see cref="ClothFallbackJob.Pack"/>) and the managed
        /// twin's (<see cref="Pose"/>) share the count, so a bone read in one pass is never taken for another's.
        /// </summary>
        internal static int NextPoseSerial() => ++_poseSerial;
        /// <summary>For the checks: skin matrices read from a bone since the last reset (a shared read counts once).</summary>
        internal static int BoneReads;

        /// <summary>
        /// Lane B243: reads <paramref name="st"/>'s bones as drawn this frame into its frame (<see cref="BoneFrame.M"/>): a
        /// bone this pass (numbered <paramref name="serial"/>) has not read yet is read here, for every surface of the
        /// renderer; the others take the matrix. The managed pose (<see cref="Pose"/>) does the same; the job's pack
        /// calls this and copies each frame's matrices once (<see cref="ClothFallbackJob.Pack"/>).
        /// </summary>
        internal static void ReadBones(State st, int serial)
        {
            var frame = FrameOf(st);
            var bones = frame.Bones;
            foreach (int b in st.SkinBones)
            {
                if ((uint)b >= (uint)bones.Length) continue;
                if (frame.Stamp[b] != serial)
                {
                    var bone = bones[b];
                    frame.M[b] = bone != null ? bone.localToWorldMatrix * frame.Bindposes[b] : Matrix4x4.identity;
                    frame.Stamp[b] = serial;
                    BoneReads++;
                }
            }
        }

        /// <summary>
        /// The frame the surfaces of <paramref name="renderer"/> share: another binding's, when it has one over the same
        /// skeleton (<see cref="SameSkeleton"/>; review B241: a surface whose bones or bind poses are not a frame's, after
        /// the renderer's mesh was swapped in place or its bones changed, takes a frame of its own, so a shared matrix is
        /// always the one the surface would have read itself); else a new one sized for this surface's bones and capsules.
        /// Null for a rigid surface.
        /// </summary>
        internal static BoneFrame? SharedFrame(State st, Renderer renderer, List<ClothView.Binding> modelCloth)
        {
            if (st.Bones == null || st.Bindposes == null) return null;
            BoneFrame? frame = null;
            foreach (var other in modelCloth)
                if (other.Fallback is { Frame: { } f } && other.Renderer == renderer && SameSkeleton(f, st)) { frame = f; break; }
            if (frame == null) frame = new BoneFrame { Bones = st.Bones, Bindposes = st.Bindposes };
            int bones = frame.Bones.Length, caps = Math.Max(frame.CapStamp.Length, st.Capsules.Length);
            if (frame.M.Length < bones) { Array.Resize(ref frame.M, bones); Array.Resize(ref frame.Stamp, bones); }
            if (frame.CapStamp.Length < caps)
            {
                Array.Resize(ref frame.CapA, caps); Array.Resize(ref frame.CapB, caps); Array.Resize(ref frame.CapStamp, caps);
            }
            return frame;
        }

        /// <summary>
        /// True when the frame is this surface's skeleton: the same bones in the same order, and the same bind poses (a
        /// renderer's, as read twice; the bind poses of another mesh on it, swapped in place, are not).
        /// </summary>
        private static bool SameSkeleton(BoneFrame frame, State st)
        {
            var bones = st.Bones!;
            var bind = st.Bindposes!;
            if (frame.Bones.Length != bones.Length || frame.Bindposes.Length != bind.Length) return false;
            for (int i = 0; i < bones.Length; i++)
                if (frame.Bones[i] != bones[i] || !frame.Bindposes[i].Equals(bind[i])) return false;
            return true;
        }

        /// <summary>
        /// The Burst step's half of <see cref="SkinNow"/> for one surface: the skin matrices, scale and capsules of this
        /// frame, without skinning the slots (the job does). False when the surface has no usable skin.
        /// </summary>
        internal static bool PoseNow(State st)
        {
            Pose(st, ++_poseSerial);
            return HasScale(st);
        }

        /// <summary>
        /// Lane B241: <see cref="PoseNow"/> for every surface of <paramref name="batch"/> with one read of each renderer's
        /// bones (<see cref="BoneFrame"/>): in one pass a bone is read for the first surface that uses it and shared with
        /// the rest. A surface without a usable scale is left for the caller to skip (<see cref="HasScale"/>).
        /// </summary>
        internal static void PoseShared(List<State> batch)
        {
            int serial = ++_poseSerial;
            for (int k = 0; k < batch.Count; k++) Pose(batch[k], serial);
        }

        /// <summary>True when <see cref="Pose"/> found a usable scale for the surface (it can be stepped).</summary>
        internal static bool HasScale(State st) => st.Scale > 1e-6f && float.IsFinite(st.Scale);

        private static void Pose(State st, int serial)
        {
            var t = st.Topo!;
            if (st.Bones != null && st.Bindposes != null)
            {
                var frame = st.Frame;
                if (frame != null)
                {
                    ReadBones(st, serial);
                    foreach (int b in st.SkinBones)
                    {
                        if ((uint)b >= (uint)frame.Bones.Length) continue;
                        st.SkinM[b] = frame.M[b];
                    }
                }
                else SkinMatrices(st);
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
                // the capsules' ends: once a renderer a pass, as the bones
                var caps = st.Capsules;
                st.CapCount = 0;
                for (int c = 0; c < caps.Length; c++)
                {
                    if (st.CapsuleRadius[c] <= 0f) continue;
                    Vector3 a, b;
                    if (frame != null && c < frame.CapStamp.Length)
                    {
                        if (frame.CapStamp[c] != serial)
                        {
                            var m = frame.M[caps[c].Bone];
                            frame.CapA[c] = m.MultiplyPoint3x4(caps[c].A);
                            frame.CapB[c] = m.MultiplyPoint3x4(caps[c].B);
                            frame.CapStamp[c] = serial;
                        }
                        a = frame.CapA[c]; b = frame.CapB[c];
                    }
                    else
                    {
                        var m = st.SkinM[caps[c].Bone];
                        a = m.MultiplyPoint3x4(caps[c].A);
                        b = m.MultiplyPoint3x4(caps[c].B);
                    }
                    st.CapA[st.CapCount] = a;
                    st.CapB[st.CapCount] = b;
                    st.CapR[st.CapCount] = st.CapsuleRadius[c] * st.Scale;
                    st.CapCount++;
                }
                PlaceBoxes(st);
            }
            else if (st.Rigid != null)
            {
                var m = st.Rigid.localToWorldMatrix;
                if (st.SkinM.Length < 1) st.SkinM = new Matrix4x4[1];
                st.SkinM[0] = m;
                st.Scale = new Vector3(m.m00, m.m10, m.m20).magnitude;
                st.CapCount = 0;
                st.BoxCount = 0;
            }
            else
            {
                st.Scale = 0f;
                st.CapCount = 0;
                st.BoxCount = 0;
            }
        }

        private static void SkinMatrices(State st)
        {
            foreach (int b in st.SkinBones)
            {
                if ((uint)b >= (uint)st.Bones!.Length) continue;
                var bone = st.Bones[b];
                st.SkinM[b] = bone != null ? bone.localToWorldMatrix * st.Bindposes![b] : Matrix4x4.identity;
                BoneReads++;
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
                PlaceBoxes(st);
            }
            else if (st.Rigid != null)
            {
                var m = st.Rigid.localToWorldMatrix;
                for (int i = 0; i < t.Count; i++) if (t.Rep[i] >= 0) st.Skin[i] = m.MultiplyPoint3x4(t.Rest[i]);
                st.Scale = new Vector3(m.m00, m.m10, m.m20).magnitude;
                st.CapCount = 0;
                st.BoxCount = 0;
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
        internal static void Advance(State st, float dt, bool snap, uint update = 0, uint gameGap = 3, int room = 0)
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
                Start(st, update, gameGap, room);
                st.Snapped = true;
            }
            else if (dt > 0f)
            {
                Integrate(st, StepSeconds(dt), false);
                if (!AllFinite(st)) { Start(st, update, 0, room); st.Snapped = true; }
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
        /// After <see cref="ClothFallbackJob.Run"/> skinned and stepped (or Burst-settled on start/cut/warp/non-finite)
        /// the surface: records state flags and copies the job's diagnostics. No managed settle runs here (lane B208).
        /// </summary>
        internal static void AfterJob(State st, ClothFallbackJob.Result r, bool start, uint update, bool fresh = false, int room = 0)
        {
            var t = st.Topo!;
            bool started = start || (r.Status & ClothFallbackJob.Started) != 0;
            st.Snapped = started;
            if (started) st.StartedFromGame = (r.Status & ClothFallbackJob.StartedFromGame) != 0;
            st.Running = true;
            st.HasSkinPrev = true;
            // lane B243: a surface the job keeps steps keeps its skin in the job's memory (it was made the state's there);
            // the managed twin's is copied here
            if (st.Mem != null)
            {
                if (r.Scale > 0f) st.Scale = r.Scale;
            }
            else Array.Copy(st.Skin, st.SkinPrev, t.Count);
            st.MaxStretch = r.MaxStretch;
            st.MaxSpeed = r.MaxSpeed;
            st.MaxSlip = started ? 0f : r.MaxSlip;
            st.Edges = r.Edges;
            st.Stretched = r.Stretched;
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
            if (!fromGame) OwnSide(st);
            int steps = fromGame ? 4 : SettleSteps;
            for (int s = 0; s < steps; s++) Integrate(st, 1f / 30f, true);
            // remove residual per-step gravity sag on the initial drawn frame while respecting capsules
            for (int i = 0; i < t.Count; i++) st.P[i] = t.Rep[i] >= 0 && t.Pinned[i] ? st.Skin[i] : st.X[i];
            for (int it = 0; it < 4; it++) { Collide(st); Edges(st); Tether(st, 1f); }
            // review B534: the first frame after a cut, a warp, a load or a room change is drawn from this
            if (BodyLast) Collide(st);
            for (int i = 0; i < t.Count; i++) { if (t.Rep[i] >= 0) st.X[i] = st.P[i]; st.V[i] = Vector3.zero; }
            if (!AllFinite(st)) { for (int i = 0; i < t.Count; i++) { st.X[i] = st.Skin[i]; st.V[i] = Vector3.zero; } }
        }

        /// <summary>
        /// Lane B620: a start (a load, a cut, a warp) in mid-stride begins from the skin, and the skin of a coat hung from the
        /// thigh goes through the bent shin. Out through the nearest face, as <see cref="Collide"/> pushes, some slots came out
        /// in front of the leg and their neighbours behind it, and the tail stayed hooked round it for the rest of the walk. So
        /// before the settle a free slot inside a limb leaves it on the side it is modelled on: its direction from the limb's
        /// line in the bind pose, turned with the bone. The job's twin does the same.
        /// </summary>
        private static void OwnSide(State st)
        {
            var t = st.Topo!;
            float margin = CollisionMargin * st.Scale;
            int placed = 0;
            for (int c = 0; c < st.Capsules.Length && placed < st.CapCount; c++)
            {
                if (st.CapsuleRadius[c] <= 0f) continue;
                int k = placed++;
                float r = st.CapR[k] + margin;
                var m = st.SkinM[st.Capsules[c].Bone];
                Vector3 a = st.CapA[k], ab = st.CapB[k] - a, a0 = st.Capsules[c].A, ab0 = st.Capsules[c].B - a0;
                float ab2 = ab.sqrMagnitude, ab02 = ab0.sqrMagnitude;
                if (ab2 <= 1e-10f || ab02 <= 1e-10f) continue;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    Vector3 p = st.X[i], q = a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2);
                    if ((p - q).sqrMagnitude >= r * r) continue;
                    Vector3 rest = t.Rest[i] - a0;
                    Vector3 side = m.MultiplyVector(rest - ab0 * (Vector3.Dot(rest, ab0) / ab02)).normalized;
                    if (side.sqrMagnitude > 0.5f) st.X[i] = q + side * r;
                }
            }
        }

        private static void Integrate(State st, float dt, bool settle)
        {
            var t = st.Topo!;
            var cp = st.Params;
            int n = t.Count;
            float scale = st.Scale;
            int steps = settle ? 1 : Substeps(dt);
            float h = dt / steps;
            float damp = settle ? Mathf.Max(12f, cp.FollowDamping) : cp.FollowDamping;
            float follow = Mathf.Exp(-damp * h);
            float air = Mathf.Exp(-cp.AirDamping * h);
            Vector3 gStep = Vector3.down * (cp.TerminalGravity * scale * (1f - follow));
            float skinK = cp.SkinRetention > 0f ? 1f - Mathf.Exp(-cp.SkinRetention * SkinRetentionRate * h) : 0f;
            float maxSpeed = MaxSpeedBind * scale;
            float invDt = settle ? 0f : 1f / dt;
            int iters = settle ? 6 : Iterations;
            for (int s = 0; s < steps; s++)
            {
                float a = settle ? 1f : (s + 1f) / steps;
                for (int i = 0; i < n; i++)
                {
                    if (t.Rep[i] < 0) continue;
                    if (t.Pinned[i]) { st.P[i] = Vector3.LerpUnclamped(st.SkinPrev[i], st.Skin[i], a); continue; }
                    int an = t.Anchor[i];
                    Vector3 va = an >= 0 ? (st.Skin[an] - st.SkinPrev[an]) * invDt : Vector3.zero;
                    Vector3 v = (va + (st.V[i] - va) * follow + gStep) * air;
                    float sp = v.sqrMagnitude;
                    if (sp > maxSpeed * maxSpeed) v *= maxSpeed / Mathf.Sqrt(sp);
                    st.V[i] = v;
                    Vector3 p = st.X[i] + v * h;
                    if (skinK > 0f)
                    {
                        Vector3 target = Vector3.LerpUnclamped(st.SkinPrev[i], st.Skin[i], a);
                        p += (target - p) * skinK;
                    }
                    st.P[i] = p;
                }
                for (int it = 0; it < iters; it++)
                {
                    Edges(st);
                    Tether(st, a);
                }
                Collide(st);
                Edges(st);
                Tether(st, a);
                Collide(st);   // lane B534: the body wins last (the job's twin does the same)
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
            float comp = st.Params.CompressStiffness;
            for (int e = 0; e < t.EdgeA.Length; e++)
            {
                int ia = t.EdgeA[e], ib = t.EdgeB[e];
                float wa = t.Pinned[ia] ? 0f : 1f, wb = t.Pinned[ib] ? 0f : 1f;
                float wsum = wa + wb;
                if (wsum <= 0f) continue;
                Vector3 d = st.P[ib] - st.P[ia];
                float len = d.magnitude;
                if (len < 1e-7f) continue;
                float err = len - t.EdgeLen[e] * scale;
                if (err < 0f)
                {
                    if (comp <= 0f) continue;
                    err *= comp;
                }
                float k = err / (len * wsum);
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
            if (st.CapCount == 0 && st.BoxCount == 0) return;
            var t = st.Topo!;
            float margin = CollisionMargin * st.Scale;
            // lane B551: the boxes of the bones that are no tube: a slot inside one goes out through its nearest face
            for (int c = 0; c < st.BoxCount; c++)
            {
                Vector3 centre = st.BoxC[c], u = st.BoxU[c], v = st.BoxV[c], w = st.BoxW[c];
                Vector3 h = st.BoxH[c] + Vector3.one * margin;
                // a quick box test against the box (its world bounds)
                Vector3 ext = new Vector3(
                    Mathf.Abs(u.x) * h.x + Mathf.Abs(v.x) * h.y + Mathf.Abs(w.x) * h.z,
                    Mathf.Abs(u.y) * h.x + Mathf.Abs(v.y) * h.y + Mathf.Abs(w.y) * h.z,
                    Mathf.Abs(u.z) * h.x + Mathf.Abs(v.z) * h.y + Mathf.Abs(w.z) * h.z);
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    Vector3 d = st.P[i] - centre;
                    if (Mathf.Abs(d.x) > ext.x || Mathf.Abs(d.y) > ext.y || Mathf.Abs(d.z) > ext.z) continue;
                    float x = Vector3.Dot(d, u), y = Vector3.Dot(d, v), z = Vector3.Dot(d, w);
                    float px = h.x - Mathf.Abs(x), py = h.y - Mathf.Abs(y), pz = h.z - Mathf.Abs(z);
                    if (px <= 0f || py <= 0f || pz <= 0f) continue;
                    if (px <= py && px <= pz) x = x >= 0f ? h.x : -h.x;
                    else if (py <= pz) y = y >= 0f ? h.y : -h.y;
                    else z = z >= 0f ? h.z : -h.z;
                    st.P[i] = centre + u * x + v * y + w * z;
                }
            }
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
            ClothFallbackJob.ReadState(st);   // lane B243: the places are the job's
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

        /// <summary>
        /// Writes the surface's slots into the atlas at <paramref name="at"/>: free slots at their place (weight 1), pins
        /// skinned (0). The managed twin of the step job's texel write (<see cref="ClothFallbackJob"/> does it in Burst
        /// for the game, lane B241; an EditMode test keeps the two equal); a slot with no mesh vertex draws skinned.
        /// </summary>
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
            // lane B243: the places are the job's; the skin stays SkinNow's, the one the game's cloth is drawn from
            ClothFallbackJob.ReadState(st, skin: false);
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

        /// <summary>
        /// Lane B534 (diagnostics): how deep the surface's deepest free slot is inside one of its body capsules as posed
        /// this frame, as a share of that capsule's radius (0: none inside; 1: on its axis).
        /// </summary>
        internal static float Deepest(State st, (Vector3 A, Vector3 B, float R)[] caps)
        {
            var t = st.Topo;
            if (t == null || st.X.Length < t.Count) return 0f;
            float worst = 0f;
            foreach (var (a, b, r) in caps)
            {
                if (!(r > 1e-6f)) continue;
                for (int i = 0; i < t.Count; i++)
                {
                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                    float d = (r - DistanceToSegment(st.X[i], a, b)) / r;
                    if (d > worst) worst = d;
                }
            }
            return worst;
        }

        /// <summary>
        /// Lane B534 (diagnostics): the surface's pins and parameters, and how its free slots sit against their skin now:
        /// mean distance from the skin and mean drop below it (bind units; the skin is the pose the mesh is skinned to).
        /// </summary>
        internal static string Describe(State st)
        {
            var t = st.Topo;
            if (t == null) return "";
            var cp = st.Params;
            float off = 0f, drop = 0f;
            int free = 0;
            float inv = st.Scale > 1e-6f ? 1f / st.Scale : 0f;
            for (int i = 0; i < t.Count && i < st.X.Length && i < st.Skin.Length; i++)
            {
                if (t.Rep[i] < 0) continue;
                if (t.Pinned[i]) continue;
                var d = st.X[i] - st.Skin[i];
                off += d.magnitude * inv;
                drop += -d.y * inv;
                free++;
            }
            if (free > 0) { off /= free; drop /= free; }
            float hang = Hang(st);
            return FormattableString.Invariant(
                $" free {t.Free} pins {t.Pins} auto {t.AutoPins} g {cp.TerminalGravity:0.0} damp {cp.FollowDamping:0.0} skinK {cp.SkinRetention:0.00} comp {cp.CompressStiffness:0.00} off {off:0.00} drop {drop:0.00} hang {hang:0}");
        }

        /// <summary>
        /// Lane B534 (diagnostics): how the surface hangs now, in degrees from straight down: the free slots' centre seen
        /// from the pins' centre (-1 without pins or free slots). The state's positions must be current (ReadState).
        /// </summary>
        internal static float Hang(State st)
        {
            var t = st.Topo;
            if (t == null) return -1f;
            int free = 0, pinned = 0;
            Vector3 freeSum = Vector3.zero, pinSum = Vector3.zero;
            for (int i = 0; i < t.Count && i < st.X.Length; i++)
            {
                if (t.Rep[i] < 0) continue;
                if (t.Pinned[i]) { pinSum += st.X[i]; pinned++; }
                else { freeSum += st.X[i]; free++; }
            }
            return free > 0 && pinned > 0 ? HangDegrees(pinSum / pinned, freeSum / free) : -1f;
        }

        /// <summary>
        /// Lane B534 (diagnostics): degrees from straight down of <paramref name="hanging"/> seen from
        /// <paramref name="pin"/> (0 hangs plumb, 90 sticks out level). The live cloth line and the sleeve test share it.
        /// </summary>
        internal static float HangDegrees(Vector3 pin, Vector3 hanging)
        {
            Vector3 d = hanging - pin;
            float len = d.magnitude;
            return len > 1e-6f ? Mathf.Acos(Mathf.Clamp(-d.y / len, -1f, 1f)) * Mathf.Rad2Deg : 0f;
        }

        /// <summary>Lane B534 (diagnostics): the capsules this surface collides with (radius above 0 after <see cref="SurfaceRadii"/>).</summary>
        internal static int ActiveCapsules(State st)
        {
            int n = 0;
            foreach (float r in st.CapsuleRadius) if (r > 0f) n++;
            return n;
        }

        private static bool Finite(Vector3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
        private static bool Finite(Vector4 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z) && float.IsFinite(p.w);
    }
}
