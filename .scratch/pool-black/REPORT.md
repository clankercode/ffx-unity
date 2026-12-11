ready 416b6643d

# Lane B235 pool-black: black window while the thread pool is filled

Branch `lane/pool-black`, 1 code commit (`416b6643d`) on `ffxu-dev` (`56541cda5`, unchanged), plus this report commit.

## 1. Which was black (paired captures, before vs after)

**The window itself went black** — not just Unity's capture. Both `ScreenCapture.CaptureScreenshot` and an outside X11 `XGetImage` grab (`tools/xleft.sh shot` / `tools/x11-grab.py`, touching only the run's recorded PID) read identical black frames before the fix, and identical lit frames after it (devsave 22, `LCI_us.webm`, 1280×720, hidden Vulkan/XWayland runs):

| Run & moment (from movie open; run wall time) | Player capture (`ScreenCapture`) | Outside X11 grab (`XGetImage`) | Result |
| --- | --- | --- | --- |
| Before `pool` (`--movie-fill-pool=40`, x-boss), +1.0 s (t=21.87 s, 64 workers held) | mean grey 0.001, max 2, 1,974 nonzero px | mean grey 0.001, max 2, 1,969 nonzero px | **Window black** |
| Before `pool`, +26.7 s (t=47.65 s, 2 s after fill released) | mean grey 144.759, max 254, 921,599 nonzero px | mean grey 144.276, max 254, 921,600 nonzero px | Movie visible |
| Before `pool-ask` (`--movie-fill-pool=40 --movie-import-on-pool`, x-boss), +1.5 s (t=22.23 s) | mean grey 0.000, max 0, 0 nonzero px | mean grey 0.000, max 0, 0 nonzero px | **Window black** (card not judged) |
| After `pool` (`--movie-fill-pool=40`, x-boss), +1.0 s (t=7.22 s, pool filled) | mean grey 125.432, max 254, 921,244 nonzero px | mean grey 125.570, max 254, 921,303 nonzero px | **Movie visible** |
| After `pool-ask` (`--movie-fill-pool=40 --movie-import-on-pool`, x-boss), +1.5 s (t=7.42 s, pool filled) | mean grey 3.687; card box mean 41.5, own 30.0, 1,074 ink px | mean grey 3.687; card box mean 41.5, own 30.0, 1,074 ink px | **Card visible & judged PASS** |
| After `pool-xleft` (`--movie-fill-pool=15`, x-left), +1.0 s (t=10.95 s, pool filled) | mean grey 129.935, max 254, 921,278 nonzero px | mean grey 129.717, max 254, 920,869 nonzero px | **Movie visible** |
| After `pool-xleft`, +14.8 s (t=24.83 s, 2 s after fill released) | mean grey 75.377, max 206, 921,596 nonzero px | mean grey 4.715, max 27, 909,602 nonzero px (~0.3 s SSH lag into dark cut) | Movie visible |

## 2. Cause (with evidence)

Two interacting defects made the window black while the .NET thread pool was saturated:

1. **Room/map loading queued on the shared .NET thread pool.** In the before `pool` log (`.scratch/pool-black/before/pool/player.log`), `/map/lchb/lchb02/` imported at 3.28 s, `FillPool` started immediately, and `ClassicLibrary.LoadFile` stalled for **40.28 s** (`classic map /map/lchb/lchb02/ read in 40.28s (90 textures) at 43.55s` — finishing the instant `FillPool` released at line 1709). `ClassicLibrary` called `Task.Run` for `GltfExtras.Read`, for all 90 PNG decodes (`ClassicTextureLoader.LoadImage`), and for `LoopSubdivider.SubdivideHandsData`, and `glTFast`'s `GltfImport.Load` also punts `CopyStreamToMemory`, `GetJSON`, and `ParseJson` to `Task.Run` whenever `IDeferAgent.ShouldDefer(float)` returns true. Consequently `RoomLoadHold` timed out after 15 s (`line 1634`) and `StateView3D.MapLevel` stayed on `/map/titl/titl02/`.
2. **`OpeningView`'s solid-black boot curtain (`sortingOrder = 10`) covered `MovieView` (`sortingOrder = 5`) and `SkipFmvButton` (`sortingOrder = 7`).** `OpeningView.Tick` kept `_curtain` visible until `StateView3D.Instance?.MapLevel == s.World.Level`, without yielding to an active movie. Even though `MovieView` decoded `LCI_us.webm` at +0.06 s (in `pool`) and showed the still card at +1.0 s (in `pool-ask`), `_curtain` hid both (the 1,974 nonzero `[0,0,1]`/`[0,0,2]` pixels in before `pool` were a 1 px subpixel viewport border of the movie peeking around `_curtain`). Once `FillPool` released at 43.55 s, the map finished reading, `MapLevel` matched, `_curtain` hid, and `after-the-fill.png` showed the movie. Similarly, `LoadingScreen` (`sortingOrder = 70`) checked `MovieView.PictureVisible` but not `MovieView.Still`, so it could cover the still card.

After the fix, `/map/lchb/lchb02/` reads in **0.20 s** (`pool`) / **0.24 s** (`pool-ask`) on x-boss and **0.39 s** on x-left even with the .NET thread pool saturated, `RoomLoadHold` releases in 223–269 ms instead of timing out at 15 s, and `OpeningView` / `LoadingScreen` yield whenever `MovieView.Showing` is true.

