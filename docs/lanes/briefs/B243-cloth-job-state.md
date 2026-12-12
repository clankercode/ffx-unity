# B243 cloth-job-state: the C# cloth step's state lives in job memory (B242 follow-up (k))

B241 `cloth-own-cameras` and B242 `cloth-list` (landed 15fe9582f, 92fbf5c32) cut the cloth's bookkeeping. In the
Great Hall at ×1, Third person is still +1.10 to +1.28 ms of main-thread work over Game on the mean (limit 1 ms; p95
within). The list now costs the same under both cameras. The difference is the C# cloth step, which runs only for
people FFXU's own cameras show and the game camera hides: **0.58 ms a frame under Third** in the hall, made of:
- **pack** 0.13-0.17 ms: `ClothFallbackJob.Pack` copies every surface's state (positions, previous positions, pins,
  constraints) from managed `ClothFallback` objects into native buffers, every frame;
- **copy back** 0.05-0.07 ms: the stepped state goes back into the managed objects after `Complete`;
- **pose** 0.18 ms: `ClothFallback.PoseNow` reads bone matrices and skins the pinned points on the main thread;
- the job's wait 0.13 and its texel writes about 0.06 (already in the job).

Evidence: `.scratch/landed/cloth-list/REVIEW.md` (follow-ups) and `REPORT.md`; `.scratch/landed/cloth-own-cameras/`
(B241's split, held far frames, the look scripts); the hall scripts in `.scratch/landed/hall-talk-all/`.

## Start from

`tools/wt.sh new cloth-job-state`. Read:
- `docs/lanes/RULES.md` (the frame-time rule, "fix the class", "IL2CPP-safe code", "test only what you touched");
- `Runtime/Effects/ClothFallbackJob.cs` (`Pack`, `Schedule`, `Complete`, the stamps), `ClothFallback.cs` (`PoseNow`,
  `AfterJob`, the held far frame, warps and starts), `ClothView.cs` (`StepFallbacks`, the kept list);
- the BACKLOG B194, B208, B218, B241 and B242 notes (what the cloth must keep: drape, no stretch, re-entry, cut
  frames, teleports, a culled root, held far frames held to the step's limits).

## Do

1. **State in job memory.** Keep each C# cloth surface's simulation state in persistent native buffers that the job
   reads and writes in place, so a frame packs only what changed (the new pin targets, dt) and copies nothing back.
   Allocate on a surface's start, free on its stop, a room change, quit and `OnDisable`; grow without per-frame GC.
   Anything the main thread still reads from the state (self-test counters, warps, re-entry) reads it from the
   buffers after `Complete`, or is computed in the job.
2. **Pose in the job.** Move the skinning of pinned points into the Burst job (bone matrices from B241's one-read
   frame, copied once per character into a native array), so the main thread does no per-vertex work.
3. **Keep the schedule/complete split** of B241: nothing on the main thread touches the buffers between them.
4. **Tests:** EditMode tests that the persistent state survives a kept frame, is freed on stop/room/quit, and that
   the pose in the job matches the managed pose (to float tolerance). Each must fail with its rule broken.

The aim: Third within 1 ms of Game on the mean in the hall, with cloth that looks the same.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Cloth|Camera|BoxHold|HdSleeves"`.
- **Before and after on one build pair:** the hall in `Game,Third` and `Game,First` (B240's `hall.sh`, the same save,
  flags and window), and kino07's cost run (B242's `kino.sh`). Main-thread work, render thread and GPU as mean / p95 /
  p99, plus the cloth split (pack, pose, job, wait, upload).
- **Look:** B208's self-test numbers in kino07 before and after through B241/B242's look scripts (stretch, speed,
  slip, fastest pin, re-entry, Third orbit): within run-to-run spread.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-job-state tools/xleft.sh sweep 7 15 27` stays exact or within B208's
  tolerance; say which.
- No NativeArray leak (Unity's leak detection on in the EditMode runs), 0 B GC a frame in the cloth tick.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-job-state`.
  - The hall save: the owner's read-only copy in the main tree's
    `.scratch/owner-2026-12-10/reports/2026-12-10_1402_guad06/` (the Q-68 quick save B240-B242 used). Build the pack
    as their scripts did, keep it only in your run folder on the box, and delete it from both boxes when you are done.
    Never use `~/.config/unity3d/`. Developer saves are fine for anything else.
  - `--exclusive` runs last at most 300 s and are windowed only. A hall run is longer, so run it shared. Discard any
    run where other players average over about 2% GPU (xleft.sh's GPU line), and run it again.
  - Never touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from logs and numbers.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git. Logs stay in `.scratch/cloth-job-state/`.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:** run one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`.
  2. `git add`, then `python3 -I tools/check-privacy.py`, then commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/cloth-job-state/REPORT.md` (at most about 400 words, plus tables):
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - each change (file:line);
   - the cloth split and the before/after tables;
   - the look numbers;
   - the checks, with numbers;
   - an owner-check text, if there is anything to look at.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), the save
   pack included.
4. Stop, and reply with line 1 of REPORT.md.
