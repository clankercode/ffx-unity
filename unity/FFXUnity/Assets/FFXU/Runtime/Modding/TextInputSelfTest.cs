// FFXU (lane B597, mp-text-input): the live check of the mods' text fields (API 58) in the player.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using FFXU.Runtime;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using Debug = UnityEngine.Debug;

namespace FFXU.Modding
{
    /// <summary>
    /// <c>--selftest-text-input --devsave=7 --mods --assume-focus [--text-input-shots=DIR]</c>: a mod of its own draws a
    /// window with a code, a password and a name field while the game loads. Checks that <c>focus = true</c> has the keys
    /// once the field can be played; that H (bound by the mod), an arrow and F7 then reach neither the mod, the player nor the
    /// look; typing, a filter, Enter and Tab; that Esc leaves the field and opens no menu; that the same H and arrow act
    /// afterwards; a click on a field, a click on the ground (and that it walks with no field in use); the pad's
    /// South and East. Keys, mouse and pad are virtual
    /// Input System devices; the characters are key events sent to the panel, so the window system's own way to the panel
    /// (and an input method) is not part of it.
    /// </summary>
    internal sealed class TextInputSelfTest : MonoBehaviour
    {
        private const string ModId = "text-input-check";
        private const string Toml = "id = \"" + ModId + "\"\nname = \"Text input check\"\nversion = \"1.0.0\"\napi = 58\n";
        private const string Lua = @"
ffxu.ui.window('room', {
  title = 'Join a room', width = 340, anchor = 'center', show = 'always',
  on_key = function(k) ffxu.log('onkey ' .. k) end,
  items = {
    {'text', 'Room code'},
    {'text_input', id = 'code', placeholder = 'Room code', max = 12, focus = true,
     on_change = function(t) ffxu.ui.set('room', 'code', string.upper(t)) end,
     on_submit = function(t) ffxu.log('submit ' .. t) end},
    {'text', 'Password'},
    {'text_input', id = 'pass', placeholder = 'Password', password = true,
     on_change = function(t) ffxu.log('pass ' .. #t) end},
    {'text', 'Your name'},
    {'text_input', id = 'name', placeholder = 'Your name', value = 'Player'},
    {'button', 'Join', on_click = function() ffxu.log('join') end},
  },
})
ffxu.keys.bind('probe', 'H', 'Probe key')
ffxu.on('key', function(n) ffxu.log('bound ' .. tostring(n)) end)
";
        private const int CodeItem = 1;

        private readonly SelfTestInput _input = new SelfTestInput("FFXU virtual text keyboard", "FFXU virtual text pad");
        private readonly List<string> _failed = new List<string>();
        private Mouse _mouse;
        private ModRuntime _mods;
        private string _shots = "";
        private bool _started, _done;
        private int _checks;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-text-input")) return;
            var test = new GameObject("Text input check").AddComponent<TextInputSelfTest>();
            DontDestroyOnLoad(test.gameObject);
            string folder = Path.Combine(Paths.Data, "selftest-text-input-mods"), bundled = Path.Combine(Paths.Data, "selftest-text-input-bundled");
            test._shots = Path.Combine(Paths.Data, GameSettings.Arg("text-input-shots") ?? "text-input-shots");
            try
            {
                foreach (var dir in new[] { folder, bundled }) if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.CreateDirectory(Path.Combine(folder, ModId));
                Directory.CreateDirectory(bundled);
                Directory.CreateDirectory(test._shots);
                File.WriteAllText(Path.Combine(folder, ModId, "mod.toml"), Toml);
                File.WriteAllText(Path.Combine(folder, ModId, "main.lua"), Lua);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { test.Finish("writing the mod: " + e.Message); return; }
            ModRuntime.FolderOverride = folder;
            ModRuntime.BundledOverride = bundled;
            ModRuntime.StoreOverride = Path.Combine(Paths.Data, "selftest-text-input-stores");
        }

        private void OnDestroy()
        {
            _input.Dispose();
            if (_mouse != null) { InputSystem.RemoveDevice(_mouse); _mouse = null; }
        }

        private void Update()
        {
            if (_started || GameHost.Instance is not { Started: true } host) return;
            _started = true;
            StartCoroutine(Run(host));
        }

        private string FocusedId => _mods.TextFieldsForTest?.Focused?.Id ?? "none";

        private void Check(bool ok, string what)
        {
            _checks++;
            Debug.Log($"ffx selftest text-input: {(ok ? "ok" : "FAILED")}: {what}");
            if (!ok) _failed.Add(what);
        }

        private bool Logged(int from, string start)
        {
            for (int i = from; i < _mods.Logs.Count; i++) if (_mods.Logs[i].StartsWith(ModId + ": " + start, StringComparison.Ordinal)) return true;
            return false;
        }

        private static Vector3 PlayerAt(GameHost host)
        {
            foreach (var a in host.View.Actors()) if (a.Actor.Player) return a.Root.Origin;
            return Vector3.zero;
        }

        /// <summary>The player can walk, in the room the checks began in: without this "does not walk" would say nothing.</summary>
        private void CheckPlayable(GameHost host, int map, string when) =>
            Check(host.View.Current is { } s && s.World.Map == map && s.World.PlayerControl && !s.World.MapChange, when + ", the player can walk, in the same room");

        private static float Moved(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        private static IEnumerator Wait(double seconds)
        {
            double until = Time.realtimeSinceStartupAsDouble + seconds;
            while (Time.realtimeSinceStartupAsDouble < until) yield return null;
        }

        /// <summary>A key event as the panel gives it to the field that has the focus.</summary>
        private void Send(ModTextInput to, KeyCode code, char character = '\0', EventModifiers modifiers = EventModifiers.None)
        {
            if (to == null || _mods.TextFieldsForTest.BoxOf(to)?.Q<TextElement>() is not { } at) return;
            using var e = KeyDownEvent.GetPooled(new UnityEngine.Event { type = EventType.KeyDown, keyCode = code, character = character, modifiers = modifiers });
            e.target = at;
            at.SendEvent(e);
        }

        private void Type(string text)
        {
            foreach (char c in text) Send(_mods.TextFieldsForTest.Focused, KeyCode.None, c);
        }

        /// <summary>A key on the virtual keyboard and, in the frame it arrives, at the focused field.</summary>
        private IEnumerator Press(Key key, KeyCode code, EventModifiers modifiers = EventModifiers.None, double hold = SelfTestInput.GameHoldSeconds)
        {
            var field = _mods.TextFieldsForTest.Focused;
            _input.Press(key);
            yield return null;
            Send(field, code, '\0', modifiers);
            yield return Wait(hold);
            _input.ReleaseKeys();
            yield return Wait(0.3);
        }

        private IEnumerator Point(Vector2 at)
        {
            _mouse.MakeCurrent();
            for (int k = 3; k >= 0; k--)
            {
                InputSystem.QueueStateEvent(_mouse, new MouseState { position = at + new Vector2(k * 4, 0), delta = new Vector2(-4, 0) });
                yield return null;
                yield return null;
            }
        }

        private IEnumerator Click(Vector2 at)
        {
            yield return Point(at);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at }.WithButton(MouseButton.Left, true));
            yield return Wait(0.12);
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = at });
            yield return Wait(0.3);
        }

