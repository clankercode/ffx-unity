review quit-codes: land
reviewed head a0a245249

## Findings and fixes

- **Fixed** `738a83e2d` (`QuitCodesTests.cs:16-341`): `StripCommentsAndStrings` did not skip preprocessor directive lines (`#region`, `#warning`, `#error`, `#pragma`), so an apostrophe or quote there started a char/string literal and could swallow later raw quits; it also missed `using` aliases (`using App = UnityEngine.Application`), `using static`, verbatim `@` identifiers, and C# 11 raw string literals (`"""..."""`). Hardened the scanner and regexes and added unit tests covering all four.
- **Fixed** `a0a245249` (`MovieView.cs:1894-1944`, `QuitCodesTests.cs:149-159`): `MovieView.Quit(nonZero)` only set `Environment.ExitCode` on the `Instance == null` branch (missing direct non-zero callers over an active movie), and `MovieView.QuitFrom` unconditionally overwrote `_quitCode = exitCode` on the `!isActiveAndEnabled` direct-quit fallback even if a non-zero quit was already under way. Moved the `#if !UNITY_EDITOR` `Environment.ExitCode` assignment to the top of `MovieView.Quit` and added `MovieView.ResolveQuitCode` (tested) so an in-flight non-zero code is preserved while a fresh `0` ask still resets `_quitCode` when no quit is under way.
- **Live proof gap verified (`MovieCloseTest.cs:576-596`)**: `--movie-quit-raw=1` intentionally remains on the allow-list as B229's `WantsToQuit` harness and still exits `0` over a movie (Unity's `wantsToQuit` does not pass `Application.Quit`'s exit code). Ran an exact like-for-like before/after using migrated `ShadowHarness.cs:227` (`--devsave=22 --shadow --shadow-strict --shadow-plant=0 --shadow-seconds=8`, 1 mismatch over `LCI_jp.webm`, no `FAIL` line): `ffxu-dev` (`fc0584384`) exited `0`; `a0a245249` exited `1`.

## Checks on `a0a245249`

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode` (full): **2985 passed, 0 failed, 19 skipped** (3004 total; `QuitCodesTests` **7/7** in **0.574 s**).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Live (`x-boss`, hidden, 0 error lines each):
  - Like-for-like over `LCI_jp.webm` (`--devsave=22 --shadow --shadow-strict --shadow-plant=0 --shadow-seconds=8`): before (`fc0584384`) **exit 0** (refused by hook, `Environment.ExitCode` 0); after (`a0a245249`) **exit 1** (clean close via `SelfTestExit.Quit(1)`).
  - `--movie-quit-raw=1` harness (`a0a245249`): **exit 0** (expected; hook harness).
  - `--movie-quit-code=1` (`a0a245249`): **exit 1**.
  - Pass self-test (`--selftest-devsave --devsave=7`): `PASS`, **exit 0**.
  - Failing self-test outside movie (`--selftest-plant-stall --selftest-stall=1 --devsave=7`): `FAIL`, **exit 1**.
- `sweep 7 15 27` (`x-left`): **3/3 PASS, 3/3 exact** map/update matches, median/worst mean RGB diff **6.896 / 9.224**.
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Both box folders cleaned (`x-left`, `x-boss`).

## Judged from code only

- Mechanical migration (105 files, 107 sites): verified programmatically (0 non-mechanical line diffs) plus manual inspection of 25+ sites (`Boot`, `ClassicFrameTimes`, `GameHost.FailStartupPack`, `SetupFlow`, `SetupSea`, `ShadowHarness`, benches, self-tests) and all `Task.Run`/`Thread`/`async` files — exit codes and `#if !UNITY_EDITOR` guards unchanged, all calls on main thread, `MovieView.Instance == null` early-boot sites quit immediately with `exitCode`.
- `Environment.ExitCode`: never written in Editor (`#if !UNITY_EDITOR`); never set non-zero in normal play or PASS runs; sticky non-zero on a failed self-test whose quit was refused matches `_runFailed` and `BeginQuit`.
- `MediaSelfTest.cs:654-667` 15 s fallback thread: `IsBackground = true`, `#if !UNITY_EDITOR`, passes `code` to `Environment.ExitCode` and `Environment.Exit(code)`; not induced to stall 15 s live.
- Inactive `MovieView` fallback path covered by unit test only; IL2CPP player not built.

## Follow-ups

- None blocking; IL2CPP player run remains tracked under B229's follow-ups.
