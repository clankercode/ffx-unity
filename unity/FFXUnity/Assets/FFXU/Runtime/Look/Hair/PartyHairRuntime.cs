// FFXU (lane B185, hair): per-frame Remastered party hair secondary-motion driver.
// Driven strictly by the drawn game clock (never wall clock), smooth at x1..x4 and high fps,
// snapping on camera cuts, teleports and room changes. Completely Off in Classic.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Steps 4-chain spring-pendulum secondary hair motion for visible party characters in Remastered look
    /// and uploads per-renderer world displacements via <see cref="MaterialPropertyBlock"/> (zero extra draw calls,
    /// zero per-frame allocations). Automatically deactivates and resets when Classic look is active.
    /// </summary>
    public static class PartyHairRuntime
    {
        public static bool Active { get; private set; }
        public static int ActiveActors { get; private set; }
        public static float LastMaxDisplacement { get; private set; }
        /// <summary>Lane B305: hanging strands stepped in the last frame, and their largest node offset from rest (world units).</summary>
        public static int ActiveStrands { get; private set; }
        public static float LastMaxStrandOffset { get; private set; }
        /// <summary>Lane B305: the largest hang amount (0 authored shape .. 1 fully hanging) of the last frame's strands.</summary>
        public static float LastHang { get; private set; }
        /// <summary>
        /// Lane B534 (self-tests): the last frame's game time step, and over its hair the largest strand tip travel (world),
        /// tip swing (from the strand's root), head move and offset-chain change (world units); strand resets in the frame.
        /// </summary>
        internal static float ProbeGameDt, ProbeTipTravel, ProbeTipSwing, ProbeRestSwing, ProbeHeadStep, ProbeChainStep, ProbeTilt, ProbeOffset;
        internal static int ProbeSnaps;
        /// <summary>Lane B534: the one actor slot the probe reads (-1: every actor).</summary>
        internal static int ProbeSlot = -1;
        /// <summary>
        /// Lane B534 (self-tests): when set, each step of the probed actor's strands appends one line (dt, authored down,
        /// floor, colliders, rest nodes before the step, positions after) so the solver can be replayed offline.
        /// </summary>
        internal static System.Text.StringBuilder? ProbeRecord;
        /// <summary>Lane B305: hanging strands off (dev flag <c>--no-hair-strands</c>, or the cost A/B): B185's offsets only.</summary>
        internal static bool StrandsOff;
        private static bool? _strandsFlag;
        internal static bool StrandsEnabled => !StrandsOff && !(_strandsFlag ??= GameSettings.Flag("no-hair-strands"));

        /// <summary>A drawn game-time gap above this is a teleport or a load, not a slow frame: hair snaps and holds.</summary>
        internal const float TeleportSeconds = 1f;

        /// <summary>
        /// The drawn game step for one frame. A gap above <see cref="TeleportSeconds"/>, or backwards, is a cut.
        /// Anything shorter is kept, clamped to the strand solver's substep budget, so ×8 at 30 fps still steps
        /// and a hitch between the old 0.35 s gate and a true teleport does not drop to zero.
        /// </summary>
        internal static float GameStep(double delta, out bool cut)
        {
            cut = delta < -0.001 || delta > TeleportSeconds;
            if (cut || !(delta > 0.0)) return 0f;
            float cap = HairStrandSolver.MaxSubstep * HairStrandSolver.MaxSubsteps;
            return (float)Math.Min(delta, cap);
        }

        private static readonly int LateUpdateSlot = LiveLookProfile.Register("FFXU.LiveLook.PartyHair");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode && !GameSettings.Flag("party-hair-batch")) return;
            var go = new GameObject("FFXU party hair") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
        }

        private sealed class ActorHairState
        {
            public ClassicLibrary.Instance? Model;
            public SkinnedMeshRenderer? Renderer;
            public PartyHairMeshInfo? Info;
            public HairSurface.Draw[]? Draws;
            public Transform? HeadBone;
            public Transform? ChestBone;
            public Transform? LeftShoulderBone;
            public Transform? RightShoulderBone;
            public readonly HairChainState[] Chains = new HairChainState[PartyHairProfile.ChainCount];
            /// <summary>Lane B305: per draw in <see cref="Draws"/>, its strands' state and its renderer's bones (null: no strands).</summary>
            public HairStrandState?[]? Strands;
            public Transform[]?[]? StrandBones;
            public Vector3 PrevHeadWorld;
            public bool HasPrevHead;
            public Vector3 PrevD0, PrevD1, PrevD2, PrevD3;
            public bool AppliedActive;
            public long LastSeenTick;

            public void Reset(ClassicLibrary.Instance? model)
            {
                Model = model;
                Renderer = null;
                Info = null;
                Draws = null;
                Strands = null;
                StrandBones = null;
                HeadBone = ChestBone = LeftShoulderBone = RightShoulderBone = null;
                for (int i = 0; i < Chains.Length; i++) Chains[i] = default;
                PrevHeadWorld = Vector3.zero;
                HasPrevHead = false;
                AppliedActive = false;
                LastSeenTick = 0;
            }
        }

        /// <summary>Runs after StateView3D (100) and ClothView (inside StateView3D) so bone transforms and _ClothBase are current.</summary>
        [DefaultExecutionOrder(155)]
        private sealed class Driver : MonoBehaviour
        {
            private static readonly int
                HairActiveId = Shader.PropertyToID("_FfxuHairActive"),
                HairDisp0Id = Shader.PropertyToID("_FfxuHairDisp0"),
                HairDisp1Id = Shader.PropertyToID("_FfxuHairDisp1"),
                HairDisp2Id = Shader.PropertyToID("_FfxuHairDisp2"),
                HairDisp3Id = Shader.PropertyToID("_FfxuHairDisp3"),
                HairHeadId = Shader.PropertyToID("_FfxuHairHead"),
                StrandRowsId = Shader.PropertyToID("_FfxuStrand"),
                StrandCountId = Shader.PropertyToID("_FfxuStrandCount");

            private readonly Dictionary<ushort, ActorHairState> _actors = new Dictionary<ushort, ActorHairState>(16);
            private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
            private readonly List<ushort> _stale = new List<ushort>(8);
            private string _level = "";
            private double _lastGameTime = -1.0;
            private long _tickSeq;

            private void OnDestroy()
            {
                ClearAll();
                Active = false;
                ActiveActors = 0;
                LastMaxDisplacement = 0f;
                ActiveStrands = 0;
                LastMaxStrandOffset = 0f;
            }

            private void LateUpdate()
            {
                using (LiveLookProfile.Enter(LateUpdateSlot)) LateUpdateBody();
                HairPrepCost.Tick();
            }

            private void LateUpdateBody()
            {
                if (!PartyHairSettings.Enabled)
                {
                    if (_actors.Count > 0) ClearAll();
                    Active = false;
                    ActiveActors = 0;
                    LastMaxDisplacement = 0f;
                    ActiveStrands = 0;
                    LastMaxStrandOffset = 0f;
                    _lastGameTime = -1.0;
                    return;
                }

                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                if (host == null || !host.Started || world == null || host.View.Current is not { } snap
                    || string.IsNullOrEmpty(world.MapLevel) || world.HideCharacters)
                {
                    if (_actors.Count > 0) ClearAll();
                    Active = false;
                    ActiveActors = 0;
                    LastMaxDisplacement = 0f;
                    ActiveStrands = 0;
                    LastMaxStrandOffset = 0f;
                    _lastGameTime = -1.0;
                    return;
                }

                // Hold previous room smoothly until the incoming room replaces it (matches ClothView/UnderwaterRuntime).
                if (world.MapLevel != snap.World.Level) return;

                bool roomChanged = world.MapLevel != _level;
                if (roomChanged)
                {
                    ClearAll();
                    _level = world.MapLevel;
                    _lastGameTime = -1.0;
                }

                // Strictly drawn game clock (Snapshot.GameTime blended by view.Alpha across x1..x4 speeds; never wall clock).
                var view = host.View;
                bool paused = snap.World.Paused || snap.Menus.EscMenu || GameStateView.Frozen;
                bool cut = view.Cut || roomChanged;
                double gameTime = !cut && view.Previous is { } prev && prev.World.Level == snap.World.Level
                    ? prev.GameTime + (snap.GameTime - prev.GameTime) * Mathf.Clamp01(view.Alpha)
                    : snap.GameTime;
                float gameDt;
                if (paused)
                {
                    gameDt = 0f;
                }
                else if (_lastGameTime < 0.0 || cut)
                {
                    gameDt = 0f;
                    _lastGameTime = gameTime;
                }
                else
                {
                    double delta = gameTime - _lastGameTime;
                    gameDt = GameStep(delta, out bool stepCut);
                    if (stepCut) cut = true;
                    _lastGameTime = gameTime;
                }

                _tickSeq++;
                ProbeGameDt = gameDt;
                ProbeTipTravel = ProbeTipSwing = ProbeRestSwing = ProbeHeadStep = ProbeChainStep = ProbeTilt = ProbeOffset = 0f;
                ProbeSnaps = 0;
                int activeCount = 0, strandCount = 0;
                float maxDisp = 0f, maxStrand = 0f, maxHang = 0f;
                bool strandsOn = StrandsEnabled;
                var actors = view.Actors();
                bool ownCamera = GameStateView.OwnCamera;

                for (int i = 0; i < actors.Count; i++)
                {
                    var f = actors[i];
                    var a = f.Actor;
                    // B194: a character the game hid only for its camera is shown in FFXU's own camera modes
                    // (f.Shown, B35); its hair keeps moving then. Any other hide (event, script) still skips it.
                    if (!f.Shown || a.Hidden != 0 && !ownCamera || a.Parent >= 0 || a.Alpha <= 0.01f || world.IsSlotPetrified(a.Slot)) continue;

                    var model = world.ActorModel(a.Slot);
                    if (model == null) continue;
                    // Skip replacement models (handled via ClothChainDriver bone chains).
                    if (world.RigView(a.Slot) is { IsReplacement: true }) continue;

                    if (!TryFindHairInfo(model, out var smr, out var info) || !PartyHairSettings.Includes(info!.Profile)) continue;

                    if (!_actors.TryGetValue(a.Slot, out var st))
                    {
                        st = new ActorHairState();
                        _actors[a.Slot] = st;
                    }

                    bool changed = !ReferenceEquals(st.Model, model) || st.Renderer != smr || !ReferenceEquals(st.Info, info)
                        || !ReferenceEquals(st.Draws, model.HairDraws);
                    bool snapActor = cut || changed;
                    bool probe = ProbeSlot < 0 || ProbeSlot == a.Slot;
                    if (changed)
                    {
                        DisableRenderer(st);
                        st.Reset(model);
                        st.Renderer = smr;
                        st.Info = info;
                        st.Draws = model.HairDraws;
                        ResolveBones(smr!, info!, st);
                        BindStrands(st);
                    }

                    if (st.HeadBone == null || st.Renderer == null || st.Info == null) continue;

                    Matrix4x4 bindToWorld = st.HeadBone.localToWorldMatrix * st.Info.HeadBindPose;
                    Vector3 headCenterWS = bindToWorld.MultiplyPoint3x4(st.Info.HeadCenterBind);
                    float worldScale = ExtractScale(bindToWorld);

                    // A head jump of more than 10 units is a cut or teleport: snap. The solver reads the head's
                    // motion from each chain's rest tip (lane B442), so no head velocity is passed on.
                    if (!snapActor && st.HasPrevHead && gameDt > 1e-5f
                        && (headCenterWS - st.PrevHeadWorld).sqrMagnitude > 100f)
                        snapActor = true;
                    if (probe && st.HasPrevHead && !snapActor)
                        ProbeHeadStep = Mathf.Max(ProbeHeadStep, (headCenterWS - st.PrevHeadWorld).magnitude);
                    st.PrevHeadWorld = headCenterWS;
                    st.HasPrevHead = true;

                    bool hasShoulders = st.ChestBone != null && st.LeftShoulderBone != null && st.RightShoulderBone != null;
                    var colliders = new HairColliders(
                        headCenterWS,
                        st.Info.Profile.HeadColliderRadius * worldScale,
                        hasShoulders,
                        hasShoulders ? st.ChestBone!.position : Vector3.zero,
                        hasShoulders ? st.LeftShoulderBone!.position : Vector3.zero,
                        hasShoulders ? st.RightShoulderBone!.position : Vector3.zero,
                        st.Info.Profile.ShoulderColliderRadius * worldScale);

                    Vector3 d0 = StepOne(st, 0, bindToWorld, colliders, gameDt, gameTime, snapActor, worldScale);
                    Vector3 d1 = StepOne(st, 1, bindToWorld, colliders, gameDt, gameTime, snapActor, worldScale);
                    Vector3 d2 = StepOne(st, 2, bindToWorld, colliders, gameDt, gameTime, snapActor, worldScale);
                    Vector3 d3 = StepOne(st, 3, bindToWorld, colliders, gameDt, gameTime, snapActor, worldScale);

                    float m = Mathf.Max(Mathf.Max(d0.magnitude, d1.magnitude), Mathf.Max(d2.magnitude, d3.magnitude));
                    if (m > maxDisp) maxDisp = m;
                    if (probe && !snapActor)
                        ProbeChainStep = Mathf.Max(ProbeChainStep, Mathf.Max(Mathf.Max((d0 - st.PrevD0).magnitude,
                            (d1 - st.PrevD1).magnitude), Mathf.Max((d2 - st.PrevD2).magnitude, (d3 - st.PrevD3).magnitude)));
                    st.PrevD0 = d0; st.PrevD1 = d1; st.PrevD2 = d2; st.PrevD3 = d3;

                    if (st.Draws != null)
                    {
                        float floorY = HairStrandSolver.FloorFor(
                            model.Root != null ? model.Root.transform.position.y : float.NegativeInfinity, colliders);
                        Vector3 authoredDown = HairStrandSolver.AuthoredDown(bindToWorld);
                        for (int di = 0; di < st.Draws.Length; di++)
                        {
                            var draw = st.Draws[di];
                            if (draw.Skin == null) continue;
                            var strands = strandsOn && st.Strands != null ? st.Strands[di] : null;
                            if (strands != null && draw.Strands != null && SkinNodes(draw.Strands, st.StrandBones![di]!, strands))
                            {
                                HairStrandSolver.Step(strands, authoredDown, colliders, floorY, gameDt, snapActor, worldScale);
                                if (probe && ProbeRecord != null) Record(ProbeRecord, di, strands, authoredDown, colliders, floorY, gameDt, snapActor);
                                HairStrandSolver.WriteRows(strands);
                                strandCount += strands.Count;
                                maxHang = Mathf.Max(maxHang, HairStrandSolver.HangAmount(authoredDown));
                                if (strands.LastMaxOffset > maxStrand) maxStrand = strands.LastMaxOffset;
                                if (probe)
                                {
                                    ProbeTipTravel = Mathf.Max(ProbeTipTravel, strands.LastTipTravel);
                                    ProbeTipSwing = Mathf.Max(ProbeTipSwing, strands.LastTipSwing);
                                    ProbeRestSwing = Mathf.Max(ProbeRestSwing, strands.LastRestSwing);
                                    ProbeTilt = Mathf.Max(ProbeTilt, Vector3.Angle(authoredDown, Vector3.down));
                                    ProbeOffset = Mathf.Max(ProbeOffset, strands.LastMaxOffset);
                                    if (strands.LastSnapped) ProbeSnaps++;
                                }
                            }
                            else
                            {
                                // Off or unskinned: the next time on starts from rest.
                                if (st.Strands != null && st.Strands[di] is { } idle) idle.Initialized = false;
                                strands = null;
                            }
                            ApplyBlocks(draw.Skin, draw.Slots, d0, d1, d2, d3, headCenterWS, colliders.HeadRadius, strands);
                        }
                    }
                    else ApplyBlocks(st.Renderer, st.Info.HairSubmeshes, d0, d1, d2, d3, headCenterWS, colliders.HeadRadius);
                    st.AppliedActive = true;
                    st.LastSeenTick = _tickSeq;
                    activeCount++;
                }

                // Disable and prune any actor not actively rendered this frame (hidden, faded, portrait-staged or swapped).
                if (_actors.Count > activeCount)
                {
                    _stale.Clear();
                    foreach (var kv in _actors)
                    {
                        if (kv.Value.LastSeenTick != _tickSeq)
                            _stale.Add(kv.Key);
                    }
                    for (int i = 0; i < _stale.Count; i++)
                    {
                        ushort slot = _stale[i];
                        DisableRenderer(_actors[slot]);
                        _actors.Remove(slot);
                    }
                }

                Active = activeCount > 0;
                ActiveActors = activeCount;
                LastMaxDisplacement = maxDisp;
                ActiveStrands = strandCount;
                LastMaxStrandOffset = maxStrand;
                LastHang = maxHang;
            }

            /// <summary>Lane B305: a state and the bones for every draw with strands (once, when the actor's hair changes).</summary>
            private static void BindStrands(ActorHairState st)
            {
                if (st.Draws == null) return;
                for (int di = 0; di < st.Draws.Length; di++)
                {
                    var draw = st.Draws[di];
                    if (draw.Strands == null || draw.Skin == null) continue;
                    st.Strands ??= new HairStrandState?[st.Draws.Length];
                    st.StrandBones ??= new Transform[]?[st.Draws.Length];
                    st.Strands[di] = new HairStrandState(draw.Strands.Count);
                    st.StrandBones[di] = draw.Skin.bones;
                }
            }

            /// <summary>Lane B534: one line of <see cref="ProbeRecord"/> for the strands just stepped.</summary>
            private static void Record(System.Text.StringBuilder sb, int draw, HairStrandState s, Vector3 down, in HairColliders c,
                float floorY, float dt, bool snap)
            {
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                void V(Vector3 v) => sb.Append(' ').Append(v.x.ToString("R", ci)).Append(' ').Append(v.y.ToString("R", ci))
                    .Append(' ').Append(v.z.ToString("R", ci));
                sb.Append(Time.frameCount).Append(' ').Append(draw).Append(' ').Append(s.Count).Append(' ')
                    .Append(dt.ToString("R", ci)).Append(' ').Append(snap ? 1 : 0).Append(' ').Append(floorY.ToString("R", ci));
                V(down); V(c.HeadCenter);
                sb.Append(' ').Append(c.HeadRadius.ToString("R", ci)).Append(' ').Append(c.HasShoulders ? 1 : 0);
                V(c.ChestCenter); V(c.LeftShoulder); V(c.RightShoulder);
                sb.Append(' ').Append(c.ShoulderRadius.ToString("R", ci));
                for (int n = 0; n < s.Rest.Length; n++) V(s.Rest[n]);
                for (int n = 0; n < s.Pos.Length; n++) V(s.Pos[n]);
                sb.Append('\n');
            }

            /// <summary>Lane B305: each node where the skin puts it this frame (its two bones, as the renderer skins the sheet).</summary>
            private static bool SkinNodes(HairStrandSet set, Transform[] bones, HairStrandState state)
            {
                int nodes = set.Count * HairStrandSet.Nodes;
                for (int n = 0; n < nodes; n++)
                {
                    Vector3 p = Vector3.zero;
                    float total = 0f;
                    for (int b = 0; b < HairStrandSet.BonesPerNode; b++)
                    {
                        int o = n * HairStrandSet.BonesPerNode + b;
                        float w = set.NodeWeight[o];
                        if (w <= 0f) continue;
                        int bone = set.NodeBone[o];
                        if ((uint)bone >= (uint)bones.Length || bones[bone] == null) return false;
                        p += bones[bone].localToWorldMatrix.MultiplyPoint3x4(set.NodeLocal[o]) * w;
                        total += w;
                    }
                    if (total <= 1e-6f) return false;
                    state.Rest[n] = p / total;
                }
                return true;
            }

            private static Vector3 StepOne(
                ActorHairState st,
                int idx,
                in Matrix4x4 bindToWorld,
                in HairColliders colliders,
                float gameDt,
                double gameTime,
                bool snap,
                float worldScale)
            {
                var info = st.Info!;
                Vector3 rootWS = bindToWorld.MultiplyPoint3x4(info.ChainRootsBind[idx]);
                Vector3 tipWS = bindToWorld.MultiplyPoint3x4(info.ChainTipsBind[idx]);
                return PartyHairSolver.StepChain(
                    ref st.Chains[idx],
                    info.Profile.Chains[idx],
                    rootWS,
                    tipWS,
                    colliders,
                    gameDt,
                    gameTime,
                    idx,
                    snap,
                    worldScale);
            }

            private void ApplyBlocks(
                SkinnedMeshRenderer smr,
                int[] submeshes,
                Vector3 d0, Vector3 d1, Vector3 d2, Vector3 d3,
                Vector3 headCenter, float headRadius, HairStrandState? strands = null)
            {
                Vector4 v0 = new Vector4(d0.x, d0.y, d0.z, 0f);
                Vector4 v1 = new Vector4(d1.x, d1.y, d1.z, 0f);
                Vector4 v2 = new Vector4(d2.x, d2.y, d2.z, 0f);
                Vector4 v3 = new Vector4(d3.x, d3.y, d3.z, 0f);
                Vector4 vh = new Vector4(headCenter.x, headCenter.y, headCenter.z, headRadius);
                for (int i = 0; i < submeshes.Length; i++)
                {
                    int sub = submeshes[i];
                    smr.GetPropertyBlock(_block, sub);
                    _block.SetFloat(HairActiveId, 1f);
                    _block.SetVector(HairDisp0Id, v0);
                    _block.SetVector(HairDisp1Id, v1);
                    _block.SetVector(HairDisp2Id, v2);
                    _block.SetVector(HairDisp3Id, v3);
                    _block.SetVector(HairHeadId, vh);
                    // Lane B305: the strands' segment transforms (none: the sheet keeps B185's offsets).
                    if (strands != null) _block.SetVectorArray(StrandRowsId, strands.Rows);
                    _block.SetFloat(StrandCountId, strands != null ? strands.Count : 0f);
                    smr.SetPropertyBlock(_block, sub);
                }
            }

            private void DisableRenderer(ActorHairState st)
            {
                if (!st.AppliedActive || st.Renderer == null || st.Info == null) return;
                if (st.Draws != null)
                {
                    foreach (var draw in st.Draws)
                        if (draw.Skin != null) DisableBlocks(draw.Skin, draw.Slots);
                }
                else DisableBlocks(st.Renderer, st.Info.HairSubmeshes);
                st.AppliedActive = false;
            }

            private void DisableBlocks(SkinnedMeshRenderer renderer, int[] subs)
            {
                for (int i = 0; i < subs.Length; i++)
                {
                    int sub = subs[i];
                    renderer.GetPropertyBlock(_block, sub);
                    _block.SetFloat(HairActiveId, 0f);
                    _block.SetVector(HairDisp0Id, Vector4.zero);
                    _block.SetVector(HairDisp1Id, Vector4.zero);
                    _block.SetVector(HairDisp2Id, Vector4.zero);
                    _block.SetVector(HairDisp3Id, Vector4.zero);
                    _block.SetFloat(StrandCountId, 0f);
                    renderer.SetPropertyBlock(_block, sub);
                }
            }

            private void ClearAll()
            {
                foreach (var kv in _actors) DisableRenderer(kv.Value);
                _actors.Clear();
            }

            private static bool TryFindHairInfo(ClassicLibrary.Instance model, out SkinnedMeshRenderer? smr, out PartyHairMeshInfo? info)
            {
                if (model.HairInfo != null && model.HairRenderer != null)
                {
                    smr = model.HairRenderer;
                    info = model.HairInfo;
                    return true;
                }
                smr = null;
                info = null;
                return false;
            }

            private static void ResolveBones(SkinnedMeshRenderer smr, PartyHairMeshInfo info, ActorHairState st)
            {
                var bones = smr.bones;
                if (bones == null || (uint)info.HeadUnityBone >= (uint)bones.Length) return;
                st.HeadBone = bones[info.HeadUnityBone];
                if (st.HeadBone == null) return;

                // Resolve chest/neck and left/right shoulder bones from bind-pose geometry relative to head.
                var mesh = smr.sharedMesh;
                if (mesh == null) return;
                var binds = mesh.bindposes;
                if (binds == null || binds.Length != bones.Length) return;

                Vector3 headBind = info.HeadCenterBind;
                float bestChest = float.MaxValue, bestL = float.MaxValue, bestR = float.MaxValue;
                for (int i = 0; i < bones.Length; i++)
                {
                    if (i == info.HeadUnityBone || bones[i] == null) continue;
                    Matrix4x4 inv = binds[i].inverse;
                    Vector3 bp = new Vector3(inv.m03, inv.m13, inv.m23);
                    float dy = bp.y - headBind.y; // +Y is downward toward chest/shoulders in bind space
                    if (dy < 0.8f || dy > 4.2f) continue;
                    float dx = -(bp.x - headBind.x); // +X is character's right
                    float absX = Mathf.Abs(dx);

                    // Midline neck/upper-chest bone
                    if (absX < 0.55f && dy >= 1.2f && dy <= 3.6f)
                    {
                        float score = Mathf.Abs(dy - 2.3f) + absX * 2f;
                        if (score < bestChest) { bestChest = score; st.ChestBone = bones[i]; }
                    }
                    // Left shoulder / upper arm (dx < -1.0)
                    if (dx < -0.9f && dx > -4.5f && dy >= 1.2f && dy <= 3.6f)
                    {
                        float score = Mathf.Abs(dx + 2.0f) + Mathf.Abs(dy - 2.2f);
                        if (score < bestL) { bestL = score; st.LeftShoulderBone = bones[i]; }
                    }
                    // Right shoulder / upper arm (dx > +1.0)
                    if (dx > 0.9f && dx < 4.5f && dy >= 1.2f && dy <= 3.6f)
                    {
                        float score = Mathf.Abs(dx - 2.0f) + Mathf.Abs(dy - 2.2f);
                        if (score < bestR) { bestR = score; st.RightShoulderBone = bones[i]; }
                    }
                }
            }

            private static float ExtractScale(in Matrix4x4 m)
            {
                Vector3 c0 = new Vector3(m.m00, m.m10, m.m20);
                float s = c0.magnitude;
                return float.IsFinite(s) && s > 1e-4f ? s : 1f;
            }
        }
    }
}
