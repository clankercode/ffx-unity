// FFXU (lane R10, falling-water): the game's falls, smoothed, in the Remastered look.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>The setting: Classic draws the game's falls as it does; Remastered draws them smoothed (the default).</summary>
    public enum FallingWaterLook { Classic = 0, Remastered = 1 }

    /// <summary>
    /// Lane R10: the game's falling water, smoothed (the owner's pick of three, 2026-12-06: "the game's water,
    /// smoothed"). While it is on, the effect draws leave the game's listed falls out (<see cref="Hides"/>, asked by
    /// <c>EffectDrawView.Build</c>) and hand their shapes to <see cref="Shapes"/>; this draws them again, held still,
    /// with the game's own texture moving on the game's clock between updates (<see cref="EffectClock"/>): no 30 Hz
    /// steps, no swapped UV states, flipbooks as a steady blend of their frames, and soft foam and mist where the sheets
    /// land. Above 1× the water flows at the normal rate when the game's always-1x list is on (as the game's own falls
    /// do, lane B43); otherwise it follows the game speed. It holds still while the game is paused.
    /// <para>Classic for the whole run (<c>--look=classic</c>, the sweep) never makes it. A live Classic (F7) or the
    /// setting on Classic hides nothing: the game's falls draw as before, the next frame.</para>
    /// </summary>
    [DefaultExecutionOrder(161)] // after EffectsRuntime (150): the frame's capture is built
    public sealed class FallingWaterRuntime : MonoBehaviour
    {
        public static FallingWaterRuntime? Instance { get; private set; }

        /// <summary><c>--falling-water=classic|remastered</c> for this run, else null.</summary>
        public static readonly FallingWaterLook? Forced = Parse(GameSettings.Arg("falling-water"));
        public static FallingWaterLook? Parse(string? arg) => arg?.ToLowerInvariant() switch
        {
            "classic" or "off" or "false" => FallingWaterLook.Classic,
            "remastered" or "on" or "true" => FallingWaterLook.Remastered,
            _ => null,
        };

        /// <summary>The setting as it takes effect: Classic under the Classic look, else the run's, else the user's.</summary>
        public static FallingWaterLook Effective(UserSettings settings) =>
            LiveLook.Classic ? FallingWaterLook.Classic : Forced ?? settings.FallingWater;
        /// <summary>The Settings row's value.</summary>
        public static string Label(UserSettings settings) =>
            LiveLook.Classic ? "Classic (classic look)"
            : Forced is { } f ? f + " (this run)" : settings.FallingWater.ToString();

        /// <summary>For the checks: the look's falls only for these effects (<c>--falling-water-only=ID,..</c>).</summary>
        internal static readonly HashSet<string>? Only = GameSettings.Arg("falling-water-only") is { Length: > 0 } only
            ? new HashSet<string>(only.Split(','), StringComparer.Ordinal) : null;

        /// <summary>A check may force the setting (null: <see cref="Effective"/>).</summary>
        public FallingWaterLook? Override;
        /// <summary>Whether the look draws the falls now.</summary>
        public bool On => _material != null && (Override ?? Effective(UserSettings.Current)) == FallingWaterLook.Remastered;

        /// <summary>
        /// Whether the effect draws leave the game's falls out and give their shapes here (asked once per built capture;
        /// they rebuild their capture when it flips, so a switch shows on the next frame).
        /// </summary>
        public static bool Hides => Instance is { } r && r.On;
        internal readonly FallingWaterShapes Shapes = new FallingWaterShapes();
        /// <summary>The look's time, seconds of the water's flow.</summary>
        public double Clock => _clock;
        /// <summary>For the checks: the meshes built, what they hold, and the last frame the pass drew.</summary>
        internal int Builds { get; private set; }
        internal int SheetTriangles { get; private set; }
        internal int Particles { get; private set; }
        internal int Drawn { get; private set; }

        private Material? _material;
        private Pass? _pass;
        private EffectClock _game;
        private double _clock, _lastAdvance = double.NegativeInfinity;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private Mesh? _sheets, _particles;
        private readonly List<(Texture? Texture, int First, int Count)> _sheetParts = new();
        private readonly List<MaterialPropertyBlock> _blocks = new();
        private int _built = -1;
        /// <summary>The clock wraps here (seconds): float precision holds the fastest term.</summary>
        internal const double ClockWrap = 4096;

        private static readonly int TimeId = Shader.PropertyToID("_FwTime"), TexId = Shader.PropertyToID("_FwTex");

        public FallingWaterRuntime() { _enqueue = Enqueue; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance == null || Instance != null || LiveLook.ClassicOnly) return;
            var go = new GameObject("FFXU falling water");
            DontDestroyOnLoad(go);
            go.AddComponent<FallingWaterRuntime>();
        }

        private void Awake()
        {
            Instance = this;
            var shader = Resources.Load<Shader>("FfxuFallingWater");
            if (shader != null && shader.isSupported)
            {
                _material = CoreUtils.CreateEngineMaterial(shader);
                _pass = new Pass(this);
            }
            else Debug.LogWarning("ffx falling water: the look's shader is missing or unsupported; the game's falls stay");
            _sheets = new Mesh { name = "FFXU falling water sheets" };
            _particles = new Mesh { name = "FFXU falling water mist" };
            _sheets.MarkDynamic(); _particles.MarkDynamic();
            RenderPipelineManager.beginCameraRendering += _enqueue;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            ClearMeshes();
            Shapes.Clear();
            CoreUtils.Destroy(_material);
            CoreUtils.Destroy(_sheets); CoreUtils.Destroy(_particles);
            if (Instance == this) Instance = null;
        }

        private void ClearRoom()
        {
            if (Shapes.Count == 0 && Shapes.Level == null && SheetTriangles == 0 && Particles == 0 && _sheetParts.Count == 0)
                return;
            Shapes.Clear();
            ClearMeshes();
        }

        private void ClearMeshes()
        {
            _sheets?.Clear();
            _particles?.Clear();
            _sheetParts.Clear();
            _order.Clear();
            _effectFrames.Clear();
            foreach (var g in _groups.Values) g.Clear();
            for (int i = 0; i < _blocks.Count; i++) _blocks[i].Clear();
            SheetTriangles = 0;
            Particles = 0;
            _built = Shapes.Revision;
        }

        /// <summary>Whether the water's clock stands still: paused, under Esc, held, or during a room load.</summary>
        internal static bool IsFrozen(bool paused, bool escMenu, bool viewFrozen, bool held, bool loading) =>
            paused || escMenu || viewFrozen || held || loading;

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var s = host?.View?.Current;
            var world = StateView3D.Instance;
            if (s == null || host == null || host.Game == null || string.IsNullOrEmpty(s.World.Level) || !MapPrefetch.IsMapLevel(s.World.Level))
            {
                ClearRoom();
                return;
            }
            // Free the previous room's shapes, meshes and texture bindings as soon as the shown room moves on
            // (including after F7 Classic -> leaving the room, or returning from a battle).
            if (world != null && Shapes.Level != null && Shapes.Level != world.MapLevel)
                ClearRoom();
            bool loading = s.World.MapChange || s.World.SceneLoading || s.World.MapLoading
                || world == null || world.MapLevel != s.World.Level;
            // lane B588: the showcase clip holds the game between its lockstep steps; the water runs on the clip's clock
            bool held = host.PauseHolds.Held && GameStateView.ClipAlpha == null;
            bool frozen = IsFrozen(s.World.Paused, s.Menus.EscMenu, GameStateView.Frozen, held, loading);
            float dt = _game.Advance(s.Update, host.View.Cut ? 1 : host.View.Alpha, frozen);
            double now = Time.realtimeSinceStartupAsDouble;
            if (dt > 0) _lastAdvance = now;
            _clock = (_clock + WaterStep(dt, Time.unscaledDeltaTime, frozen, RunningSpeedNow.Of(host.Game), AlwaysAtOne.On,
                now - _lastAdvance)) % ClockWrap;
            if (_material == null) return;
            _material.SetFloat(TimeId, (float)_clock);
            if (!On) return;
            if (_built != Shapes.Revision) Build();
        }

        /// <summary>A game that handed over no update for this long (seconds) is held: the water stops.</summary>
        internal const double HeldAfter = .1;

        /// <summary>
        /// The water's seconds this frame: the game's (<paramref name="gameSeconds"/>, its clock between updates), or
        /// above 1× with the always-1x list on (<paramref name="atOne"/>), the frame's wall seconds: the normal rate, as
        /// the game's listed falls play (lane B43), so a fast game doesn't race the water, and smooth, as the game's
        /// updates come in uneven bunches above 1×. Still while the game is paused, or held
        /// (<paramref name="sinceUpdate"/>: wall seconds since its clock last moved). A long frame counts as 0.1 s.
        /// </summary>
        internal static double WaterStep(double gameSeconds, double wallSeconds, bool frozen, double speed, bool atOne,
            double sinceUpdate)
        {
            if (frozen) return 0;
            if (!(atOne && UpdateCursor.Steps(speed))) return Math.Max(gameSeconds, 0);
            return sinceUpdate > HeldAfter ? 0 : Math.Clamp(wallSeconds, 0, HeldAfter);
        }

        // ---- the meshes, built when the shapes change -------------------------------------------------------------------

        private readonly List<Vector3> _p = new();
        private readonly List<Color> _c = new();
        private readonly List<Vector4> _u0 = new(), _u1 = new(), _u2 = new(), _u3 = new();
        private readonly List<int> _t = new();
        private readonly List<FallingWaterShapes.Shape> _order = new();
        private readonly Dictionary<string, List<FallingWaterShapes.Shape>> _groups = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Frame> _effectFrames = new(StringComparer.Ordinal);

        /// <summary>One effect's measures for the look: its height span, its across axis and span, its seed.</summary>
        internal struct Frame
        {
            public float Top, Bottom, Height, AcrossMin, AcrossMax;
            public Vector2 Axis, Centre;
            public float Seed;
            public float Across(Vector3 p) => Vector2.Dot(new Vector2(p.x, p.z) - Centre, Axis);
            public float Width => Mathf.Max(AcrossMax - AcrossMin, 1);
        }

        internal static Frame Measure(FallingWaterShapes.Shape s) => Measure(new[] { s });

        /// <summary>
        /// The measures of one effect over all its draws' shapes (a sheet drawn in pieces is one fall: its foam is at
        /// the foot of the whole).
        /// </summary>
        internal static Frame Measure(IReadOnlyList<FallingWaterShapes.Shape> shapes)
        {
            var f = new Frame { Top = float.MinValue, Bottom = float.MaxValue, AcrossMin = float.MaxValue, AcrossMax = float.MinValue };
            double cx = 0, cz = 0, xx = 0, xz = 0, zz = 0;
            int n = 0;
            foreach (var s in shapes)
                foreach (int i in s.Triangles)
                {
                    var p = s.Positions[i];
                    f.Top = Mathf.Max(f.Top, p.y); f.Bottom = Mathf.Min(f.Bottom, p.y);
                    cx += p.x; cz += p.z; n++;
                }
            n = Mathf.Max(n, 1);
            f.Centre = new Vector2((float)(cx / n), (float)(cz / n));
            foreach (var s in shapes)
                foreach (int i in s.Triangles)
                {
                    double x = s.Positions[i].x - f.Centre.x, z = s.Positions[i].z - f.Centre.y;
                    xx += x * x; xz += x * z; zz += z * z;
                }
            double angle = xx + zz < 1e-6 ? 0 : .5 * Math.Atan2(2 * xz, xx - zz);
            f.Axis = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));
            if (f.Top < f.Bottom) f.Top = f.Bottom = 0;
            f.Height = Mathf.Max(f.Top - f.Bottom, 1);
            foreach (var s in shapes)
                foreach (int i in s.Triangles)
                {
                    float a = f.Across(s.Positions[i]);
                    f.AcrossMin = Mathf.Min(f.AcrossMin, a); f.AcrossMax = Mathf.Max(f.AcrossMax, a);
                }
            if (f.AcrossMin > f.AcrossMax) f.AcrossMin = f.AcrossMax = 0;
            f.Seed = shapes.Count > 0 ? Seed(shapes[0].Effect) : 0;
            return f;
        }

        /// <summary>A number in [0, 1) from an id, the same every run.</summary>
        internal static float Seed(string id)
        {
            uint h = 2166136261;
            foreach (char ch in id) h = unchecked((h ^ ch) * 16777619);
            return (h & 0xffffff) / (float)0x1000000;
        }

        /// <summary>A measured scroll slower than this (texture units a second) is taken as none.</summary>
        internal const float MinScroll = .05f;
        /// <summary>The speed the water falls, world units a second, when the game's own scroll can't be read.</summary>
        internal const float FallSpeed = 200;

        /// <summary>
        /// A draw's scroll, texture units a second: the game's own (measured from its sheets' captures) where there
        /// are enough measures, else the texture moved down the shape at <see cref="FallSpeed"/>: the UVs' gradient up
        /// the shape, from each triangle, weighted by its area.
        /// </summary>
        internal static Vector2 ScrollOf(FallingWaterShapes.Shape s)
        {
            // Only continuous sheets scroll their UVs: strips and splashes are flipbooks/particles whose UVs map
            // sprites on an atlas (scrolling them slides off the sprite into bright regions of the texture), and a
            // clamped texture would slide off its picture.
            if (s.Part != FallingWaterRules.Part.Sheet || Clamps(s.AddressU) || Clamps(s.AddressV)) return Vector2.zero;
            // the game's own scroll, unless it barely moves (the battle's second sheet swaps two states instead)
            var game = s.Velocity * (float)EffectClock.UpdatesPerSecond;
            if (s.Measures >= 3 && game.magnitude >= MinScroll) return game;
            var g = UpGradient(s.Positions, s.Uvs, s.Triangles);
            return g * FallSpeed;
        }

        /// <summary>Whether an address mode clamps (ClassicEffect: 1 wraps, 2 mirrors, more clamps).</summary>
        internal static bool Clamps(int mode) => mode > 2;

        /// <summary>How the UVs change a world unit up the surface (d(u, v)/dy), area-weighted over the triangles.</summary>
        internal static Vector2 UpGradient(IReadOnlyList<Vector3> p, IReadOnlyList<Vector2> uv, IReadOnlyList<int> t)
        {
            double gu = 0, gv = 0, weight = 0;
            for (int k = 0; k + 2 < t.Count; k += 3)
            {
                Vector3 e1 = p[t[k + 1]] - p[t[k]], e2 = p[t[k + 2]] - p[t[k]];
                float a11 = Vector3.Dot(e1, e1), a12 = Vector3.Dot(e1, e2), a22 = Vector3.Dot(e2, e2);
                float det = a11 * a22 - a12 * a12;
                if (det <= 1e-6f) continue;
                Vector2 d1 = uv[t[k + 1]] - uv[t[k]], d2 = uv[t[k + 2]] - uv[t[k]];
                // the gradient in the triangle's plane: G = a e1 + b e2 with G.e1 = d1, G.e2 = d2
                float au = (d1.x * a22 - d2.x * a12) / det, bu = (d2.x * a11 - d1.x * a12) / det;
                float av = (d1.y * a22 - d2.y * a12) / det, bv = (d2.y * a11 - d1.y * a12) / det;
                float area = Mathf.Sqrt(det) / 2;
                gu += (au * e1.y + bu * e2.y) * area; gv += (av * e1.y + bv * e2.y) * area;
                weight += area;
            }
            return weight > 0 ? new Vector2((float)(gu / weight), (float)(gv / weight)) : Vector2.zero;
        }

        private void Build()
        {
            _built = Shapes.Revision;
            Builds++;
            _order.Clear(); _order.AddRange(Shapes.All);
            // one frame per effect, over its draws
            foreach (var g in _groups.Values) g.Clear();
            foreach (var s in _order)
            {
                if (!_groups.TryGetValue(s.Effect, out var g)) _groups[s.Effect] = g = new List<FallingWaterShapes.Shape>();
                g.Add(s);
            }
            _effectFrames.Clear();
            foreach (var kv in _groups) if (kv.Value.Count > 0) _effectFrames[kv.Key] = Measure(kv.Value);
            BuildSheets();
            BuildMist();
        }

        private void BuildSheets()
        {
            _p.Clear(); _c.Clear(); _u0.Clear(); _u1.Clear(); _u2.Clear(); _u3.Clear(); _t.Clear(); _sheetParts.Clear();
            // one part a texture (sorted by it, so each is drawn once), the effects in a steady order within it
            _order.Sort((x, y) => string.CompareOrdinal(x.Texture, y.Texture) is var c && c != 0 ? c : string.CompareOrdinal(x.Id, y.Id));
            Texture? partTexture = null; int partFirst = 0; bool open = false;
            foreach (var s in _order)
            {
                // a check may draw only some effects (--falling-water-only=ID,..)
                if (Only != null && !Only.Contains(s.Effect)) continue;
                if (s.TextureObject == null) continue;
                if (!open || s.TextureObject != partTexture)
                {
                    if (open && _t.Count > partFirst) _sheetParts.Add((partTexture, partFirst, _t.Count - partFirst));
                    partTexture = s.TextureObject; partFirst = _t.Count; open = true;
                }
                var f = _effectFrames[s.Effect];
                var scroll = ScrollOf(s);
                // a sheet: its one kept shape; a flipbook: every frame of its loop, each at its share
                if (s.Loop.Count == 0) AddSheet(s, s, f, scroll, 1);
                else foreach (var frame in s.Loop) AddSheet(s, frame, f, scroll, 1f / FallingWaterShapes.LoopFrames);
            }
            if (open && _t.Count > partFirst) _sheetParts.Add((partTexture, partFirst, _t.Count - partFirst));
            SheetTriangles = _t.Count / 3;
            var m = _sheets!;
            m.Clear();
            if (_t.Count == 0)
            {
                for (int i = 0; i < _blocks.Count; i++) _blocks[i].Clear();
                return;
            }
            m.SetVertices(_p); m.SetColors(_c); m.SetUVs(0, _u0); m.SetUVs(1, _u1); m.SetUVs(2, _u2); m.SetUVs(3, _u3);
            m.indexFormat = _p.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.subMeshCount = _sheetParts.Count;
            for (int i = 0; i < _sheetParts.Count; i++)
                m.SetIndices(_t, _sheetParts[i].First, _sheetParts[i].Count, MeshTopology.Triangles, i, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 40000f);
            while (_blocks.Count < _sheetParts.Count) _blocks.Add(new MaterialPropertyBlock());
            for (int i = 0; i < _sheetParts.Count; i++)
            {
                _blocks[i].Clear();
                if (_sheetParts[i].Texture != null) _blocks[i].SetTexture(TexId, _sheetParts[i].Texture!);
            }
            for (int i = _sheetParts.Count; i < _blocks.Count; i++) _blocks[i].Clear();
        }

        private void AddSheet(FallingWaterShapes.Shape s, FallingWaterShapes.Shape geometry, Frame f, Vector2 scroll, float share)
        {
            int baseIndex = _p.Count;
            float part = (float)s.Part;
            for (int i = 0; i < geometry.Positions.Count; i++)
            {
                var p = geometry.Positions[i];
                _p.Add(p); _c.Add(geometry.Colours[i]);
                _u0.Add(new Vector4(geometry.Uvs[i].x, geometry.Uvs[i].y, scroll.x, scroll.y));
                float down = f.Top - p.y;
                _u1.Add(new Vector4(f.Across(p), down, down / f.Height, f.Seed));
                _u2.Add(new Vector4(part, s.Blend, s.Form, 0));
                // the share goes in uv3.z: the shader scales its whole output by it (an added One/One draw ignores alpha)
                _u3.Add(new Vector4(s.AddressU, s.AddressV, share, 0));
            }
            foreach (int i in geometry.Triangles) _t.Add(baseIndex + i);
        }

        /// <summary>The soft puffs where a sheet lands: mist rising and foam churning (the shader's pass 1).</summary>
        internal const float Mist = 0, Foam = 2;
        /// <summary>How many of each a sheet gets (strips and splashes none: a strip often ends on a ledge mid-cliff).</summary>
        internal static (int Mist, int Foam) Counts(FallingWaterRules.Part part) =>
            part == FallingWaterRules.Part.Sheet ? (5, 6) : (0, 0);

        private readonly List<Vector3> _low = new();

        private void BuildMist()
        {
            _p.Clear(); _u0.Clear(); _u1.Clear(); _t.Clear();
            foreach (var kv in _groups)
            {
                var shapes = kv.Value;
                if (shapes.Count == 0 || Only != null && !Only.Contains(kv.Key)) continue;
                var (mist, foam) = Counts(shapes[0].Part);
                if (mist + foam == 0) continue;
                bool hasSheet = false;
                foreach (var o in shapes) if (o.TextureObject != null && o.Triangles.Count > 0) { hasSheet = true; break; }
                if (!hasSheet) continue;
                var f = _effectFrames[kv.Key];
                // where the water lands: the effect's lowest points
                _low.Clear();
                foreach (var o in shapes)
                    foreach (int i in o.Triangles)
                        if (o.Positions[i].y <= f.Bottom + f.Height * .08f) _low.Add(o.Positions[i]);
                if (_low.Count == 0) _low.Add(new Vector3(f.Centre.x, f.Bottom, f.Centre.y));
                float w = Mathf.Clamp(f.Width, 40, 220);
                int n = 0;
                void Add(float kind, int count, float size)
                {
                    for (int k = 0; k < count; k++, n++)
                    {
                        float seed = Frac(f.Seed * 97.13f + n * .6180339f);
                        var at = _low[(int)(Frac(seed * 13.7f + .37f) * _low.Count) % _low.Count];
                        int first = _p.Count;
                        for (int corner = 0; corner < 4; corner++)
                        {
                            float cx = corner == 0 || corner == 3 ? -1 : 1, cy = corner < 2 ? -1 : 1;
                            _p.Add(at);
                            _u0.Add(new Vector4(cx, cy, kind, seed));
                            _u1.Add(new Vector4(size, f.Height, 0, 0));
                        }
                        _t.Add(first); _t.Add(first + 1); _t.Add(first + 2);
                        _t.Add(first); _t.Add(first + 2); _t.Add(first + 3);
                    }
                }
                Add(Mist, mist, w * .30f);
                Add(Foam, foam, w * .18f);
            }
            Particles = _p.Count / 4;
            var m = _particles!;
            m.Clear();
            if (_t.Count == 0) return;
            m.SetVertices(_p); m.SetUVs(0, _u0); m.SetUVs(1, _u1);
            m.indexFormat = _p.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            m.SetIndices(_t, MeshTopology.Triangles, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 40000f);
        }

        private static float Frac(float x) => x - Mathf.Floor(x);

        // ---- drawing --------------------------------------------------------------------------------------------------

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_pass == null || !On || camera != StateView3D.ClassicCamera) return;
            if (SheetTriangles == 0 && Particles == 0) return;
            camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_pass);
        }

        private void DrawFalls(RasterCommandBuffer cmd)
        {
            for (int i = 0; i < _sheetParts.Count; i++)
                if (_sheetParts[i].Texture != null) cmd.DrawMesh(_sheets!, Matrix4x4.identity, _material!, i, 0, _blocks[i]);
            if (Particles > 0) cmd.DrawMesh(_particles!, Matrix4x4.identity, _material!, 0, 1);
            Drawn = Time.frameCount;
        }

        /// <summary>
        /// Just after the game's Main effects (AfterRenderingTransparents; before its Dtt ones), as its falls drew after
        /// the room's sky and sea there (Besaid's sky is an effect: drawn before it, the falls were hidden by it), into
        /// the world's target, depth-tested against the scene: the sheets, then the mist and foam.
        /// </summary>
        private sealed class Pass : ScriptableRenderPass
        {
            private readonly FallingWaterRuntime _owner;
            internal Pass(FallingWaterRuntime owner)
            {
                _owner = owner;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1);
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public FallingWaterRuntime Owner = null!; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                var depth = resources.activeDepthTexture;
                if (!target.IsValid() || !depth.IsValid()) return;
                using var builder = graph.AddRasterRenderPass<Data>("FFXU falling water", out var pass);
                pass.Owner = _owner;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => p.Owner.DrawFalls(ctx.cmd));
            }
        }
    }
}
