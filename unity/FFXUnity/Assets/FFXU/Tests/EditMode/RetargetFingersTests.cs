// FFXU (lane B438, costume-cloth): a costume swap posed through the canonical rig (FFX-2 Yuna and Rikku, the wedding
// dress) moves its fingers with the game's finger bones. Owner reports nagi00_a: the wedding dress's gloved hands stayed
// flat and open in battle, the staff hanging in an open hand; the same class as FFX-2 Yuna's battle hands (#302).
#nullable enable
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public sealed class RetargetFingersTests
    {
        [TearDown]
        public void TearDown() => RigMaps.ResetForTest();

        private static float[] Game(Vector3 p, Quaternion r)
        {
            var m = Matrix4x4.TRS(p, r, Vector3.one);
            return new[] { m.m00, m.m10, m.m20, 0f, m.m01, m.m11, m.m21, 0f, m.m02, m.m12, m.m22, 0f, m.m03, m.m13, m.m23, 1f };
        }

        private static ModelRetarget.GltfBone G(int e, int parent, Vector3 world, bool skinned = true) =>
            new ModelRetarget.GltfBone(e, parent, Vector3.zero, Quaternion.identity, Matrix4x4.identity,
                Matrix4x4.TRS(world, Quaternion.identity, Vector3.one), skinned);

        // the split-pelvis rig's right hand (element 12) in game space, and a finger under it
        private static readonly Vector3 Hand = new Vector3(-6.5f, -14f, 0f);
        private static readonly Vector3 KnuckleLocal = new Vector3(-0.5f, 0f, 0.2f), TipLocal = new Vector3(-0.4f, 0f, 0f);

        private static RetargetFingers.Skeleton HandSkeleton() =>
            new RetargetFingers.Skeleton(new Dictionary<int, ModelRetarget.GltfBone>
            {
                [12] = G(12, -1, Hand),
                [22] = G(22, 12, Hand + KnuckleLocal),
                [23] = G(23, 22, Hand + KnuckleLocal + TipLocal),
                [24] = G(24, 12, Hand, skinned: false), // a grip helper: not a finger
            });

        private static Actor Pose(Quaternion fingerCurl)
        {
            var stand = RetargetTests.SplitPelvisActorPose(Vector3.zero, Quaternion.identity, Quaternion.identity);
            Vector3 knuckle = Hand + KnuckleLocal;
            stand.Bones.Add(new Bone { Matrix = Game(knuckle, fingerCurl) });                       // 22
            stand.Bones.Add(new Bone { Matrix = Game(knuckle + fingerCurl * TipLocal, fingerCurl) }); // 23
            stand.Bones.Add(new Bone { Matrix = Game(Hand, Quaternion.identity) });                 // 24
            return stand;
        }

        [Test]
        public void ACanonicalSwapsFingersCurlWithTheGamesFingers()
        {
            var (inst, node, bones, _, gameMap) = RetargetTests.BuildSplitPelvisPair(includeGamePelvis: true);
            var batch = new PoseBatch();
            try
            {
                // the shown model's finger, as the costume has it
                var knuckle = new GameObject("SkeletonNode_22").transform;
                knuckle.SetParent(bones[12], false);
                knuckle.localPosition = KnuckleLocal;
                var tip = new GameObject("SkeletonNode_23").transform;
                tip.SetParent(knuckle, false);
                tip.localPosition = TipLocal;
                var skin = inst.Root.GetComponent<SkinnedMeshRenderer>();
                var all = new List<Transform>(bones) { knuckle, tip };
                skin.bones = all.ToArray();

                var driver = new StateView3D.BoneDriver(inst);
                var rig = RetargetRig.TryBuildCanonical(gameMap, gameMap, driver.Descs, inst.Root.transform.localRotation,
                    HipsScaling.LegLength, HandSkeleton(), HandSkeleton());
                Assert.That(rig, Is.Not.Null);
                driver.Retarget = new RetargetState(rig!) { GameMap = gameMap };
                driver.RetargetAlways = true;

                Vector3 FingerInHand() => bones[12].InverseTransformDirection(tip.position - knuckle.position).normalized;
                Vector3 rest = FingerInHand();

                batch.BeginFrame();
                batch.Enqueue(driver, Pose(Quaternion.identity), null, 1, 1f, null, retarget: true);
                batch.Execute();
                Assert.That(Vector3.Angle(FingerInHand(), rest), Is.LessThan(2f), "an open game hand leaves the finger at rest");

                batch.BeginFrame();
                batch.Enqueue(driver, Pose(Quaternion.Euler(0f, 0f, 70f)), null, 1, 1f, null, retarget: true);
                batch.Execute();
                float curl = Vector3.Angle(FingerInHand(), rest);
                Assert.That(curl, Is.InRange(65f, 75f), $"the finger curls with the game's finger (70°), got {curl:F1}°");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [Test]
        public void FingerChainsPairByKnuckleDownTheChainWithoutGripHelpers()
        {
            // the game: two 2-bone fingers and a thumb under a palm (c002); the costume: 4-node chains with a zero
            // root (c121, x2_c201), and unskinned grip helpers on both
            var game = new RetargetFingers.Skeleton(new Dictionary<int, ModelRetarget.GltfBone>
            {
                [16] = G(16, -1, Vector3.zero),
                [17] = G(17, 16, new Vector3(0.8f, 0f, 0f)),
                [18] = G(18, 17, new Vector3(0.6f, -0.2f, -0.2f)), [19] = G(19, 18, new Vector3(0.9f, -0.2f, -0.2f)),
                [20] = G(20, 17, new Vector3(0.6f, 0.2f, -0.2f)), [21] = G(21, 20, new Vector3(0.9f, 0.2f, -0.2f)),
                [22] = G(22, 17, new Vector3(0.35f, -0.3f, 0.16f)),
                [23] = G(23, 17, new Vector3(0.8f, 0f, 0f), skinned: false),
            });
            var shown = new RetargetFingers.Skeleton(new Dictionary<int, ModelRetarget.GltfBone>
            {
                [20] = G(20, -1, Vector3.zero),
                [21] = G(21, 20, new Vector3(0.8f, 0f, 0f)),
                [22] = G(22, 21, new Vector3(0.8f, 0f, 0f), skinned: false),
                [27] = G(27, 21, new Vector3(0.63f, 0.16f, -0.2f)), [28] = G(28, 27, new Vector3(0.63f, 0.16f, -0.2f)),
                [29] = G(29, 28, new Vector3(0.93f, 0.16f, -0.2f)), [30] = G(30, 29, new Vector3(1.15f, 0.16f, -0.2f)),
                [47] = G(47, 21, new Vector3(0.3f, -0.32f, 0.16f)), [48] = G(48, 47, new Vector3(0.3f, -0.32f, 0.16f)),
                [49] = G(49, 48, new Vector3(0.35f, -0.32f, 0.16f)), [50] = G(50, 49, new Vector3(0.6f, -0.32f, 0.16f)),
            });

            var pairs = RetargetFingers.Pair(game, 16, shown, 20);
            var byShown = new Dictionary<int, int>();
            foreach (var (s, g) in pairs) byShown[s] = g;

            Assert.That(byShown.Keys, Is.EquivalentTo(new[] { 27, 28, 29, 30, 47, 48, 49, 50 }), "every skinned finger bone, no helpers");
            foreach (int s in new[] { 27, 28, 29, 30 }) Assert.That(byShown[s], Is.EqualTo(20).Or.EqualTo(21), $"{s} is on the game finger 20-21");
            Assert.That(byShown[27], Is.EqualTo(20), "the knuckle on the knuckle");
            Assert.That(byShown[30], Is.EqualTo(21), "the tip end on the tip bone");
            Assert.That(byShown[28], Is.LessThanOrEqualTo(byShown[29]), "never back up the chain");
            foreach (int s in new[] { 47, 48, 49, 50 }) Assert.That(byShown[s], Is.EqualTo(22), "thumb on thumb");
        }
    }
}
