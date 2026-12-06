ready 86d25427

# Lane B129 `ui-hitches` Report

Fixed all three hitch classes across the runtime, fixed room map / minimap animated textures stopping after F7 or a Foliage Quality change, and extended `PcMenuBench` to guard post-UI-scale Esc opens and bug report filing.

## 1. Census Table

Audit of every runtime FFXU site in classes **(a)** same-frame GPU readback, **(b)** user-action RT/texture allocation or resize, and **(c)** main-thread blocking waits (excluding test harnesses / self-tests / editor tools):

| File | Class | What | When | Cost before | Fix / Status |
| --- | :---: | --- | --- | --- | --- |
| `Runtime/Debug/BugReports.cs` (`MapPicture`) | (a) | `AsyncGPUReadback.Request(map, ...)` called in the same frame `DrawStill` rendered `map` | Filing a bug report (Insert -> Ctrl+Enter) | `map still 5.58 ms` (Vulkan), `6.47 ms` / `render longest 6.25 ms` (OpenGL); review baseline `16.3 ms` VK / `31.7 ms` GL | **Fixed**: deferred `AsyncGPUReadback.Request` to `ReadMap()` on `Time.frameCount > frame` (mirrors `ReadShots`), with `ReadyForReadback` guard, `MapReadPending` interlock, and unmanaged `NativeArray<byte>` copy + worker-thread `EncodeNativeArrayToPNG` |
| `Runtime/Debug/BugReports.cs` (`ReadShots`) | (a)/(b) | `ReadShots` already deferred readback to the next frame, but allocated `new byte[8.3 MB]` on main thread (+ `new byte[8.3 MB]` on worker for flip) inside `UpdateAsyncReadbackManager`, triggering Boehm GC pauses (`12-23 ms`) on `report box` | Filing a bug report at 1920x1080 | `23.7-29.8 ms` longest frame in bench (`UpdateAsyncReadbackManager` + GC in `Update`) | **Fixed**: copy readback data into unmanaged `NativeArray<byte>(Allocator.Persistent)` (0 B managed heap on main thread), flip rows in-place and encode via `ImageConversion.EncodeNativeArrayToPNG` on `Task.Run` |
| `Runtime/Look/Foliage/FoliageRuntime.cs` (`FinishTextureProbe`) | (a) | `AsyncGPUReadback.Request(_probeStrip, ...)` requested in the same frame `BlitTextureToStrip` blitted into `_probeStrip` | Room load foliage setup (when shader-driven foliage textures are probed) | Same-frame GPU pipeline stall during room setup | **Fixed**: split into `SetupPhase.ProbeTextures` (blit) and `SetupPhase.SubmitTextureReadback` (request on next frame) |
| `Runtime/Map/MapRenderer.cs` (`IsFilm`) | (a) | Synchronous `Texture2D.ReadPixels` loop over every candidate room texture | Room map first setup on room load | Synchronous GPU flush per unique room texture (1 RT + `ReadPixels` stall each) | **Fixed**: replaced with async 1D strip probe (`BlitFilmStrips` -> deferred `AsyncGPUReadback.Request` on next frame -> `TickFilmProbes` -> `ClassifyFilmTile`), sync fallback only on Null/EditMode |
| `Runtime/Saves/SaveThumbnail.cs` (`Capture`) | (a)/(b) | `Opaque` + `ImageConversion.EncodeArrayToPNG` ran synchronously on main thread inside `UpdateAsyncReadbackManager`, plus `230 KB` managed `byte[]` allocation | ~2 frames after Esc open / quicksave capture | `380.9 KB` (`after_open_cold`) / `147.5 KB` (`after_open_warm`) in `UpdateAsyncReadbackManager` | **Fixed**: copy into unmanaged `NativeArray<byte>(Allocator.Persistent)` and run `Opaque` + `EncodeNativeArrayToPNG` on `Task.Run` |
| `Runtime/Map/MapView.cs` (`KeepStill`, `Tick`, `DrawStill`) + `MapRenderer.cs` | (b) | `KeepStill` warmed `/map/titl/titl02/` once and never tracked `_stillLevel`/`_stillMap`, leaving `bsil00` cold on first Esc open; `DrawStill` always re-rendered the full 3D room; closing `M` shrunk `_live` targets back to minimap size | First Esc open in a room; `M` room-map toggle | `open_cold still_ms=6.666 ms` (`work1=9.745 ms`); RT realloc on `M` open/close | **Fixed**: `KeepStill` tracks room level/map, waits for `FilmProbesPending`/`MapReadPending` and `StillChecks=4` settled layout frames; `MapRenderer.DrawStill` caches static 3D base (`_still.HasBase`, redraws only markers + composite when pose/size/textures unchanged); `MapView` keeps `_live` at full room-map size across `M` open/close |
| `Runtime/UI/PauseInfoView.cs` + `PauseView.cs` | (b) | `Place()` only ran inside `Show()`, and `_place`/`_info` started empty, so window-size or UI-scale changes left `_frame` stale and `KeepStill` warmed the wrong size (`414x248` vs `320x124` at 1.25x, `232x140` vs `228x136` at 1280x720) | First Esc open after UI-scale or window-size change | Wrong still warmed -> RT reallocation on open (`menu_ms=2.57-2.59 ms` before, ~17 ms review baseline with backdrop) | **Fixed**: `SyncClosedLayout()` keeps off-screen rail/frame laid out on window/scale changes while closed; `_place`/`_info` reserve single-line height before first open so cold open matches exact flex-shrunk pixel dimensions |
| `Runtime/UI/PcMenuBackdrop.cs`, `Runtime/Look/CausticGlass/CausticGlass.cs`, `Runtime/Map/MapBackdrop.cs`, `Runtime/UI/ResultsBackdropCapture.cs` | (b) | Esc, Field menu, Results, and Room Map backdrops + `CausticGlass` targets allocated/resized on the open frame | Opening Esc, Field menu, Battle Results, or Room Map after boot or resize | On-open RT + glass target allocation/resize | **Fixed**: added `CausticGlass.Prepare(w, h)` and staggered off-open preparation/resize gated by `PcMenuBackdrop.TryTakePrepareSlot()` (at most 1 target prepared/resized per frame while screens are closed) |
| `native/ffx-unity-core/src/hidden.rs` (`set_hidden_wait`) + `EffectDrawView.Rendering.cs` | (c) | `set_hidden_wait` spun in `std::thread::sleep(1 ms)` for up to 50 ms on Unity's main thread waiting for a fresh unhidden VFX frame | Restoring window from minimized | `waited 32.9 ms` on x-left GL (`39.2 ms` review baseline) | **Fixed**: removed main-thread sleep completely; `set_hidden_wait` records lock-free atomic restore state (`RESTORE_PENDING`, baseline counters, 100 ms fallback) and exports `ffxu_hidden_restore_ready(g)`. `EffectDrawView` holds the last valid effects in the same room (or clears on room change) until ready, then forces `_seen = -1` |
| `Runtime/UI/Battle/BattleTargetOutline.cs` | (a) | `AsyncGPUReadback.Request` for battle target outline bounds | In battle | Deferred by design (reads previous frame, box fallback before first readback) | **Audited safe** |
| `Runtime/UI/Battle/BattlePortraits.cs` | (b) | Portrait atlas RTs | In battle | Allocated once up front at fixed atlas dimensions | **Audited safe** |
| `Runtime/Look/Flora/FloraTextures.cs`, `Runtime/Debug/RoomGraph/RoomGraphData.cs` | (b)/(c) | Procedural texture / graph data build | Startup / debug view open | One-time boot or debug-only; not on gameplay action frames | **Audited safe** |
| `native/ffx-unity-core/src/game.rs`, `buses.rs`, `abi/classic.rs`, `platform.rs` | (c) | `thread::sleep` calls | Game worker thread, audio feeder, classic save worker, shutdown/tests | Off Unity's main thread (or teardown/tests only) | **Audited safe** |
| `Runtime/Map/MapRenderer.cs` + `MapView.cs` + `FoliageRuntime.cs` | Item 5 | `MapRenderer._textured` cached old `Material` instances after F7 look toggle or Foliage Quality change in the same room; `MapSurfaces.Of` missed `FFXU/Flora/PathMap` | F7 look switch or Foliage Quality change without leaving room | Animated water/fire textures stopped on room map and minimap | **Fixed**: added `FFXU/Flora/PathMap` to `MapSurfaces.Of`, added `FoliageRuntime.MaterialRevision`, added zero-alloc `MapRenderer.RebindMaterials()`, and wired `MapView.SyncRoomMaterials()` to watch `LiveLook.Revision` and `FoliageRuntime.MaterialRevision` |

