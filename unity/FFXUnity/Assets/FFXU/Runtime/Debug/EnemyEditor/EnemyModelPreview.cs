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
    internal sealed class EnemyModelPreview : IDisposable, IAeonBorrower
    {
        internal const int ShowcaseLayer = 31;
        private const int DefaultSize = 256;
        private const float Fov = 28f;
        private const float TurnSeconds = 10f;
        /// <summary>Lane B252: the fixed three-quarter turn an idling model is shown at (degrees about up).</summary>
        internal const float IdleYaw = -24f;
        /// <summary>Lane B252: room around the posed figure's extent, as a share of its largest side.</summary>
        internal const float IdlePad = 0.03f;
        /// <summary>Lane B252: the share of the picture the padded figure may fill (the rest is margin).</summary>
        internal const float IdleFill = 0.94f;
        internal const int IdleSamples = 8;

        internal struct DrawCall
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh;
            public int Pass;
            public int Queue;
        }

        internal readonly struct CameraFrame
        {
            public readonly Matrix4x4 View;
            public readonly Matrix4x4 Projection;
            public readonly Vector3 Eye;
            public readonly float Near;
            public readonly float Far;
            public readonly bool Valid;

            public CameraFrame(Matrix4x4 view, Matrix4x4 projection, Vector3 eye, float near, float far)
            {
                View = view; Projection = projection; Eye = eye; Near = near; Far = far; Valid = true;
            }
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out");
        private static readonly int FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient");
        private static readonly int LightDirs = Shader.PropertyToID("_ffx_light_dirs");
        private static readonly int LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly int ColourScale = Shader.PropertyToID("_ffx_colour_scale");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow");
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
        private AeonModelCache.StagedEntry? _borrowed;
        private Task<ClassicLibrary.Asset?>? _loadTask;
        private Task<ClassicLibrary.Instance?>? _instantiateTask;
        private CancellationTokenSource _cancel = new CancellationTokenSource();
        private RenderTexture? _target;
        private readonly int _size;
        private CommandBuffer? _commands;

        private string _modelName = "";
        // lane B252: aeon previews pose the model in its battle idle at a fixed three-quarter view, framed to fill
        private readonly bool _idle, _round;
        private StateView3D.BoneDriver? _bones;
        private ReserveIdle.Clip? _clip;
        private bool _clipKnown, _idleFramed;
        // lane B298: the model's base elements, read off the main thread, so the idle places its rigid parts
        private Task<ushort[]>? _basesLoad;
        private float _idleAge;
        private readonly List<SkinnedMeshRenderer> _skins = new List<SkinnedMeshRenderer>();
        private readonly SkinMirrorCull _mirrorCull = new SkinMirrorCull();
        private int _mirrorRevision = -1;
        private readonly List<Vector3> _framePoints = new List<Vector3>();
        private readonly List<Vector3> _bakedVerts = new List<Vector3>();
        private Mesh? _bakeMesh;
        private Matrix4x4 _view = Matrix4x4.identity;
        private Matrix4x4 _projection = Matrix4x4.identity;
        private Vector3 _eye;
        private float _near = 0.02f, _far = 100f;
        private float _spinAge;
        private bool _ready, _failed, _drawnOnce, _renderRequested, _disposed;
        private int _drawnFrame = -1, _rpFrame = -1, _requestedFrame = -1;

        internal RenderTexture? Texture => _target;
        internal bool Ready => _ready && _drawnOnce && (!_idle || _idleFramed);
        /// <summary>For the checks: the idle clip the model plays (null: rest pose or not known yet).</summary>
        internal ReserveIdle.Clip? IdleClip => _clip;
        internal bool Failed => _failed;
        internal string ModelName => _modelName;
        /// <summary>The frame the preview last drew (model close-up pictures wait for a fresh one).</summary>
        internal int DrawnFrame => _drawnFrame;
        /// <summary>The draws of the staged model (its materials are the model's own, shared with the library).</summary>
        internal int DrawCount => ActiveDraws.Count;
        internal Material DrawMaterial(int i) => ActiveDraws[i].Material;
        private List<DrawCall> ActiveDraws => _borrowed != null ? _borrowed.Draws : _draws;

        /// <param name="size">The square picture's side in pixels.</param>
        /// <param name="idle">Lane B252: pose the model in its battle idle (<see cref="ReserveIdle"/>) at a fixed
        /// three-quarter view framed to fill the picture, instead of turning it in its rest pose.</param>
        /// <param name="round">The picture is shown in a circle: frame the figure inside it, not the square.</param>
        internal EnemyModelPreview(int size = DefaultSize, bool idle = false, bool round = false)
        {
            _size = Mathf.Clamp(size, 64, 2048);
            _idle = idle;
            _round = round;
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
            if (want.Length == 0) { _failed = true; return; }
            if (_idle)
            {
                if (TryAttachCached(want)) return;
                if (AeonModelCache.HasFailed(want)) { _failed = true; return; }
                if (AeonModelCache.IsAeonModel(want)) AeonModelCache.Prioritize(want);
            }
        }

        private bool TryAttachCached(string modelName)
        {
            if (!AeonModelCache.TryBorrow(modelName, this, out var entry) || entry == null) return false;
            DetachPendingInstantiate();
            _loadTask = null;
            _borrowed = entry;
            _clip = entry.Clip;
            _clipKnown = true;
            _idleFramed = true;
            _idleAge = 0f;
            _failed = false;

            StageDetailSync.Sync(entry.Instance, out bool detailSwapped);
            if (detailSwapped)
            {
                entry.MirrorCull.Sync(entry.Instance, maybeBoneMirrored: entry.Bones.HasMirroredBone);
                entry.MirrorRevision = entry.MirrorCull.LocalRevision;
                CollectDrawsInto(entry.Instance, entry.Draws);
            }
            if (entry.Clip != null) entry.Bones.Play(entry.Clip, 0f);
            entry.MirrorCull.Sync(entry.Instance, maybeBoneMirrored: entry.Bones.HasMirroredBone);
            if (entry.MirrorRevision != entry.MirrorCull.LocalRevision)
            {
                entry.MirrorRevision = entry.MirrorCull.LocalRevision;
                CollectDrawsInto(entry.Instance, entry.Draws);
            }

            var frame = _round && entry.RoundFrame.Valid ? entry.RoundFrame : entry.SquareFrame;
            if (frame.Valid) ApplyFrame(frame);
            _ready = entry.Draws.Count > 0;
            if (!_ready) { ClearModel(); _failed = true; return false; }

            // Draw frame 0 immediately so Texture is populated on the very first frame (zero placeholder-letter frames).
            EnsureTarget();
            if (BuildCommands())
            {
                var prev = RenderTexture.active;
                Graphics.ExecuteCommandBuffer(_commands!);
                RenderTexture.active = prev;
                MarkDrawn();
            }
            return true;
        }

        private void ApplyFrame(in CameraFrame frame)
        {
            _view = frame.View;
            _projection = frame.Projection;
            _eye = frame.Eye;
            _near = frame.Near;
            _far = frame.Far;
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
            if (!_ready || (_borrowed == null && _pivot == null))
            {
                _renderRequested = false;
                return;
            }
            if (_borrowed != null)
            {
                var b = _borrowed;
                StageDetailSync.Sync(b.Instance, out bool detailSwapped);
                if (detailSwapped)
                {
                    b.MirrorCull.Sync(b.Instance, maybeBoneMirrored: b.Bones.HasMirroredBone);
                    b.MirrorRevision = b.MirrorCull.LocalRevision;
                    CollectDrawsInto(b.Instance, b.Draws);
                    _drawnFrame = -1;
                }
                _idleAge += dt;
                if (b.Clip != null)
                {
                    if (_idleAge >= b.Clip.Length) _idleAge %= b.Clip.Length;
                    b.Bones.Play(b.Clip, _idleAge);
                }
                b.MirrorCull.Sync(b.Instance, maybeBoneMirrored: b.Bones.HasMirroredBone);
                if (b.MirrorRevision != b.MirrorCull.LocalRevision)
                {
                    b.MirrorRevision = b.MirrorCull.LocalRevision;
                    CollectDrawsInto(b.Instance, b.Draws);
                }
            }
            else
            {
                if (_instance != null)
                {
                    StageDetailSync.Sync(_instance, out bool detailSwapped);
                    if (detailSwapped)
                    {
                        _mirrorCull.Sync(_instance, maybeBoneMirrored: _bones == null || _bones.HasMirroredBone);
                        _mirrorRevision = _mirrorCull.LocalRevision;
                        CollectDraws(_instance);
                        _drawnFrame = -1;
                    }
                }
                if (_idle)
                {
                    if (!AdvanceIdle(dt))
                    {
                        _renderRequested = false;
                        return;
                    }
                }
                else
                {
                    _pivot!.localRotation = Quaternion.Euler(0f, _spinAge * 360f / TurnSeconds, 0f);
                }
            }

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
            if (_bakeMesh != null)
            {
                DestroyObject(_bakeMesh);
                _bakeMesh = null;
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
            if (_idle && TryAttachCached(_modelName)) return;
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

        /// <summary>
        /// Lane B392: shared pivot/bounds setup used by both <see cref="EnemyModelPreview"/> and <see cref="AeonModelCache"/>.
        /// </summary>
        internal static GameObject StagePivot(GameObject stage, ClassicLibrary.Instance model, string modelName, out CameraFrame defaultFrame)
        {
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = ShowcaseLayer;

            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.Euler(0f, 0f, 180f); // FFX FlipXY

            var bounds = ComputeBoundsForStage(stage, model);
            var pivot = new GameObject("Enemy preview pivot " + modelName) { layer = ShowcaseLayer };
            pivot.hideFlags = HideFlags.HideAndDontSave;
            pivot.transform.SetParent(stage.transform, false);
            pivot.transform.localPosition = bounds.center;
            root.SetParent(pivot.transform, true);

            var e = bounds.extents;
            float radius = Mathf.Max(0.05f, Mathf.Sqrt(e.x * e.x + e.y * e.y + e.z * e.z));
            float distance = radius / Mathf.Sin(Fov * 0.5f * Mathf.Deg2Rad) * 1.12f;
            var centre = stage.transform.TransformPoint(bounds.center);
            var eye = centre + CameraDir * distance;
            var view = Matrix4x4.TRS(eye, Quaternion.LookRotation(centre - eye, Vector3.up), Vector3.one).inverse;
            view.SetRow(2, -view.GetRow(2));
            float near = Mathf.Max(0.02f, distance - radius * 2f);
            float far = distance + radius * 2f;
            var proj = Matrix4x4.Perspective(Fov, 1f, near, far);
            defaultFrame = new CameraFrame(view, proj, eye, near, far);
            return pivot;
        }

        private void StageModel(ClassicLibrary.Instance model)
        {
            EnsureStage();
            _instance = model;
            var pivot = StagePivot(_stage!, model, _modelName, out var defaultFrame).transform;
            _pivot = pivot;
            ApplyFrame(defaultFrame);

            _mirrorCull.Sync(model);
            _mirrorRevision = _mirrorCull.LocalRevision;
            CollectDraws(model);
            HideFromWorld();
            model.Root.SetActive(true);
            _ready = _draws.Count > 0;
            if (!_ready) _failed = true;
            if (_idle && _ready)
            {
                _bones = new StateView3D.BoneDriver(model);
                _basesLoad = _bones.RigidCount > 0 ? FFXU.Runtime.UI.PartyPicker.PartyPickerStage.LoadModelBasesAsync(_modelName) : null;
                _skins.Clear();
                foreach (var part in model.Parts)
                    if (part.Renderer is SkinnedMeshRenderer skin)
                    {
                        // posed offscreen (its layer is culled from the world camera): skin on every draw
                        skin.forceMatrixRecalculationPerRender = true;
                        _skins.Add(skin);
                    }
                pivot.localRotation = Quaternion.Euler(0f, IdleYaw, 0f);
            }
        }

        /// <summary>Tests (lane B258): stages a pre-instantiated model so Tick exercises detail sync.</summary>
        internal void StageModelForTest(ClassicLibrary.Instance model, string modelName = "c002")
        {
            _modelName = modelName;
            StageModel(model);
        }

        internal int DrawCountForTest => ActiveDraws.Count;
        internal Material? DrawMaterialForTest(int index) => index >= 0 && index < ActiveDraws.Count ? ActiveDraws[index].Material : null;
        internal bool HasPendingInstantiateForTest => _instantiateTask != null;
        internal void SetPendingInstantiateForTest(Task<ClassicLibrary.Instance?> task) => _instantiateTask = task;
        internal bool TryAttachCachedForTest(string modelName) => TryAttachCached(modelName);

        private void CollectDraws(ClassicLibrary.Instance model) => CollectDrawsInto(model, _draws, _materials);

        internal static void CollectDrawsInto(ClassicLibrary.Instance model, List<DrawCall> draws, List<Material>? scratchMaterials = null)
        {
            draws.Clear();
            var mats = scratchMaterials ?? new List<Material>();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                part.Renderer.GetSharedMaterials(mats);
                int count = Mathf.Min(mats.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    if (mats[i] is not { } mat) continue;
                    int pass = mat.FindPass("UniversalForward");
                    if (ClassicMaterials.TryGetCardCorePass(mat, out int corePass))
                        draws.Add(new DrawCall
                        {
                            Renderer = part.Renderer,
                            Material = mat,
                            Submesh = i,
                            Pass = corePass,
                            Queue = ClassicMaterials.CardCoreQueue,
                        });
                    draws.Add(new DrawCall
                    {
                        Renderer = part.Renderer,
                        Material = mat,
                        Submesh = i,
                        Pass = pass < 0 ? 0 : pass,
                        Queue = mat.renderQueue,
                    });
                }
            }
            mats.Clear();
            for (int i = 1; i < draws.Count; i++)
            {
                var key = draws[i];
                int j = i - 1;
                while (j >= 0 && draws[j].Queue > key.Queue) { draws[j + 1] = draws[j]; j--; }
                draws[j + 1] = key;
            }
        }

        /// <summary>
        /// Lane B252: the idle's clip (read off the main thread), the framing once it is known, then the pose for
        /// this frame. False while the clip is still being read (nothing is drawn yet).
        /// </summary>
        private bool AdvanceIdle(float dt)
        {
            if (_bones == null || _pivot == null) return false;
            if (!_clipKnown)
            {
                if (!ReserveIdle.TryFor(_modelName, 0, out _clip)) return false;
                _clipKnown = true;
            }
            if (_basesLoad != null)
            {
                // lane B298: rigid parts (Bahamut's wheel) go to their base elements before the figure is framed
                if (!_basesLoad.IsCompleted) return false;
                _bones.AttachClipBases(_basesLoad.IsCompletedSuccessfully ? _basesLoad.Result : null);
                _basesLoad = null;
            }
            if (!_idleFramed)
            {
                FrameIdle();
                _idleFramed = true;
                _idleAge = 0f;
            }
            _idleAge += dt;
            if (_clip != null)
            {
                if (_idleAge >= _clip.Length) _idleAge %= _clip.Length;
                _bones.Play(_clip, _idleAge);
            }
            if (_instance != null)
            {
                _mirrorCull.Sync(_instance, maybeBoneMirrored: _bones.HasMirroredBone);
                if (_mirrorRevision != _mirrorCull.LocalRevision)
                {
                    _mirrorRevision = _mirrorCull.LocalRevision;
                    CollectDraws(_instance);
                }
            }
            return true;
        }

        /// <summary>
        /// Lane B252: frames the figure as it idles (its skinned surface at <see cref="IdleSamples"/> points of the
        /// loop, rigid parts by their bounds) to fill the picture from the fixed view, as the party portraits are
        /// framed on their bodies. Bones alone miss what hangs past them (a horn, a wing) and count bones the skin
        /// never reaches (a root left on the ground under a flier). Runs once per model.
        /// </summary>
        /// <summary>
        /// Lane B392: samples one pose of the idle loop into <paramref name="points"/> (used by incremental preload
        /// slicing in <see cref="AeonModelCache"/> so framing never stalls a frame).
        /// </summary>
        internal static void SampleIdleFrame(
            ClassicLibrary.Instance instance,
            StateView3D.BoneDriver bones,
            ReserveIdle.Clip? clip,
            int sampleIndex,
            int totalSamples,
            List<Vector3> points,
            List<Vector3> verts,
            ref Mesh? bakeMesh)
        {
            if (clip != null && totalSamples > 0)
                bones.Play(clip, clip.Length * sampleIndex / totalSamples);
            AddFigurePointsInto(instance, points, verts, ref bakeMesh);
        }

        /// <summary>Lane B392: fits square and round camera frames from sampled figure points.</summary>
        internal static void FinishIdleFrames(
            List<Vector3> points,
            in CameraFrame fallback,
            out CameraFrame squareFrame,
            out CameraFrame roundFrame)
        {
            squareFrame = fallback;
            roundFrame = fallback;
            if (points.Count < 2) return;
            if (BuildFittedFrame(points, round: false, out var sq)) squareFrame = sq;
            if (BuildFittedFrame(points, round: true, out var rd)) roundFrame = rd;
        }

        /// <summary>
        /// Lane B392: samples the idle loop once and computes both square (AeonsPage) and round (battle AeonPreviewPane)
        /// fitted camera frames for a resident cached aeon model.
        /// </summary>
        internal static void ComputeIdleFrames(
            ClassicLibrary.Instance instance,
            StateView3D.BoneDriver bones,
            ReserveIdle.Clip? clip,
            in CameraFrame fallback,
            out CameraFrame squareFrame,
            out CameraFrame roundFrame)
        {
            var points = new List<Vector3>(1024);
            var verts = new List<Vector3>(512);
            Mesh? bakeMesh = null;
            try
            {
                int samples = clip != null ? IdleSamples : 1;
                for (int k = 0; k < samples; k++)
                    SampleIdleFrame(instance, bones, clip, k, samples, points, verts, ref bakeMesh);
            }
            finally
            {
                if (bakeMesh != null) DestroyObject(bakeMesh);
            }
            FinishIdleFrames(points, fallback, out squareFrame, out roundFrame);
        }

        private static bool BuildFittedFrame(List<Vector3> points, bool round, out CameraFrame frame)
        {
            frame = default;
            if (!FitView(points, CameraDir, Fov, IdlePad, IdleFill, round, out var centre, out float distance, out float reach)) return false;
            var eye = centre + CameraDir * distance;
            var view = Matrix4x4.TRS(eye, Quaternion.LookRotation(centre - eye, Vector3.up), Vector3.one).inverse;
            view.SetRow(2, -view.GetRow(2));
            float near = Mathf.Max(0.02f, distance - reach * 2f);
            float far = distance + reach * 2f;
            var proj = Matrix4x4.Perspective(Fov, 1f, near, far);
            frame = new CameraFrame(view, proj, eye, near, far);
            return true;
        }

        private void FrameIdle()
        {
            _framePoints.Clear();
            int samples = _clip != null ? IdleSamples : 1;
            for (int k = 0; k < samples; k++)
            {
                if (_clip != null) _bones!.Play(_clip, _clip.Length * k / samples);
                if (_instance != null) AddFigurePointsInto(_instance, _framePoints, _bakedVerts, ref _bakeMesh);
            }
            if (_bakeMesh != null) _bakeMesh.Clear();
            _bakedVerts.Clear();
            if (_framePoints.Count < 2) return;
            if (BuildFittedFrame(_framePoints, _round, out var fitted)) ApplyFrame(fitted);
            _framePoints.Clear();
        }

        /// <summary>Lane B252: the drawn figure's points in world space (the view is built there; the stage sits at the origin, unturned).</summary>
        private static void AddFigurePointsInto(ClassicLibrary.Instance instance, List<Vector3> into, List<Vector3> bakedVerts, ref Mesh? bakeMesh)
        {
            foreach (var part in instance.Parts)
            {
                var renderer = part.Renderer;
                if (renderer == null || !renderer.enabled || !renderer.gameObject.activeInHierarchy) continue;
                if (renderer is SkinnedMeshRenderer skin)
                {
                    bakeMesh ??= new Mesh { name = "FFXU aeon frame bake" };
                    skin.BakeMesh(bakeMesh, true);
                    bakeMesh.GetVertices(bakedVerts);
                    var t = skin.transform;
                    var m = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                    for (int i = 0; i < bakedVerts.Count; i++)
                    {
                        var p = m.MultiplyPoint3x4(bakedVerts[i]);
                        if (float.IsFinite(p.x + p.y + p.z)) into.Add(p);
                    }
                }
                else if (part.Mesh != null)
                {
                    var m = renderer.transform.localToWorldMatrix;
                    var b = part.Mesh.bounds;
                    for (int corner = 0; corner < 8; corner++)
                    {
                        var p = m.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(
                            (corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f)));
                        if (float.IsFinite(p.x + p.y + p.z)) into.Add(p);
                    }
                }
            }
        }

        /// <summary>
        /// Lane B252: the view of <paramref name="points"/> from direction <paramref name="toCamera"/> (a square
        /// picture, vertical field <paramref name="fov"/> degrees) that just holds their extent padded by
        /// <paramref name="pad"/> of its largest side, filling <paramref name="fill"/> of the picture: the point the
        /// camera looks at, its distance, and the padded figure's reach from that point (for the clip planes). With
        /// <paramref name="round"/> every point stays inside the picture's inscribed circle, not only its square.
        /// </summary>
        internal static bool FitView(List<Vector3> points, Vector3 toCamera, float fov, float pad, float fill, bool round,
            out Vector3 centre, out float distance, out float reach)
        {
            centre = Vector3.zero; distance = 0f; reach = 0f;
            if (points == null || points.Count == 0 || !(fov > 1f && fov < 170f) || !(fill > 0.05f)) return false;
            var forward = -toCamera.normalized;
            var right = Vector3.Cross(Vector3.up, forward).normalized;
            if (right.sqrMagnitude < 0.5f) return false;
            var up = Vector3.Cross(forward, right);
            float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                float x = Vector3.Dot(p, right), y = Vector3.Dot(p, up), z = Vector3.Dot(p, forward);
                if (x < x0) x0 = x;
                if (x > x1) x1 = x;
                if (y < y0) y0 = y;
                if (y > y1) y1 = y;
                if (z < z0) z0 = z;
                if (z > z1) z1 = z;
            }
            float side = Mathf.Max(1e-3f, Mathf.Max(x1 - x0, Mathf.Max(y1 - y0, z1 - z0)));
            float margin = Mathf.Max(0f, pad) * side;
            float cx = 0.5f * (x0 + x1), cy = 0.5f * (y0 + y1), cz = 0.5f * (z0 + z1);
            centre = right * cx + up * cy + forward * cz;
            float tan = Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * fill;
            // the camera sits `distance` back from the centre: a point `dz` nearer is (distance + dz) deep, and must
            // stay within that depth times tan of the centre line, its padding included
            float need = 0f;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                float dx = Mathf.Abs(Vector3.Dot(p, right) - cx) + margin;
                float dy = Mathf.Abs(Vector3.Dot(p, up) - cy) + margin;
                float dz = Vector3.Dot(p, forward) - cz - margin;
                float off = round ? Mathf.Sqrt(dx * dx + dy * dy) : Mathf.Max(dx, dy);
                float d = off / tan - dz;
                if (d > need) need = d;
            }
            float halfDepth = 0.5f * (z1 - z0) + margin;
            distance = Mathf.Max(need, halfDepth + 0.05f);
            reach = 0.5f * Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0) + (z1 - z0) * (z1 - z0)) + margin;
            return float.IsFinite(distance) && distance > 0f;
        }

        private static Bounds ComputeBoundsForStage(GameObject stage, ClassicLibrary.Instance model)
        {
            var toStage = stage.transform.worldToLocalMatrix;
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
            var draws = ActiveDraws;
            if (_target == null || _commands == null || !_ready || draws.Count == 0) return false;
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
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);

            cmd.SetGlobalFloat(LinearOut, 1f);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(AmbientId, StudioAmbient);
            cmd.SetGlobalVector(ColourScale, Vector4.one);
            cmd.SetGlobalVector(ShadowId, Vector4.zero);
            // lane B207: the room's see-through circle and 2D scenery clip are not this stage's
            var roomClip = OffscreenRoomClip.Begin(cmd);
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            cmd.SetGlobalVectorArray(LightColours, StudioColours);

            cmd.ClearRenderTarget(true, true, Backdrop.linear);
            var rect = new Rect(0, 0, _target.width, _target.height);
            cmd.SetViewport(rect);
            var globals = OffscreenCameraGlobals.Perspective(_view, _projection, _eye, _near, _far,
                _target.width, _target.height, _target.antiAliasing);
            OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
            for (int d = 0; d < draws.Count; d++)
            {
                var draw = draws[d];
                if (!CachedDraws.Gone(draw.Renderer, draw.Material) && draw.Renderer.enabled && draw.Renderer.gameObject.activeInHierarchy)
                    cmd.DrawRenderer(draw.Renderer, draw.Material, draw.Submesh, draw.Pass);
            }

            cmd.SetGlobalFloat(LinearOut, 0f);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            cmd.SetGlobalVector(ColourScale, scale);
            cmd.SetGlobalVector(ShadowId, shadow);
            OffscreenRoomClip.End(cmd, in roomClip);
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

        private void DetachPendingInstantiate()
        {
            if (_instantiateTask == null) return;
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

        private void ClearModel()
        {
            if (_borrowed != null)
            {
                AeonModelCache.Return(_borrowed, this);
                _borrowed = null;
            }
            DetachPendingInstantiate();
            _mirrorCull.Dispose();
            _mirrorRevision = -1;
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
            _bones = null;
            _basesLoad = null;
            _clip = null;
            _clipKnown = false;
            _idleFramed = false;
            _idleAge = 0f;
            _skins.Clear();
            _framePoints.Clear();
            _bakedVerts.Clear();
            _ready = false;
            _failed = false;
            _drawnOnce = false;
        }

        internal static void HideFromWorld()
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
