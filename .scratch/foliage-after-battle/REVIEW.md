land
reviewed head 06b722de6

Lane report `da4df1bc0`, merged with `ffxu-dev` at `cf898c572`; review fixes are on top (`fd9a46653`, `79d8f4e83`, `f25b3f35c`, `06b722de6`).

# B427 foliage-after-battle: review

## Findings

1. **Parked foliage was not evicted on F7 look switch, quit/game stop, save load during battle, or turning all layers Off (fixed in `fd9a46653`).**
   - `FoliageBattlePark.StepParked` only checked `buildConfigMatches` (which reads `Built`, not `LiveLook.Revision`), `currentRoom`, and `worldParkedRoom`. Pressing F7 during battle left the parked foliage alive in memory; loading a save during battle (especially a save in the same room with different story/object visibility) could resume stale pre-load foliage or trigger a 500 ms build/hold on the transient field room while `SaveController` ran `RequestBattleLeave()` under `LoadCover`; turning the last active layer (e.g. Path detail) Off when Foliage was already Off kept unused path RTs parked.
   - Fix: extended `FoliageBattlePark.StepParked` with `lookMatches` (`LiveLook.Revision == _parkedLookRevision`), `gameRunning`, `loadOrTitleActive` (`Saves.LoadCover.Rule.Active`), and `anyLayerWanted`, added `ShouldDeferBuildForLoad` so transient rooms abandoned during `LoadCover.Rule.Asked` or mid-load `MapChange` do not start a doomed foliage build, guarded `StateView3D.ParkedMapParts` on `_parked.Root != null`, guarded `FoliageRuntime.PlantPoints` while parked, and removed the unused `partsChanged` local in `LateUpdate`.

