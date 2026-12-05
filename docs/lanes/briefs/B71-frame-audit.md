# Lane B71 `frame-audit`: where HEAD stands against 160 fps (Classic) and 100 fps (Remastered)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane.

## Why

REQUIREMENTS.md: "Must run at >100fps". The owner (REQUIREMENTS, question 1): "we want to hit more like 160 fps on this
machine using the current game's gfx, and 100 fps when we've built out the environments and upgraded models, lighting,
effects, etc." Design section 12 sets the budgets (frame mean at most 6.5 ms, 1% low above 100 fps, no frame over
33 ms outside map loads). The last whole-game numbers are from the early builds ("every scene averages above 160 fps")
and lane N3's host-cost work (`docs/performance.md`). Since then about 40 look and UI lanes landed (shadows, foliage,
flora, anti-aliasing, fire, pyreflies, underwater, reflections, menu blur, smooth 3D, ragdolls, the battle HUD, Lua
mods), each measured alone. Nobody has measured them together. This lane does that and fixes the cheap big wins.

## What is known

- **The bench mode:** `--bench=besaid|besaid-walk|luca|battle` (`Runtime/SelfTests/BenchTest.cs`,
  `Runtime/Debug/BenchSamples.cs`; `docs/dev-tools.md` "Standalone options"): settles 4 s, records 10 s VSync-off and
  uncapped, writes JSON (fps, mean/p50/p99/max, frames over 6.25/10/16.7 ms, the main thread recorder, GPU ms, draw
  calls, GC counts, named main-thread markers including `Gfx.WaitForPresentOnGfxThread`).
- **The owner's rule (2026-12-06):** cite frame time as work, not the gap: main-thread work minus sleeps and waits,
  the render thread, the GPU (mean and p95/p99), with the time between frames only beside it. The bench's
  `main_thread_ms` likely includes waits; split them out (the markers are there).
- **The game core is not the frame:** it updates 30 times a second on its own thread (`docs/performance.md`); Unity
  draws from snapshots. A frame's cost is Unity's.
- **Looks:** `--look=classic` is "the current game's gfx" (target 160 fps); Remastered at the default preset is the
  100 fps target. Lane B67 `live-look` is changing how the look is chosen (`Looks.LiveLook`); use `--look=` as it is
  on `ffxu-dev`, and merge again before you finish.
- **Cost budgets are guides** (owner, 2026-12-05): a feature slightly over its budget is fine. Don't start long
  cost-cutting rounds. This lane finds the big items and fixes the cheap ones.

## What to do

1. **Measure HEAD.** On x-left, `--exclusive` (at most 300 s a run), 1920×1080 fullscreen (see `docs/dev-tools.md` for
   the `-screen-width/-height/-fullscreen` arguments; the run's log gives the real size), for each bench scene plus a 2D
   (pre-rendered) room and an effect-heavy battle (a spell or summon; pick a developer save and `--battle=`), in
   Classic and in Remastered. Per scene: fps, mean, p95, p99, max; main-thread work (minus waits), render thread, GPU;
   draw calls; GC per second. Two repeats each; say the spread.
2. **Find where the time goes** in the worst Remastered scene and the worst Classic scene: the main-thread markers,
   the Unity profiler's top items (a short `-profiler-enable` capture or `ProfilerRecorder`s on the named systems), and
   the GPU (a frame capture's pass times if RenderDoc-style capture is practical on x-left; else switch features off one
   at a time with their own settings and take the difference). One table: each feature's main-thread and GPU cost in
   the worst scene.
3. **Fix the cheap big wins** in this lane, at most about five, each its own commit with before and after numbers:
   things like per-frame allocations, work that runs while its feature is off or out of view, a duplicated pass, a
   per-frame `Find`/LINQ, a shader variant left on. Don't touch files another running lane owns (below); name those
   as follow-ups instead.
4. **Write it up** in `docs/performance.md`: a new section "Unity's frame at HEAD (lane B71)" with the tables, what was
   fixed, and the follow-ups ranked by gain, each with its owner file. Add the follow-ups to `docs/lanes/BACKLOG.md`
   under "Remaster look" or "Dev tools" as fits.

## Checks

- The sweep (`tools/xleft.sh sweep 7 15 27`) stays exact after the fixes.
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- Each fix's before and after numbers from the same scene, same box, exclusive.

## Files you own

- `docs/performance.md` (a new section), the bench code (`BenchTest.cs`, `BenchSamples.cs`) if it needs a work-minus-
  waits split or a new scene, and the files of the fixes you make (outside the other lanes' files).

Other lanes now: live-look (B67; `GameSettings`, `Looks`, every remaster feature's look switch), hidden-power (B69;
native frame pacing, `BackgroundPower.cs`), atel-view (B68; `Runtime/Debug/AtelView/`), click-to-move (B70;
`GameInput.cs`, `Runtime/Field/`), room-warp (B66, review; `Runtime/Debug/RoomGraph/`), falling-water (R10;
`Runtime/Look/FallingWater/`). A fix in a remaster feature's own file is fine when it doesn't touch the look switch;
merge `ffxu-dev` often (B67 touches those files' switch code).

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save.

## When done

Write `.scratch/frame-audit/REPORT.md` in the worktree: the tables (both looks, every scene, two repeats), the
cost-by-feature table, each fix with its numbers, the follow-ups ranked, the checks with their numbers. Commit on
`lane/frame-audit`.
