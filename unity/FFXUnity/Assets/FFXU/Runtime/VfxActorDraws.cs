#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Interop;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Lane B181 (battle-visuals-2): tracks characters that the game draws through
    /// <c>PhyreScene_DrawMostVFX</c> (<c>Ps2Lighting</c> / <c>DrawCharacter</c>) or fades via
    /// <c>graphicCharacterInstanceSetMeshAlpha</c> — notably aeon KO, dismiss and summon
    /// (<c>opu_mdc</c>). Those effects hide the normal character pass (<c>Actor.Drawn = false</c>)
    /// while smoothly fading the mesh alpha, so keeping the model shown with the interpolated mesh
    /// opacity avoids one-frame disappearance in both Classic and Remastered looks.
    /// </summary>
    internal sealed class VfxActorDraws
    {
        internal const ushort FlagVfxDrawn = 1;
        internal const ushort FlagHasMeshAlpha = 2;
        /// <summary>
        /// <c>opu_mdc</c> clamps a zero alpha byte to <c>0.0001f</c> before calling
        /// <c>graphicCharacterInstanceSetMeshAlpha</c>; anything at or below this threshold is invisible.
        /// </summary>
        internal const float ZeroThreshold = 0.001f;

        internal readonly struct Entry
        {
            public readonly ushort Flags;
            public readonly float Alpha;

            public Entry(ushort flags, float alpha)
            {
                Flags = flags;
                Alpha = alpha;
            }

            public bool VfxDrawn => (Flags & FlagVfxDrawn) != 0;
            public bool HasMeshAlpha => (Flags & FlagHasMeshAlpha) != 0;
        }

        private byte[] _buffer = new byte[128];
        private Dictionary<ushort, Entry> _cur = new();
        private Dictionary<ushort, Entry> _prev = new();
        private long _decoded = -1;

        /// <summary>Reads the current update's VFX actor draws once per decoded snapshot.</summary>
        public void Read(FfxGame game, long decoded, uint update)
        {
            if (decoded == _decoded) return;
            bool consecutive = _decoded >= 0 && decoded == _decoded + 1;
            _decoded = decoded;
            if (consecutive)
            {
                var swap = _prev;
                _prev = _cur;
                _cur = swap;
            }
            else
            {
                _prev.Clear();
            }
            int length = game.VfxActorDrawsInto(update, ref _buffer);
            Parse(_buffer, length, _cur);
        }

        /// <summary>For EditMode tests: advances current/previous state directly from encoded buffers.</summary>
        internal void LoadForTest(byte[] currentBytes, int currentLength, byte[]? previousBytes = null, int previousLength = 0)
        {
            _prev.Clear();
            if (previousBytes != null) Parse(previousBytes, previousLength, _prev);
            Parse(currentBytes, currentLength, _cur);
        }

        internal static void Parse(byte[]? b, int length, Dictionary<ushort, Entry> into)
        {
            into.Clear();
            if (b == null || length < 12 || length > b.Length || b[0] != (byte)'V' || b[1] != (byte)'F' || b[2] != (byte)'X' || b[3] != (byte)'A') return;
            int count = BitConverter.ToInt32(b, 8);
            for (int i = 0, at = 12; i < count && at + 8 <= length; i++, at += 8)
            {
                ushort slot = BitConverter.ToUInt16(b, at);
                ushort flags = BitConverter.ToUInt16(b, at + 2);
                float alpha = BitConverter.ToSingle(b, at + 4);
                into[slot] = new Entry(flags, alpha);
            }
        }

        public bool IsDrawn(ushort slot) => _cur.Count > 0 && _cur.TryGetValue(slot, out var e) && e.VfxDrawn;

        /// <summary>Lane B300 (pose trace): <c>vfx=D/-</c> drawn in the VFX pass, then the mesh alpha when set.</summary>
        internal string Trace(ushort slot) => _cur.TryGetValue(slot, out var e)
            ? $"vfx={(e.VfxDrawn ? "D" : "-")}{(e.HasMeshAlpha ? $"/{e.Alpha:F2}" : "")}" : "vfx=none";

        public bool WasDrawn(ushort slot) => _prev.Count > 0 && _prev.TryGetValue(slot, out var e) && e.VfxDrawn;

        /// <summary>
        /// Interpolated mesh opacity for <paramref name="slot"/> in [0, 1]. Returns 1 when neither
        /// the current nor previous snapshot recorded a mesh-alpha override for this slot.
        /// When <paramref name="cut"/> is true or the actor was not visible on the previous update
        /// (<paramref name="prevShown"/> is false), the current alpha is used directly so an aeon
        /// fading in from 0 never flashes opaque on its first frame.
        /// </summary>
        public float Opacity(ushort slot, bool prevShown, float blend, bool cut)
        {
            Entry cur = default;
            Entry prev = default;
            bool hasCur = _cur.Count > 0 && _cur.TryGetValue(slot, out cur) && cur.HasMeshAlpha;
            bool hasPrev = _prev.Count > 0 && _prev.TryGetValue(slot, out prev) && prev.HasMeshAlpha;
            if (!hasCur && !hasPrev) return 1f;
            float curAlpha = hasCur ? NormalizeAlpha(cur.Alpha) : 1f;
            if (cut || !prevShown) return curAlpha;
            float prevAlpha = hasPrev ? NormalizeAlpha(prev.Alpha) : 1f;
            return Mathf.Lerp(prevAlpha, curAlpha, Mathf.Clamp01(blend));
        }

        internal static float NormalizeAlpha(float raw)
        {
            if (float.IsNaN(raw) || raw <= ZeroThreshold) return 0f;
            return raw >= 1f ? 1f : raw;
        }
    }
}
