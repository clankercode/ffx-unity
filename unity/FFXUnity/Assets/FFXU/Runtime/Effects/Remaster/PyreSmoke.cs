// FFXU (lane R1b, pyreflies): the pyreflies that rise from a dying fiend, FFXU's own: light and iridescent smoke.
using System;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;
using Camera = UnityEngine.Camera;

namespace FFXU.Runtime.Effects.Remaster
{
    /// <summary>
    /// The death effect's replacement, "Pyreflies: Smoke". At a fiend's death a soft flash, then a dozen points of
    /// light leave its body one after another and spiral up and away, each trailing smoke that stays where it was
    /// left and drifts, a slice through swirling smoke lit by the light that passed through it: thin bright
    /// filaments in iridescent colour (cyan, blue, violet, pink, sea green).
    /// <para>
    /// Where everything is depends on game time alone (<see cref="PyreFlight"/>): the same picture at any frame
    /// rate, frozen while the game is paused. All of it is one mesh, rebuilt each frame on the CPU (smoke ribbons
    /// facing the camera, and a quad for each light and each death's flash), drawn by one shader
    /// (<c>Effects/Resources/FfxuPyreSmoke.shader</c>) in this class's own render pass, just after the game's Main
    /// effects, where the game draws its own pyreflies. Nothing is allocated per frame.
    /// </para>
    /// </summary>
    public sealed class PyreSmoke : EffectReplacement
    {
        public const string ShaderName = "FFXU/Remaster/PyreSmoke";
        /// <summary>The fiends that can be dying at once (a battle has at most eight), and the lights of each.</summary>
        public const int Bursts = 8, Flies = 12;
        /// <summary>Body points a burst picks its lights' starts from.</summary>
        public const int Points = 256;
        /// <summary>The body's size when the fiend's model cannot be read (world units).</summary>
        public const float FallbackRadius = 9;
        public const int MaxVertices = Bursts * (Flies * (PyreFlight.MaxSamples * 2 + 4) + 4);
        public const int MaxIndices = Bursts * (Flies * ((PyreFlight.MaxSamples - 1) * 6 + 6) + 6);

        private sealed class Burst
        {
            public readonly PyreFly[] Flies = new PyreFly[PyreSmoke.Flies];
            public double Time;
            public float End, Radius;
            public Vector3 Centre;
            public uint Seed;
            public bool Active;
        }

        private struct Vertex
        {
            public Vector3 Position;
            /// <summary>Smoke: across (-1..1) times the half-width, its age as a share of the trail (0..1), the fly's age when it was made, 0. Light and flash: the corner (-1..1), the age, 1 or 2.</summary>
            public Vector4 A;
            /// <summary>The colour's place on the palette, a seed, the brightness, and a size (smoke: its half-width, world units).</summary>
            public Vector4 B;
            /// <summary>Smoke: the fly's age (seconds) per world unit along the trail here, for the shader's pixel footprint.</summary>
            public Vector2 C;
        }

        private static readonly int GammaId = Shader.PropertyToID("_PyreGamma"), TimeId = Shader.PropertyToID("_PyreTime");
        private static Shader s_shader;
        private readonly Burst[] _bursts = new Burst[Bursts];
        private readonly Vector3[] _points = new Vector3[Points];
        private readonly BodySampler _sampler = new();
        private readonly float[] _ages = new float[PyreFlight.MaxSamples];
        private readonly Vector3[] _trail = new Vector3[PyreFlight.MaxSamples], _side = new Vector3[PyreFlight.MaxSamples];
        private readonly float[] _half = new float[PyreFlight.MaxSamples];
        private readonly Vertex[] _vertices = new Vertex[MaxVertices];
        private readonly ushort[] _indices = new ushort[MaxIndices];
        private int _vertexCount, _indexCount;
        private Mesh _mesh;
        private Material _material;
        private readonly Pass _pass;
        private readonly Action<ScriptableRenderContext, Camera> _enqueue;
        private bool _hooked, _looked;
        private Camera _camera;
        private UniversalAdditionalCameraData _cameraData;
        private int _started, _fromBody;
        private Vector3 _lastCentre;
        private float _lastRadius;
        private double _clock;
        /// <summary>For the checks: frames this class's pass drew in, and the most lights drawn in one frame.</summary>
        public long PassFrames { get; private set; }
        /// <summary>For the checks: the vertices and indices of the mesh built last.</summary>
        internal int Vertices => _vertexCount;
        internal int Indices => _indexCount;
        public int MostLights { get; private set; }
        /// <summary>The developer's sandbox's camera (<see cref="FxSandbox"/>), drawn for as the game's is; null in a game.</summary>
        internal static Camera SandboxCamera;

