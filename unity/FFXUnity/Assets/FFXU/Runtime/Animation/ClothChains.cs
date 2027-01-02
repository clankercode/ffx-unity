// FFXU (lane B173, anim-readers-2): cloth modes (Game, Physics, Off) and unmapped helper chain driving
// for replacement models (spec 2026-12-07 §4.5). Game cloth math ported from gd-ffx
// (upstream/gd-ffx/godot/src/Characters/ClothChain.cs & Retargeter.cs, MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using UnityEngine;

namespace FFXU.Runtime.Animation
{
    /// <summary>What drives a replacement model's cloth or hair bone chain (spec §4.5, gd-ffx <c>ClothMode</c>).</summary>
    internal enum ClothMode
    {
        /// <summary>Follow the game's simulated PS2 cloth (via <see cref="Effects.ClothView"/>) when available, else spring fallback.</summary>
        Game,
        /// <summary>Game-clock Verlet spring simulation on the shown chain's bones (gravity, drag, rest stiffness, cone limit).</summary>
        Physics,
        /// <summary>Disabled: the chain stays at its rest pose under its nearest mapped parent bone.</summary>
        Off,
    }

    /// <summary>Global CLI override for replacement cloth modes (<c>--anim-cloth=game|physics|off</c>).</summary>
    internal static class ClothModes
    {
        private static bool _loaded;
        private static ClothMode? _override;

        public static ClothMode? Override
        {
            get
            {
                if (!_loaded)
                {
                    _loaded = true;
                    _override = Parse(GameSettings.Arg("anim-cloth"));
                }
                return _override;
            }
        }

        public static ClothMode? Parse(string? arg)
        {
            if (string.IsNullOrEmpty(arg)) return null;
            if (string.Equals(arg, "game", StringComparison.OrdinalIgnoreCase)) return ClothMode.Game;
            if (string.Equals(arg, "physics", StringComparison.OrdinalIgnoreCase)
                || string.Equals(arg, "spring", StringComparison.OrdinalIgnoreCase)) return ClothMode.Physics;
            if (string.Equals(arg, "off", StringComparison.OrdinalIgnoreCase)) return ClothMode.Off;
            return null;
        }

        internal static void SetOverrideForTest(ClothMode? mode)
        {
            _loaded = true;
            _override = mode;
        }

        internal static void ResetForTest()
        {
            _loaded = false;
            _override = null;
        }
    }

    /// <summary>Description of one cloth/hair/tail chain on a replacement model.</summary>
    internal sealed class ClothChainSpec
    {
        public string Name = "";
        /// <summary>Bone indices in <see cref="StateView3D.BoneDriver"/>, root first, length >= 2 (last entry is the tip).</summary>
        public int[] Bones = Array.Empty<int>();
        public ClothMode Mode = ClothMode.Physics;

        // Optional explicit PS2 cloth binding (ClothMode.Game, gd-ffx ClothChain layout)
        public int Ps2Model = -1;
        public int Ps2Piece = -1;
        public int[] Points = Array.Empty<int>();
        public int AnchorElement = -1;
        public Quaternion AnchorRest = Quaternion.identity;
        public Vector3[] RestDirections = Array.Empty<Vector3>();

        // Spring parameters (ClothMode.Physics, in model metres; scaled at runtime by bone world scale)
        public float Stiffness = 9.0f;
        public float Drag = 0.22f;
        public float Gravity = 9.81f;
        public float MaxAngleDeg = 70f;
        /// <summary>
        /// Lane B302: when true (e.g. FFX-2 bone-skinned scarves, braids, and skirt panels whose bind pose sticks
        /// outward), rest target is gravity-down with a slight outward bias and full torso/leg capsule collision.
        /// </summary>
        public bool DrapeWithGravity;
        /// <summary>Horizontal outward bias away from the torso axis when <see cref="DrapeWithGravity"/> is true.</summary>
        public float OutwardBias = 0.08f;
        /// <summary>
        /// Lane B442: hair (FFX-2 Rikku's ponytail, Yuna's back hair, pack hair chains) springs like the party's own
        /// hair: a second-order spring with <see cref="Stiffness"/> in (rad/s)^2 (softer towards the tip) and
        /// <see cref="DampingRatio"/>, damped against the moving rest tip, and pushed only by the rest tip's acceleration
        /// times <see cref="Inertia"/>. A steady walk keeps the authored shape; starts, stops and turns swing it with
        /// follow-through. Cloth keeps the first-order Verlet pull (lane B438 owns it).
        /// </summary>
        public bool HairSpring;
        /// <summary>
        /// Lane B568: the chain springs to its bones' posed local rotations (what the pose wrote this frame), not their
        /// bind pose. A tail's bind line is straight out behind; its own motions curl it down, and with those posing it
        /// (the walking model's own stand) the spring keeps that shape and only adds the lag and swing.
        /// </summary>
        public bool RestFromPose;
        public float DampingRatio = 0.5f;
        public float Inertia = 0.5f;
        /// <summary>
        /// Lane B438: collide with the body (torso, neck, arms, legs) without the gravity drape: outfit ornaments
        /// authored standing out (Yuna's wedding-dress feathers, FFX-2 Yuna's hood) spring back to their authored shape
        /// and stay outside the arms and body. <see cref="DrapeWithGravity"/> chains always collide.
        /// </summary>
        public bool BodyCollision;
        /// <summary>
        /// Lane B507: the rest offset, in the last bone's local frame, of the chain's end joint when the model lacks it
        /// (the rig map names an end element the drawn model does not carry: FFX-2 Yuna's skirt panels end at 102, 108,
        /// 115 and 121, her rope at 90). The driver hangs a node there, so the last bone is a link that swings and
        /// collides; without it the hem (2.3 units of skirt, 2.6 of tassel) hung rigid and went through the shin.
        /// Zero: the chain ends at its last bone.
        /// </summary>
        public Vector3 EndOffset;
    }

    /// <summary>
    /// Per-instance cloth/hair chain driver attached only to replacement models (null on Classic: zero cost).
    /// Drives unmapped multi-bone chains (e.g. <see cref="StandInHumanoid"/>'s ponytail <c>Tail_1..Tail_End</c>, or
    /// pack-authored <c>Hair.*</c>/<c>Cloth.*</c> chains) in <see cref="ClothMode.Game"/>, <see cref="ClothMode.Physics"/>
    /// or <see cref="ClothMode.Off"/>. Zero allocation per frame.
    /// </summary>
    internal sealed partial class ClothChainDriver
    {
        private sealed class ChainState
        {
            public readonly ClothChainSpec Spec;
            public readonly Transform[] Transforms;
            public readonly int LinkCount;
            public readonly Vector3[] RestLocalDir;
            public readonly float[] RestLen;
            public readonly Quaternion[] RestLocalRot;
            public readonly Vector3[] CurTip;
            public readonly Vector3[] PrevTip;
            public readonly Quaternion[] SkinnedRot;
            // Lane B442 hair spring: tip offset from the rest tip, its velocity, and the rest tip's last place and speed.
            public readonly Vector3[] Offset;
            public readonly Vector3[] Vel;
            public readonly Vector3[] PrevRest;
            public readonly Vector3[] PrevRestVel;
            public readonly bool[] RestPrimed;
            /// <summary>Lane B585 (owner report 0207_hiku19, the wings twitch): how far the body pushed each link's rest
            /// tip last tick (the pushed rest tip less the unpushed one).</summary>
            public readonly Vector3[] PrevRestPush;
            public readonly float[] SprayBlocked;
            public readonly Vector3[] SprayRest;
            // Lane B438: each link's origin at the last step, so a frame's substeps move the origin along its path.
            public readonly Vector3[] PrevOrigin;
            // Lane B438: each joint's bind-pose place in the chain root's parent space. A link's authored side of a leg,
            // arm or the torso is read from these, not from its simulated parent (which has already swung).
            public readonly Vector3[] RestInRoot;
            // Lane B469: each joint's bind-pose place in the left and right thigh's frames (joint-major; null: no legs).
            public Vector3[]? RestInThigh;
            public bool Initialized;
            /// <summary>Lane B594: the chain shares skin with another draped chain (a panel of a sheet).</summary>
            public bool OnSeam;
            /// <summary>Lane B594: a panel's authored root-to-hem direction in its root's parent space (zero: none).</summary>
            public Vector3 AuthoredLean;
            // The same line in model space, and the first grounded link and its successors' world contacts.
            public Vector3 FloorLean;
            public Quaternion LastFrame = Quaternion.identity;
            public readonly Vector3[] Anchors;
            public Vector3 HeldRoot;
            public int FirstRest;

            // Lane B568 (RestFromPose): each link's posed local rotation, and the one the spring left it at last tick
            // (a bone nothing re-posed still holds that: its pose is then the last one captured).
            public readonly Quaternion[] PoseRest;
            public readonly Quaternion[] Written;
            public bool WrittenValid;
            // Lane B577: how long (seconds) this chain has been slow on a still ragdoll; past RagdollSleepSeconds it holds.
            public float Still;
            // Lane B577 (per-link floor): each link's last walk triangle (an index into the driver's gathered triangles,
            // -1 none) and the gather it belongs to; a link checks its own triangle first.
            public readonly int[] FloorTri;
            public int FloorGather = -1;
            /// <summary>Lane B585: each joint's skin radius (bone-local units): the furthest its cloth sits from the
            /// chain's line across the link, both faces, measured once in the bind pose (<see cref="MeasureSkinRadii"/>). A
            /// capsule radius: it does not change with the pose. 0 for a chain with no skin read.</summary>
            public readonly float[] SkinR;
            /// <summary>Lane B585: how far the cloth reaches past the chain's last joint along its line (bone-local units):
            /// the capsule's length past the end (a hem edge past the last joint), measured with <see cref="SkinR"/>.</summary>
            public float SkinReach;
            /// <summary>Lane B585 jump trace (--cloth-jump-trace only, else null): each joint's position at the end of the
            /// last tick and after each stage of this one, and each link's highest footprint rise this tick.</summary>
            public Vector3[]? JumpAt;
            public float[]? JumpRise;
            /// <summary>Lane B585 jump trace (sprung links): how far the rest tip's body push changed this tick, and how
            /// far the body and cone moved the stepped tip.</summary>
            public float[]? JumpRestPush, JumpTipCol;
            public bool JumpValid;
            /// <summary>Lane B585 (draw lift): how far each joint is lifted for drawing this frame (world units, straight
            /// up), its local position before and after the lift, and whether any joint of the chain is lifted. The next
            /// tick puts the joints back before anything reads them (<see cref="UnliftForDraw"/>).</summary>
            public readonly float[] Lift;
            /// <summary>Lane B616: each joint's lift last tick by a slope (<see cref="HoldLifts"/>).</summary>
            public readonly float[] LiftHeld;
            public readonly Vector3[] LiftFrom, LiftTo;
            public readonly float[] LiftY0;
            public readonly bool[] LiftMoved;
            public bool Lifted;
            /// <summary>Lane B585 (round 3 cost): each link's footprint floor, found once a tick (the first floor test of
            /// the link that tick, <see cref="FootprintAbove"/>) and kept for its later substeps and the rest pass: the
            /// tick it was found in, its height (-inf: no footprint floor above the tip's), slope and rise.</summary>
            public readonly int[] FootTick;
            public readonly float[] FootY, FootRise;
            public readonly Vector3[] FootN;
            /// <summary>Lane B616: what each link lies over (<see cref="OnSlope"/>), kept until it moves: the gather and
            /// tick it was found in, where its joint and tip were, whether the slope rules are for it, whether the floor
            /// under its tip rises over its joint, and the floors under the joint and the tip (normal zero: none).</summary>
            public readonly int[] SurveyGather, SurveyTick;
            public readonly Vector3[] SurveyO, SurveyX;
            public readonly bool[] Sloped, Rises;
            /// <summary>Lane B616: a link above it in the panel is on a slope; and the last tick its tip lay on a floor
            /// over its joint, with that floor's height (<see cref="Climbs"/>).</summary>
            public readonly bool[] Carried;
            public readonly float[] ClimbY;
            public readonly int[] ClimbTick;
            public readonly Plane[] JointFloor, TipFloor;
            /// <summary>Lane B616: the ground that stands in for a missing floor at each link on a slope or hanging
            /// from one that is (<see cref="TakeStand"/>): the floor under its joint, or the link above's.</summary>
            public readonly Plane[] Stand;
            /// <summary>Lane B616: the slope of the drawn stairs under each link (normal zero: none).</summary>
            public readonly Plane[] Stairs;
            /// <summary>Lane B616: the footprint kept in FootY was found by the slope rule (then its rise holds, not its
            /// height).</summary>
            public readonly bool[] FootSloped;
            /// <summary>Lane B616: the normal of the floor each link lies on, eased over a few updates (zero: none yet), and
            /// how much of the link the floor carries (0 hanging free, 1 lying).</summary>
            public readonly Vector3[] LieN;
            public readonly float[] LieW;
            /// <summary>Lane B616 (<see cref="GripFloor"/>): where each joint and the root were at the last step and how the
            /// joint moved, how freely the chain slips on the floor (1 as the physics has it, 0 held), and how long she has
            /// stood (seconds).</summary>
            public readonly Vector3[] GripAt, GripMove;
            public Vector3 GripRoot;
            public float Slip = 1f, Stood;

            public ChainState(ClothChainSpec spec, StateView3D.BoneDriver driver, Transform? end)
            {
                Spec = spec;
                int bones = spec.Bones.Length;
                int n = end != null ? bones + 1 : bones;
                Transforms = new Transform[n];
                for (int i = 0; i < bones; i++) Transforms[i] = driver.BoneTransform(spec.Bones[i]);
                if (end != null) Transforms[bones] = end;
                LinkCount = Math.Max(0, n - 1);
                RestLocalDir = new Vector3[LinkCount];
                RestLen = new float[LinkCount];
                RestLocalRot = new Quaternion[LinkCount];
                CurTip = new Vector3[LinkCount];
                PrevTip = new Vector3[LinkCount];
                SkinnedRot = new Quaternion[LinkCount];
                FloorTri = new int[LinkCount];
                FootTick = new int[LinkCount];
                FootY = new float[LinkCount];
                FootRise = new float[LinkCount];
                FootN = new Vector3[LinkCount];
                SurveyGather = new int[LinkCount];
                SurveyTick = new int[LinkCount];
                SurveyO = new Vector3[LinkCount];
                SurveyX = new Vector3[LinkCount];
                Sloped = new bool[LinkCount];
                Rises = new bool[LinkCount];
                Carried = new bool[LinkCount];
                ClimbY = new float[LinkCount];
                ClimbTick = new int[LinkCount];
                JointFloor = new Plane[LinkCount];
                TipFloor = new Plane[LinkCount];
                Stand = new Plane[LinkCount];
                Stairs = new Plane[LinkCount];
                FootSloped = new bool[LinkCount];
                LieN = new Vector3[LinkCount];
                LieW = new float[LinkCount];
                Anchors = new Vector3[LinkCount];
                FirstRest = LinkCount;
                GripAt = new Vector3[LinkCount];
                GripMove = new Vector3[LinkCount];
                SkinR = new float[n];
                Lift = new float[n];
                LiftHeld = new float[n];
                LiftFrom = new Vector3[n];
                LiftTo = new Vector3[n];
                LiftY0 = new float[n];
                LiftMoved = new bool[n];
                Offset = new Vector3[LinkCount];
                Vel = new Vector3[LinkCount];
                PrevRest = new Vector3[LinkCount];
                PrevRestVel = new Vector3[LinkCount];
                RestPrimed = new bool[LinkCount];
                PrevRestPush = new Vector3[LinkCount];
                SprayBlocked = spec.BodyCollision ? new float[LinkCount] : Array.Empty<float>();
                SprayRest = spec.BodyCollision ? new Vector3[LinkCount] : Array.Empty<Vector3>();
                PrevOrigin = new Vector3[LinkCount];
                PoseRest = new Quaternion[LinkCount];
                Written = new Quaternion[LinkCount];
                RestInRoot = new Vector3[n];
                var descs = driver.Descs;
                Vector3 pos = Vector3.zero;
                Quaternion rot = Quaternion.identity;
                for (int j = 0; j < bones; j++)
                {
                    pos += rot * descs[spec.Bones[j]].RestPose.Position;
                    rot *= descs[spec.Bones[j]].RestPose.Rotation;
                    RestInRoot[j] = pos;
                }
                if (end != null) RestInRoot[bones] = pos + rot * spec.EndOffset;
                for (int i = 0; i < LinkCount; i++)
                {
                    int b0 = spec.Bones[i];
                    RestLocalRot[i] = descs[b0].RestPose.Rotation;
                    PoseRest[i] = RestLocalRot[i];
                    Vector3 childOffset = i + 1 < bones ? (Vector3)descs[spec.Bones[i + 1]].RestPose.Position : spec.EndOffset;
                    float len = childOffset.magnitude;
                    RestLen[i] = len;
                    RestLocalDir[i] = len > 1e-6f ? childOffset / len : Vector3.down;
                }
            }
        }

        private readonly ChainState[] _chains;
        private readonly Transform? _headBone, _chestBone, _hipsBone, _leftArmBone, _rightArmBone;
        private readonly Transform? _leftUpperLeg, _leftLowerLeg, _leftFoot;
        private readonly Transform? _rightUpperLeg, _rightLowerLeg, _rightFoot;
        private readonly Transform? _leftLowerArm, _leftHand, _rightLowerArm, _rightHand;
        private readonly Transform? _leftToes, _rightToes;
        private Matrix4x4 _mLThigh, _mRThigh;
        // review (B302): the body bones (chest, hips, legs, head) are read once per Tick into these, not once per link
        // per capsule: a draped link did ~20 Transform.position reads (each a native call walking the hierarchy).
        // Chain bones are leaves under these, so nothing in the tick moves them and the values are exact.
        private bool _hasDrape;
        private Vector3 _pHead, _pChest, _pHips, _pLUpper, _pLLower, _pLFoot, _pRUpper, _pRLower, _pRFoot;
        private Vector3 _pLArm, _pLFore, _pLHand, _pRArm, _pRFore, _pRHand, _pLToes, _pRToes;
        /// <summary>For diagnostics and tests: largest angular deflection from rest (degrees) in the last tick.</summary>
        public float LastMaxAngleDeg { get; private set; }
        /// <summary>Lane B514, for diagnostics: largest deflection from hanging (degrees) of a gravity-draped chain in
        /// the last tick (ornaments and hair left out: they spring to an authored shape).</summary>
        public float LastMaxDrapeAngleDeg { get; private set; }
        /// <summary>Lane B514, for diagnostics: mean deflection from hanging (degrees) over every gravity-draped link in the
        /// last tick. The largest one alone is often a single link the legs or the floor push past its cone for a frame;
        /// the mean is how far the cloth as a whole streams.</summary>
        public float LastMeanDrapeAngleDeg { get; private set; }
        private float _drapeSum;
        private int _drapeLinks;
        /// <summary>Number of chains managed by this driver.</summary>
        public int ChainCount => _chains.Length;
        // Lane B514: the walk floor under the character this frame (a painted 2D room's invisible floor), read once a tick.
        private bool _hasFloor;
        private Plane _floor;
        /// <summary>The ragdoll root this tick (arena floor under the hips). Distant tips are not projected onto its plane.</summary>
        private Vector3 _floorAnchor;
        // Lane B577: walk-floor triangles near the character this tick (three corners each), reused between ticks.
        private Vector3[] _nearTris = new Vector3[96];
        private int _nearCount;
        // Lane B585 round 3: a grid over the gathered triangles (rebuilt with each gather); a link's floor costs a cell
        private readonly Rooms3D.NearTris _nearGrid = new Rooms3D.NearTris();
        // how far above the root's floor plane the highest gathered corner is: a tip further above it than that (and the
        // clearance) cannot meet any floor, so it skips the per-link search (all but the hem)
        private float _nearTopAboveRoot;
        // where, how far and from which published floor the triangles were gathered; regathered only when the root
        // has moved a quarter of the reach, the floor changed or the cloth grew (a gather is a scan of the room)
        private Vector3 _nearAt;
        private float _nearReach;
        private int _nearVersion = -1;
        private int _nearGather;
        // Lane B585 (round 3 cost): this tick's number for the per-link footprint cache (ChainState.FootTick); never 0
        private int _floorTick;
        // Lane B585: the drawn floor (a 3D room's own floor, above its walk mesh in the Airship) is asked through its grid,
        // not gathered: whether it is near this tick
        private bool _drawnNear;
        private bool _drawnTopValid;
        private Vector3 _drawnTop;
        /// <summary>Lane B585: every draped joint and skin sample ends the tick on or above the floor, whatever step moved
        /// it (a cut, a sleeping ragdoll, a pause, the skin pass, the hair spring); off only in the tests that show the
        /// fault without it.</summary>
        internal static bool FloorEveryPath = true;
        /// <summary>Lane B585 diagnosis switches (live A/B): <c>--no-rest-floor</c> drops the end-of-tick floor pass,
        /// <c>--no-skin-floor</c> the skin pass's floor need.</summary>
        internal static bool RestFloor = !GameSettings.Flag("no-rest-floor");
        internal static bool SkinFloor = !GameSettings.Flag("no-skin-floor");
        /// <summary>Lane B585 census: log how far the floor under the skin rises over its joints' floor (--cloth-floor-trace).</summary>
        internal static readonly bool FloorTrace = GameSettings.Flag("cloth-floor-trace");
        /// <summary>Lane B585 (lead steer): <c>--cloth-jump-trace[=T]</c> logs every joint that moves more than T × scale
        /// (default 0.1) against its chain's root in one tick, with how far each stage moved it (pose, physics with its
        /// floor, skin pass, end-of-tick rest) and the link's footprint rise. Off: no work, no allocation.</summary>
        internal static readonly float JumpTrace = GameSettings.Flag("cloth-jump-trace") || GameSettings.Arg("cloth-jump-trace") != null
            ? (float.TryParse(GameSettings.Arg("cloth-jump-trace") ?? "", System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var jt) && jt > 0f ? jt : 0.1f)
            : 0f;
        /// <summary>Lane B585: the game update the cloth is drawn at, for the jump trace (StateView3D sets it).</summary>
        internal static uint TraceUpdate;
        private static int _jumpLines;
        /// <summary>Lane B585: links the end-of-tick floor pass lifted in the last tick (for tests and the census).</summary>
        public int LastFloorLifts { get; private set; }
        /// <summary>Lane B514, for diagnostics: links held up by the walk floor in the last tick.</summary>
        public int LastFloorContacts { get; private set; }

