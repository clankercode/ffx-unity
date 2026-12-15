ready 4764a025f

# B426 menu-models-sharp

Written by the Opus finisher/reviewer from the agy lane's logs (d68f70abb), plus its review fixes (see REVIEW.md).

## Cause, with evidence

1. **Soft models: the atlas was small and upscaled.**
   - `EnsureTargets` sized each cell at `clamp(Screen.height * 0.48, 220, 520)`.
   - The focused model draws about 600 px tall at the owner's 2643x1347 (UI 85%), and 693 px card / about 720 px
     focused at 1440p 85% (`card0=259x693`, `logs/before-1440p-first.log`).
   - So every model was bilinearly upscaled 1.2-1.4x. A half-texel UV inset in `Uv()` and unsnapped quad edges
     blurred it further.
   - Compare `crops/before/1440p-first-tidus.png` with `crops/after-v2/1440p-last-tidus.png`.
2. **Tidus turned away: foreshortening yaw.**
   - B382's `EnsureCellExtent` turned a member 48-72 deg inward when gear crossed a screen edge.
   - Only Tidus's Brotherhood does that, in slot 0 or slot 6. `CharacterYawOffset("c001") = -8` added to it.
   - Owner screenshot 0051 shows him three-quarter turned in slot 0.

## Fixes

- d68f70abb (agy lane):
  - Atlas cells are sized from the drawn physical height (`SetDesiredCellHeight`, `PickerFraming.CellHeight`, capped
    at 1600 px and maxTextureSize).
  - One-cell 4x MSAA canvas, resolved cell by cell into an RGBA8 sRGB atlas.
  - Exact cell UVs, and quads snapped to physical pixels.
  - Yaw search removed and `CharacterYawOffset` set to 0. Long gear fits by `FitScreenScale` pull-back (feet anchored)
    plus the off-axis shift.
  - Aura scaled to the pulled-back body.
  - Lineup height capped at `cardWidth * 1.75`.
- 979d3f58d and 4764a025f (review):
  - The 1.75 cap is replaced by a height from the members' measured body+gear spans (`GearFitModelHeight`).
  - Each member may be pulled back up to 1.25x before the lineup shortens.

## Tests that failed first

- `logs/editmode-red.xml` 0/2: `AtlasCellHeightMeetsOrExceedsDrawnSizeAt2394By1347` and
  `TidusYawIsWithinOtherMembersRangeInEverySlot`.
- `review/red-lineup.xml` 0/1: `LineupHeightComesFromMeasuredGearNotAFixedCardAspect` (expected 618, was 453).

## Checks

- `tools/unity.sh check`: `FFXU compile ok` after the merge and after each fix.
- `tools/unity.sh test EditMode "PartyPicker|FieldMenu|Formation|Portrait|MenuModels|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  219/219 after the merge, 220/220 at 4764a025f (`review/test-fix2.xml`).
- Picker self-tests at 4764a025f (x-boss, devsave 109, `--picker-all-cards`, both looks): PASS at 1440p 85% with Tidus
  first and last, at 1080p and at 3440x1440. log-scan: 0 errors (`review/f-*.log`).
- Sweep `7 15 27`: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.366 (`review/f-sweep.log`).
- `python3 -I tools/check-privacy.py`: clean.

## Cost (x-left, exclusive, 1920x1080, Vulkan, `--picker-cost=5`; mean ms)

| | before | lane d68f70abb | review 4764a025f |
|---|---|---|---|
| open main-work | 15.41 | 15.78 | 15.52 |
| open picker-own | 0.94 | 0.92 | 0.93 |
| open render / GPU | 6.39 / 6.96 | 6.59 / 7.14 | 6.41 / 7.03 |
| shut main-work | 3.40 | 3.57 | 3.41 |

- GPU others were under 1% in all three runs. Box CPU: 20%, 27% and 19%.
- GL at the lane's head: 15.32 to 15.54 ms main-work, picker-own 0.96 to 0.97.
- GL at the review head was contended (others 10% of the GPU, box CPU 58%) and is not cited.

## Memory (picker targets, computed from logged sizes)

- Before: about 164 MB at 1080p and at 1440p (8-cell RGBA16F canvas with 4x MSAA and depth, plus the atlas).
- After: 22 MB at 1080p (Tidus first: 17 MB), 40-69 MB at 1440p, 64 MB at 21:9.

## Pictures

See REVIEW.md.

## Left in .scratch/menu-models-sharp

logs/, shots/, crops/, owner-crops/, review/ (cited evidence) and measure_sharpness.py. Both boxes are cleaned.