## 2. Fixes and Rule Coverage

1. **Deferred GPU readbacks & zero main-thread managed readback buffers (Class a)**
   - `BugReports.MapPicture` / `ReadMap`: schedules `AsyncGPUReadback.Request` on the frame strictly after `DrawStill` (`BugReports.ReadyForReadback(drawnFrame, nowFrame)`). Both `ReadShots` and `ReadMap` copy readback bytes into unmanaged `NativeArray<byte>(Allocator.Persistent)` on the main thread (0 B managed heap growth) and run in-place vertical flip + alpha fill + `ImageConversion.EncodeNativeArrayToPNG` on `Task.Run`.
   - `FoliageRuntime`: split texture probe into `ProbeTextures` (GPU blit) and `SubmitTextureReadback` (readback request on a subsequent frame).
   - `MapRenderer`: replaced synchronous `ReadPixels` in `IsFilm` with deferred async 1D strip probes (`BlitFilmStrips` -> `TickFilmProbes` -> `ClassifyFilmTile`), keeping a sync fallback only when running on Null/EditMode graphics devices.
   - `SaveThumbnail`: copies readback data to unmanaged `NativeArray<byte>` and runs `Opaque` + `ImageConversion.EncodeNativeArrayToPNG` on `Task.Run`.
2. **Pre-created & lazily resized UI/map targets off the open frame (Class b)**
   - `PauseInfoView.SyncClosedLayout()` keeps the rail block and map frame laid out across window-size and UI-scale changes while closed, and reserves label line height before the first open so `StillSize()` matches the exact flex-shrunk pixel dimensions before cold open too.
   - `MapView.KeepStill()` tracks room level + map (`_stillLevel`/`_stillMap`), clears on `Forget()`, waits `StillChecks=4` frames after layout/scale changes and waits for `!FilmProbesPending && !BugReports.MapReadPending`, and passes real `PanelScale`. `MapRenderer.DrawStill()` reuses cached `_still.HasBase` (`SameStillBase`) when camera pose/size/textures match, redrawing only markers and the composite quad. `MapView` also keeps `_live` at full room-map resolution across `M` open/close.
   - `CausticGlass.Prepare(w, h)` + `PcMenuBackdrop.TryTakePrepareSlot()` pre-allocate and lazily resize Esc, Field, Results, Room Map, and `ResultsBackdropCapture` targets at most 1 per frame while screens are closed.
