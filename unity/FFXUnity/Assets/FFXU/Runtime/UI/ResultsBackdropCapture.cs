using System;
using FFXU.Api;
using FFXU.Runtime.Looks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Captures the frame shown behind the battle results screen (lane B50).
    /// <para>
    /// Why a captured frame instead of drawing the world live during results:
    /// <list type="bullet">
    /// <item>Before the results open, <c>MsBattleProcess_Status</c> fades the battle to black (<c>Sg_FadeOut(10)</c>,
    /// held as an opaque black <see cref="Effects.ScreenFilterView"/> mode 3 until <c>TkBtlEndCtrl</c> state 8 calls
    /// <c>Sg_FadeIn(15)</c>) and frees the battle (<c>MS_BATTLE_FREE</c>).</item>
    /// <item>While <c>TkBtlEnd</c> runs inside <c>TkMenuMainLoop</c>, <c>Sg_MainLoop</c> returns before its world
    /// <c>update</c> and <c>draw</c> passes. <c>AtelExecMenuCtrl</c> pumps the field-restore queue (<c>MAPR</c> /
    /// <c>CHRREG</c>) in the background so <c>StateView3D</c> switches to the field map mid-results (~0.6 s after open),
    /// but <c>PhyreScene</c>'s camera matrix (<c>+0xfa04</c>) is still the battle arena's and field characters have
    /// <c>Drawn == false</c> (0/0 placed drawing).</item>
    /// </list>
    /// Neither the live field nor the live battle is drawable during <c>TkBtlEnd</c>. Instead, we capture one pre-fade
    /// frame at <c>BeforeRenderingPostProcessing + 1</c> (after <c>DecodePass</c> and 3D effects, before
    /// <c>ScreenPass</c>'s encounter shatter and black fade):
    /// <list type="number">
    /// <item><b>Overworld (preferred):</b> on the first frame a battle starts from a clean field room while
    /// <c>StateView3D.MapLevel</c> is still that field and the overworld camera is still live. This gives the owner's
    /// requested overworld camera behind the glass and returns seamlessly to that same field view.</item>
    /// <item><b>Battle end before fade (fallback):</b> when a battle did not begin from a clean field (a story
    /// cutscene, boss chain, or save straight into battle), on the first frame of each screen fade-out (filter mode 3
    /// or 5, or a screen fade event) that follows a clean battle frame, before <c>ScreenPass</c> darkens it: the last
    /// one before the results, the battle end's, is kept.</item>
    /// <item><b>Sea-glass gradient (final fallback):</b> if neither frame could be captured (or in Classic).</item>
    /// </list>
    /// Zero per-frame render work while idle: the pass is added to <see cref="LookPasses"/> only for the single frame
    /// a capture is requested and removed immediately after.
    /// </para>
    /// </summary>
    internal sealed class ResultsBackdropCapture : IDisposable
    {
        internal enum CaptureKind
        {
            None = 0,
            Overworld = 1,
            Battle = 2,
        }

        /// <summary>
        /// How long after the last clean field-control frame a battle start still counts as coming from that overworld
        /// view (covers encounter scripts that drop <c>PlayerControl</c> a few frames before <c>Battle</c> sets).
        /// </summary>
        internal const double OverworldGraceSeconds = 1.5;
        private const int MaxPendingFrames = 8;

        private readonly CapturePass _pass;
        private RTHandle _frame;
        private bool _passAdded, _pending, _hasCapture, _inBattle, _sawCleanBattle, _battleEndRequested, _disposed;
        private int _requestedFrame = -1;
        private CaptureKind _capturedKind;
        private string _lastFieldLevel = "", _capturedLevel = "";
        private double _lastFieldAt = double.NegativeInfinity;

        internal ResultsBackdropCapture() => _pass = new CapturePass(this);

        internal bool HasCapture => _hasCapture && _frame != null && _frame.rt != null;
        internal RTHandle Handle => HasCapture ? _frame : null;
        internal CaptureKind Kind => _capturedKind;
        internal string CapturedLevel => _capturedLevel;

        internal static bool IsBattleMap(string level) =>
            !string.IsNullOrEmpty(level) && level.StartsWith("/btlmap/", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// <c>TkBtlEndCtrl</c> states that fade out and close the results screen after the player confirms leaving:
        /// 0x1b (normal fade-out), 0x2b (gear-exchange fade-out), and 6..8 (final fade, field music, <c>Sg_FadeIn</c>).
        /// </summary>
        internal static bool IsClosingState(uint state) => state is 0x1b or 0x2b or 6 or 7 or 8;

        /// <summary>Whether the snapshot or screen-fade view is running a fade-out (mode 3 black or mode 5 white).</summary>
        internal static bool HasFadeOut(Snapshot s, bool screenFadeVisible)
        {
            if (screenFadeVisible) return true;
            if (s == null) return false;
            var filters = s.Effects.Filters;
            for (int i = 0; i < filters.Count; i++)
            {
                var f = filters[i];
                if (f.Active && (f.Mode == 3 || f.Mode == 5)) return true;
            }
            return false;
        }

        /// <summary>The player is standing in a clean overworld room with free control and no menu covering it.</summary>
        internal static bool IsCleanField(Snapshot s, string mapLevel, bool overlayBlocking) =>
            s != null && s.Save.Valid && !s.World.Battle
            && !s.World.MapLoading && !s.World.MapChange && !s.World.SceneLoading
            && s.World.Map != PcMenuRouting.TitleMap && s.World.PlayerControl
            && s.Menus.MainMask == 0 && !s.Menus.EscMenu && !overlayBlocking
            && !string.IsNullOrEmpty(mapLevel) && mapLevel == s.World.Level && !IsBattleMap(mapLevel);

        /// <summary>
        /// Pure capture decision for one frame: tracks field-to-battle transitions and returns whether to capture an
        /// overworld frame or a battle-end pre-fade frame now.
        /// </summary>
        internal CaptureKind Observe(Snapshot s, string mapLevel, bool overlayBlocking, bool screenFadeVisible, double now)
        {
            if (s == null) return CaptureKind.None;
            bool battle = s.World.Battle;
            if (IsCleanField(s, mapLevel, overlayBlocking))
            {
                _lastFieldLevel = mapLevel;
                _lastFieldAt = now;
                if (_capturedKind != CaptureKind.None && !string.IsNullOrEmpty(_capturedLevel) && mapLevel != _capturedLevel)
                    ClearState();
            }
            if (battle && !_inBattle)
            {
                _inBattle = true;
                _sawCleanBattle = false;
                _battleEndRequested = false;
                ClearState();
                if (!overlayBlocking && !string.IsNullOrEmpty(mapLevel) && !IsBattleMap(mapLevel)
                    && mapLevel == _lastFieldLevel && now - _lastFieldAt <= OverworldGraceSeconds)
                {
                    _capturedKind = CaptureKind.Overworld;
                    _capturedLevel = mapLevel;
                    return CaptureKind.Overworld;
                }
            }
            else if (!battle)
            {
                _inBattle = false;
                _sawCleanBattle = false;
                _battleEndRequested = false;
            }
            else if (IsBattleMap(mapLevel) && mapLevel == s.World.Level && !s.Menus.BattleEnd.Open)
            {
                // Every fade-out that follows a clean battle frame is captured on its first frame, so the last one
                // (the battle end's) wins over an earlier one in the battle (a summon's or a script's flash or fade).
                bool fadeOut = HasFadeOut(s, screenFadeVisible);
                if (!fadeOut) { _sawCleanBattle = true; _battleEndRequested = false; }
                else if (_sawCleanBattle && _capturedKind != CaptureKind.Overworld && !_battleEndRequested && !overlayBlocking)
                {
                    _battleEndRequested = true;
                    _sawCleanBattle = false;
                    _capturedKind = CaptureKind.Battle;
                    _capturedLevel = mapLevel;
                    return CaptureKind.Battle;
                }
            }
            return CaptureKind.None;
        }

        /// <summary>Called once per frame while the game runs to trigger or retire the one-shot capture pass.</summary>
        internal void Tick(Snapshot s, bool overlayBlocking, double now)
        {
            if (_disposed) return;
            if (_pending && Time.frameCount - _requestedFrame > MaxPendingFrames)
            {
                _pending = false;
                if (!_hasCapture) ClearState();
            }
            if (!_pending && _passAdded)
            {
                LookPasses.Remove(_pass);
                _passAdded = false;
            }
            // Lane B129: if a results capture RT was already allocated and the screen resized while no capture is held,
            // resize it lazily on a quiet frame instead of on the next battle-start frame.
            if (_frame != null && _frame.rt != null && !_pending && !_hasCapture && !_inBattle)
            {
                var cam = Ui.Camera;
                int tw = cam != null && cam.scaledPixelWidth > 0 ? cam.scaledPixelWidth : Screen.width;
                int th = cam != null && cam.scaledPixelHeight > 0 ? cam.scaledPixelHeight : Screen.height;
                if (tw > 0 && th > 0 && (_frame.rt.width != tw || _frame.rt.height != th) && PcMenuBackdrop.TryTakePrepareSlot())
                    EnsureTarget(tw, th, _frame.rt.graphicsFormat);
            }
            string mapLevel = StateView3D.Instance != null ? StateView3D.Instance.MapLevel : "";
            bool fadeVisible = Effects.EffectsRuntime.Instance != null && Effects.EffectsRuntime.Instance.Fade.Visible;
            var want = Observe(s, mapLevel, overlayBlocking, fadeVisible, now);
            if (want != CaptureKind.None) Request();
        }

        internal void Clear()
        {
            _pending = false;
            ClearState();
            if (_passAdded) { LookPasses.Remove(_pass); _passAdded = false; }
        }

        private void ClearState()
        {
            _hasCapture = false;
            _capturedKind = CaptureKind.None;
            _capturedLevel = "";
        }

        private void Request()
        {
            if (_disposed) return;
            _pending = true;
            _hasCapture = false;
            _requestedFrame = Time.frameCount;
            if (!_passAdded) { LookPasses.Add(_pass); _passAdded = true; }
        }

        private void EnsureTarget(int width, int height, UnityEngine.Experimental.Rendering.GraphicsFormat format)
        {
            int w = Mathf.Max(1, width), h = Mathf.Max(1, height);
            if (_frame != null && _frame.rt != null && _frame.rt.width == w && _frame.rt.height == h && _frame.rt.graphicsFormat == format)
                return;
            _frame?.Release();
            _frame = RTHandles.Alloc(w, h, colorFormat: format, filterMode: FilterMode.Bilinear,
                wrapMode: TextureWrapMode.Clamp, name: "Battle results source");
        }

        public void Dispose()
        {
            _disposed = true;
            _pending = false;
            ClearState();
            if (_passAdded) { LookPasses.Remove(_pass); _passAdded = false; }
            _frame?.Release();
            _frame = null;
        }

        private sealed class CapturePass : ScriptableRenderPass
        {
            private readonly ResultsBackdropCapture _owner;

            internal CapturePass(ResultsBackdropCapture owner)
            {
                _owner = owner;
                // After DecodePass and AfterPost 3D effects (enqueued first at +1), before ScreenPass (+2) applies
                // encounter shatter distortion and the battle-end black fade.
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.BeforeRenderingPostProcessing + 1);
                requiresIntermediateTexture = true;
            }

            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                if (!_owner._pending) return;
                var resources = data.Get<UniversalResourceData>();
                if (resources.isActiveTargetBackBuffer) return;
                var source = resources.activeColorTexture;
                var desc = graph.GetTextureDesc(source);
                _owner.EnsureTarget(desc.width, desc.height, desc.colorFormat);
                var dst = graph.ImportTexture(_owner._frame);
                graph.AddBlitPass(source, dst, Vector2.one, Vector2.zero, passName: "Battle results source capture");
                _owner._pending = false;
                _owner._hasCapture = true;
            }
        }
    }
}
