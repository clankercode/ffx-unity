// FFXU (lane B463b, airship-map-design): a look on B463a's seam. LookSeam.For(design) gives an AirshipMapLook whose
// terrain, pins and routes are the look's own diorama (LookDiorama) built under the core's root on the core's layer:
// the terrain reads the island (the NavMap room's land, else the world's own heights), the pins ease with the core's
// label states on the look's own timings, and the route is the look's thread or inked line draped on its ground. The
// label styles and sky come from the design. What the seam cannot carry yet (the look's own label elements, its
// relief for occlusion and focus, render on change) is listed in the lane's REPORT and asked of the lead.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.AirshipMap;
using UnityEngine;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal static class LookSeam
    {
        /// <summary>The look on the core's seam. <paramref name="field"/> is the island when the caller has read it
        /// already (the self-test); null reads it at build. <paramref name="grid"/> is the cells a side read then.</summary>
        public static AirshipMapLook For(LookDesign design, LookField? field = null, int grid = 512)
        {
            var shared = new LookSeamShared(design, field, grid);
            return new AirshipMapLook
            {
                Id = "look-" + design.Id,
                Terrain = new LookSeamTerrain(shared),
                Pins = new LookSeamPins(shared),
                Routes = new LookSeamRoutes(shared),
                Idle = Style(design, design.Idle),
                Hover = Style(design, design.Hover),
                Active = Style(design, design.Active),
                Selected = Style(design, design.Selected),
                Locked = LockedStyle(design),
                // the core eases by rate; these match the look's timed eases (hover ~0.15 s, the camera's 0.6 s move)
                LabelEaseRate = 14f,
                CameraEaseRate = 5f,
                Sky = design.Clear,
            };
        }

        /// <summary>A label state as the core's plain label draws it: the state's text on its plate, or, for lettering
        /// with no plate (ink, the chart's idle names), on a soft patch of the look's halo so it reads over any ground.</summary>
        internal static AirshipLabelStyle Style(LookDesign d, LookLabelState s)
        {
            Color back = s.PlateAlpha > 0.01f
                ? LookColour.Alpha(s.Plate, s.PlateAlpha)
                : LookColour.Alpha(d.Halo, d.HaloAlpha * 0.75f);
            return new AirshipLabelStyle(d.TypeSize * s.Scale, s.Text, back, s.Alpha);
        }

        /// <summary>A place not yet found: the idle ink, smaller and fainter, on a lighter patch. The core fades both the
        /// patch and the whole label by Alpha, so the ink is kept full and the fade alone makes it quiet (a washed ink at
        /// 0.55 drew 1.6-1.9:1 and did not read).</summary>
        internal static AirshipLabelStyle LockedStyle(LookDesign d)
        {
            var idle = Style(d, d.Idle);
            var back = idle.BackColor;
            back.a *= 0.6f;
            return new AirshipLabelStyle(d.TypeSize * 0.82f, d.Idle.Text, back, 0.68f);
        }

        /// <summary>A style as the core's view draws it over <paramref name="ground"/>: the patch at BackColor.a × Alpha
        /// under an element at opacity Alpha. Gives the text colour and the colour behind it as the eye sees them.</summary>
        internal static void Seen(AirshipLabelStyle s, Color ground, out Color text, out Color behind)
        {
            float a = Mathf.Clamp01(s.Alpha);
            behind = LookColour.Over(s.BackColor, Mathf.Clamp01(s.BackColor.a) * a * a, ground);
            text = LookColour.Over(s.TextColor, a, behind);
        }

        /// <summary>The pin's eased targets for a core state, the same rule the look's own labels use: decorated from
        /// hover up, chosen when selected, greyed while not found.</summary>
        internal static void PinTargets(AirshipLabelState state, bool found, out float deco, out float sel, out float locked)
        {
            deco = state == AirshipLabelState.Idle ? 0f : 1f;
            sel = state == AirshipLabelState.Selected ? 1f : 0f;
            locked = found ? 0f : 1f;
        }

        /// <summary>The look's timing for a move into <paramref name="state"/>: hover quick, back to idle quicker,
        /// active a touch slower, selected deliberate (LookDesign's constants).</summary>
        internal static void Timing(AirshipLabelState state, out float seconds, out LookCurve curve)
        {
            switch (state)
            {
                case AirshipLabelState.Selected: seconds = LookDesign.SelectIn; curve = LookCurve.InOutCubic; break;
                case AirshipLabelState.Active: seconds = LookDesign.ActiveIn; curve = LookCurve.OutCubic; break;
                case AirshipLabelState.Hover: seconds = LookDesign.HoverIn; curve = LookCurve.OutCubic; break;
                default: seconds = LookDesign.HoverOut; curve = LookCurve.OutCubic; break;
            }
        }

        /// <summary>The world's own heights (its 64-cell grid, corner convention) on an <paramref name="n"/>-cell field
        /// grid (cell centres): the island when the NavMap room's land cannot be read.</summary>
        internal static float[] Upsample(AirshipMapWorld world, int n)
        {
            var h = new float[n * n];
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                h[j * n + i] = world.HeightAt((i + 0.5f) / n, (j + 0.5f) / n);
            return h;
        }

        /// <summary>Stage units between the ground samples a route reads (half a field cell at 512).</summary>
        internal const float RouteStep = 0.1f;

        /// <summary>
        /// The ground under a route, read every <see cref="RouteStep"/> along it and <paramref name="across"/> to each side
        /// (the line's own width), made into a ceiling that never dips under it: a running max over 9 samples, then a
        /// running mean of 5 of those maxima. Every maximum the mean at sample <c>i</c> takes holds samples
        /// <c>i-2..i+2</c>, so the ceiling is at or above the ground there, and a straight line between the ceiling at
        /// two samples two apart clears the sample between them (round 5: 48 samples over a 60-unit route cut through
        /// the chart's terraces, and the thread rode every step of the paper's cards).
        /// </summary>
        internal static float[] RouteCeiling(Vector2 from, Vector2 to, Func<Vector2, float> ground, float across)
        {
            float length = (to - from).magnitude * LookField.StageSize;
            int count = Math.Max(3, Mathf.CeilToInt(length / RouteStep) + 1);
            Vector2 dir = to - from;
            Vector2 side = dir.sqrMagnitude > 1e-12f
                ? new Vector2(-dir.y, dir.x).normalized * (across / LookField.StageSize) : Vector2.zero;
            var g = new float[count];
            for (int i = 0; i < count; i++)
            {
                Vector2 uv = Vector2.Lerp(from, to, i / (float)(count - 1));
                g[i] = Mathf.Max(ground(uv), Mathf.Max(ground(uv + side), ground(uv - side)));
            }
            var m = new float[count];
            for (int i = 0; i < count; i++)
            {
                float best = float.MinValue;
                for (int j = Math.Max(0, i - 4); j <= Math.Min(count - 1, i + 4); j++) best = Mathf.Max(best, g[j]);
                m[i] = best;
            }
            var e = new float[count];
            for (int i = 0; i < count; i++)
            {
                float sum = 0f;
                int n = 0;
                for (int j = Math.Max(0, i - 2); j <= Math.Min(count - 1, i + 2); j++) { sum += m[j]; n++; }
                e[i] = sum / n;
            }
            return e;
        }

        /// <summary>A route laid on the board: <paramref name="lift"/> over the ground's ceiling
        /// (<see cref="RouteCeiling"/>), a point every second sample.</summary>
        internal static Vector3[] DrapedRoute(Vector2 from, Vector2 to, Func<Vector2, float> ground, float lift, float across)
        {
            var e = RouteCeiling(from, to, ground, across);
            int last = e.Length - 1;
            int pts = (last + 1) / 2 + 1;
            var p = new Vector3[pts];
            for (int i = 0; i < pts; i++)
            {
                int s = i == pts - 1 ? last : i * 2;
                Vector2 uv = Vector2.Lerp(from, to, s / (float)last);
                p[i] = LookField.Stage(uv.x, uv.y, e[s] + lift);
            }
            return p;
        }

        /// <summary>
        /// A route flown over the board: one smooth arc from end to end (the chord plus <c>A sin(pi t)</c>), its rise
        /// <c>A</c> the least that keeps it <paramref name="lift"/> over the ground's ceiling through its middle 90%,
        /// held between <paramref name="minArc"/> and <paramref name="maxArc"/>. Where the arc still meets the ground
        /// (near an end, or past the cap) the route rides the ceiling instead, so it never passes through the land.
        /// A point every second sample.
        /// </summary>
        internal static Vector3[] ArchedRoute(Vector2 from, Vector2 to, Func<Vector2, float> ground, float lift, float across,
            float minArc, float maxArc)
        {
            var e = RouteCeiling(from, to, ground, across);
            int last = e.Length - 1;
            float y0 = e[0] + lift, y1 = e[last] + lift;
            float need = 0f;
            for (int i = 1; i < last; i++)
            {
                float t = i / (float)last;
                float s = Mathf.Sin(t * Mathf.PI);
                if (s < 0.156f) continue; // the outer 5% at each end: a rise forced there would be unbounded
                need = Mathf.Max(need, (e[i] + lift - Mathf.Lerp(y0, y1, t)) / s);
            }
            float a = Mathf.Clamp(need + 0.05f, minArc, Mathf.Max(minArc, maxArc));
            int pts = (last + 1) / 2 + 1;
            var p = new Vector3[pts];
            for (int i = 0; i < pts; i++)
            {
                int s = i == pts - 1 ? last : i * 2;
                float t = s / (float)last;
                Vector2 uv = Vector2.Lerp(from, to, t);
                float y = Mathf.Max(Mathf.Lerp(y0, y1, t) + a * Mathf.Sin(t * Mathf.PI), e[s] + lift);
                p[i] = LookField.Stage(uv.x, uv.y, y);
            }
            return p;
        }
    }

    /// <summary>What the look's three seam parts share: its design, the island, the diorama the terrain builds.</summary>
    internal sealed class LookSeamShared
    {
        public readonly LookDesign Design;
        public readonly int Grid;
        public LookField? Field;
        public LookDiorama? Diorama;
        public AirshipMapWorld? World;
        public string FieldSource = "";
        public float BuildMs;

        private LookTween[] _deco = new LookTween[0], _sel = new LookTween[0], _locked = new LookTween[0];
        private bool _posed, _easing;
        private int _screenH;

        public LookSeamShared(LookDesign design, LookField? field, int grid)
        {
            Design = design;
            Field = field;
            Grid = Mathf.Clamp(grid, 64, 1024);
        }

        public void InitPins(int count, AirshipMapWorld world)
        {
            _deco = new LookTween[count];
            _sel = new LookTween[count];
            _locked = new LookTween[count];
            for (int i = 0; i < count; i++)
            {
                bool found = i < world.Places.Length && world.Places[i].Found;
                LookSeam.PinTargets(AirshipLabelState.Idle, found, out float deco, out float sel, out float locked);
                _deco[i].Snap(deco);
                _sel[i].Snap(sel);
                _locked[i].Snap(locked);
            }
            _posed = false;
        }

        public void SetPin(int i, AirshipLabelState state, bool found, float now)
        {
            if ((uint)i >= (uint)_deco.Length) return;
            LookSeam.PinTargets(state, found, out float deco, out float sel, out float locked);
            LookSeam.Timing(state, out float t, out LookCurve curve);
            _deco[i].To(deco, now, t, curve);
            // the chosen pin settles with a little weight, as the look's own labels do
            _sel[i].To(sel, now, sel > 0f ? t : t * 0.8f, sel > 0f ? LookCurve.OutBack : LookCurve.OutCubic);
            _locked[i].To(locked, now, t, curve);
            _easing = true;
        }

        /// <summary>Each frame before the core lays out its labels: poses the pins while they ease (and once after),
        /// and tells the look shaders the screen's height when it changes.</summary>
        public void Tick(float now)
        {
            if (Screen.height != _screenH)
            {
                _screenH = Screen.height;
                LookDiorama.SetPixelScale(_screenH);
            }
            var d = Diorama;
            if (d == null || !d.HasPins) return;
            if (_posed && !_easing) return;
            bool still = false;
            int n = Math.Min(d.PinCount, _deco.Length);
            for (int i = 0; i < n; i++)
            {
                var look = new LookLabelLook { Deco = _deco[i].Value(now), Sel = _sel[i].Value(now) };
                d.PosePin(i, look, _locked[i].Value(now));
                still |= !_deco[i].Settled(now) || !_sel[i].Settled(now) || !_locked[i].Settled(now);
            }
            d.CastPinShadows();
            _posed = true;
            _easing = still;
        }

        public void Release()
        {
            Diorama?.Dispose();
            Diorama = null;
        }
    }

    /// <summary>Runs the look's per-frame work just before the core's view (order 1120) lays out its labels, and frees
    /// the diorama's meshes, materials and textures when the core destroys its root.</summary>
    [DefaultExecutionOrder(1110)]
    internal sealed class LookSeamTicker : MonoBehaviour
    {
        internal LookSeamShared? Shared;

        private void LateUpdate() => Shared?.Tick(Time.unscaledTime);

        private void OnDestroy() => Shared?.Release();
    }

    internal sealed class LookSeamTerrain : IAirshipMapTerrain
    {
        private readonly LookSeamShared _s;

        public LookSeamTerrain(LookSeamShared shared) => _s = shared;

        public void Build(AirshipMapWorld world, Transform parent, int layer)
        {
            float t0 = Time.realtimeSinceStartup;
            _s.World = world;
            var field = _s.Field;
            if (field != null) _s.FieldSource = "given";
            else
            {
                // the NavMap room's land at the look's grid; else the world's own heights (the game's, or the fallback)
                field = LookField.FromLive(_s.Grid, out string detail);
                if (field != null) _s.FieldSource = "live " + _s.Grid;
                else
                {
                    int n = Math.Min(_s.Grid, 256);
                    field = world.Heights.Length >= world.GridN * world.GridN && world.GridN >= 2
                        ? LookField.FromHeights(LookSeam.Upsample(world, n), n, world.SeaLevel, world.FromGame)
                        : LookField.Synthetic(n);
                    _s.FieldSource = "world " + world.GridN + " (" + detail + ")";
                }
                _s.Field = field;
            }
            var places = new List<LookPlace>(world.Places.Length);
            foreach (var p in world.Places) places.Add(new LookPlace { Id = p.Id, Name = p.Name, Uv = p.Uv });
            _s.Release();
            _s.Diorama = new LookDiorama(_s.Design, field, places, parent, layer);
            var ticker = new GameObject("FFXU airship look seam") { layer = layer, hideFlags = HideFlags.DontSave };
            ticker.transform.SetParent(parent, false);
            ticker.AddComponent<LookSeamTicker>().Shared = _s;
            _s.BuildMs = (Time.realtimeSinceStartup - t0) * 1000f;
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "ffx airship look: {0} on the map's seam, island from {1}, {2} places, {3} pins, built in {4:F0} ms",
                _s.Design.Id, _s.FieldSource, world.Places.Length, _s.Diorama.PinCount, _s.BuildMs));
        }
    }

    internal sealed class LookSeamPins : IAirshipMapPins
    {
        private readonly LookSeamShared _s;

        public LookSeamPins(LookSeamShared shared) => _s = shared;

        public void Build(AirshipMapWorld world, Transform parent, int layer)
        {
            // the pins are the diorama's own (built with the terrain); here they take each place's found state
            int count = _s.Diorama?.PinCount ?? 0;
            _s.InitPins(count, world);
            if (count < world.Places.Length && _s.Diorama != null && _s.Diorama.HasPins)
                Debug.LogWarning("ffx airship look: " + world.Places.Length + " places but " + count + " pins (LookDiorama.MaxPins)");
        }

        public void SetState(int placeIndex, AirshipLabelState state, bool found)
            => _s.SetPin(placeIndex, state, found, Time.unscaledTime);

        public Vector3 Anchor(int placeIndex) => _s.Diorama?.AnchorWorld(placeIndex) ?? Vector3.zero;
    }

    /// <summary>The route to the active place: the paper look's red thread lifted in an arc over the cards, the drawn
    /// looks' dashed line in their accent laid on the sheet. One mesh, rebuilt only when the route changes.</summary>
    internal sealed class LookSeamRoutes : IAirshipMapRoutes
    {
        private const int Sides = 6;
        private readonly LookSeamShared _s;
        private Mesh? _mesh;
        private GameObject? _go;
        private Vector2 _from = new Vector2(float.NaN, float.NaN), _to;

        public LookSeamRoutes(LookSeamShared shared) => _s = shared;

        private bool Paper => _s.Design.Terrain == LookTerrain.Cards;

        public void Build(AirshipMapWorld world, Transform parent, int layer)
        {
            var d = _s.Diorama;
            if (d == null) return;
            var mat = d.Make("AirshipLookSolid");
            mat.SetVector("_Colour", LookDiorama.Lin(_s.Design.Accent));
            mat.SetFloat("_Gloss", Paper ? 0.25f : 0f);
            mat.SetFloat("_Layers", 0f);
            _mesh = new Mesh { name = "FFXU airship look route", hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
            _go = d.Add("route", _mesh, mat);
            _go.SetActive(false);
        }

        public void SetRoute(Vector2 fromUv, Vector2 toUv)
        {
            var d = _s.Diorama;
            if (_mesh == null || _go == null || d == null) return;
            if (fromUv == _from && toUv == _to) return;
            _from = fromUv;
            _to = toUv;
            float length = (toUv - fromUv).magnitude * LookField.StageSize;
            if (length < 1f) { _go.SetActive(false); return; }
            // paper: a thread pulled taut-ish between two points of the board, one clean arc over the cards (a longer
            // run rises a little more); the drawn looks: a dashed line laid on the sheet's relief
            float radius = Paper ? 0.09f : 0.11f;
            var path = Paper
                ? LookSeam.ArchedRoute(fromUv, toUv, d.GroundAt, 0.35f, radius * 2f, Mathf.Clamp(length * 0.04f, 0.8f, 2.4f), 7f)
                : LookSeam.DrapedRoute(fromUv, toUv, d.GroundAt, 0.06f + radius, radius * 2f);
            Tube(_mesh, path, radius, Paper ? 0f : 1.4f, Paper ? 0f : 0.9f);
            _go.SetActive(true);
        }

        /// <summary>A six-sided tube along <paramref name="path"/>; with <paramref name="dash"/> &gt; 0 only the dashes
        /// (each segment kept while the distance along the path is inside a dash).</summary>
        internal static void Tube(Mesh mesh, Vector3[] path, float radius, float dash, float gap)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            float along = 0f;
            for (int i = 0; i + 1 < path.Length; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                float seg = (b - a).magnitude;
                float mid = along + seg * 0.5f;
                along += seg;
                if (dash > 0f && mid % (dash + gap) > dash) continue;
                Vector3 t = seg > 1e-5f ? (b - a) / seg : Vector3.forward;
                Vector3 side = Vector3.Cross(Vector3.up, t);
                if (side.sqrMagnitude < 1e-6f) side = Vector3.right;
                side.Normalize();
                Vector3 up = Vector3.Cross(t, side);
                int start = verts.Count;
                for (int r = 0; r < 2; r++)
                {
                    Vector3 c = r == 0 ? a : b;
                    for (int k = 0; k <= Sides; k++)
                    {
                        float ang = k * Mathf.PI * 2f / Sides;
                        Vector3 n = side * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                        verts.Add(c + n * radius);
                        norms.Add(n);
                        uvs.Add(new Vector2(k / (float)Sides, r));
                    }
                }
                for (int k = 0; k < Sides; k++)
                {
                    int v0 = start + k, v1 = start + k + 1, w0 = start + Sides + 1 + k, w1 = w0 + 1;
                    tris.Add(v0); tris.Add(w0); tris.Add(v1);
                    tris.Add(v1); tris.Add(w0); tris.Add(w1);
                }
            }
            mesh.Clear();
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0, true);
            LookBake.FaceOut(mesh);
        }
    }
}
