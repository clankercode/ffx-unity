ready 32f83b7de

# B237 gl-frame-times

## 1. GPU time on OpenGL (`enableFrameTimingStats` and GPU timer probe)

- **Why Vulkan works with `enableFrameTimingStats: 0`:** In Unity 6000.3.29f1 non-Development Linux players (`BuildOptions.StrictMode`), `ProfilerRecorder.StartNew(ProfilerCategory.Render, "GPU Frame Time")` (and `FrameTime.GPU` with `ProfilerRecorderOptions.GpuRecorder`) already returns GPU frame time on Vulkan even when `FrameTimingManager.IsFeatureEnabled()` is `false` (`bench-before-vk-1/2`: 3,814–3,827 samples, mean `2.84 ms`).
- **Measured cost of `enableFrameTimingStats: 1`** (`--bench=besaid --bench-seconds=15 --look=remastered`, x-left windowed `--exclusive`, AMD Radeon RX 5700 XT, 2 runs per API; identical clocks `800–2020 MHz` shader / `100–875 MHz` memory):

| API & setting | Size | Frames (2 runs) | Main-thread work mean / p95 / p99 (ms) | Render thread mean / p95 / p99 (ms) | GPU mean / p95 / p99 (ms, samples) | GPU during the run |
|---|---|---|---|---|---|---|
| Vulkan, `fts=0` | 1861×1024 | 3827 / 3814 | 3.484 / 4.862 / 5.473 | 1.063 / 1.434 / 1.651 | 2.837 / 3.699 / 4.739 (n=3827/3814) | others 0.4–0.5% avg (1.2–1.3% max), CPU 26–27% avg |
| Vulkan, `fts=1` | 1861×1024 | 3797 / 3807 | 3.501 / 4.841 / 5.384 | 1.065 / 1.444 / 1.680 | 2.840 / 3.731 / 4.705 (n=3797/3807) | others 0.4% avg (1.2% max), CPU 24% avg |
| **Vulkan delta** | — | — | **+0.017 ms** mean | **+0.002 ms** mean | +0.003 ms | — |
| OpenGLCore, `fts=0` | 1861×1011 | 3911 / 3968 | 3.769 / 4.809 / 5.407 | 2.089 / 2.694 / 3.061 | unavailable (n=0/0) | others 2.7–2.8% avg (3.6–4.1% max), CPU 26–29% avg |
| OpenGLCore, `fts=1` | 1861×1011 | 3957 / 3949 | 3.758 / 4.785 / 5.353 | 2.076 / 2.663 / 3.061 | unavailable (n=0/0) | others 2.7–2.8% avg (3.7–3.8% max), CPU 26% avg |
| **OpenGLCore delta** | — | — | **-0.011 ms** mean | **-0.013 ms** mean | **still 0 samples** | — |

