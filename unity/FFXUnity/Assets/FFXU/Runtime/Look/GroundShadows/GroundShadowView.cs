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

        /// <summary>Diagnostics/checks: frames the pass actually rendered and boxes drawn.</summary>
        public static long FramesDrawn { get; private set; }
        public static long BoxesDrawn { get; private set; }

        /// <summary>Resets diagnostic counters (used by self-tests between phases).</summary>
        public static void ResetCounters() { FramesDrawn = 0; BoxesDrawn = 0; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.isBatchMode && !GameSettings.Flag("ground-shadows-batch")) return;
            var go = new GameObject("FFXU ground shadows") { hideFlags = HideFlags.HideAndDontSave };
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<Driver>();
        }

        private struct Caster
        {
            public GroundShadowShape Shape;
            public GroundShadowBox Box;
            public float Fade;
        }

        private struct Candidate
        {
            public ushort Slot;
            public Transform Root;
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
                ParamsId = Shader.PropertyToID("_GSParams");

            private readonly bool _cliDisabled = GameSettings.Flag("no-blob-shadows");
            private readonly Caster[] _casters = new Caster[GroundShadowRule.MaxCasters];
            private readonly Candidate[] _candidates = new Candidate[64];
            private readonly List<Transform> _bones = new List<Transform>(96);
            private readonly List<int> _parents = new List<int>(96);
            private readonly List<int> _elements = new List<int>(96);
            private readonly List<Matrix4x4> _rests = new List<Matrix4x4>(96);
            private readonly List<Vector3> _bonePositions = new List<Vector3>(96);
            private readonly List<Renderer> _renderers = new List<Renderer>(16);
            private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();

            private Material? _material;
            private Mesh? _box;
            private Pass? _pass;
            private bool _registered;
            private bool _warmedSkeleton;

            private int _count;
            private string _level = "";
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
                GroundShadowRule.BuildBox(shape, _travel);
                GroundShadowRule.RoomStrengths(new ShadowLight(_travel, _strength), out _, out _);
                _bonePositions.Clear();
            }

            private void OnDestroy()
            {
                SetRegistered(false);
                Active = false;
                CasterCount = 0;
                if (_material != null) Destroy(_material);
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
                    ShadowSettings.Quality, LiveLook.Classic, hideActors, _cliDisabled || ForceDisabled);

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
                            if (world.Skeleton(wa.Slot, _bones, _parents, _elements, _rests))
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
                    _count = 0;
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
                var wantLight = ShadowRule.For(world.MapLevel, toward, key, ambient);
                if (world.MapLevel != _level)
                {
                    _level = world.MapLevel;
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
                    float distSq = (root.position - camPos).sqrMagnitude;
                    if (distSq >= maxDistSq) continue;
                    if (candCount < _candidates.Length)
                    {
                        _candidates[candCount++] = new Candidate
                        {
                            Slot = actor.Slot,
                            Root = root,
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

                int take = Math.Min(candCount, GroundShadowRule.MaxCasters);
                int built = 0;
                for (int i = 0; i < take; i++)
                {
                    var cand = _candidates[i];
                    float distFade = GroundShadowRule.DistanceFade(Mathf.Sqrt(cand.DistanceSq));
                    float fade = distFade * cand.Alpha;
                    if (fade <= 0.005f) continue;

                    _bonePositions.Clear();
                    if (world.Skeleton(cand.Slot, _bones, _parents, _elements, _rests) && _bones.Count > 0)
                    {
                        for (int b = 0; b < _bones.Count; b++)
                        {
                            var bt = _bones[b];
                            if (bt != null) _bonePositions.Add(bt.position);
                        }
                    }

                    Bounds? fallback = null;
                    if (_bonePositions.Count < 4)
                    {
                        _renderers.Clear();
                        if (world.Renderers(cand.Slot, _renderers) && _renderers.Count > 0)
                        {
                            var combined = _renderers[0].bounds;
                            for (int r = 1; r < _renderers.Count; r++) combined.Encapsulate(_renderers[r].bounds);
                            fallback = combined;
                        }
                    }

                    var shape = GroundShadowRule.BuildShape(cand.Root.position, cand.Root.right, _bonePositions, fallback);
                    var box = GroundShadowRule.BuildBox(shape, _travel);
                    _casters[built++] = new Caster { Shape = shape, Box = box, Fade = fade };
                }

                _count = built;
                CasterCount = built;
                Active = built > 0;
                SetRegistered(built > 0);
            }

            private void Draw(RasterCommandBuffer cmd)
            {
                if (_count <= 0 || _material == null || _box == null) return;
                GroundShadowRule.RoomStrengths(new ShadowLight(_travel, _strength), out float dirStrength, out float contactStrength);
                Vector3 toLight = -_travel;
                cmd.SetGlobalVector(ToLightId, new Vector4(toLight.x, toLight.y, toLight.z, 0f));
                FramesDrawn++;
                for (int i = 0; i < _count; i++)
                {
                    ref readonly var c = ref _casters[i];
                    _block.SetMatrix(WorldToBoxId, c.Box.WorldToBox);
                    _block.SetVector(RootId, new Vector4(c.Shape.Root.x, c.Shape.Root.y, c.Shape.Root.z, c.Shape.GroundY));
                    _block.SetVector(FootLId, c.Shape.FootL);
                    _block.SetVector(FootRId, c.Shape.FootR);
                    _block.SetVector(PelvisId, c.Shape.Pelvis);
                    _block.SetVector(TorsoId, c.Shape.Torso);
                    _block.SetVector(HeadId, c.Shape.Head);
                    _block.SetVector(ParamsId, new Vector4(dirStrength, contactStrength, c.Fade, c.Shape.Height));
                    cmd.DrawMesh(_box, c.Box.ToWorld, _material, 0, 0, _block);
                    BoxesDrawn++;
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
                }

                private sealed class Data
                {
                    public Driver Driver = null!;
                    public TextureHandle Depth;
                }

                public override void RecordRenderGraph(RenderGraph graph, ContextContainer frameData)
                {
                    if (_driver._count <= 0) return;
                    var resources = frameData.Get<UniversalResourceData>();
                    var depth = resources.activeDepthTexture;
                    if (!depth.IsValid()) return;
                    using var builder = graph.AddRasterRenderPass<Data>("FFXU ground shadows", out var pass);
                    pass.Driver = _driver;
                    pass.Depth = depth;
                    builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.UseTexture(depth);
                    builder.AllowGlobalStateModification(true);
                    builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.SetGlobalTexture(SceneDepthId, p.Depth);
                        p.Driver.Draw(ctx.cmd);
                    });
                }
            }
        }
    }
}