3. **Non-blocking restore from minimized (Class c)**
   - `native/ffx-unity-core/src/hidden.rs`: removed the 50 ms `std::thread::sleep` spin in `set_hidden_wait`; replaced with lock-free atomic restore state (`RESTORE_PENDING`, baseline VFX/shown counters, 100 ms wall-clock fallback) queried via `ffxu_hidden_restore_ready(g)`.
   - `EffectDrawView.Rendering.cs`: holds last valid room effects (or clears if room changed) while `!game.HiddenRestoreReady`, then forces `_seen = -1` once the game thread publishes a fresh unhidden frame.
4. **Room map / minimap animated textures after F7 or Foliage Quality change (Item 5)**
   - Added `FFXU/Flora/PathMap` to `MapSurfaces.Of`, exposed `FoliageRuntime.MaterialRevision`, added zero-alloc `MapRenderer.RebindMaterials()`, and wired `MapView.SyncRoomMaterials()` to rebind materials immediately when `LiveLook.Revision` or `FoliageRuntime.MaterialRevision` advances.

## 3. Before / After Measurements (`x-left --exclusive`, `x-boss` hidden, `sweep`)

All `x-left` measurements ran on AMD Radeon RX 5700 XT (RADV NAVI10 / radeonsi ACO) with `tools/xleft.sh run --exclusive`. Baseline ("Before") was measured at `2e278f5c`; post-fix ("After") was measured at `86d25427` (HEAD before this report commit). Note: `PcMenuBench` on `x-left` uses its strict default 1.0 ms desktop `menu_ms` gate (`open_cold` / `open_warm` frame0 engine/backdrop jitter is ~1.4-2.5 ms on both before and after; `tools/release.sh` gates with `--pc-menu-gate-ms=6`).

