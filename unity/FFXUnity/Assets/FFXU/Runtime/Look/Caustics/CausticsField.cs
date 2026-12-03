using System;
using UnityEngine;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// An animated caustics field: the wave table behind <c>Caustics.hlsl</c>, its clock, and the same function on
    /// the CPU (<see cref="Evaluate"/>). One field can feed any number of materials and textures.
    /// <para>
    /// The water surface is a sum of six sine waves in two layers, their directions at least 25 degrees apart. Light refracted through it lands at
    /// p + focus x gradient(height); the brightness is the inverse of that map's area change, which is closed-form
    /// for sines. That gives the thin, connected, branching filaments of real pool caustics (a fold of the light
    /// map), which a Voronoi cell-edge net does not: its lines all have one width and never open into bright sheets.
    /// </para>
    /// <para>
    /// The clock runs on unscaled real time (it moves while the game is paused) and wraps every
    /// <see cref="ClockPeriod"/> seconds. Every wave's angular speed is a whole multiple of 2 pi / ClockPeriod, so
    /// the wrap is exact and a float holds the time precisely however long the game has run.
    /// </para>
    /// </summary>
    public sealed class CausticsField
    {
        public const int WaveCount = 6, WarpCount = 4;
        /// <summary>The clock wraps to 0 here (seconds of field time); the field repeats exactly.</summary>
        public const float ClockPeriod = 1024f;

        private static readonly int WavesId = Shader.PropertyToID("_CausticsWaves");
        private static readonly int DirsId = Shader.PropertyToID("_CausticsDirs");
        private static readonly int WarpId = Shader.PropertyToID("_CausticsWarp");
        private static readonly int ShapeId = Shader.PropertyToID("_CausticsShape");
        private static readonly int ToneId = Shader.PropertyToID("_CausticsTone");

        private readonly Vector4[] _waves = new Vector4[WaveCount], _dirs = new Vector4[WaveCount], _warp = new Vector4[WarpCount];
        // the waves as the shader gets them: the clock already in each phase
        private readonly Vector4[] _wavesNow = new Vector4[WaveCount], _warpNow = new Vector4[WarpCount];
        private Vector4 _shape, _tone;
        private CausticsSettings _settings;
        private bool _built;
        private double _clock;
        private int _tickedFrame = -1;
        private float _pace;

        /// <summary>Goes up each time the settings change the field (its users redraw).</summary>
        public int Version { get; private set; }

        /// <summary>
        /// How fast the pattern moves: field units (the field's height is 1) per second of the field's clock. It is
        /// the fastest of the waves and of the beats between pairs of them (the brightness multiplies waves in pairs,
        /// and a beat can run several times faster than either wave), plus the warp's sliding: an estimate of the
        /// filaments' top pace.
        /// </summary>
        public float Pace => _pace;

        /// <summary>How far the pattern has moved, in field units, since the clock read <paramref name="clock"/>.</summary>
        public float MovedSince(double clock)
        {
            double d = Math.Abs(_clock - Wrap(clock));
            return (float)(Math.Min(d, ClockPeriod - d) * _pace);
        }

        public CausticsField() : this(CausticsSettings.Default) { }
        public CausticsField(in CausticsSettings settings) { Settings = settings; }

        public CausticsSettings Settings
        {
            get => _settings;
            set
            {
                if (_built && _settings.Equals(value)) return;
                _settings = value;
                Build();
            }
        }

        /// <summary>
        /// One of the <see cref="WaveCount"/> surface waves: xy its wave vector (radians per field unit), z its
        /// phase at time 0, w its angular speed (radians per second).
        /// </summary>
        public Vector4 Wave(int index) => _waves[index];

        /// <summary>The field's time in seconds, in 0..<see cref="ClockPeriod"/>.</summary>
        public float Clock => (float)_clock;

        /// <summary>Sets the clock (for pictures and tests: the same settings and clock give the same field).</summary>
        public void SetClock(double seconds) => _clock = Wrap(seconds);

        /// <summary>Moves the clock on by real seconds times the settings' speed.</summary>
        public void Advance(double realSeconds) => _clock = Wrap(_clock + realSeconds * _settings.Speed);

        /// <summary>
        /// Moves the clock on by this frame's unscaled time, once a frame however many users call it. The motion
        /// depends only on elapsed real time, so it is the same at 30 and at 240 frames a second.
        /// </summary>
        public void Tick()
        {
            int frame = Time.frameCount;
            if (frame == _tickedFrame) return;
            _tickedFrame = frame;
            Advance(Time.unscaledDeltaTime);
        }

        private static double Wrap(double t)
        {
            t %= ClockPeriod;
            return t < 0 ? t + ClockPeriod : t;
        }

        // The shader is given each wave's phase at the current clock, worked out here in double and wrapped to one
        // turn, and a time of 0: a GPU's sine is only promised to be accurate for small arguments, and the clock
        // times a wave's speed reaches thousands of radians.
        private void AtClock()
        {
            for (int i = 0; i < WaveCount; i++) _wavesNow[i] = AtClock(_waves[i]);
            for (int i = 0; i < WarpCount; i++) _warpNow[i] = AtClock(_warp[i]);
            _tone.w = 0;
        }

        private Vector4 AtClock(Vector4 wave)
        {
            double phase = (wave.z + wave.w * _clock) % (2 * Math.PI);
            return new Vector4(wave.x, wave.y, (float)(phase < 0 ? phase + 2 * Math.PI : phase), wave.w);
        }

        /// <summary>Sets the field's uniforms on a property block, at the current clock.</summary>
        public void Apply(MaterialPropertyBlock block)
        {
            AtClock();
            block.SetVectorArray(WavesId, _wavesNow);
            block.SetVectorArray(DirsId, _dirs);
            block.SetVectorArray(WarpId, _warpNow);
            block.SetVector(ShapeId, _shape);
            block.SetVector(ToneId, _tone);
        }

        /// <summary>Sets the field's uniforms on a material, at the current clock.</summary>
        public void Apply(Material material)
        {
            AtClock();
            material.SetVectorArray(WavesId, _wavesNow);
            material.SetVectorArray(DirsId, _dirs);
            material.SetVectorArray(WarpId, _warpNow);
            material.SetVector(ShapeId, _shape);
            material.SetVector(ToneId, _tone);
        }

        /// <summary>Sets the field's uniforms for every shader that includes <c>Caustics.hlsl</c> (one field a frame).</summary>
        public void ApplyGlobal()
        {
            AtClock();
            Shader.SetGlobalVectorArray(WavesId, _wavesNow);
            Shader.SetGlobalVectorArray(DirsId, _dirs);
            Shader.SetGlobalVectorArray(WarpId, _warpNow);
            Shader.SetGlobalVector(ShapeId, _shape);
            Shader.SetGlobalVector(ToneId, _tone);
        }

        /// <summary>
        /// The field at a UV (0..1 across it) and a field time in seconds: 0..1. The same arithmetic as
        /// <c>Caustics()</c> in <c>Caustics.hlsl</c>.
        /// </summary>
        public float Evaluate(Vector2 uv, float time)
        {
            float px = uv.x * _shape.z, py = uv.y;
            float qx = px + _shape.x * (Mathf.Sin(Phase(_warp[0], px, py, time)) + .5f * Mathf.Sin(Phase(_warp[1], px, py, time)));
            float qy = py + _shape.x * (Mathf.Sin(Phase(_warp[2], px, py, time)) + .5f * Mathf.Sin(Phase(_warp[3], px, py, time)));
            float hxx = 0, hyy = 0, hxy = 0;
            for (int i = 0; i < WaveCount; i++)
            {
                Vector4 d = _dirs[i];
                float s = d.z * Mathf.Sin(Phase(_waves[i], qx, qy, time));
                hxx -= d.x * d.x * s;
                hyy -= d.y * d.y * s;
                hxy -= d.x * d.y * s;
            }
            float det = (1 + hxx) * (1 + hyy) - hxy * hxy;
            float width = _shape.y;
            float v = width / Mathf.Sqrt(det * det + width * width);
            return Mathf.Clamp01(_tone.x * Mathf.Pow(v, _tone.y));
        }

        private static float Phase(Vector4 wave, float x, float y, float time) => wave.x * x + wave.y * y + wave.z + wave.w * time;

        /// <summary>The filament width for a sharpness of 0..1 (0.6 soft to 0.03 hairline, evenly in ratio).</summary>
        public static float WidthOf(float sharpness) => 0.6f * Mathf.Pow(0.05f, Mathf.Clamp01(sharpness));

        private struct Rng
        {
            private uint _state;
            public Rng(int seed) { _state = unchecked((uint)seed * 0x9e3779b9u + 0x85ebca6bu); }
            /// <summary>0..1 (24 bits): integer hashing only, so every machine draws the same numbers.</summary>
            public float Next()
            {
                uint x = _state += 0x9e3779b9u;
                x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16;
                return (x >> 8) * (1f / 16777216f);
            }
        }

        private const float Tau = 2f * Mathf.PI;
        /// <summary>Angular speeds are whole multiples of this, so every wave is back where it began when the clock wraps.</summary>
        private const float ClockStep = Tau / ClockPeriod;
        private static float Quantise(float omega) => Mathf.Round(omega / ClockStep) * ClockStep;

        private Vector2 WaveVector(float cycles, float angle, float aspect)
        {
            float kx = cycles * Mathf.Cos(angle), ky = cycles * Mathf.Sin(angle);
            if (_settings.Tileable)
            {
                // whole cycles across the field's width (aspect units) and height (1 unit)
                kx = Mathf.Round(kx * aspect) / aspect;
                ky = Mathf.Round(ky);
                if (kx == 0 && ky == 0) ky = 1;
            }
            return new Vector2(kx * Tau, ky * Tau);
        }

        private void Build()
        {
            var s = _settings;
            float scale = Mathf.Max(1e-3f, s.Scale), aspect = Mathf.Max(1e-3f, s.Aspect);
            var rng = new Rng(s.Seed);
            float weight = Mathf.Sqrt(2f / WaveCount);
            float pace = 0;
            // Six orientations spread evenly over the half circle (a wave and its reverse draw the same lines):
            // 30 degrees apart with a jitter of 2.5 either way, so no two waves lie within 25 degrees of each other,
            // no direction dominates, and the field reads as a crossed net and never as streaks. The layers
            // interleave: even waves are the first layer, odd waves the second.
            float first = rng.Next() * Mathf.PI, step = Mathf.PI / WaveCount;
            for (int n = 0; n < WaveCount; n++)
            {
                int layer = n & 1;
                float layerScale = layer == 0 ? 1f : Mathf.Max(1e-3f, s.Layer2Scale);
                float layerWeight = layer == 0 ? 1f : s.Layer2Weight;
                float driftAngle = (layer == 0 ? s.Layer1Angle : s.Layer2Angle) * Mathf.Deg2Rad;
                float drift = layer == 0 ? s.Layer1Drift : s.Layer2Drift;
                float angle = first + step * (n + (rng.Next() - .5f) / 6f);
                float cycles = scale * layerScale * (1f + .35f * (2f * rng.Next() - 1f));
                Vector2 k = WaveVector(cycles, angle, aspect);
                float length = k.magnitude;
                float phase = rng.Next() * Tau;
                float sign = rng.Next() < .5f ? 1f : -1f;
                // water-like dispersion (longer waves are slower per cycle) plus the layer's drift
                float omega = Quantise(1.6f * Mathf.Sqrt(length / Tau) * sign
                    - (k.x * Mathf.Cos(driftAngle) + k.y * Mathf.Sin(driftAngle)) * drift);
                // no two waves at one speed: the pattern they make together would come round again too soon
                for (int i = 0; i < n; i++)
                    if (Mathf.Abs(Mathf.Abs(_waves[i].w) - Mathf.Abs(omega)) < .5f * ClockStep) { omega += omega < 0 ? -ClockStep : ClockStep; i = -1; }
                _waves[n] = new Vector4(k.x, k.y, phase, omega);
                pace = Mathf.Max(pace, Mathf.Abs(omega) / length);
                _dirs[n] = new Vector4(k.x / length, k.y / length, layerWeight * weight * s.Focus, 0);
            }
            // The beats: the product of waves i and j carries the wave vectors k_i -+ k_j at the speeds w_i -+ w_j.
            // A beat longer than the longest wave is a slow change of brightness more than a movement: it counts
            // at that wave's length.
            float shortest = float.MaxValue;
            for (int i = 0; i < WaveCount; i++)
                shortest = Mathf.Min(shortest, Mathf.Sqrt(_waves[i].x * _waves[i].x + _waves[i].y * _waves[i].y));
            for (int i = 0; i < WaveCount; i++)
                for (int j = i + 1; j < WaveCount; j++)
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        float kx = _waves[i].x + sign * _waves[j].x, ky = _waves[i].y + sign * _waves[j].y;
                        pace = Mathf.Max(pace, Mathf.Abs(_waves[i].w + sign * _waves[j].w) / Mathf.Max(Mathf.Sqrt(kx * kx + ky * ky), shortest));
                    }
            // The slow warp that bends the net: two waves on each axis, at about a third of the net's scale.
            float warp = .65f * scale;
            _warp[0] = Warp(WaveVector(warp, Mathf.PI / 2, aspect), rng.Next() * Tau, .31f);
            _warp[1] = Warp(WaveVector(warp * 2.3f * Mathf.Sqrt(2f), Mathf.PI / 4, aspect), rng.Next() * Tau, -.23f);
            _warp[2] = Warp(WaveVector(warp, 0, aspect), rng.Next() * Tau, -.27f);
            _warp[3] = Warp(WaveVector(warp * 1.9f * Mathf.Sqrt(2f), -Mathf.PI / 4, aspect), rng.Next() * Tau, .19f);
            _shape = new Vector4(.07f / scale * s.Distortion, WidthOf(s.Sharpness), aspect, 0);
            _tone = new Vector4(s.Brightness, Mathf.Max(1e-3f, s.Contrast), 0, (float)_clock);
            // (the warp slides the net about by its amount times its waves' speeds)
            _pace = pace + Mathf.Abs(_shape.x) * Mathf.Max(Mathf.Abs(_warp[0].w) + .5f * Mathf.Abs(_warp[1].w),
                Mathf.Abs(_warp[2].w) + .5f * Mathf.Abs(_warp[3].w));
            _built = true;
            Version++;
        }

        private static Vector4 Warp(Vector2 k, float phase, float omega) => new Vector4(k.x, k.y, phase, Quantise(omega));
    }
}
