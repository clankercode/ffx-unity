// FFXU (lane B11, viewport): one aspect policy for every view.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>The cutscene width cap (Settings › Display › Cutscene width).</summary>
    internal enum CutsceneWidth { Sixteen9 = 0, TwentyOne9 = 1, Full = 2 }

    /// <summary>
    /// The one place that decides how the game's camera fills a window of any shape (lane B11). The game frames for
    /// 16:9 with the PS2's vertical field of view, and the PS2 picture is the middle 4:3 of that (ffx-rust
    /// <c>docs/formats/render.md</c>, <c>PhyreScene_setCameraAspectRatio</c>). So:
    /// <list type="bullet">
    /// <item>from 4:3 up, the vertical field of view is the game's: between 4:3 and 16:9 the sides are cropped (never
    /// past the 4:3 box), wider than 16:9 they grow (Hor+). This is what every view drew before B11, unchanged;</item>
    /// <item>narrower than 4:3 (portrait, 1:2) the 4:3 box's width is kept and the vertical field of view grows (Vert-),
    /// so everything the PS2 showed stays on screen: <see cref="Frame.ScaleY"/> above 1;</item>
    /// <item>in cutscenes wider than the Cutscene width setting (16:9 by default; actors may be staged just off screen)
    /// the picture is still drawn whole, and the strips past the cap are dimmed and blurred (<see cref="CutsceneCap"/>):
    /// <see cref="Frame.CapWidth"/> below 1.</item>
    /// </list>
    /// 3D maps, battles, 2D rooms (layers and side fill) and the effects share the camera's projection, so a painted
    /// pixel and the 3D point drawn on it stay together at every shape, and <c>Camera.ScreenPointToRay</c> stays right.
    /// </summary>
    internal static class Viewport
    {
        /// <summary>The PS2's picture: the box always on screen.</summary>
        internal const float BoxAspect = 4f / 3f;
        /// <summary>The PC game's frame.</summary>
        internal const float GameAspect = 16f / 9f;
        internal const float Ultrawide = 21f / 9f;

        internal readonly struct Frame
        {
            /// <summary>The window's aspect (width / height).</summary>
            public readonly float WindowAspect;
            /// <summary>Multiplies the frustum's half height (above 1 only under Vert-).</summary>
            public readonly float ScaleY;
            /// <summary>The share of the window's width inside the cutscene cap (1: no cap or the window is narrower).</summary>
            public readonly float CapWidth;
            public Frame(float window, float scaleY, float capWidth) { WindowAspect = window; ScaleY = scaleY; CapWidth = capWidth; }
            public bool VertMinus => ScaleY > 1f + 1e-5f;
            public bool Capped => CapWidth < 1f - 1e-5f;
        }

        /// <summary>The frame for a window of <paramref name="windowAspect"/> with the picture's width capped at
        /// <paramref name="maxAspect"/> (<c>float.PositiveInfinity</c> for no cap).</summary>
        internal static Frame For(float windowAspect, float maxAspect = float.PositiveInfinity)
        {
            if (!float.IsFinite(windowAspect) || windowAspect <= 1e-4f) windowAspect = GameAspect;
            if (!(maxAspect >= BoxAspect)) maxAspect = BoxAspect;
            float scaleY = windowAspect < BoxAspect ? BoxAspect / windowAspect : 1f;
            float cap = windowAspect > maxAspect ? maxAspect / windowAspect : 1f;
            return new Frame(windowAspect, scaleY, cap);
        }

        /// <summary>The widest picture for a scene: the cutscene cap in an event's camera, none elsewhere.</summary>
        internal static float MaxAspect(bool cutscene, CutsceneWidth setting) => !cutscene ? float.PositiveInfinity : setting switch
        {
            CutsceneWidth.Sixteen9 => GameAspect,
            CutsceneWidth.TwentyOne9 => Ultrawide,
            _ => float.PositiveInfinity,
        };

        /// <summary>
        /// The game's camera is an event's: a field scene the player doesn't control, outside battles. Map changes and
        /// loads are not cutscenes (the cap would come and go for a frame).
        /// </summary>
        internal static bool IsCutscene(bool playerControl, bool battle, bool mapChange, bool loading) =>
            !playerControl && !battle && !mapChange && !loading;

        /// <summary>
        /// The game camera's projection at the window's shape: the game's frustum (vertical half angle
        /// <paramref name="fovY"/>/2, over <paramref name="squeeze"/> in the squeezed 2D rooms; the shift and the squeezed
        /// rooms' offset) at the window's aspect, its height times <see cref="Frame.ScaleY"/>. With ScaleY 1 (any window
        /// from 4:3 up) this is exactly the projection <see cref="StateView3D"/> drew before lane B11.
        /// </summary>
        internal static Matrix4x4 Projection(Frame f, float fovY, float squeeze, Vector2 shift, float offsetY, float near, float far)
        {
            float h = near * Mathf.Tan(fovY / 2) / squeeze * f.ScaleY;
            float w = h * f.WindowAspect;
            // the shift and the offset are fractions of the game's frame: under Vert- they stay at their place in the
            // 4:3 box, so they scale with the frame's half height before the growth (h / ScaleY)
            float hGame = h / f.ScaleY;
            float dx = -shift.x * w;
            float dy = -(shift.y * squeeze + offsetY) * hGame;
            return Matrix4x4.Frustum(-w + dx, w + dx, -h + dy, h + dy, near, far);
        }

        /// <summary>The 2D layers' horizontal clip scale: the painting's 16:9 width over the window's.</summary>
        internal static float LayerScaleX(Frame f) => GameAspect / (f.WindowAspect * f.ScaleY);
        /// <summary>The 2D layers' vertical clip factor: 1, or less under Vert- (the painting shrinks with the 3D).</summary>
        internal static float LayerScaleY(Frame f) => 1f / f.ScaleY;

        // ---- this frame's frame, set by StateView3D before the views draw ----

        /// <summary>The frame the views draw (16:9, no cap, until the first camera).</summary>
        internal static Frame Current { get; private set; } = For(GameAspect);
        /// <summary>The Cutscene width setting (Settings › Display; <c>--cutscene-width=16:9|21:9|full</c>).</summary>
        internal static CutsceneWidth CutsceneSetting = CutsceneWidth.Sixteen9;

        internal static Frame Update(float windowAspect, bool cutscene)
        {
            Current = For(windowAspect, MaxAspect(cutscene, CutsceneSetting));
            return Current;
        }

        internal static CutsceneWidth? ParseCutsceneWidth(string? text) => text switch
        {
            "16:9" or "169" or "16x9" => CutsceneWidth.Sixteen9,
            "21:9" or "219" or "21x9" => CutsceneWidth.TwentyOne9,
            "full" or "off" or "none" => CutsceneWidth.Full,
            _ => null,
        };
        internal static readonly string[] CutsceneWidthNames = { "16:9", "21:9", "Full" };
    }
}
