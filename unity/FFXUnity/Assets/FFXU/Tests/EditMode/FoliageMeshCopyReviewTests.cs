// FFXU (lane B215, skip-nits; its review): EditMode tests for FoliageMeshCopy on layouts the five measured rooms
// do not use, and for the two engine rules a cancelled set-up relies on.
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FFXU.Runtime.Looks.Foliage;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Tests.EditMode
{
    public sealed class FoliageMeshCopyReviewTests
    {
        private const int Vertices = 259;

        // One interleaved stream as a quantized glTF (KHR_mesh_quantization) gives one: a normal as four signed
        // bytes, a colour as four unsigned bytes, texture coordinates as half floats and as unsigned shorts.
        [StructLayout(LayoutKind.Sequential)]
        private struct Quantized
        {
            public Vector3 Position;
            public sbyte Nx, Ny, Nz, Nw;
            public Color32 Colour;
            public ushort U, V;
            public ushort U1, V1;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Place
        {
            public Vector3 Position;
            public float U;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Block
        {
            public Vector3 Position;
            public Vector3 Normal;
            public Color32 Colour;
        }

        // The engine takes an attribute only when its size is a multiple of four bytes, so one with fewer components
        // than the value read from it is a Float32 one: here a normal of two, a colour of three and of one, a place of two.
        [StructLayout(LayoutKind.Sequential)]
        private struct Flat
        {
            public Vector3 Position;
            public Vector2 Normal;
            public Vector3 Colour;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Tint
        {
            public Vector3 Position;
            public float R;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Spot
        {
            public Vector2 Position;
        }

        private static Mesh Indexed(Mesh mesh, ushort[] indices)
        {
            mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt16);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Length);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, indices.Length, MeshTopology.Triangles), MeshUpdateFlags.DontValidateIndices);
            return mesh;
        }

        private static Mesh QuantizedMesh()
        {
            var data = new Quantized[Vertices];
            uint seed = 99u;
            for (int i = 0; i < Vertices; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                float a = (seed & 0xFFFF) / 65535f, b = ((seed >> 16) & 0xFFFF) / 65535f;
                var n = new Vector3(a - .5f, 1f, b - .5f).normalized;
                data[i] = new Quantized
                {
                    Position = new Vector3(i * .5f - 60f, a * 30f, b * 12f),
                    Nx = (sbyte)Math.Round(n.x * 127), Ny = (sbyte)Math.Round(n.y * 127), Nz = (sbyte)Math.Round(n.z * 127), Nw = 0,
                    Colour = new Color32((byte)(i * 7), (byte)(i * 3), (byte)(255 - i * 5), (byte)(i * 11)),
                    U = Mathf.FloatToHalf(a * 31.5f), V = Mathf.FloatToHalf(-b * 7.25f),
                    U1 = (ushort)(i * 1003), V1 = (ushort)(65535 - i * 97),
                };
            }
            var mesh = new Mesh { name = "FoliageMeshCopy review quantized" };
            mesh.SetVertexBufferParams(Vertices, new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 2),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.UNorm16, 2),
            });
            mesh.SetVertexBufferData(data, 0, 0, Vertices, 0, MeshUpdateFlags.DontValidateIndices);
            var indices = new ushort[Vertices / 3 * 3];
            for (int i = 0; i < indices.Length; i++) indices[i] = (ushort)((i * 5 + 1) % Vertices);
            return Indexed(mesh, indices);
        }

        /// <summary>One component of texture coordinate: the bytes after it in the stream belong to no attribute.</summary>
        private static Mesh PlaceMesh()
        {
            var data = new Place[Vertices];
            uint seed = 5u;
            for (int i = 0; i < Vertices; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                data[i] = new Place { Position = new Vector3(i, 0f, (seed & 0xFF) * .1f), U = (i % 13) / 12f };
            }
            var mesh = new Mesh { name = "FoliageMeshCopy review one coordinate" };
            mesh.SetVertexBufferParams(Vertices, new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 1),
            });
            mesh.SetVertexBufferData(data, 0, 0, Vertices, 0, MeshUpdateFlags.DontValidateIndices);
            var indices = new ushort[Vertices / 3 * 3];
            for (int i = 0; i < indices.Length; i++) indices[i] = (ushort)((i * 7 + 3) % Vertices);
            return Indexed(mesh, indices);
        }

        /// <summary>Three blocks of vertices behind one another, 32-bit indices, every submesh's index buffer counted from its own first vertex.</summary>
        private static Mesh BlockMesh()
        {
            var data = new Block[Vertices];
            uint seed = 17u;
            for (int i = 0; i < Vertices; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                float a = (seed & 0xFFFF) / 65535f, b = ((seed >> 16) & 0xFFFF) / 65535f;
                data[i] = new Block
                {
                    Position = new Vector3(i * 2f, a * 50f, b * 20f),
                    Normal = new Vector3(a - .5f, 1f, b - .5f),
                    Colour = new Color32((byte)(i * 7), (byte)(i * 3), (byte)(255 - i * 5), (byte)(i * 11)),
                };
            }
            var mesh = new Mesh { name = "FoliageMeshCopy review blocks", indexFormat = IndexFormat.UInt32 };
            mesh.SetVertexBufferParams(Vertices, new[]
            {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            });
            mesh.SetVertexBufferData(data, 0, 0, Vertices, 0, MeshUpdateFlags.DontValidateIndices);
            int[] sizes = { 6, 250, 3 };
            int total = 0;
            foreach (int size in sizes) total += size / 3 * 3;
            int indexStart = 0, baseVertex = 0, written = 0;
            var indices = new uint[total];
            var subs = new SubMeshDescriptor[sizes.Length];
            for (int s = 0; s < sizes.Length; s++)
            {
                int count = sizes[s] / 3 * 3;
                for (int k = 0; k < count; k++) indices[written++] = (uint)((k * 2 + s) % sizes[s]);
                subs[s] = new SubMeshDescriptor(indexStart, count, MeshTopology.Triangles)
                {
                    baseVertex = baseVertex, firstVertex = baseVertex, vertexCount = sizes[s],
                };
                indexStart += count;
                baseVertex += sizes[s];
            }
            mesh.SetIndexBufferParams(written, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, written);
            mesh.subMeshCount = sizes.Length;
            for (int s = 0; s < sizes.Length; s++) mesh.SetSubMesh(s, subs[s], MeshUpdateFlags.DontValidateIndices);
            return mesh;
        }

        private static void WithMesh(Func<Mesh> build, Action<Mesh> check)
        {
            var mesh = build();
            try { check(mesh); }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }

        private static byte Shade(int i, int component) => (byte)(i * (29 + component * 3));

        private static T[] Fill<T>(Vector3[] places, Func<Vector3, int, T> vertex)
        {
            var data = new T[places.Length];
            for (int i = 0; i < places.Length; i++) data[i] = vertex(places[i], i);
            return data;
        }

        /// <summary>A mesh of the given Float32 attributes, one with fewer components than the value the copy reads.</summary>
        private static Mesh ShortMesh<T>(string name, VertexAttributeDescriptor[] attributes, Func<Vector3[], T[]> vertices)
            where T : struct
        {
            var places = new Vector3[Vertices];
            uint seed = 23u;
            for (int i = 0; i < Vertices; i++)
            {
                seed = seed * 1664525u + 1013904223u;
                places[i] = new Vector3(i * 1.5f, (seed & 0xFF) * .1f, (i % 7) * 2f);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertexBufferParams(Vertices, attributes);
            mesh.SetVertexBufferData(vertices(places), 0, 0, Vertices, 0, MeshUpdateFlags.DontValidateIndices);
            var indices = new ushort[Vertices / 3 * 3];
            for (int i = 0; i < indices.Length; i++) indices[i] = (ushort)((i * 7 + 3) % Vertices);
            return Indexed(mesh, indices);
        }

        /// <summary>
        /// The worker's copy, checked against the Mesh API's value for value (a signed byte being within one float step).
        /// </summary>
        private static FoliageMeshCopy SameAsTheMeshApi(Mesh mesh)
        {
            var reference = Reference(mesh);
            Assert.That(reference.Vertices.Length, Is.EqualTo(Vertices), "the engine lays the stream out as declared");
            var copy = WorkerCopy(mesh);
            Assert.That(copy.Vertices, Is.EqualTo(reference.Vertices), "vertices " + First(copy.Vertices, reference.Vertices, V3));
            Assert.That(copy.Colours, Is.EqualTo(reference.Colours), "colours " + First(copy.Colours, reference.Colours, C4));
            Assert.That(copy.Uv0, Is.EqualTo(reference.Uv0), "uv0 " + First(copy.Uv0, reference.Uv0, V2));
            Assert.That(copy.Uv1, Is.EqualTo(reference.Uv1), "uv1 " + First(copy.Uv1, reference.Uv1, V2));
            Assert.That(NormalsAgainstTheMeshApi(copy, reference), Does.EndWith(", 0 further"),
                "normals " + First(copy.Normals, reference.Normals, V3));
            return copy;
        }

        private static FoliageMeshCopy Reference(Mesh mesh)
        {
            var reference = new FoliageMeshCopy();
            FoliageMeshCopy.ReadOnMainThread(mesh, reference);
            return reference;
        }

        /// <summary>
        /// The set-up's order: the snapshot on the main thread, the copy on the worker, the release on the main
        /// thread. A read that throws is reported with its own message, not as a copy that never happened.
        /// </summary>
        private static FoliageMeshCopy WorkerCopy(Mesh mesh)
        {
            var copy = new FoliageMeshCopy();
            Assert.That(copy.Take(mesh), Is.True, "triangles: the worker can copy it");
            var read = Task.Run(() => copy.Read());
            try { Assert.That(read.Wait(TimeSpan.FromSeconds(30)), Is.True, "the worker ended"); }
            finally { copy.Release(); }
            Assert.That(read.IsFaulted, Is.False, "the worker's read threw: " + read.Exception?.GetBaseException().Message);
            Assert.That(copy.ByWorker, Is.True, "the worker read the whole snapshot");
            return copy;
        }

        private static string V3(Vector3 v) => FormattableString.Invariant($"({v.x:R}, {v.y:R}, {v.z:R})");
        private static string V2(Vector2 v) => FormattableString.Invariant($"({v.x:R}, {v.y:R})");
        private static string C4(Color c) => FormattableString.Invariant($"({c.r:R}, {c.g:R}, {c.b:R}, {c.a:R})");

        /// <summary>How many values of the two arrays differ and the first pair, every digit shown.</summary>
        private static string First<T>(T[] copy, T[] api, Func<T, string> show)
        {
            if (copy.Length != api.Length) return $"lengths {copy.Length} against {api.Length}";
            int all = 0;
            for (int i = 0; i < copy.Length; i++) if (!Equals(copy[i], api[i])) all++;
            for (int i = 0; i < copy.Length; i++)
                if (!Equals(copy[i], api[i]))
                    return $"{all} differ, the first at {i}: the worker's {show(copy[i])}, the Mesh API's {show(api[i])}";
            return "no difference";
        }

        /// <summary>Every array side by side, with where each differs first.</summary>
        private static string Report(FoliageMeshCopy copy, FoliageMeshCopy reference) => string.Join("; ",
            "vertices " + First(copy.Vertices, reference.Vertices, V3),
            "normals " + First(copy.Normals, reference.Normals, V3),
            "uv0 " + First(copy.Uv0, reference.Uv0, V2),
            "uv1 " + First(copy.Uv1, reference.Uv1, V2),
            "colours " + First(copy.Colours, reference.Colours, C4));

        /// <summary>
        /// The signed-byte normals of the quantized mesh, where the copy and the Mesh API are one float step apart
        /// (1.5e-8 at most, for a value under 1): how many, how many lie further than that step, and the first of those.
        /// </summary>
        private static string NormalsAgainstTheMeshApi(FoliageMeshCopy copy, FoliageMeshCopy reference)
        {
            if (copy.Normals.Length != reference.Normals.Length) return $"lengths {copy.Normals.Length} against {reference.Normals.Length}";
            int step = 0, far = 0, firstFar = -1;
            for (int i = 0; i < copy.Normals.Length; i++)
            {
                var a = copy.Normals[i];
                var b = reference.Normals[i];
                if (a.x == b.x && a.y == b.y && a.z == b.z) continue;
                step++;
                float d = Mathf.Max(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y), Mathf.Abs(a.z - b.z));
                if (d > 1.2e-7f)
                {
                    far++;
                    if (firstFar < 0) firstFar = i;
                }
            }
            string text = $"{step} one step apart, {far} further";
            if (firstFar < 0) return text;
            return text + $", the first at {firstFar}: the worker's {V3(copy.Normals[firstFar])}, the Mesh API's {V3(reference.Normals[firstFar])}";
        }

        /// <summary>
        /// A quantized layout (signed-byte normals, byte colours, half and unsigned-short coordinates in one stream,
        /// 16-bit indices): every array is the Mesh API's, except that the signed-byte normals are one float step
        /// from it where the engine's rounding of 1/127 and the exact quotient part.
        /// </summary>
        [Test]
        public void AWorkerCopyIsTheMeshApiSCopyOfAQuantizedMesh()
        {
            WithMesh(QuantizedMesh, mesh =>
            {
                var reference = Reference(mesh);
                Assert.That(reference.Vertices.Length, Is.EqualTo(Vertices), "the engine lays the stream out as declared");
                Assert.That(reference.Normals[1].y, Is.Not.EqualTo(reference.Normals[0].y), "the normals are not all one value");
                Assert.That(reference.Uv0[1].x, Is.Not.EqualTo(reference.Uv0[0].x), "the half-float coordinates decode");
                Assert.That(reference.Uv0[3].y, Is.LessThan(0f), "a negative half decodes with its sign");
                Assert.That(reference.Uv1[2].y, Is.Not.EqualTo(reference.Uv1[1].y), "the unsigned-short coordinates decode");
                Assert.That(reference.Colours[7].b, Is.EqualTo((255 - 7 * 5) / 255f));
                var copy = WorkerCopy(mesh);
                Assert.That(copy.SubmeshTris[0], Is.EqualTo(reference.SubmeshTris[0]));
                Assert.That(copy.Vertices, Is.EqualTo(reference.Vertices));
                Assert.That(copy.Uv0, Is.EqualTo(reference.Uv0));
                Assert.That(copy.Uv1, Is.EqualTo(reference.Uv1));
                Assert.That(copy.Colours, Is.EqualTo(reference.Colours));
                // Mesh.normals multiplies a signed byte by the float nearest 1/127; the copy divides by 127. The two are
                // one float step apart for 12 of the 136 bytes this mesh has, and never further.
                Assert.That(NormalsAgainstTheMeshApi(copy, reference), Is.EqualTo("52 one step apart, 0 further"),
                    "a count that moved means the engine's rounding of a signed byte did");
                Assert.That(reference.Normals[5].z, Is.EqualTo(18f * (1f / 127f)), "Mesh.normals: the byte 18 as the engine gives it");
                Assert.That(copy.Normals[5].z, Is.EqualTo(18f / 127f), "the copy: the byte 18 as the exact quotient");
            });
        }

        [Test]
        public void AWorkerCopyAddsTheBaseVertexOfWideIndices()
        {
            WithMesh(BlockMesh, mesh =>
            {
                var reference = Reference(mesh);
                Assert.That(reference.SubmeshTris.Length, Is.EqualTo(3));
                Assert.That(reference.SubmeshTris[0], Is.EqualTo(new[] { 0, 2, 4, 0, 2, 4 }));
                Assert.That(reference.SubmeshTris[1][0], Is.EqualTo(6 + 1), "the second submesh's index 1 lies 6 vertices in");
                Assert.That(reference.SubmeshTris[2], Is.EqualTo(new[] { 256 + 2, 256 + 1, 256 + 0 }), "Mesh.GetTriangles adds baseVertex 256");
                Assert.That(reference.Colours[1].g, Is.EqualTo(3 / 255f));
                var copy = WorkerCopy(mesh);
                for (int s = 0; s < 3; s++) Assert.That(copy.SubmeshTris[s], Is.EqualTo(reference.SubmeshTris[s]), $"submesh {s}");
                Assert.That(copy.CountDifferences(reference), Is.Zero, Report(copy, reference));
            });
        }

        /// <summary>
        /// A texture coordinate with one component (the review's find): the worker used to read a second one, which
        /// belongs to no attribute: the next attribute's bytes, or past the end of the stream on the last vertex,
        /// where it threw and the room lost its foliage. Mesh.uv gives 0 for a component the attribute has not.
        /// </summary>
        [Test]
        public void AWorkerCopyReadsOnlyTheComponentsAnAttributeHas()
        {
            WithMesh(PlaceMesh, mesh =>
            {
                var reference = Reference(mesh);
                Assert.That(reference.Vertices.Length, Is.EqualTo(Vertices), "the engine lays the stream out as declared");
                Assert.That(reference.Uv0.Length, Is.EqualTo(Vertices));
                Assert.That(reference.Uv0[5].x, Is.EqualTo(5 / 12f).Within(1e-6f), "Mesh.uv gives the one component");
                var copy = WorkerCopy(mesh);
                Assert.That(copy.CountDifferences(reference), Is.Zero, Report(copy, reference)
                    + "; Mesh.uv of the last vertex, by the Mesh API: " + V2(reference.Uv0[258]));
                Assert.That(copy.Uv0[258], Is.EqualTo(new Vector2(11 / 12f, 0f)), "the last vertex: nothing is read past the stream");
            });
        }

        /// <summary>
        /// An attribute with fewer components than the value read from it, as far as the engine lays one out (a
        /// texture coordinate of one is the test above): a normal of two, a colour of three without its alpha, a
        /// colour of one. The copy gives the component that is not there what the Mesh API does.
        /// </summary>
        [Test]
        public void AWorkerCopyGivesAMissingColourOrNormalComponentWhatTheMeshApiDoes()
        {
            WithMesh(() => ShortMesh("FoliageMeshCopy review normal of two, colour of three",
                new[]
                {
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 2),
                    new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 3),
                },
                p => Fill(p, (place, i) => new Flat
                {
                    Position = place,
                    Normal = new Vector2((i % 9) / 8f - .5f, 1f - (i % 5) * .1f),
                    Colour = new Vector3(Shade(i, 0) / 255f, Shade(i, 1) / 255f, Shade(i, 2) / 255f),
                })),
                mesh =>
                {
                    var copy = SameAsTheMeshApi(mesh);
                    Assert.That(copy.Colours[5], Is.EqualTo(new Color(Shade(5, 0) / 255f, Shade(5, 1) / 255f, Shade(5, 2) / 255f, 0f)),
                        "a colour without alpha has none: Mesh.colors gives 0 (the first version gave 1)");
                    Assert.That(copy.Normals[5], Is.EqualTo(new Vector3(5f / 8f - .5f, 1f, 0f)), "a normal of two reads with no third component");
                });
            WithMesh(() => ShortMesh("FoliageMeshCopy review colour of one",
                new[]
                {
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 1),
                },
                p => Fill(p, (place, i) => new Tint { Position = place, R = Shade(i, 0) / 255f })),
                mesh => SameAsTheMeshApi(mesh));
        }

        /// <summary>A place of two components: the third is 0, as Mesh.vertices gives it.</summary>
        [Test]
        public void AWorkerCopyReadsAPlaceOfTwoComponentsAsTheMeshApiDoes()
        {
            WithMesh(() => ShortMesh("FoliageMeshCopy review place of two",
                new[] { new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 2) },
                p => Fill(p, (place, i) => new Spot { Position = new Vector2(place.x, place.y) })),
                mesh =>
                {
                    var copy = SameAsTheMeshApi(mesh);
                    Assert.That(copy.Vertices[5], Is.EqualTo(new Vector3(5 * 1.5f, copy.Vertices[5].y, 0f)), "no third component");
                });
        }

        /// <summary>The snapshot is the mesh as it was when taken: a mesh written to meanwhile does not reach the copy.</summary>
        [Test]
        public void ASnapshotIsTheMeshAsItWasWhenTaken()
        {
            WithMesh(BlockMesh, mesh =>
            {
                var reference = Reference(mesh);
                var copy = new FoliageMeshCopy();
                Assert.That(copy.Take(mesh), Is.True);
                var moved = new Vector3[Vertices];
                for (int i = 0; i < Vertices; i++) moved[i] = reference.Vertices[i] + Vector3.one * 1000f;
                mesh.SetVertices(moved);
                try { Task.Run(() => copy.Read()).GetAwaiter().GetResult(); }
                finally { copy.Release(); }
                Assert.That(mesh.vertices[10], Is.EqualTo(moved[10]), "the mesh itself changed");
                Assert.That(copy.CountDifferences(reference), Is.Zero, Report(copy, reference));
            });
        }

        /// <summary>
        /// A cancelled set-up keeps its snapshots until its worker has ended, and by then the room's meshes may be
        /// gone (two room changes in a moment): the snapshot is the engine's copy, not the mesh's buffers.
        /// </summary>
        [Test]
        public void ASnapshotOutlivesItsMesh()
        {
            var mesh = BlockMesh();
            try
            {
                var reference = Reference(mesh);
                var copy = new FoliageMeshCopy();
                Assert.That(copy.Take(mesh), Is.True);
                UnityEngine.Object.DestroyImmediate(mesh);
                Assert.That(mesh == null, Is.True, "the mesh is gone");
                var read = Task.Run(() => copy.Read());
                Assert.That(read.Wait(TimeSpan.FromSeconds(30)), Is.True, "the worker ended");
                copy.Release();
                Assert.That(read.IsFaulted, Is.False, "the worker's read threw: " + read.Exception?.GetBaseException().Message);
                Assert.That(copy.ByWorker, Is.True);
                Assert.That(copy.CountDifferences(reference), Is.Zero, Report(copy, reference));
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }
    }
}
