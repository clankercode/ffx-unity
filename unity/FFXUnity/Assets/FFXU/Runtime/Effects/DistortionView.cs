// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/DistortionView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: RenderGraph pass data; lane B93's untinted grid under water.
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    internal sealed class DistortionView : IDisposable
    {
        internal readonly Mesh Grid = new Mesh { name = "FFX distortion grid" };
        internal bool Visible { get; private set; }
        /// <summary>Lane B93: the grid shown was drawn without the game's tint (under water, Remastered).</summary>
        internal bool Untinted { get; private set; }
        private EffectDrawView.Vertex[] _vertices = new EffectDrawView.Vertex[81];
        private int[] _triangles = new int[384];
        private int _capacity, _indexCapacity;
        internal DistortionView() { Grid.MarkDynamic(); Grid.subMeshCount = 1; }
        /// <summary>Lane B93: whether <paramref name="frame"/> carries a valid distortion grid (usable before Tick).</summary>
        internal static bool HasGrid(EffectDrawView.Frame frame)
        {
            int n = frame.DistortionVertices, ni = frame.DistortionIndices;
            if ((frame.DistortionFlags & 3) != 1 || n < 3 || ni < 3 || ni % 3 != 0) return false;
            for (int i = 0; i < ni; i++) if (frame.DistortionTriangles[i] >= n) return false;
            return true;
        }
        internal void Tick(EffectDrawView.Frame frame)
        {
            Visible = false;
            Untinted = false;
            int n = frame.DistortionVertices, ni = frame.DistortionIndices;
            if ((frame.DistortionFlags & 3) != 1 || n < 3 || ni < 3 || ni % 3 != 0) return;
            EffectDrawView.Grow(ref _vertices, n);
            EffectDrawView.Grow(ref _triangles, ni);
            for (int i = 0; i < ni; i++)
            {
                int k = frame.DistortionTriangles[i];
                if (k >= n) return;
                _triangles[i] = k;
            }
            // lane B93: under water in Remastered (FFXU's look in place of the game's overlay) the grid keeps its bend,
            // the game's swim ripple, but not its colour: a tinted grid (Via Purifico's blue, 0.89/1.21/1.50) is a
            // screen-wide wash, and FFXU's look grades the water instead
            bool neutral = Looks.Underwater.UnderwaterRuntime.NeutralGrid;
            Untinted = neutral;
            for (int i = 0; i < n; i++)
            {
                var p = frame.DistortionPositions[i];
                var c = neutral ? new Color(1, 1, 1, frame.DistortionColours[i].a) : frame.DistortionColours[i];
                _vertices[i] = new EffectDrawView.Vertex(new Vector3(p.x,p.y,0),c,frame.DistortionUvs[i]);
            }
            if (n > _capacity) { _capacity = _vertices.Length; Grid.SetVertexBufferParams(_capacity, EffectDrawView.Vertex.Layout); }
            if (ni > _indexCapacity) { _indexCapacity = _triangles.Length; Grid.SetIndexBufferParams(_indexCapacity, IndexFormat.UInt32); }
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            Grid.SetVertexBufferData(_vertices, 0, 0, n, 0, flags);
            Grid.SetIndexBufferData(_triangles, 0, 0, ni, flags);
            Grid.SetSubMesh(0, new SubMeshDescriptor(0, ni) { vertexCount = n }, flags);
            Visible = true;
        }
        public void Dispose() => UnityEngine.Object.Destroy(Grid);
    }
}
