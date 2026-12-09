// FFXU (lane B164, water-edges): runtime 2D map layer alpha, offset/scale transforms and UI prerender flags
// (native/include/ffx_unity_classic.h, ffxu_layer_states).
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>One 2D map layer's runtime transform and alpha from <c>ffxu_layer_states</c>.</summary>
    public readonly struct LayerRuntimeState
    {
        public readonly short Scene;
        public readonly short Id;
        public readonly float Sx, Sy, Tx, Ty;
        public readonly float Alpha;
        public LayerRuntimeState(short scene, short id, float sx, float sy, float tx, float ty, float alpha)
        {
            Scene = scene; Id = id; Sx = sx; Sy = sy; Tx = tx; Ty = ty; Alpha = alpha;
        }
    }

    /// <summary>Decoded answer of <c>ffxu_layer_states</c>.</summary>
    public sealed class LayerStates
    {
        public const uint FlagUiActive = 1u << 0;
        public const uint FlagUiSuppressed = 1u << 1;
        private const int HeaderLen = 16;
        private const int EntryLen = 24;

        public uint Update;
        public uint Flags;
        public readonly List<LayerRuntimeState> Entries = new();

        /// <summary>True when FFX's <c>PhyreScene_DrawUIPrerenderScene</c> draws the UI prerender pass this frame.</summary>
        public bool UiDrawn(bool battle) => (Flags & FlagUiActive) != 0 && ((Flags & FlagUiSuppressed) == 0 || battle);

        public bool TryGet(int scene, int id, out LayerRuntimeState state)
        {
            for (int i = 0; i < Entries.Count; i++)
            {
                var e = Entries[i];
                if (e.Scene == scene && e.Id == id) { state = e; return true; }
            }
            state = default;
            return false;
        }

        /// <summary>Decodes <c>ffxu_layer_states</c>' binary buffer; false when empty or malformed.</summary>
        public bool Parse(ReadOnlySpan<byte> b)
        {
            Entries.Clear();
            if (b.Length < HeaderLen) return false;
            if (b[0] != (byte)'L' || b[1] != (byte)'Y' || b[2] != (byte)'R' || b[3] != (byte)'S') return false;
            Update = BitConverter.ToUInt32(b.Slice(4, 4));
            Flags = BitConverter.ToUInt32(b.Slice(8, 4));
            uint count = BitConverter.ToUInt32(b.Slice(12, 4));
            if (HeaderLen + (long)count * EntryLen > b.Length) return false;
            for (int i = 0; i < count; i++)
            {
                var s = b.Slice(HeaderLen + i * EntryLen, EntryLen);
                short scene = BitConverter.ToInt16(s.Slice(0, 2));
                short id = BitConverter.ToInt16(s.Slice(2, 2));
                float sx = BitConverter.ToSingle(s.Slice(4, 4));
                float sy = BitConverter.ToSingle(s.Slice(8, 4));
                float tx = BitConverter.ToSingle(s.Slice(12, 4));
                float ty = BitConverter.ToSingle(s.Slice(16, 4));
                float alpha = BitConverter.ToSingle(s.Slice(20, 4));
                Entries.Add(new LayerRuntimeState(scene, id, sx, sy, tx, ty, alpha));
            }
            return true;
        }
    }

    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_layer_states(IntPtr g, long update, out NativeMethods.Buffer result);

        private byte[] _layerStateBytes = Array.Empty<byte>();
        private bool _noLayerStates;

        /// <summary>
        /// Fills <paramref name="into"/> with the 2D layers' runtime alpha, offset/scale transforms and UI prerender
        /// flags as of <paramref name="update"/>; false when no 2D layers are loaded or the plug-in lacks the export.
        /// </summary>
        public bool ReadLayerStates(long update, LayerStates into)
        {
            if (_game == IntPtr.Zero || _noLayerStates) return false;
            int n;
            try { n = CopyInto(ffxu_layer_states(_game, update, out var b), b, ref _layerStateBytes); }
            catch (EntryPointNotFoundException) { _noLayerStates = true; return false; }
            return n > 0 && into.Parse(_layerStateBytes.AsSpan(0, n));
        }
    }
}
