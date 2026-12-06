review test-timing: land
9b5fbf7b

## Findings & fixes
- **Major — `Runtime/SelfTests/SelfTestInput.cs` (`SelfTestInput.FpsCap`, `SelfTestFpsCap.Install`)**: `--fps-cap=N` installed `SelfTestFpsCap` on any run, capping normal player runs, benchmarks, cost runs and `--selftest-background` and fighting `OptionsPanel`/`BackgroundPower` frame-limit/VSync settings; bare `--fps-cap` also failed to warn. **Fixed** (`b40c85f6`): added `SelfTestInput.AllowsFpsCap(string[])` to scope `--fps-cap` strictly to non-benchmark self-tests (warns and ignores on normal runs, benchmarks, `*-cost`/`*-bench`/`=bench`/`=cost`, `--selftest-background`, and invalid/bare values), updated `docs/dev-tools.md`, and added EditMode tests for `AllowsFpsCap` and single-hitch-in-middle `DoubleTap` (15/60/300 fps).
- **Minor — `Runtime/Look/LiveLook/LiveLookSelfTest.cs:76` (`Finish`)**: did not call `_input.Dispose()` immediately on timeout/failure (unlike the other 15 moved self-tests). **Fixed** (`4ebe547e`).

## Audit summary
- **Timing rule**: `SelfTestInput` uses `Time.realtimeSinceStartupAsDouble` (unscaled), measures hold (0.05 s) and release (0.04 s) from each delivery frame so holds/releases never collapse below 1 game update or native 30 Hz tick, and lands `DoubleTap` inside `DoubleTap.DefaultWindow` (0.35 s) across 12–300 fps and mid-tap hitches.
- **Self-tests**: all 16 moved tests use real-time taps/waits and dispose virtual devices in `Finish` and `OnDestroy`; every entry on the "left unchanged" list (plus newly merged `Spoils3DSelfTest` and `TorchBobSelfTest`) verified accurate.
- **`tools/xleft.sh --size`**: passes `-screen-width/-screen-height` (and `-screen-fullscreen 0` unless overridden) on windowed x-left only when `--size` is given; tmc/xvfb branches unchanged; `--help` matches measured PNGs; no B105 build tools touched.

## Checks (at `9b5fbf7b`, after merging `ffxu-dev` `8dcd10ca`)
- `tools/unity.sh check`: `FFXU compile ok`; `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- EditMode (`SelfTestInputTests|OpsCamerasTests|OpsCloseTests|OpsLayoutTests|DebugLauncherTests|ResumeControlTests`): **70/70 passed** (`SelfTestInputTests` **34/34**).
- Live release checks (`x-left` & hidden `x-boss`): `cameras` PASS (59.7 / 60.0 fps), `smoke` PASS, `overdrive` PASS (85/85 frames), `walk` PASS (45.7 / 45.8 u).
- Slow-box `x-left` `cameras --fps-cap=15`: PASS (`avg 15.0 fps`, overall `14.1 fps`, 302 frames in 21.4 s).
- Guard checks (`x-boss`): `--fps-cap=0` warned/ignored; non-selftest `--fps-cap=15` warned/ignored.
- Windowed `tools/xleft.sh` on `x-left` scratch lock: `--size 1280x720` → `1280x720 Windowed`; no `--size` → `current` (no size flags).
- `python3 -I tools/check-privacy.py`: clean; submodules untouched; both boxes cleaned (`clean --all`).

## Follow-ups
- None blocking. Optional: `OpsCamerasQuickTest` line 134 uses `Seconds(1)` after leaving Free rather than polling `State.Update > still + 10` as `OpsCamerasTest` does.
