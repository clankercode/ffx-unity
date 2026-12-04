// FFXU (lane R1): the effect mesh holds one capture at a time, whatever the last one held.
using System.Collections.Generic;
using FFXU.Runtime.Effects;
using NUnit.Framework;
using UnityEngine;

public sealed class EffectMeshUploadTests
{
    // quads in a row from x = at, in arrays with room to spare (as a capture's arrays have)
    private static (Vector3[] Positions, Color[] Colours, Vector2[] Uvs, int[] Indices) Quads(int quads, float at)
    {
        var positions = new Vector3[64]; var colours = new Color[64]; var uvs = new Vector2[64]; var indices = new int[96];
        for (int q = 0; q < quads; q++)
        {
            for (int k = 0; k < 4; k++)
            {
                positions[4 * q + k] = new Vector3(at + q + (k & 1), k >> 1, 0);
                colours[4 * q + k] = Color.white; uvs[4 * q + k] = new Vector2(k & 1, k >> 1);
            }
            int[] quad = { 0, 2, 1, 1, 2, 3 };
            for (int k = 0; k < 6; k++) indices[6 * q + k] = 4 * q + quad[k];
        }
        return (positions, colours, uvs, indices);
    }

    [Test]
    public void MixedCaptureKeepsLineAndTriangleSubmeshes()
    {
        var mesh = new Mesh();
        try
        {
            var data = Quads(2, 10);
            var parts = new List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)>
            {
                (null, 0, 0, 6, MeshTopology.Triangles),
                (null, 0, 6, 2, MeshTopology.Lines),
            };
            EffectDrawView.Upload(mesh, data.Positions, data.Colours, data.Uvs, 8, data.Indices, parts);
            Assert.That(mesh.GetTopology(0), Is.EqualTo(MeshTopology.Triangles));
            Assert.That(mesh.GetTopology(1), Is.EqualTo(MeshTopology.Lines));
            Assert.That(mesh.GetIndices(1), Is.EqualTo(new[] { 4, 6 }));
        }
        finally { Object.DestroyImmediate(mesh); }
    }

    [Test]
    public void ASmallerCaptureReplacesABiggerOneWhole()
    {
        var mesh = new Mesh();
        try
        {
            var parts = new List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> { (null, 0, 0, 6, MeshTopology.Triangles), (null, 0, 6, 12, MeshTopology.Triangles) };
            var big = Quads(3, 10);
            EffectDrawView.Upload(mesh, big.Positions, big.Colours, big.Uvs, 12, big.Indices, parts);
            Assert.That(mesh.vertexCount, Is.EqualTo(12));
            Assert.That(mesh.subMeshCount, Is.EqualTo(2));

            // the next capture has fewer vertices than the last one's triangles name: Unity refuses such a vertex
            // upload while those triangles are still in the mesh, and the old quads would be drawn again
            parts.Clear(); parts.Add((null, 0, 0, 6, MeshTopology.Triangles));
            var small = Quads(1, 500);
            EffectDrawView.Upload(mesh, small.Positions, small.Colours, small.Uvs, 4, small.Indices, parts);
            Assert.That(mesh.vertexCount, Is.EqualTo(4), "the last capture's vertices are gone");
            Assert.That(mesh.subMeshCount, Is.EqualTo(1));
            var vertices = mesh.vertices;
            var indices = mesh.GetIndices(0);
            Assert.That(indices, Has.Length.EqualTo(6));
            foreach (int i in indices) Assert.That(vertices[i].x, Is.GreaterThanOrEqualTo(500), "a triangle of the last capture");

            // and a bigger one again
            parts.Clear(); parts.Add((null, 0, 0, 12, MeshTopology.Triangles));
            EffectDrawView.Upload(mesh, big.Positions, big.Colours, big.Uvs, 8, big.Indices, parts);
            Assert.That(mesh.vertexCount, Is.EqualTo(8));
            Assert.That(mesh.GetIndices(0), Has.Length.EqualTo(12));
        }
        finally { Object.DestroyImmediate(mesh); }
    }
}
