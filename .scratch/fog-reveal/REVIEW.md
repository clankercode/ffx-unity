land
reviewed head 2cb6fbe24

## Summary

Independent review of lane B397 (`lane/fog-reveal`, implementer head `7b1e76be2`). Merged `ffxu-dev` (`91ecbc0ac`) and rebuilt/installed `libffx_unity_core.so`. Audited the Remastered fog reveal animator, room/save load snapping, Classic parity (`upstream/ffx-rust/crates/ffx-field/src/guide.rs`), Settings › Interface rename and general `.pc-setting-desc` row description slot, and Lua API 19 (`ffxu.map.fog()` + `docs/modding.md`). Fixed three real issues found during review, each in its own commit with failing-first EditMode tests, and verified live on `x-left` and `x-boss` (developer saves only) plus the `7 15 27` sweep.

## Findings and Fixes

1. **Adjacent walking reveals restarted already-fading cells, and newly revealed adjacent markers popped at alpha 1.0 (`bf6b348ad`)**
   - *Cause:* `MapFogRevealState` tracked `_start[i]` per blurred 128×128 texel. Because the 3-pass 5-tap Gaussian blur has a 6-texel (3-cell) support with tail weights above `Epsilon = 1e-4f`, revealing any cell within 3 cells bumped `next > _target[i] + Epsilon` and reset `_start[i] = relNow`, stalling cubic smoothstep back to zero velocity on every walking step (most visibly at ×4). Likewise, `SampleRevealProgress` returned `1f` whenever `_from[idx] > 0.05f`; since blur from an already-revealed cell bleeds `0.10–0.35` into its unrevealed neighbour, markers newly discovered in an adjacent cell popped in at full alpha.
   - *Fix:* Track reveal start times per 64×64 cell (`_cellStart[4096]`, cutting lazy memory from ~320 KB to ~144 KB) and apply the linear 3-pass separable Gaussian blur over the active (+ just-finished) cell sub-rectangle padded by 12 texels (`MapFog.BlurPassesSubRect`). Adjacent reveals never restart earlier cells, settled bytes match `MapFog.BuildSmoothMask` bit-for-bit, `SampleRevealProgress` returns `1f` for settled cells (zero dip on already-revealed edge markers) and eases `0→1` for brand-new adjacent cells, and settled `Tick` remains an O(1) 0 B/frame no-op with zero GPU uploads.
   - *Failing-first tests (`MapFogTests`):* `AdjacentWalkingRevealDoesNotRestartOrStallEarlierCells` (failed: cell `(20,20)` stalled at `24`, expected `>= 28`) and `BrandNewMarkerAdjacentToRevealedCellFadesInFromZero` (failed: `Expected: less than 0.05f, But was: 1.0f`).

2. **Premature `_fogSnapNext` clear during room load / 0-bit guide attach and Esc-still final-frame revision (`69b9ce247`)**
   - *Cause:* `MapView.PollFog` and `NotifyFogSettingChanged` cleared `_fogSnapNext = false` whenever `_renderer != null && maskOn`, even while `!_roomReady`, while `MapChange`/`SceneLoading`/`MapLoading` was still active, before `Guide_RevealFog` revealed initial bits (`_fogRevealedBits == 0`), or when Lua `ffxu.map.fog()` called `PollFog` before `MapView.Tick` ran. That could let a room's initial reveal fade from black instead of snapping. Separately, if `TickFog` settled (`FogAnimating` `true → false`) on a frame where every texel was already quantized at its final R8 byte, `FogUiRevision` did not increment for `PauseInfoView`.
   - *Fix:* Extracted `MapView.ApplyPolledFog`, checked live world loading flags inside `PollFog`, kept `_fogSnapNext` pending until `!loading && _roomReady && _fogRevealedBits > 0` (clearing cleanly on the first settled ready poll too), and bumped `FogUiRevision` when `TickFog` transitions from animating to idle.
   - *Failing-first tests (`MapFogTests`):* `NotifyFogSettingChangedKeepsSnapPendingWhileRoomNotReadyOrEmpty` (failed: `Expected: True, But was: False`), plus `RoomLoadWithZeroInitialBitsAndMidLoadPollsSnapsFirstReveal` and `TickFogBumpsFogUiRevisionWhenAnimationSettlesWithoutByteChange`.

