# B237 gl-frame-times: GPU time in every measure on OpenGL, and the 3440x1440 hall run (B231 + B221 follow-ups)

Two leftovers from the frame-time lanes:

1. **GPU time on OpenGL.** B231 `report-frames` (landed 39a8a43fe) puts GPU time in the bug report's
   `## Frame times`, but it can read `unavailable` on OpenGL. `ProjectSettings.asset:160` has
   `enableFrameTimingStats: 0`. `FrameTimingManager` is used by `BenchTest`, `TutorialSelfTest`, `HdSleevesSelfTest`
   and `Runtime/Debug/BenchSamples.cs`. On Vulkan these work through another path; find out which.
2. **B221 (a).** No x1 run of the hall event exists that goes through the proposal scene and the FMV at 3440x1440
   in each of the three own cameras (Third, First, Free). B221 `fp-cutscene-lag` (landed aaa55d2c) measured it at
   x2, at a smaller size. See the BACKLOG B221 **Landed** note, and `.scratch/landed/fp-cutscene-lag/` in the main
   tree, for its save and commands.

## Start from

`tools/wt.sh new gl-frame-times`. Read:
- `docs/lanes/RULES.md`: the frame-time rule (main-thread work minus waits, render thread, GPU, mean + p95/p99).
- `Runtime/Debug/BenchSamples.cs`, `Runtime/Debug/BugReports.cs` (the frame-times block), `BenchTest.cs:280-420`.
- `docs/dev-tools.md`: `--selftest-camera-cutscene`, `--camera=`, `--camera-lock`.
- `tools/xleft.sh`: how to pick the graphics API (`-force-glcore` / `-force-vulkan`) and the window size.

## Do

1. **GPU time on OpenGL.**
   - Find what `enableFrameTimingStats` costs, measured, not guessed:
     - on Vulkan and on OpenGL;
     - main-thread work and render thread, before and after;
     - on one bench save, on x-left with `--exclusive` for no more than 300 s per run.
   - If the cost is small (under about 0.05 ms), turn it on. Then check the bug report, the bench and the FPS HUD
     read GPU time on OpenGL.
   - If the cost is not small, find another GPU timer that OpenGL can use (e.g. a `ProfilerRecorder` GPU counter).
     If none works, say so with evidence, and leave the label clear about why GPU time is missing.
   - Tests: the label logic.
2. **The 3440x1440 hall run.**
   - Run the hall event at x1, through the proposal scene and the FMV, at 3440x1440. Use x-left, windowed. If the
     box can't hold that size, find the nearest size it can and say so.
   - Do this once per camera: Third, First and Free.
   - Use `--selftest-camera-cutscene` with the save B221 used (developer save or the owner-provided read-only copy
     B221 named; never `~/.config/unity3d/`).
   - Report per camera:
     - main-thread work, render thread and GPU, as mean / p95 / p99;
     - the worst frame;
     - whether the FMV played at its rate.
   - Compare each camera with the Game camera on the same run.
   - Any camera that is over 1 ms worse than Game at p95: find the cause, and fix it if small. Otherwise write a
     BACKLOG-ready note.
3. No visual change is expected. If you change a shader or anything drawn, run the sweep.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Bench|BugReport|FrameTime|Camera"`.
- The before/after timing runs above (numbers in the report).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gl-frame-times tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:**
  - Run players only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gl-frame-times`.
  - Use developer saves, or the read-only owner copies a lane already used, as listed in the B221 evidence. Delete
    any save copies from the boxes.
  - `--exclusive` runs last at most 300 s, windowed only.
  - Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, only one FFXU player runs there at a time.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:**
  - Nothing derived from the game goes into git; pictures and logs stay in `.scratch/gl-frame-times/`.
  - The game folder, `upstream/` and ffx-rust are read-only.
  - No GPL/LGPL code.
- **The machine:**
  - Run one Unity job at a time.
  - Check `free -g` first, and wait while it shows under 10 GB.
  - `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  1. Restore re-saved `Assets/FFXU/Settings/*.asset` and `unity/FFXUnity/Packages/`. If you change
     `ProjectSettings.asset` on purpose, commit only that line.
  2. `git add`.
  3. `python3 -I tools/check-privacy.py`.
  4. Commit, with no attribution.

  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/gl-frame-times/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - item 1, with its cost table;
   - item 2, with the per-camera table;
   - each change (file:line);
   - the checks, with numbers;
   - an owner-check text, if there is anything to try.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop (the lead watches for REPORT.md).
