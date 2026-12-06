review movie-fsr3: land with follow-ups
3a79e903

# Review: lane B119 `movie-fsr3`

Reviewed from `a2532e55` (`986556d7` merged) to `3a79e903`. Licence/provenance clean: both compute shaders carry AMD FidelityFX SDK v2.4.0 MIT notices, `THIRD-PARTY-NOTICES.md` lists the SDK/version, and no SDK binaries or non-MIT code exist.

## Findings & fixes (one commit each)

1. **[High] Compute-unsupported row not greyed & Off loaded compute shaders (`OptionsPanel.cs:268`, `MovieFrameGenResources.cs:87`, `MovieView.cs:371`) — fixed in `00c4ee1d`.** Added zero-shader-load `HasComputeSupport`, `"Off (unsupported)"` label + `enabledWhen` greying, short-circuited `IsSupported` when Off/Classic, and EditMode `OptionsPanel` row tests.
2. **[High] `FrameBudgetGuard` never recovered once tripped, risked stutter loops, `SeekGate.IsInFlight` could stick forever, and 60 fps replacements weren't bypassed (`MovieView.cs:373,440,637`, `MovieFrameGenSettings.cs:77,262,305`) — fixed in `20a7748f`.** Observe guard during fallback with exponential backoff (`RecoverCount=120`) and 3-trip latch per movie; keep missed-midpoint streak across intermediate ticks; bound `SeekGate.IsInFlight(now)` by `InFlight`; skip FG ingest on seek tick; keep RTs across pause/seek and detach `_image.image` before release; bypass `>=45 fps` sources; align `atEnd` flip to 60 Hz.
3. **[High] 1080p/odd-size optical-flow border rows uninitialized, missing SCD `globallycoherent`/`AllMemoryBarrier()`, 42 per-frame `params int[]` allocs, `MovieClipRecorder.Flush()` readback deadlock, and 30 Hz sync readback in bench (`MovieFrameGenerator.cs:226,306`, `FfxuFsr3OpticalFlow.compute:80,326`, `MovieClipRecorder.cs:115`, `MovieFrameGenSelfTest.cs:482`) — fixed in `1f54dd04`.** Dispatched `ComputeOpticalFlowV5` over `((flowW+1)/2, (flowH+1)/2)`, added SCD coherence barriers, reused `int[2]`, called `AsyncGPUReadback.WaitAllRequests()` in `Flush()`, gated bench SCD readback behind `--movie-fg-log-cuts`, and added `--movie-fg-stress`.
4. **[High] OptionsPanel row called `ApplyGraphics(Run())` (`OptionsPanel.cs:274`) — fixed in `6d4ebb8a`.** Mutated URP pipeline refs in EditMode, breaking shader stripping in a subsequent build; switched to `MovieFrameGenRuntime.Apply(Run().MovieFrameGen)`.
5. **[Low] Isolated 8× bench setup could leave `_hasPrevColor=false` (`MovieFrameGenSelfTest.cs:540`) — fixed in `3a79e903`.** Require a consecutive pair (`PreviousFrame != null`) before timing.

## Checks (post-fix `3a79e903`)

- `tools/unity.sh check`: `FFXU compile ok`; `python3 -I tools/check-privacy.py`: `privacy: clean`.
- EditMode: `MovieFrameGenTests|MovieTimingTests|UpscalerTests|PcSettingsTests` **109/109 PASS**; `PcMenuTests|OpeningMovieSkipTests|MediaRegistrationTests|GameSettingsIniTests` **54/54 PASS** (`LiveLookTests|SkipFmvTests` also green in 143/143 run).
- `x-left` `--exclusive` (`fast_camera`, 1920×1080 Vulkan, `others 0.9% avg/12.7% exit-tail max, shader 800–2020 MHz, mem 100–875 MHz, box CPU 8% avg/16% max`): isolated 8× **0.531 ms/gen frame**; Off vs FSR 3 On — main work `1.67/1.95/2.08` vs `1.76/2.03/2.15 ms` (+0.09 ms), render `0.45/0.62/0.69` vs `0.46/0.68/0.75 ms`, GPU `2.45/3.17/3.24` vs `3.22/4.35/4.43 ms`, pacing `33.33` vs `16.72/16.78/16.83 ms`, 0 dropped.
- `x-boss` hidden (`fast_camera`, 1920×1080 Radeon 8060S Vulkan): isolated 8× **0.472 ms/gen frame**; Off vs FSR 3 On — main work `1.79/2.15/2.35` vs `1.85/2.20/3.05 ms` (+0.06 ms), render `0.33/0.42/0.48` vs `0.31/0.41/0.51 ms`, GPU `0.98/1.49/1.70` vs `1.66/2.28/2.32 ms`, pacing `33.34` vs `16.73/16.79/17.05 ms`, 0 dropped.
- `x-left` `--api glcore` `--movie-fg-stress`: **PASS** (`supported=True`, `853×481`, `1281×721`, `640×480`, `1920×1080` + 2.35:1 letterbox cut guard all clean; 20 consecutive movies `alloc_after5=116.3 MB -> alloc_after20=116.3 MB`, `delta=-0.05 MB`).
- Lip sync (`x-left` `--exclusive`, `others 0.9%/1.8% max, CPU 16%/27% max`): **1st −17.6 ms / 99th +16.8 ms**, 0 slips, PASS.
- `x-boss` live checks: `--movie-catch-up --movie-fg=fsr3` (replacement movie) **PASS**; `--speed=2 --movie-fg=fsr3` **PASS** (−5.4/+17.6 ms); `--look=classic --movie-fg=fsr3` Skip FMV **PASS**.
- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS** (`mean=9.205 / 6.891 / 6.667`, median `6.891` / worst `9.205`).

## Follow-ups

- Await owner's decision on `http://xsm:10435/ffxu/movie-fsr3/index.html` (live FSR 3 vs offline RIFE cache vs both vs neither).
- When the owner's silent AV1 set is wired into the replacement path, spot-check one 640×480 and one 1280×720 AV1 movie with `--movie-fg=fsr3` (the 640×480 pipeline and `RegisterMovieFile` replacement path are already verified above).
