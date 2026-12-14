// FFXU (lane B312, fx-battle-allocs): an in-place float sort that allocates nothing.
using System;
using System.Collections.Generic;

namespace FFXU.Runtime.Effects
{
    /// <summary>
    /// Lane B312: ascending in-place heapsort for floats. Unity's Mono <c>List&lt;float&gt;.Sort()</c> and
    /// <c>Array.Sort&lt;float&gt;</c> allocate a comparer each call; this does not. Equal values may swap, which no
    /// median or percentile can tell apart.
    /// Lane B315: every float sort on a runtime path goes through here; <c>FloatSortGuardTests</c> reads
    /// <c>Assets/FFXU/Runtime</c> for any other, outside the tests and an allow-list of checks and benches.
    /// Review B315: the order is the one Mono's sorts give, for every input. Infinities order as in Mono's. A NaN
    /// compares with nothing, so a heapsort leaves it anywhere while Mono's comparer puts it first (one NaN of nine
    /// moving a median from a number to the NaN); the range is read once for a NaN before the sort, and with one in it
    /// Mono's own sort gives the order (it allocates its comparer then: input that only broken source data brings, a
    /// NaN vertex position or frame time).
    /// <c>-0</c> and <c>+0</c> tie in both sorts, which may stand them in either order: no caller reads a zero's sign.
    /// </summary>
    internal static class FloatSort
    {
        /// <summary>Sorts the first <paramref name="n"/> values of <paramref name="a"/>, as <c>Array.Sort(a, 0, n)</c>.</summary>
        internal static void Sort(float[] a, int n)
        {
            if (n <= 1) return;
            for (int i = 0; i < n; i++)
                if (a[i] != a[i]) { Array.Sort(a, 0, n); return; }
            for (int start = (n >> 1) - 1; start >= 0; start--) SiftDown(a, start, n);
            for (int end = n - 1; end > 0; end--)
            {
                float tmp = a[0]; a[0] = a[end]; a[end] = tmp;
                SiftDown(a, 0, end);
            }
        }

        /// <summary>Sorts the whole list, as <c>List&lt;float&gt;.Sort()</c>.</summary>
        internal static void Sort(List<float> a)
        {
            int n = a.Count;
            if (n <= 1) return;
            for (int i = 0; i < n; i++)
                if (a[i] != a[i]) { a.Sort(); return; }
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
