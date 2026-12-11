ready 516369a55

# B231 report-frames

## Outcomes

1. **(b) Frame times in the bug report.**
   - Added a zero-allocation rolling ring buffer (`FrameTimeRing`, capacity 2,400 samples = ~10 s up to 240 fps) fed each gameplay frame in `BugReports` from already-open `ProfilerRecorder`s (`Main Thread`, `CPU Main Thread Present Wait Time`, `Gfx.WaitForPresentOnGfxThread`, `WaitForTargetFPS`, `CPU Render Thread Frame Time`, `GPU Frame Time`, with `FrameTimingManager` fallback only when render/GPU recorders are unavailable) plus `Time.unscaledDeltaTime`.
   - On `Insert` (`Begin()`), the last ~10 s are copied into a pre-allocated scratch array (`_frameCopy`) with zero heap allocation and zero sorting/formatting on the main thread. Both `report.md` (short `## Frame times` block) and `snapshot.txt` (full `== FrameTimes ==` section with header metadata, mean/p50/p95/p99/worst+age summaries, and every per-frame row) are formatted on the worker thread during `BugReportFiles.Write`.
   - Each series reports mean, p95, p99, and worst frame with age in seconds (or `unavailable`, never a fake 0), with time between frames explicitly labelled as frame gap (includes waits/sleeps). `report.md` and `snapshot.txt` also include look (`Classic`/`Remastered`), camera mode asked and drawn (`First (drawing Game)` when an own mode gave way), and game speed.
   - **Open time before vs after** (`--devsave=7 --selftest-bug-report`, x-boss hidden player, Vulkan):
     - Before (`a38bf3da2`): key's frame `3.30 ms` (key's own work `1.20 ms`, gathering `0.61 ms`, hold `0.32 ms`), box first frame `1.68 ms`, submit `1.16 ms`, toast `0.32 ms`; 317 frames key-to-toast: longest `6.12 ms`, mean `1.592`, p95 `2.572`, p99 `4.332`.
     - After (`516369a55`): key's frame `2.66 ms` (key's own work `1.09 ms`, gathering `0.69 ms`, hold `0.30 ms`), box first frame `1.60 ms`, submit `1.49 ms`, toast `0.29 ms`; 318 frames key-to-toast: longest `5.17 ms`, mean `1.428`, p95 `2.493`, p99 `4.135`.
   - **Live report evidence** (`.scratch/report-frames/live-report.md`, `live-snapshot.txt`, 833 frames over 6.54 s): `Main-thread work (minus waits/sleeps): mean 2.72 ms, p95 5.42 ms, p99 40.54 ms, worst 104.95 ms (5.7 s ago)`, `Render thread: mean 0.37 ms, p95 0.59 ms, p99 0.79 ms, worst 4.28 ms (3.6 s ago)`, `GPU: mean 1.33 ms, p95 2.04 ms, p99 2.14 ms, worst 2.23 ms (1.5 s ago)`, `Time between frames (frame gap, includes waits/sleeps): mean 8.58 ms, p95 7.56 ms, p99 47.85 ms, worst 524.47 ms (6.5 s ago)`.

2. **(c) Size-aware culling padding.**
   - `ClassicLibrary.TryComputeActorLocalBounds` computes each character asset's bind-pose local bounding box once on first instantiate (combining skinned bind-pose meshes and rigid part transforms, applying `StateView3D`'s `Euler(0, 0, 180)` FlipXY) and caches it on `Asset`, `Instance`, and `GameStateView`'s model-bounds registry (`StateView3D.Attach` also registers `n.GameModel` for swapped `c10x` models).
   - `GameStateView.PreviousOf()` caches per-actor `RootScale` once per snapshot and syncs per-actor kept bounds only when the snapshot changes or a new model registers (`_boundsVersion` check: zero dictionary lookups and zero allocations on steady-state frames).
   - `GameStateView.PaddedActorBounds` scales the kept local bounds by `RootScale`, applies a `0.35` bend floor on transverse axes for elongated/serpentine monsters, rotates into a world AABB using `root.Basis`, and adds `20` units of turn/animation margin on each side. Unloaded models fall back to the old 35-unit box (`[-35..35, -23..47, -35..35]`). `ClothView.DecideSlots` uses the same size-aware helper.

3. **Lua / modding:** Both features stay in C# (Unity `ProfilerRecorder`/`FrameTimingManager`, worker file I/O, mesh bounds, and per-frame frustum culling inside `GameStateView.Actors()`). No Lua API surface changed.

## Changes (`516369a55`)

- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/FrameTimeRing.cs:1-404` (+ `.meta`): `FrameTimeSample`, zero-alloc `FrameTimeRing`, `FrameMetricStats`, `FrameTimeSummary`, `FrameTimeSnapshot` (`AppendMarkdown`, `WriteSnapshotSection`).
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/BugReports.cs:131-136,266-267,294,370,382,459-460,523-527,573,1126-1238,1408-1416`: persistent `ProfilerRecorder`s, zero-alloc `RecordFrameTime()`, `_frameCopy` capture in `Gather()`, asked+drawn camera mode text, JIT precompile of ring/snapshot types, live self-test check for `## Frame times` and `== FrameTimes ==`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/PauseInfo.cs:59-60,245-249,540-553`: `BugReportData.FrameTimes`, `## Frame times` block in `report.md`, streamed `== FrameTimes ==` append to `snapshot.txt`.
- `unity/FFXUnity/Assets/FFXU/Runtime/ClassicLibrary.cs:389-391,535-545,1042-1044,1067-1125`: once-per-asset bind-pose local bounds (`TryComputeActorLocalBounds`) and `GameStateView.RegisterModelBounds`.
- `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs:775-776`: registers bounds under `n.GameModel` on `Attach`.
- `unity/FFXUnity/Assets/FFXU/Runtime/GameStateView.cs:383-424,506-546,693-788,851,872-886`: model-bounds registry, per-snapshot scale/bounds arrays, `PaddedActorBounds` and size-aware `InPaddedFrustum` in `Actors()`.
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs:843`: size-aware `InPaddedFrustum` in `DecideSlots`.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/BugReportFrameTimesTests.cs:1-184` (+ `.meta`): 3 tests for ring wrap/windowing, exact stats & `report.md`/`snapshot.txt` formatting from a fake ring, and unavailable/empty handling.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/CameraCutsceneTests.cs:111-287`: 4 tests for large-outside-in / small-outside-out padding, asymmetric rotation & `RootScale`, registered-model end-to-end `Actors()` culling, and `TryComputeActorLocalBounds`.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/RealDataIsolation.cs:171`: resets `GameStateView.ClearModelBoundsForTest()`.
- `docs/dev-tools.md:1269,1272`: documented `## Frame times` in `report.md` and `== FrameTimes ==` in `snapshot.txt`.

## Model extent census (actor-root bind-pose vs old 35-unit box `[-35..35, -23..47, -35..35]`)

