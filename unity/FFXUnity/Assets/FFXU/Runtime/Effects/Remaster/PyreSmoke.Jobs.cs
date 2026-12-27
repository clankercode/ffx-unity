// FFXU (lane B202, smoke-cost): PyreSmoke's mesh build as Burst jobs. The same maths as the managed build in
// PyreSmoke.cs (Build, Trail, BuildPlacedTrail, PlacedInView, EmitRibbon, Quad), item for item and in the same order,
// so the mesh is the same up to float rounding; the managed build stays as the reference the checks compare with.
using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Camera = UnityEngine.Camera;
using static FFXU.Runtime.Effects.Remaster.PyreSmokeMath;

namespace FFXU.Runtime.Effects.Remaster
{
    public sealed partial class PyreSmoke
    {
        // One item is a burst's flash, a burst's fly or a placed fly: its ribbon (at most TrailScratch points) and its
        // quad are built into a fixed slot of the scratch, then laid out in order and copied into the mesh's buffers.
        private const int ItemVerts = TrailScratch * 2 + 4, ItemQuadAt = TrailScratch * 2;
        // MakeRoom keeps the bursts' flies within MaxBurstFlies; the build still stops at MaxItems
        private const int MaxItems = Bursts + MaxBurstFlies + MaxPlaced;
        private const int KindFlash = 0, KindFly = 1, KindPlaced = 2;

        /// <summary>Everything one item's geometry depends on (blittable: copied to the jobs in one block).</summary>
        private struct JobItem
        {
            public int Kind;
            /// <summary>Placed: the slot (its trail samples start at Slot * PlacedMaxSamples).</summary>
            public int Slot;
            public PyreFly Fly;
            /// <summary>Flash and fly: the burst's centre and flight; flash: Age is the burst's time.</summary>
            public Vector3 Centre;
            public float Radius, Age;
            // placed
            public Vector3 Position;
            public float Light, LightEndAge, PlacedAge, History, Step, DriftScale, PhaseY, TrailScale, Scale, HeroBoost, Size;
            /// <summary>Flash: the two palette numbers; placed: hue and seed.</summary>
            public float Hue, Seed;
            public int RingHead, RingCount;
        }

        /// <summary>
        /// Lane B202: whether <see cref="Build"/> runs as Burst jobs (the default) or as the managed reference build
        /// (<c>--pyre-smoke-managed</c>, for before/after costs from one player). Per instance, so the checks can build
        /// the same scene both ways.
        /// </summary>
        internal bool UseJobs { get; set; } = !GameSettings.Flag("pyre-smoke-managed");

        /// <summary>
        /// Lane B202 (<c>--pyre-smoke-verify</c>): every jobs build is followed by the managed one into the managed
        /// buffers and the two are compared (counts, and the largest difference of any vertex attribute), logged every
        /// 600 builds. For the live checks of every PyreSmoke user; it costs the managed build again.
        /// </summary>
        internal static bool Verify = GameSettings.Flag("pyre-smoke-verify");
        internal long VerifyBuilds { get; private set; }
        internal long VerifyCountMismatches { get; private set; }
        internal long VerifyFarVertices { get; private set; }
        internal float VerifyMaxDiff { get; private set; }

        private JobItem[] _items;
        private NativeArray<JobItem> _jItems;
        private NativeArray<PlacedSample> _jSamples;
        private NativeArray<float4> _jPlanes;
        private NativeArray<Vertex> _jScratch, _jVertices;
        private NativeArray<ushort> _jIndices;
        private NativeArray<float3> _jTrail, _jSide;
        private NativeArray<float> _jAges, _jLights, _jHalf;
        private NativeArray<int4> _jCounts, _jOffsets;
        private NativeArray<int> _jTotals;
        private bool _builtByJobs;

        private void EnsureJobBuffers()
        {
            if (_jItems.IsCreated) return;
            _items = new JobItem[MaxItems];
            const NativeArrayOptions U = NativeArrayOptions.UninitializedMemory;
            _jItems = new NativeArray<JobItem>(MaxItems, Allocator.Persistent, U);
            _jSamples = new NativeArray<PlacedSample>(MaxPlaced * PlacedMaxSamples, Allocator.Persistent, U);
            _jPlanes = new NativeArray<float4>(6, Allocator.Persistent);
            _jScratch = new NativeArray<Vertex>(MaxItems * ItemVerts, Allocator.Persistent, U);
            _jVertices = new NativeArray<Vertex>(MaxVertices, Allocator.Persistent, U);
            _jIndices = new NativeArray<ushort>(MaxIndices, Allocator.Persistent, U);
            _jTrail = new NativeArray<float3>(MaxItems * TrailScratch, Allocator.Persistent, U);
            _jSide = new NativeArray<float3>(MaxItems * TrailScratch, Allocator.Persistent, U);
            _jAges = new NativeArray<float>(MaxItems * TrailScratch, Allocator.Persistent, U);
            _jLights = new NativeArray<float>(MaxItems * TrailScratch, Allocator.Persistent, U);
            _jHalf = new NativeArray<float>(MaxItems * TrailScratch, Allocator.Persistent, U);
            _jCounts = new NativeArray<int4>(MaxItems, Allocator.Persistent, U);
            _jOffsets = new NativeArray<int4>(MaxItems, Allocator.Persistent, U);
            _jTotals = new NativeArray<int>(6, Allocator.Persistent);
        }

        private void DisposeJobBuffers()
        {
            if (!_jItems.IsCreated) return;
            _jItems.Dispose(); _jSamples.Dispose(); _jPlanes.Dispose(); _jScratch.Dispose(); _jVertices.Dispose();
            _jIndices.Dispose(); _jTrail.Dispose(); _jSide.Dispose(); _jAges.Dispose(); _jLights.Dispose(); _jHalf.Dispose();
            _jCounts.Dispose(); _jOffsets.Dispose(); _jTotals.Dispose();
            _items = null;
        }

