#nullable enable
using System;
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
                        for (int i = 0; i < count; i++)
                        {
                            int at = i * stride + offset;
                            vertices[i] = new Vector3(ReadComponent(view, at, 0, format), ReadComponent(view, at, 1, format),
                                dimension > 2 ? ReadComponent(view, at, 2, format) : 0f);
                        }
                        Vertices = vertices;
                    }
                    if (data.HasVertexAttribute(VertexAttribute.Normal))
                    {
                        var view = Stream(data, VertexAttribute.Normal, out int stride);
                        var format = data.GetVertexAttributeFormat(VertexAttribute.Normal);
                        int dimension = data.GetVertexAttributeDimension(VertexAttribute.Normal);
                        int offset = data.GetVertexAttributeOffset(VertexAttribute.Normal);
                        var normals = new Vector3[count];
                        for (int i = 0; i < count; i++)
                        {
                            int at = i * stride + offset;
                            normals[i] = new Vector3(ReadComponent(view, at, 0, format), ReadComponent(view, at, 1, format),
                                dimension > 2 ? ReadComponent(view, at, 2, format) : 0f);
                        }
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
                        for (int i = 0; i < count; i++)
                        {
                            int at = i * stride + offset;
                            colours[i] = new Color(ReadComponent(view, at, 0, format), ReadComponent(view, at, 1, format),
                                dimension > 2 ? ReadComponent(view, at, 2, format) : 0f,
                                dimension > 3 ? ReadComponent(view, at, 3, format) : 1f);
                        }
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
                    for (int k = 0; k < n; k++)
                    {
                        int at = sub.indexStart + k;
                        target[k] = wide ? MemoryMarshal.Read<int>(indices.Slice(at * 4, 4))
                            : MemoryMarshal.Read<ushort>(indices.Slice(at * 2, 2));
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
            int diff = Diff(Vertices, other.Vertices, (a, b) => a.x != b.x || a.y != b.y || a.z != b.z);
            diff += Diff(Normals, other.Normals, (a, b) => a.x != b.x || a.y != b.y || a.z != b.z);
            diff += Diff(Uv0, other.Uv0, (a, b) => a.x != b.x || a.y != b.y);
            diff += Diff(Uv1, other.Uv1, (a, b) => a.x != b.x || a.y != b.y);
            diff += Diff(Colours, other.Colours, (a, b) => a.r != b.r || a.g != b.g || a.b != b.b || a.a != b.a);
            if (SubmeshTris.Length != other.SubmeshTris.Length) return diff + 1;
            for (int i = 0; i < SubmeshTris.Length; i++) diff += Diff(SubmeshTris[i], other.SubmeshTris[i], (a, b) => a != b);
            return diff;
        }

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

        private static int Diff<T>(T[] a, T[] b, Func<T, T, bool> differs)
        {
            if (a.Length != b.Length) return 1;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) if (differs(a[i], b[i])) diff++;
            return diff;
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
            int offset = data.GetVertexAttributeOffset(attribute);
            var uvs = new Vector2[count];
            for (int i = 0; i < count; i++)
            {
                int at = i * stride + offset;
                uvs[i] = new Vector2(ReadComponent(view, at, 0, format), ReadComponent(view, at, 1, format));
            }
            return uvs;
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