        private ClothChainDriver(
            ChainState[] chains,
            Transform? headBone, Transform? chestBone, Transform? hipsBone,
            Transform? leftArmBone, Transform? rightArmBone,
            Transform? leftUpperLeg, Transform? leftLowerLeg, Transform? leftFoot,
            Transform? rightUpperLeg, Transform? rightLowerLeg, Transform? rightFoot,
            Transform? leftLowerArm, Transform? leftHand, Transform? rightLowerArm, Transform? rightHand,
            Transform? leftToes, Transform? rightToes)
        {
            _leftToes = leftToes;
            _rightToes = rightToes;
            _leftLowerArm = leftLowerArm;
            _leftHand = leftHand;
            _rightLowerArm = rightLowerArm;
            _rightHand = rightHand;
            _chains = chains;
            _headBone = headBone;
            _chestBone = chestBone;
            _hipsBone = hipsBone;
            _leftArmBone = leftArmBone;
            _rightArmBone = rightArmBone;
            _leftUpperLeg = leftUpperLeg;
            _leftLowerLeg = leftLowerLeg;
            _leftFoot = leftFoot;
            _rightUpperLeg = rightUpperLeg;
            _rightLowerLeg = rightLowerLeg;
            _rightFoot = rightFoot;
            foreach (var c in chains)
                if (Collides(c.Spec)) _hasDrape = true;
        }

        /// <summary>
        /// Lane B511: the chain driver of <paramref name="shownModel"/> retargeted onto <paramref name="gameModel"/>'s
        /// skeleton, by the field's one rule (<c>StateView3D.AttachX2Canonical</c> and, through <c>UI.MenuFigure</c>, every
        /// menu): the rig map's <c>Cloth.*</c> and <c>Hair.*</c> chains (<see cref="BuildSpecsFromRigMap"/>: cloth authored
        /// hanging drapes, cloth authored standing out is an ornament that keeps its shape, hair springs), and on another
        /// character's motions the cloth chains no map names (<see cref="UnmappedClothSpecs"/>). <paramref name="rigView"/>
        /// answers the body bones they keep out of. Null without a chain of two bones or more.
        /// </summary>
        internal static ClothChainDriver? CreateRetargeted(StateView3D.BoneDriver driver, string gameModel, string shownModel,
            RigMap shownMap, RetargetRig rig, IReadOnlyList<ClassicLibrary.Part> parts, IRigView? rigView)
        {
            bool foreign = WalkModel.IsCrossCharacter(gameModel, shownModel);
            var chainSpecs = BuildSpecsFromRigMap(driver, shownMap, rig, drapeWithGravity: true, gravity: 98.1f, ownMotions: !foreign);
            // Lane B483: on another member's motions, cloth on bones no rig-map chain names hangs too (Rikku's strips)
            if (foreign)
            {
                var taken = new HashSet<int>();
                foreach (var s in chainSpecs) taken.UnionWith(s.Bones);
                chainSpecs.AddRange(UnmappedClothSpecs(driver, rig, ClothSkinnedBones(parts, driver), taken,
                    bodyBones: BodySkinnedBones(parts, driver)));
            }
            return Create(driver, rig, rigView, chainSpecs);
        }

        /// <summary>
        /// Lane B589: the chain driver a swapped high-detail model (<c>c10x</c> on its <c>c00x</c>'s motions) steps only while
        /// it is a ragdoll: its cloth runs (<see cref="UnmappedClothSpecs"/> with <c>ragdoll</c>), mapped or not. Standing,
        /// the game's own cloth and pose move them and this driver is not stepped. Null without a cloth run.
        /// <paramref name="shownMap"/> (an outfit on the canonical rig: FFX-2 <c>x2_*</c>, the wedding dress): its rig-map
        /// <c>Hair.*</c> and <c>Cloth.*</c> chains too, as on another member's motions. Lying, nothing poses them, so hair
        /// that has left the skull hangs like cloth (FFX-2 Rikku's scarf tails stood up stiff in the fall pose).
        /// Every chain starts from the pose the body fell in (<see cref="ContinueFromPose"/>).
        /// </summary>
        internal static ClothChainDriver? CreateForRagdoll(StateView3D.BoneDriver driver, RetargetRig rig,
            IReadOnlyList<ClassicLibrary.Part> parts, IRigView? rigView, RigMap? shownMap = null)
        {
            var specs = shownMap != null
                ? BuildSpecsFromRigMap(driver, shownMap, rig, drapeWithGravity: true, gravity: 98.1f, ownMotions: false)
                : new List<ClothChainSpec>();
            var taken = new HashSet<int>();
            foreach (var s in specs) taken.UnionWith(s.Bones);
            specs.AddRange(UnmappedClothSpecs(driver, rig, ClothSkinnedBones(parts, driver), taken, ragdoll: true,
                bodyBones: BodySkinnedBones(parts, driver)));
            var made = Create(driver, rig, rigView, specs);
            if (made != null) made.ContinueFromPose = true;
            return made;
        }

        /// <summary>Lane B589: a chain's first step (not a cut) keeps the link where the pose has it and swings on from
        /// there, instead of snapping to its rest; a ragdoll's cloth driver starts mid-fall.</summary>
        internal bool ContinueFromPose { get; set; }

        /// <summary>
        /// Discovers unmapped multi-bone helper chains on <paramref name="driver"/> (such as a ponytail, hair or cloth
        /// chain whose bones have <c>Slot &lt; 0</c> in <paramref name="rig"/>) and creates a driver for them.
        /// Single-bone end effectors (e.g. <c>HeadTop</c>, <c>LeftFingers</c>) stay rigidly under their mapped parent.
        /// Registers each chain on <paramref name="rigView"/> when it is a <see cref="RetargetRigView"/>.
        /// </summary>
        public static ClothChainDriver? Create(StateView3D.BoneDriver driver, RetargetRig rig, IRigView? rigView = null,
            IReadOnlyList<ClothChainSpec>? explicitSpecs = null)
        {
            var specs = explicitSpecs != null ? new List<ClothChainSpec>(explicitSpecs) : Discover(driver, rig);
            if (specs.Count == 0) return null;
            var states = new List<ChainState>(specs.Count);
            var retargetView = rigView as RetargetRigView;
            for (int i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                bool hasEnd = spec.EndOffset.sqrMagnitude > 1e-10f && spec.Bones.Length >= 1;
                if (spec.Bones.Length < (hasEnd ? 1 : 2)) continue;
                var st = new ChainState(spec, driver, hasEnd ? EndNode(driver.BoneTransform(spec.Bones[spec.Bones.Length - 1]), spec.EndOffset) : null);
                states.Add(st);
                retargetView?.RegisterChain(spec.Name, st.Transforms);
            }
            if (states.Count == 0) return null;
            var cloth = new ClothChainDriver(
                states.ToArray(),
                rigView?.Bone(CanonicalRig.Head),
                rigView?.Bone(CanonicalRig.Chest),
                rigView?.Bone(CanonicalRig.Hips),
                rigView?.Bone(CanonicalRig.LeftUpperArm),
                rigView?.Bone(CanonicalRig.RightUpperArm),
                rigView?.Bone(CanonicalRig.LeftUpperLeg),
                rigView?.Bone(CanonicalRig.LeftLowerLeg),
                rigView?.Bone(CanonicalRig.LeftFoot),
                rigView?.Bone(CanonicalRig.RightUpperLeg),
                rigView?.Bone(CanonicalRig.RightLowerLeg),
                rigView?.Bone(CanonicalRig.RightFoot),
                rigView?.Bone(CanonicalRig.LeftLowerArm),
                rigView?.Bone(CanonicalRig.LeftHand),
                rigView?.Bone(CanonicalRig.RightLowerArm),
                rigView?.Bone(CanonicalRig.RightHand),
                rigView?.Bone(CanonicalRig.LeftToes),
                rigView?.Bone(CanonicalRig.RightToes));
            cloth.SetThighRests(driver);
            cloth.SetSkinSamples(driver);
            cloth.SetFabricSeams(driver);
            return cloth;
        }

        /// <summary>Lane B507: the name of the node a chain's missing end joint is hung at.</summary>
        internal const string EndNodeName = "ClothEnd";

        /// <summary>Lane B507: the node under <paramref name="last"/> at <paramref name="offset"/> (made once; a driver
        /// built again for the same model reuses it).</summary>
        private static Transform EndNode(Transform last, Vector3 offset)
        {
            for (int c = 0; c < last.childCount; c++)
            {
                var child = last.GetChild(c);
                if (child.name == EndNodeName) { child.localPosition = offset; child.localRotation = Quaternion.identity; return child; }
            }
            var go = new GameObject(EndNodeName);
            go.transform.SetParent(last, false);
            go.transform.localPosition = offset;
            return go.transform;
        }

        /// <summary>
        /// Lane B469: each colliding chain joint's bind-pose place in each thigh's frame. The thigh turns about the hip,
        /// so a joint carried with it keeps its authored side of the thigh however far the leg swings. Read in the hips'
        /// frame (B438), "behind the thigh" lay in front of a thigh swung back, and the leg came through the back of the
        /// wedding dress while running.
        /// </summary>
        private void SetThighRests(StateView3D.BoneDriver driver)
        {
            if (_leftUpperLeg == null && _rightUpperLeg == null) return;
            int n = driver.BoneCount, li = -1, ri = -1;
            for (int b = 0; b < n; b++)
            {
                var t = driver.BoneTransform(b);
                if (t == _leftUpperLeg) li = b;
                else if (t == _rightUpperLeg) ri = b;
            }
            if (li < 0 && ri < 0) return;
            var descs = driver.Descs;
            var rest = new Matrix4x4[n];
            for (int b = 0; b < n; b++)
            {
                Matrix4x4 local = descs[b].RestMatrix;
                int p = descs[b].Parent;
                rest[b] = p >= 0 && p < b ? rest[p] * local : local;
            }
            Matrix4x4 toL = li >= 0 ? rest[li].inverse : Matrix4x4.identity;
            Matrix4x4 toR = ri >= 0 ? rest[ri].inverse : Matrix4x4.identity;
            foreach (var st in _chains)
            {
                if (!Collides(st.Spec)) continue;
                int bones = st.Spec.Bones.Length, joints = st.Transforms.Length;
                var r = new Vector3[joints * 2];
                for (int j = 0; j < joints; j++)
                {
                    Vector3 at = j < bones ? (Vector3)rest[st.Spec.Bones[j]].GetColumn(3)
                        : rest[st.Spec.Bones[bones - 1]].MultiplyPoint3x4(st.Spec.EndOffset);
                    r[2 * j] = li >= 0 ? toL.MultiplyPoint3x4(at) : new Vector3(float.NaN, 0f, 0f);
                    r[2 * j + 1] = ri >= 0 ? toR.MultiplyPoint3x4(at) : new Vector3(float.NaN, 0f, 0f);
                }
                st.RestInThigh = r;
            }
        }


        private static bool Collides(ClothChainSpec spec) => spec.DrapeWithGravity || spec.BodyCollision;

        /// <summary>
        /// Lane B302: builds physics chain specs from a shown model's <see cref="RigMap"/> (<c>Cloth.*</c> and
        /// <c>Hair.*</c> chains, excluding eyelids and chains whose elements overlap mapped canonical bones).
        /// </summary>
        public static List<ClothChainSpec> BuildSpecsFromRigMap(
            StateView3D.BoneDriver driver,
            RigMap shownMap,
            RetargetRig rig,
            bool drapeWithGravity = true,
            float gravity = 98.1f,
            bool ownMotions = true)
        {
            var result = new List<ClothChainSpec>();
            if (shownMap.Chains.Length == 0 || driver.BoneCount == 0) return result;
            var elemToBone = new Dictionary<int, int>(driver.BoneCount);
            for (int i = 0; i < driver.BoneCount; i++)
            {
                int elem = driver.Descs[i].Element;
                if (elem >= 0 && !elemToBone.ContainsKey(elem)) elemToBone[elem] = i;
            }
            int[]? childCount = null;
            for (int ci = 0; ci < shownMap.Chains.Length; ci++)
            {
                var chain = shownMap.Chains[ci];
                string name = chain.Name;
                bool isCloth = name.StartsWith("Cloth", StringComparison.OrdinalIgnoreCase);
                bool isHair = name.StartsWith("Hair", StringComparison.OrdinalIgnoreCase);
                // Lane B534: a tail (Kimahri's nine bones) is posed by its member's own motions; on another member's (the
                // walking model) nothing moves it, so it springs to its authored line and swings with the body
                bool isTail = !ownMotions && name.StartsWith("Tail", StringComparison.OrdinalIgnoreCase);
                if (!isCloth && !isHair && !isTail) continue;
                var elems = chain.Elements;
                if (elems == null || elems.Length < 2) continue;
                // Lane B625: a garment's own legs are posed, never draped
                if (isCloth && GarmentLegsPosed && IsGarmentLeg(shownMap, chain)) continue;
                childCount ??= ChildCounts(driver);
                var bones = ChainBones(driver, rig, elemToBone, childCount, elems, out int missingAt);
                // Lane B507: hair lying on the skull stays with the head (the chain starts where it leaves the skull).
                if (isHair) DropSkullLinks(driver, rig, bones);
                if (isTail)
                {
                    if (bones.Count < 2) continue;
                    result.Add(TailSpec(name, bones.ToArray()));
                    continue;
                }
                // Lane B507: the end element the model lacks becomes the chain's end, from the map's rest joints.
                Vector3 endOffset = missingAt > 0 && bones.Count > 0
                    && driver.Descs[bones[bones.Count - 1]].Element == elems[missingAt - 1]
                    ? MapLocalOffset(chain, missingAt) : Vector3.zero;
                if (bones.Count < (endOffset.sqrMagnitude > 1e-8f ? 1 : 2)) continue;
                // Lane B438: cloth authored standing out (mean link > 50 deg from hanging: the wedding-dress feathers
                // 112 deg, FFX-2 Yuna's hood 61) is an ornament: it springs to its authored shape and collides; only
                // cloth authored hanging (skirt panels 6-37 deg, scarves 32) is draped with gravity.
                bool ornament = isCloth && MeanRestAngleFromDown(chain, elemToBone, bones) > OrnamentAngleDeg;
                // Lane B483: hair is authored where the member's own motions start it (Rikku's scarf tails 60 deg out
                // from her head). Moved by another member's motions nothing poses those bones, so a spring to the
                // authored shape holds them out stiff; there the hair hangs with gravity like a scarf.
                if (isHair && !ownMotions) { isHair = false; isCloth = true; }
                var spec = SpecFor(name, bones.ToArray(), isCloth, ornament, drapeWithGravity, gravity);
                spec.EndOffset = NodeSpace(endOffset);
                result.Add(spec);
                // Lane B469: a cloth chain that starts below a branching joint (the wedding dress's waist joint carries
                // both feather sprays; the map names one) left the joint's other strands rigid beside the one that
                // swings. Each other unnamed strand of that joint, as long as this one, is driven the same way.
                if (isCloth) AddSiblingStrands(driver, rig, shownMap, elemToBone, childCount, elems, bones, result,
                    name, ornament, drapeWithGravity, gravity);
            }
            return result;
        }

        /// <summary>Lane B625 (<c>--no-garment-legs</c> for the before picture): <see cref="IsGarmentLeg"/> chains are left to
        /// the pose.</summary>
        internal static bool GarmentLegsPosed = !GameSettings.Flag("no-garment-legs");

        /// <summary>Lane B625: a joint this close to a leg's axis, in radii of that leg's capsule, is on it. Seymour's robe
        /// legs are at 0.00; the nearest cloth of any other model (the wedding train's first joint) at 0.49.</summary>
        internal const float GarmentLegRadii = 0.25f;

        /// <summary>
        /// Lane B625 (owner, omeg00: Seymour's robe "wild", flipping to one side and back standing still): whether a
        /// <c>Cloth.*</c> chain is a garment's own leg: it starts at the hip on the axis of a thigh and its next joint is on
        /// that leg's axis too. Seymour's robe (c008, c108: Cloth.0 and Cloth.1) is skinned to a second pair of legs inside
        /// his own, which his clips pose. Draped, such a chain was pushed out of the leg it runs inside, and with no authored
        /// side of the leg to go to (<see cref="PushOutCapsule"/>) each push went wherever the joint had drifted.
        /// </summary>
        internal static bool IsGarmentLeg(RigMap map, RigMap.Chain chain)
        {
            var p = chain.RestPositions;
            if (p.Length < 3 || p.Length != chain.Elements.Length) return false;
            return On(CanonicalRig.LeftUpperLeg, CanonicalRig.LeftLowerLeg, CanonicalRig.LeftFoot)
                || On(CanonicalRig.RightUpperLeg, CanonicalRig.RightLowerLeg, CanonicalRig.RightFoot);

            bool On(string upper, string lower, string foot)
            {
                if (!map.TryBone(upper, out var u) || !map.TryBone(lower, out var l) || !map.TryBone(foot, out var f)) return false;
                Vector3 a = u.RestPosition, b = l.RestPosition, c = f.RestPosition;
                // the radii the leg's capsules have (PushOutLeg)
                float thigh = Mathf.Min(Vector3.Distance(a, b) * 0.33f, 1.35f) * GarmentLegRadii;
                float shin = Mathf.Min(Vector3.Distance(b, c) * 0.20f, 0.85f) * GarmentLegRadii;
                return DistToSegment(p[0], a, b) < thigh
                    && (DistToSegment(p[1], a, b) < thigh || DistToSegment(p[1], b, c) < shin);
            }
        }

