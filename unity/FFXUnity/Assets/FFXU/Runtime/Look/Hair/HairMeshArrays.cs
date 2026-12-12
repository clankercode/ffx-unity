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
    internal sealed class HairPartData : Effects.GarmentSkin.ISource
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
        /// <summary>The blend shapes as full arrays, made on the worker (<see cref="ExpandShapes"/>); empty until then.</summary>
        internal LoopSubdivider.BlendShapeData[] BlendShapes = Array.Empty<LoopSubdivider.BlendShapeData>();
        /// <summary>True once <see cref="ReadShapeStep"/> has read everything.</summary>
        internal bool Shapes;
        /// <summary>The step just read (the log line names the slowest).</summary>
        internal string StepName = "";

        // Lane B247: what the garment hang reads of a mesh. Set before the first pass (HairSource.Dress).
        /// <summary>True for a part that may hang from its pins: the red of its colours and its bound surfaces' UV channels are read in the first pass.</summary>
        internal bool HangGarment;
        /// <summary>The UV channels of the part's bound cloth surfaces.</summary>
        internal int[] GarmentUvs = Array.Empty<int>();
        /// <summary>The red of each vertex colour, as <see cref="Mesh.GetColors(List{Color})"/> reads it (null: the mesh has none).</summary>
        internal float[]? Red;
        /// <summary>UV2 as the drape wrote it for a swapped part, where the synchronous path's draped clone would carry it.</summary>
        internal Vector2[]? SwappedUv2;

        private bool _normalsRead, _tangentsRead, _redRead;
        private int _read, _sub, _u, _shape, _frame, _shapes, _frames;
        private float[][] _frameWeights = Array.Empty<float[]>();
        private string[] _shapeNames = Array.Empty<string>();

        /// <summary>One blend shape frame as read: the run of vertices it moves (First -1: it moves none), so a face's
        /// frame does not keep an array as long as the whole mesh. The worker makes the full arrays from them.</summary>
        private struct ShapeFrame
        {
            internal int First;
            internal Vector3[] Dv, Dn, Dt;
        }

        private ShapeFrame[][] _shapeFrames = Array.Empty<ShapeFrame[]>();

        // Main thread only: one buffer a size, whatever many frames are read into it.
        private Vector3[]? _scratchDv, _scratchDn, _scratchDt;
        private static readonly List<Vector4> Scratch = new(1 << 15);
        private static readonly List<Color> ScratchColour = new(1 << 15);

        internal HairPartData(Mesh source, bool wantGuides, bool wantUv2, bool wantDrape)
        {
            Source = source;
            WantGuides = wantGuides;
            WantUv2 = wantUv2;
            WantDrape = wantDrape;
        }

        /// <summary>One read of the first pass: what the drape, the displacement UVs, the weight solve and the garment
        /// hang read. True while more is left.</summary>
        internal bool ReadStep()
        {
            switch (_read)
            {
                case 0:
                    StepName = "name";
                    Name = Source.name;
                    VertexCount = Source.vertexCount;
                    SubmeshCount = Source.subMeshCount;
                    Triangles = new int[SubmeshCount][];
                    _read = 1;
                    break;
                case 1: StepName = "positions"; Vertices = Source.vertices; _read = 2; break;
                case 2: StepName = "boneWeights"; BoneWeights = Source.boneWeights; _read = 3; break;
                case 3: StepName = "bindposes"; Bindposes = Source.bindposes; _read = 4; break;
                case 4:
                    StepName = "triangles " + _sub;
                    Triangles[_sub] = Source.GetTriangles(_sub);
                    if (++_sub >= SubmeshCount) { _sub = 0; _read = 5; }
                    break;
                case 5: StepName = "uv4"; if (WantGuides) ReadUv(4); _read = 6; break;
                case 6: StepName = "uv5"; if (WantGuides) ReadUv(5); _read = 7; break;
                case 7: StepName = "uv2"; if (WantUv2) ReadUv(2); _read = 8; break;
                case 8: StepName = "normals"; if (WantDrape) { Normals = Source.normals; _normalsRead = true; } _read = 9; break;
                case 9: StepName = "tangents"; if (WantDrape) { Tangents = Source.tangents; _tangentsRead = true; } _read = 10; break;
                case 10:
                    // Lane B247's garment hang reads what it does of a mesh: the red of each colour, then a bound surface's UV channel.
                    if (HangGarment && !_redRead) { StepName = "colours"; ReadRed(); _redRead = true; break; }
                    if (_u < GarmentUvs.Length) { StepName = "uv" + GarmentUvs[_u]; ReadUv(GarmentUvs[_u++]); break; }
                    _read = 11;
                    break;
                default: return false;
            }
            return _read < 11;
        }

        private void ReadRed()
        {
            ScratchColour.Clear();
            Source.GetColors(ScratchColour);
            if (ScratchColour.Count != VertexCount) return;
            Red = new float[VertexCount];
            for (int i = 0; i < VertexCount; i++) Red[i] = ScratchColour[i].r;
        }

        /// <summary>
        /// One read of the second pass, for a part whose sheets may be rebuilt: colours, normals, tangents, the other
        /// UV channels, then one blend shape frame a step. True while more is left.
        /// </summary>
        internal bool ReadShapeStep()
        {
            switch (_shape)
            {
                case 0: StepName = "colours"; Colors = Source.colors32; _shape = 1; break;
                case 1: StepName = "normals"; if (!_normalsRead) Normals = Source.normals; _shape = 2; break;
                case 2: StepName = "tangents"; if (!_tangentsRead) Tangents = Source.tangents; _shape = 3; break;
                case 3:
                    while (_sub < 8 && Uvs[_sub] != null) _sub++;
                    StepName = "uv" + _sub;
                    if (_sub < 8) ReadUv(_sub++);
                    if (_sub >= 8)
                    {
                        _sub = 0;
                        _shapes = Source.blendShapeCount;
                        _shapeNames = new string[_shapes];
                        _frameWeights = new float[_shapes][];
                        _shapeFrames = new ShapeFrame[_shapes][];
                        _shape = 4;
                    }
                    break;
                case 4:
                    if (_shape >= _shapes) { _shape = 5; break; }
                    if (_frame == 0)
                    {
                        _shapeNames[_shape] = Source.GetBlendShapeName(_shape);
                        _frames = Source.GetBlendShapeFrameCount(_shape);
                        _frameWeights[_shape] = new float[_frames];
                        _shapeFrames[_shape] = new ShapeFrame[_frames];
                        if (_scratchDv == null || _scratchDv.Length != VertexCount)
                        {
                            _scratchDv = new Vector3[VertexCount];
                            _scratchDn = new Vector3[VertexCount];
                            _scratchDt = new Vector3[VertexCount];
                        }
                    }
                    StepName = "shape " + _shapeNames[_shape] + " " + _frame;
                    _frameWeights[_shape][_frame] = Source.GetBlendShapeFrameWeight(_shape, _frame);
                    Source.GetBlendShapeFrameVertices(_shape, _frame, _scratchDv!, _scratchDn!, _scratchDt!);
                    _shapeFrames[_shape][_frame] = Compact(_scratchDv!, _scratchDn!, _scratchDt!);
                    if (++_frame >= _frames) { _shape++; _frame = 0; }
                    break;
                default: return false;
            }
            if (_shape >= 5) Shapes = true;
            return _shape < 5;
        }

        /// <summary>The run of vertices a frame moves; a frame that moves none keeps no array.</summary>
        private static ShapeFrame Compact(Vector3[] dv, Vector3[] dn, Vector3[] dt)
        {
            int count = dv.Length, lo = 0, hi = count - 1;
            while (lo < count && dv[lo].sqrMagnitude == 0f && dn[lo].sqrMagnitude == 0f && dt[lo].sqrMagnitude == 0f) lo++;
            if (lo == count)
                return new ShapeFrame { First = -1, Dv = Array.Empty<Vector3>(), Dn = Array.Empty<Vector3>(), Dt = Array.Empty<Vector3>() };
            while (hi > lo && dv[hi].sqrMagnitude == 0f && dn[hi].sqrMagnitude == 0f && dt[hi].sqrMagnitude == 0f) hi--;
            int length = hi - lo + 1;
            var frame = new ShapeFrame { First = lo, Dv = new Vector3[length], Dn = new Vector3[length], Dt = new Vector3[length] };
            Array.Copy(dv, lo, frame.Dv, 0, length);
            Array.Copy(dn, lo, frame.Dn, 0, length);
            Array.Copy(dt, lo, frame.Dt, 0, length);
            return frame;
        }

        /// <summary>
        /// Worker: the blend shapes as full arrays, as <see cref="LoopSubdivider.CaptureSnapshot"/> reads them (every
        /// vertex of every frame; what a frame does not move is zero). The allocating is done here, off the main thread.
        /// </summary>
        internal void ExpandShapes()
        {
            if (_shapeFrames.Length == 0 || BlendShapes.Length != 0) return;
            BlendShapes = new LoopSubdivider.BlendShapeData[_shapes];
            for (int s = 0; s < _shapes; s++)
            {
                var frames = _shapeFrames[s];
                var dv = new Vector3[frames.Length][];
                var dn = new Vector3[frames.Length][];
                var dt = new Vector3[frames.Length][];
                for (int f = 0; f < frames.Length; f++)
                {
                    dv[f] = new Vector3[VertexCount];
                    dn[f] = new Vector3[VertexCount];
                    dt[f] = new Vector3[VertexCount];
                    var frame = frames[f];
                    if (frame.First < 0) continue;
                    Array.Copy(frame.Dv, 0, dv[f], frame.First, frame.Dv.Length);
                    Array.Copy(frame.Dn, 0, dn[f], frame.First, frame.Dn.Length);
                    Array.Copy(frame.Dt, 0, dt[f], frame.First, frame.Dt.Length);
                }
                BlendShapes[s] = new LoopSubdivider.BlendShapeData(_shapeNames[s], _frameWeights[s], dv, dn, dt);
            }
            _shapeFrames = Array.Empty<ShapeFrame[]>();
            _scratchDv = _scratchDn = _scratchDt = null;
        }

        private void ReadUv(int channel)
        {
            Scratch.Clear();
            Source.GetUVs(channel, Scratch);
            if (Scratch.Count == VertexCount) Uvs[channel] = Scratch.ToArray();
        }

        // Lane B247: what GarmentSkin.Hang reads of a mesh, from the arrays, filled as the mesh's getters fill their lists.

        int Effects.GarmentSkin.ISource.VertexCount => VertexCount;

        int Effects.GarmentSkin.ISource.SubmeshCount => SubmeshCount;

        BoneWeight[] Effects.GarmentSkin.ISource.Weights => BoneWeights;

        Matrix4x4[] Effects.GarmentSkin.ISource.Bindposes => Bindposes;

        void Effects.GarmentSkin.ISource.Vertices(List<Vector3> into)
        {
            into.Clear();
            for (int i = 0; i < Vertices.Length; i++) into.Add(Vertices[i]);
        }

        void Effects.GarmentSkin.ISource.Colours(List<Color> into)
        {
            into.Clear();
            if (Red == null) return;
            for (int i = 0; i < Red.Length; i++) into.Add(new Color(Red[i], 0f, 0f, 0f));
        }

        void Effects.GarmentSkin.ISource.Uvs(int channel, List<Vector4> into)
        {
            into.Clear();
            if (channel == 2 && SwappedUv2 != null)
            {
                for (int i = 0; i < SwappedUv2.Length; i++) into.Add(new Vector4(SwappedUv2[i].x, SwappedUv2[i].y, 0f, 1f));
                return;
            }
            var uvs = Uvs[channel];
            if (uvs == null) return;
            for (int i = 0; i < uvs.Length; i++) into.Add(uvs[i]);
        }

        void Effects.GarmentSkin.ISource.Triangles(int submesh, List<int> into)
        {
            into.Clear();
            if ((uint)submesh >= (uint)Triangles.Length) return;
            var indices = Triangles[submesh];
            for (int i = 0; i < indices.Length; i++) into.Add(indices[i]);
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

        /// <summary>The step just written (the log line names the slowest).</summary>
        internal string StepName = "";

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
                    StepName = "instantiate";
                    _mesh = UnityEngine.Object.Instantiate(_source);
                    _mesh.name = _name;
                    _stage = 1;
                    break;
                case 1: StepName = "positions"; if (plan.Strips > 0) mesh.vertices = data.Vertices; _stage = 2; break;
                case 2: StepName = "normals"; if (plan.Strips > 0 && data.Normals.Length == data.VertexCount) mesh.normals = data.Normals; _stage = 3; break;
                case 3: StepName = "tangents"; if (plan.Strips > 0 && data.Tangents.Length == data.VertexCount) mesh.tangents = data.Tangents; _stage = 4; break;
                case 4: StepName = "uv2"; if (plan.Uv2 != null) mesh.SetUVs(2, plan.Uv2); _stage = 5; break;
                case 5: StepName = "uv4"; if (plan.Weights != null) mesh.SetUVs(4, plan.Weights.Uv4); _stage = 6; break;
                case 6: StepName = "uv5"; if (plan.Weights != null) mesh.SetUVs(5, plan.Weights.Uv5); _stage = 7; break;
                // Lane B247: the weights the garment hang re-bound, as the synchronous path's garment clone carries them.
                case 7: StepName = "boneWeights"; if (plan.Garment) mesh.boneWeights = data.BoneWeights; _stage = 8; break;
                case 8: StepName = "bounds"; if (plan.Strips > 0) mesh.RecalculateBounds(); _stage = 9; break;
                default: return false;
            }
            return _stage < 9;
        }

        private bool StepRebuilt(LoopSubdivider.SubdividedMeshData d)
        {
            switch (_stage)
            {
                case 0:
                    StepName = "new mesh";
                    _mesh = new Mesh { name = d.Name };
                    if (d.Vertices.Length > 65535) _mesh.indexFormat = IndexFormat.UInt32;
                    _stage = 1;
                    break;
                case 1: StepName = "positions"; _mesh.vertices = d.Vertices; _stage = 2; break;
                case 2: StepName = "normals"; _mesh.normals = d.Normals; _stage = 3; break;
                case 3: StepName = "tangents"; if (d.Tangents != null) _mesh.tangents = d.Tangents; _stage = 4; break;
                case 4: StepName = "colours"; if (d.Colors != null) _mesh.colors32 = d.Colors; _stage = 5; break;
                case 5:
                    while (_index < 8 && d.Uvs[_index] == null) _index++;
                    StepName = "uv" + _index;
                    if (_index < 8) _mesh.SetUVs(_index, d.Uvs[_index]!);
                    if (++_index >= 8) { _index = 0; _stage = 6; }
                    break;
                case 6:
                    StepName = "submesh count";
                    _mesh.subMeshCount = d.SubmeshIndices.Length;
                    if (d.SubmeshIndices.Length == 0) _stage = 8;
                    else _stage = 7;
                    break;
                case 7:
                    StepName = "triangles " + _index;
                    _mesh.SetTriangles(d.SubmeshIndices[_index], _index, false);
                    if (++_index >= d.SubmeshIndices.Length) { _index = 0; _stage = 8; }
                    break;
                case 8: StepName = "boneWeights"; if (d.BoneWeights != null) _mesh.boneWeights = d.BoneWeights; _stage = 9; break;
                case 9: StepName = "bindposes"; if (d.Bindposes.Length > 0) _mesh.bindposes = d.Bindposes; _stage = 10; break;
                case 10:
                    if (_shape >= d.BlendShapes.Length) { _stage = 11; break; }
                    var bs = d.BlendShapes[_shape];
                    StepName = "shape " + bs.Name + " " + _frame;
                    _mesh.AddBlendShapeFrame(bs.Name, bs.FrameWeights[_frame], bs.DeltaVertices[_frame], bs.DeltaNormals[_frame], bs.DeltaTangents[_frame]);
                    if (++_frame >= bs.FrameWeights.Length) { _shape++; _frame = 0; }
                    break;
                case 11: StepName = "bounds"; _mesh.RecalculateBounds(); _stage = 12; break;
                default: return false;
            }
            return _stage < 12;
        }
    }
}
