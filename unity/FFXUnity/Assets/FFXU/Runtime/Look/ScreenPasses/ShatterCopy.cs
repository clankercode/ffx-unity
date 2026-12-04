#nullable enable
using UnityEngine;

namespace FFXU.Runtime.Looks.ScreenPasses
{
    /// <summary>
    /// When and at what size the transition pass copies FFXU's picture for its glass. The game grabs its frame on the
    /// update it first draws the pieces, when FFXU already draws the battle, so FFXU keeps a copy of its last field frame
    /// instead. No earlier sign reaches an update boundary: the battle request byte (<c>g_BtlExe</c>), the battle status
    /// and the glass's set-up all read 0 at every boundary before the first piece, and the encounter roll gives no
    /// warning (measured on test-box, 2026-12-05). So every field frame is copied, at the game's own glass size:
    /// <list type="bullet">
    /// <item><see cref="Mode.Glass"/> (the default): every field frame, scaled to the game's glass (its render target,
    /// <see cref="GlassWidth"/> × <see cref="GlassHeight"/> at every window size measured), or the picture's own size
    /// when smaller. The pieces sample nothing finer in the game.</item>
    /// <item><see cref="Mode.Full"/>: every field frame at the picture's size (the first fix; kept for the cost run).</item>
    /// <item><see cref="Mode.Off"/>: never (the cost run's baseline; the glass is then black).</item>
    /// </list>
    /// <c>--shatter-copy=glass|full|off</c>.
    /// </summary>
    public sealed class ShatterCopy
    {
        public enum Mode { Glass, Full, Off }

        /// <summary>The game's render target for the pieces (<c>BrokenScreenEffect +0x6c/+0x70</c>), measured at 1280×720
        /// and 1861×1024 windows.</summary>
        public const int GlassWidth = 1280, GlassHeight = 720;

        public Mode Current = Mode.Glass;

        public static Mode Parse(string? arg) => arg switch
        {
            "full" => Mode.Full,
            "off" => Mode.Off,
            _ => Mode.Glass,
        };

        /// <summary>Whether this frame's picture is copied: every frame the field is shown, unless off.</summary>
        public bool Frame(bool fieldShown) => fieldShown && Current != Mode.Off;

        /// <summary>The copy's size for a picture of <paramref name="width"/> × <paramref name="height"/>.</summary>
        public Vector2Int Size(int width, int height)
        {
            if (Current != Mode.Glass || (width <= GlassWidth && height <= GlassHeight)) return new Vector2Int(width, height);
            // the glass's size, the picture's aspect kept (the pieces' UVs span the whole picture)
            float k = Mathf.Min((float)GlassWidth / width, (float)GlassHeight / height);
            return new Vector2Int(Mathf.Max(1, Mathf.RoundToInt(width * k)), Mathf.Max(1, Mathf.RoundToInt(height * k)));
        }
    }
}
