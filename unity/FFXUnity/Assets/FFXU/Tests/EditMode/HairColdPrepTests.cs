// FFXU (lane B246, hair-cold-prep): hair prepared on a worker. The same meshes as the synchronous path, one job per
// variant, and no solving on the main thread. Needs the real party models (FFXU_HD_CENSUS_DIR).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HairAsset = FFXU.Runtime.ClassicLibrary.Asset;
using Instance = FFXU.Runtime.ClassicLibrary.Instance;

namespace FFXU.Tests.EditMode
{
    public class HairColdPrepTests
    {
        /// <summary>The six models whose hair is rebuilt: (model, the low-detail model it stands in for when swapped, or null).
        /// A model whose hair is not rebuilt keeps the base-mesh path (lane B246) and is not compared here.</summary>
        private static readonly (string Model, string? Low)[] Rebuilt =
        {
            ("c002", null), ("c007", null), ("c004", null),
            ("c102", "c002"), ("c107", "c007"), ("c104", "c004"),
        };

        private static string CensusDir()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_HD_CENSUS_DIR to an import cache chr folder holding c001..c007 and c101..c107");
            return dir!;
        }

        private static IEnumerator Until(Task task)
        {
            for (int guard = 0; !task.IsCompleted; guard++)
            {
                if (guard > 200000) Assert.Fail("never completed");
                yield return null;
            }
            Assert.IsNull(task.Exception, $"failed: {task.Exception}");
        }

        private static void Release(Instance instance)
        {
            instance.DisposeCloth();
            UnityEngine.Object.DestroyImmediate(instance.Root);
        }

        /// <summary>The old path, on the instance that is its reference: every variant at once, as before this lane.</summary>
        private static bool Synchronous(Instance instance, bool smooth)
        {
            HairAsset.ForceSyncHairForTest = true;
            try { return instance.SyncDetailMeshes(smooth); }
            finally { HairAsset.ForceSyncHairForTest = false; }
        }

        /// <summary>The mesh a part's renderer draws: a skinned mesh's, or a mesh filter's.</summary>
        private static Mesh? MeshOf(UnityEngine.Renderer renderer) =>
            renderer is SkinnedMeshRenderer skin ? skin.sharedMesh : renderer.TryGetComponent<MeshFilter>(out var filter) ? filter.sharedMesh : null;

