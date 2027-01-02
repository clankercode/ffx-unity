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
        /// <summary>The meshes a test's bodies are made of: a body's root takes its bones with it, not its meshes, and the
        /// editor keeps those for the whole run.</summary>
        private static readonly List<Mesh> _meshes = new List<Mesh>();

        private static Mesh Made(Mesh mesh)
        {
            _meshes.Add(mesh);
            return mesh;
        }

        [TearDown]
        public void DestroyMeshes()
        {
            foreach (var mesh in _meshes) Object.DestroyImmediate(mesh);
            _meshes.Clear();
        }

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
                var foot = Node(b, side + "Foot", ll, new Vector3(0f, -4f, 0f));
                Node(b, side + "Toes", foot, new Vector3(0f, -0.4f, -1.1f));
            }
            extra(b);
            var meshGo = new GameObject("body");
            meshGo.transform.SetParent(b.Root.transform, false);
            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.bones = b.Bones.ToArray();
            var inst = new ClassicLibrary.Instance(b.Root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, Made(new Mesh()), default, 0, 0));
            b.Driver = new StateView3D.BoneDriver(inst);
            b.Rig = RetargetRig.IdentityOf(b.Driver.Descs, Quaternion.identity)!;
            b.View = new BodyView(b.Root);
            foreach (var name in CanonicalRig.PersonBones)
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
                foreach (var s in specs)
                    Assert.That(s.Bones[0], Is.Not.EqualTo(b.Index("waist")),
                        "a chain never turns a joint that carries other branches (the other spray)");
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;

                Transform spray = b.ByName["sprayL"], tip = b.ByName["sprayL1"];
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
                Assert.Less(worstDeg, 35f, "a spray authored out and up keeps its shape (it is not a hanging drape)");
                Assert.GreaterOrEqual(closest, 0.85f * forearmR, "the spray stays outside the forearm");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void AMenuFigureKeepsTheWeddingFeathersAsTheFieldDoes()
        {
            // Owner report hiku05 (build 229): "the feathers on her back are still rotated wrongly and clipping through her
            // here. We fixed it for her in other situations already". The menus hung every chain straight down; the field
            // keeps a spray authored out and up in its authored shape (WeddingFeathersKeepTheirShapeAndStayOutOfTheArm).
            var (b, map) = WeddingBody();
            try
            {
                var figure = FFXU.Runtime.UI.MenuFigure.OnRig("c002", "c121", new ClassicLibrary.Instance(b.Root), b.Driver,
                    null, b.Rig, map, System.Array.Empty<Transform[]>(), null);
                Assert.IsNotNull(figure.Chains, "the spray is driven");
                Transform spray = b.ByName["sprayL"], tip = b.ByName["sprayL1"];
                Vector3 authored = (tip.position - spray.position).normalized;
                figure.AfterPose(0f);
                for (int f = 1; f <= 120; f++) figure.AfterPose(f / 60f);
                Assert.Less(Vector3.Angle(authored, (tip.position - spray.position).normalized), 35f,
                    "a menu figure keeps the spray's authored shape, as the field does");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void AWrappedIdleClockStepsTheSpraysAcrossTheSeam()
        {
            // Review B511: the chooser poses a member on its idle's clock taken modulo the loop's length, so at every
            // turn of the loop the clock goes back. AfterPose took that for a cut and re-seeded the chains at their
            // authored rest: a spray that had settled a few degrees under its own weight jumped back and swung out again,
            // once per loop. A pose across the seam is one ordinary step, the same as the next frame's step from the same
            // state; the same pose without the loop's length is a cut, and that is visible.
            var (b, map) = WeddingBody();
            try
            {
                var figure = FFXU.Runtime.UI.MenuFigure.OnRig("c002", "c121", new ClassicLibrary.Instance(b.Root), b.Driver,
                    null, b.Rig, map, System.Array.Empty<Transform[]>(), null)!;
                Transform spray = b.ByName["sprayL"], tip = b.ByName["sprayL1"];
                Transform root = b.Root.transform;
                Vector3 Aim() => root.InverseTransformDirection(tip.position - spray.position).normalized;
                const float dt = 1f / 60f;
                // Nearly a second still (the chains settle on their rest), the pose clock at the loop's last frame.
                void Settle()
                {
                    root.position = Vector3.zero;
                    root.rotation = Quaternion.identity;
                    figure.AfterPose(0f);
                    for (int f = 1; f <= 59; f++) figure.AfterPose(f * dt);
                }
                Settle();
                figure.AfterPose(1f); // an ordinary step on
                Vector3 stepped = Aim();
                Settle();
                figure.AfterPose(0f, 1f); // the loop's first frame: across the seam
                float seam = Vector3.Angle(stepped, Aim());
                Assert.Less(seam, 0.05f, $"a step across the seam is the same step as any other (differs by {seam:F3})");
                Settle();
                figure.AfterPose(0f); // the same pose without the loop's length: a cut
                float cut = Vector3.Angle(stepped, Aim());
                Assert.Greater(cut, 0.5f, $"a cut re-seeds the spray at its rest, {cut:F2} degrees from where it had settled");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>The rig map the importer writes for c121: one chain per feather spray, rooted at the waist joint.</summary>
        private static (Body Body, RigMap Map) WeddingBothSprays()
        {
            var (b, _) = WeddingBody();
            int El(string n) => b.Driver.Descs[b.Index(n)].Element;
            Vector3 G(string n) { var p = b.ByName[n].position; return new Vector3(p.x, -p.y, p.z); }
            var bones = new List<RigMap.Bone>();
            foreach (var name in CanonicalRig.PersonRequired)
                bones.Add(new RigMap.Bone(name, El(name), G(name), Quaternion.identity));
            // c121.rig.json names only one spray (waist 4 → 7 → 8); the other (4 → 5 → 6) is a sibling strand.
            var chain = new RigMap.Chain("Cloth.0", new[] { El("waist"), El("sprayR"), El("sprayR1") },
                new[] { G("waist"), G("sprayR"), G("sprayR1") });
            var map = RigMap.Create("c121", RigKind.Person, "test", b.Bones.Count, 14f, 0f, 9f, bones.ToArray(),
                new[] { chain }, System.Array.Empty<RigMap.Socket>(), out string error);
            Assert.IsNotNull(map, error);
            return (b, map!);
        }

        [Test]
        public void BothWeddingSpraysAreDriven()
        {
            // Owner report 1610_bvyt09 (B469): the feathers "still rotate weirdly". The map names one spray; the chain
            // dropped the branching waist joint and drove that spray alone, so one spray swung and the other stood rigid
            // beside it. Rule: when a chain's root joint carries other strands, each strand is its own chain.
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var roots = new List<int>();
                foreach (var s in specs) roots.Add(s.Bones[0]);
                Assert.That(roots, Is.EquivalentTo(new[] { b.Index("sprayL"), b.Index("sprayR") }),
                    "one chain per spray, none turning the waist");
                foreach (var s in specs) Assert.That(s.BodyCollision && s.HairSpring, Is.True, "sprays are ornaments");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [TestCase(0.25f)]
        [TestCase(1f)]
        [TestCase(4f)]
        public void WeddingSpraysReturnToTheirRestAfterRunsAndStops(float speed)
        {
            // Owner video (1610_bvyt09, x2 and x0.25): after each stop a spray flips up onto her shoulder blade and
            // stays turned. The swinging arm shoved the tip past its cone (collision passes after the first ignored the
            // cone) and the spring held it there. Rule: after N run/stop cycles at x0.25 to x4 the sprays are back at
            // their authored direction once she stands, and never leave their cone on the way.
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                Transform[] sprays = { b.ByName["sprayL"], b.ByName["sprayR"] };
                Transform[] tips = { b.ByName["sprayL1"], b.ByName["sprayR1"] };
                Transform hips = b.ByName[CanonicalRig.Hips];
                var authored = new Vector3[2];
                for (int k = 0; k < 2; k++)
                    authored[k] = hips.InverseTransformDirection(tips[k].position - sprays[k].position).normalized;
                Transform lua = b.ByName[CanonicalRig.LeftUpperArm], rua = b.ByName[CanonicalRig.RightUpperArm];
                Transform lul = b.ByName[CanonicalRig.LeftUpperLeg], rul = b.ByName[CanonicalRig.RightUpperLeg];

                float frame = 1f / 60f, dt = frame * speed;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                // Standing (arms hanging) the sprays settle where the arms let them; that is the rest they must return to.
                for (float t = 0f; t < 1.5f; t += dt) cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                var standing = new Vector3[2];
                for (int k = 0; k < 2; k++)
                    standing[k] = hips.InverseTransformDirection(tips[k].position - sprays[k].position).normalized;
                float gameT = 0f, worstMoving = 0f, worstRest = 0f;
                var where = new System.Text.StringBuilder();
                var moving = new System.Text.StringBuilder();
                const int cycles = 6;
                const float runFor = 0.8f, standFor = 1.2f;
                for (int c = 0; c < cycles; c++)
                {
                    float start = gameT;
                    while (gameT < start + runFor + standFor)
                    {
                        gameT += dt;
                        float local = gameT - start;
                        bool running = local < runFor;
                        float ph = 2f * Mathf.PI * local / 0.6f;
                        // Running: she moves forward and turns a little, the arms swing hard in towards the hips and the
                        // legs stride; standing: everything still at the bind pose.
                        float run = running ? 1f : 0f;
                        // About 30 units/s (two body heights a second, her field run) and a sharp turn each cycle; she stops
                        // dead, facing a new way, as the owner's run/stop clip does.
                        float heading = (c % 2 == 0 ? 1f : -1f) * 70f * Mathf.Clamp01(local / 0.25f);
                        b.Root.transform.rotation = Quaternion.Euler(0f, heading, 0f);
                        b.Root.transform.position += b.Root.transform.rotation * Vector3.back * (run * 30f * dt);
                        lua.localRotation = Quaternion.Euler(run * 50f * Mathf.Sin(ph), 0f, run * 25f);
                        rua.localRotation = Quaternion.Euler(-run * 50f * Mathf.Sin(ph), 0f, -run * 25f);
                        lul.localRotation = Quaternion.Euler(run * 40f * Mathf.Sin(ph), 0f, 0f);
                        rul.localRotation = Quaternion.Euler(-run * 40f * Mathf.Sin(ph), 0f, 0f);
                        cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                        for (int k = 0; k < 2; k++)
                        {
                            Vector3 d = hips.InverseTransformDirection(tips[k].position - sprays[k].position).normalized;
                            float cone = Vector3.Angle(authored[k], d);
                            if (cone > worstMoving && moving.Length < 300) moving.Append($" c{c}s{k}@{local:F2}:{cone:F1}");
                            worstMoving = Mathf.Max(worstMoving, cone);
                            if (local > runFor + standFor - 0.15f)
                            {
                                float a = Vector3.Angle(standing[k], d);
                                if (a > worstRest && where.Length < 300) where.Append($" c{c}s{k}:{a:F1}");
                                worstRest = Mathf.Max(worstRest, a);
                            }
                        }
                    }
                }
                // A feather spray is stiff: it sways a little round its authored direction and never swings up over the
                // shoulder blade, whatever the arm or a stop does to it.
                TestContext.WriteLine($"x{speed}: swing {worstMoving:F1} deg ({moving}), rest {worstRest:F1} deg ({where})");
                Assert.Less(worstMoving, 25f, $"x{speed}: a spray swung off its authored direction:{moving}");
                Assert.Less(worstRest, 4f, $"x{speed}: after a stop a spray rests off where it stood by{where}");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [TestCase(1f)]
        [TestCase(2f)]
        public void WeddingSpraysDoNotTwitchStandingStill(float speed)
        {
            // Owner report 0207_hiku19 (x2, standing): "the wings on the wedding dress kind of twitch". The live trace has
            // a spray creep a little each tick, then jump a third of a unit in one tick and back the next, with no floor,
            // skin or rest pass in it. Rule: standing (an idle's slow breath in the chest and arms) a spray moves smoothly:
            // no frame steps far more than the breath moves it.
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                Transform[] sprays = { b.ByName["sprayL"], b.ByName["sprayR"] };
                Transform[] tips = { b.ByName["sprayL1"], b.ByName["sprayR1"] };
                Transform spine = b.ByName[CanonicalRig.Spine];
                Transform lua = b.ByName[CanonicalRig.LeftUpperArm], rua = b.ByName[CanonicalRig.RightUpperArm];
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                var prev = new Vector3[2];
                float worst = 0f, sum = 0f;
                int steps = 0, big = 0;
                var where = new System.Text.StringBuilder();
                for (int f = 1; f <= 360; f++)
                {
                    // The idle: a breath every 3.2 s lifts the chest a degree and the arms a little out and forward.
                    float t = f * dt, s = Mathf.Sin(2f * Mathf.PI * t / 3.2f);
                    spine.localRotation = Quaternion.Euler(1f * s, 0f, 0f);
                    lua.localRotation = Quaternion.Euler(2f * s, 0f, -1.5f * s);
                    rua.localRotation = Quaternion.Euler(2f * s, 0f, 1.5f * s);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    for (int k = 0; k < 2; k++)
                    {
                        Vector3 d = (tips[k].position - sprays[k].position).normalized;
                        if (f > 60)
                        {
                            float step = Vector3.Angle(prev[k], d);
                            sum += step;
                            steps++;
                            if (step > 1f * speed) big++;
                            if (step > worst && where.Length < 300) where.Append($" s{k}f{f}:{step:F2}");
                            worst = Mathf.Max(worst, step);
                        }
                        prev[k] = d;
                    }
                }
                TestContext.WriteLine($"x{speed}: spray step per frame mean {sum / steps:F3} deg, worst {worst:F2} deg, " +
                    $"{big} frames over {speed:F0} deg ({where})");
                Assert.LessOrEqual(worst, 1f * speed, $"x{speed}: a spray jumped standing still:{where}");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void AFeatherAtTheEdgeOfABreathingArmDoesNotSnap(int speed)
        {
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var arm = b.ByName[CanonicalRig.LeftUpperArm];
                var spine = b.ByName[CanonicalRig.Spine];
                var tips = new[] { b.ByName["sprayL1"], b.ByName["sprayR1"] };
                var fore = b.ByName[CanonicalRig.LeftLowerArm];
                var hand = b.ByName[CanonicalRig.LeftHand];
                float foreR = 0.2f * Vector3.Distance(fore.position, hand.position);
                float dt = speed / 60f, worst = 0f, back = 0f, clearance = float.PositiveInfinity;
                var last = new Vector3[2];
                var move = new Vector3[2];
                for (int f = 0; f < 480; f++)
                {
                    float t = f * dt;
                    spine.localRotation = Quaternion.Euler(Mathf.Sin(t * 2f), 0f, 0f);
                    arm.localRotation = Quaternion.Euler(4f * Mathf.Sin(t * 2f), 0f, 5f * Mathf.Cos(t));
                    cloth.Tick(null, 0, dt, 1f, f == 0, null, b.Root.transform);
                    for (int i = 0; i < tips.Length; i++)
                    {
                        Vector3 delta = tips[i].position - last[i];
                        if (f > 30)
                        {
                            worst = Mathf.Max(worst, (delta - move[i]).magnitude);
                            if (Vector3.Dot(delta, move[i]) < 0f)
                                back = Mathf.Max(back, Mathf.Min(delta.magnitude, move[i].magnitude));
                        }
                        last[i] = tips[i].position;
                        move[i] = delta;
                    }
                    for (int k = 0; k <= 16; k++)
                    {
                        Vector3 q = Vector3.Lerp(tips[0].parent.position, tips[0].position, k / 16f);
                        clearance = Mathf.Min(clearance, Vector3.Distance(q, Closest(q, fore.position, hand.position)) / foreR);
                    }
                }
                TestContext.WriteLine($"x{speed} peak change {worst:F4}, reversal {back:F4}, clearance {clearance:F3}");
                Assert.GreaterOrEqual(clearance, 0.85f, "a slow forearm must not pass through the spray");
                Assert.Less(back, 0.012f * speed, "no full-speed there and back");
                Assert.Less(worst, 0.04f * speed, "the tip reverses much faster than the arm");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void AFeatherReturnsAfterASlowArmSweepAndStaysQuietThroughBreaths()
        {
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var arm = b.ByName[CanonicalRig.LeftUpperArm];
                var hand = b.ByName[CanonicalRig.LeftHand];
                var spray = b.ByName["sprayL"];
                var tip = b.ByName["sprayL1"];
                const float dt = 1f / 60f;
                for (int i = 0; i <= 120; i++) cloth.Tick(null, 0, dt, 1f, i == 0, null, b.Root.transform);
                Vector3 rest = tip.position - spray.position;
                // Stay below the idle hand-speed limit throughout the sweep, including the return.
                int n = Mathf.CeilToInt(Vector3.Distance(arm.position, hand.position) * 45f * Mathf.Deg2Rad / (0.9f * dt));
                Vector3 last = tip.position;
                float step = 0f, error = 0f;
                for (int i = 1; i <= 2 * n + 480; i++)
                {
                    int after = i - 2 * n;
                    float angle = after <= 0 ? 45f * Mathf.Min(i, -after) / n : 2f * Mathf.Sin(after * dt * 2f);
                    arm.localRotation = Quaternion.Euler(angle, 0f, 0f);
                    cloth.Tick(null, 0, dt, 1f, false, null, b.Root.transform);
                    step = Mathf.Max(step, (tip.position - last).magnitude);
                    last = tip.position;
                    if (after > 300) error = Mathf.Max(error, Vector3.Angle(rest, tip.position - spray.position));
                }
                string measured = $"breathing up to {error:F2} deg off rest, largest step {step:F3}";
                TestContext.WriteLine(measured);
                Assert.Less(error, 8f, measured);
                Assert.Less(step, 0.08f, measured);
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void AnArmPressedIntoASprayNeverPushesItPastItsCone()
        {
            // Owner video (1610_bvyt09, x0.25): a spray flips up over her shoulder blade when an arm comes down on it.
            // CollideBody kept the cone on its first pass only ("the body wins" after that), so an arm lying across an
            // ornament shoved it round the arm and up, far past its swing limit, and the spring held it there. Rule: an
            // ornament (sprung to its authored shape) never leaves its cone; the body yields instead.
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                Transform hips = b.ByName[CanonicalRig.Hips];
                Transform[] sprays = { b.ByName["sprayL"], b.ByName["sprayR"] };
                Transform[] tips = { b.ByName["sprayL1"], b.ByName["sprayR1"] };
                Transform[] arms = { b.ByName[CanonicalRig.LeftUpperArm], b.ByName[CanonicalRig.RightUpperArm] };
                var authored = new Vector3[2];
                for (int k = 0; k < 2; k++)
                    authored[k] = hips.InverseTransformDirection(tips[k].position - sprays[k].position).normalized;
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float worst = 0f;
                var where = new System.Text.StringBuilder();
                // The arms sweep through every pose across the sprays: in towards the hips, forward and back over them.
                for (int pose = 0; pose < 24; pose++)
                {
                    float inward = -10f + 5f * (pose % 6), swing = -45f + 30f * (pose / 6);
                    for (int f = 0; f < 40; f++)
                    {
                        arms[0].localRotation = Quaternion.Euler(swing, 0f, -inward);
                        arms[1].localRotation = Quaternion.Euler(swing, 0f, inward);
                        cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    }
                    for (int k = 0; k < 2; k++)
                    {
                        Vector3 d = hips.InverseTransformDirection(tips[k].position - sprays[k].position).normalized;
                        float a = Vector3.Angle(authored[k], d);
                        if (a > worst && where.Length < 300) where.Append($" s{k}@in{inward}/sw{swing}:{a:F1}");
                        worst = Mathf.Max(worst, a);
                    }
                }
                Assert.LessOrEqual(worst, 45.5f, $"an arm pushed a spray past its 45 deg cone:{where}");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void ASwingingArmNeverPassesThroughASprayLink()
        {
            // Owner report bvyt09 (build 216): "the wings on the back of yuna's wedding dress clip through her arms when
            // she runs". The arm pushed only each feather's tip out of the forearm; a forearm swinging between a feather's
            // root and tip went straight through the feather. Rule: no point of a spray link comes inside the forearm.
            float Run(bool linkClear)
            {
                bool was = ClothChainDriver.ArmLinkClear;
                ClothChainDriver.ArmLinkClear = linkClear;
                var (b, map) = WeddingBothSprays();
                try
                {
                    var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                    var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                    Transform ua = b.ByName[CanonicalRig.LeftUpperArm], la = b.ByName[CanonicalRig.LeftLowerArm],
                        hand = b.ByName[CanonicalRig.LeftHand];
                    Transform[] links = { b.ByName["sprayL"], b.ByName["sprayL1"] };
                    float foreR = 0.2f * Vector3.Distance(la.position, hand.position);
                    const float dt = 1f / 60f;
                    cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                    float worst = float.MaxValue;
                    // A run's arm swing: forward and back across the spray, a little in towards the hips.
                    for (int f = 1; f <= 240; f++)
                    {
                        float ph = 2f * Mathf.PI * f * dt / 0.6f;
                        ua.localRotation = Quaternion.Euler(50f * Mathf.Sin(ph), 0f, 10f);
                        cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                        if (f < 30) continue;
                        for (int k = 0; k <= 16; k++)
                        {
                            Vector3 q = Vector3.Lerp(links[0].position, links[1].position, k / 16f);
                            worst = Mathf.Min(worst, Vector3.Distance(q, Closest(q, la.position, hand.position)) / foreR);
                        }
                    }
                    return worst;
                }
                finally
                {
                    ClothChainDriver.ArmLinkClear = was;
                    Object.DestroyImmediate(b.Root);
                }
            }
            float tipOnly = Run(false), whole = Run(true);
            TestContext.WriteLine($"b577 spray vs forearm: closest {tipOnly:F2} radii tip only, {whole:F2} whole link");
            Assert.Less(tipOnly, 0.85f, "the rig reproduces the report: with the tip-only rule the forearm crosses the link");
            Assert.GreaterOrEqual(whole, 0.85f, $"a spray link stays outside the forearm ({whole:F2} radii)");
        }

        /// <summary>
        /// A wedding-dress back panel: a long chain from the hips hanging behind the legs (c121 Cloth.3/Cloth.5 shape:
        /// 1.3-unit links that fan out and back).
        /// </summary>
        private static Body PanelBody(out int[] panel)
        {
            var ids = new List<string>();
            var b = Build(body =>
            {
                Transform p = Node(body, "panel0", body.ByName[CanonicalRig.Hips], new Vector3(-0.6f, 0f, 1.6f));
                ids.Add("panel0");
                for (int k = 1; k <= 6; k++)
                {
                    p = Node(body, "panel" + k, p, new Vector3(0f, -1.35f, 0.18f));
                    ids.Add("panel" + k);
                }
            });
            panel = new int[ids.Count];
            for (int i = 0; i < ids.Count; i++) panel[i] = b.Index(ids[i]);
            return b;
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void ARunningBackKickStaysBehindTheDressPanel(float speed)
        {
            // Owner reports 1437_bvyt09_2 and 1806_bvyt09_a (B469): the foot and the back of the leg poke through the
            // back of the dress while running. The panel's authored side of the leg was read in the hips' frame, so
            // with the thigh swung back and the shin kicked up that side pointed in front of or under them; only link
            // tips were tested; and the foot had no capsule. Rule (every chain with a body behind it): no link of the
            // panel is inside a thigh, shin or foot capsule, sampled along the whole link, at x1 and x4.
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                Transform ul = b.ByName[CanonicalRig.LeftUpperLeg], ll = b.ByName[CanonicalRig.LeftLowerLeg],
                    foot = b.ByName[CanonicalRig.LeftFoot], toes = b.ByName[CanonicalRig.LeftToes];
                float frame = 1f / 60f, dt = frame * speed;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float worst = 0f;
                var where = new System.Text.StringBuilder();
                int frames = Mathf.RoundToInt(3f / dt);
                for (int f = 1; f <= frames; f++)
                {
                    float t = f * dt, ph = 2f * Mathf.PI * t / 0.7f;
                    // Running stride: the thigh swings -35..+30 deg; the knee bends up to 110 deg on the back swing, so
                    // the shin and foot kick up behind her into the panel.
                    float thigh = 32f * Mathf.Sin(ph);
                    float knee = 55f + 55f * Mathf.Sin(ph - 1.6f);
                    b.Root.transform.position = new Vector3(0f, 0f, -8f * t);
                    ul.localRotation = Quaternion.Euler(thigh, 0f, 0f);
                    ll.localRotation = Quaternion.Euler(-knee, 0f, 0f);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (f < 20) continue;
                    float thighR = Mathf.Clamp(Vector3.Distance(ul.position, ll.position) * 0.33f, 0.08f, 1.35f);
                    float shinR = Mathf.Clamp(Vector3.Distance(ll.position, foot.position) * 0.20f, 0.05f, 0.85f);
                    float footR = shinR * 0.7f;
                    for (int j = 0; j + 1 < panel.Length; j++)
                    {
                        Vector3 p0 = b.Bones[panel[j]].position, p1 = b.Bones[panel[j + 1]].position;
                        for (int s = 1; s <= 4; s++)
                        {
                            Vector3 p = Vector3.Lerp(p0, p1, s / 4f);
                            float dT = 0.98f * thighR - Vector3.Distance(p, Closest(p, ul.position, ll.position));
                            float dS = 0.98f * shinR - Vector3.Distance(p, Closest(p, ll.position, foot.position));
                            float dF = 0.98f * footR - Vector3.Distance(p, Closest(p, foot.position, toes.position));
                            float depth = Mathf.Max(dT, Mathf.Max(dS, dF));
                            if (depth > worst)
                            {
                                worst = depth;
                                char which = depth == dT ? 'T' : depth == dS ? 'S' : 'F';
                                if (where.Length < 400) where.Append($" f{f}j{j}s{s}{which}:{depth:F2}");
                            }
                        }
                    }
                }
                // A tenth of a unit (about 1 cm on a 14-unit Yuna): the knee's crease at a 110 deg bend, where the thigh's
                // and shin's capsules meet, keeps a few hundredths for a frame. HEAD was 1.1 units, the heel through.
                Assert.That(worst, Is.LessThanOrEqualTo(0.1f), $"x{speed}: the leg pokes through the panel by{where}");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>Review B469: the deepest any panel joint or link sample sits inside a leg capsule, and how many panel
        /// joints below the knee are in front of the shin (the side away from the panel's authored side).</summary>
        private static (float Depth, int Front, string Where) PanelAgainstLeg(Body b, int[] panel)
        {
            Transform ul = b.ByName[CanonicalRig.LeftUpperLeg], ll = b.ByName[CanonicalRig.LeftLowerLeg],
                foot = b.ByName[CanonicalRig.LeftFoot], toes = b.ByName[CanonicalRig.LeftToes];
            float thighR = Mathf.Clamp(Vector3.Distance(ul.position, ll.position) * 0.33f, 0.08f, 1.35f);
            float shinR = Mathf.Clamp(Vector3.Distance(ll.position, foot.position) * 0.20f, 0.05f, 0.85f);
            float footR = shinR * ClothChainDriver.FootRadiusOfShin;
            float worst = 0f;
            int front = 0;
            var where = new System.Text.StringBuilder();
            // "Behind" the shin: the shin's own back (the panel is authored behind the legs, +z in the bind pose).
            Vector3 back = ll.rotation * Vector3.forward;
            for (int j = 0; j + 1 < panel.Length; j++)
            {
                Vector3 p0 = b.Bones[panel[j]].position, p1 = b.Bones[panel[j + 1]].position;
                for (int s = 1; s <= 4; s++)
                {
                    Vector3 p = Vector3.Lerp(p0, p1, s / 4f);
                    float dT = 0.98f * thighR - Vector3.Distance(p, Closest(p, ul.position, ll.position));
                    float dS = 0.98f * shinR - Vector3.Distance(p, Closest(p, ll.position, foot.position));
                    float dF = 0.98f * footR - Vector3.Distance(p, Closest(p, foot.position, toes.position));
                    worst = Mathf.Max(worst, Mathf.Max(dT, Mathf.Max(dS, dF)));
                }
                Vector3 c = Closest(p1, ll.position, foot.position);
                float along = Vector3.Dot(p1 - ll.position, (foot.position - ll.position).normalized);
                if (along > 0f && along < Vector3.Distance(ll.position, foot.position)
                    && (p1 - c).magnitude < 3f * shinR && Vector3.Dot(p1 - c, back) < 0f)
                {
                    front++;
                    if (where.Length < 300) where.Append($" j{j + 1}:{(p1 - c).magnitude / shinR:F2}r");
                }
            }
            return (worst, front, where.ToString());
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void APanelNeverStaysInFrontOfTheShinAfterACutMidKick(float speed)
        {
            // Review B469 (side rule): the shin and foot keep the side the link's origin is on. A spawn, room load, F7 or
            // battle start that cuts mid-stride, or a long hitch that moves the leg a whole stride between two steps, can
            // put a panel joint on the wrong (front) side of the shin. Rule: once she stands still, the panel hangs behind
            // her legs again, whatever side a cut or a hitch left it on, at x1 and x4.
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                Transform ul = b.ByName[CanonicalRig.LeftUpperLeg], ll = b.ByName[CanonicalRig.LeftLowerLeg];
                float dt = speed / 60f;
                var report = new System.Text.StringBuilder();
                (float, int, string) worstEnd = (0f, 0, "");
                // Cut at many points of the stride; also a 0.25 s hitch at the same points.
                for (int k = 0; k < 12; k++)
                {
                    foreach (bool hitch in new[] { false, true })
                    {
                        ul.localRotation = Quaternion.identity;
                        ll.localRotation = Quaternion.identity;
                        b.Root.transform.position = Vector3.zero;
                        cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                        float t = 0f, cutAt = 0.35f + k * 0.7f / 12f;
                        bool done = false;
                        while (t < cutAt + 0.7f)
                        {
                            float step = hitch && !done && t >= cutAt ? 0.25f : dt;
                            t += step;
                            float ph = 2f * Mathf.PI * t / 0.7f;
                            ul.localRotation = Quaternion.Euler(32f * Mathf.Sin(ph), 0f, 0f);
                            ll.localRotation = Quaternion.Euler(-(55f + 55f * Mathf.Sin(ph - 1.6f)), 0f, 0f);
                            b.Root.transform.position = new Vector3(0f, 0f, -8f * t);
                            bool cut = !hitch && !done && t >= cutAt;
                            if (step > dt || cut) done = true;
                            cloth.Tick(null, 0, step, 1f, cut, null, b.Root.transform);
                        }
                        // Stop: the legs ease back to standing and she stands for two seconds.
                        Quaternion u0 = ul.localRotation, l0 = ll.localRotation;
                        for (float s = 0f; s < 2f; s += dt)
                        {
                            float a = Mathf.Clamp01(s / 0.3f);
                            ul.localRotation = Quaternion.Slerp(u0, Quaternion.identity, a);
                            ll.localRotation = Quaternion.Slerp(l0, Quaternion.identity, a);
                            cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                        }
                        var end = PanelAgainstLeg(b, panel);
                        if (end.Depth > worstEnd.Item1 || end.Front > worstEnd.Item2) worstEnd = end;
                        if ((end.Depth > 0.1f || end.Front > 0) && report.Length < 600)
                            report.Append($" k{k}{(hitch ? "h" : "c")}: depth {end.Depth:F2} front {end.Front}{end.Where};");
                    }
                }
                Assert.That(report.Length, Is.EqualTo(0), $"x{speed}: after a stop the panel is in or in front of the leg:{report}");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>Review B469: a short drape at the collar, well above the legs.</summary>
        private static Body CollarBody(out int[] collar)
        {
            var ids = new List<string>();
            var b = Build(body =>
            {
                Transform p = Node(body, "collar0", body.ByName[CanonicalRig.Chest], new Vector3(0.5f, 0.5f, -1.2f));
                ids.Add("collar0");
                for (int k = 1; k <= 2; k++)
                {
                    p = Node(body, "collar" + k, p, new Vector3(0f, -0.5f, -0.1f));
                    ids.Add("collar" + k);
                }
            });
            collar = new int[ids.Count];
            for (int i = 0; i < ids.Count; i++) collar[i] = b.Index(ids[i]);
            return b;
        }

        /// <summary>Lane B514: the mean and largest swing of a panel's links from hanging straight down (degrees).</summary>
        private static (float Mean, float Max) PanelSwing(Body b, int[] panel)
        {
            float sum = 0f, max = 0f;
            for (int j = 0; j + 1 < panel.Length; j++)
            {
                float a = Vector3.Angle(Vector3.down, b.Bones[panel[j + 1]].position - b.Bones[panel[j]].position);
                sum += a;
                max = Mathf.Max(max, a);
            }
            return (sum / (panel.Length - 1), max);
        }

        /// <summary>
        /// Lane B514: runs the dress panel for <paramref name="seconds"/> with both legs striding (a run on the spot)
        /// while the root moves as <paramref name="rootAt"/> says. Returns the panel's mean swing from hanging, averaged
        /// over the frames from <paramref name="from"/> seconds on, and the largest single link swing among them.
        /// </summary>
        private static (float Avg, float Max) RunPanel(float speed, float seconds, float from, System.Func<float, Vector3> rootAt)
        {
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                Transform lul = b.ByName[CanonicalRig.LeftUpperLeg], lll = b.ByName[CanonicalRig.LeftLowerLeg];
                Transform rul = b.ByName[CanonicalRig.RightUpperLeg], rll = b.ByName[CanonicalRig.RightLowerLeg];
                float dt = speed / 60f;
                b.Root.transform.position = rootAt(0f);
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float sum = 0f, max = 0f;
                int n = 0;
                for (float t = dt; t <= seconds; t += dt)
                {
                    float ph = 2f * Mathf.PI * t / 0.7f;
                    lul.localRotation = Quaternion.Euler(32f * Mathf.Sin(ph), 0f, 0f);
                    lll.localRotation = Quaternion.Euler(-(55f + 55f * Mathf.Sin(ph - 1.6f)), 0f, 0f);
                    rul.localRotation = Quaternion.Euler(-32f * Mathf.Sin(ph), 0f, 0f);
                    rll.localRotation = Quaternion.Euler(-(55f + 55f * Mathf.Sin(ph + 1.54f)), 0f, 0f);
                    b.Root.transform.position = rootAt(t);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (t < from) continue;
                    var (mean, linkMax) = PanelSwing(b, panel);
                    sum += mean;
                    max = Mathf.Max(max, linkMax);
                    n++;
                }
                return (sum / Mathf.Max(1, n), max);
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>Lane B514: the same panel striding on the spot, for comparison (the legs alone swing it this much).</summary>
        private static float OnTheSpot(float speed) => RunPanel(speed, 3f, 0.5f, t => Vector3.zero).Avg;

        [TestCase(1f)]
        [TestCase(4f)]
        public void ADressPanelStaysDrapedWhileSheRuns(float speed)
        {
            // Owner report 1625_hiku20 (B514): the wedding dress's back streams out behind her in one long sheet. The
            // cloth's damper braked each link against the air at its whole world speed: at her field run (30 units/s)
            // that was seven times gravity, so the train flew out behind her (mean swing 52-54 deg against 26-28 deg for
            // the same stride on the spot). Rule: a draped chain damps against the body it hangs from; running it swings
            // no more than the same stride on the spot, give or take a trail.
            float spot = OnTheSpot(speed);
            var (avg, max) = RunPanel(speed, 3f, 0.5f, t => new Vector3(0f, 0f, -30f * t));
            TestContext.WriteLine($"x{speed}: running mean swing {avg:F1} deg (on the spot {spot:F1}), largest link {max:F1}");
            Assert.Less(avg, spot + 8f, $"x{speed}: the panel flies out behind her while she runs ({avg:F1} vs {spot:F1} deg)");
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void ADressPanelStaysDrapedRunningIntoAWall(float speed)
        {
            // Owner report 1625_hiku20 (B514): she runs into the cabin's side wall at an angle; the game stops her going
            // in and slides her along it at part of her speed while the run keeps striding. Braked against the air, the
            // sideways slide flung the train out (mean swing 37-44 deg against 26-28 on the spot). Rule: the cloth
            // follows the body's real motion (the slide), so it swings no more than the stride on the spot.
            float spot = OnTheSpot(speed);
            var (avg, max) = RunPanel(speed, 3f, 1.25f, t =>
                t < 1f ? new Vector3(0f, 0f, -30f * t) : new Vector3(20f * (t - 1f), 0f, -30f));
            TestContext.WriteLine($"x{speed}: at the wall mean swing {avg:F1} deg (on the spot {spot:F1}), largest link {max:F1}");
            Assert.Less(avg, spot + 6f, $"x{speed}: the panel swings out while she runs along a wall ({avg:F1} vs {spot:F1} deg)");
        }

        /// <summary>Lane B577: the sharpest fold between two neighbouring links of the panel (degrees).</summary>
        private static float PanelFold(Body b, int[] panel)
        {
            float worst = 0f;
            for (int j = 1; j + 1 < panel.Length; j++)
                worst = Mathf.Max(worst, Vector3.Angle(b.Bones[panel[j]].position - b.Bones[panel[j - 1]].position,
                    b.Bones[panel[j + 1]].position - b.Bones[panel[j]].position));
            return worst;
        }

        /// <summary>Lane B577: the panel running (both legs striding, root along -z at 30 units/s): the 95th
        /// percentile over frames of its sharpest fold, and its mean swing from hanging.</summary>
        internal static (float FoldP95, float Swing) RunPanelFold(float speed, float maxBendDeg)
        {
            float was = ClothChainDriver.DrapeMaxBendDeg;
            ClothChainDriver.DrapeMaxBendDeg = maxBendDeg;
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                Transform lul = b.ByName[CanonicalRig.LeftUpperLeg], lll = b.ByName[CanonicalRig.LeftLowerLeg];
                Transform rul = b.ByName[CanonicalRig.RightUpperLeg], rll = b.ByName[CanonicalRig.RightLowerLeg];
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                var folds = new List<float>();
                float swing = 0f;
                for (float t = dt; t <= 3f; t += dt)
                {
                    float ph = 2f * Mathf.PI * t / 0.7f;
                    lul.localRotation = Quaternion.Euler(32f * Mathf.Sin(ph), 0f, 0f);
                    lll.localRotation = Quaternion.Euler(-(55f + 55f * Mathf.Sin(ph - 1.6f)), 0f, 0f);
                    rul.localRotation = Quaternion.Euler(-32f * Mathf.Sin(ph), 0f, 0f);
                    rll.localRotation = Quaternion.Euler(-(55f + 55f * Mathf.Sin(ph + 1.54f)), 0f, 0f);
                    b.Root.transform.position = new Vector3(0f, 0f, -30f * t);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (t < 0.5f) continue;
                    folds.Add(PanelFold(b, panel));
                    swing += PanelSwing(b, panel).Mean;
                }
                folds.Sort();
                return (folds[Mathf.Clamp(Mathf.RoundToInt(0.95f * (folds.Count - 1)), 0, folds.Count - 1)],
                    swing / Mathf.Max(1, folds.Count));
            }
            finally
            {
                ClothChainDriver.DrapeMaxBendDeg = was;
                Object.DestroyImmediate(b.Root);
            }
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void ADressPanelBendsAsOneSheetWhileSheRuns(float speed)
        {
            // Owner report 1952_bvyt09_2 (build 216): "her dress looks a little bit too flexible near the back when she
            // runs". Each draped link sprang toward hanging on its own, so a leg kicking one link folded the panel at that
            // joint (fold p95 91 deg at x1, 88 at x4). Rule: a running panel's sharpest fold between neighbouring links is
            // at least a quarter smaller than with the links on their own (lane: 61 and 45 deg), and it still hangs (its
            // swing from hanging is no larger, give or take a few degrees).
            // Lane B594: the bend limit is measured on the drapes as B577 had them (the fabric rules' damping folds less
            // on its own); the game's drapes, with both, fold no more than the limit alone.
            (float FoldP95, float Swing) before, after;
            using (ClothChainRulesTests.FabricOff.Begin())
            {
                before = RunPanelFold(speed, 0f);
                after = RunPanelFold(speed, 45f);
            }
            var fabric = RunPanelFold(speed, 45f);
            Assert.That(ClothChainDriver.DrapeMaxBendDeg, Is.EqualTo(45f), "the game runs with the bend limit tested here");
            TestContext.WriteLine($"b577 panel x{speed}: fold p95 {before.FoldP95:F1} -> {after.FoldP95:F1} deg, "
                + $"swing {before.Swing:F1} -> {after.Swing:F1} deg; with fabric fold {fabric.FoldP95:F1}, swing {fabric.Swing:F1}");
            Assert.LessOrEqual(fabric.FoldP95, after.FoldP95 + 2f, $"x{speed}: the fabric drape folds more than the bend limit alone");
            Assert.LessOrEqual(fabric.Swing, after.Swing + 4f, $"x{speed}: the fabric drape swings out further");
            Assert.Less(after.FoldP95, before.FoldP95 * 0.75f, $"x{speed}: the panel still folds at a joint");
            Assert.LessOrEqual(after.Swing, before.Swing + 4f, $"x{speed}: the stiffer panel swings out further");
        }

        /// <summary>
        /// Lane B514: the dress panel standing then running (root along -z at 30 units/s) over a flat walk floor at
        /// <paramref name="floorY"/> when <paramref name="withFloor"/>. Returns the lowest joint seen after the first
        /// frame and the floor contacts counted.
        /// </summary>
        private static (float Lowest, int Contacts) PanelOverFloor(bool withFloor, float floorY, float speed)
        {
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            if (withFloor)
            {
                var tris = new[]
                {
                    new Vector3(-400f, floorY, -400f), new Vector3(400f, floorY, -400f), new Vector3(400f, floorY, 400f),
                    new Vector3(-400f, floorY, -400f), new Vector3(400f, floorY, 400f), new Vector3(-400f, floorY, 400f),
                };
                FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
            }
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                Transform lul = b.ByName[CanonicalRig.LeftUpperLeg], lll = b.ByName[CanonicalRig.LeftLowerLeg];
                Transform rul = b.ByName[CanonicalRig.RightUpperLeg], rll = b.ByName[CanonicalRig.RightLowerLeg];
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float lowest = float.PositiveInfinity;
                int contacts = 0;
                for (float t = dt; t <= 4f; t += dt)
                {
                    // two seconds standing, then two running
                    float run = Mathf.Max(0f, t - 2f);
                    float ph = 2f * Mathf.PI * run / 0.7f;
                    float a = run > 0f ? 1f : 0f;
                    lul.localRotation = Quaternion.Euler(a * 32f * Mathf.Sin(ph), 0f, 0f);
                    lll.localRotation = Quaternion.Euler(-a * (55f + 55f * Mathf.Sin(ph - 1.6f)), 0f, 0f);
                    rul.localRotation = Quaternion.Euler(-a * 32f * Mathf.Sin(ph), 0f, 0f);
                    rll.localRotation = Quaternion.Euler(-a * (55f + 55f * Mathf.Sin(ph + 1.54f)), 0f, 0f);
                    b.Root.transform.position = new Vector3(0f, 0f, -30f * run);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    contacts += cloth.LastFloorContacts;
                    foreach (int j in panel) lowest = Mathf.Min(lowest, b.Bones[j].position.y);
                }
                return (lowest, contacts);
            }
            finally
            {
                Object.DestroyImmediate(b.Root);
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            }
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void ADressHemRestsOnTheWalkFloorAndTrails(float speed)
        {
            // Owner report 1617_hiku02 (B514): in a painted 2D room the wedding dress hung below the floor (the room's
            // floor is only its walk mesh, which cloth never met). Rule: a draped chain's joints stay on or above the
            // walk floor under the character, standing and running; the hem lies on it (it trails) rather than
            // stopping short. The same panel without the floor goes below it (this body's hem hangs to about y 0.9).
            const float floorY = 1.4f;
            var (bare, _) = PanelOverFloor(false, floorY, speed);
            Assert.Less(bare, floorY - .2f, "the panel's hem must reach below this floor for the test to mean anything");
            var (lowest, contacts) = PanelOverFloor(true, floorY, speed);
            TestContext.WriteLine($"x{speed}: lowest joint {lowest:F3} over a floor at {floorY} (without it {bare:F3}), {contacts} contacts");
            Assert.GreaterOrEqual(lowest, floorY - .02f, $"x{speed}: the hem went through the walk floor");
            Assert.Greater(contacts, 0, $"x{speed}: the hem never touched the floor (it stopped short)");
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void AHemRestsOnTheFloorUnderItNotThePlaneUnderTheFeet(float speed)
        {
            // Owner report maca01 (B577): the train's outer edge, several units behind Yuna, was held only to the plane
            // of the floor under her feet; the walk mesh there was higher, so the edge sank under it and the under-floor
            // pass cut it away one frame and not the next. Rule: each draped joint rests on the walk floor under that
            // joint. Here the floor is at 0 under the feet and steps up to 1.4 from z 1.0 back, under the whole hem.
            const float stepY = 1.4f, stepZ = 1.0f;
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var tris = new[]
            {
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, -400f), new Vector3(400f, 0f, stepZ),
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, stepZ), new Vector3(-400f, 0f, stepZ),
                new Vector3(-400f, stepY, stepZ), new Vector3(400f, stepY, stepZ), new Vector3(400f, stepY, 400f),
                new Vector3(-400f, stepY, stepZ), new Vector3(400f, stepY, 400f), new Vector3(-400f, stepY, 400f),
            };
            FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float lowest = float.PositiveInfinity;
                int over = 0;
                for (float t = dt; t <= 3f; t += dt)
                {
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (t < 1f) continue;
                    foreach (int j in panel)
                    {
                        Vector3 p = b.Bones[j].position;
                        if (p.z <= stepZ + .05f) continue;
                        over++;
                        lowest = Mathf.Min(lowest, p.y);
                    }
                }
                TestContext.WriteLine($"x{speed}: lowest joint over the step {lowest:F3} (step at {stepY}), {over} samples");
                Assert.Greater(over, 0, "no panel joint over the raised floor: the test means nothing");
                Assert.Less(b.Bones[panel[panel.Length - 1]].position.y, stepY + 1f, "the hem must reach down near the step");
                Assert.GreaterOrEqual(lowest, stepY - .02f, $"x{speed}: the hem sank through the raised floor behind her");
            }
            finally
            {
                Object.DestroyImmediate(b.Root);
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            }
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void AHemOverAGapInTheWalkMeshKeepsTheRootFloor(float speed)
        {
            // Lead condition (B577 per-link floor): a link with no walk triangle under it (the mesh's edge, a gap) rests on
            // the plane under the root, as before, and never falls away. The floor here is at 0 only for z < 1.0; the
            // hem behind her hangs over nothing.
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var tris = new[]
            {
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, -400f), new Vector3(400f, 0f, 1f),
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, 1f), new Vector3(-400f, 0f, 1f),
            };
            FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float lowest = float.PositiveInfinity;
                int over = 0;
                for (float t = dt; t <= 3f; t += dt)
                {
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    foreach (int j in panel)
                    {
                        Vector3 p = b.Bones[j].position;
                        Assert.IsTrue(float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z), "a joint went non-finite");
                        if (t < 1f || p.z <= 1.05f) continue;
                        over++;
                        lowest = Mathf.Min(lowest, p.y);
                    }
                }
                TestContext.WriteLine($"x{speed}: lowest joint over the gap {lowest:F3}, {over} samples");
                Assert.Greater(over, 0, "no panel joint over the gap: the test means nothing");
                Assert.GreaterOrEqual(lowest, -.02f, $"x{speed}: a joint over the gap fell through the root's floor");
            }
            finally
            {
                Object.DestroyImmediate(b.Root);
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            }
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void AHemRestsOnTheDrawnFloorAboveTheWalkMesh(float speed)
        {
            // Owner report hiku19 (B585, Airship bridge): the wedding train "is flickering a lot and clips into the ground
            // a lot". Cloth rested on the room's walk mesh, which in a 3D room lies under the drawn floor plating; the
            // train lay under the plating and showed only over its lower channels. Rule: a draped joint rests on the
            // highest floor under it, the drawn floor's or the walk mesh's. Here the walk mesh is at 0 everywhere and a
            // plate is drawn at 1.4 from z 1.0 back, under the whole hem.
            var (without, _) = PanelOverDrawnPlate(speed, useDrawn: false);
            var (with, over) = PanelOverDrawnPlate(speed, useDrawn: true);
            TestContext.WriteLine($"x{speed}: lowest joint over the plate {without:F3} -> {with:F3} (plate at {PlateY}), {over} samples");
            Assert.Greater(over, 0, "no panel joint over the plate: the test means nothing");
            Assert.Less(without, PlateY - .2f, "on the walk mesh alone the hem sinks under the drawn plate (the fault)");
            Assert.GreaterOrEqual(with, PlateY - .02f, $"x{speed}: the hem went under the drawn floor");
        }

        private const float PlateY = 1.4f;

        /// <summary>Lane B585: the dress panel standing over a walk mesh at 0 with a drawn plate at <see cref="PlateY"/>
        /// from z 1.0 back. Returns the lowest panel joint over the plate after the first second.</summary>
        private static (float Lowest, int Over) PanelOverDrawnPlate(float speed, bool useDrawn)
        {
            var walkOwner = new object();
            var drawnOwner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            FFXU.Runtime.Rooms3D.WalkFloor.UseDrawn = useDrawn;
            var walk = new[]
            {
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, -400f), new Vector3(400f, 0f, 400f),
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, 400f), new Vector3(-400f, 0f, 400f),
            };
            var plate = new[]
            {
                new Vector3(-400f, PlateY, 1f), new Vector3(400f, PlateY, 1f), new Vector3(400f, PlateY, 400f),
                new Vector3(-400f, PlateY, 1f), new Vector3(400f, PlateY, 400f), new Vector3(-400f, PlateY, 400f),
            };
            FFXU.Runtime.Rooms3D.WalkFloor.SetBase(walkOwner, walk, walk.Length);
            FFXU.Runtime.Rooms3D.WalkFloor.SetDrawn(drawnOwner, FFXU.Runtime.Rooms3D.FloorTris.Of(plate));
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float lowest = float.PositiveInfinity;
                int over = 0;
                for (float t = dt; t <= 3f; t += dt)
                {
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (t < 1f) continue;
                    foreach (int j in panel)
                    {
                        Vector3 p = b.Bones[j].position;
                        if (p.z <= 1.05f) continue;
                        over++;
                        lowest = Mathf.Min(lowest, p.y);
                    }
                }
                return (lowest, over);
            }
            finally
            {
                Object.DestroyImmediate(b.Root);
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            }
        }

        [Test]
        public void AHemIsOnTheFloorEveryFrameItIsDrawn()
        {
            // Owner report hiku19 (B585): "flickering a lot". The floor held only the cloth's Verlet substep: a cut (a
            // camera cut, a room change) snapped the chain to hanging straight down, and a paused frame (dt 0) whose body
            // moved kept the links' directions, both with no floor, so the hem was drawn under it on those frames and on
            // it on the next. Rule: after every tick, whatever path stepped it, every draped joint is on or above the
            // floor. Here: a cut, a second of standing, a paused frame with the hips dropped (a crouch), a second, a cut.
            var (before, _, _) = WorstUnderFloor(floorEveryPath: false);
            // Lane B585 (jump trace): the floor pass also refused a link whose joint was under half a clearance over the
            // tip's floor (a joint lying on the ground beside the raised floor its tip went onto): the rule as it was
            float oldGuard;
            try
            {
                ClothChainDriver.ParentGuardOld = true;
                (oldGuard, _, _) = WorstUnderFloor(floorEveryPath: true);
            }
            finally { ClothChainDriver.ParentGuardOld = false; }
            var (after, frames, where) = WorstUnderFloor(floorEveryPath: true);
            TestContext.WriteLine($"deepest joint under the floor over {frames} drawn frames: {before:F3} -> old parent guard {oldGuard:F3} -> {after:F3}{where}");
            Assert.Greater(before, .2f, "the cut and the paused frame leave the hem under the floor today (the fault)");
            Assert.LessOrEqual(after, .02f, $"a drawn frame shows a joint under the floor:{where}");
        }

        /// <summary>Lane B585: the deepest a panel joint goes under a floor at <see cref="PlateY"/> right after any tick
        /// (cuts and a paused frame included).</summary>
        private static (float Deepest, int Frames, string Where) WorstUnderFloor(bool floorEveryPath)
        {
            var owner = new object();
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var tris = new[]
            {
                // the ground the root stands on (the cloth's floor is found from the root), and a floor at PlateY under
                // the panel, a step the root is not on
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, -400f), new Vector3(400f, 0f, 400f),
                new Vector3(-400f, 0f, -400f), new Vector3(400f, 0f, 400f), new Vector3(-400f, 0f, 400f),
                new Vector3(-400f, PlateY, 1f), new Vector3(400f, PlateY, 1f), new Vector3(400f, PlateY, 400f),
                new Vector3(-400f, PlateY, 1f), new Vector3(400f, PlateY, 400f), new Vector3(-400f, PlateY, 400f),
            };
            FFXU.Runtime.Rooms3D.WalkFloor.Set(owner, tris, tris.Length);
            bool was = ClothChainDriver.FloorEveryPath;
            var b = PanelBody(out var panel);
            try
            {
                ClothChainDriver.FloorEveryPath = floorEveryPath;
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                var hips = b.ByName[CanonicalRig.Hips];
                const float dt = 1f / 60f;
                float deepest = float.NegativeInfinity;
                int frames = 0;
                string where = "";
                void Tick(float step, bool cut)
                {
                    cloth.Tick(null, 0, step, 1f, cut, null, b.Root.transform);
                    frames++;
                    for (int k = 0; k < panel.Length; k++)
                    {
                        // the floor under the joint, as the rule takes it: the raised floor from z 1 on when the joint it
                        // hangs from is not under its top, else the ground. A link hanging from below the step's top
                        // reaches its riser, not its top: keeping a tip out of a riser is a wall's work, not the floor's.
                        Vector3 at = b.Bones[panel[k]].position;
                        float above = (k == 0 ? hips.position : b.Bones[panel[k - 1]].position).y;
                        float under = (at.z >= 1f && above >= PlateY ? PlateY : 0f) - at.y;
                        if (under <= deepest) continue;
                        deepest = under;
                        var chain = new System.Text.StringBuilder();
                        foreach (int j in panel) chain.Append($" ({b.Bones[j].position.y:F2},{b.Bones[j].position.z:F2})");
                        where = $" (frame {frames}{(cut ? " cut" : step <= 0f ? " paused" : "")}, joint {k}, chain y,z:{chain})";
                    }
                }
                Tick(dt, cut: true);
                for (int f = 0; f < 60; f++) Tick(dt, cut: false);
                hips.localPosition += Vector3.down * 1.5f;
                Tick(0f, cut: false);
                for (int f = 0; f < 60; f++) Tick(dt, cut: false);
                Tick(dt, cut: true);
                return (deepest, frames, where);
            }
            finally
            {
                ClothChainDriver.FloorEveryPath = was;
                Object.DestroyImmediate(b.Root);
                FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            }
        }

        [Test]
        public void ADrapeFarAboveTheLegsRunsNoLegTests()
        {
            // Review B469 (cost): the lane ran the thigh, shin and foot tests (two capsules, two segment tests and the
            // thigh-frame side per leg) for every colliding link, every 1/120 s substep and every pass, however far from
            // the legs it was: probe/pose/cloth went 0.55 -> 0.91 ms in battle with wedding Yuna and FFX-2 Rikku. Rule:
            // a link that cannot reach a leg part costs no test of that part.
            var b = CollarBody(out var collar);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.0", collar) })!;
                Transform ul = b.ByName[CanonicalRig.LeftUpperLeg];
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                cloth.LegPartTests = 0;
                for (int f = 1; f <= 60; f++)
                {
                    ul.localRotation = Quaternion.Euler(32f * Mathf.Sin(f * dt * 9f), 0f, 0f);
                    b.Root.transform.position = new Vector3(0f, 0f, -8f * f * dt);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                }
                Assert.That(cloth.LegPartTests, Is.EqualTo(0), "leg parts tested for a collar drape");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        private static List<Vector3> RunPanelKick(bool broadPhase, float speed)
        {
            bool was = ClothChainDriver.LegBroadPhase;
            ClothChainDriver.LegBroadPhase = broadPhase;
            var b = PanelBody(out var panel);
            var trace = new List<Vector3>();
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                Transform ul = b.ByName[CanonicalRig.LeftUpperLeg], ll = b.ByName[CanonicalRig.LeftLowerLeg];
                float dt = speed / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                for (int f = 1; f <= 150; f++)
                {
                    float t = f * dt, ph = 2f * Mathf.PI * t / 0.7f;
                    ul.localRotation = Quaternion.Euler(32f * Mathf.Sin(ph), 0f, 0f);
                    ll.localRotation = Quaternion.Euler(-(55f + 55f * Mathf.Sin(ph - 1.6f)), 0f, 0f);
                    b.Root.transform.position = new Vector3(0f, 0f, -8f * t);
                    // A cut and a hitch partway, as a room load or a slow frame would.
                    cloth.Tick(null, 0, f == 70 ? 0.25f : dt, 1f, cut: f == 40, null, b.Root.transform);
                    foreach (int j in panel) trace.Add(b.Bones[j].position);
                }
                return trace;
            }
            finally
            {
                ClothChainDriver.LegBroadPhase = was;
                Object.DestroyImmediate(b.Root);
            }
        }

        [TestCase(1f)]
        [TestCase(4f)]
        public void TheLegBroadPhaseChangesNoJoint(float speed)
        {
            // Review B469 (cost): skipping a leg part the link cannot reach must leave every joint exactly where the full
            // tests put it, through a running kick, a cut and a hitch.
            var full = RunPanelKick(false, speed);
            var fast = RunPanelKick(true, speed);
            Assert.That(fast.Count, Is.EqualTo(full.Count));
            for (int i = 0; i < full.Count; i++)
                if (full[i] != fast[i])
                    Assert.Fail($"x{speed}: sample {i} differs: {full[i].ToString("F5")} vs {fast[i].ToString("F5")}");
        }

        [Test]
        public void TheWeddingOutfitHasYunasHairProfile()
        {
            // Owner report 1811_bvyt09_a (B469): "add hair physics to the wedding-model hair". The hair path keys on
            // the shown model id, and the wedding models (c043, c121; pool key c002>c121) had no profile.
            foreach (var id in new[] { "c121", "c043", "c002>c121", "c002>c043", "c102>c121" })
                Assert.That(FFXU.Runtime.Looks.Hair.PartyHairProfile.ForModel(id), Is.SameAs(FFXU.Runtime.Looks.Hair.PartyHairProfile.Yuna), id);
            Assert.That(FFXU.Runtime.Looks.Hair.PartyHairProfile.ForModel("c122"), Is.Null);
            Assert.That(FFXU.Runtime.Looks.Hair.PartyHairProfile.ForModel("c021"), Is.Null);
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

        /// <summary>Lane B589: a strip of cloth off the chest whose bones the game's match maps (HD Rikku's strips take
        /// c007's strip elements), on a body falling onto its back and lying still. <paramref name="cloth"/> false: no
        /// driver steps it (before B589), so it rides the chest rigidly. Returns the frames of the fall on which the strip
        /// moved against the chest, how far its tip dropped below where a rigid strip's tip lies, and its fastest joint
        /// once the body lay still.</summary>
        private static (int movedFrames, int fallFrames, float drop, float stillSpeed, bool finite, int chains) RagdollStrip(bool cloth)
        {
            bool was = ClothChainDriver.RagdollAware;
            ClothChainDriver.RagdollAware = true;
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var strip = new[] { "pivot", "s0", "s1", "s2", "s3" };
            Body b = Build(body =>
            {
                var p = Node(body, "pivot", body.ByName[CanonicalRig.Chest], new Vector3(-1.2f, 0.3f, 0.3f));
                p = Node(body, "s0", p, Vector3.zero);
                p = Node(body, "s1", p, new Vector3(-1.5f, 0f, 0f));
                p = Node(body, "s2", p, new Vector3(-3f, 0f, 0f));
                Node(body, "s3", p, new Vector3(-3f, 0f, 0f));
            });
            try
            {
                // the HD match maps the strip: every strip bone has a game element; the rig names only the body bones
                foreach (var name in strip) b.Rig.Bones[b.Index(name)].Slot = 0;
                foreach (var kv in b.View.Map) b.Rig.ByName[kv.Key] = b.Bones.IndexOf(kv.Value);
                var skin = new bool[b.Bones.Count];
                skin[b.Index("s1")] = skin[b.Index("s2")] = true;
                Assert.That(ClothChainDriver.UnmappedClothSpecs(b.Driver, b.Rig, skin, new HashSet<int>()), Is.Empty,
                    "standing, a mapped strip is the game's to pose");
                var specs = ClothChainDriver.UnmappedClothSpecs(b.Driver, b.Rig, skin, new HashSet<int>(), ragdoll: true);
                ClothChainDriver? driver = cloth ? ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs) : null;
                if (driver != null) driver.Ragdolled = true;
                Transform hips = b.ByName[CanonicalRig.Hips], chest = b.ByName[CanonicalRig.Chest];
                Transform tip = b.ByName["s3"];
                const float dt = 1f / 60f;
                driver?.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                int moved = 0, fallFrames = 0;
                float stillSpeed = 0f;
                bool finite = true;
                var lastRel = chest.InverseTransformPoint(tip.position);
                var last = new Vector3[strip.Length];
                for (int f = 1; f <= 300; f++)
                {
                    float t = f * dt;
                    float fall = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 0.75f, t));
                    hips.localRotation = Quaternion.Euler(90f * fall, 0f, 0f);
                    hips.localPosition = new Vector3(0f, Mathf.Lerp(9f, 1.4f, fall), 0f);
                    driver?.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    var rel = chest.InverseTransformPoint(tip.position);
                    if (t > 0.4f && t <= 0.75f)
                    {
                        fallFrames++;
                        if ((rel - lastRel).magnitude > 1e-3f) moved++;
                    }
                    lastRel = rel;
                    for (int j = 0; j < strip.Length; j++)
                    {
                        Vector3 p = b.ByName[strip[j]].position;
                        if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z)) finite = false;
                        // B589: rest is judged once the chain had time to sleep. Lying flat on the floor, its last
                        // link hangs from a joint at the clearance and OnFloor gives it no floor (the od <= clear rule),
                        // so the tip ticks against the floor until about 2.7 s; B585 (wedding-train-floor) fixes that rule.
                        if (t > 3.5f) stillSpeed = Mathf.Max(stillSpeed, (p - last[j]).magnitude / dt);
                        last[j] = p;
                    }
                }
                // where a strip riding the chest rigidly puts its tip, lying on the back
                var rigidTip = chest.TransformPoint(chest.InverseTransformPoint(b.ByName["pivot"].position)
                    + new Vector3(-7.5f, 0f, 0f));
                float drop = rigidTip.y - tip.position.y;
                TestContext.WriteLine($"{(cloth ? "after" : "before")}: chains {specs.Count}, moved {moved}/{fallFrames} fall frames, "
                    + $"tip {tip.position} drop {drop:F2}, still speed {stillSpeed:F3}/s");
                return (moved, fallFrames, drop, stillSpeed, finite, driver?.ChainCount ?? 0);
            }
            finally
            {
                ClothChainDriver.RagdollAware = was;
                Object.DestroyImmediate(b.Root);
            }
        }

        [Test]
        public void AMappedStripOnARagdollKeepsSteppingUntilItRests()
        {
            // Owner report nagi00_a (B589): HD Rikku KO'd, her blue strips "frozen" sticking out in the pose she fell in.
            // The HD match maps the strips to c007's strip elements, so no chain drove them; standing the game poses
            // them, but a ragdoll's Direct override writes only its bodies and the strips rode the chest rigidly. Rule:
            // a ragdolled HD body's cloth runs step as cloth, mapped or not, every frame of the fall until they rest.
            var before = RagdollStrip(cloth: false);
            var after = RagdollStrip(cloth: true);
            Assert.That(before.movedFrames, Is.EqualTo(0), "the measure sees a rigid strip as frozen");
            Assert.That(after.chains, Is.EqualTo(1), "the strip is a cloth chain on the ragdoll");
            Assert.That(after.finite, Is.True, "no joint is NaN or infinite");
            Assert.That(after.movedFrames, Is.GreaterThanOrEqualTo(after.fallFrames - 1),
                "the strip moves against the chest on every frame of the fall (stepping, not frozen)");
            Assert.That(after.drop, Is.GreaterThan(0.5f), "the strip hangs towards the ground, not out in the fall pose");
            Assert.That(after.stillSpeed, Is.LessThanOrEqualTo(0.5f), "the strip comes to rest on the still body");
        }

        /// <summary>Lane B589: FFX-2 Rikku's scarf tails (<see cref="ScarfTailBody"/>, a rig-map <c>Hair.0</c> on her own
        /// motions) on a body falling onto its front and lying still. <paramref name="ragdollDriver"/> false: the
        /// standing driver's spec (a hair spring to the authored shape, before B589); true: the ragdoll driver
        /// (<see cref="ClothChainDriver.CreateForRagdoll"/> with the map). Returns how far the tip rises above the tie
        /// once lying, the fall frames it moved against the head, its fastest joint once still, and how far the first
        /// step moved the tip from the pose (a pop).</summary>
        private static (float rise, int moved, int fallFrames, float stillSpeed, float firstStep, bool finite, bool spring)
            RagdollScarf(bool ragdollDriver)
        {
            bool was = ClothChainDriver.RagdollAware;
            ClothChainDriver.RagdollAware = true;
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var (b, map, links) = ScarfTailBody();
            try
            {
                ClothChainDriver driver;
                if (ragdollDriver)
                    driver = ClothChainDriver.CreateForRagdoll(b.Driver, b.Rig, System.Array.Empty<ClassicLibrary.Part>(), b.View, map)!;
                else
                    driver = ClothChainDriver.Create(b.Driver, b.Rig, b.View,
                        ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: true))!;
                Assert.That(driver, Is.Not.Null);
                driver.Ragdolled = true;
                bool spring = ragdollDriver
                    ? ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false)[0].HairSpring
                    : true;
                Transform hips = b.ByName[CanonicalRig.Hips], head = b.ByName[CanonicalRig.Head];
                Transform tie = b.ByName[links[0]], tip = b.ByName[links[links.Length - 1]];
                const float dt = 1f / 60f;
                Vector3 posed = tip.position;
                // the driver is made on the body's first ragdolled frame (not a cut): it starts from the pose
                driver.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                float firstStep = (tip.position - posed).magnitude;
                int moved = 0, fallFrames = 0;
                float stillSpeed = 0f;
                bool finite = true;
                var lastRel = head.InverseTransformPoint(tip.position);
                var last = new Vector3[links.Length];
                for (int f = 1; f <= 300; f++)
                {
                    float t = f * dt;
                    float fall = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 0.75f, t));
                    hips.localRotation = Quaternion.Euler(-90f * fall, 0f, 0f);
                    hips.localPosition = new Vector3(0f, Mathf.Lerp(9f, 1.4f, fall), 0f);
                    driver.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    var rel = head.InverseTransformPoint(tip.position);
                    if (t > 0.4f && t <= 0.75f)
                    {
                        fallFrames++;
                        if ((rel - lastRel).magnitude > 1e-3f) moved++;
                    }
                    lastRel = rel;
                    for (int j = 0; j < links.Length; j++)
                    {
                        Vector3 p = b.ByName[links[j]].position;
                        if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z)) finite = false;
                        if (t > 3.5f) stillSpeed = Mathf.Max(stillSpeed, (p - last[j]).magnitude / dt);
                        last[j] = p;
                    }
                }
                float rise = tip.position.y - tie.position.y;
                TestContext.WriteLine($"{(ragdollDriver ? "ragdoll driver" : "standing spec")}: rise {rise:F2}, moved "
                    + $"{moved}/{fallFrames}, still {stillSpeed:F3}/s, first step {firstStep:F4}");
                return (rise, moved, fallFrames, stillSpeed, firstStep, finite, spring);
            }
            finally
            {
                ClothChainDriver.RagdollAware = was;
                Object.DestroyImmediate(b.Root);
            }
        }

        [Test]
        public void AnOutfitsHairOnARagdollHangsAndSettles()
        {
            // Lane B589 (FFX-2 Rikku KO'd face down, x2_c202 on c007): her scarf tails are rig-map hair on her own motions,
            // a spring to the authored shape (60 deg out behind the head). Lying, nothing poses them, so they stood up
            // stiff in a V. Rule for every outfit on the canonical rig: a ragdoll's rig-map hair and cloth hang as on
            // another member's motions, from the pose the body fell in, until they rest.
            var before = RagdollScarf(ragdollDriver: false);
            var after = RagdollScarf(ragdollDriver: true);
            Assert.Greater(before.rise, 2f, "the measure sees the standing spring hold the tails up (before B589)");
            Assert.That(after.spring, Is.False, "lying, the tails are draped cloth, not a spring to the authored shape");
            Assert.That(after.finite, Is.True, "no joint is NaN or infinite");
            Assert.Less(after.firstStep, 0.05f, "the ragdoll driver starts from the pose (no pop on its first frame)");
            Assert.That(after.moved, Is.GreaterThanOrEqualTo(after.fallFrames - 1),
                "the tails move against the head on every frame of the fall");
            Assert.Less(after.rise, 0.35f * before.rise, "the tails fall over the back, not standing up");
            Assert.That(after.stillSpeed, Is.LessThanOrEqualTo(0.5f), "the tails come to rest on the still body");
        }

        [Test]
        public void APoseOfAMenuFigureAllocatesNothing()
        {
            // Review B511: the chooser, the reserve portraits and the loading pool pose their figures several times a
            // second, and a pose steps the figure's chains. Neither may allocate.
            var (b, map) = WeddingBody();
            try
            {
                var figure = FFXU.Runtime.UI.MenuFigure.OnRig("c002", "c121", new ClassicLibrary.Instance(b.Root), b.Driver,
                    null, b.Rig, map, System.Array.Empty<Transform[]>(), null)!;
                Assert.That(figure.Chains, Is.Not.Null, "the figure has chains, so its pose steps some");
                float t = 0f;
                const float dt = 1f / 60f;
                FFXU.Tests.Allocations.None("a pose of a menu figure", () => { figure.AfterPose(t); t += dt; });
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>What a fall onto the back does to the chest scarf (B577): the worst joint inside the torso, the
        /// fastest a joint moved once the body lay still, and the worst joint below the ground.</summary>
        private static (float inside, float stillSpeed, float below, bool finite) FallOnTheBack(bool aware)
        {
            bool was = ClothChainDriver.RagdollAware;
            ClothChainDriver.RagdollAware = aware;
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var b = ScarfBody(out var scarf);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.0", scarf) })!;
                cloth.Ragdolled = true;
                Transform hips = b.ByName[CanonicalRig.Hips], chest = b.ByName[CanonicalRig.Chest];
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float inside = 0f, stillSpeed = 0f, below = 0f;
                bool finite = true;
                var jointStill = new float[scarf.Length];
                var last = new Vector3[scarf.Length];
                for (int f = 1; f <= 300; f++)
                {
                    float t = f * dt;
                    // stands 0.4 s, falls onto its back in 0.35 s (the root stays on the ground, as a ragdoll's does),
                    // then lies still
                    float fall = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.4f, 0.75f, t));
                    hips.localRotation = Quaternion.Euler(90f * fall, 0f, 0f);
                    hips.localPosition = new Vector3(0f, Mathf.Lerp(9f, 1.4f, fall), 0f);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    float torsoR = Vector3.Distance(hips.position, chest.position) * 0.32f;
                    for (int j = 1; j < scarf.Length; j++)
                    {
                        Vector3 p = b.Bones[scarf[j]].position;
                        if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z)) finite = false;
                        inside = Mathf.Max(inside, 0.98f * torsoR - Vector3.Distance(p, Closest(p, hips.position, chest.position)));
                        below = Mathf.Max(below, -p.y);
                        if (t > 1.6f) jointStill[j] = Mathf.Max(jointStill[j], (p - last[j]).magnitude / dt);
                        if (t > 1.6f) stillSpeed = Mathf.Max(stillSpeed, jointStill[j]);
                        last[j] = p;
                    }
                }
                var sb = new System.Text.StringBuilder(aware ? "aware" : "unaware");
                for (int j = 1; j < scarf.Length; j++)
                    sb.Append($" j{j} {jointStill[j]:F2}/s at {b.Bones[scarf[j]].position}");
                sb.Append($" floor contacts {cloth.LastFloorContacts}");
                TestContext.WriteLine(sb.ToString());
                return (inside, stillSpeed, below, finite);
            }
            finally
            {
                ClothChainDriver.RagdollAware = was;
                Object.DestroyImmediate(b.Root);
            }
        }

        [Test]
        public void ARagdollsScarfLiesOnItsBodyAndSettles()
        {
            // Owner report nagi00_a (B577): Rikku KO'd, her scarf "explodes": it flicks about on the lying body and never
            // settles. The drape aimed straight down, into a body lying on its back, so the spring and the body's capsules
            // fought every frame, and nothing was under it (a battle publishes no walk floor). Rule: a ragdoll's cloth
            // hangs relative to its body, rests on the ground the body lies on, and settles once the body is still.
            var before = FallOnTheBack(aware: false);
            var after = FallOnTheBack(aware: true);
            TestContext.WriteLine($"before: inside {before.inside:F2}, still speed {before.stillSpeed:F2}/s, below {before.below:F2}");
            TestContext.WriteLine($"after: inside {after.inside:F2}, still speed {after.stillSpeed:F2}/s, below {after.below:F2}");
            Assert.That(after.finite, Is.True, "no joint is NaN or infinite");
            Assert.That(after.inside, Is.LessThanOrEqualTo(0.1f), "no scarf joint inside the torso");
            Assert.That(after.below, Is.LessThanOrEqualTo(0.05f), "no scarf joint under the ground the body lies on");
            // a second after the body stops, the scarf is still (a few hundredths of a unit a second: under 1 mm/s)
            Assert.That(after.stillSpeed, Is.LessThanOrEqualTo(0.5f), "the scarf settles on the still body");
        }

        [Test]
        public void ARagdollsClothIsSpeedCapped()
        {
            // B577: a tumbling ragdoll's joints snap round; its cloth follows damped and never faster than the cap
            // against the joint it hangs from (a flick across the screen in one frame read as an explosion).
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var b = ScarfBody(out var scarf);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.0", scarf) })!;
                cloth.Ragdolled = true;
                Transform hips = b.ByName[CanonicalRig.Hips];
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                float worst = 0f;
                var lastRel = new Vector3[scarf.Length];
                for (int f = 1; f <= 180; f++)
                {
                    // the body is thrown: it tumbles at up to 12 degrees a frame (720/s), and every half second it
                    // stops dead and turns back, as a ragdoll hitting the ground does
                    float tt = f * dt, swing = Mathf.PingPong(tt * 2f, 1f);
                    hips.localRotation = Quaternion.Euler(-150f * swing, 0f, 100f * Mathf.PingPong(tt * 1.5f, 1f));
                    hips.localPosition = new Vector3(0f, 9f, 0f);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    for (int j = 1; j < scarf.Length; j++)
                    {
                        Vector3 rel = b.Bones[scarf[j]].position - b.Bones[scarf[j - 1]].position;
                        if (f > 1)
                        {
                            // the link's tip against its origin: the cap holds every substep, so a frame moves it at most
                            // the cap times the frame (plus what the cone and the body take off at once)
                            float speed = (rel - lastRel[j]).magnitude / dt;
                            worst = Mathf.Max(worst, speed);
                        }
                        lastRel[j] = rel;
                    }
                }
                TestContext.WriteLine($"fastest link against its origin: {worst:F1}/s (cap {ClothChainDriver.RagdollMaxLinkSpeed})");
                // ×1.25 leaves room for what the cone and the body take off; the old rule (no cap) gives 55/s here,
                // the capped rule 36/s, so ×2.5 (100/s) passed without the cap
                Assert.That(worst, Is.LessThanOrEqualTo(ClothChainDriver.RagdollMaxLinkSpeed * 1.25f));
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void ARagdollWeddingTrainStaysOnTheArenaFloor()
        {
            // Owner report 1910_nagi00_a: battle KO publishes no walk triangles. The root sits at the arena floor
            // (RagdollDirector: hips.x, body.Floor, hips.z), not at hip height. Projecting a long train onto that
            // plane at link length threw the hem up toward the hips and out along the floor.
            bool was = ClothChainDriver.RagdollAware;
            ClothChainDriver.RagdollAware = true;
            FFXU.Runtime.Rooms3D.WalkFloor.ResetForTest();
            var b = PanelBody(out var panel);
            try
            {
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, new[] { Drape("Cloth.3", panel) })!;
                cloth.Ragdolled = true;
                Transform hips = b.ByName[CanonicalRig.Hips];
                // Waist several links above the arena floor; the root stays at that floor. The hanging train
                // starts through the floor. Projecting it onto the root plane at link length throws the hem up.
                hips.localPosition = new Vector3(0f, 4f, 0f);
                b.Root.transform.position = Vector3.zero;
                const float dt = 1f / 60f;
                cloth.Tick(null, 0, dt, 1f, cut: true, null, b.Root.transform);
                Transform tip = b.Bones[panel[panel.Length - 1]];
                float worstY = float.NegativeInfinity, lowest = float.PositiveInfinity, reach = 0f;
                bool finite = true;
                for (int f = 1; f <= 240; f++)
                {
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, b.Root.transform);
                    if (f < 180) continue;
                    Vector3 p = tip.position;
                    if (!float.IsFinite(p.x) || !float.IsFinite(p.y) || !float.IsFinite(p.z)) finite = false;
                    worstY = Mathf.Max(worstY, p.y);
                    lowest = Mathf.Min(lowest, p.y);
                    reach = Mathf.Max(reach, Vector3.Distance(p, hips.position));
                    for (int j = 1; j < panel.Length; j++)
                    {
                        Vector3 q = b.Bones[panel[j]].position;
                        if (!float.IsFinite(q.x) || !float.IsFinite(q.y) || !float.IsFinite(q.z)) finite = false;
                        lowest = Mathf.Min(lowest, q.y);
                    }
                }
                TestContext.WriteLine($"train tip y {tip.position.y:F2} (worst {worstY:F2}), lowest {lowest:F2}, reach {reach:F2}");
                Assert.That(finite, Is.True, "no train joint is NaN or infinite");
                Assert.That(lowest, Is.GreaterThanOrEqualTo(-0.05f), "the train does not fall through the arena floor");
                Assert.That(worstY, Is.LessThan(1.0f), "the hem is not thrown up to hip height");
                Assert.That(reach, Is.LessThan(16f), "the train does not explode away from the body");
            }
            finally
            {
                ClothChainDriver.RagdollAware = was;
                Object.DestroyImmediate(b.Root);
            }
        }

        [Test]
        public void AFeatherHeldAcrossASlowArmStaysInsideItsConeAndReturns()
        {
            // A slow arm left across a wedding feather used to overwrite the rest with the lodged line and open
            // the cone, so the feather stayed on the far side. The authored rest stays the goal, and the cone does not open.
            var (b, map) = WeddingBothSprays();
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var arm = b.ByName[CanonicalRig.LeftUpperArm];
                var spray = b.ByName["sprayL"];
                var tip = b.ByName["sprayL1"];
                const float dt = 1f / 60f;
                for (int i = 0; i <= 60; i++) cloth.Tick(null, 0, dt, 1f, i == 0, null, b.Root.transform);
                Vector3 rest = tip.position - spray.position;
                // Hold the arm across the spray well past the old lodging delay. The cone must stay the authored one.
                // Returning the arm back through the spray is the existing sweep test; here the arm lifts clear after.
                float held = 0f, returned = 0f;
                const int sweep = 180, hold = 240, clear = 120, quiet = 180;
                for (int i = 1; i <= sweep + hold + clear + quiet; i++)
                {
                    float pitch, yaw;
                    if (i <= sweep) { pitch = 45f * i / sweep; yaw = 0f; }
                    else if (i <= sweep + hold) { pitch = 45f; yaw = 0f; }
                    else if (i <= sweep + hold + clear)
                    {
                        float u = (i - sweep - hold) / (float)clear;
                        pitch = Mathf.Lerp(45f, -30f, u);
                        yaw = Mathf.Lerp(0f, 50f, u);
                    }
                    else { pitch = -30f + 2f * Mathf.Sin((i - sweep - hold - clear) * dt * 2f); yaw = 50f; }
                    arm.localRotation = Quaternion.Euler(pitch, yaw, 0f);
                    cloth.Tick(null, 0, dt, 1f, false, null, b.Root.transform);
                    float off = Vector3.Angle(rest, tip.position - spray.position);
                    if (i > sweep + 90 && i <= sweep + hold) held = Mathf.Max(held, off);
                    if (i > sweep + hold + clear + 60) returned = Mathf.Max(returned, off);
                }
                TestContext.WriteLine($"held {held:F1} deg, after the arm lifts clear {returned:F1} deg");
                Assert.That(held, Is.LessThanOrEqualTo(46f), "a slow arm does not open the feather's cone");
                Assert.That(returned, Is.LessThanOrEqualTo(held + 4f), "the feather does not stay lodged after the arm leaves");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        [Test]
        public void EightTimesAtThirtyFpsStillStepsCloth()
        {
            // ×8 at 30 fps is 8/30 s, which used to be dropped (dt = 0) because it is past 0.25 s. It is clamped, not dropped.
            // A true teleport (above 1 s) and a pause still hold. A clamped step stays at or under 1/120 s a substep.
            Assert.That(ClothChainDriver.GameStep(0.0), Is.EqualTo(0f));
            Assert.That(ClothChainDriver.GameStep(-0.1), Is.EqualTo(0f));
            Assert.That(ClothChainDriver.GameStep(1.5), Is.EqualTo(0f), "a teleport holds");
            float x4 = ClothChainDriver.GameStep(4.0 / 30.0);
            Assert.That(x4, Is.EqualTo(4f / 30f).Within(1e-5f), "×4 at 30 fps is inside the cap");
            float x8 = ClothChainDriver.GameStep(8.0 / 30.0);
            Assert.That(x8, Is.EqualTo(ClothChainDriver.MaxStepSeconds), "×8 at 30 fps is clamped, not dropped");
            Assert.That(x8, Is.GreaterThan(0f));
            int steps = Mathf.Clamp(Mathf.CeilToInt(x8 * ClothChainDriver.ClothStepHz - 1e-4f), 1, ClothChainDriver.MaxClothSubsteps);
            Assert.That(x8 / steps, Is.LessThanOrEqualTo(1f / 120f + 1e-5f), "substeps stay at 1/120 s");
        }
    }
}
