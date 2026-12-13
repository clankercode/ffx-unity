ready bbc292c6a

# B260 picker-framing

## Cause

Two clipping boundaries cut held gear in the Triangle party picker:
1. Offscreen cell viewport: `PartyPickerStage.Frame` framed body bones only into a `CellAspect = 0.78` cell, slicing Tidus's sword (`w002`) even at 21:9 (`x = 14 px`).
2. Safe screen edge: `.picker-panel` (`overflow: hidden`) clipped wide outer-card gear at 16:9 (Tidus left) and 4:3 (Tidus left, Auron right).

## Fix

Stayed in C# + composite shader (offscreen `CommandBuffer` frustum projection, 26-DOP mesh hulls, and UI Toolkit vertex layout are engine rendering internals; no Lua API needed).

- `PartyPickerStage.cs:38,2220`: decoupled offscreen `StageAspect = 1.24` from card/strip `CellAspect = 0.78`; body `Frame` (`HalfHeight`, `Centre`) is unchanged so no member shrinks.
- `PartyPickerStage.cs:1236,2152`: computed a 26-DOP root-local vertex hull once per `GearPiece` at `StageGear`.
- `PartyPickerStage.cs:302,1925,2460,2696-2770`: once per open/gear/layout change (zero per-frame work, warmed on the Triangle option list), `EnsureCellExtent` projects body + gear across unfocused/focused views (and 4 idle phases when near an edge). Only cards whose gear crosses a safe edge turn inward toward the party (up to 72° yaw) to foreshorten gear; `FitCellHorizontal` + `OffAxisPerspective` (`Matrix4x4.Frustum`) keep gear inside the cell without shrinking.
- `PartyPickerView.cs:368,439,464,845-882`: `SyncScreenBudgets` passes each card's safe screen budget; `PickerModelElement.Generate` calls `PlaceOverflowQuad` to clamp overflowing cards inside safe edges (cancelling `camShift` for unclamped cards) and crops `MemberStrip` UVs to `CellAspect / StageAspect` around `CellBodyU`.
- `PartyPickerComposite.shader:27,112-128` + `PartyPickerStage.cs:2513-2536`: centred shadow/halo on `bodyU` (`_PoParams.w`), scaled X radii by `CellAspect / StageAspect`, and kept outline width constant.

## Tests & Checks

- `PartyPickerTests.cs:865-951`: `GearCrossingScreenEdgeIsBroughtInsideWhileUnclippedMembersKeepTodaysFraming` and `OffAxisPerspectiveMapsShiftedFrustumExactlyToCellUv`.
- `tools/unity.sh check`: `FFXU compile ok`; `tools/unity.sh test EditMode "PartyPicker"`: **39/39 passed** (`4.15 s`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Sweep `7 15 27` (`bbc292c6a`, x-left): **3/3 PASS**, 3 exact map/update matches, worst mean RGB `9.187/255` (`7: 9.187`, `15: 6.920`, `27: 6.683`).

## Pictures & Measures (devsave 109, `.scratch/picker-framing/`)

- `before/` vs `after/` and `crops/` (Tidus, Auron; 4:3 `1440×1080`, 16:9 `1920×1080`, 21:9 `2520×1080`; Remastered & Classic):
  - 4:3: Tidus `0 -> 29/44 px`, Auron right margin `0 -> 23/25 px` (Rem/Cla); full height, no face covered.
  - 16:9: Tidus `0 -> 69/66 px`, Auron right margin `18 -> 25/31 px`.
  - 21:9: Tidus `14 (cell cut) -> 100/76 px`, Auron unchanged `61/68 px`.
- First open (x-left `--exclusive`, `1861×1024`, clocks `800–800 MHz` shader / `100–875 MHz` mem, others `0.6%`, box CPU `18–21%`):
  - Before (`4c5c84ad0`): picker own max `2.69 ms`, first-open worst `24.85 ms` (mean `10.71 ms`), tick `11.13 ms`, GC `52720 B`.
  - After (`bbc292c6a`): picker own max `2.61 ms`, first-open worst `25.44 ms` (mean `10.70 ms`), tick `10.27 ms`, GC `51424 B`.
- Kept in `.scratch/picker-framing/`: `before/`, `after/`, `crops/`, `before-cost*.log`, `after-cost*.log`, `sweep.log`, `check.log`, `test.log`, `STATE.md`, `PROMPT.md`, `REPORT.md`.

## Owner check

Open Triangle › Status on devsave 109 in Remastered and Classic at 4:3, 16:9 and 21:9: Tidus's full sword and Auron's full greatsword stay inside the screen edges at full character height, and middle members keep their exact framing.
