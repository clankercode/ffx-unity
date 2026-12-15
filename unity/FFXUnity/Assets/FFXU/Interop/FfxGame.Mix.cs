// FFXU (lane B421, mix-tracker): interop for Rikku's Mix table (prepare.bin), live Mix event stream,
// and change-hashed item inventory snapshot (native/include/ffx_unity_mix.h).
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    /// <summary>One executed Rikku Mix event recorded when <c>MsSetRikkuLimit</c> commits.</summary>
    public struct MixEventRecord
    {
        public uint Seq;
        public uint Update;
        public ushort ItemA;
        public ushort ItemB;
        public ushort Result;
        public byte Actor;
    }

    /// <summary>One non-empty item inventory slot from <c>g_SaveItemIds</c>/<c>g_SaveItemCounts</c>.</summary>
    public struct MixInventorySlot
    {
        public ushort ItemId;
        public byte Count;
        public byte Slot;
    }

    /// <summary>
    /// Parsed "FXMX" v1 Mix pair -&gt; result table (lower triangle of <c>battle/kernel/prepare.bin</c>).
    /// Pure data, testable in EditMode without native code.
    /// </summary>
    public sealed class MixTableData
    {
        public readonly int ItemCount;
        /// <summary>Lower-triangle result command IDs: index(lo, hi) = hi * (hi + 1) / 2 + lo.</summary>
        public readonly ushort[] Results;

        public MixTableData(int itemCount, ushort[] results)
        {
            ItemCount = itemCount;
            Results = results ?? Array.Empty<ushort>();
        }

        /// <summary>Looks up the mixed command ID for two item IDs (either 0-based or <c>0x2000 | idx</c>); 0 if invalid.</summary>
        public ushort Lookup(int itemA, int itemB)
        {
            int x = itemA & 0x0fff;
            int y = itemB & 0x0fff;
            int lo = x <= y ? x : y;
            int hi = x <= y ? y : x;
            if (lo < 0 || hi >= ItemCount) return 0;
            int idx = hi * (hi + 1) / 2 + lo;
            return (uint)idx < (uint)Results.Length ? Results[idx] : (ushort)0;
        }

        /// <summary>Parses an "FXMX" v1 binary buffer returned by <c>ffxu_mix_table</c>.</summary>
        public static MixTableData? Parse(byte[]? bytes)
        {
            if (bytes == null || bytes.Length < 8) return null;
            if (bytes[0] != (byte)'F' || bytes[1] != (byte)'X' || bytes[2] != (byte)'M' || bytes[3] != (byte)'X') return null;
            ushort version = BitConverter.ToUInt16(bytes, 4);
            if (version != 1) return null;
            int count = BitConverter.ToUInt16(bytes, 6);
            if (count <= 0 || count > 256) return null;
            int tri = count * (count + 1) / 2;
            if (bytes.Length < 8 + tri * 2) return null;
            var results = new ushort[tri];
            Buffer.BlockCopy(bytes, 8, results, 0, tri * 2);
            return new MixTableData(count, results);
        }
    }

    public sealed partial class FfxGame
    {
        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mix_table(IntPtr g, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_mix_event_seq(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mix_events(IntPtr g, uint sinceSeq, out NativeMethods.Buffer result);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_mix_inventory(IntPtr g, ulong lastHash, out ulong outHash, out NativeMethods.Buffer result);

        private bool _noMix;
        private byte[] _mixScratch = Array.Empty<byte>();

        /// <summary>Reads the Mix pair -&gt; result table ("FXMX" v1), or null when unavailable.</summary>
        public MixTableData? ReadMixTable()
        {
            if (_game == IntPtr.Zero || _noMix) return null;
            try
            {
                if (ffxu_mix_table(_game, out var buf) != 1 || buf.Ptr == IntPtr.Zero || buf.Length < 8) return null;
                var bytes = new byte[buf.Length];
                Marshal.Copy(buf.Ptr, bytes, 0, bytes.Length);
                return MixTableData.Parse(bytes);
            }
            catch (EntryPointNotFoundException)
            {
                _noMix = true;
                return null;
            }
        }

        /// <summary>Monotonically increasing sequence number of the latest executed Mix (0 before any Mix). Zero GC allocations.</summary>
        public uint MixEventSeq()
        {
            if (_game == IntPtr.Zero || _noMix) return 0;
            try { return ffxu_mix_event_seq(_game); }
            catch (EntryPointNotFoundException) { _noMix = true; return 0; }
        }

        /// <summary>Appends all recorded Mix events with <c>Seq &gt; sinceSeq</c> to <paramref name="into"/>. Returns count appended.</summary>
        public int MixEvents(uint sinceSeq, List<MixEventRecord> into)
        {
            if (_game == IntPtr.Zero || _noMix || into == null) return 0;
            try
            {
                int n = ffxu_mix_events(_game, sinceSeq, out var buf);
                if (n <= 0 || buf.Ptr == IntPtr.Zero || buf.Length < 16) return 0;
                int len = (int)buf.Length;
                if (_mixScratch.Length < len) _mixScratch = new byte[len];
                Marshal.Copy(buf.Ptr, _mixScratch, 0, len);
                int added = 0;
                for (int off = 0; off + 16 <= len; off += 16)
                {
                    into.Add(new MixEventRecord
                    {
                        Seq = BitConverter.ToUInt32(_mixScratch, off),
                        Update = BitConverter.ToUInt32(_mixScratch, off + 4),
                        ItemA = BitConverter.ToUInt16(_mixScratch, off + 8),
                        ItemB = BitConverter.ToUInt16(_mixScratch, off + 10),
                        Result = BitConverter.ToUInt16(_mixScratch, off + 12),
                        Actor = _mixScratch[off + 14],
                    });
                    added++;
                }
                return added;
            }
            catch (EntryPointNotFoundException)
            {
                _noMix = true;
                return 0;
            }
        }

        /// <summary>
        /// Reads the party's non-empty item inventory slots only when the native hash differs from <paramref name="lastHash"/>.
        /// Returns 1 when updated, 0 when unchanged (zero GC allocations), or -1 when unavailable.
        /// </summary>
        public int MixInventory(ulong lastHash, out ulong newHash, List<MixInventorySlot> into)
        {
            newHash = lastHash;
            if (_game == IntPtr.Zero || _noMix || into == null) return -1;
            try
            {
                int rc = ffxu_mix_inventory(_game, lastHash, out newHash, out var buf);
                if (rc != 1) return rc;
                into.Clear();
                if (buf.Ptr == IntPtr.Zero || buf.Length == 0) return 1;
                int len = (int)buf.Length;
                if (_mixScratch.Length < len) _mixScratch = new byte[len];
                Marshal.Copy(buf.Ptr, _mixScratch, 0, len);
                for (int off = 0; off + 4 <= len; off += 4)
                {
                    into.Add(new MixInventorySlot
                    {
                        ItemId = BitConverter.ToUInt16(_mixScratch, off),
                        Count = _mixScratch[off + 2],
                        Slot = _mixScratch[off + 3],
                    });
                }
                return 1;
            }
            catch (EntryPointNotFoundException)
            {
                _noMix = true;
                return -1;
            }
        }
    }
}