        public PyreSmoke(Transform parent)
        {
            _pass = new Pass(this);
            _enqueue = Enqueue;
        }

        /// <summary>Whether the shader is in this build and runs here.</summary>
        public static bool Available
        {
            get
            {
                if (s_shader == null) s_shader = Shader.Find(ShaderName);
                return s_shader != null && s_shader.isSupported;
            }
        }

        // looked for once (never under the Classic look: the registry does not ask then)
        private bool Ready
        {
            get
            {
                if (!_looked)
                {
                    _looked = true;
                    if (!Available) Debug.LogWarning("ffxu effects: no Smoke pyreflies (the shader is not in this build or does not run here); deaths keep the game's own effect");
                }
                return Available;
            }
        }

        public override int Started => _started;
        /// <summary>For the checks: the bursts whose lights left points on the fiend's body (the rest from the event's place).</summary>
        public int FromBody => _fromBody;
        public override int Showing
        {
            get
            {
                int n = 0;
                foreach (var b in _bursts) if (b != null && b.Active) n++;
                return n;
            }
        }
        public override string Describe() => !_looked ? "not used yet" : !Available ? "the shader is not in this build or does not run here"
            : $"{Showing} burst(s) of {_started}, {_fromBody} from body points, last at {_lastCentre} flight {_lastRadius:F1}, {_vertexCount} vertices, own pass in {PassFrames} frame(s), at most {MostLights} light(s) at once";

        /// <summary>A fiend's death: the battle's actors from 0x14 on (the party's own deaths are not this effect).</summary>
        public static bool IsFiendDeath(in FxEvent e) => e.Kind == FxEvent.Death && e.BattleActor >= 0x14;
        public override bool Accepts(in FxEvent e) => IsFiendDeath(e) && Ready;

        public override void OnEvent(in FxEvent e, in EffectContext c)
        {
            if (!Ready) return;
            var model = e.Slot >= 0 ? StateView3D.Instance?.ActorModel((ushort)e.Slot) : null;
            uint seed = e.Serial * 2654435761u + 1;
            int count = model != null ? _sampler.Sample(model, _points, seed) : 0;
            Vector3 centre; float radius;
            if (count > 0) { centre = _sampler.Centre; radius = Mathf.Max(_sampler.Radius, 1); _fromBody++; }
            else { radius = FallbackRadius; centre = e.Position + Vector3.up * radius; }
            Play(centre, radius, seed, count, 0, FlightScale(radius, centre, c.Camera));
        }

        /// <summary>
        /// A burst at <paramref name="centre"/> of a body <paramref name="radius"/> across, already
        /// <paramref name="time"/> seconds old; its lights leave from the first <paramref name="points"/> body points
        /// given (<see cref="BodyPoints"/>), or from round the centre when there are none.
        /// </summary>
        internal void Play(Vector3 centre, float radius, uint seed, int points, float time) => Play(centre, radius, seed, points, time, radius);

        /// <summary>
        /// How far the lights fly (world units): the body's size, but never less than a share of the view's height at
        /// the death, so a small fiend seen from afar still sends its lights up and away, not round a small knot.
        /// </summary>
        public static float FlightScale(float radius, Vector3 centre, Camera camera)
        {
            if (camera == null) return radius;
            float depth = Mathf.Max(1f, Vector3.Dot(centre - camera.transform.position, camera.transform.forward));
            return Mathf.Max(radius, MinFlight * depth * ViewHeight(camera));
        }
        /// <summary>The least flight, as a share of the view's height at the death (the sandbox's look at its default depth).</summary>
        public const float MinFlight = 0.22f;
        /// <summary>The share of the view's height a burst's flight is in the sandbox at its default depth: the lights' size is set for it.</summary>
        public const float DesignFlight = 0.155f;

        /// <summary>
        /// The world units <paramref name="camera"/>'s view is high at distance 1, from its projection (the game sets
        /// the projection by hand, with a squeeze and a shift, so its field of view is not the picture's); 0 without one.
        /// </summary>
        public static float ViewHeight(Camera camera)
        {
            if (camera == null) return 0;
            float m11 = camera.projectionMatrix.m11;
            return m11 > 1e-4f ? 2f / m11 : 0;
        }

