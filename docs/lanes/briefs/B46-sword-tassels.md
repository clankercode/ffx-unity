# Lane B46 `sword-tassels`: the Brotherhood's tassels glitch in a cutscene (owner's save 46)

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

The owner, 2026-12-05 evening: "the tassles on brotherhood sword bug out a bit. load save 46 for cutscene, bug is shown
within first 15 seconds or so."

## The owner's save (read-only)

- The save: the main tree's `.scratch/owner-2026-12-05/tassels-46/ffx_046-brotherhood-tassels` (an FFXU save, 26880
  bytes). It loads into a cutscene; the glitch shows within about the first 15 s.
- Copy it into your lane's run folder and load it with `--loadpack=<copy>`. Never write to the original. Delete every
  copy (x-left and x-boss) when you're done.

## What FFXU does now (read it first)

- **Weapons** are their own actors (`kind` 4) bound to a holder's element (`Actor.Parent`, `Actor.ParentBone`);
  `StateView3D.cs` places them (about line 987: where the game has the holder's element in the world).
- **Secondary bones** (hair, tassels, sleeve tips) are computed by the game's `Ch_CalcMiddle` once per main loop;
  `StateView3D.BoneDriver` keeps a bone's rest pose when the snapshot leaves it unposed. Lane B17 (`character-pose`,
  landed 6651139; brief and `.scratch/landed/character-pose/`) fixed hair and tassels at wrong angles.
- **Cloth** is the game's own simulation drawn by `Runtime/Effects/ClothView.cs` (from gd-ffx): a piece unmatched in a
  frame falls back to the mesh's rest shape.
- **Blending:** characters' roots and bones and cloth blend between the game's two newest updates with
  `GameStateView.Alpha` (lane B36 `smooth-3d`, landed f37d6e6); cuts and warps cut.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Reproduce and describe.** Load the save on x-left (windowed) and record the first 20 s as a 60 fps clip (muted).
   Say what "bugs out" is, frame by frame: tassels snapping to a rest pose, flipping, stretching, jittering between
   two poses, lagging the sword, or popping at a camera cut. Find which mechanism drives the tassels (secondary bones,
   cloth, or the weapon actor's own bones) and log, for the frames where it goes wrong, what the snapshot gives for
   those elements (identity, missing, out of range, a cloth piece unmatched).
2. **Compare with the game.** Reason from ffx-rust (`upstream/ffx-rust/crates/`, read-only) and the snapshot's
   values: is the glitch the game's own (then say so and stop) or FFXU's drawing? `--selftest-pose` with
   `--loadpack` and `--pose-watch=S` logs what the snapshot gives each model (`docs/dev-tools.md`).
3. **Fix FFXU's side.** The smallest change in the mechanism you found (for example: blend or hold a bone the
   snapshot drops for a frame, match the cloth piece across the swap, keep weapon-bound bones under the weapon's own
   parent). Cuts and warps must still cut. Add an EditMode test for the rule you changed.
4. **Check it.** The same 20 s clip after the fix, and a still where it went wrong, before and after.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-pose --devsave=7` still passes.
- Gates: `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed); native tests and clippy if native
  changed.

## Files you own

- `StateView3D.cs`'s `BoneDriver` and the weapon placement, `Runtime/Effects/ClothView.cs`, and their tests.
- Other lanes now: always-1x (`Runtime/Effects/EffectDrawView*`, `AlwaysAtOne.cs`), third-person-view
  (`Runtime/Cameras/`), resume-control (`MovieView.cs`, the load path), foliage (`Runtime/Look/Foliage/`), upscalers
  (`Runtime/Look/Upscale/`), the shadows review (`Runtime/Look/Shadows/`, `ClassicLibrary.cs` shadow lines). Don't
  edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/sword-tassels/REPORT.md` in the worktree: what the glitch is and its cause, game or FFXU, the fix,
the clips and stills (paths), the checks with their numbers, and anything left. Commit on `lane/sword-tassels`.
