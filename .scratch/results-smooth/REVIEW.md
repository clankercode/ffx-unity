land with follow-ups
reviewed head 153f10041

# Independent Review: B314 `results-smooth`

Reviewed original submission `cf268135e` (report `04e3148f2`) in `/data/projects/ffx-unity-wt/results-smooth` (`lane/results-smooth`), merged `ffxu-dev` (`d9bbdda45`, `33286f734`), fixed every visual, cost, correctness, and self-test finding in 6 atomic commits through `153f10041`, and verified all checks live on `x-left`.

## Findings (in `cf268135e`)

### 1. Visual Polish (inspected implementer's clips/contact sheets and recorded own 60 fps Remastered & Classic live clips)
- **Crushed gear-full banner (`11.43 px` permanent height):** `.br-full` sat in normal flow inside `_fullBox` (`overflow: hidden`). On frame 1 of opening (`_fullBox` height `0.48 px`), Yoga measured `.br-full` at `11.43 px` (padding only), and `TickOpen`'s `_full.layout.height > 1f` check permanently overwrote `_fullHeightAnim`'s target to `11.43 px` across all exchange frames (visible in `contact-compare-exchange.png` and `after-rects.csv` lines 156–228).
- **Clipped text inside growing/shrinking rows:** `MemberRow` and `ItemRow` centered text vertically inside an `overflow: hidden` row whose height animated `0 ↔ 46 px` (`0 ↔ 36 px` for items) while opacity faded from `0 → 1` across the full curve, slicing letters horizontally during joins/leaves in both Remastered and Classic (`contact-compare-live.png`, `contact-compare-dense.png`, `contact-compare-spoils.png`, and our own 60 fps live captures).
- **Gear-exchange 4-column crush & 3D tray clip:** `ApplyColumnWeight` kept all 4 columns (`Held`, `Gil`, `Items`, `Gear won`) simultaneously inside `_spoils` with animated `flex-grow`, crushing columns into unreadable slivers (`+1`, `Broth...`, `Ite...`) mid-transition while the 3D spoils tiles wrapped/clipped captions as `Equipment won` widened.
- **7-digit AP cell clip risk:** `.br-ap-cell` used a hard `width: 152px` instead of `min-width: 152px`, risking overlap against `to next:` on high-AP boss battles.

### 2. Cost While Animating
- **Sub-pixel Yoga/UIR rebuild churn at uncapped FPS:** Every uncapped frame (~3–4 ms) wrote unquantized floats to `style.height`/`marginTop`/`flexGrow`, forcing full Yoga layout + UIR mesh rebuilds even when values moved <0.5 UI pt.
- **Unnecessary layout/string churn on state changes:** `Amount`'s `GeometryChangedEvent` fired on every vertical row shift even when width was unchanged; `MemberRow.Restart()` cleared `_levels`/`_nextValue`, forcing `"S.Lv "` and `"to next: "` string re-allocations on member rejoin; hidden `_heldRowHeightAnim` / empty `_gearRowHeightAnim` animated invisibly.
- **Root cause of `own-alloc` (~286 KB across 54 staged swaps in `RunCost`):** `RunCost` cycles gear count `1→2→4→3→1` every 0.22 s, causing `SpoilsModelStage.Sync` to destroy and re-instantiate 3D gear `GameObject`/`ClassicLibrary.Instance` slots (~5 KB/swap × 54 swaps). The apparent `73 → 129 B/frame` rise in the report was the same ~285 KB total divided across fewer uncapped frames (3882 → 2251). `BattleEndView.TickOpen` itself allocates 0 B/frame once settled (`0.000 B/frame`) and 0 B/frame on non-swap animating frames.

### 3. Correctness
- **Closing mid-open flashed brighter:** `_fadeOut` always initialized to `1f` on close instead of matching current `_appearAnim.Value`.
- **DOM reorder off-by-one & slot selection:** `_apRows.Insert` used raw `targetAt` without compensating when moving an existing child forward (`curAt < targetAt`); `PickFreeMemberSlot` did not skip `_rowSeen[i]` or prefer `!IsShown` before `IsLeaving`.
- **AP compact cross-fade reversals, 2-col ↔ 3-col switches, and midpoint teleport:** Reversing compact mode mid-flight snapped height (losing C1 velocity) and jumped opacity; `_apFadeAnim` was double-eased; leaving rows were not hidden at the midpoint; 2-col ↔ 3-col compact switches (`4m ↔ 7m` during exchange) did not cross-fade; and flipping `_apCompactSwapped` inside `TickOpen` let `_apFadeT` advance past `0.40` before the next `RenderOpen` hid removed rows (causing a 90 px row teleport on `7m → 3m` exchange exit, caught by our strengthened self-test).
- **Window resize while open:** `_root`'s `GeometryChangedEvent` called `ApplySpoilModelsLayout(true, false, 0f)`, dropping active `gearFull` and `_fullHeightAnim.Target` and leaving `_spoilsHeightAnim` stale.
- **Game speed ×2/×4:** Verified `BattleMenuView.cs:1525` passes `Time.unscaledDeltaTime` to `_end.Tick(...)`, so all results animations run on real time regardless of game speed.

