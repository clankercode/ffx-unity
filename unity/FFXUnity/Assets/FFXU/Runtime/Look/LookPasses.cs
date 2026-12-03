using System.Collections.Generic;
using UnityEngine.Rendering.Universal;

namespace FFXU.Runtime.Looks
{
    /// <summary>
    /// The full-screen look passes that are on this frame. A feature that owns one (the Esc menu's glass, a
    /// transition) adds it while it shows and removes it after; the world camera's renderer feature enqueues them.
    /// </summary>
    public static class LookPasses
    {
        private static readonly List<ScriptableRenderPass> Passes = new List<ScriptableRenderPass>();

        public static int Count => Passes.Count;

        public static void Add(ScriptableRenderPass pass)
        {
            if (pass != null && !Passes.Contains(pass)) Passes.Add(pass);
        }

        public static void Remove(ScriptableRenderPass pass) => Passes.Remove(pass);

        /// <summary>Enqueues the passes on a camera's renderer (each runs at its own render pass event).</summary>
        public static void Enqueue(ScriptableRenderer renderer)
        {
            for (int i = 0; i < Passes.Count; i++) renderer.EnqueuePass(Passes[i]);
        }
    }
}
