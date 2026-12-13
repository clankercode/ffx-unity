# B259 grid-tidy: Sphere Grid follow-ups from B256 and the release 149 log

Small follow-ups on the Sphere Grid HUD. Each needs a cause, a fix, and a test that fails without the fix where a
test can show it.

1. **Unsupported USS value.** `Runtime/UI/Resources/ffxu-sphere-grid.uss:132` has `.sg-stat-cell { align-items:
   baseline }`. USS has no `baseline`. Unity warns on import ("Expected (flex-start | flex-end | center | stretch |
   auto)") and ignores the line. Pick the value that keeps the stats row looking as it does now (name and value
   bottom-aligned, most likely `flex-end`). Compare a 4:3 picture before and after.
   - Then census every `.uss` under `Assets/FFXU/` for other values USS doesn't support. A quick way: grep the
     newest `.scratch/unity-*.log` for "warning: Expected". Fix them all.
   - Add an EditMode test that imports or parses every FFXU `.uss` and fails on any import warning, if Unity exposes
     one cheaply. If it doesn't, say so and skip the test.
2. **The docks' minimum height (B256 follow-up a).** The old layout kept the side panels at least 160 px tall
   (`maxH = Max(160, area - dockTop - 114)`). The new flex column with `max-height: 100%` can squeeze them below
   160 px in a very short window. Restore a 160 px minimum on `.sg-panel`/`.sg-inspector`, or the rule's
   equivalent, without bringing back the overlap B256 fixed. Test at a 1280×600 window and at 4:3.
3. **Dead branch (B256 follow-up b).** `SphereGridView.SyncDockLayout` keeps a fallback that reads
   `_topBar.layout.yMax`. It is dead once the column has laid out. Simplify it to read `_dockArea.worldBound.y`,
   keeping `_lastDockTop` and `dockMoved` behaving the same.
4. **Self-test stall (B256 follow-up c).** The default sphere-grid self-test mode, `explore`, stalled walking to an
   NPC on devsave 109 at 4:3, before the grid opened. Run it once on `ffxu-dev` (x-boss headless). If it still
   stalls, find out why: a walk target or a timing problem in the self-test. Fix the self-test, not the game. If it
   passes, say so.

Context (read-only): `/data/projects/ffx-unity/.scratch/landed/ui-followups/REVIEW.md` (B256).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SphereGridViewTests"` and any new USS test.
- Pictures at 4:3 and at 1280×600, before and after, on devsave 109 with the grid open.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grid-tidy tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grid-tidy`.
  - Developer saves only. Never use `~/.config/unity3d/`.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/grid-tidy/`. The
  game folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  - Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  - Then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides.
- **Long jobs:** never sit waiting or end your turn to wait. Run them in the background, wait on their exact PID,
  and keep working.

## When done

1. Write `.scratch/grid-tidy/REPORT.md` (at most about 400 words):
   - line 1 is `ready <sha>` (or `blocked <sha>`);
   - for each item: the cause, the fix (file:line), the test;
   - the pictures and the checks, with numbers;
   - an owner-check line, if anything is visible.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop.
