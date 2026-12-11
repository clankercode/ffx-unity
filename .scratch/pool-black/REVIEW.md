review pool-black: land
reviewed head 2115031cf

# Review of lane B235 pool-black

## Findings and fixes

1. **High — `FrameWorkerPool.Run` completed running tasks prematurely on cancellation and did not hook domain unload (`3b2abaa06`, `unity/FFXUnity/Assets/FFXU/Runtime/FrameWorkers.cs:54-198`, `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MovieNoPictureWatchTests.cs:1202-1290`).**
   - `cancel.Register(() => tcs.TrySetCanceled(cancel))` stayed active while `work()` was already running. Calling `Cts.Cancel()` synchronously marked `Task.IsCompleted = true` while the worker thread was still executing. In `FoliageRuntime.DisposeStaged` (`FoliageRuntime.cs:1156-1164`), `Cts.Cancel()` is immediately followed by `if (WorkerTask == null || WorkerTask.IsCompleted) DisposeSnapshots();`, which would dispose unmanaged `Mesh.MeshDataArray` buffers out from under `ReadMeshSnapshots` on a room change.
   - `catch (OperationCanceledException)` also canceled the task even when `oce.CancellationToken != cancel` (unlike `Task.Run`, which faults unless `cancel.IsCancellationRequested && oce.CancellationToken == cancel`).
   - `FrameWorkerPool.Dispose()` drained remaining queued items instead of canceling unstarted items, waited up to `2000 ms` per thread rather than a shared bound, and the static `FrameWorkers.Pool` was never disposed on `AppDomain.CurrentDomain.DomainUnload`.
   - **Fixed (`3b2abaa06`):** added an atomic `0=queued / 1=running / 2=canceled` state transition so only unstarted queued items cancel out-of-band (running tasks stay incomplete until `work()` exits), matched `Task.Run` OCE token semantics, drained/canceled unstarted items on `Dispose()` with a shared 2 s join budget, hooked `AppDomain.CurrentDomain.DomainUnload`, and added 2 EditMode tests (`FrameWorkersDoNotCompleteRunningTaskOnCancelAndCancelQueuedTasksPromptly`, `FrameWorkerPoolDisposeCancelsUnstartedQueuedItems`).

2. **Medium — `xleft.sh` windowed timeout trap exited before player termination, and `x11-grab.py` lacked `_NET_WM_PID` atom / format guards (`2115031cf`, `tools/xleft.sh:299`, `tools/x11-grab.py:77-135`).**
   - In bash, a `SIGTERM` trap without `wait "$pid"` interrupts `wait` and exits `bash` immediately, leaving the player process shutting down asynchronously after `timeout` returns.
   - `x11-grab.py` passed `only_if_exists=1` to `XInternAtom` without checking for `0` (`BadAtom`), cast `XGetWindowProperty` without checking `fmt.value == 32`, and left `/proc/<pid>/cmdline` unclosed.
   - **Fixed (`2115031cf`):** added `wait "$pid"` inside the `TERM INT` trap, guarded `not net_pid` and `fmt.value == 32`, and used `with open(...)`.

## Checks (at `2115031cf`)

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode` (full suite): **2978 passed, 0 failed, 19 skipped** (`unity-EditMode.j0G5wNhU.xml`, 31.4 s; baseline on `16c2389d0` before fixes was 2976 passed, 0 failed, 19 skipped).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pool-black tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255:
  - Save 7 (`/map/bsil/bsil00/`, 54 tex): mean RGB **9.263**, map read **1.00 s**, total **20.2 s** (`ffxu-dev` main: 9.263, read 0.92 s, total 20.1 s).
  - Save 15 (`/map/klyt/klyt00/`, 50 tex): mean RGB **6.891**, map read **1.36 s**, total **23.0 s** (`ffxu-dev` main: 6.889, read 1.45 s, total 22.9 s).
  - Save 27 (`/map/lchb/lchb00/`, 74 tex): mean RGB **6.681**, map read **1.03 s**, total **19.9 s** (`ffxu-dev` main: 6.681, read 1.43 s, total 20.8 s).
  - Combined across 3 saves: **3.39 s** map read / **63.1 s** total vs `ffxu-dev` **3.80 s** / **63.8 s** (no regression on unfilled pool).
- `x-boss` hidden player checks (`--devsave=22`, all exit 0, 0 log-scan errors):
  - `pool` (`--movie-fill-pool=40`): `/map/lchb/lchb02/` read in **0.24 s** (90 tex), picture at **0.06 s**; +1 s player capture mean grey **124.724** (max 254, 921,178 nonzero px), outside X11 grab via `xleft.sh --host x-boss shot` mean grey **124.828** (max 254, 921,209 nonzero px).
  - `pool-ask` (`--movie-fill-pool=40 --movie-import-on-pool`): PASS, card `'LCI_jp.webm'` judged unconditionally (mean grey 42, own 30, 1,065 ink px).
  - `lost`, `lost-refuse`, `slow`: all 3 PASS with identical valid card readings (mean grey 42, own 30, 1,065 ink px; `slow` recovers to picture at 5.06 s, mean grey 126.362).
  - Ordinary room load without fill (`plain`, `--devsave=22 --movie-skip=3`): PASS, `/map/lchb/lchb02/` read in **0.28 s** (90 tex).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Both boxes cleaned (`x-left` and `x-boss` `clean --all`).

## Judged from code only

- **Deadlock / nested calls / Unity API across all 12 moved `FrameWorkers.Run` sites:** audited `ClassicLibrary` (`GltfExtras.Read`, `ClassicTextureLoader.LoadImage`, `RunSmoothWorkerAsync`), `FoliageRuntime` (`FloorTask`, `WorkerTask`), `FloraTextures`, `RebuiltRoom`, `RoomColliders`, `CameraModes`, `MapView`, `AutosaveChocobo`, `ReserveIdle`, and `Ui`. None calls `FrameWorkers.Run` recursively, none blocks on another `FrameWorkers` task from inside a worker, none touches main-thread-only Unity APIs, and every `await` site runs under `UnitySynchronizationContext` or `glTFast`'s `DeferringSynchronizationContext` (whose `Post` routes to `UnitySynchronizationContext`), so omitting `RunContinuationsAsynchronously` keeps continuations off both the `.NET ThreadPool` and the worker threads.
- **Curtain / `LoadingScreen` / `MovieView.Showing`:** `OpeningView.Tick` leaves `_revealed` false while yielding to `MovieView.Showing` so the curtain returns if the movie ends before the room finishes loading; `LoadingScreen` (`DefaultExecutionOrder(210)`) runs after `MovieView` (`100`) and restores `ShouldWait` once `Showing` clears; `MovieView.Close()` and `Black()` unconditionally reset `_visible = false` and `Still = StillKind.None`, so a still card cannot strand `Showing` true.
- **Windowed `xleft.sh shot` on `x-left` (`window.pid` path):** inspected by code and `bash -n`; live `shot` verification ran on `x-boss` (`tmc` `state-*.json` path).
- **IL2CPP and Editor Play-mode domain reload:** `AppDomain.CurrentDomain.DomainUnload` and `FrameWorkers` use standard .NET Standard 2.1 APIs with no reflection/emit; verified under Mono EditMode and Mono Linux player only.

## Follow-ups

- None blocking landing.
