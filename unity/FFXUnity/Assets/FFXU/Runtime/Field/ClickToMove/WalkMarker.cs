#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime.Field.ClickToMove
{
    /// <summary>
    /// Ground ring marking where a click-to-move walk is headed (or a non-actor examine trigger under the cursor).
    /// Drawn in both Classic and Remastered looks; hidden with zero draw calls when idle.
    /// </summary>
    internal sealed class WalkMarker : IDisposable
    {
        private static readonly int TintId = Shader.PropertyToID("_Tint");
        private static readonly int ClassicId = Shader.PropertyToID("_Classic");
        private static readonly int PhaseId = Shader.PropertyToID("_Phase");

        private static readonly Color RemasterWalk = new Color(0.46f, 0.88f, 1.0f, 0.92f);
        private static readonly Color RemasterTalk = new Color(1.0f, 0.82f, 0.36f, 0.95f);
        private static readonly Color ClassicWalk = new Color(0.95f, 0.89f, 0.72f, 0.92f);
        private static readonly Color ClassicTalk = new Color(1.0f, 0.78f, 0.32f, 0.95f);

        private readonly GameObject _go;
        private readonly Mesh _mesh;
        private readonly Material? _material;
        private readonly MeshRenderer _renderer;
        private readonly MaterialPropertyBlock _props = new MaterialPropertyBlock();
        private bool _visible;
        private float _phase;
        private bool _disposed;

        internal bool Visible => _visible;
        internal Vector3 Position => _go.transform.position;

        internal WalkMarker(Transform parent, string name = "FFXU walk marker")
        {
            _go = new GameObject(name);
            _go.transform.SetParent(parent, false);
            _go.hideFlags = HideFlags.HideAndDontSave;

            _mesh = BuildQuad();
            var filter = _go.AddComponent<MeshFilter>();
            filter.sharedMesh = _mesh;

            _renderer = _go.AddComponent<MeshRenderer>();
            _renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            _renderer.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            _renderer.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            _renderer.enabled = false;

            var shader = Resources.Load<Shader>("FfxuWalkMarker");
            if (shader != null && shader.isSupported)
            {
                _material = new Material(shader)
                {
                    name = "FFXU walk marker mat",
                    hideFlags = HideFlags.HideAndDontSave,
                };
                _renderer.sharedMaterial = _material;
            }
        }

        internal void Show(Vector3 floorPosition, float radius, bool isTalk, bool classic, float dt)
        {
            if (_disposed || _material == null) return;
            _phase += Mathf.Min(Mathf.Max(dt, 0f), 0.1f);
            _go.transform.position = new Vector3(floorPosition.x, floorPosition.y + 0.75f, floorPosition.z);
            float diameter = Mathf.Max(2f, radius * 2f);
            _go.transform.localScale = new Vector3(diameter, 1f, diameter);

            Color tint = classic ? (isTalk ? ClassicTalk : ClassicWalk) : (isTalk ? RemasterTalk : RemasterWalk);
            _props.SetColor(TintId, tint);
            _props.SetFloat(ClassicId, classic ? 1f : 0f);
            _props.SetFloat(PhaseId, _phase);
            _renderer.SetPropertyBlock(_props);
            if (!_visible)
            {
                _visible = true;
                _renderer.enabled = true;
            }
        }

        internal void Hide()
        {
            if (!_visible) return;
            _visible = false;
            _phase = 0f;
            if (_renderer != null) _renderer.enabled = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_material != null) DestroySafe(_material);
            if (_mesh != null) DestroySafe(_mesh);
            if (_go != null) DestroySafe(_go);
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        private static Mesh BuildQuad()
        {
            var m = new Mesh { name = "FFXU walk marker quad", hideFlags = HideFlags.HideAndDontSave };
            m.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            };
            m.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
