// FFXU (lane B158 review): the census of every swapped high-detail pair (c001..c008 -> c101..c108) on real
// imported models. The models come from the player's own game (never from git), so the test runs only when
// FFXU_HD_CENSUS_DIR points at an import cache's chr folder (as RigMapTests' FFXU_RIG_CENSUS_DIR does).
#nullable enable
using System;
using System.IO;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;

namespace FFXU.Tests.EditMode
{
    public sealed class ModelDetailCensusTests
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
        public void TearDown()
        {
            ModelRetarget.ClearCache();
            HighDetailClothRetarget.ClearCache();
        }

        /// <summary>
        /// The head, jaw, finger and eye rules hold on all eight pairs, not only the reported ones: one jaw under the
        /// face root, 40 phalanxes over both hands, a midline head, and an eye rest repair only where the bind pose is
        /// rolled (Kimahri).
        /// </summary>
        [Test]
        public void EverySwappedPairMapsJawHeadFingersAndEyes()
        {
            string dir = CensusDir();
            int checkedPairs = 0;
            foreach (string low in Lows)
            {
                string high = "c1" + low.Substring(2);
                string lowPath = Path.Combine(dir, low + ".glb"), highPath = Path.Combine(dir, high + ".glb");
                if (!File.Exists(lowPath) || !File.Exists(highPath))
                    Assert.Fail($"{low}/{high}: missing from {dir}");
                var map = ModelRetarget.Build(low, lowPath, high, highPath, retargetFingers: true, retargetJaw: true);
                Assert.IsNotNull(map, $"{low}->{high}: no map");
                TestContext.WriteLine(
                    $"{low}->{high}: exact={map!.ExactMatches} chain={map.ChainMatches} fingers={map.FingerMatches} " +
                    $"jaw={map.JawMatches} H[{map.JawHighElement}]<-L[{map.JawLowElement}] head H[{map.HeadHighElement}]" +
                    $"<-L[{map.HeadLowElement}] eyeFix={map.EyeballRestFixes} unmatched={map.UnmatchedSkinned}");
                Assert.AreEqual(1, map.JawMatches, $"{low}->{high}: jaw");
                Assert.GreaterOrEqual(map.HeadHighElement, 0, $"{low}->{high}: head");
                Assert.AreEqual(40, map.FingerMatches, $"{low}->{high}: finger phalanxes");
                Assert.AreEqual(low == "c004" ? 2 : 0, map.EyeballRestFixes, $"{low}->{high}: eye rest repairs");
                Assert.IsTrue(map.HighToLowElement.TryGetValue(map.JawHighElement, out int jawLow) && jawLow == map.JawLowElement,
                    $"{low}->{high}: jaw element mapped");
                int toJaw = 0;
                foreach (var kv in map.HighToLowElement) if (kv.Value == map.JawLowElement) toJaw++;
                Assert.AreEqual(1, toJaw, $"{low}->{high}: the low jaw drives exactly one high bone");
                checkedPairs++;
            }
            Assert.AreEqual(8, checkedPairs);
        }

        /// <summary>Every cloth transfer reads only slots inside its low cloth segment, on all eight pairs.</summary>
        [Test]
        public void EverySwappedPairClothTransferStaysInsideItsLowSegment()
        {
            string dir = CensusDir();
            foreach (string low in Lows)
            {
                string high = "c1" + low.Substring(2);
                string lowPath = Path.Combine(dir, low + ".glb"), highPath = Path.Combine(dir, high + ".glb");
                var skel = ModelRetarget.Build(low, lowPath, high, highPath, true, true);
                var cloth = HighDetailClothRetarget.GetOrBuild(low, lowPath, high, highPath, skel);
                Assert.IsNotNull(cloth, $"{low}->{high}: cloth map failed");
                foreach (var kv in cloth!.Surfaces)
                {
                    var t = kv.Value;
                    Assert.AreEqual(t.HighSurface.Count, t.Binds.Length, $"{low}->{high}: one bind per high slot");
                    foreach (var b in t.Binds)
                    {
                        Assert.That(b.A, Is.InRange(0, t.LowSurface.Count - 1));
                        Assert.That(b.B, Is.InRange(0, t.LowSurface.Count - 1));
                        Assert.That(b.C, Is.InRange(0, t.LowSurface.Count - 1));
                        Assert.That(b.U + b.V + b.W, Is.EqualTo(1f).Within(1e-3f));
                    }
                }
                foreach (var kv in cloth.DisplacementTargets)
                {
                    var g = kv.Value;
                    Assert.That(g.Clusters.Length, Is.GreaterThan(0), $"{low}->{high}: displacement clusters");
                    Assert.AreEqual(g.Clusters.Length, g.TotalSlots, $"{low}->{high}: one coherent atlas slot per cluster");
                    int slots = 0;
                    foreach (var s in g.Segments)
                    {
                        Assert.AreEqual(slots, s.SlotOffset);
                        Assert.That(s.ClusterIndex, Is.InRange(0, g.Clusters.Length - 1));
                        Assert.AreEqual(s.LowSurface.Count, s.RestInBoneUnity.Length);
                        slots += s.RestInBoneUnity.Length;
                    }
                    for (int ci = 0; ci < g.Clusters.Length; ci++)
                    {
                        var cl = g.Clusters[ci];
                        Assert.AreEqual(ci, cl.SlotIndex);
                        Assert.That(cl.SegmentIndices.Length, Is.GreaterThan(0));
                        Assert.That(cl.MaxDisplacement, Is.GreaterThan(0f).And.LessThanOrEqualTo(0.55f));
                    }
                }
                TestContext.WriteLine($"{low}->{high}: cloth surfaces={cloth.MatchedClothSurfaces} displacement={cloth.DisplacementTargetCount}");
            }
        }

