ready 5d1bbc46f

## B408 fps-ticks — what changed

- `FpsHud.cs`: the card got two text tabs, `FPS` and `TK-S` (active bright, inactive dim, no
  boxes, card still 107×32). Clicking the plot swaps the active tab's view between rate and time
  (`144 FPS` ↔ `6.9 MS`, `30 TK/S` ↔ `33.3 MS/TK`); both choices are remembered for the session
  (`ResetChoices()` for tests). Only the tabs/plot are pickable while the card is shown; clicks
  never reach the game or click-to-move (`GameInput.Poll` hook + `ClickToMoveController` hook).
- `TickMeter.cs` (new): ticks/s over a 0.5 s window, 240-sample history (~60 s at 30/s), bars
  coloured against the expected rate (30×speed; green ≥80%, amber ≥50%, red below, stall reads
  red, paused never red). Allocation-free per frame.
- Native: new export `ffxu_snapshot_tick(g)` reading the `media::updates()` atomic; declared in
  `native/include/ffx_unity_core.h` next to `ffxu_snapshot_update`; smoke.c null-game check
  returns 38; DllImport in `NativeMethods.cs`, `FfxGame.SnapshotTick` property.
- Docs: `docs/dev-tools.md` FPS HUD section rewritten; brief `B408-fps-ticks.md` committed.

## Why a native counter, not GameState.SnapshotTicks

The card samples ticks every display frame. `GameState` parses the full state JSON per access —
too costly and allocating for that cadence. The export reads one atomic, so the HUD stays at
0 B/frame.

## Checks (all commands run in this worktree)

- `tools/unity.sh check` → `FFXU compile ok`, 0 errors.
- `tools/unity.sh test EditMode "FpsHud|FrameHistory|FpsOverlay|ClickToMove|HudOverlap|FpsTicks|NativeExports|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"` →
  **result="Passed" total="112" passed="112" failed="0"** (15 new FpsTicks tests included;
  `NativeExports` census/dlopen passes — the census is reflection-driven, no file edit needed).
- `tools/native.sh clippy` → clean (`-D warnings`).
- `tools/native.sh test` → 72 unit + 764 integration + doc/other suites, **0 failed**. The
  game-booting assertions are folded into `headless_real_clock_and_besaid_devsave` (the core's
  `BRIDGE` OnceLock allows exactly one game per test process): null → −1, ≥30 ticks before the
  existing wait_for, then a 1 s window asserts 24–36 ticks/s at ×1.
- `tools/native.sh build linux && tools/native.sh install-unity linux` → installed at 5a27aea5c;
  `nm -D` shows `T ffxu_snapshot_tick`, so the C# DllImport resolves.
- Smoke: `ffxu_snapshot_tick(NULL) != -1` would return 38 (compiled into the header test, PASS).

## Notes / unsure

- Lead asked for a fmt check: `tools/native.sh` has no fmt target and plain `cargo fmt --check`
  fails across many pre-existing files (build.rs, abi/*.rs, …), so the repo doesn't follow
  default rustfmt. I removed the stray blank line in `abi/core/tests.rs` directly (sed).
- Live pictures of the card are the lead's (no player runs in this lane).
- Not touched: F9's `FpsOverlay` panel, per the brief.
