#nullable enable
using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FFXU.Runtime.Allocation
{
    /// <summary>Where <see cref="AllocCounter"/> reads its cumulative byte count.</summary>
    internal enum AllocSource
    {
        Unavailable,
        /// <summary>The editor's Mono: <c>GC.GetAllocatedBytesForCurrentThread</c> (this thread only).</summary>
        ManagedThread,
        /// <summary>The Linux Mono player's Boehm collector: <c>GC_get_total_bytes</c> (every thread).</summary>
        Boehm,
        /// <summary>The Linux IL2CPP player's Boehm collector, linked into GameAssembly: <c>GC_get_total_bytes</c>.</summary>
        Il2CppBoehm,
    }

    /// <summary>
    /// Lane B133: one cumulative managed-allocation counter for the editor and for players, so no self-test invents
    /// its own. Two of the old sources read 0 in players (<c>GC.GetAllocatedBytesForCurrentThread</c> is an empty
    /// stub under IL2CPP and reads 0 in the Mono player, and the profiler's <c>GC Allocated In Frame</c> counter is
    /// not in a non-development player); the third (Boehm's <c>GC_get_total_bytes</c>) was copied into several
    /// self-tests and only covers Linux Mono. This picks the source that really counts in the running build.
    /// <para>
    /// <see cref="TotalBytes"/> is a cumulative count (it never decreases), not a rate. Use
    /// <see cref="Since"/> to bracket a window; a result below zero means "not measurable in this build", never 0.
    /// Neither call allocates on its success path.
    /// </para>
    /// </summary>
    internal static class AllocCounter
    {
        /// <summary>The value <see cref="TotalBytes"/> and <see cref="Since"/> return when the build has no source.</summary>
        internal const long Unavailable = -1;

        /// <summary>What a report line says instead of a fake zero.</summary>
        internal const string NotMeasurable = "allocation: not measurable in this build";

        private static AllocSource _source = Detect();

        /// <summary>Whether this build has a working cumulative source.</summary>
        internal static bool Available => _source != AllocSource.Unavailable;

        /// <summary>The source in use (a static description, no per-call string).</summary>
        internal static string SourceName
        {
            get
            {
                switch (_source)
                {
                    case AllocSource.ManagedThread: return "GC.GetAllocatedBytesForCurrentThread (editor, this thread)";
                    case AllocSource.Boehm: return "Boehm GC_get_total_bytes (Mono, all threads)";
                    case AllocSource.Il2CppBoehm: return "Boehm GC_get_total_bytes (IL2CPP GameAssembly, all threads)";
                    default: return "none";
                }
            }
        }

        /// <summary>Bytes allocated so far, or <see cref="Unavailable"/> when this build cannot count them.</summary>
        internal static long TotalBytes()
        {
            if (_source == AllocSource.Unavailable) return Unavailable;
            return ReadSource();
        }

        private static long ReadSource()
        {
#if UNITY_EDITOR
            return _source == AllocSource.Boehm ? (long)BoehmTotalBytes() : GC.GetAllocatedBytesForCurrentThread();
#elif ENABLE_IL2CPP
            return (long)(_il2cppFromFile ? Il2CppBoehmTotalBytesFromFile() : Il2CppBoehmTotalBytes());
#else
            return (long)BoehmTotalBytes();
#endif
        }

        /// <summary>Bytes allocated since <paramref name="before"/> (a <see cref="TotalBytes"/> value); -1 when either end is unavailable.</summary>
        internal static long Since(long before)
        {
            if (before < 0) return Unavailable;
            long now = TotalBytes();
            if (now < before) return Unavailable;
            return now - before;
        }

        /// <summary>
        /// A cumulative count's result for a report: "n/a" below zero. (<see cref="NotMeasurable"/> is for a whole
        /// report line; this is for a value inside one.)
        /// </summary>
        internal static string FormatBytes(long bytes) =>
            bytes < 0 ? "n/a" : bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " B";

        private static AllocSource Detect()
        {
#if UNITY_EDITOR
            // Unity's Mono leaves GC.GetAllocatedBytesForCurrentThread at 0 in the editor too (B133's planted
            // allocation measured 0), so use Boehm's running total here as in the Mono player. The managed call stays
            // as a fallback for an editor whose runtime really implements it.
            if (TryBoehm()) return AllocSource.Boehm;
            if (ManagedThreadCounts()) return AllocSource.ManagedThread;
            return AllocSource.Unavailable;
#elif ENABLE_IL2CPP
            // IL2CPP's GC is Boehm. Its GC_get_total_bytes is not in the public il2cpp API but is linked into
            // GameAssembly; __Internal finds it where the Linux linker exports it (tested by --selftest-alloc-counter).
            if (TryIl2CppBoehm()) return AllocSource.Il2CppBoehm;
            return AllocSource.Unavailable;
#else
            // The Mono player's libmonobdwgc exports it; other Mono platforms are not covered yet.
            if (Application.platform == RuntimePlatform.LinuxPlayer && TryBoehm()) return AllocSource.Boehm;
            return AllocSource.Unavailable;
#endif
        }

        private static bool ManagedThreadCounts()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var probe = new byte[64];
            long after = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(probe);
            return after > before;
        }

#if UNITY_EDITOR
        // A build's source is a platform fact, not a runtime choice; the EditMode test can still force the
        // "not measurable" path without an unsupported build. Editor-only: players never take a test override.
        internal static void ForceSourceForTest(AllocSource source) => _source = source;
        internal static void ResetSourceForTest() => _source = Detect();
#endif

#if UNITY_EDITOR || !ENABLE_IL2CPP
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr BoehmTotalBytes();

        private static bool TryBoehm()
        {
            try { BoehmTotalBytes(); return true; }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
        }
#endif

#if ENABLE_IL2CPP && !UNITY_EDITOR
        // GameAssembly.so carries IL2CPP's Boehm collector. Unity's __Internal is the first choice; the file name is
        // the fallback on Linux loaders where __Internal does not see the generated assembly.
        [DllImport("__Internal", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr Il2CppBoehmTotalBytes();

        [DllImport("GameAssembly.so", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr Il2CppBoehmTotalBytesFromFile();

        private static bool _il2cppFromFile;

        private static bool TryIl2CppBoehm()
        {
            try { Il2CppBoehmTotalBytes(); return true; }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { }
            try { Il2CppBoehmTotalBytesFromFile(); _il2cppFromFile = true; return true; }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return false; }
        }
#endif
    }
}