Measured via `ffx-import chr` over all drawable character models (`.scratch/report-frames/census.txt`, `census.json`; 2 non-drawable entries skipped: `c051`, `m999`):
- **Monsters:** 340 measured, **54 exceed the old 35-unit box** (44 exceed 35 u from root on an axis; 10 more extend below `Y = -23`):
  - `m185` (Basilisk), `m186` (Anacondaur), `m311` (Jormungand), `m322` (Basilisk): `min=[-18.04,-5.31,-37.09] max=[18.04,25.09,126.45]` (`max_abs=126.45`)
  - `m119` (Evrae): `min=[-5.24,-10.71,-37.90] max=[5.24,41.44,109.99]` (`109.99`)
  - `m120` (Evrae Altana), `m283` (Shinryu): `min=[-5.24,-10.71,-37.90] max=[5.24,7.08,109.99]` (`109.99`)
  - `m153` (Lord Ochu), `m189` (Ochu), `m190` (Mandragora), `m323` (Ochu): `min=[-109.98,-18.70,-31.75] max=[109.98,93.64,26.92]` (`109.98`)
  - `m085` (Behemoth), `m086` (Behemoth King), `m307` (Catoblepas): `min=[-16.29,-99.02,-27.22] max=[16.29,40.21,17.38]` (`99.02`)
  - `m127` (Mortibody): `min=[-9.19,-37.02,-5.44] max=[9.19,90.05,1.92]` (`90.05`)
  - `m130` (Yunalesca): `min=[-81.82,-83.19,-75.19] max=[81.82,32.90,23.79]` (`83.19`)
  - `m114` (Sinspawn Echuilles): `min=[-36.33,-70.90,-31.36] max=[36.10,7.70,31.37]` (`70.90`)
  - `m128` (Sanctuary Keeper), `m282` (Th'uban): `min=[-6.50,-10.52,-14.42] max=[6.50,5.75,52.04]` (`52.04`)
  - `m087` (Chimera), `m088` (Chimera Brain), `m227` (Chimera), `m308` (Chimerageist): `min=[-25.98,-51.68,-19.08] max=[25.98,12.68,21.92]` (`51.68`); `m326` (Chimera): `min=[-25.98,-12.68,-21.92] max=[25.98,51.68,19.08]` (`51.68`)
  - `m210` (Barbatos), `m315` (Vorban): `min=[-35.54,-27.38,-51.32] max=[35.54,34.86,25.24]` (`51.32`)
  - `m125`/`m265` (Anima), `m168`, `m339` (Dark Anima): `min=[-48.13,0.00,-50.61] max=[48.13,34.15,30.27]` (`50.61`); `m267` (Anima): `min=[-48.13,-33.15,-50.61] max=[48.13,0.00,30.27]` (`50.61`); `m268` (Anima): `min=[-13.84,-49.39,-3.22] max=[13.84,0.37,18.26]` (`49.39`)
  - `m046`/`m330` (Sand Worm), `m047` (Land Worm), `m301` (Abyss Worm): `min=[-7.25,0.00,-22.93] max=[7.25,20.11,49.97]` (`49.97`)
  - `m089` (Coeurl), `m090` (Master Coeurl), `m309` (Coeurlregina): `min=[-34.89,-12.29,-20.62] max=[34.89,5.15,45.03]` (`45.03`)
  - `m095` (Demonolith): `min=[-13.88,-20.87,-37.61] max=[31.20,20.66,17.43]` (`37.61`)
  - `m099` (Ultima Weapon), `m100` (Omega Weapon), `m276` (Nemesis): `min=[-37.31,-9.51,-16.09] max=[37.31,14.06,37.60]` (`37.60`)
  - `m187` (Adamantoise): `min=[-8.42,-5.33,-16.86] max=[8.42,8.37,36.15]` (`36.15`)
  - Below `Y = -23` only: `m132` (Braska's Final Aeon, `-32.88`), `m278` (`-31.90`), `m344` (Penance, `-29.18`), `m129` (Spectral Keeper, `-26.86`), `m058` (Octopus, `-26.63`), `m101` (Tros, `-26.63`), `m048`/`m049`/`m229` (Defender/Z/X, `-23.84`), `m174` (Yu Pagoda, `-23.54`).
- **NPCs (`person`):** 224 measured, **0 exceed** in unscaled bind pose (largest: `n100`/`n101`/`n232`/`n233` at `max_abs=22.05`, size ~`24 × 27 × 27`).
- **Other kinds (for completeness):** **Aeons:** 29 measured, **5 exceed** in bind pose (`s015` `80.72`, `s016` `68.59`, `s007` `50.61`, `s013` `50.61`, `s014` `49.39`; note others like Valefor `s001` exceed at runtime via `RootScale=4`, which `PaddedActorBounds` scales). **Objects (`f*`):** 110 measured, **1 exceeds** (`f048`, `min=[-10.47,-29.31,-43.40] max=[10.47,3.53,36.51]`, `43.40`). **Party:** 48 measured, **0 exceed** (largest `c004` Kimahri `23.75`).

## Checks

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "BugReport|Bench|CameraCutscene|GameStateView|ThirdPerson|OpsCameras|Camera"`: **172/172 passed**, 0 failed, 0 skipped (`.scratch/report-frames/editmode-brief.log`); expanded filter adding `|PauseInfo|ClothCull`: **187/187 passed**, 0 failed, 0 skipped (`.scratch/report-frames/editmode.log`).
- Live bug report on x-boss hidden player (`--devsave=7 --selftest-bug-report`): **PASS**, `## Frame times` populated in `report.md` and `== FrameTimes ==` (833 rows) in `snapshot.txt`; key frame `2.66 ms` (was `3.30 ms`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/report-frames tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches (`7: 9.263`, `15: 6.895`, `27: 6.681`, median `6.895`, worst `9.263` within `12/255`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

Press **Insert** during normal play or a slow scene (in Game, First, or Third camera) and file a bug report: verify `report.md` has the `## Frame times` block (window, look, camera mode asked/drawn, speed, main-thread work minus waits/sleeps, render thread, GPU, and frame gap with mean/p95/p99 and worst age) and `snapshot.txt` ends with `== FrameTimes ==` and per-frame samples, with no hitch on opening the box. In Third/First/Free camera near large bodies (Shoopuf, large monsters/aeons), pan across them to verify they do not pop in at the view edge.

## Left in `.scratch/report-frames/`

~540 KB of cited evidence: `PROMPT.md`, `REPORT.md`, `census.py`, `census.txt`, `census.json`, `live-report.md`, `live-snapshot.txt`, `baseline-report.log`, `after-report.log`, `sweep.log`, `editmode.log`, `editmode-brief.log`. Remote run folders cleaned on both x-left and x-boss.
