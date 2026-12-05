# Lane B51 `room-aspect`: 3D models line up with the painted rooms at any window shape

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). An agy lane. It is the 2D-room part of
lane B11 (`docs/lanes/briefs/B11-viewport.md`, never started), and nothing else from B11.

## Why

The owner, 2026-12-05 21:25: "3d doors in rooms that are prerendered bg are not aligned at aspect ratios other than
16:9", with a picture from their save 62: the S.S. Liki's cabin door (a 3D model) stands left of the painted doorway
it belongs in. Their window was 2989×1343 (about 2.23:1).

## The owner's save (read-only)

- `.scratch/owner-2026-12-05/door-aspect-62/` in the main tree: the save `ffx_062-liki-door` (an FFXU save, the S.S.
  Liki, `slik`), the owner's `Player-owner.log` and their picture `owner-shot.png`.
- Copy the save into your run folder and load it with `--loadpack=<copy>`. Never write to the original. Delete every
  copy (x-left and x-boss) when you're done.

## What FFXU does now (read it first)

- **The painted layers** are placed straight in clip space by `ClassicSurface.hlsl`'s `FFX_LAYER` vertex block
  (about line 65): x runs -1..1 across the window whatever its shape, with the window values `MapLayers.Tick` sets
  (`_ffx_layer_window`: pan, the 4/3 squeeze, the shift). So the painting stretches to the window's width.
- **The 3D models** use the camera's projection, `StateView3D.cs` about line 166: the game's vertical field of view,
  and a width of `h * _camera.aspect` (Hor+). The two agree only when the window is 16:9, the PC game's shape. At
  2.23:1 the painting is stretched about 25% wider than the room's 3D, so the door drifts from its doorway.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **One rule for both.** Map the painted layers with the same horizontal scale as the 3D projection: the painting
   keeps its own shape (16:9 at the PC game's framing; confirm it), centred, with x scaled by
   `paintingAspect / windowAspect` (passed in `_ffx_layer_window` or a new global from `MapLayers.Tick`). At 16:9 the
   factor is exactly 1, so nothing changes there.
   - Narrower than the painting (down to 4:3): the painting's sides are cropped, as the 3D is. Below 4:3 is B11's
     Vert- rule: leave it as it is and say what it looks like.
   - Wider than the painting: the painting ends before the window's sides. Fill the sides, never hard black: the
     simplest good fill is the painting's edge columns stretched outwards, blurred and darkened (B11's words: "an
     extended, blurred and darkened continuation of the edge columns, or an ambient gradient"). Cheap: one pass, or
     clamp-sampling in the layer shader. 3D characters may walk over the fill; that's fine.
   - Classic and Remastered both. Screen effects (fades, filters) still cover the whole window (lane always-1x owns
     `Runtime/Effects/`: don't edit it; say if anything there needs the same factor).
2. **The camera's own screen shift** (`c.Shift`, the ship's sway, the pan) must move the painting and the 3D
   together at every shape: check it on the Liki while it sways.
3. **An EditMode test** for the mapping maths: a painted point and the matching 3D point land on the same pixel at
   4:3, 16:9 and 2.23:1.

## Check (quick: the owner wants small fixes checked quickly)

- Pictures on save 62 (the Liki door) at `--size 1280x960` (4:3), `1280x720` (16:9) and `2989x1343` (the owner's), on
  x-left: the door sits in its painted doorway in all three, and the sides at 2.23:1 are filled. One more 2D room
  (any developer save's painted room, say which) at 2.23:1.
- `tools/unity.sh check`; `tools/unity.sh test` (EditMode, 0 failed). No sweep: at 16:9 the factor is 1.

## Files you own

- `ClassicSurface.hlsl`'s `FFX_LAYER` vertex block only (lane third-person-view owns the see-through block at the top
  of `Frag`; don't touch it), `MapLayers.cs`'s window values, the side fill, tests.
- Don't edit `StateView3D.cs` (lane sword-tassels) unless the 3D side truly has to change; ask the lead first.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/room-aspect/REPORT.md` in the worktree: the rule and the numbers, the pictures (paths), the checks with
their numbers, what happens below 4:3, and anything left. Commit on `lane/room-aspect`.
