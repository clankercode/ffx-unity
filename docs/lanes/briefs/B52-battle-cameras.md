# Lane B52 `battle-cameras`: pick the battle's idle camera from a slim toolbar

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05 late (`docs/lanes/BACKLOG.md`, "Battle camera picker"): with a setting on, list the game's
ambient battle cameras (the ones it cycles through while no one is acting) and let the player pick one or step
through them. Keep the UI out of the way: a small indicator near the top middle of the window; hovering or clicking
it drops down a slim toolbar with previous, next, the camera's name or number, and "auto" to hand back to the game.
While a fiend or character acts, the game's own action cameras still play, and the pick returns after.

The owner also asked that every 3D movement be smooth, never stepping at the game's 30 Hz: a camera change must ease
or cut as the game's own changes do, never jitter.

## Test saves

Developer saves only: `--devsave=7 --battle=F,0,0` reaches Besaid's battles (3 `cdsp00_00`, 4 and 6 `cdsp07_00` /
`bsil07_00`, 7 Kimahri `bsil04_00`, 8 Garuda's map `bsil05_00`, 9 Sin's fin `slik02_00`; see the target-axes section of
`docs/dev-tools.md`). No owner save is needed or handed over: don't read any.

## What FFXU does now (read it first)

- **The battle camera** is the game's: FFXU draws through the game's camera matrices (`g_Camera`, `MsGetCameraMatrix`)
  captured each frame. ffx-rust (read-only, `upstream/ffx-rust/`) documents it: `crates/ffx-battle/src/camera.rs`
  (`g_Cameras`, 0xda0 bytes each; four request slots at `+0xc68`; `MsCameraGetNum` picks the live slot with the
  highest level; `MsAtelRequestCamera` asks for a camera number), `camera_native.rs`, and `docs/formats/battle.md`
  ("Battle messages and the script cameras' reset", `MsAtelResetMoveCameraID`, `MsCameraResetMove`,
  `MsCameraMoveCalc`).
- **Find the idle cycle:** where the game chooses the camera it shows while waiting for a command or between turns,
  how many there are per battle (per formation, per map?), how it moves from one to the next, and what it calls them
  (a number, a request ID). Name the function and its addresses. Say whether a pick can be made by a write the game
  already reads (a request slot with a level, a camera number), or needs a native seam in `native/ffx-unity-core/`
  (a carried patch under `docs/upstream/` only if there is no other way; the owner decides upstream changes).
- **Battle UI:** FFXU's own (`Runtime/UI/Battle*`, `Runtime/UI/Battle/`). The top middle of the window is free in
  battle today; check it against the turn-order bar, the help line and the target window at 4:3 and 16:9.
- **Settings:** `UserSettings.cs`, `UI/OptionsPanel.cs` (Settings › Battle has rows already).

## What to do

One commit for each step. If the next step turns out large, stop after the current one, commit, and say so in the
report.

1. **Investigate and write the plan.** A short tracked note, `Runtime/UI/Battle/BattleCameras.md` (no local paths):
   the idle cycle as the game runs it, the cameras a battle has, how FFXU will read the list and the current one, how
   a pick is applied and held, and how "auto" hands back. Send the lead a short progress note after this step.
2. **Read the list and the current camera** (native read, a C-ABI call, C# interop) with native tests. Log it per
   battle with `--battle-camera-trace`.
3. **Pick and hold.** Apply a pick so the game shows that camera while idle; action cameras (attacks, magic, summons,
   overdrives, the script's own cameras) still play, and the pick comes back after. "Auto" returns the game's cycle
   exactly. A battle's end, a party swap and a new battle reset to auto. Changing the pick eases or cuts the way the
   game's own idle changes do.
4. **The toolbar.** Settings › Battle "Battle camera controls" (Off by default). When on: a small indicator at the
   top middle; hover or click opens a slim toolbar (previous, next, the camera's number of the total, auto). Mouse
   and pad (a key or button to step, bound in `GameInput` with a default, shown on the Controls page if a list of
   FFXU keys exists there by then). Both looks. It hides during the game's message windows and cutscenes, and never
   takes the game's battle input (the command window keeps its keys).
5. **Check it live** on x-left (windowed): pictures of each camera of two battles (Besaid 6 and Garuda 8), the
   toolbar at 4:3 and 16:9, and a 60 fps muted clip stepping through cameras and an attack playing in between. A
   self-check flag `--selftest-battle-cameras` that steps through every camera of a battle, checks the game's
   current camera follows, lets one attack play, checks the pick returns, then sets auto and checks the cycle runs.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1 with the setting Off (the default).
- With the setting Off nothing changes: no write to the game, no toolbar.
- Battle self-checks still pass: `--selftest-battle-ui --battle-ui-aim-axes` (target-axes) and the Overdrive check
  (`docs/dev-tools.md`).
- Gates: `tools/native.sh test` and `clippy` if native changed, with the export count; `tools/unity.sh check` and
  `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

- new `Runtime/UI/Battle/BattleCameras*` (model, view, self-test, the plan note);
- a native module for the read (and the seam, if one is needed) in `native/ffx-unity-core/`, its ABI and header;
- one Settings › Battle row, your flags and your tests.

Other lanes now:
- **sensor (B48, under review):** `BattleMenuView.cs`, `Runtime/UI/Battle/Sensor*`, `ffxu-battle.uss`. Add to the USS
  in your own block; touch `BattleMenuView.cs` only for a small hook, if at all.
- **results-glass (B50, under review):** the battle end and `PcMenuBackdrop`.
- **third-person-view (B41, under review):** `Runtime/Cameras/` (the field's own cameras, not the battle's).
- **underwater (R8):** the underwater battle's look.
- **tutorial-text (B47, under review):** message windows.

Merge `ffxu-dev` before you start, and again before you say ready. Unity re-saves settings assets during checks;
restore them before committing (RULES).

## When done

Commit on `lane/battle-cameras`, then message the lead "ready battle-cameras <sha>" with: the plan's choices, the
pictures and clip (paths), the checks with their numbers, and what is left. A review follows every lane (RULES); the
lead starts it.
