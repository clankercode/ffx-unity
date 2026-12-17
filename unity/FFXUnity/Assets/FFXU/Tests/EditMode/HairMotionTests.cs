// FFXU (lane B442, hair-motion): FFX-2 replacement-model hair chains: the ponytail pivot the rig map skips, and the
// hair spring (rest-relative damping, inertia from the rest tip's acceleration) shared with the party hair solver.
#nullable enable
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;

namespace FFXU.Tests.EditMode
{
    public sealed class HairMotionTests
    {
        private static GameObject Node(string name, Transform parent, Vector3 local)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            return go;
        }

        private static StateView3D.BoneDriver Driver(GameObject root, List<Transform> bones)
        {
            var meshGo = new GameObject("body");
            meshGo.transform.SetParent(root.transform, false);
            var smr = meshGo.AddComponent<SkinnedMeshRenderer>();
            smr.bones = bones.ToArray();
            var inst = new ClassicLibrary.Instance(root);
            inst.Parts.Add(new ClassicLibrary.Part(smr, new Mesh(), default, 0, 0));
            return new StateView3D.BoneDriver(inst);
        }

        private static int BoneOf(StateView3D.BoneDriver driver, string name)
        {
            for (int i = 0; i < driver.BoneCount; i++)
                if (driver.BoneTransform(i).name == name) return i;
            return -1;
        }

        [Test]
        public void TheFfx2PonytailChainStartsAtItsPivotInsteadOfBeingDropped()
        {
            // FFX-2 Rikku (x2_c026): the rig map's Hair.0 is [75, 95, 96, 97, 98, 99] but 95 hangs from an unlisted pivot
            // 94 under 75, and 75 carries five locks. The old rule stopped at the first element whose parent was not the
            // element before, so the chain was [75] alone and the six-bone ponytail never moved (x2_c202: 91 / 110 / 111).
            var root = new GameObject("x2-ponytail");
            try
            {
                var head = Node("SkeletonNode_74", root.transform, new Vector3(0f, 14f, 0f));
                var hub = Node("SkeletonNode_75", head.transform, new Vector3(0f, 1f, .3f));
                var lockA = Node("SkeletonNode_76", hub.transform, new Vector3(.5f, -.5f, 0f));
                var lockB = Node("SkeletonNode_80", hub.transform, new Vector3(-.5f, -.5f, 0f));
                var pivot = Node("SkeletonNode_94", hub.transform, new Vector3(0f, 0f, 2.4f));
                var p95 = Node("SkeletonNode_95", pivot.transform, Vector3.zero);
                var p96 = Node("SkeletonNode_96", p95.transform, new Vector3(0f, -.4f, 0f));
                var p97 = Node("SkeletonNode_97", p96.transform, new Vector3(0f, -1.6f, 0f));
                var bones = new List<Transform> { head.transform, hub.transform, lockA.transform, lockB.transform,
                    pivot.transform, p95.transform, p96.transform, p97.transform };
                var driver = Driver(root, bones);
                var rig = RetargetRig.IdentityOf(driver.Descs, Quaternion.identity)!;
                // Only the head is a canonical bone; the hair is unmapped.
                for (int i = 0; i < rig.Bones.Length; i++)
                    if (driver.BoneTransform(i).name != "SkeletonNode_74") rig.Bones[i].Slot = -1;
                var elemToBone = new Dictionary<int, int>();
                for (int i = 0; i < driver.BoneCount; i++)
                    if (driver.Descs[i].Element >= 0) elemToBone[driver.Descs[i].Element] = i;
                var counts = new int[driver.BoneCount];
                for (int i = 0; i < driver.BoneCount; i++)
                    if (driver.Descs[i].Parent >= 0) counts[driver.Descs[i].Parent]++;

                var chain = ClothChainDriver.ChainBones(driver, rig, elemToBone, counts, new[] { 75, 95, 96, 97 });
                var names = new List<string>();
                foreach (int b in chain) names.Add(driver.BoneTransform(b).name);
                Assert.That(names, Is.EqualTo(new[] { "SkeletonNode_94", "SkeletonNode_95", "SkeletonNode_96", "SkeletonNode_97" }),
                    "the ponytail chain starts at its pivot (75 carries other locks and stays still)");

                // A root with one child keeps the root and takes the pivot in between.
                Object.DestroyImmediate(lockA);
                Object.DestroyImmediate(lockB);
                var single = new List<Transform> { head.transform, hub.transform, pivot.transform, p95.transform, p96.transform, p97.transform };
                var driver2 = Driver(root, single);
                var rig2 = RetargetRig.IdentityOf(driver2.Descs, Quaternion.identity)!;
                for (int i = 0; i < rig2.Bones.Length; i++)
                    if (driver2.BoneTransform(i).name != "SkeletonNode_74") rig2.Bones[i].Slot = -1;
                var e2 = new Dictionary<int, int>();
                for (int i = 0; i < driver2.BoneCount; i++)
                    if (driver2.Descs[i].Element >= 0 && !e2.ContainsKey(driver2.Descs[i].Element)) e2[driver2.Descs[i].Element] = i;
                var c2 = new int[driver2.BoneCount];
                for (int i = 0; i < driver2.BoneCount; i++)
                    if (driver2.Descs[i].Parent >= 0) c2[driver2.Descs[i].Parent]++;
                var chain2 = ClothChainDriver.ChainBones(driver2, rig2, e2, c2, new[] { 75, 95, 96, 97 });
                Assert.That(chain2.Count, Is.EqualTo(5), "75, the pivot 94, 95, 96, 97");

                // A mapped element ends the chain, and a non-descendant breaks it, as before.
                rig2.Bones[BoneOf(driver2, "SkeletonNode_96")].Slot = 3;
                Assert.That(ClothChainDriver.ChainBones(driver2, rig2, e2, c2, new[] { 75, 95, 96, 97 }).Count, Is.EqualTo(3));
                rig2.Bones[BoneOf(driver2, "SkeletonNode_96")].Slot = -1;
                Assert.That(ClothChainDriver.ChainBones(driver2, rig2, e2, c2, new[] { 97, 95 }).Count, Is.EqualTo(1),
                    "95 does not hang below 97");
            }
            finally { Object.DestroyImmediate(root); }
        }

