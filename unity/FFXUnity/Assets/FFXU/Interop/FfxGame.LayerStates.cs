// FFXU (lane B164, water-edges; lane B214, maplayers-cost): runtime 2D map layer alpha, offset/scale
// transforms and UI prerender flags (native/include/ffx_unity_classic.h, ffxu_layer_states).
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
        /// <summary>
        /// Lane B341: all active 2D layers in the current scene have their Phyre draw record unlinked
        /// (<c>*(*(mesh + 0x1c) + 0x1c) == 0</c>, e.g. <c>PhyreScene_resetMapObjects_0065f0e0</c> via <c>Native_802d</c>).
        /// </summary>
        public const uint FlagLayersUnlinked = 1u << 2;
        private const int HeaderLen = 16;
        private const int EntryLen = 24;
        /// <summary>Lane B214: the change counter the plug-in ends its buffer with.</summary>
        private const int VersionLen = 4;

        public uint Update;
        public uint Flags;
        /// <summary>
        /// Lane B214: the plug-in's change counter as of the states read (<c>ffxu_layer_states_version</c>), valid when
        /// <see cref="HasVersion"/>: the states held are the game's until that number moves.
        /// </summary>
        public bool HasVersion;
        public uint Version;
        public readonly List<LayerRuntimeState> Entries = new();

        /// <summary>True when FFX's <c>PhyreScene_DrawUIPrerenderScene</c> draws the UI prerender pass this frame.</summary>
        public bool UiDrawn(bool battle) => (Flags & FlagUiActive) != 0 && ((Flags & FlagUiSuppressed) == 0 || battle);

        /// <summary>
        /// Lane B341: true when <c>PhyreScene_resetMapObjects</c> (<c>Native_802d</c>) has unlinked the active 2D
        /// layers' draw records so Phyre draws none of them even though <c>SCENE_2D_TABLE</c>'s <c>shown</c> byte stays 1.
        /// </summary>
        public bool LayersUnlinked => (Flags & FlagLayersUnlinked) != 0;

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

        /// <summary>Nothing held: no entries, no flags, no counter.</summary>
        internal void Reset()
        {
            Update = 0;
            Flags = 0;
            Entries.Clear();
            HasVersion = false;
            Version = 0;
        }

        /// <summary>
        /// Decodes <c>ffxu_layer_states</c>' binary buffer; false when no 2D layers were loaded at the update read,
        /// or when it is malformed. A plug-in of lane B214 ends the buffer with its change counter
        /// (<see cref="Version"/>, <see cref="HasVersion"/>); one before it writes none.
        /// </summary>
        public bool Parse(ReadOnlySpan<byte> b)
        {
            Reset();
            // the counter alone: no 2D layers were loaded at the update read
            if (b.Length == VersionLen) { Version = BitConverter.ToUInt32(b); HasVersion = true; return false; }
            if (b.Length < HeaderLen) return false;
            if (b[0] != (byte)'L' || b[1] != (byte)'Y' || b[2] != (byte)'R' || b[3] != (byte)'S') return false;
            Update = BitConverter.ToUInt32(b.Slice(4, 4));
            Flags = BitConverter.ToUInt32(b.Slice(8, 4));
            uint count = BitConverter.ToUInt32(b.Slice(12, 4));
            long body = HeaderLen + (long)count * EntryLen;
            if (body == b.Length - VersionLen)
            {
                Version = BitConverter.ToUInt32(b.Slice((int)body, VersionLen));
                HasVersion = true;
            }
            else if (body != b.Length) return false;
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

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_layer_states_version(IntPtr g);

        private byte[] _layerStateBytes = Array.Empty<byte>();
        private bool _noLayerStates, _noLayerStatesVersion;

        /// <summary>
        /// Lane B214: false once the plug-in proved to lack <c>ffxu_layer_states</c> (built before lane B164), so a
        /// frontend can say why it has no 2D layer states.
        /// </summary>
        public bool LayerStatesExported => !_noLayerStates;

        /// <summary>
        /// Fills <paramref name="into"/> with the 2D layers' runtime alpha, offset/scale transforms and UI prerender
        /// flags as of <paramref name="update"/>; false when no 2D layers are loaded or the plug-in lacks the export.
        /// The plug-in's change counter as of the read lands in <see cref="LayerStates.Version"/>
        /// (<see cref="LayerStates.HasVersion"/>).
        /// </summary>
        public bool ReadLayerStates(long update, LayerStates into)
        {
            if (_game == IntPtr.Zero || _noLayerStates) { into.Reset(); return false; }
            int n;
            try { n = CopyInto(ffxu_layer_states(_game, update, out var b), b, ref _layerStateBytes); }
            catch (EntryPointNotFoundException) { _noLayerStates = true; into.Reset(); return false; }
            if (n <= 0) { into.Reset(); return false; }
            return into.Parse(_layerStateBytes.AsSpan(0, n));
        }

        /// <summary>
        /// Lane B214: how often the 2D layers' states changed since the game started; asking also keeps the plug-in
        /// reading them at the game's update boundaries. False when the plug-in lacks the export: the states are then
        /// read every game update, as before.
        /// </summary>
        public bool LayerStatesVersion(out uint version)
        {
            version = 0;
            if (_game == IntPtr.Zero || _noLayerStatesVersion) return false;
            try { version = ffxu_layer_states_version(_game); }
            catch (EntryPointNotFoundException) { _noLayerStatesVersion = true; return false; }
            return true;
        }
    }
}
