// FFXU (lane B215, skip-nits): EditMode tests for FoliageMeshCopy, the worker's copy of a room mesh.
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public sealed class FoliageMeshCopyTests
    {
        // The layout the room meshes use, in Unity's own attribute order (it rearranges any other and logs that):
        // one interleaved stream, a colour packed as bytes between the floats.
        [StructLayout(LayoutKind.Sequential)]
        private struct Packed
        {
            public Vector3 Position;
            public Vector3 Normal;
            public Vector4 Tangent;
            public Color32 Colour;
            public Vector2 Uv0;
            public Vector2 Uv1;
        }

        // A second layout: the shape in stream 0, packed colours and texture coordinates in stream 1.
        [StructLayout(LayoutKind.Sequential)]
        private struct Shape
        {
            public Vector3 Position;
            public Vector3 Normal;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PackedExtra
        {
            public ushort R, G, B, A, U, V;
        }

        private const int Vertices = 257;

        private static Packed[] PackedVertices()
        {
            var vertices = new Packed[Vertices];
            uint seed = 12345u;
            for (int i = 0; i < Vertices; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                float a = (seed & 0xFFFF) / 65535f, b = ((seed >> 16) & 0xFFFF) / 65535f;
                vertices[i] = new Packed
                {
                    Position = new Vector3(i * 0.25f - 30f, a * 40f, b * 9f),
                    Normal = new Vector3(a - .5f, 1f, b - .5f).normalized,
                    Tangent = new Vector4(1f, 0f, 0f, 1f),
                    Colour = new Color32((byte)(i * 7), (byte)(i * 3), (byte)(255 - i * 5), (byte)(i * 11)),
                    Uv0 = new Vector2(a * 31.5f, b * 7.25f),
                    Uv1 = new Vector2(a, -b),
                };
            }
            return vertices;
        }

        /// <summary>Two triangle submeshes, every value the vertex shader would get distinct from its neighbours.</summary>
        private static Mesh PackedMesh(bool wideIndices, MeshTopology topology = MeshTopology.Triangles)
        {
            var mesh = new Mesh { name = "FoliageMeshCopy test", indexFormat = wideIndices ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertexBufferParams(Vertices, new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2),
            });
            mesh.SetVertexBufferData(PackedVertices(), 0, 0, Vertices, 0, MeshUpdateFlags.DontValidateIndices);
            // 5 triangles in the first submesh, 4 in the second: the last index is above 255, so a wide index cannot
            // be narrowed by mistake
            int[] first = { 0, 1, 2, 3, 250, 251, 252, 253, 4, 5, 6, 7, 8, 9, 10 };
            int[] second = { 200, 201, 256, 12, 13, 14, 15, 16, 17, 18, 19, 20 };
            int total = first.Length + second.Length;
            if (wideIndices)
            {
                var indices = new uint[total];
                for (int i = 0; i < total; i++) indices[i] = (uint)(i < first.Length ? first[i] : second[i - first.Length]);
                mesh.SetIndexBufferParams(total, IndexFormat.UInt32);
                mesh.SetIndexBufferData(indices, 0, 0, total);
            }
            else
            {
                var indices = new ushort[total];
                for (int i = 0; i < total; i++) indices[i] = (ushort)(i < first.Length ? first[i] : second[i - first.Length]);
                mesh.SetIndexBufferParams(total, IndexFormat.UInt16);
                mesh.SetIndexBufferData(indices, 0, 0, total);
            }
            mesh.subMeshCount = 2;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, first.Length, topology), MeshUpdateFlags.DontValidateIndices);
            mesh.SetSubMesh(1, new SubMeshDescriptor(first.Length, second.Length, topology), MeshUpdateFlags.DontValidateIndices);
            return mesh;
        }

        private static Mesh TwoStreamMesh()
        {
            var shape = new Shape[Vertices];
            var extra = new PackedExtra[Vertices];
            uint seed = 777u;
            for (int i = 0; i < Vertices; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                shape[i] = new Shape { Position = new Vector3(i, (seed & 0xFF) * .1f, 0f), Normal = new Vector3(0f, 1f, 0f) };
                extra[i] = new PackedExtra
                {
                    R = (ushort)(i * 1003), G = (ushort)(i * 37), B = (ushort)(i * 5077), A = 65535,
                    U = (ushort)(i * 251), V = (ushort)(65535 - i * 97),
                };
            }
            var mesh = new Mesh { name = "FoliageMeshCopy two streams" };
            mesh.SetVertexBufferParams(Vertices, new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 0),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm16, 4, 1),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UNorm16, 2, 1),
            });
            mesh.SetVertexBufferData(shape, 0, 0, Vertices, 0, MeshUpdateFlags.DontValidateIndices);
            mesh.SetVertexBufferData(extra, 0, 0, Vertices, 1, MeshUpdateFlags.DontValidateIndices);
            mesh.SetIndexBufferParams(12, IndexFormat.UInt16);
            mesh.SetIndexBufferData(new ushort[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }, 0, 0, 12);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, 12, MeshTopology.Triangles), MeshUpdateFlags.DontValidateIndices);
            return mesh;
        }

        /// <summary>Runs <paramref name="check"/> on the mesh <paramref name="build"/> makes, then destroys it (a Mesh is not IDisposable).</summary>
        private static void WithMesh(Func<Mesh> build, Action<Mesh> check)
        {
            var mesh = build();
            try { check(mesh); }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        /// <summary>
        /// Takes the snapshot on the test's (main) thread and reads it on a worker thread as the set-up does. The
        /// snapshot is left for the main thread: the test releases it.
        /// </summary>
        private static FoliageMeshCopy WorkerCopy(Mesh mesh)
        {
            var copy = new FoliageMeshCopy();
            Assert.That(copy.Take(mesh), Is.True, "the mesh is triangles, so the worker can copy it");
            Assert.That(copy.HasSnapshot, Is.True);
            Task.Run(() => copy.Read()).GetAwaiter().GetResult();
            Assert.That(copy.ByWorker, Is.True);
            Assert.That(copy.HasSnapshot, Is.True, "only the main thread releases the snapshot");
            copy.Release();
            Assert.That(copy.HasSnapshot, Is.False);
            return copy;
        }

        private static FoliageMeshCopy Reference(Mesh mesh)
        {
            var reference = new FoliageMeshCopy();
            FoliageMeshCopy.ReadOnMainThread(mesh, reference);
            return reference;
        }

        [Test]
        public void AWorkerCopyIsTheMeshApiSCopyOfAPackedMesh()
        {
            foreach (bool wide in new[] { false, true })
            {
                bool thirtyTwoBit = wide;
                WithMesh(() => PackedMesh(thirtyTwoBit), mesh =>
                {
                    var copy = WorkerCopy(mesh);
                    var reference = Reference(mesh);
                    Assert.That(reference.Vertices.Length, Is.EqualTo(Vertices));
                    Assert.That(reference.SubmeshTris.Length, Is.EqualTo(2));
                    Assert.That(reference.SubmeshTris[1], Is.EqualTo(new[] { 200, 201, 256, 12, 13, 14, 15, 16, 17, 18, 19, 20 }));
                    Assert.That(copy.CountDifferences(reference), Is.Zero, thirtyTwoBit ? "32-bit indices" : "16-bit indices");
                });
            }
        }

        [Test]
        public void AWorkerCopyReadsASecondStreamAndPackedValues()
        {
            WithMesh(TwoStreamMesh, mesh =>
            {
                var copy = WorkerCopy(mesh);
                var reference = Reference(mesh);
                Assert.That(reference.Uv0[1].x, Is.GreaterThan(reference.Uv0[0].x), "the coordinates are not all one value");
                Assert.That(reference.Colours[1].g, Is.Not.EqualTo(reference.Colours[0].g));
                Assert.That(reference.Colours[5].a, Is.EqualTo(1f).Within(1e-6f));
                Assert.That(copy.CountDifferences(reference), Is.Zero);
            });
        }

        [Test]
        public void AMeshWithoutNormalsOrColoursGivesEmptyArrays()
        {
            WithMesh(() =>
            {
                var mesh = new Mesh { name = "FoliageMeshCopy bare" };
                mesh.SetVertices(new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) });
                mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                return mesh;
            }, mesh =>
            {
                var copy = WorkerCopy(mesh);
                var reference = Reference(mesh);
                Assert.That(reference.Normals, Is.Empty);
                Assert.That(reference.Colours, Is.Empty);
                Assert.That(copy.Vertices, Is.EqualTo(reference.Vertices));
                Assert.That(copy.SubmeshTris[0], Is.EqualTo(new[] { 0, 1, 2 }));
                Assert.That(copy.CountDifferences(reference), Is.Zero);
            });
        }

        [Test]
        public void AMeshThatIsNotTrianglesIsLeftToTheMainThread()
        {
            WithMesh(() => PackedMesh(false, MeshTopology.Quads), mesh =>
            {
                var copy = new FoliageMeshCopy();
                Assert.That(copy.Take(mesh), Is.False, "only Mesh.GetTriangles turns quads into triangles");
                Assert.That(copy.HasSnapshot, Is.False, "nothing is held for a mesh the worker cannot copy");
            });
        }

        [Test]
        public void ASnapshotNobodyReadIsReleasedOnce()
        {
            WithMesh(() => PackedMesh(false), mesh =>
            {
                var copy = new FoliageMeshCopy();
                Assert.That(copy.Take(mesh), Is.True);
                copy.Release();
                Assert.That(copy.HasSnapshot, Is.False);
                Assert.DoesNotThrow(() => copy.Release());
                Assert.Throws<InvalidOperationException>(() => copy.Read());
                Assert.That(copy.ByWorker, Is.False);
            });
        }

        /// <summary>
        /// The engine's rule that shapes the set-up: a snapshot is released on the main thread only (one the worker
        /// threw at is gone too, so the test leaves it alone after that).
        /// </summary>
        [Test]
        public void AWorkerThreadCannotReleaseASnapshot()
        {
            WithMesh(() => PackedMesh(false), mesh =>
            {
                var copy = new FoliageMeshCopy();
                Assert.That(copy.Take(mesh), Is.True);
                Assert.That(() => Task.Run(() => copy.Release()).GetAwaiter().GetResult(),
                    Throws.TypeOf<UnityEngine.UnityException>().With.Message.Contains("main thread"));
            });
        }

        [Test]
        public void CountingDifferencesSeesOneChangedValue()
        {
            WithMesh(() => PackedMesh(false), mesh =>
            {
                var copy = WorkerCopy(mesh);
                var reference = Reference(mesh);
                copy.Colours[3] = new Color(copy.Colours[3].r, copy.Colours[3].g + 1f / 255f, copy.Colours[3].b, copy.Colours[3].a);
                Assert.That(copy.CountDifferences(reference), Is.EqualTo(1));
                copy.SubmeshTris[1] = new[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
                Assert.That(copy.CountDifferences(reference), Is.EqualTo(13));
            });
        }

        [Test]
        public void TheLayoutIsNamedForTheLog()
        {
            WithMesh(TwoStreamMesh, mesh =>
            {
                var copy = new FoliageMeshCopy();
                Assert.That(copy.Take(mesh), Is.True);
                Assert.That(copy.Describe(), Does.StartWith("Position Float32x3 @s0, Normal Float32x3 @s0, Color UNorm16x4 @s1, TexCoord0 UNorm16x2 @s1; 257 vertices, 16-bit indices"));
                copy.Release();
            });
        }
    }
}
