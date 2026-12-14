# B333 double-input-speed: one press is one press at ×4 and above

Owner bug report 2026-12-14 10:42 (build 168, `mtgz06_a` Gagazet · Mountain Cave, a battle, Remastered, ×4): "when
running the game at 4x or higher in battle, sometimes inputs double register."
- The report, without its save, is in the main tree at
  `.scratch/owner-2026-12-14-c/reports/2026-12-14_1042_mtgz06_a/` (`report.md`, `snapshot.txt`,
  `player-log-tail.txt`). Read the text files only.

## What we know

- Above ×1 the game runs several updates per drawn frame (×4 at 120 fps: about 1-2 updates a frame; ×8 and up more).
  FFXU feeds the game's pad state per update (`GameInput`, the input gates, `TapUpdates`, `KeyThisFrame`).
- If a press is fed as "held" for more than one update, or as a fresh edge in two updates, a battle menu that acts on
  the edge (Confirm, Back, cursor moves) can see it twice: a cursor skips a row, a command is picked and its sub-menu
  confirmed, a target confirmed.
- B85 battle-menu-ux added FFXU's own battle menu clicks and a confirm lock; B322 added `HoldAutoInput`; B215/B98
  touched how taps are timed at speed. Any of these paths, or the plain keyboard/pad path, may be the cause.

## Do

1. **Reproduce first.** From a developer save with a battle (`--battle=…`), at ×4, ×8 and ×16, feed single presses
   of Confirm, Back and Down (keyboard and pad paths, and FFXU's own clicks) through a self-test, and log for each
   press the game updates that saw it as pressed and as a new edge. A double is two edges for one press, or a cursor
   that moved two rows. Give counts per speed and per path.
2. **Find the cause** in the code that maps a frame's input to the game's updates. Say which path doubles and why.
3. **Fix the class:** a press gives the game exactly one edge at every speed, from every path (keys, pad, mouse
   clicks on FFXU's battle menu, FFXU's own taps). Holding a key still repeats the way the game repeats it at ×1
   (count the repeats per real second at ×1 and ×4: they should match the game's own repeat at ×1 or be documented).
4. Field menus and the Sphere Grid use the same path: check them too and fix them with the same change.
5. No per-frame allocations (`AllocCounter`); cost flat.

## Tests

- EditMode tests for the rule (fail before, pass after): one press over N updates per frame (N = 1, 2, 4, 8, 16)
  gives exactly one edge; a held key gives the game's repeat; a release and a new press in the same frame still give
  two edges.
- Live on x-left: the self-test's counts before and after at ×1, ×4, ×8 (log lines are the proof).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "GameInput|BattleMenu|Focus|PauseHolds|CutsceneSkip|Input"`.
- Native checks if you touch native code (`tools/native.sh clippy`, `test linux`, `build linux`, `install-unity`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/double-input-speed tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/double-input-speed/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the counts before and after, the cause, the fix;
- tests (fail before, pass after), live log lines, sweep and follow-ups;
- an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/double-input-speed`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and
    `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/double-input-speed`.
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
