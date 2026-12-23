// FFXU (lane B610, mod-ui-repairs): live self-check of the plugin windows' input: the wheel over one, and the resize grip.
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.Cameras;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-mod-window-input --devsave=7 --mods --assume-focus</c>: a throwaway mod, written into the run's own mods
    /// folder, opens a window with more rows than it shows at the left and a resizable one at the bottom right. A virtual mouse turns the wheel
    /// over the first and beside it, with the game's camera and with the Free camera: over it the window scrolls and neither
    /// the game nor the view hears it; beside it they do. Then it drags the second window's grip out and back: the grip
    /// stays under the pointer and the window keeps its right and bottom edges. Pictures go to <c>--shots=DIR</c>
    /// (default <c>mod-window-input</c> under the data folder).
    /// </summary>
    internal sealed class ModWindowInputSelfTest : MonoBehaviour
    {
        private const string ModId = "window-input-check";
        private bool _started, _done;
        private Mouse _mouse;
        private string _shots;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-mod-window-input")) return;
            var test = new GameObject("Mod window input check").AddComponent<ModWindowInputSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string mods = Path.Combine(Paths.Data, "selftest-window-input-mods"), bundled = Path.Combine(Paths.Data, "selftest-window-input-bundled");
            try
            {
                foreach (var folder in new[] { mods, bundled }) if (Directory.Exists(folder)) Directory.Delete(folder, true);
                Directory.CreateDirectory(bundled);
                string dir = Path.Combine(mods, ModId);
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "mod.toml"), $"id = \"{ModId}\"\nname = \"Window input check\"\nversion = \"1.0.0\"\napi = 50\n");
                File.WriteAllText(Path.Combine(dir, "main.lua"), @"
local rows = {}
for i = 1, 40 do rows[i] = { 'button', 'Row ' .. i, on_click = function() end } end
ffxu.ui.window('scroll', { title = 'Scrolls', anchor = 'left', x = 40, width = 260, max_height = 300, show = 'always', items = rows })
ffxu.ui.window('size', { title = 'Sizes', anchor = 'bottom_right', x = -30, y = -40, width = 300, height = 200, resizable = true, show = 'always',
  items = { { 'text', 'Anchored bottom right.' } } })
");
                test._shots = GameSettings.Arg("shots") ?? Path.Combine(Paths.Data, "mod-window-input");
                Directory.CreateDirectory(test._shots);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                test.Finish(false, "preparing the folders: " + e.Message);
                return;
            }
            ModRuntime.FolderOverride = mods;
            ModRuntime.BundledOverride = bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-window-input-stores");
        }

        private void Update()
        {
            if (_started || _done || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            SelfTestSteps.Start(this, Run(host), 240, why => Finish(false, why));
        }

        private void OnDestroy()
        {
            if (_mouse != null && _mouse.added) InputSystem.RemoveDevice(_mouse);
        }

        private static IEnumerator Until(Func<bool> met, double seconds)
        {
            for (double end = Time.realtimeSinceStartupAsDouble + seconds; !met() && Time.realtimeSinceStartupAsDouble < end;) yield return null;
        }

        private static IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }

        private IEnumerator Move(Vector2 to, bool held = false)
        {
            var from = _mouse.position.ReadValue();
            for (int k = 1; k <= 6; k++)
            {
                var at = Vector2.Lerp(from, to, k / 6f);
                var state = new MouseState { position = at, delta = (to - from) / 6f };
                InputSystem.QueueStateEvent(_mouse, held ? state.WithButton(MouseButton.Left, true) : state);
                yield return Frames(2);
            }
            var rest = new MouseState { position = to };
            InputSystem.QueueStateEvent(_mouse, held ? rest.WithButton(MouseButton.Left, true) : rest);
            yield return Frames(3);
        }

        private IEnumerator Notches(Vector2 at, int count)
        {
            for (int n = 0; n < count; n++)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = at, scroll = new Vector2(0, -1) });
                yield return Frames(1);
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
                yield return Frames(2);
            }
            yield return Until(() => false, 0.8); // the view eases
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_shots, name + ".png"));
            yield return Frames(4);
        }

        private static string Say(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        private static void Log(string s) => Debug.Log("ffx window-input: " + s);

        private IEnumerator Run(GameHost host)
        {
            bool Field() => Ui.Instance is { Pause: { Blocking: false } } && host.View.Current is { } s && s.Save.Valid
                && s.World.PlayerControl && !s.World.Battle && !s.World.MapLoading && !s.World.MapChange && !s.World.Fading;
            yield return Until(Field, 90);
            if (!Field()) { Finish(false, "no field with the player's control"); yield break; }
            ModRuntime mods = null;
            ModWindow scroll = null, size = null;
            yield return Until(() => (mods = ModRuntime.Instance) != null && (scroll = mods.Window(ModId, "scroll")) != null
                && (size = mods.Window(ModId, "size")) != null && mods.WindowsView?.WorldBoundOf(size) is { height: > 1f }, 30);
            if (scroll == null || size == null) { Finish(false, "the check's windows are not up"); yield break; }
            yield return Frames(10);
            var views = mods.WindowsView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual window mouse");
            yield return Frames(3);
            _mouse.MakeCurrent();
            var modes = CameraModes.Instance;
            var cam = StateView3D.ClassicCamera;
            var over = views.ScreenOf(views.WorldBoundOf(scroll).Value.center);
            var off = new Vector2(Screen.width * 0.5f, Screen.height * 0.75f);

            foreach (var mode in new[] { CameraMode.Game, CameraMode.Free })
            {
                yield return Move(over); // over the window before the mode may lock the cursor
                modes.Ask(mode);
                yield return Until(() => modes.Drawn == mode, 5);
                if (modes.Drawn != mode) { Finish(false, $"the {mode} camera was not drawn ({modes.Suspended})"); yield break; }
                yield return Until(() => false, 1);
                foreach (bool window in new[] { true, false })
                {
                    if (!window) yield return Move(off);
                    var at = window ? over : off;
                    int sent = GameInput.WheelsSent;
                    float fov = cam.fieldOfView, rows = views.BodyScrolled(scroll);
                    bool taken = ModWindowInput.Wheel;
                    yield return Notches(at, 8);
                    int toGame = GameInput.WheelsSent - sent;
                    float turned = cam.fieldOfView - fov, moved = views.BodyScrolled(scroll) - rows;
                    string said = Say($"{mode} camera, wheel {(window ? "over" : "beside")} the window: to the game {toGame}, view {turned:F2} degrees, window {moved:F0} px (cursor {Cursor.lockState}, window has the wheel {taken})");
                    Log(said);
                    bool own = mode == CameraMode.Free;
                    bool ok = window
                        ? toGame == 0 && Mathf.Abs(turned) < 0.05f && moved > 20f
                        : toGame > 0 && Mathf.Abs(moved) < 0.5f && (!own || turned > 1f);
                    if (window && own) yield return Shot("free-camera-wheel-over-window");
                    if (!ok) { Finish(false, said); yield break; }
                }
            }
            modes.Ask(CameraMode.Game);
            yield return Until(() => modes.Drawn == CameraMode.Game && Cursor.lockState == CursorLockMode.None, 5);

            foreach (var pull in new[] { new Vector2(-120, 80), new Vector2(60, -40) })
            {
                var grip = views.GripBound(size).Value.center;
                var edges = views.WorldBoundOf(size).Value;
                var from = views.ScreenOf(grip);
                var to = from + pull;
                yield return Move(from);
                yield return Move(from, held: true);
                yield return Move(to, held: true);
                if (pull.x < 0) yield return Shot("grip-pulled-out");
                yield return Move(to);
                var now = views.WorldBoundOf(size).Value;
                var off2 = views.ScreenOf(views.GripBound(size).Value.center) - to;
                string said = Say($"bottom-right window's grip pulled {pull.x:F0},{pull.y:F0} px: {edges.width:F0}x{edges.height:F0} -> {now.width:F0}x{now.height:F0}, the grip {off2.magnitude:F1} px from the pointer, right edge moved {now.xMax - edges.xMax:F1}, bottom {now.yMax - edges.yMax:F1}");
                Log(said);
                bool grew = now.width > edges.width + 1f && now.height > edges.height + 1f, shrank = now.width < edges.width - 1f && now.height < edges.height - 1f;
                if (off2.magnitude > 3f || Mathf.Abs(now.xMax - edges.xMax) > 1f || Mathf.Abs(now.yMax - edges.yMax) > 1f || (pull.x < 0 ? !grew : !shrank))
                { Finish(false, said); yield break; }
            }
            Finish(true, "the wheel over a mod window is the window's alone, beside it the game's and the Free camera's; a bottom-right window's grip follows the pointer");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-mod-window-input: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
