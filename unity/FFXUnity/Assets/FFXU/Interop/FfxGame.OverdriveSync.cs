#nullable enable
using System;
using System.Runtime.InteropServices;

namespace FFXU.Interop
{
    // Lane mp-overdrive (mod API 64): an Overdrive's mini-game in a shared battle (native/include/ffx_unity_core.h,
    // ffxu_overdrive_sync_*). Its owner plays it; every other game holds it until the owner's result is injected.
    public sealed partial class FfxGame
    {
        public const int OverdriveSymbols = 12, OverdriveWords = 68;

        /// <summary>Who plays the windows that open: by the local actors, all here, or none here.</summary>
        public enum OverdriveRole : uint { Seats = 0, Owner = 1, Watcher = 2 }

        /// <summary>What became of an injected result (<c>FFXU_OVERDRIVE_*</c>).</summary>
        public enum OverdriveInjected
        {
            Taken = 1,
            /// <summary>No such battle is synced now.</summary>
            NotNow = 0,
            /// <summary>No mini-game gives that, or not the reels that are up here.</summary>
            Invalid = -1,
            /// <summary>This game plays that character itself.</summary>
            NotRemote = -2,
            /// <summary>That window has its result.</summary>
            Late = -3,
            /// <summary>Too many windows ahead of this game.</summary>
            TooEarly = -4,
        }

        /// <summary>Where the sync stands: <c>ffxu_overdrive_state</c> (48 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct OverdriveSyncState
        {
            public uint Armed, Running, Battle, Role, LocalActors, TimeoutMs;
            /// <summary>The open window's character, or -1.</summary>
            public int Chr;
            public int Seq;
            /// <summary>1 when another player plays it.</summary>
            public uint Remote;
            public uint OpenMs, Queued;
            /// <summary>The newest event's id (its low 32 bits): nothing to read while it stands still.</summary>
            public uint Events;
        }

        /// <summary>One event: <c>ffxu_overdrive_event</c> (336 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct OverdriveSyncEvent
        {
            public const uint Open = 1, Result = 2;
            /// <summary>Where a result came from. The player's and the hand-over's are this game's to send.</summary>
            public const uint FromPlayer = 1, FromOwner = 2, FromTimeout = 3, FromRelease = 4, FromHandover = 5;

            public ulong Id;
            public uint Kind, Battle, Update, Chr;
            public int Seq;
            public uint Remote, From;
            public int Count;
            /// <summary>The time left and the limit, in seconds.</summary>
            public float X, Y;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = OverdriveSymbols)]
            public byte[]? Symbols;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = OverdriveWords)]
            public uint[]? Brnd;
            public uint Reserved;
        }

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_arm(IntPtr g, int on, uint timeoutMs);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_set_role(IntPtr g, uint role);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_set_local_actors(IntPtr g, uint mask);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_heartbeat(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_release(IntPtr g);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_inject_limit(IntPtr g, uint battle, uint chr, int seq, int count, float x, float y);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_inject_reel(IntPtr g, uint battle, uint chr, int seq, [In] byte[] symbols,
            float time, float start, [In] uint[] brnd);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_status(IntPtr g, out OverdriveSyncState state);

        [DllImport(NativeMethods.Library, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        private static extern int ffxu_overdrive_sync_events(IntPtr g, ulong after, out OverdriveSyncEvent one, uint max, out ulong lost);

        private bool _noOverdriveSync;

        /// <summary>A call into the native sync, or <paramref name="none"/> without a game or with an older library.</summary>
        private int OverdriveCall(Func<IntPtr, int> call, int none = 0)
        {
            if (_game == IntPtr.Zero || _noOverdriveSync) return none;
            try { return call(_game); }
            catch (EntryPointNotFoundException) { _noOverdriveSync = true; return none; }
        }

        /// <summary>
        /// Syncs the Overdrives of every battle that starts from now on, or stops: what is held is let go of at once. A
        /// window without a result for <paramref name="timeoutMs"/> (0: a minute; else 1 s to 10 min) is a miss.
        /// </summary>
        public bool ArmOverdriveSync(bool on, uint timeoutMs = 0) => OverdriveCall(g => ffxu_overdrive_sync_arm(g, on ? 1 : 0, timeoutMs)) == 1;

        public bool SetOverdriveRole(OverdriveRole role) => OverdriveCall(g => ffxu_overdrive_sync_set_role(g, (uint)role)) == 1;

        /// <summary>The characters this game's player commands: a bit each, 0..6.</summary>
        public bool SetOverdriveActors(uint mask) => OverdriveCall(g => ffxu_overdrive_sync_set_local_actors(g, mask)) == 1;

        /// <summary>To be said every frame while armed, the paused ones too: after 10 s of silence the native side stops.</summary>
        public void OverdriveHeartbeat()
        {
            if (_game == IntPtr.Zero || _noOverdriveSync) return; // every frame: no closure
            try { ffxu_overdrive_sync_heartbeat(_game); }
            catch (EntryPointNotFoundException) { _noOverdriveSync = true; }
        }

        /// <summary>The running battle is shared no longer; the sync stays armed for the next one.</summary>
        public void ReleaseOverdrives() => OverdriveCall(ffxu_overdrive_sync_release);

        public OverdriveInjected InjectLimit(uint battle, uint chr, int seq, int count, float x, float y) =>
            (OverdriveInjected)OverdriveCall(g => ffxu_overdrive_sync_inject_limit(g, battle, chr, seq, count, x, y));

        public OverdriveInjected InjectReel(uint battle, uint chr, int seq, byte[] symbols, float time, float start, uint[] brnd)
        {
            // the native side reads both whole
            if (symbols is not { Length: OverdriveSymbols } || brnd is not { Length: OverdriveWords }) return OverdriveInjected.Invalid;
            return (OverdriveInjected)OverdriveCall(g => ffxu_overdrive_sync_inject_reel(g, battle, chr, seq, symbols, time, start, brnd));
        }

        /// <summary>False without a game or with an older native library.</summary>
        public bool TryOverdriveSync(out OverdriveSyncState state)
        {
            state = default;
            if (_game == IntPtr.Zero || _noOverdriveSync) return false;
            try { return ffxu_overdrive_sync_status(_game, out state) == 1; }
            catch (EntryPointNotFoundException) { _noOverdriveSync = true; return false; }
        }

        /// <summary>The oldest event after <paramref name="after"/> (an <c>Id</c>, 0 for all); <paramref name="lost"/>
        /// counts those the native ring no longer has. False when there is none.</summary>
        public bool TryOverdriveEvent(ulong after, out OverdriveSyncEvent one, out ulong lost)
        {
            one = default;
            lost = 0;
            if (_game == IntPtr.Zero || _noOverdriveSync) return false;
            try { return ffxu_overdrive_sync_events(_game, after, out one, 1, out lost) == 1; }
            catch (EntryPointNotFoundException) { _noOverdriveSync = true; return false; }
        }
    }
}
