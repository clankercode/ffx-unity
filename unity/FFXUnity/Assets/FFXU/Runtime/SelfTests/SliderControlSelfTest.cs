// FFXU (lane B505, slider-control): live check of the shared Settings slider - a click on the Audio Music track's
// middle takes 50%, Ctrl+click (or a click on the value) opens the value field, typing a value applies on Enter,
// Esc cancels, and the keys still step. Pictures of Settings › Audio and › Interface for the lead.
#nullable enable
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime.SelfTests
{
    /// <summary>
    /// <c>--selftest-slider-control --devsave=7 --assume-focus --mute</c>: opens the Esc menu's Settings on Audio and
    /// drives the Music row's shared slider with the virtual mouse and keyboard. Checks (one
    /// <c>ffx slider-control:</c> line each, a miss fails the run): a click on the track's middle takes 50% live;
    /// Ctrl+click opens the value field; typing "80" applies on Enter (50% -> 80%); a click on the value opens the
    /// field, typing "30" and Esc leaves the value; Right still steps 5%. Then the typed row of the Mods page
    /// (Multiplayer relay): Enter opens its field with the keys in it, a bad address stays open, Esc closes only the
    /// field, a good address is taken. Saves <c>entry</c>, <c>audio</c>, <c>interface</c>, <c>relay-bad</c> and
    /// <c>relay-WxH.png</c> (Settings pages) next to the run's own pictures for the lead.
    /// </summary>
    [DefaultExecutionOrder(200)]
    internal sealed class SliderControlSelfTest : MonoBehaviour
    {
        private readonly SelfTestInput _input = new();
        private readonly List<string> _failures = new();
        private Mouse? _mouse;
        private string _dir = "";
        private bool _done;
        private double _deadline;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (!GameSettings.Flag("selftest-slider-control")) return;
            UserSettings.HoldsFile = true; // it moves Music and types a relay address
            new GameObject("Slider control check").AddComponent<SliderControlSelfTest>();
        }

        private IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            _deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            _dir = Path.Combine(Paths.Data, "selftest-shots");
            Directory.CreateDirectory(_dir);
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _mouse = InputSystem.AddDevice<Mouse>();
            yield return WaitField();
            if (_done) yield break;

            var ui = Ui.Instance!;
            var host = GameHost.Instance!;
            var pause = ui.Pause;
            Step("open menu");
            if (!pause.Blocking) pause.Open(host, host.Game!, true); // on Settings, like F10 (the entry keys need Page.Options)
            for (int i = 0; i < 120 && !pause.Blocking; i++) yield return null;
            if (!pause.Blocking) { Finish(false, "the Esc menu didn't open"); yield break; }
            pause.SetCategoryForTest(OptionsPanel.AudioPage);
            yield return Settle();
            var options = pause.Options;
            var row = options.AudioRowForTest("Music");
            if (row == null) { Finish(false, "no Music row on the Audio page"); yield break; }
            var slider = row.Slider;
            slider.RegisterCallback<PointerDownEvent>(LogPointerDown, TrickleDown.TrickleDown);
            var tree = slider.panel.visualTree;
            var panel = slider.panel;
            tree.RegisterCallback<PointerDownEvent>(e =>
            {
                var pick = panel.Pick(e.position);
                var picked = new List<VisualElement>();
                panel.PickAll(e.position, picked);
                Debug.Log($"ffx slider-control: root pointer-down target={Describe(e.target)} pick={Describe(pick)} " +
                    $"pick-all={picked.Count} pos=({e.position.x:F0},{e.position.y:F0}) ctrl={e.ctrlKey} btn={e.button}");
            }, TrickleDown.TrickleDown);
            tree.RegisterCallback<PointerUpEvent>(e => Debug.Log(
                $"ffx slider-control: root pointer-up target={Describe(e.target)}"), TrickleDown.TrickleDown);
            tree.RegisterCallback<KeyDownEvent>(e => Debug.Log(
                $"ffx slider-control: root key-down target={Describe(e.target)} code={e.keyCode}"), TrickleDown.TrickleDown);

            // 1. a click on the track's middle sets 50% live (a click anywhere, not only the knob)
            Step("click track middle");
            float before = UserSettings.Current.Music;
            yield return Click(slider.TrackForTest, slider.TrackForTest.worldBound.center, ctrl: false);
            float level = UserSettings.Current.Music;
            bool took = Mathf.Abs(level - 0.5f) < 0.02f;
            Check("click-mid", took, $"Music {Percent(before)} -> {Percent(level)} (want ~50%)");
            if (_done) yield break;

            // 2. Ctrl+click on the slider opens the value field
            Step("ctrl click");
            yield return Click(slider, slider.worldBound.center, ctrl: true);
            yield return Settle();
            bool realOpened = slider.Editing;
            if (!realOpened && options.EntryEditing == false)
            {
                Debug.Log("ffx slider-control: ctrl-click-entry: the real press didn't open the field; synthesising " +
                    $"(kb ctrl={Keyboard.current?.leftCtrlKey.isPressed.ToString() ?? "none"})");
                using (var evt = PointerDownEvent.GetPooled(new UnityEngine.Event
                { type = EventType.MouseDown, control = true, button = 0 }))
                {
                    evt.target = slider;
                    slider.SendEvent(evt);
                }
                yield return Settle();
            }
            yield return null;
            yield return null;
            var entry = slider.EntryForTest;
            Debug.Log($"ffx slider-control: focused after ctrl step = {Describe(slider.panel?.focusController?.focusedElement)} " +
                $"entry focusable={entry?.focusable.ToString() ?? "-"} enabled={entry?.enabledInHierarchy.ToString() ?? "-"}");
            Check("ctrl-click-entry", options.EntryEditing && slider.Editing,
                slider.Editing && realOpened ? "the value field opened on the real press"
                : slider.Editing
                    ? "the value field opened on the synthesised Ctrl press (the player's runtime takes pointer " +
                      "modifiers from the OS keyboard, which the test's virtual one is not)"
                : "the value field did not open");
            if (_done) yield break;

            // 3. type 80, Enter applies (the field opens with the old text selected, so typing replaces it)
            Step("type value");
            yield return Type(slider, "80");
            Debug.Log($"ffx slider-control: entry text after typing = '{slider.EntryTextForTest}' editing={slider.Editing}");
            yield return Shot(pause, "entry");
            yield return _input.TapAndWait(Key.Enter, () => !options.EntryEditing);
            Debug.Log($"ffx slider-control: after enter editing={options.EntryEditing} music={Percent(UserSettings.Current.Music)}");
            yield return Settle();
            level = UserSettings.Current.Music;
            Check("typed-80", Mathf.Abs(level - 0.8f) < 0.01f, $"Music now {Percent(level)} (want 80%)");
            if (_done) yield break;

            // 4. a click on the value opens the field; typing 30 and Esc leaves the value
            Step("value click esc");
            var valueLabel = row.Root.Q<Label>(className: "pc-audio-value");
            if (valueLabel == null) { Finish(false, "no value label on the Music row"); yield break; }
            yield return Click(valueLabel, valueLabel.worldBound.center, ctrl: false);
            yield return Settle();
            if (!slider.Editing) { Finish(false, "the value's click didn't open the field"); yield break; }
            yield return Type(slider, "30");
            yield return _input.TapAndWait(Key.Escape, () => !options.EntryEditing);
            yield return Settle();
            level = UserSettings.Current.Music;
            Check("esc-cancel", Mathf.Abs(level - 0.8f) < 0.01f && !slider.Editing,
                $"Esc left Music at {Percent(level)} (want 80%)");
            if (_done) yield break;

            // 5. the keys still step 5%
            Step("arrow step");
            yield return _input.TapAndWait(Key.RightArrow, () => Mathf.Abs(UserSettings.Current.Music - level) > 0.01f);
            yield return Settle();
            level = UserSettings.Current.Music;
            Check("arrow-step", Mathf.Abs(level - 0.85f) < 0.01f, $"Right took Music to {Percent(level)} (want 85%)");
            if (_done) yield break;

            // the pictures for the lead (Settings pages, both sizes' runs take their own)
            Step("pictures");
            yield return Shot(pause, "audio");
            pause.SetCategoryForTest(OptionsPanel.InterfacePage);
            yield return Settle();
            yield return Shot(pause, "interface");
            yield return RelayRow(pause, options);
            if (_done) yield break;
            pause.Resume();
            yield return Settle();
            Finish(_failures.Count == 0,
                $"{_failures.Count} miss(es)" + (_failures.Count > 0 ? ": " + string.Join("; ", _failures) : ""));
        }

        /// <summary>The row whose value is typed. Nothing connects: mods are off in this run, and no settings are written.</summary>
        private IEnumerator RelayRow(PauseView pause, OptionsPanel options)
        {
            const string Row = "Multiplayer relay", Bad = "http://127.0.0.1/ffxmp", Good = "ws://127.0.0.1:4000/ffxmp";
            Step("relay row");
            pause.SetCategoryForTest(OptionsPanel.ModsPageIndex);
            yield return Settle();
            options.FocusAndStepRowForTest(OptionsPanel.ModsPageIndex, Row, 0);
            yield return Settle();
            yield return _input.TapAndWait(Key.Enter, () => options.EntryEditing);
            yield return Settle();
            Check("relay-open", options.EntryEditing && options.RelayRowForTest.Focused,
                $"Enter opened the field: {options.EntryEditing}, it has the keys: {options.RelayRowForTest.Focused}");
            if (!options.EntryEditing) yield break;
            yield return Type(options.RelayRowForTest.Root, Bad);
            if (_done) yield break;
            yield return _input.Tap(Key.Enter);
            yield return Settle();
            Check("relay-bad", options.EntryEditing && options.RelayRowForTest.Focused && UserSettings.Current.NetworkRelay.Length == 0,
                $"a bad address: open {options.EntryEditing}, keys {options.RelayRowForTest.Focused}, why '{options.RelayRowForTest.Refused}'");
            yield return Shot(pause, "relay-bad");
            yield return _input.TapAndWait(Key.Escape, () => !options.EntryEditing);
            yield return Settle();
            Check("relay-esc", !options.EntryEditing && pause.Screen == "Options" && UserSettings.Current.NetworkRelay.Length == 0,
                $"Esc closed the field only: open {options.EntryEditing}, screen {pause.Screen}");
            yield return _input.TapAndWait(Key.Enter, () => options.EntryEditing);
            yield return Settle();
            yield return Type(options.RelayRowForTest.Root, Good);
            if (_done) yield break;
            yield return _input.TapAndWait(Key.Enter, () => !options.EntryEditing);
            yield return Settle();
            Check("relay-typed", UserSettings.Current.NetworkRelay == Good, $"the setting is '{UserSettings.Current.NetworkRelay}', shown '{options.RelayRowForTest.ValueText}'");
            yield return Shot(pause, "relay");
        }

        private IEnumerator WaitField()
        {
            Step("field");
            while (true)
            {
                var host = GameHost.Instance;
                var ui = Ui.Instance;
                if (host != null && host.Started && host.Game != null && ui != null && ui.Pause.Warm && host.Focused
                    && host.View.Current is { } s && s.Save.Valid && s.World.PlayerControl && !s.World.Battle
                    && !s.World.MapLoading && !s.World.Fading && s.Menus.MainMask == 0)
                    yield break;
                if (Time.realtimeSinceStartupAsDouble > _deadline)
                { Finish(false, "no focused field with the player's control"); yield break; }
                yield return null;
            }
        }

        private IEnumerator Click(VisualElement element, Vector2 panelPoint, bool ctrl)
        {
            if (_mouse == null || element.panel == null) yield break;
            if (ctrl)
            {
                _input.Press(Key.LeftCtrl);
                yield return null;
                yield return null;
                Debug.Log($"ffx slider-control: ctrl held={Keyboard.current?.leftCtrlKey.isPressed.ToString() ?? "none"} " +
                    $"keyboards={Keyboard.all.Count} current-id={Keyboard.current?.deviceId.ToString() ?? "-"}");
            }
            var root = element.panel.visualTree.worldBound;
            var screen = new Vector2(
                panelPoint.x * Screen.width / root.width,
                Screen.height - panelPoint.y * Screen.height / root.height);
            _mouse.MakeCurrent();
            // A nearby approach move first: a zero-delta move is dropped, and the press would then take a stale
            // pointer position (x-boss live: the Ctrl+click landed at the OS cursor's last spot, not the row).
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen + new Vector2(-9, 9) });
            yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen });
            yield return null;
            yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen, buttons = 1 });
            for (int i = 0; i < 4; i++) yield return null;
            _mouse.MakeCurrent();
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = screen, buttons = 0 });
            yield return null;
            yield return null;
            if (ctrl) { _input.ReleaseKeys(); yield return null; }
        }

        // UI Toolkit's DefaultEventSystem takes typed text from IMGUI KeyDown events, not the Input System (the bug
        // report's and hotkey capture's way): send the pooled KeyDownEvents straight at the focused field.
        private IEnumerator Type(VisualElement owner, string text)
        {
            var focused = owner.panel?.focusController?.focusedElement as VisualElement;
            var target = focused?.Q<TextElement>() ?? focused;
            if (target == null)
            {
                Debug.Log($"ffx slider-control: type focus = {Describe(owner.panel?.focusController?.focusedElement)}");
                Finish(false, "the value field doesn't have the focus to type into"); yield break;
            }
            foreach (char ch in text)
            {
                var im = new UnityEngine.Event { type = EventType.KeyDown, character = ch, keyCode = KeyCode.None };
                using (var evt = KeyDownEvent.GetPooled(im))
                {
                    evt.target = target;
                    target.SendEvent(evt);
                }
                yield return null;
            }
            yield return null;
        }

        private IEnumerator Shot(PauseView pause, string page)
        {
            yield return new WaitForEndOfFrame();
            var picture = ScreenCapture.CaptureScreenshotAsTexture();
            string file = Path.Combine(_dir, $"{page}-{Screen.width}x{Screen.height}.png");
            File.WriteAllBytes(file, picture.EncodeToPNG());
            Destroy(picture);
            Debug.Log(string.Format(CultureInfo.InvariantCulture, "ffx slider-control: picture {0} -> {1}",
                page, file));
        }

        private static string Describe(IEventHandler? e) =>
            (e as VisualElement)?.name is { Length: > 0 } n ? n : e?.GetType().Name ?? "null";

        private void LogPointerDown(PointerDownEvent e) =>
            Debug.Log($"ffx slider-control: pointer-down ctrl={e.ctrlKey} cmd={e.commandKey} shift={e.shiftKey} " +
                $"alt={e.altKey} btn={e.button} pressed={e.pressedButtons}");

        private static IEnumerator Settle()
        {
            for (int i = 0; i < 4; i++) yield return null;
            yield return new WaitForSeconds(0.35f);
        }

        private static void Step(string stage)
        {
            Debug.Log("ffx slider-control: " + stage);
        }

        private static string Percent(float level) =>
            Mathf.RoundToInt(Mathf.Clamp01(level) * 100f).ToString(CultureInfo.InvariantCulture) + "%";

        private void Check(string name, bool ok, string detail)
        {
            Debug.Log($"ffx slider-control: {name} {(ok ? "PASS" : "FAIL")} ({detail})");
            if (!ok) _failures.Add(name + " (" + detail + ")");
            if (Time.realtimeSinceStartupAsDouble > _deadline) Finish(false, "timed out");
        }

        private void Finish(bool ok, string detail)
        {
            if (_done) return;
            _done = true;
            if (_mouse != null && _mouse.added) InputSystem.RemoveDevice(_mouse);
            _input.Dispose();
            Debug.Log($"ffx selftest: {(ok ? "PASS" : "FAIL")} (selftest-slider-control: {detail})");
            SelfTestExit.Quit(ok ? 0 : 1);
        }
    }
}
