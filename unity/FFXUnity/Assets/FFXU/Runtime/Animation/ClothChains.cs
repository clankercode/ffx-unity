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
        public float DampingRatio = 0.5f;
        public float Inertia = 0.5f;
    }

    /// <summary>
    /// Per-instance cloth/hair chain driver attached only to replacement models (null on Classic: zero cost).
    /// Drives unmapped multi-bone chains (e.g. <see cref="StandInHumanoid"/>'s ponytail <c>Tail_1..Tail_End</c>, or
    /// pack-authored <c>Hair.*</c>/<c>Cloth.*</c> chains) in <see cref="ClothMode.Game"/>, <see cref="ClothMode.Physics"/>
    /// or <see cref="ClothMode.Off"/>. Zero allocation per frame.
    /// </summary>
    internal sealed class ClothChainDriver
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
            public bool Initialized;

            public ChainState(ClothChainSpec spec, StateView3D.BoneDriver driver)
            {
                Spec = spec;
                int n = spec.Bones.Length;
                Transforms = new Transform[n];
                for (int i = 0; i < n; i++) Transforms[i] = driver.BoneTransform(spec.Bones[i]);
                LinkCount = Math.Max(0, n - 1);
                RestLocalDir = new Vector3[LinkCount];
                RestLen = new float[LinkCount];
                RestLocalRot = new Quaternion[LinkCount];
                CurTip = new Vector3[LinkCount];
                PrevTip = new Vector3[LinkCount];
                SkinnedRot = new Quaternion[LinkCount];
                Offset = new Vector3[LinkCount];
                Vel = new Vector3[LinkCount];
                PrevRest = new Vector3[LinkCount];
                PrevRestVel = new Vector3[LinkCount];
                RestPrimed = new bool[LinkCount];
                var descs = driver.Descs;
                for (int i = 0; i < LinkCount; i++)
                {
                    int b0 = spec.Bones[i];
                    int b1 = spec.Bones[i + 1];
                    RestLocalRot[i] = descs[b0].RestPose.Rotation;
                    Vector3 childOffset = descs[b1].RestPose.Position;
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
        // review (B302): the body bones (chest, hips, legs, head) are read once per Tick into these, not once per link
        // per capsule: a draped link did ~20 Transform.position reads (each a native call walking the hierarchy).
        // Chain bones are leaves under these, so nothing in the tick moves them and the values are exact.
        private bool _hasDrape;
        private Vector3 _pHead, _pChest, _pHips, _pLUpper, _pLLower, _pLFoot, _pRUpper, _pRLower, _pRFoot;
        /// <summary>For diagnostics and tests: largest angular deflection from rest (degrees) in the last tick.</summary>
        public float LastMaxAngleDeg { get; private set; }
        /// <summary>Number of chains managed by this driver.</summary>
        public int ChainCount => _chains.Length;

        private ClothChainDriver(
            ChainState[] chains,
            Transform? headBone, Transform? chestBone, Transform? hipsBone,
            Transform? leftArmBone, Transform? rightArmBone,
            Transform? leftUpperLeg, Transform? leftLowerLeg, Transform? leftFoot,
            Transform? rightUpperLeg, Transform? rightLowerLeg, Transform? rightFoot)
        {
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
                if (c.Spec.DrapeWithGravity) _hasDrape = true;
        }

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
                if (spec.Bones.Length < 2) continue;
                var st = new ChainState(spec, driver);
                states.Add(st);
                retargetView?.RegisterChain(spec.Name, st.Transforms);
            }
            if (states.Count == 0) return null;
            return new ClothChainDriver(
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
                rigView?.Bone(CanonicalRig.RightFoot));
        }

        /// <summary>
        /// Lane B302: builds physics chain specs from a shown model's <see cref="RigMap"/> (<c>Cloth.*</c> and
        /// <c>Hair.*</c> chains, excluding eyelids and chains whose elements overlap mapped canonical bones).
        /// </summary>
        public static List<ClothChainSpec> BuildSpecsFromRigMap(
            StateView3D.BoneDriver driver,
            RigMap shownMap,
            RetargetRig rig,
            bool drapeWithGravity = true,
            float gravity = 98.1f)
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
                if (!isCloth && !isHair) continue;
                var elems = chain.Elements;
                if (elems == null || elems.Length < 2) continue;
                childCount ??= ChildCounts(driver);
                var bones = ChainBones(driver, rig, elemToBone, childCount, elems);
                if (bones.Count < 2) continue;
                result.Add(new ClothChainSpec
                {
                    Name = name,
                    Bones = bones.ToArray(),
                    Mode = ClothMode.Physics,
                    DrapeWithGravity = drapeWithGravity && isCloth,
                    OutwardBias = 0.12f,
                    Gravity = isHair ? HairGravity : gravity,
                    Stiffness = isCloth ? 5.5f : HairStiffness,
                    Drag = isCloth ? 0.25f : 0.28f,
                    MaxAngleDeg = isCloth ? 75f : 45f,
                    HairSpring = isHair,
                    DampingRatio = HairDampingRatio,
                    Inertia = HairInertia,
                });
            }
            return result;
        }

        /// <summary>Lane B442: hair spring settings for replacement models, in model units (FFX-2 Rikku is about 14 tall,
        /// like the party; her HD hair profile's back chain is 40 / .70 / 5.5).</summary>
        internal const float HairStiffness = 40f, HairDampingRatio = .6f, HairGravity = 5.5f, HairInertia = .3f;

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
        {
            var bones = new List<int>(elems.Length + 2);
            var path = new List<int>(4);
            for (int k = 0; k < elems.Length; k++)
            {
                if (!elemToBone.TryGetValue(elems[k], out int bi)) break;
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
            return bones;
        }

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
            for (int c = 0; c < _chains.Length; c++) _chains[c].Initialized = false;
            LastMaxAngleDeg = 0f;
        }

        /// <summary>
        /// Steps all chains for this drawn frame. Call after <c>PoseBatch.Execute</c> (and after <c>AfterActors</c> so
        /// ragdoll transforms are current). Zero allocations.
        /// </summary>
        public void Tick(Actor? actor, ushort slot, float dt, float alpha, bool cut,
            Effects.ClothView? clothView, Transform? actorRoot)
        {
            LastMaxAngleDeg = 0f;
            float stepDt = Mathf.Clamp(dt, 0f, 0.05f);
            if (_hasDrape) SnapshotBody();
            ClothMode? globalOverride = ClothModes.Override;

            for (int c = 0; c < _chains.Length; c++)
            {
                var st = _chains[c];
                if (st.LinkCount == 0 || st.Transforms[0] == null) continue;
                ClothMode mode = globalOverride ?? st.Spec.Mode;
                if (mode == ClothMode.Off)
                {
                    st.Initialized = false;
                    continue;
                }

                if (mode == ClothMode.Game && TryStepGameCloth(st, actor, slot, alpha, clothView, actorRoot))
                {
                    RigReadAudit.NoteClothChain(gameMode: true);
                    continue;
                }

                // Physics mode (or Game mode fallback when actor has no active PS2 cloth segments):
                StepPhysics(st, stepDt, cut, mode == ClothMode.Game ? clothView : null, slot, alpha);
                RigReadAudit.NoteClothChain(gameMode: mode == ClothMode.Game && clothView != null);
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

        private void StepPhysics(ChainState st, float dt, bool cut, Effects.ClothView? clothView, ushort slot, float alpha)
        {
            var spec = st.Spec;
            Vector3 externalAccel = Vector3.zero;
            if (clothView != null && clothView.TrySampleActorClothMotion(slot, alpha, out var clothDelta, out _))
            {
                // Auto-bound Game cloth impulse: carry the game's simulated cloth sway onto the chain
                externalAccel = Vector3.ClampMagnitude(clothDelta * 120f, spec.Gravity * 3f);
            }

            for (int i = 0; i < st.LinkCount; i++)
            {
                var bone = st.Transforms[i];
                var tip = st.Transforms[i + 1];
                if (bone == null || tip == null || bone.parent == null) continue;

                Vector3 origin = bone.position;
                Quaternion restWorldRot = bone.parent.rotation * st.RestLocalRot[i];
                Vector3 restWorldDir = (restWorldRot * st.RestLocalDir[i]).normalized;
                float worldScale = bone.lossyScale.magnitude / Mathf.Sqrt(3f);
                if (worldScale < 1e-5f || !float.IsFinite(worldScale)) worldScale = 1f;
                float len = st.RestLen[i] * worldScale;
                if (len < 1e-5f) continue;

                // Lane B302: gravity-draped chains hang vertically with a gentle outward bias from the torso axis,
                // rather than returning to a bind pose that sticks forward out of the body (e.g. FFX-2 Rikku's scarf).
                Vector3 targetDir = restWorldDir;
                if (spec.DrapeWithGravity)
                {
                    Vector3 outward = ComputeOutwardHorizontal(st, origin, st.Transforms[0].position);
                    float bias = spec.OutwardBias;
                    if (_chestBone != null && st.Transforms[0].position.y > _pChest.y)
                        bias = Mathf.Max(bias, 0.24f);
                    targetDir = (Vector3.down + outward * bias).normalized;
                }
                Vector3 restTip = origin + targetDir * len;

                if (cut || !st.Initialized || (st.CurTip[i] - origin).sqrMagnitude > len * len * 100f
                    || (spec.HairSpring && st.RestPrimed[i] && (restTip - st.PrevRest[i]).sqrMagnitude > len * len * 100f))
                {
                    st.Offset[i] = Vector3.zero;
                    st.Vel[i] = Vector3.zero;
                    st.PrevRest[i] = restTip;
                    st.PrevRestVel[i] = Vector3.zero;
                    st.RestPrimed[i] = false;
                    Vector3 initTip = restTip;
                    if (spec.DrapeWithGravity && ResolveBodyCapsules(ref initTip, origin, worldScale))
                    {
                        Vector3 pushed = initTip - origin;
                        if (pushed.sqrMagnitude > 1e-10f) initTip = origin + pushed.normalized * len;
                    }
                    Vector3 initDir = (initTip - origin).sqrMagnitude > 1e-10f ? (initTip - origin).normalized : targetDir;
                    st.CurTip[i] = initTip;
                    st.PrevTip[i] = initTip;
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, initDir) * restWorldRot;
                    continue;
                }

                if (dt > 1e-6f)
                {
                    Vector3 nextTip;
                    if (spec.HairSpring)
                        nextTip = StepHairSpring(st, i, origin, restTip, len, dt, worldScale, externalAccel * worldScale);
                    else
                    {
                        float damp = Mathf.Pow(Mathf.Clamp01(1f - spec.Drag), dt * 60f);
                        Vector3 vel = (st.CurTip[i] - st.PrevTip[i]) * damp;
                        Vector3 accel = Vector3.down * (spec.Gravity * worldScale) + externalAccel * worldScale;
                        nextTip = st.CurTip[i] + vel + accel * (dt * dt);
                        float stiffAlpha = 1f - Mathf.Exp(-spec.Stiffness * dt);
                        nextTip = Vector3.Lerp(nextTip, restTip, stiffAlpha);
                    }

                    Vector3 dir = nextTip - origin;
                    dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : targetDir;

                    float angle = Vector3.Angle(targetDir, dir);
                    if (angle > spec.MaxAngleDeg && angle > 1e-4f)
                        dir = Vector3.Slerp(targetDir, dir, spec.MaxAngleDeg / angle).normalized;

                    Vector3 resolvedTip = origin + dir * len;
                    if (spec.DrapeWithGravity && ResolveBodyCapsules(ref resolvedTip, origin, worldScale))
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

                    st.PrevTip[i] = st.CurTip[i];
                    st.CurTip[i] = resolvedTip;
                    if (spec.HairSpring)
                    {
                        // What the cone limit and the colliders took off becomes velocity (position-based).
                        Vector3 kept = resolvedTip - restTip;
                        st.Vel[i] += (kept - st.Offset[i]) / dt;
                        st.Offset[i] = kept;
                    }

                    float deflected = Vector3.Angle(targetDir, dir);
                    if (deflected > LastMaxAngleDeg) LastMaxAngleDeg = deflected;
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
                    Vector3 dir = st.CurTip[i] - origin;
                    dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : targetDir;
                    float deflected = Vector3.Angle(targetDir, dir);
                    if (deflected > LastMaxAngleDeg) LastMaxAngleDeg = deflected;
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, dir) * restWorldRot;
                }
            }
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

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

        private Vector3 ComputeOutwardHorizontal(ChainState st, Vector3 linkOrigin, Vector3 chainRoot)
        {
            // For neck/head-mounted chains (e.g. back braid or front scarf), the root link's own rest direction
            // tells which side of the torso it belongs on even when the character leans sharply forward running.
            if (_chestBone != null && chainRoot.y > _pChest.y && st.LinkCount > 0 && st.Transforms[0].parent != null)
            {
                Vector3 rootRest = st.Transforms[0].parent.rotation * (st.RestLocalRot[0] * st.RestLocalDir[0]);
                rootRest.y = 0f;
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
            delta.y = 0f;
            if (delta.sqrMagnitude < 1e-6f)
            {
                delta = linkOrigin - axisPoint;
                delta.y = 0f;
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
        }

        private bool ResolveBodyCapsules(ref Vector3 tip, Vector3 origin, float worldScale)
        {
            bool pushed = false;
            float torsoLen = _chestBone != null && _hipsBone != null
                ? Vector3.Distance(_pChest, _pHips)
                : 3.5f * worldScale;
            if (_chestBone != null && _hipsBone != null)
            {
                float torsoR = Mathf.Clamp(torsoLen * 0.32f, 0.08f * worldScale, 1.45f * worldScale);
                pushed |= PushOutCapsule(ref tip, origin, _pHips, _pChest, torsoR);
                if (_headBone != null)
                {
                    Vector3 neckTop = Vector3.Lerp(_pChest, _pHead, 0.65f);
                    pushed |= PushOutCapsule(ref tip, origin, _pChest, neckTop, torsoR * 0.85f);
                }
            }
            if (_leftUpperLeg != null && _leftLowerLeg != null)
            {
                float thighR = Mathf.Clamp(Vector3.Distance(_pLUpper, _pLLower) * 0.33f, 0.08f * worldScale, 1.35f * worldScale);
                pushed |= PushOutCapsule(ref tip, origin, _pLUpper, _pLLower, thighR);
            }
            if (_rightUpperLeg != null && _rightLowerLeg != null)
            {
                float thighR = Mathf.Clamp(Vector3.Distance(_pRUpper, _pRLower) * 0.33f, 0.08f * worldScale, 1.35f * worldScale);
                pushed |= PushOutCapsule(ref tip, origin, _pRUpper, _pRLower, thighR);
            }
            if (_leftLowerLeg != null && _leftFoot != null)
            {
                float shinR = Mathf.Clamp(Vector3.Distance(_pLLower, _pLFoot) * 0.20f, 0.05f * worldScale, 0.85f * worldScale);
                pushed |= PushOutCapsule(ref tip, origin, _pLLower, _pLFoot, shinR);
            }
            if (_rightLowerLeg != null && _rightFoot != null)
            {
                float shinR = Mathf.Clamp(Vector3.Distance(_pRLower, _pRFoot) * 0.20f, 0.05f * worldScale, 0.85f * worldScale);
                pushed |= PushOutCapsule(ref tip, origin, _pRLower, _pRFoot, shinR);
            }
            return pushed;
        }

        private static bool PushOutCapsule(ref Vector3 p, Vector3 origin, Vector3 a, Vector3 b, float radius)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            Vector3 closest = a + ab * t;
            Vector3 diff = p - closest;
            float dist = diff.magnitude;
            if (dist >= radius) return false;
            Vector3 normal;
            if (dist > 1e-5f)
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

        private static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }
    }
}
