review pause-info: land with follow-ups
7db6f76c

Reviewed `lane/pause-info` at `febe4f66` (merged `ffxu-dev` `3aa218dd` at `9b747f40`; clean merge-tree against current `ffxu-dev` `e34d5e8f`). Fixed 9 real bugs in 9 commits (HEAD `7db6f76c`).

## Findings & fixes

1. **Critical — full-screen report dim left on from boot** (`BugReports.cs:577,606,658`): `Build`/`Show`/`Release` moved `_box` instead of `_layer`, leaving `.pc-report-layer` (`rgba(6,21,28,0.55)`) over the whole screen permanently (Esc shot mean dropped from `62.7` to `51.5`; Besaid before-box RGB `[89.9,91.4,76.7]` vs `[130.8,129.8,105.7]` fixed). **Fixed** (`7db6f76c`).
2. **High — `snapshot.txt` dropped trailing sections** (`StateOverlay.cs:375`): `DumpAll` reset `_lines = 0` once instead of per section, leaving `SphereGrid`, `Layers`, `Boosters`, `FreeCamera` empty in the example report. Reset per section and spread dumping across frames (1.5 ms/frame while paused), cutting key-frame work from 8.72 ms to 4.15 ms. **Fixed** (`974a077b`).
3. **High — read-only `locks/` stalled saves 5 s and failed** (`SaveLocks.cs:27-58,138-144`, `SaveLibrary.cs:295-305`): `TryTake` conflated `EAGAIN` contention with permission/FS errors (`EACCES`/`EROFS`/uncreatable folder), stalling `Take` for 5 s, falsely failing `ClaimGame`, and throwing in `WriteRecord` after copying. Distinguished contention from unavailable locks with immediate no-op fallback and EditMode tests. **Fixed** (`964e4f26`).
4. **High — profiler & screenshot RT leaks on cancel/disable** (`BugReports.cs:256,645,808`): `Cancel()` never called `StopMeasuring()`, leaking 5 `ProfilerRecorder`s and appending to 3 lists every frame forever; `OnDisable`/`OnDestroy` leaked recorders and pending temporary RTs. **Fixed** (`8ab6461b`).
5. **High — `Enter` from `Ctrl+Enter` leaked Confirm to game** (`BugReports.cs:656`): `Release()` omitted `GameInput.BlockHeldInput()`. **Fixed** (`8d3c835f`).
6. **Medium — OpenGL screenshots upside-down** (`BugReports.cs:481`): flipped rows unconditionally instead of gating on `SystemInfo.graphicsUVStartsAtTop`. Verified upright on `--api glcore`. **Fixed** (`9c609744`).
7. **Medium — missing quick-save `save.json`, map scale, `--dry` text** (`BugReports.cs:545,751,866`, `tools/bug-reports.py:138`): `AddSave` missed quick saves' `save.json`; `MapPicture` passed scale `1f` instead of `PanelScale`; `SelfTest` skipped `WantRoom` for `menu`; `--dry` printed `(now listed)`. **Fixed** (`1a3cbe8f`).
8. **Medium — 24h play clock & `SavePlace <= 0` task loop** (`PauseInfo.cs:128`, `Ui.cs:896,979`): `Clock` checked `t.Hours > 0` instead of `seconds >= 3600` (dropping hours at 24h multiples); `Ui.PlaceName` short-circuited cache on `index <= 0`, spawning a `Task.Run` every call; cleared caches on language change and static `MapView.StillSize`/`StillScale` in `Ui.OnDestroy`. **Fixed** (`b67bf0a7`).
9. **Medium — off-screen Settings still redraws & warm rail size** (`PauseInfoView.cs:98,121,148`, `PauseView.cs:283,616`): `Tick` reallocated still RTs on Settings' wider rail and missed `PanelScale`-only updates; `WarmTick` left `_block` at Settings width. **Fixed** (`166b859e`).

## Checks (all on `7db6f76c`)

- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/unity.sh check`: `FFXU compile ok`.
- Filtered EditMode (`PauseInfoTests|...|PauseHoldsTests`): **251/251 passed**, 0 failed, 0 skipped (before fixes: 249/249).
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`7`: 9.244, `15`: 6.897, `27`: 6.669; median/worst 6.897/9.244 <= 12/255).
- Live `--selftest-bug-report`:
  - `x-boss` (`--headless`): **4/4 PASS** (`field` longest 9.79 ms, key own work 4.28 ms; `battle` 8.40 / 3.15 ms; `menu` 9.54 / 2.95 ms; `cutscene` 11.95 / 3.35 ms).
  - `x-left` `--exclusive` (`field`, Vulkan): **PASS**, key own work 4.15 ms (gather 2.25, dump 6.68 spread), box 0.50 ms, submit 1.37 ms, toast 0.28 ms, longest **16.28 ms** (map draw+readback 6.28 ms), mean 3.482, p95 4.538, render max 1.71 ms, GPU max 4.61 ms (`GPU during the run: others 0.6% on average, 1.1% at most, over 6 samples; GPU busy 26%; shader 800-800 MHz, mem 100-875 MHz; box CPU 31% avg, 44% max`).
  - `x-left` `--api glcore` (`field`): **PASS**, `screenshot.png` and `map.png` verified upright; `tools/bug-reports.py --data ... --saves` listed `2026-12-07_0309_bsil00` including `quick-save/save.json`.
- Esc menu cost (`x-left` `--exclusive`, 1920×1080, vs `ffxu-dev` progress build `074-pyreflies-floors`):
  - Open each frame (`--selftest-aspects --aspect-scene=esc --aspect-cost=2`):
    - `7db6f76c`: main work **3.461/3.765/4.113**, render **1.167/1.484/1.610**, GPU **2.698/3.793/4.438** ms mean/p95/p99, between-frames 3.837/4.259/4.624; shot mean 63.5 (`GPU during the run: others 0.6% avg, 1.1% max, 9 samples; GPU busy 43%; shader 800-2020 MHz, mem 100-875 MHz; box CPU 16% avg, 22% max`).
    - `ffxu-dev 074`: main work **3.519/3.953/4.380**, render **1.188/1.500/1.668**, GPU **2.764/3.823/4.361** ms, between-frames 3.931/4.494/5.081; shot mean 62.7 (`GPU during the run: others 0.6% avg, 1.1% max, 6 samples; GPU busy 33%; shader 800-2020 MHz, mem 100-875 MHz; box CPU 17% avg, 24% max`).
  - `--selftest-pc-menu-bench`:
    - `7db6f76c`: `open_cold` frame0 18.666 / frame1 12.847 (`still_ms=7.627`), `open_warm` frame0 5.228 / frame1 3.510 (`still_ms=0.714`, `menu_ms=0.852` pass) (`GPU during the run: others 0.5% avg, 1.0% max, 7 samples; GPU busy 45%; shader 800-2020 MHz, mem 100-875 MHz; box CPU 19% avg, 24% max`).
    - `ffxu-dev 074`: `open_cold` frame0 19.277 / frame1 2.826 (pre-existing gate fail), `open_warm` frame0 5.016 / frame1 3.634 (`menu_ms=-0.674` pass) (`GPU during the run: others 0.5% avg, 0.9% max, 7 samples; GPU busy 47%; shader 800-2020 MHz, mem 100-875 MHz; box CPU 21% avg, 33% max`).
  - Shut: zero per-frame work/allocations in `PauseInfoView`; `MapView.KeepStill` is three compares; `MapRenderer._still` reuses one fixed 4-RT set across opens and disposes on quit/resize.
- Visuals: checked `view/rails.png` and new `1920x1080`, `2560x1080`, `1440x1080` Esc menu shots in `.scratch/pause-info/review/xleft/aspect-shots/`.

## Follow-ups

1. **Defer `MapPicture()` GPU readback by 1 frame**: calling `AsyncGPUReadback.Request(map)` in the same frame as `DrawStill` costs ~6.3 ms on Vulkan (longest frame 16.3 ms) and ~31.7 ms on OpenGL Core (`--api glcore`, synchronous flush). Queuing the readback on the next frame (like `ReadShots`) will eliminate that stall.
2. **Pre-existing `open_cold` gate** (`frame0` ~18.7–19.3 ms on both `ffxu-dev` and `pause-info`, plus first-room `still_ms=7.6 ms` when `KeepStill` warms an earlier room): tracked by B123 `menu-open`.
3. **IL2CPP build check**: code is IL2CPP-safe (static P/Invokes in `SaveLocks`, `link.xml` preserves `FFXU.Api`/`FFXU.Runtime`), not yet runtime-tested on IL2CPP.
