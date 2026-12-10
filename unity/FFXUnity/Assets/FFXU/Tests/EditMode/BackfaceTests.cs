// Lane B174 (owner bug 2026-12-09): no model shows its inside. Code-built meshes face outward; character materials take
// the game's own face culling.
using System.Collections.Generic;
using FFXU.Runtime;
using FFXU.Runtime.Animation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests
{
    /// <summary>Winding checks for meshes FFXU builds in code (front faces are Unity's: Cross(b - a, c - a) out).</summary>
    public static class MeshWinding
    {
        /// <summary>
        /// The triangles of submesh <paramref name="sub"/> whose front face points against their vertex normals (the face
        /// Cull Back keeps is then the inside). Degenerate triangles (a sphere's poles) are skipped.
        /// </summary>
        public static List<int> InwardTriangles(Mesh mesh, int sub)
        {
            var v = mesh.vertices; var n = mesh.normals; var t = mesh.GetTriangles(sub);
            var bad = new List<int>();
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                var face = Vector3.Cross(b - a, c - a);
                if (face.sqrMagnitude < 1e-14f) continue;
                if (Vector3.Dot(face, n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) <= 0) bad.Add(i / 3);
            }
            return bad;
        }

        /// <summary>Submesh <paramref name="sub"/>'s signed volume: positive when its closed parts face outward.</summary>
        public static float SignedVolume(Mesh mesh, int sub)
        {
            var v = mesh.vertices; var t = mesh.GetTriangles(sub);
            double sum = 0;
            for (int i = 0; i < t.Length; i += 3)
                sum += Vector3.Dot(v[t[i]], Vector3.Cross(v[t[i + 1]], v[t[i + 2]]));
            return (float)(sum / 6);
        }
    }

    public sealed class StandInWindingTests
    {
        [Test]
        public void EveryStandInTriangleFacesOutward()
        {
            var mesh = StandInHumanoid.MeshForCheck();
            try
            {
                Assert.That(mesh.subMeshCount, Is.EqualTo(2));
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var bad = MeshWinding.InwardTriangles(mesh, s);
                    Assert.That(bad, Is.Empty, $"submesh {s}: {bad.Count} triangles face inward (first {(bad.Count > 0 ? bad[0] : -1)})");
                    Assert.That(MeshWinding.SignedVolume(mesh, s), Is.GreaterThan(0f), $"submesh {s} turned inside out");
                }
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void TheCheckCatchesAnInsideOutMesh()
        {
            var mesh = StandInHumanoid.MeshForCheck();
            try
            {
                var t = mesh.GetTriangles(1);
                for (int i = 0; i < t.Length; i += 3) (t[i + 1], t[i + 2]) = (t[i + 2], t[i + 1]);
                mesh.SetTriangles(t, 1);
                Assert.That(MeshWinding.InwardTriangles(mesh, 1), Is.Not.Empty);
                Assert.That(MeshWinding.SignedVolume(mesh, 1), Is.LessThan(0f));
            }
            finally { Object.DestroyImmediate(mesh); }
        }
    }

    public sealed class ClassicMaterialCullTests
    {
        private static MaterialExtras Extras(string switches, string pass, string cull, bool blend)
        {
            var json = "{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\","
                + "\"ffx_switches\":{" + switches + "},\"ffx_parameters\":{\"AlphaThreshold\":[0.5]},"
                + "\"ffx_passes\":[{\"pass\":\"" + pass + "\",\"cull\":\"" + cull + "\",\"front_ccw\":false,\"depth_write\":true,"
                + "\"depth_func\":\"LESS_EQUAL\"" + (blend ? ",\"blend\":{\"src\":\"SRC_ALPHA\",\"dst\":\"INV_SRC_ALPHA\"}" : "")
                + "}]}}]}";
            return GltfExtras.Parse(json).Materials[0];
        }

        private static void WithMaterial(MaterialExtras x, System.Action<Material> check)
        {
            var m = ClassicMaterials.Apply(x, null, 0, true, false);
            try { check(m); } finally { Object.DestroyImmediate(m); }
        }

        [Test]
        public void ADoubleSidedCharacterPartIsDrawnFromBothSides()
        {
            // a flan's innards (m016 material 1): DOUBLE_SIDED, the Opaque pass with cull NONE
            WithMaterial(Extras("\"DOUBLE_SIDED\":\"1\"", "Opaque", "NONE", false), m =>
            {
                Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off));
                Assert.That(m.GetFloat("_ZWrite"), Is.EqualTo(1));
                Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.Zero));
                Assert.That(m.renderQueue, Is.EqualTo(2000));
            });
        }

        [Test]
        public void ASingleSidedCharacterPartKeepsBackFaceCulling()
        {
            // the game's "cull FRONT" with clockwise front faces is Unity's Cull Back (the import's handedness flip)
            WithMaterial(Extras("", "Opaque", "FRONT", false), m => Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back)));
            WithMaterial(Extras("\"ALPHA_ENABLED\":\"1\"", "Transparent", "FRONT", true), m =>
            {
                Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back));
                // lane B225: the card is blended with its cut; the culling is still the pass's
                Assert.That(m.GetFloat("_DstBlend"), Is.EqualTo((float)BlendMode.OneMinusSrcAlpha), "a card: blended with its cut");
            });
        }

        [Test]
        public void ACharacterWithoutPassesCullsBackFaces()
        {
            var x = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreChrLitShader.fx#00\"}}]}").Materials[0];
            Assert.That(ClassicMaterials.CharacterCull(x), Is.EqualTo(CullMode.Back));
            WithMaterial(x, m => Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Back)));
        }

        [Test]
        public void MapMaterialsAreUnchanged()
        {
            // the change is for characters only: a map's double-sided pass already took its own state
            var x = GltfExtras.Parse("{\"materials\":[{\"extras\":{\"ffx_effect\":\"PS3Data/Shaders/PhyreMapShader.fx#00\","
                + "\"ffx_passes\":[{\"pass\":\"Opaque\",\"cull\":\"NONE\",\"front_ccw\":false,\"depth_write\":true}]}}]}").Materials[0];
            var m = ClassicMaterials.Apply(x, null, 0, false, false);
            try { Assert.That(m.GetFloat("_Cull"), Is.EqualTo((float)CullMode.Off)); }
            finally { Object.DestroyImmediate(m); }
        }
    }
}
