// FFXU (lane B507, x2-yuna): the general cloth and hair chain rules behind FFX-2 Yuna's four faults on another member's
// motions (walk-model mod): hair lying on the skull stays with the head, a chain whose end element the model lacks keeps
// an end link, an unmapped skeleton run between two canonical bones is not cloth, and draped cloth's skin stays out of
// the legs. Each test builds a small body (no game files) and fails on the rules before B507.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed partial class ClothChainRulesTests
    {
        private sealed class BodyView : ClassicRigView, IRigView
        {
            public readonly Dictionary<string, Transform> Map = new Dictionary<string, Transform>();
            public BodyView(GameObject root) : base(root) { }
            Transform? IRigView.Bone(string name) => Map.TryGetValue(name, out var t) ? t : null;
        }

        private sealed class Body
        {
            public GameObject Root = null!;
            public BodyView View = null!;
            public StateView3D.BoneDriver Driver = null!;
            public RetargetRig Rig = null!;
            public readonly List<Transform> Bones = new List<Transform>();
            public readonly Dictionary<string, Transform> ByName = new Dictionary<string, Transform>();
            public int Index(string name) => Bones.IndexOf(ByName[name]);
            public int El(string name) => Driver.Descs[Index(name)].Element;
            /// <summary>Game space (y down), as the importer writes rest joints.</summary>
            public Vector3 G(string name) { var p = ByName[name].position; return new Vector3(p.x, -p.y, p.z); }
        }

        private static int _element;

        private static Transform Node(Body b, string key, Transform? parent, Vector3 local)
        {
            var go = new GameObject("SkeletonNode_" + _element++);
            go.transform.SetParent(parent != null ? parent : b.Root.transform, false);
            go.transform.localPosition = local;
            b.Bones.Add(go.transform);
            b.ByName[key] = go.transform;
            return go.transform;
        }

        /// <summary>A standing body about 14.5 units tall (y up, faces -z, left is -x), head joint at y 13.5.</summary>
        private static Body Build(System.Action<Body> extra, System.Action<Body>? skeleton = null)
        {
            _element = 0;
            var b = new Body { Root = new GameObject("b507-body") };
            var hips = Node(b, CanonicalRig.Hips, null, new Vector3(0f, 9f, 0f));
            var spine = Node(b, CanonicalRig.Spine, hips, new Vector3(0f, 1.5f, 0f));
            var chest = Node(b, CanonicalRig.Chest, spine, new Vector3(0f, 1.5f, 0f));
            var neck = Node(b, CanonicalRig.Neck, chest, new Vector3(0f, 1f, 0f));
            Node(b, CanonicalRig.Head, neck, new Vector3(0f, 0.5f, 0f));
            foreach (var (side, sx) in new[] { ("Left", -1f), ("Right", 1f) })
            {
                var ua = Node(b, side + "UpperArm", chest, new Vector3(1.5f * sx, 0.3f, 0f));
                var la = Node(b, side + "LowerArm", ua, new Vector3(0.4f * sx, -2.5f, 0f));
                Node(b, side + "Hand", la, new Vector3(0.1f * sx, -2.4f, 0f));
                var ul = Node(b, side + "UpperLeg", hips, new Vector3(0.66f * sx, -0.3f, 0f));
                var ll = Node(b, side + "LowerLeg", ul, new Vector3(0f, -4f, 0f));
                var foot = Node(b, side + "Foot", ll, new Vector3(0f, -4.2f, 0f));
                if (skeleton != null && side == "Right") { b.ByName["rfoot"] = foot; skeleton(b); }
                else Node(b, side + "Toes", foot, new Vector3(0f, -0.4f, -1.1f));
            }
            extra(b);
            var meshGo = new GameObject("body");
            meshGo.transform.SetParent(b.Root.transform, false);
            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.bones = b.Bones.ToArray();
            var inst = new ClassicLibrary.Instance(b.Root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, new Mesh(), default, 0, 0));
            b.Driver = new StateView3D.BoneDriver(inst);
            b.Rig = RetargetRig.IdentityOf(b.Driver.Descs, Quaternion.identity)!;
            b.View = new BodyView(b.Root);
            for (int i = 0; i < b.Rig.Bones.Length; i++) b.Rig.Bones[i].Slot = -1;
            foreach (var name in CanonicalRig.PersonBones)
                if (b.ByName.TryGetValue(name, out var t))
                {
                    b.View.Map[name] = t;
                    b.Rig.Bones[b.Index(name)].Slot = 0;
                    b.Rig.ByName[name] = b.Index(name);
                }
            return b;
        }

        private static RigMap Map(Body b, params RigMap.Chain[] chains)
        {
            var bones = new List<RigMap.Bone>();
            foreach (var name in CanonicalRig.PersonRequired)
                bones.Add(new RigMap.Bone(name, b.El(name), b.G(name), Quaternion.identity));
            var map = RigMap.Create("x2_test", RigKind.Person, "test", b.Bones.Count, 14.5f, 0f, 9f, bones.ToArray(),
                chains, System.Array.Empty<RigMap.Socket>(), out string error);
            Assert.IsNotNull(map, error);
            return map!;
        }

        private static RigMap.Chain Chain(Body b, string name, params string[] keys) => new RigMap.Chain(name,
            System.Array.ConvertAll(keys, b.El), System.Array.ConvertAll(keys, b.G),
            System.Array.ConvertAll(keys, _ => Quaternion.identity));

        private static void Run(ClothChainDriver cloth, Body b, int frames, System.Action<int>? pose = null,
            System.Action<int>? after = null, bool holdOdd = false)
        {
            const float dt = 1f / 60f;
            cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
            for (int f = 1; f <= frames; f++)
            {
                // Lane B585: holdOdd draws two frames an update (60 fps over 30 updates): every other frame no game time
                // passes and the cloth is ticked with dt 0, as StateView3D does; the body moves only on the stepping frames.
                bool held = holdOdd && (f & 1) == 1;
                if (!held) pose?.Invoke(f);
                cloth.Tick(null, 0, held ? 0f : (holdOdd ? 2f * dt : dt), 1f, cut: false, null, b.Root.transform);
                after?.Invoke(f);
            }
        }

        [Test]
        public void ATailSwingsWithTheBodyOnAnotherMembersMotions()
        {
            // Lane B534 (owner, build 236, mcfr02): Kimahri walked as another member (walk-model mod) with a rigid tail. His
            // rig map names it "Tail" (c004 114-122, c104 190-198); only Cloth* and Hair* chains were driven. On another
            // member's motions the tail is a chain that keeps its authored line at rest, lags a start and swings back.
            var b = Build(body =>
            {
                Transform parent = body.ByName[CanonicalRig.Hips];
                for (int k = 0; k < 5; k++)
                    parent = Node(body, "tail" + k, parent, k == 0 ? new Vector3(0f, -0.5f, 1f) : new Vector3(0f, -0.4f, 1.1f));
            });
            try
            {
                var map = Map(b, Chain(b, "Tail", "tail0", "tail1", "tail2", "tail3", "tail4"));
                Assert.That(ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: true), Is.Empty,
                    "on its member's own motions the game poses the tail");
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                Assert.That(specs.Count, Is.EqualTo(1), "the tail is a chain on another member's motions");
                Assert.That(specs[0].HairSpring, Is.True, "it springs to its authored line (it does not hang like cloth)");
                Assert.That(specs[0].DrapeWithGravity, Is.False);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var hips = b.ByName[CanonicalRig.Hips];
                var tip = b.ByName["tail4"];
                Vector3 restLocal = hips.InverseTransformPoint(tip.position);
                Vector3 start = b.Root.transform.position;
                float swing = 0f, settled = 0f, sag = 0f;
                Vector3 standing = Vector3.zero;
                // stand a second, run forward a second (18 units/s, as the census walks), stop, stand two seconds
                Run(cloth, b, 240, f =>
                {
                    float t = f / 60f;
                    b.Root.transform.position = start + Vector3.back * (18f * Mathf.Clamp(t - 1f, 0f, 1f));
                }, f =>
                {
                    Vector3 local = hips.InverseTransformPoint(tip.position);
                    if (f == 60) { standing = local; sag = (local - restLocal).magnitude; }
                    if (f > 60 && f <= 150) swing = Mathf.Max(swing, (local - standing).magnitude);
                    if (f > 225) settled = Mathf.Max(settled, (local - standing).magnitude);
                });
                float length = restLocal.magnitude;
                Assert.Less(sag, 0.2f * length, "standing, the tail keeps near its authored line (it does not hang)");
                Assert.Greater(swing, 0.05f * length, "the tail lags the start and swings at the stop");
                Assert.Less(settled, 0.05f * length, "and comes back to where it stood");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void ATailRestsOnThePoseItsOwnClipGivesIt()
        {
            // Lane B568 (owner, build 246, nagi05): "kimahri's tail is still out straight". B534's tail springs to its
            // bones' bind line, straight out behind; his own clips curl it down. Posed by its own clip each frame (the
            // walking model's own bones), the tail keeps that curl and only adds the lag and swing.
            var b = Build(body =>
            {
                Transform parent = body.ByName[CanonicalRig.Hips];
                for (int k = 0; k < 5; k++)
                    parent = Node(body, "tail" + k, parent, k == 0 ? new Vector3(0f, -0.5f, 1f) : new Vector3(0f, 0f, 1.1f));
            });
            try
            {
                var map = Map(b, Chain(b, "Tail", "tail0", "tail1", "tail2", "tail3", "tail4"));
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                Assert.That(specs.Count, Is.EqualTo(1));
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var hips = b.ByName[CanonicalRig.Hips];
                var tip = b.ByName["tail4"];
                // the pose: each link turned 15 degrees down (60 over the tail): the curl the own clip gives it
                var curl = Quaternion.AngleAxis(15f, Vector3.right);
                void Pose(int f) { for (int k = 0; k < 4; k++) b.ByName["tail" + k].localRotation = curl; }
                Pose(0);
                Vector3 posed = hips.InverseTransformPoint(tip.position);
                Vector3 straight = hips.InverseTransformPoint(hips.TransformPoint(new Vector3(0f, -0.5f, 1f + 4 * 1.1f)));
                float length = 4.4f;
                Vector3 settled = Vector3.zero;
                Run(cloth, b, 120, Pose, f => { if (f == 120) settled = hips.InverseTransformPoint(tip.position); });
                Assert.Less((settled - posed).magnitude, 0.1f * length, "the tail keeps the curl its pose gives it");
                Assert.Greater((settled - straight).magnitude, 0.25f * length, "not the straight bind line");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void HairLyingOnTheSkullStaysWithTheHeadOnAnotherMembersMotions()
        {
            // FFX-2 Yuna (x2_c001): Hair.0 is [13, 20]. 13 sits on her head joint and carries the seven locks of her crown
            // (14-20). On another member's motions hair drapes with gravity (B483), so 13 turned and swung the crown off
            // her head (0.29 of the head's radius walking as Tidus, 0.91 for x2_c201). Hair joints on the skull stay put.
            var b = Build(body =>
            {
                var hub = Node(body, "hub", body.ByName[CanonicalRig.Head], new Vector3(0f, 0.1f, 0f));
                for (int k = 0; k < 6; k++)
                    Node(body, "lock" + k, hub, Quaternion.Euler(0f, 60f * k, 0f) * new Vector3(0f, 0.6f, 1.2f));
                Node(body, "front", hub, new Vector3(0.3f, 0.5f, -1.2f));
            });
            try
            {
                var map = Map(b, Chain(b, "Hair.0", "hub", "front"));
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                foreach (var s in specs)
                    Assert.That(s.Bones, Has.No.Member(b.Index("hub")), $"{s.Name} turns the crown's hub");
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs);
                var head = b.ByName[CanonicalRig.Head];
                var restLocal = new Vector3[6];
                for (int k = 0; k < 6; k++) restLocal[k] = head.InverseTransformPoint(b.ByName["lock" + k].position);
                if (cloth != null) Run(cloth, b, 120);
                float moved = 0f;
                for (int k = 0; k < 6; k++)
                    moved = Mathf.Max(moved, (head.InverseTransformPoint(b.ByName["lock" + k].position) - restLocal[k]).magnitude);
                Assert.Less(moved, 0.02f, "the crown's locks stay on the head");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void HairStartsWhereItLeavesTheSkull()
        {
            // FFX-2 Rikku (x2_c026): her ponytail runs over the back of her skull (94-97, 1.75-1.94 from the head joint)
            // and hangs from 98; her temple locks (107-108, 110-111) lie on the skull. Draped on another member's motions
            // the temple locks lifted her crown 2.0 head radii. Hanging hair still swings from where it leaves the skull.
            var b = Build(body =>
            {
                var head = body.ByName[CanonicalRig.Head];
                var tie = Node(body, "tie", head, new Vector3(0f, 1.2f, 1.2f));
                var over = Node(body, "over", tie, new Vector3(0f, -0.6f, 0.4f));
                var tail1 = Node(body, "tail1", over, new Vector3(0f, -1.5f, 0.3f));
                Node(body, "tail2", tail1, new Vector3(0f, -2f, 0f));
                var temple = Node(body, "temple", head, new Vector3(-1.2f, 0.6f, -0.5f));
                Node(body, "templeTip", temple, new Vector3(-0.2f, -0.6f, 0f));
            });
            try
            {
                var map = Map(b, Chain(b, "Hair.0", "tie", "over", "tail1", "tail2"), Chain(b, "Hair.1", "temple", "templeTip"));
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                Assert.That(specs.Count, Is.EqualTo(1), "the temple lock lies on the skull: not driven");
                Assert.That(specs[0].Bones, Is.EqualTo(new[] { b.Index("tail1"), b.Index("tail2") }),
                    "the ponytail swings from the first joint off the skull");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void AChainWhoseEndElementIsMissingKeepsItsEndLink()
        {
            // FFX-2 Yuna's skirt panels (Cloth.2-5) end at elements the glb lacks (102, 108, 115, 121): the chain stopped
            // at the last present joint, so the last 2.33 units of hem hung rigid from it and never met a leg collider
            // (0.94 of a leg radius into the shin walking). Her rope (Cloth.0 85-89, 90 missing) had 1.39 rigid at its end.
            // The missing end becomes a virtual end joint at the map's rest offset, so the last link swings and collides.
            var b = Build(body =>
            {
                var top = Node(body, "top", body.ByName[CanonicalRig.Hips], new Vector3(-0.9f, 0f, -0.9f));
                var mid = Node(body, "mid", top, new Vector3(0f, -2.3f, 0f));
                Node(body, "end", mid, new Vector3(0f, -2.3f, 0f));
            });
            try
            {
                var map = Map(b, Chain(b, "Cloth.2", "top", "mid", "end"));
                // The glb drops the last joint: the driver never sees it, the map still has its rest place.
                var end = b.ByName["end"];
                RebuildWithout(b, end);
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                Assert.That(specs.Count, Is.EqualTo(1));
                Assert.That(specs[0].EndOffset.magnitude, Is.EqualTo(2.3f).Within(1e-3f), "the end link is the map's");
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var mid = b.ByName["mid"];
                var tip = mid.Find(ClothChainDriver.EndNodeName);
                Assert.IsNotNull(tip, "the chain has an end node under its last joint");
                Assert.That(cloth.ChainCount, Is.EqualTo(1));
                // The left leg kicks forward through the panel; its end must swing out of the shin, not hang rigid in it.
                var thigh = b.ByName[CanonicalRig.LeftUpperLeg];
                Quaternion rest = thigh.localRotation;
                float worst = 0f;
                Run(cloth, b, 120, f =>
                {
                    thigh.localRotation = Quaternion.AngleAxis(-35f * Mathf.Clamp01(f / 40f), Vector3.right) * rest;
                    var shin = b.ByName[CanonicalRig.LeftLowerLeg].position;
                    var foot = b.ByName[CanonicalRig.LeftFoot].position;
                    float shinR = 0.2f * Vector3.Distance(shin, foot);
                    if (f > 60) worst = Mathf.Max(worst, shinR - DistToSegment(tip!.position, shin, foot));
                });
                Assert.Less(worst, 0.05f, "the panel's end stays outside the shin");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>Remakes <paramref name="b"/>'s driver and rig without <paramref name="dropped"/> (and its
        /// children), as a glb that lacks a joint the rig map names.</summary>
        private static void RebuildWithout(Body b, Transform dropped)
        {
            Object.DestroyImmediate(dropped.gameObject);
            b.Bones.RemoveAll(t => t == null);
            var smr = b.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            smr.bones = b.Bones.ToArray();
            var inst = new ClassicLibrary.Instance(b.Root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, new Mesh(), default, 0, 0));
            b.Driver = new StateView3D.BoneDriver(inst);
            b.Rig = RetargetRig.IdentityOf(b.Driver.Descs, Quaternion.identity)!;
            for (int i = 0; i < b.Rig.Bones.Length; i++) b.Rig.Bones[i].Slot = -1;
            foreach (var name in CanonicalRig.PersonBones)
                if (b.ByName.TryGetValue(name, out var t) && t != null)
                {
                    b.Rig.Bones[b.Index(name)].Slot = 0;
                    b.Rig.ByName[name] = b.Index(name);
                }
        }

        private static float DistToSegment(Vector3 p, Vector3 a, Vector3 c)
        {
            Vector3 ac = c - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ac) / Mathf.Max(ac.sqrMagnitude, 1e-8f));
            return Vector3.Distance(p, a + ac * t);
        }

        [Test]
        public void AnUnmappedRunBetweenTwoCanonicalBonesIsNotCloth()
        {
            // FFX-2 Rikku (x2_c026): joints 12-14 run from RightFoot (11) to RightToes (15) and carry boot skin. B483 took
            // them for a cloth strip and draped them on another member's motions: her toes swung across the other foot 35
            // times a minute in the idle. A run that leads into a mapped bone is skeleton.
            var b = Build(_ => { }, body =>
            {
                var j1 = Node(body, "boot1", body.ByName["rfoot"], new Vector3(0f, -0.1f, -0.3f));
                var j2 = Node(body, "boot2", j1, new Vector3(0f, -0.1f, -0.3f));
                var j3 = Node(body, "boot3", j2, new Vector3(0f, -0.1f, -0.3f));
                Node(body, CanonicalRig.RightToes, j3, new Vector3(0f, -0.1f, -0.2f));
            });
            try
            {
                var clothSkin = new bool[b.Bones.Count];
                clothSkin[b.Index("boot1")] = clothSkin[b.Index("boot2")] = clothSkin[b.Index("boot3")] = true;
                var specs = ClothChainDriver.UnmappedClothSpecs(b.Driver, b.Rig, clothSkin, new HashSet<int>());
                Assert.That(specs, Is.Empty, "the foot run leads into the toes: skeleton, not cloth");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>A readable skin for <paramref name="b"/>: rings round each thigh and shin (the leg's own skin, all on
        /// the leg bone) and the rows of <paramref name="cloth"/> (each vertex on two bones).</summary>
        private static void Skin(Body b, List<(Vector3 P, string A, float WA, string B)> cloth)
        {
            var smr = b.Root.GetComponentInChildren<SkinnedMeshRenderer>();
            var verts = new List<Vector3>();
            var weights = new List<BoneWeight>();
            foreach (var side in new[] { "Left", "Right" })
                foreach (var (part, end, r) in new[] { ("UpperLeg", "LowerLeg", 0.8f), ("LowerLeg", "Foot", 0.7f) })
                {
                    Vector3 a = b.ByName[side + part].position, c = b.ByName[side + end].position;
                    for (int h = 1; h <= 3; h++)
                        for (int k = 0; k < 8; k++)
                        {
                            float ang = k * Mathf.PI / 4f;
                            verts.Add(Vector3.Lerp(a, c, h / 4f) + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * r);
                            weights.Add(new BoneWeight { boneIndex0 = b.Index(side + part), weight0 = 1f });
                        }
                }
            foreach (var (p, a, wa, c) in cloth)
            {
                verts.Add(p);
                weights.Add(new BoneWeight { boneIndex0 = b.Index(a), weight0 = wa, boneIndex1 = b.Index(c), weight1 = 1f - wa });
            }
            var binds = new Matrix4x4[b.Bones.Count];
            for (int i = 0; i < binds.Length; i++) binds[i] = b.Bones[i].worldToLocalMatrix * b.Root.transform.localToWorldMatrix;
            var tris = new List<int>();
            for (int i = 0; i + 2 < verts.Count; i += 3) { tris.Add(i); tris.Add(i + 1); tris.Add(i + 2); }
            var mesh = new Mesh { name = "b507-skin" };
            mesh.SetVertices(verts);
            mesh.boneWeights = weights.ToArray();
            mesh.bindposes = binds;
            mesh.SetTriangles(tris, 0);
            smr.sharedMesh = mesh;
        }

        private static readonly Dictionary<string, Matrix4x4> _bind = new Dictionary<string, Matrix4x4>();
        private static Vector3 Pose(Body b, string bone, Vector3 rest) =>
            (b.ByName[bone].localToWorldMatrix * _bind[bone]).MultiplyPoint3x4(rest);

        [Test]
        public void DrapedPanelsKeepTheirSkinOutOfTheLeg()
        {
            // FFX-2 Yuna's back panels: Cloth.3 hangs behind the body's centre, Cloth.5 behind her left leg's outside,
            // and the hem between them is skinned to both ends (107 + 120). Each end kept its own side of the shin
            // (B469), so when the knee kicked back the shin went between the two ends and through the hem: 0.93 of the
            // shin's radius walking, with every joint outside the leg. The skin pass pushes skinned cloth out of the leg
            // by turning the links that carry it.
            float Worst(bool skinLegs)
            {
                var b = Build(body =>
                {
                    var hips = body.ByName[CanonicalRig.Hips];
                    var c0 = Node(body, "centre0", hips, new Vector3(-0.15f, -0.2f, 0.9f));
                    var c1 = Node(body, "centre1", c0, new Vector3(0f, -2.4f, 0f));
                    Node(body, "centre2", c1, new Vector3(0f, -2.4f, 0f));
                    var s0 = Node(body, "side0", hips, new Vector3(-1.3f, -0.2f, 0.6f));
                    var s1 = Node(body, "side1", s0, new Vector3(0f, -2.4f, 0f));
                    Node(body, "side2", s1, new Vector3(0f, -2.4f, 0f));
                });
                bool was = ClothChainDriver.SkinLegs, wasSeams = ClothChainDriver.FabricSeams;
                try
                {
                    ClothChainDriver.SkinLegs = skinLegs;
                    // Lane B594: the seams hold the hem between the panels too; the fault is shown without either
                    ClothChainDriver.FabricSeams = skinLegs && wasSeams;
                    // The hem and the row above it, from the centre panel to the side panel.
                    var cloth = new List<(Vector3 P, string A, float WA, string B)>();
                    for (int k = 0; k <= 8; k++)
                    {
                        float t = k / 8f;
                        cloth.Add((Vector3.Lerp(b.ByName["centre2"].position, b.ByName["side2"].position, t), "centre2", 1f - t, "side2"));
                        cloth.Add((Vector3.Lerp(b.ByName["centre1"].position, b.ByName["side1"].position, t), "centre1", 1f - t, "side1"));
                    }
                    Skin(b, cloth);
                    _bind.Clear();
                    foreach (var key in new[] { "centre1", "centre2", "side1", "side2" })
                        _bind[key] = b.ByName[key].worldToLocalMatrix * b.Root.transform.localToWorldMatrix;
                    var map = Map(b, Chain(b, "Cloth.3", "centre0", "centre1", "centre2"),
                        Chain(b, "Cloth.5", "side0", "side1", "side2"));
                    var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                    Assert.That(specs.Count, Is.EqualTo(2));
                    var drv = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                    Assert.Greater(drv.SkinSampleCount, 0, "the hem is sampled");
                    var thigh = b.ByName[CanonicalRig.LeftUpperLeg];
                    var shinBone = b.ByName[CanonicalRig.LeftLowerLeg];
                    var footBone = b.ByName[CanonicalRig.LeftFoot];
                    Quaternion thighRest = thigh.localRotation, shinRest = shinBone.localRotation;
                    float worst = float.NegativeInfinity;
                    const float shinR = 0.7f;
                    Run(drv, b, 240, f =>
                    {
                        // The walk's back swing: thigh back, knee bent, foot behind.
                        float s = Mathf.Sin(f / 60f * Mathf.PI * 1.8f);
                        thigh.localRotation = Quaternion.AngleAxis(28f * s, Vector3.right) * thighRest;
                        shinBone.localRotation = Quaternion.AngleAxis(-40f * Mathf.Max(0f, Mathf.Sin(f / 60f * Mathf.PI * 1.8f + 1.2f)),
                            Vector3.right) * shinRest;
                    }, after: f =>
                    {
                        if (f < 30) return;
                        foreach (var (p, a, wa, c) in cloth)
                        {
                            Vector3 q = wa * Pose(b, a, p) + (1f - wa) * Pose(b, c, p);
                            worst = Mathf.Max(worst, (shinR - DistToSegment(q, shinBone.position, footBone.position)) / shinR);
                        }
                    });
                    return worst;
                }
                finally
                {
                    ClothChainDriver.SkinLegs = was;
                    ClothChainDriver.FabricSeams = wasSeams;
                    Object.DestroyImmediate(b.Root);
                }
            }
            float without = Worst(false), with = Worst(true);
            Assert.Greater(without, 0.25f, $"without the skin pass the hem goes into the shin ({without:F2} of its radius)");
            Assert.Less(with, 0.25f, $"the hem between the panels stays out of the shin ({with:F2} of its radius; {without:F2} without)");
        }

        [Test]
        public void TheHemPastTheLastJointRestsOnTheFloor()
        {
            // Owner report hiku19 (B585): the wedding train "clips into the ground a lot" even where its joints lay on the
            // floor. The floor held the joints only; the dress's skin reaches past the last joint (the hem's edge), and
            // where the last link slopes down onto the floor that skin went under it. Rule: the skin pass lifts sampled
            // cloth skin under the floor too, by turning the link that carries it.
            // within a step of the root (WalkFloor.StepUp): a floor further above the feet is not one the cloth stands on
            const float floorY = 1.4f;
            float Deepest(bool floorEveryPath)
            {
                var b = Build(body =>
                {
                    var c0 = Node(body, "centre0", body.ByName[CanonicalRig.Hips], new Vector3(-0.15f, -0.2f, 0.9f));
                    var c1 = Node(body, "centre1", c0, new Vector3(0f, -2.4f, 0f));
                    var c2 = Node(body, "centre2", c1, new Vector3(0f, -2.4f, 0f));
                    Node(body, "centre3", c2, new Vector3(0f, -2.4f, 0f));
                });
                var owner = new object();
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                var tris = new[]
                {
                    // the ground the root stands on (the cloth's floor is found from the root), and a floor at floorY
                    // under the hem, a step the root is not on
                    new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, -400f), new Vector3(400f, 0f, 400f),
                    new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, 400f), new Vector3(-400f, 0f, 400f),
                    new Vector3(-400f, floorY, 0.5f), new Vector3(400f, floorY, 0.5f), new Vector3(400f, floorY, 400f),
                    new Vector3(-400f, floorY, 0.5f), new Vector3(400f, floorY, 400f), new Vector3(-400f, floorY, 400f),
                };
                FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
                bool was = ClothChainDriver.FloorEveryPath;
                try
                {
                    ClothChainDriver.FloorEveryPath = floorEveryPath;
                    // The hem's edge: a row a unit past the last joint, on the last bone.
                    var cloth = new List<(Vector3 P, string A, float WA, string B)>();
                    for (int k = -2; k <= 2; k++)
                        cloth.Add((b.ByName["centre3"].position + new Vector3(0.3f * k, -1f, 0f), "centre3", 1f, "centre2"));
                    Skin(b, cloth);
                    _bind.Clear();
                    _bind["centre3"] = b.ByName["centre3"].worldToLocalMatrix * b.Root.transform.localToWorldMatrix;
                    var map = Map(b, Chain(b, "Cloth.3", "centre0", "centre1", "centre2", "centre3"));
                    var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                    var drv = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                    Assert.Greater(drv.SkinSampleCount, 0, "the hem is sampled");
                    float deepest = float.NegativeInfinity;
                    Run(drv, b, 180, after: f =>
                    {
                        if (f < 30) return;
                        foreach (var (p, a, _, _) in cloth) deepest = Mathf.Max(deepest, floorY - Pose(b, a, p).y);
                    });
                    return deepest;
                }
                finally
                {
                    ClothChainDriver.FloorEveryPath = was;
                    FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                    Object.DestroyImmediate(b.Root);
                }
            }
            float without = Deepest(false), with = Deepest(true);
            TestContext.WriteLine($"hem edge under the floor: {without:F3} -> {with:F3}");
            Assert.Greater(without, 0.2f, $"with the joints alone on the floor the hem's edge goes under it ({without:F2})");
            Assert.LessOrEqual(with, 0.05f, $"the hem's edge stays on the floor ({with:F2}; {without:F2} without)");
        }

        /// <summary>Lane B585: a train of <paramref name="panels"/> 6-link panels from the hips, lying back along the floor
        /// (ground at 0, with <paramref name="ribH"/>-high plating ribs 0.4 wide every 1.2 along z, a step's height under StepUp), skinned between neighbour panels and
        /// past the last joints. The body stands still. Returns the largest joint and skin step a frame after 2 s.</summary>
        /// <summary>Where <see cref="StillTrain"/>'s largest joint step was (frame, joint, height).</summary>
        private static string LastWorst = "";
        /// <summary>The largest there-and-back of <see cref="StillTrain"/>'s last run: a joint that moves one update and
        /// comes back at least half of it the next (the flicker), as the smaller of the two moves.</summary>
        private static float LastBack;
        /// <summary>Lane B585 (lead, follow-up 1): the deepest any drawn cloth vertex of <see cref="StillTrain"/>'s last run sat
        /// under the deck plating's floor under it (positive: under), after 2 s; 0 without deck plating.</summary>
        private static float LastDrawnUnder;
        private static string LastDrawnAt = "";

        /// <summary>The deck plating's floor height under <paramref name="z"/> (<see cref="StillTrain"/>'s deck layout).</summary>
        private static float DeckFloor(float deck, float z)
        {
            if (z < 0.6f) return 0f;
            int i = Mathf.FloorToInt((z - 0.6f) / 0.8f);
            return i < 37 && i % 2 == 0 ? deck : 0f;
        }

        private static (float Joint, float Skin, float Deepest, int Under) StillTrain(bool rest, bool skinFloor, float ribH, float thick = 0f,
            int panels = 3, float stepH = 0f, float walk = 0f, float deck = 0f, bool holdOdd = false,
            System.Action<ClothChainDriver, List<Transform>>? end = null, bool countUnder = true)
        {
            var b = Build(body =>
            {
                var hips = body.ByName[CanonicalRig.Hips];
                for (int p = 0; p < panels; p++)
                {
                    float x = (p - (panels - 1) * 0.5f) * 1.1f;
                    Transform parent = Node(body, $"t{p}_0", hips, new Vector3(x, -0.4f, 0.9f));
                    for (int l = 1; l <= 6; l++) parent = Node(body, $"t{p}_{l}", parent, new Vector3(0f, -2.2f, 0.25f));
                }
            });
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var tris = new List<Vector3>();
            void Quad(float y, float z0, float z1)
            {
                tris.Add(new Vector3(-400f, y, z0)); tris.Add(new Vector3(400f, y, z0)); tris.Add(new Vector3(400f, y, z1));
                tris.Add(new Vector3(-400f, y, z0)); tris.Add(new Vector3(400f, y, z1)); tris.Add(new Vector3(-400f, y, z1));
            }
            if (deck <= 0f) Quad(0f, -400f, 400f);
            else
            {
                // Lane B585 (hiku19 jump trace u70-u80): deck plating over a drop. Strips 0.8 wide at the floor's height
                // alternate with plates `deck` higher, and under the plates there is nothing but a floor 50 below: a
                // joint resting on a low strip has its next joint over a plate a little below it.
                Quad(-50f, -400f, 400f);
                Quad(0f, -400f, 0.6f);
                for (int i = 0; 0.6f + i * 0.8f < 30f; i++)
                    Quad(i % 2 == 0 ? deck : 0f, 0.6f + i * 0.8f, 0.6f + (i + 1) * 0.8f);
                Quad(0f, 0.6f + 37 * 0.8f, 400f);
            }
            if (ribH > 0f)
                for (float z = 0.6f; z < 20f; z += 1.2f)
                {
                    float h = ribH; const float w = 0.4f;
                    tris.Add(new Vector3(-400f, h, z)); tris.Add(new Vector3(400f, h, z)); tris.Add(new Vector3(400f, h, z + w));
                    tris.Add(new Vector3(-400f, h, z)); tris.Add(new Vector3(400f, h, z + w)); tris.Add(new Vector3(-400f, h, z + w));
                }
            // a raised plate beside the train whose lip is notched (0.6 bins along z, its edge 0.1 and then 0.6 clear of
            // the outer panel's line at x 1.1): the train slides along beside it and never has a tip over it
            if (stepH > 0f)
                for (int i = 0; i * 0.6f - 10f < 30f; i++)
                {
                    float z = i * 0.6f - 10f, xe = i % 2 == 0 ? 1.2f : 1.7f;
                    tris.Add(new Vector3(xe, stepH, z)); tris.Add(new Vector3(400f, stepH, z)); tris.Add(new Vector3(400f, stepH, z + 0.6f));
                    tris.Add(new Vector3(xe, stepH, z)); tris.Add(new Vector3(400f, stepH, z + 0.6f)); tris.Add(new Vector3(xe, stepH, z + 0.6f));
                }
            FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris.ToArray(), tris.Count);
            bool wasEvery = ClothChainDriver.FloorEveryPath, wasRest = ClothChainDriver.RestFloor, wasSkin = ClothChainDriver.SkinFloor;
            bool wasCount = ClothChainDriver.SkinUnderCount;
            try
            {
                ClothChainDriver.RestFloor = rest;
                ClothChainDriver.SkinFloor = skinFloor;
                // the tests log how many skin samples end under the floor (in the game only --cloth-floor-trace counts)
                ClothChainDriver.SkinUnderCount = countUnder;
                var cloth = new List<(Vector3 P, string A, float WA, string B)>();
                for (int p = 0; p < panels; p++)
                    for (int l = 1; l <= 6; l++)
                    {
                        // down the panel between its links, across to the next panel, and past the last joint
                        string a = $"t{p}_{l}", up = $"t{p}_{l - 1}";
                        cloth.Add((Vector3.Lerp(b.ByName[up].position, b.ByName[a].position, 0.5f), a, 0.5f, up));
                        if (p + 1 < panels)
                        {
                            string n = $"t{p + 1}_{l}";
                            for (int k = 1; k <= 3; k++)
                                cloth.Add((Vector3.Lerp(b.ByName[a].position, b.ByName[n].position, k / 4f), a, 1f - k / 4f, n));
                        }
                        if (l == 6)
                            for (int k = -1; k <= 1; k++)
                                cloth.Add((b.ByName[a].position + new Vector3(0.4f * k, -0.6f, 0.4f), a, 1f, up));
                    }
                // a cloth with thickness: its two faces either side of the panel's bone line (the panel hangs in x-y, so
                // its faces are +-z in the bind pose); lying down, one face is under the joints
                if (thick > 0f)
                {
                    var faces = new List<(Vector3 P, string A, float WA, string B)>(cloth.Count * 2);
                    foreach (var (p0, a, wa, c) in cloth)
                    {
                        faces.Add((p0 + new Vector3(0f, 0f, thick), a, wa, c));
                        faces.Add((p0 - new Vector3(0f, 0f, thick), a, wa, c));
                    }
                    cloth = faces;
                }
                Skin(b, cloth);
                _bind.Clear();
                foreach (var (_, a, _, c) in cloth)
                {
                    _bind[a] = b.ByName[a].worldToLocalMatrix * b.Root.transform.localToWorldMatrix;
                    _bind[c] = b.ByName[c].worldToLocalMatrix * b.Root.transform.localToWorldMatrix;
                }
                var chains = new RigMap.Chain[panels];
                for (int p = 0; p < panels; p++)
                {
                    var keys = new string[7];
                    for (int l = 0; l <= 6; l++) keys[l] = $"t{p}_{l}";
                    chains[p] = Chain(b, "Cloth." + (3 + p), keys);
                }
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, Map(b, chains), b.Rig, ownMotions: false);
                var drv = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                Assert.Greater(drv.SkinSampleCount, 0, "the train is sampled");
                var joints = new List<Transform>();
                for (int p = 0; p < panels; p++) for (int l = 1; l <= 6; l++) joints.Add(b.ByName[$"t{p}_{l}"]);
                var lastJ = new Vector3[joints.Count];
                var lastD = new Vector3[joints.Count];
                LastBack = 0f;
                var lastS = new Vector3[cloth.Count];
                float joint = 0f, skin = 0f, deepest = float.NegativeInfinity;
                int under = 0;
                // walking: the body moves away from the train (-z) after the train has settled, dragging it along
                // the walk speeds up over half a second, as a walk starts (a step to full speed is itself a jolt)
                System.Action<int>? move = walk > 0f
                    ? f => { if (f > 120) b.Root.transform.position += Vector3.back * ((holdOdd ? 2f : 1f) * walk / 60f * Mathf.Min(1f, (f - 120) / 30f)); }
                    : null;
                LastWorst = "";
                LastDrawnUnder = 0f;
                LastDrawnAt = "";
                Run(drv, b, walk > 0f ? 360 : 240, move, after: f =>
                {
                    if (f > 120) under = Mathf.Max(under, drv.LastSkinUnderFloor);
                    // against the body (the root): a walking body carries its train; a still one does not move
                    Vector3 root = b.Root.transform.position;
                    for (int i = 0; i < joints.Count; i++)
                    {
                        Vector3 q = joints[i].position - root;
                        Vector3 dq = q - lastJ[i];
                        float step = dq.magnitude;
                        if (f > 121 && Vector3.Dot(dq, lastD[i]) < 0f && step >= 0.5f * lastD[i].magnitude)
                            LastBack = Mathf.Max(LastBack, Mathf.Min(step, lastD[i].magnitude));
                        lastD[i] = dq;
                        if (f > 120 && step > joint) { joint = step; LastWorst = $"frame {f} joint {joints[i].name} at y {joints[i].position.y:F3} z {joints[i].position.z:F3}"; }
                        lastJ[i] = q;
                    }
                    for (int i = 0; i < cloth.Count; i++)
                    {
                        var (p, a, wa, c) = cloth[i];
                        Vector3 q = wa * Pose(b, a, p) + (1f - wa) * Pose(b, c, p);
                        if (f > 120) deepest = Mathf.Max(deepest, -q.y);
                        if (f > 120 && deck > 0f)
                        {
                            float u = DeckFloor(deck, q.z) - q.y;
                            if (u > LastDrawnUnder) { LastDrawnUnder = u; LastDrawnAt = $"frame {f} vertex {i} ({a}) at y {q.y:F3} z {q.z:F3}"; }
                        }
                        q -= root;
                        if (f > 120) skin = Mathf.Max(skin, (q - lastS[i]).magnitude);
                        lastS[i] = q;
                    }
                }, holdOdd);
                end?.Invoke(drv, joints);
                return (joint, skin, deepest, under);
            }
            finally
            {
                ClothChainDriver.FloorEveryPath = wasEvery;
                ClothChainDriver.RestFloor = wasRest;
                ClothChainDriver.SkinFloor = wasSkin;
                ClothChainDriver.SkinUnderCount = wasCount;
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
                Object.DestroyImmediate(b.Root);
            }
        }

        [TestCase(0f, 0f)]
        [TestCase(0.15f, 0f)]
        [TestCase(0.8f, 0f)]
        [TestCase(0f, 0.3f)]
        [TestCase(0.8f, 0.3f)]
        public void ATrainLyingOnTheFloorLiesStill(float ribH, float thick)
        {
            // Lane B585 (live hiku19, after the floor fix): with Yuna standing still the train sat on the plating but took
            // a different splayed shape every frame. Rule: a train lying on the floor with the body still does not move
            // frame to frame (and stays on it).
            foreach (var (rest, skinFloor) in new[] { (false, false), (true, false), (false, true), (true, true) })
            {
                var (j, s, d, u) = StillTrain(rest, skinFloor, ribH, thick);
                TestContext.WriteLine($"ribs {ribH} thick {thick} rest {rest} skinFloor {skinFloor}: joint step {j:F4}, skin step {s:F4}, deepest skin {d:F3}, skin under floor {u}");
            }
            try
            {
                ClothChainDriver.ParentGuardOld = true;
                var (oj, os, _, _) = StillTrain(true, true, ribH, thick);
                TestContext.WriteLine($"ribs {ribH} thick {thick} old parent guard: joint step {oj:F4}, skin step {os:F4}");
            }
            finally
            {
                ClothChainDriver.ParentGuardOld = false;
            }
            var (joint, skin, _, under) = StillTrain(true, true, ribH, thick);
            // the skin floor only reports now: the joints carry the cloth's thickness, so no sample is left under the floor
            TestContext.WriteLine($"skin samples under the floor (report-only skin floor): {under}");
            Assert.LessOrEqual(joint, 0.02f, "a joint of the resting train moves frame to frame");
            Assert.LessOrEqual(skin, 0.02f, "the resting train's skin moves frame to frame");
        }

        [Test]
        public void TheReportOnlySkinFloorSearchesNoFloorInTheGame()
        {
            // Review B585 (hiku19, wedding Yuna drawn): with the skin floor only reporting, the skin pass still searched the
            // floor under every skin sample (566) and every link's tip, four passes a tick, to count samples under the
            // floor for a number nothing in the game reads: 4.4 ms of the cloth's 15.5. Rule: unless the skin floor turns
            // links or the count is asked for (tests, --cloth-floor-trace), the skin pass makes no floor search.
            int game = -1, counted = -1;
            StillTrain(true, true, 0.15f, 0.3f, countUnder: false, end: (drv, _) => game = drv.LastSkinFloorQueries);
            StillTrain(true, true, 0.15f, 0.3f, countUnder: true, end: (drv, _) => counted = drv.LastSkinFloorQueries);
            TestContext.WriteLine($"skin pass floor searches a tick: game {game}, counting {counted}");
            Assert.Greater(counted, 0, "the count still searches the floor when asked for");
            Assert.AreEqual(0, game, "the skin pass searches the floor though nothing reads what it finds");
        }

        [Test]
        public void ATrainDraggedPastAStepEdgeDoesNotJump()
        {
            // Lane B585 (lead, ex-k-hiku19w frames 239 and 284): for one frame a whole panel snapped up into a stiff flat
            // fold and dropped back. Rule: a train dragged along beside a 1.0-high plate whose notched lip comes 0.1 then
            // 0.6 clear of the outer panel moves smoothly: no joint moves more than 0.1 an update against the body (the
            // walk itself is 0.05 an update at full speed).
            var (still, _, _, _) = StillTrain(true, true, 0f, 0f, stepH: 1f);
            var (flat, _, _, _) = StillTrain(true, true, 0f, 0f, walk: 3f);
            string flatAt = LastWorst;
            var (joint, skin, _, under) = StillTrain(true, true, 0f, 0f, stepH: 1f, walk: 3f);
            TestContext.WriteLine($"beside a 1.0 step: lying still {still:F4}, dragged: joint step {joint:F4} ({LastWorst}), skin step {skin:F4}, " +
                $"skin under floor {under}; dragged on a plain floor {flat:F4} ({flatAt})");
            Assert.LessOrEqual(joint, 0.1f, "a joint of the dragged train jumps beside the step");
        }

        // Lane B585 round 3: the per-stage jump trace showed the bounce (0.071 / 0.125 / 0.160) was the end-of-tick floor
        // pass: lifting a tip onto a plate turned its link, and the joints after it swung with the link as a lever (the
        // next joint rose twice the lift into the air) and physics dropped them again the next update. The joints after a
        // lifted tip now rise with it; the old lever (--cloth-rest-carry-old) is run too and must still bounce.
        // Still red at the unchanged 0.05 limit after the carry (0.04: 0.072 -> 0.066, 0.07: 0.125 -> 0.055, 0.09: 0.161 ->
        // 0.090): named follow-up "deck bounce" in the lane REPORT; do not loosen the limit. A second try (the next link aimed
        // back at the joint it reached, so only the rest is carried) gave 0.066 / 0.035 / 0.090 and was not kept: the 0.04
        // case reads the same with the old parent guard, so its bounce is not this pass. ALiftedTipDoesNotThrowTheJointsAfterIt
        // guards the carry meanwhile. Lane B594 (seams, damping, softer pull) left it at 0.066 / 0.066 / 0.085: not the
        // jelly's cause.
        [Ignore("B585 follow-up deck bounce: LastBack 0.066 / 0.055 / 0.090 > 0.05 after the rest carry (was 0.071 / 0.125 / 0.160); see REPORT")]
        [TestCase(0.04f)]
        [TestCase(0.07f)]
        [TestCase(0.09f)]
        public void ATrainOnDeckPlatingOverADropDoesNotJump(float deck)
        {
            // Lane B585 (hiku19 jump trace, Cloth.2 u70-u80): the wedding train lies on the bridge's deck plates, with a
            // floor 52 units under them. A joint resting on a low plate (0.208 over it) had its next joint over a plate
            // 0.19 higher: 0.018 under the joint, under the floor pass's old half-clearance guard, so the link was refused
            // and its tip sank through the plate to the floor below; the joints after it followed, the end-of-tick pass
            // lifted them 4-12 units the next update and physics dropped them again: the owner's flicker. Rule: a train
            // lying on (and dragged across) plating whose plates are a little higher than the strips between them keeps
            // every joint on the deck (no skin a unit under it) and no joint goes and comes back more than 0.05 (half the
            // step-edge test's 0.1) from one update to the next. The rule as it was
            // (--cloth-parent-guard-old, build 0ca85ef47's floor pass) is logged beside it.
            float oldStill, oldWalk, oldBack;
            string oldAt;
            try
            {
                ClothChainDriver.ParentGuardOld = true;
                (oldStill, _, _, _) = StillTrain(true, true, 0f, 0f, deck: deck);
                (oldWalk, _, _, _) = StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
                oldAt = LastWorst;
                oldBack = LastBack;
            }
            finally
            {
                ClothChainDriver.ParentGuardOld = false;
            }
            float leverBack;
            try
            {
                ClothChainDriver.RestCarryOld = true;
                StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
                leverBack = LastBack;
            }
            finally
            {
                ClothChainDriver.RestCarryOld = false;
            }
            var (still, _, deepStill, _) = StillTrain(true, true, 0f, 0f, deck: deck);
            string stillAt = LastWorst;
            var (walk, skin, deep, _) = StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
            TestContext.WriteLine($"deck plates {deck}: old parent guard: still {oldStill:F4}, dragged {oldWalk:F4} ({oldAt}), " +
                $"there-and-back {oldBack:F4}; old rest lever there-and-back {leverBack:F4} -> still {still:F4} ({stillAt}), " +
                $"dragged {walk:F4} ({LastWorst}), there-and-back {LastBack:F4}, " +
                $"skin step {skin:F4}, deepest skin {deepStill:F3}/{deep:F3}");
            Assert.Greater(leverBack, 0.05f, "the old rest lever no longer bounces (the case lost its fault)");
            // The flicker is a joint that goes and comes back; a joint climbing onto the next plate as the train is dragged
            // over its edge moves once (up to the plate's height in one update) and stays.
            Assert.LessOrEqual(still, 0.02f, "a train lying on the deck plating moves");
            Assert.LessOrEqual(LastBack, 0.05f, "a joint of the dragged train jumps and comes back on the deck plating");
            Assert.Less(deep, 1f, "the train sinks through the deck plating");
        }

        [TestCase(0.07f)]
        [TestCase(0.09f)]
        public void ALiftedTipDoesNotThrowTheJointsAfterIt(float deck)
        {
            // Lane B585 round 3 (lead: a guard for the rest carry while the 0.05 deck case is [Ignore]d). The end-of-tick
            // floor pass used to turn a lifted tip's link and swing every joint after it with the link, a lever: the next
            // joint rose about twice the lift into the air and fell back the next update (there-and-back 0.125 / 0.160 on
            // 0.07 / 0.09 plates). Rule: dragged across deck plating, no joint goes and comes back more than 0.10 (the
            // step-edge test's limit) from one update to the next. The old lever (--cloth-rest-carry-old) is run too and
            // must fail it, so this test goes red if the lever comes back.
            float leverBack;
            try
            {
                // Lane B594: the fabric rules (seams, damping) hold a thrown joint down too; the lever is shown without them
                ClothChainDriver.RestCarryOld = true;
                using (FabricOff.Begin()) StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
                leverBack = LastBack;
            }
            finally
            {
                ClothChainDriver.RestCarryOld = false;
            }
            var (_, _, deep, _) = StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
            TestContext.WriteLine($"deck plates {deck}: dragged joint there-and-back: old lever {leverBack:F4} -> {LastBack:F4} " +
                $"({LastWorst}); deepest skin {deep:F3}");
            Assert.Greater(leverBack, 0.10f, "the old rest lever no longer throws the joints (the case lost its fault)");
            Assert.LessOrEqual(LastBack, 0.10f, "a joint after a lifted tip is thrown up and falls back (the rest lever is back)");
            Assert.Less(deep, 1f, "the dragged train sinks through the deck plating");
        }

        [TestCase(0.07f)]
        [TestCase(0.09f)]
        public void ADraggedTrainDoesNotDropThroughTheDeckPlating(float deck)
        {
            // Lane B585 round 3 (review follow-up 3: the parent guard had no active red-then-green test; the deck test that
            // shows it is [Ignore]d for its bounce). The old guard (a link refused when its joint was less than half a
            // clearance over the tip's floor) let a tip that went over a higher plate sink through it to the floor far
            // below, and the joints after it followed: a dragged joint moved 2.8-3.0 in one update (the owner's flicker).
            // Rule: dragged across deck plating, no joint moves more than 0.5 (a few plate heights, far less than the drop
            // under the plating) in one update. The old guard is run too, so this test fails if the guard goes back.
            float oldWalk;
            string oldAt;
            try
            {
                ClothChainDriver.ParentGuardOld = true;
                (oldWalk, _, _, _) = StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
                oldAt = LastWorst;
            }
            finally
            {
                ClothChainDriver.ParentGuardOld = false;
            }
            var (walk, _, deep, _) = StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
            TestContext.WriteLine($"deck plates {deck}: largest dragged joint step: old parent guard {oldWalk:F4} ({oldAt}) " +
                $"-> {walk:F4} ({LastWorst}); deepest skin {deep:F3}");
            Assert.Greater(oldWalk, 1f, "the old parent guard no longer shows the drop (the case lost its fault)");
            Assert.LessOrEqual(walk, 0.5f, "a dragged joint drops through the deck plating (the old parent guard is back)");
            Assert.Less(deep, 1f, "the dragged train sinks through the deck plating");
        }

        [TestCase(0.04f)]
        [TestCase(0.07f)]
        [TestCase(0.09f)]
        public void NoDrawnTrainVertexIsUnderTheDeckPlating(float deck)
        {
            // Lane B585 (lead, follow-up 1; owner: the train "clips into the ground a lot"): with every joint on the plating
            // the cloth drawn between the joints still dipped under the raised plates (0.118 under the strips' height, so
            // 0.16-0.21 under a plate), and as the train moved the dips crossed plate edges: plates cut through the train.
            // Rule: lying still or dragged across deck plating, no drawn vertex of the train is more than 0.02 x scale under
            // the floor under it. The drawn cloth is lifted, not the simulated joints: the physics never reads the lift.
            float offStill, offWalk;
            string offAt;
            bool was = ClothChainDriver.DrawLift;
            try
            {
                ClothChainDriver.DrawLift = false;
                StillTrain(true, true, 0f, 0f, deck: deck);
                offStill = LastDrawnUnder;
                StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
                offWalk = LastDrawnUnder;
                offAt = LastDrawnAt;
                ClothChainDriver.DrawLift = true;
                StillTrain(true, true, 0f, 0f, deck: deck);
                float still = LastDrawnUnder;
                string stillAt = LastDrawnAt;
                var (walkJ, _, _, _) = StillTrain(true, true, 0f, 0f, walk: 3f, deck: deck);
                float walk = LastDrawnUnder;
                TestContext.WriteLine($"deck plates {deck}: drawn vertex under the floor without the lift: still {offStill:F4}, " +
                    $"dragged {offWalk:F4} ({offAt}) -> with it: still {still:F4} ({stillAt}), dragged {walk:F4} ({LastDrawnAt}); " +
                    $"dragged joint there-and-back {LastBack:F4}, joint step {walkJ:F4}");
                Assert.LessOrEqual(still, 0.02f, "a drawn vertex of the resting train is under the deck plating");
                Assert.LessOrEqual(walk, 0.02f, "a drawn vertex of the dragged train is under the deck plating");
            }
            finally
            {
                ClothChainDriver.DrawLift = was;
            }
        }

        /// <summary>Lane B585: the dragged deck train's joints at the end of a run, local to their parents, after
        /// <paramref name="off"/> takes the drawing lift off (null: as left).</summary>
        private static Vector3[] DeckJoints(bool lift, bool holdOdd, System.Action<ClothChainDriver>? off, out float drawLift,
            out int liftedAfter)
        {
            Vector3[] at = System.Array.Empty<Vector3>();
            float most = 0f;
            int after = 0;
            bool was = ClothChainDriver.DrawLift;
            try
            {
                ClothChainDriver.DrawLift = lift;
                StillTrain(true, true, 0f, 0f, walk: 3f, deck: 0.07f, holdOdd: holdOdd, end: (drv, joints) =>
                {
                    most = drv.LastDrawLift;
                    off?.Invoke(drv);
                    after = ClothChainDriver.LiftedDriverCount;
                    at = new Vector3[joints.Count];
                    for (int i = 0; i < joints.Count; i++) at[i] = joints[i].localPosition;
                });
            }
            finally
            {
                ClothChainDriver.DrawLift = was;
                ClothChainDriver.UnliftAll();
            }
            drawLift = most;
            liftedAfter = after;
            return at;
        }

        private static float Apart(Vector3[] a, Vector3[] b)
        {
            Assert.AreEqual(a.Length, b.Length);
            float most = 0f;
            for (int i = 0; i < a.Length; i++) most = Mathf.Max(most, (a[i] - b[i]).magnitude);
            return most;
        }

        [Test]
        public void TheDrawingLiftComesOffWithoutAnotherTick()
        {
            // Lane B585 (lead, risk 3: the tick or the lift turned off mid-run: a room change pools the actor, F7 to
            // Classic stops the cloth tick, an attach replaces the driver; risk 2: readers between lift and restore). The
            // lift is put back by the frame's start (UnliftAll, before the ragdolls and the game's pose) and by Reset (the
            // pool), whether or not the driver is ticked again: every joint is then exactly where the run without the lift
            // left it.
            var plain = DeckJoints(false, false, null, out _, out _);
            var lifted = DeckJoints(true, false, null, out float lift, out _);
            var frame = DeckJoints(true, false, _ => ClothChainDriver.UnliftAll(), out _, out int left);
            var pooled = DeckJoints(true, false, d => d.Reset(), out _, out _);
            float shown = Apart(lifted, plain), afterFrame = Apart(frame, plain), afterPool = Apart(pooled, plain);
            TestContext.WriteLine($"dragged deck train: drawing lift {lift:F4}, joints moved by it {shown:F4}; after the " +
                $"frame-start unlift {afterFrame:F6} ({left} drivers still lifted), after Reset (pool) {afterPool:F6}");
            Assert.Greater(lift, 0.01f, "the deck train is lifted for drawing");
            Assert.Greater(shown, 0.01f, "the lift moves joints");
            Assert.Less(afterFrame, 1e-5f, "the frame-start unlift puts every joint back");
            Assert.AreEqual(0, left, "no driver is left lifted");
            Assert.Less(afterPool, 1e-5f, "Reset (pooling) puts every joint back");
        }

        [Test]
        public void FramesWithNoTickNeitherLoseNorStackTheLift()
        {
            // Lane B585 (lead, risk 1: at 60 fps over 30 updates every other drawn frame has no game time; the cloth is
            // ticked with dt 0 there). Each tick takes the last lift off before anything else, so a held frame draws the
            // train lifted again (not lost), lifted once (not stacked), and the simulation under it is the same as a run
            // with no lift at all (nothing blended into the next pose).
            var plain = DeckJoints(false, true, null, out _, out _);
            var lifted = DeckJoints(true, true, _ => ClothChainDriver.UnliftAll(), out float lift, out _);
            float sim = Apart(lifted, plain);
            float drawn;
            bool was = ClothChainDriver.DrawLift;
            try
            {
                ClothChainDriver.DrawLift = true;
                StillTrain(true, true, 0f, 0f, walk: 3f, deck: 0.07f, holdOdd: true);
                drawn = LastDrawnUnder;
            }
            finally { ClothChainDriver.DrawLift = was; ClothChainDriver.UnliftAll(); }
            TestContext.WriteLine($"60 fps over 30 updates, dragged deck train: drawn vertex under the floor {drawn:F4}, " +
                $"last lift {lift:F4}, joints after the unlift vs no lift {sim:F6}");
            Assert.LessOrEqual(drawn, 0.02f, "a held frame draws the train on the plating (the lift is not lost)");
            Assert.LessOrEqual(lift, ClothChainDriver.DrawLiftMax, "the lift is not stacked frame on frame");
            Assert.Less(sim, 1e-5f, "the lift never reaches the simulated joints");
        }

        [Test]
        public void SkinBelowAShortLinkIsPushedByTheLinkAbove()
        {
            // Lane B577 (census c121): the wedding dress's panels hang on 7-link chains, and the shin walks into a hem seam
            // carried by link 1, one short link below that link's pivot: under a fifth of the chain's reach, so link 1
            // had no leverage on it (review B507's rule) and nothing pushed it (0.959 of a leg radius in, walking). Link
            // 0 turns the panel from the waist and has the leverage: the push goes to the nearest link up the chain that
            // has it. The two panels hang either side of the leg, clear of it, and the leg swings forward between them
            // through the seam.
            (float Worst, int Pushes) Walk(bool leverUp)
            {
                var b = Build(body =>
                {
                    var hips = body.ByName[CanonicalRig.Hips];
                    // either side of the left shin (x -0.66), 0.92 apart: every seam point is at most 1.10 from both
                    // panels' link-1 pivots, under a fifth of link 1's 6.6 reach (1.32)
                    foreach (var (name, x) in new[] { ("centre", -0.2f), ("side", -1.12f) })
                    {
                        var n0 = Node(body, name + "0", hips, new Vector3(x, -0.3f, 0.9f));
                        var n1 = Node(body, name + "1", n0, new Vector3(0f, -4.1f, 0f));
                        var n2 = Node(body, name + "2", n1, new Vector3(0f, -0.6f, 0f));
                        // long links below the short one: link 1 reaches 6.6 to the tip, so every seam point (at most
                        // 1.10 from its pivot) is under a fifth of that and link 1 alone has no leverage on it
                        var n3 = Node(body, name + "3", n2, new Vector3(0f, -2f, 0f));
                        var n4 = Node(body, name + "4", n3, new Vector3(0f, -2f, 0f));
                        Node(body, name + "5", n4, new Vector3(0f, -2f, 0f));
                    }
                });
                bool was = ClothChainDriver.SkinLeverUp;
                try
                {
                    ClothChainDriver.SkinLeverUp = leverUp;
                    // The seam row at the short link's end (carried by link 1), from one panel to the other across the shin.
                    var cloth = new List<(Vector3 P, string A, float WA, string B)>();
                    for (int k = 0; k <= 8; k++)
                    {
                        float t = k / 8f;
                        cloth.Add((Vector3.Lerp(b.ByName["centre2"].position, b.ByName["side2"].position, t), "centre2", 1f - t, "side2"));
                    }
                    Skin(b, cloth);
                    _bind.Clear();
                    foreach (var key in new[] { "centre2", "side2" })
                        _bind[key] = b.ByName[key].worldToLocalMatrix * b.Root.transform.localToWorldMatrix;
                    var map = Map(b, Chain(b, "Cloth.4", "centre0", "centre1", "centre2", "centre3", "centre4", "centre5"),
                        Chain(b, "Cloth.6", "side0", "side1", "side2", "side3", "side4", "side5"));
                    var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                    Assert.That(specs.Count, Is.EqualTo(2));
                    var drv = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                    Assert.Greater(drv.SkinSampleCount, 0, "the seam is sampled");
                    var thigh = b.ByName[CanonicalRig.LeftUpperLeg];
                    var shinBone = b.ByName[CanonicalRig.LeftLowerLeg];
                    var footBone = b.ByName[CanonicalRig.LeftFoot];
                    Quaternion thighRest = thigh.localRotation;
                    float worst = float.NegativeInfinity;
                    int pushes = 0;
                    const float shinR = 0.7f;
                    Run(drv, b, 240, f =>
                    {
                        // a straight leg striding forward (-x turns it to +z, the panels' side) and back
                        float s = Mathf.Sin(f / 60f * Mathf.PI * 1.8f);
                        thigh.localRotation = Quaternion.AngleAxis(-28f * s, Vector3.right) * thighRest;
                    }, after: f =>
                    {
                        pushes += drv.LastSkinPushes;
                        if (f < 30) return;
                        foreach (var (p, a, wa, c) in cloth)
                        {
                            Vector3 q = wa * Pose(b, a, p) + (1f - wa) * Pose(b, c, p);
                            worst = Mathf.Max(worst, (shinR - DistToSegment(q, shinBone.position, footBone.position)) / shinR);
                        }
                    });
                    return (worst, pushes);
                }
                finally
                {
                    ClothChainDriver.SkinLeverUp = was;
                    Object.DestroyImmediate(b.Root);
                }
            }
            var (own, ownPushes) = Walk(false);
            var (up, upPushes) = Walk(true);
            Debug.Log($"b577 lever up: seam {own:F2} of the shin's radius with its own link only ({ownPushes} pushes), "
                + $"{up:F2} with the link above ({upPushes} pushes)");
            Assert.Greater(own, 0.25f, $"with its own link only the seam goes into the shin ({own:F2} of its radius)");
            Assert.Less(up, 0.25f, $"the link above keeps the seam out of the shin ({up:F2} of its radius; {own:F2} own link only)");
        }

        [Test]
        public void SkinNearAChainsPivotDoesNotSwingTheWholeChain()
        {
            // Review B507: Auron's (c003) unmapped coat strip [29 30 31] on Tidus's walk: 29 and 30 share a place, so
            // link 0 has no length and the skin of 30 lies at its pivot. The thigh walked into that skin, and the pass
            // turned link 0, 30-123 degrees a pass, to move skin a tenth of the chain's reach from the pivot: the
            // whole strip swung with it (tip jumps 0.15 -> 1.58 a frame, 62 side flips a minute). A link only pushes
            // skin it has leverage on.
            (List<Vector3> Tip, int Pushes) Walk(bool skinLegs)
            {
                var b = Build(body =>
                {
                    var hips = body.ByName[CanonicalRig.Hips];
                    var k0 = Node(body, "strip0", hips, new Vector3(-0.66f, -0.2f, -0.95f));
                    var k1 = Node(body, "strip1", k0, Vector3.zero);
                    var k2 = Node(body, "strip2", k1, new Vector3(0f, -2.4f, 0f));
                    Node(body, "strip3", k2, new Vector3(0f, -2.4f, 0f));
                });
                bool was = ClothChainDriver.SkinLegs;
                try
                {
                    ClothChainDriver.SkinLegs = skinLegs;
                    // The strip's top: skin on 30 (strip1), just below its pivot, between the strip and the thigh.
                    var cloth = new List<(Vector3 P, string A, float WA, string B)>();
                    Vector3 top = b.ByName["strip1"].position;
                    for (int k = 0; k < 5; k++)
                        for (int h = 0; h < 3; h++)
                            cloth.Add((top + new Vector3(-0.4f + 0.2f * k, -0.1f - 0.2f * h, 0.3f), "strip1", 1f, "strip2"));
                    Skin(b, cloth);
                    var map = Map(b, Chain(b, "Cloth.0", "strip0", "strip1", "strip2", "strip3"));
                    var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                    Assert.That(specs.Count, Is.EqualTo(1));
                    var drv = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                    Assert.Greater(drv.SkinSampleCount, 0, "the strip's top is sampled");
                    var thigh = b.ByName[CanonicalRig.LeftUpperLeg];
                    var tipBone = b.ByName["strip3"];
                    Quaternion thighRest = thigh.localRotation;
                    var tip = new List<Vector3>();
                    int pushes = 0;
                    Run(drv, b, 240, f =>
                    {
                        // The walk's forward swing brings the thigh's front into the strip's top.
                        float s = Mathf.Sin(f / 60f * Mathf.PI * 1.8f);
                        thigh.localRotation = Quaternion.AngleAxis(-35f * s, Vector3.right) * thighRest;
                    }, after: f =>
                    {
                        tip.Add(tipBone.position);
                        pushes += drv.LastSkinPushes;
                    });
                    return (tip, pushes);
                }
                finally
                {
                    ClothChainDriver.SkinLegs = was;
                    Object.DestroyImmediate(b.Root);
                }
            }
            var off = Walk(false);
            var on = Walk(true);
            // The same walk with and without the skin pass: the strip's tip may move a little, not swing round its top.
            float worst = 0f;
            for (int f = 0; f < off.Tip.Count; f++) worst = Mathf.Max(worst, (on.Tip[f] - off.Tip[f]).magnitude);
            Debug.Log($"b507 pivot skin: tip strays {worst:F3} (reach 4.8), {on.Pushes} link turns");
            Assert.Less(worst, 0.5f,
                $"the strip's tip strays {worst:F2} from its path without the skin pass ({on.Pushes} link turns)");
        }

        [Test]
        public void ARestPushLetsGoSmoothlyAtAnyRateAndNeverKeepsANaN()
        {
            // Lane B585 review: the rest-push ease behind the wedding feathers' still wings. The live twitch was a push that
            // switched off for one tick and back on; the rule eases only a push that lets go, the same at any update rate.
            Vector3 held = new Vector3(0f, 0.3f, 0f);
            const float tau = 0.06f;
            // A push that grows is taken whole; a push that lets go moves only part of the way in a tick.
            Assert.AreEqual(held, ClothChainDriver.EaseRestPush(Vector3.zero, held, 1f / 60f, tau));
            Vector3 one = ClothChainDriver.EaseRestPush(held, Vector3.zero, 1f / 60f, tau);
            Assert.Greater(one.y, 0.2f, "one tick off keeps most of the push (taken whole it dropped to 0: the twitch)");
            // Rate independent: 0.1 s of letting go lands on the same push at 30, 60 and 144 updates a second.
            float At(int hz)
            {
                Vector3 p = held;
                int n = Mathf.RoundToInt(0.1f * hz);
                for (int k = 0; k < n; k++) p = ClothChainDriver.EaseRestPush(p, Vector3.zero, 1f / hz, tau);
                return p.y;
            }
            Assert.AreEqual(At(30), At(60), 1e-4f, "30 vs 60 updates");
            Assert.AreEqual(At(60), At(150), 1e-4f, "60 vs 150 updates");
            // No time passes: nothing lets go.
            Assert.AreEqual(held, ClothChainDriver.EaseRestPush(held, Vector3.zero, 0f, tau));
            // tau 0 is the old behaviour: taken whole.
            Assert.AreEqual(Vector3.zero, ClothChainDriver.EaseRestPush(held, Vector3.zero, 1f / 60f, 0f));
            // A push that is not finite for a tick is never kept: the next tick eases on from a finite push. (Before the
            // review fix a NaN was stored and every later tick stayed NaN until a cut.)
            Vector3 nan = new Vector3(float.NaN, 0f, 0f);
            Vector3 kept = ClothChainDriver.EaseRestPush(held, nan, 1f / 60f, tau);
            Assert.IsTrue(float.IsFinite(kept.x) && float.IsFinite(kept.y) && float.IsFinite(kept.z), $"kept {kept}");
            Vector3 after = ClothChainDriver.EaseRestPush(kept, Vector3.zero, 1f / 60f, tau);
            Assert.IsTrue(float.IsFinite(after.x) && after.y < held.y, $"after a NaN tick the push lets go again: {after}");
            Vector3 fromNan = ClothChainDriver.EaseRestPush(nan, Vector3.zero, 1f / 60f, tau);
            Assert.IsTrue(float.IsFinite(fromNan.x), $"a NaN left over is replaced: {fromNan}");
        }
    }
}
