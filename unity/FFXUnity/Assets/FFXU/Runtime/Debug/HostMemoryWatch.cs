#nullable enable
using System;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Watches what the host has used of the game's memory (<c>ffxu_host_memory</c>). The host's heap is fixed in size
    /// and a long session fills it: past that point the game's allocations fail without a word, rooms come up with
    /// models missing and a few loads later the game thread ends (measured 2026-12-04,
    /// docs/upstream/ffx-host-resource-leak.md). So it is said once in the log when the heap passes
    /// <see cref="WarnAt"/> and again when it is full, and the F12 panel shows the line all the time.
    /// </summary>
    public sealed class HostMemoryWatch : MonoBehaviour
    {
        public const double WarnAt = 0.85, FullAt = 0.985;
        private const double Every = 5;

        [Serializable]
        public sealed class Reading
        {
            public long heap_size, heap_used, heap_blocks, heap_largest, regions, mapped, largest_gap, overlays, virtual_allocs;
            public long cloth_setups, cloth_empty;
            public long render_texture_quality = -1, settings_quality = -1, settings_texture_quality = -1;
            public double HeapShare => heap_size > 0 ? (double)heap_used / heap_size : 0;
        }

        /// <summary>The last reading as one line, empty before the game runs.</summary>
        public static string Line { get; private set; } = "";
        public static Reading? Last { get; private set; }
        private double _next;
        private int _said;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var watch = new GameObject("Host memory watch");
            DontDestroyOnLoad(watch);
            watch.AddComponent<HostMemoryWatch>();
        }

        private void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _next) return;
            _next = now + Every;
            if (GameHost.Instance is not { Started: true, Game: { } game }) return;
            if (Parse(game.HostMemory) is not { } r) return;
            Last = r;
            Line = Describe(r);
            int level = Level(r);
            if (level <= _said) return;
            _said = level;
            Debug.LogWarning(level == 2
                ? $"ffx: host memory is full ({Line}). The game's allocations fail from here: rooms load incomplete and the game stops a few loads later. Save and restart."
                : $"ffx: host memory is filling up ({Line}). A long session ends with loads failing and the game stopping: save and restart soon.");
        }

        public static Reading? Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try { var r = JsonUtility.FromJson<Reading>(json); return r is { heap_size: > 0 } ? r : null; }
            catch (ArgumentException) { return null; }
        }

        /// <summary>0 fine, 1 past <see cref="WarnAt"/>, 2 full.</summary>
        public static int Level(Reading r) => r.HeapShare >= FullAt ? 2 : r.HeapShare >= WarnAt ? 1 : 0;

        public static string Describe(Reading r) =>
            $"heap {r.heap_used / 1048576.0:F0} of {r.heap_size / 1048576.0:F0} MB ({100 * r.HeapShare:F0}%), "
            + $"address space {r.mapped / 1048576.0:F0} MB mapped, largest gap {r.largest_gap / 1048576.0:F0} MB"
            + (r.cloth_empty > 0 ? $", {r.cloth_empty} of {r.cloth_setups} cloth set-up(s) built without vertices" : "");
    }
}
