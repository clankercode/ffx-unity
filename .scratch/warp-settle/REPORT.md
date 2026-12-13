ready 7fd4aca98

# B309 warp-settle report

## Helper

Added `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/WarpWait.cs` (`namespace FFXU.Runtime`):
- `WarpWait.IsReady(Snapshot?, int targetMap, string? viewMapLevel, bool coverUp, bool requireControl = false)`: pure, allocation-free check that the snapshot is on `targetMap`, `!MapChange && !MapLoading`, `World.Level` is non-empty and equals `viewMapLevel` (`StateView3D.MapLevel`), `!coverUp`, and (when `requireControl` is true) `World.PlayerControl`.
- `WarpWait.CoverUp`: checks `Saves.LoadCover.Rule.Active || Setup.LoadingScreen.Instance is { Shown: true } || StateView3D.Instance is { LoadHolding: true }`.
- `WarpWait.IsReady(GameHost?, int targetMap, bool requireControl = false)` and `WarpWait.AnyRoomShown(GameHost?, bool requireControl = false)`: live allocation-free wrappers.
- Kept in C# (not Lua): dev-only self-test coroutine harness code reading internal Unity `StateView3D`/`LoadingScreen`/`LoadCover` state directly.

## Audit of all 33 pre-existing `RequestMapJump` files

**Changed — room-shown mode (18):**
- `Look/Water/WaterSelfTest.cs` (`Warp`)
- `Look/FallingWater/FallingWaterPlace.cs` (`Reach` warp wait, `RoomShown`, `Settled`)
- `Look/Fire/FireCensusSelfTest.cs` (`JumpTo`)
- `Look/Fire/TorchBobSelfTest.cs` (`--torch-bob-jump`)
- `Look/Foliage/FoliageSelfTest.cs` (`--foliage-jump`, `PathLeakCheck`, `Settled`; keeps control only when `--foliage-walk` runs)
- `Look/AmbientOcclusion/SsaoSelfTest.cs` (`WarpTo` / `WaitRoomSettled`)
- `Look/Shadows/CharShadowCensusTest.cs` (`WarpTo` / `WaitRoomSettled`)
- `Look/Hair/PartyHairSelfTest.cs` (`--hair-cost-warp`, `--hair-roots-warp`)
- `Look/Underwater/UnderwaterSelfTest.cs` (dry-room warp)
- `Rooms3D/Rooms3DSelfTest.cs` (room warp loop)
- `Rooms3D/RoomShadowSelfTest.cs` (`WaitMap`)
- `SelfTests/SkyToggleSelfTest.cs` (`--sky-jump`; keeps control only when `--sky-walk` is also set)
- `SelfTests/MissingGeometrySelfTest.cs` (`JumpTo`)
- `SelfTests/ModelDetailSelfTest.cs` (`--md-jump` phase 2 and `RoomLeakSequence`)
- `SelfTests/HdFacesSelfTest.cs` (`--hd-faces-warp`)
- `SelfTests/HdSleevesSelfTest.cs` (`--sleeves-warp`)
- `SelfTests/LookSwitchMeshSelfTest.cs` (`WaitFieldReady` when `expectedMap >= 0`)
- `SelfTests/PoseSelfTest.cs` (`Warp`)

**Changed — control mode (10):**
- `SelfTests/ShopSelfTest.cs` (`--shop-warp`)
- `SelfTests/ArenaSelfTest.cs` (warp to map 307)
- `SelfTests/AutosaveChocoboSelfTest.cs` (`--autosave-warp` in `WaitForField`; real-autosave transition watch left as-is)
- `SelfTests/TutorialSelfTest.cs` (`Phase.Jump`, still enters `Phase.Approach` if an arrival dialogue/tutorial opens immediately)
- `Debug/RoomGraph/RoomWarpSelfTest.cs` (`WaitForVisualSettle`; refusal checks left as-is)
- `SelfTests/MsgSkipTest.cs` (`Phase.WaitWarp`)
- `SelfTests/OpsCamerasTest.cs` (`--ops-warp`)
- `SelfTests/SphereLoadTest.cs` (`Jump` / `Settled`)
- `Map/MapSelfTest.cs` (`--map-jump`)
- `Modding/BattleInfoSelfTest.cs` (`_duel` arrival on `0x4b`)

