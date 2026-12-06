draft b345ab9f

# Lane B118 `test-timing`: real-time self-test key taps & windowed `xleft.sh --size`

## Shared helper and `--fps-cap`
- Added `Runtime/SelfTests/SelfTestInput.cs`: `SelfTestInput` (`DefaultHoldSeconds` 0.05 s, `DefaultReleaseSeconds` 0.04 s, `GameHoldSeconds` 0.12 s, `Tap`, `DoubleTap`, `TapAndWait`, `DoubleTapAndWait`, `TapPad`, `WaitUntil`, `WaitSeconds`, `Press`/`ReleaseKeys`/`SendPad`/`ReleasePad`/`RemovePad`/`Dispose`), timing holds/releases in real seconds from each delivery frame so a hitch cannot collapse a hold at high FPS while double taps stay inside `DoubleTap.DefaultWindow` (0.35 s) from 12 fps to 300+ fps.
- Added `SelfTestFpsCap` (`--fps-cap=N`, 1..1000) to reproduce slow-box frame rates; `ApplyFrameCap` lets `--fps-cap` override self-tests' 60 fps cap.
- Stayed in C# because self-tests drive Unity's InputSystem devices directly before/outside Lua mod hooks; nothing needed in Lua.

## Self-tests moved onto `SelfTestInput` (16)
`OpsCamerasQuickTest`, `OpsCamerasTest` (also replaced `Time.frameCount % 20` polling and waited for `Host.Game.IsPaused`), `OpsLayoutTest`, `ControlsTest`, `HotkeyCaptureTest` (also fixed Controls binding-row navigation past Click to move), `LauncherSelfTest`, `AtelViewSelfTest`, `RoomGraphSelfTest` (also real-time pad pan/zoom), `RoomWarpSelfTest`, `ModsSelfTest`, `ClickToMoveSelfTest`, `LiveLookSelfTest` (`Toast`/`Awkward` onto `TapAndWait`; `Proof`/`Bench` keep explicit 1-frame F7 press checks over `_input.Press`), `ResumeControlTest`, `CameraCullTest`, `GroundShadowSelfTest`, `ShadowSelfTest`.

## Virtual-input self-tests left unchanged (with why)
- `ShopSelfTest`: pad-only `PadTap`, already timed in real seconds (`WaitSeconds(0.14)` / `0.16`).
- `PcMenuBench`: pre-allocates `KeyboardState` structs to benchmark zero-allocation navigation.
- `SaveTest`, `UiSelfTest`, `MediaSelfTest`, `BattleCameraSelfTest`: `Update()` state machines (not frame-counted tap coroutines; `UiSelfTest` intentionally checks 1-frame Esc latency; `BattleCameraSelfTest` holds until arrival).
- `GameFramesTest`, `FxSelfTest`, `SaveGuardTest`, `TitleReloadTest`, `AspectShotsTest`, `BattleUiSelfTest`, `BattleWalkCheck`, `OverdriveSelfTest`, `ReviveTargetSelfTest`, `SensorSelfTest`: inject native scan codes via `GameHost.Tap`/`TapUpdates` (already timed in seconds or native updates).

## `tools/xleft.sh` windowed `--size`
- Windowed x-left runs pass `-screen-width W -screen-height H` (and `-screen-fullscreen 0` unless overridden after `--`) only when `--size` is given; omitting `--size` preserves the 1861×1024 default. Added `FFXU_XLEFT_GPU_LOCK` for scratch-lock testing and updated `--help` and `docs/dev-tools.md`.
- Measured on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/test-timing-scratch`, scratch lock):
  - `--size 1280x720 --shot`: `1280x720` PNG.
  - No `--size --shot`: `1861x1024` PNG (unchanged).
  - `--size 2560x1440 --shot` (Vulkan/Wayland): clamped by GNOME Shell to `1861x1024` PNG; `--size 1920x1080 -- -screen-fullscreen 1`: `1920x1080 FullScreenWindow`.
  - `--api glcore` (XWayland): `1920x1080` & `2560x1440` clamp to `1861x1011`; `1280x720` → `1280x683` (37 px title bar).

## Checks (in progress — final pass pending `b345ab9f` build)
- EditMode (`SelfTestInputTests|OpsCamerasTests|OpsCloseTests|OpsLayoutTests|DebugLauncherTests|ResumeControlTests`): initial pass 65/65 (22 in `SelfTestInputTests`); re-running on `b345ab9f`.
- Live (pre-review build `1a25d7f9`): x-boss `cameras` PASS (60.0 fps), `smoke` PASS, `overdrive` PASS, `walk` PASS, `cameras --fps-cap=15` PASS (avg 15.0 fps, 14.6 fps overall); x-left `smoke` PASS, `overdrive` PASS, `walk` PASS, `ops-layout` PASS, `controls` PASS. Final re-run of `cameras` (x-left + 15 fps) and `hotkey-capture` pending `b345ab9f`.
- Privacy: `python3 -I tools/check-privacy.py` clean.