        internal void Play(Vector3 centre, float radius, uint seed, int points, float time, float flight)
        {
            _looked = true;
            var b = Take();
            b.Active = true; b.Time = time; b.Centre = centre; b.Radius = flight; b.Seed = seed; b.End = 0;
            for (int i = 0; i < Flies; i++)
            {
                Vector3 start;
                if (points > 0) start = _points[(int)((i * (long)points) / Flies + PyreFlight.Hash(seed, (uint)i, 99) % (uint)Math.Max(1, points / Flies)) % points];
                else
                {
                    // round the centre: a point in the body's sphere, a little flattened
                    float u = PyreFlight.Rand(seed, (uint)i, 90) * 2 - 1, phi = PyreFlight.Rand(seed, (uint)i, 91) * 2 * Mathf.PI;
                    float s = Mathf.Sqrt(1 - u * u), r = radius * 0.7f * Mathf.Pow(PyreFlight.Rand(seed, (uint)i, 92), 0.33f);
                    start = centre + r * new Vector3(s * Mathf.Cos(phi), u * 0.8f, s * Mathf.Sin(phi));
                }
                b.Flies[i] = PyreFlight.Make(centre, flight, start, seed, i, Flies);
                b.End = Mathf.Max(b.End, PyreFlight.End(b.Flies[i]));
            }
            _started++; _lastCentre = centre; _lastRadius = flight;
        }

        /// <summary>
        /// For the cost check: <paramref name="count"/> deaths side by side in front of the game's camera at
        /// <paramref name="depth"/>, all <paramref name="time"/> seconds old (several fiends dying at once, seen from
        /// close), from round their centres. They are not counted as deaths. False without a camera or the shader.
        /// </summary>
        internal bool Show(int count, float time, float depth, float radius)
        {
            var camera = StateView3D.ClassicCamera;
            if (!Ready || camera == null) return false;
            Kill();
            int started = _started;
            var eye = camera.transform;
            for (int i = 0; i < count && i < Bursts; i++)
            {
                var centre = eye.position + eye.forward * depth + eye.right * ((i - (count - 1) * 0.5f) * radius * 1.6f) - eye.up * radius;
                Play(centre, radius, (uint)(i * 7919 + 12345), 0, time);
            }
            _started = started;
            return true;
        }

        /// <summary>For the checks' crops: the middle of burst <paramref name="burst"/>'s shining lights now; false when none shines.</summary>
        internal bool Centre(int burst, out Vector3 at)
        {
            at = default;
            if ((uint)burst >= Bursts || _bursts[burst] is not { Active: true } b) return false;
            int n = 0;
            for (int i = 0; i < Flies; i++)
                if (Head(burst, i, out var head)) { at += head; n++; }
            if (n == 0) { at = b.Centre; return true; }
            at /= n;
            return true;
        }

        /// <summary>For the sandbox's crops: where light <paramref name="fly"/> of burst <paramref name="burst"/> is now; false when it is not shining.</summary>
        internal bool Head(int burst, int fly, out Vector3 at)
        {
            at = default;
            if ((uint)burst >= Bursts || (uint)fly >= Flies || _bursts[burst] is not { Active: true } b) return false;
            float age = (float)b.Time - b.Flies[fly].Delay;
            if (PyreFlight.Light(b.Flies[fly], age) <= 0) return false;
            at = PyreFlight.Head(b.Flies[fly], b.Centre, b.Radius, age);
            return true;
        }

        /// <summary>The body points <see cref="Play"/> reads (the sandbox fills them).</summary>
        internal Vector3[] BodyPoints => _points;

        // a free burst, else the oldest
        private Burst Take()
        {
            int pick = 0; double oldest = -1;
            for (int i = 0; i < _bursts.Length; i++)
            {
                if (_bursts[i] == null) return _bursts[i] = new Burst();
                if (!_bursts[i].Active) return _bursts[i];
                if (_bursts[i].Time > oldest) { oldest = _bursts[i].Time; pick = i; }
            }
            return _bursts[pick];
        }

