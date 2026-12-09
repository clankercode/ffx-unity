// FFXU (lane B158 review): the census of every swapped high-detail pair (c001..c008 -> c101..c108) on real
// imported models. The models come from the player's own game (never from git), so the test runs only when
// FFXU_HD_CENSUS_DIR points at an import cache's chr folder (as RigMapTests' FFXU_RIG_CENSUS_DIR does).
#nullable enable
using System;
using System.IO;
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
                    int slots = 0;
                    foreach (var s in g.Segments) { Assert.AreEqual(slots, s.SlotOffset); slots += s.RestInBoneUnity.Length; }
                    Assert.AreEqual(g.TotalSlots, slots, $"{low}->{high}: displacement slots");
                }
                TestContext.WriteLine($"{low}->{high}: cloth surfaces={cloth.MatchedClothSurfaces} displacement={cloth.DisplacementTargetCount}");
            }
        }
    }
}
