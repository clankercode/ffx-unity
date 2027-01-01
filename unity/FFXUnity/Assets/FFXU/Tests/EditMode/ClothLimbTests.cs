// FFXU (lane B620, auron-arm-and-jacket-tails): a limb is not cloth, and cloth keeps off the whole limb. Owner reports
// 1724_omeg00 and 1725_omeg00: walking as Auron, the arm tucked in his coat hung at his hip, and his coat's tails went
// through his calves. The synthetic tests go through the calls the walker makes (CreateRetargeted, Prepare); the census
// measures the real models (FFXU_HD_CENSUS_DIR, as ClothFallbackTests).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Effects;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothLimbTests
    {
        private readonly List<UnityEngine.Object> _made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in _made) if (o != null) UnityEngine.Object.DestroyImmediate(o);
            _made.Clear();
            ClothFallback.ClearCaches();
            ModelRetarget.ClearCache();
            HighDetailClothRetarget.ClearCache();
            RigMaps.ResetForTest();
        }

        // ---- the tucked arm --------------------------------------------------------------------------------------------

        private sealed class View : ClassicRigView, IRigView
        {
            public readonly Dictionary<string, Transform> Map = new Dictionary<string, Transform>();
            public View(GameObject root) : base(root) { }
            Transform? IRigView.Bone(string name) => Map.TryGetValue(name, out var t) ? t : null;
        }

        private sealed class Model
        {
            public GameObject Root = null!;
            public readonly List<Transform> Bones = new List<Transform>();
            public readonly Dictionary<string, Transform> ByName = new Dictionary<string, Transform>();
            public List<ClassicLibrary.Part> Parts = null!;
            public StateView3D.BoneDriver Driver = null!;
            public RetargetRig Rig = null!;
            public View View = null!;
            public RigMap Map = null!;

            public Transform Node(string key, Transform? parent, Vector3 local)
            {
                var go = new GameObject("SkeletonNode_" + Bones.Count);
                go.transform.SetParent(parent != null ? parent : Root.transform, false);
                go.transform.localPosition = local;
                Bones.Add(go.transform);
                ByName[key] = go.transform;
                return go.transform;
            }

            public int Index(string key) => Bones.IndexOf(ByName[key]);
        }

        /// <summary>
        /// A body whose left shoulder carries a run of four bones no canonical name maps, a strap of cloth skinned to the
        /// second (Auron's c103 163-166 and his coat's strap on 164). <paramref name="hand"/>: the last carries a hand of two
        /// fingers, skinned as body. <paramref name="sleeve"/>: the fingers carry cloth too, a garment that branches.
        /// </summary>
        private Model Shoulder(bool hand, bool sleeve = false)
        {
            var m = new Model { Root = new GameObject("b620-body") };
            _made.Add(m.Root);
            var hips = m.Node(CanonicalRig.Hips, null, new Vector3(0f, 9f, 0f));
            var spine = m.Node(CanonicalRig.Spine, hips, new Vector3(0f, 1.5f, 0f));
            var chest = m.Node(CanonicalRig.Chest, spine, new Vector3(0f, 1.5f, 0f));
            var neck = m.Node(CanonicalRig.Neck, chest, new Vector3(0f, 1f, 0f));
            m.Node(CanonicalRig.Head, neck, new Vector3(0f, 0.5f, 0f));
            foreach (var (side, sx) in new[] { ("Left", -1f), ("Right", 1f) })
            {
                var ua = m.Node(side + "UpperArm", chest, new Vector3(1.5f * sx, 0.3f, 0f));
                var la = m.Node(side + "LowerArm", ua, new Vector3(0.4f * sx, -2.5f, 0f));
                m.Node(side + "Hand", la, new Vector3(0.1f * sx, -2.4f, 0f));
                var ul = m.Node(side + "UpperLeg", hips, new Vector3(0.66f * sx, -0.3f, 0f));
                var ll = m.Node(side + "LowerLeg", ul, new Vector3(0f, -4f, 0f));
                var foot = m.Node(side + "Foot", ll, new Vector3(0f, -4.2f, 0f));
                m.Node(side + "Toes", foot, new Vector3(0f, -0.4f, -1.1f));
            }
            // the tucked arm: out to the shoulder, down the upper arm, across the chest to the hand
            var t0 = m.Node("tucked0", chest, new Vector3(-0.5f, 0.3f, 0f));
            var t1 = m.Node("tucked1", t0, new Vector3(-1f, 0f, 0f));
            var t2 = m.Node("tucked2", t1, new Vector3(-0.3f, -2f, -0.3f));
            var t3 = m.Node("tucked3", t2, new Vector3(1.4f, 0.4f, -1f));
            if (hand)
            {
                var palm = m.Node("palm", t3, new Vector3(0.5f, 0.1f, -0.2f));
                m.Node("finger0", palm, new Vector3(0.3f, 0.1f, 0f));
                m.Node("finger1", palm, new Vector3(0.3f, -0.1f, 0f));
            }

            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            List<int> Patch(params string[] keys)
            {
                var tris = new List<int>();
                foreach (string key in keys)
                    for (int k = 0; k < 3; k++)
                    {
                        tris.Add(verts.Count);
                        verts.Add(m.ByName[key].position + Quaternion.Euler(0f, 120f * k, 0f) * new Vector3(0.2f, 0f, 0f));
                        weights.Add(new BoneWeight { boneIndex0 = m.Index(key), weight0 = 1f });
                    }
                return tris;
            }
            var body = hand ? Patch(CanonicalRig.Chest, "tucked1", "tucked2", "palm", "finger0", "finger1") : Patch(CanonicalRig.Chest);
            var cloth = sleeve ? Patch("tucked1", "finger0", "finger1") : Patch("tucked1");
            var mesh = new Mesh { name = "b620-skin", subMeshCount = 2 };
            _made.Add(mesh);
            mesh.SetVertices(verts);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = m.Bones.ConvertAll(b => b.worldToLocalMatrix * m.Root.transform.localToWorldMatrix).ToArray();
            mesh.SetTriangles(body, 0);
            mesh.SetTriangles(cloth, 1);
            var skin = new GameObject("skin");
            skin.transform.SetParent(m.Root.transform, false);
            var smr = skin.AddComponent<SkinnedMeshRenderer>();
            smr.bones = m.Bones.ToArray();
            smr.sharedMesh = mesh;
            var inst = new ClassicLibrary.Instance(m.Root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, mesh, default, 0, 0, clothSubmeshes: new[] { false, true }));
            m.Parts = inst.Parts;
            m.Driver = new StateView3D.BoneDriver(inst);
            m.Rig = RetargetRig.IdentityOf(m.Driver.Descs, Quaternion.identity)!;
            m.View = new View(m.Root);
            for (int i = 0; i < m.Rig.Bones.Length; i++) m.Rig.Bones[i].Slot = -1;
            foreach (string name in CanonicalRig.PersonBones)
                if (m.ByName.TryGetValue(name, out var t))
                {
                    m.View.Map[name] = t;
                    m.Rig.Bones[m.Index(name)].Slot = 0;
                    m.Rig.ByName[name] = m.Index(name);
                }
            var mapped = new List<RigMap.Bone>();
            foreach (string name in CanonicalRig.PersonRequired)
            {
                var p = m.ByName[name].position;
                mapped.Add(new RigMap.Bone(name, m.Driver.Descs[m.Index(name)].Element, new Vector3(p.x, -p.y, p.z), Quaternion.identity));
            }
            m.Map = RigMap.Create("c103", RigKind.Person, "test", m.Bones.Count, 14.5f, 0f, 9f, mapped.ToArray(),
                Array.Empty<RigMap.Chain>(), Array.Empty<RigMap.Socket>(), out string error)!;
            Assert.IsNotNull(m.Map, error);
            return m;
        }

        /// <summary>The largest turn (degrees) the walker's chains give any bone of the run over a stand and a walk.</summary>
        private static float Swing(Model m, out int chains)
        {
            var driver = ClothChainDriver.CreateRetargeted(m.Driver, "c001", "c103", m.Map, m.Rig, m.Parts, m.View);
            chains = driver?.ChainCount ?? 0;
            var run = new[] { "tucked0", "tucked1", "tucked2", "tucked3" };
            var posed = Array.ConvertAll(run, k => m.ByName[k].localRotation);
            float most = 0f;
            const float dt = 1f / 60f;
            for (int f = 0; f < 240; f++)
            {
                if (f >= 120)
                {
                    m.ByName[CanonicalRig.Hips].localPosition += new Vector3(0f, 0f, -6f * dt);
                    m.ByName[CanonicalRig.Chest].localRotation = Quaternion.Euler(0f, 8f * Mathf.Sin(f * 0.2f), 0f);
                }
                driver?.Tick(null, 0, dt, 1f, cut: f == 0, null, m.Root.transform);
                for (int i = 0; i < run.Length; i++) most = Mathf.Max(most, Quaternion.Angle(posed[i], m.ByName[run[i]].localRotation));
            }
            return most;
        }

        /// <summary>
        /// Owner report 1724_omeg00: "auron's arm is not correct in the walking/idle/standing animations when used as a
        /// character", and right on the other player's figure, which has no cloth driver. His tucked arm is on bones no
        /// canonical name maps and a strap of his coat is skinned to its shoulder, so the walker took the arm for a strip of
        /// cloth (B483) and hung it: the hand came out of the coat at his hip, whatever his own clip posed.
        /// </summary>
        [Test]
        public void AnArmTuckedInACoatKeepsItsPoseOnTheWalker()
        {
            float swing = Swing(Shoulder(hand: true), out int chains);
            TestContext.WriteLine($"{chains} chains; the arm is turned {swing:F1} degrees at most");
            Assert.That(swing, Is.LessThan(0.01f), "the clip poses the arm, the cloth does not turn it");
            Assert.That(chains, Is.EqualTo(0), "the arm is no cloth chain");
        }

        /// <summary>The same run without a hand below it is a strip of cloth (Rikku's, B483), and with cloth on its branches a
        /// garment: both still hang.</summary>
        [Test]
        public void AStripAndABranchingGarmentStillHang()
        {
            foreach (var (name, model) in new[] { ("a strip", Shoulder(hand: false)), ("a branching garment", Shoulder(hand: true, sleeve: true)) })
            {
                float swing = Swing(model, out int chains);
                TestContext.WriteLine($"{name}: {chains} chains, turned {swing:F1} degrees at most");
                Assert.That(chains, Is.EqualTo(1), name + " is one cloth chain");
                Assert.That(swing, Is.GreaterThan(10f), name + " hangs");
            }
        }

        // ---- the coat's tails ------------------------------------------------------------------------------------------

        /// <summary>A thigh's own skin as HD Auron's: two rings nearer each other than the leg is wide, so its longest spread
        /// runs across the leg (a little wider than deep: which way across is then the same every time), and a few vertices of
        /// the shin, on bone 3.</summary>
        private static Mesh ThighMesh(float x, float radius, float top, float bottom, float knee, Matrix4x4[] bind)
        {
            var mesh = ClothFallbackTests.LegMesh(x, radius, top, bottom, bind, ring: 16, rows: 2);
            var verts = new List<Vector3>(mesh.vertices);
            var weights = new List<BoneWeight>(mesh.boneWeights);
            var tris = new List<int>(mesh.triangles);
            for (int i = 0; i < verts.Count; i++) verts[i] = new Vector3(x + (verts[i].x - x) * 1.02f, verts[i].y, verts[i].z);
            for (int k = 0; k < 3; k++)
            {
                tris.Add(verts.Count);
                verts.Add(new Vector3(x, knee - 1f, 0f) + Quaternion.Euler(0f, 120f * k, 0f) * new Vector3(0.3f, 0f, 0f));
                weights.Add(new BoneWeight { boneIndex0 = 3, weight0 = 1f });
            }
            mesh.SetVertices(verts);
            mesh.boneWeights = weights.ToArray();
            mesh.SetTriangles(tris, 0);
            return mesh;
        }

        /// <summary>
        /// Owner report 1725_omeg00: "auron's jacket tails clip into his leg's". A coat (a tube pinned at the waist) round a leg
        /// whose own skin is two rings: the leg swings back and forward through a stride, and the cloth stays outside the leg as
        /// it is drawn, in front and behind. The capsule along the skin's longest spread lay across the leg and left both bare.
        /// Between the thigh and the shin is a joint without skin, its bind pose the identity as the exporter leaves it: the
        /// thigh ends at the shin, not at the model's origin.
        /// </summary>
        [Test]
        public void ACoatStaysOffALegWhoseOwnSkinIsAShortRing()
        {
            const float X = 0.9f, R = 1.19f, Hip = -0.5f, Knee = -4.9f;
            var root = new GameObject("model");
            _made.Add(root);
            var hips = new GameObject("hips").transform;
            hips.SetParent(root.transform, false);
            var thigh = new GameObject("thigh").transform;
            thigh.SetParent(hips, false);
            thigh.localPosition = new Vector3(X, Hip, 0f);
            var joint = new GameObject("joint without skin").transform;
            joint.SetParent(thigh, false);
            joint.localPosition = new Vector3(0f, Knee - Hip, 0f);
            var shin = new GameObject("shin").transform;
            shin.SetParent(joint, false);
            var bones = new[] { hips, thigh, joint, shin };
            var bind = Array.ConvertAll(bones, b => b.worldToLocalMatrix * root.transform.localToWorldMatrix);
            bind[2] = Matrix4x4.identity;
            var coat = ClothFallbackTests.SkirtMesh(20, 6, 2.6f);
            coat.bindposes = bind;
            var leg = ThighMesh(X, R, -2.4f, -3.9f, Knee, bind);
            _made.Add(coat);
            _made.Add(leg);
            SkinnedMeshRenderer Skin(string name, Mesh mesh)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root.transform, false);
                var smr = go.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh;
                smr.bones = bones;
                return smr;
            }
            var cloth = Skin("coat", coat);
            var body = Skin("leg", leg);
            var item = new ClothView.Binding { Renderer = cloth, Submesh = 0, Surface = new ClothView.Surface(0, 0, 0, 20 * 6, 2) };
            var st = ClothFallback.Prepare(item, new List<ClothView.Binding> { item }, parts: new List<ClassicLibrary.Part>
            {
                new ClassicLibrary.Part(cloth, coat, default, 0, 0, clothSubmeshes: new[] { true }),
                new ClassicLibrary.Part(body, leg, default, 1, 1),
            });
            Assert.That(st, Is.Not.Null);
            Assert.That(st!.Capsules.Length, Is.EqualTo(1), "the leg is a tube");
            var cap = st.Capsules[0];
            float across = Vector3.Angle(cap.B - cap.A, Vector3.down);
            across = Mathf.Min(across, 180f - across);

            float deepest = 0f;
            for (int f = 0; f < 300; f++)
            {
                thigh.localRotation = f < 60 ? Quaternion.identity : Quaternion.AngleAxis(35f * Mathf.Sin((f - 60) * 0.1f), Vector3.right);
                ClothFallbackTests.JobStep(st, 1f / 60f, snap: f == 0);
                if (f < 30) continue;
                ClothFallbackJob.ReadState(st);
                for (int i = 0; i < st.Topo!.Count; i++)
                    if (st.Topo.Rep[i] >= 0 && !st.Topo.Pinned[i])
                        deepest = Mathf.Max(deepest, R - ClothFallback.DistanceToSegment(st.X[i], thigh.position, shin.position));
            }
            TestContext.WriteLine($"the leg's capsule is {across:F0} degrees off the bone; the coat is at most {deepest:F3} inside the leg (radius {R})");
            Assert.That(across, Is.LessThan(5f), "the capsule lies along the thigh");
            Assert.That((cap.B - cap.A).magnitude, Is.EqualTo(Hip - Knee).Within(1e-3f), "from the hip to the knee");
            Assert.That(deepest, Is.LessThan(0.05f * R), "the coat stays outside the leg, standing and through the stride");
        }

        // ---- the real models -------------------------------------------------------------------------------------------

        private static string CensusDir()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001, c003 and c103");
            return dir!;
        }

        /// <summary>
        /// Auron's two coat tails (the cloth parts skinned to his legs) on the C# cloth, standing, walking (thighs 25 degrees
        /// each way, knees bending to 40) and running (45 and 80) at ×1 and ×2, with the strand parameters the walker's coat
        /// has in the game, against his thighs and shins as drawn: the 85th percentile of their own skin about the bone. Every
        /// free slot and every middle of a cloth edge, HD and standard model. Then the same cloth started (a load, a cut, a
        /// warp) at sixteen moments of the stride: a second later no tail is hooked round a shin.
        /// </summary>
        [UnityTest]
        public IEnumerator AuronsCoatTailsStayOffHisLegsCensus()
        {
            string dir = CensusDir();
            var root = new GameObject("CoatCensus");
            _made.Add(root);
            var report = new StringBuilder();
            var problems = new List<string>();
            foreach (string id in new[] { "c103", "c003" })
            {
                string path = Path.Combine(dir, id + ".glb");
                var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, System.Threading.CancellationToken.None);
                while (!load.IsCompleted) yield return null;
                Assert.IsNull(load.Exception, $"{id}: load failed: {load.Exception}");
                using var asset = load.Result!;
                var make = asset.Instantiate(root.transform, System.Threading.CancellationToken.None);
                while (!make.IsCompleted) yield return null;
                Assert.IsNull(make.Exception, $"{id}: instantiate failed: {make.Exception}");
                var inst = make.Result!;
                try
                {
                    inst.Root.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
                    var driver = new StateView3D.BoneDriver(inst);
                    var map = RigMaps.For(id, path);
                    Assert.IsNotNull(map, $"{id}: rig map");
                    Transform Bone(string name)
                    {
                        foreach (var b in map!.Bones) if (b.Name == name) return driver.ElementTransform(b.Element)!;
                        throw new InvalidOperationException(name);
                    }
                    Transform[] from = { Bone("LeftUpperLeg"), Bone("LeftLowerLeg"), Bone("RightUpperLeg"), Bone("RightLowerLeg") };
                    Transform[] to = { from[1], Bone("LeftFoot"), from[3], Bone("RightFoot") };
                    var rest = Array.ConvertAll(from, t => t.rotation);
                    var tails = new List<ClothFallback.State>();
                    foreach (var item in inst.Cloth)
                    {
                        if (item.Renderer is not SkinnedMeshRenderer smr) continue;
                        var st = ClothFallback.Prepare(item, inst.Cloth, parts: inst.Parts);
                        if (st?.Topo == null) continue;
                        int onLegs = 0;
                        foreach (int b in st.Topo.Bones) if (Array.IndexOf(from, smr.bones[b]) >= 0) onLegs++;
                        if (onLegs < 2) continue;
                        st.Params = WalkersCoat;
                        tails.Add(st);
                    }
                    Assert.That(tails.Count, Is.EqualTo(2), $"{id}: two tails");
                    foreach (var st in tails)
                        for (int c = 0; c < st.Capsules.Length; c++)
                        {
                            int k = Array.IndexOf(from, st.Bones![st.Capsules[c].Bone]);
                            if (k < 0) continue;
                            var m = st.Bones[st.Capsules[c].Bone].localToWorldMatrix * st.Bindposes![st.Capsules[c].Bone];
                            Vector3 a = m.MultiplyPoint3x4(st.Capsules[c].A), b = m.MultiplyPoint3x4(st.Capsules[c].B), down = to[k].position - from[k].position;
                            float off = Vector3.Angle(b - a, down);
                            report.Append(FormattableString.Invariant(
                                $"coat census {id} tail {tails.IndexOf(st)} {from[k].name}: capsule {Mathf.Min(off, 180f - off):F0} degrees off the bone, {(b - a).magnitude:F2} long of {down.magnitude:F2}, radius {st.Capsules[c].Radius:F2}, {st.CapsuleRadius[c]:F2} for this tail\n"));
                        }
                    var radius = new float[4];
                    for (int k = 0; k < 4; k++) radius[k] = SkinRadius(inst, from[k], to[k]);
                    void Stride(float ph, float thigh, float knee)
                    {
                        float swing = thigh * Mathf.Sin(ph);
                        float kl = knee * Mathf.Max(0f, Mathf.Sin(ph + 1.2f)), kr = knee * Mathf.Max(0f, Mathf.Sin(ph + 1.2f + Mathf.PI));
                        // he faces -z as made: a foot goes back towards +z
                        from[0].rotation = Quaternion.AngleAxis(-swing, Vector3.right) * rest[0];
                        from[2].rotation = Quaternion.AngleAxis(swing, Vector3.right) * rest[2];
                        from[1].rotation = Quaternion.AngleAxis(-swing - kl, Vector3.right) * rest[1];
                        from[3].rotation = Quaternion.AngleAxis(swing - kr, Vector3.right) * rest[3];
                    }
                    float Depth(Vector3 p, out int part)
                    {
                        float most = float.NegativeInfinity;
                        part = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float d = (radius[k] - ClothFallback.DistanceToSegment(p, from[k].position, to[k].position)) / radius[k];
                            if (d > most) { most = d; part = k; }
                        }
                        return most;
                    }
                    float EdgeDepth(ClothFallback.State st)
                    {
                        var t = st.Topo!;
                        float most = float.NegativeInfinity;
                        for (int e = 0; e < t.EdgeA.Length; e++)
                            if (!t.Pinned[t.EdgeA[e]] && !t.Pinned[t.EdgeB[e]])
                                most = Mathf.Max(most, Depth(0.5f * (st.X[t.EdgeA[e]] + st.X[t.EdgeB[e]]), out _));
                        return most;
                    }
                    foreach (var (gait, thigh, knee, steps, speed) in new[]
                    {
                        ("stand", 0f, 0f, 0f, 1f), ("walk", 25f, 40f, 0.9f, 1f), ("walk x2", 25f, 40f, 0.9f, 2f),
                        ("run", 45f, 80f, 1.5f, 1f), ("run x2", 45f, 80f, 1.5f, 2f),
                    })
                    {
                        float slots = 0f, edges = 0f;
                        string at = "";
                        for (int f = 0; f < 420; f++)
                        {
                            Stride(speed * f / 60f * 2f * Mathf.PI * steps, thigh, knee);
                            foreach (var st in tails)
                            {
                                ClothFallbackTests.JobStep(st, speed / 60f, snap: f == 0);
                                if (f < 60) continue;
                                ClothFallbackJob.ReadState(st);
                                var t = st.Topo!;
                                for (int i = 0; i < t.Count; i++)
                                {
                                    if (t.Rep[i] < 0 || t.Pinned[i]) continue;
                                    float d = Depth(st.X[i], out int part);
                                    if (d > slots)
                                    {
                                        slots = d;
                                        Vector3 limb = to[part].position - from[part].position, off = st.X[i] - from[part].position;
                                        float along = Vector3.Dot(off, limb.normalized);
                                        at = FormattableString.Invariant(
                                            $"tail {tails.IndexOf(st)} slot {i} frame {f} {from[part].name}, {along:F2} of {limb.magnitude:F2} down it, {(off - limb.normalized * along).magnitude:F2} from it");
                                    }
                                }
                                edges = Mathf.Max(edges, EdgeDepth(st));
                            }
                        }
                        string line = FormattableString.Invariant(
                            $"{id} {gait}: slots {slots:F3}, edge middles {edges:F3} of a leg radius inside ({at}); leg radii {radius[0]:F2} {radius[1]:F2} {radius[2]:F2} {radius[3]:F2}");
                        report.Append("coat census ").Append(line).Append('\n');
                        bool run = thigh > 30f;
                        if (slots > (run ? RunLimit : SlotLimit) || edges > (run ? RunLimit : EdgeLimit)) problems.Add(line);
                        for (int k = 0; k < 4; k++) from[k].rotation = rest[k];
                    }
                    foreach (var (gait, thigh, knee, steps) in new[] { ("walk", 25f, 40f, 0.9f), ("run", 45f, 80f, 1.5f) })
                    {
                        int hooked = 0, crossed = 0, longest = 0;
                        float after = 0f;
                        for (int phase = 0; phase < 16; phase++)
                            foreach (var st in tails)
                            {
                                float late = 0f;
                                for (int f = 0; f < 120; f++)
                                {
                                    Stride(phase * Mathf.PI / 8f + f / 60f * 2f * Mathf.PI * steps, thigh, knee);
                                    ClothFallbackTests.JobStep(st, 1f / 60f, snap: f == 0);
                                    ClothFallbackJob.ReadState(st);
                                    float d = EdgeDepth(st);
                                    if (d > RunLimit)
                                    {
                                        if (f == 0) crossed++;
                                        longest = Mathf.Max(longest, f + 1);
                                    }
                                    if (f >= 60) late = Mathf.Max(late, d);
                                }
                                if (late > RunLimit) hooked++;
                                after = Mathf.Max(after, late);
                            }
                        for (int k = 0; k < 4; k++) from[k].rotation = rest[k];
                        string line = FormattableString.Invariant(
                            $"{id} {gait} started in mid-stride, 32 starts: {crossed} across a leg on the first frame, {longest} frames at most; {hooked} still a second later, edge middles {after:F3} of a leg radius inside");
                        report.Append("coat census ").Append(line).Append('\n');
                        if (hooked > 0 || gait == "walk" && crossed > 0) problems.Add(line);
                    }
                }
                finally
                {
                    inst.DisposeCloth();
                    UnityEngine.Object.DestroyImmediate(inst.Root);
                }
            }
            TestContext.WriteLine(report.ToString());
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        /// <summary>How far (of a leg's radius) a slot and the middle of an edge may lie inside the leg, standing and walking,
        /// and either in a run, whose knees bend to 80 degrees.</summary>
        private const float SlotLimit = 0.05f, EdgeLimit = 0.15f, RunLimit = 0.25f;

        /// <summary>The walker's coat tails as the self-test logs them (damp 6.7, g 14.4; another character's surface:
        /// <see cref="ClothFallback.Foreign"/>).</summary>
        private static readonly ClothFallback.ClothParams WalkersCoat = ClothFallback.Foreign(new ClothFallback.ClothParams
        {
            FollowDamping = 6.7f, TerminalGravity = 14.4f, AirDamping = ClothFallback.AirDamping, CompressStiffness = 1f, SkinRetention = 1f,
        });

        private static float SkinRadius(ClassicLibrary.Instance inst, Transform bone, Transform next)
        {
            var d = new List<float>();
            foreach (var part in inst.Parts)
            {
                if (part.Renderer is not SkinnedMeshRenderer smr || part.Mesh == null || !part.Mesh.isReadable) continue;
                int b = Array.IndexOf(smr.bones, bone);
                if (b < 0) continue;
                var verts = part.Mesh.vertices;
                var weights = part.Mesh.boneWeights;
                var to = bone.localToWorldMatrix * part.Mesh.bindposes[b];
                for (int s = 0; s < part.Mesh.subMeshCount; s++)
                {
                    if (part.ClothSubmeshes != null && s < part.ClothSubmeshes.Length && part.ClothSubmeshes[s]) continue;
                    foreach (int v in part.Mesh.GetTriangles(s))
                    {
                        var w = weights[v];
                        float on = (w.boneIndex0 == b ? w.weight0 : 0f) + (w.boneIndex1 == b ? w.weight1 : 0f)
                            + (w.boneIndex2 == b ? w.weight2 : 0f) + (w.boneIndex3 == b ? w.weight3 : 0f);
                        if (on >= 0.6f) d.Add(ClothFallback.DistanceToSegment(to.MultiplyPoint3x4(verts[v]), bone.position, next.position));
                    }
                }
            }
            Assert.That(d.Count, Is.GreaterThan(0), bone.name + " has skin");
            d.Sort();
            return d[(int)(0.85f * (d.Count - 1))];
        }

        /// <summary>
        /// Auron walked on Tidus's motions: no cloth chain drives a bone that skins his arm or its hand, on the HD and the
        /// standard model, walking or as a ragdoll; Rikku's strips (B483) are still chains.
        /// </summary>
        [UnityTest]
        public IEnumerator NoClothChainDrivesAuronsArmCensus()
        {
            string dir = CensusDir();
            var root = new GameObject("ArmCensus");
            _made.Add(root);
            foreach (var (id, first, last, strips) in new[] { ("c103", 163, 200, 0), ("c003", 98, 110, 0), ("c007", -1, -1, 2), ("c107", -1, -1, 2) })
            {
                string path = Path.Combine(dir, id + ".glb"), gamePath = Path.Combine(dir, "c001.glb");
                if (!File.Exists(path) || !File.Exists(gamePath)) Assert.Fail($"missing {id}.glb or c001.glb in {dir}");
                var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, System.Threading.CancellationToken.None);
                while (!load.IsCompleted) yield return null;
                using var asset = load.Result!;
                var make = asset.Instantiate(root.transform, System.Threading.CancellationToken.None);
                while (!make.IsCompleted) yield return null;
                var inst = make.Result!;
                try
                {
                    inst.Root.transform.localRotation = Quaternion.Euler(0f, 0f, 180f);
                    var driver = new StateView3D.BoneDriver(inst);
                    var gameMap = RigMaps.For("c001", gamePath);
                    var shownMap = RigMaps.For(id, path);
                    var rig = RetargetRig.TryBuildCanonical(gameMap, shownMap, driver.Descs, inst.Root.transform.localRotation,
                        HipsScaling.LegLength, RetargetFingers.Skeleton.Read(gamePath), RetargetFingers.Skeleton.Read(path));
                    Assert.IsNotNull(rig, $"{id}: canonical rig");
                    var view = RigMappedView.Create(new ClassicRigView(root), gameMap!, shownMap!, inst.Root.transform);
                    foreach (bool ragdoll in new[] { false, true })
                    {
                        var chains = ragdoll
                            ? ClothChainDriver.CreateForRagdoll(driver, rig!, inst.Parts, view, shownMap)
                            : ClothChainDriver.CreateRetargeted(driver, "c001", id, shownMap!, rig!, inst.Parts, view);
                        var pose = new Dictionary<int, Quaternion>();
                        for (int b = 0; b < driver.BoneCount; b++) pose[b] = driver.BoneTransform(b).localRotation;
                        for (int f = 0; f < 60; f++) chains?.Tick(null, 0, 1f / 60f, 1f, cut: f == 0, null, inst.Root.transform);
                        var turned = new List<int>();
                        for (int b = 0; b < driver.BoneCount; b++)
                        {
                            int e = driver.Descs[b].Element;
                            if (e >= first && e <= last && Quaternion.Angle(pose[b], driver.BoneTransform(b).localRotation) > 0.1f) turned.Add(e);
                            driver.BoneTransform(b).localRotation = pose[b];
                        }
                        TestContext.WriteLine($"{id} {(ragdoll ? "ragdoll" : "walk")}: {chains?.ChainCount ?? 0} chains, arm bones turned [{string.Join(" ", turned)}]");
                        Assert.That(turned, Is.Empty, $"{id}: the cloth leaves the arm alone");
                        Assert.That(chains?.ChainCount ?? 0, Is.GreaterThanOrEqualTo(strips), $"{id}: the strips still hang");
                    }
                }
                finally
                {
                    inst.DisposeCloth();
                    UnityEngine.Object.DestroyImmediate(inst.Root);
                }
            }
        }
    }
}
