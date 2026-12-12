# B244 selftest-walker: the walker's corner, talk-all's re-walks, render counters in release (B240 (b)-(d))

B240 `hall-talk-all` got the Great Hall self-test through the FMV, but its review left three faults that make hall
runs slow or blind. They are in the BACKLOG B240 note, follow-ups (b), (c) and (d):
- **(b) the walker's corner.** `ClickToMoveController`: a path corner within `ClickToMoveMath.AvoidRadius` (9.5) of a
  standing character that is not the target is never reached. The walker steers round it for 15 s, 2 units net, and
  `Stuck` (1.1 s without `ProgressDistance` of progress) never fires, because circling counts as progress. Seen from
  (-9, -64) in the hall, corners 3.4-4.3 units from Auron (c006). talk-all only avoids it (`PathClear`).
- **(c) talk-all.** In `Runtime/SelfTests/CameraCutsceneSelfTest.cs`:
  - a control gap ends a round, and round 2 re-walks people already talked to;
  - `NextTalkTarget` makes O(people²) `FindPath` calls on the main thread per pick;
  - a stick walk that ends in under 1 s without arriving is no failure (`TalkFailed`), so each window makes it again
    until the run's deadline.
- **(d) render counters.** The window line's draw, batch, setpass and triangle counters (`ProfilerRecorder`,
  `CameraCutsceneSelfTest.cs` near line 1478) read zero in release (non-development) players.

Evidence: the main tree's `.scratch/landed/hall-talk-all/` (`REPORT.md` "The walker", `REVIEW.md` findings 2-5,
`hall.sh` and the chain scripts: the command and the save).

## Start from

`tools/wt.sh new selftest-walker`. Read:
- `docs/lanes/RULES.md` (the frame-time rule, "fix the class", "IL2CPP-safe code", "test only what you touched");
- `Runtime/Field/ClickToMove/ClickToMoveController.cs` (`TickActiveWalk`, the progress anchor, the deflection) and
  `ClickToMoveMath.cs` (`CheckCancel`, `DeflectAroundObstacle`, `AvoidRadius`, `StuckSeconds`);
- `Runtime/SelfTests/CameraCutsceneSelfTest.cs`: talk-all, `NextTalkTarget`, `PathClear`, `TalkFailed`, the window
  line's counters.

## Do

1. **The corner (product code, every room).** Fix the class: a walk must end, arrived or `Stuck`, near any standing
   character. Either a corner the deflection keeps the leader away from counts as passed once the leader is as close
   as the avoid circle allows, or stuck means no progress toward the current corner (distance to it not falling),
   not net movement. Pick one, say why, keep ordinary walks and click-to-talk unchanged. EditMode tests in
   `ClickToMoveMath` terms: a corner inside the avoid circle ends the walk (passed or stuck) within a bound; a walk
   that circles without closing on its corner is stuck; an ordinary detour round a character still arrives. Each must
   fail with its rule broken.
2. **talk-all.** Keep who was talked to across rounds (a control gap does not reset it); make a pick cost O(people)
   path searches, or cache paths per leader place; count a stick walk under 1 s that did not arrive as a failed walk
   from that place. EditMode tests for each rule.
3. **Render counters.** Find why they read zero in a release player (counters that exist only in development
   builds, or recorders started too early). Read them where they exist; where they cannot, the line says
   `counters: n/a (release)` instead of zeros. Don't make release builds development builds.
4. **Live check.** One hall run at ×1 in `Game,Third` from the owner's save (as B240's `hall.sh`), windowed on x-left:
   it reaches the FMV with no 15 s circling walk and no re-walk of a talked-to person. Give the walk log lines that
   show it, and the counters line.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ClickToMove|CameraCutscene|Camera"`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-walker tools/xleft.sh sweep 7 15 27` stays exact.
- The click-to-move self-test (`ClickToMoveSelfTest`) still passes on x-left.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/selftest-walker`.
  - The hall save: the owner's read-only copy in the main tree's
    `.scratch/owner-2026-12-10/reports/2026-12-10_1402_guad06/` (the Q-68 quick save B240-B243 used). Build the pack
    as their scripts did, keep it only in your run folder on the box, and delete it from both boxes when you are done.
    Never use `~/.config/unity3d/`. Developer saves are fine for anything else.
  - `--exclusive` runs last at most 300 s and are windowed only. A hall run is longer, so run it shared.
  - Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git. Logs stay in `.scratch/selftest-walker/`.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/selftest-walker/REPORT.md` (at most about 400 words):
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - each change (file:line) and the rule it keeps;
   - the tests, each with how it fails when its rule is broken;
   - the live walk log lines and the counters line;
   - the checks, with numbers;
   - an owner-check text, if there is anything to look at (click-to-move feels different near people?).
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), the save
   pack included.
4. Stop, and reply with line 1 of REPORT.md.
