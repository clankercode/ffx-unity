// FFXU (lane B552, remiem-door-emblems): a lit overlay that the game lays exactly on a wall or door (the glowing
// emblems on the Remiem temple door, field program lmyt00-fp3) loses the depth test against the surface it lies
// on, because two coplanar meshes rasterise to depths that differ by interpolation noise and the surface may sit
// a hair in front of the card: the overlay is cut off along a ragged edge. Such an overlay is drawn nearer the
// camera, so it wins the tie.
using System.Globalization;
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime.Effects
{
    internal static class EffectOverlay
    {
        /// <summary>
        /// How many steps of a 24-bit depth buffer nearer the camera a depth-tested overlay is drawn. The door
        /// under the Remiem cards rasterises 1 to 4 steps nearer than the cards' own plane, and a card up to 3
        /// steps farther than its own (measured on OpenGL Core, 180 units away, where a step is 0.004 units): with
        /// no pull 31 / 95 / 38 % of the three emblems is drawn, and the worst pixel there needs 12 steps. A step
        /// is d * d / (2^23 * |P[2][3]|) of world distance at distance d, so the pull is 0.062 units at 180 units
        /// (0.034 % of the distance) and grows with the distance squared, as the noise does. On Vulkan's reversed
        /// float depth the same pull is thousands of steps, which costs nothing.
        /// </summary>
        internal const float Quanta = 16f;

        /// <summary>
        /// The least world distance a depth-tested overlay is drawn nearer by. Close to a wall a depth step
        /// shrinks to nothing (one step is 0.0001 units at 27 units) and what costs the tie is no longer the depth
        /// buffer but the two surfaces not being the same surface: on the Remiem door the door's rasterised depth
        /// and the card's are up to 0.02 units apart at 27 to 56 units, and the door sits about 0.0002 units in
        /// front of the card's plane (a few float32 steps of a coordinate near 750). A twentieth of a unit covers
        /// that out to the closest a camera gets, and is nothing in front of a wall that anything stands behind.
        /// Beyond about 160 units <see cref="Quanta"/> steps are the larger of the two.
        /// </summary>
        internal const float Floor = 0.05f;

        /// <summary>
        /// The largest share of its own distance the step term may pull an overlay by. The step term grows with
        /// the distance squared while the raster noise it has to beat is a fixed handful of steps, so uncapped it
        /// reaches 12.5% of the distance at the game's 65536 far plane: at that range the card would draw through
        /// anything within thousands of units in front of it. A tenth of a percent is about three times the door's
        /// 0.034% at 180 units, where the pull is unchanged, and keeps the far pull at 65 units at the far plane.
        /// The cap binds on the steps term only (see <see cref="MaxShareFor"/>); the <see cref="Floor"/> is nearer
        /// than it everywhere the floor dominates, and the dev fixed share passes through it untouched.
        /// </summary>
        internal const float MaxShare = 0.001f;

        /// <summary>
        /// Whether a draw with this look is an overlay: it is depth-tested against the scene (not drawn always)
        /// and writes no depth of its own. A draw that writes depth is a surface of its own, and a draw that is
        /// not depth-tested is not in a tie with anything.
        /// </summary>
        internal static bool IsOverlay(EffectDrawView.Look look) => look.Test == CompareFunction.LessEqual && !look.Write;

        /// <summary>
        /// The fixed share of its distance an overlay is drawn nearer by: none in the shipped rule, and the dev
        /// <c>--fx-overlay-pull=SHARE</c> when that is given. The shader takes the largest of this, the share
        /// that <see cref="ScaleFor"/> asks for and the share that <see cref="FloorFor"/> asks for.
        /// </summary>
        internal static float PullFor(EffectDrawView.Look look)
        {
            if (!IsOverlay(look) || Mode == "off") return 0f;
            return float.TryParse(Mode, NumberStyles.Float, CultureInfo.InvariantCulture, out float share) && share >= 0f
                ? share : 0f;
        }

        /// <summary>
        /// The depth steps an overlay is drawn nearer by (<see cref="Quanta"/>), which the shader turns into
        /// a share of the vertex's distance; zero for any other draw, and for a dev fixed share.
        /// </summary>
        internal static float ScaleFor(EffectDrawView.Look look) =>
            IsOverlay(look) && Mode != "off" && PullFor(look) == 0f ? Quanta : 0f;

        /// <summary>
        /// The world distance an overlay is drawn nearer by at the least (<see cref="Floor"/>), which the shader
        /// turns into a share of the vertex's distance; zero for any other draw, and for a dev fixed share.
        /// </summary>
        internal static float FloorFor(EffectDrawView.Look look) =>
            IsOverlay(look) && Mode != "off" && PullFor(look) == 0f ? Floor : 0f;

        /// <summary>The share cap for the step term (<see cref="MaxShare"/>), zero exactly when the steps are.</summary>
        internal static float MaxShareFor(EffectDrawView.Look look) =>
            IsOverlay(look) && Mode != "off" && PullFor(look) == 0f ? MaxShare : 0f;

        /// <summary>
        /// Dev builds only, for before/after stills: <c>--fx-overlay-pull=off</c> draws the overlays where the
        /// game puts them (the behaviour before this lane), <c>--fx-overlay-pull=always</c> draws them without
        /// a depth test (what an overlay that nothing hides looks like) and <c>--fx-overlay-pull=SHARE</c> draws
        /// them that fixed share of their distance nearer the camera in place of the shipped rule.
        /// </summary>
        internal static string Mode => GameSettings.Arg("fx-overlay-pull") ?? string.Empty;

        /// <summary>The depth test an overlay's material gets: its own, or always in the dev <c>always</c> mode.</summary>
        internal static CompareFunction TestFor(EffectDrawView.Look look) =>
            Mode == "always" && IsOverlay(look) ? CompareFunction.Always : look.Test;

        /// <summary>Whether a draw with this look writes depth: its own answer, or yes in the dev depth dump.</summary>
        internal static bool WriteFor(EffectDrawView.Look look) => look.Write || (DepthDumpCards && IsOverlay(look));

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
