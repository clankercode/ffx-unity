# Lane B54 `controls-extra`: FFXU's own keys on the Controls page, rebindable

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-04 (`docs/lanes/BACKLOG.md`, "Settings → Controls lists only the game's buttons"): "should list
our custom controls too. Perhaps we can have 2 columns: Gameplay and Extra". FFXU's own keys are listed nowhere: the
Esc menu, F6 quick save, F10 Settings, `[` `]` speed, `-` the FPS display, F9 frame times, M the room map, F12 the
developer overlay, Ctrl+Shift+Right skip, `\` `\` the operations menu, Home/End in movies, F8 audio replacements, and
since lane B41 (landed ca284c5) Tab (the cursor lock), E/Q/R in Third and First person and Q/E in the Free camera.

## What FFXU does now (read it first)

- **The Controls page:** `Runtime/UI/OptionsPanel.cs` `Binding(source, pad, title)` makes one row per game action;
  `CaptureBinding` takes the next key or pad button, `GameInput.Bind` stores it, with a conflict check. Rows are the
  game's actions only.
- **Bindings:** `Runtime/GameInput.cs` (about line 162): per physical control (a scan code, or a pad bit), the game
  action it sends; `UserSettings.Keys` / `PadButtons`; `BindingName` names a key per device.
- **FFXU's keys are read directly**, each where it's used, with `Keyboard.current.<key>.wasPressedThisFrame`:
  `UI/Ui.cs` (F6), `UI/PauseView.cs` (F10, `[` `]`), `Operations/OperationsMenu.cs` (`\`), `Media/MovieView.cs`
  (End, Home), `Media/AudioReplacementView.cs` (F8), `FpsOverlay.cs` (F9), `Debug/StateOverlay.cs` (F12),
  `Debug/FpsHud.cs` (`-`), `Cameras/CameraModes.cs` (Tab; Q/E in Free), `UI/Cloister/CloisterView.cs` (E/Q), the
  room map (M), the skip chord (`UI/CutsceneSkip.cs`), and GameInput's own E/Q/R/WASD mapping in own modes. Find
  every one (`grep -rn 'Key.wasPressedThisFrame\|Key.isPressed' Runtime`), self-tests aside.

## What to do

One commit for each step. If a step turns out large, stop after the one before, commit, and say so in the report.

1. **One table of FFXU's own actions** (`Runtime/Input/FfxuKeys.cs` or beside `GameInput`): each action's id, its
   label, its default key (and pad button where one exists today), and whether it may be rebound (the developer
   keys F9/F12 and the `\` `\` double tap may stay fixed: say which and why). Persist rebinds in `UserSettings`
   beside the game's, kept between runs. EditMode tests: defaults, a rebind round trip, a conflict.
2. **Read through the table.** Replace each direct key read with the table's lookup (`FfxuKeys.Pressed(action)` or
   the like), one small change per file. Behaviour with the defaults must not change: same keys, same edge
   (pressed/held), same "withheld from the game" rules (GameInput must keep not sending an FFXU key to the game, and
   must send a game key that a rebind freed). Chords (Ctrl+Shift+Right, the double tap) stay chords.
3. **The second column.** The Controls page shows two columns, "Gameplay" (the game's actions, as now) and "FFXU"
   (the table's), each row with its key and pad button. Rebind with the same capture row; the conflict check spans
   both columns (a key can't be both a game action and an FFXU action), and says which action holds it. A "Reset to
   defaults" for each column. Keyboard, pad and mouse; both looks; fits at 4:3 and 16:9.
4. **Check it.** EditMode tests for the lookups and the conflict rule. One live picture of the page on x-left, and a
   hidden run on x-boss that rebinds the FPS display to another key and toggles it (a small self-check flag, or an
   existing one with a `--bind=` override, documented in `docs/dev-tools.md`). The quick operations-camera check
   (`--selftest-ops-cameras=quick`) and the third-person self-check (`--selftest-ops-cameras`, see
   `docs/dev-tools.md`) still pass.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- Gates: `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

The new key table and its tests; the Controls page in `OptionsPanel.cs`; `GameInput.cs`'s binding store and
withheld-key rule; `UserSettings` fields for the new bindings; and the one-line key reads in the files listed above.

Other lanes now:
- **battle-cameras (B52):** may add a key to step the battle camera: it will add it to your table if yours lands
  first, or you add it if theirs lands first (merge ffxu-dev before you say ready).
- **name-limit (B53, agy):** `NameEntryView.cs`, `NameEntryRules.cs`: don't touch them.
- **The Kiro sphere-grid job:** `CutsceneSkip.cs` and `SphereGridView.cs`. The skip chord read in `CutsceneSkip.cs`
  is the one exception you may need: keep that change to the single key-read line and expect a small merge.
- **underwater (R8), sensor and tutorial-text (under review).**

Merge `ffxu-dev` before you start, and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/controls-extra`, then message the lead "ready controls-extra <sha>" with: the table (which actions,
which are fixed and why), the picture (path), the checks with their numbers, and anything left. A review follows every
lane (RULES); the lead starts it.
