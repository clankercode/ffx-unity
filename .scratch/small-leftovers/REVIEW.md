review small-leftovers: land
22834a4f

# B207 small-leftovers review

## Findings and fixes

1. **Medium — stale `_ffxu_see_from` restore at `context.Submit()` (`SeeThroughFade.cs:66-79`, `OffscreenRoomClip.cs:27-39`) — fixed (`f7afb865`).**
   `beginContextRendering` stages (`SpoilsModelStage`, `PartyPickerStage`, `BattlePortraits`, `EnemyModelPreview`) captured `_ffxu_see_from` before `SeeThroughFade`'s `beginCameraRendering` ran; at `context.Submit()`, their buffered `OffscreenRoomClip.End` ran after `SeeThroughFade`'s immediate `Shader.SetGlobalVector` and overwrote `_ffxu_see_from` with a stale/zero vector. `SeeThroughFade` now also records `_ffxu_see_from` on `ScriptableRenderContext` with a reused `CommandBuffer` (0 B/frame) while keeping the immediate global current for `WaterRuntime.RecordRenderGraph`. Added `SeeThroughFadeRecordedOnContextOverridesStaleStageRestore` + zero-alloc checks (`OffscreenStageTests.cs:160-239`); tightened the stage census (`OffscreenStageTests.cs:67,90`) to require `SetRenderTarget(`.
2. **Medium — incomplete paused-skip invalidation (`PyreSmoke.cs:831,864,1032-1068,1334`) — fixed (`c9b1e760`).**
   `CameraChanged` missed custom `projectionMatrix` squeeze/shift (`m00`/`m02`/`m12`), `farClipPlane` (used by placed-fly frustum culling), and `scaledPixelWidth/Height` (render scale); placed-fly `TickInner` and `Enqueue` did not check `_builtByJobs != UseJobs`; burst expiry did not clear `_builtValid`. Fixed all three and added `PausedSkipRebuildsOnCustomProjectionFarClipUseJobsAndClearPlaced` (`PyreSmokeTests.cs:1058-1152`).
3. **Minor — cost log context omitted in `REPORT.md` (verified clean).**
   Both before/after logs had quiet GPU/CPU (`others 0.9%/0.8%`, `shader 800-800 MHz`, `box CPU 11%/9%`).

## Checks (after fixes, `22834a4f`)

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Pyre|PyreSmoke|Spoils|PartyPicker|Portrait|LoadingView|EnemyModel|SeeThrough|OffscreenStage"`: **222/222 passed** (before fixes: 220/220).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`7: mean=9.349`, `15: mean=6.895`, `27: mean=6.68`; median/worst `6.895 / 9.349`, 3 exact matches).
- Live paused check on x-left (`--selftest-fx-pyreflies --devsave=7 --battle=3,0,0 --fx-pause-check`, added in `22834a4f`, log `.scratch/xleft/20261210-111601-2376555.log`, shots `.scratch/small-leftovers/review-pause-shots/`): **PASS** (`held(showing=1,idx=18,builds=+0,skips=+9) resize(1861x1024->1024x576,builds=+1,holdBuilds=+0,holdSkips=+8) x2(builds=+0,skips=+7,drift=0) f7Classic(classic=True,showing=0) f7Back(classic=False,builds=+1,holdBuilds=+0,holdSkips=+6)`), 0 exceptions; GPU during run: `others 0.6% avg, 1.1% max, shader 800 MHz, box CPU 36% avg`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

Win a battle in a 21:9 2D room on Remastered and open results/party picker: 3D spoils, portraits and party models render whole without edge clipping, and third-person see-through stays active while a stage draws. Pause during a battle with pyreflies rising, then resize the window, switch ×1/×2/×4 and press F7: flies stay frozen while paused and redraw cleanly after resize or F7.

## Follow-ups

None.
