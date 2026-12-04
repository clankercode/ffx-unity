# Lane B19 `room-animations`: the rooms' own animations run, and candles don't flicker at high fps

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-04, build 011, Besaid temple:
> "some animations like those of the wall in the besaid cloister of trials are not triggered/run at all."
>
> "some fire animations, like the candles in room 146, flicker annoyingly at high fps."

## What the lead found

- **Corrected by the lane (2026-12-04):** the Cloister of Trials is **`bsyt01`** ("Besaid - Trials", map 122), a 3D
  room; its wall is script-moved map parts and draw groups (they slide when a glyph is used), and it has no texture
  animation file. `bsyt04` is the Nuns' Chamber (147) and **`bsyt03`** the Monks' Chamber (146, the candle room; the
  owner's log: `TK:Init Scene:146` then `/map/bsyt/bsyt03/`).
- **Texture animations are still a real gap:** 146 of 196 map files have a multi-frame `textureAnimation.ags`
  (2D: kami01, guad01, hiku21-30...; 3D: bsil00, lchb*, kino*...); bsyt03's and bsyt04's have one frame each.
  FFXU's `MapLayers.cs` never plays them. The game steps each layer's frame per tick in the field code, so playing
  them exactly needs a small native read (approved: a new module in ffx-unity-core and one ABI call).
- **The candle flicker** at high fps: find whether the candles are 2D layers, effects (`EffectView`,
  `EffectDrawView`) or field objects, and why they flicker only above 30 fps. Likely causes: drawn on game updates
  and hidden on interpolated frames, an animation frame index interpolated between unrelated frames, or a
  per-frame random scale. The fix keeps the game's own look at 30 fps and is steady at 60-240 fps.

## What to build

1. **Texture animations in 2D rooms**, and in 3D rooms if they have them too (count which maps have
   `textureAnimation.ags`):
   - import them (`native/ffx-import`: the animation set's tracks, for the layer and material they drive), into the
     map's glTF extras or a side file, in the import cache like the rest;
   - play them in `MapLayers` (and `StateView3D` for 3D rooms) on the game's clock: paused with the game, scaled with
     the game's speed, started and stopped when the game's script does (find the trigger: a map object's state, a
     script call, or always running).
2. **The candles**: steady at high fps, the same as the game at 30 fps.
3. **Cost:** no allocation per frame; nothing done in rooms without animations.

## Checks

- **The cloister** (`bsyt01`): a developer save or `--loadpack` in the cloister (say which). Frames over a few
  seconds that show the wall's animation moving as in the game (compare with the reference oracle's frames if
  available, `.scratch/refs`, or the game's own behaviour described in ffx-rust's docs).
- **Room 146** (`bsyt03`): frames at 30 and 144 fps (`--fx-fps`-style cap or `Application.targetFrameRate`); the
  candles' brightness per frame plotted or listed, with no frame-to-frame flicker beyond the game's own flame
  animation.
- **No regression:** the sweep no worse on the saves your change can touch (RULES: no full sweep without asking),
  Classic and Remastered.
- **Real GPU:** one visible run on x-left (`tools/xleft.sh`) in each room.
- Native tests for the import, EditMode tests, a Linux build, the privacy check.

## Files

- **You own:** `MapLayers.cs`, the texture animation import in `native/ffx-import` (a new module), and their tests.
- **Small, named changes allowed in:** `StateView3D.cs` (3D rooms' texture animations), the effects' draw for the
  candles (coordinate with lanes R1 fx-remaster and B15 classic-fidelity, who work in `Effects/`).

Commit in your worktree, `lane(room-animations): ...`. When a slice is green, ask the lead to land it. Report at
most 400 words.