- **No Unity GPU timer works on Linux OpenGLCore** (evidence in `.scratch/gl-frame-times/logs/probe-gl.log` vs `probe-vk.log`, with both `enableFrameTimingStats: 1` and `enableOpenGLProfilerGPURecorders: 1` active):
  - `FrameTimingManager.GetLatestTimings(4, buf)` returns 4 valid timings with real `cpu` (`6.24–6.25 ms`), `main` (`2.01–2.34 ms`), `render` (`0.49–0.62 ms`), and `wait` (`3.90–4.23 ms`), and **`gpuFrameTime = 0.0000`** on every frame (matches Unity 6's platform support table: Linux OpenGL GPU frame time is unsupported).
  - All 69 `ProfilerRecorderHandle`s (53 render/GPU/frame/camera/gfx recorders opened with both `Default` and `ProfilerRecorderOptions.GpuRecorder`) plus 6 legacy `UnityEngine.Profiling.Recorder` markers (`GPU Frame Time`, `Camera.Render`, `RenderLoop.Draw`, `Gfx.PresentFrame`, `Main Camera`, `RenderPipelineManager.DoRenderLoop_Internal`) yielded **0 nonzero GPU time counters** on OpenGLCore (`GPU Frame Time` `last=0`, `FrameTime.GPU` `last=0`, every `GpuRecorder` `count=0`, every legacy `gpuElapsedNanoseconds=0`). In the same probe build on Vulkan, `GPU Frame Time` returned `1.3156 ms`, `FrameTime.GPU` (`GpuRecorder`) returned `1.3388 ms`, and `FrameTimingManager` returned `1.3388 ms`.
- **Decision:** Kept `enableFrameTimingStats: 0` in `ProjectSettings.asset` (turning it on gives zero GPU samples on OpenGLCore and adds `+0.017 ms` main-thread work on Vulkan for no gain). Added `FrameTimeSnapshot.GpuUnavailableLabel(GraphicsDeviceType)` so bug reports (`report.md`, `snapshot.txt`, `BugReports.Costs.Line()`) and `BenchTest` logs explain why GPU time is missing (`unavailable (Unity provides no GPU timer on Linux OpenGLCore)`) instead of bare `unavailable`, `-1.00`, or fake `0.000`. Note: neither `FpsHud` (`-`) nor `FpsOverlay` (`F9`) reads GPU time (both plot `Time.unscaledDeltaTime` only).

## 2. The 3440×1440 hall run (`guad06`, Q-68, ×1, Remastered, x-left windowed)

- **Window size:** x-left's desktop display is 1920×1080; requesting `--size 3440x1440` windowed on Vulkan/Wayland clamps to **`1861×1024`** (the largest windowed size the box's work area holds).
- **Coverage:** Each run loaded B221's read-only owner Q-68 save copy (`--loadpack`), walked to all 6 party members in `guad06` via `--camera-cutscene-talk-all` (`ClickToMoveController.StartWalkToTalkTarget`), played through the Seymour proposal scene and the entire `PRO_us.webm` FMV (`--camera-cutscene-until-movie --movie-trace`) into `guad07`, alternating 2 s windows with `Game` on the same run. Full-screen FMV frames are tracked separately so 3D scene comparisons stay apples-to-apples (`Free` holds the game paused by design, so during the FMV itself `Game` played `PRO_us.webm` unpaused while `Free` was measured on all 3D hall talks + Seymour proposal frames).

| Run / Camera | 3D scene frames | Main-thread work mean / p95 / p99 (worst) ms | Render mean / p95 / p99 (worst) ms | GPU mean / p95 / p99 (worst) ms | Δ vs Game (work mean / p95) | Render / GPU Δ p95 | FMV `PRO_us.webm` |
|---|---|---|---|---|---|---|---|
| **Third + lock** (`hall2-third`) | 3,339 | 6.40 / 10.56 / 11.33 (23.1) | 1.19 / 1.65 / 2.09 (2.8) | 4.47 / 5.06 / 5.10 (5.6) | **+0.93 / +0.86 ms** | +0.13 / +0.02 ms | 77.77 s, **29.97** native / **29.99** dec fps, picture True |
| └ Game (same run) | 5,539 | 5.46 / 9.71 / 10.80 (45.4) | 1.13 / 1.52 / 1.85 (7.9) | 4.56 / 5.04 / 5.35 (7.0) | — | — | work 4.93/6.20/6.50, gpu 5.75/6.96/6.99 ms |
| **First + lock** (`hall2-first`) | 3,130 | 6.03 / 9.42 / 10.31 (22.1) | 1.21 / 1.54 / 1.99 (5.3) | 4.33 / 4.90 / 5.28 (5.9) | **+0.33 / +0.10 ms** | +0.10 / -0.30 ms | 77.75 s, **29.97** native / **29.88** dec fps, picture True |
| └ Game (same run) | 5,311 | 5.70 / 9.32 / 10.22 (25.7) | 1.15 / 1.44 / 1.59 (2.5) | 4.64 / 5.20 / 5.56 (6.6) | — | — | work 4.88/6.22/6.57, gpu 5.77/6.97/7.00 ms |
| **Free** (`hall3-free`) | 5,396 | 4.03 / 4.92 / 5.22 (9.5) | 1.13 / 1.40 / 1.62 (6.0) | 4.92 / 5.71 / 5.84 (6.6) | **-1.27 / -3.80 ms** | +0.00 / +0.45 ms | 77.77 s, **29.96** native / **29.89** dec fps, picture True |
| └ Game (same run) | 5,200 | 5.30 / 8.72 / 9.87 (74.4) | 1.11 / 1.40 / 1.58 (2.9) | 4.66 / 5.26 / 5.62 (6.9) | — | — | work 4.79/5.94/6.41, gpu 5.85/6.97/7.00 ms |

