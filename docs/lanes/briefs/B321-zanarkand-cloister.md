# B321 zanarkand-cloister: the Zanarkand cloister skip stops at the boss

Owner bug report 2026-12-14 12:17 (build 171, `dome03`, map 318, story 2790, previous map 320): "when skipping the
zanarkand cloister, it should not skip the boss. rather it should skip to the boss."

The report (no save) is in `.scratch/owner-2026-12-14-c/reports/2026-12-14_1217_dome03/` in the main tree
(`report.md`, `screenshot.png`, `map.png`, `snapshot.txt`, `player-log-tail.txt`). Read it from there; don't copy
it into git.

## What we know

- `native/ffx-unity-core/src/cloister.rs`: Zanarkand is trial 6, room 320 (`dome0700`), steps w39 e46 (sets 2775)
  and w33 e2 (sets 2785, room 318). It has a `stall` fallback (story 2767) and a `tail`
  (`story 2785, map 318, entrance 0`). The tail warps straight to the Chamber of the Fayth with the post-boss story.
  So whatever fight sits between the solved trial and the Chamber is skipped. In the game this is most likely the
  Spectral Keeper, but confirm it from the scripts.
- History: B33 (first skip), B38 (all cloisters), B139 (stuck), B268 (Macalania window), B301 (Shiva), B306
  (follow-ups). Read their briefs in `docs/lanes/briefs/` and the BACKLOG notes for them.

## Do

1. **Find the real sequence.** From the room's scripts (the event/worker disassembly tooling we have, read-only
   `upstream/ffx-rust`), work out exactly what the game does after the trial is solved:
   - which entries run;
   - where the boss battle starts (room, encounter/battle id, the story value before and after it);
   - what the w33 e2 step and the tail jump over.
   Write it into `.scratch/zanarkand-cloister/RESEARCH.md`.
2. **Fix the class, not the instance.** Change the skip so "Skip it" leaves the player where a real solve leaves
   them: just before the boss, with the boss fight still to play, and the story at the value a real solve has at
   that moment.
   - This may mean ending the steps earlier, a different tail (story, map, entrance), or no tail.
   - Check every other cloister's steps, stall and tail the same way: does any skip jump past a battle, a cutscene
     that sets state, or a save sphere the real path passes? Bevelle and Macalania (Seymour) especially. Fix any
     you find, and list what you checked for each of the six.
3. **Prize and chest unchanged.** "Skip it + Destruction Sphere" still takes Zanarkand's prize exactly as before.
   "Play it myself" changes nothing.
4. **Tests.**
   - Native tests in `cloister.rs` for the new Zanarkand end state, and for the stall path. Each fails before the
     fix.
   - A live self-test through `--selftest-cloister=skip` (`Runtime/UI/Cloister/CloisterSelfTest.cs`): from a
     developer save at the Zanarkand cloister (B38 used saves 98 and 97; check `docs/dev-tools.md` for the right
     one), skip, and check that the boss battle starts (or the room before it is reached with the story the battle
     needs) and the room is not 318 with story ≥ 2785.
   - Extend the self-test if it can't tell that apart today.

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`, `tools/native.sh build linux`,
  `tools/native.sh install-unity`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloister|DebugLauncher|StatusPage"`.
- Live from your own build (`tools/unity.sh build linux64`, `tools/xleft.sh --host x-left sync`):
  - the Zanarkand skip self-test PASS, showing the boss battle's start;
  - `--selftest-cloister-manual --devsave=7` still PASS;
  - one other cloister's skip still PASS (Besaid, devsave 7 or the B38 save).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zanarkand-cloister tools/xleft.sh --host x-left sweep 7 15 27` stays exact.

## Report

Write `.scratch/zanarkand-cloister/REPORT.md`:
- line 1: `ready <sha>` or `blocked <sha>`;
- the real sequence and the boss;
- the fix;
- the six-cloister audit table;
- tests that fail before and pass after;
- live evidence (paths to pictures and logs in `.scratch/zanarkand-cloister/`, not in git);
- sweep, follow-ups, and an owner-check line ("try in build NNN: …").

Commit it with `git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in `/data/projects/ffx-unity-wt/zanarkand-cloister`.
  - Never edit the main tree, never push, never run `tools/wt.sh land`.
  - `upstream/`, ffx-rust, Steam and the game folder are read-only.
  - Nothing is written to game memory beyond the cloister skip's own existing write path.
- **Players:**
  - Only through `tools/xleft.sh`, with `--host x-left` and `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zanarkand-cloister`.
  - Developer saves only: never the owner's `last-save/`, never `~/.config/unity3d/`.
  - `--exclusive` at most 300 s, windowed. Never touch windows on this machine's desktop.
  - Clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git: no screenshots, script dumps or clips.
- **Processes:**
  - Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
  - Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
  - A progress build may hold the build lock: queue behind it.
- **Before each commit:**
  - restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`;
  - then `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.
- Commit each working step. If `ffxu-dev` moves, merge it (keep both sides).
