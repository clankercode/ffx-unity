land with follow-ups

# Review: lane/test-hold-resets (f4bb697f7), medium effort

Reviewer: glm-5.4. One review commit on top: **c4cd62421** (one line in `ResetRuntime`). Nothing in f4bb697f7
needed a fix.

## Verdict

`ResetRuntime()` calling `MapLayers.ClearUiOverlayHoldsForTest()` and `MessageView.ClearHiddenMessageWindowsForTest()`
is correct and safe before and after every test. A census of the `ForTest` clearers in `Runtime/` found one more
registry of the same class that the reset missed (`ClipOverrides`); it is added in c4cd62421. Everything else that
is missing is either not a set of holds, hides or overrides, or not safe to clear blind, and is listed as follow-ups.

## 1. The two calls (correct and safe)

Paths below are under `unity/FFXUnity/Assets/FFXU/`.

- **No NRE with nothing held.** Both clearers are `Dictionary.Clear()` on `static readonly` fields made inline
  (`Runtime/MapLayers.cs:122` and `:154`, `Runtime/UI/MessageView.cs:225` and `:287`), so each is a no-op on a
  fresh domain. The change also makes the first `ResetRuntime` of a run the first thing to touch both types
  (`ResetRuntime` named neither before). That is harmless: neither has a static constructor, `MapLayers` holds plain
  data and `Shader.PropertyToID` ints, and `MessageView`'s `static readonly` fields are plain data plus five
  command-line switches (`Runtime/UI/MessageView.cs:1577`, `:1841`, `:1845`, `:1851`, `:1868`) read from
  `GameSettings.Args`, which is fixed at process start (`Runtime/GameSettings.cs:13`) and has no test setter.