## 3. Changes (`file:line`)

- `unity/FFXUnity/Assets/FFXU/Runtime/FrameWorkers.cs:1-156` (new, + `.meta`): dedicated `FrameWorkerPool` / `FrameWorkers` (`Math.Clamp(ProcessorCount / 2, 2, 4)` background threads, `!IsThreadPoolThread`, plain `TaskCompletionSource<T>` so main-thread awaits post directly to `UnitySynchronizationContext` and non-context continuations stay off the .NET thread pool).
- `unity/FFXUnity/Assets/FFXU/Runtime/ClassicLibrary.cs:139-160,216-235,353,732`: moved `GltfExtras.Read`, `ClassicTextureLoader.LoadImage` PNG decode, and `RunSmoothWorkerAsync` onto `FrameWorkers.Run`; added `BudgetDeferAgent.InlineDurationDefer` around `import.Load` so glTFast does not punt stream copy / JSON parsing to `Task.Run` while preserving per-frame `ShouldDefer()` / `BreakPoint()` budgeting.
- Other audited frame/reveal `Task.Run` paths moved to `FrameWorkers.Run`:
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Foliage/FoliageRuntime.cs:1327,1733` (`FloorTask`, `WorkerTask`, which gate `RevealHolding` / `LoadingScreen`);
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraTextures.cs:44-45` (prebuild awaited by foliage reveal);
  - `unity/FFXUnity/Assets/FFXU/Runtime/Rooms3D/RebuiltRoom.cs:168`;
  - `unity/FFXUnity/Assets/FFXU/Runtime/Cameras/RoomColliders.cs:57`;
  - `unity/FFXUnity/Assets/FFXU/Runtime/Cameras/CameraModes.cs:797`;
  - `unity/FFXUnity/Assets/FFXU/Runtime/Map/MapView.cs:415,427`;
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/AutosaveChocobo.cs:813`;
  - `unity/FFXUnity/Assets/FFXU/Runtime/ReserveIdle.cs:240`;
  - `unity/FFXUnity/Assets/FFXU/Runtime/UI/Ui.cs:1415`.
  (Non-frame user/setup/debug I/O such as `SaveController`, `AnywhereLoadView`, `SetupFlow`, `BugReports` intentionally stayed on the .NET thread pool so slow disk I/O cannot starve `FrameWorkers`.)
- `unity/FFXUnity/Assets/FFXU/Runtime/Media/MovieView.cs:28-31,2314-2323`: added `Showing` (`_visible || Still != StillKind.None`); removed the `poolFilled` black-picture exemption from `CardPicture.Fault`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/OpeningView.cs:34-39,63-67`: added `ShouldShowCurtain(revealed, movieShowing)` and hid `_curtain` while `MovieView.Instance is { Showing: true }`.
- `unity/FFXUnity/Assets/FFXU/Runtime/Setup/LoadingScreen.cs:151`: yield to `MovieView.Instance is { Showing: true }`.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/MovieCloseTest.cs:451,709-735`: `CheckCard` now judges black pictures unconditionally via `CardPicture.Fault(text, reading)`.
- `tools/x11-grab.py:1-161` (new) and `tools/xleft.sh:29-30,148,294-301,366-411`: added `tools/xleft.sh shot STAMP OUT.png` to grab only the X11 window owned by the recorded PID for `STAMP` (verified via `/proc/<pid>/cmdline`).
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MovieNoPictureWatchTests.cs:746-811,1140-1206`: updated `CardPicture.Fault` tests and added 4 EditMode tests (`BootCurtainYieldsToAShowingMovie`, `FrameWorkersDefaultCountIsBounded`, `FrameWorkersRunOffTheDotNetThreadPoolEvenWhenItIsStarved`, `FrameWorkersRunInParallelAndPropagateExceptionsAndCancellation`).
- `docs/dev-tools.md:143-146`: updated `--movie-shots` card judgement note.

## 4. Checks & tests

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "Movie|NoPicture|Quit|Capture|Shot"`: **230 passed / 0 failed / 0 skipped** (`.scratch/unity-EditMode.yiCQ5vbN.xml`).
- `tools/unity.sh build linux64`: `FFXU build linux64: Succeeded (0 errors)`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pool-black tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255, means **9.184 / 6.896 / 6.681**.
- Paired `pool` & `pool-ask` runs on `x-boss` and `pool-xleft` on `x-left`: all PASS exit 0 (numbers in section 1).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## 5. Lua & leftovers

- Nothing exposed to Lua: `FrameWorkers`, `ClassicLibrary`, `OpeningView`'s boot curtain, and `LoadingScreen` are engine/threading/loading infrastructure beneath gameplay and UI mods.
- Kept in `.scratch/pool-black/`: `before/` and `after/` paired PNGs and `player.log` files cited above. Both remote boxes (`x-left` and `x-boss`) cleaned with `clean --all`.

## 6. Owner check (for `docs/lanes/OWNER-CHECKS.md`)

- B235 pool-black: boot directly into a save that opens a movie (or trigger a room transition into a movie on a busy/slow machine): the movie picture (or dark teal still card if the movie file is slow) appears promptly rather than a solid black screen while the room finishes loading behind it, and rooms continue loading and revealing without a 15 s black hold even under heavy background work.
