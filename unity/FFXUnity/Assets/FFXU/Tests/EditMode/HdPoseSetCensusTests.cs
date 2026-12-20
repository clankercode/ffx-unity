// FFXU (lane B570 hd-auron-arm): the census of what each swapped high-detail model's skin carries, on real imported
// models. The models come from the player's own game (never from git), so the tests run only when FFXU_HD_CENSUS_DIR
// points at an import cache's chr folder (as ModelDetailCensusTests).
#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using FFXU.Runtime;
using UnityEngine;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class HdPoseSetCensusTests
    {
        private static readonly string[] Lows = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };

        private static string CensusDir()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001..c008 and c101..c108");
            return dir!;
        }

        [TearDown]
        public void TearDown() => ModelRetarget.ClearCache();

        private static SkeletonRetargetMap Build(string dir, string low)
        {
            string high = "c1" + low.Substring(2);
            var map = ModelRetarget.Build(low, Path.Combine(dir, low + ".glb"), high, Path.Combine(dir, high + ".glb"),
                retargetFingers: true, retargetJaw: true);
            Assert.IsNotNull(map, $"{low}->{high}: no map");
            return map!;
        }

        /// <summary>Dumps, for every swapped pair, the high model's skinned bones the match leaves unmapped.</summary>
        [Test]
        public void DumpUnmatchedSkinnedBones()
        {
            string dir = CensusDir();
            foreach (string low in Lows)
            {
                var map = Build(dir, low);
                var un = map.HighBindPoses.Where(kv => kv.Value.Skinned && !map.HighToLowElement.ContainsKey(kv.Key))
                    .Select(kv => kv.Key).OrderBy(e => e).ToArray();
                TestContext.WriteLine($"{map.LowModel}->{map.HighModel}: unmatched skinned {un.Length}: {string.Join(" ", un)}");
            }
        }

        /// <summary>Dumps c003 -> c103's arm and hand bones: skinned, match kind, low element.</summary>
        [Test]
        public void DumpAuronArm()
        {
            string dir = CensusDir();
            var map = Build(dir, "c003");
            var sb = new StringBuilder();
            for (int h = 130; h <= 205; h++)
            {
                if (!map.HighBindPoses.TryGetValue(h, out var bp)) continue;
                map.HighToLowElement.TryGetValue(h, out int l);
                map.MatchKinds.TryGetValue(h, out string? kind);
                sb.Append($"H{h} skin={(bp.Skinned ? 1 : 0)} {kind ?? "-"} L{(kind != null ? l : -1)}\n");
            }
            TestContext.WriteLine(sb.ToString());
        }

        /// <summary>
        /// Lane B570: HD Auron's mesh carries only the arm tucked in his coat (the field set): the walker stays in that set.
        /// Every other swapped pair has no pose sets.
        /// </summary>
        [Test]
        public void HdAuronIsAFieldOnlyModelAndNoOtherPairHasAFixedSet()
        {
            string dir = CensusDir();
            foreach (string low in Lows)
            {
                var map = Build(dir, low);
                TestContext.WriteLine($"{map.LowModel}->{map.HighModel}: battle={map.BattleSetSkinned} field={map.FieldSetSkinned} fixed={map.FixedPoseSet}");
                if (low == "c003")
                {
                    Assert.That(map.BattleSetSkinned, Is.False, "the free arm is bones only in c103");
                    Assert.That(map.FieldSetSkinned, Is.True, "the tucked arm is c103's mesh");
                    Assert.That(map.FixedPoseSet, Is.EqualTo(FFXU.Runtime.WalkModel.PoseSet.Field));
                }
                else
                {
                    Assert.That(map.BattleSetSkinned, Is.Null, low);
                    Assert.That(map.FieldSetSkinned, Is.Null, low);
                    Assert.That(map.FixedPoseSet, Is.Null, low);
                }
            }
        }
    }

    /// <summary>Lane B570: the pose-set rules on synthetic maps and rigs (no game models).</summary>
    public sealed class HdPoseSetTests
    {
        private static SkeletonRetargetMap Map(bool battleSkinned, bool fieldSkinned)
        {
            var map = new SkeletonRetargetMap("c003", "c103");
            // high 10 <- low 76 (only model 1 weighs it), high 11 <- low 103 (only model 2), high 12 <- low 5 (shared)
            map.HighToLowElement[10] = 76;
            map.HighToLowElement[11] = 103;
            map.HighToLowElement[12] = 5;
            map.HighBindPoses[10] = (Vector3.zero, Quaternion.identity, battleSkinned);
            map.HighBindPoses[11] = (Vector3.zero, Quaternion.identity, fieldSkinned);
            map.HighBindPoses[12] = (Vector3.zero, Quaternion.identity, true);
            // an unmapped skinned high bone says nothing about either set
            map.HighBindPoses[13] = (Vector3.zero, Quaternion.identity, true);
            return map;
        }

        private static Dictionary<int, HashSet<int>> LowBones() => new()
        {
            [0] = new HashSet<int> { 5 },
            [1] = new HashSet<int> { 5, 76 },
            [2] = new HashSet<int> { 5, 103 },
        };

        [Test]
        public void APoseSetIsSkinnedWhenTheHighSkinWeighsABoneOnlyItsPartsWeigh()
        {
            const ulong battle = 1UL << 1, field = 1UL << 2;
            var map = Map(battleSkinned: false, fieldSkinned: true);
            ModelRetarget.SetPoseSetsSkinned(map, LowBones(), battle, field);
            Assert.That(map.BattleSetSkinned, Is.False);
            Assert.That(map.FieldSetSkinned, Is.True);
            Assert.That(map.FixedPoseSet, Is.EqualTo(FFXU.Runtime.WalkModel.PoseSet.Field), "a field-only mesh");

            map = Map(battleSkinned: true, fieldSkinned: false);
            ModelRetarget.SetPoseSetsSkinned(map, LowBones(), battle, field);
            Assert.That(map.FixedPoseSet, Is.EqualTo(FFXU.Runtime.WalkModel.PoseSet.Battle), "a battle-only mesh");

            map = Map(battleSkinned: true, fieldSkinned: true);
            ModelRetarget.SetPoseSetsSkinned(map, LowBones(), battle, field);
            Assert.That(map.BattleSetSkinned, Is.True);
            Assert.That(map.FieldSetSkinned, Is.True);
            Assert.That(map.FixedPoseSet, Is.Null, "both sets: it follows the clip it plays");

            map = Map(battleSkinned: false, fieldSkinned: false);
            ModelRetarget.SetPoseSetsSkinned(map, LowBones(), battle, field);
            Assert.That(map.FixedPoseSet, Is.Null, "neither set");

            // a set with no bones of its own is unknown, never a reason to fix the other
            var shared = new Dictionary<int, HashSet<int>> { [1] = new HashSet<int> { 5 }, [2] = new HashSet<int> { 5, 103 } };
            map = Map(battleSkinned: false, fieldSkinned: true);
            ModelRetarget.SetPoseSetsSkinned(map, shared, battle, field);
            Assert.That(map.BattleSetSkinned, Is.Null);
            Assert.That(map.FieldSetSkinned, Is.True);
            Assert.That(map.FixedPoseSet, Is.Null);

            // no pose sets: nothing recorded
            map = Map(battleSkinned: false, fieldSkinned: true);
            ModelRetarget.SetPoseSetsSkinned(map, LowBones(), 0UL, 0UL);
            Assert.That(map.BattleSetSkinned, Is.Null);
            Assert.That(map.FieldSetSkinned, Is.Null);
        }

        [Test]
        public void AnUnmappedSkinnedBoneTurnsWithItsMappedAncestor()
        {
            // Lane B570 (the brief's safety net): a skinned bone the match leaves unmapped (the finger, under the mapped
            // hand) follows its nearest mapped ancestor rigidly: the leader's motion turns the hand, the finger goes with it
            var node = new GameObject("b570-follow");
            try
            {
                var pose = ReserveIdleTests.OwnTrackRig(node, out var driver, out var rig, out var hand, out var finger);
                Assert.That(rig.Bones[4].Slot, Is.LessThan(0));
                Assert.That(rig.Bones[4].Parent, Is.EqualTo(3), "the finger hangs under the hand");
                var restLocal = finger.localRotation;
                var restLocalPos = finger.localPosition;

                var turn = Quaternion.AngleAxis(50f, Vector3.up);
                var vals = new float[5 * ReserveIdle.Clip.Stride];
                var pos = new[] { new Vector3(0f, -8f, 0f), new Vector3(1.5f, -3f, 0f), new Vector3(2f, 0f, 0f),
                    new Vector3(2f, 0f, 0f), new Vector3(0.5f, 0f, 0f) };
                for (int b = 0; b < 5; b++)
                {
                    var q = b == 3 ? turn : Quaternion.identity;
                    int o = b * ReserveIdle.Clip.Stride;
                    vals[o] = pos[b].x; vals[o + 1] = pos[b].y; vals[o + 2] = pos[b].z;
                    vals[o + 3] = q.x; vals[o + 4] = q.y; vals[o + 5] = q.z; vals[o + 6] = q.w;
                    vals[o + 7] = vals[o + 8] = vals[o + 9] = 1f;
                }
                var handBefore = hand.rotation;
                pose.Evaluate(new ReserveIdle.Clip(1, 5, 30f, vals), 0f, driver);
                Assert.That(Quaternion.Angle(hand.rotation, handBefore), Is.GreaterThan(10f), "the clip turns the hand");
                Assert.That(Quaternion.Angle(finger.localRotation, restLocal), Is.LessThan(0.5f), "rigid under the hand");
                Assert.That(Vector3.Distance(finger.localPosition, restLocalPos), Is.LessThan(1e-3f));
                Assert.That(Quaternion.Angle(finger.rotation, hand.rotation * restLocal), Is.LessThan(0.5f),
                    "the finger turns with the hand");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(node);
            }
        }
    }
}
