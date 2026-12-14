# B330 damage-number-linger: damage numbers stay as long at ×2-×16 as at ×1

Owner bug report 2026-12-14 10:13 (build 168, `mtgz02`, battle, ×2): "when the game speed is high, damage numbers
fade too quickly from the screen. it'd be nicer if they stuck around for longer".
- The report, without its save, is in the main tree at `.scratch/owner-2026-12-14-*/reports/2026-12-14_1013_mtgz02/`
  (`report.md`, `snapshot.txt`, `player-log-tail.txt`). Read the text files only.

## What we know

- `Runtime/UI/BattleHudView.cs` draws the numbers from the game's list `s.Effects.Numbers` (`BattleNumber`: `Age`,
  `Life`, value, word, colour). A label shows while `1 <= Age < Life`; it rises with `Age * 1.2` and fades over the
  last 5 ticks (`opacity = (Life - age) / 5`). `Pop.Update`/`BlendedPopAge` blend between updates.
- `Age` and `Life` are game ticks, so at ×2 a number is on screen for half the real time, at ×4 a quarter, and so on.
  Once the game drops the number from its list, FFXU stops drawing it.

## Do

1. **Measure first.** How many ticks a number lives (`Life`, and how `Age` steps per update) and how long that is in
   real time at ×1, ×2, ×4 and ×8. Use the logs of the existing `BattleDamageSelfTest` or add a log line to it.
2. **The rule:** a damage number (and the words: MP, Miss, Immune, Overkill) stays on screen for at least the real
   time it gets at ×1, at every game speed, then fades as it does now. At ×1 and below nothing changes.
   - FFXU keeps its own copy of a number after the game has dropped it (or after `Age >= Life`), timed in real time
     (`Time.unscaledDeltaTime`), while the rise and fade follow that real-time clock above ×1.
   - A new number on the same battler still stacks above (the `above` rule) and doesn't reuse a lingering one by
     mistake; a battle ending, a room change, or the Classic/Remastered switch clears lingering numbers.
   - A long multi-hit chain at ×8 must not grow without bound: cap the lingering copies (say 32) and drop the
     oldest first.
   - Paused game (Esc menu, `Pause`): the numbers hold, as they do now.
3. **The class, not the instance:** list every other battle pop-up that is timed in game ticks and fades too fast
   at speed (for example the status line "Stole Grenade!", B320's boss-bar damage float, the Sensor box, Overdrive
   messages). Fix the ones that use the same path; list the rest as follow-ups in the report.
4. No per-frame allocations once built (`AllocCounter`): reuse the pops, and strings only when the value changes.

## Tests

- EditMode tests for the rule (a number dropped by the game at ×4 still shows until its ×1 real time; ×1 is
  unchanged; cap; clear on battle end/room change) that fail before and pass after.
- Live on x-left from your own build: `BattleDamageSelfTest` (or its flag) at ×1 and ×4, logging each number's real
  on-screen time. ×4 must be within 10% of ×1. **You must not read image files**; the log lines are the proof.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleHud|BattleDamage|BattleUi|Pop"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/damage-number-linger tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/damage-number-linger/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the measurements, the rule and the class list;
- tests (fail before, pass after), live log lines, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/damage-number-linger`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- B320 boss-bars (in review) also changes battle pop-ups; if `ffxu-dev` moves, merge it (keep both sides).
- **You must not read image files.**
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/damage-number-linger`.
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
- Commit each working step.
