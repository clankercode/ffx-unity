review test-isolation: land
84a298eb

Reviewed `d7fa7ee0` (merged `ffxu-dev` at `9fe2c277`, head `84a298eb`). Six real bugs found and fixed (one commit each):

1. **High — `[assembly: RealDataIsolationAction]` never ran** (`RealDataIsolation.cs:17-31`): Unity Test Framework walks ancestor `TypeInfo`s rather than assembly-level `ITestAction` attributes, so `BeforeTest`/`AfterTest` were dead code (all tests shared `_root`, no per-test reset or folder cleanup ran). Fixed by attaching `RealDataIsolationAction` as `IOuterUnityTestAction` directly on the global `[SetUpFixture] RealDataIsolation` (runs outside fixture `[SetUp]`/`[TearDown]`) and asserting per-test subfolder creation and cleanup (`84a298eb`).
2. **High — `[SetUpFixture]` missed global-namespace fixtures & could leave guard on** (`RealDataIsolation.cs:37-99`): `RealDataIsolation` lived inside `namespace FFXU.Tests`, wrapping only 1649/1837 tests; global-namespace filtered runs skipped `OneTimeTearDown`, `_root` was never cleared for repeat runs, and per-test dirs were never deleted in `AfterTest`. Moved to global namespace (wraps all 1852 tests), wrapped teardown/cleanup in `try/finally`, reset `_root`/`_testDir`, deleted per-test dirs in `AfterTest`, and expanded `ResetRuntime()` to cover remaining settings/look/key/override statics (`664d2043`, plus `ModelDetailSettings` from merged `ffxu-dev` in `14db22df`).
3. **High — 50.6 s snapshot overhead & missing Unity exclusions** (`RealDataIsolation.cs:102-165`): `RealDataSnapshot.All()` SHA-256 hashed 2.3 GB of `classic/` three times per run (16.88 s each) and did not exclude Unity-owned `prefs` or `Unity/` analytics, causing false failures from sibling Unity jobs. Excluded `prefs` and `Unity/`, added `dev-autosave-copies.json` per test, fingerprinted files >1 MiB by size+mtime, and documented the shared-box limit in `RealDataIsolation.cs` and `RULES.md` (`1693b5b4`).
4. **High — Runtime hooks compiled into players** (`Paths.cs`, `UserSettings.cs`, `FfxuKeys.cs`): Wrapped test hooks and `GuardTestSave` in `#if UNITY_EDITOR` so players are byte-for-byte unchanged (`d8b9df8a`).
5. **Medium — `Paths.IsTemporary` too narrow** (`Paths.cs:33-50`, `UserSettings.cs:284-296`): Accepted `Path.GetTempPath()`, `Application.temporaryCachePath`, and Unix `/tmp` (`/private/tmp`), rejected null/invalid paths and `RealData` subdirs, and added tests (`da024a09`).

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (before and after fixes).
- Filtered `RealDataIsolationTests|AlwaysAtOneTests`: 24/24 passed (1.90 s).
- Full EditMode Classic (`0f07c2e7…47477be` unchanged before/after): **1852 total, 1845 passed, 0 failed, 7 skipped** (13.06 s; `TheRealDataFolderIsUnchangedByTheRun` 0.51 s vs 16.88 s before).
- Full EditMode Remastered (`13be23e9…64cc0b7d` unchanged before/after): **1852 total, 1845 passed, 0 failed, 7 skipped** (13.64 s).
- Owner `settings.json` restored byte-for-byte (`6b91f93c…4eedb21`), no `/tmp/ffxu-editmode-*` left, `python3 -I tools/check-privacy.py` clean.

## Follow-ups

- None blocking. Documented limit: until every active lane merges B125, a concurrent pre-B125 EditMode run (or a live player on the default data folder) writing `settings.json` directly can still trip the real-data snapshot.

Merged ffxu-dev at 67e3ad3f (B122 fire tests kept with the look pin); IntroFireTests|FireCatalogue|RealDataIsolationTests 38/38.