        // the managed Build's items, in its order, handed to the jobs; the counts, lights and culled flies back
        private void BuildJobs(Camera camera)
        {
            EnsureJobBuffers();
            var eye = camera.transform;
            Vector3 eyeAt = eye.position, forward = eye.forward, right = eye.right, up = eye.up;
            float pxPerDist = ViewHeight(camera) / 540f;
            var items = _items;
            int count = 0;
            foreach (var b in _bursts)
            {
                if (b == null || !b.Active) continue;
                float time = (float)b.Time;
                if (count + 1 + b.Count > MaxItems) break;
                if (time < PyreFlight.Flash)
                {
                    ref var it = ref items[count++];
                    it.Kind = KindFlash; it.Centre = b.Centre; it.Radius = b.Radius; it.Age = time;
                    it.Hue = PyreFlight.Rand(b.Seed, 0, 50); it.Seed = PyreFlight.Rand(b.Seed, 0, 51);
                }
                for (int i = 0; i < b.Count; i++)
                {
                    float age = time - b.Flies[i].Delay;
                    if (age <= 0) continue;
                    ref var it = ref items[count++];
                    it.Kind = KindFly; it.Fly = b.Flies[i]; it.Centre = b.Centre; it.Radius = b.Radius; it.Age = age;
                }
            }
            bool placed = _placed != null && _placedActiveCount > 0;
            float minDepth = Mathf.Max(0.1f, camera.nearClipPlane * 0.5f);
            if (placed)
            {
                GeometryUtility.CalculateFrustumPlanes(camera, _frustum);
                for (int k = 0; k < 6; k++)
                {
                    var n = _frustum[k].normal;
                    _jPlanes[k] = new float4(n.x, n.y, n.z, _frustum[k].distance);
                }
                int end = 0;
                for (int i = 0; i < MaxPlaced && count < MaxItems; i++)
                {
                    ref readonly var s = ref _placed[i];
                    if (!s.Active) continue;
                    ref var it = ref items[count++];
                    it.Kind = KindPlaced; it.Slot = i;
                    it.Position = s.Position; it.Light = s.Light; it.LightEndAge = s.LightEndAge; it.PlacedAge = s.Age;
                    it.History = s.History; it.Step = s.Step; it.DriftScale = s.DriftScale; it.PhaseY = s.PhaseY;
                    it.TrailScale = s.TrailScale; it.Scale = s.Scale; it.HeroBoost = s.HeroBoost; it.Size = s.Size;
                    it.Hue = s.Hue; it.Seed = s.Seed; it.RingHead = s.RingHead; it.RingCount = s.RingCount;
                    end = i + 1;
                }
                NativeArray<PlacedSample>.Copy(_placedSamples, _jSamples, end * PlacedMaxSamples);
            }
            if (count == 0)
            {
                PlacedCulled = 0;
                return;
            }
            NativeArray<JobItem>.Copy(items, _jItems, count);
            var geometry = new GeometryJob
            {
                Items = _jItems, Samples = _jSamples, Planes = _jPlanes,
                EyeAt = eyeAt, Forward = forward, Right = right, Up = up,
                KindPlaced = PlacedKind, FarFade = FarFlyFade ? 1 : 0, PxPerDist = pxPerDist, MinDepth = minDepth, Near = camera.nearClipPlane,
                Scratch = _jScratch, Trail = _jTrail, Side = _jSide, Ages = _jAges, Lights = _jLights, Half = _jHalf,
                Counts = _jCounts,
            }.Schedule(count, 4);
            var layout = new LayoutJob { Count = count, Counts = _jCounts, Offsets = _jOffsets, Totals = _jTotals }.Schedule(geometry);
            new CopyJob { Counts = _jCounts, Offsets = _jOffsets, Scratch = _jScratch, Vertices = _jVertices, Indices = _jIndices }
                .Schedule(count, 16, layout).Complete();
            _vertexCount = _jTotals[0];
            _indexCount = _jTotals[1];
            _smokeIndexCount = _jTotals[4];
            _lightIndexCount = _jTotals[5];
            _flashIndexCount = _indexCount - _smokeIndexCount - _lightIndexCount;
            MostLights = Math.Max(MostLights, _jTotals[2]);
            PlacedCulled = placed ? _jTotals[3] : 0;
        }

        // --pyre-smoke-verify: the managed build of the same frame into the managed buffers, compared with the jobs'
        private void VerifyJobs(Camera camera)
        {
            int jv = _vertexCount, ji = _indexCount, js = _smokeIndexCount, jl = _lightIndexCount, jf = _flashIndexCount;
            int lights = MostLights, culled = PlacedCulled;
            _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
            BuildManaged(camera);
            VerifyBuilds++;
            if (_vertexCount != jv || _indexCount != ji || _smokeIndexCount != js || _lightIndexCount != jl || _flashIndexCount != jf || PlacedCulled != culled) VerifyCountMismatches++;
            else
            {
                float most = 0;
                for (int i = 0; i < jv; i++)
                {
                    float d = VertexDiff(_vertices[i], _jVertices[i]);
                    if (d > most) most = d;
                    if (d > 1e-3f) VerifyFarVertices++;
                }
                for (int i = 0; i < ji; i++) if (_indices[i] != _jIndices[i]) { VerifyCountMismatches++; break; }
                if (most > VerifyMaxDiff) VerifyMaxDiff = most;
            }
            _vertexCount = jv; _indexCount = ji; _smokeIndexCount = js; _lightIndexCount = jl; _flashIndexCount = jf;
            MostLights = Math.Max(lights, MostLights); PlacedCulled = culled;
            if (VerifyBuilds % 600 == 1)
                Debug.Log($"ffxu pyre-smoke verify: {VerifyBuilds} build(s), {VerifyCountMismatches} count/index mismatch(es), "
                    + $"{VerifyFarVertices} vertex(es) off by more than 1e-3, largest difference {VerifyMaxDiff:G4} ({jv} vertices now)");
        }

        /// <summary>
        /// Lane B202, for the live A/B pictures (<c>--fp-jobs-ab</c>): build the next frames with the jobs or the managed
        /// reference, and build again at the next camera even though nothing moved (a paused frame).
        /// </summary>
        internal void ForceBuild(bool jobs)
        {
            UseJobs = jobs;
            _meshDirty = true;
        }