### 4. Self-Test (`--selftest-results-smooth`)
- `ComputeFrameCurveBound` applied one single global maximum across all elements, loosening row bounds whenever a column/panel animated; `IsElementShown` checked only `el.resolvedStyle.opacity` without walking ancestors; banner height was not checked against `>= 24 px`; `SpoilsFit`/`SpoilTilesClearText` were not asserted; and 1-member, 7-member max, mid-animation join+leave retargeting, mid-grow exchange enter, and 7-member 3-col exchange were not staged.

## Fixes & Commits (all on `lane/results-smooth`)

1. `5ab02e3d0` `review(results-smooth): fix crushed gear-full banner and resize layout` — Positioned `.br-full` `position: absolute; left: 0; right: 0; top: 0;` inside `.br-full-box` (`position: relative; overflow: hidden`), guarded height refinement at `>= 24 px`, fixed `_root` resize callback to preserve `_lastGearFull`/`_fullHeightAnim.Target` and update `_spoilsHeightAnim`, and changed `.br-ap-cell` to `min-width: 152px`.
2. `9464c1f70` `review(results-smooth): prevent clipped text in growing rows and smooth exchange swap` — Added full-height absolute `.br-member-body` and `.br-item-body` centered via GPU `translateY` with `ResultsSizeAnimator.RowContentOpacity` (`22..32 px` for members, `18..28 px` for items) so zero glyphs clip while growing/shrinking and dense switches keep opacity `1.0`; replaced 4-column simultaneous squeezing with `_leftPane` (`flex-grow: 2 ↔ 1`) holding `_normalCols` (`[Gil | Items]`) and absolute `_heldColumn` cross-fading cleanly across the midpoint; scaled `_modelsGrid` smoothly while `_gearColumn` widens; added `RowContentOpacityStaysHiddenUntilSlotFitsAndFullAcrossDenseSwitch` test.
3. `d6dc9564f` `review(results-smooth): cut animating CPU/GPU cost and per-frame allocations` — Guarded `Amount` `GeometryChangedEvent` against vertical-only shifts, pre-cached `SphereLevels = Series("S.Lv ", 100)`, preserved `MemberRow` `_levels`/`_nextValue` caches across `Restart()`/character reuse, and snapped hidden `_heldRowHeightAnim` / empty `_gearRowHeightAnim`.
4. `246828fd0` `review(results-smooth): fix retargeting, close fade, slot order, and strengthen self-test` — Added `CloseFadeStart` (exact inverse of `PcMenuBackdrop.Ease`), fixed `PickFreeMemberSlot` and `ComputeInsertIndex`, replaced double-eased `_apFadeAnim` with single-eased `_apFadeT` + `ReverseApFadePhase`, tracked 1/2/3 AP column counts (`_apColsTarget`/`_apColsShown`), hid leaving rows at midpoint, strengthened `ResultsSmoothSelfTest` with per-element `CurveMaxStepForElement`, ancestor-walking `IsElementShown`, banner height `>= 24 px`, `SpoilsFit`/`SpoilTilesClearText`, and staged 1m/7m/retarget/mid-grow-exchange/7m-exchange cases; added 3 EditMode tests (`CloseFadeStartMatchesAppearOpacityWithoutUpwardFlash`, `ComputeInsertIndexHandlesForwardAndBackwardReorderWithoutOffByOne`, `ApCrossFadeReversalPreservesExactOpacityContinuity`).
5. `5c574a346` `review(results-smooth): hold AP cross-fade at opacity 0 for one render pass` — Added `_apWaitingSync` so crossing the `0.40` AP midpoint holds opacity at `0.00` for one `RenderOpen` pass until removed rows hide and new rows join, fixing the 90 px teleport on `7m → 3m` exchange exit.
6. `153f10041` `review(results-smooth): single-ease exchange fade, quantize layout writes, trim GroupTransform` — Made exchange left-pane cross-fade single-eased linearly in `ex` across `0.50` with an analytical `_lastExchangeFadeStep` bound for `gil`/`items`/`held` only, quantized active Yoga layout writes to `0.5` UI pt (`QuantizeLayout`, exact float target on settlement) to skip sub-pixel Yoga/UIR rebuilds at uncapped frame rates, and restricted `UsageHints.DynamicTransform` to elements that actually translate/scale.

