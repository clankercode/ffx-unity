ready cacbec364

# B257 small-followups

1. **Non-UTF-8 args panic (`native/`).**
   - *Cause:* `std::env::args()` panics on invalid UTF-8 at `msg_skip.rs:139`, `message_text.rs:194`, `ffx-import/src/main.rs:35`. Census of `native/`: all other callers (`hook_census.rs`, `game.rs`, `message_text.rs:975`, `ffxu-cli`) already use `args_os()`; zero `env::args()` remain.
   - *Fix:* Pure `OsStr`-iterator parsers `trace_arg_present` (`msg_skip.rs:136`), `parse_albhed_test_override` (`message_text.rs:187`), `parse_cli_args` (`ffx-import/src/main.rs:41`) over `args_os()`. `ffx-import` accepts non-UTF-8 paths and reports bad UTF-8 subcommands on stderr.
   - *Tests:* `trace_arg_present_handles_non_utf8_os_args`, `albhed_test_override_handles_non_utf8_os_args`, `parse_cli_args_handles_non_utf8_paths_and_reports_bad_utf8_arg`; panic without fix.

2. **Stale battle camera bar bound (`BattleCameraBar.DrawnBound`).**
   - *Cause:* Static `DrawnBound` (`BattleCameraBar.cs:60`) was not cleared on HUD dispose/cover, so `ModWindows.cs:501` could avoid a stale rect after battle. Census of `Runtime/UI/Battle/` and `Battle*.cs`: no other stale static drawn rects (`BattleHudView.Current`, `OverdriveScreens.Current` already cleared on `Dispose`).
   - *Fix:* Owner tracking (`_boundOwner`); cleared in `BattleCameraBar.Dispose()` (`:82`, called from `BattleHudView.Dispose()` `:483`) and `BattleHudView.Cover(true)` (`:479`).
   - *Test:* `BattleCamerasTests.DisposingTheBattleHudResetsTheCameraBarDrawnBound`; without fix, `DrawnBound` stays `(800, 12, 220, 36)` after `Cover(true)`/`Dispose()`.

3. **Main-thread archive read (`FfxGame.ClassicModelBases`).**
   - *Cause:* `PartyPickerStage.StageGear` called `ClassicModelBases` synchronously on main thread per gear piece (14 calls, 2.032 ms, 27,520 B on devsave 109).
   - *Fix:* `LoadModelBasesAsync` (`PartyPickerStage.cs:969`) reads on `FrameWorkers.Run` in parallel with `g.Load`, deduplicates in-flight reads, caches per model (cap 256); `Advance` (`:1054`) awaits `BasesLoad` before `StageGear` (`:1136`).
   - *Test:* `PartyPickerTests.ModelBasesLoadRunsOffTheMainThreadAndCachesPerModel`; without fix, main-thread reads fail off-main-thread and single-read assertions.

4. **Failed hair job retry & dead code (`ClassicLibrary.Hair.cs`).**
   - *Cause:* `FailHairJob` cached plain on one worker exception without retry.
   - *Fix:* `_hairFailures` (`HairMaxFailures = 2`, `:32,:961`) logs once, drops job for one retry, clears on `FinishHairJob`, caches plain on failure 2. Removed `HairSurface.PinContacts`, `CastSplit`, unused `HairPrepared` timings (`ShapesMs`, `MaterialsMs`, `SlowReadMs`, `SlowWriteMs`, `SlowRead`, `SlowWrite`), `HairJob.Token`. Kept (read by `HairColdPrepTests`): `CaptureMs`, `UploadMs`, `SolveMs`, `BuildMs`, `LastHairPrepared`, `HairJobsAsked`, `HairJobsStarted`. Alloc counter and `--hair-gc-watch` untouched.
   - *Tests:* `HairColdPrepTests.AFailedHairJobRetriesOnceAndRecovers`, `ATwiceFailedHairJobCachesPlainAndLogsOnce`; without fix, failure 1 caches plain (`HairJobsStarted == 1`, `HairDraws == null`).

5. **Msg-skip self-test args.**
   - Recorded `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50 --language=en --assume-focus` in `docs/dev-tools.md:1764`, `MsgSkipTest.cs:23`, `Runtime/UI/README.md:667`.

## Checks (`cacbec364`)

- Native: `clippy` 0 warnings; `test`: `msg_skip` 8/8, `message_text` 33/33, `parse_cli_args` 1/1; `build linux` + `install-unity linux` OK.
- Unity: `check` OK; EditMode `BattleCamerasTests|PartyPickerTests|HairColdPrepTests|ClothListTests` (`FFXU_HD_CENSUS_DIR`): 86/86 pass.
- Picker first open (devsave 109, `x-left --exclusive`):
  - Before (`2a241052f`): gear bases 14 calls / 2.032 ms / 27,520 B; triangle worst 87.49 / mean 17.07 ms, gc 64,968,441 B; first open worst 35.34 / mean 13.86 ms, gc 93,056 B (`others 9.2%/10.6%, 800/500-875 MHz, CPU 66%/73%`).
  - After (`cacbec364`): gear bases 0 calls / 0 ms / 0 B; triangle worst 86.64 / mean 15.21 ms, gc 64,970,345 B; first open worst 36.17 / mean 13.53 ms, gc 51,248 B (`others 9.9%/15.4%, 800-805/500-875 MHz, CPU 54%/58%`); PASS (`gearReady 7`).
- Hair (devsave 52, `x-boss --headless`, `--selftest-hair-cost=3`): PASS default (7 actors, maxDisp 0.170, 0 B) & HD (6 actors, maxDisp 0.304, 0 B; drape + sheets).
- Msg-skip (devsave 27, warp 77,0, worker 12, `x-boss --headless`): PASS (Line 2 held 603 ms).
- Sweep `7 15 27` (`x-left`): 3/3 PASS, 3 exact map/update matches, mean RGB 9.434 / 6.918 / 6.683 (median 6.918, worst 9.434).
- Lua: stayed in Rust/C# (CLI parsing, HUD/asset lifecycle, worker scheduling, docs).
- Left in `.scratch/small-followups/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, cited logs (`picker-{before,after}.{log,gpu-others.txt}`, `hair-devsave52{,-hd}.log`, `msg-skip-devsave27.log`).
- Owner check: none visible in normal play.
