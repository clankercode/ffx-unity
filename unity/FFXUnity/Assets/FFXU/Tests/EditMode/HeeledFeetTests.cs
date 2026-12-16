// FFXU (lane B481, heeled-feet): a canonical swap whose shoes differ from the game model's (Yuna's wedding heels and
// FFX-2 boots on c002's flat feet) stands on the floor the game stands on. Owner report 2026-12-16 19:42, omeg00_a:
// "yuna feet still off the ground". The foot used to be aimed at the game's toes, which laid a heeled shoe flat and lifted
// its toe off the floor (c043/c121 ~0.4 units, x2_c001/x2_c201 ~0.47 with the heel sunk 0.09). No game data.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Api;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace FFXU.Tests.EditMode
{
    public sealed class HeeledFeetTests
    {
        [TearDown]
        public void TearDown() => RigMaps.ResetForTest();

        private static float[] Game(Vector3 p, Quaternion r)
        {
            var m = Matrix4x4.TRS(p, r, Vector3.one);
            return new[] { m.m00, m.m10, m.m20, 0f, m.m01, m.m11, m.m21, 0f, m.m02, m.m12, m.m22, 0f, m.m03, m.m13, m.m23, 1f };
        }

        // A 20-bone person in game space (y down, -z forward): 0 root, 1 Hips, 2 Spine, 3 Chest, 4 Neck, 5 Head,
        // 6/9 Upper legs, 7/10 Lower legs, 8/11 Feet, 12/13 Toes (under the feet), 14-16/17-19 the arms.
        private static readonly int[] Parents = { -1, 0, 1, 2, 3, 4, 1, 6, 7, 1, 9, 10, 8, 11, 3, 14, 15, 3, 17, 18 };
        private static readonly string?[] Names =
        {
            null, CanonicalRig.Hips, CanonicalRig.Spine, CanonicalRig.Chest, CanonicalRig.Neck, CanonicalRig.Head,
            CanonicalRig.LeftUpperLeg, CanonicalRig.LeftLowerLeg, CanonicalRig.LeftFoot,
            CanonicalRig.RightUpperLeg, CanonicalRig.RightLowerLeg, CanonicalRig.RightFoot,
            CanonicalRig.LeftToes, CanonicalRig.RightToes,
            CanonicalRig.LeftUpperArm, CanonicalRig.LeftLowerArm, CanonicalRig.LeftHand,
            CanonicalRig.RightUpperArm, CanonicalRig.RightLowerArm, CanonicalRig.RightHand,
        };

        /// <summary>Global rest positions (game space) of a person whose ankle stands <paramref name="ankle"/> above the
        /// floor and whose toe joint sits <paramref name="toeUp"/> above it, <paramref name="toeForward"/> ahead.</summary>
        private static Vector3[] Person(float ankle, float toeUp, float toeForward)
        {
            float hips = 10f;
            return new[]
            {
                Vector3.zero,
                new Vector3(0f, -hips, 0f),
                new Vector3(0f, -hips - 2f, 0f), new Vector3(0f, -hips - 4f, 0f),
                new Vector3(0f, -hips - 5f, 0f), new Vector3(0f, -hips - 6f, 0f),
                new Vector3(0.8f, -hips + 1f, 0f), new Vector3(0.8f, -(hips - 1f + ankle) * 0.5f, 0f), new Vector3(0.8f, -ankle, 0f),
                new Vector3(-0.8f, -hips + 1f, 0f), new Vector3(-0.8f, -(hips - 1f + ankle) * 0.5f, 0f), new Vector3(-0.8f, -ankle, 0f),
                new Vector3(0.8f, -toeUp, -toeForward), new Vector3(-0.8f, -toeUp, -toeForward),
                new Vector3(1.5f, -hips - 4f, 0f), new Vector3(1.6f, -hips - 2f, 0f), new Vector3(1.7f, -hips, 0f),
                new Vector3(-1.5f, -hips - 4f, 0f), new Vector3(-1.6f, -hips - 2f, 0f), new Vector3(-1.7f, -hips, 0f),
            };
        }

        private static RigMap Map(string model, Vector3[] at)
        {
            var bones = new List<RigMap.Bone>();
            for (int i = 0; i < Names.Length; i++)
                if (Names[i] is { } n) bones.Add(new RigMap.Bone(n, i, at[i], Quaternion.identity));
            var map = RigMap.Create(model, RigKind.Person, "labelled", Names.Length, 16f, 0f, 10f, bones.ToArray(),
                Array.Empty<RigMap.Chain>(), Array.Empty<RigMap.Socket>(), out string err);
            Assert.IsNotNull(map, err);
            return map!;
        }

        /// <summary>The shown skeleton at <paramref name="at"/> (game space) under a root turned half about z, with a
        /// sole point (heel and toe tip) under each foot as the mesh's lowest points would be. Review (B481):
        /// <paramref name="turned"/> gives every bone its own rest frame and the root a yaw on top of the half turn
        /// (its points pre-turned back, so the node sees the same skeleton): the alignment is then not its own inverse
        /// and the bones' rest frames are not the root's, so a foot aim with the wrong side of a multiplication fails.</summary>
        private static (ClassicLibrary.Instance Inst, GameObject Node, Transform[] Bones) Shown(Vector3[] at, bool turned = false)
        {
            var node = new GameObject("heeled");
            var rootGo = new GameObject("model");
            rootGo.transform.SetParent(node.transform, false);
            Quaternion yaw = turned ? Quaternion.Euler(0f, 90f, 0f) : Quaternion.identity;
            rootGo.transform.localRotation = Quaternion.Euler(0f, 0f, 180f) * yaw;
            var bones = new Transform[at.Length];
            var rot = new Quaternion[at.Length];
            for (int i = 0; i < at.Length; i++)
            {
                var t = new GameObject("SkeletonNode_" + i).transform;
                rot[i] = turned ? Quaternion.Euler(11f * i, 23f * i + 5f, 7f * i) : Quaternion.identity;
                Quaternion pr = Parents[i] < 0 ? Quaternion.identity : rot[Parents[i]];
                Vector3 pp = Parents[i] < 0 ? Vector3.zero : Quaternion.Inverse(yaw) * at[Parents[i]];
                t.SetParent(Parents[i] < 0 ? rootGo.transform : bones[Parents[i]], false);
                t.localPosition = Quaternion.Inverse(pr) * (Quaternion.Inverse(yaw) * at[i] - pp);
                t.localRotation = Quaternion.Inverse(pr) * rot[i];
                bones[i] = t;
            }
            var skin = rootGo.AddComponent<SkinnedMeshRenderer>();
            skin.bones = bones;
            var inst = new ClassicLibrary.Instance(rootGo);
            inst.Parts.Add(new ClassicLibrary.Part(skin, new Mesh(), default, 0, 0));
            return (inst, node, bones);
        }

        private static Actor Pose(Vector3[] at, Quaternion leftFoot)
        {
            var a = new Actor { Slot = 1, Id = 2, Model = "c902", Drawn = true, Alpha = 1f, Motion = 0x210a7, MotionHokan = 4 };
            a.World = Game(Vector3.zero, Quaternion.identity);
            for (int i = 0; i < at.Length; i++)
            {
                Vector3 p = at[i];
                if (i == 12) p = at[8] + leftFoot * (at[12] - at[8]);
                a.Bones.Add(new Bone { Matrix = Game(p, i == 8 || i == 12 ? leftFoot : Quaternion.identity) });
            }
            return a;
        }

        private static StateView3D.BoneDriver Drive(RigMap game, ClassicLibrary.Instance inst, out RetargetRig rig)
        {
            var driver = new StateView3D.BoneDriver(inst);
            var names = new string?[driver.BoneCount];
            for (int i = 0; i < names.Length; i++)
                if (StateView3D.BoneDriver.TryParseSkeletonElement(driver.BoneTransform(i).name, out int e) && e < Names.Length)
                    names[i] = Names[e];
            rig = RetargetRig.Build(game, names, driver.Descs, inst.Root.transform.localRotation, 1f, Vector3.zero,
                HipsScaling.LegLength);
            driver.Retarget = new RetargetState(rig) { GameMap = game };
            driver.RetargetAlways = true;
            return driver;
        }

        /// <summary>The ankle→toe line's pitch below the horizontal, in degrees, in the node's (y up) space.</summary>
        private static float Pitch(Transform node, Transform foot, Transform toe)
        {
            Vector3 d = node.InverseTransformDirection(toe.position - foot.position);
            return Mathf.Rad2Deg * Mathf.Atan2(-d.y, new Vector2(d.x, d.z).magnitude);
        }

        // c002-like flat foot: ankle 0.87 up, toe joint 0.5 up and 0.95 ahead (21°); the heel shoe: ankle 1.07 up, toe
        // joint 0.39 up and 0.77 ahead (41°), as c043's rig map measures
        private static readonly Vector3[] FlatGame = Person(0.87f, 0.50f, 0.95f);
        private static readonly Vector3[] HeelShown = Person(1.07f, 0.39f, 0.77f);

        [TestCase(false)]
        [TestCase(true)]
        public void AHeeledSwapKeepsItsShoesPitchAtTheGamesRest(bool turned)
        {
            var game = Map("c902", FlatGame);
            var (inst, node, bones) = Shown(HeelShown, turned);
            var batch = new PoseBatch();
            try
            {
                var driver = Drive(game, inst, out _);
                float restPitch = Pitch(node.transform, bones[8], bones[12]);
                batch.BeginFrame();
                batch.Enqueue(driver, Pose(FlatGame, Quaternion.identity), null, 1, 1f, null, retarget: true);
                batch.Execute();
                float drawn = Pitch(node.transform, bones[8], bones[12]);
                Assert.That(drawn, Is.EqualTo(restPitch).Within(0.5f),
                    $"the heel shoe keeps its own pitch ({restPitch:F1}°) at the game's rest, drawn {drawn:F1}°");
                float toeY = node.transform.InverseTransformPoint(bones[12].position).y;
                Assert.That(toeY, Is.EqualTo(0.39f).Within(0.02f), $"the toe joint stays at its height above the floor ({toeY:F3})");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AHeeledSwapsFootStillFollowsTheGamesFoot(bool turned)
        {
            var game = Map("c902", FlatGame);
            var (inst, node, bones) = Shown(HeelShown, turned);
            var batch = new PoseBatch();
            try
            {
                var driver = Drive(game, inst, out _);
                batch.BeginFrame();
                batch.Enqueue(driver, Pose(FlatGame, Quaternion.identity), null, 1, 1f, null, retarget: true);
                batch.Execute();
                float rest = Pitch(node.transform, bones[8], bones[12]);
                // the game points its foot down 30° more (a toe-off in a run): the shoe follows by the same turn
                batch.BeginFrame();
                batch.Enqueue(driver, Pose(FlatGame, Quaternion.Euler(-30f, 0f, 0f)), null, 2, 1f, null, retarget: true);
                batch.Execute();
                float pointed = Pitch(node.transform, bones[8], bones[12]);
                Assert.That(Mathf.Abs(pointed - rest), Is.EqualTo(30f).Within(1f),
                    $"the shoe turns with the game's foot (rest {rest:F1}°, pointed {pointed:F1}°)");
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AFlatFootedSwapIsUnchanged(bool turned)
        {
            var game = Map("c902", FlatGame);
            var (inst, node, bones) = Shown(FlatGame, turned);
            var batch = new PoseBatch();
            try
            {
                var driver = Drive(game, inst, out _);
                foreach (var turn in new[] { Quaternion.identity, Quaternion.Euler(-30f, 0f, 0f), Quaternion.Euler(20f, 15f, 0f) })
                {
                    var pose = Pose(FlatGame, turn);
                    batch.BeginFrame();
                    batch.Enqueue(driver, pose, null, 1, 1f, null, retarget: true);
                    batch.Execute();
                    // the same skeleton: the drawn ankle→toe line is the game's (in the node's space, RigMap.UnityPosition),
                    // exactly what aiming at the game's toe drew before
                    Vector3 gameFoot = FlatGame[8], gameToe = FlatGame[8] + turn * (FlatGame[12] - FlatGame[8]);
                    Vector3 want = RigMap.UnityPosition(gameToe) - RigMap.UnityPosition(gameFoot);
                    Vector3 drawn = node.transform.InverseTransformPoint(bones[12].position)
                        - node.transform.InverseTransformPoint(bones[8].position);
                    Assert.That(Vector3.Distance(drawn, want), Is.LessThan(1e-3f),
                        $"ankle→toe on the game's at {turn.eulerAngles}: drawn {drawn}, game {want}");
                }
            }
            finally { batch.Dispose(); Object.DestroyImmediate(node); }
        }
    }
}
