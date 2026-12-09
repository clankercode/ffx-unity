// FFXU (lane B160, battle-fixes): one rule for the model stages that draw into their own render texture.
#nullable enable
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// The results screen's spoils, the encounter editor's preview, the party picker and the CTB portraits draw models
    /// into their own render textures from <see cref="UnityEngine.Rendering.RenderPipelineManager.beginContextRendering"/>.
    /// That event fires for every render the pipeline makes, not only the world camera's. Historically (before lane
    /// B201 moved the Remastered water mirror into an in-RenderGraph pass on <see cref="StateView3D.ClassicCamera"/>
    /// using command-buffer <c>SetInvertCulling</c>), the mirror ran a separate <c>SubmitRenderRequest</c> with
    /// <see cref="GL.invertCulling"/> enabled, causing stages that drew there to cull front faces inside out (lane
    /// B160). Keeping this gate prevents any future offscreen or inverted camera submission from hijacking stage draws.
    /// <para>The rule: a stage draws only in a render that is not inverted, and, while the world camera is on, only in
    /// the render that has the world camera. When the world camera rests (Blur/Dim backdrop), any non-inverted render
    /// may carry the draw. Because <c>beginContextRendering</c> executes before URP's per-camera setup, every stage
    /// also sets its own URP camera globals through <see cref="OffscreenCameraGlobals"/> (lane B204).</para>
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
