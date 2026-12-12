# B246 hair-cold-prep: the rebuilt hair's first load leaves the main thread (B245 follow-up (a))

B245 `hair-rebuild` (landed f105f6f9e) rebuilds the Remastered hair of HD Yuna, Rikku and Kimahri (c102/c107/c104)
and their battle models (c002/c007/c004) at load. The first preparation of each model runs on the main thread and is
cached after. Its review measured these cache misses as main-thread work (fresh x-boss player, devsave 52):

| model | field (draped, smooth) | F7 switch | battle 34 |
|---|---|---|---|
| c102 HD Yuna | 112.9 ms | 107.1 ms | |
| c107 HD Rikku | 57.7 ms | 48.3 ms | |
| c104 HD Kimahri | 8.8 ms | 6.3 ms | |
| c002 / c007 / c004 | 12.6 / 18.4 / 3.6 ms | 13.4 / 5.9 / 15.1 ms | 19.3 / 9.9 / 6.0 ms |

They cover acquisition, topology, Unity mesh construction and pin analysis through the cache insert. A 113 ms frame
is a visible hitch on a room load, an F7 press or a battle start.

## Goal

No frame on the main thread spends more than about 2 ms on hair preparation, for any of the six models, in all three
cases: first room load, F7 Classic → Remastered, battle start. The look is the same as now, mesh for mesh.

## Do

1. **Measure first.** Split the cache miss into its parts (acquisition, topology, `HairSurface` rebuild, Unity
   `Mesh` construction, pin analysis, insert), per model, with the existing timing seams (`--selftest-hair-cost`,
   `--hair-cost-split`; `docs/dev-tools.md`). Write the table in `.scratch/hair-cold-prep/PLAN.md`.
2. **Move the work.** Everything that is pure CPU work on arrays goes to a worker (`Task.Run` or a Burst job, as the
   cloth does), started as soon as the model's data is known (room load, prefetch, or before the battle swap). Only
   the Unity `Mesh` upload stays on the main thread, and it is cheap (`Mesh.SetVertexBufferData`/`MeshData` APIs). Until
   the result is ready, the actor keeps the mesh it would have had before (the plain HD mesh, no hair rebuild), then
   swaps on a frame boundary without a pop of position or a swing (the swap snaps, as a cut does).
   Also prewarm: when a party model is known to be needed (the party's members on room load; the battle party before
   the battle), prepare it before it is drawn, so the fallback is rarely seen.
3. **Fix the class.** The same path serves every model `HairSurface` rebuilds, field and battle, and the F7 switch.
   Concurrency: two requests for one model share one preparation; a room change or quit while one is running neither
   leaks nor crashes; the cache stays bounded.
4. **Tests (EditMode),** each failing with its rule broken:
   - the prepared mesh from the worker path equals the old synchronous one (positions, normals, UVs, weights, pins);
   - a request while one is running does not start a second;
   - the main thread does no preparation step (a counter or a seam the test checks).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Hair|Pose|Cloth|HdFaces|ModelDetail"`.
- Live on x-boss (hidden) or x-left: the same three cases as the table above (fresh player, devsave 52; F7 both ways;
  `--battle=34,0,0 --party=01060300020405ff`). Give the worst main-thread frame and the hair-prep main-thread time
  per model, before and after.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-cold-prep tools/xleft.sh sweep 7 15 27` stays exact.
- Per frame: 0 B GC once prepared; the driver's cost (0.086 ms for six actors) unchanged.

## Rules

- Read `docs/lanes/RULES.md` (the frame-time rule, "fix the class", "IL2CPP-safe code", "test only what you
  touched") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first. Read
  `.scratch/landed/hair-rebuild/REPORT.md` and `REVIEW.md` in the main tree.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair-cold-prep`. Developer
  saves only. Never use `~/.config/unity3d/`. `--exclusive` runs last at most 300 s and are windowed only. Never
  touch windows on this machine's desktop.
- **Images:** don't open or read images. Judge from numbers. If a picture is needed, write its path in the report
  and the lead will look.
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded.
- **Game data:** nothing derived from the game goes into git; logs stay in `.scratch/hair-cold-prep/`. The game
  folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time. Check `free -g` first, and wait while it shows under 10 GB.
- **Commits:** restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit, with no attribution.
  Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/hair-cold-prep/REPORT.md` (at most about 400 words, plus tables): line 1 `ready <sha>` (or
   `blocked <sha>`); each change (file:line); the before/after table; the tests and how each fails when its rule is
   broken; the checks with numbers; an owner-check text if there is something to see.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes (`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`).
4. Stop, and reply with line 1 of REPORT.md.
