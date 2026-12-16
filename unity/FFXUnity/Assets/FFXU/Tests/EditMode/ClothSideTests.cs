// FFXU (lane B438, costume-cloth): outfit cloth chains near legs and arms. FFX-2 Rikku's scarf flipped from one side of
// her thigh to the other as the leg swung (the capsule push took whichever side was nearest), and Yuna's wedding-dress
// feathers cut through her arm and body (the chain rotated a branching hip joint, dragging the other spray, and pulled
// ornaments that are not authored to hang straight down; no arm colliders).
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class ClothSideTests
    {
        /// <summary>A rig view that answers the canonical body bones, as an outfit's mapped view does.</summary>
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
        }

        private static int _element;

        private static Transform Node(Body b, string canonical, Transform? parent, Vector3 local)
        {
            var go = new GameObject("SkeletonNode_" + _element++);
            go.transform.SetParent(parent != null ? parent : b.Root.transform, false);
            go.transform.localPosition = local;
            b.Bones.Add(go.transform);
            b.ByName[canonical] = go.transform;
            return go.transform;
        }

        /// <summary>
        /// A standing body (Unity space: y up, the character faces -z, its left is -x) with hanging arms, about 14 units
        /// tall like the party. <paramref name="extra"/> adds outfit bones before the driver is made.
        /// </summary>
        private static Body Build(System.Action<Body> extra)
        {
            _element = 0;
            var b = new Body { Root = new GameObject("costume-cloth-body") };
            var hips = Node(b, CanonicalRig.Hips, null, new Vector3(0f, 9f, 0f));
            var spine = Node(b, CanonicalRig.Spine, hips, new Vector3(0f, 2f, 0f));
            var chest = Node(b, CanonicalRig.Chest, spine, new Vector3(0f, 2f, 0f));
            var neck = Node(b, CanonicalRig.Neck, chest, new Vector3(0f, 1f, 0f));
            Node(b, CanonicalRig.Head, neck, new Vector3(0f, 1f, 0f));
            foreach (var (side, sx) in new[] { ("Left", -1f), ("Right", 1f) })
            {
                var ua = Node(b, side + "UpperArm", chest, new Vector3(1.5f * sx, 0.3f, 0f));
                var la = Node(b, side + "LowerArm", ua, new Vector3(0.4f * sx, -2.5f, 0f));
                Node(b, side + "Hand", la, new Vector3(0.1f * sx, -2.4f, 0f));
                var ul = Node(b, side + "UpperLeg", hips, new Vector3(0.7f * sx, 0f, 0f));
                var ll = Node(b, side + "LowerLeg", ul, new Vector3(0f, -4f, 0f));
                Node(b, side + "Foot", ll, new Vector3(0f, -4f, 0f));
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
            foreach (var name in CanonicalRig.PersonRequired)
                if (b.ByName.TryGetValue(name, out var t))
                {
                    b.View.Map[name] = t;
                    b.Rig.Bones[b.Index(name)].Slot = 0;
                }
            for (int i = 0; i < b.Rig.Bones.Length; i++)
                if (!b.View.Map.ContainsValue(b.Bones[i])) b.Rig.Bones[i].Slot = -1;
            return b;
        }

        private static ClothChainSpec Drape(string name, int[] bones) => new ClothChainSpec
        {
            // The spec BuildSpecsFromRigMap gives an outfit's cloth chain.
            Name = name, Bones = bones, Mode = ClothMode.Physics, DrapeWithGravity = true, OutwardBias = 0.12f,
            Gravity = 98.1f, Stiffness = 5.5f, Drag = 0.25f, MaxAngleDeg = 75f,
        };

        private static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
            return a + ab * t;
        }

        /// <summary>
        /// FFX-2 Rikku's scarf: a seven-joint chain from the chest, authored hanging forward in front of the thigh. The
        /// thigh swings forward and back through it as she walks.
        /// </summary>
        private static Body ScarfBody(out int[] scarf)
        {
            var ids = new List<string>();
            var b = Build(body =>
            {
                Transform p = Node(body, "scarf0", body.ByName[CanonicalRig.Chest], new Vector3(-0.7f, 0f, -0.4f));
                ids.Add("scarf0");
                for (int k = 1; k <= 6; k++)
                {
                    p = Node(body, "scarf" + k, p, new Vector3(0f, -1.3f, -0.55f));
                    ids.Add("scarf" + k);
                }
            });
            scarf = new int[ids.Count];
            for (int i = 0; i < ids.Count; i++) scarf[i] = b.Index(ids[i]);
            return b;
        }

        [Test]
        public void AScarfOverASwingingThighKeepsItsSide()
        {
            // Owner report (hiku08, build 201): "her scarf flips sides of her leg back and forth". The drape hangs the
            // scarf onto the thigh's axis and the capsule pushed each joint out along whichever side was nearest, so a
            // swinging thigh threw it to the back of the leg and stiffness pulled it through again. Rule: a chain
            // pushed out of a body capsule goes to the side its authored pose is on.
            var b = ScarfBody(out var scarf);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.0", scarf) })!;
                Transform thigh = b.ByName[CanonicalRig.LeftUpperLeg], knee = b.ByName[CanonicalRig.LeftLowerLeg];
                float r = 0.33f * 4f;
                int behind = 0, samples = 0, flips = 0;
                var lastSide = new int[scarf.Length];
                var behindByJoint = new int[scarf.Length];
                var where = new System.Text.StringBuilder();
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                for (int f = 1; f <= 240; f++)
                {
                    float t = f * dt;
                    thigh.localRotation = Quaternion.Euler(40f * Mathf.Sin(2f * Mathf.PI * t / 1.1f), 0f, 0f);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    Vector3 a = thigh.position, k = knee.position, axis = (k - a).normalized;
                    Vector3 forward = Vector3.ProjectOnPlane(Vector3.back, axis).normalized;
                    for (int j = 1; j < scarf.Length; j++)
                    {
                        Vector3 p = b.Bones[scarf[j]].position;
                        Vector3 c = Closest(p, a, k);
                        float along = Vector3.Dot(p - a, axis);
                        if (along <= 0f || along >= (k - a).magnitude || (p - c).magnitude > 2f * r) continue;
                        samples++;
                        int side = Vector3.Dot(p - c, forward) >= 0f ? 1 : -1;
                        if (side < 0)
                        {
                            behind++;
                            behindByJoint[j]++;
                            if (where.Length < 400)
                                where.Append($" f{f}j{j}:{(p - c).magnitude / r:F2}r@{along / (k - a).magnitude:F2}");
                        }
                        if (lastSide[j] != 0 && side != lastSide[j]) flips++;
                        lastSide[j] = side;
                    }
                }
                Assert.Greater(samples, 50, "the scarf hangs over the thigh");
                Assert.That(behind, Is.EqualTo(0), $"scarf joints behind the thigh: {behind} of {samples} ({flips} flips; per joint "
                    + string.Join(",", behindByJoint) + ";" + where + ")");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void AScarfMovesTheSameWhenFramesComeUnevenly()
        {
            // Owner note (wedding outfit video): "toggling F12 seemed to change the physics". The cloth step read the
            // speed from the last two tip positions whatever the time between them, so uneven frames (the developer panel
            // is drawn) kicked it; and a frame with no new game time stepped it on wall-clock time.
            float[] Run(bool uneven)
            {
                var b = ScarfBody(out var scarf);
                try
                {
                    var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.0", scarf) })!;
                    var tip = b.Bones[scarf[scarf.Length - 1]];
                    var outZ = new List<float>();
                    float t = 0f, next = 0.25f;
                    int n = 0;
                    cloth.Tick(null, 0, 1f / 60f, 1f, cut: true, null, b.Root.transform);
                    while (t < 2.0f)
                    {
                        float dt = uneven ? (n++ % 2 == 0 ? 1f / 25f : 1f / 200f) : 1f / 120f;
                        t += dt;
                        b.Root.transform.position = new Vector3(0f, 0f, -6f * t);
                        cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                        if (t >= next) { outZ.Add(tip.position.z - b.Root.transform.position.z); next += 0.25f; }
                    }
                    return outZ.ToArray();
                }
                finally { Object.DestroyImmediate(b.Root); }
            }
            float[] even = Run(false), jitter = Run(true);
            int m = Mathf.Min(even.Length, jitter.Length);
            Assert.Greater(m, 5);
            float worst = 0f;
            for (int i = 0; i < m; i++) worst = Mathf.Max(worst, Mathf.Abs(even[i] - jitter[i]));
            Assert.Less(worst, 0.35f, $"scarf tip differs by {worst:F2} units between even and uneven frames");
        }

        [Test]
        public void AScarfKeepsGameTimeAtFourTimesSpeed()
        {
            // Review B438: at ×4 a 60 fps frame is 4/60 s of game time, at ×4 and 30 fps 8/60 s. Tick clamped the step to
            // 0.05 s, so the cloth ran at three quarters of game time (half at 30 fps): it trailed and swung slowly. The
            // same game time in steps of 1/120 s and of 4/60 or 8/60 s must give the same cloth.
            float[] Run(float dt)
            {
                var b = ScarfBody(out var scarf);
                try
                {
                    var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.0", scarf) })!;
                    var tip = b.Bones[scarf[scarf.Length - 1]];
                    var outZ = new List<float>();
                    cloth.Tick(null, 0, 1f / 60f, 1f, cut: true, null, b.Root.transform);
                    int frames = Mathf.RoundToInt(2f / dt), every = Mathf.RoundToInt(0.4f / dt);
                    for (int f = 1; f <= frames; f++)
                    {
                        float t = f * dt;
                        // Runs forward for half a second, then stops: the scarf trails, then swings back.
                        b.Root.transform.position = new Vector3(0f, 0f, -8f * Mathf.Min(t, 0.5f));
                        cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                        if (f % every == 0) outZ.Add(tip.position.z - b.Root.transform.position.z);
                    }
                    return outZ.ToArray();
                }
                finally { Object.DestroyImmediate(b.Root); }
            }
            float[] fine = Run(1f / 120f);
            var report = new System.Text.StringBuilder();
            float worstAll = 0f;
            foreach (float dt in new[] { 4f / 60f, 8f / 60f })
            {
                float[] fast = Run(dt);
                Assert.That(fast.Length, Is.EqualTo(fine.Length));
                float worst = 0f;
                for (int i = 0; i < fine.Length; i++) worst = Mathf.Max(worst, Mathf.Abs(fine[i] - fast[i]));
                worstAll = Mathf.Max(worstAll, worst);
                report.Append($" {dt * 60f:F0}/60 s: {worst:F2} ("
                    + string.Join(",", System.Array.ConvertAll(fast, v => v.ToString("F2"))) + ");");
            }
            // The bound of AScarfMovesTheSameWhenFramesComeUnevenly: a child link sees its parent's move over a frame as
            // one straight path, so long frames differ a little while the body moves (not a game-time error).
            Assert.Less(worstAll, 0.35f, "scarf tip differs from 1/120 s steps (1/120: "
                + string.Join(",", System.Array.ConvertAll(fine, v => v.ToString("F2"))) + ");" + report);
        }

        /// <summary>
        /// Yuna's wedding dress (c121/c043): a waist joint carries two feather sprays, one each side, authored sticking
        /// out and up from the hips (the arms are out in the bind pose). The rig map's chain is [joint, spray, tip].
        /// </summary>
        private static (Body Body, RigMap Map) WeddingBody()
        {
            Body b = Build(body =>
            {
                var waist = Node(body, "waist", body.ByName[CanonicalRig.Hips], new Vector3(0f, 0.5f, 0f));
                var left = Node(body, "sprayL", waist, new Vector3(-0.7f, 0.3f, 0.4f));
                Node(body, "sprayL1", left, new Vector3(-1.2f, 0.57f, -0.57f));
                var right = Node(body, "sprayR", waist, new Vector3(0.7f, 0.3f, 0.4f));
                Node(body, "sprayR1", right, new Vector3(1.2f, 0.57f, -0.57f));
            });
            int El(string n) => b.Driver.Descs[b.Index(n)].Element;
            // Game space (y down) rest positions, as the importer writes them.
            Vector3 G(string n) { var p = b.ByName[n].position; return new Vector3(p.x, -p.y, p.z); }
            var bones = new List<RigMap.Bone>();
            foreach (var name in CanonicalRig.PersonRequired)
                bones.Add(new RigMap.Bone(name, El(name), G(name), Quaternion.identity));
            var chain = new RigMap.Chain("Cloth.0", new[] { El("waist"), El("sprayL"), El("sprayL1") },
                new[] { G("waist"), G("sprayL"), G("sprayL1") });
            var map = RigMap.Create("c121", RigKind.Person, "test", b.Bones.Count, 14f, 0f, 9f, bones.ToArray(),
                new[] { chain }, System.Array.Empty<RigMap.Socket>(), out string error);
            Assert.IsNotNull(map, error);
            return (b, map!);
        }

        [Test]
        public void WeddingFeathersKeepTheirShapeAndStayOutOfTheArm()
        {
            // Owner reports (znkd06, hiku08, build 208-209): the feathers "go through her" upper arm and body. The chain
            // rotated the waist joint (dragging the other spray with it) and hung sprays authored out and up straight
            // down; nothing kept them out of the arms.
            var (b, map) = WeddingBody();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                Assert.That(specs.Count, Is.EqualTo(1));
                Assert.That(specs[0].Bones[0], Is.Not.EqualTo(b.Index("waist")),
                    "a chain never turns a joint that carries other branches (the other spray)");
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;

                Transform otherTip = b.ByName["sprayR1"], spray = b.ByName["sprayL"], tip = b.ByName["sprayL1"];
                Vector3 otherRest = otherTip.position;
                Vector3 authored = (tip.position - spray.position).normalized;
                Transform ua = b.ByName[CanonicalRig.LeftUpperArm], la = b.ByName[CanonicalRig.LeftLowerArm],
                    hand = b.ByName[CanonicalRig.LeftHand];
                float forearmR = 0.2f * Vector3.Distance(la.position, hand.position);

                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float worstDeg = 0f, closest = float.MaxValue;
                for (int f = 1; f <= 180; f++)
                {
                    // The arm hangs, then swings in towards the hip and back (a cutscene gesture).
                    ua.localRotation = Quaternion.Euler(0f, 0f, f < 60 ? 0f : 18f * Mathf.Sin((f - 60) * dt * Mathf.PI));
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (f < 60) worstDeg = Mathf.Max(worstDeg, Vector3.Angle(authored, (tip.position - spray.position).normalized));
                    closest = Mathf.Min(closest, Vector3.Distance(tip.position, Closest(tip.position, la.position, hand.position)));
                }
                Assert.Less(Vector3.Distance(otherTip.position, otherRest), 0.01f, "the other spray stays where it is authored");
                Assert.Less(worstDeg, 35f, "a spray authored out and up keeps its shape (it is not a hanging drape)");
                Assert.GreaterOrEqual(closest, 0.85f * forearmR, "the spray stays outside the forearm");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>
        /// FFX-2 Rikku's scarf tails (c007/c107 <c>Hair.0</c>): tied at the back of the head and authored out behind it
        /// (about 60 deg from hanging), where her own motions start them.
        /// </summary>
        private static (Body Body, RigMap Map, string[] Links) ScarfTailBody()
        {
            var links = new[] { "tie", "tail1", "tail2", "tail3" };
            Body b = Build(body =>
            {
                var tie = Node(body, "tie", body.ByName[CanonicalRig.Head], new Vector3(0f, 0.3f, 0.6f));
                var t1 = Node(body, "tail1", tie, new Vector3(0f, -0.9f, 1.4f));
                var t2 = Node(body, "tail2", t1, new Vector3(0f, -1.0f, 1.3f));
                Node(body, "tail3", t2, new Vector3(0f, -1.1f, 1.2f));
            });
            int El(string n) => b.Driver.Descs[b.Index(n)].Element;
            Vector3 G(string n) { var p = b.ByName[n].position; return new Vector3(p.x, -p.y, p.z); }
            var bones = new List<RigMap.Bone>();
            foreach (var name in CanonicalRig.PersonRequired)
                bones.Add(new RigMap.Bone(name, El(name), G(name), Quaternion.identity));
            var chain = new RigMap.Chain("Hair.0", System.Array.ConvertAll(links, El), System.Array.ConvertAll(links, G));
            var map = RigMap.Create("c007", RigKind.Person, "test", b.Bones.Count, 14f, 0f, 9f, bones.ToArray(),
                new[] { chain }, System.Array.Empty<RigMap.Socket>(), out string error);
            Assert.IsNotNull(map, error);
            return (b, map!, links);
        }

        /// <summary>Mean angle (deg) of the tail's links from straight down after 2 s standing.</summary>
        private static float TailAngleAfterStanding(bool ownMotions)
        {
            var (b, map, links) = ScarfTailBody();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: ownMotions);
                Assert.That(specs.Count, Is.EqualTo(1));
                Assert.That(specs[0].HairSpring, Is.EqualTo(ownMotions), "a spring only on the member's own motions");
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                for (int f = 1; f <= 120; f++) cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                float sum = 0f;
                for (int i = 1; i < links.Length; i++)
                    sum += Vector3.Angle(Vector3.down, b.ByName[links[i]].position - b.ByName[links[i - 1]].position);
                return sum / (links.Length - 1);
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void HairOnAnotherMembersMotionsHangsInsteadOfStickingOut()
        {
            // Lane B483 (walk as Rikku): moved by Tidus's motions, nothing poses her scarf tails, and the hair spring held
            // them out behind her head as stiff blue strips. On another member's motions hair drapes with gravity.
            float own = TailAngleAfterStanding(ownMotions: true);
            float other = TailAngleAfterStanding(ownMotions: false);
            Assert.Greater(own, 40f, "on her own motions the authored shape (57 deg) is kept (" + own.ToString("F1") + " deg)");
            Assert.Less(other, 20f, "on another member's motions the tails hang (" + other.ToString("F1") + " deg)");
        }

        [Test]
        public void UnmappedClothBonesHangOnAnotherMembersMotions()
        {
            // Lane B483 (walk as Rikku): her blue strips are skinned to c007 bones 32-37 and 64-69, off each shoulder,
            // named SkeletonNode_N and in no rig-map chain. Authored straight out sideways (a zero-length pivot, then
            // links along x), they stuck out stiffly under Tidus's motions. Chains carrying cloth skin now hang.
            var strip = new[] { "pivot", "s0", "s1", "s2", "s3" };
            var brow = new[] { "brow0", "brow1", "brow2" };
            Body b = Build(body =>
            {
                var p = Node(body, "pivot", body.ByName[CanonicalRig.Chest], new Vector3(-1.2f, 0.3f, 0.3f));
                p = Node(body, "s0", p, Vector3.zero);
                p = Node(body, "s1", p, new Vector3(-1.5f, 0f, 0f));
                p = Node(body, "s2", p, new Vector3(-3f, 0f, 0f));
                Node(body, "s3", p, new Vector3(-3f, 0f, 0f));
                var q = Node(body, "brow0", body.ByName[CanonicalRig.Head], new Vector3(0f, 0.5f, -0.5f));
                q = Node(body, "brow1", q, new Vector3(0.5f, 0f, 0f));
                Node(body, "brow2", q, new Vector3(0.5f, 0f, 0f));
            });
            try
            {
                var cloth = new bool[b.Bones.Count];
                cloth[b.Index("s1")] = cloth[b.Index("s2")] = true;
                var specs = ClothChainDriver.UnmappedClothSpecs(b.Driver, b.Rig, cloth, new HashSet<int>());
                Assert.That(specs.Count, Is.EqualTo(1), "only the chain carrying cloth, not the brow");
                Assert.That(specs[0].Bones, Is.EqualTo(System.Array.ConvertAll(strip, b.Index)), "from the pivot to the tip");
                Assert.IsTrue(specs[0].DrapeWithGravity);
                var taken = new HashSet<int> { b.Index("s1") };
                Assert.That(ClothChainDriver.UnmappedClothSpecs(b.Driver, b.Rig, cloth, taken).Count, Is.LessThanOrEqualTo(1));
                foreach (var s in ClothChainDriver.UnmappedClothSpecs(b.Driver, b.Rig, cloth, taken))
                    Assert.That(s.Bones, Has.No.Member(b.Index("s1")), "bones a rig-map chain drives are left to it");

                float Angle()
                {
                    float sum = 0f;
                    for (int i = 2; i < strip.Length; i++)
                        sum += Vector3.Angle(Vector3.down, b.ByName[strip[i]].position - b.ByName[strip[i - 1]].position);
                    return sum / (strip.Length - 2);
                }
                Assert.Greater(Angle(), 80f, "authored straight out");
                var driver = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                const float dt = 1f / 60f;
                driver.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                for (int f = 1; f <= 120; f++) driver.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                float hung = Angle();
                Assert.Less(hung, 25f, "the strip hangs (" + hung.ToString("F1") + " deg)");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }
    }
}
