ready 809e8a915

B566 xleft-builds-2: `tools/unity.sh` with `FFXU_UNITY_HOST=x-left`. The brief's four bugs are fixed, plus three found on the way.

**The four**
1. A remote run waits for the host's editor lock holding no local slot (`remote_wait_lock`).
2. No `cond && cmd` list ends a function, branch or loop in `unity.sh` or `release.sh`: `tools/tests/and_tail_scan.py` guards the class, `test_unity_exit_status.sh` proves a successful remote build exits 0.
3. Each remote run gets a private Xvfb. `DisplayServer.cs` guards the menus' construction-time `Screen` display questions (plus a source-scan test). An editor crash or a missing, empty or unfinished results XML is one FAIL line naming the crash line.
4. `FFXU_UNITY_REMOTE_TIMEOUT` (default 3600 s) bounds a hung remote editor: on expiry only that run's editor is killed, by exact PID, and the host lock freed (exit 124).

**Also found**
- A local editor that wrote its results but did not exit held its checkout's lock 12 min; the watchdog now finds the editor by command line.
- Tests that read files above the project failed on the host: `native/`, `docs/` and `tools/` are now synced beside the project.
- `WithADisplayTheGuardAsksUnity` forced Unity's monitor call and crashed a display-less editor; it is ignored where there is no display.

**Checks** (on 11f60c56c; later commits changed `docs/lanes` only)
- `bash -n` ok; and-tail scan 0; `test_unity_remote.sh` 15 ok, `test_unity_remote_guards.sh` 11 ok, `test_unity_exit_status.sh` 4 ok; the other five shell tests rc 0.
- `tools/unity.sh check`: compile ok. `tools/unity.sh test EditMode "DisplayServer|OptionsPanel|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 48/48.
- `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode "SettingsChoiceGroups|Modding"`: exit 0, real results XML, 566 total, 565 passed, 0 failed, 1 skipped (Api41, known); 3 min 28 s from a cold Library, 70 s warm.
- `FFXU_UNITY_HOST=x-left tools/unity.sh build linux64`: exit 0, "build linux64: Succeeded (0 errors)", player fetched; cold 27 min 46 s (e1c29b8ab), warm 74 s (3396a7dda). Not rerun later: nothing later touched a tool file.
- With `FFXU_UNITY_REMOTE_DISPLAY=0` (no display at all), `test EditMode DisplayServer` on x-left: 5 passed, 1 ignored, exit 0; before the test fix that run died in `GetDisplayLayout` and unity.sh named the crash line (exit 6).

**Choices and why**
- The time limit lives on the host, not an ssh timeout, so a dropped connection never orphans an editor.
- A complete results XML decides a test run, even with the editor hung.
- `GameHost.SendWindow` still asks Unity directly: player-only, never batch; left alone.
- Both boxes are clean.
