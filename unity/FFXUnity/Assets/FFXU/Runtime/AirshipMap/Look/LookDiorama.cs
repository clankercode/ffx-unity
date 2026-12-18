// FFXU (lane B463b, airship-map-design): one look's diorama, built from the LookField under any parent on any layer: the
// paper look's cut cards, walls, sea card, greyboard edge, pins and linen table; the drawn looks' one relief sheet on its
// table. The prototype stage builds it on its own layer (26); the airship map's seam builds it under the core's root on
// the core's layer. It owns every mesh, material and texture it makes, and the look shaders' shared globals.
#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.AirshipMapLooks
{
    internal sealed class LookDiorama : IDisposable
    {
        /// <summary>The board's margin around the land grid (stage units) and the paper board's thickness.</summary>
        public const float Margin = 3f, BoardDepth = 1.6f;
        public const float PinHeight = 3.1f, PinHead = 0.5f;
        /// <summary>Pins whose shadows the look shaders draw: their <c>_AirshipPinFoot/_AirshipPinHead[12]</c> arrays (the
        /// world has 9 places; stage 1's 8 slots left the ninth pin without a shadow).</summary>
        public const int MaxPins = 12;

        public readonly LookDesign Design;
        public readonly LookField Field;
        /// <summary>The places with their ground and label anchor on this diorama (the list given, filled in).</summary>
        public readonly LookPlace[] Places;
        public readonly GameObject Root;
        private readonly int _layer;
        private readonly float[] _ground;
        private Texture2D? _fieldTex;
        private readonly List<UnityEngine.Object> _owned = new List<UnityEngine.Object>();
        private readonly List<Material> _pinHeads = new List<Material>();
        private readonly List<Transform> _pins = new List<Transform>();
        private readonly Vector4[] _pinFoot = new Vector4[MaxPins], _pinHead = new Vector4[MaxPins];
        private readonly Vector4[] _cardInfo = new Vector4[16], _cardColour = new Vector4[16];
        private bool _disposed;

        /// <summary>The paper look's pins: they ease with the labels (<see cref="PosePins"/>).</summary>
        public bool HasPins => _pins.Count > 0;
        public int PinCount => _pins.Count;

        /// <summary>The top of the diorama's ground (card, sheet) at a board point, in the root's space.</summary>
        public float GroundAt(Vector2 uv) => Sample(_ground, Field.N, uv);

        /// <summary>Place <paramref name="i"/>'s label anchor in world space: its pin's head, else its spot on the ground.</summary>
        public Vector3 AnchorWorld(int i)
        {
            if ((uint)i >= (uint)Places.Length) return Root.transform.position;
            return i < _pins.Count ? Places[i].Anchor : Root.transform.TransformPoint(Places[i].Ground);
        }

        /// <summary>Pin <paramref name="i"/>'s needle point at <paramref name="along"/> of its height (world space), or null.</summary>
        public Vector3? PinPoint(int i, float along)
            => (uint)i < (uint)_pins.Count ? _pins[i].TransformPoint(new Vector3(0f, PinHeight * along, 0f)) : (Vector3?)null;

        public LookDiorama(LookDesign design, LookField field, IList<LookPlace> places, Transform parent, int layer)
        {
            Design = design;
            Field = field;
            _layer = layer;
            Root = new GameObject("FFXU airship look " + design.Id) { layer = layer, hideFlags = HideFlags.DontSave };
            Root.transform.SetParent(parent, false);
            _ground = design.Terrain == LookTerrain.Cards ? BuildCards(design, field) : BuildSheet(design, field);
            Places = new LookPlace[places.Count];
            for (int i = 0; i < places.Count; i++)
            {
                var p = places[i];
                float y = Sample(_ground, field.N, p.Uv);
                p.Ground = LookField.Stage(p.Uv.x, p.Uv.y, y);
                p.Anchor = p.Ground;
                p.State = 0;
                Places[i] = p;
            }
            SetShared(design);
            if (design.Labels == LookLabelKind.Flag) BuildPins(design);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (Root != null) UnityEngine.Object.Destroy(Root);
            foreach (var o in _owned)
                if (o != null) UnityEngine.Object.Destroy(o);
            _owned.Clear();
            _pinHeads.Clear();
            _pins.Clear();
            Array.Clear(_cardInfo, 0, _cardInfo.Length);
            Array.Clear(_cardColour, 0, _cardColour.Length);
            Shader.SetGlobalFloat(IdPinCount, 0f);
            _fieldTex = null;
        }

        /// <summary>The look shaders draw their lines in 1080p pixels: tell them the screen's height.</summary>
        public static void SetPixelScale(float screenHeight) => Shader.SetGlobalFloat(IdPxScale, screenHeight / 1080f);

        // ---- building ----

        private static readonly int IdFieldTexel = Shader.PropertyToID("_AirshipFieldTexel"),
            IdSunDir = Shader.PropertyToID("_AirshipSunDir"), IdKey = Shader.PropertyToID("_AirshipKeyColour"),
            IdFill = Shader.PropertyToID("_AirshipFillColour"), IdStageSize = Shader.PropertyToID("_AirshipStageSize"),
            IdPxScale = Shader.PropertyToID("_AirshipPxScale"), IdCardInfo = Shader.PropertyToID("_AirshipCardInfo"),
            IdCardColour = Shader.PropertyToID("_AirshipCardColour"), IdSignedGain = Shader.PropertyToID("_AirshipSignedGain"),
            IdPinFoot = Shader.PropertyToID("_AirshipPinFoot"), IdPinHead = Shader.PropertyToID("_AirshipPinHead"),
            IdPinCount = Shader.PropertyToID("_AirshipPinCount"), IdPinShadow = Shader.PropertyToID("_AirshipPinShadow"),
            IdColour = Shader.PropertyToID("_Colour");

        /// <summary>A colour for a look shader: linear rgb as a vector. Material.SetColor converts sRGB to linear itself in
        /// this project's linear colour space, so a <c>.linear</c> colour through it was converted twice (round 1: the pins
        /// drew near black and the sea and board edge too dark).</summary>
        internal static Vector4 Lin(Color c) => (Vector4)c.linear;

        /// <summary>The look's shared shader state: globals only the look shaders read (per-material values stay in each
        /// shader's UnityPerMaterial block, which the SRP Batcher keeps per material). Arrays are set at full length once,
        /// as a global array keeps the length it is first given.</summary>
        private void SetShared(LookDesign d)
        {
            Shader.SetGlobalVector(IdFieldTexel, new Vector4(1f / Field.N, 1f / Field.N, Field.N, Field.N));
            var sun = SunDirection(d);
            Shader.SetGlobalVector(IdSunDir, new Vector4(sun.x, sun.y, sun.z, 0f));
            Shader.SetGlobalVector(IdKey, (Vector4)KeyLight(d));
            Shader.SetGlobalVector(IdFill, (Vector4)FillLight(d));
            Shader.SetGlobalFloat(IdStageSize, LookField.StageSize);
            SetPixelScale(Screen.height);
            Shader.SetGlobalVectorArray(IdCardInfo, _cardInfo);
            Shader.SetGlobalVectorArray(IdCardColour, _cardColour);
            Shader.SetGlobalFloat(IdSignedGain, LookTerraces.SignedGain);
            Shader.SetGlobalFloat(IdPinCount, 0f);
            Shader.SetGlobalVector(IdPinShadow, new Vector4(0.075f, PinHead, 0.62f, 0f));
            Shader.SetGlobalVectorArray(IdPinFoot, _pinFoot);
            Shader.SetGlobalVectorArray(IdPinHead, _pinHead);
        }

        internal Material Make(string shader)
        {
            var s = Resources.Load<Shader>(shader);
            if (s == null) throw new InvalidOperationException("look shader " + shader + " is missing");
            var m = new Material(s) { hideFlags = HideFlags.HideAndDontSave, name = "FFXU airship look " + shader };
            _owned.Add(m);
            if (_fieldTex != null) m.SetTexture("_Field", _fieldTex);
            return m;
        }

        internal GameObject Add(string name, Mesh mesh, Material material)
        {
            _owned.Add(mesh);
            return Piece(name, mesh, material);
        }

        /// <summary>A renderer for a mesh the diorama already owns (several pieces may share it).</summary>
        private GameObject Piece(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { layer = _layer, hideFlags = HideFlags.DontSave };
            go.transform.SetParent(Root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go;
        }

        /// <summary>Toward the sun, by compass bearing (0 north, 90 east) and elevation. The paper look's warm low sun from
        /// the west-south-west lights the walls that face the camera a little and throws the cards' shadows right and
        /// away; the drawn looks keep the cartographer's light from the north-west.</summary>
        internal static Vector3 SunDirection(LookDesign d)
        {
            float bearing = d.Terrain == LookTerrain.Cards ? 250f : d.SheetStyle == 1 ? 300f : 315f;
            float el = d.Terrain == LookTerrain.Cards ? 36f : d.SheetStyle == 1 ? 32f : 48f;
            float b = bearing * Mathf.Deg2Rad, e = el * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(b) * Mathf.Cos(e), Mathf.Sin(e), Mathf.Cos(b) * Mathf.Cos(e)).normalized;
        }

        internal static Color KeyLight(LookDesign d) => d.Terrain == LookTerrain.Cards
            ? LookColour.Hex("#FFF0DA").linear * 0.62f
            : d.SheetStyle == 1 ? LookColour.Hex("#E4ECF0").linear * 0.95f : LookColour.Hex("#FFF4E2").linear * 0.32f;

        internal static Color FillLight(LookDesign d) => d.Terrain == LookTerrain.Cards
            ? LookColour.Hex("#E6EAF2").linear * 0.66f
            : d.SheetStyle == 1 ? LookColour.Hex("#9FB6CC").linear * 0.42f : LookColour.Hex("#FFF8EE").linear * 0.78f;

        /// <summary>The paper look: a shoal card, the coast card, seven height bands, a sea card and the board.</summary>
        private float[] BuildCards(LookDesign d, LookField f)
        {
            var stack = LookTerraces.Make(f, 7, 2.2f, 0.28f, 0.72f, 0.52f);
            var heights = stack.Heights(f);
            var toSun = SunDirection(d);
            var sun = LookBake.Sun(f, heights, toSun, 18f);
            var contact = LookBake.Contact(f, heights, 1.3f, 0.45f, 0.55f);
            _fieldTex = f.ToTexture(sun, contact);
            _owned.Add(_fieldTex);

            var deep = Color.Lerp(d.Sea, d.Accent2, 0.55f);
            var sea = Make("AirshipLookFlat");
            sea.SetFloat("_Mode", 0f);
            sea.SetVector("_Colour", Lin(d.Sea));
            sea.SetVector("_Colour2", Lin(deep));
            Add("sea card", LookBake.Sheet(0f, Margin), sea);

            for (int k = 0; k < stack.Count && k < 16; k++)
            {
                _cardInfo[k] = new Vector4(stack.HeightAt[k], stack.SignedAt[k], stack.Top[k], k * 0.37f + 0.11f);
                Color c = k == 0 ? d.Shoal : d.CardRamp[Mathf.Min(k - 1, d.CardRamp.Length - 1)];
                _cardColour[k] = Lin(c);
            }
            var tops = Make("AirshipLookCards");
            Add("card tops", LookBake.Tops(f, stack, 32), tops);
            var walls = Make("AirshipLookWalls");
            walls.SetFloat("_EdgeTone", 0.8f);
            Add("card walls", LookBake.Walls(f, stack, 0f), walls);

            var edge = Make("AirshipLookSolid");
            edge.SetVector("_Colour", Lin(LookColour.Hex("#A39780")));
            edge.SetFloat("_Gloss", 0f);
            edge.SetFloat("_Layers", 3f);
            Add("board edge", LookBake.Rim(-BoardDepth, 0f, Margin), edge);

            var table = Make("AirshipLookFlat");
            table.SetFloat("_Mode", 1f);
            table.SetFloat("_Grain", 0f);
            table.SetVector("_Colour", Lin(d.Clear));
            table.SetVector("_Colour2", Lin(d.Clear));
            float half = LookField.StageSize * 0.5f + Margin;
            Vector3 drop = -new Vector3(toSun.x, 0f, toSun.z).normalized * 1.6f;
            table.SetVector("_ShadowRect", new Vector4(0f, 0f, half, half));
            table.SetVector("_ShadowParams", new Vector4(5f, 0.34f, drop.x, drop.z));
            Add("table", LookBake.Sheet(-BoardDepth, 600f), table);
            return heights;
        }

        /// <summary>The drawn looks: one relief sheet over the board, on a table.</summary>
        private float[] BuildSheet(LookDesign d, LookField f)
        {
            var heights = new float[f.N * f.N];
            for (int i = 0; i < heights.Length; i++)
                heights[i] = Mathf.Max(f.Height[i], 0f) * d.Relief * Mathf.Clamp01(-f.Signed[i] * 0.6f + 0.5f);
            var toSun = SunDirection(d);
            var sun = LookBake.Sun(f, heights, toSun, 10f);
            var contact = LookBake.Contact(f, heights, 2f, 0.7f, 0.35f);
            _fieldTex = f.ToTexture(sun, contact);
            _owned.Add(_fieldTex);

            const float sheetY = 0.12f;
            var sheet = Make("AirshipLookSheet");
            sheet.SetFloat("_Style", d.SheetStyle);
            sheet.SetFloat("_Relief", d.Relief);
            sheet.SetVector("_Paper", Lin(d.Paper));
            sheet.SetVector("_Sea", Lin(d.Sea));
            sheet.SetVector("_Shoal", Lin(d.Shoal));
            sheet.SetVector("_Land", Lin(d.Land));
            sheet.SetVector("_Peak", Lin(d.Peak));
            sheet.SetVector("_Ink", Lin(d.Ink));
            sheet.SetVector("_Line", Lin(d.Line));
            sheet.SetVector("_Accent", Lin(d.Accent));
            var go = Add("relief sheet", LookBake.Grid(256), sheet);
            go.transform.localPosition = new Vector3(0f, sheetY, 0f);

            float half = LookField.StageSize * 0.5f;
            Vector3 drop = -new Vector3(toSun.x, 0f, toSun.z).normalized * (d.SheetStyle == 1 ? 0.6f : 0.9f);
            var table = Make("AirshipLookFlat");
            table.SetFloat("_Mode", 1f);
            table.SetFloat("_Grain", 1f);
            table.SetVector("_Colour", Lin(d.Clear));
            table.SetVector("_Colour2", Lin((d.SheetStyle == 1 ? LookColour.Hex("#0C1520") : LookColour.Hex("#3B2B1E"))));
            table.SetVector("_ShadowRect", new Vector4(0f, 0f, half, half));
            table.SetVector("_ShadowParams", new Vector4(d.SheetStyle == 1 ? 2.5f : 3.5f, d.SheetStyle == 1 ? 0.6f : 0.5f, drop.x, drop.z));
            Add("table", LookBake.Sheet(0f, 600f), table);

            if (d.SheetStyle == 1)
            {
                // the chart table's bezel: a dark steel frame a little proud of the glass
                var bezel = Make("AirshipLookSolid");
                bezel.SetVector("_Colour", Lin(d.Accent2));
                bezel.SetFloat("_Gloss", 0.35f);
                bezel.SetFloat("_Layers", 0f);
                Add("bezel", LookBake.Rim(0f, sheetY + 0.5f, 1.2f), bezel);
                var lip = Make("AirshipLookSolid");
                lip.SetVector("_Colour", Lin(d.Accent2) * 0.8f);
                lip.SetFloat("_Gloss", 0.2f);
                lip.SetFloat("_Layers", 0f);
                Add("bezel top", LookBake.Frame(sheetY + 0.5f, 0f, 1.2f), lip);
            }
            for (int i = 0; i < heights.Length; i++) heights[i] += sheetY;
            return heights;
        }

        private static float Sample(float[] grid, int n, Vector2 uv) => LookField.SampleGrid(grid, n, uv.x * n - 0.5f, uv.y * n - 0.5f);

        // ---- pins (the paper look) ----

        private void BuildPins(LookDesign d)
        {
            var needleMesh = LookBake.Cylinder(0.075f, PinHeight, 12);
            var headMesh = LookBake.Sphere(PinHead, 20, 12);
            _owned.Add(needleMesh); _owned.Add(headMesh);
            var needle = Make("AirshipLookSolid");
            needle.SetVector("_Colour", Lin(LookColour.Hex("#8E9296")));
            needle.SetFloat("_Gloss", 0.6f);
            needle.SetFloat("_Layers", 0f);
            int count = Mathf.Min(Places.Length, _pinFoot.Length);
            for (int i = 0; i < count; i++)
            {
                var pin = new GameObject("pin " + Places[i].Id) { layer = _layer, hideFlags = HideFlags.DontSave };
                pin.transform.SetParent(Root.transform, false);
                pin.transform.localPosition = Places[i].Ground;
                // a hand-set pin leans a little, each its own way
                pin.transform.localRotation = Quaternion.Euler(4f * Mathf.Sin(i * 2.1f), 0f, 5f * Mathf.Cos(i * 1.7f));
                var n = Piece("needle", needleMesh, needle);
                n.transform.SetParent(pin.transform, false);
                var head = Make("AirshipLookSolid");
                head.SetVector("_Colour", Lin(d.Accent2));
                head.SetFloat("_Gloss", 0.9f);
                head.SetFloat("_Layers", 0f);
                _pinHeads.Add(head);
                var h = Piece("head", headMesh, head);
                h.transform.SetParent(pin.transform, false);
                h.transform.localPosition = new Vector3(0f, PinHeight, 0f);
                _pins.Add(pin.transform);
                Places[i].Anchor = pin.transform.TransformPoint(new Vector3(0f, PinHeight - PinHead * 1.6f, 0f));
            }
            Shader.SetGlobalFloat(IdPinCount, count);
        }

        /// <summary>Poses every pin from its label's eased look and casts the pins' shadows on the cards.</summary>
        public void PosePins(LookLabels labels, float now)
        {
            for (int i = 0; i < _pins.Count && i < Places.Length; i++) PosePin(i, labels.Current(i, now));
            CastPinShadows();
        }

        /// <summary>Hands the pins' feet and heads to the card shader's pin shadows (after any <see cref="PosePin"/>).</summary>
        public void CastPinShadows()
        {
            for (int i = 0; i < _pins.Count; i++)
            {
                var p = _pins[i];
                Vector3 foot = p.position, head = p.TransformPoint(new Vector3(0f, PinHeight, 0f));
                _pinFoot[i] = new Vector4(foot.x, foot.y, foot.z, 0f);
                _pinHead[i] = new Vector4(head.x, head.y, head.z, 0f);
            }
            Shader.SetGlobalVectorArray(IdPinFoot, _pinFoot);
            Shader.SetGlobalVectorArray(IdPinHead, _pinHead);
        }

        /// <summary>Poses one pin from an eased look: its head swells a touch and takes the state's colour. A place not yet
        /// found (<paramref name="locked"/> 1) keeps a smaller head the board's own grey: set, but nothing to pick.</summary>
        public void PosePin(int i, LookLabelLook look, float locked = 0f)
        {
            if ((uint)i >= (uint)_pins.Count) return;
            var pin = _pins[i];
            // the pin stays set in the board; its head swells a touch and takes the state's colour
            var head = pin.GetChild(1);
            locked = Mathf.Clamp01(locked);
            float swell = (1f + 0.10f * Mathf.Clamp01(look.Deco) + 0.08f * look.Sel) * (1f - 0.22f * locked);
            head.localScale = new Vector3(swell, swell, swell);
            var c = Color.Lerp(Design.Accent2, Color.Lerp(Design.Accent2, Design.Paper, 0.3f), Mathf.Clamp01(look.Deco) * (1f - Mathf.Clamp01(look.Sel)));
            c = Color.Lerp(c, Design.Accent, Mathf.Clamp01(look.Sel));
            c = Color.Lerp(c, Color.Lerp(Design.Clear, Design.Ink, 0.25f), locked);
            _pinHeads[i].SetVector(IdColour, Lin(c));
            Places[i].Anchor = pin.TransformPoint(new Vector3(0f, PinHeight - PinHead * 1.6f, 0f));
        }
    }
}
