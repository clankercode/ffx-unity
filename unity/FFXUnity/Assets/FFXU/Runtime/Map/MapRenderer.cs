#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace FFXU.Runtime.RoomMap
{
    /// <summary>One frame of the map's picture: the camera, the picture's size in pixels and its frame.</summary>
    internal struct MapFrame
    {
        public MapPose Pose;
        /// <summary>The picture, in pixels (even numbers).</summary>
        public int Width, Height;
        /// <summary>The room's picture behind it: its size, and how much wider than the frame it looks.</summary>
        public int BaseWidth, BaseHeight;
        public float Overscan;
        /// <summary>The room's size, for the far plane.</summary>
        public float Extent;
        /// <summary>The frame: corner radius and ring width in pixels, ring and vignette strength.</summary>
        public float Corner, Ring, RingStrength, Vignette;
    }

    /// <summary>
    /// Draws the map: the room's real geometry restyled into a picture of its own (never the game's camera or
    /// targets), the walkable floor over it, then each frame the picture carried into the current view, the
    /// markers and the frame. Everything goes through command buffers, with nothing allocated per frame.
    /// </summary>
    internal sealed class MapRenderer : IDisposable
    {
        private static readonly int FieldTex = Shader.PropertyToID("_MapFieldTex"), FieldRect = Shader.PropertyToID("_MapFieldRect"),
            Fade = Shader.PropertyToID("_MapFade"), Params = Shader.PropertyToID("_MapParams"), Viewport = Shader.PropertyToID("_MapViewport"),
            Eye = Shader.PropertyToID("_MapEye"), Dark = Shader.PropertyToID("_MapDark"), Light = Shader.PropertyToID("_MapLight"),
            Back = Shader.PropertyToID("_MapBack"), Water = Shader.PropertyToID("_MapWater"), SceneTex = Shader.PropertyToID("_MapSceneTex"),
            AuxTex = Shader.PropertyToID("_MapAuxTex"), BaseTex = Shader.PropertyToID("_MapBaseTex"), Homography = Shader.PropertyToID("_MapHomography"),
            BaseUv = Shader.PropertyToID("_MapBaseUv"), Shape = Shader.PropertyToID("_MapShape"), Ink = Shader.PropertyToID("_MapInk"),
            InkColour = Shader.PropertyToID("_MapInkColour"), RingColour = Shader.PropertyToID("_MapRingColour");

        // the look (sRGB values; the shaders convert): the game UI's sea-glass palette
        internal static readonly Color BackColour = new(.030f, .078f, .102f), DarkColour = new(.060f, .150f, .180f),
            LightColour = new(.520f, .680f, .670f, .40f), WaterColour = new(.060f, .225f, .315f);
        private static readonly Color InkTone = new(.008f, .040f, .058f, .80f), RingTone = new(.520f, .785f, .730f, .95f);

        private readonly struct RoomPart
        {
            public readonly Renderer Renderer;
            public readonly Material?[] Materials;
            public RoomPart(Renderer renderer, Material?[] materials) { Renderer = renderer; Materials = materials; }
        }

        private readonly CommandBuffer _cmd = new() { name = "FFXU map" };
        private readonly Shader? _surfaceShader;
        private readonly Material _composite, _markers, _floor, _rim, _gate, _slabTop, _slabSide;
        private readonly Mesh _quad;
        private readonly List<RoomPart> _room = new();
        private readonly Dictionary<Material, Material?> _surfaces = new();
        private readonly RenderTargetIdentifier[] _targets = new RenderTargetIdentifier[2];
        private RenderTexture? _scene, _aux, _base, _final;
        private Mesh? _floorMesh, _rimMesh, _gateMesh, _skirtMesh;
        private Texture2D? _field;
        private Vector4 _fieldRect, _fade = new(1e6f, 1e6f, 2e6f, 1e6f);
        private bool _hasField, _slab;
        private Matrix4x4 _baseViewProjection;
        private float _basePlane;
        private int _baseWidth, _baseHeight;
        public readonly MarkerMesh Markers = new();
        public RenderTexture? Picture => _final;
        public bool HasBase { get; private set; }
        /// <summary>Whether the frame's picture holds a drawn frame (false after its target was made anew).</summary>
        public bool HasPicture { get; private set; }
        public int RoomParts => _room.Count;
        /// <summary>The bounds of the room's geometry that the map draws (null without any).</summary>
        public Bounds? RoomShell { get; private set; }
        public int FloorTriangles { get; private set; }
        /// <summary>Whether the shaders loaded (a build without them draws nothing rather than failing).</summary>
        public bool Ready { get; }

        public MapRenderer()
        {
            _surfaceShader = Resources.Load<Shader>("MapSurface");
            var walk = Resources.Load<Shader>("MapWalk");
            var slab = Resources.Load<Shader>("MapSlab");
            var composite = Resources.Load<Shader>("MapComposite");
            var markers = Resources.Load<Shader>("MapMarkers");
            Ready = _surfaceShader != null && walk != null && slab != null && composite != null && markers != null;
            var fallback = Ready ? null : Shader.Find("Hidden/InternalErrorShader");
            _composite = Make(composite != null ? composite : fallback!);
            _markers = Make(markers != null ? markers : fallback!);
            _floor = Make(walk != null ? walk : fallback!);
            _rim = Make(walk != null ? walk : fallback!);
            _gate = Make(walk != null ? walk : fallback!);
            _slabTop = Make(slab != null ? slab : fallback!);
            _slabSide = Make(slab != null ? slab : fallback!);
            if (Ready)
            {
                _floor.SetFloat("_Kind", 0);
                _floor.SetVector("_Colour", new Vector4(.40f, .92f, .78f, .15f));
                _floor.SetVector("_Colour2", new Vector4(.66f, 1f, .90f, .34f));
                _floor.SetVector("_Width", new Vector4(1, 0, .5f, 0));
                _rim.SetFloat("_Kind", 1);
                _rim.SetVector("_Colour", new Vector4(.30f, .92f, .76f, .95f));
                _rim.SetVector("_Colour2", new Vector4(.88f, 1f, .96f, 1));
                _rim.SetVector("_Width", new Vector4(1, 2.6f, .5f, 0));
                _gate.SetFloat("_Kind", 2);
                _gate.SetVector("_Colour", new Vector4(1f, .78f, .40f, .9f));
                _gate.SetVector("_Colour2", new Vector4(1f, .95f, .78f, 1));
                _gate.SetVector("_Width", new Vector4(1, 5f, .7f, 0));
                _slabTop.SetVector("_Colour", new Vector4(.30f, .64f, .61f, 1));
                _slabTop.SetVector("_Colour2", new Vector4(.085f, .235f, .270f, 1));
                _slabSide.SetVector("_Colour2", new Vector4(.085f, .235f, .270f, 1));
                _slabSide.SetFloat("_Side", 1);
            }
            _quad = new Mesh { name = "Map quad", hideFlags = HideFlags.HideAndDontSave };
            _quad.SetVertices(new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) });
            _quad.SetIndices(new[] { 0, 1, 2, 0, 2, 3 }, MeshTopology.Triangles, 0);
        }

        private static Material Make(Shader shader) => new(shader) { hideFlags = HideFlags.HideAndDontSave };

        // ---- the room ----------------------------------------------------------------------------------------------

        /// <summary>The room's renderers (null or empty: a room without 3D geometry, drawn as a slab of its floor).</summary>
        public void SetRoom(Renderer[]? renderers)
        {
            _room.Clear();
            foreach (var m in _surfaces.Values)
                if (m != null) UnityEngine.Object.Destroy(m);
            _surfaces.Clear();
            HasBase = false;
            RoomShell = null;
            if (renderers == null || !Ready) return;
            foreach (var renderer in renderers)
            {
                if (renderer == null) continue;
                var sources = renderer.sharedMaterials;
                var materials = new Material?[sources.Length];
                bool any = false;
                for (int i = 0; i < sources.Length; i++)
                    if (sources[i] != null && (materials[i] = Surface(sources[i])) != null) any = true;
                if (!any) continue;
                _room.Add(new RoomPart(renderer, materials));
                if (RoomShell is { } shell) { shell.Encapsulate(renderer.bounds); RoomShell = shell; } else RoomShell = renderer.bounds;
            }
        }

        /// <summary>
        /// The map's own material for one of the game's: the solid surfaces and the water. Blended overlays (light
        /// shafts, shadows, glows) and the painted 2D layers are left out.
        /// </summary>
        private Material? Surface(Material source)
        {
            if (_surfaces.TryGetValue(source, out var known)) return known;
            Material? m = null;
            string family = source.shader != null ? source.shader.name : "";
            bool water = family == "FFXU/Classic/Water";
            bool solid = family == "FFXU/Classic/Map" && source.HasProperty("_DstBlend") && source.GetFloat("_DstBlend") < .5f;
            if (water || solid)
            {
                m = Make(_surfaceShader!);
                if (source.HasProperty("_Tex")) m.SetTexture("_Tex", source.GetTexture("_Tex"));
                m.SetVector("_Tint", !water && source.HasProperty("_MaterialColour") ? source.GetVector("_MaterialColour") : Vector4.one);
                m.SetFloat("_Cut", !water && source.IsKeywordEnabled("FFX_ALPHA_TEST") && source.HasProperty("_AlphaThreshold") ? source.GetFloat("_AlphaThreshold") : 0);
                float cull = source.HasProperty("_Cull") ? source.GetFloat("_Cull") : (float)CullMode.Back;
                m.SetFloat("_Cull", cull);
                m.SetFloat("_TwoSided", cull < .5f ? 1 : 0);
                m.SetFloat("_Flat", water ? 1 : 0);
                m.SetFloat("_Uv1", source.IsKeywordEnabled("FFX_UV1") ? 1 : 0);
            }
            _surfaces[source] = m;
            return m;
        }

        /// <summary>The walkable floor's geometry (null: none).</summary>
        public void SetWalk(WalkGeometry? g)
        {
            Destroy(ref _floorMesh); Destroy(ref _rimMesh); Destroy(ref _gateMesh); Destroy(ref _skirtMesh);
            if (_field != null) { UnityEngine.Object.Destroy(_field); _field = null; }
            _hasField = false; FloorTriangles = 0; HasBase = false;
            _fade = new Vector4(1e6f, 1e6f, 2e6f, 1e6f);
            if (g == null || g.FloorIndices.Length == 0) return;
            FloorTriangles = g.FloorIndices.Length / 3;
            _floorMesh = new Mesh { name = "Map floor", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            _floorMesh.SetVertices(g.FloorVertices);
            _floorMesh.SetColors(g.FloorColours);
            _floorMesh.SetIndices(g.FloorIndices, MeshTopology.Triangles, 0, false);
            _rimMesh = StripMesh("Map rim", g.Rim);
            _gateMesh = StripMesh("Map gates", g.Gates);
            _skirtMesh = StripMesh("Map skirt", g.Skirt);
            if (g.FieldSize > 0)
            {
                _field = new Texture2D(g.FieldSize, g.FieldSize, GraphicsFormat.R16G16_SFloat, TextureCreationFlags.None)
                { name = "Map floor field", hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                var halves = new ushort[g.Field.Length];
                for (int i = 0; i < halves.Length; i++) halves[i] = Mathf.FloatToHalf(Mathf.Clamp(g.Field[i], -30000, 30000));
                _field.SetPixelData(halves, 0);
                _field.Apply(false, true);
                _fieldRect = new Vector4(g.FieldRect.x, g.FieldRect.y, 1 / g.FieldRect.z, 1 / g.FieldRect.w);
                _hasField = true;
                // beyond the floor's reach nothing is drawn; above it the room fades from 2.5 m and is gone by 7 m
                _fade = new Vector4(WalkGeometry.Reach(g.Bounds), 25, 70, 22);
            }
        }

        private static Mesh? StripMesh(string name, WalkGeometry.Strip strip)
        {
            if (strip.Indices.Count == 0) return null;
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32 };
            mesh.SetVertices(strip.Vertices);
            mesh.SetNormals(strip.Normals);
            mesh.SetUVs(0, strip.Uvs);
            mesh.SetColors(strip.Colours);
            mesh.SetIndices(strip.Indices, MeshTopology.Triangles, 0, false);
            return mesh;
        }

        // ---- targets -----------------------------------------------------------------------------------------------

        /// <summary>Allocates the targets at exactly these sizes (the room's picture and the final one).</summary>
        public void EnsureTargets(int baseWidth, int baseHeight, int width, int height)
        {
            if (_scene == null || _scene.width != baseWidth || _scene.height != baseHeight)
            {
                Release(ref _scene); Release(ref _aux); Release(ref _base);
                _scene = Target("Map scene", baseWidth, baseHeight, GraphicsFormat.R8G8B8A8_SRGB, true, FilterMode.Point);
                _aux = Target("Map normals and depth", baseWidth, baseHeight, GraphicsFormat.R16G16B16A16_SFloat, false, FilterMode.Point);
                _base = Target("Map room", baseWidth, baseHeight, GraphicsFormat.R8G8B8A8_SRGB, false, FilterMode.Bilinear);
                HasBase = false;
            }
            if (_final == null || _final.width != width || _final.height != height)
            {
                Release(ref _final);
                HasPicture = false;
                _final = Target("Map picture", width, height, GraphicsFormat.R8G8B8A8_SRGB, false, FilterMode.Bilinear);
            }
        }

        private static RenderTexture Target(string name, int width, int height, GraphicsFormat format, bool depth, FilterMode filter)
        {
            // the depth format is the platform's own choice for 24 bits (not every GPU has D24)
            var d = new RenderTextureDescriptor(width, height, format, depth ? 24 : 0) { msaaSamples = 1, useMipMap = false };
            var t = new RenderTexture(d) { name = name, hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp, filterMode = filter };
            t.Create();
            return t;
        }

        private static Rect Centred(RenderTexture target, int width, int height) =>
            new((target.width - width) / 2, (target.height - height) / 2, width, height);

        private static Matrix4x4 Project(in MapFrame f, float aspect)
        {
            var p = f.Pose.Projection(aspect, f.Extent);
            p.m00 /= f.Overscan; p.m11 /= f.Overscan;
            return p;
        }

        // ---- drawing -----------------------------------------------------------------------------------------------

        /// <summary>
        /// Redraws the room's picture for this pose, a little wider than the frame (<see cref="MapFrame.Overscan"/>):
        /// the restyled geometry (or the floor's slab), its ink lines, and the walkable floor over it.
        /// </summary>
        public void DrawRoom(in MapFrame f)
        {
            if (!Ready || _scene == null || _aux == null || _base == null) return;
            int w = Mathf.Min(f.BaseWidth, _scene.width), h = Mathf.Min(f.BaseHeight, _scene.height);
            var viewport = Centred(_scene, w, h);
            var view = f.Pose.View;
            var projection = Project(f, (float)w / h);
            float tan = Mathf.Tan(f.Pose.Fov * .5f * Mathf.Deg2Rad) * f.Overscan;
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetGlobalVector(Dark, DarkColour); cmd.SetGlobalVector(Light, LightColour);
            cmd.SetGlobalVector(Back, BackColour); cmd.SetGlobalVector(Water, WaterColour);
            cmd.SetGlobalVector(Fade, _fade);
            cmd.SetGlobalVector(FieldRect, _fieldRect);
            if (_field != null) cmd.SetGlobalTexture(FieldTex, _field);
            cmd.SetGlobalVector(Params, new Vector4(2 * tan / h, 0, Time.unscaledTime, _hasField ? 1 : 0));
            cmd.SetGlobalVector(Viewport, new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
            cmd.SetGlobalVector(Eye, f.Pose.Eye);

            cmd.SetRenderTarget(_aux, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetViewport(viewport);
            cmd.ClearRenderTarget(false, true, new Color(0, 0, 60000, 0));
            cmd.SetRenderTarget(_scene.colorBuffer, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store,
                _scene.depthBuffer, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cmd.SetViewport(viewport);
            cmd.ClearRenderTarget(true, true, BackColour.linear);
            _targets[0] = _scene.colorBuffer; _targets[1] = _aux.colorBuffer;
            cmd.SetRenderTarget(_targets, _scene.depthBuffer);
            cmd.SetViewport(viewport);
            cmd.SetViewProjectionMatrices(view, projection);
            _slab = _room.Count == 0;
            if (_slab)
            {
                if (_floorMesh != null) cmd.DrawMesh(_floorMesh, Matrix4x4.identity, _slabTop, 0, 0);
                if (_skirtMesh != null) cmd.DrawMesh(_skirtMesh, Matrix4x4.identity, _slabSide, 0, 0);
            }
            else
                for (int i = 0; i < _room.Count; i++)
                {
                    var part = _room[i];
                    if (part.Renderer == null || !part.Renderer.enabled || !part.Renderer.gameObject.activeInHierarchy) continue;
                    for (int k = 0; k < part.Materials.Length; k++)
                        if (part.Materials[k] != null) cmd.DrawRenderer(part.Renderer, part.Materials[k], k, 0);
                }

            cmd.SetRenderTarget(_base, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.SetViewport(viewport);
            cmd.SetGlobalTexture(SceneTex, _scene);
            cmd.SetGlobalTexture(AuxTex, _aux);
            float reach = Mathf.Max(1, Mathf.Round((float)h / Mathf.Max(f.Height, 1) / f.Overscan + .25f));
            cmd.SetGlobalVector(Ink, new Vector4(reach, .012f, 1, 0));
            cmd.SetGlobalVector(InkColour, InkTone);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 0, MeshTopology.Triangles, 3);
            if (!_slab && _floorMesh != null) cmd.DrawMesh(_floorMesh, Matrix4x4.identity, _floor, 0, 0);
            if (_rimMesh != null) cmd.DrawMesh(_rimMesh, Matrix4x4.identity, _rim, 0, 0);
            if (_gateMesh != null) cmd.DrawMesh(_gateMesh, Matrix4x4.identity, _gate, 0, 0);
            Graphics.ExecuteCommandBuffer(cmd);

            _baseViewProjection = projection * view;
            _basePlane = f.Pose.Target.y;
            _baseWidth = w; _baseHeight = h;
            HasBase = true;
        }

        /// <summary>The ground plane (x, z, 1) at height <paramref name="h"/> to clip x, y, w.</summary>
        private static Matrix4x4 PlaneToClip(Matrix4x4 vp, float h)
        {
            Vector4 a = vp.GetColumn(0), b = vp.GetColumn(2), c = vp.GetColumn(1) * h + vp.GetColumn(3);
            var m = Matrix4x4.identity;
            m.m00 = a.x; m.m01 = b.x; m.m02 = c.x;
            m.m10 = a.y; m.m11 = b.y; m.m12 = c.y;
            m.m20 = a.w; m.m21 = b.w; m.m22 = c.w;
            return m;
        }

        /// <summary>
        /// The frame's picture: the room's picture carried into this pose (exact for the ground at the pose's
        /// target height), the markers filled into <see cref="Markers"/> (pixels from the centre), and the frame.
        /// </summary>
        public void DrawPicture(in MapFrame f)
        {
            if (!Ready || _final == null || _base == null || !HasBase) return;
            int w = Mathf.Min(f.Width, _final.width), h = Mathf.Min(f.Height, _final.height);
            var viewport = Centred(_final, w, h);
            var current = f;
            current.Overscan = 1;
            var viewProjection = Project(current, (float)w / h) * f.Pose.View;
            var homography = PlaneToClip(_baseViewProjection, _basePlane) * PlaneToClip(viewProjection, _basePlane).inverse;
            Markers.Upload();
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetRenderTarget(_final, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            if (w != _final.width || h != _final.height) cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetViewport(viewport);
            cmd.SetGlobalVector(Back, BackColour);
            cmd.SetGlobalVector(Viewport, new Vector4(viewport.x, viewport.y, viewport.width, viewport.height));
            cmd.SetGlobalTexture(BaseTex, _base);
            cmd.SetGlobalMatrix(Homography, homography);
            cmd.SetGlobalVector(BaseUv, new Vector4(.5f * _baseWidth / _base.width, .5f * _baseHeight / _base.height, 1f / _baseWidth, 1f / _baseHeight));
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.identity);
            cmd.DrawMesh(_quad, Matrix4x4.identity, _composite, 0, 3);
            if (Markers.Count > 0)
            {
                cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-w * .5f, w * .5f, -h * .5f, h * .5f, -1, 1));
                cmd.DrawMesh(Markers.Mesh, Matrix4x4.identity, _markers, 0, 0);
            }
            cmd.SetGlobalVector(Shape, new Vector4(f.Corner, f.Ring, f.RingStrength, f.Vignette));
            cmd.SetGlobalVector(RingColour, RingTone);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 1, MeshTopology.Triangles, 3);
            cmd.DrawProcedural(Matrix4x4.identity, _composite, 2, MeshTopology.Triangles, 3);
            Graphics.ExecuteCommandBuffer(cmd);
            HasPicture = true;
        }

        /// <summary>The picture's part of its texture (the frame is centred in it).</summary>
        public Rect PictureUv(int width, int height)
        {
            if (_final == null) return new Rect(0, 0, 1, 1);
            float w = Mathf.Min(width, _final.width), h = Mathf.Min(height, _final.height);
            return new Rect((_final.width - w) * .5f / _final.width, (_final.height - h) * .5f / _final.height, w / _final.width, h / _final.height);
        }

        /// <summary>The markers' shapes as sprites in a row (the legend's icons): our own vector art, drawn once.</summary>
        public RenderTexture DrawIcons(MarkerKind[] kinds, int cell)
        {
            var atlas = Target("Map icons", cell * kinds.Length, cell, GraphicsFormat.R8G8B8A8_SRGB, false, FilterMode.Bilinear);
            if (!Ready) return atlas;
            Markers.Clear();
            float radius = cell * .5f / MapMarkers.Pad;
            for (int i = 0; i < kinds.Length; i++)
                Markers.Add(new Vector2(-atlas.width * .5f + cell * (i + .5f), 0), Vector2.up, MapMarkers.Shape(kinds[i]), radius, MapMarkers.Colour(kinds[i]));
            Markers.Upload();
            var cmd = _cmd;
            cmd.Clear();
            cmd.SetRenderTarget(atlas, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            cmd.ClearRenderTarget(false, true, Color.clear);
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(-atlas.width * .5f, atlas.width * .5f, -cell * .5f, cell * .5f, -1, 1));
            cmd.DrawMesh(Markers.Mesh, Matrix4x4.identity, _markers, 0, 1);
            Graphics.ExecuteCommandBuffer(cmd);
            Markers.Clear();
            return atlas;
        }

        private static void Release(ref RenderTexture? t)
        {
            if (t == null) return;
            t.Release();
            UnityEngine.Object.Destroy(t);
            t = null;
        }

        private static void Destroy(ref Mesh? m)
        {
            if (m != null) UnityEngine.Object.Destroy(m);
            m = null;
        }

        public void Dispose()
        {
            SetRoom(null);
            SetWalk(null);
            Release(ref _scene); Release(ref _aux); Release(ref _base); Release(ref _final);
            Markers.Dispose();
            _cmd.Release();
            foreach (var m in new[] { _composite, _markers, _floor, _rim, _gate, _slabTop, _slabSide }) UnityEngine.Object.Destroy(m);
            UnityEngine.Object.Destroy(_quad);
        }
    }
}
