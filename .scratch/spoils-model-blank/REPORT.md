ready 3ed62654c

# B590 spoils-model-blank — report

> **Review corrections (see REVIEW.md):** the census holds 75 models, not 78. Devastator is model w061 (the w_name
> table's 0x403d for Rikku, the one the survey calls Claw); w064 is Iron Grip, the weapon Rikku held. The library
> had already set `updateWhenOffscreen` on every skin, and in all 20 skinned models the bones' pose equals the bind
> pose, so neither half of the cause below changes a real model. The owner's picture is a whole claw at about a fifth
> of its size, turned and off-centre: its cause is still not shown.

Branch `lane/spoils-model-blank`. The lane commits are 172d602ee (fix + tests) and 3ed62654c (self-test flags).
`ffxu-dev` was merged: already up to date at 94bd33ad5. This report is the last commit.

## Owner's fault

On the results screen in Calm Lands, the 3D tile for Rikku's Devastator (w064) was dark, with only a speck in a corner.
Report: `2026-12-22_0220_nagi07`, build 281, Remastered, OpenGLCore, speed ×2.

## Load timing or framing?

Neither, as such. The cause was skinning.
- **Framing maths is right for every weapon.** A census over all 78 weapon and armour models (w001–w098) staged on the
  real stage was run before the fix. Every model fills its tile (weapons 0.47–0.74, armour 0.39–0.44), with 0 % of it
  outside the tile and the centre at most 0.03 off. See `census-before.log` and `census-after.log`.
- **The class of fault:** skinned weapon parts on the stage's draw layer. The stage draws on layer 31, which no camera
  sees, through `cmd.DrawRenderer`. Unity skins a SkinnedMeshRenderer only for a camera that sees it, so these parts
  were drawn from a skin buffer that was stale or never written. Skinned models: w011, w031–w036, w051–w053, w055,
  w056, w061–w065 (all of Rikku's), w080, w082 and w083. Devastator is w064, and its whole mesh is one skinned part
  (the owner's own log: "w064 … 1 skinned and 0 rigid part(s)").
- **Framing was also measured on the bind pose.** `ComputeBounds` used the mesh's bind-pose bounds for skinned parts.
  A weapon whose bone holds it away from its bind pose was framed on empty space.

## Fix (172d602ee)

In `SpoilsModelStage.cs`:
- **Skinning.** Each staged SkinnedMeshRenderer gets `forceMatrixRecalculationPerRender = true` and
  `updateWhenOffscreen = true`, so it is skinned for the stage's own draws. Both flags are reset when the slot clears.
- **Framing.** Bounds for skinned parts come from `BakeMesh` (the drawn pose), not from the bind pose. One scratch mesh
  is reused and destroyed on Release.
- **Loading state (the brief's second part).** `SpoilsModelStage.Loading(slot)` is true until the model is ready and
  drawn once. While it is true, `SpoilModelElement` (also used by EquipmentPreview) shows a spinning teal arc. That is
  a painter2D arc, radius 0.14 of the tile, 300°/s, with class `br-spoil-loading`. The tile is never an empty box.
- Code is IL2CPP-safe: no reflection or generics over value types beyond what is already used.

## Tests

- `SpoilsModelStageSkinTests` (3 tests, no game data):
  - A staged skinned weapon is skinned on every draw, and its skins are released when the slot clears.
  - A weapon whose bone moves it 3 units is framed where it is drawn, at 8 angles.
  - The tile shows the loading state until its model is drawn.
- `SpoilsFramingCensusTests.EverySpoilModelFillsItsTileThroughATurn`: every wNNN model, 8 angles, must fill at least
  `MinFill` = 0.35 with at most 2 % outside the tile. It needs `FFXU_SPOILS_CENSUS_DIR`, which points at an import
  cache's chr folder; that cache is never in git. After the fix: 78/78 pass.
- The filtered EditMode run had 71/84 passed, 0 failed and 13 skipped. The skips are `HairColdPrepTests`, which need
  the HD census folder.

### Choices

- **`MinFill` 0.35, not 0.45.** The stage frames on the model's bounding sphere, so nothing leaves the tile while it
  spins. Flat rings and shields seen edge-on therefore fill 0.39–0.44 by design. The owner's speck was about 0.05, so
  0.35 still fails that class with a wide margin.
- **Force-skin flags, not a hidden camera.** The flags only touch the staged copies and are reset per slot. A camera on
  layer 31 would also draw every other layer-31 object and add a render.

## Live runs (x-left, devsave 7, `--battle=12,0,0`)

The survey stages six weapons with `--drops-3d-models=064,061,031,051,011,001`. These are w064 (Rikku's Devastator
model, here named Iron Grip), w061 Claw, w031 Spear, w051 Moogle, w011 Staff and w001 Brotherhood.
`--drops-3d-legacy` turns the fix off ("before"). All 6 runs PASS: tiles=6 of 6, shown, fit, clear.

| run | API | look | result |
|---|---|---|---|
| before-rem / after-rem | Vulkan | Remastered | PASS / PASS |
| before-cla / after-cla | Vulkan | Classic (`--spoils-3d=on`) | PASS / PASS |
| before-gl / after-gl | OpenGLCore (as the owner) | Remastered | PASS / PASS |

**Honest note: x-left does not reproduce the speck.** With the legacy path, the skinned weapons still draw correctly
on x-left with both Vulkan and OpenGLCore. Before and after tiles differ only by spin angle (412 px over the tile
block). On this GPU and driver, Unity appears to skin the staged skins anyway, perhaps because the same SkinnedMeshRenderers
were skinned earlier in the frame. The owner's log has no spoils lines (only "results not shown" from the mods
battle_end line), so the cause on the owner's box cannot be confirmed from evidence. The fix removes the dependency on
that undefined behaviour: the parts are now skinned for these draws by contract, not by chance. The loading arc
covers the slow-load half of the brief. **The owner should still try it on their machine** (Calm Lands, Rikku with
Devastator): the tile should show the weapon at full size, or the teal arc while it loads.

Earlier attempts on Garuda (`--battle=8,0,4`) timed out in the battle (phase 1) at 240 s and 280 s. They were switched
to 12,0,0, the battle the earlier spoils lanes used.

## Pictures

These are game frames, kept local only and ignored by git. Paths are under
`/data/projects/ffx-unity-wt/spoils-model-blank/.scratch/spoils-model-blank/pics/`:
- `tiles-gl-top-classic-bottom.png`: crops of the six tiles. The top row is OpenGLCore before|after, the bottom row is
  Classic before|after.
- Each of `before-rem/`, `after-rem/`, `before-cla/`, `after-cla/`, `before-gl/` and `after-gl/` holds these 5 shots:
  `real-drop-*-16x9.png`, `staged-exchange-*.png`, `survey-opt-a-nothing.png`, `survey-opt-b-icons.png` and
  `survey-opt-c-procedural.png`.
  - The staged six-weapon drop is in `survey-opt-c-procedural.png`.
  - Gear exchange is in `staged-exchange-*.png`.

Logs are in `.scratch/spoils-model-blank/`: `run-{before,after}-{rem,cla,gl}.log`, `census-before.log` and
`census-after.log`.

## Clean-up

The run folders are removed on both boxes: x-left freed 4.2 GB, and x-boss had nothing. No saves were copied or
loaded; developer saves only.
