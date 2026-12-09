review field-pyreflies: land with follow-ups
ba56657e

# Review: B197 field-pyreflies

Verified the lane's internal review fixes (`d6a8bf69`): core-only programs (`bvyt05`, `genk06`, `maca04`, `bvyt09`, `azit03`, `zkrn00`, `zkrn03`, `nagi05`) hide 0 draws; `KillForLevel` avoids room-change pops; `PyreSmoke.PlacedInView` culling is conservative; battle maps (`/btlmap/*`, `magic-*`, `et_battle_tex`) and B79's opening (`znkd06-fp5/6/17`) never go through `FieldPyreflies`; IL2CPP-safe (no reflection, no capturing lambdas on the hot path); zero steady-state GC (`Allocations.None`).

## Findings and fixes

1. **Same-update reread stale draw indices & unkeyed draw truncation (`4f8c2a9f`)**
   - `FieldPyreflies.cs:191-206`, `PyreflyCardTracker.cs:347-374`, `:609-681`: When `EffectDrawView` re-read the same `Capture.Update` (`Rereads` / `FxOwnerRetakes`, bumped `Revision`) with a changed draw list, `Step` returned early and left stale `_drawGroup` indices. Fixed by keying on `(frame, Draws.Count, drawRevision)` and re-mapping indices against active slots via `PyreflyCardTracker.RemapDraws` without mutating `PrevPos`, `Velocity`, or `MissingUpdates`.
   - `FieldPyreflies.cs:54`, `PyreflyCardTracker.cs:168`, `:347-374`: Disabled unkeyed draws (`allowUnkeyed: false`) for `FieldPyreflies` (real field owners require `hi32 != 0`; synthetic `Key == 0` trails would spawn one fly per quad), and refused to hide an unkeyed draw cut short by `_maxObserved` (`_drawObsCount[i] = -1`). Added EditMode tests in `FieldPyrefliesTests.cs`.

2. **Paused `Effects: Classic -> Remastered` switch did not rebuild (`e7bc7f8e`)**
   - `EffectReplacements.cs:154-162`: `Master` was an auto-property; flipping `Master` `false -> true` while paused kept `IsEnabled("pyreflies")` unchanged and never called `RequestRebuild()`. Now calls `EffectsRuntime.Instance?.Draw?.RequestRebuild()` when `Master` changes with filters registered (zero edits to `RemasterRuntime.cs`).
   - `EffectDrawView.Rendering.cs:875-895`, `FieldPyrefliesTests.cs`: Added `BuildForTest` and end-to-end EditMode tests proving `Build` hides exact tracked draw indices (keeping mixed orbs and core-only glows drawn), exact refused-card counts, and monotonic motion across alternating ×2/×4 alphas.

3. **Non-pyrefly room fast-exit & compact Pass-2 (`1fd1359c`)**
   - `FieldPyreflies.cs:38`, `:95`, `:215-220`, `PyreflyCardTracker.cs:132`, `:262`, `:498-541`, `:681`: Rooms with no wisp (`!_anyWisp && ActiveCount == 0`) now skip `Ingest` and `idOf` completely; `Extract` pre-filters by texture before calling `idOf`/`_programOf`; Pass 2 scans preallocated compact unmatched lists (0 iterations when Pass 1 matches all live flies, zero GC); `_refused` reset in `Clear`/`ClearDraws`.

4. **Merge with `ffxu-dev` including B193 `petrify-look` (`ba56657e`)**
   - `RemasterRuntime.cs:103`: Resolved the expected 1-line conflict cleanly, keeping both `EffectReplacements.KillAll(s.World.Level)` and B193's `_pendingShatters.Clear(); _stoneCrumble.Kill();`.

## Census and clips (post-fix `ba56657e`)

