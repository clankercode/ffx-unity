// FFXU (lane R1, fx-remaster): footprints left in sand, as pooled URP decals.
using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// A fixed pool of <see cref="DecalProjector"/>s drawing <c>FFXU/Remaster/Footprint</c>. A print is set up once,
    /// when it is made: its fading is computed in the shader from the effect clock (<see cref="Advance"/> sets it),
    /// so a live print costs nothing per frame here and a paused game freezes it. When every projector is in use the
    /// oldest print is taken over.
    /// </summary>
    public sealed class Footprints : IDisposable
    {
        public const int Capacity = 40;
        private static readonly int FxTime = Shader.PropertyToID("_FfxuFxTime"), FootLight = Shader.PropertyToID("_FfxuFootLight"),
            FxGamma = Shader.PropertyToID("_FfxuFxGamma");
        private readonly DecalProjector[] _decals = new DecalProjector[Capacity];
        private readonly double[] _ends = new double[Capacity];
        private readonly GameObject _root;
        private readonly Material _material;
        // The effect clock is kept small for the shader's float: prints store their birth against this origin.
        private double _origin, _now;
        private int _next;
        /// <summary>Prints showing.</summary>
        public int Alive { get; private set; }
        /// <summary>Prints made since the start.</summary>
        public int Made { get; private set; }

        private Footprints(Transform parent, Shader shader)
        {
            _root = new GameObject("Remaster footprints");
            _root.transform.SetParent(parent, false);
            _material = new Material(shader) { name = "FFXU footprint", hideFlags = HideFlags.HideAndDontSave };
            for (int i = 0; i < Capacity; i++)
            {
                var o = new GameObject("Footprint");
                o.transform.SetParent(_root.transform, false);
                o.SetActive(false);
                var d = o.AddComponent<DecalProjector>();
                d.material = _material;
                d.scaleMode = DecalScaleMode.ScaleInvariant;
                d.pivot = Vector3.zero;
                d.drawDistance = 4000; d.fadeScale = 0.95f;
                d.startAngleFade = 180; d.endAngleFade = 180;
                _decals[i] = d;
            }
            // the sun's side for the prints' relief: one fixed direction reads the same on every map
            Shader.SetGlobalVector(FootLight, new Vector3(-0.42f, 0.78f, 0.46f).normalized);
        }

        /// <summary>The pool, or null without the shader (a stripped build).</summary>
        public static Footprints Create(Transform parent)
        {
            var shader = Resources.Load<Shader>("FfxuFootprint");
            return shader != null && shader.isSupported ? new Footprints(parent, shader) : null;
        }

        /// <summary>
        /// A print under <paramref name="ground"/> (world: a point just above the ground; the print lands on whatever
        /// is within <paramref name="reach"/> below it), the toes towards <paramref name="heading"/>, lasting
        /// <paramref name="life"/> effect seconds. <paramref name="depth"/> 0..1 is how hard the foot came down.
        /// </summary>
        public void Add(Vector3 ground, Vector3 heading, bool left, float length, float width, float reach, float life, float seed, float depth)
        {
            heading.y = 0;
            if (heading.sqrMagnitude < 1e-8f || life <= 0) return;
            int slot = -1;
            for (int i = 0; i < Capacity; i++)
            {
                int at = (_next + i) % Capacity;
                if (!_decals[at].gameObject.activeSelf) { slot = at; break; }
            }
            if (slot < 0)
            {
                // all in use: the one that ends first goes
                slot = 0;
                for (int i = 1; i < Capacity; i++) if (_ends[i] < _ends[slot]) slot = i;
            }
            _next = (slot + 1) % Capacity;
            var d = _decals[slot];
            var o = d.gameObject;
            if (o.activeSelf) o.SetActive(false); else Alive++;
            // The projector looks down its z: z down, y along the foot.
            o.transform.SetPositionAndRotation(ground, Quaternion.LookRotation(Vector3.down, heading.normalized));
            d.size = new Vector3(width, length, reach);
            d.pivot = new Vector3(0, 0, reach * 0.5f); // the box starts at the position and reaches down
            d.uvScale = new Vector2(left ? -1 : 1, Mathf.Repeat(seed, 1));
            d.uvBias = new Vector2((float)(_now - _origin), life);
            d.fadeFactor = Mathf.Clamp01(depth);
            o.SetActive(true);
            _ends[slot] = _now + life;
            Made++;
        }

        /// <summary>The effect clock moved to <paramref name="now"/> seconds: ended prints go back to the pool.</summary>
        public void Advance(double now, bool gammaTarget)
        {
            _now = now;
            // far from the origin a float's steps would show in the fading: start a new origin when nothing is showing
            if (Alive == 0 && Math.Abs(now - _origin) > 600) _origin = now;
            Shader.SetGlobalFloat(FxTime, (float)(now - _origin));
            Shader.SetGlobalFloat(FxGamma, gammaTarget ? 1 : 0);
            if (Alive == 0) return;
            for (int i = 0; i < Capacity; i++)
            {
                if (now < _ends[i] || !_decals[i].gameObject.activeSelf) continue;
                _decals[i].gameObject.SetActive(false);
                Alive--;
            }
        }

        public void Clear()
        {
            for (int i = 0; i < Capacity; i++) if (_decals[i] != null) _decals[i].gameObject.SetActive(false);
            Alive = 0;
        }

        public void Dispose()
        {
            if (_root != null) UnityEngine.Object.Destroy(_root);
            if (_material != null) UnityEngine.Object.Destroy(_material);
        }
    }
}
