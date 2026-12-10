#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Foliage
{
    /// <summary>
    /// One mesh's data for the foliage rules (lane B215). The main thread used to copy it out of every mesh itself
    /// with Mesh.vertices and the like: 1.4 to 12.1 ms of a room's set-up, and the garbage of all those arrays. Now
    /// <see cref="Take"/> takes a read-only snapshot of the mesh's buffers on the main thread and notes the layout,
    /// and <see cref="Read"/> fills the arrays on the set-up worker, value for value as the Mesh API gives them. The
    /// snapshot is released on the main thread (<see cref="Release"/>: Unity refuses MeshDataArray.Dispose from any
    /// other thread), as soon as the worker has read it. A mesh with a submesh that is not triangles is left to
    /// <see cref="ReadOnMainThread"/>, as is every mesh with <c>--foliage-mesh-read=main</c>.
    /// <para>An attribute with fewer components than the value read (one texture coordinate, a colour without its
    /// alpha) gives 0 for the rest, as the Mesh API does; the bytes there are the next attribute's, or on the last
    /// vertex nobody's, and the first version read them and took a missing alpha as 1 (its review, lane B215).
    /// Signed-byte normals are the one value not quite value for value: Mesh.normals multiplies the byte by the float
    /// nearest 1/127 and this divides by 127, one float step apart for 12 of the 136 bytes of one test mesh. The
    /// rooms measured keep every attribute as Float32.</para>
    /// </summary>
    internal class FoliageMeshCopy
    {
        public Vector3[] Vertices = Array.Empty<Vector3>();
        public Vector3[] Normals = Array.Empty<Vector3>();
        public Vector2[] Uv0 = Array.Empty<Vector2>();
        public Vector2[] Uv1 = Array.Empty<Vector2>();
        public Color[] Colours = Array.Empty<Color>();
        public int[][] SubmeshTris = Array.Empty<int[]>();

        /// <summary>The worker's ms spent in <see cref="Read"/> (the room's log line).</summary>
        public double ReadMs;

        /// <summary>
        /// True once <see cref="Read"/> has made this copy on the worker and no longer touches the snapshot: the main
        /// thread may then release it (the check compares these copies with the Mesh API's).
        /// </summary>
        public bool ByWorker => _byWorker;
        private volatile bool _byWorker;

        private Mesh.MeshDataArray? _snapshot;
        private VertexAttributeDescriptor[] _attributes = Array.Empty<VertexAttributeDescriptor>();
        private SubMeshDescriptor[] _submeshes = Array.Empty<SubMeshDescriptor>();
        private int _vertexCount;
        private IndexFormat _indexFormat;

        /// <summary>True from <see cref="Take"/> to <see cref="Release"/>, so while a read may still use the snapshot.</summary>
        public bool HasSnapshot => _snapshot != null;

        /// <summary>
        /// Main thread. Takes the read-only snapshot and notes the layout. False, with nothing held, when the worker
        /// cannot reproduce this mesh: a submesh that is not made of triangles (only Mesh.GetTriangles turns the
        /// other shapes into triangles, and only the main thread may call it).
        /// </summary>
        public bool Take(Mesh mesh)
        {
            int subCount = mesh.subMeshCount;
            var submeshes = new SubMeshDescriptor[subCount];
            for (int i = 0; i < subCount; i++)
            {
                submeshes[i] = mesh.GetSubMesh(i);
                if (submeshes[i].topology != MeshTopology.Triangles || submeshes[i].indexCount % 3 != 0) return false;
            }
            var snapshot = Mesh.AcquireReadOnlyMeshData(mesh);
            try
            {
                _vertexCount = snapshot[0].vertexCount;
                _attributes = mesh.GetVertexAttributes();
            }
            catch
            {
                snapshot.Dispose();
                throw;
            }
            _submeshes = submeshes;
            _indexFormat = mesh.indexFormat;
            _snapshot = snapshot;
            return true;
        }

        /// <summary>
        /// Main thread. Releases the snapshot, read or not (a cancelled or failed set-up leaves some unread); a copy
        /// the worker made stays. Nothing once it is released.
        /// </summary>
        public void Release()
        {
            if (_snapshot is { } snapshot) { _snapshot = null; snapshot.Dispose(); }
        }

        /// <summary>
        /// Worker thread. Copies the snapshot into the arrays. The snapshot stays for the main thread to release
        /// (<see cref="Release"/>); if this throws or is abandoned, it was never read.
        /// </summary>
        public void Read()
        {
            var snapshot = _snapshot ?? throw new InvalidOperationException("the mesh has no snapshot to read");
            long began = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var data = snapshot[0];
                int count = _vertexCount;
                if (count > 0)
                {
                    if (data.HasVertexAttribute(VertexAttribute.Position))
                    {
                        var view = Stream(data, VertexAttribute.Position, out int stride);
                        var format = data.GetVertexAttributeFormat(VertexAttribute.Position);
                        int dimension = data.GetVertexAttributeDimension(VertexAttribute.Position);
                        int offset = data.GetVertexAttributeOffset(VertexAttribute.Position);
                        var vertices = new Vector3[count];
                        for (int i = 0; i < count; i++) vertices[i] = ReadVector3(view, i * stride + offset, format, dimension);
                        Vertices = vertices;
                    }
                    if (data.HasVertexAttribute(VertexAttribute.Normal))
                    {
                        var view = Stream(data, VertexAttribute.Normal, out int stride);
                        var format = data.GetVertexAttributeFormat(VertexAttribute.Normal);
                        int dimension = data.GetVertexAttributeDimension(VertexAttribute.Normal);
                        int offset = data.GetVertexAttributeOffset(VertexAttribute.Normal);
                        var normals = new Vector3[count];
                        for (int i = 0; i < count; i++) normals[i] = ReadVector3(view, i * stride + offset, format, dimension);
                        Normals = normals;
                    }
                    Uv0 = ReadTexCoords(data, VertexAttribute.TexCoord0, count);
                    Uv1 = ReadTexCoords(data, VertexAttribute.TexCoord1, count);
                    if (data.HasVertexAttribute(VertexAttribute.Color))
                    {
                        var view = Stream(data, VertexAttribute.Color, out int stride);
                        var format = data.GetVertexAttributeFormat(VertexAttribute.Color);
                        int dimension = data.GetVertexAttributeDimension(VertexAttribute.Color);
                        int offset = data.GetVertexAttributeOffset(VertexAttribute.Color);
                        var colours = new Color[count];
                        for (int i = 0; i < count; i++) colours[i] = ReadColour(view, i * stride + offset, format, dimension);
                        Colours = colours;
                    }
                }
                var indices = data.GetIndexData<byte>().AsReadOnlySpan();
                bool wide = _indexFormat == IndexFormat.UInt32;
                var tris = new int[_submeshes.Length][];
                for (int i = 0; i < _submeshes.Length; i++)
                {
                    var sub = _submeshes[i];
                    int n = sub.indexCount;
                    var target = new int[n];
                    // The index buffer counts a submesh's indices from the submesh's own first vertex where the mesh
                    // gives it one (SubMeshDescriptor.baseVertex: the importer builds a room mesh's later submeshes
                    // behind their own vertex block); Mesh.GetTriangles and the GPU add it, so the copy does.
                    int baseVertex = sub.baseVertex;
                    int unit = wide ? 4 : 2;
                    if (baseVertex == 0 && indices.Length % unit == 0)
                    {
                        // one read a vertex: the buffer cast whole (MemoryMarshal.Cast needs a whole number of values)
                        if (wide)
                        {
                            var values = MemoryMarshal.Cast<byte, int>(indices);
                            for (int k = 0; k < n; k++) target[k] = values[sub.indexStart + k];
                        }
                        else
                        {
                            var values = MemoryMarshal.Cast<byte, ushort>(indices);
                            for (int k = 0; k < n; k++) target[k] = values[sub.indexStart + k];
                        }
                    }
                    else for (int k = 0; k < n; k++)
                    {
                        int at = sub.indexStart + k;
                        target[k] = baseVertex + (wide ? MemoryMarshal.Read<int>(indices.Slice(at * 4, 4))
                            : MemoryMarshal.Read<ushort>(indices.Slice(at * 2, 2)));
                    }
                    tris[i] = target;
                }
                SubmeshTris = tris;
            }
            finally
            {
                ReadMs = (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            }
            // last, after every read of the snapshot: the main thread releases it when it sees this
            _byWorker = true;
        }

        /// <summary>
        /// How many values differ between this copy and <paramref name="other"/> (array lengths count as one), for the
        /// check that the worker's copy is the Mesh API's.
        /// </summary>
        public int CountDifferences(FoliageMeshCopy other)
        {
            var notes = DescribeDifferences(other);
            if (notes.Count == 0) return 0;
            int diff = 0;
            foreach (var note in notes) diff += note.Count;
            return diff;
        }

        /// <summary>
        /// How many values differ from <paramref name="other"/> in each array and where the first one is (lengths
        /// that differ are one value at no place), for the log of the check.
        /// </summary>
        public List<(string Array, int Count, int First)> DescribeDifferences(FoliageMeshCopy other)
        {
            var notes = new List<(string, int, int)>();
            Note(notes, "vertices", DiffAt(Vertices, other.Vertices, PlaceDiffers));
            Note(notes, "normals", DiffAt(Normals, other.Normals, PlaceDiffers));
            Note(notes, "uv0", DiffAt(Uv0, other.Uv0, CoordDiffers));
            Note(notes, "uv1", DiffAt(Uv1, other.Uv1, CoordDiffers));
            Note(notes, "colours", DiffAt(Colours, other.Colours, ColourDiffers));
            if (SubmeshTris.Length != other.SubmeshTris.Length)
            {
                Note(notes, "submeshes", (1, -1));
                return notes;
            }
            for (int i = 0; i < SubmeshTris.Length; i++)
                Note(notes, SubmeshTris.Length > 1 ? $"triangles of submesh {i}" : "triangles",
                    DiffAt(SubmeshTris[i], other.SubmeshTris[i], (a, b) => a != b));
            return notes;
        }

        /// <summary><see cref="DescribeDifferences"/> as one line: "colours 1 from value 3, triangles of submesh 1 12 from value 0".</summary>
        public string DifferenceNote(FoliageMeshCopy other)
        {
            var notes = DescribeDifferences(other);
            if (notes.Count == 0) return "nothing";
            var text = new System.Text.StringBuilder();
            foreach (var note in notes)
            {
                if (text.Length > 0) text.Append(", ");
                text.Append(note.Array).Append(' ').Append(note.Count);
                if (note.First >= 0) text.Append(" from value ").Append(note.First);
            }
            return text.ToString();
        }

        private static void Note(List<(string Array, int Count, int First)> notes, string name, (int Count, int First) diff)
        {
            if (diff.Count > 0) notes.Add((name, diff.Count, diff.First));
        }

        private static bool PlaceDiffers(Vector3 a, Vector3 b) => a.x != b.x || a.y != b.y || a.z != b.z;
        private static bool CoordDiffers(Vector2 a, Vector2 b) => a.x != b.x || a.y != b.y;
        private static bool ColourDiffers(Color a, Color b) => a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a;

        /// <summary>The layout as one line, for the log (which formats a room's meshes really use).</summary>
        public string Describe()
        {
            var text = new System.Text.StringBuilder();
            for (int i = 0; i < _attributes.Length; i++)
            {
                var a = _attributes[i];
                if (text.Length > 0) text.Append(", ");
                text.Append(a.attribute).Append(' ').Append(a.format).Append('x').Append(a.dimension).Append(" @s").Append(a.stream);
            }
            return text.Append("; ").Append(_vertexCount).Append(" vertices, ").Append(_indexFormat == IndexFormat.UInt32 ? "32" : "16")
                .Append("-bit indices").ToString();
        }

        /// <summary>The main thread's reader: as before lane B215, and the reference the check compares with.</summary>
        public static void ReadOnMainThread(Mesh mesh, FoliageMeshCopy into)
        {
            int subCount = mesh.subMeshCount;
            var subTris = new int[subCount][];
            for (int i = 0; i < subCount; i++) subTris[i] = mesh.GetTriangles(i);
            into.Vertices = mesh.vertices;
            into.Normals = mesh.normals;
            into.Uv0 = mesh.uv;
            into.Uv1 = mesh.uv2;
            into.Colours = mesh.colors;
            into.SubmeshTris = subTris;
        }

        /// <summary>How many values of two arrays differ (one, at no place, when their lengths differ) and the first.</summary>
        private static (int Count, int First) DiffAt<T>(T[] a, T[] b, Func<T, T, bool> differs)
        {
            if (a.Length != b.Length) return (1, -1);
            int diff = 0, first = -1;
            for (int i = 0; i < a.Length; i++)
                if (differs(a[i], b[i])) { diff++; if (first < 0) first = i; }
            return (diff, first);
        }

        /// <summary>The bytes of one vertex buffer stream, and the bytes one vertex takes in it.</summary>
        private static ReadOnlySpan<byte> Stream(Mesh.MeshData data, VertexAttribute attribute, out int stride)
        {
            int stream = data.GetVertexAttributeStream(attribute);
            stride = data.GetVertexBufferStride(stream);
            return data.GetVertexData<byte>(stream).AsReadOnlySpan();
        }

        /// <summary>One texture coordinate set as Mesh.uv gives it: two floats a vertex, a missing one nothing.</summary>
        private static Vector2[] ReadTexCoords(Mesh.MeshData data, VertexAttribute attribute, int count)
        {
            if (count == 0 || !data.HasVertexAttribute(attribute)) return Array.Empty<Vector2>();
            var view = Stream(data, attribute, out int stride);
            var format = data.GetVertexAttributeFormat(attribute);
            int dimension = data.GetVertexAttributeDimension(attribute);
            int offset = data.GetVertexAttributeOffset(attribute);
            var uvs = new Vector2[count];
            for (int i = 0; i < count; i++) uvs[i] = ReadVector2(view, i * stride + offset, format, dimension);
            return uvs;
        }

        /// <summary>
        /// A three-component attribute at byte <paramref name="at"/> as Mesh.vertices or Mesh.normals gives it. The
        /// importer's meshes keep them as three Float32, read as one Vector3 (12 bytes in one read); the other
        /// formats and dimensions go component by component, to the same values.
        /// </summary>
        private static Vector3 ReadVector3(ReadOnlySpan<byte> view, int at, VertexAttributeFormat format, int dimension)
        {
            if (format == VertexAttributeFormat.Float32 && dimension == 3) return MemoryMarshal.Read<Vector3>(view.Slice(at, 12));
            return new Vector3(ReadComponent(view, at, 0, format), dimension > 1 ? ReadComponent(view, at, 1, format) : 0f,
                dimension > 2 ? ReadComponent(view, at, 2, format) : 0f);
        }

        /// <summary>
        /// A colour attribute as Mesh.colors gives it (four Float32: one read of 16 bytes); a colour of one to three
        /// components has 0 for the rest, its alpha included.
        /// </summary>
        private static Color ReadColour(ReadOnlySpan<byte> view, int at, VertexAttributeFormat format, int dimension)
        {
            if (format == VertexAttributeFormat.Float32 && dimension == 4) return MemoryMarshal.Read<Color>(view.Slice(at, 16));
            return new Color(ReadComponent(view, at, 0, format), dimension > 1 ? ReadComponent(view, at, 1, format) : 0f,
                dimension > 2 ? ReadComponent(view, at, 2, format) : 0f,
                dimension > 3 ? ReadComponent(view, at, 3, format) : 0f);
        }

        /// <summary>A texture coordinate set's two components as Mesh.uv gives it (two Float32: one read of 8 bytes).</summary>
        private static Vector2 ReadVector2(ReadOnlySpan<byte> view, int at, VertexAttributeFormat format, int dimension)
        {
            if (format == VertexAttributeFormat.Float32 && dimension == 2) return MemoryMarshal.Read<Vector2>(view.Slice(at, 8));
            return new Vector2(ReadComponent(view, at, 0, format), dimension > 1 ? ReadComponent(view, at, 1, format) : 0f);
        }

        /// <summary>Bytes in one component of a vertex attribute format.</summary>
        private static int ComponentSize(VertexAttributeFormat format)
        {
            switch (format)
            {
                case VertexAttributeFormat.Float16:
                case VertexAttributeFormat.UNorm16:
                case VertexAttributeFormat.SNorm16:
                case VertexAttributeFormat.UInt16:
                case VertexAttributeFormat.SInt16:
                    return 2;
                case VertexAttributeFormat.Float32:
                case VertexAttributeFormat.UInt32:
                case VertexAttributeFormat.SInt32:
                    return 4;
                default:
                    return 1;
            }
        }

        /// <summary>
        /// Component <paramref name="index"/> of the attribute that starts at byte <paramref name="at"/> of
        /// <paramref name="view"/>, as the float Mesh.vertices and the like give it: the normalized formats scaled to
        /// 0..1 or -1..1, the others as they are.
        /// </summary>
        private static float ReadComponent(ReadOnlySpan<byte> view, int at, int index, VertexAttributeFormat format)
        {
            int o = at + index * ComponentSize(format);
            switch (format)
            {
                case VertexAttributeFormat.Float32:
                    return MemoryMarshal.Read<float>(view.Slice(o, 4));
                case VertexAttributeFormat.Float16:
                    return Mathf.HalfToFloat(MemoryMarshal.Read<ushort>(view.Slice(o, 2)));
                case VertexAttributeFormat.UNorm8:
                    return view[o] / 255f;
                case VertexAttributeFormat.SNorm8:
                    return Mathf.Max((sbyte)view[o] / 127f, -1f);
                case VertexAttributeFormat.UNorm16:
                    return MemoryMarshal.Read<ushort>(view.Slice(o, 2)) / 65535f;
                case VertexAttributeFormat.SNorm16:
                    return Mathf.Max(MemoryMarshal.Read<short>(view.Slice(o, 2)) / 32767f, -1f);
                case VertexAttributeFormat.UInt8:
                    return view[o];
                case VertexAttributeFormat.SInt8:
                    return (sbyte)view[o];
                case VertexAttributeFormat.UInt16:
                    return MemoryMarshal.Read<ushort>(view.Slice(o, 2));
                case VertexAttributeFormat.SInt16:
                    return MemoryMarshal.Read<short>(view.Slice(o, 2));
                case VertexAttributeFormat.UInt32:
                    return MemoryMarshal.Read<uint>(view.Slice(o, 4));
                case VertexAttributeFormat.SInt32:
                    return MemoryMarshal.Read<int>(view.Slice(o, 4));
                default:
                    return 0f;
            }
        }
    }
}