### 3.1 Filing a bug report — Vulkan (`--selftest-bug-report --bug-report-when=field`, 1920x1080)

| Metric | Before (`2e278f5c`) | After (`86d25427`) |
| --- | --- | --- |
| Map still draw (`map still`) | **5.58 ms** | **1.85 ms** |
| Key frame main-thread work | 9.67 ms | 6.93 ms |
| Box first frame / submit / toast | 0.74 / 1.47 / 0.28 ms | 0.80 / 1.45 / 0.27 ms |
| Main-thread work (317–318 frames): mean / p95 / p99 / longest | 3.428 / 4.281 / n/a / 14.23 ms | **3.422 / 4.476 / 8.943 / 13.36 ms** |
| Render thread: mean / p95 / p99 / longest | n/a / n/a / n/a / 1.56 ms | **1.236 / 1.455 / 1.515 / 1.60 ms** |
| GPU: mean / p95 / p99 / longest | n/a / n/a / n/a / 5.18 ms | **4.355 / 4.993 / 5.008 / 5.57 ms** |
| Frames over 20 ms / verdict | none / PASS | **none / PASS** |
| `GPU during the run` (before) | `others 0.6% on average, 1.0% at most (05:49:57 gnome-shell:1.0), over 6 samples; GPU busy 27% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 36% at most` | — |
| `GPU during the run` (after) | — | `others 0.6% on average, 1.1% at most (06:33:09 gnome-shell:1.1), over 6 samples; GPU busy 28% on average; shader clock 800-1275 MHz, memory clock 100-875 MHz; box CPU busy 15% on average, 24% at most` |

### 3.2 Filing a bug report — OpenGL Core (`--api glcore --selftest-bug-report --bug-report-when=field`, 1920x1080)

| Metric | Before (`2e278f5c`) | After (`86d25427`) |
| --- | --- | --- |
| Map still draw (`map still`) | **6.47 ms** | **1.90 ms** |
| Main-thread work (316 frames): mean / p95 / p99 / longest | 3.370 / **6.613** / n/a / 12.87 ms | **3.193 / 4.123 / 9.284 / 12.77 ms** |
| Render thread: mean / p95 / p99 / longest | n/a / n/a / n/a / **6.25 ms** | **2.391 / 2.872 / 3.148 / 5.12 ms** |
| GPU (OpenGL reports 0.000) | 0.00 ms | 0.00 ms |
| Frames over 20 ms / verdict | none / PASS | **none / PASS** |
| `GPU during the run` (before) | `others 2.4% on average, 4.1% at most (05:51:23 Xwayland:2.6,gnome-shell:1.5), over 5 samples; GPU busy 23% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 17% on average, 26% at most` | — |
| `GPU during the run` (after) | — | `others 2.2% on average, 3.2% at most (06:35:13 Xwayland:2.4,gnome-shell:0.8), over 5 samples; GPU busy 27% on average; shader clock 800-985 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 33% at most` |

