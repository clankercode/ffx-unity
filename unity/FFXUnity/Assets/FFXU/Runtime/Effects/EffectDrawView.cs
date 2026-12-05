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

        public struct Draw
        {
            public ulong Key;
            public uint Flags;
            public string Texture;
            public bool LineList;
            public int First, Vertices, IndexFirst, IndexCount, Pass, Technique, AddressU, AddressV, BlendAt;
        }

        public readonly struct Event
        {
            public readonly uint Kind, Word0, Word1;
            public Event(uint kind, uint word0, uint word1) { Kind = kind; Word0 = word0; Word1 = word1; }
        }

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
            private readonly Dictionary<uint, List<string>> _names = new();

            public Frame() : this(8192, 16384) { }

            /// <summary>Lane B43: a frame sized for <paramref name="vertices"/> and <paramref name="indices"/> (it grows as needed).</summary>
            internal Frame(int vertices, int indices)
            {
                Positions = new Vector3[Math.Max(vertices, 16)];
                Colours = new Color[Positions.Length];
                Uvs = new Vector2[Positions.Length];
                Indices = new int[Math.Max(indices, 16)];
                Blends = new byte[vertices >= 8192 ? 2048 : 64];
            }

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
                Draws.Clear(); Events.Clear(); VertexCount = IndexCount = BlendCount = 0;
                DistortionFlags = 0; DistortionVertices = DistortionIndices = 0; Blur = 0; Update = 0; GlowAfterMain = false;
            }

            public bool Decode(byte[] bytes, int length)
            {
                Clear();
                if (length < 24 || length > bytes.Length || !Read(bytes.AsSpan(0, length))) { Clear(); return false; }
                return true;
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

            private bool Read(ReadOnlySpan<byte> b)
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
                    var pos = MemoryMarshal.Cast<byte, Vector3>(b.Slice(at, 12 * (int)v)); at += 12 * (int)v;
                    for (int k = 0; k < pos.Length; ++k) Positions[d.First + k] = Gd.Space.Point(pos[k]);
                    MemoryMarshal.Cast<byte, Color>(b.Slice(at, 16 * (int)v)).CopyTo(Colours.AsSpan(d.First)); at += 16 * (int)v;
                    MemoryMarshal.Cast<byte, Vector2>(b.Slice(at, 8 * (int)v)).CopyTo(Uvs.AsSpan(d.First)); at += 8 * (int)v;
                    for (int k = 0; k < n; ++k, at += 2) Indices[d.IndexFirst + k] = U16(b, at);
                    Draws.Add(d);
                }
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

        internal static void Grow<T>(ref T[] array, int count)
        {
            if (count > array.Length) Array.Resize(ref array, Math.Max(count, array.Length * 2));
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
            public bool Write, Textured;
            public BlendMode Src, Dst, SrcAlpha, DstAlpha;
            public BlendOp Op, AlphaOp;
            public bool Equals(Look o) => Form == o.Form && Mask == o.Mask && U == o.U && V == o.V && Test == o.Test &&
                Write == o.Write && Textured == o.Textured && Src == o.Src && Dst == o.Dst && SrcAlpha == o.SrcAlpha &&
                DstAlpha == o.DstAlpha && Op == o.Op && AlphaOp == o.AlphaOp;
            public override bool Equals(object o) => o is Look other && Equals(other);
            public override int GetHashCode() => HashCode.Combine(Form, Mask, U, V, Test, Write, (int)Src, (int)Dst);
        }

        public static int Blend(uint flags) => (flags & 16) != 0 ? 2 : (flags & 2) != 0 ? 1 : 0;
        // Use the real D3D blend here rather than the Godot shader's emulation of One and Zero.
        public static Look LookOf(Draw d, byte[] blends = null)
        {
            uint flags = ShaderFlags.Contains(d.Flags) ? d.Flags : d.Flags & 8;
            bool textured = (flags & 8) != 0, framebuffer = d.Texture == FrameBufferName;
            var result = new Look { Textured = textured || framebuffer, Test = (flags & 0x800) != 0 ? CompareFunction.Always : CompareFunction.LessEqual,
                Write = (flags & 0x40) != 0, Mask = 15, U = d.AddressU, V = d.AddressV,
                Src = BlendMode.SrcAlpha, Dst = BlendMode.OneMinusSrcAlpha, SrcAlpha = BlendMode.One, DstAlpha = BlendMode.OneMinusSrcAlpha };
            if (framebuffer) return result;
            int fallback = Blend(d.Flags);
            if (fallback != 0) { result.Dst = BlendMode.One; result.Op = fallback == 2 ? BlendOp.ReverseSubtract : BlendOp.Add; }
            if (blends == null || d.BlendAt < 0) return result;
            int at = d.BlendAt;
            result.Form = textured ? ((flags & 16) != 0 || d.Technique == 1 ? 1 : 0) : ((flags & 2) != 0 ? 2 : 3);
            int mask = blends[at + 7]; // D3D uses R=1, B=4; Unity uses R=8, B=2.
            result.Mask = ((mask & 1) << 3) | ((mask & 2) << 1) | ((mask & 4) >> 1) | ((mask & 8) >> 3);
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
