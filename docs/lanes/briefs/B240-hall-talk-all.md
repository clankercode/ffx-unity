# B240 hall-talk-all: get the Great Hall self-test through the FMV, then the Third/First table (B239 follow-up)

B239 `timing-leftovers` (landed ef204b69f) could not rerun the hall event. In six runs at ×1 from the owner's Q-68
save copy, `--camera-cutscene-talk-all --camera-cutscene-until-movie` never reached the proposal scene or the FMV.
talk-all never walks to c005:
- from (9, -115), a scene starts 2-3 event frames after the control returns;
- from (-9, -64), the walker runs out its 15 s limit and the stand's Confirm starts another character's scene.

Both times talk-all logs `c005/w2 started scene` and counts c005 as talked. B237's run that reached the FMV came to
c005 from beside c006. The full evidence and the four steps are in the main tree's
`.scratch/landed/timing-leftovers/REPORT.md` §4 (the BACKLOG-ready note).

## Start from

`tools/wt.sh new hall-talk-all`. Read:
- `docs/lanes/RULES.md` (the frame-time rule);
- that REPORT.md and its REVIEW.md, and `.scratch/landed/timing-leftovers/hall.sh` (the command and the save);
- `.scratch/landed/gl-frame-times/logs/hall2-third.log` (B237's run that reached the FMV);
- `Runtime/SelfTests/CameraCutsceneSelfTest.cs`: talk-all, `StartWalkToTalkTarget`, `TalkCutShort`.

## Do

1. **Log each walk**, with one line at its start and one at its end:
   - the result of `StartWalkToTalkTarget`;
   - `LastStopReason`;
   - whether the walker confirmed (`ConfirmsSent`);
   - the leader's place and the event frame at the start and at the end;
   - how the stick walk ended.
2. **Count a talk only on arrival.** Give the stand's Confirm only when the walker confirmed, or when the stick walk
   arrived within the target's talk range. A walk that ends anywhere else is no talk: leave the target un-talked and
   log it. Add an EditMode test for the rule.
3. **Reach c005.** Make the walk order reach every target. For example, take the farthest un-talked target first, or
   come to c005 from beside c006 as B237's run did. Find what the first leg of the path from (-9, -64) steers into.
   Fix the class: the order rule must hold in any room, not only for c005.
4. **The table.** Run the hall at ×1, windowed at 1861x1024 on x-left, in `Game,Third` and `Game,First`, each one
   through the proposal scene and the FMV.
   - Judge each run by xleft.sh's GPU line. If other players average over about 2%, run it again.
   - Report main-thread work, render thread and GPU as mean / p95 / p99, plus the worst frame and the gap to Game.
   - For a like-for-like comparison, both cameras must draw part of the same scene. Say how the windows were
     chosen.
   - If Third is over 1 ms worse than Game at p95, find the cause from profile markers, and fix it if the fix is
     small. Otherwise write a BACKLOG-ready note.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Camera|BoxHold"`.
- The two hall runs, with their numbers in the report.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hall-talk-all`.
  - Use the read-only owner save copy that B221, B237 and B239 used. Never use `~/.config/unity3d/`.
  - Delete save copies from the boxes when you are done.
  - `--exclusive` runs last at most 300 s and are windowed only. Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git. Logs stay in `.scratch/hall-talk-all/`.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.

## When done

1. Write `.scratch/hall-talk-all/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then the walk-log findings, the order rule, each change (file:line), the per-camera table, any cause found,
     and the checks with numbers.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop, and reply with line 1 of REPORT.md.