### 3.3 Cold Esc open, post-UI-scale open, post-window-resize open & in-bench report (`--selftest-pc-menu-bench`, Vulkan)

| Scenario (x-left `--exclusive`) | Metric | Before (`2e278f5c`) | After (`86d25427`) |
| --- | --- | --- | --- |
| **Default 1920x1080** (`open_cold`) | `KeepStill` room warmed | `/map/titl/titl02/` only (`bsil00` cold) | `/map/bsil/bsil00/` warmed (`332x198`) |
| | `still_ms` / `work1_ms` / `render1_ms` / `gpu1_ms` | **6.666** / **9.745** / 1.436 / 4.019 ms | **0.989** / **3.861** / 1.396 / 2.268 ms |
| | `after_open_cold` heap growth (`UpdateAsyncReadbackManager`) | 385,024 B (**380,928 B**) | **151,552 B (0 B)** |
| **Default 1920x1080** (`open_scaled`, `1.00 -> 1.25`) | Pre-warmed still / `still_ms` / `work0` / `work1` / `render0` / `gpu0` | n/a (new check) | **exact `320x124`** / **0.958 ms** / 4.923 / 3.310 / 1.244 / 2.338 ms (`menu_ms=-0.084`, **PASS**) |
| **Default 1920x1080** (`bug_report` in bench) | `longest` / `mean` / `p95` / `p99` / `map_ms` / `render mean,p95,p99` / `gpu mean,p95,p99` | n/a (`29.814 ms` before unmanaged `NativeArray` fix) | **14.362 / 4.703 / 10.894 / 14.362 / 1.392 ms**; render `1.251/1.991/2.370`; GPU `3.308/4.995/5.847` (**PASS**) |
| **UI scale 1.25** (`--pc-menu-ui-scale=1.25`) | `open_warm` `still` / `still_ms` / `menu_ms` | `320x124` (after `414x248` miss on cold) / 0.925 / 1.221 ms | `320x124` / **0.844 ms** / **-0.425 ms** (**PASS**) |
| | `open_scaled` (`1.25 -> 1.00`) | n/a | **exact `332x198`** / **0.855 ms** / `work0=4.727`, `work1=3.291`, `menu_ms=-0.610` (**PASS**) |
| | `bug_report` in bench | n/a (`23.743 ms` before unmanaged `NativeArray` fix) | **13.903 / 4.894 / 10.785 / 13.903 / 1.389 ms**; render `1.120/1.514/1.794`; GPU `3.285/4.961/5.850` (**PASS**) |
| **Window 1280x720** (`--pc-menu-window=1280x720`) | `KeepStill` vs `open_cold` still size | Kept wrong **`232x140`** -> reallocated **`228x136`** | Pre-warmed **exact `228x136`** (`still_ms=0.821 ms`, zero realloc) |
| | `open_scaled` (`1.00 -> 1.25`) | n/a | **exact `220x86`** / **0.822 ms** / `work0=4.656`, `work1=2.814`, `menu_ms=0.350` (**PASS**) |
| | `bug_report` in bench | n/a | **11.365 / 5.247 / 9.697 / 11.365 / 1.444 ms**; render `1.246/1.538/1.620`; GPU `3.009/3.167/3.426` (**PASS**) |

`GPU during the run` lines for the bench runs above:
- Default 1920x1080 before: `others 0.5% on average, 1.0% at most (05:44:59 gnome-shell:1.0), over 8 samples; GPU busy 49% on average; shader clock 800-1035 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 33% at most`
- Default 1920x1080 after: `others 0.5% on average, 1.0% at most (06:24:46 gnome-shell:1.0), over 7 samples; GPU busy 49% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`
- UI scale 1.25 before: `others 0.5% on average, 0.9% at most (05:46:46 gnome-shell:0.9), over 7 samples; GPU busy 47% on average; shader clock 800-1890 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`
- UI scale 1.25 after: `others 0.5% on average, 1.1% at most (06:27:59 gnome-shell:1.1), over 7 samples; GPU busy 50% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 30% at most`
- Window 1280x720 before: `others 0.5% on average, 1.0% at most (05:48:30 gnome-shell:1.0), over 7 samples; GPU busy 44% on average; shader clock 800-930 MHz, memory clock 100-875 MHz; box CPU busy 19% on average, 27% at most`
- Window 1280x720 after: `others 0.6% on average, 1.0% at most (06:29:55 gnome-shell:1.0), over 7 samples; GPU busy 49% on average; shader clock 800-1350 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`

