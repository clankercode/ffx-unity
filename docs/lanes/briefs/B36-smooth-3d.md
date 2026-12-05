# Lane B36 `smooth-3d`: every animated 3D thing moves smoothly between the game's updates

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05, after seeing Baaj's falling rocks (their save 30) move in 30 fps steps: "Please note that
*ALL* 3d animations like that should be converted / handled in a proper modern way." The goal is >100 fps that
looks it. Anything that visibly steps at the game's 30 Hz update reads as a port, not a remaster.

`docs/lanes/BACKLOG.md`, Effects: "Every 3D animation smooth, never stepping at the game's 30 Hz", and World and
movies: "3D objects animate in steps too".

## What FFXU already does (read it, don't redo it)

- **Characters** are blended between the game's two newest updates: `StateView3D.cs` (bones, `Pose.Interpolate`),
  with `GameStateView.Interpolates` deciding when not to (a cut, a warp over 50 units or 120 degrees in one
  update, scaled by `Span` above ×1).
- **Map objects** (`s.Objects`, `StateView3D.cs` around line 660) blend their matrix and their morph, with a looser
  warp limit (`WarpDistance * 4 * view.Span`).
- **Effects** (`Effects/EffectBlend.cs`, lane B27 game-frames, 53bca66) blend vertex positions and colours between
  two captures, but **only above ×1**. `EffectBlend.Begin` resets at ×1 ("at 1× nothing is blended"). At ×1 every
  effect mesh therefore steps at 30 Hz.
- `GameStateView.Alpha` is the blend weight between the two newest updates; `Span` is the game ticks between them.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Find every stepping path.** Owner save 30 (`.scratch/owner-2026-12-05/baaj-underwater/ffx_030-baaj-underwater`,
   main tree, read-only; copy it to your lane's x-left folder, `--loadpack`, delete the copy after) reaches the
   Sahagin scene in Baaj Temple after a short walk forward. The rocks fall just before it. Find out what the rocks are
   in FFXU's terms: a map object, an effect, a character (a `chr` model), a scene mesh moved by the room's script,
   or something else. Then list every path that draws a game-animated mesh from the newest update only:
   - effects at ×1;
   - scene meshes moved by script;
   - room animations (`MapLayers`, B19);
   - cloth (`ClothView`);
   - pyreflies;
   - ragdoll anchors;
   - anything else.
   Measure the stepping with a 60 fps clip at ×1 (per-frame motion of the thing: equal moves every frame = smooth,
   a move every second frame = stepping). Write the list into the report before fixing.
2. **Blend them, ×1 included.** Each path blends between the game's two newest updates with `GameStateView.Alpha`,
   the way the characters and map objects already do. Cuts and warps still cut (no smear across a cut, a teleport
   or a room change). For effects, turn B27's blend on at ×1 too. Check what B27's review said about ×1 (the
   cursor and `Span` must not step at ×1; `.scratch/landed/game-frames/README.md`), and keep its rule: UVs and
   texture frames are never blended. Mind the cost: B27 measured +0.005 ms at ×1 with the blend off. Measure it
   with the blend on at ×1.
3. **Live on the test box.**
   - Save 30: the falling rocks and the Sahagin scene at ×1, ×2 and ×4, each a 60 fps clip, before and after
     (`--no-smooth-3d` or a similar flag brings the old drawing back for the before clip).
   - Besaid's battle (developer save 7, battle 6) at ×1 for effects.
   - One room with map objects or room animations, from `tools/sweep.py`'s list.
   - Contact sheets of the per-frame motion.
4. **Classic look:** blending is about motion, not looks, so it applies in both, unless something in Classic is
   meant to step. Say which and why.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1. Blending changes drawn pixels, not the game's updates; if the
  sweep's picture check compares a mid-update frame, say how you kept it comparable.
- Cost: exclusive run (`--exclusive`, at most 300 s), ×1 and ×4 at 60 fps, on minus off. Small is fine; report it.
- Gates: `tools/native.sh test` and `tools/native.sh clippy` (if native changed), `tools/unity.sh check`,
  `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

`Runtime/Effects/EffectBlend.cs` and its callers in `EffectDrawView*.cs` (the ×1 rule), the blending parts of
`Runtime/StateView3D.cs` and whatever other draw path step 1 finds, plus your tests and a self-test if you add one.
`GameStateView.cs`: read it; change `Alpha`/`Span` only if a path needs it, and keep characters exactly as they are.
Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/smooth-3d`, then message the lead "ready smooth-3d <sha>" with the list of stepping paths you found,
what each now does, the before and after clips and sheets (paths), the checks with their numbers, and the cost.
