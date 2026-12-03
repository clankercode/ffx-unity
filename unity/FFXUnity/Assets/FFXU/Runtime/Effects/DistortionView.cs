// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/DistortionView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: RenderGraph pass data.
using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    internal sealed class DistortionView : IDisposable
    {
        internal readonly Mesh Grid = new Mesh { name = "FFX distortion grid" };
        internal bool Visible { get; private set; }
        private EffectDrawView.Vertex[] _vertices = new EffectDrawView.Vertex[81];
        private int[] _triangles = new int[384];
        private int _capacity, _indexCapacity;
        internal DistortionView() { Grid.MarkDynamic(); Grid.subMeshCount = 1; }
        internal void Tick(EffectDrawView.Frame frame)
        {
            Visible = false;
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
            for (int i = 0; i < n; i++)
            {
                var p = frame.DistortionPositions[i];
                _vertices[i] = new EffectDrawView.Vertex(new Vector3(p.x,p.y,0),frame.DistortionColours[i],frame.DistortionUvs[i]);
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
