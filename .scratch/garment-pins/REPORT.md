ready 961275e2b

# B247 garment-pins: report

Lane `lane/garment-pins` (code 5395a7004, b85355d2e; ffxu-dev merged, 961275e2b). Remastered look only.
Cause, with the measurements, is in `.scratch/garment-pins/PLAN.md`. I did not open any picture.

## Cause

1. **Kimahri's loincloth on his knees (picker).** The party picker stages the game model `c004` with no cloth driver,
   so the loincloth is drawn by its skin. The exporter binds its free vertices to the legs they hang over: 44 of 48
   are dominated by a lower-leg bone. Nothing else moves them, so the hem follows the knees.
2. **Yuna's skirt torn at the back (field).** The HD skirts are sewn to the dress along pin lines that are not where
   the PS2 pins are (farthest HD pin from a PS2 pin 1.16 bind units at the back). The B158 transfer drives every HD
   vertex point for point from the PS2 sheet and ignores the HD pins, so 10 of 11 distinct back pins and 12 of 12
   front pins (all over simulated PS2 triangles) are drawn off the dress.

## Changes

| file:line | what |
|---|---|
| `Runtime/Effects/GarmentSkin.cs:43` | `LegDepth`: 0 off the legs, 1 a thigh, 2 under one (thighs from the rig map) |
| `GarmentSkin.cs:91` | `Deeper(vertex, pin)`: more weight under a thigh, or a deeper blend, than the pin |
| `GarmentSkin.cs:102` | `Hang`: a free vertex deeper than its marked pin gives its leg weight to that pin |
| `GarmentSkin.cs:179` | `OffLegs`: its own non-leg weight plus the pin's skin, four influences, sum 1 |
| `GarmentSkin.cs:223` | `PinHold`: 1 at a pin slot, one half one edge away |
| `Runtime/ClassicLibrary.cs:677`, `:910` | Remastered only: the garment mesh per asset, before the hair steps |
| `Runtime/Look/ModelDetail/HighDetailClothRetarget.cs:615` | each HD surface transfer gets `Hold` from its own pins |
| `Runtime/Effects/ClothView.cs` (`EvalSwappedSurface`) | `w' = w x (1 - hold)` |
| `UI/PartyPicker/PartyPickerStage.cs`, `SelfTests/PartyPickerSelfTest.cs` | `--picker-closeup`, `--picker-garments` |
| `SelfTests/PoseSelfTest.cs`, `Effects/GarmentAudit.cs` | `--pose-garments`: the audit of a cloth surface |
| `docs/dev-tools.md` | those flags and `--garment-old` (the look before this lane, for a before picture) |

Nothing was exposed to Lua: the work is mesh weights and a blend factor in the cloth transfer, fixed at load.

## Census (c001-c007, c101-c107, `PartyModelsHangFromTheirPinsCensus`)

Free cloth vertices that follow a leg deeper than their pin does: **914 before, 0 after**, 10 of 14 models had such
cloth (c001 34, c002 76, c003 134, c004 94, c006 12, c007 18, c101 48, c102 104, c103 278, c104 116; c005, c105,
c106, c107 none). After the fix `Hang` changes nothing more on any model. Full table: `PLAN.md`, `census-run.txt`.
Kept on a leg on purpose: cloth whose pins are on a thigh as deep as they are (Yuna's skirts 176 of 176).

In the player (`--pose-garments`, kami01, devsave 52), bind units:

| surface | pins off their skin before -> after | seam gap before -> after | edge stretch max before -> after |
|---|---|---|---|
| HD back skirt (c102 piece 214) | 0.12 -> 0.00 | 0.59 -> 0.62 | 1.52 -> 1.52 |
| HD front skirt (piece 114) | 0.17-0.19 -> 0.00 | 0.59 -> 0.62 | 1.20 -> 1.22 |
| HD Kimahri pieces 1-4 | 0.13-1.31 -> 0.00 | 0.09-1.31 -> 0.00 | 5.90-6.86 -> 2.61-3.14 |
| PS2 loincloth (c004 piece 4), picker | 0 -> 0 | 0.22 -> 0.09 | 3.83 -> 2.76 |

## Pictures (in `.scratch/garment-pins/shots/`; I did not look at them)

| what | before (`--garment-old`) | after |
|---|---|---|
| Yuna from behind, field | `before-yuna-back/closeup-c002-02-back.png` | same name in `after-yuna-back/` |
| Yuna, 60 fps clip (x-left) | `clip-before-yuna-back/` | `clip-after-yuna-back/` |
| Kimahri front, field | `before-kimahri-front/closeup-c004-02-front.png` | same name in `after-kimahri-front/` |
| Kimahri, 60 fps clip (x-left) | `clip-before-kimahri-front/` | `clip-after-kimahri-front/` |
| Picker, Kimahri's cell close (`01-…` to `08-…`, both looks) | `picker-before/` | `picker-after/` |
| Battle (devsave 7 `--battle=8,0,4`), whole frame only | `battle-before-*/watch-*.png` | `battle-after-*/watch-*.png` |

## Tests (`Tests/EditMode/ClothGarmentTests.cs`, 13)

Each fails when its rule is broken: `FreeClothVerticesHangFromTheirPinsNotTheLegs` and
`AKneeFollowsItsThighPinAndAThighNextToAThighPinIsKept` on the model's own weights
(`TheRuleFailsOnAModelThatKeepsTheLegWeights` shows that failure); `AHeldSlotKeepsItsSkinAndItsNeighbourHalf`
without the hold gives a pin `w = 1` and 3 moved vertices instead of 2; `PinHoldIsNothingWithoutAPin…` on a hold
where nothing is sewn; the census fails on the ten models as they come and passes on the garment meshes.

## Checks

- `tools/unity.sh check`: compile ok (15 projects) at 961275e2b.
- EditMode `Cloth|Hair|Pose|HdFaces|ModelDetail|PartyPicker`: 251 passed, 0 failed, 9 skipped (real-model tests
  without `FFXU_HD_CENSUS_DIR`); with the cache at `.scratch/garment-pins/cache/chr`: ClothGarment 13/13.
- Sweep 7 15 27 on x-left: 3/3 exact.
- Cost, x-left windowed exclusive, kami01 (`--bench=field --devsave=52`), after x2 / before x1: main thread work
  p50 3.52 / 3.54 ms, p99 5.24-5.36 / 5.57; render thread 0.68 / 0.68 ms; GPU 1.934-1.942 / 1.941 ms. GC 507-511 B
  per frame after, 524 before (the game's own; this lane adds none). One cold run right after the sync measured 5.50
  and is left out. The per-cost cloth row was not read.

## Known limits

- A moved vertex takes the skin of its nearest pin only, so where a hip pin and a thigh pin meet the cloth is split
  between two skins (the loincloth still stretches 2.76 on one edge in the picker, 3.83 before).
- The skirt's free vertices follow the PS2 sheet, so the seam between skirt and dress opens up to 0.6 as before.
- No close-up was taken in battle and the clips show the idle stance, not walking.

## Owner check

Remastered look, developer save 52: stand behind Yuna and walk round her: the skirt stays on the dress at the back.
Triangle › Status: Kimahri's loincloth hangs from his waist, not his knees. Classic looks as before.
