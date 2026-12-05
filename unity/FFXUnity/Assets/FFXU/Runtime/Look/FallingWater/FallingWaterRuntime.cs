// FFXU (lane R10, falling-water): FFXU's falling water in the Remastered look.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Effects.Remaster;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks.FallingWater
{
    /// <summary>The look's styles: Classic draws the game's own falls; A, B and C are FFXU's (README, step 2).</summary>
    public enum FallingWaterStyle { Classic = 0, A = 1, B = 2, C = 3 }

    /// <summary>
    /// Lane R10: FFXU's falling water. While a style other than Classic is on, the effect draws leave the game's
    /// listed falls out (<see cref="Hides"/>, asked by <c>EffectDrawView.Build</c>) and hand their shapes to
    /// <see cref="Shapes"/>; this draws the falls again on those shapes, kept still, with the water moving on its own
    /// clock (the game's, interpolated between updates: <see cref="EffectClock"/>), so it is smooth at any frame rate,
    /// follows the game speed and holds still while the game is paused. Shader <c>FFXU/Look/FallingWater</c>.
    /// Classic (<c>--look=classic</c>, the sweep) never makes it: the game's falls draw as before.
    /// </summary>
    [DefaultExecutionOrder(161)] // after EffectsRuntime (150): the frame's capture is built
    public sealed class FallingWaterRuntime : MonoBehaviour
    {
        public static FallingWaterRuntime? Instance { get; private set; }

        /// <summary><c>--falling-water-style=classic|a|b|c</c> for this run (step 2's gallery), else null.</summary>
        public static readonly FallingWaterStyle? Forced = ParseStyle(GameSettings.Arg("falling-water-style"));
        public static FallingWaterStyle? ParseStyle(string? arg) => arg?.ToLowerInvariant() switch
        {
            "classic" or "off" => FallingWaterStyle.Classic,
            "a" => FallingWaterStyle.A,
            "b" => FallingWaterStyle.B,
            "c" => FallingWaterStyle.C,
            _ => null,
        };

        /// <summary>For the checks: the look draws only these effects' sheets (<c>--falling-water-only=ID,..</c>).</summary>
        internal static readonly HashSet<string>? Only = GameSettings.Arg("falling-water-only") is { Length: > 0 } only
            ? new HashSet<string>(only.Split(','), StringComparer.Ordinal) : null;

        /// <summary>A check may force the style.</summary>
        public FallingWaterStyle? Override;
        public FallingWaterStyle Style => _material == null ? FallingWaterStyle.Classic : Override ?? Forced ?? FallingWaterStyle.Classic;

        /// <summary>Whether the effect draws leave the game's falls out and give their shapes here.</summary>
        public static bool Hides => Instance is { } r && r.Style != FallingWaterStyle.Classic;
        internal readonly FallingWaterShapes Shapes = new FallingWaterShapes();
        /// <summary>The look's time, seconds on the game's clock.</summary>
        public double Clock => _clock.Now;
        /// <summary>For the checks: the meshes built and the shapes they hold.</summary>
        internal int Builds { get; private set; }
        internal int SheetTriangles { get; private set; }
        internal int Particles { get; private set; }

        private Material? _material;
        private Pass? _pass;
        private EffectClock _clock;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private Mesh? _sheets, _particles, _shafts;
        private readonly List<(Texture? Texture, int First, int Count)> _sheetParts = new();
        private readonly List<MaterialPropertyBlock> _blocks = new();
        private int _built = -1;
        private FallingWaterStyle _builtStyle;
        private readonly Vector4[] _wetA = new Vector4[WetMax], _wetB = new Vector4[WetMax];
        private int _wetCount;
        internal const int WetMax = 8;
        /// <summary>The clock wraps here (seconds): float precision holds the fastest term (300 units a second).</summary>
        internal const double ClockWrap = 4096;

        private static readonly int TimeId = Shader.PropertyToID("_FwTime"), TexId = Shader.PropertyToID("_FwTex"),
            WetAId = Shader.PropertyToID("_FwWetA"), WetBId = Shader.PropertyToID("_FwWetB"), WetCountId = Shader.PropertyToID("_FwWetCount");

        public FallingWaterRuntime() { _enqueue = Enqueue; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameHost.Instance == null || Instance != null || GameSettings.ForceClassic) return;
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
            _particles = new Mesh { name = "FFXU falling water particles" };
            _shafts = new Mesh { name = "FFXU falling water shafts" };
            _sheets.MarkDynamic(); _particles.MarkDynamic(); _shafts.MarkDynamic();
            RenderPipelineManager.beginCameraRendering += _enqueue;
        }

        private void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= _enqueue;
            CoreUtils.Destroy(_material);
            CoreUtils.Destroy(_sheets); CoreUtils.Destroy(_particles); CoreUtils.Destroy(_shafts);
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            var host = GameHost.Instance;
            var s = host?.View?.Current;
            if (s == null || host == null) return;
            bool frozen = s.World.Paused || s.Menus.EscMenu || GameStateView.Frozen;
            _clock.Advance(s.Update, host.View.Cut ? 1 : host.View.Alpha, frozen);
            if (_material == null) return;
            _material.SetFloat(TimeId, (float)(_clock.Now % ClockWrap));
            var style = Style;
            if (style == FallingWaterStyle.Classic) return;
            if (_built != Shapes.Revision || _builtStyle != style) Build(style);
        }

        // ---- the meshes, built when the shapes or the style change ----------------------------------------------------

        private readonly List<Vector3> _p = new();
        private readonly List<Color> _c = new();
        private readonly List<Vector4> _u0 = new(), _u1 = new(), _u2 = new(), _u3 = new();
        private readonly List<int> _t = new();
        private readonly List<FallingWaterShapes.Shape> _order = new();

        /// <summary>One shape's measures for the look: its height span, its across axis and span, its seed.</summary>
        internal struct Frame
        {
            public float Top, Bottom, Height, AcrossMin, AcrossMax;
            public Vector2 Axis, Centre;
            public float Seed;
            public Vector2 Scroll;
            public float Across(Vector3 p) => Vector2.Dot(new Vector2(p.x, p.z) - Centre, Axis);
            public float Width => Mathf.Max(AcrossMax - AcrossMin, 1);
        }

        internal static Frame Measure(FallingWaterShapes.Shape s) => Measure(new[] { s });

        /// <summary>
        /// The measures of one effect over all its draws' shapes (a sheet drawn in pieces is one fall: its foam is at
        /// the foot of the whole); the scroll is the first shape's.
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
            f.Height = Mathf.Max(f.Top - f.Bottom, 1);
            foreach (var s in shapes)
                foreach (int i in s.Triangles)
                {
                    float a = f.Across(s.Positions[i]);
                    f.AcrossMin = Mathf.Min(f.AcrossMin, a); f.AcrossMax = Mathf.Max(f.AcrossMax, a);
                }
            if (f.AcrossMin > f.AcrossMax) f.AcrossMin = f.AcrossMax = 0;
            if (f.Top < f.Bottom) f.Top = f.Bottom = 0;
            f.Seed = shapes.Count > 0 ? Seed(shapes[0].Effect) : 0;
            f.Scroll = shapes.Count > 0 ? ScrollOf(shapes[0]) : Vector2.zero;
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
        /// Style A's scroll, texture units a second: the game's own (measured from its sheets' captures) where there
        /// are enough measures, else the texture moved down the shape at <see cref="FallSpeed"/>: the UVs' gradient up
        /// the shape, from each triangle, weighted by its area.
        /// </summary>
        internal static Vector2 ScrollOf(FallingWaterShapes.Shape s)
        {
            // a clamped texture would slide off its picture: it holds still (the shader moves a shimmer down it)
            if (s.Part == FallingWaterRules.Part.Splash || Clamps(s.AddressU) || Clamps(s.AddressV)) return Vector2.zero;
            // the game's own scroll, unless it barely moves (the battle's second sheet swaps two states instead)
            var game = s.Velocity * (float)EffectClock.UpdatesPerSecond;
            if (s.Part == FallingWaterRules.Part.Sheet && s.Measures >= 3 && game.magnitude >= MinScroll) return game;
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

        private void Build(FallingWaterStyle style)
        {
            _built = Shapes.Revision; _builtStyle = style;
            Builds++;
            _order.Clear(); _order.AddRange(Shapes.All);
            _order.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            // one frame per effect (over its draws), each draw's own scroll
            var groups = new Dictionary<string, List<FallingWaterShapes.Shape>>(StringComparer.Ordinal);
            foreach (var s in _order)
            {
                if (!groups.TryGetValue(s.Effect, out var g)) groups[s.Effect] = g = new List<FallingWaterShapes.Shape>();
                g.Add(s);
            }
            var effectFrames = new Dictionary<string, Frame>(StringComparer.Ordinal);
            foreach (var kv in groups) effectFrames[kv.Key] = Measure(kv.Value);
            var frames = new Dictionary<string, Frame>(StringComparer.Ordinal);
            foreach (var s in _order)
            {
                var f = effectFrames[s.Effect];
                f.Scroll = ScrollOf(s);
                frames[s.Id] = f;
            }
            BuildSheets(style, frames);
            BuildParticles(style, frames);
            BuildShafts(style, frames);
            BuildWet(style, frames);
        }

        private void BuildSheets(FallingWaterStyle style, Dictionary<string, Frame> frames)
        {
            _p.Clear(); _c.Clear(); _u0.Clear(); _u1.Clear(); _u2.Clear(); _u3.Clear(); _t.Clear(); _sheetParts.Clear();
            bool a = style == FallingWaterStyle.A;
            // one part a texture (sorted by it, so each is drawn once): style A draws it, B and C take the fall's shape
            // from it
            _order.Sort((x, y) => string.CompareOrdinal(x.Texture, y.Texture) is var c && c != 0 ? c : string.CompareOrdinal(x.Id, y.Id));
            Texture? partTexture = null; int partFirst = 0; bool open = false;
            foreach (var s in _order)
            {
                // a check may draw only some effects (--falling-water-only=ID,..)
                if (Only != null && !Only.Contains(s.Effect)) continue;
                // B and C: the splashes are particles
                if (!a && s.Part == FallingWaterRules.Part.Splash) continue;
                if (s.TextureObject == null) continue;
                if (!open || s.TextureObject != partTexture)
                {
                    if (open && _t.Count > partFirst) _sheetParts.Add((partTexture, partFirst, _t.Count - partFirst));
                    partTexture = s.TextureObject; partFirst = _t.Count; open = true;
                }
                var f = frames[s.Id];
                // a sheet: its one kept shape; a flipbook: every frame of its loop, each at its share
                if (s.Loop.Count == 0) AddSheet(s, s, f, 1);
                else foreach (var frame in s.Loop) AddSheet(s, frame, f, 1f / FallingWaterShapes.LoopFrames);
            }
            if (open && _t.Count > partFirst) _sheetParts.Add((partTexture, partFirst, _t.Count - partFirst));
            SheetTriangles = _t.Count / 3;
            var m = _sheets!;
            m.Clear();
            if (_t.Count == 0) return;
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
        }

        private void AddSheet(FallingWaterShapes.Shape s, FallingWaterShapes.Shape geometry, Frame f, float share)
        {
            int baseIndex = _p.Count;
            float part = (float)s.Part;
            for (int i = 0; i < geometry.Positions.Count; i++)
            {
                var p = geometry.Positions[i];
                // the share goes in uv3.z (style A scales its whole output: an added One/One draw ignores alpha);
                // B and C take it through the alpha
                var colour = geometry.Colours[i];
                colour.a *= share;
                _p.Add(p); _c.Add(colour);
                _u0.Add(new Vector4(geometry.Uvs[i].x, geometry.Uvs[i].y, f.Scroll.x, f.Scroll.y));
                float down = f.Top - p.y;
                _u1.Add(new Vector4(f.Across(p), down, down / f.Height, f.Seed));
                _u2.Add(new Vector4(part, s.Blend, s.Form, (f.Across(p) - f.AcrossMin) / f.Width));
                _u3.Add(new Vector4(s.AddressU, s.AddressV, share, 0));
            }
            foreach (int i in geometry.Triangles) _t.Add(baseIndex + i);
        }

        /// <summary>The particle kinds (the shader's pass 2).</summary>
        internal const float Mist = 0, Spray = 1, Foam = 2, Drift = 3;

        /// <summary>
        /// How many of each particle a shape gets in a style: soft mist and foam where the sheets land (A); spray drops,
        /// foam and mist (B); and drifting mist (C). Strips get only a few drops (B, C).
        /// </summary>
        internal static (int Mist, int Spray, int Foam, int Drift) Counts(FallingWaterStyle style, FallingWaterRules.Part part)
        {
            bool b = style >= FallingWaterStyle.B, c = style == FallingWaterStyle.C;
            return part switch
            {
                FallingWaterRules.Part.Sheet => (b ? 6 : 5, b ? 36 : 0, b ? 12 : 6, c ? 14 : 0),
                // a strip often ends on a ledge mid-cliff, not where water lands: a few drops, no foam or mist
                FallingWaterRules.Part.Strip => (0, b ? 4 : 0, 0, 0),
                _ => (0, b ? 5 : 0, b ? 3 : 0, 0),
            };
        }

        private readonly List<Vector3> _low = new();

        private void BuildParticles(FallingWaterStyle style, Dictionary<string, Frame> frames)
        {
            _p.Clear(); _u0.Clear(); _u1.Clear(); _t.Clear();
            var wind = new Vector2(.8f, .45f).normalized;
            foreach (var s in _order)
            {
                // once an effect (its first draw), over all its draws
                if (!FirstOfEffect(s) || Only != null && !Only.Contains(s.Effect)) continue;
                var f = frames[s.Id];
                var (mist, spray, foam, drift) = Counts(style, s.Part);
                if (mist + spray + foam + drift == 0) continue;
                // where the water lands: the effect's lowest points (a splash: its middle)
                _low.Clear();
                foreach (var o in _order)
                {
                    if (o.Effect != s.Effect) continue;
                    if (o.Part == FallingWaterRules.Part.Splash) _low.Add(o.Box.center - new Vector3(0, o.Box.extents.y * .5f, 0));
                    else foreach (int i in o.Triangles) if (o.Positions[i].y <= f.Bottom + f.Height * .08f) _low.Add(o.Positions[i]);
                }
                if (_low.Count == 0) _low.Add(new Vector3(f.Centre.x, f.Bottom, f.Centre.y));
                float w = Mathf.Clamp(f.Width, s.Part == FallingWaterRules.Part.Sheet ? 40 : 20, 260);
                float height = s.Part == FallingWaterRules.Part.Splash ? 200 : f.Height;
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
                            _u1.Add(new Vector4(size, height, wind.x, wind.y));
                        }
                        _t.Add(first); _t.Add(first + 1); _t.Add(first + 2);
                        _t.Add(first); _t.Add(first + 2); _t.Add(first + 3);
                    }
                }
                Add(Mist, mist, w * .35f);
                Add(Drift, drift, w * .6f);
                Add(Foam, foam, s.Part == FallingWaterRules.Part.Splash ? 18 : w * .18f);
                Add(Spray, spray, 2.5f);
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

        /// <summary>Whether <paramref name="s"/> is its effect's first draw in <see cref="_order"/> (the effect's own parts go once).</summary>
        private bool FirstOfEffect(FallingWaterShapes.Shape s)
        {
            foreach (var o in _order)
                if (o.Effect == s.Effect) return ReferenceEquals(o, s);
            return false;
        }

        /// <summary>The light's direction for the shafts (down and across, world).</summary>
        internal static readonly Vector3 ShaftLight = new Vector3(.35f, -1, .2f).normalized;
        internal const int ShaftSegments = 4;

        private void BuildShafts(FallingWaterStyle style, Dictionary<string, Frame> frames)
        {
            _p.Clear(); _u0.Clear(); _u1.Clear(); _t.Clear();
            if (style == FallingWaterStyle.C)
                foreach (var s in _order)
                {
                    if (s.Part != FallingWaterRules.Part.Sheet || !FirstOfEffect(s)) continue;
                    var f = frames[s.Id];
                    var axis = new Vector3(f.Axis.x, 0, f.Axis.y);
                    var centre = new Vector3(f.Centre.x, f.Bottom + f.Height * .15f, f.Centre.y);
                    for (int b = 0; b < 3; b++)
                    {
                        float off = (b - 1) * .45f * f.Width;
                        var end = centre + axis * off;
                        var start = end - ShaftLight * f.Height * 1.25f;
                        float seed = Frac(f.Seed * 31.7f + b * .377f), width = Mathf.Max(f.Width * .22f, 14);
                        int first = _p.Count;
                        for (int i = 0; i <= ShaftSegments; i++)
                            for (int side = -1; side <= 1; side += 2)
                            {
                                _p.Add(start);
                                _u0.Add(new Vector4(side, i / (float)ShaftSegments, seed, width));
                                _u1.Add(new Vector4(end.x, end.y, end.z, 0));
                            }
                        for (int i = 0; i < ShaftSegments; i++)
                        {
                            int v = first + 2 * i;
                            _t.Add(v); _t.Add(v + 1); _t.Add(v + 3);
                            _t.Add(v); _t.Add(v + 3); _t.Add(v + 2);
                        }
                    }
                }
            var m = _shafts!;
            m.Clear();
            if (_t.Count == 0) return;
            m.SetVertices(_p); m.SetUVs(0, _u0); m.SetUVs(1, _u1);
            m.SetIndices(_t, MeshTopology.Triangles, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 40000f);
        }

        private void BuildWet(FallingWaterStyle style, Dictionary<string, Frame> frames)
        {
            _wetCount = 0;
            if (style != FallingWaterStyle.C) return;
            foreach (var s in _order)
            {
                if (s.Part != FallingWaterRules.Part.Sheet || _wetCount >= WetMax || !FirstOfEffect(s)) continue;
                var f = frames[s.Id];
                Vector2 a = f.Centre + f.Axis * f.AcrossMin, b = f.Centre + f.Axis * f.AcrossMax;
                _wetA[_wetCount] = new Vector4(a.x, a.y, b.x, b.y);
                _wetB[_wetCount] = new Vector4(f.Bottom, f.Top, Mathf.Max(f.Width * .6f, 60), 0);
                _wetCount++;
            }
            _material!.SetVectorArray(WetAId, _wetA);
            _material.SetVectorArray(WetBId, _wetB);
            _material.SetFloat(WetCountId, _wetCount);
        }

        // ---- drawing --------------------------------------------------------------------------------------------------

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_pass == null || Style == FallingWaterStyle.Classic || camera != StateView3D.ClassicCamera) return;
            if (SheetTriangles == 0 && Particles == 0) return;
            camera.GetUniversalAdditionalCameraData().scriptableRenderer.EnqueuePass(_pass);
        }

        private void DrawWet(RasterCommandBuffer cmd)
        {
            if (_wetCount > 0) cmd.DrawProcedural(Matrix4x4.identity, _material!, 4, MeshTopology.Triangles, 3, 1);
        }

        private void DrawFalls(RasterCommandBuffer cmd)
        {
            var style = _builtStyle;
            int sheetPass = style == FallingWaterStyle.A ? 0 : 1;
            for (int i = 0; i < _sheetParts.Count; i++) cmd.DrawMesh(_sheets!, Matrix4x4.identity, _material!, i, sheetPass, _blocks[i]);
            if (Particles > 0) cmd.DrawMesh(_particles!, Matrix4x4.identity, _material!, 0, 2);
            if (style == FallingWaterStyle.C && _shafts!.vertexCount > 0) cmd.DrawMesh(_shafts, Matrix4x4.identity, _material!, 0, 3);
        }

        /// <summary>
        /// Just after the game's Main effects (AfterRenderingTransparents; before its Dtt ones), as its falls drew after
        /// the room's sky and sea there (Besaid's sky is an effect: drawn before it, the falls were hidden by it), into
        /// the world's target:
        /// the wet rocks (style C, from the scene's depth), then a copy of the scene for the sheets' refraction
        /// (styles B and C), then the sheets, the particles and the light shafts, depth-tested against the scene.
        /// </summary>
        private sealed class Pass : ScriptableRenderPass
        {
            private static readonly int SourceId = Shader.PropertyToID("_FwSource"), DepthId = Shader.PropertyToID("_FwDepth");
            private readonly FallingWaterRuntime _owner;
            internal Pass(FallingWaterRuntime owner)
            {
                _owner = owner;
                renderPassEvent = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1);
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public FallingWaterRuntime Owner = null!; public TextureHandle Source, Depth; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer frame)
            {
                var resources = frame.Get<UniversalResourceData>();
                var target = resources.activeColorTexture;
                var depth = resources.activeDepthTexture;
                if (!target.IsValid() || !depth.IsValid()) return;
                var style = _owner._builtStyle;
                if (style == FallingWaterStyle.C && _owner._wetCount > 0)
                {
                    using var wet = graph.AddRasterRenderPass<Data>("FFXU falling water (wet rocks)", out var w);
                    w.Owner = _owner; w.Depth = depth;
                    wet.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                    wet.UseTexture(depth);
                    wet.AllowGlobalStateModification(true);
                    wet.AllowPassCulling(false);
                    wet.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                    {
                        ctx.cmd.SetGlobalTexture(DepthId, p.Depth);
                        p.Owner.DrawWet(ctx.cmd);
                    });
                }
                TextureHandle copy = TextureHandle.nullHandle;
                if (style != FallingWaterStyle.A)
                {
                    var desc = graph.GetTextureDesc(target);
                    desc.name = "FFXU falling water source"; desc.clearBuffer = false; desc.msaaSamples = MSAASamples.None;
                    copy = graph.CreateTexture(desc);
                    graph.AddBlitPass(target, copy, Vector2.one, Vector2.zero, passName: "FFXU falling water copy");
                }
                using var builder = graph.AddRasterRenderPass<Data>("FFXU falling water", out var pass);
                pass.Owner = _owner; pass.Source = copy;
                builder.SetRenderAttachment(target, 0, AccessFlags.ReadWrite);
                builder.SetRenderAttachmentDepth(depth, AccessFlags.Read);
                if (copy.IsValid()) builder.UseTexture(copy);
                builder.AllowGlobalStateModification(true);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) =>
                {
                    if (p.Source.IsValid()) ctx.cmd.SetGlobalTexture(SourceId, p.Source);
                    p.Owner.DrawFalls(ctx.cmd);
                });
            }
        }
    }
}
