# B322 subtitle-skip-focus: subtitles at 140% by default; the cutscene skip keeps going unfocused

Owner requests (2026-12-14):
1. "set default subtitle size to 140%."
2. Re "Skipping… waits while the window is unfocused": "this should not happen. we should keep running it faster
   when the window is unfocused."

## 1. Subtitle size 140% by default

- `Runtime/UI/SubtitleScale.cs`: `Default = 1f` (range 0.5-2). `UserSettings.SubtitleScale` (lane B282) multiplies
  Interface scale for subtitle windows only.
- Make 1.4 the default for new settings.
- Saved `settings.json` files that still hold the old default (1.0) move to 1.4 once, with a version field, as
  `MovieFrameGenVersion` does in `UserSettings.cs`.
- Any other value the player picked stays. After the move, a player who sets 100% again keeps 100%.
- Check every place that treats `Default` as "no change": `IsDefault`, the fast path in `SubtitleScale.cs` around
  lines 149 and 170, Settings' reset-to-default, and the `--subtitle-scale` override. 100% must still draw exactly
  as before when chosen, and 140% must not take a slower path than 100% did.
- Check that 140% subtitles still fit at 4:3, at a large Interface scale, and in battle, where B200/B216 placed them
  clear of the party panel. Long two-line subtitles must not clip or cover the battle menus.

## 2. The cutscene skip keeps running while the window is unfocused

- Lane B215 (commit 51d854544) made the skip hold while the window is unfocused. The reason it gave: "no Confirm is
  tapped (nothing reaches the game then)". The skip's speed is swapped for the player's speed, and the notice says
  `SkipHeldNotice` ("Skipping… waits while the window is unfocused"; `Runtime/UI/PauseView.cs`,
  `Runtime/UI/CutsceneSkip.cs` `SetFocused`/`Held`).
- The owner wants the opposite: unfocused, the skip keeps its speed and keeps advancing the scene.
- **First, find out why taps don't reach the game unfocused.**
  - The skip's taps are FFXU's own injected input (`GameHost.TapUpdates` → `_input.TapUpdates`), not the player's
    keys.
  - Find where focus gates them: `GameInput`, `GameHost` focus handling (B34 focus-audio, B61/B69 background power,
    B20 window-focus).
  - Make injected taps from the skip (and only those, plus any other FFXU-owned automated input that should keep
    going) reach the game while unfocused. The player's own keys must still be ignored while unfocused, so typing in
    another window never moves the game.
- Then remove the hold: unfocused, the skip keeps its speed, taps and stall clocks exactly as focused. Drop
  `SkipHeldNotice` or keep it only for a real block.
- Background power: an unfocused window runs at a lower frame cap (`UnfocusedFrameLimit`, default 30). Check that
  the game's updates, not just frames, still run at the skip's speed when unfocused, or say what the cap limits. If
  the cap stops the skip from running fast, let a running skip lift it (as benches do) and put it back when the skip
  ends.
- A minimized or hidden window (B69/B81 hidden-power, min-pause): keep the existing rules unless they stop the skip
  outright. Note what happens in REPORT.md and ask in Follow-ups if a choice is needed.
- Update B215's tests in `CutsceneSkipTests` to the new rule; each new test fails on the old code.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SubtitleScale|Subtitle|CutsceneSkip|PauseView|Focus|BackgroundPower|UserSettings|GameSettings"`.
- Live on x-left (from your own build; `tools/xleft.sh --host x-left`):
  - `--selftest-subtitle-scale` (or the existing subtitle self-test) PASS at the new default.
  - `--selftest-cutscene-skip` PASS with the window unfocused for the whole skip. Use the self-test's own
    unfocus flag or add one (e.g. `--assume-unfocused`); never change focus on this machine's desktop.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-skip-focus tools/xleft.sh --host x-left sweep 7 15 27` stays
  exact.

## Report

Write `.scratch/subtitle-skip-focus/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- what changed and why taps were blocked;
- the frame cap answer;
- tests that fail before and pass after;
- live results, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/subtitle-skip-focus`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **You must not read image files** (screenshots, PNG/JPG). Judge pictures by logged sizes and positions; the
  reviewer will look at them.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-skip-focus`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
