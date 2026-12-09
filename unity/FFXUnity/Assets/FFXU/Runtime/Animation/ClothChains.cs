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
        private readonly Transform? _headBone, _chestBone, _leftArmBone, _rightArmBone;
        /// <summary>For diagnostics and tests: largest angular deflection from rest (degrees) in the last tick.</summary>
        public float LastMaxAngleDeg { get; private set; }
        /// <summary>Number of chains managed by this driver.</summary>
        public int ChainCount => _chains.Length;

        private ClothChainDriver(ChainState[] chains, Transform? headBone, Transform? chestBone, Transform? leftArmBone, Transform? rightArmBone)
        {
            _chains = chains;
            _headBone = headBone;
            _chestBone = chestBone;
            _leftArmBone = leftArmBone;
            _rightArmBone = rightArmBone;
        }

        /// <summary>
        /// Discovers unmapped multi-bone helper chains on <paramref name="driver"/> (such as a ponytail, hair or cloth
        /// chain whose bones have <c>Slot &lt; 0</c> in <paramref name="rig"/>) and creates a driver for them.
        /// Single-bone end effectors (e.g. <c>HeadTop</c>, <c>LeftFingers</c>) stay rigidly under their mapped parent.
        /// Registers each chain on <paramref name="rigView"/> so <see cref="IRigView.ChainNodes"/> exposes them.
        /// </summary>
        public static ClothChainDriver? Create(StateView3D.BoneDriver driver, RetargetRig rig, RetargetRigView? rigView = null,
            IReadOnlyList<ClothChainSpec>? explicitSpecs = null)
        {
            var specs = explicitSpecs != null ? new List<ClothChainSpec>(explicitSpecs) : Discover(driver, rig);
            if (specs.Count == 0) return null;
            var states = new List<ChainState>(specs.Count);
            for (int i = 0; i < specs.Count; i++)
            {
                var spec = specs[i];
                if (spec.Bones.Length < 2) continue;
                var st = new ChainState(spec, driver);
                states.Add(st);
                rigView?.RegisterChain(spec.Name, st.Transforms);
            }
            if (states.Count == 0) return null;
            Transform? head = rigView?.Bone(CanonicalRig.Head);
            Transform? chest = rigView?.Bone(CanonicalRig.Chest);
            Transform? leftArm = rigView?.Bone(CanonicalRig.LeftUpperArm);
            Transform? rightArm = rigView?.Bone(CanonicalRig.RightUpperArm);
            return new ClothChainDriver(states.ToArray(), head, chest, leftArm, rightArm);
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

                Vector3 restTip = origin + restWorldDir * len;
                if (cut || !st.Initialized || (st.CurTip[i] - origin).sqrMagnitude > len * len * 100f)
                {
                    st.CurTip[i] = restTip;
                    st.PrevTip[i] = restTip;
                    bone.rotation = restWorldRot;
                    continue;
                }

                if (dt > 1e-6f)
                {
                    float damp = Mathf.Pow(Mathf.Clamp01(1f - spec.Drag), dt * 60f);
                    Vector3 vel = (st.CurTip[i] - st.PrevTip[i]) * damp;
                    Vector3 accel = Vector3.down * (spec.Gravity * worldScale) + externalAccel * worldScale;
                    Vector3 nextTip = st.CurTip[i] + vel + accel * (dt * dt);
                    float stiffAlpha = 1f - Mathf.Exp(-spec.Stiffness * dt);
                    nextTip = Vector3.Lerp(nextTip, restTip, stiffAlpha);

                    Vector3 dir = nextTip - origin;
                    dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : restWorldDir;

                    float angle = Vector3.Angle(restWorldDir, dir);
                    if (angle > spec.MaxAngleDeg && angle > 1e-4f)
                        dir = Vector3.Slerp(restWorldDir, dir, spec.MaxAngleDeg / angle).normalized;

                    Vector3 resolvedTip = origin + dir * len;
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
                                    float pushedAngle = Vector3.Angle(restWorldDir, dir);
                                    if (pushedAngle > spec.MaxAngleDeg && pushedAngle > 1e-4f)
                                        dir = Vector3.Slerp(restWorldDir, dir, spec.MaxAngleDeg / pushedAngle).normalized;
                                    resolvedTip = origin + dir * len;
                                }
                            }
                        }
                    }

                    st.PrevTip[i] = st.CurTip[i];
                    st.CurTip[i] = resolvedTip;

                    float deflected = Vector3.Angle(restWorldDir, dir);
                    if (deflected > LastMaxAngleDeg) LastMaxAngleDeg = deflected;
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, dir) * restWorldRot;
                }
                else
                {
                    // Paused (dt == 0): hold current direction relative to origin without stepping physics
                    Vector3 dir = st.CurTip[i] - origin;
                    dir = dir.sqrMagnitude > 1e-10f ? dir.normalized : restWorldDir;
                    float deflected = Vector3.Angle(restWorldDir, dir);
                    if (deflected > LastMaxAngleDeg) LastMaxAngleDeg = deflected;
                    bone.rotation = Quaternion.FromToRotation(restWorldDir, dir) * restWorldRot;
                }
            }
            st.Initialized = true;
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