        public override void Tick(string id, in EffectContext c)
        {
            _clock += c.Dt;
            bool any = false;
            foreach (var b in _bursts)
            {
                if (b == null || !b.Active) continue;
                b.Time += c.Dt;
                if (b.Time >= b.End) { b.Active = false; continue; }
                any = true;
            }
            _vertexCount = _indexCount = 0;
            if (!any) return;
            var camera = c.Camera;
            if (camera == null) return;
            Hook();
            Build(camera, c.Gamma);
        }

        private void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            RenderPipelineManager.beginCameraRendering += _enqueue;
            _mesh = new Mesh { name = "FFXU pyreflies (smoke)", hideFlags = HideFlags.HideAndDontSave };
            _mesh.MarkDynamic();
            _mesh.SetVertexBufferParams(MaxVertices,
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 2));
            _mesh.SetIndexBufferParams(MaxIndices, IndexFormat.UInt16);
            _mesh.subMeshCount = 1;
            _mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 1e6f);
            _material = new Material(s_shader) { name = "FFXU pyreflies (smoke)", hideFlags = HideFlags.HideAndDontSave };
        }

        private const MeshUpdateFlags Quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds
            | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        // every burst's smoke, lights and flash into the one mesh
        private void Build(Camera camera, bool gamma)
        {
            var eye = camera.transform;
            Vector3 eyeAt = eye.position, forward = eye.forward, right = eye.right, up = eye.up;
            // world units a pixel of a 540-line picture is wide, at distance 1
            float pxPerDist = ViewHeight(camera) / 540f;
            int lights = 0;
            foreach (var b in _bursts)
            {
                if (b == null || !b.Active) continue;
                float time = (float)b.Time;
                // the death's flash: a soft bloom at the body's centre
                if (time < PyreFlight.Flash)
                {
                    float k = time / PyreFlight.Flash;
                    Quad(b.Centre, right, up, b.Radius * (1.4f + 0.6f * k), new Vector4(0, 0, time, 2), new Vector4(PyreFlight.Rand(b.Seed, 0, 50), PyreFlight.Rand(b.Seed, 0, 51), 1, 0));
                }
                for (int i = 0; i < Flies; i++)
                {
                    ref var f = ref b.Flies[i];
                    float age = time - f.Delay;
                    if (age <= 0) continue;
                    Trail(f, b, age, eyeAt, forward, pxPerDist);
                    float light = PyreFlight.Light(f, age);
                    if (light <= 0) continue;
                    var head = PyreFlight.Head(f, b.Centre, b.Radius, age);
                    float dist = Mathf.Max(0.5f, Vector3.Dot(head - eyeAt, forward));
                    float px = dist * pxPerDist;
                    // the light's quad: its flare fits inside and fades to nothing before its edge. Its size follows the
                    // burst's on the screen (a far, small burst has small lights, so they don't merge into one blob)
                    float share = b.Radius / Mathf.Max(1e-3f, dist * pxPerDist * 540f);
                    // the quad is as big as the light reaches (its glow and halo are gone by about 28 px of 540): every pixel of it
                    // is paid for, and a burst has a dozen
                    float size = 32 * f.Size * Mathf.Clamp(share / DesignFlight, 0.55f, 1.2f);
                    Quad(head, right, up, size * px, new Vector4(0, 0, age, 1), new Vector4(f.Hue, f.Seed, light, size));
                    lights++;
                }
            }
            MostLights = Math.Max(MostLights, lights);
            _mesh.SetVertexBufferData(_vertices, 0, 0, _vertexCount, 0, Quiet);
            _mesh.SetIndexBufferData(_indices, 0, 0, _indexCount, Quiet);
            // the vertex range by hand: DontRecalculateBounds leaves it 0, and GL draws by it (DistortionView, MapMarkers)
            _mesh.SetSubMesh(0, new SubMeshDescriptor(0, _indexCount) { firstVertex = 0, vertexCount = _vertexCount }, Quiet);
            _material.SetFloat(GammaId, gamma ? 1 : 0);
            _material.SetFloat(TimeId, (float)(_clock % 1000.0));
        }

        private void Quad(Vector3 at, Vector3 right, Vector3 up, float half, Vector4 a, Vector4 b)
        {
            if (_vertexCount + 4 > MaxVertices || _indexCount + 6 > MaxIndices) return;
            int v = _vertexCount;
            for (int k = 0; k < 4; k++)
            {
                float x = k == 0 || k == 3 ? -1 : 1, y = k < 2 ? -1 : 1;
                _vertices[v + k] = new Vertex { Position = at + half * (x * right + y * up), A = new Vector4(x, y, a.z, a.w), B = b };
            }
            _indices[_indexCount++] = (ushort)v; _indices[_indexCount++] = (ushort)(v + 1); _indices[_indexCount++] = (ushort)(v + 2);
            _indices[_indexCount++] = (ushort)v; _indices[_indexCount++] = (ushort)(v + 2); _indices[_indexCount++] = (ushort)(v + 3);
            _vertexCount += 4;
        }

        // the smoke the fly left: a ribbon facing the camera through the trail's points, widening with its age
        private void Trail(in PyreFly f, Burst b, float age, Vector3 eyeAt, Vector3 forward, float pxPerDist)
        {
            int n = PyreFlight.TrailAges(age, f.Life, _ages);
            if (n < 2 || _vertexCount + 2 * n > MaxVertices || _indexCount + 6 * (n - 1) > MaxIndices) return;
            for (int i = 0; i < n; i++) _trail[i] = PyreFlight.Smoke(f, b.Centre, b.Radius, _ages[i], age);
            int first = _vertexCount;
            Vector3 lastSide = Vector3.zero;
            // first each point's side and half-width, then both smoothed along the trail: a half-width that jumps
            // from point to point (the turn's cap is a hard limit) or a side that swings saw-tooths the ribbon's edges
            for (int i = 0; i < n; i++)
            {
                var p = _trail[i];
                var along = _trail[Math.Max(0, i - 1)] - _trail[Math.Min(n - 1, i + 1)];
                var view = p - eyeAt;
                var side = Vector3.Cross(along, view);
                float length = side.magnitude;
                side = length > 1e-6f ? side / length : lastSide != Vector3.zero ? lastSide : Vector3.Cross(Vector3.up, view).normalized;
                // no flip from one point to the next (a ribbon turned inside out shows as a fan)
                if (lastSide != Vector3.zero && Vector3.Dot(side, lastSide) < 0) side = -side;
                lastSide = side;
                _side[i] = side;
                float since = age - _ages[i], share = Mathf.Clamp01(since / PyreFlight.History);
                float half = b.Radius * (0.035f + 0.24f * Mathf.Pow(share, 0.75f));
                // no wider than the turn is tight (wider, the inner edge folds back on itself and shows as a fan of spikes)
                if (i > 0 && i < n - 1)
                {
                    // the turn as the camera sees it: the ribbon folds on the screen, not in the world
                    Vector3 d0 = Vector3.ProjectOnPlane(_trail[i] - _trail[i - 1], view), d1 = Vector3.ProjectOnPlane(_trail[i + 1] - _trail[i], view);
                    float l0 = d0.magnitude, l1 = d1.magnitude;
                    if (l0 > 1e-5f && l1 > 1e-5f)
                    {
                        float turn = Vector3.Angle(d0, d1) * Mathf.Deg2Rad;
                        if (turn > 1e-3f) half = Mathf.Min(half, 0.6f * 0.5f * (l0 + l1) / turn);
                    }
                }
                _half[i] = half;
            }
            // the half-width changes by at most a third from one point to the next (a narrow place narrows its
            // neighbours), and sides are averaged with theirs
            for (int i = 1; i < n; i++) _half[i] = Mathf.Min(_half[i], _half[i - 1] * 1.35f);
            for (int i = n - 2; i >= 0; i--) _half[i] = Mathf.Min(_half[i], _half[i + 1] * 1.35f);
            var before = _side[0];
            for (int i = 1; i < n - 1; i++)
            {
                var here = _side[i];
                var mean = before + 2 * here + _side[i + 1];
                _side[i] = mean.sqrMagnitude > 1e-8f ? mean.normalized : here;
                before = here;
            }
            for (int i = 0; i < n; i++)
            {
                var p = _trail[i];
                var view = p - eyeAt;
                float since = age - _ages[i], share = Mathf.Clamp01(since / PyreFlight.History);
                float dist = Mathf.Max(0.5f, Vector3.Dot(view, forward));
                // never thinner on the screen than a few pixels, more as the smoke spreads (a far fiend's smoke keeps a body)
                float half = Mathf.Max(_half[i], (3f + 7f * Mathf.Sqrt(share)) * dist * pxPerDist);
                var side = _side[i];
                float light = PyreFlight.Light(f, _ages[i]);
                // across given times the half-width (the shader divides by the interpolated half-width): each piece
                // of ribbon is a trapezoid, and across interpolated alone kinks at its triangles' diagonal, a saw-tooth
                // at every trail point
                var a = new Vector4(-half, share, _ages[i], 0);
                var bb = new Vector4(f.Hue, f.Seed, light, half);
                // the age the trail spans per world unit here, as the camera sees it (from the neighbouring points,
                // across the view: a trail running toward the camera packs much more age into a pixel, and its
                // smoke's detail must give way there or it aliases)
                int i0 = Math.Max(0, i - 1), i1 = Math.Min(n - 1, i + 1);
                float span = Vector3.ProjectOnPlane(_trail[i0] - _trail[i1], view).magnitude;
                float ageSpan = Mathf.Abs(_ages[i0] - _ages[i1]);
                var cc = new Vector2(ageSpan / Mathf.Max(span, 1e-4f * (1 + ageSpan)), 0);
                _vertices[_vertexCount++] = new Vertex { Position = p - side * half, A = a, B = bb, C = cc };
                a.x = half;
                _vertices[_vertexCount++] = new Vertex { Position = p + side * half, A = a, B = bb, C = cc };
            }
            for (int i = 0; i < n - 1; i++)
            {
                int v = first + 2 * i;
                _indices[_indexCount++] = (ushort)v; _indices[_indexCount++] = (ushort)(v + 1); _indices[_indexCount++] = (ushort)(v + 3);
                _indices[_indexCount++] = (ushort)v; _indices[_indexCount++] = (ushort)(v + 3); _indices[_indexCount++] = (ushort)(v + 2);
            }
        }

        public override void Kill()
        {
            foreach (var b in _bursts) if (b != null) b.Active = false;
            _vertexCount = _indexCount = 0;
        }

        private void Enqueue(ScriptableRenderContext context, Camera camera)
        {
            if (_indexCount == 0 || camera == null || camera != StateView3D.ClassicCamera && camera != SandboxCamera) return;
            if (camera != _camera) { _camera = camera; _cameraData = camera.GetUniversalAdditionalCameraData(); }
            if (_cameraData != null) _cameraData.scriptableRenderer?.EnqueuePass(_pass);
        }

        private void Draw(RasterCommandBuffer cmd)
        {
            if (_indexCount == 0) return;
            PassFrames++;
            cmd.DrawMesh(_mesh, Matrix4x4.identity, _material, 0, 0);
        }

        /// <summary>
        /// One event after the game's own Main effects pass, where the game draws its own pyreflies: after a battle
        /// map's haze sheet (the first draw of that pass), so the lights are not dimmed under it, and before the
        /// game's DTT effects. Colour only, reading the scene's depth.
        /// </summary>
        private sealed class Pass : ScriptableRenderPass
        {
            internal const RenderPassEvent Event = (RenderPassEvent)((int)RenderPassEvent.AfterRenderingTransparents + 1);
            private readonly PyreSmoke _owner;
            internal Pass(PyreSmoke owner)
            {
                _owner = owner;
                renderPassEvent = Event;
                requiresIntermediateTexture = true;
            }
            private sealed class Data { public PyreSmoke Owner; }
            public override void RecordRenderGraph(RenderGraph graph, ContextContainer data)
            {
                var resources = data.Get<UniversalResourceData>();
                using var builder = graph.AddRasterRenderPass<Data>("FFXU pyreflies (smoke)", out var pass);
                pass.Owner = _owner;
                builder.SetRenderAttachment(resources.activeColorTexture, 0, AccessFlags.ReadWrite);
                if (resources.activeDepthTexture.IsValid()) builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc(static (Data p, RasterGraphContext ctx) => p.Owner.Draw(ctx.cmd));
            }
        }

        public override void Dispose()
        {
            if (_hooked) { _hooked = false; RenderPipelineManager.beginCameraRendering -= _enqueue; }
            Kill();
            // CoreUtils.Destroy: Destroy in a player, DestroyImmediate in the editor (the EditMode tests build the mesh)
            CoreUtils.Destroy(_mesh);
            CoreUtils.Destroy(_material);
            _mesh = null; _material = null;
        }
    }

    public static partial class RemasterDefaults
    {
        static partial void InstallPyreflies(Transform parent) =>
            EffectReplacements.Register(EffectReplacements.DeathKey, new PyreSmoke(parent), RemasterRuntime.PyrefliesSetting);
    }
}