### 3.4 Coming back from minimized — real X11 iconify (`--api glcore --selftest-background --background=save --frame-limit=90`)

| Metric | Before (`2e278f5c`) | After (`86d25427`) |
| --- | --- | --- |
| Main-thread wait in `set_hidden_wait` (`waited`) | **32.9 ms** | **0.0 ms** |
| First picture after restore state change (limit frame = 11.1 ms) | **17.4 ms** | **12.1 ms** |
| Restore seen after X11 un-iconify request | 326 ms | **188 ms** |
| Restore frame main work / render / GPU | n/a | 15.45 ms / 0.00 ms / 0.00 ms |
| Focused main-thread work: mean / p95 / p99; render | 4.98 / 7.50 / 7.72 ms; 2.31 ms/pic | 4.63 / 7.36 / 7.92 ms; 2.46 ms/pic |
| Focused-again main-thread work: mean / p95 / p99; render | 4.56 / 7.41 / 7.82 ms; 2.36 ms/pic | 4.48 / 8.02 / 8.62 ms; 2.34 ms/pic |
| Minimized CPU % of a core / verdict | 80.0% / PASS | 81.7% / **PASS** |
| `GPU during the run` (before) | `others 1.6% on average, 2.4% at most (05:51:42 Xwayland:1.5,gnome-shell:0.9), over 18 samples; GPU busy 16% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 15% on average, 24% at most` | — |
| `GPU during the run` (after) | — | `others 1.5% on average, 2.4% at most (06:40:53 Xwayland:1.6,gnome-shell:0.8), over 18 samples; GPU busy 20% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 44% at most` |

### 3.5 `x-boss` hidden bench (`--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6`)

- **PASS (gates)** in 19 s on Radeon 8060S Graphics (RADV STRIX_HALO, Vulkan, 1280x720):
  - `open_cold`: `still=228x136`, `still_ms=0.796`, `work0=6.060`, `work1=2.445`, `render0=0.628`, `gpu0=1.080`, `menu_ms=3.531 <= 6.0` (**PASS**); `after_open_cold` heap growth `147,456 B` (0 B in `UpdateAsyncReadbackManager`).
  - `open_warm`: `still=228x136`, `still_ms=0.927`, `work0=5.273`, `work1=2.673`, `render0=0.784`, `gpu0=1.034`, `menu_ms=2.635 <= 6.0` (**PASS**).
  - `open_scaled` (`1.00 -> 1.25`): pre-warmed exact `220x86`, `still_ms=0.694`, `work0=3.513`, `work1=2.100`, `render0=0.575`, `gpu0=0.988`, `menu_ms=1.031 <= 6.0` (**PASS**).
  - `bug_report`: `longest_ms=10.010`, `mean_ms=3.832`, `p95_ms=9.944`, `p99_ms=10.010`, `key_ms=5.97`, `box_ms=0.30`, `submit_ms=0.92`, `dump_ms=3.80`, `map_ms=1.006`, `render=0.661/0.867/0.918`, `gpu=1.135/1.705/1.816`, `wall_ms=115` (**PASS**).

### 3.6 `tools/xleft.sh sweep 7 15 27`

- **3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.247 (0–255)**:
  - Save 7: `PASS, checkpoint matched=True, mean=9.247, 20.6 s`
  - Save 15: `PASS, checkpoint matched=True, mean=6.895, 24.7 s`
  - Save 27: `PASS, checkpoint matched=True, mean=6.669, 23.1 s`