        /// <summary>
        /// Lane B483: drape specs for the unmapped bone chains that carry cloth skin but are in no rig-map chain. FFX-2
        /// Rikku's two blue strips (c007 bones 32-37 and 64-69, off each shoulder) are authored sticking out sideways and
        /// posed only by her own motions; walking on another member's motions nothing turns them, so they hang here.
        /// A chain is the longest single-child run of unmapped bones through a cloth-skinned one (<paramref name="clothBones"/>,
        /// by driver bone), stopping at mapped bones and bones in <paramref name="taken"/> (the rig-map chains).
        /// </summary>
        /// <param name="ragdoll">Lane B589: specs for a ragdolled body. Lying, the game poses no bone of the model, so a
        /// cloth run the game's match maps (HD Rikku's strips, c107 57-62 and 109-114, take c007's strip elements) is as
        /// still as an unmapped one; only the rig's named body bones (the ragdoll's) stop a run.</param>
        /// <param name="bodyBones">Lane B620: which driver bones skin a vertex that is not cloth
        /// (<see cref="BodySkinnedBones"/>): a run that leads into a limb (<see cref="LeadsIntoLimb"/>) is no cloth. Null:
        /// not known, nothing is left out.</param>
        internal static List<ClothChainSpec> UnmappedClothSpecs(StateView3D.BoneDriver driver, RetargetRig rig,
            bool[] clothBones, ICollection<int> taken, bool ragdoll = false, bool[]? bodyBones = null)
        {
            var result = new List<ClothChainSpec>();
            int n = Math.Min(Math.Min(driver.BoneCount, rig.Bones.Length), clothBones.Length);
            if (n == 0) return result;
            var childCount = ChildCounts(driver);
            var firstChild = new int[n];
            for (int i = 0; i < n; i++) firstChild[i] = -1;
            for (int i = 0; i < n; i++)
            {
                int p = driver.Descs[i].Parent;
                if (p >= 0 && p < n && firstChild[p] < 0) firstChild[p] = i;
            }
            var named = ragdoll ? new HashSet<int>(rig.ByName.Values) : null;
            bool Free(int b) => b >= 0 && b < n && (named != null ? !named.Contains(b) : rig.Bones[b].Slot < 0) && !taken.Contains(b);
            var used = new bool[n];
            for (int b = 0; b < n; b++)
            {
                if (!clothBones[b] || used[b] || !Free(b)) continue;
                int root = b;
                for (int p = driver.Descs[root].Parent; Free(p) && !used[p] && childCount[p] == 1; p = driver.Descs[p].Parent)
                    root = p;
                var bones = new List<int>(8);
                for (int cur = root; Free(cur) && !used[cur]; cur = childCount[cur] == 1 ? firstChild[cur] : -1)
                {
                    bones.Add(cur);
                    used[cur] = true;
                    if (bones.Count >= 32) break;
                }
                float length = 0f;
                for (int k = 1; k < bones.Count; k++) length += ((Vector3)driver.Descs[bones[k]].RestPose.Position).magnitude;
                if (bones.Count < 3 || length < 1e-3f) continue;
                // Lane B507: a run that leads into a mapped bone is skeleton between two canonical bones, not cloth. FFX-2
                // Rikku's foot joints 12-14 run from RightFoot to RightToes and carry boot skin; draped, they swung her
                // toes across her other foot 35 times a minute in the idle.
                if (LeadsIntoMapped(driver, rig, bones, n, named)) continue;
                // Lane B620 (owner report 1724_omeg00): nor is one that leads into a limb. Auron's arm tucked in his coat
                // (c003 98-101, c103 163-166) is on no canonical bone and a coat strap is skinned to its shoulder; draped,
                // his upper arm swung down and the hand came out of the coat at his hip.
                if (bodyBones != null && LeadsIntoLimb(driver, bones, clothBones, bodyBones, n)) continue;
                // Lane B507: loose hair locks under the head (FFX-2 Rikku's 80-83, on her skull) stay with the head
                // until they leave the skull, as rig-map hair does.
                if (UnderHead(driver, rig, bones[0]))
                {
                    // Lane B589: a ragdoll's hair rides its skull's body, as its face does (RagdollPlan's skull group)
                    if (named != null) continue;
                    DropSkullLinks(driver, rig, bones);
                    if (bones.Count < 2) continue;
                }
                result.Add(new ClothChainSpec
                {
                    Name = "Cloth.unmapped." + bones[0],
                    Bones = bones.ToArray(),
                    Mode = ClothMode.Physics,
                    DrapeWithGravity = true,
                    OutwardBias = 0.12f,
                    Gravity = 98.1f,
                    Stiffness = 5.5f,
                    Drag = 0.25f,
                    MaxAngleDeg = 75f,
                });
            }
            return result;
        }

        /// <summary>Lane B507: whether a bone of <paramref name="run"/> has a mapped canonical bone as a child.</summary>
        private static bool LeadsIntoMapped(StateView3D.BoneDriver driver, RetargetRig rig, List<int> run, int n,
            HashSet<int>? named = null)
        {
            for (int b = 0; b < n; b++)
                if ((named != null ? named.Contains(b) : rig.Bones[b].Slot >= 0) && run.Contains(driver.Descs[b].Parent)) return true;
            return false;
        }

        /// <summary>
        /// Lane B620: whether <paramref name="run"/> carries a limb: the bones hanging below it (a hand and its fingers)
        /// skin the body and no cloth. A strip ends in its tip, and a garment that branches has cloth on its branches.
        /// </summary>
        private static bool LeadsIntoLimb(StateView3D.BoneDriver driver, List<int> run, bool[] clothBones, bool[] bodyBones, int n)
        {
            var below = new bool[n];
            bool body = false;
            for (int b = 0; b < n; b++)
            {
                int p = driver.Descs[b].Parent; // parents come first
                if (p < 0 || p >= n || run.Contains(b) || !(below[p] || run.Contains(p))) continue;
                below[b] = true;
                if (clothBones[b]) return false;
                body |= b < bodyBones.Length && bodyBones[b];
            }
            return body;
        }

        /// <summary>
        /// Lane B483: which driver bones skin a vertex of a cloth submesh (<see cref="ClassicLibrary.Part.ClothSubmeshes"/>)
        /// of <paramref name="parts"/>. Read once when a walker is set up; unreadable meshes add nothing.
        /// </summary>
        internal static bool[] ClothSkinnedBones(IReadOnlyList<ClassicLibrary.Part> parts, StateView3D.BoneDriver driver) =>
            SkinnedBones(parts, driver, cloth: true);

        /// <summary>Lane B620: as <see cref="ClothSkinnedBones"/>, the bones that skin a vertex of any other submesh.</summary>
        internal static bool[] BodySkinnedBones(IReadOnlyList<ClassicLibrary.Part> parts, StateView3D.BoneDriver driver) =>
            SkinnedBones(parts, driver, cloth: false);

        private static bool[] SkinnedBones(IReadOnlyList<ClassicLibrary.Part> parts, StateView3D.BoneDriver driver, bool cloth)
        {
            var result = new bool[driver.BoneCount];
            var index = new Dictionary<Transform, int>(driver.BoneCount);
            for (int i = 0; i < driver.BoneCount; i++)
            {
                var t = driver.BoneTransform(i);
                if (t != null && !index.ContainsKey(t)) index[t] = i;
            }
            var tris = new List<int>();
            for (int pi = 0; pi < parts.Count; pi++)
            {
                var part = parts[pi];
                if ((cloth && part.ClothSubmeshes == null) || part.Mesh == null || !part.Mesh.isReadable) continue;
                if (part.Renderer is not SkinnedMeshRenderer skin) continue;
                var bones = skin.bones;
                var weights = part.Mesh.boneWeights;
                if (weights.Length == 0) continue;
                for (int sm = 0; sm < part.Mesh.subMeshCount; sm++)
                {
                    if ((part.ClothSubmeshes != null && sm < part.ClothSubmeshes.Length && part.ClothSubmeshes[sm]) != cloth) continue;
                    tris.Clear();
                    part.Mesh.GetTriangles(tris, sm);
                    foreach (int v in tris)
                    {
                        if (v >= weights.Length) continue;
                        var w = weights[v];
                        Mark(w.boneIndex0, w.weight0); Mark(w.boneIndex1, w.weight1);
                        Mark(w.boneIndex2, w.weight2); Mark(w.boneIndex3, w.weight3);
                    }
                }
                void Mark(int bi, float weight)
                {
                    if (weight <= 0f || bi < 0 || bi >= bones.Length || bones[bi] == null) return;
                    if (index.TryGetValue(bones[bi], out int d)) result[d] = true;
                }
            }
            return result;
        }

        private static void AddSiblingStrands(StateView3D.BoneDriver driver, RetargetRig rig, RigMap shownMap,
            Dictionary<int, int> elemToBone, int[] childCount, int[] elems, List<int> bones, List<ClothChainSpec> result,
            string name, bool ornament, bool drapeWithGravity, float gravity)
        {
            int joint = driver.Descs[bones[0]].Parent;
            if (joint < 0 || Array.IndexOf(elems, driver.Descs[joint].Element) < 0) return;
            if (!CarriesOtherStrand(driver, childCount, joint, bones[0])) return;
            int sibling = 0;
            for (int b = 0; b < driver.BoneCount; b++)
            {
                if (b == bones[0] || driver.Descs[b].Parent != joint || SlotOf(rig, b) >= 0) continue;
                var strand = Strand(driver, rig, childCount, b, bones.Count);
                // Same shape only: as many links, and ending where the named strand ends (a leaf when it is one).
                int end = strand[strand.Count - 1], namedEnd = bones[bones.Count - 1];
                if (strand.Count != bones.Count || (childCount[end] == 0) != (childCount[namedEnd] == 0)
                    || NamedOrDriven(shownMap, elemToBone, result, strand)) continue;
                result.Add(SpecFor($"{name}.{++sibling}", strand.ToArray(), true, ornament, drapeWithGravity, gravity));
            }
        }

        /// <summary>Whether any bone of <paramref name="strand"/> is in another rig-map chain or already driven.</summary>
        private static bool NamedOrDriven(RigMap map, Dictionary<int, int> elemToBone, List<ClothChainSpec> result,
            List<int> strand)
        {
            foreach (var spec in result)
                foreach (int b in spec.Bones)
                    if (strand.Contains(b)) return true;
            foreach (var chain in map.Chains)
                foreach (int e in chain.Elements)
                    if (elemToBone.TryGetValue(e, out int b) && strand.Contains(b)) return true;
            return false;
        }

        private static int SlotOf(RetargetRig rig, int bone) => bone < rig.Bones.Length ? rig.Bones[bone].Slot : -1;

        /// <summary>Lane B469: the unbranched run of unmapped bones from <paramref name="start"/>, at most
        /// <paramref name="max"/> long (the sibling strand of a chain under the same branching joint).</summary>
        private static List<int> Strand(StateView3D.BoneDriver driver, RetargetRig rig, int[] childCount, int start, int max)
        {
            var strand = new List<int>(max) { start };
            int cur = start;
            while (strand.Count < max && cur < childCount.Length && childCount[cur] == 1)
            {
                int next = -1;
                for (int b = cur + 1; b < driver.BoneCount; b++)
                    if (driver.Descs[b].Parent == cur) { next = b; break; }
                if (next < 0 || SlotOf(rig, next) >= 0) break;
                strand.Add(next);
                cur = next;
            }
            return strand;
        }

        private static ClothChainSpec SpecFor(string name, int[] bones, bool isCloth, bool ornament, bool drapeWithGravity,
            float gravity)
        {
            bool spring = !isCloth || ornament;
            return new ClothChainSpec
            {
                Name = name,
                Bones = bones,
                Mode = ClothMode.Physics,
                DrapeWithGravity = drapeWithGravity && isCloth && !ornament,
                BodyCollision = ornament,
                OutwardBias = 0.12f,
                Gravity = spring ? HairGravity : gravity,
                Stiffness = ornament ? OrnamentStiffness : isCloth ? 5.5f : HairStiffness,
                Drag = isCloth ? 0.25f : 0.28f,
                MaxAngleDeg = isCloth && !ornament ? 75f : 45f,
                HairSpring = spring,
                DampingRatio = HairDampingRatio,
                Inertia = HairInertia,
            };
        }

        /// <summary>Lane B442: hair spring settings for replacement models, in model units (FFX-2 Rikku is about 14 tall,
        /// like the party; her HD hair profile's back chain is 40 / .70 / 5.5).</summary>
        internal const float HairStiffness = 40f, HairDampingRatio = .6f, HairGravity = 5.5f, HairInertia = .3f;

        /// <summary>
        /// Lane B534: a tail on another member's motions. A heavy spring to its authored line (it never hangs straight
        /// down like cloth) that lags the body (more inertia than hair) and swings at most 35 degrees from that line.
        /// </summary>
        internal static ClothChainSpec TailSpec(string name, int[] bones) => new ClothChainSpec
        {
            Name = name,
            Bones = bones,
            Mode = ClothMode.Physics,
            Gravity = TailGravity,
            Stiffness = TailStiffness,
            Drag = 0.3f,
            MaxAngleDeg = 35f,
            HairSpring = true,
            DampingRatio = TailDampingRatio,
            Inertia = TailInertia,
            RestFromPose = true,
        };

        /// <summary>Lane B534: the tail is held up by its own muscle, so gravity only sags it a little (with hair's
        /// gravity the links' sag adds up and a five-link tail hangs half its length).</summary>
        internal const float TailStiffness = 60f, TailDampingRatio = .8f, TailInertia = .6f,
            TailGravity = 1.5f;

        /// <summary>Lane B438: a cloth chain whose authored links point on average more than this far from hanging
        /// straight down is an ornament (springs to its authored shape), not a drape.</summary>
        internal const float OrnamentAngleDeg = 50f, OrnamentStiffness = 60f;

        /// <summary>Mean angle (degrees) from straight down of the rig map's rest links that the chain keeps, from the
        /// map's game-space joint positions (y down). 0 when the map has no rest positions.</summary>
        internal static float MeanRestAngleFromDown(RigMap.Chain chain, Dictionary<int, int> elemToBone, List<int> bones)
        {
            var pos = chain.RestPositions;
            if (pos.Length != chain.Elements.Length) return 0f;
            float sum = 0f;
            int n = 0;
            for (int k = 1; k < pos.Length; k++)
            {
                if (!elemToBone.TryGetValue(chain.Elements[k - 1], out int a)
                    || !elemToBone.TryGetValue(chain.Elements[k], out int b)) continue;
                int ia = bones.IndexOf(a);
                if (ia < 0 || bones.IndexOf(b) <= ia) continue;
                Vector3 d = pos[k] - pos[k - 1];
                float l = d.magnitude;
                if (l < 1e-5f) continue;
                sum += Mathf.Acos(Mathf.Clamp(d.y / l, -1f, 1f)) * Mathf.Rad2Deg;
                n++;
            }
            return n > 0 ? sum / n : 0f;
        }

        /// <summary>
        /// Lane B438: whether <paramref name="joint"/> also carries another strand (a child other than
        /// <paramref name="next"/> that has children of its own), so a chain turning it would drag that strand along
        /// (the wedding dress's waist joint carries both feather sprays). Single-joint leaves (FFX-2 Yuna's hair locks)
        /// do not count: they ride with the joint as one piece.
        /// </summary>
        private static bool CarriesOtherStrand(StateView3D.BoneDriver driver, int[] childCount, int joint, int next)
        {
            if (joint >= childCount.Length || childCount[joint] < 2) return false;
            for (int b = 0; b < driver.BoneCount; b++)
                if (b != next && driver.Descs[b].Parent == joint && b < childCount.Length && childCount[b] > 0) return true;
            return false;
        }

        private static int[] ChildCounts(StateView3D.BoneDriver driver)
        {
            var counts = new int[driver.BoneCount];
            for (int i = 0; i < driver.BoneCount; i++)
            {
                int p = driver.Descs[i].Parent;
                if (p >= 0 && p < counts.Length) counts[p]++;
            }
            return counts;
        }

        /// <summary>
        /// Lane B442: the driver bones of one rig-map chain, root first. A chain stops at an element the model lacks, at a
        /// mapped canonical bone, or at an element that does not hang below the one before. Unlisted unmapped joints in
        /// between (FFX-2 Rikku's ponytail pivot 94 between 75 and 95; 110 between 91 and 111) join the chain; when the
        /// chain's root is a branching joint (75 carries five locks), the chain starts at the pivot instead, so the other
        /// locks stay still. Without this the whole ponytail was dropped (chain of one bone).
        /// </summary>
        internal static List<int> ChainBones(StateView3D.BoneDriver driver, RetargetRig rig,
            Dictionary<int, int> elemToBone, int[] childCount, int[] elems)
            => ChainBones(driver, rig, elemToBone, childCount, elems, out _);

        /// <param name="missingAt">Lane B507: the index in <paramref name="elems"/> of the element the model lacks that
        /// ended the chain right after its last bone (FFX-2 Yuna's skirt panels end at an element the glb does not carry),
        /// or -1.</param>
        internal static List<int> ChainBones(StateView3D.BoneDriver driver, RetargetRig rig,
            Dictionary<int, int> elemToBone, int[] childCount, int[] elems, out int missingAt)
        {
            missingAt = -1;
            var bones = new List<int>(elems.Length + 2);
            var path = new List<int>(4);
            for (int k = 0; k < elems.Length; k++)
            {
                if (!elemToBone.TryGetValue(elems[k], out int bi))
                {
                    if (bones.Count > 0) missingAt = k;
                    break;
                }
                if (bi < rig.Bones.Length && rig.Bones[bi].Slot >= 0) break;
                if (bones.Count > 0)
                {
                    int last = bones[bones.Count - 1];
                    int p = driver.Descs[bi].Parent;
                    path.Clear();
                    while (p >= 0 && p != last && path.Count < 4
                        && !(p < rig.Bones.Length && rig.Bones[p].Slot >= 0)
                        && Array.IndexOf(elems, driver.Descs[p].Element) < 0)
                    {
                        path.Add(p);
                        p = driver.Descs[p].Parent;
                    }
                    if (p != last) break;
                    if (path.Count > 0)
                    {
                        path.Reverse();
                        if (bones.Count == 1 && last < childCount.Length && childCount[last] > 1) bones.Clear();
                        bones.AddRange(path);
                    }
                }
                bones.Add(bi);
            }
            // Lane B438: never turn a joint that carries another strand; the chain starts at its child instead.
            if (bones.Count >= 3 && CarriesOtherStrand(driver, childCount, bones[0], bones[1])) bones.RemoveAt(0);
            return bones;
        }

        /// <summary>
        /// Lane B507: hair whose joints lie on the skull (within <see cref="SkullHugRadii"/> skull radii of the head
        /// joint, the skull taken as <see cref="SkullRadiusOfHeight"/> of the head's height above the toes) is hair lying
        /// on the head, not hanging from it: it stays with the head. The chain starts at the first joint past the last
        /// one on the skull, so only hair that has left the skull turns. FFX-2 Yuna's Hair.0 is [13, 20] (0 and 1.24 from
        /// her head joint; 13 carries the seven locks of her crown): draped on another member's motions it swung her
        /// crown 0.29-0.91 of the head's radius. Rikku's temple locks (1.4-1.9 from the head) lifted hers 2.0 radii,
        /// and her ponytail runs over the back of her skull (95-97, 1.75-1.94) before it hangs from 98.
        /// </summary>
        internal static void DropSkullLinks(StateView3D.BoneDriver driver, RetargetRig rig, List<int> bones)
        {
            if (bones.Count == 0) return;
            var rest = RestGlobals(driver);
            if (!SkullOf(driver, rig, rest, out Vector3 head, out float reach, out Vector3 up)) return;
            float skull = reach / SkullHugRadii;
            float below = SkullLowDepth * skull;
            int last = -1;
            for (int i = 0; i < bones.Count; i++)
            {
                Vector3 off = (Vector3)rest[bones[i]].GetColumn(3) - head;
                // Lane B577 (owner report 1716_znkd06: Rikku's braids "still don't act like hair"): the hug margin
                // (SkullHugRadii) is for hair lying over the crown; a quarter of a skull radius under the head joint and lower,
                // a joint is on the head only inside the skull itself. c007's braid joint 83 (1.80 from the head joint,
                // 0.80 under it, skull 1.61) was held rigid with the head and left the braid one short link to swing.
                float d2 = off.sqrMagnitude;
                bool low = Vector3.Dot(off, up) < -below;
                if (d2 <= (low ? skull * skull : reach * reach)) last = i;
            }
            if (last >= 0) bones.RemoveRange(0, last + 1);
        }

        /// <summary>Lane B507: whether <paramref name="bone"/> hangs below the canonical head bone.</summary>
        internal static bool UnderHead(StateView3D.BoneDriver driver, RetargetRig rig, int bone)
        {
            if (!rig.ByName.TryGetValue(CanonicalRig.Head, out int head) || head < 0) return false;
            for (int p = bone < driver.BoneCount ? driver.Descs[bone].Parent : -1, guard = 0; p >= 0 && guard < 256;
                 p = driver.Descs[p].Parent, guard++)
                if (p == head) return true;
            return false;
        }