        /// <summary>
        /// Lane B202 (<c>--fp-jobs-ab</c>): the same frame built both ways into the two buffers, compared; false when there
        /// is nothing to build or no camera has been seen yet. <paramref name="maxPixels"/> is the largest move of a
        /// vertex on the screen (the camera's own pixels), <paramref name="nearest"/> the screen point of the vertex
        /// nearest the camera (for a crop of the closest fly).
        /// </summary>
        internal bool CompareBuildsNow(out int vertices, out bool countsMatch, out float maxDiff, out float maxPixels, out Vector2 nearest)
        {
            vertices = 0; countsMatch = false; maxDiff = 0; maxPixels = 0; nearest = new Vector2(-1, -1);
            if (_builtCam == null || !HasAnyActive() || !Ready) return false;
            Hook();
            _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
            BuildJobs(_builtCam);
            int jv = _vertexCount, ji = _indexCount, js = _smokeIndexCount, jl = _lightIndexCount, jf = _flashIndexCount, culled = PlacedCulled;
            _vertexCount = _indexCount = _smokeIndexCount = _lightIndexCount = _flashIndexCount = 0;
            BuildManaged(_builtCam);
            vertices = jv;
            countsMatch = jv == _vertexCount && ji == _indexCount && js == _smokeIndexCount && jl == _lightIndexCount && jf == _flashIndexCount && culled == PlacedCulled;
            if (countsMatch)
            {
                var cam = _builtCam;
                Vector3 eye = cam.transform.position, forward = cam.transform.forward;
                float vh = ViewHeight(cam);
                float pxPerUnit = vh > 1e-4f ? cam.pixelHeight / vh : cam.pixelHeight / (2f * Mathf.Tan(0.5f * cam.fieldOfView * Mathf.Deg2Rad));
                float closest = float.MaxValue;
                for (int i = 0; i < jv; i++)
                {
                    maxDiff = Math.Max(maxDiff, VertexDiff(_vertices[i], _jVertices[i]));
                    var p = _vertices[i].Position;
                    float dist = Mathf.Max(1f, (p - eye).magnitude);
                    maxPixels = Math.Max(maxPixels, (_jVertices[i].Position - p).magnitude / dist * pxPerUnit);
                    float depth = Vector3.Dot(p - eye, forward);
                    if (depth > 0.5f && depth < closest)
                    {
                        var sp = cam.WorldToScreenPoint(p);
                        if (sp.x >= 0 && sp.y >= 0 && sp.x < cam.pixelWidth && sp.y < cam.pixelHeight) { closest = depth; nearest = new Vector2(sp.x, sp.y); }
                    }
                }
                for (int i = 0; i < ji; i++) if (_indices[i] != _jIndices[i]) { countsMatch = false; break; }
            }
            _meshDirty = true;
            return true;
        }

        /// <summary>
        /// Lane B202: the frame held (the game paused), a picture of the managed build and one of the Burst build, then
        /// the two meshes compared; logged as <c>ffxu pyre-smoke jobs A/B</c>. False, with its reason given to <paramref name="done"/>, when the
        /// meshes differ beyond half a pixel or 2 %. Used by every PyreSmoke self-test (field, death bursts, opening).
        /// </summary>
        internal static System.Collections.IEnumerator JobsAb(string stem, Action<bool, string> done)
        {
            if (!(EffectReplacements.Find(EffectReplacements.DeathKey) is PyreSmoke smoke)) { done(false, "no PyreSmoke"); yield break; }
            bool jobs = smoke.UseJobs;
            smoke.ForceBuild(false);
            for (int i = 0; i < 3; i++) yield return null;
            yield return AbShot(stem + "-managed.png");
            smoke.ForceBuild(true);
            for (int i = 0; i < 3; i++) yield return null;
            yield return AbShot(stem + "-jobs.png");
            string name = System.IO.Path.GetFileName(stem);
            if (smoke.CompareBuildsNow(out int verts, out bool same, out float diff, out float px, out var nearest))
            {
                string line = $"{name}: {verts} vertices, counts and indices {(same ? "match" : "DIFFER")}, largest attribute "
                    + $"difference {diff:G4}, largest move {px:G3} px, nearest fly at {nearest.x:F0},{nearest.y:F0} (from the bottom)";
                Debug.Log("ffxu pyre-smoke jobs A/B " + line);
                smoke.ForceBuild(jobs);
                yield return null;
                done(same && diff <= 2e-2f && px <= 0.5f, line);
            }
            else
            {
                Debug.Log($"ffxu pyre-smoke jobs A/B {name}: nothing to build");
                smoke.ForceBuild(jobs);
                yield return null;
                done(true, name + ": nothing to build");
            }
        }

