// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/EffectDrawView.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: kept wire buffers and native render states.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    public sealed partial class EffectDrawView
    {
        public const int PassMain = 0, PassDtt = 1, PassAfterPost = 2;
        public const string FrameBufferName = "FrameBuffer";
        /// <summary>Lane B354: second screen-copy target name used by <c>pppCreateD3D11FrameBufferData</c> (<c>0x20000000</c>).</summary>
        public const string D3D11FrameBufferName = "D3D11FrameBuffer";
        /// <summary>Lane B354: Render World To Texture top-down battlefield floor snapshot (<c>movie_disp2</c>).</summary>
        public const string RwttTextureName = "RWTT";
        public static bool IsFrameBuffer(string texture) => texture == FrameBufferName || texture == D3D11FrameBufferName;
        /// <summary>Lane B163: the texture the game's texture-video draws sample (flags 0x40000): the open
        /// <c>*_480</c> movie's picture (<see cref="Media.TextureVideo"/>), not a file texture.</summary>
        public const string VideoTextureName = "VideoTexture";
        /// <summary>Lane B163: the colour form of a texture-video draw: the picture times the vertex colour, opaque.</summary>
        public const int VideoForm = 4;
        /// <summary>Lane B354: <c>VSP_GROUND_SPECIAL</c> (<c>0x80000000</c>, <c>VfxGroundSpecialShader.fx</c>): RWTT where <c>|worldY| &gt; 0.1</c>, scene copy otherwise.</summary>
        public const int GroundSpecialForm = 5;
        /// <summary>Lane B354: <c>VSP_PERS_Z_BUF_CLEAR</c> (<c>0x10000000</c>, <c>VfxPersZClearShader.fx</c>): perspective mesh clearing depth to far.</summary>
        public const int PersZClearForm = 6;
        /// <summary>Lane B354: <c>VSP_Z_BUF_CLEAR</c> (<c>0x40000000</c>, <c>VfxZClearShader.fx</c>): clip-space quad clearing depth.</summary>
        public const int ZClearForm = 7;
        /// <summary>Lane B354: <c>VSP_GRAY_SCALE</c> (<c>0x4000</c>, <c>VfxGrayScaleShader.fx</c>): textured grayscale shatter mesh.</summary>
        public const int GrayScaleForm = 8;
        /// <summary>Lane B354: <c>VSP_NOISE_BLUR</c> (<c>0x20000000</c>) / <c>VSP_NOISE_BLUR_ADDITIVE</c> (<c>0x08000000</c>): clip-space textured with 2x vertex colour.</summary>
        public const int ClipSpaceTexForm = 9;
        /// <summary>Lane B354: <c>VSP_SCREEN_FILTER</c> (<c>0x10000</c>, <c>VfxScreenFilterShader.fx</c>): clip-space screen copy with 1x vertex colour.</summary>
        public const int ClipSpaceScreenFilterForm = 10;
        /// <summary>Lane B354: <c>VSP_DTT_SPECIAL</c> (<c>0x1000</c>, <c>VfxDttSpecialShader.fx</c>): textured with 1x vertex colour and unit texture alpha.</summary>
        public const int DttSpecialForm = 11;

        public struct Draw
        {
            public ulong Key;
            public uint Flags;
            public string Texture;
            public bool LineList;
            public int First, Vertices, HeldVertices, IndexFirst, IndexCount, Pass, Technique, AddressU, AddressV, BlendAt;
            /// <summary>Lane B261: vertices drawn this update (excluding newly grown slots held back by <see cref="GrowthHold"/>).</summary>
            internal int VisibleVertices => HeldVertices > 0 ? Math.Max(0, Vertices - HeldVertices) : Vertices;
        }

        public readonly struct Event
        {
            public readonly uint Kind, Word0, Word1;
            public Event(uint kind, uint word0, uint word1) { Kind = kind; Word0 = word0; Word1 = word1; }
        }

        internal const int InitialVertices = 16384, InitialIndices = 32768;

        public sealed class Frame
        {
            public readonly List<Draw> Draws = new List<Draw>(256);
            public readonly List<Event> Events = new List<Event>(64);
            public Vector3[] Positions;
            public Color[] Colours;
            public Vector2[] Uvs;
            public int[] Indices;
            public byte[] Blends;
            public uint Update { get; private set; }
            public bool GlowAfterMain { get; private set; }
            public int VertexCount, IndexCount, BlendCount, DistortionVertices, DistortionIndices;
            public Vector2[] DistortionPositions = new Vector2[81], DistortionUvs = new Vector2[81];
            public Color[] DistortionColours = new Color[81];
            public int[] DistortionTriangles = new int[384];
            public uint DistortionFlags;
            public float Blur;
            private readonly Dictionary<uint, List<string>> _names;

            // Lane B76: what each vertex is, worked out once as the capture is decoded instead of in every pass over
            // it (the build's primitives, Sanitise, the blend's starts): PointValid (EffectDrawView.ValidPoint) and
            // ColourSet (not Unset). Known only for a decoded capture (Clear forgets them); any other frame works
            // them out when asked (VertexFlags).
            internal const byte PointValid = 1, ColourSet = 2;
            // (pre-sized for frames that decode; empty for the always-1x states, which are only copied into)
            private byte[] _flags;
            private bool _flagsKnown;
            // decoded vertices whose point is out of range: Sanitise's work (0: nothing to do)
            private int _invalidPoints;
            // the decode's scratch for a draw's 16-bit indices
            private ushort[] _wireIndices;

            public Frame() : this(InitialVertices, InitialIndices, decodes: true) { }

            /// <summary>
            /// Lane B43: a frame sized for <paramref name="vertices"/> and <paramref name="indices"/> (it grows as needed).
            /// Lane B312: <paramref name="decodes"/> pre-sizes the decode's scratch (vertex flags, wire indices, names) so
            /// a large capture decodes without allocating; frames that are only copied into (the always-1x states, up to
            /// 160 of them) leave it empty.
            /// </summary>
            internal Frame(int vertices, int indices, bool decodes = false)
            {
                bool main = vertices >= 8192;
                Positions = new Vector3[Math.Max(vertices, 16)];
                Colours = new Color[Positions.Length];
                Uvs = new Vector2[Positions.Length];
                Indices = new int[Math.Max(indices, 16)];
                Blends = new byte[main ? 2048 : 64];
                _flags = decodes ? new byte[Positions.Length] : Array.Empty<byte>();
                _wireIndices = decodes ? new ushort[Math.Max(indices, 16)] : Array.Empty<ushort>();
                _names = new Dictionary<uint, List<string>>(decodes ? 128 : 0);
            }

            /// <summary>For the tests: bytes held by the decode's scratch (vertex flags and wire indices).</summary>
            internal int DecodeScratchBytesForTest => _flags.Length + 2 * _wireIndices.Length;

            private string Name(ReadOnlySpan<byte> bytes)
            {
                if (bytes.IsEmpty) return string.Empty;
                uint hash = 2166136261;
                foreach (byte b in bytes) hash = unchecked((hash ^ b) * 16777619);
                if (_names.TryGetValue(hash, out var names))
                    foreach (string name in names)
                    {
                        if (name.Length != bytes.Length) continue;
                        int i = 0;
                        while (i < bytes.Length && name[i] == bytes[i] && bytes[i] < 128) ++i;
                        if (i == bytes.Length) return name;
                    }
                else _names.Add(hash, names = new List<string>(1));
                // Effect paths are ASCII in the game; cache non-ASCII names losslessly too.
                string text = Encoding.UTF8.GetString(bytes);
                foreach (var name in names) if (name == text) return name;
                names.Add(text);
                return text;
            }

            internal void Clear()
            {
                _flagsKnown = false; _invalidPoints = 0;
                Draws.Clear(); Events.Clear(); VertexCount = IndexCount = BlendCount = 0;
                DistortionFlags = 0; DistortionVertices = DistortionIndices = 0; Blur = 0; Update = 0; GlowAfterMain = false;
            }

            public bool Decode(byte[] bytes, int length) => Decode(bytes, length, false);

            /// <summary>Lane B76: <paramref name="reference"/> decodes the vertices as before the lane (a vertex at a
            /// time, no flags), for the checks that the one-pass decode gives the same capture.</summary>
            internal bool Decode(byte[] bytes, int length, bool reference)
            {
                Clear();
                if (length < 24 || length > bytes.Length || !Read(bytes.AsSpan(0, length), reference)) { Clear(); return false; }
                if (reference) _flagsKnown = false;
                return true;
            }

            /// <summary>
            /// Lane B76: each vertex's flags (<see cref="PointValid"/>, <see cref="ColourSet"/>) for the first
            /// <see cref="VertexCount"/> vertices as they are now: kept from the decode (and Sanitise), else worked out
            /// afresh for a frame filled another way (the always-1x mix, the checks).
            /// </summary>
            internal byte[] VertexFlags()
            {
                if (_flagsKnown) return _flags;
                Grow(ref _flags, VertexCount);
                for (int i = 0; i < VertexCount; i++) _flags[i] = Flag(Positions[i], Colours[i]);
                return _flags;
            }

            /// <summary>
            /// Lane B76: <see cref="EffectDrawView.Sanitise"/> on this frame: every vertex whose point is out of range
            /// moves to the origin (and its flags say its point is valid). A decoded capture knows whether it has any
            /// such vertex, so the pass is skipped where none is (most captures).
            /// </summary>
            internal void SanitisePositions()
            {
                if (!_flagsKnown) { Sanitise(Positions, VertexCount); return; }
                if (_invalidPoints == 0) return;
                for (int i = 0; i < VertexCount; i++)
                    if ((_flags[i] & PointValid) == 0) { Positions[i] = Vector3.zero; _flags[i] |= PointValid; }
                _invalidPoints = 0;
            }

            public bool ApplyTopologies(byte[] bytes, int length)
            {
                if (length != Draws.Count || length > bytes.Length) return false;
                for (int i = 0; i < length; ++i)
                    if (bytes[i] > 1) return false;
                for (int i = 0; i < length; ++i)
                {
                    var draw = Draws[i];
                    draw.LineList = bytes[i] == 1;
                    Draws[i] = draw;
                }
                return true;
            }

            private bool Read(ReadOnlySpan<byte> b, bool reference)
            {
                if (U32(b, 0) != 0x52445846) return false;
                int version = U16(b, 4);
                if (version < 1 || version > 5) return false;
                GlowAfterMain = (U16(b, 6) & 1) != 0;
                Update = U32(b, 8);
                uint events = U32(b, 16), draws = U32(b, 20);
                int at = 24, eventSize = version >= 3 ? 20 : 16;
                if (events > (b.Length - at) / eventSize) return false;
                for (int i = 0; i < events; ++i, at += eventSize)
                    Events.Add(new Event(U32(b, at), U32(b, at + 8), U32(b, at + 12)));
                for (int i = 0; i < draws; ++i)
                {
                    if (b.Length - at < 24) return false;
                    var d = new Draw { Key = U32(b, at + 4) | ((ulong)U32(b, at + 8) << 32), Flags = U32(b, at + 16),
                        Pass = version >= 3 ? b[at + 23] : 0, AddressU = 1, AddressV = 1, BlendAt = -1 };
                    at += 24;
                    if (version >= 4)
                    {
                        if (b.Length - at < 2) return false;
                        d.Technique = b[at++];
                        int count = b[at++];
                        if (b.Length - at < 8 * count) return false;
                        if (count != 0)
                        {
                            Grow(ref Blends, BlendCount + 8);
                            b.Slice(at, 8).CopyTo(Blends.AsSpan(BlendCount));
                            d.BlendAt = BlendCount; BlendCount += 8;
                        }
                        at += 8 * count;
                    }
                    if (version >= 5)
                    {
                        if (b.Length == at) return false;
                        if (b[at++] != 0)
                        {
                            if (b.Length - at < 19) return false;
                            d.AddressU = b[at]; d.AddressV = b[at + 1]; at += 19;
                        }
                    }
                    if (b.Length - at < 50) return false;
                    at += 48;
                    int tl = U16(b, at); at += 2;
                    if (b.Length - at < tl + 8) return false;
                    d.Texture = Name(b.Slice(at, tl)); at += tl;
                    uint v = U32(b, at), n = U32(b, at + 4); at += 8;
                    if (36L * v + 2L * n > b.Length - at) return false;
                    d.Vertices = (int)v; d.IndexCount = (int)n; d.First = VertexCount; d.IndexFirst = IndexCount;
                    VertexCount += (int)v; IndexCount += (int)n;
                    Grow(ref Positions, VertexCount); Grow(ref Colours, VertexCount); Grow(ref Uvs, VertexCount); Grow(ref Indices, IndexCount);
                    if (reference)
                    {
                        // before lane B76 (kept for the checks)
                        var pos = MemoryMarshal.Cast<byte, Vector3>(b.Slice(at, 12 * (int)v)); at += 12 * (int)v;
                        for (int k = 0; k < pos.Length; ++k) Positions[d.First + k] = Gd.Space.Point(pos[k]);
                        MemoryMarshal.Cast<byte, Color>(b.Slice(at, 16 * (int)v)).CopyTo(Colours.AsSpan(d.First)); at += 16 * (int)v;
                        MemoryMarshal.Cast<byte, Vector2>(b.Slice(at, 8 * (int)v)).CopyTo(Uvs.AsSpan(d.First)); at += 8 * (int)v;
                        for (int k = 0; k < n; ++k, at += 2) Indices[d.IndexFirst + k] = U16(b, at);
                        Draws.Add(d);
                        continue;
                    }
                    Grow(ref _flags, VertexCount);
                    // lane B76: block copies, then one pass over the draw's vertices: the X mirror
                    // (Gd.Space.Point: -x, y, z) and what each vertex is (see VertexFlags)
                    MemoryMarshal.Cast<byte, Vector3>(b.Slice(at, 12 * (int)v)).CopyTo(Positions.AsSpan(d.First)); at += 12 * (int)v;
                    MemoryMarshal.Cast<byte, Color>(b.Slice(at, 16 * (int)v)).CopyTo(Colours.AsSpan(d.First)); at += 16 * (int)v;
                    MemoryMarshal.Cast<byte, Vector2>(b.Slice(at, 8 * (int)v)).CopyTo(Uvs.AsSpan(d.First)); at += 8 * (int)v;
                    var positions = Positions; var colours = Colours; var flags = _flags;
                    for (int k = d.First, end = d.First + (int)v; k < end; ++k)
                    {
                        ref var p = ref positions[k];
                        p.x = -p.x;
                        // Flag(p, c), written out (Mono doesn't inline it)
                        int f = p.x < 1e7f && p.x > -1e7f && p.y < 1e7f && p.y > -1e7f && p.z < 1e7f && p.z > -1e7f ? PointValid : 0;
                        if (f == 0) _invalidPoints++;
                        ref readonly var c = ref colours[k];
                        if (c.r >= -.001f && c.r <= 8 && c.g >= -.001f && c.g <= 8 && c.b >= -.001f && c.b <= 8 && c.a >= -.001f && c.a <= 8)
                            f |= ColourSet;
                        flags[k] = (byte)f;
                    }
                    if (BitConverter.IsLittleEndian)
                    {
                        // the wire's 16-bit indices, one block copy into a scratch array (Unity's Mono indexes spans slowly)
                        Grow(ref _wireIndices, (int)n);
                        MemoryMarshal.Cast<byte, ushort>(b.Slice(at, 2 * (int)n)).CopyTo(_wireIndices); at += 2 * (int)n;
                        var wire = _wireIndices; var indices = Indices;
                        for (int k = 0, to = d.IndexFirst; k < n; ++k, ++to) indices[to] = wire[k];
                    }
                    else for (int k = 0; k < n; ++k, at += 2) Indices[d.IndexFirst + k] = U16(b, at);
                    Draws.Add(d);
                }
                _flagsKnown = !reference;
                if (version == 1) return at == b.Length;
                if (b.Length - at < 16) return false;
                DistortionFlags = U32(b, at); Blur = BitConverter.Int32BitsToSingle((int)U32(b, at + 4));
                uint dv = U32(b, at + 8), dn = U32(b, at + 12); at += 16;
                if (32L * dv + 2L * dn != b.Length - at) return false;
                if ((DistortionFlags & 1) == 0) return dv == 0 && dn == 0;
                DistortionVertices = (int)dv; DistortionIndices = (int)dn;
                Grow(ref DistortionPositions, (int)dv); Grow(ref DistortionUvs, (int)dv);
                Grow(ref DistortionColours, (int)dv); Grow(ref DistortionTriangles, (int)dn);
                MemoryMarshal.Cast<byte, Vector2>(b.Slice(at, 8 * (int)dv)).CopyTo(DistortionPositions); at += 8 * (int)dv;
                MemoryMarshal.Cast<byte, Vector2>(b.Slice(at, 8 * (int)dv)).CopyTo(DistortionUvs); at += 8 * (int)dv;
                MemoryMarshal.Cast<byte, Color>(b.Slice(at, 16 * (int)dv)).CopyTo(DistortionColours); at += 16 * (int)dv;
                for (int k = 0; k < dn; ++k, at += 2) DistortionTriangles[k] = U16(b, at);
                return true;
            }
        }

        /// <summary>
        /// Lane B76: a vertex's flags (<see cref="Frame.PointValid"/>, <see cref="Frame.ColourSet"/>): exactly
        /// <see cref="ValidPoint"/> and not <see cref="Unset"/>, written out (Mono calls the Mathf and Vector3 helpers).
        /// </summary>
        internal static byte Flag(in Vector3 p, in Color c)
        {
            int f = p.x < 1e7f && p.x > -1e7f && p.y < 1e7f && p.y > -1e7f && p.z < 1e7f && p.z > -1e7f ? Frame.PointValid : 0;
            if (c.r >= -.001f && c.r <= 8 && c.g >= -.001f && c.g <= 8 && c.b >= -.001f && c.b <= 8 && c.a >= -.001f && c.a <= 8)
                f |= Frame.ColourSet;
            return (byte)f;
        }

        internal static int NextCapacity(int current, int needed)
        {
            int size = current > 16 ? current : 16;
            while (size < needed)
            {
                if (size >= 0x40000000) return needed;
                size <<= 1;
            }
            return size;
        }

        internal static void Grow<T>(ref T[] array, int count)
        {
            if (count > array.Length) Array.Resize(ref array, NextCapacity(array.Length, count));
        }
        internal static int U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b.Slice(at));
        internal static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(at));

        private static readonly HashSet<uint> ShaderFlags = new()
        {
            0x8, 0xa, 0x9, 0x1, 0xb, 0x0, 0x18, 0x28, 0x10, 0x20, 0x2, 0x48, 0x100048, 0x8048, 0x4a, 0x49, 0x4b,
            0x40, 0x58, 0x68, 0x50, 0x42, 0x8a, 0x240, 0x248, 0x8248, 0x3, 0x19, 0x29, 0x408, 0x80a, 0x802, 0x11,
            0x8b, 0x40000000, 0x808, 0x1000, 0x249, 0x848, 0x2848, 0x4000, 0x98, 0x20000000, 0x08000000,
            0x10000000, 0x800a, 0x10000, 0x80b, 0x803, 0x400, 0x208, 0x01000008, 0x02000008, 0x02000000,
            0x20248, 0x20008, 0x108, 0x40000, 0x80008, 0x80000000
        };

        public struct Look : IEquatable<Look>
        {
            public int Form, Mask, U, V;
            public CompareFunction Test;
            public CullMode Cull;
            public float AlphaClip;
            public bool Write, Textured;
            public BlendMode Src, Dst, SrcAlpha, DstAlpha;
            public BlendOp Op, AlphaOp;
            public bool IsDepthClear => Form == PersZClearForm || Form == ZClearForm;
            public bool IsGroundSpecial => Form == GroundSpecialForm;
            public bool NeedsScreenCopy => Form == GroundSpecialForm;
            public bool IgnoresVertexColour => Form == GroundSpecialForm || Form == PersZClearForm || Form == ZClearForm;
            public bool Equals(Look o) => Form == o.Form && Mask == o.Mask && U == o.U && V == o.V && Test == o.Test &&
                Cull == o.Cull && AlphaClip == o.AlphaClip &&
                Write == o.Write && Textured == o.Textured && Src == o.Src && Dst == o.Dst && SrcAlpha == o.SrcAlpha &&
                DstAlpha == o.DstAlpha && Op == o.Op && AlphaOp == o.AlphaOp;
            public override bool Equals(object o) => o is Look other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Form, Mask, U, V,
                (int)Test | ((int)Cull << 4) | (Write ? 128 : 0), AlphaClip, (int)Src, (int)Dst);
        }

        public static int Blend(uint flags) => (flags & 16) != 0 ? 2 : (flags & 2) != 0 ? 1 : 0;
        // Use the real D3D blend here rather than the Godot shader's emulation of One and Zero.
        public static Look LookOf(Draw d, byte[] blends = null)
        {
            uint flags = ShaderFlags.Contains(d.Flags) ? d.Flags : d.Flags & 8;
            bool video = d.Texture == VideoTextureName;
            // lane B354: exclusive special VSP shaders in vfxShader_fx.txt omit bit 0x8 (VSP_ENABLE_TEXTURE)
            // even though their pixel shaders sample TextureSampler (or CCTexture / FrameBuffer / RWTT), and
            // override depth test/write/cull/alpha-clip states directly in their .fx passes.
            bool groundSpecial = (flags & 0x80000000u) != 0;
            bool zClear = (flags & 0x40000000u) != 0;
            bool persZClear = (flags & 0x10000000u) != 0;
            bool noiseBlur = (flags & 0x20000000u) != 0;
            bool noiseBlurAdd = (flags & 0x08000000u) != 0;
            bool screenFilter = (flags & 0x00010000u) != 0;
            bool grayScale = (flags & 0x00004000u) != 0;
            bool dttSpecial = (flags & 0x00001000u) != 0;
            bool depthClear = zClear || persZClear;
            bool specialTextured = groundSpecial || grayScale || noiseBlur || noiseBlurAdd || screenFilter || dttSpecial;
            // lane B163: a texture-video draw's flags carry no texture bit (0x40000), yet its shader samples the movie
            bool textured = !depthClear && ((flags & 8u) != 0 || video || specialTextured);
            bool framebuffer = !depthClear && IsFrameBuffer(d.Texture);
            bool testAlways = (flags & 0x800u) != 0 || depthClear || noiseBlur || noiseBlurAdd || screenFilter;
            bool writeDepth = (flags & 0x40u) != 0 || groundSpecial || depthClear || screenFilter;
            // D3D11 NClip VFX passes set CullMode=FRONT, FrontCounterClockwise=false (cull CW, keep CCW).
            // World and camera are both X-mirrored (preserving screen winding), and AppendPrimitives swaps (b, c),
            // turning D3D11 CW into Unity CCW (back), so CullMode.Back (matching ClassicMaterials.StateOf).
            CullMode cull = (flags & 0x8000u) != 0 ? CullMode.Back : CullMode.Off;
            // Exact DXBC alpha-clip thresholds across VfxZWriteAlphaTestShader (0x100048: 0.03),
            // VfxETNBledingZWriteShader / VfxETNBlendingZWriteLightShader (0x248 / 0x20248: 0.01),
            // and VfxETNBledingShader (0x208: 0.003); 0x8248 (NClip) and 0x249 (ZMat) have no discard.
            float alphaClip = (flags & 0x100000u) != 0 ? 0.03f
                : (flags == 0x248u || flags == 0x20248u) ? 0.01f
                : flags == 0x208u ? 0.003f
                : 0f;
            int specialForm = groundSpecial ? GroundSpecialForm
                : persZClear ? PersZClearForm
                : zClear ? ZClearForm
                : grayScale ? GrayScaleForm
                : (noiseBlur || noiseBlurAdd) ? ClipSpaceTexForm
                : screenFilter ? ClipSpaceScreenFilterForm
                : dttSpecial ? DttSpecialForm
                : -1;
            var result = new Look {
                Form = specialForm >= 0 ? specialForm : 0,
                Textured = textured || framebuffer,
                Test = testAlways ? CompareFunction.Always : CompareFunction.LessEqual,
                Cull = cull,
                AlphaClip = alphaClip,
                Write = writeDepth,
                Mask = depthClear ? 0 : 15,
                U = d.AddressU, V = d.AddressV,
                Src = (groundSpecial || screenFilter || dttSpecial) ? BlendMode.One : BlendMode.SrcAlpha,
                Dst = (groundSpecial || screenFilter) ? BlendMode.Zero
                    : noiseBlurAdd ? BlendMode.One
                    : BlendMode.OneMinusSrcAlpha,
                SrcAlpha = BlendMode.One,
                DstAlpha = (groundSpecial || screenFilter) ? BlendMode.Zero : BlendMode.OneMinusSrcAlpha
            };
            if (framebuffer && !noiseBlur && !noiseBlurAdd && !screenFilter && !dttSpecial) return result;
            int fallback = Blend(d.Flags);
            if (!groundSpecial && !depthClear && !screenFilter && !noiseBlurAdd && !dttSpecial && fallback != 0)
            {
                result.Dst = BlendMode.One;
                result.Op = fallback == 2 ? BlendOp.ReverseSubtract : BlendOp.Add;
            }
            if (blends == null || d.BlendAt < 0) return result;
            int at = d.BlendAt;
            result.Form = specialForm >= 0 ? specialForm
                : video ? VideoForm
                : textured ? ((flags & 16) != 0 || d.Technique == 1 ? 1 : 0)
                : ((flags & 2) != 0 ? 2 : 3);
            int mask = blends[at + 7]; // D3D uses R=1, B=4; Unity uses R=8, B=2.
            result.Mask = depthClear ? 0 : (((mask & 1) << 3) | ((mask & 2) << 1) | ((mask & 4) >> 1) | ((mask & 8) >> 3));
            if (blends[at] == 0)
            {
                result.Src = result.SrcAlpha = BlendMode.One; result.Dst = result.DstAlpha = BlendMode.Zero;
                result.Op = result.AlphaOp = BlendOp.Add;
            }
            else
            {
                result.Src = Factor(blends[at + 1], result.Src); result.Dst = Factor(blends[at + 2], result.Dst);
                result.Op = Operation(blends[at + 3], result.Op);
                result.SrcAlpha = Factor(blends[at + 4], result.SrcAlpha); result.DstAlpha = Factor(blends[at + 5], result.DstAlpha);
                result.AlphaOp = Operation(blends[at + 6], result.AlphaOp);
            }
            return result;
        }

        private static BlendMode Factor(int value, BlendMode otherwise) => value switch
        {
            1 => BlendMode.Zero, 2 => BlendMode.One, 3 => BlendMode.SrcColor, 4 => BlendMode.OneMinusSrcColor,
            5 => BlendMode.SrcAlpha, 6 => BlendMode.OneMinusSrcAlpha, 7 => BlendMode.DstAlpha, 8 => BlendMode.OneMinusDstAlpha,
            9 => BlendMode.DstColor, 10 => BlendMode.OneMinusDstColor, 11 => BlendMode.SrcAlphaSaturate, _ => otherwise
        };
        private static BlendOp Operation(int value, BlendOp otherwise) => value switch
        {
            1 => BlendOp.Add, 2 => BlendOp.Subtract, 3 => BlendOp.ReverseSubtract, 4 => BlendOp.Min, 5 => BlendOp.Max, _ => otherwise
        };
    }
}