- **GPU during the runs** (all quiet, identical `800–805 MHz` shader clock):
  - `hall2-third`: `others 0.7% avg (1.1% max), GPU busy 44% avg, shader 800-805 MHz, mem 500-875 MHz, box CPU 28% avg (41% max)`.
  - `hall2-first`: `others 0.8% avg (1.2% max), GPU busy 26% avg, shader 800-800 MHz, mem 100-875 MHz, box CPU 17% avg (25% max)`.
  - `hall3-free`: `others 0.8% avg (1.3% max), GPU busy 28% avg, shader 800-805 MHz, mem 100-875 MHz, box CPU 13% avg (23% max)`.
- **Verdict:** No camera is over 1 ms worse than `Game` at p95 (Third `+0.86 ms`, First `+0.10 ms`, Free `-3.80 ms`; render and GPU p95 deltas all within `±0.45 ms`). All Game worst frames (`45.4 / 25.7 / 74.4 ms`) occurred on the post-FMV `guad07` room load transition; Third/First/Free worst frames stayed at `23.1 / 22.1 / 9.5 ms`. `PRO_us.webm` played at its full 29.97 fps rate in all three runs with zero stalls.
- **Lua / modding:** Work stays in C# (`FrameTimeRing`, `BugReports`, `BenchTest`, `CameraCutsceneSelfTest` profiling/self-test code); no Lua API change needed.

## Changes (`32f83b7de`, base `09ab44e47`)

- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/FrameTimeRing.cs:6,136-141,217-259,340-425`: `FrameTimeSnapshot.GraphicsApi`, `GpuUnavailableLabel(GraphicsDeviceType|string)`, `GraphicsApi:` header line in `== FrameTimes ==`, clear unavailable reason in `report.md` and `snapshot.txt`.
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/BugReports.cs:205-256,536,1235-1244,1297`: pass `SystemInfo.graphicsDeviceType` into `FrameTimeSnapshot` and `Costs`, add `FrameTimingManager` fallback in `Sample()`, print clear GPU unavailable label in `Costs.Line()` instead of fake `0.000`.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/BenchTest.cs:602-611`: use `FrameTimeSnapshot.GpuUnavailableLabel` in `ffx bench: PASS` log line when `gpu_frame.samples == 0` (JSON `-1` unchanged).
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/CameraCutsceneSelfTest.cs:73-97,154-156,244-470,859-1070`: `--camera-cutscene-talk-all` (via `ClickToMoveController.StartWalkToTalkTarget`), `--camera-cutscene-until-movie`, FMV playback-rate tracking, separate 3D scene render/GPU percentiles and p95 delta logging, one-sided `delta <= _limitMs` check.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/BugReportFrameTimesTests.cs:11,246-288`: 2 new tests (5 `TestCase`s + OpenGL/Vulkan end-to-end markdown/snapshot test) covering `GpuUnavailableLabel`.
- `docs/dev-tools.md:98,1302`: documented `--camera-cutscene-talk-all`, `--camera-cutscene-until-movie`, and the OpenGL GPU unavailable label.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (`.scratch/gl-frame-times/logs/check-final.log`).
- `tools/unity.sh test EditMode "Bench|BugReport|FrameTime|Camera"`: **157/157 passed**, 0 failed, 0 skipped (`.scratch/gl-frame-times/logs/editmode-final.log`).
- Live OpenGL verification (`--api glcore`): `--selftest-bug-report` PASS (`- GPU: unavailable (Unity provides no GPU timer on Linux OpenGLCore)` in `report.md`, `GraphicsApi: OpenGLCore` / `Gpu: unavailable (Unity provides no GPU timer on Linux OpenGLCore)` in `snapshot.txt`); `--bench=besaid` PASS (`gpu unavailable (Unity provides no GPU timer on Linux OpenGLCore)`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gl-frame-times tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches (`7: 9.263`, `15: 6.891`, `27: 6.681`, median `6.891`, worst `9.263` within `12/255`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check

- Start the player with `-force-glcore`, press **Insert**, and file a bug report: verify `report.md` under `## Frame times` reads `- GPU: unavailable (Unity provides no GPU timer on Linux OpenGLCore)` and `snapshot.txt` has `GraphicsApi: OpenGLCore` and the same GPU note (while Vulkan still shows GPU ms).
- Optionally, on your 3440×1440 desktop, play the Great Hall (`guad06`) from Q-68 at ×1 through the proposal scene and Seymour FMV in Third, First, and Free camera (x-left windowed clamped to 1861×1024; all three stayed within 1 ms of Game at p95 and `PRO_us.webm` played at 29.97 fps).

