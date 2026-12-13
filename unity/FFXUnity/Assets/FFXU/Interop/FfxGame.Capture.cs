#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FFXU.Interop
{
    // Lane B291 (capture-helper), shared with lane B289 (arena-ui): the monster arena's list and captures, the first
    // three party members' Capture weapons and each enemy's arena fiend (native/include/ffx_unity_core.h,
    // ffxu_capture_record).
    public sealed partial class FfxGame
    {
        /// <summary>The arena list's rows (<c>NkzGetMonsterListNum</c>).</summary>
        public const int CaptureRows = 139;
        /// <summary>Most captures the arena keeps of one fiend.</summary>
        public const int CaptureMax = 10;
        /// <summary>The party members counted: the first three.</summary>
        public const int CaptureMembers = 3;
        public const int CaptureEnemies = 11;
        /// <summary><see cref="CaptureEnemies"/> entry with no arena fiend.</summary>
        public const ushort NoArenaFiend = 0xffff;

        [StructLayout(LayoutKind.Sequential)]
        public struct CaptureRecord
        {
            /// <summary>1 when the arena list was read.</summary>
            public uint Valid;
            /// <summary>1 in battle: the party is the battle party (else the save's front line).</summary>
            public uint InBattle;
            /// <summary>1 when one of the first three party members has a Capture weapon equipped.</summary>
            public uint CaptureReady;
            /// <summary>Rows written into the captures/areas/species buffers.</summary>
            public uint Rows;
        }

        /// <summary>Buffers for <see cref="Capture"/>; reuse one to read with no allocation.</summary>
        public sealed class CaptureBuffers
        {
            public readonly byte[] Party = new byte[CaptureMembers];
            public readonly byte[] PartyCapture = new byte[CaptureMembers];
            public readonly byte[] Captures = new byte[CaptureRows];
            public readonly byte[] Areas = new byte[CaptureRows];
            public readonly ushort[] Species = new ushort[CaptureRows];
            public readonly ushort[] EnemyArena = new ushort[CaptureEnemies];
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern uint ffxu_capture_record(
            IntPtr g,
            out CaptureRecord header,
            [Out] byte[]? party,
            [Out] byte[]? partyCapture,
            [Out] byte[]? captures,
            [Out] byte[]? areas,
            [Out] ushort[]? species,
            uint rowsCap,
            [Out] ushort[]? enemyArena,
            uint enemiesCap);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_selfcheck_give_capture(IntPtr g, [In] byte[] chrs, uint len);

        /// <summary>
        /// Self-checks only (lane B291, <c>--selftest-capture-helper</c>; the native side refuses otherwise): Capture
        /// on the equipped weapons of characters <paramref name="chrs"/> (save indices), queued for the next update
        /// so it is in place before a battle asked for after it. The lines come back in <see cref="RequestResults"/>.
        /// </summary>
        public bool SelfCheckGiveCapture(byte[] chrs)
        {
            if (_game == IntPtr.Zero) return false;
            try { return ffxu_selfcheck_give_capture(_game, chrs, (uint)chrs.Length) != 0; }
            catch (EntryPointNotFoundException)
            {
                NoteMissingEntry(nameof(ffxu_selfcheck_give_capture));
                return false;
            }
        }

        private static readonly object MissingGate = new();
        private static readonly List<string> MissingEntries = new();

        /// <summary>
        /// The capture entry points the loaded native plug-in lacks, one line each ("" when none is missing): an old
        /// plug-in left in Assets/FFXU/Plugins. The self-check fails with this text instead of an empty read.
        /// </summary>
        public static string MissingNative
        {
            get { lock (MissingGate) return string.Join("; ", MissingEntries); }
        }

        /// <summary>The warning for a missing entry point <paramref name="entry"/>.</summary>
        public static string MissingEntryText(string entry) =>
            $"native plug-in lacks {entry}: rebuild with tools/native.sh install-unity";

        /// <summary>
        /// Records that the plug-in lacks <paramref name="entry"/> and logs one warning for it per run; true the first
        /// time. Called from the EntryPointNotFoundException catches, which never run silently.
        /// </summary>
        public static bool NoteMissingEntry(string entry)
        {
            string text = MissingEntryText(entry);
            lock (MissingGate)
            {
                if (MissingEntries.Contains(text)) return false;
                MissingEntries.Add(text);
            }
            Debug.LogWarning("ffx: " + text);
            return true;
        }

        /// <summary>Tests only: forgets the recorded missing entry points.</summary>
        public static void ForgetMissingEntries()
        {
            lock (MissingGate) MissingEntries.Clear();
        }

        private bool _noCapture;

        /// <summary>
        /// Reads the arena list (area and species per fiend), capture counts, the first three party members and their
        /// Capture weapons, and each enemy's arena fiend into <paramref name="b"/>. False without a game, before the
        /// arena list is mapped, or with an older native library (one warning per run, see
        /// <see cref="MissingNative"/>). No allocation.
        /// </summary>
        public bool Capture(out CaptureRecord record, CaptureBuffers b)
        {
            record = default;
            if (_game == IntPtr.Zero || _noCapture) return false;
            try
            {
                return ffxu_capture_record(_game, out record, b.Party, b.PartyCapture, b.Captures, b.Areas, b.Species,
                           CaptureRows, b.EnemyArena, CaptureEnemies) != 0 && record.Valid != 0;
            }
            catch (EntryPointNotFoundException)
            {
                _noCapture = true;
                NoteMissingEntry(nameof(ffxu_capture_record));
                return false;
            }
        }
    }
}
