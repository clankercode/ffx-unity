ready ea8fc5c13
# B253 weapon-flames — report

Branch `lane/weapon-flames`. It contains ba304bf67 (the sheet), a4d13d9fb (a merge of ffxu-dev 723c14cc3) and ea8fc5c13 (wider steep-blade column).
The diff against 723c14cc3 is 15 files, +569/-23.

## Cause
B178 drew a burning blade as a row of up to 4 separate upright campfire plumes, spaced along the blade.
- Each plume stood straight up from its own base.
- The fire therefore showed as spaced cones rather than as fire running along the edge.
- The plumes ignored the swing.
- They were orange, not the hue of the game's own sprite.

The TorchBob census of ffxu-dev shows this: 4 "flame base" rows per blade, r 1.10, h 2.10/2.72.

## Changes
- **One sheet per blade.** `WeaponFireTracker.cs:405`: when the style is Sheet, a blade emits one FireSource.
  - `BladeSheet=true`.
  - `BladeHalf` is the blade's world half-vector.
  - `Lean` is a swing trail (`StepLean`).
  - The colour is the classic sprite's hue at `SheetTint` 0.3 (`:65`).
  - Height comes from `SheetHeight` (`:519`) and tongue width from `SheetTongueWidth`.
- **Drawing.** `FireReplacement.cs:769` `BuildBladeSheet`, called from `:638`, draws:
  - two camera-facing sheet quads along the blade, shader kinds 3 (outer) and 4 (inner);
  - embers.
  - `FrameDt` (`:442`) feeds the lean.
  - Nothing is allocated.
- **Shader.** `FfxuRemasterFire.shader:217` `SheetFrame` and `:231` `EvalSheet`.
  - Tongues lick up from the edge and are continuous from grip to tip.
  - Their tops move with lean×h².
  - The light matches the room's other Remastered fire: same FireRamp and brightness/warmth scales as B131/B161.
  - ea8fc5c13: a steep blade gets tongues up to 1.9× wider plus a soft hug glow, so it burns as a column rather than a thin strip.
- **Two looks.** `FireLook.cs:74` `BladeStyle`: `Sheet` (the default) or `Plumes` (B178, kept for comparison).
  - Command line: `--blade-fire-style=sheet|plumes` (docs/dev-tools.md:402).
  - Lua: `ffxu.fire.tune{blade_style=...}` and `ffxu.fire.state().blade_style` (`ModHost.Api5.cs:78`, `:122`; docs/modding.md:347-356).
  - Reset on mod unload: `FireLook.cs:120`.
- **Classic is untouched.** Sprites, colour and timing are the game's, because FireLook.On is false under Classic.
- **Gear and enemies.** Compact gear (Lulu's dolls, Wakka's ball) keeps its single plume. The tracker is shared, so every blade with fire gets the sheet, enemy weapons included ("fix the class").
- **Census.** `TorchBobSelfTest.cs` gains sheet rows and the `--torch-bob-weapon-cost=S` off/on windows.

Census after the change: sheet rows r 0.68, h 2.38; fire outside the weapon 0.12 and 0.00.

## Proof (stills I read)
All files are in `.scratch/weapon-flames/pics/`.

| Still | Shows |
|---|---|
| shots-before-1805-grid.png, shots-before-1805-crop.png | ffxu-dev: 4 cones on Auron's blade |
| shots-after-sheet-crop.png | one sheet along the blade, idle |
| auron-zoom-before-after.png, auron-sheet-zoom4.png | zoom, before/after |
| auron-before-plumes-sheet.png | before, Plumes option, Sheet option (the two looks side by side) |
| od-before-rem-grid.png, od-before-rem-grid2.png | Bushido attack, before |
| od-after-rem-grid2.png | Bushido attack, after: the sheet follows and trails the swing |
| od-closeup-before-after.png, od-closeup-v1-v2.png | close-up; v1 thin strip on steep blade → v2 column (ea8fc5c13) |
| od-classic-closeup.png | Classic, after: the game's sprites, unchanged |

Clips (60 fps, 3 s) are in `.scratch/weapon-flames/`:
- `clip-od-before-rem.mp4`
- `clip-od-after2-rem.mp4`
- `clip-od-after-cla.mp4`

## Tests (FireScreenTests.cs)
| Test | Fails when |
|---|---|
| ABladeBurnsAsOneSheetFromGripToTip (:1054) | a blade gives more than one source, or the sheet doesn't reach grip and tip |
| TheSheetFollowsTheBladeEveryFrame (:1085) | the sheet lags or holds the old blade pose |
| TheSheetTrailsTheSwingAndStandsUpAgainWhenStill (:1101) | there is no lean on a swing, or the lean doesn't decay at rest |
| TheSheetTakesTheClassicSpritesHue (:1136) | the hue isn't 30 % towards the sprite's colour |
| ASheetBuildsTwoSheetQuadsAndEmbersWithoutAllocating (:1166) | the vertex count ≠ 4·(2+6), it isn't cheaper than plumes, or >0 B over 20 rebuilds |
| 6 B178 tests pinned to `Plumes` | the plume look regresses |
| ModdingTests `blade_style` | tune/state/reset of the style breaks |

## Checks
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|Modding"`: 197/197 passed, 0 failed.
- `tools/xleft.sh sweep 7 15 27`: 3/3 exact map/update matches. Mean RGB difference was 6.918 median and 9.225 worst.
- GC: 0 B per frame, pinned by the :1166 test.

Cost: x-left, battle 18,0,1, Auron with Firestrike, `--exclusive`, 20 s windows. Same HEAD; Plumes is the ffxu-dev drawing.

| on-window (one burning weapon) | main work mean / p95 / p99 | render mean / p95 / p99 | GPU mean / p95 / p99 |
|---|---|---|---|
| Plumes (ffxu-dev look), max-flames 9 | 3.240 / 4.841 / 5.843 | 1.424 / 1.861 / 2.033 | 3.078 / 4.198 / 4.441 |
| Sheet, max-flames 3 | 3.240 / 4.845 / 5.890 | 1.416 / 1.863 / 2.023 | 3.088 / 4.209 / 4.575 |
| Δ | +0.000 / +0.004 / +0.047 | −0.008 / +0.002 / −0.010 | +0.010 / +0.011 / +0.134 |

GPU during each run:
- Plumes: "others 0.5% on average, 1.1% at most …; GPU busy 60% on average; box CPU busy 21% on average, 28% at most".
- Sheet: "others 0.5% on average, 1.2% at most …; GPU busy 60% on average; box CPU busy 21% on average, 29% at most".

The means are within 0.01 ms. GPU p99 is +0.13 ms, about the size of the off-window drift between runs: the GPU off means were 3.078 and 3.125.

## Owner check
- **What:** Auron's Firestrike burns as one sheet of fire along the whole blade. It licks up from the edge and trails the swing; Classic shows the game's sprites unchanged.
- **Where:** devsave 32, `--battle=18,0,5` (or `18,0,2`). Watch Auron idle, then use Bushido Overdrive. Toggle Classic/Remastered with F7.
- **Compare:** run `ffxu.fire.tune{blade_style="plumes"}` in Lua, or start with `--blade-fire-style=plumes`, to see B178's plumes. Use `"sheet"` to go back.
