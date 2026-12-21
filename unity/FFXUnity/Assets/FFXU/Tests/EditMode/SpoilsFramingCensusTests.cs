// FFXU (lane B590, spoils-model-blank): every party weapon and armour model (chr/wep w001..w098) staged on the results
// screen's 3D spoils stage fills its tile. The owner's Devastator (Rikku, Calm Lands, model w061) showed small and
// off-centre in its tile; this is the guard that a model staged as these are is framed whole.
// The models come from the player's own game (never from git): the test runs only when FFXU_SPOILS_CENSUS_DIR (or
// FFXU_HD_CENSUS_DIR) points at an import cache's chr folder holding wNNN.glb (`ffx-import --out DIR chr w001 ...`).
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using FFXU.Runtime;
using FFXU.Runtime.UI.Battle;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace FFXU.Tests.EditMode
{
    public sealed class SpoilsFramingCensusTests
    {
        /// <summary>
        /// The drawn model's widest side as a share of the tile, at its smallest over a turn. The stage frames each
        /// model on the sphere round it, so nothing leaves the tile as it spins: a flat ring or shield seen edge-on
        /// fills less (armour w076-w089 measured 0.39-0.44), weapons 0.47-0.74. The owner's tile held its model at about 0.16 by this measure.
        /// </summary>
        internal const float MinFill = 0.35f;
        /// <summary>At most this share of the drawn points may fall outside the tile, at any angle of the turn.</summary>
        internal const float MaxOutside = 0.02f;

        internal readonly struct Framing
        {
            public readonly float Fill, Outside, CentreOffset;
            public Framing(float fill, float outside, float centreOffset) { Fill = fill; Outside = outside; CentreOffset = centreOffset; }
        }

        /// <summary>
        /// Where <paramref name="model"/>'s meshes are drawn now (skinned ones as skinned by their bones), seen through
        /// <paramref name="view"/>/<paramref name="projection"/>: the widest side of what is on the tile (a share of it,
        /// 1 = edge to edge), the share of points off it, and how far the drawn box's centre sits from the tile's.
        /// </summary>
        internal static Framing Measure(ClassicLibrary.Instance model, Matrix4x4 view, Matrix4x4 projection)
        {
            var vp = projection * view;
            var baked = new Mesh();
            var verts = new List<Vector3>();
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            int total = 0, outside = 0;
            try
            {
                foreach (var part in model.Parts)
                {
                    if (part.Renderer == null || part.Mesh == null || !part.Renderer.enabled
                        || !part.Renderer.gameObject.activeInHierarchy) continue;
                    Matrix4x4 toWorld;
                    if (part.Renderer is SkinnedMeshRenderer skin)
                    {
                        skin.BakeMesh(baked, false);
                        baked.GetVertices(verts);
                        toWorld = skin.transform.localToWorldMatrix;
                    }
                    else
                    {
                        part.Mesh.GetVertices(verts);
                        toWorld = part.Renderer.transform.localToWorldMatrix;
                    }
                    var m = vp * toWorld;
                    for (int i = 0; i < verts.Count; i++)
                    {
                        Vector4 c = m * new Vector4(verts[i].x, verts[i].y, verts[i].z, 1f);
                        if (c.w <= 1e-6f) { outside++; total++; continue; }
                        float x = c.x / c.w, y = c.y / c.w;
                        total++;
                        if (x < -1f || x > 1f || y < -1f || y > 1f) outside++;
                        minX = Mathf.Min(minX, Mathf.Clamp(x, -1f, 1f)); maxX = Mathf.Max(maxX, Mathf.Clamp(x, -1f, 1f));
                        minY = Mathf.Min(minY, Mathf.Clamp(y, -1f, 1f)); maxY = Mathf.Max(maxY, Mathf.Clamp(y, -1f, 1f));
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(baked); }
            if (total == 0) return new Framing(0f, 1f, 1f);
            float fill = Mathf.Max(maxX - minX, maxY - minY) * 0.5f;
            float off = Mathf.Max(Mathf.Abs((minX + maxX) * 0.5f), Mathf.Abs((minY + maxY) * 0.5f));
            return new Framing(fill, outside / (float)total, off);
        }

        [UnityTest]
        public IEnumerator EverySpoilModelFillsItsTileThroughATurn()
        {
            string? dir = Environment.GetEnvironmentVariable("FFXU_SPOILS_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir)) dir = Environment.GetEnvironmentVariable("FFXU_HD_CENSUS_DIR");
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
                Assert.Ignore("set FFXU_SPOILS_CENSUS_DIR to an import cache's chr folder holding w001..w098 (ffx-import chr)");
            var root = new GameObject("SpoilsFramingCensus");
            var problems = new List<string>();
            var report = new StringBuilder();
            int checkedModels = 0;
            try
            {
                for (int n = 1; n <= SpoilsModelResolver.ArmorModelMax; n++)
                {
                    string id = "w" + n.ToString("000");
                    string path = Path.Combine(dir!, id + ".glb");
                    if (!File.Exists(path)) continue; // ids the game's archive does not hold
                    var load = ClassicLibrary.LoadForTestAsync(path, "chr", id, CancellationToken.None);
                    while (!load.IsCompleted) yield return null;
                    Assert.IsNull(load.Exception, $"{id}: load failed: {load.Exception}");
                    using var asset = load.Result!;
                    var make = asset.Instantiate(root.transform, CancellationToken.None);
                    while (!make.IsCompleted) yield return null;
                    Assert.IsNull(make.Exception, $"{id}: instantiate failed: {make.Exception}");
                    var inst = make.Result!;
                    var stage = new SpoilsModelStage();
                    try
                    {
                        stage.StageSlotForTest(inst, id, isArmor: n >= SpoilsModelResolver.ArmorModelMin);
                        if (!stage.SlotCameraForTest(0, out var view, out var projection, out var pivot) || pivot == null)
                        {
                            problems.Add($"{id}: not staged");
                            continue;
                        }
                        int skinned = 0;
                        foreach (var p in inst.Parts) if (p.Renderer is SkinnedMeshRenderer) skinned++;
                        float worstFill = float.MaxValue, worstOut = 0f, worstOff = 0f;
                        for (int a = 0; a < 8; a++)
                        {
                            pivot.localRotation = Quaternion.Euler(0f, a * 45f, 0f);
                            var f = Measure(inst, view, projection);
                            worstFill = Mathf.Min(worstFill, f.Fill);
                            worstOut = Mathf.Max(worstOut, f.Outside);
                            worstOff = Mathf.Max(worstOff, f.CentreOffset);
                        }
                        report.Append(FormattableString.Invariant(
                            $"{id}: {inst.Parts.Count} part(s), {skinned} skinned; smallest fill {worstFill:F2}, most outside {worstOut:P1}, centre off {worstOff:F2}\n"));
                        if (worstFill < MinFill) problems.Add(FormattableString.Invariant($"{id}: fills {worstFill:F2} of its tile (min {MinFill})"));
                        if (worstOut > MaxOutside) problems.Add(FormattableString.Invariant($"{id}: {worstOut:P1} of it off the tile"));
                        checkedModels++;
                    }
                    finally
                    {
                        stage.Dispose();
                        if (inst.Root != null) UnityEngine.Object.DestroyImmediate(inst.Root);
                    }
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            TestContext.WriteLine(report.ToString());
            Debug.Log("spoils framing census:\n" + report);
            Assert.That(checkedModels, Is.GreaterThan(0), "no wNNN.glb in " + dir);
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }
    }
}
