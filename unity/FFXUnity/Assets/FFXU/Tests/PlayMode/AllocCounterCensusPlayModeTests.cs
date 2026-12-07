using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;
using UnityEngine.TestTools;

namespace FFXU.Tests.PlayMode
{
    /// <summary>
    /// Lane B133: the editor half of the planted-allocation census. The players' half is
    /// <c>--selftest-alloc-counter</c>; this covers the counters that need a frame boundary (the profiler recorder)
    /// and the collector switch (heap growth), in the editor's Play mode. The runtime helper is internal, so the
    /// test calls it through its two static methods rather than adding a test-only public API.
    /// </summary>
    public sealed class AllocCounterCensusPlayModeTests
    {
        private const int Planted = 8 * 1024 * 1024;

        private static MethodInfo _total;
        private static long Total()
        {
            _total ??= typeof(FFXU.Runtime.BuildFlavor).Assembly
                .GetType("FFXU.Runtime.Allocation.AllocCounter")
                .GetMethod("TotalBytes", BindingFlags.Static | BindingFlags.NonPublic);
            return (long)_total.Invoke(null, null);
        }

        [UnityTest]
        public IEnumerator PlantedAllocation_MeasuresEachEditorSource()
        {
            // GC.GetAllocatedBytesForCurrentThread
            long managedBefore = System.GC.GetAllocatedBytesForCurrentThread();
            var managedBlock = Plant(1);
            long managed = System.GC.GetAllocatedBytesForCurrentThread() - managedBefore;

            // the shared counter (Boehm in this editor)
            long before = Total();
            var sharedBlock = Plant(2);
            long shared = Total() - before;

            // Profiler.GetMonoUsedSizeLong with the collector off (the editor refuses the mode: -1)
            GarbageCollector.Mode mode = GarbageCollector.Mode.Enabled;
            bool disabled = false;
            long heap = -1;
            try
            {
                System.GC.Collect();
                mode = GarbageCollector.GCMode;
                GarbageCollector.GCMode = GarbageCollector.Mode.Disabled;
                disabled = GarbageCollector.GCMode == GarbageCollector.Mode.Disabled;
                long start = Profiler.GetMonoUsedSizeLong();
                var heapBlock = Plant(3);
                long end = Profiler.GetMonoUsedSizeLong();
                if (start > 0 && end >= start) heap = end - start;
                System.GC.KeepAlive(heapBlock);
            }
            catch (Exception e) when (e is NotSupportedException || e is InvalidOperationException) { heap = -1; }
            finally
            {
                if (disabled) GarbageCollector.GCMode = mode;
            }

            // the profiler's per-frame counter: allocate in one frame, read the next frame's LastValue
            var recorder = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
            yield return null;
            long profilerBefore = recorder.Valid ? recorder.LastValue : -1;
            var profilerBlock = Plant(4);
            yield return null;
            long profilerPlanted = recorder.Valid ? recorder.LastValue : -1;
            bool profilerValid = recorder.Valid;
            if (profilerValid) recorder.Dispose();

            Debug.Log($"ffx alloc-counter: editor census planted={Planted} managed={managed} shared={shared} heap={heap} "
                + $"profiler_valid={profilerValid} profiler_baseline={profilerBefore} profiler_planted={profilerPlanted}");
            System.GC.KeepAlive(managedBlock);
            System.GC.KeepAlive(sharedBlock);
            System.GC.KeepAlive(profilerBlock);

            Assert.That(shared, Is.GreaterThanOrEqualTo((long)(Planted * 0.95)), "the shared editor counter measures the planted allocation");
            Assert.That(shared, Is.LessThanOrEqualTo((long)(Planted * 1.05)), "the shared editor counter is not inflated");
        }

        private static byte[] Plant(byte value)
        {
            var block = new byte[Planted];
            for (int i = 0; i < block.Length; i += 4096) block[i] = value;
            return block;
        }
    }
}