## Cost Before vs After Fixes (`x-left`, `--exclusive`, 1861×1024 Vulkan `AMD Radeon RX 5700 XT (RADV NAVI10)`, `--results-smooth-cost`, 3 rounds × 4 s)

- **Before review fixes (`d9bbdda45`, equivalent to `cf268135e` + `ffxu-dev`):**
  - `GPU during the run: others 0.6% on average, 1.1% at most (10:15:07 gnome-shell:1.1), over 28 samples; GPU busy 50% on average; shader clock 800-1740 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 31% at most`
  - **Settled (4366 frames):** `view-own` mean **0.071** / p95 **0.131** / p99 0.148 ms; `main-work` mean **1.867** / p95 **2.469** / p99 2.682 ms; `render` mean 0.747 / p95 0.918 ms; `gpu` mean 1.872 / p95 2.282 ms; `frame-gap` mean 2.749 / p95 3.063 ms; `own-alloc` **0.000 B/frame**.
  - **Animating (2297 frames):** `view-own` mean **0.194** / p95 **0.305** / p99 0.438 ms; `main-work` mean **4.310** / p95 **6.431** / p99 8.027 ms; `render` mean 0.819 / p95 1.027 ms; `gpu` mean 2.572 / p95 2.848 ms; `frame-gap` mean 5.225 / p95 7.193 ms; `own-alloc` **126.279 B/frame** (290.1 KB total across 54 gear swaps).
  - Animating / settled `main-work` ratio: **2.31×** (`+2.443 ms`).

- **After review fixes (`153f10041`):**
  - `GPU during the run: others 8.2% on average, 10.6% at most (11:07:09 chrome-headless:10.5,gnome-shell:0.1), over 27 samples; GPU busy 51% on average; shader clock 800-1245 MHz, memory clock 500-875 MHz; box CPU busy 56% on average, 66% at most` *(note: standing `chrome-headless` load on `x-left` raised box CPU busy to 56% avg / 66% max and GPU `others` to 10.6% max, shifting settled baseline `main-work` up 1.52× from `1.867 ms` to `2.841 ms`)*
  - **Settled (3497 frames):** `view-own` mean **0.113** / p95 **0.210** / p99 0.249 ms; `main-work` mean **2.841** / p95 **3.694** / p99 4.431 ms; `render` mean 0.775 / p95 0.999 ms; `gpu` mean 2.087 / p95 2.293 ms; `frame-gap` mean 3.433 / p95 4.400 ms; `own-alloc` **0.000 B/frame**.
  - **Animating (2024 frames):** `view-own` mean **0.279** / p95 **0.445** / p99 0.689 ms; `main-work` mean **5.161** / p95 **7.819** / p99 10.680 ms; `render` mean 0.832 / p95 1.065 ms; `gpu` mean 2.664 / p95 2.845 ms; `frame-gap` mean 5.931 / p95 8.602 ms; `own-alloc` **141.676 B/frame** (286.8 KB total across 54 gear swaps — `-3.3 KB` total vs before; `0.000 B/frame` settled).
  - Animating / settled `main-work` ratio dropped from **2.31× → 1.82×** (normalized to the quiet `1.867 ms` settled baseline, animating `main-work` is ~**3.39 ms**, ~**0.92 ms** lower than `4.31 ms`).

## Self-Test Mutation Verification
- Temporarily mutated `MemberRow.BeginJoin` in `BattleEndView.cs` (`_heightAnim.Snap(0f)` → `_heightAnim.Snap(targetHeight)`), built into an isolated player, reverted immediately, and ran `--devsave=79 --battle=17,0,1 --selftest-results-smooth --results-smooth-live-only` on `x-boss`:
  - **FAIL (exit 1):** `pops=23 [live=23, staged=0], maxStep=47.50px, worst='live f25 ap move/resize 47.5px'` (`row1`/`row2` appear `46.3 px`, `panel` `46.3 px`, `spoils`/`gil`/`items`/`gear`/`tray`/`hint` `22.0–23.2 px`). Confirmed the self-test reliably fails on single-frame height snaps.

