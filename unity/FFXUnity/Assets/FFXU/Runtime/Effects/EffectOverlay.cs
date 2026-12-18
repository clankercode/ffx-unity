// FFXU (lane B552, remiem-door-emblems): dev tooling that reads what the rasteriser put in the depth buffer where an
// effect is drawn, so that a lit overlay laid exactly on a wall or door (the glowing emblems on the Remiem temple
// door, field program lmyt00-fp3) can be compared with the surface under it.
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    internal static class EffectOverlay
    {
        /// <summary>
        /// Dev builds only, with <c>--view-depth</c>: the effect passes copy the depth buffer they draw into into
        /// <see cref="DepthDumpTarget"/> after each of their passes, for the view-shot self-test to read back (what
        /// the rasteriser put there, against where the surfaces really are).
        /// </summary>
        internal static readonly bool DepthDump = BuildFlavor.IsDev && GameSettings.Flag("view-depth");

        /// <summary>
        /// Dev builds only, with <c>--view-depth-cards</c>: overlays write depth, so that the depth dump shows an
        /// overlay's own rasterised depth wherever it is in front of the surface under it.
        /// </summary>
        internal static readonly bool DepthDumpCards = BuildFlavor.IsDev && GameSettings.Flag("view-depth-cards");

        /// <summary>The depth dump of the last frame rendered with <see cref="DepthDump"/> (null until then).</summary>
        internal static RenderTexture? DepthDumpTarget { get; set; }

        /// <summary>The render-graph handle of <see cref="DepthDumpTarget"/>.</summary>
        internal static RTHandle? DepthDumpHandle { get; set; }
    }
}