        /// <summary>
        /// Lane B176: on all eight swapped pairs, <see cref="ModelRetarget.BuildRigMap"/> turns the matches into a
        /// validated canonical <see cref="RigMap"/> (with and without an imported <c>c10x.rig.json</c>), keeping
        /// B158's midline head and <c>faceRoot</c> jaw, all 17 required Person bones, core sockets, and eyelid chains.
        /// </summary>
        [Test]
        public void EverySwappedPairProducesAValidRigMap()
        {
            string dir = CensusDir();
            int checkedPairs = 0;
            foreach (string low in Lows)
            {
                string high = "c1" + low.Substring(2);
                string lowPath = Path.Combine(dir, low + ".glb"), highPath = Path.Combine(dir, high + ".glb");
                string lowRigPath = Path.Combine(dir, low + ".rig.json"), highRigPath = Path.Combine(dir, high + ".rig.json");
                Assert.IsTrue(File.Exists(lowRigPath) && File.Exists(highRigPath), $"{low}/{high}: missing .rig.json in {dir}");

                var gameMap = RigMap.Parse(File.ReadAllText(lowRigPath), out string gErr);
                Assert.IsNotNull(gameMap, $"{low}: {gErr}");
                var importedHighMap = RigMap.Parse(File.ReadAllText(highRigPath), out string hErr);
                Assert.IsNotNull(importedHighMap, $"{high}: {hErr}");

                var skel = ModelRetarget.Build(low, lowPath, high, highPath, retargetFingers: true, retargetJaw: true);
                Assert.IsNotNull(skel, $"{low}->{high}: match failed");

                var withImport = ModelRetarget.BuildRigMap(skel!, gameMap!, importedHighMap, out string err1);
                Assert.IsNotNull(withImport, $"{low}->{high}: BuildRigMap(with import) failed: {err1}");
                var matcherOnly = ModelRetarget.BuildRigMap(skel!, gameMap!, null, out string err2);
                Assert.IsNotNull(matcherOnly, $"{low}->{high}: BuildRigMap(matcher only) failed: {err2}");

                foreach (var map in new[] { withImport!, matcherOnly! })
                {
                    Assert.AreEqual(RigKind.Person, map.Kind);
                    Assert.AreEqual("model-retarget", map.Source);
                    Assert.IsTrue(map.TryBone(CanonicalRig.Head, out var headBone) && headBone.Element == skel!.HeadHighElement,
                        $"{low}->{high}: Head matches midline head");
                    Assert.IsTrue(map.TryBone(CanonicalRig.Jaw, out var jawBone) && jawBone.Element == skel!.JawHighElement,
                        $"{low}->{high}: Jaw matches faceRoot jaw");
                    Assert.IsTrue(map.TrySocket(CanonicalRig.SocketJaw, out var jawSock) && jawSock.Element == skel!.JawHighElement,
                        $"{low}->{high}: Jaw socket matches faceRoot jaw");
                    foreach (string req in CanonicalRig.PersonRequired)
                        Assert.IsTrue(map.TryBone(req, out _), $"{low}->{high}: required bone {req}");
                    Assert.IsTrue(map.TrySocket(CanonicalRig.SocketHead, out _), $"{low}->{high}: Head socket");
                    Assert.IsTrue(map.TrySocket(CanonicalRig.SocketHips, out _), $"{low}->{high}: Hips socket");
                }
                foreach (string lidChain in ProceduralBlink.Eyelids(high))
                    Assert.Greater(withImport!.ChainElements(lidChain).Length, 0, $"{low}->{high}: preserves {lidChain}");

                TestContext.WriteLine(
                    $"{low}->{high}: rigMap bones={withImport!.Bones.Length} (matcherOnly={matcherOnly!.Bones.Length}) " +
                    $"sockets={withImport.Sockets.Length} chains={withImport.Chains.Length}");
                checkedPairs++;
            }
            Assert.AreEqual(8, checkedPairs);
        }
    }
}
