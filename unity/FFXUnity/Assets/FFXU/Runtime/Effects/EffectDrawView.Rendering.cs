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
        // Lane R1: the recreated effects' owner word of each draw (ffxu_fx_draw_owners).
        private byte[] _fxOwners = new byte[1024];
        private int _fxOwnersLength;
        private bool FxOwned => _fxOwnersLength >= 4 && U32(_fxOwners, 0) == Capture.Draws.Count;
        /// <summary>Lane R1, for the checks: the stable effect id of a draw of the capture, or null.</summary>
        internal string IdOf(int draw) => _owners.IdAt(draw, _level);
        internal uint FxOwner(int draw) => _fxOwnersLength >= 8 + 4 * draw && U32(_fxOwners, 0) == Capture.Draws.Count ? U32(_fxOwners, 4 + 4 * draw) : 0;
        private static int _frameBufferLogged;
        // One line per run: the UVs a FrameBuffer draw actually carries, so a shifted sample can be told from a flip.
        private static void NoteFrameBuffer(Frame frame, Draw d)
        {
            if (_frameBufferLogged >= 3 || d.Vertices <= 0) return;
            float minU = float.MaxValue, minV = float.MaxValue, maxU = float.MinValue, maxV = float.MinValue;
            int n = Math.Min(d.First + d.Vertices, frame.Uvs.Length);
            for (int i = d.First; i < n; i++)
            {
                var uv = frame.Uvs[i];
                if (uv.x < minU) minU = uv.x;
                if (uv.y < minV) minV = uv.y;
                if (uv.x > maxU) maxU = uv.x;
                if (uv.y > maxV) maxV = uv.y;
            }
            _frameBufferLogged++;
            Debug.Log($"ffx framebuffer uv: pass {d.Pass} verts {d.Vertices} u {minU:F3}..{maxU:F3} v {minV:F3}..{maxV:F3}");
        }
        /// <summary>
        /// Lane R1: called once the capture to show is chosen, before its draws are gone through. The game's events
        /// are taken again here: every event whose effect is in this capture has fired by now, while the poll at the
        /// frame's start may have come before it (the game runs on beside the frame).
        /// </summary>
        internal Action<FfxGame, Snapshot> CaptureChosen;
        /// <summary>Lane R1, for the checks: draws shown of a footstep or death the replacements had not been offered yet (always 0: the events are polled when the capture is chosen).</summary>
        internal long FxEarlyDraws { get; private set; }
        /// <summary>Lane R1, for the checks: captures exchanged for the newest one with owners, and captures shown without owners.</summary>
        internal int FxOwnerRetakes { get; private set; }
        internal int FxOwnerMisses { get; private set; }
        private readonly Dictionary<string, Texture2D> _textures = new();
        private readonly Dictionary<string, (Task<TextureResult> Work, int Attempts, uint Retry)> _loads = new();
        private readonly Dictionary<(string Texture, Look State, bool Linear), Material> _materials = new();
        private readonly List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> _parts = new(256);
        private readonly HashSet<string> _shownIds = new(), _shownTextures = new();
        private readonly Shader _shader = Resources.Load<Shader>("ClassicEffect");
        private readonly Mesh _mesh = new Mesh { name = "FFX FXDR" };
        private int[] _indices = new int[16384];
        private long _seen = -1;
        private string _level;
        private bool _pending;
        internal int Revision { get; private set; }
        internal (int Draws, int Textured, uint Update) Shown { get; private set; }
        internal HashSet<string> Ids => _shownIds;
        internal int TextureCount => _shownTextures.Count;
        // Per pass: whether a draw of it samples the frame copy (FrameBuffer; the DTT pass).
        internal readonly bool[] NeedsCopy = new bool[PassAfterPost + 1];
        private static readonly bool KeepUnset = GameSettings.Flag("keep-unset-colours");
        private static readonly bool Disabled = Environment.GetEnvironmentVariable("FFX_NO_VFX") != null;
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

        private byte[] _topologies = Array.Empty<byte>();

        internal EffectDrawView() => _mesh.MarkDynamic();

        internal void Tick(FfxGame game, Snapshot state, long decoded, TextureFetcher fetch)
        {
            if (Disabled || !_shader) return;
            bool fresh = decoded != _seen || _level != state.World.Level;
            if (fresh)
            {
                _seen = decoded; _level = state.World.Level;
                bool valid = ReadCapture(game, state.Update);
                // The ABI can fall back to the latest capture if this update is not ready.
                // Owners must always be fetched for the update actually decoded.
                if (!valid || Capture.Update < state.Update) _seen = -1;
                _owners.Index(valid ? game.EffectDrawOwnersInto(Capture.Update, ref _owners.Bytes) : 0, Capture.Draws.Count);
                _fxOwnersLength = valid && Remaster.EffectReplacements.AnyOn ? game.FxDrawOwnersInto(Capture.Update, ref _fxOwners) : 0;
                // Lane R1: when the update asked for is no longer kept, the game hands out its newest capture,
                // which is drawn after the last boundary and has no owners yet. While a replacement needs them, take
                // the newest capture that has (one update older at most) instead. Never under the Classic look.
                if (valid && Capture.Draws.Count != 0 && Remaster.EffectReplacements.NeedsOwners(Capture.Update) && !FxOwned)
                {
                    long owned = game.FxOwnedUpdate;
                    if (owned >= 0 && owned != Capture.Update)
                    {
                        valid = ReadCapture(game, (uint)owned);
                        if (!valid || Capture.Update < state.Update) _seen = -1;
                        _owners.Index(valid ? game.EffectDrawOwnersInto(Capture.Update, ref _owners.Bytes) : 0, Capture.Draws.Count);
                        _fxOwnersLength = valid ? game.FxDrawOwnersInto(Capture.Update, ref _fxOwners) : 0;
                        FxOwnerRetakes++;
                    }
                    if (valid && Capture.Draws.Count != 0 && !FxOwned) FxOwnerMisses++;
                }
                CaptureChosen?.Invoke(game, state);
                Remaster.EffectReplacements.BeginCapture();
                Revision++;
            }
            else if (!_pending) return;
            Build(state.Update, fetch);
        }

        private bool ReadCapture(FfxGame game, uint update)
        {
            int bytes = game.EffectDrawsInto(update, ref _bytes, ref _topologies, out int topologyLength);
            if (!Capture.Decode(_bytes, bytes)) return false;
            if (topologyLength < 0 || Capture.ApplyTopologies(_topologies, topologyLength)) return true;
            Capture.Clear();
            return false;
        }

        private void Build(uint update, TextureFetcher fetch)
        {
            _parts.Clear(); _shownIds.Clear(); _shownTextures.Clear(); Array.Clear(NeedsCopy, 0, NeedsCopy.Length); _pending = false;
            int used = 0, drawn = 0, textured = 0;
            Grow(ref _indices, Capture.IndexCount);
            for (int i = 0; i < Capture.Draws.Count; i++)
            {
                var d = Capture.Draws[i];
                int stride = d.LineList ? 2 : 3;
                var topology = d.LineList ? MeshTopology.Lines : MeshTopology.Triangles;
                if (d.Pass > PassAfterPost || d.Vertices == 0 || d.IndexCount < stride) continue;
                // Lane R1: a recreated effect stands in for this draw's effect (its id, or its game event).
                string id = _owners.IdAt(i, _level);
                uint fxOwner = FxOwner(i);
                if (Remaster.EffectReplacements.Skips(id, fxOwner))
                {
                    Remaster.EffectReplacements.NoteSkipped(id, Capture.Positions, d.First, d.Vertices);
                    continue;
                }
                if (fxOwner != 0 && !Remaster.EffectReplacements.Offered(fxOwner)) FxEarlyDraws++;
                var state = LookOf(d, Capture.Blends);
                if (state.Mask == 0) continue;
                int first = used;
                used = AppendPrimitives(Capture, d, _indices, used);
                if (used == first) continue;
                bool fb = d.Texture == FrameBufferName;
                string textureKey = state.Textured ? d.Texture : "";
                // A textured shader with no texture name is not drawn (gd-ffx: a flat quad of the
                // vertex colour, the white boxes of the sun's glare, is never right).
                if (state.Textured && (textureKey.Length == 0 || textureKey == "NoTexture")) { used = first; continue; }
                var material = MaterialFor(textureKey, state, d.Pass == PassAfterPost, update, fetch);
                if (!material) { used = first; continue; }
                if (fb) { NeedsCopy[d.Pass] = true; NoteFrameBuffer(Capture, d); }
                if (state.Textured && textureKey.Length != 0) { textured++; _shownTextures.Add(textureKey); }
                if (id != null) _shownIds.Add(id);
                drawn++;
                int last = _parts.Count - 1;
                if (last >= 0 && _parts[last] is var p && p.Material == material && p.Pass == d.Pass && p.Topology == topology)
                    _parts[last] = (material, d.Pass, p.First, used - p.First, topology);
                else _parts.Add((material, d.Pass, first, used - first, topology));
            }
            Shown = (drawn, textured, update);
            if (used == 0) return;
            for (int i = 0; i < Capture.VertexCount; i++)
                if (!ValidPoint(Capture.Positions[i])) Capture.Positions[i] = Vector3.zero;
            Upload(_mesh, Capture.Positions, Capture.Colours, Capture.Uvs, Capture.VertexCount, _indices, _parts);
        }

        /// <summary>
        /// Puts one capture's vertices and its parts' primitives in <paramref name="mesh"/>, replacing the last
        /// capture's whole. The arrays may be longer than what is used.
        /// </summary>
        public static void Upload(Mesh mesh, Vector3[] positions, Color[] colours, Vector2[] uvs, int vertices, int[] indices,
            List<(Material Material, int Pass, int First, int Count, MeshTopology Topology)> parts)
        {
            // The last capture goes first, triangles and all: Unity refuses a vertex upload that is smaller than
            // what the mesh's triangles still name, and the mesh then keeps the old vertices under the new parts
            // (flat squares where an effect's quads were some updates ago).
            mesh.Clear(true);
            // Use Unity's sized channel uploads so there are no uninitialized tail vertices.
            mesh.SetVertices(positions, 0, vertices, UploadFlags);
            mesh.SetColors(colours, 0, vertices, UploadFlags);
            mesh.SetUVs(0, uvs, 0, vertices, UploadFlags);
            mesh.indexFormat = IndexFormat.UInt32;
            mesh.subMeshCount = parts.Count;
            for (int i = 0; i < parts.Count; i++)
                mesh.SetIndices(indices, parts[i].First, parts[i].Count, parts[i].Topology, i, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 40000f);
        }

        /// <summary>
        /// Appends draw <paramref name="d"/>'s primitives to <paramref name="indices"/> from <paramref name="used"/> on,
        /// as capture-wide vertex indices, and returns the new count. A line-list draw (render data kind 1) gives two
        /// indices per line, any other draw three per triangle with the winding reversed for the X mirror. Primitives
        /// out of range, degenerate or with an invalid vertex are dropped; a trailing partial primitive is ignored.
        /// </summary>
        internal static int AppendPrimitives(Frame capture, Draw d, int[] indices, int used)
        {
            int stride = d.LineList ? 2 : 3;
            for (int k = 0; k <= d.IndexCount - stride; k += stride)
            {
                int a = capture.Indices[d.IndexFirst + k], b = capture.Indices[d.IndexFirst + k + 1];
                if (a >= d.Vertices || b >= d.Vertices || a == b) continue;
                a += d.First; b += d.First;
                if (!ValidVertex(capture, a) || !ValidVertex(capture, b)) continue;
                if (d.LineList)
                {
                    indices[used++] = a; indices[used++] = b;
                }
                else
                {
                    int c = capture.Indices[d.IndexFirst + k + 2];
                    if (c >= d.Vertices) continue;
                    c += d.First;
                    if (a == c || b == c || !ValidVertex(capture, c)) continue;
                    indices[used++] = a; indices[used++] = c; indices[used++] = b; // X mirror reverses winding.
                }
            }
            return used;
        }

        private static bool ValidVertex(Frame capture, int i) =>
            ValidPoint(capture.Positions[i]) && (KeepUnset || !Unset(capture.Colours[i]));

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
                        // The import gives upright rows (top first); the game samples its stored rows
                        // (bottom first) at v, so ClassicEffect samples these at (u, 1 - v).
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