        /// <summary>Lane B507: the head joint's rest place and the reach of the skull round it
        /// (<see cref="SkullHugRadii"/> × <see cref="SkullRadiusOfHeight"/> × the head joint's height above the toes).</summary>
        private static bool SkullOf(StateView3D.BoneDriver driver, RetargetRig rig, Matrix4x4[] rest, out Vector3 head,
            out float reach, out Vector3 up)
        {
            head = default;
            reach = 0f;
            up = Vector3.up;
            if (!rig.ByName.TryGetValue(CanonicalRig.Head, out int hb) || hb < 0 || hb >= rest.Length) return false;
            head = rest[hb].GetColumn(3);
            up = rig.Bones.Length > 0 && rig.ByName.TryGetValue(CanonicalRig.Hips, out int hips) && hips >= 0
                && hips < rest.Length ? (head - (Vector3)rest[hips].GetColumn(3)).normalized : Vector3.up;
            float low = float.PositiveInfinity;
            foreach (var name in Feet)
                if (rig.ByName.TryGetValue(name, out int f) && f >= 0 && f < rest.Length)
                    low = Mathf.Min(low, Vector3.Dot((Vector3)rest[f].GetColumn(3) - head, up));
            if (!float.IsFinite(low) || low >= 0f) return false;
            reach = SkullHugRadii * SkullRadiusOfHeight * -low;
            return reach > 1e-4f;
        }

        private static readonly string[] Feet =
            { CanonicalRig.LeftToes, CanonicalRig.RightToes, CanonicalRig.LeftFoot, CanonicalRig.RightFoot };

        /// <summary>Lane B507: a skull's radius as a share of the head joint's height above the toes (head skin p90: FFX-2
        /// Yuna 1.54 of 14.5, Rikku 1.67 of 14.1, FFX Yuna 1.83 of 14.0, Rikku 1.88 of 14.0).</summary>
        internal const float SkullRadiusOfHeight = 0.115f;

        /// <summary>Lane B507: hair joints within this many skull radii of the head joint lie on the skull.</summary>
        internal const float SkullHugRadii = 1.2f;

        /// <summary>Lane B577: this many skull radii under the head joint and lower, a hair joint is on the head only inside
        /// the skull (not the hug margin).</summary>
        internal const float SkullLowDepth = 0.25f;

        private static Matrix4x4[] RestGlobals(StateView3D.BoneDriver driver)
        {
            int n = driver.BoneCount;
            var descs = driver.Descs;
            var rest = new Matrix4x4[n];
            for (int b = 0; b < n; b++)
            {
                Matrix4x4 local = descs[b].RestMatrix;
                int p = descs[b].Parent;
                rest[b] = p >= 0 && p < b ? rest[p] * local : local;
            }
            return rest;
        }

        /// <summary>
        /// Lane B507: the rest offset of the chain's element <paramref name="k"/> from element k - 1, in k - 1's frame, from
        /// the rig map's game-space rest joints (equal to the glb's local translation where the model carries the
        /// joint). Zero when the map has no rest joints.
        /// </summary>
        internal static Vector3 MapLocalOffset(RigMap.Chain chain, int k)
        {
            if (k <= 0 || k >= chain.Elements.Length || chain.RestPositions.Length != chain.Elements.Length
                || chain.RestRotations.Length != chain.Elements.Length) return Vector3.zero;
            Quaternion r = chain.RestRotations[k - 1];
            if (!(r.x * r.x + r.y * r.y + r.z * r.z + r.w * r.w > 1e-8f)) return Vector3.zero;
            Vector3 v = Quaternion.Inverse(Quaternion.Normalize(r)) * (chain.RestPositions[k] - chain.RestPositions[k - 1]);
            return IsFinite(v) ? v : Vector3.zero;
        }

        /// <summary>Lane B507: a <see cref="MapLocalOffset"/> in the drawn node's local frame (ClothChainCensusTests checks it
        /// equals the node's rest translation for every chain element the model carries).</summary>
        internal static Vector3 NodeSpace(Vector3 mapLocal) => RigMap.NodeOffset(mapLocal);

        /// <summary>
        /// Finds every unmapped chain of 2+ bones hanging off a mapped ancestor (parents-first bone list).
        /// </summary>
        public static List<ClothChainSpec> Discover(StateView3D.BoneDriver driver, RetargetRig rig)
        {
            int n = Math.Min(driver.BoneCount, rig.Bones.Length);
            var children = new List<int>[n];
            for (int i = 0; i < n; i++)
            {
                int p = rig.Bones[i].Parent;
                if (p >= 0 && p < n) (children[p] ??= new List<int>(2)).Add(i);
            }
            var result = new List<ClothChainSpec>();
            var visited = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (visited[i] || rig.Bones[i].Slot >= 0) continue;
                int p = rig.Bones[i].Parent;
                // Root of an unmapped subtree: either rootless or its direct parent is mapped
                if (p >= 0 && rig.Bones[p].Slot < 0) continue;
                string rootName = driver.BoneTransform(i)?.name ?? "";
                if (!IsAutoClothBone(rootName)) continue;
                // Walk linear chains of unmapped cloth/hair/tail bones (skip single leaf markers)
                var chain = new List<int>(6);
                int cur = i;
                while (cur >= 0 && !visited[cur] && rig.Bones[cur].Slot < 0)
                {
                    visited[cur] = true;
                    chain.Add(cur);
                    var ch = children[cur];
                    int next = -1;
                    if (ch != null)
                    {
                        for (int k = 0; k < ch.Count; k++)
                            if (rig.Bones[ch[k]].Slot < 0) { next = ch[k]; break; }
                    }
                    cur = next;
                }
                if (chain.Count < 2) continue;
                string chainName = ClassifyChainName(rootName, result.Count);
                result.Add(new ClothChainSpec
                {
                    Name = chainName,
                    Bones = chain.ToArray(),
                    Mode = ClothMode.Physics,
                });
            }
            return result;
        }

        /// <summary>
        /// Whether a bone name belongs to an automatically discovered cloth/hair/tail chain (excludes structural
        /// anatomy such as unmapped toes, fingers, shoulders, jaw or head-top markers).
        /// </summary>
        internal static bool IsAutoClothBone(string boneName)
        {
            if (string.IsNullOrEmpty(boneName)) return false;
            return boneName.StartsWith("Tail", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Hair", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Cloth", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Skirt", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Cape", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Scarf", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Ribbon", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Tassel", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Braid", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Ponytail", StringComparison.OrdinalIgnoreCase);
        }

        private static string ClassifyChainName(string boneName, int index)
        {
            if (boneName.StartsWith("Hair", StringComparison.OrdinalIgnoreCase)) return $"Hair.{index}";
            if (boneName.StartsWith("Cloth", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Skirt", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Cape", StringComparison.OrdinalIgnoreCase)
                || boneName.StartsWith("Scarf", StringComparison.OrdinalIgnoreCase)) return $"Cloth.{index}";
            if (boneName.StartsWith("Tail", StringComparison.OrdinalIgnoreCase)) return $"Hair.{boneName}";
            return $"Chain.{index}";
        }

        /// <summary>Resets spring history so the next tick snaps cleanly to rest without velocity spikes.</summary>
        public void Reset()
        {
            // Lane B585: a drawing lift still on comes off first (a pooled actor is not ticked again until it is reused)
            UnliftForDraw();
            for (int c = 0; c < _chains.Length; c++) _chains[c].Initialized = false;
            _canRest = _held = _realFloor = _drawnPending = false;
            _gripPrimed = _liftHeld = _noted = false;
            LastMaxAngleDeg = 0f;
        }

        /// <summary>
        /// Steps all chains for this drawn frame. Call after <c>PoseBatch.Execute</c> (and after <c>AfterActors</c> so
        /// ragdoll transforms are current). Zero allocations.
        /// </summary>
        public void Tick(Actor? actor, ushort slot, float dt, float alpha, bool cut,
            Effects.ClothView? clothView, Transform? actorRoot) =>
            Tick(actor, slot, dt, alpha, cut, clothView, actorRoot, Rooms3D.WalkMeshFloor.Reading, Rooms3D.DrawnFloor.Reading);

        internal void Tick(Actor? actor, ushort slot, float dt, float alpha, bool cut,
            Effects.ClothView? clothView, Transform? actorRoot, bool readingWalk, bool readingDrawn)
        {
            // Lane B585: last frame's drawing lift comes off first: nothing below reads the lifted joints
            UnliftForDraw();
            LastMaxAngleDeg = 0f;
            LastMaxDrapeAngleDeg = 0f;
            LastMeanDrapeAngleDeg = 0f;
            _drapeSum = 0f;
            _drapeLinks = 0;
            LastFloorContacts = 0;
            LastFloorLifts = 0;
            if (++_floorTick == 0) _floorTick = 1;
            // Lane B514: the floor under the character's feet (the root stands on it), once a tick for every chain
            _hasFloor = _hasDrape && actorRoot != null && Rooms3D.WalkFloor.TryPlaneUnder(actorRoot.position, out _floor);
            // Both floor readers are asynchronous. Until they publish, a train would start
            // buried its entire free length below the feet. Do not integrate that as a fall.
            bool secondFloor = _drawnPending && Rooms3D.WalkFloor.HasDrawn && actorRoot != null
                && (actorRoot.position - _standAt).sqrMagnitude < 0.0001f && actorRoot.rotation == _standRotation;
            bool firstFloor = _hasFloor && (!_realFloor || secondFloor) && !ContinueFromPose;
            _drawnPending = readingDrawn && (!_realFloor || cut || (_drawnPending && actorRoot != null
                && (actorRoot.position - _standAt).sqrMagnitude < 0.0001f && actorRoot.rotation == _standRotation));
            _realFloor = _hasFloor || (_realFloor && !cut);
            if (!_hasFloor && _seams != null && FabricSeams && actorRoot != null && !Rooms3D.WalkFloor.Off
                && (readingWalk || readingDrawn))
            {
                _floor = new Plane(Vector3.up, actorRoot.position);
                _hasFloor = true;
            }
            // Lane B577: a ragdoll's root lies on the ground it fell on (RagdollDirector puts it at the body's floor), so
            // where no walk floor is published (a battle) that ground is the floor its cloth rests on.
            bool ragdolled = Ragdolled && RagdollAware;
            if (!_hasFloor && ragdolled && _hasDrape && actorRoot != null)
            {
                // RagdollDirector puts the root at (hips.x, body.Floor, hips.z): this plane is the arena floor, not the hips.
                _floor = new Plane(Vector3.up, actorRoot.position);
                _hasFloor = true;
            }
            _ragdollStep = ragdolled;
            if (ragdolled && actorRoot != null) _floorAnchor = actorRoot.position;
            // Lane B577 (maca01): each link rests on the walk floor under its own tip; the triangles within the cloth's
            // reach of the root, gathered again only when the root has moved. The plane under the root alone, carried out to a train's edge
            // several units away, ran under the walk mesh there, and the under-floor pass hid the edge it let sink.
            if (_hasFloor && !ragdolled && actorRoot != null)
            {
                Vector3 at = actorRoot.position;
                float reach = ClothReach();
                if (_nearVersion != Rooms3D.WalkFloor.Version || reach > _nearReach * 0.8f
                    || (at - _nearAt).sqrMagnitude > _nearReach * _nearReach * (0.25f * 0.25f))
                {
                    // gathered a quarter wider than the cloth reaches, so the root can move that far before a regather
                    _nearReach = reach * 1.25f;
                    _nearAt = at;
                    _nearVersion = Rooms3D.WalkFloor.Version;
                    // Lane B616: with the floor of a slope up behind her, which only a link lying up that slope may use
                    float climb = SlopeFloor ? MaxClimb : 0f;
                    _nearCount = Rooms3D.WalkFloor.GatherNear(at, _nearReach, _nearReach, ref _nearTris, climb);
                    _stairCount = 0;
                    if (SlopeFloor) SetStairsApart(MeanScale(actorRoot));
                    _nearGrid.Build(_nearTris, _nearCount, at.y + Rooms3D.WalkFloor.StepUp);
                    _drawnTopValid = Rooms3D.WalkFloor.DrawnTopNear(at, _nearReach, _nearReach, climb, out _drawnTop, out bool sloped);
                    _slopedGather = SlopeFloor && (sloped || _nearGrid.Sloped || _stairCount > 0);
                    if (_slopedGather) MeasureGround(at, MeanScale(actorRoot));
                    _nearGather++;
                }
                _nearTopAboveRoot = float.NegativeInfinity;
                for (int i = 0; i < _nearCount; i++)
                    if (!_nearGrid.High(i))
                        _nearTopAboveRoot = Mathf.Max(_nearTopAboveRoot, _floor.GetDistanceToPoint(_nearTris[i]));
                // Lane B585: the drawn floor near the root (its still part from the gather, its moving pieces now)
                _drawnNear = _drawnTopValid;
                _movingNear = false;
                if (_drawnTopValid) _nearTopAboveRoot = Mathf.Max(_nearTopAboveRoot, _floor.GetDistanceToPoint(_drawnTop));
                if (Rooms3D.WalkFloor.DrawnMovingTopNear(_nearAt, _nearReach, _nearReach, out var moving))
                {
                    _drawnNear = _movingNear = true;
                    _nearTopAboveRoot = Mathf.Max(_nearTopAboveRoot, _floor.GetDistanceToPoint(moving));
                }
                // Lane B616: a moving piece near may be a slope: each link looks (OnSlope)
                _slopedNear = _slopedGather || (SlopeFloor && _movingNear);
            }
            else
            {
                // no walk floor or a ragdoll (its root's own plane): drop the gather so it is redone when needed
                _nearCount = _stairCount = 0;
                _nearVersion = -1;
                _nearTopAboveRoot = float.NegativeInfinity;
                _drawnNear = _drawnTopValid = _slopedNear = _movingNear = false;
            }
            _slopeLinks = LastSlopeSurveys = 0;
            _stand = _floor;
            _carry = false;
            // The caller clamps game time to MaxStepSeconds (a gap above ClothTeleportSeconds still holds). A 0.05 s
            // cap here ran the cloth at three quarters of game time at x4/60 fps and half at x4/30 fps.
            float stepDt = Mathf.Clamp(dt, 0f, MaxStepSeconds);
            _stepDt = stepDt;
            _seedSheet = _seams != null && TrackStand(actorRoot, stepDt, cut || firstFloor);
            if (cut || _seedSheet || !_slopedNear) _noted = false;
            if (_hasDrape)
            {
                SnapshotBody();
                float reach = 2f * stepDt * (_hipsBone != null ? MeanScale(_hipsBone) : 1f);
                _armsStill = !SprayPushOld && !_ragdollStep && _leftHand != null && _rightHand != null
                    && !cut && stepDt > 1e-6f && (_pLHand - _lastLHand).sqrMagnitude < reach * reach
                    && (_pRHand - _lastRHand).sqrMagnitude < reach * reach;
                _lastLHand = _pLHand;
                _lastRHand = _pRHand;
            }
            LastSeamMove = 0f;
            // Lane B577: a ragdoll's body lying still (its hips and chest hardly move this step)
            _bodyStill = false;
            if (_ragdollStep && _hipsBone != null && _chestBone != null && stepDt > 1e-6f)
            {
                float bodyScale = _hipsBone.lossyScale.magnitude / Mathf.Sqrt(3f);
                if (bodyScale < 1e-5f || !float.IsFinite(bodyScale)) bodyScale = 1f;
                float moved = Mathf.Max((_pHips - _lastHips).magnitude, (_pChest - _lastChest).magnitude) / stepDt;
                _bodyStill = _hasLastBody && moved < RagdollStillBodySpeed * bodyScale;
            }
            _hasLastBody = _ragdollStep && _hipsBone != null && _chestBone != null;
            _lastHips = _pHips;
            _lastChest = _pChest;
            ClothMode? globalOverride = ClothModes.Override;
            var stepped = _skinStepped;

            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (st.LinkCount == 0 || st.Transforms[0] == null) continue;
                if (stepped != null) stepped[c] = false;
                if (_seamStepped != null) _seamStepped[c] = false;
                ClothMode mode = globalOverride ?? st.Spec.Mode;
                if (mode == ClothMode.Off)
                {
                    st.Initialized = false;
                    if (st.OnSeam) _held = false;
                    continue;
                }

                if (mode == ClothMode.Game && TryStepGameCloth(st, actor, slot, alpha, clothView, actorRoot))
                {
                    RigReadAudit.NoteClothChain(gameMode: true);
                    continue;
                }

                // Physics mode (or Game mode fallback when actor has no active PS2 cloth segments):
                if (st.Spec.RestFromPose) CapturePoseRest(st);
                if (JumpTrace > 0f) JumpSnap(st, 1);
                StepPhysics(st, stepDt, cut || (_seedSheet && st.OnSeam), mode == ClothMode.Game ? clothView : null, slot, alpha);
                if (JumpTrace > 0f) JumpSnap(st, 2);
                if (st.Spec.RestFromPose) MarkWritten(st);
                RigReadAudit.NoteClothChain(gameMode: mode == ClothMode.Game && clothView != null);
                if (stepped != null) stepped[c] = Collides(st.Spec);
                if (_seamStepped != null) _seamStepped[c] = true;
            }
            // Lane B594: the panels that share skin are one sheet: before the skin and floor passes, which keep the cloth
            // out of the legs and the ground wherever the seams put it. Only this pass keeps its moves as velocity, and
            // not on a cut (the chains were just snapped).
            bool seams = SeamsThisTick(stepDt) || _seedSheet;
            if (seams) SolveFabricSeams(stepDt, keepVelocity: !cut && !_seedSheet);
            if (stepped != null && stepDt > 1e-6f && SkinLegs)
            {
                CollideSkin();
                // Lane B594: the skin pass turns each panel's links on their own; the sheet is joined again (positions
                // only, as the skin pass moves them)
                if (seams) SolveFabricSeams(stepDt, keepVelocity: false);
            }
            if (JumpTrace > 0f)
                for (int c = 0; c < _chains.Length; c++)
                    if (_chains[c].JumpAt != null && _chains[c].Transforms[0] != null) JumpSnap(_chains[c], 3);
            // Lane B585 (owner, hiku19: the train "flickering a lot and clips into the ground a lot"): the floor held only
            // the Verlet substep. A cut snapped the chain to hanging straight down, a sleeping ragdoll's chain, a paused
            // frame whose root moved and the skin pass's turns all left joints under the floor for the frames they drew.
            if (_hasFloor && FloorEveryPath && RestFloor)
            {
                RestOnFloor();
                // Lane B616: a train lying still on uneven ground is held where it lies
                bool grip = _slopeLinks > 0 && stepDt > 1e-6f;
                if (grip) GripFloor(stepDt, cut);
                // Lane B594: the floor rest turns each panel's links on their own; the sheet is joined again on the floor
                // (positions only). The seams have the last word, over the floor rest and the skin pass: their
                // re-projection keeps every joint on the floor but not out of the legs; the census
                // (ClothChainCensusTests) holds the leg depth.
                if (seams && _held) HoldSheet();
                if (seams) SolveFabricSeams(stepDt, keepVelocity: false);
                if (seams && _canRest) CaptureSheet(_seedSheet);
                if (_slopedNear) NoteGrip();
            }
            if (_slopeLinks == 0) _gripPrimed = _liftHeld = false;
            _stand = _floor;
            _carry = false;
            if (JumpTrace > 0f)
                for (int c = 0; c < _chains.Length; c++)
                    if (_chains[c].JumpAt != null && _chains[c].Transforms[0] != null) JumpEnd(_chains[c], cut, stepDt);
            // Lane B585 (lead, follow-up 1): the cloth drawn between the joints is lifted onto the floor for this frame's
            // picture only; the next tick takes the lift off before the physics reads a joint
            LastDrawLift = 0f;
            LastDrawUnder = 0f;
            if (_hasFloor && FloorEveryPath && DrawLift) LiftForDraw(stepDt, cut);
        }

