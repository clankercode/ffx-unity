using System;
using System.Diagnostics;
using UnityEngine;
using FFXU.Runtime.Allocation;

namespace FFXU.Runtime.Effects
{
    [DefaultExecutionOrder(150)]
    internal sealed class EffectsRuntime : MonoBehaviour
    {
        internal static EffectsRuntime Instance { get; private set; }
        // The Classic checkpoint samples this after rendering: the registry's effective state (a replacement
        // is registered and switched on, so it may stand in for a classic effect), not the command-line request.
        internal bool HasActiveReplacement => Remaster.EffectReplacements.AnyOn;
        internal EffectDrawView Draw { get; private set; }
        internal ClothView Cloth { get; private set; }
        internal DistortionView Distortion { get; private set; }
        internal readonly ScreenFadeView Fade = new();
        internal readonly ScreenFilterView Filter = new();
        internal readonly EffectView Effects = new();
        internal readonly FrameStats EffectCpu = new(), ClothCpu = new();
        internal long AllocatedBytes { get; private set; }
        /// <summary>Lane B194: bytes the cloth part of the tick allocated (-1 = not measurable).</summary>
        internal long ClothAllocatedBytes { get; private set; }
        private EffectsTest _test;
        private Remaster.RemasterRuntime _remaster; // lane R1: recreated effects
        internal Remaster.RemasterRuntime RemasterFx => _remaster;
        private long _decoded = -1;
        private int _capture = -1, _pending = -1, _models = -1;
        private int _clothActorRev = -1, _clothLookRev = -1, _clothDetailRev = -1;
        private bool _clothOwnCamera;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance != null && Instance == null)
                GameHost.Instance.gameObject.AddComponent<EffectsRuntime>();
        }
        private void Awake()
        {
            Instance = this;
            Draw = new EffectDrawView(); Cloth = new ClothView(); Distortion = new DistortionView();
            _test = EffectsTest.Create(this);
            _remaster = new Remaster.RemasterRuntime(transform);
            Draw.CaptureChosen = _remaster.Poll;
        }
        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var world = StateView3D.Instance;
            var view = host?.View;
            var s = view?.Current;
            // lane B27: a frame the effects do not tick draws each capture as it is (ClassicEffect's _ffx_fx_t)
            if (host?.Game == null || world == null || s == null || world.MapLevel != s.World.Level) { EffectDrawView.SetBlendWeight(1); return; }
            long alloc = AllocCounter.TotalBytes();
            long start = Stopwatch.GetTimestamp();
            _remaster.Poll(host.Game, s); // first: a taken event's classic draws are skipped
            Draw.Tick(host.Game, s, view.Decoded, world.TextureRequests, view.Cut ? 1 : view.Alpha, RunningSpeedNow.Of(host.Game), view.Span);
            Draw.SetBlendWeight();
            _remaster.Tick(host, world, s);
            // lane B93: the grid again when the underwater look takes or gives back its tint (a paused game too)
            if (_capture != Draw.Revision || Distortion.Visible && Distortion.Untinted != Looks.Underwater.UnderwaterRuntime.NeutralGrid)
            {
                _capture = Draw.Revision;
                Fade.Tick(Draw.Capture); Distortion.Tick(Draw.Capture);
            }
            Filter.Tick(view.Previous, s, view.Alpha, view.Cut);
            if (_decoded != view.Decoded)
            {
                _decoded = view.Decoded;
                Effects.Tick(s);
            }
            long mid = Stopwatch.GetTimestamp();
            long clothAlloc = AllocCounter.TotalBytes();
            int actorRev = world.ActorClothRevision;
            int lookRev = Looks.LiveLook.Revision;
            int detailRev = Looks.ModelDetail.ModelDetailSettings.Revision;
            bool ownCamera = GameStateView.OwnCamera;
            bool clothRebuild = ClothView.NeedsRebuild(
                _pending, world.ModelsPending,
                _models, world.Posed.Models,
                _clothActorRev, actorRev,
                _clothLookRev, lookRev,
                _clothDetailRev, detailRev,
                _clothOwnCamera, ownCamera);
            if (Cloth.Tick(host.Game, view, world, clothRebuild))
            {
                _pending = world.ModelsPending; _models = world.Posed.Models;
                _clothActorRev = actorRev; _clothLookRev = lookRev; _clothDetailRev = detailRev;
                _clothOwnCamera = ownCamera;
            }
            long end = Stopwatch.GetTimestamp();
            ClothAllocatedBytes = AllocCounter.Since(clothAlloc);
            AllocatedBytes = AllocCounter.Since(alloc);
            EffectCpu.Add((float)((mid-start)/(double)Stopwatch.Frequency));
            ClothCpu.Add((float)((end-mid)/(double)Stopwatch.Frequency));
            _test?.Tick(host, world);
        }
        // lane B27: ClassicEffect's _ffx_fx_t is a global (Unity's unset default is 0) and only LateUpdate sets it: a
        // runtime that stops ticking (disabled, destroyed) must not leave a later frame drawing a blend's start
        private void OnEnable() => EffectDrawView.SetBlendWeight(1);
        private void OnDisable() => EffectDrawView.SetBlendWeight(1);
        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            Draw.Dispose(); Cloth.Dispose(); Distortion.Dispose(); _remaster?.Dispose();
        }
    }
}
