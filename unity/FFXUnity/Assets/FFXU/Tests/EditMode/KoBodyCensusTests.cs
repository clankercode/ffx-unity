// FFXU (lane B425 review, ko-body): the ragdoll plan on every real party model (classic c001..c008 and the high-detail
// c101..c108), with cloth carrying no weight against with it: every model builds a plan, and each battle model keeps its
// bodies and limbs that bend.
// The models come from the player's own game (never from git): the test runs only when FFXU_HD_CENSUS_DIR points at an
// import cache's chr folder, as ModelDetailCensusTests does.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.Battle.Ragdolls;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests
{
    public sealed class KoBodyCensusTests
    {
        private static readonly string[] Models =
            { "c001", "c002", "c003", "c004", "c005", "c006", "c007", "c008", "c101", "c102", "c103", "c104", "c105", "c106", "c107", "c108" };

        /// <summary>One plan's shape: its bodies, its bending limbs (a limb root with a limb middle under it), its stiff joints off the root.</summary>
        private sealed class Limbs
        {
            public int Bodies, Bending, StiffOffRoot;
            public string Text = "";
        }

        private static Limbs Describe(RagdollPlan plan, List<Transform> bones)
        {
            var limbs = new Limbs { Bodies = plan.Bodies.Length };
            var text = new StringBuilder();
            for (int i = 0; i < plan.Bodies.Length; i++)
            {
                var b = plan.Bodies[i];
                if (b.Joint == RagdollJoint.LimbRoot)
                    for (int k = 0; k < plan.Bodies.Length; k++)
                        if (plan.Bodies[k].Parent == i && plan.Bodies[k].Joint == RagdollJoint.LimbMiddle) { limbs.Bending++; break; }
                if (b.Joint == RagdollJoint.Trunk && b.Parent > 0) limbs.StiffOffRoot++;
                // how far the body's lead bone sits from its parent body's (a share of the model's size): a helper beside its
                // limb sits close
                float from = b.Parent < 0 ? 0 : (bones[b.Lead].position - bones[plan.Bodies[b.Parent].Lead].position).magnitude / plan.Size;
                text.Append(FormattableString.Invariant($"  {i} {bones[b.Lead].name} {b.Joint} <- {b.Parent} share {b.Share:F3} from {from:F3}\n"));
            }
            limbs.Text = text.ToString();
            return limbs;
        }

        [UnityTest]
        public IEnumerator EveryPartyModelKeepsABodyOnEachLimbWithClothWeightless()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache's chr folder holding c001..c008 and c101..c108");
            var root = new GameObject("KoBodyCensus");
            var problems = new List<string>();
            var report = new StringBuilder();
            int checkedModels = 0;
            try
            {
                foreach (string id in Models)
                {
                    string path = Path.Combine(dir!, id + ".glb");
                    if (!File.Exists(path)) { problems.Add($"{id}: missing {path}"); continue; }
                    var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, CancellationToken.None);
                    while (!load.IsCompleted) yield return null;
                    Assert.IsNull(load.Exception, $"{id}: load failed: {load.Exception}");
                    using var asset = load.Result!;
                    var make = asset.Instantiate(root.transform, CancellationToken.None);
                    while (!make.IsCompleted) yield return null;
                    Assert.IsNull(make.Exception, $"{id}: instantiate failed: {make.Exception}");
                    var inst = make.Result!;
                    try
                    {
                        var driver = new StateView3D.BoneDriver(inst);
                        var bones = new List<Transform>(); var parents = new List<int>(); var elements = new List<int>();
                        var rests = new List<Matrix4x4>();
                        driver.List(bones, parents, elements, rests);
                        int clothParts = inst.Parts.Count(p => p.ClothSubmeshes != null && p.ClothSubmeshes.Any(c => c));

                        Limbs Plan(bool cloth, out RagdollPlan plan)
                        {
                            var parts = inst.Parts.ToList();
                            if (!cloth)
                            {
                                inst.Parts.Clear();
                                foreach (var p in parts)
                                    inst.Parts.Add(new ClassicLibrary.Part(p.Renderer, p.Mesh, p.Meta, p.Node, p.Number, p.SubmeshModels, null,
                                        p.MeshIndex, p.PrimitiveIndices, p.MaterialIndices));
                            }
                            try
                            {
                                var bind = new Matrix4x4[bones.Count]; var skin = new SkinMoment[bones.Count];
                                Assert.IsTrue(RagdollPlan.Measure(inst, bones, parents, rests, bind, skin, out float size), $"{id}: measured");
                                plan = RagdollPlan.Build(parents.ToArray(), bind, skin, size);
                                return Describe(plan, bones);
                            }
                            finally
                            {
                                if (!cloth) { inst.Parts.Clear(); inst.Parts.AddRange(parts); }
                            }
                        }

                        var now = Plan(true, out var planNow);
                        var before = Plan(false, out _);
                        report.Append(FormattableString.Invariant(
                            $"{id}: {bones.Count} bones, {clothParts} part(s) with cloth; cloth weightless: {now.Bodies} bodies, "));
                        report.Append(FormattableString.Invariant(
                            $"{now.Bending} bending limbs, {now.StiffOffRoot} stiff off the root; cloth weighed: {before.Bodies} bodies, "));
                        report.Append(FormattableString.Invariant($"{before.Bending} bending limbs, {before.StiffOffRoot} stiff off the root\n"))
                            .Append(now.Text).Append("  (cloth weighed)\n").Append(before.Text);
                        // every model builds a plan (no crash on an odd rig); the battle models (c00x: the only ones that fall in
                        // battle) keep at least as many bodies with cloth weightless and at least two limbs that bend
                        if (planNow.Bodies.Length < 8) problems.Add($"{id}: only {planNow.Bodies.Length} bodies");
                        if (id.StartsWith("c00", StringComparison.Ordinal))
                        {
                            if (now.Bodies < before.Bodies) problems.Add($"{id}: bodies {before.Bodies} -> {now.Bodies} with cloth weightless");
                            if (now.Bending < 2) problems.Add($"{id}: {now.Bending} bending limbs with cloth weightless");
                        }
                        checkedModels++;
                    }
                    finally { UnityEngine.Object.DestroyImmediate(inst.Root); }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            TestContext.WriteLine(report.ToString());
            Debug.Log("ko-body census:\n" + report);
            Assert.IsEmpty(problems, string.Join("\n", problems));
            Assert.AreEqual(Models.Length, checkedModels);
        }
    }
}
