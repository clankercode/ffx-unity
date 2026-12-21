#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI.Battle
{
    /// <summary>
    /// Lane B107: renders up to <see cref="SpoilsModelLayout.MaxSlots"/> slowly turning 3D equipment spoils (weapons
    /// and armour from <c>chr/wep/wNNN</c>) into one shared MSAA render-texture atlas, lit like the loading screen's
    /// showcase and the battle portraits.
    ///
    /// No Unity <see cref="Camera"/> objects are created: all active slots draw through one <see cref="CommandBuffer"/>
    /// submitted on <see cref="RenderPipelineManager.beginContextRendering"/> (render thread), with a safe fallback when
    /// the world camera rests under Blur/Dim. All <see cref="ClassicLibrary"/> imports and instantiations run
    /// asynchronously so the results screen's first frame never stalls, and <see cref="Release"/> destroys every render
    /// texture, command buffer, and model instance as soon as the screen closes.
    /// </summary>
    internal sealed class SpoilsModelStage : IDisposable
    {
        internal const int MaxSlots = SpoilsModelLayout.MaxSlots;
        private const int Columns = SpoilsModelLayout.MaxColumns;
        private const int Rows = (MaxSlots + Columns - 1) / Columns;
        private const int Gutter = 2;
        private const int ShowcaseLayer = 31;
        private const float Fov = 24f;
        private const float LongTilt = 26f;
        private const float CompactPitch = 14f;
        internal const float TurnSeconds = 12f;
        /// <summary>Names of the stage's own Unity objects, so a check can count the ones alive by name.</summary>
        internal const string StageName = "FFXU spoils 3D stage";
        internal const string AtlasName = "FFXU spoils 3D atlas";
        internal const string PivotPrefix = "Spoil pivot ";

        internal struct DrawCall
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh;
            public int Pass;
            public int Queue;
        }

        private sealed class Slot
        {
            public string ModelName = "";
            public bool IsArmor;
            public bool Ready;
            public bool Failed;
            public bool DrawnOnce;
            public float Fade;
            public Task<ClassicLibrary.Asset?>? LoadTask;
            public Task<ClassicLibrary.Instance?>? InstantiateTask;
            public ClassicLibrary.Instance? Instance;
            public Transform? Pivot;
            public Matrix4x4 View;
            public Matrix4x4 Projection;
            public Vector3 Eye;
            public float Near;
            public float Far;
            public readonly SkinMirrorCull MirrorCull = new();
            public int MirrorRevision;
            public readonly List<DrawCall> Draws = new();
            /// <summary>Skinned parts told to skin on every draw (lane B590), let go when the slot clears.</summary>
            public readonly List<SkinnedMeshRenderer> Skins = new();
            /// <summary>
            /// Each of <see cref="Skins"/>'s own <c>updateWhenOffscreen</c> before the stage set it, in the same order:
            /// the slot clears back to that (the library gives its skins on), never to off.
            /// </summary>
            public readonly List<bool> SkinOffscreen = new();
            /// <summary>
            /// The model's bounds about the pivot when it was framed (its centre is the pivot), and whether they were
            /// looked at again once the slot was first drawn (lane B590 review).
            /// </summary>
            public Bounds Framed;
            public bool FramingChecked;
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out");
        private static readonly int FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient");
        private static readonly int LightDirs = Shader.PropertyToID("_ffx_light_dirs");
        private static readonly int LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly int ColourScale = Shader.PropertyToID("_ffx_colour_scale");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow");
        private static readonly Vector4 NoFog = new(65536f, 65537f, 1f, 0f);
        // Matches LoadingView / BattlePortraits: warm key over the camera's shoulder, cool rim behind, even ambient.
        private static readonly Vector4 StudioAmbient = new(0.48f, 0.48f, 0.52f, 0f);
        private static readonly Vector4[] StudioColours =
        {
            new(0.82f, 0.78f, 0.70f, 0f),
            new(0.28f, 0.34f, 0.42f, 0f),
            Vector4.zero,
        };
        private static readonly Vector3 CameraDir = new Vector3(0f, 0.16f, -1f).normalized;
        /// <summary>Dark sea-glass tile backdrop matching <c>.br-spoil-viewport</c> (linear clear for MSAA).</summary>
        private static readonly Color TileBackdrop = new Color32(10, 30, 40, 255);

        private readonly Slot[] _slots = new Slot[MaxSlots];
        private readonly List<Material> _materials = new();
        private readonly List<Vector4> _roomDirs = new(), _roomColours = new();
        private readonly Vector4[] _studioDirs = new Vector4[3];
        private readonly List<string> _pendingScratch = new();
        private Mesh? _bakeScratch;

        private GameObject? _stage;
        private RenderTexture? _target;
        private CommandBuffer? _commands;
        private CancellationTokenSource? _cancel = new();
        private int _cellPixels;
        private int _activeCount;
        private float _spinAge;
        private bool _renderRequested;
        private int _drawnFrame = -1;
        private int _rpFrame = -1;
        private int _requestedFrame = -1;
        private bool _disposed;

        internal RenderTexture? Texture => _target;
        internal bool HasRenderTarget => _target != null;
        internal int CellPixels => _cellPixels;
        internal int AtlasWidth => _target != null ? _target.width : 0;
        internal int AtlasHeight => _target != null ? _target.height : 0;
        internal int ActiveSlotCount => _activeCount;
        internal bool RenderRequested => _renderRequested;
        internal int ActiveInstanceCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < MaxSlots; i++)
                    if (_slots[i].Instance != null || _slots[i].Pivot != null) n++;
                return n;
            }
        }
        internal int ReadyCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _activeCount; i++)
                    if (_slots[i].Ready && _slots[i].DrawnOnce) n++;
                return n;
            }
        }
        internal long AtlasDraws { get; private set; }
        /// <summary>
        /// Of those, the draws made straight from <see cref="Tick"/> because <c>beginContextRendering</c> gave no
        /// camera on the previous frame (the world camera rests under a Blur or Dim backdrop).
        /// </summary>
        internal long FallbackDraws { get; private set; }
        /// <summary>For the cost check: disables 3D spoils rendering without changing the saved setting.</summary>
        internal static bool SuppressRender;
        /// <summary>
        /// Lane B590's before pictures (<c>--drops-3d-legacy</c>, self-test only): the stage as it was before the
        /// lane, which set no per-draw skinning flag and framed skinned parts on their bind-pose box.
        /// </summary>
        internal static bool LegacySkinningForTest;
        /// <summary>The colour behind the models (lane B182: the Equipment page's Classic tile is navy).</summary>
        internal Color Backdrop = TileBackdrop;

        internal SpoilsModelStage()
        {
            for (int i = 0; i < MaxSlots; i++) _slots[i] = new Slot();
            var right = Vector3.Cross(Vector3.up, CameraDir).normalized;
            _studioDirs[0] = (CameraDir + 0.55f * Vector3.up + 0.45f * right).normalized;
            _studioDirs[1] = (-CameraDir + 0.30f * Vector3.up - 0.60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            RenderPipelineManager.beginContextRendering += BeforeRendering;
            Application.quitting += OnQuitting;
        }

        private void OnQuitting() => Dispose();

        internal bool Ready(int slot) => (uint)slot < (uint)_activeCount && _slots[slot].Ready && _slots[slot].DrawnOnce;
        /// <summary>Lane B590: the slot's model is still loading or being staged (the tile shows its loading state).</summary>
        internal bool Loading(int slot) => (uint)slot < (uint)_activeCount && !_slots[slot].Failed
            && !(_slots[slot].Ready && _slots[slot].DrawnOnce);
        /// <summary>For the checks (lane B590): slot 0's skinned parts that skin on every draw.</summary>
        internal IReadOnlyList<SkinnedMeshRenderer> ForcedSkinsForTest => _slots[0].Skins;
        internal float Fade(int slot) => (uint)slot < (uint)_activeCount ? _slots[slot].Fade : 0f;

        /// <summary>UV rectangle in the atlas for <paramref name="slot"/> (v up, inset half a texel to prevent gutter bleed).</summary>
        internal Rect Uv(int slot)
        {
            if (_target == null || _cellPixels <= 0 || (uint)slot >= MaxSlots) return new Rect(0, 0, 1, 1);
            int stride = _cellPixels + Gutter;
            int col = slot % Columns;
            int row = slot / Columns;
            float w = _target.width;
            float h = _target.height;
            float x = col * stride + 0.5f;
            float y = row * stride + 0.5f;
            float s = Math.Max(1f, _cellPixels - 1f);
            return new Rect(x / w, y / h, s / w, s / h);
        }

        /// <summary>
        /// Pre-imports pending battle drop models in the background during the victory sequence so they are already
        /// cached in <see cref="ClassicLibrary"/> before the results screen's first frame. Allocates no GPU targets.
        /// </summary>
        internal void Prefetch(ClassicLibrary? library, BattleView? view)
        {
            if (library == null || !library.Open || view == null || !view.InBattle || view.SpoilModelCount <= 0) return;
            int n = SpoilsModelResolver.CollectPending(view, _pendingScratch);
            for (int i = 0; i < n; i++)
                library.Load("chr", _pendingScratch[i], quiet: true);
        }

        /// <summary>Synchronizes desired spoil slots with <paramref name="entries"/> (reusing unchanged slots).</summary>
        internal void Sync(IReadOnlyList<SpoilModelEntry> entries, int visibleCount, ClassicLibrary? library, bool enabled)
        {
            if (_disposed || !enabled || SuppressRender || visibleCount <= 0 || entries.Count == 0)
            {
                if (_activeCount > 0 || _target != null || _stage != null) Release();
                return;
            }

            int want = Math.Min(Math.Min(visibleCount, entries.Count), MaxSlots);
            _activeCount = want;

            for (int i = 0; i < MaxSlots; i++)
            {
                var slot = _slots[i];
                if (i >= want)
                {
                    if (slot.ModelName.Length > 0 || slot.Instance != null || slot.Pivot != null) ClearSlot(slot);
                    continue;
                }
                var e = entries[i];
                if (string.Equals(slot.ModelName, e.ModelName, StringComparison.Ordinal) && slot.IsArmor == e.IsArmor)
                    continue;
                ClearSlot(slot);
                slot.ModelName = e.ModelName;
                slot.IsArmor = e.IsArmor;
            }

            if (library != null) AdvanceLoads(library);
        }

        /// <summary>Advances async model loads, fades ready tiles in, rotates staged pivots, and schedules a frame draw.</summary>
        internal void Tick(float dt, ClassicLibrary? library, bool open)
        {
            if (_disposed || !open || _activeCount <= 0 || SuppressRender)
            {
                _renderRequested = false;
                return;
            }

            _spinAge += dt;
            if (library != null) AdvanceLoads(library);

            bool anyReady = false;
            for (int i = 0; i < _activeCount; i++)
            {
                var slot = _slots[i];
                if (!slot.Ready || slot.Pivot == null) continue;
                if (slot.Instance != null)
                {
                    StageDetailSync.Sync(slot.Instance, out bool detailSwapped);
                    slot.MirrorCull.Sync(slot.Instance, maybeBoneMirrored: false);
                    bool mirrorChanged = slot.MirrorRevision != slot.MirrorCull.LocalRevision;
                    if (detailSwapped || mirrorChanged)
                    {
                        slot.MirrorRevision = slot.MirrorCull.LocalRevision;
                        CollectDraws(slot, slot.Instance);
                    }
                }
                anyReady = true;
                // lane B590 review: the frame a slot is first drawn, look once whether its model is still where it was framed
                if (slot.DrawnOnce && !slot.FramingChecked)
                {
                    slot.FramingChecked = true;
                    FramingHeld(i);
                }
                float angle = (_spinAge * 360f / TurnSeconds) + i * 35f;
                slot.Pivot.localRotation = Quaternion.Euler(0f, angle, 0f);
                if (slot.DrawnOnce && slot.Fade < 1f)
                    slot.Fade = Mathf.Min(1f, slot.Fade + dt / 0.18f);
            }

            if (!anyReady)
            {
                _renderRequested = false;
                return;
            }

            // Fallback when the world camera is resting (Blur/Dim backdrop): if beginContextRendering did not fire
            // on the previous frame, draw directly every frame so models keep full refresh-rate rotation.
            bool rpActive = _rpFrame >= Time.frameCount - 1;
            if (!rpActive && _requestedFrame > 0 && _requestedFrame < Time.frameCount && _drawnFrame < Time.frameCount)
            {
                EnsureTarget();
                if (BuildCommands())
                {
                    var prev = RenderTexture.active;
                    Graphics.ExecuteCommandBuffer(_commands!);
                    RenderTexture.active = prev;
                    MarkDrawn();
                    FallbackDraws++;
                }
            }

            _renderRequested = true;
            _requestedFrame = Time.frameCount;
        }

        private void AdvanceLoads(ClassicLibrary library)
        {
            if (!library.Open) return;
            for (int i = 0; i < _activeCount; i++)
            {
                var slot = _slots[i];
                if (slot.Ready || slot.Failed || slot.ModelName.Length == 0) continue;

                if (slot.InstantiateTask != null)
                {
                    if (!slot.InstantiateTask.IsCompleted) continue;
                    var done = slot.InstantiateTask;
                    slot.InstantiateTask = null;
                    if (done.IsCompletedSuccessfully && done.Result is { } inst)
                        StageSlot(slot, inst);
                    else
                        slot.Failed = true;
                    continue;
                }

                if (library.Failed("chr", slot.ModelName))
                {
                    slot.Failed = true;
                    continue;
                }

                if (slot.LoadTask == null)
                {
                    slot.LoadTask = library.Load("chr", slot.ModelName, quiet: true);
                    if (slot.LoadTask == null) continue;
                }

                if (!slot.LoadTask.IsCompleted) continue;

                if (slot.LoadTask.IsCompletedSuccessfully && slot.LoadTask.Result is { } asset && _cancel != null)
                {
                    EnsureStage();
                    slot.InstantiateTask = asset.Instantiate(_stage!.transform, _cancel.Token);
                }
                else
                {
                    slot.Failed = true;
                }
            }
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject(StageName) { layer = ShowcaseLayer };
            _stage.hideFlags = HideFlags.HideAndDontSave;
            _commands ??= new CommandBuffer { name = "FFXU spoils 3D" };
            HideFromWorld();
        }

        private void EnsureTarget()
        {
            int wantCell = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.17f), 128, 256);
            int width = Columns * (wantCell + Gutter);
            int height = Rows * (wantCell + Gutter);
            if (_target != null && _target.width == width && _target.height == height) return;

            if (_target != null)
            {
                _target.Release();
                DestroyObject(_target);
                _target = null;
            }
            _cellPixels = wantCell;
            var colorFmt = PortraitOutlineMask.ResolveAtlasFormat();
            var depthFmt = PortraitOutlineMask.ResolveDepthFormat();
            var desc = new RenderTextureDescriptor(width, height, colorFmt, depthFmt)
            {
                msaaSamples = 4,
                bindMS = false,
                useMipMap = false,
                autoGenerateMips = false,
            };
            int supportedMsaa = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(supportedMsaa, 4);
            _target = new RenderTexture(desc)
            {
                name = AtlasName,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            _target.Create();
            _commands ??= new CommandBuffer { name = "FFXU spoils 3D" };
        }

        private void StageSlot(Slot slot, ClassicLibrary.Instance model)
        {
            EnsureStage();
            slot.Instance = model;
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = ShowcaseLayer;

            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.Euler(0f, 0f, 180f); // FFX FlipXY, as StateView3D & LoadingView

            var bounds = ComputeBounds(model);
            var size = bounds.size;
            int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            float second = longest == 0 ? Mathf.Max(size.y, size.z)
                : longest == 1 ? Mathf.Max(size.x, size.z) : Mathf.Max(size.x, size.y);

            if (size[longest] > 1.6f * second)
            {
                // Long weapon (sword, staff, katana, lance): stand upright tilted on a display diagonal.
                var axis = longest == 0 ? Vector3.right : longest == 1 ? Vector3.up : Vector3.forward;
                root.localRotation = Quaternion.FromToRotation(axis, Quaternion.Euler(0f, 0f, -LongTilt) * Vector3.up) * root.localRotation;
                bounds = ComputeBounds(model);
            }
            else if (slot.IsArmor)
            {
                // Rings, shields, bracers, bangles, targes: gentle pitch so circular faces stay readable as they spin.
                root.localRotation = Quaternion.Euler(CompactPitch, 0f, 0f) * root.localRotation;
                bounds = ComputeBounds(model);
            }

            var pivot = new GameObject(PivotPrefix + slot.ModelName) { layer = ShowcaseLayer }.transform;
            pivot.gameObject.hideFlags = HideFlags.HideAndDontSave;
            pivot.SetParent(_stage!.transform, false);
            pivot.localPosition = bounds.center;
            root.SetParent(pivot, true);
            slot.Pivot = pivot;

            var e = bounds.extents;
            float radius = Mathf.Max(0.01f, Mathf.Sqrt(e.x * e.x + e.y * e.y + e.z * e.z));
            float distance = radius / Mathf.Sin(Fov * 0.5f * Mathf.Deg2Rad) * 1.06f;
            var centre = _stage.transform.TransformPoint(bounds.center);
            var eye = centre + CameraDir * distance;
            slot.View = Matrix4x4.TRS(eye, Quaternion.LookRotation(centre - eye, Vector3.up), Vector3.one).inverse;
            slot.View.SetRow(2, -slot.View.GetRow(2));
            slot.Eye = eye;
            slot.Near = Mathf.Max(0.01f, distance - radius * 1.5f);
            slot.Far = distance + radius * 1.5f;
            slot.Projection = Matrix4x4.Perspective(Fov, 1f, slot.Near, slot.Far);
            slot.Framed = new Bounds(Vector3.zero, bounds.size);
            slot.FramingChecked = false;

            slot.MirrorCull.Sync(model, maybeBoneMirrored: false);
            slot.MirrorRevision = slot.MirrorCull.LocalRevision;
            CollectDraws(slot, model);
            HideFromWorld();
            model.Root.SetActive(true);
            slot.Ready = slot.Draws.Count > 0;
            if (!slot.Ready) slot.Failed = true;
            else Debug.Log(StagedLine(slot, bounds, distance)); // lane B590 review: what the tile's camera was framed on
        }

        private void CollectDraws(Slot slot, ClassicLibrary.Instance model)
        {
            slot.Draws.Clear();
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                // lane B590: the stage draws these parts by hand (cmd.DrawRenderer on a layer no camera renders).
                // forceMatrixRecalculationPerRender is Unity's switch for that: the skin's matrices are made for every
                // draw. updateWhenOffscreen keeps a skin skinned while unseen; the library already sets it on each skin
                // it makes, so this only makes sure, and the value found goes back when the slot clears.
                if (part.Renderer is SkinnedMeshRenderer skin && !LegacySkinningForTest)
                {
                    if (!slot.Skins.Contains(skin))
                    {
                        slot.Skins.Add(skin);
                        slot.SkinOffscreen.Add(skin.updateWhenOffscreen); // its own value, kept for when the slot clears
                    }
                    skin.forceMatrixRecalculationPerRender = true;
                    skin.updateWhenOffscreen = true;
                }
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    if (ClassicMaterials.TryGetCardCorePass(material, out int corePass))
                        slot.Draws.Add(new DrawCall
                        {
                            Renderer = part.Renderer,
                            Material = material,
                            Submesh = i,
                            Pass = corePass,
                            Queue = ClassicMaterials.CardCoreQueue,
                        });
                    slot.Draws.Add(new DrawCall
                    {
                        Renderer = part.Renderer,
                        Material = material,
                        Submesh = i,
                        Pass = pass < 0 ? 0 : pass,
                        Queue = material.renderQueue,
                    });
                }
            }
            _materials.Clear();
            // Sort by renderQueue (insertion sort preserves glTF order within identical queues, no allocation).
            for (int i = 1; i < slot.Draws.Count; i++)
            {
                var key = slot.Draws[i];
                int j = i - 1;
                while (j >= 0 && slot.Draws[j].Queue > key.Queue) { slot.Draws[j + 1] = slot.Draws[j]; j--; }
                slot.Draws[j + 1] = key;
            }
        }

        private static readonly Func<DrawCall, Renderer?> DrawRendererOf = d => d.Renderer;
        private static readonly Func<DrawCall, Material?> DrawMaterialOf = d => d.Material;

        /// <summary>Lane B130 (CachedDraws): rebuilds a slot's kept draws at once when any renderer or material was destroyed.</summary>
        private void RefreshDraws(Slot slot)
        {
            if (!CachedDraws.Stale(slot.Draws, DrawRendererOf, DrawMaterialOf)) return;
            CachedDraws.CountRebuild("spoils 3D");
            if (slot.Instance != null && slot.Instance.Root != null) CollectDraws(slot, slot.Instance);
            else slot.Draws.Clear();
        }

        /// <summary>For the checks: slot 0's kept draw list for <paramref name="model"/> as <see cref="BuildCommands"/> draws it.</summary>
        internal IReadOnlyList<DrawCall> DrawsForTest(ClassicLibrary.Instance model)
        {
            var slot = _slots[0];
            if (!ReferenceEquals(slot.Instance, model)) { slot.Instance = model; CollectDraws(slot, model); }
            else RefreshDraws(slot);
            return slot.Draws;
        }

        /// <summary>Tests (lane B258): stages a pre-instantiated model into slot 0 so Tick exercises detail sync.</summary>
        internal void StageSlotForTest(ClassicLibrary.Instance model, string modelName = "c002", bool isArmor = false)
        {
            _slots[0].ModelName = modelName;
            _slots[0].IsArmor = isArmor;
            _activeCount = Math.Max(_activeCount, 1);
            StageSlot(_slots[0], model);
        }

        /// <summary>For the checks (lane B590): the camera slot 0 draws its tile with, and its pivot (what spins).</summary>
        internal bool SlotCameraForTest(int slot, out Matrix4x4 view, out Matrix4x4 projection, out Transform? pivot)
        {
            view = projection = Matrix4x4.identity;
            pivot = null;
            if ((uint)slot >= MaxSlots || !_slots[slot].Ready) return false;
            view = _slots[slot].View;
            projection = _slots[slot].Projection;
            pivot = _slots[slot].Pivot;
            return true;
        }

        private Bounds ComputeBounds(ClassicLibrary.Instance model) =>
            ComputeBounds(model, _stage!.transform.worldToLocalMatrix);

        /// <summary>
        /// The model's box in the space <paramref name="toSpace"/> takes renderers into (the stage's, or a slot's
        /// pivot's), over every part's mesh as it is drawn.
        /// </summary>
        private Bounds ComputeBounds(ClassicLibrary.Instance model, Matrix4x4 toSpace)
        {
            var bounds = new Bounds();
            bool any = false;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                var m = toSpace * part.Renderer.transform.localToWorldMatrix;
                var b = part.Mesh.bounds;
                if (part.Renderer is SkinnedMeshRenderer skin && !LegacySkinningForTest)
                {
                    // lane B590: frame what is drawn: the mesh as its bones pose it, not its bind-pose box
                    _bakeScratch ??= new Mesh { name = "FFXU spoils 3D bake", hideFlags = HideFlags.HideAndDontSave };
                    skin.BakeMesh(_bakeScratch, false);
                    if (_bakeScratch.vertexCount > 0) b = _bakeScratch.bounds;
                }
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
            return bounds;
        }

        private static string Size(Vector3 s) => FormattableString.Invariant($"({s.x:F2}, {s.y:F2}, {s.z:F2})");

        /// <summary>
        /// Lane B590 review: what a tile's camera was framed on, one line per staged model, so a player's log shows
        /// the numbers the tile was made with.
        /// </summary>
        private static string StagedLine(Slot slot, Bounds bounds, float distance)
        {
            int parts = 0, skinned = 0;
            if (slot.Instance is { } model)
                foreach (var part in model.Parts)
                {
                    if (part.Renderer == null || part.Mesh == null) continue;
                    parts++;
                    if (part.Renderer is SkinnedMeshRenderer) skinned++;
                }
            return FormattableString.Invariant(
                $"ffx spoils 3D: {slot.ModelName} staged: {parts} part(s), {skinned} skinned; size {Size(bounds.size)}, camera {distance:F2}");
        }

        /// <summary>
        /// Lane B590 review: is the model still where its tile's camera was framed? Measures its bounds about the pivot
        /// as at staging and sets them against <see cref="Slot.Framed"/>. When they moved (something re-posed the
        /// instance after it was staged) it says so with both boxes and returns false, and only then: so a player's log
        /// tells a tile framed on the wrong place from one that draws what it framed wrongly.
        /// </summary>
        internal bool FramingHeld(int slotIndex)
        {
            var slot = _slots[slotIndex];
            if (!slot.Ready || slot.Instance == null || slot.Pivot == null) return true;
            var now = ComputeBounds(slot.Instance, slot.Pivot.worldToLocalMatrix);
            float radius = Mathf.Max(0.01f, slot.Framed.extents.magnitude);
            bool held = (now.center - slot.Framed.center).magnitude <= radius * 0.02f
                && (now.size - slot.Framed.size).magnitude <= radius * 0.04f;
            if (!held)
            {
                string size = Size(now.size), centre = Size(now.center), framed = Size(slot.Framed.size);
                string line = FormattableString.Invariant(
                    $"ffx spoils 3D: {slot.ModelName} moved after staging: size {size}, centre {centre}, framed on {framed}");
                Debug.Log(line);
            }
            return held;
        }

        private void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (_disposed || !_renderRequested || SuppressRender || _drawnFrame == Time.frameCount || cameras.Count == 0)
                return;
            // lane B160: never inside the water mirror's inverted render (models inside out), only the world's
            if (!OffscreenStage.Allow(cameras)) return;
            _rpFrame = Time.frameCount;
            EnsureTarget();
            if (!BuildCommands()) return;
            context.ExecuteCommandBuffer(_commands!);
            MarkDrawn();
        }

        private bool BuildCommands()
        {
            if (_target == null || _commands == null || _activeCount <= 0) return false;
            bool any = false;
            for (int i = 0; i < _activeCount; i++)
                if (_slots[i].Ready && _slots[i].Draws.Count > 0) { any = true; break; }
            if (!any) return false;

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

            int stride = _cellPixels + Gutter;
            var clear = Backdrop.linear;
            // Clear whole atlas once (including 2 px gutters) so tiled/Vulkan DontCare memory never bleeds.
            cmd.ClearRenderTarget(true, true, clear);
            cmd.SetInvertCulling(false);
            for (int i = 0; i < _activeCount; i++)
            {
                var slot = _slots[i];
                if (!slot.Ready || slot.Draws.Count == 0) continue;
                RefreshDraws(slot);
                if (slot.Draws.Count == 0) continue;
                var rect = new Rect((i % Columns) * stride, (i / Columns) * stride, _cellPixels, _cellPixels);
                cmd.SetViewport(rect);
                cmd.EnableScissorRect(rect);
                var globals = OffscreenCameraGlobals.Perspective(slot.View, slot.Projection, slot.Eye, slot.Near, slot.Far,
                    _target.width, _target.height, _target.antiAliasing);
                OffscreenCameraGlobals.Apply(cmd, in globals, SystemInfo.graphicsUVStartsAtTop);
                for (int d = 0; d < slot.Draws.Count; d++)
                {
                    var draw = slot.Draws[d];
                    if (!CachedDraws.Gone(draw.Renderer, draw.Material) && draw.Renderer.enabled && draw.Renderer.gameObject.activeInHierarchy)
                        cmd.DrawRenderer(draw.Renderer, draw.Material, draw.Submesh, draw.Pass);
                }
            }
            cmd.DisableScissorRect();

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
            AtlasDraws++;
            for (int i = 0; i < _activeCount; i++)
                if (_slots[i].Ready) _slots[i].DrawnOnce = true;
        }

        private void ClearSlot(Slot slot)
        {
            if (slot.InstantiateTask != null)
            {
                var late = slot.InstantiateTask;
                slot.InstantiateTask = null;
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
            slot.MirrorCull.Dispose();
            slot.MirrorRevision = 0;
            if (slot.Instance != null)
            {
                slot.Instance.DisposeCloth();
                if (slot.Pivot == null) DestroyObject(slot.Instance.Root);
                slot.Instance = null;
            }
            if (slot.Pivot != null)
            {
                DestroyObject(slot.Pivot.gameObject);
                slot.Pivot = null;
            }
            slot.ModelName = "";
            slot.IsArmor = false;
            slot.Ready = false;
            slot.Failed = false;
            slot.DrawnOnce = false;
            slot.Fade = 0f;
            slot.LoadTask = null;
            slot.Draws.Clear();
            for (int i = 0; i < slot.Skins.Count; i++)
                if (slot.Skins[i] != null)
                {
                    slot.Skins[i].forceMatrixRecalculationPerRender = false;
                    slot.Skins[i].updateWhenOffscreen = slot.SkinOffscreen[i];
                }
            slot.Skins.Clear();
            slot.SkinOffscreen.Clear();
        }

        /// <summary>Destroys every render texture, command buffer, and model instance when the screen closes.</summary>
        internal void Release()
        {
            _renderRequested = false;
            _activeCount = 0;
            _spinAge = 0f;
            _drawnFrame = -1;
            _rpFrame = -1;
            _requestedFrame = -1;

            if (_cancel != null)
            {
                _cancel.Cancel();
                _cancel.Dispose();
                _cancel = _disposed ? null : new CancellationTokenSource();
            }

            for (int i = 0; i < MaxSlots; i++) ClearSlot(_slots[i]);

            if (_target != null)
            {
                _target.Release();
                DestroyObject(_target);
                _target = null;
            }
            _cellPixels = 0;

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
            if (_bakeScratch != null)
            {
                DestroyObject(_bakeScratch);
                _bakeScratch = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginContextRendering -= BeforeRendering;
            Application.quitting -= OnQuitting;
            Release();
        }

        private static void HideFromWorld()
        {
            if (StateView3D.ClassicCamera is { } world) world.cullingMask &= ~(1 << ShowcaseLayer);
        }

        private static void DestroyObject(Object? obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Object.Destroy(obj);
            else Object.DestroyImmediate(obj);
        }
    }

    /// <summary>
    /// One small viewport tile sampling its slot out of <see cref="SpoilsModelStage.Texture"/> (one textured quad,
    /// rebuilt only when the slot or texture changes).
    /// </summary>
    internal sealed class SpoilModelElement : VisualElement
    {
        private readonly SpoilsModelStage _stage;
        private int _slot = -1;
        private bool _ready;
        private bool _loading;
        private float _spin;
        /// <summary>Lane B590: the loading arc's colour (the frame's border teal) and how far round it runs.</summary>
        private static readonly Color LoadingColour = new(0.52f, 0.78f, 0.73f, 0.85f);
        private const float LoadingSweep = 100f;
        internal const string LoadingClass = "br-spoil-loading";
        private RenderTexture? _boundTexture;

        internal SpoilModelElement(SpoilsModelStage stage)
        {
            _stage = stage;
            pickingMode = PickingMode.Ignore;
            AddToClassList("br-spoil-viewport");
            generateVisualContent += Generate;
        }

        internal bool Sync(int slot)
        {
            bool ready = _stage.Ready(slot);
            // lane B590: until the model is drawn the tile shows a turning arc, not an empty box
            bool loading = !ready && _stage.Loading(slot);
            var tex = _stage.Texture;
            if (slot != _slot || ready != _ready || loading != _loading || !ReferenceEquals(tex, _boundTexture))
            {
                _slot = slot;
                _ready = ready;
                _loading = loading;
                _boundTexture = tex;
                EnableInClassList(LoadingClass, loading);
                LivePicture.Watch(this, ready ? tex : null); // lane B471: through the one door
                MarkDirtyRepaint();
            }
            if (loading)
            {
                _spin = (_spin + Time.unscaledDeltaTime * 300f) % 360f;
                MarkDirtyRepaint();
            }
            float fade = ready ? _stage.Fade(slot) : loading ? 1f : 0f;
            if (Mathf.Abs(style.opacity.value - fade) > 0.01f) style.opacity = fade;
            return ready;
        }

        private void Generate(MeshGenerationContext context)
        {
            var r = contentRect;
            if (r.width < 1f || r.height < 1f) return;
            if (_loading)
            {
                DrawLoading(context, r);
                return;
            }
            if (!_ready || !LivePicture.Live(_boundTexture)) return; // lane B471: through the one door
            var uv = _stage.Uv(_slot);
            var mesh = context.Allocate(4, 6, _boundTexture);
            var tint = new Color32(255, 255, 255, 255);
            // Element y runs down, texture v runs up.
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMin, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMax) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMin, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMax) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMax, r.yMax, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMax, uv.yMin) });
            mesh.SetNextVertex(new Vertex { position = new Vector3(r.xMin, r.yMax, Vertex.nearZ), tint = tint, uv = new Vector2(uv.xMin, uv.yMin) });
            mesh.SetNextIndex(0); mesh.SetNextIndex(1); mesh.SetNextIndex(2);
            mesh.SetNextIndex(0); mesh.SetNextIndex(2); mesh.SetNextIndex(3);
        }

        /// <summary>Lane B590: a short arc turning in the tile's middle while its model loads.</summary>
        private void DrawLoading(MeshGenerationContext context, Rect r)
        {
            float radius = Mathf.Min(r.width, r.height) * 0.14f;
            if (radius < 2f) return;
            var p = context.painter2D;
            p.strokeColor = LoadingColour;
            p.lineWidth = Mathf.Max(1.5f, radius * 0.22f);
            p.lineCap = LineCap.Round;
            p.BeginPath();
            p.Arc(r.center, radius, Angle.Degrees(_spin), Angle.Degrees(_spin + LoadingSweep));
            p.Stroke();
        }

        /// <summary>For the checks (lane B590): whether the tile shows its loading arc.</summary>
        internal bool LoadingForTest => _loading;
    }
}
