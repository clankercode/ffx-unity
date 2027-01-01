// FFXU (lane B625, seymour-robe-cloth): a "Cloth" chain whose joints lie on a leg's own axis is a garment's legs (Seymour's
// robe is skinned to a second pair of legs inside his own, posed by his clips), not cloth that hangs beside the leg.
#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed partial class ClothChainRulesTests
    {
        /// <summary>A standing body with Seymour's robe legs: a joint at each hip and knee, on the leg's axis, a third down
        /// the shin and the hem's out to the side; and a panel beside the left leg, which is cloth.</summary>
        private static Body RobeBody(out RigMap map)
        {
            var b = Build(body =>
            {
                var hips = body.ByName[CanonicalRig.Hips];
                foreach (var (side, sx) in new[] { ("L", -1f), ("R", 1f) })
                {
                    var top = Node(body, "robe0" + side, hips, new Vector3(0.66f * sx, -0.3f, 0f));
                    var knee = Node(body, "robe1" + side, top, new Vector3(0f, -4f, 0f));
                    var shin = Node(body, "robe2" + side, knee, new Vector3(0f, -3.5f, 0f));
                    Node(body, "robe3" + side, shin, new Vector3(2f * sx, 0.7f, 1.5f));
                }
                var p0 = Node(body, "panel0", hips, new Vector3(-2.2f, -0.3f, 0f));
                var p1 = Node(body, "panel1", p0, new Vector3(0f, -2.4f, 0f));
                Node(body, "panel2", p1, new Vector3(0f, -2.4f, 0f));
            });
            map = Map(b, Chain(b, "Cloth.0", "robe0L", "robe1L", "robe2L", "robe3L"),
                Chain(b, "Cloth.1", "robe0R", "robe1R", "robe2R", "robe3R"), Chain(b, "Cloth.2", "panel0", "panel1", "panel2"));
            // the robe's skin: half rings round each leg and out to the hem, on the robe's own joints, as Seymour's is
            var skin = new List<(Vector3, string, float, string)>();
            foreach (var key in new[] { "L", "R" })
                for (int j = 0; j < 3; j++)
                {
                    Vector3 from = b.ByName["robe" + j + key].position, to = b.ByName["robe" + (j + 1) + key].position;
                    for (int h = 1; h <= 4; h++)
                        for (int k = 0; k < 8; k++)
                        {
                            float a = k * Mathf.PI / 4f, t = h / 4f;
                            skin.Add((Vector3.Lerp(from, to, t) + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 1.3f,
                                "robe" + j + key, 1f - 0.5f * t, "robe" + (j + 1) + key));
                        }
                }
            Skin(b, skin);
            return b;
        }

        [Test]
        public void AGarmentsOwnLegsAreNotCloth()
        {
            var b = RobeBody(out var map);
            try
            {
                foreach (bool own in new[] { false, true })
                    Assert.That(ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: own).Select(s => s.Name),
                        Is.EqualTo(new[] { "Cloth.2" }), "the panel beside the leg hangs; the robe's legs are posed");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>Owner, 2027-01-01 omeg00: standing still, Seymour's robe flew up to one side and slammed down every few
        /// frames. Posed by his own stand, the robe's legs stay where the clip has them at every speed, and walking.</summary>
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(4)]
        public void ARobeOnItsOwnLegsStaysWhereItsClipPosesIt(int speed)
        {
            var b = RobeBody(out var map);
            try
            {
                var specs = ClothChainDriver.BuildSpecsFromRigMap(b.Driver, map, b.Rig, ownMotions: false);
                var cloth = ClothChainDriver.Create(b.Driver, b.Rig, b.View, specs)!;
                var hips = b.ByName[CanonicalRig.Hips];
                var hem = new[] { b.ByName["robe3L"], b.ByName["robe3R"] };
                var rest = new Dictionary<Transform, Quaternion>();
                foreach (var t in b.Bones) rest[t] = t.localRotation;
                Vector3 hipsAt = hips.localPosition;
                var last = new Vector3[2];
                float dt = speed / 60f, most = 0f, off = 0f;
                for (int f = 0; f <= 360; f++)
                {
                    float t = f * dt;
                    // two thirds standing and breathing, then a walk on the spot
                    float leg = f < 240 ? 1.5f * Mathf.Sin(2f * Mathf.PI * 0.3f * t) : 25f * Mathf.Sin(2f * Mathf.PI * 0.9f * t);
                    foreach (var bone in b.Bones) bone.localRotation = rest[bone];
                    hips.localPosition = hipsAt + Vector3.up * (0.05f * Mathf.Sin(2f * Mathf.PI * 0.3f * t));
                    foreach (var (side, key, s) in new[] { ("Left", "L", 1f), ("Right", "R", -1f) })
                        foreach (var name in new[] { side + "UpperLeg", "robe0" + key })
                            b.ByName[name].localRotation = Quaternion.AngleAxis(s * leg, Vector3.right) * rest[b.ByName[name]];
                    var posed = new[] { hem[0].position, hem[1].position };
                    cloth.Tick(null, 0, f == 0 ? 0f : dt, 1f, cut: f == 0, null, b.Root.transform);
                    for (int k = 0; k < 2; k++)
                    {
                        off = Mathf.Max(off, (hem[k].position - posed[k]).magnitude);
                        if (f > 60 && f < 240) most = Mathf.Max(most, (hem[k].position - last[k]).magnitude);
                        last[k] = hem[k].position;
                    }
                }
                TestContext.WriteLine($"x{speed}: hem moved at most {most:F3} a frame standing, {off:F3} off its clip's pose");
                Assert.That(off, Is.LessThan(0.01f), "the hem is where the clip poses it");
                Assert.That(most, Is.LessThan(0.1f * speed), "standing, the hem hardly moves in a frame");
            }
            finally { Object.DestroyImmediate(b.Root); }
        }

        /// <summary>The real models on Tidus's motions through the chain census's idle and walk: no chain of Seymour's snaps
        /// from one side to the other, and none goes into a leg. Needs FFXU_HD_CENSUS_DIR.</summary>
        [UnityTest]
        public IEnumerator SeymoursChainsKeepTheirSideCensus()
        {
            string? dir = System.Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder");
            var parent = new GameObject("SeymourCensus");
            var results = new List<ClothChainCensusTests.Result>();
            try
            {
                foreach (var shown in new[] { "c008", "c108" })
                {
                    var run = ClothChainCensusTests.Measure(dir!, shown, "c001", parent, r => results.Add(r));
                    while (run.MoveNext()) yield return run.Current;
                }
            }
            finally { Object.DestroyImmediate(parent); RigMaps.ResetForTest(); }
            foreach (var r in results)
                TestContext.WriteLine($"{r.Name}: {r.ChainList}; flips/min {r.FlipsPerMinute:F1} ({r.FlipChain}); legs walk {r.WalkDepth:F3} "
                    + $"idle {r.IdleDepth:F3}; crown {r.Crown:F3}");
            Assert.That(results.Count, Is.EqualTo(2));
            foreach (var r in results)
            {
                Assert.That(r.FlipsPerMinute, Is.Zero, $"{r.Name}: {r.FlipChain} flips side standing");
                Assert.That(Mathf.Max(r.WalkDepth, r.IdleDepth), Is.LessThan(ClothChainCensusTests.DepthLimit), $"{r.Name}: cloth in a leg");
            }
        }

        /// <summary>Which chains of the real models the rule takes: Seymour's two robe legs, and nobody else's (the wedding
        /// train starts half a leg radius off the axis). Needs FFXU_HD_CENSUS_DIR.</summary>
        [Test]
        public void OnlySeymoursRobeLegsAreAGarmentsLegsCensus()
        {
            string? dir = System.Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder");
            var found = new List<string>();
            int chains = 0;
            foreach (var path in Directory.GetFiles(dir!, "*.rig.json").OrderBy(p => p, System.StringComparer.Ordinal))
            {
                var map = RigMap.Parse(File.ReadAllText(path), out string error);
                Assert.IsNotNull(map, $"{path}: {error}");
                foreach (var c in map!.Chains)
                {
                    if (!c.Name.StartsWith("Cloth")) continue;
                    chains++;
                    if (ClothChainDriver.IsGarmentLeg(map, c)) found.Add(map.Model + " " + c.Name);
                }
            }
            TestContext.WriteLine($"{chains} cloth chains; a garment's legs: {string.Join(", ", found)}");
            Assert.That(found, Is.EqualTo(new[] { "c008 Cloth.0", "c008 Cloth.1", "c108 Cloth.0", "c108 Cloth.1" }));
        }
    }
}
