# Lane B74 `hotkey-capture`: FFXU's hotkeys stay quiet while another view holds the input

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane, small.

## Why

The B72 graph-keys review (landed bdbfee3) found two bugs with one root cause: the room graph held the input, yet
the pad's R3 still opened the room map under it, and `-` (zoom out) still flipped the FPS display (a saved setting).
The graph moved its own keys away, but the readers are still blind. Any FFXU view that holds the input, and any text
field, can flip them: typing `m` or `-` in the Atel view's search, the room graph's search, the F12 panel's battle
field, or name entry.

`GameHost.Captured` (true while a view holds the player's input through `GameHost.Capture`) is the signal. Some
readers already respect it (`Ui.cs` quick save, `PauseView.SpeedHotkeys`, `BattleCameraBar.Place`); others don't.

## What to do

1. **Audit every hotkey reader.** Every `FfxuKeys.Pressed`/`Held` call outside self-tests, plus the pad buttons read
   next to them (R3 for the room map, L3 for the battle camera). Today's list (check it, it may have moved):
   `Map/MapView.cs` (RoomMap, R3), `Debug/FpsHud.cs` (FpsHud), `FpsOverlay.cs` (FrameTimes F9),
   `Media/AudioReplacementView.cs` (SoundReplacements F8), `Media/MovieView.cs` (SkipMovie), `Debug/StateOverlay.cs`
   (F12), `UI/PauseView.cs` (Settings F10, speed), `Cameras/CameraModes.cs` (CameraLock, walk keys),
   `UI/Cloister/CloisterView.cs`, `Operations/OperationsMenu.cs`, `Debug/Launcher/DebugLauncher.cs`,
   `Debug/AtelView/AtelView.cs`, `Debug/RoomGraph/RoomGraphView.cs`. Write a short table in the report: reader, key,
   respects capture before / after.
2. **One rule, in one place.** Add a helper (for example `FfxuKeys.PressedFree(host, action)` or a
   `GameHost.HotkeysFree` property) that is false while `host.Captured` is true, while a UI Toolkit text field has
   focus anywhere (a `TextField` keyboard focus check), or while the window isn't focused. Use it in every reader that
   isn't the capturing view itself.
   - **Exceptions, on purpose:** the keys that open or close the capturing views must still work for those views (`~`
     opens and closes the launcher and its views; Esc backs out of everything; F12 toggles its own panel). A view
     that holds the input still reads its own keys. Say in the report which keys stay live under capture and why.
   - The game's name entry is captured already; make sure a typed letter never reaches a hotkey there either.
3. **Held keys at release.** When a view lets go, a key still held must not fire its hotkey on the next frame
   (`GameInput.BlockHeld` is the existing pattern; reuse it).
4. **Tests.** EditMode tests for the helper (captured, text focus, unfocused). A live self-test on x-boss hidden
   (for example `--selftest-hotkey-capture --devsave=7`): open the room graph, focus its search, type `m-` and press
   R3 through InputSystem devices; the room map stays shut, the FPS display wish doesn't change, the search box holds
   `m-`. Then close the graph and check `m` opens the room map again.

## Checks

- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- The new self-test, plus `--graph-keys` and `--graph-pad` (B72's), and `--selftest-controls --devsave=7`, all PASS.
- The sweep `tools/xleft.sh sweep 7 15 27` exact.
- No per-frame cost worth naming: the helper reads a bool and a focus field. Allocation 0.

## Files you own

The helper (in `FfxuKeys.cs` or `GameHost.cs`) and the one-line guard in each reader above. No behaviour change in a
view's own keys while it holds the input. Small changes only; keep each file's style.

Other lanes now: B11 viewport (`Ui.cs` root, `StateView3D` projection), B73 atel-breaks (`Debug/AtelView/`), B70
click-to-move under review (`GameInput.cs`). Merge `ffxu-dev` before you start and before you say ready.

## When done

Write `.scratch/hotkey-capture/REPORT.md` in the worktree: the reader table, the exceptions and why, the checks with
their numbers. Commit on `lane/hotkey-capture` (REPORT.md with `git add -f`; `.scratch` is ignored).
