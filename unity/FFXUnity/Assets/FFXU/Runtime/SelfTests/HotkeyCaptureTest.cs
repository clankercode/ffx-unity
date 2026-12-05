// FFXU (lane B74, hotkey-capture): live self-test verifying FFXU hotkeys stay quiet under capture and text focus.
#nullable enable
using System;
using System.Collections;
using FFXU.Runtime.DebugTools;
using FFXU.Runtime.Looks;
using FFXU.Runtime.Media;
using FFXU.Runtime.RoomMap;
using FFXU.Runtime.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace FFXU.Runtime
{
    /// <summary>
    /// <c>--selftest-hotkey-capture --devsave=7 --assume-focus --mute</c>. Drives all input through virtual
    /// InputSystem devices (never calling views directly): opens the debug launcher with <c>~</c>, picks Room graph,
    /// focuses its search box with <c>/</c>, types <c>m-</c> and presses R3 (plus F8/F9) while search has focus,
    /// verifies the room map stays shut, FPS display / frame times / sound replacements don't flip, and the search
    /// box holds <c>m-</c>. Then closes the graph while holding <c>m</c> to verify held-key release blocking, releases
    /// <c>m</c>, and presses <c>m</c> freshly to confirm the room map opens again.
    /// </summary>
    [DefaultExecutionOrder(1115)]
    internal sealed class HotkeyCaptureTest : MonoBehaviour
    {
        private const double StepLimit = 5.0;
        private const double LoadLimit = 25.0;

        private Keyboard? _keys;
        private Gamepad? _pad;
        private bool _finished;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            if (GameSettings.Flag("selftest-hotkey-capture"))
                new GameObject("Hotkey capture self-test").AddComponent<HotkeyCaptureTest>();
        }

        private void Start() => StartCoroutine(Run());

        private void OnDestroy() => RemoveDevices();

        private static void Say(string what) => Debug.Log($"ffx selftest hotkey-capture: {what}");

        private void EnsureKeyboard()
        {
            if (_keys != null) return;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _keys = InputSystem.AddDevice<Keyboard>();
        }

        private void Press(params Key[] keys)
        {
            EnsureKeyboard();
            _keys!.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(keys));
        }

        private IEnumerator Tap(Key key)
        {
            Press(key);
            for (int i = 0; i < 3; i++) yield return null;
            Press();
            for (int i = 0; i < 3; i++) yield return null;
        }

        private IEnumerator TypeKey(Key key, KeyCode keyCode, char ch)
        {
            EnsureKeyboard();
            _keys!.MakeCurrent();
            InputSystem.QueueStateEvent(_keys, new KeyboardState(key));
            InputSystem.QueueTextEvent(_keys, ch);
            // Without an EventSystem/InputSystemUIInputModule in the scene, UI Toolkit's DefaultEventSystem receives
            // text from OS IMGUI KeyDown events rather than virtual InputSystem devices; send the KeyDownEvent (with
            // its backing Event so TextEditingUtilities handles the character) to whatever element holds keyboard focus.
            var focused = Ui.Instance?.GetComponent<UIDocument>()?.rootVisualElement?.panel?.focusController?.focusedElement as VisualElement;
            if (focused != null)
            {
                var target = focused.Q<TextElement>() ?? focused;
                var im = new UnityEngine.Event { type = EventType.KeyDown, character = ch, keyCode = keyCode };
                using (var evt = KeyDownEvent.GetPooled(im))
                {
                    evt.target = target;
                    target.SendEvent(evt);
                }
            }
            for (int i = 0; i < 3; i++) yield return null;
            InputSystem.QueueStateEvent(_keys, new KeyboardState());
            for (int i = 0; i < 3; i++) yield return null;
        }

        private void SendPad(GamepadState state)
        {
            if (_pad == null)
            {
                InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
                _pad = InputSystem.AddDevice<Gamepad>();
            }
            _pad.MakeCurrent();
            InputSystem.QueueStateEvent(_pad, state);
        }

        private IEnumerator TapPad(GamepadButton button)
        {
            SendPad(new GamepadState().WithButton(button));
            for (int i = 0; i < 3; i++) yield return null;
            SendPad(new GamepadState());
            for (int i = 0; i < 3; i++) yield return null;
        }

        private void RemoveDevices()
        {
            if (_keys != null)
            {
                InputSystem.QueueStateEvent(_keys, new KeyboardState());
                InputSystem.RemoveDevice(_keys);
                _keys = null;
            }
            if (_pad != null)
            {
                InputSystem.QueueStateEvent(_pad, new GamepadState());
                InputSystem.RemoveDevice(_pad);
                _pad = null;
            }
        }

        private static bool Ready() =>
            GameHost.Instance is { Started: true } host && !host.StartupPackPending && host.View.Current is { } s
            && s.World.PlayerControl && !s.World.Battle && !s.World.MapChange && Ui.Instance is { Pause: { Warm: true } };

        private IEnumerator Run()
        {
            double deadline = Time.realtimeSinceStartupAsDouble + GameSettings.Int("selftest-timeout", 150);
            double readySince = -1;
            while (true)
            {
                double now = Time.realtimeSinceStartupAsDouble;
                if (now > deadline) { Finish(false, "the field with player control never came"); yield break; }
                if (GameHost.Instance is { Error: { Length: > 0 } error }) { Finish(false, $"the game failed: {error}"); yield break; }
                if (Ready()) { if (readySince < 0) readySince = now; } else readySince = -1;
                if (readySince >= 0 && now - readySince > 1.5) break;
                yield return null;
            }

            var host = GameHost.Instance!;
            if (GameSettings.Flag("hotkey-walk-through"))
            {
                // Review check: a direction held through a capture and its release (what the loading screen does on a
                // slow room change) keeps walking after the release; the captor here stands in for the loading screen.
                static Vector3? Leader()
                {
                    foreach (var f in GameHost.Instance!.View.Actors())
                        if (f.Actor.Player && f.Shown) return f.Root.Origin;
                    return null;
                }
                var captor = new object();
                Press(Key.UpArrow);
                for (int i = 0; i < 20; i++) yield return null;
                host.Capture(captor, true);
                for (int i = 0; i < 30; i++) yield return null;
                var from = Leader();
                host.Capture(captor, false);
                double end = Time.realtimeSinceStartupAsDouble + 1;
                float farthest = 0;
                while (Time.realtimeSinceStartupAsDouble < end)
                {
                    if (from is { } a && Leader() is { } b) farthest = Mathf.Max(farthest, Vector3.Distance(a, b));
                    yield return null;
                }
                Press();
                Say($"walk-through: the leader walked {farthest:F1} units in the second after the captor let go, Up held throughout");
                if (from == null) Finish(false, "walk-through: no leader shown");
                else if (farthest < 2f) Finish(false, $"walk-through: Up held through a capture release walked only {farthest:F1} units");
                else Finish(true, $"walk-through: Up held through a capture release kept walking ({farthest:F1} units in 1 s)");
                yield break;
            }
            if (FindAnyObjectByType<FpsOverlay>() is not { } overlay) { Finish(false, "FpsOverlay not installed"); yield break; }
            FpsHud.InstallForTest(overlay);
            if (MapView.Instance is not { } roomMap) { Finish(false, "MapView not installed"); yield break; }
            if (DebugLauncher.Instance is not { } launcher) { Finish(false, "DebugLauncher not installed"); yield break; }
            if (RoomGraphView.Instance is not { } graph) { Finish(false, "RoomGraphView not installed"); yield break; }
            for (int i = 0; i < 5; i++) yield return null;

            // 1. Open debug launcher with ~ and walk to Room graph via keyboard.
            Say("in field; opening debug launcher via ~");
            yield return Tap(Key.Backquote);
            double began = Time.realtimeSinceStartupAsDouble;
            while (!launcher.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "~ did not open debug launcher"); yield break; }
                yield return null;
            }

            int entries = LauncherEntries.Entries.Count;
            int steps = 0;
            while (steps <= entries && (uint)launcher.Cursor < (uint)entries && LauncherEntries.Entries[launcher.Cursor].Id != "room-graph")
            {
                yield return Tap(Key.DownArrow);
                steps++;
            }
            if ((uint)launcher.Cursor >= (uint)entries || LauncherEntries.Entries[launcher.Cursor].Id != "room-graph")
            { Finish(false, "could not navigate debug launcher to 'room-graph'"); yield break; }
            yield return Tap(Key.Enter);

            began = Time.realtimeSinceStartupAsDouble;
            while (!graph.IsOpen)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Enter did not open Room graph"); yield break; }
                yield return null;
            }
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsLoading || graph.Model == null || graph.Layout == null)
            {
                if (!string.IsNullOrEmpty(graph.LoadError)) { Finish(false, $"room graph load error: {graph.LoadError}"); yield break; }
                if (Time.realtimeSinceStartupAsDouble - began > LoadLimit) { Finish(false, "room graph load timed out"); yield break; }
                yield return null;
            }
            if (!host.Captured || host.HotkeysFree)
            { Finish(false, $"expected captured/blocked hotkeys while room graph open (captured={host.Captured}, free={host.HotkeysFree})"); yield break; }
            Say("ok   room graph open and capturing input");

            // 2. Focus search via /, then type "m-" and press R3, F8, F9 through InputSystem devices.
            yield return Tap(Key.Slash);
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.InputState != RoomGraphInputState.Search)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "/ did not focus room graph search"); yield break; }
                yield return null;
            }
            if (!FfxuKeys.TextFieldFocused())
            { Finish(false, "FfxuKeys.TextFieldFocused() was false while search TextField had focus"); yield break; }

            // Review probe: the gate's cost with a text field focused in a watched panel (the walk it does every frame),
            // and the real InputSystem path alone (state + text events, no UI Toolkit event sent by hand).
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long allocBefore = GC.GetAllocatedBytesForCurrentThread();
                int free = 0;
                for (int i = 0; i < 10000; i++)
                {
                    if (FfxuKeys.HotkeysFree(host)) free++;
                    if (FfxuKeys.PressedFree(host, FfxuAction.RoomMap)) free++;
                }
                sw.Stop();
                long alloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
                Say($"cost: 10000 x (HotkeysFree + PressedFree) with search focused = {sw.Elapsed.TotalMilliseconds:F3} ms " +
                    $"({sw.Elapsed.TotalMilliseconds * 1000 / 20000:F3} us per call), {alloc} bytes allocated, free={free}");
            }
            if (GameSettings.Flag("hotkey-real-text"))
            {
                EnsureKeyboard();
                _keys!.MakeCurrent();
                foreach (var (key, ch) in new[] { (Key.M, 'm'), (Key.Minus, '-') })
                {
                    InputSystem.QueueStateEvent(_keys, new KeyboardState(key));
                    InputSystem.QueueTextEvent(_keys, ch);
                    for (int i = 0; i < 3; i++) yield return null;
                    InputSystem.QueueStateEvent(_keys, new KeyboardState());
                    for (int i = 0; i < 3; i++) yield return null;
                }
                for (int i = 0; i < 4; i++) yield return null;
                Say($"real path: search holds '{graph.SearchField?.value}' after InputSystem state+text events only; " +
                    $"room map open={roomMap.State.HoldsGame || MapView.Active}, FPS wish={FpsHud.Requested}, " +
                    $"input={UnityEngine.InputSystem.InputSystem.settings.updateMode}");
                graph.SearchField?.SetValueWithoutNotify("");
            }

            bool fpsBefore = FpsHud.Requested;
            bool frameTimesBefore = overlay.IsShowing;
            bool audioBefore = AudioReplacements.Enabled;
            bool lookBefore = LiveLook.Classic;
            if (roomMap.State.HoldsGame || MapView.Active)
            { Finish(false, "room map was unexpectedly open before typing"); yield break; }

            yield return TypeKey(Key.M, KeyCode.M, 'm');
            yield return TypeKey(Key.Minus, KeyCode.Minus, '-');
            yield return TapPad(GamepadButton.RightStick);
            yield return Tap(Key.F7);
            yield return Tap(Key.F8);
            yield return Tap(Key.F9);
            for (int i = 0; i < 4; i++) yield return null;

            string typed = graph.SearchField?.value ?? "";
            if (typed != "m-")
            { Finish(false, $"expected search box to hold 'm-', got '{typed}'"); yield break; }
            if (roomMap.State.HoldsGame || MapView.Active)
            { Finish(false, "m or R3 opened the room map while room graph search held input"); yield break; }
            if (FpsHud.Requested != fpsBefore)
            { Finish(false, $"'-' flipped FPS display wish ({fpsBefore} -> {FpsHud.Requested}) while room graph search held input"); yield break; }
            if (LiveLook.Classic != lookBefore)
            { Finish(false, $"F7 flipped Classic/Remastered look ({lookBefore} -> {LiveLook.Classic}) while room graph search held input"); yield break; }
            if (overlay.IsShowing != frameTimesBefore)
            { Finish(false, "F9 toggled frame times while room graph held input"); yield break; }
            if (AudioReplacements.Enabled != audioBefore)
            { Finish(false, "F8 toggled sound replacements while room graph held input"); yield break; }
            Say($"ok   search holds '{typed}'; room map shut, FPS wish={FpsHud.Requested}, F7/F8/F9 stayed quiet");

            // 3. First Esc exits search; second Esc closes graph while holding M (verifies held-key release block).
            yield return Tap(Key.Escape);
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.InputState == RoomGraphInputState.Search)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "first Esc did not leave search"); yield break; }
                yield return null;
            }

            // Hold M while pressing and releasing Escape to close the graph.
            Press(Key.M, Key.Escape);
            for (int i = 0; i < 3; i++) yield return null;
            Press(Key.M);
            began = Time.realtimeSinceStartupAsDouble;
            while (graph.IsOpen || RoomGraphView.Open || host.Captured)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "second Esc did not close room graph / release capture"); yield break; }
                yield return null;
            }
            // Keep M held for several frames after release: room map must NOT open from the held key.
            for (int i = 0; i < 8; i++) yield return null;
            if (roomMap.State.HoldsGame || MapView.Active)
            { Finish(false, "M held across capture release opened the room map"); yield break; }
            Press();
            for (int i = 0; i < 6; i++) yield return null;
            Say("ok   graph closed; M held across capture release stayed quiet");

            // 4. Fresh M press now opens the room map again.
            yield return Tap(Key.M);
            began = Time.realtimeSinceStartupAsDouble;
            while (!roomMap.State.HoldsGame)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "fresh M after closing graph did not open room map"); yield break; }
                yield return null;
            }
            Say("ok   fresh M opened room map");

            // Cleanly close room map before checking Settings > Controls key binding.
            yield return Tap(Key.Escape);
            began = Time.realtimeSinceStartupAsDouble;
            while (roomMap.State.HoldsGame || host.Captured)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Esc did not close room map"); yield break; }
                yield return null;
            }

            // 5. Open Settings with F10, walk to Controls and start a key bind via keyboard: F7 must stay quiet.
            var ui = Ui.Instance!;
            yield return Tap(Key.F10);
            began = Time.realtimeSinceStartupAsDouble;
            while (ui.Pause.Screen != "Options")
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, $"F10 did not open Settings (screen '{ui.Pause.Screen}')"); yield break; }
                yield return null;
            }
            for (int step = 0; step < 10 && ui.Pause.Options.Category != OptionsPanel.ControlsPage; step++)
                yield return Tap(Key.DownArrow);
            if (ui.Pause.Options.Category != OptionsPanel.ControlsPage)
            { Finish(false, $"could not navigate Settings to Controls (category={ui.Pause.Options.Category})"); yield break; }
            yield return Tap(Key.RightArrow); // into the Controls rows
            yield return Tap(Key.DownArrow);  // first Gameplay action row (Up)
            yield return Tap(Key.Enter);      // start waiting for a key bind
            began = Time.realtimeSinceStartupAsDouble;
            while (!ui.Pause.Options.Editing)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Enter on Controls row did not start key-bind capture"); yield break; }
                yield return null;
            }

            bool lookBeforeBind = LiveLook.Classic;
            yield return Tap(Key.F7);
            for (int i = 0; i < 4; i++) yield return null;
            if (LiveLook.Classic != lookBeforeBind)
            { Finish(false, $"F7 flipped look ({lookBeforeBind} -> {LiveLook.Classic}) while Settings > Controls was waiting for a key bind"); yield break; }
            Say("ok   F7 stayed quiet while Settings > Controls waited for a key bind");

            // Cancel bind and close Settings via Escape.
            for (int step = 0; step < 6 && ui.Pause.Blocking; step++)
                yield return Tap(Key.Escape);
            began = Time.realtimeSinceStartupAsDouble;
            while (ui.Pause.Blocking)
            {
                if (Time.realtimeSinceStartupAsDouble - began > StepLimit) { Finish(false, "Esc did not close Settings"); yield break; }
                yield return null;
            }

            if (!LiveLook.Pinned)
            {
                bool lookBeforeLive = LiveLook.Classic;
                yield return Tap(Key.F7);
                for (int i = 0; i < 3; i++) yield return null;
                if (LiveLook.Classic == lookBeforeLive)
                { Finish(false, "F7 did not switch look after closing Settings"); yield break; }
                yield return Tap(Key.F7);
                for (int i = 0; i < 3; i++) yield return null;
                if (LiveLook.Classic != lookBeforeLive)
                { Finish(false, "second F7 did not switch look back"); yield break; }
                Say("ok   F7 switched look and switched back once Settings closed");
            }

            Finish(true, "room graph search kept 'm-' with room map/FPS/F7/F8/F9 quiet, held M blocked at release, fresh M opened room map, F7 quiet during Controls key bind");
        }

        private void Finish(bool pass, string why)
        {
            if (_finished) return;
            _finished = true;
            RemoveDevices();
            string line = $"ffx selftest: {(pass ? "PASS" : "FAIL")} (selftest-hotkey-capture: {why})";
            if (pass) Debug.Log(line); else Debug.LogError(line);
            StartCoroutine(Exit(pass));
        }

        private static IEnumerator Exit(bool pass)
        {
            yield return new WaitForSecondsRealtime(1f);
            Application.Quit(pass ? 0 : 1);
        }
    }
}