        private IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            string file = Path.Combine(_shots, name + ".png");
            ScreenCapture.CaptureScreenshot(file);
            yield return Wait(0.5);
            Debug.Log("ffx selftest text-input: picture " + file);
        }

        private IEnumerator Run(GameHost host)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 180);
            while (!(host.View.Current is { } s && s.World.PlayerControl && !s.World.MapChange && !s.World.SceneLoading
                && StateView3D.Instance is { } v && v.MapLevel == s.World.Level && v.ModelsPending == 0))
            {
                if (Time.realtimeSinceStartupAsDouble > deadline) { Finish("the field never settled"); yield break; }
                yield return null;
            }
            yield return Wait(2);
            _mods = ModRuntime.Instance;
            var mod = _mods != null && _mods.On ? _mods.Host.Find(ModId) : null;
            if (mod == null || !mod.Running || mod.OpenWindows.Count == 0) { Finish("its mod does not run (want --mods): " + mod?.Error); yield break; }
            var window = mod.OpenWindows[0];
            ModTextInput Input(string id) { foreach (var i in window.Inputs) if (i.Id == id) return i; return null; }
            string BoxText(string id) => _mods.TextFieldsForTest.BoxOf(Input(id))?.value;
            _mouse = InputSystem.AddDevice<Mouse>("FFXU virtual text mouse");
            for (int i = 0; i < 3; i++) yield return null;

            Check(FocusedId == "code" && host.Captured, $"focus = true, asked while the game loaded, has the keys (field {FocusedId}, captured {host.Captured})");

            int log = _mods.Logs.Count, map = host.View.Current.World.Map;
            var at = PlayerAt(host);
            bool look = FFXU.Runtime.Looks.LiveLook.Classic;
            yield return Press(Key.H, KeyCode.H);
            yield return Press(Key.F7, KeyCode.F7);
            yield return Press(Key.UpArrow, KeyCode.UpArrow, hold: 1.0);
            float walked = Moved(at, PlayerAt(host));
            Check(!Logged(log, "bound") && !Logged(log, "onkey"), "H reaches neither the mod's bind nor its on_key");
            Check(FFXU.Runtime.Looks.LiveLook.Classic == look, "F7 does not change the look");
            Check(walked < 0.01f, $"the up arrow held for a second does not walk ({walked:F2})");

            Type("wasd h1");
            yield return null;
            Check(Input("code").Text == "WASD H1" && BoxText("code") == "WASD H1", $"typed and put in capitals by the mod ('{BoxText("code")}')");
            yield return Press(Key.Enter, KeyCode.Return);
            Check(Logged(log, "submit WASD H1") && FocusedId == "code", "Enter submits and the field keeps the keys");
            Color32 Ink(string id) => _mods.TextFieldsForTest.BoxOf(Input(id)).Q<TextElement>().resolvedStyle.color;
            Check(BoxText("name") == "Player" && Ink("name").Equals(Ink("code")), $"a field filled by value looks like the typed one ({Ink("name")}, {Ink("code")})");
            Check(BoxText("pass") == "" && !Ink("pass").Equals(Ink("code")), $"and the empty one does not ({Ink("pass")})");
            yield return Shot("empty-filled-focused");
            yield return Press(Key.Tab, KeyCode.Tab);
            Check(FocusedId == "pass", "Tab goes to the next field (" + FocusedId + ")");
            Type("secret");
            yield return null;
            Check(Input("pass").Text == "secret" && Logged(log, "pass 6"), "the mod gets the password");
            yield return Shot("password-focused");
            yield return Press(Key.Tab, KeyCode.Tab);
            Input("name").SetText("Longer than Player");
            window.Dirty = true;
            foreach (var item in window.Items) if (item.Input == Input("name")) item.Dirty = true;
            yield return Wait(0.2);
            var name = _mods.TextFieldsForTest.BoxOf(Input("name"));
            Check(name.cursorIndex == 18 && name.selectIndex == 18, $"a longer text set by code has the caret at its end ({name.cursorIndex}, {name.selectIndex} of 18)");
            name.SelectAll();
            Send(Input("name"), KeyCode.Backspace, '\0', EventModifiers.FunctionKey);
            yield return null;
            Check(BoxText("name") == "" && Ink("name").Equals(new Color32(176, 195, 196, 255)), $"select all and Backspace empty a text set by code ('{BoxText("name")}', {Ink("name")})");
            yield return Press(Key.Tab, KeyCode.Tab, EventModifiers.Shift);
            yield return Press(Key.Tab, KeyCode.Tab, EventModifiers.Shift);
            Check(FocusedId == "code", "Shift+Tab goes back (" + FocusedId + ")");
            yield return Shot("code-focused");

            yield return Press(Key.Escape, KeyCode.Escape);
            yield return Wait(0.5);
            Check(FocusedId == "none" && !host.Captured, "Esc leaves the field");
            Check(Ui.Instance is not { Pause: { Blocking: true } } && host.View.Current is { Menus: { EscMenu: false } } && _mods.WindowsShown > 0, "and opens no menu, and the window stays");

            log = _mods.Logs.Count;
            at = PlayerAt(host);
            yield return Press(Key.H, KeyCode.H);
            yield return Press(Key.UpArrow, KeyCode.UpArrow, hold: 1.0);
            walked = Moved(at, PlayerAt(host));
            Check(Logged(log, "bound"), "the same H reaches the mod's bind now");
            Check(walked > 0.1f, $"and the same arrow walks ({walked:F2})");
            CheckPlayable(host, map, "after the walk");
            yield return Shot("left");

            if (!_mods.ScreenPoint(window, CodeItem, 0, out var field)) { Finish("the field is not drawn"); yield break; }
            var typed = _mods.TextFieldsForTest.BoxOf(Input("code"));
            var bound = typed.worldBound;
            yield return Click(field - new Vector2(bound.width * 0.45f * Screen.width / typed.panel.visualTree.worldBound.width, 0));
            Check(FocusedId == "code", "a click on the field takes the keys (" + FocusedId + ")");
            Check(typed.cursorIndex == typed.value.Length && typed.selectIndex == typed.cursorIndex,
                $"a click on the first letter leaves the caret at the end (caret {typed.cursorIndex}, selection {typed.selectIndex}, '{typed.value}')");
            at = PlayerAt(host);
            var ground = new Vector2(Screen.width * 0.33f, Screen.height * 0.55f);
            yield return Click(ground);
            yield return Wait(1);
            walked = Moved(at, PlayerAt(host));
            Check(FocusedId == "none", "a click on the ground lets them go");
            CheckPlayable(host, map, "after the click");
            Check(walked < 0.01f, $"and the player does not walk there ({walked:F2})");

            yield return Point(field);
            yield return _input.TapPad(GamepadButton.South, SelfTestInput.GameHoldSeconds);
            yield return null;
            Check(FocusedId == "code", "the pad's South on the field under the pointer takes the keys (" + FocusedId + ")");
            yield return _input.TapPad(GamepadButton.East, SelfTestInput.GameHoldSeconds);
            yield return null;
            Check(FocusedId == "none", "its East lets them go (" + FocusedId + ")");

            at = PlayerAt(host);
            yield return Click(ground);
            yield return Wait(1);
            walked = Moved(at, PlayerAt(host));
            Check(walked > 0.1f, $"with no field in use the same click on the ground walks ({walked:F2})");
            CheckPlayable(host, map, "at the end");
            Finish(null);
        }

        private void Finish(string stopped)
        {
            if (_done) return;
            _done = true;
            bool pass = stopped == null && _failed.Count == 0;
            string why = stopped ?? (pass ? $"{_checks} checks" : $"{_failed.Count} of {_checks} failed: {string.Join("; ", _failed)}");
            Debug.Log($"ffx selftest: {(pass ? "PASS" : "FAIL")} (text-input: {why})");
            SelfTestExit.Quit(pass ? 0 : 1);
        }
    }
}