        private static System.Collections.IEnumerator AbShot(string path)
        {
            yield return new WaitForEndOfFrame();
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            var rgb = new Texture2D(tex.width, tex.height, TextureFormat.RGB24, false);
            rgb.SetPixels32(tex.GetPixels32());
            rgb.Apply();
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path) ?? ".");
            System.IO.File.WriteAllBytes(path, rgb.EncodeToPNG());
            UnityEngine.Object.Destroy(rgb);
            UnityEngine.Object.Destroy(tex);
        }

        /// <summary>The largest difference of two vertices' attributes, relative to the larger magnitude where it is above 1.</summary>
        internal static float VertexDiffForTest(Vector3 p0, Vector4 a0, Vector4 b0, Vector2 c0, Vector3 p1, Vector4 a1, Vector4 b1, Vector2 c1) =>
            VertexDiff(new Vertex { Position = p0, A = a0, B = b0, C = c0 }, new Vertex { Position = p1, A = a1, B = b1, C = c1 });

        private static float VertexDiff(in Vertex x, in Vertex y)
        {
            float d = 0;
            d = Math.Max(d, Rel(x.Position.x, y.Position.x)); d = Math.Max(d, Rel(x.Position.y, y.Position.y)); d = Math.Max(d, Rel(x.Position.z, y.Position.z));
            d = Math.Max(d, Rel(x.A.x, y.A.x)); d = Math.Max(d, Rel(x.A.y, y.A.y)); d = Math.Max(d, Rel(x.A.z, y.A.z)); d = Math.Max(d, Rel(x.A.w, y.A.w));
            d = Math.Max(d, Rel(x.B.x, y.B.x)); d = Math.Max(d, Rel(x.B.y, y.B.y)); d = Math.Max(d, Rel(x.B.z, y.B.z)); d = Math.Max(d, Rel(x.B.w, y.B.w));
            d = Math.Max(d, Rel(x.C.x, y.C.x)); d = Math.Max(d, Rel(x.C.y, y.C.y));
            return d;
        }

        private static float Rel(float a, float b)
        {
            if (float.IsNaN(a) || float.IsNaN(b)) return float.IsNaN(a) && float.IsNaN(b) ? 0 : float.PositiveInfinity;
            if (a == b) return 0;
            return Math.Abs(a - b) / Math.Max(1f, Math.Max(Math.Abs(a), Math.Abs(b)));
        }

        // ---- the jobs ------------------------------------------------------------------------------------------------

        // Strict (no fused or reordered float maths) and Mathf's sin/cos/exp/atan2 (PyreSmokeMath): the same floats as the
        // managed reference, so a ribbon's ill-conditioned ends (two points a hair apart) and a paused frame come out
        // the same whether the editor runs this job compiled or not
        [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
        private struct GeometryJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<JobItem> Items;
            [ReadOnly] public NativeArray<PlacedSample> Samples;
            [ReadOnly] public NativeArray<float4> Planes;
            public float3 EyeAt, Forward, Right, Up;
            public float PxPerDist, MinDepth;
            // lane B581: the camera's near plane, for the near-camera fade
            public float Near;
            // lane B249: the placed fly's light-quad kind and the far-fly rule, copied in by the managed side (a static of the
            // jobs' math class would have Burst compile its constructor, and the rule reads the command line)
            public float KindPlaced;
            public int FarFade;
            [NativeDisableParallelForRestriction] public NativeArray<Vertex> Scratch;
            [NativeDisableParallelForRestriction] public NativeArray<float3> Trail, Side;
            [NativeDisableParallelForRestriction] public NativeArray<float> Ages, Lights, Half;
            public NativeArray<int4> Counts;

            public void Execute(int i)
            {
                var it = Items[i];
                int vb = i * ItemVerts, sb = i * TrailScratch;
                int4 c = int4.zero;
                if (it.Kind == KindFlash)
                {
                    float k = it.Age / PyreFlight.Flash;
                    // lane B581: never wider than FlashMaxHalfPx on the screen, and gone at the near plane
                    float depth = math.dot((float3)it.Centre - EyeAt, Forward);
                    float half = PyreSmokeMath.NearCap(it.Radius * (1.4f + 0.6f * k), MaxF(0.5f, depth), PxPerDist, PyreSmokeMath.FlashMaxHalfPx, out float dim);
                    Quad(vb + ItemQuadAt, it.Centre, half, new float4(0, 0, it.Age, 2), new float4(it.Hue, it.Seed, dim * PyreSmokeMath.NearFade(depth, Near), 0));
                    c.y = 2;
                }
                else if (it.Kind == KindFly)
                {
                    float age = it.Age;
                    int n = TrailAges(age, it.Fly.Life, sb);
                    if (n >= 2)
                    {
                        for (int k = 0; k < n; k++)
                        {
                            Trail[sb + k] = Smoke(it.Fly, it.Centre, it.Radius, Ages[sb + k], age);
                            Lights[sb + k] = Light(it.Fly, Ages[sb + k]);
                        }
                        Ribbon(n, age, PyreFlight.History, WidthScale(it.Radius), it.Fly.Hue, it.Fly.Seed, 3f, 7f, false, sb, vb);
                        c.x = n;
                    }
                    float light = Light(it.Fly, age);
                    if (!(light <= 0))
                    {
                        float3 head = Head(it.Fly, it.Centre, it.Radius, age);
                        float depth = math.dot(head - EyeAt, Forward);
                        light *= PyreSmokeMath.NearFade(depth, Near);
                        float dist = MaxF(0.5f, depth);
                        float px = dist * PxPerDist;
                        float share = it.Radius / MaxF(1e-3f, dist * PxPerDist * 540f);
                        float size = 32 * it.Fly.Size * Clamp(share / DesignFlight, 0.55f, 1.2f);
                        Quad(vb + ItemQuadAt, head, size * px, new float4(0, 0, age, 1), new float4(it.Fly.Hue, it.Fly.Seed, light, size));
                        c.y = 1; c.z = 1;
                    }
                }
                else if (!InView(it))
                {
                    c.w = 1;
                }
                else
                {
                    float3 pos = it.Position;
                    float depth = math.dot(pos - EyeAt, Forward);
                    float px = depth * PxPerDist;
                    bool headInFront = depth > MinDepth && Finite(pos) && px > 1e-6f;
                    float rawQuadPx = 0f;
                    float farWarm = 0f;
                    if (headInFront)
                    {
                        float worldRadius = 0.5f * it.Scale * it.HeroBoost;
                        float vanillaPx = worldRadius / px;
                        rawQuadPx = vanillaPx * 4.4f * it.Size;
                        farWarm = PyreSmokeMath.FarWarmth(rawQuadPx / PyreSmokeMath.FarWarmthFloorPx, FarFade != 0);
                    }
                    int n = GatherPlaced(it, sb, out bool anyInFront, out float maxLight);
                    if (n >= 2 && anyInFront && maxLight > 1e-4f)
                    {
                        Ribbon(n, it.PlacedAge, it.History, it.TrailScale, it.Hue, it.Seed, 1.6f, 4.2f, true, sb, vb, farWarm);
                        c.x = n;
                    }
                    if (it.Light > 0.002f && headInFront)
                    {
                        PyreSmokeMath.PlacedGlow(rawQuadPx, it.Size, FarFade != 0, out float quadPx, out float extent);
                        Quad(vb + ItemQuadAt, pos, quadPx * px, new float4(0, 0, it.PlacedAge, KindPlaced), new float4(it.Hue, it.Seed, it.Light * PyreSmokeMath.NearFade(depth, Near), extent), farWarm);
                        c.y = 1; c.z = 1;
                    }
                }
                Counts[i] = c;
            }

            private void Quad(int v, float3 at, float half, float4 a, float4 b, float farWarm = 0f)
            {
                float ys = LightQuadYScale(a.w, b.w);
                var cc = new Vector2(0f, farWarm);
                for (int k = 0; k < 4; k++)
                {
                    float x = k == 0 || k == 3 ? -1 : 1, y = (k < 2 ? -1 : 1) * ys;
                    Scratch[v + k] = new Vertex { Position = at + half * (x * Right + y * Up), A = new Vector4(x, y, a.z, a.w), B = b, C = cc };
                }
            }

            // PyreFlight.TrailAges into the item's ages (at most TrailScratch, as the managed build's scratch)
            private int TrailAges(float age, float life, int sb)
            {
                float newest = MinF(age, life), oldest = MaxF(0, age - PyreFlight.History);
                if (newest <= oldest) return 0;
                int n = 0;
                Ages[sb + n++] = newest;
                long k = (long)math.floor((double)(newest / PyreFlight.Step) - 1e-4);
                const float room = PyreFlight.Step * 1e-3f;
                for (; k >= 0 && n < TrailScratch - 1; k--)
                {
                    float t = k * PyreFlight.Step;
                    if (t <= oldest + room) break;
                    if (t < newest - room) Ages[sb + n++] = t;
                }
                Ages[sb + n++] = oldest;
                return n;
            }

            private static float3 Head(in PyreFly f, float3 centre, float radius, float age)
            {
                float t = age > 0f ? age : 0f;
                float theta = f.Theta0 + f.Omega * t + 0.4f * (Sin(1.3f * t + f.Phase.x) - f.SinPhaseX);
                float rho = f.Rho0 + radius * (f.Kick * (1f - Exp(-t * (1f / 0.3f))) + 0.17f * t);
                float y = f.Start.y + radius * (f.Rise * t + 0.2f * t * t);
                float wFrac = t < 0.6f ? t * (1f / 0.6f) : 1f;
                float wander = radius * 0.24f * wFrac;
                float cFrac = t < 0.5f ? t * 2f : 1f;
                float coil = radius * 0.2f * cFrac;
                float phi = f.Phase.z + f.PhiRate * t;
                return new float3(
                    centre.x + rho * Cos(theta) + wander * Sin(f.Rate.x * t + f.Phase.x) + coil * Cos(phi),
                    y + wander * 0.6f * Sin(f.Rate.y * t + f.Phase.y) + coil * 0.35f * Sin(phi * 0.5f),
                    centre.z + rho * Sin(theta) + wander * Sin(f.Rate.z * t + f.Phase.z) + coil * Sin(phi));
            }

            private static float3 Smoke(in PyreFly f, float3 centre, float radius, float made, float age)
            {
                float3 at = Head(f, centre, radius, made);
                float since = MaxF(0, age - made);
                float a = 2.1f * made + f.Phase.y;
                return at + radius * since * new float3(0.12f * Sin(a), 0.22f, 0.12f * Cos(a));
            }

            private static float Light(in PyreFly f, float age)
            {
                if (age < 0 || age > f.Life) return 0;
                float rise = Clamp01(age / 0.35f), fall = Clamp01((f.Life - age) / 1.6f);
                return rise * rise * (3 - 2 * rise) * fall * fall * (3 - 2 * fall);
            }

            private static float WidthScale(float flight) => flight <= 12f ? flight : 12f + MinF(2.5f, (flight - 12f) * 0.1f);

            private static float3 Drift(float3 pos, float madeAge, float curAge, float driftScale, float phaseY)
            {
                float since = MaxF(0f, curAge - madeAge);
                float a = 2.1f * madeAge + phaseY;
                return pos + driftScale * since * new float3(0.12f * Sin(a), 0.22f, 0.12f * Cos(a));
            }

            // PyreSmoke.PlacedInView
            private bool InView(in JobItem s)
            {
                float3 pos = s.Position;
                if (!Finite(pos)) return false;
                float3 min = pos, max = pos;
                int baseIdx = s.Slot * PlacedMaxSamples;
                for (int r = 0; r < s.RingCount; r++)
                {
                    int ri = (s.RingHead - r + PlacedMaxSamples) % PlacedMaxSamples;
                    float3 p = Samples[baseIdx + ri].Position;
                    if (!Finite(p)) break;
                    min = new float3(MinF(min.x, p.x), MinF(min.y, p.y), MinF(min.z, p.z));
                    max = new float3(MaxF(max.x, p.x), MaxF(max.y, p.y), MaxF(max.z, p.z));
                }
                float3 centre = 0.5f * (min + max), extents = 0.5f * (max - min);
                float far = MaxF(0.5f, math.dot(centre - EyeAt, Forward) + math.length(extents));
                float grow = s.DriftScale * s.History * 0.3f + s.TrailScale * 0.3f + 48f * PxPerDist * far + 0.5f;
                extents += new float3(grow, grow, grow);
                for (int k = 0; k < 6; k++)
                {
                    float4 pl = Planes[k];
                    float dist = math.dot(pl.xyz, centre) + pl.w;
                    float radius = math.dot(math.abs(pl.xyz), extents);
                    if (dist + radius < 0) return false;
                }
                return true;
            }

            // PyreSmoke.BuildPlacedTrail's walk of the ring: the trail's points, ages and lights into the item's scratch
            private int GatherPlaced(in JobItem s, int sb, out bool anyInFront, out float maxLight)
            {
                anyInFront = false; maxLight = 0;
                float newestAge = s.LightEndAge >= 0f ? s.LightEndAge : s.PlacedAge;
                float oldestAge = MaxF(0f, s.PlacedAge - s.History);
                if (newestAge <= oldestAge + 1e-5f || s.RingCount <= 0) return 0;
                int baseIdx = s.Slot * PlacedMaxSamples;
                float room = s.Step * 1e-3f;
                int n = 0;
                float3 newerRawPos = s.Position;
                if (!Finite(newerRawPos)) return 0;
                float newerAge = newestAge;
                float newerLight = s.LightEndAge >= 0f ? 0f : s.Light;
                float3 p0 = Drift(newerRawPos, newerAge, s.PlacedAge, s.DriftScale, s.PhaseY);
                Put(sb, n++, p0, newerAge, newerLight);
                anyInFront = math.dot(p0 - EyeAt, Forward) > MinDepth;
                maxLight = newerLight;
                bool closedTail = false;
                int lastValidRingIdx = -1;
                for (int r = 0; r < s.RingCount; r++)
                {
                    int ri = (s.RingHead - r + PlacedMaxSamples) % PlacedMaxSamples;
                    var smp = Samples[baseIdx + ri];
                    float3 sp = smp.Position;
                    if (!Finite(sp)) { closedTail = true; break; }
                    if (smp.Age >= newestAge - room) continue;
                    if (smp.Age <= oldestAge + room)
                    {
                        float denom = newerAge - smp.Age;
                        float t = denom > 1e-6f ? Clamp01((oldestAge - smp.Age) / denom) : 0f;
                        float3 rawTail = sp + (newerRawPos - sp) * t;
                        float tailLight = smp.Light + (newerLight - smp.Light) * t;
                        float3 pt = Drift(rawTail, oldestAge, s.PlacedAge, s.DriftScale, s.PhaseY);
                        Put(sb, n++, pt, oldestAge, tailLight);
                        if (math.dot(pt - EyeAt, Forward) > MinDepth) anyInFront = true;
                        if (tailLight > maxLight) maxLight = tailLight;
                        closedTail = true;
                        break;
                    }
                    float3 q = Drift(sp, smp.Age, s.PlacedAge, s.DriftScale, s.PhaseY);
                    Put(sb, n++, q, smp.Age, smp.Light);
                    if (math.dot(q - EyeAt, Forward) > MinDepth) anyInFront = true;
                    if (smp.Light > maxLight) maxLight = smp.Light;
                    if (n < PlacedMaxSamples)
                    {
                        newerRawPos = sp; newerAge = smp.Age; newerLight = smp.Light; lastValidRingIdx = ri;
                    }
                    else
                    {
                        // ring reached max samples before oldestAge: the tail closes at this sample
                        closedTail = true;
                        break;
                    }
                }
                if (!closedTail && n < PlacedMaxSamples && s.RingCount > 0)
                {
                    int oldestRi = (s.RingHead - (s.RingCount - 1) + PlacedMaxSamples) % PlacedMaxSamples;
                    if (oldestRi != lastValidRingIdx)
                    {
                        var smp = Samples[baseIdx + oldestRi];
                        float3 sp = smp.Position;
                        if (smp.Age < Ages[sb + n - 1] - room && Finite(sp))
                        {
                            float3 q = Drift(sp, smp.Age, s.PlacedAge, s.DriftScale, s.PhaseY);
                            Put(sb, n++, q, smp.Age, smp.Light);
                            if (math.dot(q - EyeAt, Forward) > MinDepth) anyInFront = true;
                            if (smp.Light > maxLight) maxLight = smp.Light;
                        }
                    }
                }
                return n;
            }

            private void Put(int sb, int n, float3 p, float age, float light)
            {
                Trail[sb + n] = p; Ages[sb + n] = age; Lights[sb + n] = light;
            }

            // PyreSmoke.EmitRibbon into the item's scratch vertices (from vb)
            private void Ribbon(int n, float age, float history, float widthScale, float hue, float seed, float minPxHead,
                float minPxTail, bool attenuate, int sb, int vb, float farWarm = 0f)
            {
                float invHistory = 1f / history;
                float3 lastSide = float3.zero;
                for (int i = 0; i < n; i++)
                {
                    float3 p = Trail[sb + i];
                    float3 along = Trail[sb + (i > 0 ? i - 1 : 0)] - Trail[sb + (i < n - 1 ? i + 1 : n - 1)];
                    float3 view = p - EyeAt;
                    float3 side = math.cross(along, view);
                    float sqrLen = math.lengthsq(side);
                    if (sqrLen > 1e-12f) side *= 1f / math.sqrt(sqrLen);
                    else side = NonZero(lastSide) ? lastSide : Normalized(math.cross(new float3(0, 1, 0), view));
                    if (NonZero(lastSide) && math.dot(side, lastSide) < 0f) side = -side;
                    lastSide = side;
                    Side[sb + i] = side;
                    float share = Clamp01((age - Ages[sb + i]) * invHistory);
                    float sr = math.sqrt(share);
                    float half = widthScale * (0.035f + 0.24f * (sr * math.sqrt(sr)));
                    if (i > 0 && i < n - 1)
                    {
                        float viewSqr = math.lengthsq(view);
                        if (viewSqr > 1e-10f)
                        {
                            float invViewSqr = 1f / viewSqr;
                            float3 s0 = p - Trail[sb + i - 1];
                            float3 s1 = Trail[sb + i + 1] - p;
                            float3 d0 = s0 - view * (math.dot(s0, view) * invViewSqr);
                            float3 d1 = s1 - view * (math.dot(s1, view) * invViewSqr);
                            float l0 = math.length(d0), l1 = math.length(d1);
                            float least = PyreSmokeMath.TurnMinSegment(math.length(p));
                            if (l0 > least && l1 > least)
                            {
                                float3 u0 = d0 / l0, u1 = d1 / l1;
                                float turn = Atan2(math.length(math.cross(u0, u1)), math.dot(u0, u1));
                                if (turn > 1e-3f) half = MinF(half, 0.3f * (l0 + l1) / turn);
                            }
                        }
                    }
                    Half[sb + i] = half;
                }
                for (int i = 1; i < n; i++) Half[sb + i] = MinF(Half[sb + i], Half[sb + i - 1] * 1.35f);
                for (int i = n - 2; i >= 0; i--) Half[sb + i] = MinF(Half[sb + i], Half[sb + i + 1] * 1.35f);
                float3 before = Side[sb];
                for (int i = 1; i < n - 1; i++)
                {
                    float3 here = Side[sb + i];
                    float3 mean = before + 2f * here + Side[sb + i + 1];
                    float mSqr = math.lengthsq(mean);
                    Side[sb + i] = mSqr > 1e-8f ? mean * (1f / math.sqrt(mSqr)) : here;
                    before = here;
                }
                for (int i = 0; i < n; i++)
                {
                    float3 p = Trail[sb + i];
                    float3 view = p - EyeAt;
                    float share = Clamp01((age - Ages[sb + i]) * invHistory);
                    float depth = math.dot(view, Forward);
                    float dist = MaxF(0.5f, depth);
                    float half = MaxF(Half[sb + i], (minPxHead + minPxTail * math.sqrt(share)) * dist * PxPerDist);
                    // lane B581: no wider than NearMaxHalfPx on the screen (its light drops with the width cut), and
                    // gone at the near plane
                    half = PyreSmokeMath.NearCap(half, dist, PxPerDist, PyreSmokeMath.NearMaxHalfPx, out float nearDim);
                    float3 side = Side[sb + i];
                    var a = new Vector4(-half, share, Ages[sb + i], 0);
                    // lane B249: a placed fly's trail keeps its few pixels at any distance; its light follows the width it has
                    float floorPx = (minPxHead + minPxTail * math.sqrt(share)) * dist * PxPerDist;
                    float light = Lights[sb + i];
                    if (attenuate && FarFade != 0 && Half[sb + i] < floorPx) light *= Half[sb + i] / floorPx;
                    light *= nearDim * PyreSmokeMath.NearFade(depth, Near);
                    var bb = new Vector4(hue, seed, light, half);
                    int i0 = i > 0 ? i - 1 : 0, i1 = i < n - 1 ? i + 1 : n - 1;
                    float3 delta = Trail[sb + i0] - Trail[sb + i1];
                    float viewSqr = math.lengthsq(view);
                    float span = viewSqr > 1e-10f
                        ? math.length(delta - view * (math.dot(delta, view) / viewSqr))
                        : math.length(delta);
                    float ageSpan = math.abs(Ages[sb + i0] - Ages[sb + i1]);
                    var cc = new Vector2(ageSpan / MaxF(span, 1e-4f * (1f + ageSpan)), farWarm);
                    Scratch[vb + 2 * i] = new Vertex { Position = p - side * half, A = a, B = bb, C = cc };
                    a.x = half;
                    Scratch[vb + 2 * i + 1] = new Vertex { Position = p + side * half, A = a, B = bb, C = cc };
                }
            }
        }

        // the items in order, with the managed build's room checks: each one's place in the mesh, and the totals
        [BurstCompile]
        private struct LayoutJob : IJob
        {
            public int Count;
            [ReadOnly] public NativeArray<int4> Counts;
            public NativeArray<int4> Offsets;
            public NativeArray<int> Totals;

            public void Execute()
            {
                int v = 0, x = 0, sx = 0, lx = 0, fx = 0, lights = 0, culled = 0;
                for (int i = 0; i < Count; i++)
                {
                    int4 c = Counts[i], o = new int4(-1, -1, -1, -1);
                    int n = c.x;
                    if (n >= 2 && !(v + 2 * n > MaxVertices || x + 6 * (n - 1) > MaxIndices))
                    {
                        o.x = v; o.y = sx; v += 2 * n; sx += 6 * (n - 1); x += 6 * (n - 1);
                    }
                    if (c.y != 0 && !(v + 4 > MaxVertices || x + 6 > MaxIndices))
                    {
                        o.z = v;
                        if (c.y == 2) { o.w = fx; fx += 6; }
                        else { o.w = lx; lx += 6; }
                        v += 4; x += 6;
                    }
                    lights += c.z; culled += c.w;
                    Offsets[i] = o;
                }
                int flashBase = sx + lx;
                for (int i = 0; i < Count; i++)
                {
                    int4 o = Offsets[i];
                    if (o.z >= 0)
                    {
                        o.w += Counts[i].y == 2 ? flashBase : sx;
                        Offsets[i] = o;
                    }
                }
                Totals[0] = v; Totals[1] = x; Totals[2] = lights; Totals[3] = culled; Totals[4] = sx; Totals[5] = lx;
            }
        }

        // each item's vertices to its place, and its ribbon's and quad's triangles
        [BurstCompile]
        private struct CopyJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<int4> Counts, Offsets;
            [ReadOnly] public NativeArray<Vertex> Scratch;
            [NativeDisableParallelForRestriction] public NativeArray<Vertex> Vertices;
            [NativeDisableParallelForRestriction] public NativeArray<ushort> Indices;

            public void Execute(int i)
            {
                int4 o = Offsets[i];
                int vb = i * ItemVerts;
                if (o.x >= 0)
                {
                    int n = Counts[i].x, first = o.x, x = o.y;
                    for (int k = 0; k < 2 * n; k++) Vertices[first + k] = Scratch[vb + k];
                    for (int k = 0; k < n - 1; k++)
                    {
                        int v = first + 2 * k;
                        Indices[x++] = (ushort)v; Indices[x++] = (ushort)(v + 1); Indices[x++] = (ushort)(v + 3);
                        Indices[x++] = (ushort)v; Indices[x++] = (ushort)(v + 3); Indices[x++] = (ushort)(v + 2);
                    }
                }
                if (o.z >= 0)
                {
                    int v = o.z, x = o.w;
                    for (int k = 0; k < 4; k++) Vertices[v + k] = Scratch[vb + ItemQuadAt + k];
                    Indices[x++] = (ushort)v; Indices[x++] = (ushort)(v + 1); Indices[x++] = (ushort)(v + 2);
                    Indices[x++] = (ushort)v; Indices[x++] = (ushort)(v + 2); Indices[x++] = (ushort)(v + 3);
                }
            }
        }

    }

    /// <summary>
    /// Lane B202: Mathf's rules for the Burst jobs (a NaN falls through them the same way), in a class with no static
    /// fields, so Burst never runs PyreSmoke's static constructor.
    /// </summary>
    internal static class PyreSmokeMath
    {
        // Mathf.Sin and the rest: the double function rounded to float
        internal static float Sin(float x) => (float)math.sin((double)x);
        internal static float Cos(float x) => (float)math.cos((double)x);
        internal static float Exp(float x) => (float)math.exp((double)x);
        internal static float Atan2(float y, float x) => (float)math.atan2((double)y, (double)x);
        internal static float MaxF(float a, float b) => a > b ? a : b;
        internal static float MinF(float a, float b) => a < b ? a : b;
        internal static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
        internal static float Clamp(float v, float min, float max) => v < min ? min : v > max ? max : v;
        internal static bool Finite(float3 v) => math.all(math.isfinite(v));
        // Vector3's != Vector3.zero (its squared length at least 1e-10) and .normalized (zero below 1e-5 long)
        internal static bool NonZero(float3 v) => !(math.lengthsq(v) < 9.99999944E-11f);
        internal static float3 Normalized(float3 v)
        {
            float mag = math.length(v);
            return mag > 1E-05f ? v / mag : float3.zero;
        }
        /// <summary>
        /// Light quads (FragLight): past <see cref="LightQuadReach"/> px of 540 from the centre every term but the level
        /// streak is under 0.25/255 (the corona, exp(-r/6) * 0.18 at r = 36 / 1.1, is 7.7e-4), so the quad's height stops
        /// there. The streak runs along x and is still ~3/255 at 29 px, so the width stays (review fix: the lane's 29 px
        /// square cap ended the streak with a hard edge and the corona at ~0.7/255).
        /// </summary>
        internal const float LightQuadReach = 36f;

        /// <summary>Screen glow size floor (px of 540) below which the B249 far-fly fade and B262 far warmth engage.</summary>
        internal const float FarGlowFloorPx = 13f;

        /// <summary>
        /// Lane B249: a placed field fly's light quad and glow scale, in px of 540. Near, as ever (the quad 4.4 times
        /// the card, 13..34 px; the scale 20..32). Farther the quad was held at 13 px with all its light, so a far fly
        /// drew as big and as bright as a near one; now the quad is the card's own size (never under 1.5 px, so the
        /// raster always keeps it) and the glow shrinks with it, as the game's own card does.
        /// </summary>
        internal static void PlacedGlow(float quadPx, float size, bool farFlyFade, out float halfPx, out float extent)
        {
            if (!farFlyFade)
            {
                halfPx = Mathf.Clamp(quadPx, FarGlowFloorPx, 34f);
                extent = Mathf.Clamp(halfPx / Mathf.Max(0.6f, size), 20f, 32f);
                return;
            }
            halfPx = Mathf.Clamp(quadPx, 1.5f, 34f);
            extent = Mathf.Clamp(Mathf.Clamp(quadPx, FarGlowFloorPx, 34f) / Mathf.Max(0.6f, size), 20f, 32f);
        }

        internal const float FarWarmthFloorPx = FarGlowFloorPx;
        internal const float MaxFarWarmth = 0.85f;

        /// <summary>
        /// Lane B262 / B269: how strongly a distant placed field pyrefly warms toward the game's golden-green hue
        /// (0 for near and mid flies where <paramref name="sizeShare"/> &gt;= 1, death bursts, and when
        /// <paramref name="farFlyFade"/> is off). <paramref name="sizeShare"/> is the fly's un-floored screen glow size
        /// over <see cref="FarWarmthFloorPx"/> (aligned to <see cref="FarGlowFloorPx"/> so warmth engages only where
        /// the far-fly fade does), computed once per placed fly and shared by its light quad and trail ribbon so
        /// unfaded flies keep the exact palette.
        /// </summary>
        internal static float FarWarmth(float sizeShare, bool farFlyFade)
        {
            if (!farFlyFade || !(sizeShare < 1f)) return 0f;
            float t = Clamp01(1f - sizeShare);
            return MaxFarWarmth * t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Lane B581 (owner 2026-12-20, close-ups "jank"): the widest a pyrefly's smoke ribbon may be on the screen, as a
        /// half-width in px of a 540-line picture. A trail's width is in world units, so one passing close to the camera
        /// (more so in a narrow close-up shot) spread into a haze over the whole frame. Past this the ribbon keeps this
        /// width and its light drops by the same ratio (<see cref="NearCap"/>). A death seen from a battle's own camera
        /// stays under it.
        /// </summary>
        internal const float NearMaxHalfPx = 80f;
        /// <summary>Lane B581: the same for the death's flash at the body's centre (half-size, px of 540).</summary>
        internal const float FlashMaxHalfPx = 160f;
        /// <summary>Lane B581: lights fade in from the near plane to this many times its distance (no pop at the plane).</summary>
        internal const float NearFadeFrom = 2f;

        /// <summary>
        /// Lane B581: <paramref name="half"/> (world units, at <paramref name="dist"/> from the eye) held to at most
        /// <paramref name="maxPx"/> px of 540 on the screen; <paramref name="dim"/> is the share of the light kept (the
        /// capped width over the asked one, 1 under the cap). A NaN passes through unchanged.
        /// </summary>
        internal static float NearCap(float half, float dist, float pxPerDist, float maxPx, out float dim)
        {
            float most = maxPx * dist * pxPerDist;
            if (!(half > most) || !(most > 0f)) { dim = 1f; return half; }
            dim = most / half;
            return most;
        }

        /// <summary>
        /// Lane B581: how much of a light at <paramref name="depth"/> along the view is kept: none at or before the near
        /// plane, all from <see cref="NearFadeFrom"/> times its distance, smooth between (and none for a NaN depth).
        /// </summary>
        internal static float NearFade(float depth, float near)
        {
            if (!(depth > near)) return 0f;
            float far = near * NearFadeFrom;
            if (!(far > near) || depth >= far) return 1f;
            float t = (depth - near) / (far - near);
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Lane B581: the shortest trail segment whose direction counts for the turn cap, at <paramref name="distFromOrigin"/>
        /// from the world origin. A shorter one (a tail tip a few ten-thousandths of a second long) is float rounding more
        /// than direction: its turn, and the width cap from it, came out differently in the jobs and managed builds (0.55 px
        /// at a 124-fly burst's tail tip). About 1000 float steps at that distance; under a millimetre near the origin.
        /// </summary>
        internal static float TurnMinSegment(float distFromOrigin) => 1e-5f + 1e-4f * distFromOrigin;

        internal static float LightQuadYScale(float kind, float extent)
            => kind > 0.5f && kind < 1.5f && extent > LightQuadReach ? LightQuadReach / extent : 1f;
    }
}
