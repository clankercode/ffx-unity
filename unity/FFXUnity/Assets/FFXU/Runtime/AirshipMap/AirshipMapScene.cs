// FFXU (lane B463a, airship-world-map): the greybox 3D stage for the world-map screen.
// Own layer and own URP base camera (the RoomGraphScene3D pattern), built in code at open.
// Terrain heights come from AirshipMapWorld (the game's Spira read at run time, or the logged
// procedural fallback). Every visual choice beyond plain grey belongs to the design lane.
#nullable enable
using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.AirshipMap
{
    /// <summary>
    /// Materials for the greybox stage. The shader ships in <c>Resources/</c>: URP's own Lit/Unlit are stripped from
    /// players unless a scene uses them, so a bare <c>Shader.Find</c> is null there (the first live run threw in
    /// <c>new Material(null)</c>). Same chain as RoomGraphScene3D: shipped shader, then URP Unlit, then Sprites/Default.
    /// </summary>
    internal static class AirshipMapMaterials
    {
        public const string ShaderResource = "AirshipMapGreybox";
        public const string ShaderName = "FFXU/AirshipMap/Greybox";
        private static readonly int ShadeId = Shader.PropertyToID("_Shade");

        public static Shader FindShader()
        {
            Shader? shader = Resources.Load<Shader>(ShaderResource);
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) throw new InvalidOperationException("no shader for the airship map (Resources/" + ShaderResource + ")");
            return shader;
        }

        /// <summary>A plain-colour material; <paramref name="lit"/> shades by a fixed key + sky light (terrain, sea).</summary>
        public static Material Make(string name, Color color, bool lit)
        {
            var m = new Material(FindShader()) { name = name, hideFlags = HideFlags.DontSave };
            m.color = color;
            if (m.HasProperty(ShadeId)) m.SetFloat(ShadeId, lit ? 1f : 0f);
            return m;
        }
    }

    /// <summary>The greybox terrain: one heightfield mesh + a sea quad, plain unlit greys.</summary>
    internal sealed class GreyboxTerrain : IAirshipMapTerrain
    {
        public const float MapSize = 100f;
        public const float HeightScale = 9f;

        private Material? _landMat;
        private Material? _seaMat;

        public void Build(AirshipMapWorld world, Transform parent, int layer)
        {
            _landMat = AirshipMapMaterials.Make("AirshipMapGreyboxLand", new Color(0.45f, 0.47f, 0.45f, 1f), lit: true);
            _seaMat = AirshipMapMaterials.Make("AirshipMapGreyboxSea", new Color(0.16f, 0.28f, 0.38f, 1f), lit: true);

            int n = world.GridN;
            var verts = new Vector3[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / (n - 1), v = (float)y / (n - 1);
                float h = world.Heights[y * n + x] * HeightScale;
                verts[y * n + x] = AirshipMapMath.UvToWorld(new Vector2(u, v), h, MapSize);
            }
            var tris = new int[(n - 1) * (n - 1) * 6];
            int t = 0;
            for (int y = 0; y < n - 1; y++)
            for (int x = 0; x < n - 1; x++)
            {
                int a = y * n + x, b = a + 1, c = a + n, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = b;
                tris[t++] = b; tris[t++] = c; tris[t++] = d;
            }
            var land = new Mesh { name = "AirshipMapLand" };
            land.SetVertices(verts);
            land.SetTriangles(tris, 0);
            land.RecalculateNormals();
            AddMesh(parent, layer, "AirshipMapLand", land, _landMat);

            float seaY = world.SeaLevel * HeightScale;
            float half = MapSize * 0.75f;
            var sea = new Mesh { name = "AirshipMapSea" };
            sea.SetVertices(new[]
            {
                new Vector3(-half, seaY, -half), new Vector3(half, seaY, -half),
                new Vector3(-half, seaY, half), new Vector3(half, seaY, half),
            });
            sea.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
            sea.RecalculateNormals();
            AddMesh(parent, layer, "AirshipMapSea", sea, _seaMat);
        }

        private static void AddMesh(Transform parent, int layer, string name, Mesh mesh, Material mat)
        {
            var go = new GameObject(name) { layer = layer, hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            var filter = go.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    /// <summary>Greybox pins: small discs at each place, recoloured per state.</summary>
    internal sealed class GreyboxPins : IAirshipMapPins
    {
        private GameObject[] _pins = new GameObject[0];
        private Material[] _mats = new Material[0];
        private Vector3[] _anchors = new Vector3[0];

        public void Build(AirshipMapWorld world, Transform parent, int layer)
        {
            int count = world.Places.Length;
            _pins = new GameObject[count];
            _mats = new Material[count];
            _anchors = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                AirshipMapPlace place = world.Places[i];
                float h = world.HeightAt(place.Uv.x, place.Uv.y) * GreyboxTerrain.HeightScale;
                Vector3 pos = AirshipMapMath.UvToWorld(place.Uv, h + 0.6f, GreyboxTerrain.MapSize);
                _anchors[i] = pos;
                var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                go.name = "AirshipMapPin." + place.Id;
                go.layer = layer;
                go.hideFlags = HideFlags.DontSave;
                UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                go.transform.localScale = new Vector3(1.6f, 0.25f, 1.6f);
                var mat = AirshipMapMaterials.Make("AirshipMapPinMat", Color.white, lit: false);
                go.GetComponent<MeshRenderer>().sharedMaterial = mat;
                _pins[i] = go;
                _mats[i] = mat;
                SetState(i, AirshipLabelState.Idle, place.Found);
            }
        }

        public void SetState(int placeIndex, AirshipLabelState state, bool found)
        {
            if ((uint)placeIndex >= (uint)_mats.Length) return;
            Color c;
            if (!found) c = new Color(0.30f, 0.30f, 0.32f, 1f);
            else switch (state)
            {
                case AirshipLabelState.Selected: c = new Color(1f, 0.85f, 0.45f, 1f); break;
                case AirshipLabelState.Active: c = new Color(1f, 1f, 1f, 1f); break;
                case AirshipLabelState.Hover: c = new Color(0.85f, 0.85f, 0.85f, 1f); break;
                default: c = new Color(0.62f, 0.64f, 0.62f, 1f); break;
            }
            _mats[placeIndex].color = c;
            float s = state == AirshipLabelState.Active || state == AirshipLabelState.Selected ? 2.2f : 1.6f;
            _pins[placeIndex].transform.localScale = new Vector3(s, 0.25f, s);
        }

        public Vector3 Anchor(int placeIndex)
            => (uint)placeIndex < (uint)_anchors.Length ? _anchors[placeIndex] : Vector3.zero;
    }

    /// <summary>Greybox route: a thin line mesh from the airship's point to the active place.</summary>
    internal sealed class GreyboxRoutes : IAirshipMapRoutes
    {
        private AirshipMapWorld? _world;
        private LineRenderer? _line;

        public void Build(AirshipMapWorld world, Transform parent, int layer)
        {
            _world = world;
            var go = new GameObject("AirshipMapRoute") { layer = layer, hideFlags = HideFlags.DontSave };
            go.transform.SetParent(parent, false);
            _line = go.AddComponent<LineRenderer>();
            _line.useWorldSpace = false;
            _line.positionCount = 16;
            _line.startWidth = 0.35f;
            _line.endWidth = 0.35f;
            _line.sharedMaterial = AirshipMapMaterials.Make("AirshipMapRouteMat", new Color(0.9f, 0.9f, 0.9f, 1f), lit: false);
        }

        public void SetRoute(Vector2 fromUv, Vector2 toUv)
        {
            if (_line == null || _world == null) return;
            for (int i = 0; i < _line.positionCount; i++)
            {
                float t = i / (float)(_line.positionCount - 1);
                Vector2 uv = Vector2.Lerp(fromUv, toUv, t);
                float h = _world.HeightAt(uv.x, uv.y) * GreyboxTerrain.HeightScale + 1.2f + Mathf.Sin(t * Mathf.PI) * 4f;
                _line.SetPosition(i, AirshipMapMath.UvToWorld(uv, h, GreyboxTerrain.MapSize));
            }
        }
    }

    /// <summary>
    /// The stage: root on its own layer, one URP base camera, one directional light. Camera pose is a polar
    /// orbit eased toward its target every frame (real time, never game speed).
    /// </summary>
    internal sealed class AirshipMapScene : IDisposable
    {
        public const int Layer = 29;
        public const float CameraDepth = 49f;

        private GameObject? _root;
        private Camera? _camera;
        private bool _built;

        public Vector3 CameraCentre = Vector3.zero;
        public Vector3 CameraCentreTarget = Vector3.zero;
        public float Distance = 130f;
        public float DistanceTarget = 130f;
        public float AzimuthDeg;
        public float ElevationDeg = 50f;
        public float AzimuthTargetDeg;
        public float ElevationTargetDeg = 50f;

        public Camera? Cam => _camera;
        public bool Active => _camera != null && _camera.enabled;

        public void EnsureBuilt(AirshipMapWorld world, AirshipMapLook look)
        {
            if (_built) return;
            _built = true;
            _root = new GameObject("FFXU Airship Map") { layer = Layer, hideFlags = HideFlags.DontSave };

            var camGo = new GameObject("Airship Map Camera") { layer = Layer, hideFlags = HideFlags.DontSave };
            camGo.transform.SetParent(_root.transform, false);
            _camera = camGo.AddComponent<Camera>();
            _camera.cullingMask = 1 << Layer;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = look.Sky;
            _camera.depth = CameraDepth;
            _camera.allowHDR = false;
            _camera.allowMSAA = true;
            _camera.fieldOfView = 42f;
            _camera.nearClipPlane = 1f;
            _camera.farClipPlane = 600f;
            _camera.enabled = false;
            var add = _camera.GetUniversalAdditionalCameraData();
            add.renderType = CameraRenderType.Base;
            add.renderPostProcessing = false;
            add.renderShadows = false;
            add.requiresDepthOption = CameraOverrideOption.Off;
            add.requiresColorOption = CameraOverrideOption.Off;
            add.antialiasing = AntialiasingMode.None;

            var lightGo = new GameObject("Airship Map Light") { layer = Layer, hideFlags = HideFlags.DontSave };
            lightGo.transform.SetParent(_root.transform, false);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.cullingMask = 1 << Layer;
            light.intensity = 1.1f;
            light.shadows = LightShadows.None;
            lightGo.transform.rotation = Quaternion.Euler(55f, -30f, 0f);

            var terrain = look.Terrain ?? new GreyboxTerrain();
            terrain.Build(world, _root.transform, Layer);
            var pins = look.Pins ?? new GreyboxPins();
            pins.Build(world, _root.transform, Layer);
            look.Pins = pins;
            var routes = look.Routes ?? new GreyboxRoutes();
            routes.Build(world, _root.transform, Layer);
            look.Routes = routes;

            SnapCamera();
        }

        public void SetActive(bool on)
        {
            if (_camera != null) _camera.enabled = on;
            if (_root != null) _root.SetActive(on);
        }

        private RenderTexture? _target;
        public RenderTexture? Target => _target;

        /// <summary>
        /// Step H: the stage draws into a screen-sized texture the view shows as its opaque backdrop, not straight to the
        /// back buffer. Drawn to the back buffer under a transparent UI layer, the game's own list screen (its help line
        /// "Select airship destination list.") showed through over the map (B463a live 382). Made, or made again when the
        /// size changes or the texture was lost; null without a camera or a size.
        /// </summary>
        public RenderTexture? EnsureTarget(int width, int height)
        {
            if (_camera == null || width <= 0 || height <= 0) return null;
            if (_target != null && _target.width == width && _target.height == height && _target.IsCreated())
            {
                if (_camera.targetTexture != _target) _camera.targetTexture = _target;
                return _target;
            }
            ReleaseTarget();
            var format = SystemInfo.IsFormatSupported(GraphicsFormat.B10G11R11_UFloatPack32, GraphicsFormatUsage.Render)
                ? GraphicsFormat.B10G11R11_UFloatPack32 : GraphicsFormat.R8G8B8A8_SRGB;
            var desc = new RenderTextureDescriptor(width, height, format, 24) { msaaSamples = 4, useMipMap = false };
            int samples = SystemInfo.GetRenderTextureSupportedMSAASampleCount(desc);
            desc.msaaSamples = samples > 0 ? samples : 1;
            _target = new RenderTexture(desc)
            {
                name = "FFXU airship map stage", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            if (!_target.Create())
            {
                ReleaseTarget();
                return null;
            }
            _camera.targetTexture = _target;
            return _target;
        }

        /// <summary>Gives the camera back to no target and frees the texture (the view lets its picture go first).</summary>
        public void ReleaseTarget()
        {
            if (_camera != null) _camera.targetTexture = null;
            if (_target != null)
            {
                _target.Release();
                UnityEngine.Object.Destroy(_target);
            }
            _target = null;
        }

        /// <summary>Moves the eased camera state toward its targets and poses the camera. Real-time dt.</summary>
        public void StepCamera(float rate, float dt)
        {
            float k = 1f - Mathf.Exp(-Mathf.Max(rate, 0.01f) * Mathf.Max(dt, 0f));
            CameraCentre += (CameraCentreTarget - CameraCentre) * k;
            Distance += (DistanceTarget - Distance) * k;
            AzimuthDeg += Mathf.DeltaAngle(AzimuthDeg, AzimuthTargetDeg) * k;
            ElevationDeg += (ElevationTargetDeg - ElevationDeg) * k;
            PoseCamera();
        }

        /// <summary>The eased pose has reached its targets: centre and distance within <paramref name="eps"/> units,
        /// angles within <paramref name="eps"/> degrees.</summary>
        public bool Settled(float eps)
            => (CameraCentreTarget - CameraCentre).magnitude <= eps && Mathf.Abs(DistanceTarget - Distance) <= eps
            && Mathf.Abs(Mathf.DeltaAngle(AzimuthDeg, AzimuthTargetDeg)) <= eps && Mathf.Abs(ElevationTargetDeg - ElevationDeg) <= eps;

        public void SnapCamera()
        {
            CameraCentre = CameraCentreTarget;
            Distance = DistanceTarget;
            AzimuthDeg = AzimuthTargetDeg;
            ElevationDeg = ElevationTargetDeg;
            PoseCamera();
        }

        private void PoseCamera()
        {
            if (_camera == null) return;
            _camera.transform.position = CameraCentre + AirshipMapMath.OrbitOffset(AzimuthDeg, ElevationDeg, Distance);
            _camera.transform.LookAt(CameraCentre, Vector3.up);
        }

        public void Dispose()
        {
            ReleaseTarget();
            if (_root != null) UnityEngine.Object.Destroy(_root);
            _root = null;
            _camera = null;
            _built = false;
        }
    }
}
