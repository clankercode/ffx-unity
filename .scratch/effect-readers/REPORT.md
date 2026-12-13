ready d641d6933

## 1. `.Vertices` site audit (`Runtime/`, `EffectDrawView.Draw`)

| File & lines | Choice | Reason |
| --- | --- | --- |
| `Look/Fire/FireDetector.cs`:317,333,352,460,482,501,529,629,640,642,826,835,851,916,936 | `VisibleVertices` | Fire bounds, look metrics, multi-quad gate, detection |
| `Look/Fire/WeaponFireTracker.cs`:207-208,614-615,667-668 | `VisibleVertices` | Weapon fire positions, rough centre, bounds count |
| `Effects/ScreenFadeView.cs`:41,58,69,72,94 | `VisibleVertices` | PassUi2d presence, full-screen black cover, max alpha |
| `Look/FallingWater/FallingWaterPlace.cs`:86 | `VisibleVertices` | Waterfall bounding box |
| `Look/Fire/FieldPyreflies.cs`:119 | `VisibleVertices` | Wisp program presence check |
| `Look/Fire/FireRuntime.cs`:1135 | `VisibleVertices` | Parked fire presence check |
| `Effects/EffectDrawView.Rendering.cs`:72,74,84,489,492 | `VisibleVertices` | FrameBuffer UV log; underwater overlay gate & note |
| `Effects/GameFramesMovers.cs`:92,95,101 | `VisibleVertices` | Mean drawn position & track key |
| `Look/Underwater/UnderwaterProbe.cs`:62,68 | `VisibleVertices` | Matches `ViewShare` (`VisibleVertices`) |
| `Look/FallingWater/FallingWaterProbe.cs`:78-82,164-174 | `VisibleVertices` | Bounds, mean UV/position/colour trace |
| `Effects/Remaster/FxSelfTest.cs`:676-807 | `VisibleVertices` | `ListQuads`, `ListDeath`, `ListFrame` measurements |
| `Look/Fire/FireCensusSelfTest.cs`:823,827,849,857 | `VisibleVertices` | Classic fire bounds and centres |
| `Look/Fire/TorchBobSelfTest.cs`:760,776,838,864,999,1014 | `VisibleVertices` | Raw fire buckets, draw dump, weapon-fire census |
| `Look/Fire/FieldPyreflySelfTest.cs`:297 | `VisibleVertices` | TSV count matching `FieldPyreflies`/`PyreflyCardTracker` |
| `SelfTests/FarplaneProbe.cs`:439,459 | `VisibleVertices` | Guard quad index reads against held tail |
| `SelfTests/FxReflectionsSelfTest.cs`:541,557,563,583 | `VisibleVertices` | FrameBuffer presence and UV/projection diagnostics |
| `SelfTests/RoomAnimTest.cs`:571,580,588 | `VisibleVertices` | `Describe` vertex totals, alpha, screen bounds |
| `Effects/EffectDrawView.cs`:214 | Keep `Vertices` | Wire decode |
| `Effects/GrowthHold.cs`:70,72,94 | Keep `Vertices` | Computes `HeldVertices` from whole count |
| `Effects/EffectBlend.cs`:113,157,218-303 | Keep `Vertices` | Blend pairing (held slots withheld via `WithholdHeld`) |
| `Effects/EffectDrawView.AtOne.cs`:217-221,279-282 | Keep `Vertices` | `CopyDraw` full slice & `AppendBlend` pairing |
| `Effects/EffectDrawView.Verify.cs`:58 | Keep `Vertices` | Fast vs reference decode verification |
| `Effects/EffectDrawView.Rendering.cs`:980,990 | Keep `Vertices` | `CensusDraws` raw capture dump (already logs `held=`) |
| `Look/Fire/IntroFireSelfTest.cs`:650,658 | Keep `Vertices` | Raw JSON dump pairing full `indices` with `pos/col/uv` |

Stayed in C# (not Lua): per-vertex capture readers and self-tests run in zero-GC hot loops over `EffectDrawView.Frame` arrays. Updated `Runtime/Effects/README.md`.

## 2. Tests & mutation check (`d641d6933`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "FxCaptureCostTests|GameFramesTests|AlwaysAtOneTests|EffectMeshUploadTests|EffectReplacementTests|EffectsWireTests|FallingWaterRulesTests|FallingWaterShapesTests|FieldPyrefliesTests|FireCandleTests|FireRuntimeMergeTests|FireScreenTests|FoliageRevealHoldTests|IntroFireTests|PyreFarFlyTests|PyreSmokeTests|ScreenPassesTests|UnderwaterTests|WeaponGroupTests"`: **416 total, 412 passed, 0 failed, 4 skipped** (GPU-only tests).
- 3 new tests in `FxCaptureCostTests.cs` (`FireDetectorIgnoresHeldGrowthTail`, `FallingWaterPlaceIgnoresHeldGrowthTail`, `ScreenFadeViewIgnoresHeldGrowthTail`): **3/3 passed** on `d641d6933`.
- **Mutation check** (reverted `FireDetector.cs`, `FallingWaterPlace.cs`, `ScreenFadeView.cs` to `ffxu-dev`, ran `tools/unity.sh test EditMode "IgnoresHeldGrowthTail"`): **3/3 failed** (exit 8; `MeasureEffect`, `FallingWaterPlace.Falls`, `ScreenFadeView` each failed on the held tail; `.scratch/effect-readers/mutation-results.xml`), then restored cleanly.

