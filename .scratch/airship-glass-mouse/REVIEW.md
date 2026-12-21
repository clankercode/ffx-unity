land
reviewed head c2f4326aa

# Review: B586 airship-glass-mouse

Audited `006099086..734b222cf` against `docs/lanes/briefs/B586-airship-glass-mouse.md`, inspected all 14 runtime `PanelSettings` sites, verified the lane's stills and 60 fps clips in `.scratch/airship-glass-mouse/`, and fixed three bugs found during review.

## Owner asks check

1. **Wheel scroll + pointer highlight**: `AirshipUiCursor.Wheel` scrolls only `Top` (clamped `[0, Count - Visible]`), never `Index`; `AirshipUiScreen.Wheel` highlights the row under `_pointer` using logical `Cursor.Top * _rowH` so mid-ease mouse micro-moves never snap back; keyboard/pad `Step` and wrap behavior are unchanged. Verified in stills (`glass-wheel`, `readout-wheel`) and both 60 fps clips.
2. **Hover highlight + name tag**: Hovering a list row or any map mark (including all story destinations) highlights its row and raises its map label to priority 0. Verified in `glass-hover-story`, `readout-hover-story`, `glass-hover`, and clips.
3. **Cursor sound (SE 1)**: Decoded once off the main thread (`Task.Run`) via `FfxGame.ClassicSounds`/`ClassicSound` (48 kHz, 1 ch, 278 ms), cached in one `AudioClip`, played at `UserSettings.Current.Effects` (`AudioListener.volume` applies Master/Background), gated to one sound per row change / per frame / `MinInterval = 0.045s` (no wheel burst, 85 ms held-key repeat sounds normally, synthetic lock-step walk stays `quiet: true`). Added non-finite `now` guard in `AirshipUiCursorSoundGate.ShouldPlay`.
4. **More labels + non-overlapping rotation**: `AirshipUiLabelPlanner` shows every non-overlapping label (16 Glass / 21 Minimal in stills) and rotates crowded clusters round-robin every 4.5 s while isolated labels stay steady. Fixed external-cover collection and label fade/swap state machine bugs below.
5. **HUD sort order (`PanelSortOrder`)**: All 13 other runtime `PanelSettings` sites plus `AirshipUiScreen` now use `PanelSortOrder` (`AirshipScreen = 4 < ModPanels = 5 < SkipButton = 7 < GameUi = 10 < SkipTutorial = 11 < FpsHud = 40 < FpsOverlay = 41 < DevOverlay = 42 < LoadingScreen = 70 < SetupFlow = 80 < SavePagePreview = 100`). Nothing previously above the airship screen dropped below it; plugin windows (`ModPanels` and `GameUi`'s `ModWindows` / Completionist card), toasts and bug report now draw cleanly on top (verified in `glass-board-open`, `readout-board-switched`), and `HandleMouseInput` yields hover/click/back/wheel to any higher panel under the pointer. (Two standalone movie-benchmark self-tests `MovieFrameGenSelfTest` and `F11MovieFillSelfTest` still set `sortingOrder = 10`; intentionally left untouched as unrelated self-tests.)
6. **Clearer marks**: Every unique-UV destination in Glass and Minimal gets a dark halo, contrasting outer ring and inner diamond (discoverable in brass/amber, story in silver/white). Clear over both clouds and ocean in all stills.
7. **50% world-map rotation**: `AirshipHopMath.StepSlowOrbit` slows only the idle globe orbit to 50% (`OrbitSpeedScale = 0.5f`) while Glass/Minimal is open, leaving hop springs (`TravelOmega`, `CloseOmega`, `SpinOmega`, `LiftOmega`) untouched. Fixed counter-yaw leak on close so "The game's" look stays untouched and aligned.

## Findings and fixes

1. **Camera orbit counter-yaw leaked after screen close (`efcd8a249`)**
   - *Finding*: `AirshipUiCameraHop.Release()` cleared `_orbitSlowActive` without returning `_orbitCounterYaw` to `0`. Backing out to the game's `List / Input / Search` menu or switching to "The game's" look while still in room 382 left a permanent yaw offset on the 3D camera, misaligning the game's 2D map arrows/cursor from the globe.
   - *Fix*: `AirshipUiCameraHop.Advance` now springs `_orbitCounterYaw` smoothly back to `0` when `!_orbitSlowActive` (snapping cleanly to `0` at rest so `LateUpdate` stops touching the camera), while preserving continuity across same-frame Glass <-> Minimal switches. Added regression test `OrbitSlowCounterYawEasesBackToZeroAfterReleaseSoGameLookIsUntouched`.
2. **Per-frame `UQuery` / `GetComponent` allocations & phantom hidden-toast / off-screen bug-report covers (`b1ab941ba`)**
   - *Finding*: `RefreshExternalCovers` called `root.Q<VisualElement>(...)` 7 times every frame in `LateUpdate`, and `PointerOverHigherPanel` called `ui.GetComponent<UIDocument>()` every frame. Additionally, `CollectVisibleChildBoxes` treated always-present full-width transparent toast hosts (`look-toast-host`, `free-cam-toast-host`, `mod-stop-toast-host`) as solid full-width top-of-screen obstacles even when their toast boxes were translated off-screen, failed to filter off-screen closed `pc-report-layer` rects, and missed `pickup-feed` (under `ui-safe`).
   - *Fix*: Replaced per-frame `UQuery` with zero-allocation direct-child scans of `OverlayRoot` (and `ui-safe/pickup-feed`), used `Ui.Instance.OverlayRoot?.panel` in `PointerOverHigherPanel`, filtered rects outside the panel viewport, and descended through transparent full-width/full-height layout bars into their real boxes. Added regression test `ExternalCoverCollectionSkipsHiddenToastHostsAndClosedBugReportAndFindsVisibleOnes`.
3. **Label fade-out reversal stuck invisible, high-FPS fade-in restart, mid-swap overlap & NaN guards (`c2f4326aa`)**
   - *Finding*: If a label mid-fade-out (`LabelVis > 0.02`, target `0`) became wanted again at the same pose (e.g., hover leaving a neighbor), `PlaceLabels` set `LabelWanted = true` without re-targeting `LabelVis` back to `1`, leaving the label stuck invisible. At >350 fps during continuous orbit, freshly fading-in labels (`LabelVis <= 0.02`, target `1`) repeatedly re-entered `LabelPendingShow`. `BlockedByOutgoingLabel` also ignored labels mid-pose-swap (`Swapping && Shown != Want`), and `SwapStep` switched poses at midpoint without waiting for overlapping outgoing labels to fade below `0.02`. Finally, `AirshipUiLabelPlanner.Plan` did not filter non-finite `At` and `AirshipUiCursorSoundGate.ShouldPlay` did not reject non-finite `now`.
   - *Fix*: Reworked `ApplyMarkLabelPlan`, `BlockedByOutgoingLabel`, and `SwapStep` to resume unobstructed fade-outs, avoid resetting active fade-ins, block incoming and mid-swap labels against any overlapping outgoing or vacating label above `0.02` opacity, and guard non-finite `At`/`now`. Added regression tests `LabelFadeReversalResumesVisibilityAndNeverOverlapsMidSwap` and `PlannerAndSoundGateHandleEmptyAndNonFiniteInputsSafely`.

## Checks

- `python3 -I tools/check-test-filter.py --base ffxu-dev "AirshipUi|AirshipMap|AirshipLook|AirshipFixes|AirshipGlassMouse|AirshipHelper|CompletionistB572|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: ok (`2/2` touched test classes selected: `AirshipGlassMouseB586Tests` 14 tests, `AirshipLookTests` 35 tests).
- `FFXU_UNITY_HOST=x-left tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode "<filter>"`: `total=250, passed=250, failed=0, inconclusive=0, skipped=0` (16.48 s, all 14 `AirshipGlassMouseB586Tests` passed).
- `python3 -I tools/check-privacy.py`: clean.
- `git merge-base --is-ancestor ffxu-dev HEAD`: up to date (`ffxu-dev` at `006099086`).

## Follow-ups

- None blocking; optionally convert the two standalone movie-benchmark self-tests (`MovieFrameGenSelfTest.cs`, `F11MovieFillSelfTest.cs`) from literal `sortingOrder = 10` to `PanelSortOrder.GameUi` in a cleanup pass if desired.

## Owner check

On the Airship bridge in Glass and Minimal (and after switching back to "The game's" look): scroll the destination list with the mouse wheel and nudge the mouse to confirm the row under the pointer stays highlighted with a single FFX cursor click per row; hover unselected map marks to see their rings and name tags appear without overlapping each other or plugin windows/bug report/toasts; verify clicking a plugin window over the list does not click through; and check that the globe spins at half speed while Glass/Minimal is open and smoothly realigns when backing out to the game's own airship menu.
