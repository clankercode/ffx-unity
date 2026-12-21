// FFXU (lane B589, hd-rikku-ragdoll): the ragdoll plan on every real high-detail party model (c101..c108), the FFX-2
// and wedding-dress outfit models: every bone under the skull (the rig map's Head element: face, jaw, eyes, lids,
// lashes, hair cards) rides the skull's body, so a KO'd face never swings away from its hair. The standard models
// (c001..c008) keep the plan they had before B589 (their classic rig view names no skull).
// The models come from the player's own game (never from git): the test runs only when FFXU_HD_CENSUS_DIR points at an
// import cache's chr folder holding the models and their .rig.json maps, as KoBodyCensusTests does.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    public sealed class HdRagdollCensusTests
    {
        private static readonly string[] HighDetail =
        {
            "c101", "c102", "c103", "c104", "c105", "c106", "c107", "c108",
            "x2_c001", "x2_c026", "x2_c201", "x2_c202", "c043", "c121",
        };

        private static readonly string[] Standard = { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008" };

        private static string? CensusDir()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            return string.IsNullOrEmpty(dir) || !Directory.Exists(dir) ? null : dir;
        }

        /// <summary>A model's bones and its ragdoll plan with and without B589's skull group.</summary>
        private sealed class Plans
        {
            public RagdollPlan Now = null!, Before = null!;
            public List<Transform> Bones = new();
            public List<int> Parents = new(), Elements = new();
            public int Skull = -1;
        }

        /// <summary>The model's plans: <see cref="Plans.Now"/> with its skull (<paramref name="skullElement"/>, -1 none) as the
        /// game builds it through a rig view that names <c>Head</c>, <see cref="Plans.Before"/> without (the plan before B589).</summary>
        private static IEnumerator Load(string dir, string id, int skullElement, Transform root, Action<Plans> use)
        {
            string path = Path.Combine(dir, id + ".glb");
            Assert.IsTrue(File.Exists(path), $"{id}: missing {path}");
            var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, CancellationToken.None);
            while (!load.IsCompleted) yield return null;
            Assert.IsNull(load.Exception, $"{id}: load failed: {load.Exception}");
            using var asset = load.Result!;
            var make = asset.Instantiate(root, CancellationToken.None);
            while (!make.IsCompleted) yield return null;
            Assert.IsNull(make.Exception, $"{id}: instantiate failed: {make.Exception}");
            var inst = make.Result!;
            try
            {
                var p = new Plans();
                var rests = new List<Matrix4x4>();
                new StateView3D.BoneDriver(inst).List(p.Bones, p.Parents, p.Elements, rests);
                var bind = new Matrix4x4[p.Bones.Count]; var skin = new SkinMoment[p.Bones.Count];
                Assert.IsTrue(RagdollPlan.Measure(inst, p.Bones, p.Parents, rests, bind, skin, out float size), $"{id}: measured");
                p.Skull = skullElement < 0 ? -1 : p.Elements.IndexOf(skullElement);
                p.Now = RagdollPlan.Build(p.Parents.ToArray(), bind, skin, size, new RagdollPlan.Options { Skull = p.Skull });
                p.Before = RagdollPlan.Build(p.Parents.ToArray(), bind, skin, size);
                use(p);
            }
            finally { UnityEngine.Object.DestroyImmediate(inst.Root); }
        }

        /// <summary>
        /// Every bone under the skull of every high-detail and outfit model is on the skull's body (the face bone of
        /// c107 was its own limb before B589), and the skull's body is not a limb middle swinging off a short stub.
        /// </summary>
        [UnityTest]
        public IEnumerator EveryHighDetailPartRidesTheSkullsBody()
        {
            string? dir = CensusDir();
            if (dir == null) Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c101..c108 and the outfit models");
            var root = new GameObject("HdRagdollCensus");
            var problems = new List<string>();
            var report = new StringBuilder();
            int checkedModels = 0;
            try
            {
                foreach (string id in HighDetail)
                {
                    var map = RigMap.Parse(File.ReadAllText(Path.Combine(dir!, id + ".rig.json")), out string error);
                    Assert.IsNotNull(map, $"{id}: rig map: {error}");
                    Assert.IsTrue(map!.TryBone(CanonicalRig.Head, out var head), $"{id}: rig map has no Head");
                    yield return Load(dir!, id, head.Element, root.transform, p =>
                    {
                        int skull = p.Skull;
                        if (skull < 0) { problems.Add($"{id}: no bone drives Head element {head.Element}"); return; }
                        int under = 0, apart = 0, apartBefore = 0;
                        var names = new List<string>();
                        for (int i = 0; i < p.Bones.Count; i++)
                        {
                            int k = i;
                            while (k >= 0 && k != skull) k = p.Parents[k];
                            if (k != skull || i == skull) continue;
                            under++;
                            if (p.Before.BodyOf[i] != p.Before.BodyOf[skull]) apartBefore++;
                            if (p.Now.BodyOf[i] == p.Now.BodyOf[skull]) continue;
                            apart++;
                            if (names.Count < 8) names.Add(p.Bones[i].name);
                        }
                        report.Append(FormattableString.Invariant(
                            $"{id}: {p.Bones.Count} bones, {p.Now.Bodies.Length} bodies (before B589 {p.Before.Bodies.Length}); ")
                            ).Append(FormattableString.Invariant(
                            $"skull {p.Bones[skull].name} {p.Now.Bodies[p.Now.BodyOf[skull]].Joint}, {under} bones under it, ")
                            ).Append(FormattableString.Invariant($"{apart} on another body (before B589 {apartBefore})\n"));
                        if (apart > 0) problems.Add($"{id}: {apart} bone(s) under the skull on another body: {string.Join(", ", names)}");
                        if (p.Now.Bodies.Length < 8) problems.Add($"{id}: only {p.Now.Bodies.Length} bodies");
                    });
                    checkedModels++;
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            TestContext.WriteLine(report.ToString());
            Debug.Log("hd ragdoll census:\n" + report);
            Assert.IsEmpty(problems, string.Join("\n", problems));
            Assert.AreEqual(HighDetail.Length, checkedModels);
        }

        /// <summary>
        /// The standard models' plans are the same bodies they were before B589: their battle rig view (classic) names no
        /// <c>Head</c>, so <see cref="RagdollModels.OptionsFor"/> gives no skull and the plan is built as before.
        /// </summary>
        [UnityTest]
        public IEnumerator StandardModelsKeepTheirPlans()
        {
            string? dir = CensusDir();
            if (dir == null) Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001..c008");
            var root = new GameObject("HdRagdollCensusStandard");
            var problems = new List<string>();
            int checkedModels = 0;
            try
            {
                foreach (string id in Standard)
                {
                    yield return Load(dir!, id, -1, root.transform, p =>
                    {
                        var view = new Runtime.Animation.ClassicRigView(p.Bones[0].root.gameObject);
                        var options = RagdollModels.OptionsFor(view, p.Bones);
                        if (options.Skull != -1) problems.Add($"{id}: the classic view names a skull ({options.Skull})");
                        if (!p.Now.BodyOf.SequenceEqual(p.Before.BodyOf) || p.Now.Bodies.Length != p.Before.Bodies.Length)
                            problems.Add($"{id}: {p.Before.Bodies.Length} -> {p.Now.Bodies.Length} bodies");
                    });
                    checkedModels++;
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            Assert.IsEmpty(problems, string.Join("\n", problems));
            Assert.AreEqual(Standard.Length, checkedModels);
        }
    }
}