- **Nothing is cleared mid-test.** `ResetRuntime` is private. Its callers are `BeforeTest` (before each test's
  `[SetUp]`, after the fixture's `[OneTimeSetUp]`), `AfterTest` (after `[TearDown]`), `EnsureRun` (`[OneTimeSetUp]`)
  and `[OneTimeTearDown]`. No test calls those entry points itself.
- **No test relies on a hold outliving its test.** The only test users of the two seams are `AirshipMapSeamTests`
  (fake `new object()` owners, each in its own `try/finally`). The only runtime owner is `AirshipMapBoardHost`
  (`Runtime/AirshipMap/AirshipMapBoardHost.cs:243-244`), a MonoBehaviour with no `ExecuteAlways` that no EditMode
  test makes or ticks.
- **No other thread reads the sets.** `OverlayHolds` is read only in `MapLayers.Tick` (`Runtime/MapLayers.cs:642`,
  `:652`); `HiddenWindowHolds` only in `WindowHiddenByOwner`, called from `HideMessageWindow`
  (`Runtime/UI/MessageView.cs:243`) and `SyncOwnerHide` (`:2458`). Both are main thread.
- **The lead's full run, read from the XML**: `.scratch/unity-EditMode.fividQyl.xml`: total 6841, passed 6791,
  failed 0, skipped 50.

One caveat, not reachable in EditMode (follow-up 1): each clear drops the owners' entries without telling the
owners. A `MessageView` window already hidden keeps `HiddenByOwner` and its hidden plate until the window is made
again or a hold moves on it (`Runtime/UI/MessageView.cs:1988`, `:243`, `:2456-2462`), and
`AirshipMapBoardHost._uiHeldFor` (`Runtime/AirshipMap/AirshipMapBoardHost.cs:70`, `:238-245`) would keep the host from
re-applying its hold until its phase changed. EditMode has neither: `Ui.Instance` is nulled in `OnDestroy`
(`Runtime/UI/Ui.cs:1556`), and no test makes a board host.

## 2. Other static hold/hide/override sets with a `ForTest` clearer

Method: every static method in `Runtime/` named `(Clear|Reset|Restore|Release|Drop|Forget|Unpin|Unlock|Remove|Purge)
*ForTest(s)` (51; a second pass with the verb anywhere in the name found no more), compared with `ResetRuntime` by
declaring type, plus a census of the 167 static `HashSet`/`List`/`Dictionary`/`Queue` fields in `Runtime/`.
Before the review commit: 25 of the 51 used, 26 missed. After it: 26 used, 25 missed.

### Same class, missed: one. Added in c4cd62421

- `ClipOverrides.ResetForTest()` at `Runtime/Animation/ClipOverrides.cs:210`. The clip registry is the same shape as
  the two sets of f4bb697f7: owner-registered overrides in a static `List` and `Dictionary` (`:46-47`, each with an
  `Owner`), Register / Clear / ClearOwner. A test that fails between Register and Clear leaves its clip on every later
  test's rigs, and `AllowInClassic` on. A no-op while nothing is registered, main thread only, and
  `ClipOverrideTests` and `ModdingTests` already reset it at the same boundaries.

### Missed, one line each, but not a set of holds, hides or overrides: not added

- Owner-held statics: `WalkFloor.ResetForTest()` (`Runtime/Rooms3D/WalkFloor.cs:48`),
  `RoomUnderFloor.ResetForTest()` (`Runtime/Rooms3D/RoomUnderFloor.cs:65`; also sets a shader global and unhooks a
  render callback), `WalkModel.ResetForTest()` (`Runtime/WalkModel.cs:477`).
- Scalar overrides: `ClothModes.ResetForTest()` (`Runtime/Animation/ClothChains.cs:58`),
  `SoundtrackToggle.ClearForTest()` (`Runtime/UI/SoundtrackToggle.cs:34`, includes `HoldTicketForTest`),
  `AllocCounter.ResetSourceForTest()` (`Runtime/Debug/AllocCounter.cs:128`, under `#if UNITY_EDITOR`).
- Set by the mod loader: `ModActions.ResetForTest()` (`Runtime/UI/ModActions.cs:310`),
  `AbilityPageActions.ResetForTest()` (`Runtime/UI/FieldMenu/AbilityPageActions.cs:80`),
  `ModLogBook.ResetForTest()` (`Runtime/UI/ModLogBook.cs:115`), `ItemIcons.ResetForTest()`
  (`Runtime/UI/ItemIcons.cs:256`; also releases a texture).
- Needs care: `ReserveIdle.ResetForTests()` (`Runtime/ReserveIdle.cs:386`) clears three `*Override` readers and
  caches under a lock that worker threads write.

### Not the class: caches and diagnostics, left alone

- Caches: `GameSkeletonTopology.ResetForTest()` (`Runtime/Animation/RetargetClipPose.cs:99`),
  `RigMaps.ResetForTest()` (`Runtime/Animation/RigMap.cs:365`), `RagdollModels.ResetForTest()`
  (`Runtime/Battle/Ragdolls/RagdollModels.cs:139`), `BattlerPoints.ResetForTest()`
  (`Runtime/UI/Battle/BattlerPoints.cs:306`), `HintLine.ResetForTest()` (`Runtime/UI/Text/HintLine.cs:267`).
- Diagnostics and log de-duplication: `CachedDraws.ResetForTest()` (`Runtime/CachedDraws.cs:49`),
  `HairPrepCost.ResetForTest()` (`Runtime/Look/Hair/HairPrepCost.cs:411`),
  `AmbientOcclusionSettings.ResetWarningForTest()` (`Runtime/Look/AmbientOcclusion/AmbientOcclusionSettings.cs:77`),
  `CameraNotice.ResetForTest()` (`Runtime/Cameras/CameraNotice.cs:23`),
  `MessageView.ResetUnknownLogForTest()` (`Runtime/UI/MessageView.cs:1010`),
  `SelfTestRates.ResetForTests()` (`Runtime/SelfTests/SelfTestRates.cs:251`).

### Not for a per-test reset

`ActorFadeDepth.ResetForTest()` (GPU slot pool), `LiveLook.ForgetForTest()` (the reset pins `ResetForTest` on
purpose), `EffectDrawView.ResetVerifyForTest()` (`Runtime/Effects/EffectDrawView.Verify.cs:65`: clears the hook
flag without removing the hook).

### Outside the `ForTest` list, but the same leak and worse: GameInput's static input holds

`ResetRuntime` resets `GameInput.SuppressGameMouse`, `GameInput.SuppressDirectionalInput` and the pause-key withhold
(`Tests/EditMode/RealDataIsolation.cs:233-235`) and `CameraModes.ResetForTest()` does not release the input hold
(`Runtime/Cameras/CameraModes.cs:298-303`). The rest is patched by hand in three fixtures' `[SetUp]` and in two
helpers' `try/finally`: `GameInput.HoldAll`, `.HorizontalListNav`, `.OwnModeDrawn`, `.OwnModeKeys`, `.Turn`
(`Tests/EditMode/GameInputSpeedTests.cs:40-46`, `BlitzDiagonalsTests.cs:39-43`, `CursorSoundInputTests.cs:36-42`,
`GilEntryTests.cs:397-403`, `FreeCameraKeysTests.cs:722-725` and `:759`). `GameInputSpeedTests.cs:289` sets
`GameInput.HoldAll = true` in a test body and its `[TearDown]` (`:51-61`) puts back only `OwnModeDrawn` and
`OwnModeKeys`. A leaked `HoldAll` turns `canSend` off for every later test's real keys (`Runtime/GameInput.cs:212`,
`:1068`). With no clearer at all (private): `WithholdPending[256]`
(`Runtime/GameInput.cs:190`; `ClearPauseKeyWithholdForTest` at `:205` covers the pause-key ask only),
`_withholdPadButtonsPending` (`:192`), `_blockHeldPending` (`:193`), and the static hook `BeforeMousePoll` (`:649`).