        /// <summary>Lane B585 jump trace: each joint's position against the chain's root into stage
        /// <paramref name="stage"/> (0 last tick's end, 1 this tick's start, 2 after physics, 3 after the skin pass,
        /// 4 the end). The arrays are made on the first traced tick.</summary>
        private static void JumpSnap(ChainState st, int stage)
        {
            int n = st.LinkCount + 1;
            if (st.JumpAt == null)
            {
                st.JumpAt = new Vector3[5 * n];
                st.JumpRise = new float[st.LinkCount];
                st.JumpRestPush = new float[st.LinkCount];
                st.JumpTipCol = new float[st.LinkCount];
            }
            if (stage == 1 && !st.JumpValid) return;
            Vector3 root = st.Transforms[0].position;
            for (int k = 1; k < n; k++)
            {
                var t = st.Transforms[k];
                st.JumpAt[stage * n + k] = t != null ? t.position - root : Vector3.zero;
            }
        }

        /// <summary>Lane B585 jump trace: logs each joint that moved more than <see cref="JumpTrace"/> × scale against the
        /// chain's root this tick, with each stage's share, its link's footprint rise and its height over the floor.</summary>
        private void JumpEnd(ChainState st, bool cut, float dt)
        {
            JumpSnap(st, 4);
            var a = st.JumpAt!;
            var rise = st.JumpRise!;
            int n = st.LinkCount + 1;
            float scale = st.Transforms[0].lossyScale.magnitude / Mathf.Sqrt(3f);
            if (scale < 1e-5f || !float.IsFinite(scale)) scale = 1f;
            if (st.JumpValid && _jumpLines < 6000)
            {
                Vector3 root = st.Transforms[0].position;
                for (int k = 1; k < n; k++)
                {
                    float d = (a[4 * n + k] - a[k]).magnitude / scale;
                    if (d <= JumpTrace) continue;
                    Vector3 p = root + a[4 * n + k];
                    float over = float.NaN, seen = float.NaN, hi = float.NaN, od = float.NaN, rootF = float.NaN;
                    Vector3 po = root + a[4 * n + k - 1];
                    if (_hasFloor)
                    {
                        over = (p.y - HeightAt(FloorUnder(null, 0, p, p.y + 1.5f * scale), p)) / scale;
                        // what the floor pass sees under the tip (ceiling: the parent joint), the highest floor within
                        // 20 units over the tip, the parent's height over its own floor, the tip against the root's plane
                        seen = (p.y - HeightAt(FloorUnder(null, 0, p, po.y), p)) / scale;
                        hi = (p.y - HeightAt(FloorUnder(null, 0, p, p.y + 20f * scale), p)) / scale;
                        od = (po.y - HeightAt(FloorUnder(null, 0, po, po.y + 1.5f * scale), po)) / scale;
                        rootF = (p.y - HeightAt(_floor, p)) / scale;
                    }
                    float Part(int s) => (a[s * n + k] - a[(s - 1) * n + k]).magnitude / scale;
                    _jumpLines++;
                    Debug.Log(FormattableString.Invariant(
                        $"ffx cloth jump: u {TraceUpdate} f {Time.frameCount} {st.Spec.Name} j {k} d {d:F3} dy {(a[4 * n + k].y - a[k].y) / scale:F3} pose {Part(1):F3} phys {Part(2):F3} skin {Part(3):F3} rest {Part(4):F3} rise {rise[k - 1]:F3} over {over:F3} dt {dt * 1000f:F1} cut {(cut ? 1 : 0)} still {st.Still:F2} seen {seen:F3} hi {hi:F3} od {od:F3} root {rootF:F3} rpush {st.JumpRestPush![k - 1]:F3} tcol {st.JumpTipCol![k - 1]:F3}"));
                }
            }
            System.Array.Copy(a, 4 * n, a, 0, n);
            System.Array.Clear(rise, 0, rise.Length);
            System.Array.Clear(st.JumpRestPush!, 0, rise.Length);
            System.Array.Clear(st.JumpTipCol!, 0, rise.Length);
            st.JumpValid = !cut;
        }

