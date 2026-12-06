// FFXU (lane B11, viewport): no black frame while the window is resized live.
#nullable enable
using UnityEngine;

namespace FFXU.Runtime
{
    /// <summary>
    /// Keeps the picture on screen through a live resize on X11 and XWayland (the owner's KDE desktop, and the boxes'
    /// virtual displays). Unity's player window keeps X11's default bit gravity, <c>ForgetGravity</c>: at every configure
    /// to a new size the X server throws the window's contents away and shows its background (black) until the player
    /// presents a picture of the new size, a frame or more later. That's the owner's "black flash for a frame most of the
    /// time" (2026-12-03). With <c>NorthWestGravity</c> the server keeps the last picture, anchored at the top left, until
    /// the next one arrives. The window's background is also set to None, so the strip a growing window exposes keeps
    /// what the screen showed there instead of being painted black. Two attributes, set once (and again when Unity makes a
    /// new window): nothing per frame. <c>--resize-guard=off</c> leaves the window as Unity made it (the "before" of the resize check).
    /// </summary>
    internal sealed class ResizeGuard : MonoBehaviour
    {
        internal static ResizeGuard? Instance { get; private set; }
        /// <summary>The window the gravity was set on (0: not yet, or not an X11 window).</summary>
        internal uint Window { get; private set; }
        internal static bool Enabled => GameSettings.Arg("resize-guard") != "off";
        private double _next;
        private int _tries;
        private FullScreenMode _mode;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (Application.platform != RuntimePlatform.LinuxPlayer || Application.isBatchMode || !Enabled) return;
            var go = new GameObject("FFXU resize guard") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<ResizeGuard>();
        }

        private void Update()
        {
            // a mode change can make Unity create a new window: look again
            if (Screen.fullScreenMode != _mode) { _mode = Screen.fullScreenMode; Window = 0; _tries = 0; _next = 0; }
            if (Window != 0 || _tries >= 8) return;
            double now = Time.realtimeSinceStartupAsDouble;
            if (now < _next) return;
            _tries++;
            _next = now + 0.5 * _tries; // the window manager lists the window a moment after it maps
            using var x = WindowX11.Open();
            if (x == null)
            {
                if (_tries == 8) Debug.Log("ffx: display: resize guard: no X11 window (Wayland or no display): left as it is");
                return;
            }
            var before = x.Attributes();
            x.SetResizeAttributes(WindowX11.NorthWest);
            var after = x.Attributes();
            x.DrainErrors();
            Window = x.Window;
            Debug.Log($"ffx: display: resize guard: window 0x{x.Window:x} bit gravity {before.BitGravity} -> {after.BitGravity} "
                + "and background None (a resize keeps the last picture; a grown edge isn't painted black)");
        }

        private void OnDestroy() { if (Instance == this) Instance = null; }
    }
}
