# B242 cloth-list: stop rebuilding the cloth list each game update (B241 follow-ups (g), (j))

B241 `cloth-own-cameras` (landed 15fe9582f) cut the C# cloth step. In the Great Hall at ×1, Third person still sits
+1.10 ms of main-thread work over Game on the mean, against the 1 ms rule. The review found the largest part not
yet measured:
- `ClothView.Tick` outside `StepFallbacks` rebuilds the whole cloth list on every game update (`fresh`). That covers
  native `ClothInto`, the actor-by-binding loop with `Find`, `TryFallback` and property-block writes per surface.
- It is unstamped. With no C# cloth at all the tick costs 0.087-0.092 ms mean; the hall's tick is about 0.4 ms
  more than B241's stamps cover.

Evidence: `.scratch/landed/cloth-own-cameras/REVIEW.md` (findings 8, 9; follow-ups 1-5) and `REPORT.md`; the hall
scripts in `.scratch/landed/hall-talk-all/` (`hall.sh`, `table.sh`).

## Start from

`tools/wt.sh new cloth-list`. Read:
- `docs/lanes/RULES.md` (the frame-time rule, "fix the class", "test only what you touched");
- `Runtime/Effects/ClothView.cs`: `Tick` (from `fresh`/`rebuild` to `UploadAfterStep`), `Ensure`, `TryFallback`,
  `StepFallbacks`, the stamps (`FallbackPoseMs`, `FallbackJobMs`, `UploadMs`);
- `Runtime/Effects/ClothFallback.cs`, `Runtime/Effects/README.md`;
- the BACKLOG B194, B208, B218, B240 and B241 notes (what the cloth must keep: drape, no stretch, re-entry, cut
  frames, a culled root, a list rebuilt when the C# cloth switches on or off).

## Do

1. **Measure first.** Add stamps inside `Tick` that split the rebuild: the native read (`Ensure`/`ClothInto`), the
   game-segment decode and texel copy, the matching and fallback decisions, the property-block writes, and the
   unmatched scan. Report each as mean / p95 in the hall (Third) and kino07. Stamps off must cost only clock reads.
2. **Rebuild on change, not on every update.** Keep the per-actor matching (which surface binds which game segment or
   which fallback, its texel base, its property block) until something it depends on changes: the actor set, a
   model or swap, shown/drawn, the room, a cut, the C# cloth switched, a forced list, the segment layout of the
   game's frame. On a plain new update, refresh only the data that changes (the game's points into the texels).
   Write property blocks only when a base or mode changes.
3. **Other cheap wins the stamps show** (e.g. the unmatched scan per actor over every segment is O(actors ×
   segments)): fix them if each is small and measured.
4. **Tests:** EditMode tests for the rebuild rule: what forces a rebuild, and that a plain update keeps the binding
   and still moves the texels. Each test must fail with its rule broken.
5. **(j) The hall table** on your final build: Game, Third and First through the proposal scene and the FMV, the
   same save, flags and window as B240 (`hall.sh`), and a "before" for each on one build pair (ffxu-dev's head and
   yours). Main-thread work, render thread and GPU as mean / p95 / p99, plus the cloth split.

The aim: Third within 1 ms of Game on the mean in the hall, with cloth that looks the same.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|Camera|BoxHold|HdSleeves"`.
- **Look:** B208's self-test numbers (stretch, speed, slip, fastest pin; re-entry peak) in kino07 before and after,
  through B241's look scripts (`.scratch/landed/cloth-own-cameras/`): they must not change beyond run-to-run noise.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-list tools/xleft.sh sweep 7 15 27` stays exact or within B208's
  tolerance; say which.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-list`.
  - The hall save: the owner's read-only copy in the main tree's
    `.scratch/owner-2026-12-10/reports/2026-12-10_1402_guad06/` (the Q-68 quick save B221, B237 and B240 used). Build
    the pack the way B240's scripts did, keep it only in your run folder on the box, and delete it from both boxes
    when you are done. Never use `~/.config/unity3d/`. Developer saves are fine for anything else.
  - `--exclusive` runs last at most 300 s and are windowed only. A hall run is longer, so run it shared. Discard any
    run where other players average over about 2% GPU (xleft.sh's GPU line), and run it again.
  - Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git. Logs stay in `.scratch/cloth-list/`.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/cloth-list/REPORT.md` (at most about 400 words, plus tables):
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - each change (file:line);
   - the stamp split and the before/after tables;
   - the look numbers;
   - the checks, with numbers;
   - an owner-check text, if there is anything to look at.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), the save
   pack included.
4. Stop, and reply with line 1 of REPORT.md.