        private static float PathX(float speed, float stopAt, float t)
        {
            if (stopAt < 0f || t < stopAt) return speed * t;
            float since = Mathf.Min(t - stopAt, .15f);
            return speed * stopAt + speed * (since - since * since / .3f);
        }

        /// <summary>A three-link hair chain hanging from a head bone, walked along +x at <paramref name="speed"/> units/s
        /// and stopped over 0.15 s at <paramref name="stopAt"/>. Returns the tip's x offset behind (-) or ahead (+) of the
        /// root's x, per frame.</summary>
        private static float[] Walk(bool hairSpring, float speed, float stopAt, float seconds, float fps, bool stepped30 = false)
        {
            var root = new GameObject("x2-hair-walk");
            try
            {
                var hips = Node("SkeletonNode_0", root.transform, new Vector3(0f, 8f, 0f));
                var h0 = Node("SkeletonNode_10", hips.transform, new Vector3(0f, 6f, 0f));
                var h1 = Node("SkeletonNode_11", h0.transform, new Vector3(0f, -1.6f, 0f));
                var h2 = Node("SkeletonNode_12", h1.transform, new Vector3(0f, -2.0f, 0f));
                var h3 = Node("SkeletonNode_13", h2.transform, new Vector3(0f, -1.8f, 0f));
                var bones = new List<Transform> { hips.transform, h0.transform, h1.transform, h2.transform, h3.transform };
                var driver = Driver(root, bones);
                var rig = RetargetRig.IdentityOf(driver.Descs, Quaternion.identity)!;
                var spec = new ClothChainSpec
                {
                    Name = "Hair.0", Bones = new[] { 1, 2, 3, 4 }, Mode = ClothMode.Physics,
                    // The specs BuildSpecsFromRigMap gives hair before (B302) and after (B442).
                    Stiffness = hairSpring ? ClothChainDriver.HairStiffness : 11f,
                    Gravity = hairSpring ? ClothChainDriver.HairGravity : 98.1f,
                    Drag = .28f, MaxAngleDeg = 45f, HairSpring = hairSpring,
                    DampingRatio = ClothChainDriver.HairDampingRatio, Inertia = ClothChainDriver.HairInertia,
                };
                var cloth = ClothChainDriver.Create(driver, rig, null, new[] { spec })!;
                float dt = 1f / fps;
                int frames = Mathf.RoundToInt(seconds * fps);
                var outX = new float[frames + 1];
                cloth.Tick(null, 0, dt, 1f, cut: true, null, root.transform);
                for (int f = 1; f <= frames; f++)
                {
                    float t = f * dt;
                    float x;
                    if (stepped30)
                    {
                        // The game moves the body in 30 Hz updates; drawn frames interpolate between two of them.
                        int k = Mathf.FloorToInt(t * 30f + 1e-4f);
                        x = Mathf.Lerp(PathX(speed, stopAt, k / 30f), PathX(speed, stopAt, (k + 1) / 30f), t * 30f - k);
                    }
                    else x = PathX(speed, stopAt, t);
                    root.transform.position = new Vector3(x, 0f, 0f);
                    cloth.Tick(null, 0, dt, 1f, cut: false, null, root.transform);
                    outX[f] = h3.transform.position.x - h0.transform.position.x;
                }
                return outX;
            }
            finally { Object.DestroyImmediate(root); }
        }