3. **Whitespace-only row descriptions and `ScrollRowIntoView` visibility guard (`2cb6fbe24`)**
   - *Cause:* `OptionsPanel.AttachDescription` checked `string.IsNullOrEmpty` instead of `string.IsNullOrWhiteSpace`, so a whitespace-only string would add a blank `.pc-setting-desc` label taking vertical height, and `ScrollRowIntoView` scrolled `DescriptionLabel` without checking `row.IsVisible`.
   - *Fix:* Guarded with `string.IsNullOrWhiteSpace` and `row.IsVisible`.
   - *Failing-first & coverage tests (`SettingsChoiceGroupsTests`):* `WhitespaceOnlyDescriptionCreatesNoDescriptionElement` (failed: `Expected: null, But was: "   \t  "`) and `LongRowDescriptionWrapsCleanlyAcrossScalesAndAspectsWithoutAffectingEmptyRowsOrFocus` across 16:9 (`1920×1080`) and 21:9 (`2560×1080`) at UI scale 85/100/125/200%, verifying empty rows take 0 height, removed `"Map"` header stays gone, row hit area/focus/picking are unchanged, and long descriptions wrap cleanly inside page bounds.

## Audit Notes

- **Game time vs real time (×1 and ×4):** The fade uses wall-clock real time (`Time.realtimeSinceStartupAsDouble`), independent of `UserSettings.Speed`. That matches the brief and keeps ×2/×4 exploration smooth instead of flashing in a few frames; with `bf6b348ad`, rapid ×4 cell reveals no longer stall earlier cells.
- **Save loads & Classic parity:** Verified `BitmapLostBits` snaps immediately and clears `_cellStart` with zero stale cells. Independently verified against `upstream/ffx-rust/crates/ffx-field/src/guide.rs`: only `0x246` (`sins02`), `0x248` (`sins04`), `0x24e` (`omeg00`), and `0x24f` (`omeg01`) write `guide + 0x70`, and `rcbg_guide_update_walk` emits binary quads with no fade, so Classic staying instant matches the game.
- **Settings persistence & grouping:** `UserSettings.Minimap.FogOfWar`, `UserSettings.Minimap.RoomNumber`, `--minimap-fog`, and `--minimap-room-number` are untouched (labels-only rename; old `settings.json` files load unchanged). Removing the unclosed `"Map"` header fixes visual grouping on Settings › Interface.
- **Lua (`ffxu.map`):** `ffxu.map.fog()` and `ffxu.map.revealed_share()` (`ModHost.Api19.cs`, `ModRuntime.cs`) remain accurate and read-only; `docs/modding.md` matches the renamed `"Minimap: fog of war"` toggle.

## Checks

- `tools/native.sh build linux && tools/native.sh install-unity linux` (after `ffxu-dev` merge): exit 0, installed `libffx_unity_core.so`.
- `tools/unity.sh check` (at `2cb6fbe24`): `FFXU compile ok`, exit 0.
- `tools/unity.sh test EditMode "MapFog|Map|PcMenu|SettingsChoiceGroups|Options|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` (at `2cb6fbe24`): 414 total, 411 passed, 0 failed, 3 unrelated RigMap skipped, exit 0.
- `tools/unity.sh build linux64` (at `2cb6fbe24`): `FFXU build linux64: Succeeded (0 errors)`, exit 0.
- Live 60 fps clips inspected: implementer's `sins02` clips (`before-remastered.mp4`, `after-remastered.mp4`, `after-classic.mp4`) plus our own `omeg00` clips on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fog-reveal-review`, `--devsave=108 --map-jump=0x102,0`):
  - ×1 Remastered: `PASS (bits=29->35 frames=255 skipped=0 animFrames=60)`, 0 exceptions (`evidence/strip-omeg00-x1.png`).
  - ×4 Remastered (`--speed=4`): `PASS (bits=29->51 frames=255 skipped=0 animFrames=164)`, 0 exceptions (`evidence/strip-omeg00-x4.png`).
- Live `--map-fog-check` in `omeg00` on `x-boss` (`--devsave=108 --map-jump=0x102,0`): `PASS (before=29 walk1=67 hiddenWalk2=104 reload=104 share=0.123, passWhenOff=False passWhenOn=True)`, 0 exceptions.
- Live Settings › Interface captures on `x-boss`: `2560×1080` at `125%` (`evidence/settings-21x9-125.png`) and `1920×1080` at `85%` (`evidence/settings-16x9-85.png`), both `PASS`, 0 exceptions.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fog-reveal-review tools/xleft.sh --host x-left sweep 7 15 27`: `3/3 PASS; 3 exact map/update matches; 3/3 within 12/255; mean 9.262 / 6.893 / 6.681`, exit 0.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Cleanup: `tools/xleft.sh --host x-left clean --all` (554M removed) and `--host x-boss clean --all` (399M removed); temp `.scratch/` logs/XML/sweep/xleft deleted.

## Follow-ups

- None blocking landing. (Optional minor doc polish in a future pass: `Runtime/Map/README.md` still says "per-texel start time" where `MapFogRevealState` now tracks per-cell start times before the Gaussian blur; filling descriptions for the remaining Settings rows is a planned follow-up lane.)
