#nullable enable
// FFXU (lane grass-cull): the generated plants' instance buffers in ground cells, so a camera draws only the plants it
// can see. Every instanced plant shader reads its buffer at _InstanceBase + SV_InstanceID, so a draw may start anywhere.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Looks.Flora
{
    /// <summary>
    /// A plant layer's instance buffer sorted into square ground cells, range by range (a range is one draw: a mesh and a
    /// ground material), each cell with the box its plants stand in and how far they reach out of it. The cells lie along
    /// a Z-order curve, so neighbours on the ground are mostly neighbours in the buffer and a view is a few runs of it.
    /// Built once per room on the worker.
    /// </summary>
    internal sealed class PlantCells
    {
        /// <summary>
        /// The furthest the wind (at strength 1) or the current pushes a plant along one axis, for each unit of the
        /// amplitude its shader gives <c>Foliage.hlsl</c>. Each layer's <c>Reach</c> counts it in.
        /// </summary>
        internal const float Sway = 2.2f;
        /// <summary>A cell's side, world units (6.4 m; the plants fade out at 24-92 m).</summary>
        private const float Size = 64;
        /// <summary>A cell with fewer vertices than this joins the next along the curve: too little for its own test.</summary>
        private const int LeastVertices = 4096;
        /// <summary>Up to this many unseen vertices between two runs are drawn to make them one: a draw costs more.</summary>
        private const int GapVertices = 16384;

        internal struct Cell
        {
            public int Start, Count;
            /// <summary>The unseen plants worth drawing to save a draw (<see cref="GapVertices"/> in this mesh).</summary>
            public int Gap;
            /// <summary>The box of the plants' own positions, and the furthest any of them reaches out of it.</summary>
            public Vector3 Centre, Half;
            public float Reach;
        }

        private readonly List<Cell> _built = new List<Cell>();
        private Cell[]? _cells;

        /// <summary>The cells in the buffer's order; ask once every range is in.</summary>
        internal Cell[] Cells => _cells ??= _built.ToArray();

        /// <summary>
        /// Sorts <paramref name="count"/> plants of <paramref name="items"/> from <paramref name="start"/> into cells, in
        /// place (the plants of a cell keep their order). Add the ranges in the buffer's order.
        /// <paramref name="reach"/> is the furthest a plant's vertices can be drawn from its position along any axis: its
        /// full size and its sway. <paramref name="vertices"/> is its mesh's vertex count.
        /// </summary>
        internal void Add<T>(List<T> items, int start, int count, int vertices, Func<T, Vector3> position, Func<T, float> reach)
            where T : struct
        {
            if (count <= 0) return;
            var source = new T[count];
            items.CopyTo(start, source, 0, count);
            var low = position(source[0]);
            for (int i = 1; i < count; i++) low = Vector3.Min(low, position(source[i]));
            // the cell's place along the curve above, the plant's place in the range below: one stable order
            var keys = new ulong[count];
            for (int i = 0; i < count; i++)
            {
                var p = position(source[i]);
                keys[i] = (ulong)Curve((int)((p.x - low.x) / Size), (int)((p.z - low.z) / Size)) << 32 | (uint)i;
            }
            Array.Sort(keys);

            for (int from = 0, to = 0; from < count; from = to)
            {
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                float furthest = 0;
                for (uint cell = (uint)(keys[from] >> 32); to < count; to++)
                {
                    uint here = (uint)(keys[to] >> 32);
                    if (here != cell && (to - from) * vertices >= LeastVertices) break;
                    cell = here;
                    var item = source[(int)(uint)keys[to]];
                    items[start + to] = item;
                    var p = position(item);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                    furthest = Mathf.Max(furthest, reach(item));
                }
                _built.Add(new Cell
                {
                    Start = start + from, Count = to - from, Gap = GapVertices / Mathf.Max(1, vertices),
                    Centre = (min + max) * .5f, Half = (max - min) * .5f, Reach = furthest,
                });
            }
        }

        /// <summary>The Z-order curve: the bits of the two cell numbers interleaved.</summary>
        private static uint Curve(int x, int z) => Spaced(x) | Spaced(z) << 1;

        private static uint Spaced(int cell)
        {
            uint v = (uint)Mathf.Clamp(cell, 0, 65535);
            v = (v | v << 8) & 0x00FF00FFu;
            v = (v | v << 4) & 0x0F0F0F0Fu;
            v = (v | v << 2) & 0x33333333u;
            return (v | v << 1) & 0x55555555u;
        }
    }

    /// <summary>
    /// What one camera sees of the plants: its frustum and eye, and the runs of the layers' buffers it draws this frame.
    /// Set it from <c>beginCameraRendering</c>, when the camera stands where it is drawn. Reused, no allocations.
    /// </summary>
    internal sealed class PlantView
    {
        internal struct Run
        {
            public int Start, Count;
        }

        /// <summary>A check's switch: draw every plant whatever the camera sees, as before the cells.</summary>
        internal static bool DrawAll;

        // the frustum's sides and near plane (the far plane is far past every fade): normal, distance, |normal|
        private const int Sides = 5;
        private readonly Plane[] _planes = new Plane[6];
        private readonly Vector4[] _sides = new Vector4[Sides];
        private readonly Vector3[] _spread = new Vector3[Sides];
        private Vector3 _eye;

        internal readonly List<Run> Runs = new List<Run>(64);

        internal void Set(Camera camera) => Set(camera.projectionMatrix * camera.worldToCameraMatrix, camera.transform.position);

        internal void Set(Matrix4x4 viewProjection, Vector3 eye)
        {
            Runs.Clear();
            _eye = eye;
            GeometryUtility.CalculateFrustumPlanes(viewProjection, _planes);
            for (int i = 0; i < Sides; i++)
            {
                var n = _planes[i].normal;
                _sides[i] = new Vector4(n.x, n.y, n.z, _planes[i].distance);
                _spread[i] = new Vector3(Mathf.Abs(n.x), Mathf.Abs(n.y), Mathf.Abs(n.z));
            }
        }

        /// <summary>
        /// Adds the runs to draw of the buffer range <paramref name="start"/>, <paramref name="count"/> to
        /// <see cref="Runs"/>: its cells that reach into the frustum and stand nearer than <paramref name="maxDistance"/>,
        /// where the shaders' fade reaches nothing. Answers how many; the whole range without <paramref name="buffer"/>.
        /// </summary>
        internal int Find(PlantCells? buffer, int start, int count, float maxDistance)
        {
            if (count <= 0) return 0;
            if (buffer == null || DrawAll) { Runs.Add(new Run { Start = start, Count = count }); return 1; }
            var cells = buffer.Cells;
            int low = 0, high = cells.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (cells[middle].Start < start) low = middle + 1; else high = middle;
            }
            int before = Runs.Count;
            Run run = default;
            for (int i = low, end = start + count; i < cells.Length && cells[i].Start < end; i++)
            {
                ref readonly var c = ref cells[i];
                if (!Sees(in c, maxDistance)) continue;
                int gap = c.Start - (run.Start + run.Count);
                if (run.Count > 0 && gap <= c.Gap) { run.Count += gap + c.Count; continue; }
                if (run.Count > 0) Runs.Add(run);
                run = new Run { Start = c.Start, Count = c.Count };
            }
            if (run.Count > 0) Runs.Add(run);
            return Runs.Count - before;
        }

        private bool Sees(in PlantCells.Cell c, float maxDistance)
        {
            float dx = Math.Max(0, Math.Abs(_eye.x - c.Centre.x) - c.Half.x);
            float dy = Math.Max(0, Math.Abs(_eye.y - c.Centre.y) - c.Half.y);
            float dz = Math.Max(0, Math.Abs(_eye.z - c.Centre.z) - c.Half.z);
            // (the reach: a drifting mote fades by where it has drifted to)
            float far = maxDistance + c.Reach;
            if (dx * dx + dy * dy + dz * dz > far * far) return false;
            float hx = c.Half.x + c.Reach, hy = c.Half.y + c.Reach, hz = c.Half.z + c.Reach;
            for (int i = 0; i < Sides; i++)
            {
                ref readonly var n = ref _sides[i];
                ref readonly var s = ref _spread[i];
                if (n.x * c.Centre.x + n.y * c.Centre.y + n.z * c.Centre.z + n.w + s.x * hx + s.y * hy + s.z * hz < 0) return false;
            }
            return true;
        }

        private static readonly int InstanceBaseId = Shader.PropertyToID("_InstanceBase");

        /// <summary>Draws <paramref name="runs"/> runs from <paramref name="first"/>, one instanced draw each.</summary>
        internal void Draw(RasterCommandBuffer cmd, Mesh mesh, Material material, int pass, MaterialPropertyBlock block, int first, int runs)
        {
            for (int i = first; i < first + runs; i++)
            {
                var run = Runs[i];
                block.SetInteger(InstanceBaseId, run.Start);
                cmd.DrawMeshInstancedProcedural(mesh, 0, material, pass, run.Count, block);
            }
        }
    }
}
