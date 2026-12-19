using System;
using System.Collections.Generic;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B566: whether this process has a display server to ask, and the window and monitor questions put to Unity
    /// only when there is one. On Linux the editor and the player talk to X11 (through XWayland on a Wayland session);
    /// with neither DISPLAY nor WAYLAND_DISPLAY there is none, as in an editor started from an ssh session, and Unity's
    /// monitor calls then crash the process instead of answering (a null dereference inside GetDisplayLayout:
    /// "Caught fatal signal - signo:11", 2026-12-20). The settings menus are built in tests as they are in the game,
    /// so every display question in <see cref="OptionsPanel"/> goes through here. Without a display the monitor list
    /// stays empty, the window's display and resolution read as none (a zero size, so a caller falls back to the
    /// window's own size), the place is the origin and the window mode reads as Windowed.
    /// </summary>
    internal static class DisplayServer
    {
        /// <summary>
        /// True when the display questions must not be asked. Fixed for the process: the environment does not change
        /// under a running editor or player. <see cref="NoneForTest"/>, while set, decides instead.
        /// </summary>
        internal static bool None => NoneForTest ?? _noneByEnvironment;

        /// <summary>
        /// Test seam: a test that sets it builds the menus as on a machine without a display while this one has one.
        /// The test that sets it resets it to null (the real answer) when it ends.
        /// </summary>
        internal static bool? NoneForTest;

        private static readonly bool _noneByEnvironment = IsNone(
            Application.platform == RuntimePlatform.LinuxPlayer || Application.platform == RuntimePlatform.LinuxEditor,
            Environment.GetEnvironmentVariable("DISPLAY"), Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"));

        /// <summary>The rule, apart from Unity: Linux without an X display and without a Wayland display.</summary>
        internal static bool IsNone(bool linux, string display, string waylandDisplay)
            => linux && string.IsNullOrEmpty(display) && string.IsNullOrEmpty(waylandDisplay);

        /// <summary>The window's mode; Windowed when there is no display to ask (Unity is not asked then).</summary>
        internal static FullScreenMode WindowMode => None ? FullScreenMode.Windowed : Screen.fullScreenMode;

        /// <summary>The display the window is on; <c>default</c> (no size) when there is no display to ask.</summary>
        internal static DisplayInfo MainDisplay => None ? default : Screen.mainWindowDisplayInfo;

        /// <summary>The desktop mode of the display; <c>default</c> (no size) when there is no display to ask.</summary>
        internal static Resolution CurrentResolution => None ? default : Screen.currentResolution;

        /// <summary>The window's top left corner, in desktop pixels; the origin when there is no display to ask.</summary>
        internal static Vector2Int WindowPosition => None ? default : Screen.mainWindowPosition;

        /// <summary>The modes the display offers; empty when there is no display to ask (the caller falls back).</summary>
        internal static Resolution[] Resolutions => None ? Array.Empty<Resolution>() : Screen.resolutions;

        /// <summary>Fills <paramref name="displays"/> with the monitors, and leaves it empty when there is no display to ask.</summary>
        internal static void Layout(List<DisplayInfo> displays)
        {
            if (None) return;
            Screen.GetDisplayLayout(displays);
        }
    }
}