        /// <summary>
        /// Lane B585: after every step and pass, each draped link's tip that is under the floor (and whose joint is above
        /// it) is lifted onto it by turning the link (<see cref="OnFloor"/>), root first so a lifted link carries the rest.
        /// The chain's state turns with it, so the next step starts where the cloth was drawn. Zero allocations.
        /// </summary>
        private void RestOnFloor()
        {
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (st.LinkCount == 0 || !Collides(st.Spec) || st.Transforms[0] == null) continue;
                ClothMode mode = ClothModes.Override ?? st.Spec.Mode;
                if (mode == ClothMode.Off) continue;
                for (int i = 0; i < st.LinkCount; i++)
                {
                    var bone = st.Transforms[i];
                    var tip = st.Transforms[i + 1];
                    if (bone == null || tip == null) continue;
                    Vector3 o = bone.position, t = tip.position, x = t;
                    float len = (t - o).magnitude;
                    if (len < 1e-5f) continue;
                    float worldScale = bone.lossyScale.magnitude / Mathf.Sqrt(3f);
                    if (worldScale < 1e-5f || !float.IsFinite(worldScale)) worldScale = 1f;
                    if (!OnFloor(st, i, ref x, o, len, worldScale, count: false)) continue;
                    Quaternion q = Quaternion.FromToRotation(t - o, x - o);
                    // Lane B585 round 3 (deck test, per-stage trace): turning the link swung every joint after its tip
                    // about its joint, a lever: a tip lifted 0.09 onto a deck plate threw the next joint 0.18 up into
                    // the air, and the next update's physics dropped it again (LastBack 0.16 at 0.09 plates). The
                    // joints after the tip keep their lines and rise with it, by the tip's own lift.
                    Quaternion keep = tip.rotation;
                    bone.rotation = q * bone.rotation;
                    // a pose-rest chain takes a local rotation it did not write for the pose: this one is ours
                    if (st.Spec.RestFromPose && st.WrittenValid) st.Written[i] = bone.localRotation;
                    Vector3 lift = tip.position - t;
                    bool carry = !RestCarryOld && i + 1 < st.LinkCount;
                    if (carry)
                    {
                        tip.rotation = keep;
                        if (st.Spec.RestFromPose && st.WrittenValid) st.Written[i + 1] = tip.localRotation;
                    }
                    st.CurTip[i] = o + q * (st.CurTip[i] - o);
                    st.PrevTip[i] = o + q * (st.PrevTip[i] - o);
                    for (int k = i + 1; k < st.LinkCount; k++)
                    {
                        if (carry) { st.CurTip[k] += lift; st.PrevTip[k] += lift; }
                        else
                        {
                            st.CurTip[k] = o + q * (st.CurTip[k] - o);
                            st.PrevTip[k] = o + q * (st.PrevTip[k] - o);
                        }
                    }
                    LastFloorLifts++;
                }
            }
        }

        private bool TryStepGameCloth(ChainState st, Actor? actor, ushort slot, float alpha,
            Effects.ClothView? clothView, Transform? actorRoot)
        {
            var spec = st.Spec;
            if (clothView == null || actorRoot == null || spec.Ps2Model < 0 || spec.Points.Length < 2) return false;
            Quaternion anchorDelta = Quaternion.identity;
            if (actor != null && spec.AnchorElement >= 0)
            {
                var elem = RetargetRig.Decode(actor, spec.AnchorElement);
                if (elem.Has != 0 && elem.Hidden == 0)
                    anchorDelta = (Quaternion)elem.Rotation * Quaternion.Inverse(spec.AnchorRest);
            }

            bool anyTurned = false;
            Quaternion lastTurn = Quaternion.identity;
            for (int i = 0; i < st.LinkCount; i++)
            {
                var bone = st.Transforms[i];
                if (bone == null || bone.parent == null) continue;
                Quaternion skinnedRot = bone.parent.rotation * st.RestLocalRot[i];
                st.SkinnedRot[i] = skinnedRot;
                Quaternion q = i == 0 ? Quaternion.identity : lastTurn;
                if (i + 1 < spec.Points.Length && i < spec.RestDirections.Length
                    && spec.Points[i] >= 0 && spec.Points[i + 1] >= 0
                    && clothView.TrySamplePoint(slot, spec.Ps2Model, spec.Ps2Piece, spec.Points[i], alpha, out var pa, out _)
                    && clothView.TrySamplePoint(slot, spec.Ps2Model, spec.Ps2Piece, spec.Points[i + 1], alpha, out var pb, out _))
                {
                    Vector3 simChar = actorRoot.InverseTransformDirection(pb - pa);
                    Vector3 skinChar = anchorDelta * spec.RestDirections[i];
                    if (simChar.sqrMagnitude > 1e-10f && skinChar.sqrMagnitude > 1e-10f)
                    {
                        Quaternion arcChar = Quaternion.FromToRotation(skinChar.normalized, simChar.normalized);
                        float ang = Quaternion.Angle(Quaternion.identity, arcChar);
                        if (ang > LastMaxAngleDeg) LastMaxAngleDeg = ang;
                        q = actorRoot.rotation * arcChar * Quaternion.Inverse(actorRoot.rotation);
                        anyTurned = true;
                    }
                }
                lastTurn = q;
                bone.rotation = q * skinnedRot;
                // Keep spring tips synced if mode switches later
                if (st.Transforms[i + 1] != null)
                    st.CurTip[i] = st.PrevTip[i] = st.Transforms[i + 1].position;
            }
            st.Initialized = true;
            return anyTurned;
        }

        /// <summary>
        /// Lane B568: each link's posed local rotation this tick. A link still at the rotation the spring left it was not
        /// re-posed (a held frame, a test body): its last captured pose stands, so the spring never rests on itself.
        /// </summary>
        private static void CapturePoseRest(ChainState st)
        {
            for (int i = 0; i < st.LinkCount; i++)
            {
                var bone = st.Transforms[i];
                if (bone == null) continue;
                Quaternion q = bone.localRotation;
                if (st.WrittenValid && q == st.Written[i]) continue;
                st.PoseRest[i] = q;
            }
        }

        private static void MarkWritten(ChainState st)
        {
            for (int i = 0; i < st.LinkCount; i++)
                if (st.Transforms[i] != null) st.Written[i] = st.Transforms[i].localRotation;
            st.WrittenValid = true;
        }

        private void StepPhysics(ChainState st, float dt, bool cut, Effects.ClothView? clothView, ushort slot, float alpha)
        {
            var spec = st.Spec;
            Vector3 externalAccel = Vector3.zero;
            if (clothView != null && clothView.TrySampleActorClothMotion(slot, alpha, out var clothDelta, out _))
            {
                // Auto-bound Game cloth impulse: carry the game's simulated cloth sway onto the chain
                externalAccel = Vector3.ClampMagnitude(clothDelta * 120f, spec.Gravity * 3f);
            }

            bool collides = Collides(spec);
            // Lane B577: a chain on a still ragdoll that has been slow for RagdollSleepSeconds holds where it lies (a spring
            // pressed against a body capsule never quite stops creeping); the body moving again wakes it.
            bool asleep = !cut && st.Initialized && !spec.HairSpring && _bodyStill && st.Still >= RagdollSleepSeconds;
            float fastest = 0f, chainScale = 1f;
            Transform? rootParent = st.Transforms[0] != null ? st.Transforms[0].parent : null;
            Quaternion frameTurn = Quaternion.identity;
            if (spec.BodyCollision && spec.HairSpring && rootParent != null)
            {
                frameTurn = rootParent.rotation * Quaternion.Inverse(st.LastFrame);
                st.LastFrame = rootParent.rotation;
            }
            Matrix4x4 rootToWorld = rootParent != null ? rootParent.localToWorldMatrix : Matrix4x4.identity;
            for (int i = 0; i < st.LinkCount; i++)
            {
                var bone = st.Transforms[i];
                var tip = st.Transforms[i + 1];
                if (bone == null || tip == null || bone.parent == null) continue;

                Vector3 origin = bone.position;
                // lane B568: a chain resting on its pose springs to the local rotation the pose wrote (CapturePoseRest)
                Quaternion restWorldRot = bone.parent.rotation * (spec.RestFromPose ? st.PoseRest[i] : st.RestLocalRot[i]);
                Vector3 restWorldDir = (restWorldRot * st.RestLocalDir[i]).normalized;
                float worldScale = bone.lossyScale.magnitude / Mathf.Sqrt(3f);
                if (worldScale < 1e-5f || !float.IsFinite(worldScale)) worldScale = 1f;
                float len = st.RestLen[i] * worldScale;
                if (len < 1e-5f) continue;

                // Lane B302: gravity-draped chains hang vertically with a gentle outward bias from the torso axis,
                // rather than returning to a bind pose that sticks forward out of the body (e.g. FFX-2 Rikku's scarf).
                Vector3 targetDir = restWorldDir, fall = Vector3.down;
                bool slope = false;
                if (spec.DrapeWithGravity)
                {
                    // Lane B577 (owner report nagi00_a): a ragdoll lies down, so straight down points into its body; the
                    // drape aims along the body (from the chest to the hips) leaned to the ground, and "outward" and
                    // "above the chest" are the body's, not the world's. Upright, _bodyUp is world up: as before.
                    // Lane B594: a panel of a sheet leans the way it was authored
                    if (!(st.OnSeam && FabricSeams && FabricAuthoredLean && !_ragdollStep && AuthoredOutward(st, out Vector3 outward)))
                        outward = ComputeOutwardHorizontal(st, origin, st.Transforms[0].position);
                    float bias = spec.OutwardBias;
                    if (_chestBone != null && Vector3.Dot(st.Transforms[0].position - _pChest, _bodyUp) > 0f)
                        bias = Mathf.Max(bias, 0.24f);
                    Vector3 down = _drapeDown;
                    // Lane B616: a link lying on a slope is held by the floor's friction, not pulled down the slope
                    if (_slopedNear) slope = HoldOnSlope(st, i, origin, len, worldScale, dt, cut, ref down, ref outward);
                    // with no slope near none has a hold on it: an old one's pulled the train at the next slope's
                    else { st.LieN[i] = Vector3.zero; st.LieW[i] = 0f; }
                    if (slope) fall = down;
                    targetDir = (down + outward * bias).normalized;
                }
                // Lane B438: the authored tip (the chain's bind pose carried by the root's parent) says which side of a
                // leg, arm or the torso this link belongs on; a capsule push always goes to that side. The rest the link
                // is pulled to is pushed out of the body first, so the spring and the colliders never fight (a feather
                // authored where the hanging forearm is kicked out to its cone limit).
                Vector3 authoredTip = rootToWorld.MultiplyPoint3x4(st.RestInRoot[i + 1]);
                Vector3 restDir = targetDir;
                // Lane B577 (owner report 1952_bvyt09_2: "her dress looks a little bit too flexible near the back when she
                // runs"): a draped link bends at most DrapeMaxBendDeg from its parent link's line, so a running panel
                // turns as one sheet instead of folding back on itself at each joint (fold p95 88 -> 45 degrees at x4).
                Vector3 bendParent = Vector3.zero;
                if (spec.DrapeWithGravity && i > 0 && DrapeMaxBendDeg > 0f && st.Transforms[i - 1] != null)
                {
                    Vector3 pd = origin - st.Transforms[i - 1].position;
                    if (pd.sqrMagnitude > 1e-10f) bendParent = pd.normalized;
                    // Lane B616: where the train comes down onto a slope the bend is measured against the slope
                    if (slope && bendParent != Vector3.zero) bendParent = BendOnSlope(st, i, bendParent);
                }
                Vector3 restTip = origin + restDir * len;
                if (collides)
                {
                    Vector3 freeRest = restTip;
                    CollideBody(st, i + 1, ref restDir, ref restTip, origin, authoredTip, targetDir, len, worldScale);
                    if (spec.HairSpring) SmoothRestPush(st, i, rootParent, origin, freeRest, ref restDir, ref restTip, len,
                        worldScale, dt, cut);
                }

                if (cut || !st.Initialized || (st.CurTip[i] - origin).sqrMagnitude > len * len * 100f
                    || (spec.HairSpring && st.RestPrimed[i] && (restTip - st.PrevRest[i]).sqrMagnitude > len * len * 100f))
                {
                    st.Offset[i] = Vector3.zero;
                    st.Vel[i] = Vector3.zero;
                    st.PrevRest[i] = restTip;
                    st.PrevRestVel[i] = Vector3.zero;
                    st.RestPrimed[i] = false;
                    if (spec.BodyCollision) st.SprayBlocked[i] = 0f;
                    Vector3 initTip = restTip;
                    Vector3 initDir = restDir;
                    if (ContinueFromPose && !cut && !st.Initialized)
                    {
                        // lane B589: the link stays where the pose left it this first step
                        st.CurTip[i] = st.PrevTip[i] = tip.position;
                        if (spec.HairSpring) st.Offset[i] = tip.position - restTip;
                        st.PrevOrigin[i] = origin;
                        continue;
                    }
                    if (st.OnSeam && _canRest && _seedSheet && spec.DrapeWithGravity)
                    {
                        LayPanel(st, i, origin, len, worldScale, ref initTip);
                        initDir = (initTip - origin).normalized;
                    }
                    st.CurTip[i] = initTip;
                    st.PrevTip[i] = initTip;
                    st.PrevOrigin[i] = origin;
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, initDir) * restWorldRot;
                    continue;
                }

                if (dt > 1e-6f)
                {
                    Vector3 dir;
                    Vector3 resolvedTip;
                    chainScale = worldScale;
                    if (asleep)
                    {
                        dir = st.CurTip[i] - origin;
                        dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : targetDir;
                        resolvedTip = origin + dir * len;
                        st.Vel[i] = Vector3.zero;
                    }
                    else if (spec.HairSpring)
                    {
                        Vector3 nextTip = StepHairSpring(st, i, origin, restTip, len, dt, worldScale, externalAccel * worldScale);
                        dir = nextTip - origin;
                        dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : targetDir;
                        dir = ClampCone(targetDir, dir, spec.MaxAngleDeg);
                        resolvedTip = origin + dir * len;
                        // At grazing contact use the last cleared line, carried by the body,
                        // as the side reference. The bind tip can cross the axis each breath.
                        Vector3 side = authoredTip;
                        if (_armsStill && spec.BodyCollision)
                        {
                            Vector3 was = frameTurn * (st.CurTip[i] - st.PrevOrigin[i]);
                            side = origin + was;
                            Vector3 change = resolvedTip - side;
                            float limit = RestingSpraySpeed * worldScale * dt;
                            // The authored rest stays the goal. Overwriting it with the lodged line, and opening the
                            // cone to that angle, parked a feather on the far side of a slow arm until the arm left.
                            Vector3 goal = restDir * len;
                            bool blocked = BlockingArm(side, origin + goal, worldScale, out var along);
                            if (st.SprayBlocked[i] >= 0f && (was - goal).sqrMagnitude > 0.16f * len * len && blocked)
                            {
                                st.SprayBlocked[i] += dt;
                                if (st.SprayBlocked[i] > SprayDelay && st.SprayBlocked[i] <= SprayDelay * 2f)
                                {
                                    // A short slide along the arm, toward the authored rest, not a new rest.
                                    change = (along * len + 0.5f * goal).normalized * len - was;
                                    limit *= 1.5f;
                                    Vector3 stepped = was + Vector3.ClampMagnitude(change, limit);
                                    if (!BlockingArm(origin + stepped, origin + goal, worldScale, out _))
                                        st.SprayBlocked[i] = 0f;
                                }
                                else if (st.SprayBlocked[i] > SprayDelay * 2f)
                                    st.SprayBlocked[i] = -1f;
                            }
                            else if (st.SprayBlocked[i] < 0f)
                            {
                                if (!blocked) st.SprayBlocked[i] = 0f;
                            }
                            else
                            {
                                st.SprayBlocked[i] = 0f;
                                if (restTip == authoredTip) side = authoredTip;
                            }
                            dir = (was + Vector3.ClampMagnitude(change, limit)).normalized;
                            dir = ClampCone(targetDir, dir, spec.MaxAngleDeg);
                            resolvedTip = origin + dir * len;
                        }
                        else if (spec.BodyCollision) st.SprayBlocked[i] = 0f;
                        if (collides) CollideBody(st, i + 1, ref dir, ref resolvedTip, origin, side, targetDir, len, worldScale);
                        if (st.JumpTipCol != null)
                            st.JumpTipCol[i] = Mathf.Max(st.JumpTipCol[i], (resolvedTip - nextTip).magnitude / worldScale);
                    }
                    else
                    {
                        // Lane B438: fixed substeps of at most 1/120 s with a velocity in units per second, the link's
                        // origin moved along its path, and the body capsules every substep. Before, one step per drawn
                        // frame read the speed from the last two tips whatever the time between them, so uneven frames
                        // (the developer panel, a hitch) kicked the cloth, and a fast leg swept through it between steps.
                        // The old step's pull (a lerp of the position by 1 - e^(-Stiffness dt)) was a spring of
                        // alpha / dt^2 and a damper of alpha / dt, so it stiffened at high frame rates; these are its
                        // 60 fps values as a time-independent spring and damper.
                        int steps = Mathf.Clamp(Mathf.CeilToInt(dt * ClothStepHz - 1e-4f), 1, MaxClothSubsteps);
                        float h = dt / steps;
                        float alpha60 = 1f - Mathf.Exp(-spec.Stiffness / 60f);
                        float k = alpha60 * 3600f;
                        float c = (alpha60 - Mathf.Log(Mathf.Clamp(1f - spec.Drag, 1e-3f, 1f))) * 60f;
                        // Lane B594 (owner, hiku05: the train moved "like a jellyfish"): a draped panel is fabric, pulled
                        // less to its hanging line and damped at least critically, so a stop settles without swinging back.
                        // A ragdoll's cloth has its own damping and speed cap (B577) and falls with the body as before.
                        if (spec.DrapeWithGravity && !_ragdollStep)
                        {
                            k *= DrapeRestPull;
                            c = Mathf.Max(c, 2f * DrapeDampingRatio * Mathf.Sqrt(k));
                        }
                        // Lane B577: a tumbling ragdoll's joints swing and stop hard; its cloth follows them damped, and
                        // no faster than RagdollMaxLinkSpeed against the joint it hangs from, so a snap never flings it.
                        bool calm = _ragdollStep;
                        if (calm) c *= RagdollDamping;
                        float capSpeed = RagdollMaxLinkSpeed * worldScale;
                        // Lane B594: gravity is softened with the pull, so the cloth rests where it did and only answers slower
                        float gScale = spec.DrapeWithGravity && !_ragdollStep && DrapePullScalesGravity ? DrapeRestPull : 1f;
                        // and a push from outside (Game mode's wind) with it, so it moves the cloth as far as before
                        Vector3 accel = (fall * spec.Gravity + externalAccel) * (gScale * worldScale);
                        Vector3 x = st.CurTip[i], v = st.Vel[i], o0 = st.PrevOrigin[i];
                        // Lane B514 (owner report 1625_hiku20): the damper brakes the link against the point it hangs
                        // from, not against the air. Braked at its whole world speed, a running body's train met a drag
                        // of about seven times gravity at a field run and flew flat behind her at its cone limit; a body
                        // shoved on the spot (running into a wall) kept flinging it. The air's own drag is a small part.
                        Vector3 vo = BodyRelativeDamping
                            ? Vector3.ClampMagnitude((origin - o0) / dt, MaxOriginSpeed * worldScale) : Vector3.zero;
                        float air = BodyRelativeDamping ? AirDrag : 0f;
                        dir = targetDir;
                        for (int s = 1; s <= steps; s++)
                        {
                            Vector3 o = s == steps ? origin : Vector3.Lerp(o0, origin, s / (float)steps);
                            Vector3 before = x;
                            v += (accel + (o + restDir * len - x) * k - (v - vo) * c - v * air) * h;
                            if (calm)
                            {
                                Vector3 rel = v - vo;
                                if (rel.sqrMagnitude > capSpeed * capSpeed) v = vo + rel.normalized * capSpeed;
                            }
                            x += v * h;
                            dir = x - o;
                            dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : targetDir;
                            dir = ClampCone(targetDir, dir, spec.MaxAngleDeg);
                            if (bendParent != Vector3.zero) dir = ClampCone(bendParent, dir, DrapeMaxBendDeg);
                            x = o + dir * len;
                            if (collides)
                            {
                                // The body is read once a frame; a substep sees it moved with the link's origin.
                                Vector3 shift = o - origin, xs = x - shift;
                                CollideBody(st, i + 1, ref dir, ref xs, origin, authoredTip, targetDir, len, worldScale);
                                x = xs + shift;
                                if (_hasFloor && OnFloor(st, i, ref x, o, len, worldScale)) dir = (x - o) / len;
                            }
                            v = (x - before) / h;
                        }
                        if (!IsFinite(x) || !IsFinite(v)) { dir = targetDir; x = origin + dir * len; v = Vector3.zero; }
                        st.Vel[i] = v;
                        resolvedTip = x;
                    }
                    // lane B185: scale-aware head-sphere and shoulder-capsule collision for hair chains so strands do not clip into faces or collars.
                    if (_headBone != null && spec.Name.StartsWith("Hair", StringComparison.OrdinalIgnoreCase))
                    {
                        float headToChest = _chestBone != null
                            ? Vector3.Distance(_headBone.position, _chestBone.position)
                            : len * 3f;
                        float headR = Mathf.Clamp(headToChest * 0.28f, 0.05f * worldScale, 0.90f * worldScale);
                        float restHeadDist = Vector3.Distance(restTip, _headBone.position);
                        if (restHeadDist > headR * 0.95f)
                        {
                            float effectiveHeadR = Mathf.Min(headR, restHeadDist * 0.95f);
                            bool hasShoulders = _chestBone != null && _leftArmBone != null && _rightArmBone != null;
                            float shoulderR = Mathf.Clamp(headToChest * 0.36f, 0.06f * worldScale, 1.15f * worldScale);
                            if (hasShoulders)
                            {
                                // Ensure the rest tip itself is not pushed outward by a tight shoulder/neck collider.
                                float dL = DistToSegment(restTip, _chestBone!.position, _leftArmBone!.position);
                                float dR = DistToSegment(restTip, _chestBone.position, _rightArmBone!.position);
                                float minRestShoulder = Mathf.Min(dL, dR);
                                if (minRestShoulder <= shoulderR * 0.95f) hasShoulders = false;
                            }
                            var colliders = new Looks.Hair.HairColliders(
                                _headBone.position,
                                effectiveHeadR,
                                hasShoulders,
                                hasShoulders ? _chestBone!.position : Vector3.zero,
                                hasShoulders ? _leftArmBone!.position : Vector3.zero,
                                hasShoulders ? _rightArmBone!.position : Vector3.zero,
                                shoulderR);
                            if (Looks.Hair.PartyHairSolver.ResolveAllCollisions(ref resolvedTip, colliders, isUpright: false))
                            {
                                Vector3 pushedDir = resolvedTip - origin;
                                if (pushedDir.sqrMagnitude > 1e-10f)
                                {
                                    dir = pushedDir.normalized;
                                    float pushedAngle = Vector3.Angle(targetDir, dir);
                                    if (pushedAngle > spec.MaxAngleDeg && pushedAngle > 1e-4f)
                                        dir = Vector3.Slerp(targetDir, dir, spec.MaxAngleDeg / pushedAngle).normalized;
                                    resolvedTip = origin + dir * len;
                                }
                            }
                        }
                    }

                    if (_ragdollStep)
                        fastest = Mathf.Max(fastest,
                            ((resolvedTip - origin) - (st.CurTip[i] - st.PrevOrigin[i])).magnitude / dt);
                    st.PrevTip[i] = st.CurTip[i];
                    st.CurTip[i] = resolvedTip;
                    st.PrevOrigin[i] = origin;
                    if (spec.HairSpring)
                    {
                        // What the cone limit and the colliders took off becomes velocity (position-based).
                        Vector3 kept = resolvedTip - restTip;
                        st.Vel[i] += (kept - st.Offset[i]) / dt;
                        if (_armsStill && spec.BodyCollision)
                            st.Vel[i] = Vector3.ClampMagnitude(st.Vel[i], RestingSpraySpeed * worldScale);
                        st.Offset[i] = kept;
                    }

                    float deflected = Vector3.Angle(targetDir, dir);
                    if (deflected > LastMaxAngleDeg) LastMaxAngleDeg = deflected;
                    if (spec.DrapeWithGravity)
                    {
                        if (deflected > LastMaxDrapeAngleDeg) LastMaxDrapeAngleDeg = deflected;
                        _drapeSum += deflected;
                        _drapeLinks++;
                        LastMeanDrapeAngleDeg = _drapeSum / _drapeLinks;
                    }
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, dir) * restWorldRot;
                }
                else
                {
                    // Paused (dt == 0): hold current direction relative to origin without stepping physics. A hair
                    // spring holds its offset from the rest tip (it moves with the head) and restarts its inertia history,
                    // so resuming after the body moved during the pause does not kick.
                    if (spec.HairSpring)
                    {
                        st.CurTip[i] = restTip + st.Offset[i];
                        st.PrevRest[i] = restTip;
                        st.RestPrimed[i] = false;
                    }
                    st.PrevOrigin[i] = origin;
                    Vector3 dir = st.CurTip[i] - origin;
                    dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : targetDir;
                    float deflected = Vector3.Angle(targetDir, dir);
                    if (deflected > LastMaxAngleDeg) LastMaxAngleDeg = deflected;
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, dir) * restWorldRot;
                }
            }
            // Lane B577: slow links on a still ragdoll count towards sleep; anything else wakes the chain
            if (dt > 1e-6f)
                st.Still = _bodyStill && !cut && fastest < RagdollSleepLinkSpeed * chainScale ? st.Still + dt : 0f;
            st.Initialized = true;
        }

        /// <summary>
        /// Lane B442: one link of a hair chain, the party hair rule (<see cref="Looks.Hair.PartyHairSolver"/>): a
        /// second-order spring on the tip's offset from its moving rest tip, damped against the rest tip's own velocity,
        /// pushed by gravity and by the rest tip's acceleration, substepped at 60 Hz or finer, the link kept at its length.
        /// </summary>
        private static Vector3 StepHairSpring(ChainState st, int i, Vector3 origin, Vector3 restTip, float len, float dt,
            float worldScale, Vector3 externalAccel)
        {
            var spec = st.Spec;
            Vector3 restVel = Vector3.ClampMagnitude((restTip - st.PrevRest[i]) / dt, 100f * worldScale);
            // Review B442: smooth over one 30 Hz game update, as the party solver does, so a stop swings the same at
            // every draw rate (drawn frames interpolate game updates, so the raw velocity changes in steps).
            if (st.RestPrimed[i]) restVel = Looks.Hair.PartyHairSolver.SmoothRestVelocity(st.PrevRestVel[i], restVel, dt);
            Vector3 restAcc = st.RestPrimed[i] ? (restVel - st.PrevRestVel[i]) / dt : Vector3.zero;
            st.PrevRest[i] = restTip;
            st.PrevRestVel[i] = restVel;
            st.RestPrimed[i] = true;
            Vector3 push = Vector3.down * (spec.Gravity * worldScale) + externalAccel
                - Vector3.ClampMagnitude(restAcc, 45f * worldScale) * spec.Inertia;
            // Softer towards the tip (the strand solver's root-to-tip falloff): the end trails and swings on.
            float t = st.LinkCount > 1 ? i / (st.LinkCount - 1f) : 0f;
            float k = Mathf.Max(1f, spec.Stiffness * Mathf.Lerp(1f, .6f, t));
            float c = 2f * Mathf.Clamp(spec.DampingRatio, .2f, 1.5f) * Mathf.Sqrt(k);
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt * 60f - 1e-4f), 1, 8);
            float h = dt / steps;
            Vector3 x = st.Offset[i], v = st.Vel[i];
            Vector3 rootFromRest = origin - restTip;
            for (int s = 0; s < steps; s++)
            {
                v += (push - x * k - v * c) * h;
                x += v * h;
                Vector3 fromRoot = x - rootFromRest;
                float l = fromRoot.magnitude;
                if (l > 1e-6f)
                {
                    Vector3 onLink = rootFromRest + fromRoot * (len / l);
                    v += (onLink - x) / h;
                    x = onLink;
                }
            }
            if (!IsFinite(x) || !IsFinite(v)) { x = Vector3.zero; v = Vector3.zero; }
            st.Offset[i] = x;
            st.Vel[i] = v;
            return restTip + x;
        }

        /// <summary>
        /// Lane B585 (owner report 0207_hiku19: "the wings on the wedding dress kind of twitch"): the body's push on a
        /// sprung link's rest tip, let go over <see cref="RestPushSeconds"/> in the chain root's parent frame. The
        /// capsule rules switch on and off at their edges, so a feather resting against her side had its rest tip jump a
        /// third of a unit for one tick and back; the spring holds its offset from that rest tip and reads its speed for
        /// inertia, so the drawn feather jumped with it and was kicked. The stepped tip still meets the body every tick.
        /// </summary>
        private void SmoothRestPush(ChainState st, int i, Transform? frame, Vector3 origin, Vector3 freeRest,
            ref Vector3 restDir, ref Vector3 restTip, float len, float worldScale, float dt, bool cut)
        {
            Vector3 pushW = restTip - freeRest;
            Vector3 push = frame != null ? frame.InverseTransformVector(pushW) : pushW;
            Vector3 prev = st.PrevRestPush[i];
            if (st.JumpRestPush != null)
            {
                Vector3 prevW = frame != null ? frame.TransformVector(prev) : prev;
                st.JumpRestPush[i] = Mathf.Max(st.JumpRestPush[i], (pushW - prevW).magnitude / worldScale);
            }
            // A cut, the first tick, or a spring restarted (a pause, a reset): the push is taken whole, as before.
            if (SprayPushOld || cut || !st.Initialized || !st.RestPrimed[i])
            {
                st.PrevRestPush[i] = push;
                return;
            }
            Vector3 eased = EaseRestPush(prev, push, dt, RestPushSeconds);
            // A change of the collision offset moves the spring's *equilibrium*, not its
            // particle. Rebase the displacement and inertia history by the same amount.
            // The actual tip still collides below, including on the first frame of contact.
            if (st.Spec.BodyCollision && _armsStill)
            {
                Vector3 oldPush = frame != null ? frame.TransformVector(prev) : prev;
                Vector3 newPush = frame != null ? frame.TransformVector(eased) : eased;
                Vector3 change = ((freeRest + newPush - origin).normalized - (freeRest + oldPush - origin).normalized) * len;
                st.Offset[i] -= change;
                st.PrevRest[i] += change;
            }
            st.PrevRestPush[i] = eased;
            if (eased == push || !IsFinite(eased)) return;
            Vector3 tip = freeRest + (frame != null ? frame.TransformVector(eased) : eased) - origin;
            if (tip.sqrMagnitude <= 1e-10f) return;
            restDir = tip.normalized;
            restTip = origin + restDir * len;
        }

        /// <summary>
        /// Lane B585: the rest push kept after this tick. A push that grows is taken whole (a rest tip left inside her
        /// would have the spring fight the body every tick and pump the feather up to its cone); only a push that lets go
        /// is eased out over <paramref name="tau"/> seconds, so one tick off and back on no longer moves the rest tip. The
        /// ease is 1 - exp(-dt / tau): the same at any update rate or game speed; no time (dt 0) keeps the old push.
        /// A push that is not finite is never kept (review fix): it would stay NaN every tick until the next cut.
        /// </summary>
        internal static Vector3 EaseRestPush(Vector3 prev, Vector3 push, float dt, float tau)
        {
            if (!IsFinite(push)) return IsFinite(prev) ? prev : Vector3.zero;
            if (!IsFinite(prev) || push.sqrMagnitude >= prev.sqrMagnitude || tau <= 1e-6f) return push;
            if (!(dt > 1e-6f)) return prev;
            return prev + (push - prev) * (1f - Mathf.Exp(-dt / tau));
        }

        /// <summary>Lane B585: how long (seconds) the body's push on a sprung link's rest tip takes to let go (a time
        /// constant).</summary>
        internal static float RestPushSeconds = ParseSeconds(GameSettings.Arg("cloth-spray-push-tau"), 0.06f);

        private static float ParseSeconds(string? text, float fallback) =>
            float.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture,
                out float v) && float.IsFinite(v) && v >= 0f ? v : fallback;

        /// <summary>Lane B585, for the tests and the before clip (<c>--cloth-spray-push-old</c>): the body's push on a
        /// sprung link's rest tip is taken whole every tick, as before.</summary>
        internal static bool SprayPushOld = GameSettings.Flag("cloth-spray-push-old");

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        /// <summary>Lane B438: cloth substep rate (Hz). A 60 fps frame is 2 substeps, 144 fps is 1.</summary>
        internal const float ClothStepHz = 120f;

        /// <summary>Lane B514: the air's drag on a cloth link (1/s), apart from the damper that brakes it against the
        /// body: a link trailing a running body leans back by about atan(AirDrag × speed / gravity).</summary>
        internal static float AirDrag = 1.2f;

        /// <summary>Lane B514, for tests and the before picture (<c>--no-body-damping</c>): false brakes links against the
        /// air at their whole speed, as before.</summary>
        internal static bool BodyRelativeDamping = !GameSettings.Flag("no-body-damping");

        /// <summary>Lane B577: the sharpest a draped link may bend from its parent link's line, degrees, before the body
        /// pushes it (0, or <c>--no-drape-bend</c> for the before picture: each link folds up to its cone, as before).
        /// 30 and 60 folded more at x4 (73 and 114 degrees p95) than 45 did.</summary>
        internal static float DrapeMaxBendDeg = GameSettings.Flag("no-drape-bend") ? 0f : 45f;

        /// <summary>Lane B594: a draped link's pull to its hanging line, times the spring its Stiffness gives (1, or
        /// <c>--no-cloth-seams</c>, for the before picture). Fabric hangs by its weight, not a spring back to a pose: 0.6
        /// (0.8 and 1 flung a running train's middle panel aside; 0.3 trailed 36 units at a walk). Gravity is scaled
        /// with it (<see cref="DrapePullScalesGravity"/>), so a still panel rests where it did.</summary>
        internal static float DrapeRestPull = GameSettings.Flag("no-cloth-seams") ? 1f : 0.6f;

        /// <summary>Lane B594: gravity (and a push from outside) on a draped link is scaled with <see cref="DrapeRestPull"/>,
        /// so the cloth rests where it did and only answers slower. Off: full gravity under the softer pull, which moved
        /// the rest, and a joint resting on a plating rib's edge went over and back 0.36 a frame (measured during the
        /// lane; no test switches it yet, a follow-up).</summary>
        internal static bool DrapePullScalesGravity = true;

        /// <summary>Lane B594: a draped link's damper against the point it hangs from, at least this share of critical
        /// (0, or <c>--no-cloth-seams</c>, for the before picture: underdamped at about 0.64, four to six swings back after
        /// a stop). Measured on c121's train walking 15-113 units/s, turning and stopping: 1.1 and 2 still swung back 3-4
        /// times at a run and flung the middle panel to one side; 3 swings back none, the tip trails 0.3-0.7 units.</summary>
        internal static float DrapeDampingRatio = GameSettings.Flag("no-cloth-seams") ? 0f : 3f;

        /// <summary>Lane B514: fastest a link's origin is taken to move (units/s at scale 1) for the damper; a jump
        /// above it (a snap the cut test missed) is not a speed the cloth should chase.</summary>
        internal const float MaxOriginSpeed = 200f;

        /// <summary>
        /// Lane B577: the character is a ragdoll this tick (its body override owns the root: KO'd, thrown). Set by the
        /// caller before <see cref="Tick"/>; the drape then hangs relative to the body, rests on the ground under the
        /// root, and is damped and speed-capped.
        /// </summary>
        public bool Ragdolled { get; set; }

        /// <summary>Lane B577, for tests and the before picture (<c>--no-ragdoll-cloth</c>): false treats a ragdoll's
        /// cloth as a standing body's.</summary>
        internal static bool RagdollAware = !GameSettings.Flag("no-ragdoll-cloth");

        /// <summary>Lane B577: how far a ragdoll's drape leans from along the body toward world down (0 along the body, 1
        /// straight down). Half: lying on its back, a scarf falls across the body to the ground beside it.</summary>
        internal const float RagdollGravityShare = 0.5f;

        /// <summary>Lane B577: a ragdoll's cloth damper, times the standing one.</summary>
        internal const float RagdollDamping = 2.5f;

        /// <summary>Lane B577: fastest a ragdoll's cloth link moves against the joint it hangs from (units/s at scale 1;
        /// about 4.5 m/s on a 14-unit character).</summary>
        internal const float RagdollMaxLinkSpeed = 40f;

        /// <summary>Lane B577: a ragdoll's body counts as still below this speed of its hips and chest (units/s at scale 1).
        /// </summary>
        internal const float RagdollStillBodySpeed = 0.5f;
        /// <summary>Lane B577: a chain on a still ragdoll sleeps once every link has moved slower than
        /// <see cref="RagdollSleepLinkSpeed"/> against its joint for this long.</summary>
        internal const float RagdollSleepSeconds = 0.25f;
        internal const float RagdollSleepLinkSpeed = 4f;

        private Vector3 _bodyUp = Vector3.up, _drapeDown = Vector3.down;
        private bool _ragdollStep, _bodyStill, _hasLastBody;
        private Vector3 _lastHips, _lastChest, _lastLHand, _lastRHand;
        private const float RestingSpraySpeed = 1f;
        private const float SprayDelay = 1.5f;
        private bool _armsStill, _seedSheet;

        /// <summary>The longest step Tick takes. A larger game delta is clamped here; above
        /// <see cref="ClothTeleportSeconds"/> the caller holds instead (a load, a teleport).</summary>
        internal const float MaxStepSeconds = 0.25f;

        /// <summary>A drawn game-time gap above this is a teleport or a load, not a slow frame: cloth holds.</summary>
        internal const float ClothTeleportSeconds = 1f;

        /// <summary>
        /// The drawn game step for one frame. A gap above <see cref="ClothTeleportSeconds"/>, or none, holds.
        /// Anything shorter is kept, clamped to <see cref="MaxStepSeconds"/>, so ×8 at 30 fps (8/30 s) still steps.
        /// </summary>
        internal static float GameStep(double delta)
        {
            if (!(delta > 0.0) || delta > ClothTeleportSeconds) return 0f;
            return delta > MaxStepSeconds ? MaxStepSeconds : (float)delta;
        }

        /// <summary>Substeps a frame at most. A clamped 0.25 s step is still 1/120 s a substep (30 × 1/120).</summary>
        internal const int MaxClothSubsteps = 30;

        /// <summary>Lane B514: how far above the walk floor a cloth joint rests (units at scale 1, about 7 mm on Yuna).</summary>
        internal const float FloorClearance = 0.1f;

        private static float MeanScale(Transform t)
        {
            float scale = t.lossyScale.magnitude / Mathf.Sqrt(3f);
            return scale < 1e-5f || !float.IsFinite(scale) ? 1f : scale;
        }

        /// <summary>
        /// Lane B577: how far from the root a draped tip can reach (world units): the longest chain's rest length at its
        /// bones' scale, plus a quarter for the hips' offset from the root and the stretch the solver allows.
        /// </summary>
        private float ClothReach()
        {
            float longest = 0f;
            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (st.LinkCount == 0 || st.Transforms[0] == null) continue;
                float sum = 0f;
                for (int i = 0; i < st.LinkCount; i++) sum += st.RestLen[i];
                float scale = st.Transforms[0].lossyScale.magnitude / Mathf.Sqrt(3f);
                if (scale < 1e-5f || !float.IsFinite(scale)) scale = 1f;
                longest = Mathf.Max(longest, sum * scale);
            }
            return longest * 1.25f + 0.5f;
        }

        /// <summary>
        /// Lane B514 (owner report 1617_hiku02): a draped link's tip on or under the walk floor is lifted onto it,
        /// keeping its length from <paramref name="o"/>: the hem lies on the floor and trails, as on a real floor. The
        /// floor in a painted 2D room is the walk mesh (no other collider). True when the tip was moved.
        /// </summary>
        private bool OnFloor(ChainState st, int link, ref Vector3 x, Vector3 o, float len, float worldScale, bool count = true)
        {
            // Lane B585: the last link's capsule reaches as far as its cloth goes past the joint (the hem's edge); its far
            // end is what rests on the floor, and the joint follows at its own length.
            float reach = FloorEveryPath && link == st.LinkCount - 1 ? Mathf.Min(st.SkinReach * worldScale, len) : 0f;
            if (reach > 1e-5f && len > 1e-6f)
            {
                float full = len + reach;
                Vector3 xe = o + (x - o) * (full / len);
                if (!OnFloorCapsule(st, link, ref xe, o, full, worldScale, count)) return false;
                x = o + (xe - o) * (len / full);
                return true;
            }
            return OnFloorCapsule(st, link, ref x, o, len, worldScale, count);
        }

        private bool OnFloorCapsule(ChainState st, int link, ref Vector3 x, Vector3 o, float len, float worldScale, bool count)
        {
            // Lane B585: the link is a capsule of its joints' skin radius; its line rests that much higher, so the cloth's
            // underside (a thick train lying flat) is on the floor and the joints and the skin want one height.
            float r = FloorEveryPath ? LinkSkinR(st, link) * worldScale : 0f;
            float clear = FloorClearance * worldScale + r;
            // Lane B577: a tip further above the root's floor than the highest near floor (and the clearance) meets none.
            float dRoot = _floor.GetDistanceToPoint(x);
            // Lane B616: not for a link on a slope: the root's plane is tilted there, and the highest corner near is not the
            // one furthest over it. Up a slope the floor under the tip is above the joint (Climbs).
            bool slope = OnSlope(st, link, x, o, len, worldScale);
            // the ground is further under its joint than it is long, and its clearance is less than what is left
            if (_hangsFree && clear < 0.7f * worldScale) return false;
            // A ragdoll with no walk triangles has only the root's plane, and that plane is the arena floor under the
            // hips (RagdollDirector sets the root to body.Floor, not hips.y). Projecting a long train onto it at link
            // length throws a hem up toward a high parent and out along the floor. A tip farther than its own link from
            // the root is held on the arena floor instead, including when its parent has already gone through.
            if (!slope && _ragdollStep && _nearCount == 0 && dRoot < clear
                && (x - _floorAnchor).sqrMagnitude > len * len)
            {
                float gap = clear - dRoot;
                if (gap > 1e-4f) x += _floor.normal * gap;
                if (count && gap > 1e-4f) LastFloorContacts++;
                return gap > 1e-4f;
            }
            if (!slope && dRoot >= clear && dRoot >= _nearTopAboveRoot + clear) return false;
            float ceiling = o.y;
            bool climbs = Climbs(st, link, x, o, worldScale, out ceiling);
            Plane floor = FloorUnder(st, link, x, ceiling, climbs);
            float d = floor.GetDistanceToPoint(x);
            float od = floor.GetDistanceToPoint(o);
            // the joint it hangs from is under the floor (a step down, a kneel): nothing to rest on. Lane B585: a joint
            // resting on the floor (at the clearance, where the link above put it) is on it, and its link lies along it;
            // the old `od <= clear` stopped a one-pass rest one link down the hem.
            // Lane B585 (skin radius): the joint's own floor test is against the floor at the plain clearance, not the
            // capsule's: a joint sunk into its capsule's radius is still above the floor and its link must climb.
            // Lane B585 (hiku19 jump trace, u70-u80): the floor under the tip is never above the joint it hangs from (the
            // ceiling is that joint), so a joint a little over it is resting at or above it: its link climbs onto it.
            // The old `od < jointClear * 0.5` refused a link whose tip went over a deck plate 0.19 above the joint's own
            // floor (od 0.018): the tip sank through the plate to the floor 52 units under it, the joints after it
            // followed (their ceiling is that joint), and the end-of-tick pass lifted them 4-12 units the next update and
            // physics dropped them again (the owner's flicker). Only a joint genuinely under the tip's floor (a slope's
            // plane carried under it) has nothing to rest on.
            float jointClear = FloorClearance * worldScale;
            // Lane B616: a sloped triangle found under the tip (no higher than the ceiling) is under it whatever its plane
            // does carried back to the joint: in a dip or past a crest that plane passes over the joint, and the tip was
            // refused and sank up to 6 units through uneven ground. The root's plane standing in for no floor still is.
            if (od < (ParentGuardOld ? jointClear * 0.5f : -jointClear)
                && !((slope || climbs) && _floorFound && HeightAt(floor, x) <= ceiling + Rooms3D.WalkFloor.TieHeight)) return false;
            // Lane B585: the highest floor under the link's footprint (its tip's disc of radius r and its middle), not
            // the point under the tip: a joint sliding across a plating rib then sees the rib before it is over it, and
            // the floor does not jump from one frame to the next.
            _lastRise = 0f;
            // Lane B585 (round 3 cost): the footprint is searched once a link a tick, at the link's first floor test;
            // its later substeps and the rest pass take that height where it is still above the floor under the tip
            if (FootprintFloor && FootprintOnce)
            {
                if (st.FootTick[link] != _floorTick)
                {
                    st.FootTick[link] = _floorTick;
                    st.FootY[link] = float.NegativeInfinity;
                    if (FootprintAbove(ref floor, x, o, Mathf.Max(r, FootprintMin * worldScale), worldScale, ceiling, climbs,
                        slope, out st.FootSloped[link]))
                    {
                        st.FootY[link] = HeightAt(floor, x);
                        st.FootN[link] = floor.normal;
                        st.FootRise[link] = _lastRise;
                        d = floor.GetDistanceToPoint(x);
                        od = floor.GetDistanceToPoint(o);
                    }
                }
                else
                {
                    float fy = st.FootY[link];
                    // Lane B616: on a slope the height found is that place's; what holds where the tip is now is the rise.
                    // A level plate's height holds as it is: its rise over the floor beside it, added when the tip had come
                    // over the plate, would count the plate twice.
                    if (slope && st.FootSloped[link] && float.IsFinite(fy)) fy = HeightAt(floor, x) + st.FootRise[link];
                    if (fy <= ceiling && fy > HeightAt(floor, x) + Rooms3D.WalkFloor.TieHeight)
                    {
                        floor = new Plane(st.FootN[link], new Vector3(x.x, fy, x.z));
                        _lastRise = st.FootRise[link];
                        d = floor.GetDistanceToPoint(x);
                        od = floor.GetDistanceToPoint(o);
                    }
                }
            }
            else if (FootprintFloor && FootprintAbove(ref floor, x, o, Mathf.Max(r, FootprintMin * worldScale), worldScale, ceiling, climbs,
                slope, out _)) { d = floor.GetDistanceToPoint(x); od = floor.GetDistanceToPoint(o); }
            if (st.JumpRise != null && _lastRise / Mathf.Max(worldScale, 1e-5f) > st.JumpRise[link])
                st.JumpRise[link] = _lastRise / Mathf.Max(worldScale, 1e-5f);
            // Lane B616: by a slope a link is lifted onto its floor by degrees
            if (d < clear && _slopedNear && RiseByDegrees(st, link, x, o, len, clear, worldScale, ref floor))
            {
                d = floor.GetDistanceToPoint(x);
                od = floor.GetDistanceToPoint(o);
            }
            if (d >= clear) return false;
            Vector3 n = floor.normal;
            // the tip on the plane at the clearance, at the link's length from o: along the floor from o's foot point
            // (o under a raised footprint: the link climbs onto it)
            float h = Mathf.Clamp(od - clear, -len, len);
            Vector3 along = (x - o) - n * Vector3.Dot(x - o, n);
            float r2 = len * len - h * h;
            if (r2 <= 0f || along.sqrMagnitude < 1e-12f) x = o - n * h;
            else x = o - n * h + along.normalized * Mathf.Sqrt(r2);
            if (count) LastFloorContacts++;
            return true;
        }

        /// <summary>Lane B585: the skin radius of <paramref name="link"/>: the larger of its two joints'.</summary>
        private static float LinkSkinR(ChainState st, int link)
        {
            var sr = st.SkinR;
            float a = link < sr.Length ? sr[link] : 0f, b = link + 1 < sr.Length ? sr[link + 1] : 0f;
            return a > b ? a : b;
        }

        /// <summary>Lane B585: the joint floor is the highest under the link's footprint (off only in the test that shows
        /// the fault without it).</summary>
        internal static bool FootprintFloor = true;
        /// <summary>Lane B585: the narrowest footprint (units at scale 1, twice the clearance): a thin cloth (no skin
        /// radius) still sees a rib edge a little before its joint is over it, so it does not step on and off it.</summary>
        internal const float FootprintMin = 0.2f;
        /// <summary>Lane B594: a ledge beside a link (across it) higher than its radius over the link's own floor is not
        /// its floor (off with <c>--no-cloth-seams</c>, for the before picture).</summary>
        internal static bool SideLedgeLimit = !GameSettings.Flag("no-cloth-seams");
        /// <summary>Lane B585 (round 3 cost): the footprint is searched once a link a tick (off: every floor test, as
        /// before, for the tests that compare the two).</summary>
        internal static bool FootprintOnce = true;
        /// <summary>Lane B585 jump trace: how far the last footprint test's floor rose over the point under the tip.</summary>
        private float _lastRise;
        /// <summary>Lane B585, for the tests that show the fault (and <c>--cloth-parent-guard-old</c> for the before
        /// clip): a link whose joint is less than half a clearance over the tip's floor is refused, as before.</summary>
        internal static bool ParentGuardOld = GameSettings.Flag("cloth-parent-guard-old");
        /// <summary>Lane B585 round 3, for the deck test and the before clip (<c>--cloth-rest-carry-old</c>): the end-of-tick
        /// floor pass turns the joints after a lifted tip with its link (a lever), as before.</summary>
        internal static bool RestCarryOld = GameSettings.Flag("cloth-rest-carry-old");

        /// <summary>
        /// Lane B585: replaces <paramref name="floor"/> by a higher floor under the link's footprint, if there is one: the
        /// link's middle, and points <paramref name="r"/> either side of the tip along the link and across it (the capsule's
        /// end). The plane keeps the found triangle's slope and passes through the highest height at the tip. The plane
        /// keeps the found triangle's slope and passes through the highest height at the tip. No allocation.
        /// </summary>
        private bool FootprintAbove(ref Plane floor, Vector3 x, Vector3 o, float r, float worldScale, float ceiling, bool climbs,
            bool slope, out bool bySlope)
        {
            bySlope = false;
            float best = HeightAt(floor, x), under = best;
            Plane top = floor;
            bool any = false;
            if (slope && FootprintOnSlope(floor, x, o, r, worldScale, ceiling, ref best, ref top, out bool rose))
            {
                bySlope = true;
                _lastRise = rose && float.IsFinite(under) ? best - under : 0f;
                if (rose) floor = new Plane(top.normal, new Vector3(x.x, best, x.z));
                return rose;
            }
            Sample(o + (x - o) * 0.5f);
            if (r > 1e-5f)
            {
                Vector3 f = new Vector3(x.x - o.x, 0f, x.z - o.z);
                f = f.sqrMagnitude > 1e-10f ? f.normalized : Vector3.forward;
                Vector3 s = new Vector3(f.z, 0f, -f.x);
                Sample(x + f * r); Sample(x - f * r);
                // Lane B594: across the link, a ledge higher than the capsule's radius over the link's own floor (the best
                // under its tip, middle and ends, so a crack under the tip alone refuses nothing) is a wall beside it,
                // not a floor under it. Seen sideways, a 1.0 plate past a notched lip 0.06 beside a panel lifted the
                // panel's joint onto it and dropped it back at every notch (1.3 units an update, lying still or dragged);
                // along the link the footprint still climbs a rib before the tip is over it.
                float side = SideLedgeLimit && float.IsFinite(best) ? best + r : float.PositiveInfinity;
                Sample(x + s * r, side); Sample(x - s * r, side);
            }
            // census (--cloth-floor-trace): how far the footprint's floor rises over the point under the tip
            if (FloorTrace && float.IsFinite(under)) TraceRise((any ? best - under : 0f) / Mathf.Max(worldScale, 1e-5f));
            _lastRise = any && float.IsFinite(under) ? best - under : 0f;
            if (!any) return false;
            Vector3 nn = top.normal;
            floor = new Plane(nn, new Vector3(x.x, best, x.z));
            return true;

            void Sample(Vector3 p, float highest = float.PositiveInfinity)
            {
                Plane q = FloorUnder(null, 0, p, ceiling, climbs);
                float y = HeightAt(q, p);
                if (StandsOver(q, p, ceiling)) return;
                if (y > best + Rooms3D.WalkFloor.TieHeight && y <= highest) { best = y; top = q; any = true; }
            }
        }

        private static float HeightAt(Plane plane, Vector3 at)
        {
            Vector3 n = plane.normal;
            return n.y > 1e-4f ? -(plane.distance + n.x * at.x + n.z * at.z) / n.y : float.NegativeInfinity;
        }

        /// <summary>
        /// The floor under <paramref name="x"/> no higher than <paramref name="ceiling"/>: the highest of the gathered walk
        /// triangles (a link's last one breaks a tie, <paramref name="st"/> null for none) and, lane B585, the drawn floor's.
        /// None (an edge, a gap in the walk mesh): the root's plane, as before.
        /// </summary>
        /// <param name="climbs">Lane B616: the walk triangles up a slope count too (<see cref="Climbs"/>).</param>
        private Plane FloorUnder(ChainState? st, int link, Vector3 x, float ceiling, bool climbs = false)
        {
            Plane floor = _stand;
            float best = float.NegativeInfinity;
            if (_nearCount > 0)
            {
                int hint = -1;
                if (st != null)
                {
                    if (st.FloorGather != _nearGather)
                    {
                        System.Array.Fill(st.FloorTri, -1);
                        st.FloorGather = _nearGather;
                    }
                    hint = st.FloorTri[link];
                }
                if (_nearGrid.TryPlaneUnder(x, ceiling, hint, out var under, out int tri, climbs))
                {
                    floor = under;
                    Vector3 n = under.normal;
                    best = n.y > 1e-6f ? -(under.distance + n.x * x.x + n.z * x.z) / n.y : float.NegativeInfinity;
                }
                if (st != null) st.FloorTri[link] = tri;
            }
            if (_drawnNear) Rooms3D.WalkFloor.TryDrawnAbove(x, ceiling, ref best, ref floor);
            _floorFound = best > float.NegativeInfinity;
            return floor;
        }

        private static Vector3 ClampCone(Vector3 axis, Vector3 dir, float maxDeg)
        {
            float angle = Vector3.Angle(axis, dir);
            return angle > maxDeg && angle > 1e-4f ? Vector3.Slerp(axis, dir, maxDeg / angle).normalized : dir;
        }

        /// <summary>
        /// Lane B438: pushes a link tip out of the body capsules, each to the side its authored tip
        /// (<paramref name="authoredTip"/>) is on, then keeps the link inside its cone and at its length.
        /// </summary>
        private void CollideBody(ChainState st, int joint, ref Vector3 dir, ref Vector3 tip, Vector3 origin,
            Vector3 authoredTip, Vector3 targetDir, float len, float worldScale, bool sliding = false)
        {
            // Repeated (until nothing pushes): keeping the link's length after a push can carry the tip back into a capsule
            // it was just pushed out of (a feather pushed off the forearm lands on the length sphere again, partly inside;
            // a scarf joint held beside a thigh swings back behind it). Passes after the first skip
            // the cone: the body wins over the swing limit. Clamping toward straight down after the push turned a scarf
            // link lying on a thigh lifted forward back through the leg and out underneath it.
            for (int pass = 0; pass < CollidePasses; pass++)
            {
                if (!ResolveBodyCapsules(st, joint, ref tip, origin, authoredTip, worldScale)) return;
                Vector3 pushedDir = tip - origin;
                if (pushedDir.sqrMagnitude <= 1e-10f) { tip = origin + dir * len; return; }
                dir = pass == 0 && !sliding ? ClampCone(targetDir, pushedDir.normalized, st.Spec.MaxAngleDeg) : pushedDir.normalized;
                tip = origin + dir * len;
            }
        }

        private Vector3 ComputeOutwardHorizontal(ChainState st, Vector3 linkOrigin, Vector3 chainRoot)
        {
            // Lane B577: "horizontal" is across the body's up (_bodyUp): world up unless the body is a ragdoll.
            Vector3 up = _bodyUp;
            // For neck/head-mounted chains (e.g. back braid or front scarf), the root link's own rest direction
            // tells which side of the torso it belongs on even when the character leans sharply forward running.
            if (_chestBone != null && Vector3.Dot(chainRoot - _pChest, up) > 0f && st.LinkCount > 0
                && st.Transforms[0].parent != null)
            {
                Vector3 rootRest = st.Transforms[0].parent.rotation * (st.RestLocalRot[0] * st.RestLocalDir[0]);
                rootRest -= up * Vector3.Dot(rootRest, up);
                if (rootRest.sqrMagnitude > 0.04f)
                    return rootRest.normalized;
            }
            Vector3 axisPoint;
            if (_chestBone != null && _hipsBone != null)
            {
                Vector3 a = _pHips, b = _pChest;
                Vector3 ab = b - a;
                float ab2 = ab.sqrMagnitude;
                float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(chainRoot - a, ab) / ab2) : 0.5f;
                axisPoint = a + ab * t;
            }
            else if (_chestBone != null) axisPoint = _pChest;
            else if (_hipsBone != null) axisPoint = _pHips;
            else return Vector3.zero;

            Vector3 delta = chainRoot - axisPoint;
            delta -= up * Vector3.Dot(delta, up);
            if (delta.sqrMagnitude < 1e-6f)
            {
                delta = linkOrigin - axisPoint;
                delta -= up * Vector3.Dot(delta, up);
            }
            return delta.sqrMagnitude > 1e-6f ? delta.normalized : Vector3.zero;
        }

        private void SnapshotBody()
        {
            if (_headBone != null) _pHead = _headBone.position;
            if (_chestBone != null) _pChest = _chestBone.position;
            if (_hipsBone != null) _pHips = _hipsBone.position;
            if (_leftUpperLeg != null) _pLUpper = _leftUpperLeg.position;
            if (_leftLowerLeg != null) _pLLower = _leftLowerLeg.position;
            if (_leftFoot != null) _pLFoot = _leftFoot.position;
            if (_rightUpperLeg != null) _pRUpper = _rightUpperLeg.position;
            if (_rightLowerLeg != null) _pRLower = _rightLowerLeg.position;
            if (_rightFoot != null) _pRFoot = _rightFoot.position;
            if (_leftArmBone != null) _pLArm = _leftArmBone.position;
            if (_leftLowerArm != null) _pLFore = _leftLowerArm.position;
            if (_leftHand != null) _pLHand = _leftHand.position;
            if (_rightArmBone != null) _pRArm = _rightArmBone.position;
            if (_rightLowerArm != null) _pRFore = _rightLowerArm.position;
            if (_rightHand != null) _pRHand = _rightHand.position;
            if (_leftToes != null) _pLToes = _leftToes.position;
            if (_rightToes != null) _pRToes = _rightToes.position;
            if (_leftUpperLeg != null) _mLThigh = _leftUpperLeg.localToWorldMatrix;
            if (_rightUpperLeg != null) _mRThigh = _rightUpperLeg.localToWorldMatrix;
            // Lane B577: the drape's down and the body's up. Upright (or no torso): world down and up, as before. A
            // ragdoll: the body's up is from the hips to the chest, and the drape hangs along the body toward the hips
            // leaned RagdollGravityShare of the way to the ground (it lies on the floor plane Tick gives it).
            _bodyUp = Vector3.up;
            _drapeDown = Vector3.down;
            if (_ragdollStep && _chestBone != null && _hipsBone != null)
            {
                Vector3 axis = _pChest - _pHips;
                if (axis.sqrMagnitude > 1e-8f)
                {
                    _bodyUp = axis.normalized;
                    Vector3 d = Vector3.Lerp(-_bodyUp, Vector3.down, RagdollGravityShare);
                    _drapeDown = d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.down;
                }
            }
        }

        private bool ResolveBodyCapsules(ChainState st, int joint, ref Vector3 tip, Vector3 origin, Vector3 authoredTip,
            float worldScale)
        {
            bool pushed = false;
            float torsoLen = _chestBone != null && _hipsBone != null
                ? Vector3.Distance(_pChest, _pHips)
                : 3.5f * worldScale;
            if (_chestBone != null && _hipsBone != null)
            {
                float torsoR = Mathf.Clamp(torsoLen * 0.32f, 0.08f * worldScale, 1.45f * worldScale);
                pushed |= PushOutCapsule(ref tip, origin, authoredTip, _pHips, _pChest, torsoR);
                if (_headBone != null)
                {
                    Vector3 neckTop = Vector3.Lerp(_pChest, _pHead, 0.65f);
                    pushed |= PushOutCapsule(ref tip, origin, authoredTip, _pChest, neckTop, torsoR * 0.85f);
                }
            }
            // Lane B469: one rule for both legs: thigh, shin and foot (to the toes).
            if (_leftUpperLeg != null && _leftLowerLeg != null)
                pushed |= PushOutLeg(st, joint, 0, ref tip, origin, authoredTip, worldScale, _leftFoot != null,
                    _pLUpper, _pLLower,
                    _pLFoot, _leftToes != null ? _pLToes : _pLFoot);
            if (_rightUpperLeg != null && _rightLowerLeg != null)
                pushed |= PushOutLeg(st, joint, 1, ref tip, origin, authoredTip, worldScale, _rightFoot != null,
                    _pRUpper, _pRLower,
                    _pRFoot, _rightToes != null ? _pRToes : _pRFoot);
            // Lane B438: the arms. Upper arm and forearm capsules (no hand: fingers close round weapons and props).
            if (_leftArmBone != null && _leftLowerArm != null)
                pushed |= PushOutArm(ref tip, origin, authoredTip, _pLArm, _pLFore, _leftHand != null ? _pLHand : _pLFore, worldScale);
            if (_rightArmBone != null && _rightLowerArm != null)
                pushed |= PushOutArm(ref tip, origin, authoredTip, _pRArm, _pRFore, _rightHand != null ? _pRHand : _pRFore, worldScale);
            return pushed;
        }

        /// <summary>The joint's authored place carried by thigh <paramref name="side"/> (0 left, 1 right).</summary>
        private Vector3 InThigh(ChainState st, int joint, int side, Vector3 authoredTip)
        {
            var r = st.RestInThigh;
            if (r == null) return authoredTip;
            Vector3 local = r[2 * joint + side];
            if (float.IsNaN(local.x)) return authoredTip;
            return (side == 0 ? _mLThigh : _mRThigh).MultiplyPoint3x4(local);
        }

        private bool PushOutLeg(ChainState st, int joint, int side, ref Vector3 tip, Vector3 origin, Vector3 authoredTip,
            float worldScale, bool hasFoot, Vector3 upper, Vector3 lower, Vector3 foot, Vector3 toes)
        {
            // Review B469 (cost): each part's tests run only when the link can reach the part. Every test here moves a
            // link only when its tip is within LegKeepSide radii of the bone or its segment within one radius, so a
            // link whose segment stays clear of a sphere round the part (half the bone plus LegKeepSide radii) is left
            // exactly as the tests would leave it. The lane ran thigh, shin and foot tests (and the thigh-frame side)
            // for every colliding link, every substep and pass, waist-high ornaments too (+0.36 ms in battle).
            bool pushed = false;
            float thighR = Mathf.Clamp(Vector3.Distance(upper, lower) * 0.33f, 0.08f * worldScale, 1.35f * worldScale);
            if (!LegBroadPhase || CanReach(origin, tip, upper, lower, thighR * LegKeepSide))
            {
                LegPartTests++;
                pushed = PushOutCapsule(ref tip, origin, InThigh(st, joint, side, authoredTip), upper, lower, thighR,
                    thighR * LegKeepSide);
            }
            if (!hasFoot) return pushed;
            float shinR = Mathf.Clamp(Vector3.Distance(lower, foot) * 0.20f, 0.05f * worldScale, 0.85f * worldScale);
            if (!LegBroadPhase || CanReach(origin, tip, lower, foot, shinR * LegKeepSide))
            {
                LegPartTests++;
                pushed |= PushOutCapsule(ref tip, origin, SideOf(origin, authoredTip, lower, foot, shinR), lower, foot, shinR,
                    shinR * LegKeepSide);
                pushed |= PushLinkClearOfLimb(ref tip, origin, lower, foot, shinR);
            }
            // Lane B469: the foot, heel to toes (the owner saw the foot come through the back of the dress running).
            if ((toes - foot).sqrMagnitude > 1e-8f)
            {
                float footR = shinR * FootRadiusOfShin;
                if (!LegBroadPhase || CanReach(origin, tip, foot, toes, footR * LegKeepSide))
                {
                    LegPartTests++;
                    pushed |= PushOutCapsule(ref tip, origin, SideOf(origin, authoredTip, foot, toes, footR), foot, toes,
                        footR, footR * LegKeepSide);
                    pushed |= PushLinkClearOfLimb(ref tip, origin, foot, toes, footR);
                }
            }
            return pushed;
        }

        /// <summary>
        /// Review B469: whether the link <paramref name="origin"/>-<paramref name="tip"/> comes within
        /// <paramref name="reach"/> of the bone <paramref name="a"/>-<paramref name="b"/>, by a sphere round the bone
        /// (never false when it does; a little slack for rounding).
        /// </summary>
        private static bool CanReach(Vector3 origin, Vector3 tip, Vector3 a, Vector3 b, float reach)
        {
            Vector3 mid = (a + b) * 0.5f;
            float r = (b - a).magnitude * 0.5f + reach;
            r = r * 1.001f + 1e-4f;
            Vector3 ot = tip - origin;
            float ot2 = ot.sqrMagnitude;
            float t = ot2 > 1e-12f ? Mathf.Clamp01(Vector3.Dot(mid - origin, ot) / ot2) : 0f;
            return (origin + ot * t - mid).sqrMagnitude < r * r;
        }

        /// <summary>Review B469: the leg's broad phase (off only in tests that compare it with the full tests).</summary>
        internal static bool LegBroadPhase = true;

        /// <summary>Review B469, for tests: leg parts (thigh, shin, foot) whose tests ran since the last reset.</summary>
        internal int LegPartTests;

        /// <summary>
        /// Lane B469: which side of the shin or foot a link's tip belongs on: the side its origin (the joint before,
        /// already placed) is on, when that is clear of the bone; else the authored side (B438). Cloth is one sheet, so a
        /// joint stays on the side of the lower leg its parent joint is on, however the knee bends. Read in the hips'
        /// frame, "behind the shin" pointed into the back of the knee once the shin kicked back, and the heel came
        /// through the back of the wedding dress.
        /// </summary>
        internal static Vector3 SideOf(Vector3 origin, Vector3 authoredTip, Vector3 a, Vector3 b, float radius)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            Vector3 off = origin - ClosestOnSegment(origin, a, b);
            if (ab2 > 1e-8f) off -= ab * (Vector3.Dot(off, ab) / ab2);
            // Lane B514: clear of the bone's core (half its radius) is enough: a parent joint pressed a little into the
            // shin is still plainly on its side, and the hips-frame authored side points into the knee once the shin
            // kicks up (a panel trailing close behind a running leg crossed it).
            return off.sqrMagnitude > radius * radius * 0.25f ? origin : authoredTip;
        }

        /// <summary>Lane B469: the foot capsule's radius as a share of the shin's.</summary>
        internal const float FootRadiusOfShin = 0.7f;

        /// <summary>Lane B438: within this many radii of a thigh or shin a link stays on its authored side of the leg.</summary>
        private const float LegKeepSide = 1.5f;
        private const int CollidePasses = 4;

        /// <summary>Lane B577: links kept clear of the arm along their length (off only in tests that show the old rule).</summary>
        internal static bool ArmLinkClear = true;

        // Only detour if the tip and its rest are on opposite sides of a nearby arm.
        // Moving along the arm frees the tip to turn at fixed length without crossing it.
        private bool BlockingArm(Vector3 tip, Vector3 rest, float scale, out Vector3 along)
        {
            along = Vector3.zero;
            return (_leftArmBone != null && _leftLowerArm != null && Across(_pLArm, _pLFore, _pLHand, out along))
                || (_rightArmBone != null && _rightLowerArm != null && Across(_pRArm, _pRFore, _pRHand, out along));

            bool Across(Vector3 upper, Vector3 lower, Vector3 hand, out Vector3 direction)
            {
                direction = (upper - lower).normalized;
                if (Opposite(upper, lower, UpperArmRadius((upper - lower).magnitude, scale))) return true;
                direction = (lower - hand).normalized;
                return Opposite(lower, hand, ForearmRadius((lower - hand).magnitude, scale));
            }

            bool Opposite(Vector3 a, Vector3 b, float radius)
            {
                Vector3 d = tip - ClosestOnSegment(tip, a, b);
                return d.sqrMagnitude < 4f * radius * radius && Vector3.Dot(d, rest - ClosestOnSegment(rest, a, b)) < 0f;
            }
        }

        private static float UpperArmRadius(float length, float scale) => Mathf.Clamp(length * 0.22f, 0.05f * scale, 0.9f * scale);
        private static float ForearmRadius(float length, float scale) => Mathf.Clamp(length * 0.20f, 0.04f * scale, 0.8f * scale);

        private static bool PushOutArm(ref Vector3 tip, Vector3 origin, Vector3 authoredTip, Vector3 upper, Vector3 lower,
            Vector3 hand, float worldScale)
        {
            float upperLen = Vector3.Distance(upper, lower);
            float upperR = UpperArmRadius(upperLen, worldScale);
            bool pushed = PushOutCapsule(ref tip, origin, authoredTip, upper, lower, upperR);
            // Lane B577 (owner report bvyt09: the wedding feathers "clip through her arms when she runs"): the whole link
            // stays clear of the arm, as it does of the shin (B469). Only the tip was tested, so a feather whose root and
            // tip sat either side of a swinging forearm passed straight through it.
            if (ArmLinkClear) pushed |= PushLinkClearOfLimb(ref tip, origin, upper, lower, upperR);
            float foreLen = Vector3.Distance(lower, hand);
            if (foreLen > 1e-4f)
            {
                float foreR = ForearmRadius(foreLen, worldScale);
                pushed |= PushOutCapsule(ref tip, origin, authoredTip, lower, hand, foreR);
                if (ArmLinkClear) pushed |= PushLinkClearOfLimb(ref tip, origin, lower, hand, foreR);
            }
            return pushed;
        }

        /// <summary>
        /// Pushes <paramref name="p"/> out of the capsule <paramref name="a"/>-<paramref name="b"/>. Lane B438: to the
        /// side of the capsule's axis that <paramref name="authoredTip"/> is on when that tip is clearly outside the
        /// capsule's core; before, the nearest side won, so a thigh swinging through a scarf threw it behind the leg.
        /// </summary>
        internal static bool PushOutCapsule(ref Vector3 p, Vector3 origin, Vector3 authoredTip, Vector3 a, Vector3 b,
            float radius, float keepSideRadius = 0f)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            Vector3 closest = a + ab * t;
            Vector3 diff = p - closest;
            float dist = diff.magnitude;
            // The authored side: the authored tip's offset from the axis, square to the axis.
            Vector3 side = authoredTip - ClosestOnSegment(authoredTip, a, b);
            if (ab2 > 1e-8f) side -= ab * (Vector3.Dot(side, ab) / ab2);
            bool hasSide = side.sqrMagnitude > radius * radius * 0.04f;
            if (dist >= radius)
            {
                if (keepSideRadius > radius && hasSide && dist < keepSideRadius && t > 0f && t < 1f)
                {
                    // Lane B438 (legs): near the limb a link may not slide round to the far side, only hang beside it.
                    Vector3 sideN = side.normalized;
                    float back = Vector3.Dot(diff, sideN);
                    if (back < 0f)
                    {
                        // Onto the plane through the axis square to the authored side (a hair on the authored side of
                        // it), at the link's length from its origin, so restoring the length does not carry it back.
                        float len = (p - origin).magnitude;
                        float h = Vector3.Dot(origin - closest, sideN) - radius * 0.02f;
                        Vector3 o2 = origin - sideN * h;
                        Vector3 inPlane = p - sideN * (back - radius * 0.02f) - o2;
                        float rho2 = len * len - h * h;
                        if (rho2 > 0f && inPlane.sqrMagnitude > 1e-10f)
                            p = o2 + inPlane.normalized * Mathf.Sqrt(rho2);
                        else
                            p -= sideN * (back - radius * 0.02f);
                        return true;
                    }
                }
                return PushLinkOffCapsule(ref p, origin, a, b, radius, hasSide ? side.normalized : Vector3.zero);
            }
            Vector3 normal;
            if (hasSide && (dist <= 1e-5f || Vector3.Dot(diff, side) < 0f))
            {
                normal = side.normalized;
            }
            else if (dist > 1e-5f)
            {
                normal = diff / dist;
            }
            else
            {
                Vector3 fromOrigin = origin - closest;
                fromOrigin.y = 0f;
                normal = fromOrigin.sqrMagnitude > 1e-6f ? fromOrigin.normalized : Vector3.forward;
            }
            p = closest + normal * radius;
            return true;
        }

        /// <summary>
        /// Lane B438: a link whose ends are both outside a capsule can still pass through it: a thigh lifting forward
        /// under a scarf leaves one joint on top and the next hanging out of the underside, so the scarf is drawn
        /// through the leg and then behind it. When the link's segment cuts the capsule, its origin is outside and its
        /// tip has come out on the side opposite the authored one, the link is re-aimed through the capsule's surface
        /// on the authored side and keeps its length.
        /// </summary>
        private static bool PushLinkOffCapsule(ref Vector3 tip, Vector3 origin, Vector3 a, Vector3 b, float radius,
            Vector3 sideDir)
        {
            // Only a link that has crossed to the far side: its tip is on the side opposite the authored one. A link
            // grazing the capsule on its own side is left to the tip test (re-aiming those too made the drape depend on
            // frame length and pushed the wedding feathers into the forearm).
            if (sideDir == Vector3.zero) return false;
            if (Vector3.Dot(tip - ClosestOnSegment(tip, a, b), sideDir) >= 0f) return false;
            float originDist = DistToSegment(origin, a, b);
            if (originDist < radius * 0.95f) return false;
            ClosestSegmentSegment(origin, tip, a, b, out float s, out float u);
            Vector3 onLink = origin + (tip - origin) * s;
            Vector3 onAxis = a + (b - a) * u;
            float d = (onLink - onAxis).magnitude;
            if (d >= radius * 0.98f || s <= 1e-4f) return false;
            Vector3 through = onAxis + sideDir * radius - origin;
            float len = (tip - origin).magnitude;
            if (through.sqrMagnitude <= 1e-10f) return false;
            tip = origin + through.normalized * len;
            return true;
        }

        /// <summary>
        /// Lane B469 (shin and foot): a link whose joints are both clear of the lower leg can still cut through it
        /// between them (a heel kicked up into a hanging panel). The link turns about its origin until its nearest point
        /// is on the bone's surface. Only the lower leg: a scarf lying over a thigh is held by the joint rules (B438).
        /// </summary>
        private static bool PushLinkClearOfLimb(ref Vector3 tip, Vector3 origin, Vector3 a, Vector3 b, float radius)
        {
            // A joint already pressed in a little (the substep before) still has its link turned out; a deep one is
            // the joint rules' to move.
            if (DistToSegment(origin, a, b) < radius * 0.8f || DistToSegment(tip, a, b) < radius) return false;
            ClosestSegmentSegment(origin, tip, a, b, out float s, out float u);
            if (s <= 0.02f || s >= 0.98f) return false;
            Vector3 onLink = origin + (tip - origin) * s;
            Vector3 n = onLink - (a + (b - a) * u);
            float d = n.magnitude;
            if (d >= radius) return false;
            if (d <= 1e-5f)
            {
                // Through the axis: out along the side the origin is on.
                n = origin - ClosestOnSegment(origin, a, b);
                d = n.magnitude;
                if (d <= 1e-5f) return false;
                n *= 1e-4f / d;
                d = 1e-4f;
            }
            float len = (tip - origin).magnitude;
            tip += n * ((radius - d) / (d * s));
            Vector3 dir = tip - origin;
            if (dir.sqrMagnitude > 1e-10f) tip = origin + dir.normalized * len;
            return true;
        }

        /// <summary>Closest points between segments p1-q1 and p2-q2 (Ericson, Real-Time Collision Detection 5.1.9).</summary>
        private static void ClosestSegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out float t)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            const float eps = 1e-8f;
            if (a <= eps && e <= eps) { s = 0f; t = 0f; return; }
            if (a <= eps) { s = 0f; t = Mathf.Clamp01(f / e); return; }
            float c = Vector3.Dot(d1, r);
            if (e <= eps) { t = 0f; s = Mathf.Clamp01(-c / a); return; }
            float bb = Vector3.Dot(d1, d2);
            float denom = a * e - bb * bb;
            s = denom > eps ? Mathf.Clamp01((bb * f - c * e) / denom) : 0f;
            t = (bb * s + f) / e;
            if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
            else if (t > 1f) { t = 1f; s = Mathf.Clamp01((bb - c) / a); }
        }

        private static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            return a + ab * t;
        }

        private static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }
    }
}