Static hooks with no clearer, undone only by a test's `finally`: `AirshipMapBoardHost.NavMapReader` and
`NavMapListReader` (`Runtime/AirshipMap/AirshipMapBoardHost.cs:31`, `:40`), `AirshipMapScreens.Factory`
(`Runtime/AirshipMap/AirshipMapScreen.cs:42`; `AirshipMapSeamTests.cs:263`).

## Follow-ups

1. Complete the two clearers for a live owner: after `HiddenWindowHolds.Clear()`, re-sync the live windows (loop
   `SyncOwnerHide`), so a live `Ui` can never keep a stale hidden plate. Unreachable in EditMode today.
2. Add `GameInput.HoldAll = false;` beside the two `GameInput` flags `ResetRuntime` already resets, and the other
   four the fixtures patch by hand (`OwnModeKeys`, `OwnModeDrawn`, `HorizontalListNav`, `Turn`); widen
   `ClearPauseKeyWithholdForTest` (or add a `GameInput.ResetForTest`) to drop the pending asks.
3. Decide case by case on the one-line candidates above (`ClothModes`, `SoundtrackToggle`, `WalkModel`,
   `ModActions`, `AbilityPageActions`, `WalkFloor`, `RoomUnderFloor`), then a small reset for the three airship-map
   static hooks.

## Verification (review commit c4cd62421)

Script: `.scratch/test-hold-resets/verify.sh`, each step fails on its own; output in
`.scratch/test-hold-resets/verify.out`.

- `tools/unity.sh check`: `FFXU compile ok` (the editor path: this worktree has no quick-compile stamp).
- `tools/unity.sh test EditMode 'AirshipMapSeam|MessageView|MapLayers|UiOrderTests'` (the lead's filter): 80 run,
  80 passed, 0 failed (`.scratch/unity-EditMode.fOqTeyAG.xml`).
- `tools/unity.sh test EditMode 'ClipOverride|Modding'` (the tests that register clip overrides): 485 run, 484
  passed, 0 failed, 1 skipped (`.scratch/unity-EditMode.yzJt9VY8.xml`).
- `tools/unity.sh test EditMode` (the reset runs around every test, so the full suite): total 6841, passed 6791,
  failed 0, skipped 50 (`.scratch/unity-EditMode.yZQ1URR5.xml`): the counts of the lead's run.

All four steps ran from one script in 5 minutes (03:10 to 03:14 UTC); `git status` afterwards shows only the
`QualitySettings.asset` modification that was there before the review, left alone as asked.

Not verified: the follow-up candidates were read, not tried; none of them was added or run. PlayMode tests are a
separate assembly with no `RealDataIsolation` and were not run.