        private static void Same<T>(T[] a, T[] b, string what)
        {
            Assert.AreEqual(a.Length, b.Length, what + " count");
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], $"{what}[{i}]");
        }

        /// <summary>Everything a mesh is: compared exactly, since both paths run the same arithmetic.</summary>
        private static void SameMesh(Mesh a, Mesh b, string what)
        {
            Assert.AreEqual(a.name, b.name, what + " name");
            Assert.AreEqual(a.vertexCount, b.vertexCount, what + " vertices");
            Assert.AreEqual(a.subMeshCount, b.subMeshCount, what + " submeshes");
            Assert.AreEqual(a.indexFormat, b.indexFormat, what + " index format");
            Same(a.vertices, b.vertices, what + " position");
            Same(a.normals, b.normals, what + " normal");
            Same(a.tangents, b.tangents, what + " tangent");
            Same(a.colors32, b.colors32, what + " colour");
            Same(a.boneWeights, b.boneWeights, what + " weights");
            Same(a.bindposes, b.bindposes, what + " bindposes");
            var ua = new List<Vector4>();
            var ub = new List<Vector4>();
            for (int ch = 0; ch < 8; ch++)
            {
                ua.Clear();
                ub.Clear();
                a.GetUVs(ch, ua);
                b.GetUVs(ch, ub);
                Same(ua.ToArray(), ub.ToArray(), what + " uv" + ch);
            }
            for (int s = 0; s < a.subMeshCount; s++) Same(a.GetTriangles(s), b.GetTriangles(s), $"{what} submesh {s}");
            Assert.AreEqual(a.blendShapeCount, b.blendShapeCount, what + " blend shapes");
            for (int sh = 0; sh < a.blendShapeCount; sh++)
            {
                Assert.AreEqual(a.GetBlendShapeName(sh), b.GetBlendShapeName(sh), $"{what} blend shape {sh}");
                int frames = a.GetBlendShapeFrameCount(sh);
                Assert.AreEqual(frames, b.GetBlendShapeFrameCount(sh), $"{what} blend shape {sh} frames");
                for (int fr = 0; fr < frames; fr++)
                {
                    Assert.AreEqual(a.GetBlendShapeFrameWeight(sh, fr), b.GetBlendShapeFrameWeight(sh, fr), $"{what} frame weight");
                    int count = a.vertexCount;
                    var dav = new Vector3[count]; var dan = new Vector3[count]; var dat = new Vector3[count];
                    var dbv = new Vector3[count]; var dbn = new Vector3[count]; var dbt = new Vector3[count];
                    a.GetBlendShapeFrameVertices(sh, fr, dav, dan, dat);
                    b.GetBlendShapeFrameVertices(sh, fr, dbv, dbn, dbt);
                    Same(dav, dbv, $"{what} blend shape {sh} frame {fr} delta position");
                    Same(dan, dbn, $"{what} blend shape {sh} frame {fr} delta normal");
                    Same(dat, dbt, $"{what} blend shape {sh} frame {fr} delta tangent");
                }
            }
            Assert.AreEqual(a.bounds, b.bounds, what + " bounds");
            Assert.AreEqual(a.GetVertexAttributes(), b.GetVertexAttributes(), what + " layout");
        }

        private static void SameInfo(PartyHairMeshInfo? a, PartyHairMeshInfo? b, string what)
        {
            if (a == null || b == null) { Assert.IsNull(a, what); Assert.IsNull(b, what); return; }
            Assert.AreSame(a.Profile, b.Profile, what + " profile");
            Assert.AreEqual(a.HeadUnityBone, b.HeadUnityBone, what + " head bone");
            Assert.AreEqual(a.HeadBindPose, b.HeadBindPose, what + " head bind pose");
            Assert.AreEqual(a.HeadCenterBind, b.HeadCenterBind, what + " head centre");
            Same(a.ChainRootsBind, b.ChainRootsBind, what + " chain roots");
            Same(a.ChainTipsBind, b.ChainTipsBind, what + " chain tips");
            Same(a.HairSubmeshes, b.HairSubmeshes, what + " hair submeshes");
            Assert.AreEqual(a.WeightedVertices, b.WeightedVertices, what + " weighted vertices");
        }

        /// <summary>A material as it draws: the same object, or the same clone of the same cloth shader.</summary>
        private static void SameMaterial(UnityEngine.Material? a, UnityEngine.Material? b, string what)
        {
            if (a == null || b == null) { Assert.IsNull(a, what); Assert.IsNull(b, what); return; }
            if (ReferenceEquals(a, b)) return;
            Assert.AreSame(a.shader, b.shader, what + " shader");
            Assert.AreEqual(a.renderQueue, b.renderQueue, what + " queue");
            Assert.AreEqual(a.GetShaderPassEnabled("ShadowCaster"), b.GetShaderPassEnabled("ShadowCaster"), what + " caster");
            foreach (string property in new[] { "_AlphaThreshold", "_ClothUV" })
                if (a.HasProperty(property) || b.HasProperty(property))
                    Assert.AreEqual(a.HasProperty(property) ? a.GetFloat(property) : float.NaN,
                        b.HasProperty(property) ? b.GetFloat(property) : float.NaN, $"{what} {property}");
        }

        /// <summary>Everything an instance draws, worker path against synchronous path.</summary>
        private static void SameLook(Instance worker, Instance synchronous, string what)
        {
            Assert.IsNotNull(worker.HairApplied, what + ": the worker path applied a variant");
            Assert.AreEqual(worker.Parts.Count, synchronous.Parts.Count, what + " parts");
            for (int i = 0; i < worker.Parts.Count; i++)
            {
                var pa = worker.Parts[i].Renderer;
                var pb = synchronous.Parts[i].Renderer;
                string part = $"{what} part {i} [{worker.Parts[i].Mesh.name}]";
                Assert.AreEqual(pa.GetType(), pb.GetType(), part + " renderer");
                var meshA = MeshOf(pa);
                var meshB = MeshOf(pb);
                Assert.IsNotNull(meshA, part + ": draws a mesh");
                Assert.IsNotNull(meshB, part + ": draws a mesh");
                SameMesh(meshA!, meshB!, part);
                var ma = pa.sharedMaterials;
                var mb = pb.sharedMaterials;
                Assert.AreEqual(ma.Length, mb.Length, part + " materials");
                for (int s = 0; s < ma.Length; s++) SameMaterial(ma[s], mb[s], $"{part} material {s}");
            }
            SameInfo(worker.HairInfo, synchronous.HairInfo, what + " hair info");
            if (worker.HairRenderer == null) Assert.IsNull(synchronous.HairRenderer, what + " hair renderer");
            else
            {
                var hairPart = synchronous.Parts.Find(p => p.Renderer == synchronous.HairRenderer);
                Assert.IsNotNull(hairPart, what + " hair renderer's part");
                Assert.AreSame(worker.Parts.Find(p => p.Renderer == worker.HairRenderer)!.Mesh, hairPart!.Mesh,
                    what + " hair renderer: both draw the same variant's hair mesh");
            }
            Assert.AreEqual(worker.HairDraws?.Length ?? 0, synchronous.HairDraws?.Length ?? 0, what + " sheets");
            for (int i = 0; worker.HairDraws != null && i < worker.HairDraws.Length; i++)
                Same(worker.HairDraws[i].Slots, synchronous.HairDraws![i].Slots, $"{what} sheet {i} slots");
            Assert.AreEqual(worker.AppliedSmooth, synchronous.AppliedSmooth, what + " smooth");
            Assert.AreEqual(worker.AppliedHairSurfaceSetting, synchronous.AppliedHairSurfaceSetting, what + " sheets setting");
            Assert.AreEqual(worker.Cloth.Count, synchronous.Cloth.Count, what + " cloth sheets");
            for (int i = 0; i < worker.Cloth.Count && i < synchronous.Cloth.Count; i++)
            {
                Assert.AreEqual(worker.Cloth[i].Submesh, synchronous.Cloth[i].Submesh, $"{what} cloth {i} submesh");
                Assert.AreEqual(worker.Cloth[i].DisplacementGroup != null, synchronous.Cloth[i].DisplacementGroup != null, $"{what} cloth {i} displaced");
                Assert.AreEqual(worker.Cloth[i].HairSurface, synchronous.Cloth[i].HairSurface, $"{what} cloth {i} rebuilt");
            }
            var byRendererA = new List<(string Mesh, int[] Submeshes)>();
            var byRendererB = new List<(string Mesh, int[] Submeshes)>();
            foreach (var pair in worker.HairSubmeshesByRenderer ?? new Dictionary<Renderer, int[]>())
                byRendererA.Add((pair.Key.name, pair.Value));
            foreach (var pair in synchronous.HairSubmeshesByRenderer ?? new Dictionary<Renderer, int[]>())
                byRendererB.Add((pair.Key.name, pair.Value));
            byRendererA.Sort((x, y) => string.CompareOrdinal(x.Mesh, y.Mesh));
            byRendererB.Sort((x, y) => string.CompareOrdinal(x.Mesh, y.Mesh));
            Assert.AreEqual(byRendererA.Count, byRendererB.Count, what + " renderers with hair");
            for (int i = 0; i < byRendererA.Count; i++)
            {
                Assert.AreEqual(byRendererA[i].Mesh, byRendererB[i].Mesh, $"{what} hair renderer {i}");
                Same(byRendererA[i].Submeshes, byRendererB[i].Submeshes, $"{what} hair submeshes {i}");
            }
        }

        /// <summary>Polls until <paramref name="done"/> is true: a variant asked for and not prepared yet.</summary>
        private static IEnumerator Ready(Func<bool> done)
        {
            for (int guard = 0; !done(); guard++)
            {
                if (guard > 20000) Assert.Fail("hair never ready");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator WorkerPathDrawsWhatTheSynchronousPathDraws()
        {
            string dir = CensusDir();
            var root = new GameObject("HairColdPrep");
            int cases = 0;
            try
            {
                foreach (var (model, low) in Rebuilt)
                {
                    string highPath = Path.Combine(dir, model + ".glb");
                    ClothRetargetMap? retarget = null;
                    if (low != null)
                    {
                        string lowPath = Path.Combine(dir, low + ".glb");
                        var skeleton = ModelRetarget.Build(low, lowPath, model, highPath, true, true);
                        retarget = HighDetailClothRetarget.GetOrBuild(low, lowPath, model, highPath, skeleton);
                    }
                    var load = ClassicLibrary.LoadForTestAsync(highPath, "chr", model, CancellationToken.None);
                    yield return Until(load);
                    using var asset = load.Result!;
                    Assert.IsNotNull(asset, model + ": loaded");

                    // Half the models take the worker path first, half the synchronous one: whichever made the
                    // materials and the smoothed meshes first, the other must end with the same things.
                    bool workerFirst = (cases & 1) == 0;
                    Instance? worker = null, synchronous = null;
                    try
                    {
                        for (int pass = 0; pass < 2; pass++)
                        {
                            bool workerPass = (pass == 0) == workerFirst;
                            HairAsset.ForceSyncHairForTest = !workerPass;
                            var made = asset.Instantiate(root.transform, CancellationToken.None, low != null, retarget);
                            yield return Until(made);
                            var instance = made.Result!;
                            Assert.IsNotNull(instance, $"{model}: instantiated (worker path: {workerPass})");
                            if (workerPass) worker = instance; else synchronous = instance;
                        }
                        HairAsset.ForceSyncHairForTest = false;
                        Assert.AreEqual(1, asset.HairJobsStarted, $"{model}: one job for one variant");
                        Assert.GreaterOrEqual(asset.HairPreparedCount, 1, model + ": a variant kept");
                        SameLook(worker!, synchronous!, model + " Remastered, sheets on");

                        // The setting off: another variant of the same model through the same path.
                        PartyHairSettings.SetTestOverride(false);
                        Assert.IsFalse(worker!.SyncDetailMeshes(true), model + ": sheets off is not ready at once");
                        Assert.IsTrue(Synchronous(synchronous!, true), model + ": the synchronous path applies sheets off at once");
                        yield return Ready(() => worker.SyncDetailMeshes(true));
                        SameLook(worker, synchronous, model + " sheets off");

                        // Classic: raw hands, no rebuilt sheets.
                        LiveLook.Set(true, "test");
                        PartyHairSettings.SetTestOverride(true);
                        Assert.IsFalse(worker.SyncDetailMeshes(ModelDetailSettings.SmoothHandsEnabled), model + ": Classic is not ready at once");
                        Assert.IsTrue(Synchronous(synchronous, ModelDetailSettings.SmoothHandsEnabled), model + ": the synchronous path applies Classic at once");
                        yield return Ready(() => worker.SyncDetailMeshes(ModelDetailSettings.SmoothHandsEnabled));
                        SameLook(worker, synchronous, model + " Classic");
                        cases++;
                    }
                    finally
                    {
                        HairAsset.ForceSyncHairForTest = false;
                        LiveLook.Set(false, "test");
                        PartyHairSettings.ResetForTest();
                        if (worker != null) Release(worker);
                        if (synchronous != null) Release(synchronous);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
            Assert.AreEqual(Rebuilt.Length, cases, "every model compared");
        }

        [UnityTest]
        public IEnumerator TwoRequestsForOneVariantShareOneJob()
        {
            var root = new GameObject("HairColdPrep");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var first = asset.Instantiate(root.transform, CancellationToken.None);
                var second = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(first);
                yield return Until(second);
                var a = first.Result!;
                var b = second.Result!;
                try
                {
                    Assert.AreEqual(1, asset.HairJobsAsked, "two requests for one variant ask for one job");
                    Assert.AreEqual(1, asset.HairJobsStarted, "two requests for one variant start one job");
                    Assert.IsNotNull(a.HairApplied, "the first instance has its hair");
                    Assert.AreEqual(a.HairApplied, b.HairApplied, "both draw the same variant");
                    Assert.That(ReferenceEquals(a.HairRenderer!.sharedMesh, b.HairRenderer!.sharedMesh), Is.True, "one prepared hair mesh, drawn by both");
                    Assert.IsNotNull(a.HairDraws, "the sheets are on the first");
                    Assert.IsNotNull(b.HairDraws, "and the second");

                    // A third request, and a prewarm of what is prepared: still the one job.
                    var third = asset.Instantiate(root.transform, CancellationToken.None);
                    yield return Until(third);
                    try
                    {
                        asset.PrewarmHair();
                        for (int i = 0; i < 5; i++) yield return null;
                        Assert.AreEqual(1, asset.HairJobsStarted, "a prepared variant is not prepared again");
                        Assert.AreEqual(1, asset.HairJobsAsked, "nor asked for again");
                    }
                    finally { if (third.Result != null) Release(third.Result); }
                }
                finally
                {
                    Release(a);
                    Release(b);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [UnityTest]
        public IEnumerator TheMainThreadSolvesNothing()
        {
            var root = new GameObject("HairColdPrep");
            try
            {
                // Yuna's high-detail model: the heaviest solve (weights 40 ms, pins 90 ms before this lane).
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c102.glb"), "chr", "c102", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                HairPrepCost.ResetForTest();
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    Assert.IsNotNull(instance.HairApplied, "the hair was applied");
                    Assert.IsNotNull(instance.HairDraws, "the sheets were rebuilt");
                    const double None = 1e-6;
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.WeightsRead), None, "the main thread read no weights");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.WeightsSolve), None, "the main thread solved no weights");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.WeightsWrite), None, "the main thread wrote no weights");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.DispUvs), None, "the main thread found no displacement UVs");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.Read), None, "the main thread read no sheets");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.Knots), None, "the main thread built no knots");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.Refine), None, "the main thread refined nothing");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.Mesh), None, "the main thread built no sheet mesh");
                    Assert.Less(HairPrepCost.SessionMs(HairPrepCost.Pins), None, "the main thread pinned nothing");
                    Assert.Greater(HairPrepCost.WorkerMs(HairPrepCost.WeightsSolve), 1.0, "the worker solved the weights");
                    Assert.Greater(HairPrepCost.WorkerMs(HairPrepCost.Knots), 1.0, "the worker built the knots");
                    Assert.Greater(HairPrepCost.WorkerMs(HairPrepCost.Refine), 1.0, "the worker refined the sheets");
                    Assert.Greater(HairPrepCost.WorkerMs(HairPrepCost.Pins), 1.0, "the worker pinned the roots");
                    var prepared = asset.LastHairPrepared;
                    Assert.IsNotNull(prepared, "a variant was prepared");
                    Assert.Greater(prepared!.CaptureMs, 0.0, "the main thread read the meshes");
                    Assert.Greater(prepared.UploadMs, 0.0, "the main thread wrote the meshes");
                    Assert.Greater(prepared.SolveMs + prepared.BuildMs, 1.0, "the worker's time is kept apart from the main thread's");
                }
                finally
                {
                    Release(instance);
                    HairPrepCost.ResetForTest();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
            /// <summary>Review B246: one step of <paramref name="asset"/>'s running job a frame (the pass that steps a prewarm
        /// too; every poll in the editor has the whole share), until <paramref name="done"/>.</summary>
        private static IEnumerator Poll(HairAsset asset, Func<bool> done, string what)
        {
            for (int guard = 0; !done(); guard++)
            {
                if (guard > 20000) Assert.Fail(what + ": never");
                asset.PollHair(backgroundPass: true);
                yield return null;
            }
        }

        private static void AllDestroyed(List<Mesh> meshes, string what)
        {
            Assert.IsNotEmpty(meshes, what + ": the job had made meshes");
            for (int i = 0; i < meshes.Count; i++) Assert.IsTrue(meshes[i] == null, $"{what}: mesh {i} of {meshes.Count} destroyed");
        }

        [UnityTest]
        public IEnumerator SyncingAVariantAnInstanceDrawsKeepsItsSheets()
        {
            // Review B246: the detail sync runs every frame while any actor waits; one that draws its variant already
            // keeps its sheet draws (new ones snap its hair to rest) and spends nothing.
            var root = new GameObject("HairColdPrep");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    var draws = instance.HairDraws;
                    var materials = instance.HairRenderer!.sharedMaterials;
                    Assert.IsNotNull(draws, "the sheets are on");
                    for (int i = 0; i < 3; i++)
                        Assert.IsTrue(instance.SyncDetailMeshes(ModelDetailSettings.SmoothHandsEnabled), "ready at once");
                    Assert.AreSame(draws, instance.HairDraws, "the same sheet draws: the hair keeps its motion");
                    Assert.AreSame(materials[0], instance.HairRenderer!.sharedMaterials[0], "the same materials");
                    Assert.AreEqual(1, asset.LastHairPrepared!.Uses, "drawn once, counted once");
                }
                finally { Release(instance); }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator AJobWhoseInstanceIsGoneDestroysItsMeshes()
        {
            // Review B246: an actor despawned mid-job: the job is dropped with what it made, not forgotten with it.
            var root = new GameObject("HairColdPrep");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var made = asset.Instantiate(root.transform, CancellationToken.None, waitHair: false);
                yield return Until(made);
                var instance = made.Result!;
                yield return Poll(asset, () => asset.HairJobMeshesForTest().Count > 0, "meshes written");
                var meshes = asset.HairJobMeshesForTest();
                Release(instance);
                asset.PollHair();
                AllDestroyed(meshes, "the dropped job");
                Assert.IsEmpty(asset.HairJobMeshesForTest(), "no job runs");
                for (int i = 0; i < 5; i++) { asset.PollHair(); yield return null; }
                Assert.AreEqual(0, asset.HairPreparedCount, "nothing prepared for nobody");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator APrewarmThatGivesWayStartsOverAndDrawsTheSame()
        {
            // Review B246: a begun prewarm gives way to a job an actor waits for. It is dropped with its meshes and
            // asked again, and what it prepares in the end draws as the synchronous path does.
            var root = new GameObject("HairColdPrep");
            Instance? worker = null, synchronous = null;
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                asset.PrewarmHair();
                yield return Poll(asset, () => asset.HairJobMeshesForTest().Count > 0, "prewarm meshes written");
                var meshes = asset.HairJobMeshesForTest();

                // Sheets off: another variant, and an actor waiting for it.
                PartyHairSettings.SetTestOverride(false);
                var waiting = asset.Instantiate(root.transform, CancellationToken.None, waitHair: false);
                yield return Until(waiting);
                asset.PollHair();
                AllDestroyed(meshes, "the prewarm that gave way");
                yield return Poll(asset, () => asset.HairPreparedCount >= 2, "both variants prepared");
                Release(waiting.Result!);

                PartyHairSettings.SetTestOverride(true);
                int started = asset.HairJobsStarted;
                var a = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(a);
                worker = a.Result!;
                Assert.AreEqual(started, asset.HairJobsStarted, "the prewarmed variant is drawn, not prepared again");
                HairAsset.ForceSyncHairForTest = true;
                var b = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(b);
                HairAsset.ForceSyncHairForTest = false;
                synchronous = b.Result!;
                SameLook(worker, synchronous!, "c002 prewarmed after giving way");
            }
            finally
            {
                HairAsset.ForceSyncHairForTest = false;
                PartyHairSettings.ResetForTest();
                if (worker != null) Release(worker);
                if (synchronous != null) Release(synchronous);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [UnityTest]
        public IEnumerator AVariantNobodyWaitsForAnyMoreIsNotFinished()
        {
            // Review B246: a switch mid-job (F7, the sheets setting): the actor waits for the new variant only, and
            // the old one, which nobody waits for now, is dropped instead of prepared.
            var root = new GameObject("HairColdPrep");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var made = asset.Instantiate(root.transform, CancellationToken.None, waitHair: false);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    Assert.IsNull(instance.HairApplied, "the first variant is not ready yet");
                    PartyHairSettings.SetTestOverride(false);
                    Assert.IsFalse(instance.SyncDetailMeshes(ModelDetailSettings.SmoothHandsEnabled), "the second is not ready at once");
                    yield return Poll(asset, () => instance.SyncDetailMeshes(ModelDetailSettings.SmoothHandsEnabled), "the second variant drawn");
                    for (int i = 0; i < 5; i++) { asset.PollHair(backgroundPass: true); yield return null; }
                    Assert.AreEqual(1, asset.HairPreparedCount, "only the variant still wanted was prepared");
                    Assert.IsFalse(asset.LastHairPrepared!.Variant.Sheets, "and it is the sheets-off one");
                }
                finally
                {
                    PartyHairSettings.ResetForTest();
                    Release(instance);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator PreparedVariantDropsArraysAndFirstInstanceBindingsAfterUpload()
        {
            // Lane B258 (B246 follow-up b): after upload, HairPrepared must keep only the meshes, hair submeshes,
            // primary hair metadata and rebuilt surface slot sets — never HairSource, SubdividedMeshData,
            // BlendShapeData, UV2/4/5 arrays, HairPartData, HairWeights, or the first instance's ClothView.Binding[].
            var root = new GameObject("HairDropArrays");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c102.glb"), "chr", "c102", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var first = made.Result!;
                Assert.IsNotNull(first.HairApplied, "variant prepared");
                Assert.IsNotNull(first.HairDraws, "rebuilt hair sheets attached");
                Release(first);

                var prepared = asset.LastHairPrepared;
                Assert.IsNotNull(prepared);
                var forbidden = FindForbiddenTypes(prepared!);
                Assert.IsEmpty(forbidden, "HairPrepared still retains post-upload heavy data: " + string.Join(", ", forbidden));

                // A second instance still receives the full look from the trimmed HairPrepared cache without re-running a job.
                int jobsBefore = asset.HairJobsStarted;
                var made2 = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made2);
                var second = made2.Result!;
                HairAsset.ForceSyncHairForTest = true;
                var madeSync = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(madeSync);
                HairAsset.ForceSyncHairForTest = false;
                var sync = madeSync.Result!;
                try
                {
                    Assert.AreEqual(jobsBefore, asset.HairJobsStarted, "second instance reused cached HairPrepared");
                    SameLook(second, sync, "c102 from trimmed HairPrepared");
                }
                finally
                {
                    HairAsset.ForceSyncHairForTest = false;
                    Release(second);
                    Release(sync);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static List<string> FindForbiddenTypes(object root)
        {
            var hits = new List<string>();
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var stack = new Stack<(object Obj, string Path)>();
            stack.Push((root, root.GetType().Name));
            while (stack.Count > 0)
            {
                var (obj, path) = stack.Pop();
                if (obj == null) continue;
                var t = obj.GetType();
                if (t.IsPrimitive || t == typeof(string) || t.IsEnum || typeof(UnityEngine.Object).IsAssignableFrom(t))
                    continue;
                if (!t.IsValueType && !visited.Add(obj)) continue;

                if (t == typeof(HairSource)
                    || t == typeof(HairSource.PartPlan)
                    || t == typeof(HairSource.Surface)
                    || t == typeof(HairSource.Garment)
                    || t == typeof(HairPartData)
                    || t == typeof(PartyHairMeshPrep.HairWeights)
                    || t == typeof(LoopSubdivider.SubdividedMeshData)
                    || t == typeof(LoopSubdivider.BlendShapeData)
                    || t == typeof(FFXU.Runtime.Effects.ClothView.Binding)
                    || t == typeof(Vector4[])
                    || t == typeof(Vector2[]))
                {
                    hits.Add($"{path} ({t.Name})");
                    continue;
                }

                if (obj is Array arr)
                {
                    var elem = t.GetElementType();
                    if (elem != null && !elem.IsPrimitive && elem != typeof(string) && !typeof(UnityEngine.Object).IsAssignableFrom(elem))
                    {
                        for (int i = 0; i < arr.Length; i++)
                        {
                            var v = arr.GetValue(i);
                            if (v != null) stack.Push((v, $"{path}[{i}]"));
                        }
                    }
                    continue;
                }

                const System.Reflection.BindingFlags Flags =
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                for (var cur = t; cur != null && cur != typeof(object); cur = cur.BaseType)
                {
                    foreach (var f in cur.GetFields(Flags))
                    {
                        var v = f.GetValue(obj);
                        if (v != null) stack.Push((v, $"{path}.{f.Name}"));
                    }
                }
            }
            return hits;
        }

        private sealed class ReferenceEqualityComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceEqualityComparer Instance = new();
            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
        }

        [UnityTest]
        public IEnumerator ASettingsChangeThatKeepsTheVariantIsSyncedOnce()
        {
            // Review B258: an instance that already draws its variant must still take the new look and settings
            // stamps, or StageDetailSync.NeedsSync stays true and every stage syncs it every frame from then on.
            var root = new GameObject("HairColdPrep");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    Assert.IsNotNull(instance.HairApplied, "the hair was applied");
                    Assert.IsFalse(StageDetailSync.NeedsSync(instance), "current after the first apply");
                    var draws = instance.HairDraws;
                    ModelDetailSettings.NotifyChanged();
                    Assert.IsTrue(StageDetailSync.NeedsSync(instance), "a settings revision asks for a sync");
                    Assert.IsTrue(StageDetailSync.Sync(instance, out bool swapped), "the same variant is ready at once");
                    Assert.IsFalse(swapped, "nothing swapped: the variant is the same");
                    Assert.AreSame(draws, instance.HairDraws, "the sheets are kept");
                    Assert.IsFalse(StageDetailSync.NeedsSync(instance), "one sync makes it current again");
                }
                finally { Release(instance); }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator ADrapedVariantHangsItsGarmentsAfterAnUndrapedOne()
        {
            // Review B258: the drape turns cloth strips before the garment hang reads them, so an undraped variant's
            // "nothing to change" must not skip the hang of a draped one. Undraped first, then draped, on the worker
            // path; the draped one must draw what the synchronous path draws.
            var root = new GameObject("HairColdPrep");
            int compared = 0;
            try
            {
                foreach (string model in new[] { "c001", "c002", "c003", "c004", "c005", "c006", "c007" })
                {
                    var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), model + ".glb"), "chr", model, CancellationToken.None);
                    yield return Until(load);
                    using var asset = load.Result!;
                    Instance? plain = null, draped = null, synchronous = null;
                    try
                    {
                        var made = asset.Instantiate(root.transform, CancellationToken.None, drapeCloth: false);
                        yield return Until(made);
                        plain = made.Result!;
                        made = asset.Instantiate(root.transform, CancellationToken.None, drapeCloth: true);
                        yield return Until(made);
                        draped = made.Result!;
                        if (draped.HairApplied == null) continue;
                        HairAsset.ForceSyncHairForTest = true;
                        made = asset.Instantiate(root.transform, CancellationToken.None, drapeCloth: true);
                        yield return Until(made);
                        HairAsset.ForceSyncHairForTest = false;
                        synchronous = made.Result!;
                        SameLook(draped, synchronous, model + " draped after undraped");
                        compared++;
                    }
                    finally
                    {
                        HairAsset.ForceSyncHairForTest = false;
                        if (plain != null) Release(plain);
                        if (draped != null) Release(draped);
                        if (synchronous != null) Release(synchronous);
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            Assert.GreaterOrEqual(compared, 3, "most party models compared");
        }

        [UnityTest]
        public IEnumerator StagesSwapInDetailMeshesWhenHairJobFinishesAfterOpen()
        {
            // Lane B258 (B246 follow-up c): PartyPickerStage, LoadingView, SpoilsModelStage and EnemyModelPreview
            // must all swap in detail meshes via StageDetailSync when a hair job finishes after the stage opened
            // (for example after a load wait timed out).
            string c002 = Path.Combine(CensusDir(), "c002.glb");
            var root = new GameObject("StageDetailSyncTest");
            try
            {
                // 1. PartyPickerStage
                {
                    var load = ClassicLibrary.LoadForTestAsync(c002, "chr", "c002", CancellationToken.None);
                    yield return Until(load);
                    using var asset = load.Result!;
                    var made = asset.Instantiate(root.transform, CancellationToken.None, drapeCloth: true, waitHair: false);
                    yield return Until(made);
                    var inst = made.Result!;
                    var stage = new FFXU.Runtime.UI.PartyPicker.PartyPickerStage();
                    try
                    {
                        stage.StageMemberForTest("c002", inst);
                        Assert.IsNull(inst.HairApplied, "PartyPickerStage: starts plain when hair job not finished");
                        yield return Poll(asset, () => asset.HairPreparedCount >= 1, "PartyPickerStage hair job finished");
                        stage.Tick(null, null);
                        Assert.IsNotNull(inst.HairApplied, "PartyPickerStage: Tick swapped in prepared hair");
                        Assert.IsNotNull(inst.HairDraws, "PartyPickerStage: hair sheets attached");
                    }
                    finally { stage.Dispose(); if (inst.Root != null) Release(inst); }
                }

                // 2. LoadingView
                {
                    var load = ClassicLibrary.LoadForTestAsync(c002, "chr", "c002", CancellationToken.None);
                    yield return Until(load);
                    using var asset = load.Result!;
                    var made = asset.Instantiate(root.transform, CancellationToken.None, waitHair: false);
                    yield return Until(made);
                    var inst = made.Result!;
                    var view = new FFXU.Runtime.Setup.LoadingView(new UnityEngine.UIElements.VisualElement());
                    var memory = new FFXU.Runtime.Setup.ShowcaseMemory();
                    try
                    {
                        view.StageForTest(inst, 100.0);
                        Assert.IsNull(inst.HairApplied, "LoadingView: starts plain when hair job not finished");
                        yield return Poll(asset, () => asset.HairPreparedCount >= 1, "LoadingView hair job finished");
                        view.Tick(waiting: true, now: 100.0, library: null, memory: memory, immediate: true);
                        Assert.IsNotNull(inst.HairApplied, "LoadingView: Tick swapped in prepared hair");
                        Assert.IsNotNull(inst.HairDraws, "LoadingView: hair sheets attached");
                    }
                    finally { view.Dispose(); if (inst.Root != null) Release(inst); }
                }

                // 3. SpoilsModelStage
                {
                    var load = ClassicLibrary.LoadForTestAsync(c002, "chr", "c002", CancellationToken.None);
                    yield return Until(load);
                    using var asset = load.Result!;
                    var made = asset.Instantiate(root.transform, CancellationToken.None, waitHair: false);
                    yield return Until(made);
                    var inst = made.Result!;
                    var spoils = new FFXU.Runtime.UI.Battle.SpoilsModelStage();
                    try
                    {
                        spoils.StageSlotForTest(inst, "c002");
                        Assert.IsNull(inst.HairApplied, "SpoilsModelStage: starts plain when hair job not finished");
                        yield return Poll(asset, () => asset.HairPreparedCount >= 1, "SpoilsModelStage hair job finished");
                        spoils.Tick(0.016f, null, open: true);
                        Assert.IsNotNull(inst.HairApplied, "SpoilsModelStage: Tick swapped in prepared hair");
                        Assert.IsNotNull(inst.HairDraws, "SpoilsModelStage: hair sheets attached");
                    }
                    finally { spoils.Dispose(); if (inst.Root != null) Release(inst); }
                }

                // 4. EnemyModelPreview
                {
                    var load = ClassicLibrary.LoadForTestAsync(c002, "chr", "c002", CancellationToken.None);
                    yield return Until(load);
                    using var asset = load.Result!;
                    var made = asset.Instantiate(root.transform, CancellationToken.None, waitHair: false);
                    yield return Until(made);
                    var inst = made.Result!;
                    var preview = new FFXU.Runtime.DebugTools.EnemyModelPreview();
                    try
                    {
                        preview.StageModelForTest(inst, "c002");
                        Assert.IsNull(inst.HairApplied, "EnemyModelPreview: starts plain when hair job not finished");
                        yield return Poll(asset, () => asset.HairPreparedCount >= 1, "EnemyModelPreview hair job finished");
                        preview.Tick(0.016f, null, open: true);
                        Assert.IsNotNull(inst.HairApplied, "EnemyModelPreview: Tick swapped in prepared hair");
                        Assert.IsNotNull(inst.HairDraws, "EnemyModelPreview: hair sheets attached");
                    }
                    finally { preview.Dispose(); if (inst.Root != null) Release(inst); }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator AFailedHairJobRetriesOnceAndRecovers()
        {
            // Lane B257: one worker exception logs once and retries on the next request instead of caching plain for the session.
            var root = new GameObject("HairColdPrep");
            int calls = 0, warnings = 0;
            void OnLog(string msg, string _, LogType type)
            {
                if (type == LogType.Warning && msg.Contains("ffx hair prep: c002", StringComparison.Ordinal)) warnings++;
            }
            Application.logMessageReceived += OnLog;
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                HairAsset.HairWorkerHookForTest = (_, solve) =>
                {
                    if (solve && Interlocked.Increment(ref calls) == 1)
                        throw new InvalidOperationException("injected transient hair failure");
                };
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("ffx hair prep: c002 .*failed \\(injected transient hair failure\\)"));
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    Assert.AreEqual(2, asset.HairJobsStarted, "failed first attempt retried once");
                    Assert.AreEqual(1, warnings, "exception logged once");
                    Assert.IsNotNull(instance.HairApplied, "variant applied after retry");
                    Assert.IsNotNull(instance.HairDraws, "hair sheets recovered instead of staying plain");
                }
                finally { Release(instance); }
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                HairAsset.HairWorkerHookForTest = null;
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [UnityTest]
        public IEnumerator ATwiceFailedHairJobCachesPlainAndLogsOnce()
        {
            // Lane B257: a persistent worker exception logs once, retries once, then caches plain for the session.
            var root = new GameObject("HairColdPrep");
            int warnings = 0;
            void OnLog(string msg, string _, LogType type)
            {
                if (type == LogType.Warning && msg.Contains("ffx hair prep: c002", StringComparison.Ordinal)) warnings++;
            }
            Application.logMessageReceived += OnLog;
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(Path.Combine(CensusDir(), "c002.glb"), "chr", "c002", CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                HairAsset.HairWorkerHookForTest = (_, solve) =>
                {
                    if (solve) throw new InvalidOperationException("injected persistent hair failure");
                };
                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("ffx hair prep: c002 .*failed \\(injected persistent hair failure\\)"));
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    Assert.AreEqual(2, asset.HairJobsStarted, "initial attempt plus one bounded retry");
                    Assert.AreEqual(1, warnings, "exception logged only once across initial failure and retry");
                    Assert.AreEqual(1, asset.HairPreparedCount, "cached plain after exhausting retries");
                    Assert.IsNotNull(instance.HairApplied, "plain fallback applied");
                    Assert.IsNull(instance.HairDraws, "plain fallback draws no rebuilt hair sheets");

                    // Further requests draw the cached plain fallback without retrying again.
                    var second = asset.Instantiate(root.transform, CancellationToken.None);
                    yield return Until(second);
                    try
                    {
                        Assert.AreEqual(2, asset.HairJobsStarted, "no third job after plain fallback is cached");
                        Assert.AreEqual(1, warnings, "still logged only once");
                    }
                    finally { if (second.Result != null) Release(second.Result); }
                }
                finally { Release(instance); }
            }
            finally
            {
                Application.logMessageReceived -= OnLog;
                HairAsset.HairWorkerHookForTest = null;
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
