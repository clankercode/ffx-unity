// FFXU (lane B134, enemy-editor): turning 3D monster model preview beside the monster record
// (design section 10.4), using the same camera-less CommandBuffer + ClassicLibrary pattern as SpoilsModelStage.
#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.DebugTools
{
    /// <summary>
    /// Renders one slowly turning monster model (<c>chr/mNNN</c>) into a dedicated MSAA <see cref="RenderTexture"/>
    /// for the Enemies editor window. Allocates nothing while closed and destroys its RenderTexture, CommandBuffer,
    /// and model instance immediately on <see cref="Release"/>.
    /// </summary>
    internal sealed class EnemyModelPreview : IDisposable
    {
        private const int ShowcaseLayer = 31;
        private const int DefaultSize = 256;
        private const float Fov = 28f;
        private const float TurnSeconds = 10f;

        private struct DrawCall
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh;
            public int Pass;
            public int Queue;
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out");
        private static readonly int FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient");
        private static readonly int LightDirs = Shader.PropertyToID("_ffx_light_dirs");
        private static readonly int LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly int ColourScale = Shader.PropertyToID("_ffx_colour_scale");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow");
        private static readonly int SeeFromId = Shader.PropertyToID("_ffxu_see_from");
        private static readonly Vector4 NoFog = new Vector4(65536f, 65537f, 1f, 0f);
        private static readonly Vector4 StudioAmbient = new Vector4(0.50f, 0.50f, 0.54f, 0f);
        private static readonly Vector4[] StudioColours =
        {
            new Vector4(0.84f, 0.80f, 0.72f, 0f),
            new Vector4(0.30f, 0.36f, 0.46f, 0f),
            Vector4.zero,
        };
        private static readonly Vector3 CameraDir = new Vector3(0f, 0.22f, -1f).normalized;
        private static readonly Color Backdrop = new Color32(10, 28, 38, 255);

        private readonly Vector4[] _studioDirs = new Vector4[3];
        private readonly List<DrawCall> _draws = new List<DrawCall>();
        private readonly List<Material> _materials = new List<Material>();
        private readonly List<Vector4> _roomDirs = new List<Vector4>();
        private readonly List<Vector4> _roomColours = new List<Vector4>();

        private GameObject? _stage;
        private Transform? _pivot;
        private ClassicLibrary.Instance? _instance;
        private Task<ClassicLibrary.Asset?>? _loadTask;
        private Task<ClassicLibrary.Instance?>? _instantiateTask;
        private CancellationTokenSource _cancel = new CancellationTokenSource();
        private RenderTexture? _target;
        private readonly int _size;
        private CommandBuffer? _commands;

        private string _modelName = "";
        private Matrix4x4 _view = Matrix4x4.identity;
        private Matrix4x4 _projection = Matrix4x4.identity;
        private Vector3 _eye;
        private float _near = 0.02f, _far = 100f;
        private float _spinAge;
        private bool _ready, _failed, _drawnOnce, _renderRequested, _disposed;
        private int _drawnFrame = -1, _rpFrame = -1, _requestedFrame = -1;

        internal RenderTexture? Texture => _target;
        internal bool Ready => _ready && _drawnOnce;
        internal bool Failed => _failed;
        internal string ModelName => _modelName;
        /// <summary>The frame the preview last drew (model close-up pictures wait for a fresh one).</summary>
        internal int DrawnFrame => _drawnFrame;
        /// <summary>The draws of the staged model (its materials are the model's own, shared with the library).</summary>
        internal int DrawCount => _draws.Count;
        internal Material DrawMaterial(int i) => _draws[i].Material;

        internal EnemyModelPreview(int size = DefaultSize)
        {
            _size = Mathf.Clamp(size, 64, 2048);
            var right = Vector3.Cross(Vector3.up, CameraDir).normalized;
            _studioDirs[0] = (CameraDir + 0.55f * Vector3.up + 0.45f * right).normalized;
            _studioDirs[1] = (-CameraDir + 0.30f * Vector3.up - 0.60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            RenderPipelineManager.beginContextRendering += BeforeRendering;
            Application.quitting += OnQuitting;
        }

        private void OnQuitting() => Dispose();

        /// <summary>Turns the model to <paramref name="degrees"/> about its vertical axis (the preview turns on from there).</summary>
        internal void TurnTo(float degrees) => _spinAge = degrees * TurnSeconds / 360f;

        internal void SetModel(string? modelName)
        {
            string want = string.IsNullOrWhiteSpace(modelName) ? "" : modelName!.Trim().ToLowerInvariant();
            if (string.Equals(_modelName, want, StringComparison.Ordinal)) return;
            ClearModel();
            _modelName = want;
            _spinAge = 0f;
            if (want.Length == 0) _failed = true;
        }

        /// <summary>Pure fallback rule: run the synchronous command buffer only when URP has not rendered since the previous frame.</summary>
        internal static bool ShouldUseFallback(int rpFrame, int requestedFrame, int drawnFrame, int frameCount) =>
            rpFrame < frameCount - 1 && requestedFrame > 0 && requestedFrame < frameCount && drawnFrame < frameCount;

        internal void Tick(float dt, ClassicLibrary? library, bool open)
        {
            if (_disposed || !open || _modelName.Length == 0)
            {
                _renderRequested = false;
                return;
            }
            _spinAge += dt;
            if (library != null) AdvanceLoad(library);
            if (!_ready || _pivot == null)
            {
                _renderRequested = false;
                return;
            }
            _pivot.localRotation = Quaternion.Euler(0f, _spinAge * 360f / TurnSeconds, 0f);

            int frame = Time.frameCount;
            if (ShouldUseFallback(_rpFrame, _requestedFrame, _drawnFrame, frame))
            {
                EnsureTarget();
                if (BuildCommands())
                {
                    var prev = RenderTexture.active;
                    Graphics.ExecuteCommandBuffer(_commands!);
                    RenderTexture.active = prev;
                    MarkDrawn();
                }
            }
            if (_drawnFrame < frame)
            {
                _renderRequested = true;
                _requestedFrame = frame;
            }
        }

        internal void Release()
        {
            _renderRequested = false;
            ClearModel();
            _modelName = "";
            if (_target != null)
            {
                _target.Release();
                DestroyObject(_target);
                _target = null;
            }
            if (_commands != null)
            {
                _commands.Release();
                _commands = null;
            }
            if (_stage != null)
            {
                DestroyObject(_stage);
                _stage = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginContextRendering -= BeforeRendering;
            Application.quitting -= OnQuitting;
            _cancel.Cancel();
            Release();
            _cancel.Dispose();
        }

        private void AdvanceLoad(ClassicLibrary library)
        {
            if (_ready || _failed || !library.Open) return;
            if (_instantiateTask != null)
            {
                if (!_instantiateTask.IsCompleted) return;
                var done = _instantiateTask;
                _instantiateTask = null;
                if (done.IsCompletedSuccessfully && done.Result is { } inst) StageModel(inst);
                else _failed = true;
                return;
            }
            if (library.Failed("chr", _modelName))
            {
                _failed = true;
                return;
            }
            if (_loadTask == null)
            {
                _loadTask = library.Load("chr", _modelName, quiet: true);
                if (_loadTask == null) return;
            }
            if (!_loadTask.IsCompleted) return;
            if (_loadTask.IsCompletedSuccessfully && _loadTask.Result is { } asset)
            {
                EnsureStage();
                _instantiateTask = asset.Instantiate(_stage!.transform, _cancel.Token);
            }
            else
            {
                _failed = true;
            }
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject("FFXU enemy preview stage") { layer = ShowcaseLayer };
            _stage.hideFlags = HideFlags.HideAndDontSave;
            _commands ??= new CommandBuffer { name = "FFXU enemy preview" };
            HideFromWorld();
        }

        private void EnsureTarget()
        {
            if (_target != null && _target.width == _size && _target.height == _size) return;
            if (_target != null)
            {
                _target.Release();
                DestroyObject(_target);
                _target = null;
            }
            var colorFmt = PortraitOutlineMask.ResolveAtlasFormat();
            var depthFmt = PortraitOutlineMask.ResolveDepthFormat();
            var desc = new RenderTextureDescriptor(_size, _size, colorFmt, depthFmt)
            {
                msaaSamples = 4,
                bindMS = false,
                useMipMap = false,
                autoGenerateMips = false,
            };
            int supported = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(supported, 4);
            _target = new RenderTexture(desc)
            {
                name = "FFXU enemy preview RT",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _target.Create();
            _commands ??= new CommandBuffer { name = "FFXU enemy preview" };
        }

        private void StageModel(ClassicLibrary.Instance model)
        {
            EnsureStage();
            _instance = model;
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = ShowcaseLayer;

            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.Euler(0f, 0f, 180f); // FFX FlipXY

            var bounds = ComputeBounds(model);
            var pivot = new GameObject("Enemy preview pivot " + _modelName) { layer = ShowcaseLayer }.transform;
            pivot.gameObject.hideFlags = HideFlags.HideAndDontSave;
            pivot.SetParent(_stage!.transform, false);
            pivot.localPosition = bounds.center;
            root.SetParent(pivot, true);
            _pivot = pivot;

            var e = bounds.extents;
            float radius = Mathf.Max(0.05f, Mathf.Sqrt(e.x * e.x + e.y * e.y + e.z * e.z));
            float distance = radius / Mathf.Sin(Fov * 0.5f * Mathf.Deg2Rad) * 1.12f;
            var centre = _stage.transform.TransformPoint(bounds.center);
            var eye = centre + CameraDir * distance;
            _view = Matrix4x4.TRS(eye, Quaternion.LookRotation(centre - eye, Vector3.up), Vector3.one).inverse;
            _view.SetRow(2, -_view.GetRow(2));
            _eye = eye;
            _near = Mathf.Max(0.02f, distance - radius * 2f);
            _far = distance + radius * 2f;
            _projection = Matrix4x4.Perspective(Fov, 1f, _near, _far);

            _draws.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    if (_materials[i] is not { } mat) continue;
                    int pass = mat.FindPass("UniversalForward");
                    _draws.Add(new DrawCall
                    {
                        Renderer = part.Renderer,
                        Material = mat,
                        Submesh = i,
                        Pass = pass < 0 ? 0 : pass,
                        Queue = mat.renderQueue,
                    });
                }
            }
            _materials.Clear();
            for (int i = 1; i < _draws.Count; i++)
            {
                var key = _draws[i];
                int j = i - 1;
                while (j >= 0 && _draws[j].Queue > key.Queue) { _draws[j + 1] = _draws[j]; j--; }
                _draws[j + 1] = key;
            }
            HideFromWorld();
            model.Root.SetActive(true);
            _ready = _draws.Count > 0;
            if (!_ready) _failed = true;
        }

        private Bounds ComputeBounds(ClassicLibrary.Instance model)
        {
            var toStage = _stage!.transform.worldToLocalMatrix;
            var bounds = new Bounds();
            bool any = false;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                var m = toStage * part.Renderer.transform.localToWorldMatrix;
                var b = part.Mesh.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(
                        (corner & 1) == 0 ? -1f : 1f,
                        (corner & 2) == 0 ? -1f : 1f,
                        (corner & 4) == 0 ? -1f : 1f)));
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                    else bounds.Encapsulate(p);
                }
            }
            return any ? bounds : new Bounds(Vector3.zero, Vector3.one);
        }

        private void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (_disposed || cameras.Count == 0)
                return;
            // lane B160: never inside the water mirror's inverted render (models inside out), only the world's
            if (!OffscreenStage.Allow(cameras)) return;
            _rpFrame = Time.frameCount;
            if (!_renderRequested || _drawnFrame == Time.frameCount)
                return;
            EnsureTarget();
            if (!BuildCommands()) return;
            context.ExecuteCommandBuffer(_commands!);
            MarkDrawn();
        }

        private bool BuildCommands()
        {
            if (_target == null || _commands == null || !_ready || _draws.Count == 0) return false;
            HideFromWorld();
            var cmd = _commands;
            cmd.Clear();
            var store = _target.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
            cmd.SetRenderTarget(_target, RenderBufferLoadAction.DontCare, store,
                RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);

            var fog = Shader.GetGlobalVector(FogId);
            var ambient = Shader.GetGlobalVector(AmbientId);
            var scale = Shader.GetGlobalVector(ColourScale);
            var shadow = Shader.GetGlobalVector(ShadowId);
            var seeFrom = Shader.GetGlobalVector(SeeFromId);
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);

            cmd.SetGlobalFloat(LinearOut, 1f);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(AmbientId, StudioAmbient);
            cmd.SetGlobalVector(ColourScale, Vector4.one);
            cmd.SetGlobalVector(ShadowId, Vector4.zero);
            cmd.SetGlobalVector(SeeFromId, Vector4.zero);
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            cmd.SetGlobalVectorArray(LightColours, StudioColours);

            cmd.ClearRenderTarget(true, true, Backdrop.linear);
            var rect = new Rect(0, 0, _target.width, _target.height);
            cmd.SetViewport(rect);
            var globals = OffscreenCameraGlobals.Perspective(_view, _projection, _eye, _near, _far,
                _target.width, _target.height, _target.antiAliasing);
            OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
            for (int d = 0; d < _draws.Count; d++)
            {
                var draw = _draws[d];
                if (!CachedDraws.Gone(draw.Renderer, draw.Material) && draw.Renderer.enabled && draw.Renderer.gameObject.activeInHierarchy)
                    cmd.DrawRenderer(draw.Renderer, draw.Material, draw.Submesh, draw.Pass);
            }

            cmd.SetGlobalFloat(LinearOut, 0f);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            cmd.SetGlobalVector(ColourScale, scale);
            cmd.SetGlobalVector(ShadowId, shadow);
            cmd.SetGlobalVector(SeeFromId, seeFrom);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
            return true;
        }

        private void MarkDrawn()
        {
            _drawnFrame = Time.frameCount;
            _renderRequested = false;
            _drawnOnce = true;
        }

        private void ClearModel()
        {
            if (_instantiateTask != null)
            {
                var late = _instantiateTask;
                _instantiateTask = null;
                if (SynchronizationContext.Current != null)
                {
                    late.ContinueWith(t =>
                    {
                        if (t.IsCompletedSuccessfully && t.Result is { } made)
                        {
                            made.DisposeCloth();
                            DestroyObject(made.Root);
                        }
                    }, TaskScheduler.FromCurrentSynchronizationContext());
                }
            }
            if (_instance != null)
            {
                _instance.DisposeCloth();
                if (_pivot == null) DestroyObject(_instance.Root);
                _instance = null;
            }
            if (_pivot != null)
            {
                DestroyObject(_pivot.gameObject);
                _pivot = null;
            }
            _loadTask = null;
            _draws.Clear();
            _ready = false;
            _failed = false;
            _drawnOnce = false;
        }

        private static void HideFromWorld()
        {
            var cam = Camera.main;
            if (cam != null && (cam.cullingMask & (1 << ShowcaseLayer)) != 0)
                cam.cullingMask &= ~(1 << ShowcaseLayer);
        }

        private static void DestroyObject(Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }
}
