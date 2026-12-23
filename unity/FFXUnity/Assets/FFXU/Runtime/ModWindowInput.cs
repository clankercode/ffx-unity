// FFXU (lane B610, mod-ui-repairs): one answer to "does a mod window have this input now".
#nullable enable
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Which of the wheel, the right stick and the triggers a Lua mod's window has this frame. Everything else that reads
    /// them (the game's own input, FFXU's cameras, the airship map) asks here, so one turn of the wheel or push of the
    /// stick never does two things. The wheel is the window's while the pointer is over one that takes the pointer
    /// (<see cref="ModKeys.PointerOverWindow"/>) or that scrolls (a window with nothing to click lets clicks through and
    /// scrolls all the same: <see cref="SetWheel"/>); the stick and the triggers are its while the mod loader's pad scroll has a
    /// window to work (<see cref="SetPad"/>, each frame). Main thread only; allocates nothing.
    /// </summary>
    public static class ModWindowInput
    {
        private static bool _stick, _left, _right, _wheel;
        private static int _frame = int.MinValue;

        /// <summary>The mouse wheel scrolls (or is over) a mod window.</summary>
        public static bool Wheel => ModKeys.PointerOverWindow || _wheel && Fresh;
        /// <summary>The right stick scrolls a mod window.</summary>
        public static bool RightStick => _stick && Fresh;
        /// <summary>L2 folds or unfolds a mod window.</summary>
        public static bool LeftTrigger => _left && Fresh;
        /// <summary>R2 pages a mod window.</summary>
        public static bool RightTrigger => _right && Fresh;

        /// <summary>The mod loader says it late in a frame, so the game and the cameras read it in the next one. Older than
        /// that nobody holds the pad: a loader that stopped never keeps the stick from the player.</summary>
        private static bool Fresh => Time.frameCount - _frame is >= 0 and <= 1;

        /// <summary>Each frame, from the mod loader: what a shown window would take of the pad, whether or not the player
        /// is using it (so the first frame of a push is already the window's alone).</summary>
        internal static void SetPad(bool stick, bool left, bool right)
        {
            _stick = stick; _left = left; _right = right;
            _frame = Time.frameCount;
        }

        /// <summary>Each frame, from the mod loader beside <see cref="SetPad"/>: the pointer is over a shown window with more
        /// than it shows, so the wheel scrolls it.</summary>
        internal static void SetWheel(bool scrolls)
        {
            _wheel = scrolls;
            _frame = Time.frameCount;
        }

        /// <summary>No window has the wheel or the pad (the mod loader stopped, a test ended).</summary>
        internal static void Clear() { _stick = _left = _right = _wheel = false; _frame = int.MinValue; }
    }
}
