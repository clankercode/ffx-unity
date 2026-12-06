// FFXU (lane B130, log-exceptions): one rule for every draw list kept across frames.
#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Draw lists that keep a renderer's materials across frames (the battle avatars, the loading screen's model) must
    /// check them where they draw, not only where they were collected. A renderer's materials can be swapped and the old
    /// ones destroyed between two frames: <see cref="ActorFader"/> destroys its fade clones the frame a fade ends, the look
    /// switch and cloth binding replace a model's materials, and a model can be destroyed with its battler. A destroyed
    /// <see cref="Object"/> still sits in the list as a non-null C# reference, and <c>CommandBuffer.DrawRenderer</c> then
    /// throws <c>ArgumentNullException</c> ("material") once a frame until the list is built again (lane B130: 120 to 308
    /// exceptions per battle, from portraits that refreshed their list every 2 s).
    /// <para>The rule: before drawing a kept list, <see cref="Stale"/> asks whether any of its objects is gone. A stale
    /// list is built again at once from the renderers' current materials, and the rebuild is counted
    /// (<see cref="Rebuilds"/>). A draw whose renderer is gone, off or inactive is skipped as before.</para>
    /// </summary>
    internal static class CachedDraws
    {
        /// <summary>How many kept draw lists were found stale and rebuilt since start (for the checks and the log).</summary>
        internal static int Rebuilds { get; private set; }

        /// <summary>Whether a kept draw's Unity objects are gone (destroyed or never set).</summary>
        internal static bool Gone(Renderer? renderer, Material? material) => renderer == null || material == null;

        /// <summary>Whether any draw in <paramref name="draws"/> refers to a destroyed renderer or material (no allocation:
        /// pass static lambdas).</summary>
        internal static bool Stale<T>(List<T> draws, System.Func<T, Renderer?> renderer, System.Func<T, Material?> material)
        {
            for (int i = 0; i < draws.Count; i++)
                if (Gone(renderer(draws[i]), material(draws[i]))) return true;
            return false;
        }

        /// <summary>Counts one stale list rebuilt by <paramref name="owner"/>; logs the first few of each owner.</summary>
        internal static void CountRebuild(string owner)
        {
            Rebuilds++;
            if (!Logged.TryGetValue(owner, out int n)) n = 0;
            Logged[owner] = n + 1;
            if (n < 3) Debug.Log($"ffx cached-draws: {owner}: a kept draw list held a destroyed material or renderer; built again ({Rebuilds} rebuild(s) in all)");
        }

        private static readonly Dictionary<string, int> Logged = new();

        /// <summary>Tests: zero the counters.</summary>
        internal static void ResetForTest() { Rebuilds = 0; Logged.Clear(); }
    }
}
