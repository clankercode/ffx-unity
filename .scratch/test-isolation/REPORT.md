ready c1459be7

# B125 test-isolation

## What depended on the machine

I ran the full EditMode suite twice before the fix, with `FFXU_DATA_DIR` pointing at two temp data folders:
A (`ClassicLook=true`, UiScale 1.3, FFXU `fps=K`, game Confirm on K) and B (`ClassicLook=false`, UiScale 0.8,
no rebinds), then diffed the per-test XML. Five results changed:

- `FfxuKeysTests.TheControlsPageHasBothColumnsAndRefusesAKeyTheOtherColumnHolds`
- `IntroFireTests.FireCatalogueReplacesKilikaGreatHallOneForOneAndFollowsLiveFpLifecycle`
- `IntroFireTests.FireRuntimeLocksFifteenKilikaTorchesZeroAllocAndIgnoresDegenerateCampfireSlots`
- `IntroFireTests.FireRuntimeParksCulledFiresAcrossCameraPansWithoutDuplicateSetupsOrGhostBurn`
- `IntroFireTests.FireRuntimeReleasesHiddenCardsOnRoomChangeWithoutRescanningStaleCapture`

A: 1805 total, 1793 passed, 5 failed. B: 1805 total, 1798 passed, 0 failed (7 skipped both). The fire tests
read `FireLook.On` -> `LiveLook.Classic`; the controls test assumed default bindings. Both pass after the fix.

## The writers and the rule

The writers were the OptionsPanel tests: `Change` -> `Persist(true)` -> `UserSettings.Save(Paths.Data)` for every
non-audio row stepped through `FocusAndStepRowForTest` (PcMenu, LiveLook, BackgroundPower, KilikaWoods, MsgSkip,
SkipFmv), plus `UserSettings.Current.Save(Paths.Data)` in `PcMenuTests` (removed).

One assembly-wide rule replaces hand-pinning: `[SetUpFixture] RealDataIsolation` and assembly-level
`RealDataIsolationAction` (ITestAction) point `Paths.Data` at a fresh temp folder per test and reset `UserSettings`,
`LiveLook`, `FfxuKeys` and `AlwaysAtOne.Forced` before and after. Tests that need a look or bindings pin them
explicitly (IntroFire, FfxuKeys). `UserSettings.Save` now throws under the fixture's `RealDataGuard` for the real
data folder or any non-temp folder. `RealDataIsolationTests` checks the temp path, that a real save throws, that a
temp save works, and that the real data is unchanged; the fixture hashes settings files per test and the whole
real data folder before/after the run (Unity's `TestResults.xml`, performance results and player logs excluded).
RULES now carries the test-isolation line.

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- Full EditMode after merging `ffxu-dev`, with the real `settings.json` set to Classic, then Remastered:
  both **1837 total, 1830 passed, 0 failed, 7 skipped**. Settings sha256 before/after:
  Classic `0f07c2e7…c59aac665ccd47477be` unchanged; Remastered `13be23e9…64cc0b7d` unchanged.
  The real settings were then restored to the lane's starting bytes (`e003a439…`).
- Player: not run; the runtime edits are test-only hooks and an inert-in-player guard, so player behaviour is
  unchanged. `tools/unity.sh build linux64` succeeded. xleft run folders were cleaned on both hosts.

Note: the real-data hash guard can see writes by *other* lanes' not-yet-isolated test runs on this shared box;
one pre-merge Remastered run failed that way and was rerun clean. After landing, other lanes inherit the fix.

Left in `.scratch/test-isolation/`: the A/B XML, final run logs/XML paths, settings hashes, check/build logs,
the run script, and this report.