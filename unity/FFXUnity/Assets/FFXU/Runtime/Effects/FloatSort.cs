// FFXU (lane B312, fx-battle-allocs): an in-place float sort that allocates nothing.
using System.Collections.Generic;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B312: ascending in-place heapsort for floats. Unity's Mono <c>List&lt;float&gt;.Sort()</c> and
    /// <c>Array.Sort&lt;float&gt;</c> allocate a comparer each call; this does not. Callers pass finite values (the
    /// order of NaNs is not defined); equal values may swap, which no median or percentile can tell apart.
    /// Lane B315: every float sort on a runtime path goes through here; <c>FloatSortGuardTests</c> reads
    /// <c>Assets/FFXU/Runtime</c> for any other, outside the tests and an allow-list of checks and benches.
    /// </summary>
    internal static class FloatSort
    {
        /// <summary>Sorts the first <paramref name="n"/> values of <paramref name="a"/>.</summary>
        internal static void Sort(float[] a, int n)
        {
            if (n <= 1) return;
            for (int start = (n >> 1) - 1; start >= 0; start--) SiftDown(a, start, n);
            for (int end = n - 1; end > 0; end--)
            {
                float tmp = a[0]; a[0] = a[end]; a[end] = tmp;
                SiftDown(a, 0, end);
            }
        }

        /// <summary>Sorts the whole list.</summary>
        internal static void Sort(List<float> a)
        {
            int n = a.Count;
            if (n <= 1) return;
            for (int start = (n >> 1) - 1; start >= 0; start--) SiftDown(a, start, n);
            for (int end = n - 1; end > 0; end--)
            {
                float tmp = a[0]; a[0] = a[end]; a[end] = tmp;
                SiftDown(a, 0, end);
            }
        }

        private static void SiftDown(float[] a, int root, int end)
        {
            while (true)
            {
                int child = (root << 1) + 1;
                if (child >= end) return;
                int swap = root;
                if (a[swap] < a[child]) swap = child;
                if (child + 1 < end && a[swap] < a[child + 1]) swap = child + 1;
                if (swap == root) return;
                float tmp = a[root]; a[root] = a[swap]; a[swap] = tmp;
                root = swap;
            }
        }

        private static void SiftDown(List<float> a, int root, int end)
        {
            while (true)
            {
                int child = (root << 1) + 1;
                if (child >= end) return;
                int swap = root;
                if (a[swap] < a[child]) swap = child;
                if (child + 1 < end && a[swap] < a[child + 1]) swap = child + 1;
                if (swap == root) return;
                float tmp = a[root]; a[root] = a[swap]; a[swap] = tmp;
                root = swap;
            }
        }
    }
}
