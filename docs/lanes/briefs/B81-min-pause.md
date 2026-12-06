# Lane B81 `min-pause`: pause the game while minimized (an option), and an unfocused frame limit setting

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why (the owner, 2026-12-06)

Minimized, FFXU still uses about 0.88 of a core (lane B69, `docs/lanes/BACKLOG.md` "Far less CPU and GPU while
minimized"): `ffx-game` (the game's own update) 46%, the host's thread wake-ups 33% (lane B82 `host-wakes` takes
those), Unity 6.6%. Asked whether a "Pause while minimized" option should come, the owner said yes, with: "we don't
want to pause when it is visible and not minimized. only when minimized. and we want a configurable option for FPS
when unfocused (default 30)."

## What is there now

`Runtime/BackgroundPower.cs` (lanes B61 and B69):
- `WindowState { Focused, Unfocused, Hidden }`, from `BackgroundPolicy.Classify` (Unity's focus, the window system's
  word through `WindowWatch`, recent input).
- Settings › Display › "In the background": Full speed / Save power (`UserSettings.BackgroundFullSpeed`,
  `--background=full|save`).
- With Save power: Unfocused is capped at `BackgroundPolicy.UnfocusedCap = 30` (a constant). Hidden runs the player
  loop at 10 Hz, draws one picture a second, and tells the native core to skip its picture work (`SetHidden`). The game
  itself keeps running in real time, with its sound.

The pause FFXU already has:
- `GameHost.HoldPause(owner, on)` holds the game at its update boundary (`ffxu_set_paused`; the shared holds,
  `PauseHolds.cs`; F12 and the free camera use it). Its time is kept out of the frame pacing, so the game doesn't race
  to catch up afterwards.
- The Esc menu (`UI/PauseView.cs` `Open`/`Resume`) also pauses Unity's listener and holds the game's own mix in place
  with `FfxGame.SetAudioPaused` (process-wide; voices, music and a movie's stream resume from where they stopped).

## What to build

1. **"Pause while minimized"**, a new Settings › Display row beside "In the background" (`Off` by default; a
   command-line twin such as `--minimized=pause|run`, shown greyed as the other rows do when the command line pins
   it).
   - On: while `WindowState.Hidden`, the game is held at its update boundary through `HoldPause` with its own owner,
     and its sound is held in place. When the window comes back, both are let go at once.
   - **Only when minimized** (Hidden). Never when the window is visible but unfocused, behind another window, or on
     another virtual desktop the window system doesn't call hidden.
   - **It must not fight the Esc menu or F12.**
     - The sound hold is process-wide: if the Esc menu is open when the window is minimized, or opened after the
       restore, its hold and yours must not release each other. Count the holders, or give each its own flag in one
       place.
     - The game pause goes through `PauseHolds`, so it is already shared.
   - A movie, a battle, a cutscene, the title or the name entry: say what happens with each. The pause is at the
     update boundary, so anything the game drives pauses with it. A movie's picture and sound must resume in step.
   - Coming back: the first picture follows at the player's pace, as B61's restore check requires.
   - Never more than a frame of the game's time is lost or skipped. The autosave clock pauses with the game, which is
     the point.
   - Off (the default): today's behaviour, unchanged.
2. **"Frame limit when unfocused"**, a Display row (30 by default; choices such as 15, 30, 60, 90, the player's own
   limit, "Unlimited"; a `--unfocused-fps=` twin). It replaces the constant `UnfocusedCap`. It applies only with Save
   power and only to the Unfocused state; never above the player's own frame limit.
3. Settings text: one short line under each row saying what it does. Keep `UserSettings` loading old settings files
   (missing fields take the defaults above).

## Checks

- EditMode tests:
  - the plan per state, with the new setting and the pause option: paused only for Hidden + On, never Unfocused;
  - the unfocused cap from the setting, never above the player's limit;
  - the sound hold shared with the Esc menu's: menu open then minimize then restore leaves the menu's hold; minimize
    then Esc then restore and close releases both;
  - old settings files load.
- `--selftest-background` extended:
  - with `--minimized=pause`: while minimized, the game's update count stops (0 updates over the hidden phase, allowing
    one in flight) and the mix holds (no underruns, the heard position frozen); after the restore both resume within a
    frame;
  - with `--unfocused-fps=15`: unfocused runs at most 15 fps;
  - without the options: unchanged (the update rate within 1% minimized).
  - Run it windowed on x-left (`tools/xleft.sh run --timeout 300 -- --devsave=7 --language=en --frame-limit=90
    --selftest-background ...`), once each way.
- The owner's number: the whole process's CPU minimized for 60 s on x-left, before and after, with Pause on (expect
  the 46% `ffx-game` share near 0; the host wake-ups stay until B82 lands). `/proc/<pid>/stat` and per thread, as
  B69 measured.
- The sweep `tools/xleft.sh sweep 7 15 27` exact (nothing changes while shown).
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

`Runtime/BackgroundPower.cs`, `Runtime/SelfTests/BackgroundTest.cs`, the two new rows in `UI/OptionsPanel.cs` (beside
"In the background"), the new fields in `UserSettings.cs`, the sound-hold sharing (`UI/PauseView.cs`'s
`SetAudioPaused` calls and `Interop/FfxGame.cs`'s, or a small new holder class), tests, and the background section of
`docs/dev-tools.md`. No native change: if one turns out to be needed, name it in the report.

Other lanes now:
- B82 `host-wakes` (native `ffx-host` wake-ups, a carried patch): no shared files.
- B11 viewport (in review) and B75 look-switch (in review) also edit `OptionsPanel.cs` and `UserSettings.cs`: add
  your rows and fields in their own places and keep both sides on a merge.
- B76 fx-capture-cost, B77 pose-cost, B78 il2cpp, B79 intro-pyreflies, B80 gear-compare, ops-help.

Merge `ffxu-dev` before you start and again before you say ready. Developer saves only.

## When done

Write `.scratch/min-pause/REPORT.md` in the worktree, first line `ready <sha>`:
- what each state does now, with the options on and off;
- how the sound hold is shared;
- what happens in a movie, battle, cutscene and title while minimized and paused;
- the before/after CPU, per thread and in total (work, not the gap);
- the self-test runs;
- the checks with their numbers.

Commit on `lane/min-pause` (REPORT.md with `git add -f`; `.scratch` is ignored) as the last commit.
