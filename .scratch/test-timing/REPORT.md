ready 1badc644

# Lane B118 `test-timing`: real-time self-test key taps & windowed `xleft.sh --size`

## Shared helper & `--fps-cap`
- Added `Runtime/SelfTests/SelfTestInput.cs` (`SelfTestInput`: 0.05 s hold, 0.04 s release, 0.12 s `GameHoldSeconds`, `Tap`, `DoubleTap`, `TapAndWait`, `DoubleTapAndWait`, `TapPad`, `WaitUntil`, `WaitSeconds`, `Press`/`ReleaseKeys`/`SendPad`/`ReleasePad`/`RemovePad`/`Dispose`). Timers start on each delivery frame so delivery hitches cannot collapse holds at high FPS, while `DoubleTap` lands inside `DoubleTap.DefaultWindow` (0.35 s) from 12 fps (~333 ms) and 15 fps (~267 ms) to 300 fps (~97 ms).
- Added `SelfTestFpsCap` (`--fps-cap=N`, 1..1000) and `ApplyFrameCap`. Stayed in C# (drives Unity InputSystem directly); no Lua API change needed.

## Self-tests moved (16)
`OpsCamerasQuickTest`, `OpsCamerasTest` (waits for `Host.Game.IsPaused` in Free, real-time polling, respects `--fps-cap`), `OpsLayoutTest`, `ControlsTest`, `HotkeyCaptureTest` (skips top toggles onto first Controls binding row; real-time `--hotkey-walk-through`), `LauncherSelfTest`, `AtelViewSelfTest`, `RoomGraphSelfTest` (real-time pad pan/zoom), `RoomWarpSelfTest`, `ModsSelfTest`, `ClickToMoveSelfTest`, `LiveLookSelfTest` (`Toast`/`Awkward` onto `TapAndWait`; `Proof`/`Bench` keep 1-frame F7 checks over `_input.Press`), `ResumeControlTest`, `CameraCullTest`, `GroundShadowSelfTest`, `ShadowSelfTest`.

## Left unchanged (with why)
- `ShopSelfTest`: pad-only `PadTap`, already real-time (0.14/0.16 s).
- `PcMenuBench`: pre-allocates `KeyboardState` for zero-allocation benchmarking.
- `SaveTest`, `UiSelfTest`, `MediaSelfTest`, `BattleCameraSelfTest`: `Update()` state machines (`UiSelfTest` checks 1-frame Esc latency; `BattleCameraSelfTest` holds until arrival).
- `GameFramesTest`, `FxSelfTest`, `SaveGuardTest`, `TitleReloadTest`, `AspectShotsTest`, `BattleUiSelfTest`, `BattleWalkCheck`, `OverdriveSelfTest`, `ReviveTargetSelfTest`, `SensorSelfTest`: native `GameHost.Tap`/`TapUpdates` scan-code taps, already real-time/update-based.

## `tools/xleft.sh` windowed `--size`
- Windowed x-left runs pass `-screen-width W -screen-height H` (and `-screen-fullscreen 0` unless overridden after `--`) only when `--size` is set; omitting it keeps 1861×1024. Added `FFXU_XLEFT_GPU_LOCK` for scratch-lock tests; updated `--help` and `docs/dev-tools.md`.
- Measured on x-left (`test-timing-scratch`, scratch lock): `--size 1280x720 --shot` → `1280x720` PNG; no `--size` → `1861x1024`; `--size 2560x1440` (Vulkan/Wayland) → GNOME Shell clamps to `1861x1024`; `--size 1920x1080 -- -screen-fullscreen 1` → `1920x1080 FullScreenWindow`; `--api glcore` (XWayland) clamps to `1861x1011`, `1280x720` → `1280x683` (37 px title bar).

## Checks, review & cleanup
- Independent review found 3 major issues (delivery-hitch hold collapse, frame-counted pad pan/zoom, `RemoveVirtualPad` disposing keyboard) plus minor waits/guards — all fixed (`b345ab9f`).
- `tools/unity.sh check` ok; `tools/unity.sh build linux64` ok (0 errors); EditMode (`SelfTestInputTests|OpsCamerasTests|OpsCloseTests|OpsLayoutTests|DebugLauncherTests|ResumeControlTests`): **65/65 passed** (`SelfTestInputTests` 22/22).
- Live PASS: x-left & x-boss all 4 release checks (`cameras` 59.4/59.9 fps, `smoke`, `overdrive`, `walk`); slow-box `--fps-cap=15` `cameras` on x-left (15.0 fps avg, 14.0 overall) & x-boss (15.0 avg, 14.6 overall); `ops-layout`, `controls`, `hotkey-capture` (x-left), `room-graph --graph-pad` (x-boss).
- `python3 -I tools/check-privacy.py` clean; merged `ffxu-dev` (`1badc644`). Remote folders cleaned (`clean --all`) on x-left & x-boss; kept `.scratch/test-timing/size-shots/` (3 PNGs) and `.scratch/build-waits/test-timing.md`.
