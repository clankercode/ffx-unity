// FFXU (lane B57, blob-shadows): soft depth-projected character ground shadows in Classic and Remastered (Shadows Off).
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// Draws soft, light-aligned ground shadows under visible nearby characters in Classic and in Remastered while
    /// Settings › Graphics › Shadows is Off. In Remastered with Shadows Low or High, the pass is removed from
    /// <see cref="LookPasses"/> and nothing extra is drawn on top of the real-time shadows.
    /// </summary>
    public static class GroundShadowView
    {
        /// <summary>Test/benchmark override: when true, suppresses ground shadows on the fly without restarting.</summary>
        public static bool ForceDisabled { get; set; }

        /// <summary>Whether the ground-shadow pass is active this frame.</summary>
        public static bool Active { get; private set; }

        /// <summary>Number of characters with ground shadows prepared this frame.</summary>
        public static int CasterCount { get; private set; }

        /// <summary>Diagnostics/checks: frames the pass actually rendered, boxes drawn, and shape cache hits/rebuilds.</summary>
        public static long FramesDrawn { get; private set; }
        public static long BoxesDrawn { get; private set; }
        public static long ShapesRebuilt { get; private set; }
        public static long ShapesReused { get; private set; }

        /// <summary>Resets diagnostic counters (used by self-tests between phases).</summary>
        public static void ResetCounters() { FramesDrawn = 0; BoxesDrawn = 0; ShapesRebuilt = 0; ShapesReused = 0; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode && !GameSettings.Flag("ground-shadows-batch")) return;
            var go = new GameObject("FFXU ground shadows") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
        }

        /// <summary>Lane B166: the node a replacement's shadow foot follows: the socket (the game's foot point) when the
        /// bone driver poses it, or, failing that, the bone of the same meaning (an unposed attach point would hold the
        /// shadow's foot at rest).</summary>
        internal static Transform? Named(Animation.IRigView rig, string socket, string bone) =>
            rig.PosedSocketNode(socket, bone) ?? rig.Bone(bone);

        private sealed class CasterCache
        {
            public ClassicLibrary.Instance? Model;
            public Transform? Root;
            public GroundShadowBoneSelection Selection;
            public Transform? FootL, FootR, PelvisA, PelvisB, TorsoA, TorsoB, HeadA, HeadB, Top;
            public bool SkeletonSampled;
            public int ResampleAttempts;
            public readonly List<Renderer> Renderers = new List<Renderer>(8);
            public bool RenderersCached;

            public bool HasShape;
            public bool HasBox;
            public long Decoded = long.MinValue;
            public Vector3 RootPos;
            public Vector3 RootRight;
            public Vector3 RootUp;
            public Vector3 RootScale;
            public Vector3 LightTravel;
            public GroundShadowShape Shape;
            public GroundShadowBox Box;

            public readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
            public bool BlockValid;
            public float BlockFade = -1f;
            public float BlockDirStrength = -1f;
            public float BlockContactStrength = -1f;

            public void ResetModel(ClassicLibrary.Instance? model, Transform root)
            {
                Model = model;
                Root = root;
                Selection = default;
                FootL = FootR = PelvisA = PelvisB = TorsoA = TorsoB = HeadA = HeadB = Top = null;
                SkeletonSampled = false;
                ResampleAttempts = 0;
                Renderers.Clear();
                RenderersCached = false;
                HasShape = false;
                HasBox = false;
                Decoded = long.MinValue;
                BlockValid = false;
            }
        }

        private struct Caster
        {
            public CasterCache Cache;
            public float Fade;
        }

        private struct Candidate
        {
            public ushort Slot;
            public Transform Root;
            public Vector3 RootPos;
            public float DistanceSq;
            public float Alpha;
        }

        /// <summary>Runs after StateView3D (100) and ShadowView (150) so all actors are posed and camera is placed.</summary>
        [DefaultExecutionOrder(160)]
        private sealed class Driver : MonoBehaviour
        {
            private static readonly int
                SceneDepthId = Shader.PropertyToID("_FfxuSceneDepth"),
                ToLightId = Shader.PropertyToID("_GSToLight"),
                WorldToBoxId = Shader.PropertyToID("_GSWorldToBox"),
                RootId = Shader.PropertyToID("_GSRoot"),
                FootLId = Shader.PropertyToID("_GSFootL"),
                FootRId = Shader.PropertyToID("_GSFootR"),
                PelvisId = Shader.PropertyToID("_GSPelvis"),
                TorsoId = Shader.PropertyToID("_GSTorso"),
                HeadId = Shader.PropertyToID("_GSHead"),
                ParamsId = Shader.PropertyToID("_GSParams"),
                StencilRefId = Shader.PropertyToID("_GSStencilRef");

            private readonly bool _cliDisabled = GameSettings.Flag("no-blob-shadows");
            private readonly Caster[] _casters = new Caster[GroundShadowRule.MaxCasters];
            private readonly Material?[] _slotMaterials = new Material?[GroundShadowRule.MaxCasters];
            private readonly Candidate[] _candidates = new Candidate[64];
            private readonly Dictionary<ushort, CasterCache> _cache = new Dictionary<ushort, CasterCache>(32);
            private readonly List<Transform> _bones = new List<Transform>(96);
            private readonly List<int> _parents = new List<int>(96);
            private readonly List<int> _elements = new List<int>(96);
            private readonly List<Matrix4x4> _rests = new List<Matrix4x4>(96);
            private readonly List<Vector3> _bonePositions = new List<Vector3>(96);
            private readonly List<Renderer> _renderers = new List<Renderer>(16);

            private Material? _material;
            private Mesh? _box;
            private Pass? _pass;
            private bool _registered;
            private bool _warmedSkeleton;

            private int _count;
            private string _level = "";
            private bool _rebuiltRoom;
            private bool _drawBoxes = true;
            private bool _drawFloorMesh;
            private Mesh? _floorMesh;
            private Matrix4x4 _floorMatrix = Matrix4x4.identity;
            private Vector3 _travel = ShadowRule.FromAngles(ShadowRule.DefaultElevation, ShadowRule.DefaultBearing);
            private float _strength = ShadowRule.MaxStrength;

            private void Awake()
            {
                var shader = Resources.Load<Shader>("FfxuGroundShadow");
                if (shader == null || !shader.isSupported) return;
                _material = new Material(shader) { name = "FFXU ground shadow", hideFlags = HideFlags.HideAndDontSave };
                _box = CreateBoxMesh();
                _pass = new Pass(this);
                WarmRule();
            }

            /// <summary>Lane B75: JIT-warms GroundShadowRule at startup so the first switch to Classic doesn't stall.</summary>
            private void WarmRule()
            {
                _bonePositions.Clear();
                _bonePositions.Add(Vector3.zero);
                _bonePositions.Add(new Vector3(-1f, 0.5f, 0f));
                _bonePositions.Add(new Vector3(1f, 0.5f, 0f));
                _bonePositions.Add(new Vector3(0f, 9f, 0f));
                _bonePositions.Add(new Vector3(0f, 14f, 0f));
                _bonePositions.Add(new Vector3(0f, 18f, 0f));
                GroundShadowRule.ShouldCast(0, true, 1f, 0, -1, "warm");
                GroundShadowRule.DistanceFade(100f);
                var shape = GroundShadowRule.BuildShape(Vector3.zero, Vector3.right, _bonePositions, null);
                var sel = GroundShadowRule.SelectSampledBones(Vector3.zero, Vector3.right, _bonePositions);
                GroundShadowRule.BuildShapeFromSampled(
                    Vector3.zero, Vector3.right, sel,
                    true, _bonePositions[1], true, _bonePositions[2],
                    true, _bonePositions[3], true, _bonePositions[4],
                    true, _bonePositions[5], true, _bonePositions[5]);
                GroundShadowRule.ShouldRebuildShape(true, 1, 1, Vector3.zero, Vector3.zero, Vector3.right, Vector3.right, Vector3.up, Vector3.up, Vector3.one, Vector3.one);
                GroundShadowRule.ShouldRebuildBox(true, false, _travel, _travel);
                GroundShadowRule.BuildBox(shape, _travel);
                GroundShadowRule.RoomStrengths(new ShadowLight(_travel, _strength), out _, out _);
                _bonePositions.Clear();
            }

            private void OnDestroy()
            {
                SetRegistered(false);
                Active = false;
                CasterCount = 0;
                _cache.Clear();
                _level = "";
                if (_material != null) Destroy(_material);
                for (int i = 0; i < _slotMaterials.Length; i++)
                {
                    if (_slotMaterials[i] != null) Destroy(_slotMaterials[i]);
                    _slotMaterials[i] = null;
                }
                if (_box != null) Destroy(_box);
                _material = null;
                _box = null;
                _pass = null;
            }

            private void SetRegistered(bool want)
            {
                if (_pass == null || want == _registered) return;
                if (want) LookPasses.Add(_pass);
                else LookPasses.Remove(_pass);
                _registered = want;
            }

            private static readonly int LateUpdateSlot = LiveLookProfile.Register("FFXU.LiveLook.GroundShadows");

            private void LateUpdate()
            {
                using (LiveLookProfile.Enter(LateUpdateSlot)) LateUpdateBody();
            }

            private void LateUpdateBody()
            {
                if (_material == null || _box == null || _pass == null) { Active = false; CasterCount = 0; return; }

                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                var camera = StateView3D.ClassicCamera;
                bool hideActors = world == null || world.HideCharacters;
                bool shouldDraw = GroundShadowRule.ShouldDraw(
                    ShadowSettings.Quality, LiveLook.Classic, hideActors, _cliDisabled || ForceDisabled, ShadowView.FallbackActive);

                if (!shouldDraw || host == null || !host.Started || world == null || camera == null
                    || host.View.Current is not { } snap || string.IsNullOrEmpty(world.MapLevel))
                {
                    if (!_warmedSkeleton && !LiveLook.ClassicOnly && host is { Started: true } && world != null
                        && host.View.Current != null && !string.IsNullOrEmpty(world.MapLevel))
                    {
                        var warmActors = host.View.Actors();
                        for (int i = 0; i < warmActors.Count; i++)
                        {
                            var wa = warmActors[i].Actor;
                            if (!GroundShadowRule.ShouldCast(wa.Kind, warmActors[i].Shown, wa.Alpha, wa.Hidden, wa.Parent, wa.Model)) continue;
                            var warmRoot = world.ActorRoot(wa.Slot);
                            if (warmRoot == null) continue;
                            _bonePositions.Clear();
                            if (world.RigView(wa.Slot) is { } warmRig && warmRig.Skeleton(_bones, _parents, _elements, _rests))
                            {
                                for (int b = 0; b < _bones.Count; b++)
                                    if (_bones[b] != null) _bonePositions.Add(_bones[b].position);
                            }
                            _renderers.Clear();
                            world.Renderers(wa.Slot, _renderers);
                            var warmShape = GroundShadowRule.BuildShape(warmRoot.position, warmRoot.right, _bonePositions, null);
                            GroundShadowRule.BuildBox(warmShape, _travel);
                            LookPasses.Add(_pass);
                            LookPasses.Remove(_pass);
                            _bones.Clear(); _parents.Clear(); _elements.Clear(); _rests.Clear(); _bonePositions.Clear(); _renderers.Clear();
                            _warmedSkeleton = true;
                            break;
                        }
                    }
                    if (host == null || !host.Started || world == null || string.IsNullOrEmpty(world.MapLevel))
                    {
                        _cache.Clear();
                        _level = "";
                    }
                    _count = 0;
                    _drawBoxes = true;
                    _drawFloorMesh = false;
                    _floorMesh = null;
                    Active = false;
                    CasterCount = 0;
                    SetRegistered(false);
                    return;
                }

                // Update room key-light travel direction & strength using the same rule as Remastered shadows.
                Vector3 toward = Vector3.zero, key = Vector3.zero;
                if (snap.Look is { Valid: true } look && look.Lights.Count > 0)
                {
                    var l = look.Lights[0];
                    toward = ShadowView.KeyLightDirection(l);
                    key = l.Colour * Mathf.Max(l.Level, 0f);
                }
                var ambient = snap.Look is { Valid: true } a ? a.Ambient + a.CharacterAmbient : Vector3.one * 0.42f;
                bool rebuiltRoom = world.RoomRebuilt;
                var wantLight = ShadowRule.For(world.MapLevel, toward, key, ambient, rebuiltRoom);
                if (world.MapLevel != _level || rebuiltRoom != _rebuiltRoom)
                {
                    if (world.MapLevel != _level) _cache.Clear();
                    _level = world.MapLevel;
                    _rebuiltRoom = rebuiltRoom;
                    _travel = wantLight.Travel;
                    _strength = wantLight.Strength;
                }
                else
                {
                    float t = Time.unscaledDeltaTime <= 0f ? 1f : Mathf.Clamp01(Time.unscaledDeltaTime / ShadowView.Ease);
                    var slerped = Vector3.Slerp(_travel, wantLight.Travel, t);
                    _travel = slerped.sqrMagnitude > 1e-6f ? slerped.normalized : wantLight.Travel;
                    _strength = Mathf.Lerp(_strength, wantLight.Strength, t);
                }

                // Collect eligible visible characters within range, sorted nearest-first if there are more than MaxCasters.
                Vector3 camPos = camera.transform.position;
                float maxDistSq = GroundShadowRule.MaxDistance * GroundShadowRule.MaxDistance;
                int candCount = 0;
                var actors = host.View.Actors();
                for (int i = 0; i < actors.Count; i++)
                {
                    var f = actors[i];
                    var actor = f.Actor;
                    if (!GroundShadowRule.ShouldCast(actor.Kind, f.Shown, actor.Alpha, actor.Hidden, actor.Parent, actor.Model))
                        continue;
                    var root = world.ActorRoot(actor.Slot);
                    if (root == null || !root.gameObject.activeInHierarchy) continue;
                    Vector3 rootPos = root.position;
                    float distSq = (rootPos - camPos).sqrMagnitude;
                    if (distSq >= maxDistSq) continue;
                    if (candCount < _candidates.Length)
                    {
                        _candidates[candCount++] = new Candidate
                        {
                            Slot = actor.Slot,
                            Root = root,
                            RootPos = rootPos,
                            DistanceSq = distSq,
                            Alpha = Mathf.Clamp01(actor.Alpha),
                        };
                    }
                }

                // Insertion sort by distance when needed (small N, zero allocations).
                if (candCount > GroundShadowRule.MaxCasters)
                {
                    for (int i = 1; i < candCount; i++)
                    {
                        var cur = _candidates[i];
                        int j = i - 1;
                        while (j >= 0 && _candidates[j].DistanceSq > cur.DistanceSq)
                        {
                            _candidates[j + 1] = _candidates[j];
                            j--;
                        }
                        _candidates[j + 1] = cur;
                    }
                }

                long decoded = host.View.Decoded;
                int take = Math.Min(candCount, GroundShadowRule.MaxCasters);
                int built = 0;
                for (int i = 0; i < take; i++)
                {
                    var cand = _candidates[i];
                    float distFade = GroundShadowRule.DistanceFade(Mathf.Sqrt(cand.DistanceSq));
                    float fade = distFade * cand.Alpha;
                    if (fade <= 0.005f) continue;

                    var model = world.ActorModel(cand.Slot);
                    if (!_cache.TryGetValue(cand.Slot, out var entry))
                    {
                        entry = new CasterCache();
                        _cache[cand.Slot] = entry;
                    }
                    if (!ReferenceEquals(entry.Model, model) || entry.Root != cand.Root)
                        entry.ResetModel(model, cand.Root);

                    Vector3 rootPos = cand.RootPos;
                    Vector3 rootRight = cand.Root.right;
                    Vector3 rootUp = cand.Root.up;
                    Vector3 rootScale = cand.Root.localScale;
                    bool forceRebuild = world.OverrideOf(cand.Slot) != null;

                    bool needsSample = !entry.SkeletonSampled
                        || ((!entry.Selection.Valid || entry.FootL == null || entry.FootR == null)
                            && entry.ResampleAttempts < 8
                            && entry.Decoded != decoded);

                    bool rebuildShape = needsSample || GroundShadowRule.ShouldRebuildShape(
                        entry.HasShape, entry.Decoded, decoded,
                        entry.RootPos, rootPos, entry.RootRight, rootRight, entry.RootUp, rootUp, entry.RootScale, rootScale, forceRebuild);

                    if (rebuildShape)
                    {
                        if (needsSample)
                            SampleCasterModel(world, cand.Slot, rootPos, rootRight, entry);

                        if (entry.Selection.Valid)
                        {
                            entry.Shape = BuildFromCachedBones(rootPos, rootRight, entry);
                        }
                        else
                        {
                            Bounds? fallback = ReadFallbackBounds(world, cand.Slot, entry);
                            entry.Shape = GroundShadowRule.BuildShape(rootPos, rootRight, null, fallback);
                        }
                        entry.Decoded = decoded;
                        entry.RootPos = rootPos;
                        entry.RootRight = rootRight;
                        entry.RootUp = rootUp;
                        entry.RootScale = rootScale;
                        entry.HasShape = true;
                        entry.BlockValid = false;
                        ShapesRebuilt++;
                    }
                    else
                    {
                        ShapesReused++;
                    }

                    bool rebuildBox = GroundShadowRule.ShouldRebuildBox(entry.HasBox, rebuildShape, entry.LightTravel, _travel);
                    if (rebuildBox)
                    {
                        entry.Box = GroundShadowRule.BuildBox(entry.Shape, _travel);
                        entry.LightTravel = _travel;
                        entry.HasBox = true;
                        entry.BlockValid = false;
                    }

                    _casters[built++] = new Caster { Cache = entry, Fade = fade };
                }

                _count = built;
                bool hasFloor = world.RebuiltRoom != null && world.RebuiltRoom.TryGetActiveFloor(out _floorMesh, out _floorMatrix);
                if (!hasFloor) _floorMesh = null;
                GroundShadowRule.ProjectionTargets(hasFloor, world.MapParts.Count > 0, out _drawBoxes, out _drawFloorMesh);
                if (_drawFloorMesh && built > 0) EnsureSlotMaterials(built);
                CasterCount = built;
                Active = built > 0;
                SetRegistered(built > 0);
            }

            private void EnsureSlotMaterials(int count)
            {
                if (_material == null) return;
                int limit = Math.Min(count, _slotMaterials.Length);
                for (int i = 0; i < limit; i++)
                {
                    if (_slotMaterials[i] != null) continue;
                    var slotMat = new Material(_material) { name = $"FFXU ground shadow slot {i + 1}", hideFlags = HideFlags.HideAndDontSave };
                    slotMat.SetInt(StencilRefId, GroundShadowRule.CasterStencilRef(i));
                    _slotMaterials[i] = slotMat;
                }
            }

            private void SampleCasterModel(StateView3D world, ushort slot, Vector3 rootPos, Vector3 rootRight, CasterCache entry)
            {
                entry.SkeletonSampled = true;
                entry.ResampleAttempts++;
                _bonePositions.Clear();
                // lane B166: read through the rig seam. Classic (and Remastered without a replacement) lists the same driven
                // bones as before and keeps the height-band pick; a replacement names its own feet, hips, chest and head.
                var rig = world.RigView(slot);
                if (rig is { Mapped: true } && SampleNamed(rig, rootPos, rootRight, entry)) return;
                if (rig != null && rig.Skeleton(_bones, _parents, _elements, _rests) && _bones.Count > 0)
                {
                    for (int b = 0; b < _bones.Count; b++)
                    {
                        var bt = _bones[b];
                        _bonePositions.Add(bt != null ? bt.position : new Vector3(float.NaN, float.NaN, float.NaN));
                    }
                    var sel = GroundShadowRule.SelectSampledBones(rootPos, rootRight, _bonePositions);
                    if (sel.Valid && (!entry.Selection.Valid || (sel.FootL >= 0 && sel.FootR >= 0)))
                    {
                        entry.Selection = sel;
                        entry.FootL = sel.FootL >= 0 && sel.FootL < _bones.Count ? _bones[sel.FootL] : null;
                        entry.FootR = sel.FootR >= 0 && sel.FootR < _bones.Count ? _bones[sel.FootR] : null;
                        entry.PelvisA = sel.PelvisA >= 0 && sel.PelvisA < _bones.Count ? _bones[sel.PelvisA] : null;
                        entry.PelvisB = sel.PelvisB >= 0 && sel.PelvisB < _bones.Count ? _bones[sel.PelvisB] : null;
                        entry.TorsoA = sel.TorsoA >= 0 && sel.TorsoA < _bones.Count ? _bones[sel.TorsoA] : null;
                        entry.TorsoB = sel.TorsoB >= 0 && sel.TorsoB < _bones.Count ? _bones[sel.TorsoB] : null;
                        entry.HeadA = sel.HeadA >= 0 && sel.HeadA < _bones.Count ? _bones[sel.HeadA] : null;
                        entry.HeadB = sel.HeadB >= 0 && sel.HeadB < _bones.Count ? _bones[sel.HeadB] : null;
                        entry.Top = sel.Top >= 0 && sel.Top < _bones.Count ? _bones[sel.Top] : null;
                    }
                }
                _bones.Clear(); _parents.Clear(); _elements.Clear(); _rests.Clear(); _bonePositions.Clear();
            }

            /// <summary>
            /// Lane B166: a replacement's shadow anchors by canonical name (Foot.L, Foot.R and Hips sockets, the Chest and
            /// Head bones), so a model whose proportions differ from classic still casts from its own feet. False when the
            /// map lacks a foot or the hips: the height-band pick runs instead.
            /// </summary>
            private static bool SampleNamed(Animation.IRigView rig, Vector3 rootPos, Vector3 rootRight, CasterCache entry)
            {
                var footL = Named(rig, Animation.CanonicalRig.FootL, Animation.CanonicalRig.LeftFoot);
                var footR = Named(rig, Animation.CanonicalRig.FootR, Animation.CanonicalRig.RightFoot);
                var hips = rig.Bone(Animation.CanonicalRig.Hips);
                if (footL == null || footR == null || hips == null) return false;
                var chest = rig.Bone(Animation.CanonicalRig.Chest);
                var head = rig.Bone(Animation.CanonicalRig.Head);
                entry.FootL = footL; entry.FootR = footR;
                entry.PelvisA = hips; entry.PelvisB = null;
                entry.TorsoA = chest; entry.TorsoB = null;
                entry.HeadA = head; entry.HeadB = null;
                entry.Top = head;
                entry.Selection = new GroundShadowBoneSelection(true, 0, 1, 2, -1, chest != null ? 3 : -1, -1,
                    head != null ? 4 : -1, -1, head != null ? 4 : -1, false, 0f, false, 0f);
                Animation.RigReadAudit.NoteGroundShadowMapped();
                return true;
            }

            private static GroundShadowShape BuildFromCachedBones(Vector3 rootPos, Vector3 rootRight, CasterCache entry)
            {
                bool hasFootL = entry.FootL != null;
                Vector3 footL = hasFootL ? entry.FootL!.position : default;
                bool hasFootR = entry.FootR != null;
                Vector3 footR = hasFootR ? entry.FootR!.position : default;
                bool hasPelvis = ReadAnchor(rootPos, entry.PelvisA, entry.PelvisB, out var pelvis);
                bool hasTorso = ReadAnchor(rootPos, entry.TorsoA, entry.TorsoB, out var torso);
                bool hasHead = ReadAnchor(rootPos, entry.HeadA, entry.HeadB, out var head);
                bool hasTop;
                Vector3 top;
                if (entry.Top == null) { hasTop = false; top = default; }
                else if (ReferenceEquals(entry.Top, entry.HeadA) && entry.HeadB == null && hasHead) { hasTop = true; top = head; }
                else { hasTop = true; top = entry.Top.position; }

                return GroundShadowRule.BuildShapeFromSampled(
                    rootPos, rootRight, entry.Selection,
                    hasFootL, footL, hasFootR, footR,
                    hasPelvis, pelvis, hasTorso, torso,
                    hasHead, head, hasTop, top);
            }

            private static bool ReadAnchor(Vector3 rootPos, Transform? a, Transform? b, out Vector3 pos)
            {
                bool validA = a != null && GroundShadowRule.IsValidBone(rootPos, a.position);
                Vector3 pa = validA ? a!.position : default;
                bool validB = b != null && GroundShadowRule.IsValidBone(rootPos, b.position);
                Vector3 pb = validB ? b!.position : default;
                if (validA && validB) { pos = (pa + pb) * 0.5f; return true; }
                if (validA) { pos = pa; return true; }
                if (validB) { pos = pb; return true; }
                pos = default;
                return false;
            }

            private static Bounds? ReadFallbackBounds(StateView3D world, ushort slot, CasterCache entry)
            {
                if (!entry.RenderersCached)
                {
                    entry.Renderers.Clear();
                    if (entry.Model != null)
                    {
                        var parts = entry.Model.Parts;
                        for (int i = 0; i < parts.Count; i++)
                            if (parts[i].Renderer != null) entry.Renderers.Add(parts[i].Renderer);
                        entry.RenderersCached = true;
                    }
                    else if (world.Renderers(slot, entry.Renderers))
                    {
                        entry.RenderersCached = true;
                    }
                }
                bool any = false;
                Bounds combined = default;
                for (int r = 0; r < entry.Renderers.Count; r++)
                {
                    var rend = entry.Renderers[r];
                    if (rend == null || !rend.enabled || !rend.gameObject.activeInHierarchy) continue;
                    if (!any) { combined = rend.bounds; any = true; }
                    else combined.Encapsulate(rend.bounds);
                }
                return any ? combined : (Bounds?)null;
            }

            private void Draw(RasterCommandBuffer cmd, bool drawBoxes, int boxPassIndex, bool drawFloorMesh, Mesh? floorMesh, Matrix4x4 floorMatrix, bool useSlotStencil)
            {
                if (_count <= 0 || _material == null || _box == null) return;
                GroundShadowRule.RoomStrengths(new ShadowLight(_travel, _strength), out float dirStrength, out float contactStrength);
                Vector3 toLight = -_travel;
                cmd.SetGlobalVector(ToLightId, new Vector4(toLight.x, toLight.y, toLight.z, 0f));
                FramesDrawn++;
                for (int i = 0; i < _count; i++)
                {
                    ref readonly var c = ref _casters[i];
                    var entry = c.Cache;
                    var block = entry.Block;
                    if (!entry.BlockValid)
                    {
                        ref readonly var shape = ref entry.Shape;
                        block.SetMatrix(WorldToBoxId, entry.Box.WorldToBox);
                        block.SetVector(RootId, new Vector4(shape.Root.x, shape.Root.y, shape.Root.z, shape.GroundY));
                        block.SetVector(FootLId, shape.FootL);
                        block.SetVector(FootRId, shape.FootR);
                        block.SetVector(PelvisId, shape.Pelvis);
                        block.SetVector(TorsoId, shape.Torso);
                        block.SetVector(HeadId, shape.Head);
                        block.SetVector(ParamsId, new Vector4(dirStrength, contactStrength, c.Fade, shape.Height));
                        entry.BlockValid = true;
                        entry.BlockFade = c.Fade;
                        entry.BlockDirStrength = dirStrength;
                        entry.BlockContactStrength = contactStrength;
                    }
                    else if (entry.BlockDirStrength != dirStrength
                        || entry.BlockContactStrength != contactStrength
                        || Math.Abs(entry.BlockFade - c.Fade) > 1e-4f)
                    {
                        block.SetVector(ParamsId, new Vector4(dirStrength, contactStrength, c.Fade, entry.Shape.Height));
                        entry.BlockFade = c.Fade;
                        entry.BlockDirStrength = dirStrength;
                        entry.BlockContactStrength = contactStrength;
                    }
                    var mat = useSlotStencil && i < _slotMaterials.Length && _slotMaterials[i] != null ? _slotMaterials[i]! : _material;
                    if (drawBoxes)
                    {
                        cmd.DrawMesh(_box, entry.Box.ToWorld, mat, 0, boxPassIndex, block);
                        BoxesDrawn++;
                    }
                    if (drawFloorMesh && floorMesh != null)
                    {
                        cmd.DrawMesh(floorMesh, floorMatrix, mat, 0, 2, block);
                        BoxesDrawn++;
                    }
                }
            }

            private static Mesh CreateBoxMesh()
            {
                var mesh = new Mesh { name = "FFXU ground shadow box", hideFlags = HideFlags.HideAndDontSave };
                const float h = 0.5f;
                mesh.SetVertices(new[]
                {
                    new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(-h, h, -h),
                    new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h),
                });
                mesh.SetTriangles(new[]
                {
                    0, 2, 1, 0, 3, 2, 4, 5, 6, 4, 6, 7, 0, 1, 5, 0, 5, 4,
                    3, 6, 2, 3, 7, 6, 0, 4, 7, 0, 7, 3, 1, 2, 6, 1, 6, 5,
                }, 0);
                mesh.UploadMeshData(true);
                return mesh;
            }

            /// <summary>
            /// Runs right after opaque world geometry and before transparent water, overlays, cloth fringes and effects:
            /// writes multiplicatively to the active colour target while sampling the active depth buffer as a texture.
            /// </summary>
            private sealed class Pass : ScriptableRenderPass
            {
                private readonly Driver _driver;

                internal Pass(Driver driver)
                {
                    _driver = driver;
                    renderPassEvent = RenderPassEvent.BeforeRenderingTransparents;
                    requiresIntermediateTexture = true;
                    // lane B185: request URP's resolved _CameraDepthTexture so we can sample scene depth while keeping
                    // activeDepthTexture bound read-only for hardware stencil rejection of character pixels (bit 128).
                    ConfigureInput(ScriptableRenderPassInput.Depth);
                }

                private sealed class Data
                {
                    public Driver Driver = null!;
                    public TextureHandle Depth;
                    public bool DrawBoxes;
                    public int BoxPassIndex;
                    public bool DrawFloorMesh;
                    public bool UseSlotStencil;
                    public Mesh? FloorMesh;
                    public Matrix4x4 FloorMatrix;
                }

                public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
                {
                    if (_driver._count <= 0) return;
                    var resources = frameData.Get<UniversalResourceData>();
                    var activeDepth = resources.activeDepthTexture;
                    var sampleDepth = resources.cameraDepthTexture.IsValid() ? resources.cameraDepthTexture : activeDepth;
                    bool drawBoxes = _driver._drawBoxes && sampleDepth.IsValid();
                    bool drawFloorMesh = _driver._drawFloorMesh && _driver._floorMesh != null && activeDepth.IsValid();
                    bool canAttachDepthWithBoxes = activeDepth.IsValid() && !activeDepth.Equals(sampleDepth);
                    if (!drawBoxes && !drawFloorMesh) return;

                    if (drawBoxes && drawFloorMesh && !canAttachDepthWithBoxes)
                    {
                        // Rare fallback when URP provides no separate _CameraDepthTexture alongside activeDepthTexture:
                        // split boxes (sampling activeDepth) and floor mesh (attaching activeDepth for ZTest + stencil).
                        RecordPass(graph, resources.activeColorTexture, default, sampleDepth,
                            drawBoxes: true, boxPassIndex: 1, drawFloorMesh: false, useSlotStencil: false, writeStencil: false);
                        RecordPass(graph, resources.activeColorTexture, activeDepth, default,
                            drawBoxes: false, boxPassIndex: 0, drawFloorMesh: true, useSlotStencil: true, writeStencil: true);
                        return;
                    }

                    bool attachDepth = activeDepth.IsValid() && (!drawBoxes || canAttachDepthWithBoxes);
                    int boxPassIndex = !attachDepth ? 1 : (drawFloorMesh ? 3 : 0);
                    RecordPass(graph, resources.activeColorTexture, attachDepth ? activeDepth : default, drawBoxes ? sampleDepth : default,
                        drawBoxes, boxPassIndex, drawFloorMesh, useSlotStencil: drawFloorMesh, writeStencil: drawFloorMesh);
                }

                private void RecordPass(
                    RenderGraph graph, TextureHandle color, TextureHandle depthAttach, TextureHandle sampleDepth,
                    bool drawBoxes, int boxPassIndex, bool drawFloorMesh, bool useSlotStencil, bool writeStencil)
                {
                    using var builder = graph.AddRasterRenderPass<Data>("FFXU ground shadows", out var pass);
                    pass.Driver = _driver;
                    pass.Depth = sampleDepth;
                    pass.DrawBoxes = drawBoxes;
                    pass.BoxPassIndex = boxPassIndex;
                    pass.DrawFloorMesh = drawFloorMesh;
                    pass.UseSlotStencil = useSlotStencil;
                    pass.FloorMesh = drawFloorMesh ? _driver._floorMesh : null;
                    pass.FloorMatrix = _driver._floorMatrix;
                    builder.SetRenderAttachment(color, 0, AccessFlags.ReadWrite);
                    if (depthAttach.IsValid())
                        builder.SetRenderAttachmentDepth(depthAttach, writeStencil ? AccessFlags.ReadWrite : AccessFlags.Read);
                    if (drawBoxes && sampleDepth.IsValid())
                        builder.UseTexture(sampleDepth, AccessFlags.Read);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                    {
                        if (p.DrawBoxes)
                            ctx.cmd.SetGlobalTexture(SceneDepthId, p.Depth);
                        p.Driver.Draw(ctx.cmd, p.DrawBoxes, p.BoxPassIndex, p.DrawFloorMesh, p.FloorMesh, p.FloorMatrix, p.UseSlotStencil);
                    });
                }
            }
        }
    }
}
