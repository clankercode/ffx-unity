// FFXU (lane B207, small-leftovers): offscreen stage draws are immune to the room's screen-space clips.
#nullable enable
using UnityEngine;
using UnityEngine.Rendering;

namespace FFXU.Runtime
{
    /// <summary>
    /// The room's screen-space clips, turned off for an offscreen draw and given back after it. Room, character and
    /// effect shaders run <c>RoomSceneryClip</c> (B164: 3D scenery outside a 2D room's painting while
    /// <c>RoomSideFill</c> is up, read from <c>_FfxuSceneryBounds</c>) and <c>SeeThroughClip</c> (B41/B104/B115: the
    /// third-person see-through circle, read from <c>_ffxu_see_from</c>). Both work in screen UV, which in an offscreen
    /// pass is the pass's own target (B204: <see cref="OffscreenCameraGlobals"/> sets the atlas size), so a stage cell
    /// near the atlas edge could be cut where the room's painting edge or circle falls. Every offscreen pass that sets
    /// <see cref="OffscreenCameraGlobals"/> calls <see cref="Begin"/> before its draws and <see cref="End"/> after them
    /// (the census in <c>OffscreenStageTests</c> holds every one to it). The water mirror needs neither: the clip skips
    /// itself under <c>_FfxuWaterMirror</c>.
    /// </summary>
    internal static class OffscreenRoomClip
    {
        internal static readonly int SceneryBoundsId = Shader.PropertyToID("_FfxuSceneryBounds");
        internal static readonly int SeeFromId = Shader.PropertyToID("_ffxu_see_from");

        /// <summary>The room's values, kept by <see cref="Begin"/> for <see cref="End"/> (a value type: no allocation).</summary>
        internal readonly struct Saved
        {
            public readonly Vector4 SceneryBounds;
            public readonly Vector4 SeeFrom;
            public Saved(Vector4 sceneryBounds, Vector4 seeFrom) { SceneryBounds = sceneryBounds; SeeFrom = seeFrom; }
        }

        /// <summary>Reads the room's current clip globals during RenderGraph recording, to restore via <see cref="End(RasterCommandBuffer, in Saved)"/>.</summary>
        internal static Saved Capture() => new Saved(Shader.GetGlobalVector(SceneryBoundsId), Shader.GetGlobalVector(SeeFromId));

        /// <summary>Keeps the room's clip globals and records their zeroing on <paramref name="cmd"/> (zero = off in both
        /// shaders: <c>rightX &lt;= leftX</c> for the scenery bounds, radius 0 for the circle).</summary>
        internal static Saved Begin(CommandBuffer cmd)
        {
            var saved = Capture();
            cmd.SetGlobalVector(SceneryBoundsId, Vector4.zero);
            cmd.SetGlobalVector(SeeFromId, Vector4.zero);
            return saved;
        }

        /// <summary>Records zeroing the room's clip globals on a RenderGraph <see cref="RasterCommandBuffer"/>.</summary>
        internal static void Begin(RasterCommandBuffer cmd)
        {
            cmd.SetGlobalVector(SceneryBoundsId, Vector4.zero);
            cmd.SetGlobalVector(SeeFromId, Vector4.zero);
        }

        /// <summary>Records giving the room's clip globals back on <paramref name="cmd"/>, after the stage's draws.</summary>
        internal static void End(CommandBuffer cmd, in Saved saved)
        {
            cmd.SetGlobalVector(SceneryBoundsId, saved.SceneryBounds);
            cmd.SetGlobalVector(SeeFromId, saved.SeeFrom);
        }

        /// <summary>Records giving the room's clip globals back on a RenderGraph <see cref="RasterCommandBuffer"/>.</summary>
        internal static void End(RasterCommandBuffer cmd, in Saved saved)
        {
            cmd.SetGlobalVector(SceneryBoundsId, saved.SceneryBounds);
            cmd.SetGlobalVector(SeeFromId, saved.SeeFrom);
        }
    }
}