## 3. Bench (`--bench=field --devsave=51`, kami00, x-left `--exclusive`, windowed)

- Before (`5e9853cb5`, 3153 frames, 299 updates): `GPU during the run: others 0.5% on average, 1.3% at most (16:38:30 gnome-shell:1.3), over 10 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 34% on average, 47% at most`.
- After (`d641d6933`, 3378 frames, 298 updates): `GPU during the run: others 0.5% on average, 1.3% at most (16:50:18 gnome-shell:1.3), over 9 samples; GPU busy 48% on average; shader clock 800-1640 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 27% at most`.

| Metric (ms unless noted) | Before (`5e9853cb5`) | After (`d641d6933`) |
| --- | --- | --- |
| `main_work_minus_present_wait` mean / p95 / p99 | 2.926 / 4.298 / 4.900 | 2.682 / 3.843 / 4.249 |
| `render_thread` mean / p95 / p99 | 0.783 / 1.116 / 1.407 | 0.794 / 1.071 / 1.276 |
| `gpu_frame` mean / p95 / p99 | 2.222 / 3.393 / 3.610 | 2.081 / 3.229 / 3.453 |
| `frame_gap` mean / p99 (fps) | 3.172 / 5.112 (315.3) | 2.960 / 4.463 (337.8) |
| GC alloc / frame (gen0/1/2) | 610.0 B / 0.596 KB (0/0/0) | 599.1 B / 0.585 KB (1/1/1) |
| `probe/fx.build-all` update mean / p95 / p99 | 0.470 / 0.609 / 0.677 | 0.414 / 0.521 / 0.590 |
| `probe/fx.build-all` all-frames mean / p95 | 0.0448 / 0.4619 | 0.0367 / 0.3949 |
| `probe/fx.build-primitives` update mean / p95 | 0.093 / 0.118 | 0.086 / 0.104 |
| `probe/fx.tick` update mean / p95 | 1.032 / 1.293 | 0.929 / 1.147 |

Full JSONs & per-probe TSVs saved in `.scratch/effect-readers/bench-{before,after}-{kami00.json,kami00.gpu-others.txt,probes.tsv}`.

## 4. Live checks, item 3 (`RoomAnimTest`) & sweep (`d641d6933`)

- **kami00 ×2 `--fx-verify`** (`--devsave=51 --selftest-game-frames=kami00 --frames-speeds=2 --fx-verify`): **PASS**; `ffx fx-verify: 120 captures, 100 blended starts, 0 mismatches (last: 59 draws, 5368 vertices)`; 0 log-scan errors.
- **Garuda with `--falling-water=classic`** (`--devsave=7 --battle=8,0,4 --falling-water=classic --selftest-room-anim=garuda-classic --room-anim-speeds=1,2 --room-anim-fps=60`): **PASS**;
  - x1: `always-1x effects drawn in 259 frame(s), changed 150 time(s), 149 source change(s), the source's game ticks 30.0 a second (head 30.2), 0 jump(s) to the newest;`
  - x2: `always-1x effects drawn in 258 frame(s), changed 257 time(s), 122 source change(s), the source's game ticks 29.6 a second (head 30.0), 2 jump(s) to the newest;`
  - summary: `always-1x: x1@60 listed 30.0 ticks/s, game 30.2 ticks/s; x2@60 listed 29.6 ticks/s, game 59.8 ticks/s; 0 refused mesh upload(s) since the start`
- **Garuda without `--falling-water=classic`** (default Remastered falls): **PASS** (`AtOneShown` skips `FallTaken` draws at 1× too; `AtOneFallTaken` counts them);
  - x1: `always-1x effects drawn in 0 frame(s) (2561 draw(s) in 263 frame(s) taken by falling-water), changed 0 time(s), ...`
  - x2: `always-1x effects drawn in 0 frame(s) (2780 draw(s) in 278 frame(s) taken by falling-water), changed 0 time(s), ...`
  - summary: `always-1x: 5341 listed draw(s) across 541 frame(s) taken by falling-water (use --falling-water=classic to test the always-1x clock); 0 refused mesh upload(s) since the start`
- **Sweep** (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/effect-readers tools/xleft.sh sweep 7 15 27`): **3/3 PASS**, 3 exact map/update matches, RGB means 9.367 / 6.891 / 6.68 (median 6.891, worst 9.367 ≤ 12/255).

Known gaps: none. Privacy: `python3 -I tools/check-privacy.py` clean. Both `x-left` and `x-boss` cleaned (`clean --all`); `.build/player` removed. Left in `.scratch/effect-readers/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, `bench-{before,after}-{kami00.json,kami00.gpu-others.txt,probes.tsv}`, `mutation-results.xml`, `live/{kami00-fxverify.log,garuda-classic.log,garuda-remastered.log,sweep.stdout}` (cited evidence).
