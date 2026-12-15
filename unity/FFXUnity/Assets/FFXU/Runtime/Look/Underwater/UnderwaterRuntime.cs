#nullable enable
using System;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.Underwater
{
    /// <summary>
    /// The setting: Off keeps the game's own underwater overlay; On (shown as "Clear", lane B93) draws FFXU's clear look
    /// instead; Atmospheric draws a moodier one. A settings file from before lane B93 holds 0 or 1, which keep their
    /// meaning.
    /// </summary>
    public enum UnderwaterLook { Off = 0, On = 1, Atmospheric = 2 }

    /// <summary>
    /// Lanes R8 and B93: FFXU's underwater look in the Remastered look. While the scene is under water
    /// (<see cref="UnderwaterSense"/>) the game's underwater overlay is left out (<see cref="Replaces"/>, asked by the
    /// effect draws) and this draws instead: soft caustics on the world, a light blue-green colour, fog only beyond the
    /// scene's own distance, subtle light shafts and a few drifting motes (shader <c>FFXU/Look/Underwater</c>). A battle
    /// stays clear and is never bent; the field may bend its far water (Atmospheric) (<see cref="UnderwaterParams.For"/>). It eases in and out over a
    /// quarter of a second. Classic (<c>--look=classic</c>, the sweep) never gets here: nothing is enqueued and the
    /// game's overlay stays.
    /// <para>Every moving part runs on the game's clock, interpolated between updates (<see cref="EffectClock"/>), so it
    /// is smooth at any frame rate, follows the game speed and holds still while the game is paused.</para>
    /// </summary>
    [DefaultExecutionOrder(165)] // after EffectsRuntime (150) and FoliageRuntime (160): capture and water level are current
    public sealed class UnderwaterRuntime : MonoBehaviour
    {
        public static UnderwaterRuntime? Instance { get; private set; }

        /// <summary><c>--underwater=off|on</c> for this run, else null.</summary>
        public static readonly UnderwaterLook? Forced = Parse(GameSettings.Arg("underwater"));
        public static UnderwaterLook? Parse(string? arg) => arg switch
        {
            "off" or "false" or "classic" => UnderwaterLook.Off,
            "on" or "true" or "clear" => UnderwaterLook.On,
            "atmospheric" => UnderwaterLook.Atmospheric,
            _ => null,
        };
        /// <summary>The setting's name as the Graphics page shows it.</summary>
        public static string Name(UnderwaterLook look) => look switch
        {
            UnderwaterLook.Off => "Off (the game's)",
            UnderwaterLook.Atmospheric => "Atmospheric",
            _ => "Clear",
        };
        private static readonly UnderwaterLook[] CycleOrder = { UnderwaterLook.On, UnderwaterLook.Atmospheric, UnderwaterLook.Off };
        /// <summary>The next choice on the Graphics page: Clear, Atmospheric, Off (the game's), round.</summary>
        public static UnderwaterLook Next(UnderwaterLook look, int step)
        {
            int i = Array.IndexOf(CycleOrder, look);
            return CycleOrder[((i < 0 ? 0 : i) + (step < 0 ? 2 : 1)) % 3];
        }
        /// <summary>
        /// Lane B93, developer builds: <c>--underwater-preset=r8|clear|atmospheric</c> draws that set of numbers whatever
        /// the setting (r8: lane R8's look as it landed, for before-and-after pictures and cost runs).
        /// </summary>
        public static readonly UnderwaterPreset? ForcedPreset = BuildFlavor.IsDev ? ParsePreset(GameSettings.Arg("underwater-preset")) : null;
        public static UnderwaterPreset? ParsePreset(string? arg) => arg switch
        {
            "r8" => UnderwaterPreset.R8,
            "clear" or "on" => UnderwaterPreset.Clear,
            "atmospheric" => UnderwaterPreset.Atmospheric,
            _ => null,
        };
        /// <summary>The set of numbers a setting draws.</summary>
        public static UnderwaterPreset PresetOf(UnderwaterLook look) =>
            look == UnderwaterLook.Atmospheric ? UnderwaterPreset.Atmospheric : UnderwaterPreset.Clear;
        /// <summary>The setting as it takes effect: Off under the Classic look, else the run's, else the user's.</summary>
        public static UnderwaterLook Effective(UserSettings settings) =>
            LiveLook.Classic ? UnderwaterLook.Off : Forced ?? settings.Underwater;
        public static string Label(UserSettings settings) =>
            LiveLook.Classic ? "Off (classic look)"
            : Forced is { } f ? Name(f) + " (this run)" : Name(settings.Underwater);

        /// <summary>
        /// Whether FFXU's look stands in for the game's underwater overlay: the setting is On and the look can draw
        /// (a listed overlay drawing is itself a sign of water, so the look is on whenever one is hidden). The effect
        /// draws ask this per draw of an overlay effect (<see cref="UnderwaterSense.IsOverlay"/>). Under Classic the
        /// runtime is never made (pinned <c>--look=classic</c>) or the setting reads Off (a live Classic, lane B67), so it
        /// is false and the game's overlay draws as before; with Underwater: Off it is false too. The effect draws
        /// rebuild their capture when this flips, so a switch shows on the next frame.
        /// </summary>
        private bool ShouldRun => _material != null && Choice != UnderwaterLook.Off;
        /// <summary>The setting as this frame draws it (a check's override first).</summary>
        private UnderwaterLook Choice => Override ?? Effective(UserSettings.Current);
        /// <summary>Lane B93: the set of numbers drawn now (a check's override, the run's flag, then the setting).</summary>
        public UnderwaterPreset Preset => PresetOverride ?? ForcedPreset ?? PresetOf(Choice);
        public static bool Replaces => Instance is { } u && u.ShouldRun;
        /// <summary>
        /// Lane B93: the game's distortion grid is drawn without its tint (its ripple stays): under water while FFXU's
        /// look stands in for the game's overlay. Never under Classic or with the setting Off.
        /// </summary>
        public static bool NeutralGrid => Instance is { } u && u.ShouldRun && u.Sense.Under;

        /// <summary>A check may force the setting.</summary>
        public UnderwaterLook? Override;
        /// <summary>Lane B93: a check may force the set of numbers.</summary>
        public UnderwaterPreset? PresetOverride;
        public readonly UnderwaterSense Sense = new UnderwaterSense();
        /// <summary>0..1: how much of the look is drawn now (eases in and out).</summary>
        public float Strength { get; private set; }
        public UnderwaterParams Params = UnderwaterParams.Default;
        /// <summary>The look's time, seconds on the game's clock (interpolated between updates; still while paused).</summary>
        public double Clock => _clock.Now;

        private Material? _material;
        private Pass? _pass;
        private CausticsField? _field;
        private EffectClock _clock;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;

        public UnderwaterRuntime() { _enqueue = Enqueue; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance == null || Instance != null) return;
            if (LiveLook.ClassicOnly)
            {
                // Classic for the whole run (--look=classic): no look; the live check still runs, to prove the game's overlay draws as before
                if (UnderwaterSelfTest.Wanted)
                {
                    var check = new GameObject("FFXU underwater check");
                    DontDestroyOnLoad(check);
                    check.AddComponent<UnderwaterSelfTest>();
                }
                return;
            }
            var go = new GameObject("FFXU underwater");
            DontDestroyOnLoad(go);
            go.AddComponent<UnderwaterRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            var shader = Resources.Load<Shader>("UnderwaterLook");
            if (shader != null && shader.isSupported)
            {
                _material = CoreUtils.CreateEngineMaterial(shader);
                _pass = new Pass(this, _material);
            }
            else Debug.LogWarning("ffx underwater: the look's shader is missing or unsupported; the game's overlay stays");
            _field = new CausticsField(UnderwaterParams.CausticsLook);
            RenderPipelineManager.beginCameraRendering += _enqueue;
            if (UnderwaterSelfTest.Wanted) gameObject.AddComponent<UnderwaterSelfTest>();
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            if (_material != null) CoreUtils.Destroy(_material);
            if (Instance == this) Instance = null;
        }

        private static readonly int LateUpdateSlot = LiveLookProfile.Register("FFXU.LiveLook.Underwater");
        private string _lastLevel = "";

        /// <summary>
        /// Lane B93: refreshes <see cref="UnderwaterSense.WetByFlags"/> for the frame's capture before
        /// <see cref="EffectDrawView"/> builds its draws (EffectsRuntime runs at order 150, before our 160), so a room
        /// transition neither leaks the previous room's wet state into a dry room nor flashes an overlay on frame 0.
        /// </summary>
        internal void PrepareWet(GameHost? host, FFXU.Api.Snapshot s, StateView3D? world, bool hasGrid)
        {
            if (host == null || world == null || world.MapLevel != s.World.Level) return;
            Sense.RefreshWet(Water(host, s), s.World.Battle, world.LayersOnly, hasGrid, s.World.Level);
        }

        private void LateUpdate()
        {
            using (LiveLookProfile.Enter(LateUpdateSlot))
            {
                var host = GameHost.Instance;
                var world = StateView3D.Instance;
                var s = host?.View?.Current;
                bool on = ShouldRun;
                if (s == null || host == null || world == null) { Sense.Clear(); Strength = 0; _lastLevel = ""; return; }
                // Wait while StateView3D holds the outgoing room during a transition (same guard as EffectsRuntime):
                // mixing the incoming snapshot's water bits with the outgoing room's LayersOnly or effects leaks across rooms.
                if (world.MapLevel != s.World.Level)
                {
                    if (world.MapLevel.Length == 0) { Sense.Clear(); Strength = 0; _lastLevel = ""; }
                    return;
                }
                var fx = EffectsRuntime.Instance;
                // lane B93: a room drawn from the game's 2D layers only (Kilika's inn) is never under water: the look
                // rebuilds world points from depth, which its painted backdrop and the side fills beside it do not have
                bool flat = world.LayersOnly;
                Sense.Tick(s, fx, Water(host, s), fx != null && fx.Draw.ListedUnderwaterDraws > 0, flat, world);
                bool frozen = s.World.Paused || s.Menus.EscMenu || GameStateView.Frozen;
                float dt = _clock.Advance(s.Update, host.View.Alpha, frozen);
                // the ease is on real time (a menu over a paused game still finishes it); a cut or revealed room snaps
                float target = on && Sense.Under ? 1 : 0;
                bool levelCut = _lastLevel != world.MapLevel;
                _lastLevel = world.MapLevel;
                // lane B67: a look switch snaps too (the frame after F7 is already the other look)
                bool snap = host.View.Cut || levelCut || LiveLook.ChangedFrame == Time.frameCount;
                Strength = snap ? target : Mathf.MoveTowards(Strength, target, Time.unscaledDeltaTime / .25f);
                if (Strength <= 0 || _field == null) return;
                // the caustics' own clock follows the game's (paused: still; ×2: twice as fast)
                _field.Advance(dt);
                // lane B93: a battle draws its own, clearer numbers (no fog within its distance, no bend)
                Params = UnderwaterParams.For(Preset, s.World.Battle);
                Params.Apply(_material!, Sense, Strength, (float)(_clock.Now % 1024.0));
                _field.Apply(_material!);
            }
        }

        private byte[] _view = new byte[4096];
        private long _viewUpdate = -1;
        private int _water = -1;

        /// <summary>The game's water bits (FXBV header byte 50), read once per new update; -1 from an older library.</summary>
        private int Water(GameHost host, FFXU.Api.Snapshot s)
        {
            if (s.Update == _viewUpdate) return _water;
            _viewUpdate = s.Update;
            int length = host.Game == null ? 0 : host.Game.BattleView(ref _view);
            _water = UI.Battle.BattleView.WaterOf(_view, length);
            return _water;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_pass == null || Strength <= 0 || camera != StateView3D.ClassicCamera) return;
            camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_pass);
        }

        /// <summary>
        /// After the world's geometry and the footprints, before the game's Main effects (AfterRenderingTransparents),
        /// into the world's target: the game's bubbles and spells draw over the look.
        /// </summary>
        private sealed class Pass : ScriptableRenderPass
        {
            private static readonly int SourceId = Shader.PropertyToID("_UwSource"), DepthId = Shader.PropertyToID("_UwDepth");
            private readonly UnderwaterRuntime _owner;
            private readonly Material _material;
            internal Pass(UnderwaterRuntime owner, Material material)
            {
                _owner = owner; _material = material;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents - 1);
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public Material Material = null!; public TextureHandle Source, Depth; public int Motes; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                var depth = resources.activeDepthTexture;
                if (!target.IsValid() || !depth.IsValid()) return;
                var desc = graph.GetTextureDesc(target);
                desc.name = "FFXU underwater source"; desc.clearBuffer = false;
                var copy = graph.CreateTexture(desc);
                graph.AddBlitPass(target, copy, Vector2.one, Vector2.zero, passName: "FFXU underwater copy");
                using var builder = graph.AddRasterRenderPass<Data>("FFXU underwater", out var pass);
                pass.Material = _material; pass.Source = copy; pass.Depth = depth; pass.Motes = _owner.Params.Motes;
                builder.SetRenderAttachment(target, 0, AccessFlags.Write);
                builder.UseTexture(copy);
                builder.UseTexture(depth);
                builder.AllowGlobalStateModification(true);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    ctx.cmd.SetGlobalTexture(SourceId, p.Source);
                    ctx.cmd.SetGlobalTexture(DepthId, p.Depth);
                    ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 0, MeshTopology.Triangles, 3, 1);
                    if (p.Motes > 0) ctx.cmd.DrawProcedural(Matrix4x4.identity, p.Material, 1, MeshTopology.Triangles, 6, p.Motes);
                });
            }
        }
    }
}
