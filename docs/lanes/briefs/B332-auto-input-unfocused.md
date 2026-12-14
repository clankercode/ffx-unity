# B332 auto-input-unfocused: FFXU's own input runs on in an unfocused window (Sphere Grid sweep and the rest)

Owner bug report 2026-12-14 13:21 (build 171, `hiku08` Airship · Bridge, a game menu, Remastered, ×2): "re sphere
grid: sweeping should not pause when window is unfocused."
- The report, without its save, is in the main tree at `.scratch/owner-2026-12-14-d/reports/2026-12-14_1321_hiku08/`
  (`report.md`, `snapshot.txt`, `player-log-tail.txt`). Read the text files only.

## What we know

- B322 subtitle-skip-focus (landed 2a411c6f2) added `GameHost.HoldAutoInput(owner, on)` (`Runtime/GameHost.cs`): while
  FFXU itself sends input to the game, the game is told its window is active and FFXU's taps go on unfocused; the
  player's own keys, mouse and pads still wait for focus (`GameInput.Gates`, `GameInput.KeyThisFrame`). The cutscene
  skip (`Runtime/UI/CutsceneSkip.cs`, `PauseView.cs:~726`) is the only owner so far. `DropAutoInput` lets every hold go
  when the host fails or stops.
- The B322 review found the same class elsewhere: the Sphere Grid sweep (`Runtime/UI/SphereGrid/SphereGridDriver.cs`,
  `SphereGridView.cs`), `Runtime/UI/Cloister/CloisterView.cs` (cloister auto-solve), and Blitzball Tech Copy's held key.
  They drive the game with FFXU's own taps and stop when the window loses focus.

## Do

1. **Census:** list every place where FFXU sends its own input to the game on the player's behalf (taps,
   `TapUpdates`, held keys) for a run that should go on by itself: the three above, and any others you find (auto
   battle? `--loadpack`? menus that tap through?). For each: does it stop when unfocused today, and should it go on?
   A run the player started and walked away from should go on; one step that waits on a player's choice should not.
2. **Fix the class:** each run that should go on takes `HoldAutoInput(this, true)` while it runs and lets go when it
   ends, is cancelled, the view closes, the room changes, or the battle ends. One shared helper if it reads better
   than repeating the pattern. The player's own input stays gated as B322 left it.
3. No hold left behind: every way out lets go (tests per owner), and `DropAutoInput` still covers a failed host.
4. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- EditMode tests per owner: unfocused, the run's taps go on; focused, nothing changes; each end/cancel lets go; the
  player's keys still wait. They fail before your change.
- Live on x-left (log lines are the proof; **you must not read image files**): a Sphere Grid sweep from a developer
  save with the window unfocused (`--assume-focus` off or the self-test's unfocus step, as B322's `--skip-unfocused`
  does) runs to the end; one other owner too.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGrid|Cloister|Blitz|PauseHolds|Focus|CutsceneSkip|BackgroundPower|GameInput"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-input-unfocused tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/auto-input-unfocused/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the census table (owner, stops unfocused before?, goes on now?), the fix;
- tests (fail before, pass after), live log lines, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/auto-input-unfocused`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **You must not read image files.**
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/auto-input-unfocused`.
  - Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`.
  - Windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
