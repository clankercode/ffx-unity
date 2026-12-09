// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Copied from gd-ffx at dc64581; ffx-unity uses pinned local dependencies.
// Changes: Unity vectors and Unity-compatible numeric decoding.

#nullable enable
using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace FFXU.Api
{

/// <summary>
/// Reads the game-state API's encoding (ffx-rust's docs/state-api.md):
/// little-endian numbers, bool one byte, string a u16 byte count and UTF-8,
/// vectors and matrices as floats. The generated classes (GameStateApi.g.cs)
/// read their fields through it.
/// </summary>
public ref struct StateReader
{
    private readonly ReadOnlySpan<byte> _b;
    private int _at;

    public StateReader(ReadOnlySpan<byte> bytes)
    {
        _b = bytes;
        _at = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ReadOnlySpan<byte> Take(int n)
    {
        if ((uint)n > (uint)(_b.Length - _at))
            throw new FormatException("game-state snapshot cut short");
        var s = _b.Slice(_at, n);
        _at += n;
        return s;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte U8() => Take(1)[0];
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort U16() => BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint U32() => BinaryPrimitives.ReadUInt32LittleEndian(Take(4));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public short I16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int I32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float F32() => BitConverter.IsLittleEndian
        ? MemoryMarshal.Read<float>(Take(4))
        : BitConverter.Int32BitsToSingle(I32());
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double F64() => BitConverter.IsLittleEndian
        ? MemoryMarshal.Read<double>(Take(8))
        : BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(Take(8)));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Bool() => U8() != 0;
    public string Str() => Encoding.UTF8.GetString(Take(U16()));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector3 Vec3() => BitConverter.IsLittleEndian
        ? MemoryMarshal.Read<Vector3>(Take(12))
        : new Vector3(F32(), F32(), F32());
    public byte[] Bytes() => Take(U16()).ToArray();
    public byte[] Rgb() => Take(3).ToArray();

    public float[] Floats(int n) => Floats(null, n);

    // ---- reading into what a snapshot read before holds (StateApi.Decode's `into`) ----

    /// <summary>A string; <paramref name="was"/> itself when the text is the same (no new string).</summary>
    public string Str(string? was)
    {
        var b = Take(U16());
        if (was != null && was.Length == b.Length)
        {
            int i = 0;
            while (i < b.Length && b[i] < 0x80 && b[i] == was[i])
                i++;
            if (i == b.Length)
                return was;
        }
        return Encoding.UTF8.GetString(b);
    }

    /// <summary>Bytes, into <paramref name="was"/> when it has the length.</summary>
    public byte[] Bytes(byte[]? was) => Fill(was, U16());

    /// <summary>Three bytes, into <paramref name="was"/> when it has three.</summary>
    public byte[] Rgb(byte[]? was) => Fill(was, 3);

    private byte[] Fill(byte[]? was, int n)
    {
        var b = Take(n);
        if (was == null || was.Length != n)
            return b.ToArray();
        b.CopyTo(was);
        return was;
    }

    /// <summary><paramref name="n"/> floats, into <paramref name="was"/> when it has that many.</summary>
    public float[] Floats(float[]? was, int n)
    {
        if ((uint)n > (uint)(_b.Length - _at) / 4u)
            throw new FormatException("game-state snapshot cut short");
        if (n == 0) return was != null && was.Length == 0 ? was : Array.Empty<float>();
        var f = was != null && was.Length == n ? was : new float[n];
        if (BitConverter.IsLittleEndian)
        {
            var bytes = Take(n * 4);
            MemoryMarshal.Cast<byte, float>(bytes).CopyTo(f);
            return f;
        }
        for (int i = 0; i < n; i++)
            f[i] = F32();
        return f;
    }
}
}
