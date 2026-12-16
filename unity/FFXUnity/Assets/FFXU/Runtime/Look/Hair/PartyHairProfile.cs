// FFXU (lane B185, hair): per-party-character hair profiles, drawn-game-time spring pendulum solver,
// and head/neck/shoulder collision math. Pure C# (EditMode-tested, zero per-frame allocations).
#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>One simulated hair chain's stiffness, damping, gravity, arc limit and rest geometry in head space.</summary>
    public readonly struct HairChainProfile
    {
        /// <summary>Rest anchor point in head-local Unity space (scalp/hairline root).</summary>
        public readonly Vector3 RootLocal;
        /// <summary>Rest tip offset from <see cref="RootLocal"/> in head-local Unity space.</summary>
        public readonly Vector3 TipOffsetLocal;
        /// <summary>Spring stiffness (rad/s)^2 pulling tip back to its posed rest position.</summary>
        public readonly float Stiffness;
        /// <summary>Damping ratio (0.6..0.95: smooth natural settle without rubbery ringing).</summary>
        public readonly float DampingRatio;
        /// <summary>Downward gravity acceleration in game units/s^2 (0 for stiff upright spikes).</summary>
        public readonly float Gravity;
        /// <summary>Maximum tip displacement from rest in game units (soft-clamped arc limit).</summary>
        public readonly float MaxDisplacement;
        /// <summary>Inertial response multiplier for head linear/angular velocity.</summary>
        public readonly float InertiaScale;
        /// <summary>Ambient breeze amplitude in game units (driven by drawn game time).</summary>
        public readonly float BreezeAmplitude;
        /// <summary>True when the chain grows upward away from its root (e.g. Wakka pompadour).</summary>
        public readonly bool IsUpright;

        public HairChainProfile(
            Vector3 rootLocal,
            Vector3 tipOffsetLocal,
            float stiffness,
            float dampingRatio,
            float gravity,
            float maxDisplacement,
            float inertiaScale,
            float breezeAmplitude,
            bool isUpright = false)
        {
            RootLocal = rootLocal;
            TipOffsetLocal = tipOffsetLocal;
            Stiffness = stiffness;
            DampingRatio = dampingRatio;
            Gravity = gravity;
            MaxDisplacement = maxDisplacement;
            InertiaScale = inertiaScale;
            BreezeAmplitude = breezeAmplitude;
            IsUpright = isUpright;
        }
    }

    /// <summary>
    /// Complete hair-physics profile for one playable party character (applies to both low-poly <c>c00x</c>
    /// and high-detail <c>c10x</c> models in Remastered). Four smooth chains: 0 = Back, 1 = Left, 2 = Right, 3 = Front/Top.
    /// </summary>
    public sealed class PartyHairProfile
    {
        public const int ChainCount = 4;

        public readonly string Key;
        public readonly HairChainProfile[] Chains; // length 4: Back, Left, Right, Front/Top
        /// <summary>Head collision sphere center offset from head bone in head-local glTF/Unity space.</summary>
        public readonly Vector3 HeadColliderOffset;
        /// <summary>Head collision sphere radius in game units.</summary>
        public readonly float HeadColliderRadius;
        /// <summary>Shoulder capsule radius in game units.</summary>
        public readonly float ShoulderColliderRadius;
        /// <summary>Vertical distance below crown (glTF -Y is up) that stays strictly pinned to the scalp.</summary>
        public readonly float CrownPinDepth;
        /// <summary>Whether the top crown region grows upward (Wakka pompadour) rather than hanging downward.</summary>
        public readonly bool UprightCrown;
        /// <summary>glTF Y offset above head bone where upright hair root sits (bandana line for Wakka).</summary>
        public readonly float UprightRootAboveHead;
        /// <summary>Global weight multiplier on the front/bangs chain (0 disables front movement).</summary>
        public readonly float FrontWeightScale;

        private PartyHairProfile(
            string key,
            HairChainProfile back,
            HairChainProfile left,
            HairChainProfile right,
            HairChainProfile front,
            Vector3 headColliderOffset,
            float headColliderRadius,
            float shoulderColliderRadius,
            float crownPinDepth,
            bool uprightCrown = false,
            float uprightRootAboveHead = 0f,
            float frontWeightScale = 1f)
        {
            Key = key;
            Chains = new[] { back, left, right, front };
            HeadColliderOffset = headColliderOffset;
            HeadColliderRadius = headColliderRadius;
            ShoulderColliderRadius = shoulderColliderRadius;
            CrownPinDepth = crownPinDepth;
            UprightCrown = uprightCrown;
            UprightRootAboveHead = uprightRootAboveHead;
            FrontWeightScale = frontWeightScale;
        }

        // Yuna (c002 / c102): supple layered bob — back & side locks swing smoothly behind turns and stride,
        // bangs flex lightly without entering eyes/forehead, collar/shoulders keep lower bob tips outside the body.
        public static readonly PartyHairProfile Yuna = new PartyHairProfile(
            "yuna",
            back: new HairChainProfile(
                rootLocal: new Vector3(0f, 0.7f, 0.55f),
                tipOffsetLocal: new Vector3(0f, -2.0f, 0.35f),
                stiffness: 26f, dampingRatio: 0.64f, gravity: 7.5f,
                maxDisplacement: 0.72f, inertiaScale: 1.20f, breezeAmplitude: 0.045f),
            left: new HairChainProfile(
                rootLocal: new Vector3(-0.68f, 0.55f, 0.05f),
                tipOffsetLocal: new Vector3(-0.22f, -1.75f, -0.05f),
                stiffness: 32f, dampingRatio: 0.68f, gravity: 6.5f,
                maxDisplacement: 0.56f, inertiaScale: 1.10f, breezeAmplitude: 0.036f),
            right: new HairChainProfile(
                rootLocal: new Vector3(0.68f, 0.55f, 0.05f),
                tipOffsetLocal: new Vector3(0.22f, -1.75f, -0.05f),
                stiffness: 32f, dampingRatio: 0.68f, gravity: 6.5f,
                maxDisplacement: 0.56f, inertiaScale: 1.10f, breezeAmplitude: 0.036f),
            front: new HairChainProfile(
                rootLocal: new Vector3(0f, 0.85f, -0.65f),
                tipOffsetLocal: new Vector3(0f, -0.85f, -0.35f),
                stiffness: 52f, dampingRatio: 0.78f, gravity: 3.5f,
                maxDisplacement: 0.30f, inertiaScale: 0.75f, breezeAmplitude: 0.022f),
            headColliderOffset: new Vector3(0f, 0.25f, -0.10f),
            headColliderRadius: 0.84f,
            shoulderColliderRadius: 1.15f,
            crownPinDepth: 0.42f);

        // Tidus (c001 / c101): layered athletic blonde spikes — springy & lively on movement, never mushy.
        public static readonly PartyHairProfile Tidus = new PartyHairProfile(
            "tidus",
            back: new HairChainProfile(
                new Vector3(0f, 0.5f, 0.7f), new Vector3(0f, -1.2f, 0.55f),
                stiffness: 58f, dampingRatio: 0.74f, gravity: 4.0f,
                maxDisplacement: 0.38f, inertiaScale: 0.90f, breezeAmplitude: 0.025f),
            left: new HairChainProfile(
                new Vector3(-0.8f, 0.4f, 0.0f), new Vector3(-0.45f, -1.0f, 0.05f),
                stiffness: 62f, dampingRatio: 0.76f, gravity: 3.5f,
                maxDisplacement: 0.34f, inertiaScale: 0.85f, breezeAmplitude: 0.022f),
            right: new HairChainProfile(
                new Vector3(0.8f, 0.4f, 0.0f), new Vector3(0.45f, -1.0f, 0.05f),
                stiffness: 62f, dampingRatio: 0.76f, gravity: 3.5f,
                maxDisplacement: 0.34f, inertiaScale: 0.85f, breezeAmplitude: 0.022f),
            front: new HairChainProfile(
                new Vector3(0f, 0.9f, -0.65f), new Vector3(0f, -0.65f, -0.45f),
                stiffness: 70f, dampingRatio: 0.80f, gravity: 2.0f,
                maxDisplacement: 0.26f, inertiaScale: 0.70f, breezeAmplitude: 0.018f),
            headColliderOffset: new Vector3(0f, 0.30f, -0.05f),
            headColliderRadius: 0.92f,
            shoulderColliderRadius: 1.25f,
            crownPinDepth: 0.50f);

        // Wakka (c005 / c105): stiff gelled pompadour (rooted at bandana, only upper tips flex subtly) + soft nape.
        public static readonly PartyHairProfile Wakka = new PartyHairProfile(
            "wakka",
            back: new HairChainProfile(
                new Vector3(0f, -0.1f, 0.8f), new Vector3(0f, -1.0f, 0.35f),
                stiffness: 46f, dampingRatio: 0.76f, gravity: 5.0f,
                maxDisplacement: 0.36f, inertiaScale: 0.85f, breezeAmplitude: 0.022f),
            left: new HairChainProfile(
                new Vector3(-0.85f, 1.3f, 0.0f), new Vector3(-0.25f, 1.6f, 0.0f),
                stiffness: 88f, dampingRatio: 0.85f, gravity: 0.0f,
                maxDisplacement: 0.24f, inertiaScale: 0.50f, breezeAmplitude: 0.012f, isUpright: true),
            right: new HairChainProfile(
                new Vector3(0.85f, 1.3f, 0.0f), new Vector3(0.25f, 1.6f, 0.0f),
                stiffness: 88f, dampingRatio: 0.85f, gravity: 0.0f,
                maxDisplacement: 0.24f, inertiaScale: 0.50f, breezeAmplitude: 0.012f, isUpright: true),
            front: new HairChainProfile(
                new Vector3(0f, 1.4f, -0.55f), new Vector3(0f, 2.2f, -0.35f),
                stiffness: 92f, dampingRatio: 0.86f, gravity: 0.0f,
                maxDisplacement: 0.26f, inertiaScale: 0.52f, breezeAmplitude: 0.012f, isUpright: true),
            headColliderOffset: new Vector3(0f, 0.35f, -0.05f),
            headColliderRadius: 0.96f,
            shoulderColliderRadius: 1.40f,
            crownPinDepth: 0.45f,
            uprightCrown: true,
            uprightRootAboveHead: 1.15f);

        // Auron (c003 / c103): firm swept-back grey-streaked hair spikes (collar/sunglasses excluded).
        public static readonly PartyHairProfile Auron = new PartyHairProfile(
            "auron",
            back: new HairChainProfile(
                new Vector3(0f, 0.55f, 0.7f), new Vector3(0f, -1.1f, 0.45f),
                stiffness: 68f, dampingRatio: 0.80f, gravity: 3.0f,
                maxDisplacement: 0.30f, inertiaScale: 0.72f, breezeAmplitude: 0.018f),
            left: new HairChainProfile(
                new Vector3(-0.8f, 0.5f, 0.0f), new Vector3(-0.35f, -0.95f, 0.1f),
                stiffness: 72f, dampingRatio: 0.82f, gravity: 2.5f,
                maxDisplacement: 0.28f, inertiaScale: 0.68f, breezeAmplitude: 0.016f),
            right: new HairChainProfile(
                new Vector3(0.8f, 0.5f, 0.0f), new Vector3(0.35f, -0.95f, 0.1f),
                stiffness: 72f, dampingRatio: 0.82f, gravity: 2.5f,
                maxDisplacement: 0.28f, inertiaScale: 0.68f, breezeAmplitude: 0.016f),
            front: new HairChainProfile(
                new Vector3(0f, 1.0f, -0.65f), new Vector3(0f, -0.55f, -0.35f),
                stiffness: 78f, dampingRatio: 0.84f, gravity: 1.5f,
                maxDisplacement: 0.22f, inertiaScale: 0.58f, breezeAmplitude: 0.014f),
            headColliderOffset: new Vector3(0f, 0.35f, -0.10f),
            headColliderRadius: 0.96f,
            shoulderColliderRadius: 1.50f,
            crownPinDepth: 0.50f);

        // Rikku (c007 / c107): bouncy layered spiky hair & side locks (complements her PS2 cloth braids).
        public static readonly PartyHairProfile Rikku = new PartyHairProfile(
            "rikku",
            back: new HairChainProfile(
                new Vector3(0f, 0.5f, 0.7f), new Vector3(0f, -1.35f, 0.55f),
                stiffness: 40f, dampingRatio: 0.70f, gravity: 5.5f,
                maxDisplacement: 0.48f, inertiaScale: 1.00f, breezeAmplitude: 0.032f),
            left: new HairChainProfile(
                new Vector3(-0.78f, 0.45f, 0.0f), new Vector3(-0.4f, -1.25f, 0.05f),
                stiffness: 44f, dampingRatio: 0.72f, gravity: 5.0f,
                maxDisplacement: 0.44f, inertiaScale: 0.95f, breezeAmplitude: 0.028f),
            right: new HairChainProfile(
                new Vector3(0.78f, 0.45f, 0.0f), new Vector3(0.4f, -1.25f, 0.05f),
                stiffness: 44f, dampingRatio: 0.72f, gravity: 5.0f,
                maxDisplacement: 0.44f, inertiaScale: 0.95f, breezeAmplitude: 0.028f),
            front: new HairChainProfile(
                new Vector3(0f, 0.8f, -0.55f), new Vector3(0f, -0.75f, -0.35f),
                stiffness: 56f, dampingRatio: 0.78f, gravity: 3.0f,
                maxDisplacement: 0.28f, inertiaScale: 0.72f, breezeAmplitude: 0.020f),
            headColliderOffset: new Vector3(0f, 0.25f, 0.0f),
            headColliderRadius: 0.84f,
            shoulderColliderRadius: 1.10f,
            crownPinDepth: 0.42f);

        // Lulu (c006 / c106): soft face-framing locks & updo fringes (complements her 4 PS2 cloth braids).
        public static readonly PartyHairProfile Lulu = new PartyHairProfile(
            "lulu",
            back: new HairChainProfile(
                new Vector3(0f, 0.6f, 0.75f), new Vector3(0f, -1.2f, 0.4f),
                stiffness: 52f, dampingRatio: 0.78f, gravity: 4.5f,
                maxDisplacement: 0.34f, inertiaScale: 0.80f, breezeAmplitude: 0.024f),
            left: new HairChainProfile(
                new Vector3(-0.72f, 0.45f, -0.2f), new Vector3(-0.22f, -1.4f, -0.15f),
                stiffness: 34f, dampingRatio: 0.70f, gravity: 6.5f,
                maxDisplacement: 0.44f, inertiaScale: 0.95f, breezeAmplitude: 0.028f),
            right: new HairChainProfile(
                new Vector3(0.72f, 0.45f, -0.2f), new Vector3(0.22f, -1.4f, -0.15f),
                stiffness: 34f, dampingRatio: 0.70f, gravity: 6.5f,
                maxDisplacement: 0.44f, inertiaScale: 0.95f, breezeAmplitude: 0.028f),
            front: new HairChainProfile(
                new Vector3(0f, 0.8f, -0.65f), new Vector3(0f, -0.95f, -0.3f),
                stiffness: 40f, dampingRatio: 0.74f, gravity: 5.0f,
                maxDisplacement: 0.36f, inertiaScale: 0.85f, breezeAmplitude: 0.024f),
            headColliderOffset: new Vector3(0f, 0.28f, -0.05f),
            headColliderRadius: 0.88f,
            shoulderColliderRadius: 1.25f,
            crownPinDepth: 0.46f);

        // Kimahri (c004 / c104): heavy mane tufts around crown/face (complements his PS2 cloth mane/braids).
        public static readonly PartyHairProfile Kimahri = new PartyHairProfile(
            "kimahri",
            back: new HairChainProfile(
                new Vector3(0f, 0.6f, 1.0f), new Vector3(0f, -1.6f, 0.65f),
                stiffness: 38f, dampingRatio: 0.78f, gravity: 6.0f,
                maxDisplacement: 0.44f, inertiaScale: 0.85f, breezeAmplitude: 0.024f),
            left: new HairChainProfile(
                new Vector3(-1.1f, 0.5f, 0.1f), new Vector3(-0.45f, -1.5f, 0.1f),
                stiffness: 42f, dampingRatio: 0.80f, gravity: 5.5f,
                maxDisplacement: 0.40f, inertiaScale: 0.80f, breezeAmplitude: 0.022f),
            right: new HairChainProfile(
                new Vector3(1.1f, 0.5f, 0.1f), new Vector3(0.45f, -1.5f, 0.1f),
                stiffness: 42f, dampingRatio: 0.80f, gravity: 5.5f,
                maxDisplacement: 0.40f, inertiaScale: 0.80f, breezeAmplitude: 0.022f),
            front: new HairChainProfile(
                new Vector3(0f, 1.0f, -0.8f), new Vector3(0f, -0.8f, -0.4f),
                stiffness: 56f, dampingRatio: 0.84f, gravity: 3.0f,
                maxDisplacement: 0.26f, inertiaScale: 0.65f, breezeAmplitude: 0.016f),
            headColliderOffset: new Vector3(0f, 0.40f, -0.05f),
            headColliderRadius: 1.25f,
            shoulderColliderRadius: 1.85f,
            crownPinDepth: 0.55f);

        /// <summary>Returns the hair profile for a party character model id (<c>c001..c007</c>, <c>c101..c107</c>), or null.</summary>
        public static PartyHairProfile? ForModel(string? modelId)
        {
            if (string.IsNullOrEmpty(modelId)) return null;
            // Accept both raw ("c002", "c102") and swapped pool keys ("c002>c102") by reading the trailing id.
            int gt = modelId!.LastIndexOf('>');
            string id = gt >= 0 ? modelId.Substring(gt + 1) : modelId;
            if (id.Length != 4 || (id[0] != 'c' && id[0] != 'C')) return null;
            // Lane B469: Yuna's wedding models (c043 the game's, c121 the FFX-2 one) wear Yuna's hair.
            if (string.Compare(id, 1, "043", 0, 3, StringComparison.Ordinal) == 0
                || string.Compare(id, 1, "121", 0, 3, StringComparison.Ordinal) == 0) return Yuna;
            if (id[1] != '0' && id[1] != '1') return null;
            if (id[2] != '0') return null;
            return id[3] switch
            {
                '1' => Tidus,
                '2' => Yuna,
                '3' => Auron,
                '4' => Kimahri,
                '5' => Wakka,
                '6' => Lulu,
                '7' => Rikku,
                _ => null,
            };
        }
    }

    /// <summary>World-space head sphere and neck/shoulder capsules for hair collision resolution.</summary>
    public readonly struct HairColliders
    {
        public readonly Vector3 HeadCenter;
        public readonly float HeadRadius;
        public readonly bool HasShoulders;
        public readonly Vector3 ChestCenter;
        public readonly Vector3 LeftShoulder;
        public readonly Vector3 RightShoulder;
        public readonly float ShoulderRadius;

        public HairColliders(
            Vector3 headCenter,
            float headRadius,
            bool hasShoulders,
            Vector3 chestCenter,
            Vector3 leftShoulder,
            Vector3 rightShoulder,
            float shoulderRadius)
        {
            HeadCenter = headCenter;
            HeadRadius = headRadius;
            HasShoulders = hasShoulders;
            ChestCenter = chestCenter;
            LeftShoulder = leftShoulder;
            RightShoulder = rightShoulder;
            ShoulderRadius = shoulderRadius;
        }
    }

    /// <summary>Mutable per-chain spring state (zero allocations once allocated on actor binding).</summary>
    public struct HairChainState
    {
        public Vector3 TipWorld;
        /// <summary>Tip velocity relative to the moving rest tip (lane B442: the spring lives in the head's frame).</summary>
        public Vector3 VelocityWorld;
        public Vector3 LastDisplacement;
        /// <summary>Unsaturated tip offset from the rest tip that the integrator carries between frames.</summary>
        public Vector3 Offset;
        public Vector3 PrevRestTip;
        public Vector3 PrevRestVelocity;
        public bool HasRestVelocity;
        public bool Initialized;
    }

    /// <summary>
    /// Pure drawn-game-time damped spring pendulum solver with head-sphere and shoulder-capsule collision.
    /// Substepped at <= 1/60 s so it remains unconditionally stable at x1..x4 speed and 30..240 fps.
    /// </summary>
    public static class PartyHairSolver
    {
        private const float MaxSubstep = 1f / 60f;
        private const int MaxSubsteps = 8;
        private const float SnapJumpSq = 100f; // 10 game units teleport / camera cut
        private const float MaxValidDt = 0.30f;

        /// <summary>Share of the rest tip's acceleration the hair feels as inertia, per unit of
        /// <see cref="HairChainProfile.InertiaScale"/> (lane B442).</summary>
        public const float InertiaShare = 0.5f;
        /// <summary>Largest rest-tip acceleration fed in as inertia, in game units/s^2 at world scale 1.</summary>
        public const float MaxInertiaAccel = 45f;
        private const float MaxRestSpeed = 100f;

        /// <summary>
        /// Steps one chain and returns its world-space tip displacement relative to <paramref name="restTipWorld"/>.
        /// Never reads wall-clock time: <paramref name="gameDt"/> and <paramref name="gameTime"/> come strictly
        /// from the drawn game update clock.
        /// <para>Lane B442: the spring and its damping act on the tip's offset from the moving rest tip, and only
        /// the rest tip's <i>acceleration</i> (starts, stops, turns, bobs) pushes the hair. Walking at a steady speed
        /// therefore leaves the hair in its authored shape; the old rule pushed on head velocity and damped the
        /// tip's world velocity, which pinned Yuna's back hair at its arc limit whenever she walked.</para>
        /// </summary>
        public static Vector3 StepChain(
            ref HairChainState state,
            in HairChainProfile chain,
            Vector3 rootWorld,
            Vector3 restTipWorld,
            in HairColliders colliders,
            float gameDt,
            double gameTime,
            int chainIndex,
            bool snap,
            float worldScale = 1f)
        {
            float scale = float.IsFinite(worldScale) && worldScale > 1e-4f ? worldScale : 1f;
            float snapJumpSq = SnapJumpSq * scale * scale;
            if (snap || !state.Initialized
                || !IsFinite(state.Offset) || !IsFinite(state.VelocityWorld)
                || !IsFinite(rootWorld) || !IsFinite(restTipWorld)
                || gameDt < 0f || gameDt > MaxValidDt
                || (restTipWorld - state.PrevRestTip).sqrMagnitude > snapJumpSq)
            {
                Vector3 rest = IsFinite(restTipWorld) ? restTipWorld : Vector3.zero;
                state.TipWorld = rest;
                state.VelocityWorld = Vector3.zero;
                state.LastDisplacement = Vector3.zero;
                state.Offset = Vector3.zero;
                state.PrevRestTip = rest;
                state.PrevRestVelocity = Vector3.zero;
                state.HasRestVelocity = false;
                state.Initialized = true;
                return Vector3.zero;
            }

            // Ensure no collider pushes restTipWorld itself outward at rest (only prevent inward penetration beyond rest).
            var effectiveColliders = ClampCollidersToRest(colliders, restTipWorld, chain.IsUpright);

            if (gameDt <= 1e-6f)
            {
                // Paused (e.g. EscMenu / World.Paused / Frozen) or identical drawn game instant: hold without stepping.
                Vector3 held = restTipWorld + state.LastDisplacement;
                ResolveAllCollisions(ref held, effectiveColliders, chain.IsUpright);
                state.TipWorld = held;
                return held - restTipWorld;
            }

            int steps = Mathf.Clamp(Mathf.CeilToInt(gameDt / MaxSubstep), 1, MaxSubsteps);
            float h = gameDt / steps;
            float omega = Mathf.Sqrt(Mathf.Max(chain.Stiffness, 1f));
            float damping = 2f * Mathf.Clamp(chain.DampingRatio, 0.25f, 1.5f) * omega;
            Vector3 rootFromRest = rootWorld - restTipWorld;
            float restLen = rootFromRest.magnitude;
            float maxDisp = Mathf.Max(chain.MaxDisplacement * scale, 0.05f * scale);

            // Subtle multi-harmonic ambient breeze keyed strictly to drawn game time (pauses when game pauses).
            Vector3 breezeForce = Vector3.zero;
            if (chain.BreezeAmplitude > 1e-5f)
            {
                double phase = gameTime * 2.1 + chainIndex * 1.37;
                float bx = (float)(Math.Sin(phase) * 0.65 + Math.Sin(phase * 1.73 + 0.8) * 0.35);
                float bz = (float)(Math.Cos(phase * 0.87 + 0.4) * 0.65 + Math.Sin(phase * 2.11) * 0.35);
                breezeForce = new Vector3(bx, 0f, bz) * (chain.BreezeAmplitude * scale * chain.Stiffness);
            }

            // Target rest with gentle gravity drape (0 on upright stiff hair such as Wakka's pompadour).
            Vector3 gravityAccel = chain.IsUpright ? Vector3.zero : Vector3.down * (chain.Gravity * scale);
            // Inertia: the rest tip's acceleration this frame (the first frame after a snap has none), clamped so
            // a sudden stop or turn swings gracefully instead of exploding.
            // Velocity capped at 100 units/s so a tiny game step cannot turn a small move into a huge kick.
            Vector3 restVel = Vector3.ClampMagnitude((restTipWorld - state.PrevRestTip) / gameDt, MaxRestSpeed * scale);
            // Review B442: the game moves bodies in 30 Hz updates and drawn frames interpolate between them, so the drawn
            // velocity changes in steps. Smooth it over one game update before differencing, so a stop's acceleration
            // spreads over the update instead of landing in one drawn frame (at 144 fps the clamp cut most of it away).
            if (state.HasRestVelocity) restVel = SmoothRestVelocity(state.PrevRestVelocity, restVel, gameDt);
            Vector3 restAcc = state.HasRestVelocity ? (restVel - state.PrevRestVelocity) / gameDt : Vector3.zero;
            Vector3 inertiaAccel = -Vector3.ClampMagnitude(restAcc, MaxInertiaAccel * scale)
                * (chain.InertiaScale * InertiaShare);
            state.PrevRestTip = restTipWorld;
            state.PrevRestVelocity = restVel;
            state.HasRestVelocity = true;

            Vector3 x = state.Offset;
            Vector3 vel = state.VelocityWorld;

            for (int s = 0; s < steps; s++)
            {
                Vector3 accel = -x * chain.Stiffness - vel * damping + gravityAccel + inertiaAccel + breezeForce;
                // Semi-implicit Euler (symplectic): framerate-independent spring integration under damping.
                vel += accel * h;
                x += vel * h;

                // Soft arc length constraint around root so strands swing on an arc instead of stretching radially.
                if (restLen > 0.1f * scale)
                {
                    Vector3 fromRoot = x - rootFromRest;
                    float curLen = fromRoot.magnitude;
                    if (curLen > 1e-4f)
                    {
                        float targetLen = Mathf.Lerp(curLen, restLen, 1f - Mathf.Exp(-40f * h));
                        x = rootFromRest + fromRoot * (targetLen / curLen);
                    }
                }

                // Hard arc limit only when genuinely exceeding maxDisp (preserves velocity across substeps at 30..240 fps).
                float dLen = x.magnitude;
                if (dLen > maxDisp)
                {
                    Vector3 radial = x / dLen;
                    x = radial * maxDisp;
                    float vOut = Vector3.Dot(vel, radial);
                    if (vOut > 0f) vel -= radial * vOut;
                }

                // Head sphere & shoulder capsule collision push-out.
                Vector3 tip = restTipWorld + x;
                Vector3 preCollide = tip;
                if (ResolveAllCollisions(ref tip, effectiveColliders, chain.IsUpright))
                {
                    Vector3 push = tip - preCollide;
                    float pLen = push.magnitude;
                    x = tip - restTipWorld;
                    if (pLen > 1e-5f)
                    {
                        Vector3 n = push / pLen;
                        float vn = Vector3.Dot(vel, n);
                        if (vn < 0f) vel -= n * (vn * 1.1f);
                    }
                }
            }

            state.Offset = x;
            state.TipWorld = restTipWorld + x;
            state.VelocityWorld = vel;
            // Apply smooth soft saturation once on the output displacement without mutating integrator velocity.
            Vector3 outDisp = x;
            float outLen = outDisp.magnitude;
            if (outLen > 1e-5f)
            {
                float softOut = maxDisp * outLen / (maxDisp + outLen * 0.5f);
                if (softOut < outLen) outDisp *= softOut / outLen;
            }
            Vector3 outTip = restTipWorld + outDisp;
            ResolveAllCollisions(ref outTip, effectiveColliders, chain.IsUpright);
            outDisp = outTip - restTipWorld;
            state.LastDisplacement = outDisp;
            state.Initialized = true;
            return outDisp;
        }

        /// <summary>Time constant of the rest-tip velocity smoothing: one game update (the game runs at 30 Hz).</summary>
        public const float RestVelocitySmoothing = 1f / 30f;

        /// <summary>Review B442: frame-rate independent low-pass of the rest tip's velocity (see <see cref="StepChain"/>).</summary>
        internal static Vector3 SmoothRestVelocity(Vector3 previous, Vector3 raw, float dt) =>
            previous + (raw - previous) * (1f - Mathf.Exp(-dt / RestVelocitySmoothing));

        private static HairColliders ClampCollidersToRest(in HairColliders c, Vector3 restTip, bool isUpright)
        {
            float headR = c.HeadRadius;
            if (headR > 1e-4f)
            {
                float dHead = Vector3.Distance(restTip, c.HeadCenter);
                if (dHead < headR) headR = dHead * 0.98f;
            }
            float shoulderR = c.ShoulderRadius;
            bool hasShoulders = c.HasShoulders;
            if (!isUpright && hasShoulders && shoulderR > 1e-4f)
            {
                float dL = DistToSegment(restTip, c.ChestCenter, c.LeftShoulder);
                float dR = DistToSegment(restTip, c.ChestCenter, c.RightShoulder);
                float minS = Mathf.Min(dL, dR);
                if (minS < shoulderR) shoulderR = minS * 0.98f;
            }
            return new HairColliders(c.HeadCenter, headR, hasShoulders, c.ChestCenter, c.LeftShoulder, c.RightShoulder, shoulderR);
        }

        private static float DistToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab2) : 0f;
            return Vector3.Distance(p, a + ab * t);
        }

        /// <summary>Pushes <paramref name="point"/> outside the head sphere and (for hanging hair) the neck/shoulder capsules.</summary>
        public static bool ResolveAllCollisions(ref Vector3 point, in HairColliders c, bool isUpright)
        {
            bool hit = false;
            if (c.HeadRadius > 1e-4f)
                hit |= ResolveSphere(ref point, c.HeadCenter, c.HeadRadius);
            if (!isUpright && c.HasShoulders && c.ShoulderRadius > 1e-4f)
            {
                hit |= ResolveCapsule(ref point, c.ChestCenter, c.LeftShoulder, c.ShoulderRadius);
                hit |= ResolveCapsule(ref point, c.ChestCenter, c.RightShoulder, c.ShoulderRadius);
                // Neck cylinder between chest and head center prevents back hair clipping through the nape/collar.
                hit |= ResolveCapsule(ref point, c.ChestCenter, c.HeadCenter, c.HeadRadius * 0.78f);
            }
            return hit;
        }

        public static bool ResolveSphere(ref Vector3 point, Vector3 center, float radius)
        {
            Vector3 rel = point - center;
            float d2 = rel.sqrMagnitude;
            float r2 = radius * radius;
            if (d2 >= r2) return false;
            if (d2 > 1e-8f)
                point = center + rel * (radius / Mathf.Sqrt(d2));
            else
                point = center + Vector3.up * radius;
            return true;
        }

        public static bool ResolveCapsule(ref Vector3 point, Vector3 a, Vector3 b, float radius)
        {
            Vector3 ab = b - a;
            float ab2 = ab.sqrMagnitude;
            float t = ab2 > 1e-8f ? Mathf.Clamp01(Vector3.Dot(point - a, ab) / ab2) : 0f;
            Vector3 closest = a + ab * t;
            return ResolveSphere(ref point, closest, radius);
        }

        private static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    }
}
