#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime.UI.Battle;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace FFXU.Runtime.UI.PartyPicker
{
    /// <summary>
    /// Lane B150: the party picker's 3D members. Each member's own model (from the game's <c>PLAYER_MODELS</c>) stands
    /// in its battle idle (lane B145's <see cref="ReserveIdle"/> clip), sampled by the game's clock blended between
    /// updates, so it follows the game's speed and holds still while the game is paused. The members draw into one
    /// supersampled MSAA canvas (a cell each, no Unity camera, one command buffer on <c>beginContextRendering</c>, the
    /// way <see cref="SpoilsModelStage"/> does), and lane B87's <c>PortraitOutline</c> pass resolves each cell into a
    /// single-sampled atlas, outlining the member under the game's cursor as battle marks its target.
    /// <para>
    /// Each model and clip is loaded once (asynchronously, so no open hitches) and kept parked, inactive, while the
    /// picker is shut: nothing is posed, drawn or allocated then, and the render targets are released.
    /// </para>
    /// </summary>
    internal sealed class PartyPickerStage : IDisposable
    {
        internal const int MaxCells = PartyPickerState.MaxRows;
        private const int Columns = 4;
        private const int RowsOfCells = (MaxCells + Columns - 1) / Columns;
        private const int Gutter = 2;
        private const int ShowcaseLayer = 31;
        private const float Fov = 18f;
        /// <summary>A cell's width over its height: a standing figure.</summary>
        internal const float CellAspect = 0.68f;
        /// <summary>The most models kept (the party, a guest and room to spare); unused ones past it are destroyed.</summary>
        internal const int MaxKept = 12;
        internal const string StageName = "FFXU party picker stage";
        internal const string CanvasName = "FFXU party picker canvas";
        internal const string AtlasName = "FFXU party picker atlas";

        /// <summary>The outline each cell gets: none, the game's cursor (battle's target colour), or the pointer's hover.</summary>
        internal enum Mark : byte { None, Cursor, Hover }

        private struct DrawCall
        {
            public Renderer Renderer;
            public Material Material;
            public int Submesh, Pass, Queue;
        }

        private sealed class Member
        {
            public string Model = "";
            public Task<ClassicLibrary.Asset?>? Load;
            public Task<ClassicLibrary.Instance?>? Make;
            public ClassicLibrary.Instance? Instance;
            public StateView3D.BoneDriver? Bones;
            public ReserveIdle.Clip? Clip;
            public bool ClipKnown, Failed, Framed, Warm, WarmDrawn, SkinRecalcActive;
            public readonly List<DrawCall> Draws = new();
            public readonly List<SkinnedMeshRenderer> Skins = new();
            public Vector3 Centre;
            public float HalfHeight;
            public int LastUsed;
        }

        private static readonly int LinearOut = Shader.PropertyToID("_ffx_linear_out");
        private static readonly int FogId = Shader.PropertyToID("_ffx_fog");
        private static readonly int AmbientId = Shader.PropertyToID("_ffx_ambient");
        private static readonly int LightDirs = Shader.PropertyToID("_ffx_light_dirs");
        private static readonly int LightColours = Shader.PropertyToID("_ffx_light_colours");
        private static readonly int ColourScale = Shader.PropertyToID("_ffx_colour_scale");
        private static readonly int ShadowId = Shader.PropertyToID("_FfxuShadow");
        private static readonly int SeeFromId = Shader.PropertyToID("_ffxu_see_from");
        private static readonly int PoSource = Shader.PropertyToID("_PoSource"), PoRect = Shader.PropertyToID("_PoRect"),
            PoTexel = Shader.PropertyToID("_PoTexel"), PoBack = Shader.PropertyToID("_PoBack"),
            PoColour = Shader.PropertyToID("_PoColour"), PoParams = Shader.PropertyToID("_PoParams");
        private static readonly Vector4 NoFog = new(65536f, 65537f, 1f, 0f);
        private static readonly Vector4 StudioAmbient = new(0.48f, 0.48f, 0.52f, 0f);
        private static readonly Vector4[] StudioColours =
        {
            new(0.82f, 0.78f, 0.70f, 0f),
            new(0.28f, 0.34f, 0.42f, 0f),
            Vector4.zero,
        };
        /// <summary>From the front (a staged model faces -Z, as on the loading screen), a little to one side and above.</summary>
        private static readonly Vector3 ViewDir = (Quaternion.AngleAxis(20f, Vector3.up) * new Vector3(0f, 0.08f, -1f)).normalized;
        /// <summary>Where the stage stands: far from any room, on a layer the world camera never draws.</summary>
        private static readonly Vector3 StageAt = new(0f, -20000f, 0f);
        /// <summary>The outline width, in pixels of a cell 170 px wide.</summary>
        internal const float OutlineWidth = 2.2f;

        private readonly Dictionary<string, Member> _kept = new(StringComparer.Ordinal);
        private readonly Member?[] _cells = new Member?[MaxCells];
        private readonly Mark[] _marks = new Mark[MaxCells];
        private readonly float[] _phase = new float[MaxCells];
        private readonly bool[] _cellCanvasDirty = new bool[MaxCells];
        private readonly bool[] _cellAtlasDirty = new bool[MaxCells];
        private readonly bool[] _cellDrawn = new bool[MaxCells];
        private readonly long[] _cellPoseQuant = new long[MaxCells];
        private readonly Member?[] _atlasCellMember = new Member?[MaxCells];
        private readonly Mark[] _atlasCellMark = new Mark[MaxCells];
        private readonly string[] _prefetchModels = new string[MaxCells];
        private int _prefetchCount;
        private readonly List<Material> _materials = new();
        private readonly List<Vector4> _roomDirs = new(), _roomColours = new();
        private readonly Vector4[] _studioDirs = new Vector4[3];
        private readonly List<string> _evict = new();

        private GameObject? _stage;
        private RenderTexture? _canvas, _atlas;
        private CommandBuffer? _commands;
        private Material? _outline;
        private MaterialPropertyBlock? _props;
        private CancellationTokenSource _cancel = new();
        private ReserveIdle.Clock _clock;
        private int _cellCount, _cellW, _cellH, _use;
        private bool _open, _renderRequested, _disposed, _outlineTried, _outlinePipelineWarmed;
        private bool _atlasNeedsClear = true, _animateOnlyMarked, _allLoaded;
        private int _drawnFrame = -1, _rpFrame = -1, _requestedFrame = -1;
        private Color _backdrop = new Color32(10, 30, 40, 255);
        private Color _atlasBackdrop;

        internal bool Open => _open;
        internal RenderTexture? Atlas => _atlas;
        internal int CellCount => _cellCount;
        internal int KeptCount => _kept.Count;
        internal int LiveInstances
        {
            get { int n = 0; foreach (var m in _kept.Values) if (m.Instance != null) n++; return n; }
        }
        /// <summary>For the checks: frames drawn, poses applied and draws made from <see cref="Tick"/> (no camera).</summary>
        internal long Draws { get; private set; }
        internal long Poses { get; private set; }
        internal long FallbackDraws { get; private set; }
        /// <summary>Bumped when a cell's picture changes from nothing to something (the cards repaint).</summary>
        internal int Version { get; private set; }
        /// <summary>For the cost check: no 3D members (the cards draw without them).</summary>
        internal static bool Suppress = GameSettings.Flag("no-picker-3d");

        internal PartyPickerStage()
        {
            RenderPipelineManager.beginContextRendering += BeforeRendering;
            Application.quitting += Dispose;
        }

        /// <summary>Whether cell <paramref name="cell"/> has a picture to show.</summary>
        internal bool Ready(int cell) =>
            (uint)cell < (uint)_cellCount && _cells[cell] is { Framed: true } m && m.Draws.Count > 0
            && _atlas != null && (_cellDrawn[cell] || _drawnFrame >= 0);

        /// <summary>The atlas rectangle of <paramref name="cell"/> (v up).</summary>
        internal Rect Uv(int cell)
        {
            if (_atlas == null || _cellW <= 0 || (uint)cell >= MaxCells) return new Rect(0, 0, 1, 1);
            float w = _atlas.width, h = _atlas.height;
            int x = cell % Columns * (_cellW + Gutter), y = cell / Columns * (_cellH + Gutter);
            return new Rect((x + .5f) / w, (y + .5f) / h, (_cellW - 1f) / w, (_cellH - 1f) / h);
        }

        /// <summary>
        /// Early field warm-up (called once on a calm frame before Triangle opens): loads <c>PortraitOutline</c> and
        /// executes a single 4×4 temporary RT pass to compile its GPU PSO, then frees the temp RTs immediately so
        /// <see cref="Atlas"/> stays null while shut.
        /// </summary>
        internal void WarmOutlinePipeline()
        {
            if (_disposed || Suppress || _outlinePipelineWarmed) return;
            _outlinePipelineWarmed = true;
            EnsureOutline();
            if (_outline == null || _props == null) return;
            RenderTexture? tmpCanvas = null, tmpAtlas = null;
            CommandBuffer? cmd = null;
            try
            {
                var desc = new RenderTextureDescriptor(4, 4, PortraitOutlineMask.ResolveCanvasFormat(), PortraitOutlineMask.ResolveDepthFormat())
                {
                    msaaSamples = PortraitOutlineMask.TargetMsaa,
                    bindMS = false,
                    useMipMap = false,
                    autoGenerateMips = false,
                };
                desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc), PortraitOutlineMask.TargetMsaa);
                tmpCanvas = new RenderTexture(desc) { hideFlags = HideFlags.HideAndDontSave };
                tmpCanvas.Create();
                tmpAtlas = new RenderTexture(4, 4, 0, PortraitOutlineMask.ResolveAtlasFormat()) { antiAliasing = 1, hideFlags = HideFlags.HideAndDontSave };
                tmpAtlas.Create();
                cmd = new CommandBuffer { name = "FFXU picker outline warmup" };
                var store = tmpCanvas.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
                cmd.SetRenderTarget(tmpCanvas, RenderBufferLoadAction.DontCare, store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(true, true, PortraitOutlineMask.BackdropClearColor(_backdrop.linear));
                cmd.SetRenderTarget(tmpAtlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(false, true, _backdrop.linear);
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                _props.Clear();
                _props.SetTexture(PoSource, tmpCanvas);
                _props.SetVector(PoRect, new Vector4(0f, 0f, 1f, 1f));
                _props.SetVector(PoTexel, new Vector4(0.25f, 0.25f, 1f, 0.5f));
                _props.SetVector(PoBack, _backdrop.linear);
                _props.SetVector(PoColour, BattleTargetOutline.Warm.linear);
                _props.SetVector(PoParams, new Vector4(PortraitOutlineMask.CoverageBoost, PortraitOutlineMask.InsideDivisor, 0f, 0f));
                cmd.SetViewport(new Rect(0, 0, 4, 4));
                cmd.DrawProcedural(Matrix4x4.identity, _outline, 0, MeshTopology.Triangles, 3, 1, _props);
                var prev = RenderTexture.active;
                Graphics.ExecuteCommandBuffer(cmd);
                RenderTexture.active = prev;
            }
            finally
            {
                if (cmd != null) cmd.Release();
                if (tmpCanvas != null) { tmpCanvas.Release(); DestroyObject(tmpCanvas); }
                if (tmpAtlas != null) { tmpAtlas.Release(); DestroyObject(tmpAtlas); }
            }
        }

        /// <summary>
        /// Starts loading <paramref name="models"/> (and their idles) in the background, before the picker opens: the
        /// Triangle menu's option list calls this, spreading model activation, framing, RT creation and 1-member-per-frame
        /// warm draws across frames so the member select's first open frame has no hitch.
        /// </summary>
        internal void Prefetch(ClassicLibrary? library, IReadOnlyList<string> models, Color backdrop)
        {
            if (_disposed || Suppress || library == null || !library.Open) return;
            if (_backdrop != backdrop) { _backdrop = backdrop; _atlasNeedsClear = true; }
            int count = Math.Min(models.Count, MaxCells);
            _prefetchCount = count;
            for (int i = 0; i < count; i++)
            {
                _prefetchModels[i] = models[i];
                if (models[i].Length > 0) Keep(models[i]);
            }
            for (int i = count; i < MaxCells; i++) _prefetchModels[i] = "";
            if (!_allLoaded) Advance(library);
            if (!_open) WarmOneStep();
        }

        /// <summary>Continues the 1-step-per-frame Triangle-menu warm-up on render frames between game updates.</summary>
        internal void PrefetchTick(ClassicLibrary? library)
        {
            if (_disposed || Suppress || _open || _prefetchCount <= 0 || library == null || !library.Open) return;
            if (!_allLoaded) Advance(library);
            WarmOneStep();
        }

        /// <summary>
        /// While the Triangle option list is up (not open, prefetching), does one small unit of work per frame:
        /// (1) load outline shader, (2) activate + pose + frame 1 member (left active on ShowcaseLayer), (3) allocate
        /// canvas/atlas RTs once all members are framed, (4) warm-draw 1 member into its cell of the atlas (warming
        /// skinning buffers and character shader PSOs). Counted in <see cref="WarmPoses"/> / <see cref="WarmDraws"/>.
        /// </summary>
        private void WarmOneStep()
        {
            if (!_outlineTried)
            {
                EnsureOutline();
                return;
            }
            bool anyPendingWarm = false;
            for (int i = 0; i < _prefetchCount; i++)
            {
                string name = _prefetchModels[i];
                if (string.IsNullOrEmpty(name) || !_kept.TryGetValue(name, out var m)) continue;
                if (m.Failed) continue;
                if (m.Instance == null || m.Bones == null || !m.ClipKnown) { anyPendingWarm = true; continue; }
                if (m.Warm)
                {
                    if (!m.Instance.Root.activeSelf) m.Instance.Root.SetActive(true);
                    continue;
                }
                m.Warm = true;
                var root = m.Instance.Root;
                root.SetActive(true);
                if (m.Clip != null) m.Bones.Play(m.Clip, 0f);
                if (!m.Framed) Frame(m);
                SetSkinRecalc(m, false);
                WarmPoses++;
                return;
            }
            if (anyPendingWarm || _prefetchCount <= 0) return;

            if (_canvas == null || _atlas == null)
            {
                EnsureTargets();
                return;
            }

            // Warm-draw one member per frame into its exact cell (cell 0 with Cursor outline, rest with None)
            // so GPU skinning buffers and character shader PSOs are ready before the first open frame.
            for (int i = 0; i < _prefetchCount; i++)
            {
                string name = _prefetchModels[i];
                if (string.IsNullOrEmpty(name) || !_kept.TryGetValue(name, out var m)) continue;
                if (!m.Framed || m.Draws.Count == 0 || m.Instance == null) continue;
                Mark warmMark = i == 0 ? Mark.Cursor : Mark.None;
                if (!_atlasNeedsClear && _atlasBackdrop == _backdrop && ReferenceEquals(_atlasCellMember[i], m) && _atlasCellMark[i] == warmMark)
                    continue;
                if (!m.Instance.Root.activeSelf) m.Instance.Root.SetActive(true);
                WarmDrawCell(i, m, warmMark);
                return;
            }
            if (_lastWarmMember != null) { SetSkinRecalc(_lastWarmMember, false); _lastWarmMember = null; }
        }

        private Member? _lastWarmMember;

        private void WarmDrawCell(int cell, Member m, Mark mark)
        {
            if (_canvas == null || _atlas == null || _commands == null) return;
            if (_lastWarmMember != null && !ReferenceEquals(_lastWarmMember, m)) SetSkinRecalc(_lastWarmMember, false);
            _lastWarmMember = m;
            SetSkinRecalc(m, true);
            var cmd = _commands;
            cmd.Clear();
            HideFromWorld();
            var back = _backdrop.linear;
            var store = _canvas.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
            cmd.SetRenderTarget(_canvas, RenderBufferLoadAction.DontCare, store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cmd.ClearRenderTarget(true, true, PortraitOutlineMask.BackdropClearColor(back));

            BeginStudioGlobals(cmd, out var fog, out var ambient, out var scale, out var shadow, out var seeFrom);
            DrawMemberToCanvas(cmd, cell, m);
            cmd.DisableScissorRect();

            if (_atlasNeedsClear || _atlasBackdrop != _backdrop)
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(false, true, back);
                Array.Clear(_atlasCellMember, 0, _atlasCellMember.Length);
                _atlasNeedsClear = false;
                _atlasBackdrop = _backdrop;
            }
            else
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            }
            ResolveCellToAtlas(cmd, cell, mark, back);
            EndStudioGlobals(cmd, fog, ambient, scale, shadow, seeFrom);

            var prev = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = prev;
            _atlasCellMember[cell] = m;
            _atlasCellMark[cell] = mark;
            m.WarmDrawn = true;
            WarmDraws++;
        }

        internal void EnsureOutline()
        {
            if (_outlineTried) return;
            _outlineTried = true;
            var shader = Resources.Load<Shader>("PortraitOutline");
            if (shader != null && shader.isSupported) _outline = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            _props ??= new MaterialPropertyBlock();
        }

        internal void SetBackdrop(Color backdrop)
        {
            if (_backdrop == backdrop) return;
            _backdrop = backdrop;
            _atlasNeedsClear = true;
            for (int i = 0; i < _cellCount; i++)
            {
                if (_cells[i] != null)
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    _cellDrawn[i] = false;
                }
            }
        }

        /// <summary>Members readied while shut by <see cref="WarmOneStep"/> (each once), for the checks.</summary>
        internal long WarmPoses;
        /// <summary>Single-member warm draws completed on the Triangle option list before first open, for the checks.</summary>
        internal long WarmDraws;

        /// <summary>Shows the members of <paramref name="rows"/> in the game's order (a cell each).</summary>
        internal void Show(IReadOnlyList<PickerRow> rows, ClassicLibrary? library, Color backdrop, bool animateOnlyMarked = false)
        {
            if (_disposed || Suppress) { Hide(); return; }
            if (_backdrop != backdrop) { _backdrop = backdrop; _atlasNeedsClear = true; }
            _animateOnlyMarked = animateOnlyMarked;
            int n = Math.Min(rows.Count, MaxCells);
            bool changed = !_open || n != _cellCount;
            _use++;
            bool allAlreadyInAtlas = _atlas != null && !_atlasNeedsClear && _atlasBackdrop == _backdrop && n > 0;
            for (int i = 0; i < MaxCells; i++)
            {
                Member? want = i < n && rows[i].Model.Length > 0 ? Keep(rows[i].Model) : null;
                if (want != null) want.LastUsed = _use;
                bool cellChanged = !ReferenceEquals(_cells[i], want);
                if (cellChanged) { _cells[i] = want; changed = true; }
                if (i >= n)
                {
                    _marks[i] = Mark.None;
                    _cellCanvasDirty[i] = false;
                    _cellAtlasDirty[i] = false;
                    _cellDrawn[i] = false;
                    _cellPoseQuant[i] = long.MinValue;
                    continue;
                }
                // members do not breathe in step
                _phase[i] = rows.Count > i ? rows[i].Character * 0.37f : 0f;
                bool matchesAtlas = _atlas != null && !_atlasNeedsClear && _atlasBackdrop == _backdrop
                    && want != null && want.Framed && ReferenceEquals(_atlasCellMember[i], want) && _atlasCellMark[i] == _marks[i];
                if (matchesAtlas)
                {
                    _cellDrawn[i] = true;
                    _cellCanvasDirty[i] = false;
                    _cellAtlasDirty[i] = false;
                }
                else
                {
                    allAlreadyInAtlas = false;
                    if (cellChanged || !_open || !_cellDrawn[i])
                    {
                        _cellDrawn[i] = false;
                        _cellCanvasDirty[i] = want != null;
                        _cellAtlasDirty[i] = want != null;
                        _cellPoseQuant[i] = long.MinValue;
                    }
                }
            }
            _cellCount = n;
            if (!_open)
            {
                _open = true;
                _clock.Detach();
                _drawnFrame = allAlreadyInAtlas ? Time.frameCount : -1;
                if (allAlreadyInAtlas) Version++;
            }
            if (changed)
            {
                foreach (var m in _kept.Values)
                    if (m.Instance != null)
                    {
                        bool need = InCells(m);
                        if (m.Instance.Root.activeSelf != need) m.Instance.Root.SetActive(need);
                        if (!need) SetSkinRecalc(m, false);
                    }
                Trim();
            }
            if (library != null && !_allLoaded) Advance(library);
        }

        internal void SetMark(int cell, Mark mark)
        {
            if ((uint)cell >= MaxCells || _marks[cell] == mark) return;
            _marks[cell] = mark;
            var m = _cells[cell];
            if (m == null) return;
            bool matchesAtlas = _atlas != null && !_atlasNeedsClear && _atlasBackdrop == _backdrop
                && ReferenceEquals(_atlasCellMember[cell], m) && _atlasCellMark[cell] == mark;
            if (matchesAtlas)
            {
                _cellDrawn[cell] = true;
                _cellCanvasDirty[cell] = false;
                _cellAtlasDirty[cell] = false;
            }
            else
            {
                _cellCanvasDirty[cell] = true;
                _cellAtlasDirty[cell] = true;
            }
        }

        internal Mark MarkOf(int cell) => (uint)cell < MaxCells ? _marks[cell] : Mark.None;

        /// <summary>
        /// Each frame while open: poses ONLY dirty members (each frame the clock moves, active-only on the strip, frozen while paused)
        /// and skips rendering completely when no cell changed. Does nothing while shut.
        /// </summary>
        internal void Tick(GameStateView? view, ClassicLibrary? library, bool paused = false)
        {
            if (!_open || _disposed || Suppress) { _renderRequested = false; return; }
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try { TickCore(view, library, paused); }
            finally { TickTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began; }
        }

        /// <summary>Main-thread time in Tick (posing, framing, fallback draws; Stopwatch ticks), for the checks.</summary>
        internal static long TickTicks;

        private void TickCore(GameStateView? view, ClassicLibrary? library, bool paused)
        {
            if (library != null && !_allLoaded) Advance(library);
            bool effectivePaused = paused;
            double t = _clock.Seconds;
            if (view?.Current is { } cur)
            {
                effectivePaused = cur.World.Paused || cur.Menus.EscMenu || paused;
                t = _clock.Advance(view.Previous?.GameTime ?? cur.GameTime, cur.GameTime, !view.Cut && view.Previous != null,
                    view.Cut ? 1f : view.Alpha, effectivePaused);
            }
            bool anyReady = false;
            bool anyDirty = false;
            bool needFullAtlas = _atlas == null || _atlasNeedsClear || _atlasBackdrop != _backdrop || _outline == null;
            for (int i = 0; i < _cellCount; i++)
            {
                var m = _cells[i];
                if (m == null || m.Instance == null || m.Bones == null || !m.ClipKnown) continue;
                if (!m.Framed)
                {
                    if (m.Clip != null) m.Bones.Play(m.Clip, 0f);
                    Frame(m);
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    _cellDrawn[i] = false;
                }
                if (m.Draws.Count == 0) continue;
                anyReady = true;

                bool isMarked = _marks[i] != Mark.None;
                double sampleT = t + _phase[i];
                long quant = PickerCadence.PoseKey(sampleT);
                bool poseNow = PickerCadence.ShouldPose(_cellDrawn[i], _animateOnlyMarked, isMarked, effectivePaused,
                    _cellPoseQuant[i], quant);
                if (poseNow)
                {
                    if (m.Clip != null)
                    {
                        float seconds = (float)(sampleT % m.Clip.Length);
                        m.Bones.Play(m.Clip, seconds);
                        Poses++;
                    }
                    _cellPoseQuant[i] = quant;
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                }

                bool cellDirty = needFullAtlas || _cellCanvasDirty[i] || _cellAtlasDirty[i] || !_cellDrawn[i];
                if (cellDirty)
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    SetSkinRecalc(m, true);
                    anyDirty = true;
                }
                else
                {
                    SetSkinRecalc(m, false);
                }
            }
            if (!anyReady || !anyDirty)
            {
                _renderRequested = false;
                return;
            }
            // no context rendering last frame (the world camera rests under the menu's blur): draw from here
            bool rpActive = _rpFrame >= Time.frameCount - 1;
            if (!rpActive && _requestedFrame > 0 && _requestedFrame < Time.frameCount && _drawnFrame < Time.frameCount)
            {
                EnsureTargets();
                if (BuildCommands())
                {
                    var prev = RenderTexture.active;
                    Graphics.ExecuteCommandBuffer(_commands!);
                    RenderTexture.active = prev;
                    MarkDrawn();
                    FallbackDraws++;
                }
                return;
            }
            _renderRequested = true;
            _requestedFrame = Time.frameCount;
        }

        /// <summary>
        /// Shut: stops posing and drawing. When <paramref name="releaseTargets"/> is true (Triangle menu closed, back in
        /// the field), also parks every model inactive and releases the render targets; when false (returning to the
        /// Triangle option list), keeps warmed targets and instances ready so the next open has zero allocation hitch.
        /// </summary>
        internal void Hide(bool releaseTargets = true)
        {
            if (!_open && (!releaseTargets || (_canvas == null && _atlas == null))) return;
            _open = false;
            _renderRequested = false;
            _cellCount = 0;
            for (int i = 0; i < MaxCells; i++)
            {
                _cells[i] = null;
                _marks[i] = Mark.None;
                _cellCanvasDirty[i] = false;
                _cellAtlasDirty[i] = false;
                _cellDrawn[i] = false;
                _cellPoseQuant[i] = long.MinValue;
            }
            foreach (var m in _kept.Values)
            {
                SetSkinRecalc(m, false);
                if (releaseTargets && m.Instance != null) m.Instance.Root.SetActive(false);
            }
            if (releaseTargets)
            {
                _prefetchCount = 0;
                ReleaseTargets();
            }
        }

        private static void SetSkinRecalc(Member m, bool enable)
        {
            if (m.SkinRecalcActive == enable) return;
            m.SkinRecalcActive = enable;
            for (int i = 0; i < m.Skins.Count; i++)
            {
                var skin = m.Skins[i];
                if (skin != null) skin.forceMatrixRecalculationPerRender = enable;
            }
        }

        private bool InCells(Member m)
        {
            for (int i = 0; i < _cellCount; i++) if (ReferenceEquals(_cells[i], m)) return true;
            return false;
        }

        private Member Keep(string model)
        {
            if (!_kept.TryGetValue(model, out var m))
            {
                m = new Member { Model = model, LastUsed = _use };
                _kept.Add(model, m);
                _allLoaded = false;
            }
            return m;
        }

        /// <summary>Past <see cref="MaxKept"/>, destroys the models longest unused that no cell shows.</summary>
        private void Trim()
        {
            while (_kept.Count > MaxKept)
            {
                Member? oldest = null;
                foreach (var m in _kept.Values)
                    if (!InCells(m) && (oldest == null || m.LastUsed < oldest.LastUsed)) oldest = m;
                if (oldest == null) return;
                Destroy(oldest);
                _kept.Remove(oldest.Model);
            }
        }

        private void Advance(ClassicLibrary library)
        {
            if (!library.Open) return;
            bool pending = false;
            foreach (var m in _kept.Values)
            {
                if (m.Failed) continue;
                if (m.Instance != null)
                {
                    if (!m.ClipKnown)
                    {
                        if (ReserveIdle.TryFor(m.Model, 0, out var clip)) { m.Clip = clip; m.ClipKnown = true; }
                        else pending = true;
                    }
                    continue;
                }
                pending = true;
                if (m.Make != null)
                {
                    if (!m.Make.IsCompleted) continue;
                    var done = m.Make;
                    m.Make = null;
                    if (done.IsCompletedSuccessfully && done.Result is { } inst) Stage(m, inst);
                    else m.Failed = true;
                    continue;
                }
                if (library.Failed("chr", m.Model)) { m.Failed = true; continue; }
                m.Load ??= library.Load("chr", m.Model, quiet: true);
                if (m.Load == null || !m.Load.IsCompleted) continue;
                if (m.Load.IsCompletedSuccessfully && m.Load.Result is { } asset)
                {
                    EnsureStage();
                    m.Make = asset.Instantiate(_stage!.transform, _cancel.Token);
                }
                else m.Failed = true;
                // the idle's clip reads off the main thread meanwhile
                if (!m.ClipKnown && ReserveIdle.TryFor(m.Model, 0, out var early)) { m.Clip = early; m.ClipKnown = true; }
            }
            _allLoaded = !pending;
        }

        private void EnsureStage()
        {
            if (_stage != null) return;
            _stage = new GameObject(StageName) { layer = ShowcaseLayer, hideFlags = HideFlags.HideAndDontSave };
            _stage.transform.position = StageAt;
            HideFromWorld();
        }

        private void Stage(Member m, ClassicLibrary.Instance model)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try { StageCore(m, model); }
            finally { StageTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began; }
        }

        private void StageCore(Member m, ClassicLibrary.Instance model)
        {
            EnsureStage();
            m.Instance = model;
            var root = model.Root.transform;
            foreach (var t in model.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = ShowcaseLayer;
            root.SetParent(_stage!.transform, false);
            root.localPosition = Vector3.zero;
            root.localRotation = Quaternion.Euler(0f, 0f, 180f); // the exporter's FlipXY, as StateView3D
            root.localScale = Vector3.one;
            m.Bones = new StateView3D.BoneDriver(model);
            m.Draws.Clear();
            m.Skins.Clear();
            m.SkinRecalcActive = false;
            foreach (var part in model.Parts)
            {
                if (part.Renderer == null || part.Mesh == null) continue;
                part.Renderer.shadowCastingMode = ShadowCastingMode.Off;
                // enabled only for cells being redrawn this frame (clean cells skip skinning entirely)
                if (part.Renderer is SkinnedMeshRenderer skin)
                {
                    skin.forceMatrixRecalculationPerRender = false;
                    m.Skins.Add(skin);
                }
                part.Renderer.GetSharedMaterials(_materials);
                int count = Mathf.Min(_materials.Count, part.Mesh.subMeshCount);
                for (int i = 0; i < count; i++)
                {
                    var material = _materials[i];
                    if (material == null) continue;
                    int pass = material.FindPass("UniversalForward");
                    m.Draws.Add(new DrawCall { Renderer = part.Renderer, Material = material, Submesh = i, Pass = pass < 0 ? 0 : pass, Queue = material.renderQueue });
                }
            }
            _materials.Clear();
            for (int i = 1; i < m.Draws.Count; i++)
            {
                var key = m.Draws[i];
                int j = i - 1;
                while (j >= 0 && m.Draws[j].Queue > key.Queue) { m.Draws[j + 1] = m.Draws[j]; j--; }
                m.Draws[j + 1] = key;
            }
            if (m.Draws.Count == 0) m.Failed = true;
            model.Root.SetActive(_open && InCells(m));
            HideFromWorld();
        }

        /// <summary>
        /// Frames a member once, from its first posed frame: its bones' height (feet to head) with room above for hair,
        /// so every member stands the same way in its card at its own height.
        /// </summary>
        private void Frame(Member m)
        {
            if (m.Bones == null || m.Bones.BoneCount == 0) { m.Framed = true; m.HalfHeight = 1; m.Centre = StageAt; return; }
            // the bones' extent up and across the view (the skin, hair and props reach past the bones: margins)
            var across = Vector3.Cross(Vector3.up, ViewDir).normalized;
            float lo = float.MaxValue, hi = float.MinValue, left = float.MaxValue, right = float.MinValue;
            Vector3 sum = Vector3.zero;
            int n = 0;
            for (int i = 0; i < m.Bones.BoneCount; i++)
            {
                var t = m.Bones.BoneTransform(i);
                if (t == null) continue;
                var p = t.position;
                if (!float.IsFinite(p.x + p.y + p.z)) continue;
                lo = Mathf.Min(lo, p.y); hi = Mathf.Max(hi, p.y);
                float x = Vector3.Dot(p, across);
                left = Mathf.Min(left, x); right = Mathf.Max(right, x);
                sum += p; n++;
            }
            if (n == 0 || !(hi - lo > 1e-3f)) { m.Framed = true; m.HalfHeight = 1; m.Centre = StageAt; return; }
            var (centreY, centreX, half) = PickerFraming.Fit(lo, hi, left, right, CellAspect);
            var mid = sum / n;
            mid += across * (centreX - Vector3.Dot(mid, across));
            m.Centre = new Vector3(mid.x, centreY, mid.z);
            m.HalfHeight = half;
            m.Framed = true;
            Version++;
        }

        private void EnsureTargets()
        {
            int w = Mathf.Clamp(Mathf.RoundToInt(Screen.height * 0.16f), 96, 256);
            int h = Mathf.RoundToInt(w / CellAspect);
            int cw = Columns * (w + Gutter), ch = RowsOfCells * (h + Gutter);
            if (_canvas != null && _atlas != null && _canvas.width == cw && _canvas.height == ch) return;
            ReleaseTargets();
            _cellW = w; _cellH = h;
            var desc = new RenderTextureDescriptor(cw, ch, PortraitOutlineMask.ResolveCanvasFormat(), PortraitOutlineMask.ResolveDepthFormat())
            {
                msaaSamples = PortraitOutlineMask.TargetMsaa,
                bindMS = false,
                useMipMap = false,
                autoGenerateMips = false,
            };
            desc.msaaSamples = PortraitOutlineMask.ResolveMsaa(SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc), PortraitOutlineMask.TargetMsaa);
            _canvas = new RenderTexture(desc) { name = CanvasName, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _canvas.Create();
            _atlas = new RenderTexture(cw, ch, 0, PortraitOutlineMask.ResolveAtlasFormat())
            { name = AtlasName, antiAliasing = 1, useMipMap = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            _atlas.Create();
            _commands ??= new CommandBuffer { name = "FFXU party picker" };
            EnsureOutline();
            Version++;
        }

        private void BeforeRendering(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (_disposed || cameras.Count == 0) return;
            // review (B160): never inside the water mirror's inverted render (members inside out), only the world's
            if (!OffscreenStage.Allow(cameras)) return;
            // Always record that URP is actively rendering cameras, even on clean frames where !_renderRequested,
            // so TickCore does not fall back to synchronous ExecuteCommandBuffer on the next dirty frame.
            _rpFrame = Time.frameCount;
            if (!_renderRequested || _drawnFrame == Time.frameCount) return;
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            EnsureTargets();
            if (BuildCommands())
            {
                context.ExecuteCommandBuffer(_commands!);
                MarkDrawn();
            }
            DrawTicks += System.Diagnostics.Stopwatch.GetTimestamp() - began;
        }

        /// <summary>Main-thread time spent recording the stage's draws (Stopwatch ticks), for the checks.</summary>
        internal static long DrawTicks;
        /// <summary>Main-thread time spent staging loaded models (Stopwatch ticks), for the checks.</summary>
        internal static long StageTicks;

        private bool BuildCommands()
        {
            if (_canvas == null || _atlas == null || _commands == null || _cellCount == 0) return false;
            bool clearAtlas = _atlasNeedsClear || _atlasBackdrop != _backdrop || _outline == null;
            int dirtyCount = 0;
            for (int i = 0; i < _cellCount; i++)
            {
                var m = _cells[i];
                if (m == null || !m.Framed || m.Draws.Count == 0) continue;
                if (clearAtlas || _cellCanvasDirty[i] || _cellAtlasDirty[i] || !_cellDrawn[i])
                {
                    _cellCanvasDirty[i] = true;
                    _cellAtlasDirty[i] = true;
                    dirtyCount++;
                }
            }
            if (dirtyCount == 0) return false;

            var cmd = _commands;
            cmd.Clear();
            HideFromWorld();
            var store = _canvas.antiAliasing > 1 ? RenderBufferStoreAction.StoreAndResolve : RenderBufferStoreAction.Store;
            cmd.SetRenderTarget(_canvas, RenderBufferLoadAction.DontCare, store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            var back = _backdrop.linear;
            // coverage starts at 0: the outline reads it from the models' own draws (no colour key)
            cmd.ClearRenderTarget(true, true, PortraitOutlineMask.BackdropClearColor(back));

            BeginStudioGlobals(cmd, out var fog, out var ambient, out var scale, out var shadow, out var seeFrom);

            int drawn = 0;
            for (int i = 0; i < _cellCount; i++)
            {
                if (!_cellCanvasDirty[i]) continue;
                var m = _cells[i];
                if (m == null || !m.Framed || m.Draws.Count == 0) continue;
                DrawMemberToCanvas(cmd, i, m);
                drawn++;
            }
            cmd.DisableScissorRect();

            // resolve ONLY dirty cells into the atlas (preserving clean cells via LoadAction.Load)
            if (clearAtlas)
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cmd.ClearRenderTarget(false, true, back);
                Array.Clear(_atlasCellMember, 0, _atlasCellMember.Length);
                _atlasNeedsClear = false;
                _atlasBackdrop = _backdrop;
            }
            else
            {
                cmd.SetRenderTarget(_atlas, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store,
                    RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            }

            if (_outline != null && _props != null)
            {
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
                for (int i = 0; i < _cellCount; i++)
                {
                    if (!_cellAtlasDirty[i]) continue;
                    var m = _cells[i];
                    if (m == null || !m.Framed || m.Draws.Count == 0) continue;
                    ResolveCellToAtlas(cmd, i, _marks[i], back);
                    _cellCanvasDirty[i] = false;
                    _cellAtlasDirty[i] = false;
                    _cellDrawn[i] = true;
                    _atlasCellMember[i] = m;
                    _atlasCellMark[i] = _marks[i];
                }
            }
            else
            {
                cmd.Blit(_canvas, _atlas);
                for (int i = 0; i < _cellCount; i++)
                {
                    if (_cells[i] == null) continue;
                    _cellCanvasDirty[i] = false;
                    _cellAtlasDirty[i] = false;
                    _cellDrawn[i] = true;
                    _atlasCellMember[i] = _cells[i];
                    _atlasCellMark[i] = _marks[i];
                }
            }

            EndStudioGlobals(cmd, fog, ambient, scale, shadow, seeFrom);
            return drawn > 0;
        }

        private void BeginStudioGlobals(CommandBuffer cmd, out Vector4 fog, out Vector4 ambient, out Vector4 scale,
            out Vector4 shadow, out Vector4 seeFrom)
        {
            fog = Shader.GetGlobalVector(FogId);
            ambient = Shader.GetGlobalVector(AmbientId);
            scale = Shader.GetGlobalVector(ColourScale);
            shadow = Shader.GetGlobalVector(ShadowId);
            seeFrom = Shader.GetGlobalVector(SeeFromId);
            Shader.GetGlobalVectorArray(LightDirs, _roomDirs);
            Shader.GetGlobalVectorArray(LightColours, _roomColours);
            cmd.SetGlobalFloat(LinearOut, 1f);
            cmd.SetGlobalVector(FogId, NoFog);
            cmd.SetGlobalVector(AmbientId, StudioAmbient);
            cmd.SetGlobalVector(ColourScale, Vector4.one);
            cmd.SetGlobalVector(ShadowId, Vector4.zero);
            cmd.SetGlobalVector(SeeFromId, Vector4.zero);
            var right = Vector3.Cross(Vector3.up, ViewDir).normalized;
            _studioDirs[0] = (ViewDir + .45f * Vector3.up + .40f * right).normalized;
            _studioDirs[1] = (-ViewDir + .30f * Vector3.up - .60f * right).normalized;
            _studioDirs[2] = Vector4.zero;
            cmd.SetGlobalVectorArray(LightDirs, _studioDirs);
            cmd.SetGlobalVectorArray(LightColours, StudioColours);
        }

        private void EndStudioGlobals(CommandBuffer cmd, Vector4 fog, Vector4 ambient, Vector4 scale,
            Vector4 shadow, Vector4 seeFrom)
        {
            cmd.SetGlobalFloat(LinearOut, 0f);
            cmd.SetGlobalVector(FogId, fog);
            cmd.SetGlobalVector(AmbientId, ambient);
            cmd.SetGlobalVector(ColourScale, scale);
            cmd.SetGlobalVector(ShadowId, shadow);
            cmd.SetGlobalVector(SeeFromId, seeFrom);
            if (_roomDirs.Count > 0) cmd.SetGlobalVectorArray(LightDirs, _roomDirs);
            if (_roomColours.Count > 0) cmd.SetGlobalVectorArray(LightColours, _roomColours);
        }

        private void DrawMemberToCanvas(CommandBuffer cmd, int cell, Member m)
        {
            var rect = new Rect(cell % Columns * (_cellW + Gutter), cell / Columns * (_cellH + Gutter), _cellW, _cellH);
            cmd.SetViewport(rect);
            cmd.EnableScissorRect(rect);
            float distance = m.HalfHeight / Mathf.Tan(Fov * .5f * Mathf.Deg2Rad);
            var eye = m.Centre + ViewDir * distance;
            var view = Matrix4x4.TRS(eye, Quaternion.LookRotation(m.Centre - eye, Vector3.up), Vector3.one).inverse;
            view.SetRow(2, -view.GetRow(2)); // a camera looks along -z
            var projection = Matrix4x4.Perspective(Fov, CellAspect, distance * .3f, distance * 2.5f);
            cmd.SetViewProjectionMatrices(view, projection);
            for (int d = 0; d < m.Draws.Count; d++)
            {
                var draw = m.Draws[d];
                if (CachedDraws.Gone(draw.Renderer, draw.Material) || !draw.Renderer.enabled || !draw.Renderer.gameObject.activeInHierarchy) continue;
                cmd.DrawRenderer(draw.Renderer, draw.Material, draw.Submesh, draw.Pass);
            }
        }

        private void ResolveCellToAtlas(CommandBuffer cmd, int cell, Mark mark, Color back)
        {
            if (_canvas == null || _outline == null || _props == null) return;
            float cw = _canvas.width, ch = _canvas.height;
            float width = Mathf.Max(1f, OutlineWidth * _cellW / 170f);
            float x = cell % Columns * (_cellW + Gutter), y = cell / Columns * (_cellH + Gutter);
            var colour = mark switch
            {
                Mark.Cursor => BattleTargetOutline.Warm,
                Mark.Hover => BattleTargetOutline.HoverColour,
                _ => Color.clear,
            };
            var linear = colour.linear; linear.a = colour.a;
            _props.Clear();
            _props.SetTexture(PoSource, _canvas);
            _props.SetVector(PoRect, new Vector4(x / cw, y / ch, _cellW / cw, _cellH / ch));
            _props.SetVector(PoTexel, new Vector4(1f / _cellW, 1f / _cellH, width, PortraitOutlineMask.ClampPad(Mathf.Min(_cellW, _cellH))));
            _props.SetVector(PoBack, back);
            _props.SetVector(PoColour, linear);
            _props.SetVector(PoParams, new Vector4(PortraitOutlineMask.CoverageBoost, PortraitOutlineMask.InsideDivisor, 0f, 0f));
            var rect = new Rect(x, y, _cellW, _cellH);
            cmd.SetViewport(rect);
            cmd.EnableScissorRect(rect);
            cmd.DrawProcedural(Matrix4x4.identity, _outline, 0, MeshTopology.Triangles, 3, 1, _props);
            cmd.DisableScissorRect();
        }

        private void MarkDrawn()
        {
            if (_drawnFrame < 0) Version++;
            _drawnFrame = Time.frameCount;
            _renderRequested = false;
            Draws++;
        }

        private void ReleaseTargets()
        {
            if (_canvas != null) { _canvas.Release(); DestroyObject(_canvas); _canvas = null; }
            if (_atlas != null) { _atlas.Release(); DestroyObject(_atlas); _atlas = null; }
            _cellW = _cellH = 0;
            _drawnFrame = _rpFrame = _requestedFrame = -1;
            _atlasNeedsClear = true;
            Array.Clear(_atlasCellMember, 0, _atlasCellMember.Length);
            Array.Clear(_cellDrawn, 0, _cellDrawn.Length);
            Version++;
        }

        private void Destroy(Member m)
        {
            if (m.Make != null && SynchronizationContext.Current != null)
            {
                m.Make.ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result is { } made) { made.DisposeCloth(); DestroyObject(made.Root); }
                }, TaskScheduler.FromCurrentSynchronizationContext());
            }
            m.Make = null;
            if (m.Instance != null) { m.Instance.DisposeCloth(); DestroyObject(m.Instance.Root); m.Instance = null; }
            m.Bones = null;
            m.Draws.Clear();
        }

        /// <summary>Destroys every model, render target and the stage (play stopping, the UI going away).</summary>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            RenderPipelineManager.beginContextRendering -= BeforeRendering;
            Application.quitting -= Dispose;
            Hide();
            _cancel.Cancel();
            _cancel.Dispose();
            foreach (var m in _kept.Values) Destroy(m);
            _kept.Clear();
            if (_commands != null) { _commands.Release(); _commands = null; }
            if (_outline != null) { DestroyObject(_outline); _outline = null; }
            if (_stage != null) { DestroyObject(_stage); _stage = null; }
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
    /// Lane B171: pose/render cadence and dirty-cell decision for <see cref="PartyPickerStage"/> (pure, for the tests).
    /// An animated member re-poses whenever its blended clock time moves (every displayed frame at 60-144 fps, never
    /// stepping at the game's 30 Hz: every 3D animation is drawn smooth); it rests while paused or while the clock
    /// holds, and on the compact member strip only the active member animates (the others pose once and stay clean).
    /// </summary>
    public static class PickerCadence
    {
        /// <summary>
        /// The key a cell's last pose was taken at: the exact sample time (bits), so any clock movement re-poses.
        /// Review (B171): this was a 30 Hz quantum, which held the active member's pose for 2-5 frames at 60-144 fps.
        /// </summary>
        public static long PoseKey(double seconds) => BitConverter.DoubleToInt64Bits(seconds);

        public static bool ShouldPose(
            bool hasDrawn,
            bool animateOnlyMarked,
            bool isMarked,
            bool paused,
            long lastQuant,
            long curQuant)
        {
            if (!hasDrawn) return true;
            if (paused) return false;
            if (animateOnlyMarked && !isMarked) return false;
            return curQuant != lastQuant;
        }
    }

    /// <summary>Lane B150: frames a posed member from its bones' extent (pure, for the tests).</summary>
    public static class PickerFraming
    {
        /// <summary>Head room above the top bone (hair, raised hands), as a share of the bones' height.</summary>
        public const float Top = 0.22f;
        /// <summary>Room below the lowest bone (the soles).</summary>
        public const float Bottom = 0.06f;
        /// <summary>Room each side of the widest bones (hands, props), as a share of the bones' height.</summary>
        public const float Side = 0.16f;

        /// <summary>
        /// The view's centre (height, across) and half-height for bones spanning <paramref name="lo"/>..<paramref name="hi"/>
        /// up and <paramref name="left"/>..<paramref name="right"/> across, in a cell <paramref name="aspect"/> wide to tall:
        /// tall enough for the figure with head room, and wide enough that an outstretched pose is not cut at the sides.
        /// </summary>
        public static (float CentreY, float CentreX, float HalfHeight) Fit(float lo, float hi, float left, float right, float aspect)
        {
            float h = Math.Max(1e-3f, hi - lo);
            float top = hi + Top * h, bottom = lo - Bottom * h;
            float half = 0.5f * (top - bottom);
            float halfWidth = 0.5f * (right - left) + Side * h;
            if (aspect > 0 && halfWidth / aspect > half) half = halfWidth / aspect;
            // a taller view than the figure keeps the feet on the floor of the cell
            float centreY = bottom + half;
            return (centreY, 0.5f * (left + right), half);
        }
    }
}