2. **Cold returns could drop black cover and pop in late during Results closing fade or visibility-settle handoff (fixed in `79d8f4e83`).**
   - `TickRevealHold` treated `BattleEndView.Covering` (which stays true through the translucent `_backdrop.GlassFade > 0f` tail and closing states `0x1b`/`0x2b`/`6`..`8`) as `resultsCovering`, skipping `_pendingCovered` latching and `FoliageRevealHold` while the field faded in.
   - During `_waitingForVisibleParts` (e.g. `ShouldSettlePartialVisibility`'s 0.12 s settle on a cold return at 3x speed), `TickRevealHold` held `ScreenFilterView.HoldBlack = true` without pausing the game; if the game's own fade finished during that settle, `HoldBlack` snapped off on frame 0 of `BeginRoom` and `FoliageRevealHold` saw `covered = false`, causing late pop-in.
   - Fix: added `FoliageBattlePark.IsInteractiveResults` (true only while Battle Results is actively open for input or its opaque backdrop is open, never during closing states or translucent `GlassFade` decay) and `FoliageBattlePark.ShouldContinueWaitBlackCover` (`_waitHeldBlack` handoff from `_waitingForVisibleParts` straight into `FoliageRevealHold` with zero gap frame). Updated `FoliageSelfTest` to use the same interactive-results rule so translucent fade frames are never masked as covered.

3. **Same-room load during battle left `FoliageRevealHold` decided on the transient field frame and uncovered 12 frames before reveal (caught live, fixed in `06b722de6`).**
   - Caught by the new `--foliage-after-battle=load` live check (`bsil07`: `uncovNotReady=12f`, `uncovBeforeReveal=13`, `returnHold=0f`): while `LoadCover.Rule.Asked` transiently returned to `bsil07` to reach `LoadAvailability == 1`, `TickRevealHold` stepped `_revealHold` with `settingUp=false` and locked `_decided=true` for `/map/bsil/bsil07/`; once the load fired, `_room` was `""` so `sameRoomReload` was false and `_revealHold.Reset()` never ran.
   - Fix: skip stepping `_revealHold` in `TickRevealHold` while `deferBuildForLoad` is true, and reset `_revealHold` whenever starting a fresh room build matching either `_room` or `_revealHold.Room` (`FoliageBattlePark.ShouldResetRevealHoldOnBuild`).

4. **Self-test coverage gaps for Classic, F7 eviction, load-during-battle, cold-3x return, and 20-battle leak (fixed in `f25b3f35c`).**
   - Extended `FoliageSelfTest --foliage-after-battle` to support Classic look (`--look=classic` without failing on zero foliage or forcing Remastered `Apply`), added `f7`, `load`, and `leak20` modes plus `--foliage-expect-cold`, and updated `docs/dev-tools.md`.

## Checked, no change needed

- **Parking safety in `StateView3D`:** `ShowMap` calls `FarScenerySkirt.ApplyVisibility(_map.Skirts, false)`, `_mapMirrorCull.Dispose()`, `_mapAnimations?.Dispose()`, and `_parked.Root.SetActive(false)`, so parked map parts never draw, cast shadows, or take clicks/raycasts during battle. `FoliageRuntime.ParkForBattle` calls `Apply(false, false, false)` (restoring exact `Swap.Classic` materials and `ClassicMesh` on every swap renderer), zeros `_moss` and `_pathDetail` globals, clears `WaterLevel`/`WaterArea`/stats, and returns before `DrawPlantShadows`, `_grass.Draw`, and `_floraPass.Submit` (zero battle GPU draw cost).
- **General class of rooms:** applies to any `/map/...` room with foliage, grass, ground cover, bushes, moss, path relief, vines, joint plants, underwater flora, or detail — not room-specific.

## Fix commits

- `cf898c572` Merge branch `ffxu-dev` into `lane/foliage-after-battle`
- `fd9a46653` evict parked foliage on F7, quit and load (+ `BattleParkEvictsOnLookSwitchQuitLoadAndAllLayersOff`, failed first)
- `79d8f4e83` keep cold-return cover through fade handoff (+ `ColdReturnCoverDoesNotDropDuringResultsClosingFadeOrVisibilityWaitHandoff`, failed first)
- `f25b3f35c` extend after-battle check for Classic, F7, load and 20-battle leak
- `06b722de6` reset reveal hold on same-room load from battle (+ `SameRoomLoadAfterEvictionResetsRevealHoldEvenWhenPreviousRoomWasCleared`, failed first)

## Checks

- **Compile:** `tools/unity.sh check` — **FFXU compile ok** (0 errors).
- **Full EditMode suite (run once for shared `StateView3D.cs`):** `4865 passed, 24 failed, 3 inconclusive, 39 skipped` (4931 total). All 24 failures were in `FFXU.Tests.BugReportDragTests` (known TextCore font-queue test-isolation issue fixed by lane `textcore-queue`, unrelated to B427); 0 failures in any Foliage, Flora, StateView, Shadow, Water, Battle, LiveLook, or guard tests.
- **Filtered EditMode suite:** `tools/unity.sh test EditMode "Foliage|Flora|StateView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` — **150 passed, 0 failed**.
- **Sweep `7 15 27` (`x-left`):** **3/3 PASS** (`7`: 9.263, `15`: 6.893, `27`: 6.681; median 6.893 / worst 9.263, 3/3 exact checkpoints).
- **Live checks (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/foliage-after-battle-review`, developer saves only, 0 log errors):**
  - `bsil07` Remastered (`--devsave=10 --foliage-jump=69,2 --battle=6,0,2`):
    - `win`: PASS (`parkedInBattle=True`, `setupFrames=0`, `uncovNotReady=0f`, `first3PassDelta=3`).
    - `flee`: PASS (`parkedInBattle=True`, `setupFrames=0`, `uncovNotReady=0f`, `first3PassDelta=3`).
    - `auto` (3x): PASS (`parkedInBattle=True`, `setupFrames=0`, `uncovNotReady=0f`, `first3PassDelta=3`).
    - `f7`: PASS (`after F7 in battle: parked=False, foliageMeshes=0, foliageMats=0, pathRT=0, tempRT=0`; returned in Classic with `returnHold=0f`, `first3PassDelta=0`).
    - `retry`: PASS (`returnHold=50f`, `uncovNotReady=0f`, `uncovBeforeReveal=0f`, `first3PassDelta=3`).
    - `load` (same-room load during battle, after `06b722de6`): **PASS** (`after LoadSave in battle: parked=False, loadActive=True, foliageMeshes=0, foliageMats=0, pathRT=0, tempRT=0`; `returnHold=16f` [105 ms], `setupFrames=47`, `uncovNotReady=0f`, `uncovMissing=0f`, `uncovBeforeReveal=0f`, `visRebuildsUncov=0`, `first3PassDelta=3`).
  - `bsil07` cold non-parked return at 3x (`--foliage-legacy-battle-rebuild --foliage-expect-cold --foliage-speed=3`): **PASS** (`returnHold=63f`, `setupFrames=64`, `uncovNotReady=0f`, `uncovMissing=0f`, `uncovBeforeReveal=0f`, `visRebuildsUncov=0`, `first3PassDelta=3`).
  - `bsil07` Classic (`--look=classic`): **PASS** (`returnHold=0f`, `first3PassDelta=0`, `uncov=48f`).
  - `klyt00` Remastered (`--devsave=15 --battle=3,0,0`, `win,flee,auto`): **PASS** (all 3 modes: `parkedInBattle=True`, `setupFrames=0`, `uncovNotReady=0f`, `uncovMissing=0f`, `visRebuildsUncov=0`, `first3PassDelta=3`).
  - `klyt00` Classic (`--devsave=15 --battle=3,0,0 --look=classic`): **PASS** (`returnHold=0f`, `first3PassDelta=0`, `uncov=48f`).
  - `bsil07` 20-battle leak check (`--foliage-after-battle=leak20 --foliage-speed=4`): **PASS** (`#01`..`#20`: `totalRT=39`, `pathRT=1`, `tempRT=1`, `foliageMeshes=18`, `foliageMats=130` flat across all 20 battles; `alloc` 357.7 -> 358.3 MB, `gc` 96.4 -> 93.9 MB; eviction dropped `foliageMeshes=0`, `foliageMats=0`, `pathRT=0`, `tempRT=0`, `alloc=354.9 MB`).
- **Frame strips inspected (`.scratch/foliage-after-battle/stills/`):**
  - `review-bsil07-rem-win-strip.png` (grass room, Remastered): full 3D grass blades, clover/ferns, and mossy rock face are drawn from `u00` through `u04`, `u16`, `u32`, `first-bright`, and `post-rem`, matching `pre` and clearly distinct from flat `post-cls`; zero pop-in.
  - `review-bsil07-cls-win-strip.png` (grass room, Classic): flat Classic ground and untouched rock textures on every frame (`pre`, `u00`..`u32`, `first-bright`, `post-cls`); no Remastered foliage or reveal hold.
  - `review-bsil07-cold3x-win-strip.png` (grass room, cold non-parked at 3x): full Remastered grass/flora/moss present from `u00` onward after the 693 ms covered reveal hold; zero late pop-in.
  - `review-klyt00-rem-win-strip.png` (flora room, Remastered): sculpted stone path relief, joint plants, ferns/bushes beside the Save Sphere, moss, and hanging/climbing vines are present from `u00` through `post-rem` (vs flat `post-cls`); zero pop-in.
  - `review-klyt00-cls-win-strip.png` (flora room, Classic): flat Classic flagstones and untouched jungle geometry throughout `pre`, `u00`..`u32`, `first-bright`, and `post-cls`; no Remastered flora or reveal hold.

## Land batch EditMode filter

`Foliage|Flora|StateView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`

## Follow-ups

- `FloraPathDetail._bakeTemp` (1 temporary 512x512 RT) stays allocated alongside baked relief RTs while a room's path detail is parked across battle; freeing `_bakeTemp` after `BakeRelief` would drop parked battle overhead by 1 RT / ~1 MB.
