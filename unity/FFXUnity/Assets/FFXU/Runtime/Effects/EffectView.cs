// Ported from gd-ffx (https://github.com/yutamago/gd-ffx, commit dc64581), godot/src/EffectView.cs and Remaster/EffectOwners.cs.
// Copyright (c) the gd-ffx contributors. Licensed under MIT OR Apache-2.0
// (see THIRD-PARTY-NOTICES.md). Changes for Unity: stable IDs and lifecycle without stand-in particles.
using System;
using System.Collections.Generic;
using FFXU.Api;

namespace FFXU.Runtime.Effects
{
    internal sealed class EffectView
    {
        private readonly Dictionary<ushort, uint> _playing = new(64);
        private readonly HashSet<ushort> _seen = new(64);
        private readonly List<ushort> _ended = new(32);
        internal int Started { get; private set; }

        internal void Tick(Snapshot s)
        {
            _seen.Clear();
            foreach (var e in s.Effects.Running)
            {
                if (e.Ended) continue;
                _seen.Add(e.Slot);
                if (_playing.TryGetValue(e.Slot, out var id) && id == e.Id) continue;
                _playing[e.Slot] = e.Id; Started++;
            }
            _ended.Clear();
            foreach (var e in _playing) if (!_seen.Contains(e.Key)) _ended.Add(e.Key);
            foreach (var slot in _ended) _playing.Remove(slot);
        }
    }

    internal sealed class EffectOwners
    {
        public byte[] Bytes = new byte[4096];
        private int _count;
        private readonly Dictionary<(uint, string), string> _ids = new(128);
        private readonly Dictionary<uint, uint> _flags = new(128);
        /// <summary>Matches <c>fxowner.rs</c> <c>PLACED_BY_MATRIX</c> (<c>0x10f</c>): stuck to a character/object (<c>0x0f</c>) or placed by script matrix (<c>0x100</c>).</summary>
        internal const uint PlacedByMatrixMask = 0x10fu;

        public bool Index(int length, int expected)
        {
            _count = 0;
            _flags.Clear();
            if (length < 4 || length > Bytes.Length) return false;
            uint n = EffectDrawView.U32(Bytes, 0);
            if (n != expected || n > (length - 4) / 4 || (length - 4 - 4L * n) % 20 != 0) return false;
            _count = (int)n;
            int at = 4 + 4 * _count;
            while (at + 20 <= length)
            {
                uint word = EffectDrawView.U32(Bytes, at);
                uint flags = EffectDrawView.U32(Bytes, at + 16);
                _flags[word] = flags;
                at += 20;
            }
            return true;
        }

        /// <summary>Whether draw <paramref name="index"/>'s field-program owner is placed by display matrix (stuck to actor/object or script-placed). Zero allocations.</summary>
        public bool PlacedByMatrixAt(int index)
        {
            if (index < 0 || index >= _count || _flags.Count == 0) return false;
            uint word = EffectDrawView.U32(Bytes, 4 + 4 * index);
            return _flags.TryGetValue(word, out uint flags) && (flags & PlacedByMatrixMask) != 0;
        }

        // The wire order is the capture draw order, not the actor or position order.
        public string IdAt(int index, string level)
        {
            if (index >= _count) return null;
            uint word = EffectDrawView.U32(Bytes, 4 + 4 * index);
            uint kind = word >> 24, number = word & 0xffffff;
            if (kind != 1 && kind != 2) return null;
            var key = (word, kind == 1 ? level : "");
            if (_ids.TryGetValue(key, out string id)) return id;
            if (kind == 2) id = $"magic-{number:x4}";
            else
            {
                int end = level.Length;
                while (end > 0 && level[end - 1] == '/') end--;
                int start = end;
                while (start > 0 && level[start - 1] != '/') start--;
                id = $"{level.Substring(start, end - start)}-fp{number}";
            }
            return _ids[key] = id;
        }
    }
}
