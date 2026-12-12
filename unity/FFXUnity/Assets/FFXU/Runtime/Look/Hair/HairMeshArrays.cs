// FFXU (lane B246, hair-cold-prep): one mesh as arrays, read on the main thread a step at a time and written back the same way.
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Looks.ModelDetail;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Hair
{
    /// <summary>
    /// Lane B246: one mesh as arrays. The main thread reads it in steps (<see cref="ReadStep"/>, then for a part whose
    /// sheets are rebuilt <see cref="ReadShapeStep"/>): one Unity call or one submesh a step. After that everything the
    /// hair preparation does is plain work on these arrays, on a worker, and only the finished mesh goes back
    /// (<see cref="HairMeshWriter"/>).
    /// <para>
    /// The arrays are what <see cref="LoopSubdivider.CaptureSnapshot"/> reads, taken from the mesh the preparation
    /// starts with instead of from a chain of clones: the solve's changes are made to them in the same order.
    /// </para>
    /// </summary>
    internal sealed class HairPartData
    {
        internal readonly Mesh Source;
        /// <summary>UV4/UV5 are read in the first pass (the weight solve keeps what is there).</summary>
        internal readonly bool WantGuides;
        /// <summary>UV2 is read in the first pass (the displacement UVs start from it).</summary>
        internal readonly bool WantUv2;
        /// <summary>Normals and tangents are read in the first pass (the drape turns them with the strips).</summary>
        internal readonly bool WantDrape;

        internal string Name = "";
        internal int VertexCount, SubmeshCount;
        internal Vector3[] Vertices = Array.Empty<Vector3>();
        internal Vector3[] Normals = Array.Empty<Vector3>();
        internal Vector4[] Tangents = Array.Empty<Vector4>();
        internal Color32[] Colors = Array.Empty<Color32>();
        internal BoneWeight[] BoneWeights = Array.Empty<BoneWeight>();
        internal Matrix4x4[] Bindposes = Array.Empty<Matrix4x4>();
        /// <summary>One per submesh.</summary>
        internal int[][] Triangles = Array.Empty<int[]>();
        /// <summary>Eight channels as four components read them back; null where the mesh has none.</summary>
        internal Vector4[]?[] Uvs = new Vector4[8][];
        internal LoopSubdivider.BlendShapeData[] BlendShapes = Array.Empty<LoopSubdivider.BlendShapeData>();
        /// <summary>True once <see cref="ReadShapeStep"/> has read everything.</summary>
        internal bool Shapes;

        private bool _normalsRead, _tangentsRead;
        private int _read, _sub, _shape, _frame, _shapes, _frames;
        private string _shapeName = "";
        private float[] _frameWeights = Array.Empty<float>();
        private Vector3[][] _deltaVertices = Array.Empty<Vector3[]>(), _deltaNormals = Array.Empty<Vector3[]>(), _deltaTangents = Array.Empty<Vector3[]>();

        // Main thread only.
        private static readonly List<Vector4> Scratch = new(1 << 15);

        internal HairPartData(Mesh source, bool wantGuides, bool wantUv2, bool wantDrape)
        {
            Source = source;
            WantGuides = wantGuides;
            WantUv2 = wantUv2;
            WantDrape = wantDrape;
        }

        /// <summary>One read of the first pass: what the drape, the displacement UVs and the weight solve read. True while more is left.</summary>
        internal bool ReadStep()
        {
            switch (_read)
            {
                case 0:
                    Name = Source.name;
                    VertexCount = Source.vertexCount;
                    SubmeshCount = Source.subMeshCount;
                    Triangles = new int[SubmeshCount][];
                    _read = 1;
                    break;
                case 1: Vertices = Source.vertices; _read = 2; break;
                case 2: BoneWeights = Source.boneWeights; _read = 3; break;
                case 3: Bindposes = Source.bindposes; _read = 4; break;
                case 4:
                    Triangles[_sub] = Source.GetTriangles(_sub);
                    if (++_sub >= SubmeshCount) { _sub = 0; _read = 5; }
                    break;
                case 5: if (WantGuides) ReadUv(4); _read = 6; break;
                case 6: if (WantGuides) ReadUv(5); _read = 7; break;
                case 7: if (WantUv2) ReadUv(2); _read = 8; break;
                case 8: if (WantDrape) { Normals = Source.normals; _normalsRead = true; } _read = 9; break;
                case 9: if (WantDrape) { Tangents = Source.tangents; _tangentsRead = true; } _read = 10; break;
                default: return false;
            }
            return _read < 10;
        }

        /// <summary>
        /// One read of the second pass, for a part whose sheets may be rebuilt: colours, normals, tangents, the other
        /// UV channels, then one blend shape frame a step. True while more is left.
        /// </summary>
        internal bool ReadShapeStep()
        {
            switch (_shape)
            {
                case 0: Colors = Source.colors32; _shape = 1; break;
                case 1: if (!_normalsRead) Normals = Source.normals; _shape = 2; break;
                case 2: if (!_tangentsRead) Tangents = Source.tangents; _shape = 3; break;
                case 3:
                    while (_sub < 8 && Uvs[_sub] != null) _sub++;
                    if (_sub < 8) ReadUv(_sub++);
                    if (_sub >= 8)
                    {
                        _sub = 0;
                        _shapes = Source.blendShapeCount;
                        BlendShapes = _shapes > 0 ? new LoopSubdivider.BlendShapeData[_shapes] : Array.Empty<LoopSubdivider.BlendShapeData>();
                        _shape = 4;
                    }
                    break;
                case 4:
                    if (_shape >= _shapes) { _shape = 5; break; }
                    if (_frame == 0)
                    {
                        _shapeName = Source.GetBlendShapeName(_shape);
                        _frames = Source.GetBlendShapeFrameCount(_shape);
                        _frameWeights = new float[_frames];
                        _deltaVertices = new Vector3[_frames][];
                        _deltaNormals = new Vector3[_frames][];
                        _deltaTangents = new Vector3[_frames][];
                    }
                    _frameWeights[_frame] = Source.GetBlendShapeFrameWeight(_shape, _frame);
                    _deltaVertices[_frame] = new Vector3[VertexCount];
                    _deltaNormals[_frame] = new Vector3[VertexCount];
                    _deltaTangents[_frame] = new Vector3[VertexCount];
                    Source.GetBlendShapeFrameVertices(_shape, _frame, _deltaVertices[_frame], _deltaNormals[_frame], _deltaTangents[_frame]);
                    if (++_frame >= _frames)
                    {
                        BlendShapes[_shape] = new LoopSubdivider.BlendShapeData(_shapeName, _frameWeights, _deltaVertices, _deltaNormals, _deltaTangents);
                        _shape++;
                        _frame = 0;
                    }
                    break;
                default: return false;
            }
            if (_shape >= 5) Shapes = true;
            return _shape < 5;
        }

        private void ReadUv(int channel)
        {
            Scratch.Clear();
            Source.GetUVs(channel, Scratch);
            if (Scratch.Count == VertexCount) Uvs[channel] = Scratch.ToArray();
        }
    }

    /// <summary>
    /// Lane B246: the one Unity call of a hair preparation on the main thread after the reads. A part that keeps its
    /// mesh's layout gets the base mesh's clone with the solved channels written into it, as the synchronous path
    /// made it; a part whose sheets were rebuilt gets a new mesh from the arrays, as
    /// <see cref="LoopSubdivider.SubdividedMeshData.BuildMesh"/> makes it. One write a step (<see cref="Step"/>).
    /// </summary>
    internal sealed class HairMeshWriter
    {
        private readonly Mesh? _source;
        private readonly string _name;
        private readonly HairSource.PartPlan? _plan;
        private readonly HairPartData? _data;
        private readonly LoopSubdivider.SubdividedMeshData? _rebuilt;
        private Mesh? _mesh;
        private int _stage, _index, _shape, _frame;

        /// <summary>The base mesh's clone, named and changed as <paramref name="plan"/> says.</summary>
        internal HairMeshWriter(Mesh source, string name, HairPartData data, HairSource.PartPlan plan)
        {
            _source = source;
            _name = name;
            _data = data;
            _plan = plan;
        }

        /// <summary>A new mesh from the rebuilt sheets' arrays.</summary>
        internal HairMeshWriter(LoopSubdivider.SubdividedMeshData rebuilt) => _rebuilt = rebuilt;

        internal Mesh? Mesh => _mesh;

        /// <summary>One write. True when the mesh is complete.</summary>
        internal bool Step()
        {
            if (_rebuilt != null) return StepRebuilt(_rebuilt);
            var mesh = _mesh!;
            var data = _data!;
            var plan = _plan!;
            switch (_stage)
            {
                case 0:
                    _mesh = UnityEngine.Object.Instantiate(_source);
                    _mesh.name = _name;
                    _stage = 1;
                    break;
                case 1: if (plan.Strips > 0) mesh.vertices = data.Vertices; _stage = 2; break;
                case 2: if (plan.Strips > 0 && data.Normals.Length == data.VertexCount) mesh.normals = data.Normals; _stage = 3; break;
                case 3: if (plan.Strips > 0 && data.Tangents.Length == data.VertexCount) mesh.tangents = data.Tangents; _stage = 4; break;
                case 4: if (plan.Uv2 != null) mesh.SetUVs(2, plan.Uv2); _stage = 5; break;
                case 5: if (plan.Weights != null) mesh.SetUVs(4, plan.Weights.Uv4); _stage = 6; break;
                case 6: if (plan.Weights != null) mesh.SetUVs(5, plan.Weights.Uv5); _stage = 7; break;
                case 7: if (plan.Strips > 0) mesh.RecalculateBounds(); _stage = 8; break;
                default: return false;
            }
            return _stage < 8;
        }

        private bool StepRebuilt(LoopSubdivider.SubdividedMeshData d)
        {
            switch (_stage)
            {
                case 0:
                    _mesh = new Mesh { name = d.Name };
                    if (d.Vertices.Length > 65535) _mesh.indexFormat = IndexFormat.UInt32;
                    _stage = 1;
                    break;
                case 1: _mesh.vertices = d.Vertices; _stage = 2; break;
                case 2: _mesh.normals = d.Normals; _stage = 3; break;
                case 3: if (d.Tangents != null) _mesh.tangents = d.Tangents; _stage = 4; break;
                case 4: if (d.Colors != null) _mesh.colors32 = d.Colors; _stage = 5; break;
                case 5:
                    while (_index < 8 && d.Uvs[_index] == null) _index++;
                    if (_index < 8) _mesh.SetUVs(_index, d.Uvs[_index]!);
                    if (++_index >= 8) { _index = 0; _stage = 6; }
                    break;
                case 6:
                    _mesh.subMeshCount = d.SubmeshIndices.Length;
                    for (int s = 0; s < d.SubmeshIndices.Length; s++) _mesh.SetTriangles(d.SubmeshIndices[s], s, false);
                    _stage = 7;
                    break;
                case 7: if (d.BoneWeights != null) _mesh.boneWeights = d.BoneWeights; _stage = 8; break;
                case 8: if (d.Bindposes.Length > 0) _mesh.bindposes = d.Bindposes; _stage = 9; break;
                case 9:
                    if (_shape >= d.BlendShapes.Length) { _stage = 10; break; }
                    var bs = d.BlendShapes[_shape];
                    _mesh.AddBlendShapeFrame(bs.Name, bs.FrameWeights[_frame], bs.DeltaVertices[_frame], bs.DeltaNormals[_frame], bs.DeltaTangents[_frame]);
                    if (++_frame >= bs.FrameWeights.Length) { _shape++; _frame = 0; }
                    break;
                case 10: _mesh.RecalculateBounds(); _stage = 11; break;
                default: return false;
            }
            return _stage < 11;
        }
    }
}
