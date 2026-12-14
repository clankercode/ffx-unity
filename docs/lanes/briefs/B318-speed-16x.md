# B318 speed-16x: ×3, ×12 and ×16 game speeds, and speed buttons in Settings

Owner request (2026-12-14): "add 3x game speed between 2x and 4x. In the settings, we should have buttons for 1/4x,
1/2x, 1x, 1.5x, 2x, 3x, 4x, 8x, 12x, 16x. Easier with buttons."

## Where things are

- The list: `UserSettings.Speeds` and `UserSettings.SpeedNotices` (`Runtime/UserSettings.cs` ~line 48), now
  `{ 0.25, 0.5, 1, 1.5, 2, 4, 8 }`. `SpeedIndex`/`StepSpeed` snap and step through it; the hotkeys (`[`/`]`,
  `Runtime/UI/PauseView.cs`), the F-menu row (`Runtime/Operations/BuiltInRows.cs`), Lua (`Runtime/Modding/ModRuntime.cs`
  ~1295) and `UiSelfTest` all read it. `PcSettingsTests` pins the list.
- The Settings row: `Runtime/UI/OptionsPanel.cs` ~line 340, `Choice(3, "Game speed", ...)`, a left/right cycle.
- **The native clock stops at ×8.** `ffx_host::clock::SPEEDS = 0.25..=8.0` (upstream ffx-rust, used by
  `native/ffx-unity-core/src/game.rs` `set_speed`), and the audio stretch has its own `RATES = 0.25..=8.0`
  (`native/ffx-unity-core/src/stretch.rs`). ×12 and ×16 need both raised to 16.
- `CutsceneSkip.SkipSpeed` is `Speeds[Speeds.Length - 1]` (`Runtime/UI/CutsceneSkip.cs` ~46): adding ×16 would make
  the skip run at ×16. Keep the skip speed at ×8 (a named constant), unless ×16 is shown to work in cutscenes.

## Do

1. **The list** becomes `{ 0.25, 0.5, 1, 1.5, 2, 3, 4, 8, 12, 16 }`, with notices "Game speed ×0.25" … "×16". The
   hotkeys and every reader step through the new list (no second copy anywhere: grep for `0.25, 0.5` and `8` limits
   in C# and fix each). A saved speed still loads to the nearest entry.
2. **Raise the native limit to ×16.** `ffx-host`'s `SPEEDS` is upstream code: change it as a new carried patch in
   `docs/upstream/` (a `.patch` file, a short `.md` saying why, and a line at the end of
   `docs/upstream/carried-patches.txt`; read `docs/upstream/README.md` and `tools/ffx-rust-source.sh` for how the
   patched copy is built, and RULES on the patched copy). Raise `stretch.rs` `RATES` to 16 too. Check the other
   places that assume ×8 at most (frame limiter sleep, movie speed cap, `media.rs` `effective_speed`, the B27
   update cursor's cut limits, the ×4 battle-update caps) and say in the report what each does at ×12/×16.
3. **Buttons in Settings.** Replace the cycle row with a row of buttons, one per speed (labels `¼×`, `½×`, `1×`,
   `1.5×`, `2×`, `3×`, `4×`, `8×`, `12×`, `16×`), the current one highlighted, clickable with the mouse, and
   reachable with keys/pad (left/right moves the highlight, confirm picks; or left/right picks at once, whichever
   matches the other Settings rows best). Follow the look of the other Settings rows; make sure it fits at 16:9 and
   4:3 and at UI scale 75%-125% without clipping. A reusable button-row control if none exists, so other rows can use
   it later.

## Tests

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity` (a native test that `set_speed(16.0)` returns 16 and `set_speed(20.0)` returns 16).
- `tools/unity.sh check`; `tools/unity.sh test EditMode "PcSettings|Options|Speed|CutsceneSkip|Modding"`: update
  `PcSettingsTests` to the new list; a test that the skip speed stays ×8; a test of the button row's pick logic.
- Each new test fails without its change.

## Checks (live, x-left)

From your own build (`tools/unity.sh build`, then `tools/xleft.sh sync`, after `native.sh install-unity`):
- the `UiSelfTest` speed step and any self-test touching the Game page PASS;
- one run at ×3 and one at ×16 on a developer save in the field: the log's game update rate is ×3 / ×16 of ×1's (or
  say what limits ×16 and where), and no audio errors;
- a picture of the Settings Game page with the buttons, at 16:9 and 4:3 (you may not read images: describe what the
  self-test's layout checks proved instead, and leave the pictures for the reviewer).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-16x tools/xleft.sh sweep 7 15 27` stays exact (×1 must not change).

## Report

`.scratch/speed-16x/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the list change and every reader, the
native patch and what each ×8 assumption does at ×16, the button row, tests, the live update rates, sweep, follow-ups
and an owner-check line ("try in build NNN: …"). Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/speed-16x`. Never edit the main tree, never push, never run
  `tools/wt.sh land`. `upstream/` and ffx-rust are read-only: upstream changes are carried `.patch` files only.
- **Players:** only through `tools/xleft.sh`, with `--host x-left` and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/speed-16x`. Developer saves only; never `.scratch/owner-*` saves or
  `~/.config/unity3d/`. Never touch windows on this machine's desktop. Clean both boxes after
  (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. The game folder and Steam are read-only. No GPL/LGPL.
- Processes: never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs run in the background;
  wait on their exact PID. Never end your turn to wait. A progress build may hold the build lock: queue behind it.
  Batch tool calls; never poll in short loops (the model provider rate-limits).
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