        [Test]
        public void Ffx2HairKeepsItsShapeAtASteadyWalkAndSwingsOnWhenItStops()
        {
            // Owner report (mtgz02): FFX-2 Rikku's hair "should have hair physics". The cloth pull (B302) damped the tip's
            // world velocity, so a steady walk dragged the hair back the whole time and a stop just eased it home.
            // B514 damps cloth against the body it hangs from; the old pull braked at the whole world speed
            float[] before;
            ClothChainDriver.BodyRelativeDamping = false;
            try { before = Walk(false, 12f, -1f, 3f, 60f); }
            finally { ClothChainDriver.BodyRelativeDamping = true; }
            float[] after = Walk(true, 12f, -1f, 3f, 60f);
            Assert.Less(before[before.Length - 1], -.25f, "the old pull trails the hair behind a steady walk");
            Assert.That(after[after.Length - 1], Is.InRange(-.05f, .05f), "the hair spring keeps the authored shape walking");

            foreach (float fps in new[] { 30f, 60f, 144f })
            {
                float[] stop = Walk(true, 12f, 1.5f, 3.5f, fps);
                float ahead = 0f, late = 0f;
                for (int f = 0; f < stop.Length; f++)
                {
                    float t = f / fps;
                    if (t > 1.5f) ahead = Mathf.Max(ahead, stop[f]);
                    if (t > 3.2f) late = Mathf.Max(late, Mathf.Abs(stop[f]));
                }
                Assert.Greater(ahead, .3f, $"at {fps} fps the hair swings on past the head when she stops");
                Assert.Less(ahead, 3.5f, $"at {fps} fps within its cone");
                Assert.Less(late, .1f, $"at {fps} fps and settles");
            }
        }
        [Test]
        public void Ffx2HairStopSwingsTheSameAtEveryDrawRateWhenTheGameMovesIn30HzSteps()
        {
            // Review B442: drawn frames interpolate 30 Hz game updates, so the rest tip's velocity changes in steps.
            // Read per drawn frame, a 144 fps step is a short huge spike that the acceleration clamp cuts away.
            float Swing(float fps)
            {
                float[] o = Walk(true, 12f, 1.5f, 3f, fps, stepped30: true);
                float ahead = 0f;
                for (int f = 0; f < o.Length; f++)
                    if (f / fps > 1.5f) ahead = Mathf.Max(ahead, o[f]);
                return ahead;
            }
            float s30 = Swing(30f), s60 = Swing(60f), s144 = Swing(144f);
            Assert.Greater(s30, .3f, "the hair swings on past the head when she stops");
            Assert.That(s60, Is.EqualTo(s30).Within(.1f * s30), $"60 fps {s60:F3} vs 30 fps {s30:F3}");
            Assert.That(s144, Is.EqualTo(s30).Within(.1f * s30), $"144 fps {s144:F3} vs 30 fps {s30:F3}");
        }
    }
}
