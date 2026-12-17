// FFXU (lane B514, walk-model-yuna): hair physics follows the mesh in use. Owner report 1615 (ssbt03): the FFX-2
// wedding Yuna's (c121) hair "doesn't really act like hair": her nape and side locks are cut into the hair mesh itself
// (every vertex pinned in the colours, no cloth sheet), so the hanging strands, found only on sheets, never found
// them and the locks only nodded with the head. A part whose sheets give no strand now takes them from its own hair,
// pinned where B185 holds the hair still. Synthetic cases, and the real models when FFXU_HD_CENSUS_DIR holds them.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using FFXU.Runtime;
using FFXU.Runtime.Looks.Hair;
using FFXU.Runtime.Looks.ModelDetail;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class WalkModelHairTests
    {
        private const float Radius = .84f;

        /// <summary>A strip of quads from <paramref name="from"/> along <paramref name="along"/>; B185 weight 0 on the first row
        /// (held still: the root) and growing to the tip.</summary>
        private static void Strip(List<Vector3> v, List<Vector4> w, List<int> tris, Vector3 from, Vector3 along, int rows,
            bool allStill = false)
        {
            Vector3 side = Vector3.right * .1f;
            int b = v.Count;
            for (int r = 0; r <= rows; r++)
            {
                Vector3 c = from + along * (r / (float)rows);
                float t = allStill ? 0f : r / (float)rows;
                v.Add(c - side); v.Add(c + side);
                w.Add(new Vector4(t * t, 0, 0, 0)); w.Add(new Vector4(t * t, 0, 0, 0));
            }
            for (int r = 0; r < rows; r++)
            {
                int a = b + r * 2;
                tris.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
            }
        }

        private static LoopSubdivider.SubdividedMeshData Built(List<Vector3> v, List<Vector4> w, List<int[]> subs)
        {
            var uvs = new Vector4[]?[8];
            uvs[4] = new Vector4[v.Count];
            uvs[5] = new Vector4[v.Count];
            for (int i = 0; i < v.Count; i++)
            {
                uvs[4]![i] = new Vector4(w[i].x, w[i].y, 0, 0);
                uvs[5]![i] = new Vector4(w[i].z, w[i].w, 0, 0);
            }
            var skin = new BoneWeight[v.Count];
            for (int i = 0; i < skin.Length; i++) skin[i] = new BoneWeight { boneIndex0 = 0, weight0 = 1 };
            return new LoopSubdivider.SubdividedMeshData("hair", true, v.ToArray(), new Vector3[v.Count], null, null, skin,
                new[] { Matrix4x4.identity }, uvs, subs.ToArray(), Array.Empty<LoopSubdivider.BlendShapeData>(), default);
        }

        private static HairSurface.Part Part(int vertices, int[] slots, int[] acquired)
        {
            var uvs = new Vector4[]?[8];
            var snapshot = new LoopSubdivider.MeshSnapshot("hair", new Vector3[vertices], new Vector3[vertices], new Vector4[vertices],
                new Color32[vertices], new BoneWeight[vertices], new[] { Matrix4x4.identity }, uvs, new int[slots.Length][],
                Array.Empty<LoopSubdivider.BlendShapeData>(), null, null);
            return new HairSurface.Part(snapshot, slots, new HashSet<int>(acquired));
        }

        private static PartyHairMeshInfo Info() => new PartyHairMeshInfo(PartyHairProfile.Yuna, 0, Matrix4x4.identity,
            Vector3.zero, new Vector3[4], new Vector3[4], new[] { 0 }, 0);

        [Test]
        public void ALockCutIntoTheHairMeshItselfHangsAsAStrand()
        {
            // Head centre at the origin (bind space, -Y up). The hair slot has a cap held still over the scalp and a lock
            // rooted at the nape hanging down and back; no cloth sheet at all (c121's updo).
            var v = new List<Vector3>(); var w = new List<Vector4>(); var tris = new List<int>();
            Strip(v, w, tris, new Vector3(0, -1.1f, .2f), new Vector3(0, .9f, .5f), 4, allStill: true);
            int lockStart = v.Count;
            Strip(v, w, tris, new Vector3(0, .3f, .75f), new Vector3(0, 1.4f, .9f), 6);
            var data = Built(v, w, new List<int[]> { tris.ToArray() });

            var strands = HairSurface.Strands(new[] { Part(v.Count, new[] { 0 }, Array.Empty<int>()) }, new[] { data }, Info());

            Assert.IsNotNull(strands[0], "the lock in the hair mesh hangs (it only nodded with the head before)");
            Assert.AreEqual(1, strands[0]!.Count);
            var uv4 = data.Uvs[4]!;
            for (int i = lockStart; i < v.Count; i++) Assert.AreEqual(1f, uv4[i].z, "the lock is strand 1");
            for (int i = 0; i < lockStart; i++) Assert.AreEqual(0f, uv4[i].z, "the cap stays on the scalp");
            Assert.AreEqual(0f, uv4[lockStart].x, "B185's weights are kept (the root stays held)");
        }

        [Test]
        public void HairThatAllLiesOnTheScalpMakesNoStrand()
        {
            // A cap held still everywhere, and a fringe lock from the crown along the skull: B185's offsets only.
            var v = new List<Vector3>(); var w = new List<Vector4>(); var tris = new List<int>();
            Strip(v, w, tris, new Vector3(0, -1.1f, .2f), new Vector3(0, .9f, .5f), 4, allStill: true);
            Strip(v, w, tris, new Vector3(0, -1.3f, -.3f), new Vector3(0, .9f, -.5f), 4);
            var data = Built(v, w, new List<int[]> { tris.ToArray() });

            var strands = HairSurface.Strands(new[] { Part(v.Count, new[] { 0 }, Array.Empty<int>()) }, new[] { data }, Info());

            Assert.IsNull(strands[0]);
            foreach (var uv in data.Uvs[4]!) Assert.AreEqual(0f, uv.z);
        }

        [Test]
        public void APartWhoseSheetsHangKeepsThemAndItsOwnHairStaysOnB185()
        {
            // Slot 0: own hair with a lock that would hang; slot 1: a cloth sheet (pinned by the colours) that hangs.
            // The sheet's strands are the part's; the own-hair lock is not added on top (c002, c043, c102 unchanged).
            var v = new List<Vector3>(); var w = new List<Vector4>(); var own = new List<int>(); var sheet = new List<int>();
            Strip(v, w, own, new Vector3(0, .3f, .75f), new Vector3(0, 1.4f, .9f), 6);
            int sheetStart = v.Count;
            Strip(v, w, sheet, new Vector3(.6f, .3f, .6f), new Vector3(.2f, 1.6f, .8f), 6);
            var data = Built(v, w, new List<int[]> { own.ToArray(), sheet.ToArray() });
            var colors = new Color32[v.Count];
            for (int i = 0; i < v.Count; i++) colors[i] = new Color32(255, 0, 0, 255);
            for (int i = sheetStart; i < sheetStart + 2; i++) colors[i] = new Color32(10, 0, 0, 255);
            data = new LoopSubdivider.SubdividedMeshData(data.Name, true, data.Vertices, data.Normals, null, colors, data.BoneWeights,
                data.Bindposes, data.Uvs, data.SubmeshIndices, data.BlendShapes, default);
            var uvs = new Vector4[]?[8];
            var snapshot = new LoopSubdivider.MeshSnapshot("hair", new Vector3[v.Count], new Vector3[v.Count], new Vector4[v.Count],
                colors, new BoneWeight[v.Count], new[] { Matrix4x4.identity }, uvs, new int[2][],
                Array.Empty<LoopSubdivider.BlendShapeData>(), new[] { false, true }, null);
            var part = new HairSurface.Part(snapshot, new[] { 0, 1 }, new HashSet<int> { 1 });

            var strands = HairSurface.Strands(new[] { part }, new[] { data }, Info());

            Assert.IsNotNull(strands[0]);
            Assert.AreEqual(1, strands[0]!.Count, "the sheet's strand only");
            var uv4 = data.Uvs[4]!;
            foreach (int i in own) Assert.AreEqual(0f, uv4[i].z, "the own-hair lock stays on B185's offsets");
            foreach (int i in sheet) Assert.AreEqual(1f, uv4[i].z);
        }

        // ------------------------------------------------------------------ the real models

        private static IEnumerator Until(Task task)
        {
            for (int guard = 0; !task.IsCompleted; guard++)
            {
                if (guard > 200000) Assert.Fail("never completed");
                yield return null;
            }
            Assert.IsNull(task.Exception, $"failed: {task.Exception}");
        }

        /// <summary>Hanging strands over every hair draw of <paramref name="model"/> as prepared for the field (-1: not found).</summary>
        private static IEnumerator Strands(string model, Action<int> result)
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            string path = string.IsNullOrEmpty(dir) ? "" : Path.Combine(dir!, model + ".glb");
            if (!File.Exists(path)) Assert.Ignore($"set FFXU_HD_CENSUS_DIR to an import cache chr folder holding {model}.glb");
            var root = new GameObject("WalkModelHair");
            try
            {
                var load = ClassicLibrary.LoadForTestAsync(path, "chr", model, CancellationToken.None);
                yield return Until(load);
                using var asset = load.Result!;
                var made = asset.Instantiate(root.transform, CancellationToken.None);
                yield return Until(made);
                var instance = made.Result!;
                try
                {
                    for (int f = 0; f < 4000 && instance.HairApplied == null; f++) yield return null;
                    Assert.IsNotNull(instance.HairApplied, $"{model}: hair prepared");
                    int count = 0;
                    if (instance.HairDraws != null)
                        foreach (var draw in instance.HairDraws) count += draw.Strands?.Count ?? 0;
                    result(count);
                }
                finally
                {
                    instance.DisposeCloth();
                    UnityEngine.Object.DestroyImmediate(instance.Root);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [UnityTest]
        public IEnumerator TheFfx2WeddingYunasLocksHang()
        {
            int count = -1;
            yield return Strands("c121", n => count = n);
            Assert.That(count, Is.GreaterThanOrEqualTo(3), "c121's nape and side locks are hanging strands");
        }

        [UnityTest]
        public IEnumerator ModelsWithHairSheetsKeepTheirStrands()
        {
            // Measured before this lane: c002 5, c043 5, c102 4 (strands come from their sheets, unchanged).
            foreach (var (model, expected) in new[] { ("c002", 5), ("c043", 5), ("c102", 4) })
            {
                int count = -1;
                yield return Strands(model, n => count = n);
                Assert.AreEqual(expected, count, model);
            }
        }
    }
}
