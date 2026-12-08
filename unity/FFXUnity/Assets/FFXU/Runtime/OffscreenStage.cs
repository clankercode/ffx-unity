// FFXU (lane B160, battle-fixes): one rule for the model stages that draw into their own render texture.
#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The results screen's spoils, the encounter editor's preview and the CTB portraits draw models into their own
    /// render textures from <see cref="UnityEngine.Rendering.RenderPipelineManager.beginContextRendering"/>. That event
    /// fires for every render the pipeline makes, not only the world's. Remastered's water mirror makes one each frame,
    /// before the world camera's, through <c>SubmitRenderRequest</c>, with <see cref="GL.invertCulling"/> on, because a
    /// mirror flips handedness. A stage that drew there had its own models culled inside out: front faces culled, back
    /// faces drawn. Classic has no mirror, so the same model looked right there and "flipped faces" on F7 (lane B160:
    /// the results-screen equipment, a moomba's spoil, a fiend in the encounter editor, all in rooms with water).
    /// <para>The rule: a stage draws only in a render that is not inverted, and, while the world camera is on, only in
    /// the render that has the world camera. When the world camera rests (Blur/Dim backdrop), any non-inverted render
    /// may carry the draw.</para>
    /// </summary>
    internal static class OffscreenStage
    {
        /// <summary>Whether a stage may draw in this render (pure: the parts of <see cref="MayDrawNow"/>).</summary>
        internal static bool MayDraw(bool invertedCulling, bool worldCameraOn, bool worldCameraInRender) =>
            !invertedCulling && (!worldCameraOn || worldCameraInRender);

        /// <summary>Whether a stage may draw in the render whose cameras are <paramref name="cameras"/>.</summary>
        internal static bool MayDrawNow(List<Camera> cameras)
        {
            var world = StateView3D.ClassicCamera;
            bool on = world != null && world.isActiveAndEnabled;
            return MayDraw(GL.invertCulling, on, on && cameras.Contains(world!));
        }

        /// <summary>How many renders a stage let pass by this rule since start (for the checks and the log).</summary>
        internal static long Skipped { get; private set; }

        /// <summary><see cref="MayDrawNow"/>, counting the renders it lets pass.</summary>
        internal static bool Allow(List<Camera> cameras)
        {
            if (MayDrawNow(cameras)) return true;
            Skipped++;
            return false;
        }
    }
}