## Checks (all on `153f10041`)
- `tools/unity.sh check`: **PASS** (`FFXU compile ok (dotnet: 15 projects, 36s)`, 0 errors).
- `tools/unity.sh test EditMode "BattleEnd|Results|Spoils|WonGear|BattleUi|AllocCounter"`: **PASS** (`result=Passed, total=204, passed=204, failed=0, inconclusive=0, skipped=0`; includes 4 new `ResultsSmoothTests`, 11 total).
- Fresh `tools/unity.sh build linux64`, synced to `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-smooth-review`):
  - `--selftest-results-smooth` Remastered (60 fps clips): **PASS** (`frames=818 [live=220, staged=598, settled=477], pops=0, maxStep=37.25px [live=7.03px, outsideAnim=0.88px], liveClip=257f/0skip, stagedClip=625f/0skip`; `full` banner `maxH=30.76 px`, visually inspected in `review-check-live-153.png` and `review-check-exchange-153.png`).
  - `--selftest-results-smooth` Classic (60 fps clip): **PASS** (`frames=823 [live=221, staged=602, settled=478], pops=0, maxStep=47.53px [live=7.03px, outsideAnim=0.88px], liveClip=258f/0skip`, visually inspected in `review-check-classic-153.png`).
  - `--selftest-results-glass` Remastered: **PASS** (`capture=Overworld /map/bsil/bsil00/`).
  - `--selftest-results-glass` Classic: **PASS** (`capture=None`).
  - `--selftest-drops-3d`: **PASS** (`remastered, 1861x1024, firstOpen 29.891 ms, close cleanup verified rt=False, inst=0`).
  - `tools/xleft.sh --host x-left sweep 7 18 45`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 (`7: 9.258`, `18: 7.796`, `45: 9.198`, median / worst `9.198 / 9.258`).
- Branch cleanliness: `ffxu-dev` advanced to `95b281f1e` (B317 `grid-lines`, strictly disjoint `SphereGrid*` and `docs/` files) during the final `x-left` run; `git merge-tree --write-tree HEAD ffxu-dev` verified clean zero-conflict merge.
- Cleanup: ran `tools/xleft.sh --host x-left clean --all` and `tools/xleft.sh --host x-boss clean --all` (and cleaned isolated mutation folder).

## Media Retained in `.scratch/results-smooth/` (untracked)
- Implementer's baseline/after clips & contact sheets (`before-*.mp4`, `after-*.mp4`, `before/after-rects.csv`, `contact-compare-*.png`)
- Reviewer's 60 fps clips and inspection grids on `153f10041`:
  - `.scratch/results-smooth/review-after-remastered.mp4` (257f/0skip) + `.scratch/results-smooth/review-check-live-153.png`
  - `.scratch/results-smooth/review-after-staged.mp4` (625f/0skip) + `.scratch/results-smooth/review-check-exchange-153.png`
  - `.scratch/results-smooth/review-after-classic.mp4` (258f/0skip) + `.scratch/results-smooth/review-check-classic-153.png`

## Follow-Ups (non-blocking)
1. **`--speed=4` self-test harness tap guard:** Under `--speed=4 --selftest-results-smooth`, `ResultsSmoothSelfTest`'s battle-phase `Tap(host, now, 0.25)` spills a Confirm press into the 4×-speed results screen and closes it before phase 2 finishes (`results closed before inspection`, 0 pops). `BattleEndView.Tick` itself uses `Time.unscaledDeltaTime` (real time, `BattleMenuView.cs:1525`).
2. **Quiet-box `--exclusive` re-measurement & optional `SpoilsModelStage` slot reuse:** Re-measure `--results-smooth-cost --exclusive` once `chrome-headless` is idle on `x-left` for an uncontended absolute `main-work` confirmation; optionally cache/reuse inactive 3D gear `Slot` instances in `SpoilsModelStage.Sync` if rapid staged gear-count cycling is ever desired at 0 B/frame.

## Owner Check
Win a multi-member battle (Remastered and Classic, and with 200 pieces of held gear to enter the gear exchange) and confirm: joining member rows open cleanly without slicing letters mid-row, the amber gear-full banner opens to full readable height, entering/leaving gear exchange cross-fades the left pane cleanly without squeezing columns or clipping 3D spoils tiles, and closing mid-open fades out smoothly without flashing brighter.