## 4. `PcMenuBench` Changes & `tools/release.sh`

- Extended `Unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/PcMenuBench.cs` with:
  1. `open_scaled`: changes UI scale (`1.0 <-> 1.25`) after `Close2`, settles 60 frames, opens Esc, measures `open_scaled` (`menu_ms`, `still_ms`, thread timings, exact `still=WxH`), closes, and restores scale.
  2. `still_ms` gate (`Math.Max(3.0, GateMs)`) on `open_cold`, `open_warm`, and `open_scaled`.
  3. `bug_report`: invokes `BugReports.StartBenchReport` -> waits for `BenchMapReady` + deferred readback frame -> `SubmitBenchReport` -> gates files present + `longest_ms <= Math.Max(15.0, GateMs * 3.0)`, logging main-thread (`longest`, `mean`, `p95`, `p99`, `key_ms`, `box_ms`, `submit_ms`, `dump_ms`, `map_ms`), render thread (`mean`, `p95`, `p99`), and GPU (`mean`, `p95`, `p99`).
- Extended `BugReports.Costs` with `P99` and render/GPU `Mean`/`P95`/`P99`, and `BackgroundTest.cs` to print the restore frame's main work / render / GPU ms.
- **`tools/release.sh` recommendation**: **Yes, it belongs in `tools/release.sh`**, and `tools/release.sh` already runs `--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6` (no edit to `tools/release.sh` was made since B105 owns it). The two new phases add only ~2 s (~22 s total on `x-boss`), keeping the release check short while guarding both post-scale Esc opens and bug report filing. Optional follow-up for B105: include `open_scaled|bug_report` alongside `open_cold|open_warm` in `release.sh`'s busy-box warning filter if desired.

## 5. Architecture Note (Lua vs C#)

All fixes live in C# (`Runtime/Debug/BugReports.cs`, `Runtime/Map/`, `Runtime/UI/`, `Runtime/Look/`, `Runtime/Saves/`, `Runtime/Effects/`) and native Rust (`native/ffx-unity-core/src/hidden.rs`, `src/abi/core.rs`) because they operate on GPU readbacks, `RenderTexture`/`RTHandle` lifecycles, URP/UI Toolkit layout synchronization, and the native main-thread/game-thread ABI — none of which exist on the Lua mod surface.

## 6. Verification & Test Totals

- `tools/native.sh build linux` & `tools/native.sh install-unity linux`: clean build, `nm -D` verified `ffxu_hidden_restore_ready` exported in `libffx_unity_core.so` and built player plugin.
- `FFX_NO_STEAM=1 tools/native.sh test linux`: **317 unit + 5 integration passed, 0 failed** (3 ignored).
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "UiHitchesTests|PcMenuTests|PauseInfoTests|RoomMapTests|BackgroundPowerTests|FieldMenuBackdropTests|ResultsBackdropTests|SaveThumbnailAlphaTests|FoliageRulesTests|UiOrderTests"`: **272/272 passed, 0 failed**.
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/xleft.sh --host x-boss run --headless --timeout 120 -- --selftest-pc-menu-bench --devsave=7 --language=en --assume-focus --pc-menu-gate-ms=6`: **PASS (gates)** in 19 s.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (3 exact map/update matches, median 6.895 / worst 9.247).

## 7. Leftovers Kept in `.scratch/ui-hitches/`

- `.scratch/ui-hitches/PROMPT.md` — lane prompt.
- `.scratch/ui-hitches/before/*.log` — baseline `x-left --exclusive` logs (`2e278f5c`).
- `.scratch/ui-hitches/after/*.log` — post-fix `x-left --exclusive`, `x-boss` hidden bench, and `sweep 7 15 27` logs.
- Remote run folders on both `x-left` and `x-boss` under `/data/shared/ffxu-runs/ui-hitches` were cleaned with `tools/xleft.sh --host <box> clean --all`.