**Changed — scene-dependent (1):**
- `SelfTests/BenchTest.cs` (`--bench-warp`: room-shown for `field`/`luca`, control mode for walking scenes)

**Left alone (4):**
- `Debug/RoomGraph/RoomGraphView.cs`: debug UI panel, not a self-test.
- `SelfTests/BlitzSelfTest.cs`: no post-warp settle wait; single event-driven loop handles talks/cutscenes/match arrival continuously.
- `SelfTests/MinigameSelfTest.cs`: no post-warp settle wait; loop monitors `MinigameState()` every frame from jump onward so immediate minigame speed drops are not missed.
- `SelfTests/ResultsLoadFlashTest.cs`: explicitly counts frames while `LoadingScreen` is up across a room change; waiting for cover dismissal would defeat the test.

## EditMode tests & mutation check

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "WarpWait|Water|FallingWater|SelfTest"`: **151/151 passed** (0 failed, 0 skipped), including all 9 tests in `Tests/EditMode/WarpWaitTests.cs` (null snapshot, map mismatch, map change, map loading, view not loaded, cover up, control off with room shown, control mode, and 0-byte per-frame allocation check).
- Mutation check (reverted `WarpWait.IsReady` to `if (!world.PlayerControl) return false;`, ran `tools/unity.sh test EditMode "WarpWaitTests"`): **2/9 failed** (`ControlOffWithRoomShown_IsReadyInDefaultMode`, `IsReady_AllocatesZeroBytesPerFrame`), 7 passed; restored fix.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Live checks (x-left, `--headless`)

- **Baseline (165 player, `/data/progress/ffxu/165-mod-actions/linux64`):**
  - `--devsave=7 --look=remastered --selftest-water --water-warp=znkd07 --selftest-timeout=60`: exit 1, `ffx selftest: FAIL (water: warp to znkd07: timed out)` (`165-water-znkd07.log`).
  - `--devsave=7 --look=remastered --selftest-water --water-warp=bvyt10 --selftest-timeout=60`: exit 1, `ffx selftest: FAIL (water: warp to bvyt10: timed out)` (`165-water-bvyt10.log`).
- **Ours (`tools/unity.sh build linux64`, Succeeded 0 errors):**
  - `--devsave=7 --look=remastered --selftest-water --water-warp=znkd07 --selftest-timeout=120`: exit 0, `ffx selftest: PASS (water: water: switch, x1/x2/x4, visibility)`, 0 log-scan errors (`ours-water-znkd07.log`).
  - `--devsave=7 --look=remastered --selftest-water --water-warp=bvyt10 --selftest-timeout=120`: exit 0, `ffx selftest: PASS (water: water: switch, x1/x2/x4, visibility)`, 0 log-scan errors (`ours-water-bvyt10.log`).
  - `--devsave=82 --assume-focus --selftest-arena=probe --selftest-timeout=120` (control mode): exit 0, `ffx selftest arena: PASS (probed unlocked=True ...)`, 0 log-scan errors (`ours-arena-probe.log`).
  - `--devsave=7 --look=remastered --selftest-foliage=foliage-out --foliage-jump=17 --selftest-timeout=120` (look-only, non-cutscene): exit 0, `ffx selftest: PASS (foliage: pictures taken)`, 0 log-scan errors (`ours-foliage-jump17.log`).
- **Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/warp-settle tools/xleft.sh --host x-left sweep 7 15 27`):**
  - `7: PASS, checkpoint matched=True, mean=9.183`
  - `15: PASS, checkpoint matched=True, mean=6.897`
  - `27: PASS, checkpoint matched=True, mean=6.681`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.183 (0-255).`

## Cleanup & `.scratch/warp-settle/` leftovers

- Cleaned both boxes (`tools/xleft.sh --host x-left clean --all`, `tools/xleft.sh --host x-boss clean --all`), removed `.scratch/xleft/`, `.scratch/sweep/`, and `.build/player/`.
- Kept in `.scratch/warp-settle/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, and the 6 cited x-left run logs (`165-water-znkd07.log`, `165-water-bvyt10.log`, `ours-water-znkd07.log`, `ours-water-bvyt10.log`, `ours-arena-probe.log`, `ours-foliage-jump17.log`).
