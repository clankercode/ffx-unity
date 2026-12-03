// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/EffectDrawView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: upload one kept mesh; submit ordered RenderGraph draws.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using FFXU.Api;
using FFXU.Interop;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    public sealed partial class EffectDrawView : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        internal struct Vertex
        {
            public Vector3 Position;
            public Color Colour;
            public Vector2 Uv;
            public Vertex(Vector3 position, Color colour, Vector2 uv) { Position = position; Colour = colour; Uv = uv; }
            internal static readonly VertexAttributeDescriptor[] Layout = {
                new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.Float32, 4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2)
            };
        }

        internal readonly Frame Capture = new();
        private byte[] _bytes = new byte[512 * 1024];
        private readonly EffectOwners _owners = new();
        private readonly Dictionary<string, Texture2D> _textures = new();
        private readonly Dictionary<string, (Task<TextureResult> Work, int Attempts, uint Retry)> _loads = new();
        private readonly Dictionary<(string Texture, Look State, bool Linear), Material> _materials = new();
        private readonly List<(Material Material, int Pass, int First, int Count)> _parts = new(256);
        private readonly HashSet<string> _shownIds = new(), _shownTextures = new();
        private readonly Shader _shader = Resources.Load<Shader>("ClassicEffect");
        private readonly Mesh _mesh = new Mesh { name = "FFX FXDR" };
        private Vertex[] _vertices = new Vertex[8192];
        private int[] _indices = new int[16384];
        private int _vertCapacity, _indexCapacity, _submeshCapacity;
        private long _seen = -1;
        private string _level;
        private bool _pending;
        internal int Revision { get; private set; }
        internal (int Draws, int Textured, uint Update) Shown { get; private set; }
        internal HashSet<string> Ids => _shownIds;
        internal int TextureCount => _shownTextures.Count;
        internal bool NeedsCopy { get; private set; }
        private static readonly bool KeepUnset = GameSettings.Flag("keep-unset-colours");
        private static readonly bool Disabled = Environment.GetEnvironmentVariable("FFX_NO_VFX") != null;
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        internal EffectDrawView() => _mesh.MarkDynamic();

        internal void Tick(FfxGame game, Snapshot state, long decoded, TextureFetcher fetch)
        {
            if (Disabled || !_shader) return;
            bool fresh = decoded != _seen || _level != state.World.Level;
            if (fresh)
            {
                _seen = decoded; _level = state.World.Level;
                int bytes = game.EffectDrawsInto(state.Update, ref _bytes);
                bool valid = Capture.Decode(_bytes, bytes);
                // The ABI can fall back to the latest capture if this update is not ready.
                // Owners must always be fetched for the update actually decoded.
                if (!valid || Capture.Update < state.Update) _seen = -1;
                _owners.Index(valid ? game.EffectDrawOwnersInto(Capture.Update, ref _owners.Bytes) : 0, Capture.Draws.Count);
                Revision++;
            }
            else if (!_pending) return;
            Build(state.Update, fetch);
        }

        private void Build(uint update, TextureFetcher fetch)
        {
            _parts.Clear(); _shownIds.Clear(); _shownTextures.Clear(); NeedsCopy = _pending = false;
            int used = 0, drawn = 0, textured = 0;
            Grow(ref _vertices, Capture.VertexCount); Grow(ref _indices, Capture.IndexCount);
            for (int i = 0; i < Capture.Draws.Count; i++)
            {
                var d = Capture.Draws[i];
                if (d.Pass > PassAfterPost || d.Vertices == 0 || d.IndexCount < 3) continue;
                var state = LookOf(d, Capture.Blends);
                if (state.Mask == 0) continue;
                int first = used;
                for (int k = 0; k + 2 < d.IndexCount; k += 3)
                {
                    int a = Capture.Indices[d.IndexFirst + k], b = Capture.Indices[d.IndexFirst + k + 1], c = Capture.Indices[d.IndexFirst + k + 2];
                    if (a >= d.Vertices || b >= d.Vertices || c >= d.Vertices || a == b || b == c || a == c) continue;
                    a += d.First; b += d.First; c += d.First;
                    if (!ValidPoint(Capture.Positions[a]) || !ValidPoint(Capture.Positions[b]) || !ValidPoint(Capture.Positions[c])) continue;
                    if (!KeepUnset && (Unset(Capture.Colours[a]) || Unset(Capture.Colours[b]) || Unset(Capture.Colours[c]))) continue;
                    _indices[used++] = a; _indices[used++] = c; _indices[used++] = b; // X mirror reverses winding.
                }
                if (used == first) continue;
                bool fb = d.Texture == FrameBufferName;
                string textureKey = state.Textured ? d.Texture : "";
                var material = MaterialFor(textureKey, state, d.Pass == PassAfterPost, update, fetch);
                if (!material) { used = first; continue; }
                NeedsCopy |= fb;
                if (state.Textured && textureKey.Length != 0) { textured++; _shownTextures.Add(textureKey); }
                if (_owners.IdAt(i, _level) is string id) _shownIds.Add(id);
                drawn++;
                int last = _parts.Count - 1;
                if (last >= 0 && _parts[last] is var p && p.Material == material && p.Pass == d.Pass)
                    _parts[last] = (material, d.Pass, p.First, used - p.First);
                else _parts.Add((material, d.Pass, first, used - first));
            }
            Shown = (drawn, textured, update);
            if (used == 0) return;
            for (int i = 0; i < Capture.VertexCount; i++) _vertices[i] = new Vertex(ValidPoint(Capture.Positions[i]) ? Capture.Positions[i] : Vector3.zero, Capture.Colours[i], Capture.Uvs[i]);
            if (_vertCapacity < Capture.VertexCount || _indexCapacity < used || _submeshCapacity < _parts.Count)
            {
                _vertCapacity = _vertices.Length; _indexCapacity = _indices.Length;
                _submeshCapacity = Math.Max(_parts.Count, Math.Max(256, _submeshCapacity * 2));
                // Resizing submesh storage can invalidate Unity's native buffers. Set all
                // dimensions first, and never shrink the set when a draw disappears.
                _mesh.subMeshCount = _submeshCapacity;
                _mesh.SetVertexBufferParams(_vertCapacity, Vertex.Layout);
                _mesh.SetIndexBufferParams(_indexCapacity, IndexFormat.UInt32);
            }
            _mesh.SetVertexBufferData(_vertices, 0, 0, Capture.VertexCount, 0, UploadFlags);
            _mesh.SetIndexBufferData(_indices, 0, 0, used, UploadFlags);
            for (int i = 0; i < _parts.Count; i++)
            {
                var part = _parts[i];
                _mesh.SetSubMesh(i, new SubMeshDescriptor(part.First, part.Count) { vertexCount = Capture.VertexCount }, UploadFlags);
            }
        }

        private static bool ValidPoint(Vector3 p) => Mathf.Abs(p.x) < 1e7f && Mathf.Abs(p.y) < 1e7f && Mathf.Abs(p.z) < 1e7f;

        private static bool Unset(Color c) => !(c.r >= -.001f && c.r <= 8 && c.g >= -.001f && c.g <= 8 && c.b >= -.001f && c.b <= 8 && c.a >= -.001f && c.a <= 8);

        private Material MaterialFor(string name, Look l, bool linear, uint update, TextureFetcher fetch)
        {
            var key = (name, l, linear);
            if (_materials.TryGetValue(key, out var m)) return m;
            Texture2D texture = null;
            if (name.Length != 0 && name != FrameBufferName && !_textures.TryGetValue(name, out texture))
            {
                _loads.TryGetValue(name, out var load);
                if (load.Work != null && load.Work.IsCompleted)
                {
                    var r = load.Work.IsCompletedSuccessfully ? load.Work.Result : null;
                    if (r != null && r.width > 0 && r.height > 0 && r.Pixels.LongLength == 4L * r.width * r.height)
                    {
                        // The import gives top-down rows; leaving them as-is folds the PC game's V flip into the upload.
                        texture = new Texture2D(r.width, r.height, TextureFormat.RGBA32, true, true) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Repeat };
                        texture.SetPixelData(r.Pixels, 0); texture.Apply(true, true);
                        _textures.Add(name, texture); _loads.Remove(name);
                    }
                    else _loads[name] = load = (null, load.Attempts, update + 15);
                }
                if (!texture)
                {
                    if (load.Work == null && load.Attempts < 3 && update >= load.Retry && fetch != null)
                    {
                        _loads[name] = (fetch.Request("runtime", name, 0), load.Attempts + 1, 0);
                        _pending = true;
                    }
                    else if (load.Work != null) _pending = true;
                    return null;
                }
            }
            m = new Material(_shader);
            if (texture) m.SetTexture("_Tex", texture);
            if (name == FrameBufferName) m.EnableKeyword("FFX_FRAME_BUFFER");
            if (l.Textured && name.Length != 0) m.EnableKeyword("FFX_TEXTURE");
            if (linear) m.EnableKeyword("FFX_AFTER_POST");
            m.SetInt("_Form", l.Form); m.SetInt("_AddressU", l.U); m.SetInt("_AddressV", l.V);
            m.SetInt("_ZTest", (int)l.Test); m.SetInt("_ZWrite", l.Write ? 1 : 0); m.SetInt("_ColorMask", l.Mask);
            m.SetInt("_SrcBlend", (int)l.Src); m.SetInt("_DstBlend", (int)l.Dst); m.SetInt("_BlendOp", (int)l.Op);
            m.SetInt("_SrcAlpha", (int)l.SrcAlpha); m.SetInt("_DstAlpha", (int)l.DstAlpha); m.SetInt("_AlphaOp", (int)l.AlphaOp);
            return _materials[key] = m;
        }

        internal bool HasPass(int pass)
        {
            foreach (var p in _parts) if (p.Pass == pass) return true;
            return false;
        }
        internal void DrawPass(RasterCommandBuffer cmd, int pass)
        {
            for (int i = 0; i < _parts.Count; i++)
                if (_parts[i].Pass == pass) cmd.DrawMesh(_mesh, Matrix4x4.identity, _parts[i].Material, i);
        }

        public void Dispose()
        {
            foreach (var m in _materials.Values) UnityEngine.Object.Destroy(m);
            foreach (var t in _textures.Values) UnityEngine.Object.Destroy(t);
            UnityEngine.Object.Destroy(_mesh);
        }
    }
}