## Cleanup & `.scratch/gl-frame-times/`

- Cleaned run folders and deleted the Q-68 save copy on both boxes (`tools/xleft.sh --host x-left clean --all` removed 518 MB; `x-boss` empty; verified absent on both).
- Left in `.scratch/gl-frame-times/` (~16 MB): `PROMPT.md`, `REPORT.md`, and cited logs/JSONs/reports under `logs/` (`bench-before-*`, `bench-after-*`, `probe-gl/vk.*`, `bugreport-*-gl*`, `bench-label-gl.*`, `hall2-third.*`, `hall2-first.*`, `hall3-free.*`, `check-final.log`, `editmode-final.log`, `sweep-final.log`; no save files).

## Review (glm54, medium effort): what the text above needs to be read with

`REVIEW.md` beside this file has the findings and the commits. What changes the lane's text above:

- **The GPU label is Linux's.** It reads `unavailable (Unity provides no GPU timer on Linux OpenGLCore)` now: Unity's manual lists Linux with the OpenGL API as the one case without GPU time, and that is what the probe measured. Anywhere else 0 GPU samples reads `unavailable (no GPU timing samples on <API>)`. The owner check below means the new text.
- **Free's row is not like for like.** Free holds the game still while it draws (0 upd/s in its windows, the Game camera's 30.1, `hall3-free.log`), so its scene frames lack the game's update: the -1.27 ms (mean) and -3.80 ms (p95) are no saving of the camera. The self-test's rule line says `not like for like` for such a mode now. Third + lock is the hall's real result: +0.93 ms mean and +0.86 ms p95 against a 1 ms limit.
- **The rule judges the p95 now.** The verdict lines above printed it; only the mean was judged.
- **`hall2-third.log`'s "round 3" is the second pass.** A moment with no talk target spent round 2 there, and without `--camera-cutscene-until-movie` the run would have ended at that gap. A round counts once it has walked to someone now.
- **`sync |behind| mean 359 ms` is no sync error.** It is how far the picture is held behind the game's movie clock for its sound, by design (lane B18); the line says that now.
- **`--camera-cutscene-until-movie` still ends at `--camera-cutscene-seconds`.** The hall runs above needed one above the whole scene (about 330 s with the movie); the default 40 s stops long before the movie.
- **The `Sample()` fallback listed under Changes is gone.** It could not run in our players: `FrameTimingManager.IsFeatureEnabled()` is false in a release player with Frame Timing Stats off, and on OpenGLCore its GPU half stayed empty in the lane's own probe.
- **talk-all walks to people only.** The game offers its things as talk targets too. On Besaid beach (`--devsave=7`) the nearest is the save sphere (worker 18): the review's run walked to it, tapped Confirm into its menu and measured that menu for 87 s, with no scene (the own cameras give way to a menu). An object is skipped now, each said once in the log (`talk-all: not walking to w18 (f001, kind 5): an object, not a character`).
- **talk-all is for scenes of long talks.** Where each talk is one line, every window is cut at once. On Besaid beach the review's run walked to all nine targets twice (18 talks of 0.3 to 1.5 s, the three objects skipped) and failed by the under-30-frames rule: Game 4 scene frames, Third person 0, Free 959 (Free holds the game still, so its windows run their whole 2 s). The hall's long talks are what it was made for.
- **`--selftest-bug-report` needs a save** (`--devsave=7` or `--loadpack=SAVE`). Without one the run stands at the title; it used to go on until its runner's time was up, and fails after 120 s now (`the field never came`).