- **Independent census (x-boss headless, 8 rooms not in the lane's list + `genk01` & `zkrn03`):**
  - New survey pyrefly rooms: `zkrn01` (`s103`: 2 cards, 2 flies, 4 hidden, 22 core-only hidden 0, max err 0.000), `ikai01` (`s50:257`: 0 wisps at entrance 0, 14 core-only hidden 0, ribbon models untouched), `dome03` (`s100`: 0 wisps, 2 core-only hidden 0).
  - Non-pyrefly negative controls: `guad01` (`s50`, 4 core-only hidden 0), `mcfr00` (`s54`, Macalania motes, 10 core-only hidden 0), `azit03` (`s66`, Home, 34 core-only hidden 0), `sins09` (`s110`, aurora, 2 core-only hidden 0), `bvyt09` (`s73`, Via Purifico, 109 core-only hidden 0).
  - Re-checked: `genk01` (`s47:105`: 5/5, 10 hidden, max err 0.000), `zkrn03` (`s96`: 64 cards / 70 flies, 102 hidden, 38 core-only hidden 0, max err 0.000). Across all rooms: `other-hidden 0`, `core-only hidden 0`. (Note: in a chained run, warping immediately after a room's paused shot can briefly hit a screen-fade/pause refusal in `FieldPyreflySelfTest`.)
- **60 fps clips (x-left GPU, `.scratch/field-pyreflies/rev-clips/`):**
  - ×1 (`genk01`, `zkrn01`, `zkrn03`, both looks): PASS, `fly-card max 0.000`, smooth frame-to-frame motion.
  - ×2 (`genk01`, `zkrn01`): PASS, `fly-card max 0.000`, smooth motion.
  - ×4 (`genk01`, `zkrn01`): PASS, `fly-card max 0.000`, smooth motion.

## Cost (x-left `--exclusive`, Vulkan 1861×1024, mean/p95 ms)

- `maca04` (`s61`, 36 flies): GPU quiet (`others 0.5% avg / 1.1% max, GPU busy 56% avg, clocks 800-2020/100-875 MHz, box CPU 34% avg / 50% max`).
- `zkrn03` (`s96`, 74 flies, densest): GPU quiet (`others 0.6% avg / 0.9% max, GPU busy 41% avg, clocks 800-1240/100-875 MHz, box CPU 39% avg / 49% max`).

| Room / phase | main work (mean/p95) | render (mean/p95) | GPU (mean/p95) | key spans (mean/p95) |
|---|---|---|---|---|
| `maca04` Classic (avg) | 5.529 / 9.720 | 1.468 / 2.063 | 4.049 / 5.739 | `fx.tick` 0.236 / 1.707 |
| `maca04` Remastered (36) | 6.323 / 10.531 | 1.602 / 2.083 | 4.560 / 5.765 | `smoke.build` 0.742 / 0.899, `fp.capture` 0.049 / 0.330, `fp.place` 0.011 / 0.015 |
| `maca04` delta | **+0.794** | **+0.135** | **+0.511** | main work is `PyreSmoke.Build` + URP pass, not tracker |
| `zkrn03` Classic (avg) | 2.656 / 4.329 | 0.836 / 1.135 | 1.860 / 2.146 | `fx.tick` 0.100 / 1.023 |
| `zkrn03` Remastered (74) | 6.738 / 9.566 | 1.024 / 1.299 | 2.391 / 2.691 | `smoke.build` 3.637 / 5.230, `fp.capture` 0.078 / 0.447, `fp.place` 0.020 / 0.031 |
| `zkrn03` delta | **+4.082** | **+0.189** | **+0.531** | ~142 fps uncapped; 89% of main delta is `PyreSmoke.Build` |

## Checks (`ba56657e`)

- `tools/native.sh build linux && tools/native.sh install-unity linux`: ok (built at `ba56657e`).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Pyre|IntroPyreflies|IntroFire|Effect|PyreSmoke|Fire"`: **194 total, 190 passed, 0 failed, 4 skipped** (`EffectsWireTests.ScreenOverlayBlendsInGamma`, needs GPU).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 (mean RGB diff 9.353 / 6.897 / 6.681).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

"Remastered: in genk01's cutscene, Macalania (maca04), Zanarkand (zkrn00/01/03), the Farplane entrance (dome00), and Cavern of the Stolen Fayth (nagi05), trailing pyreflies are FFXU's smooth flies (1:1 per game card) at ×1/×2/×4, while round glow motes and room glows (Bevelle glyphs, Via Purifico sconces, Home, Macalania motes, Guadosalam orbs) stay the game's. Switching Pyreflies: Classic, Effects: Classic, or F7 Classic gives the game's cards back at once even while paused."

## Follow-ups

- Distinct spirit-art rooms left as the game's (per brief): Macalania Woods diamond motes (`mcfr*`), Farplane backdrop ribbon models (`ikai01` fp5–41), aurora curtains (`sins04/05/09`, `dome02`, `bvyt09`), Guadosalam orbs (`guad00–04`), core-only map sheets (`zkrn00` fp8–10), and battle overlays (`magic-*`, `et_battle.bin` part 0x58, Echuilles `m114`).
- `PyreSmoke.Build` CPU cost in 70+-visible-fly rooms (`zkrn03`: 3.64 ms main work; still ~142 fps uncapped): if dense scenes ever need headroom, a future pass can Burst-compile or reduce ribbon sample count for far flies.
- In `zkrn03`, 11 dying/unowned (`id = null`) 16032/15456 draw pairs had no `fxowner` field-program entry and were conservatively left to the game; investigate `fxowner.rs` retention on last-update particle death if any classic flicker is noticed there.
- `FieldPyreflySelfTest.cs:192`: wait for unpause/screen-fade settle before warping when chaining multiple rooms in one self-test run.
