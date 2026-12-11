#nullable enable
using System;
using System.Collections;
using System.Runtime.InteropServices;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.Profiling;
using UnityEngine.Scripting;

namespace FFXU.Runtime.Allocation
{
    /// <summary>
    /// Lane B133's hidden census and proof: <c>--selftest-alloc-counter</c>. It plants one known 8 MiB allocation
    /// and reads each candidate counter against it, then checks <see cref="AllocCounter"/> itself.
    /// <para>
    /// Player: <c>--selftest-alloc-counter --no-game --data-dir=... [--mute]</c>. It logs one
    /// <c>ffx alloc-counter: census ...</c> line per method and ends with the usual <c>ffx selftest: PASS</c>.
    /// The editor runs the same component (a Play mode run) or the EditMode tests in AllocCounterTests.
    /// </para>
    /// </summary>
    internal sealed class AllocCounterSelfTest : MonoBehaviour
    {
        internal const int Planted = 8 * 1024 * 1024;

        private byte[]? _helperBlock, _managedBlock, _boehmBlock, _profilerBlock, _heapBlock;
        private ProfilerRecorder _profiler;
        private bool _running;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-alloc-counter")) return;
            var go = new GameObject("Alloc counter check");
            DontDestroyOnLoad(go);
            go.AddComponent<AllocCounterSelfTest>();
        }

        private void Start()
        {
            if (_running) return;
            _running = true;
            StartCoroutine(Run());
        }

        private IEnumerator Run()
        {
            // Let the boot's own allocations settle before the baselines.
            for (int i = 0; i < 4; i++) yield return null;

            // ---- the four old ways ---------------------------------------------------------------------------------
            // 1. the profiler recorder "GC Allocated In Frame": only a development player has profiler data.
            long profilerBefore = -1, profilerPlanted = -1;
            bool profilerValid = false;
            try { _profiler = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame"); }
            catch (Exception) { _profiler = default; }
            yield return null;
            yield return null;
            if (_profiler.Valid) { profilerBefore = _profiler.LastValue; profilerValid = true; }
            _profilerBlock = Plant(_profilerBlock);
            yield return null;
            if (_profiler.Valid) profilerPlanted = _profiler.LastValue;
            if (_profiler.Valid) _profiler.Dispose();
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: census profiler \"GC Allocated In Frame\": valid={profilerValid} baseline={profilerBefore} planted={profilerPlanted}"));

            // 2. GC.GetAllocatedBytesForCurrentThread
            long managedBefore = GC.GetAllocatedBytesForCurrentThread();
            _managedBlock = Plant(_managedBlock);
            long managedAfter = GC.GetAllocatedBytesForCurrentThread();
            long managed = managedAfter >= managedBefore ? managedAfter - managedBefore : -1;
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: census GC.GetAllocatedBytesForCurrentThread: delta={managed}"));

            // 3. Boehm's running total (the copies in LookTest/Spoils3DSelfTest and friends)
            long boehmBefore = BoehmCandidate();
            _boehmBlock = Plant(_boehmBlock);
            long boehmAfter = BoehmCandidate();
            long boehm = boehmBefore >= 0 && boehmAfter >= boehmBefore ? boehmAfter - boehmBefore : -1;
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: census Boehm GC_get_total_bytes: available={boehmBefore >= 0} delta={boehm}"));

            // 4. the heap's growth with the collector off (PcMenuMeasurements)
            long heap = HeapGrowth();
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: census Profiler.GetMonoUsedSizeLong (collector off): growth={heap}"));

#if ENABLE_IL2CPP && !UNITY_EDITOR
            long ilUsedBefore = Il2CppUsedSize();
            _boehmBlock = Plant(_boehmBlock);
            long ilUsedAfter = Il2CppUsedSize();
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: census il2cpp_gc_get_used_size: available={ilUsedBefore >= 0} delta={(ilUsedBefore >= 0 && ilUsedAfter >= ilUsedBefore ? ilUsedAfter - ilUsedBefore : -1)}"));
#endif

            // ---- the shared counter --------------------------------------------------------------------------------
            long before = AllocCounter.TotalBytes();
            _helperBlock = Plant(_helperBlock);
            long delta = AllocCounter.Since(before);
            string source = AllocCounter.SourceName;
            bool pass = delta >= Planted * 0.95 && delta <= Planted * 1.05;
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: helper source={source} available={AllocCounter.Available} planted={Planted} measured={delta}"));
            Debug.Log(FormattableString.Invariant(
                $"ffx alloc-counter: planted-check {(pass ? "PASS" : "FAIL")} (within 5% of {Planted})"));
            Finish(pass, pass ? $"planted {Planted} B measured {delta} B via {source}" : $"planted {Planted} B measured {delta} B via {source}");
        }

        private static byte[] Plant(byte[]? old)
        {
            var block = new byte[Planted];
            // touch every page: the allocator must really hand out the memory
            for (int i = 0; i < block.Length; i += 4096) block[i] = 1;
            GC.KeepAlive(old);
            return block;
        }

        private long HeapGrowth()
        {
            GarbageCollector.Mode mode = GarbageCollector.GCMode;
            bool disabled = false;
            try
            {
                GC.Collect();
                GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
                disabled = GarbageCollector.GCMode == GarbageCollector.Mode.Disabled;
                long start = Profiler.GetMonoUsedSizeLong();
                _heapBlock = Plant(_heapBlock);
                long end = Profiler.GetMonoUsedSizeLong();
                return start > 0 && end >= start ? end - start : -1;
            }
            catch (Exception e) when (e is NotSupportedException || e is InvalidOperationException)
            {
                return -1;
            }
            finally
            {
                if (disabled)
                    try { GarbageCollector.GCMode = mode; } catch (NotSupportedException) { }
            }
        }

        private void Finish(bool ok, string why)
        {
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-alloc-counter): {why}");
            SelfTestExit.Quit(ok ? 0 : 1);
            enabled = false;
        }

#if ENABLE_IL2CPP && !UNITY_EDITOR
        [DllImport("__Internal", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr Il2CppBoehmCandidateBytes();
        private static long BoehmCandidate()
        {
            try { return (long)Il2CppBoehmCandidateBytes(); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return -1; }
        }
#elif UNITY_EDITOR || !ENABLE_IL2CPP
        [DllImport("libmonobdwgc-2.0.so", EntryPoint = "GC_get_total_bytes")]
        private static extern UIntPtr BoehmCandidateBytes();

        private static long BoehmCandidate()
        {
            try { return (long)BoehmCandidateBytes(); }
            catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return -1; }
        }
#else
        private static long BoehmCandidate() => -1;
#endif

#if ENABLE_IL2CPP && !UNITY_EDITOR
        [DllImport("__Internal", EntryPoint = "il2cpp_gc_get_used_size")]
        private static extern long Il2CppUsedSizeInternal();
        [DllImport("GameAssembly.so", EntryPoint = "il2cpp_gc_get_used_size")]
        private static extern long Il2CppUsedSizeFromFile();
        private static long Il2CppUsedSize()
        {
            try { return Il2CppUsedSizeInternal(); } catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { }
            try { return Il2CppUsedSizeFromFile(); } catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException) { return -1; }
        }
#endif
    }
}