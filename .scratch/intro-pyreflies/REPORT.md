# Lane B79 `intro-pyreflies`: Report

Replaced B59's three static cluster-burst emitters in `OpeningPyreflies.cs` with 1:1 card-driven `PyreSmoke` pyreflies across `znkd06-fp5`, `znkd06-fp6`, and `znkd06-fp17`, reusing `PyreSmoke`'s mesh, render pass, and untouched `FfxuPyreSmoke.shader` while keeping battle fiend-death bursts unchanged.

## 1. What the Game's Cards Do (`map 0x15d` loopdemo & `map 0x84` New Game)

Per-capture dumps of `EffectDrawView.Frame` (`cards-loopdemo-300.jsonl`, `cards-newgame-300.jsonl`, 30 Hz game updates, `--pyreflies=classic`) revealed that each individual opening pyrefly is a **draw group uniquely keyed by `hi32 = (uint)(draw.Key >> 32)`**, with only **4–8 live pyreflies across the scene at once** (mean `5.84` in loopdemo, `5.36` in New Game):

- **Head core (`14496_19_0_0_128_64`)**: 2 crossed camera-plane-parallel billboards (`8v/12i`, `|dot(n, camFwd)| = 1.0000`) at the exact world head centre, zero invalid vertices; warm-white RGB with `col[0].a` encoding the full birth-to-death visibility envelope (`0.012 → 0.992 → 0.012`).
- **Smoke/wisp trail (`14592_19_0_0_512_256`)**: 1–35 square camera-facing puffs (`4–140v/6–210i`, 8×4 animated sprite sheet advancing `+1 mod 32` per update) trailing in order `q=0..N-1`. Inactive tail slots are culled with degenerate `(0,0,0,0,0,0)` indices (100% of out-of-range uninitialized RGBA values occur strictly inside culled zero-index slots; the 1-frame dying tail after `14496` ends is 100% all-zero indices).
- **Foreground halo flares (`14272_` + `14304_`)**: closer `znkd06-fp5` hero flies add `8 + 2` additive flare quads.

| Program | Active in | Live flies (min/mean/max) | Cam dist | Head width | Life / cadence | Speed (30 Hz) / trail len | Path |
|---|---|---:|---:|---:|---|---|---|
| `znkd06-fp5` | loopdemo pre-cut (`ef < 674`) | `4 / 5.5 / 6` | `29–109 u` | `0.06–2.12 u` | `8.0 s` (`240` upd) / `1.33 s` | `1.7–13.1 u/s` / `~4.0 u` | Sweeping rising arcs beside Brotherhood/hill |
| `znkd06-fp6` | loopdemo + New Game | `1 / 1.5 / 2` | `215–279 u` | `1.66–3.72 u` | `3.0 s` (`90` upd) / `2.00 s` | `1.7–19.9 u/s` / `~6.6 u` | Brisk sweeping `+X` arcs over rear-left ruins |
| `znkd06-fp17` | loopdemo post-cut (`ef >= 676`) + New Game | `3 / 3.9 / 4` | `232–262 u` | `0.04–1.41 u` | `8.0 s` (`240` upd) / `2.00 s` | `0.5–8.6 u/s` / `~2.7 u` | Slow meandering `+X` curves over mid-right ruins |

During camera pans, card centres stay strictly in world space (only billboard orientation follows camera forward). At the loopdemo hard cut (`ef=674`), all 7 pre-cut `fp5`/`fp6` instances terminate cleanly, two empty captures follow, and new post-cut `fp6`/`fp17` instances spawn.

## 2. How Ours Follow Them & Placed-Fly `PyreSmoke` API

- **`Runtime/Effects/Remaster/PyreSmoke.cs`** (zero edits to `PyreFlight.cs` or `FfxuPyreSmoke.shader`):
  - Added a lazily allocated, zero-GC placed-fly pool (`MaxPlaced = 128`, `PlacedMaxSamples = 40`, combined `MaxVertices = 20,768 ≤ 65,535` UInt16 limit, `MaxIndices = 59,568`) with 4-byte generational `PlacedFlyHandle`.
  - API: `SpawnPlaced`, `SeedPlacedTrail` (mid-life seeding on scene entry or F7 toggle), `UpdatePlaced`, `ReleasePlaced` (0.25 s smooth light fade + trail dissolve), `ClearPlaced(group)` (leaves death bursts untouched), `NotePlacedContext`, `FlushForTest`, and separate `PlacedShowing` telemetry (`Started`, `FromBody`, and `Showing` stay strictly death-burst only).
  - Extracted `EmitRibbon` from `PyreSmoke.Trail` so bursts execute identical floating-point operations (`minPxHead=3, minPxTail=7`) while placed flies sample fixed-step world-space ring buffers with interpolated tail cutoff and gentle stateless drift (`clamp(headWidth * 0.30, 0.15, 1.4)`).
  - Deferred `Build()` to `Enqueue()` (`RenderPipelineManager.beginCameraRendering`) whenever placed flies are active for zero-frame lag regardless of `EffectReplacements.Ordered` registration order, while preserving the exact synchronous fast path when `_placedActiveCount == 0`.
- **`Runtime/Look/Fire/PyreflyCardTracker.cs` & `OpeningPyreflies.cs`**:
  - Extracts live instances from `EffectDrawView.Frame` in one zero-GC pass (filtering culled zero-index quads, zero-area/NaN vertices, dead-tail `14592` draws, and non-pyrefly textures; never touching `EffectDrawView*.cs`).
  - Steps once per frame across the 3 registered keys (`fp5`, `fp6`, `fp17`), keying capture ingestion on `Capture.Update`, smoothing positions and alpha with monotonic `GameStateView.Alpha`, freezing completely on `c.Dt == 0` (pause), clearing cleanly on `view.Cut` / discontinuities, adding bounded subtle age-driven world-space wander (`≤ 0.18 u/axis`), scaling light quads from measured head width (`1.25×` hero flare boost on `fp5`), and trimming trail histories per program (`fp5: 0.85 s`, `fp6: 0.50 s`, `fp17: 0.70 s`).
  - `OpeningPyreflies.Kill()` calls `Smoke?.ClearPlaced(OpeningGroup)` and never kills battle death bursts.

## 3. Matching Rule

1. **Primary (Pass 1)**: Group draws by `(ProgIdx, hi32 = (uint)(d.Key >> 32))` anchoring on `14496_` heads (paired with `14592_` trail RGB/seed points and `14272_`/`14304_` flare flags), matching exact `(ProgIdx, hi32)` with a `5.0 u × gap` warp guard (capped `15 u`). Achieves **100.00% accuracy** (`3,304/3,304` real transitions, 0 jumps).
2. **Fallback (Pass 2)**: Velocity-predicted globally-closest nearest-centre matching within the same `ProgIdx` using a `2.0 u × gap` gate (capped `12 u`, `3.0 u × gap` raw guard; handles unkeyed `Key == 0` synthetic quads and any hypothetical key change; also `100.00%` TP / 0 FP / 0 FN on real heads since max step is `0.664 u` vs `4.50 u` minimum inter-head spacing).
3. **Lifecycle**: 1-capture grace (`MissingUpdates == 1`, `0.5×` alpha decay), retirement via `ReleasePlaced` at `MissingUpdates >= 2`, immediate `ClearPlaced` on `view.Cut` or update gap `> 30`. Pooled `14592` quad matching and draw-slot matching were rejected (`0.4–7.7%` and `4–6%` error respectively).

## 4. Clips & Frame-by-Frame Verification

60 fps 1280×720 clips recorded on `x-left` from identical starts and aligned by `EventFrame` (`ef`) in `.scratch/intro-pyreflies/clips/`:
- `classic-loopdemo.mp4`, `remastered-loopdemo.mp4`, `side-by-side-loopdemo.mp4` (`ef=440..616` overlap, 300 frames each)
- `classic-newgame.mp4`, `remastered-newgame.mp4`, `side-by-side-newgame.mp4` (`ef=571..724` overlap, 300 frames each)
- Contact sheets & overlays: `contact-sheet-loopdemo.png`, `overlay-loopdemo.png`, `contact-sheet-newgame.png`, `overlay-newgame.png`

Quantitative frame-by-frame review (`review_clips`, 600 Remastered frames / 3,609 card-frames):
- **Counts**: exact match on **96.3%** of loopdemo frames (`|flies - cards|`: med `0`, p95 `0`, max `2`) and **98.0%** of New Game frames (med `0`, p95 `0`, max `1`); `0` unmatched live cards across all 3,609 card-frames.
- **Placement**: vs temporally interpolated game card, loopdemo world error med `0.116 u` / p95 `0.230 u` / max `0.266 u` (**screen med `0.80 px` / p95 `2.26 px` / max `2.82 px`**); New Game world error med `0.104 u` / p95 `0.200 u` / max `0.227 u` (**screen med `0.32 px` / p95 `0.81 px` / max `0.88 px`**); rendered pixel centroid error med `1.34 px` / p95 `2.70 px`.
- **Timing & fade**: alpha correlation `r = 1.00000`, `|fly_a - card_interp_a|` med `0.0002` / p95 `0.0007`; 15/15 loopdemo & 9/9 New Game cards match first/last frame exactly; zero classic card leaks.
- **Camera stability & 60 fps smoothness**: residual cosine with camera velocity `-0.0065` (loopdemo) and `-0.0024` (New Game) — strictly world-locked; rendered same-update vs new-update step ratio `1.15×` (`0.93 px` vs `1.07 px`), confirming smooth 60 fps motion without 30 Hz stepping.

## 5. Fiend-Death Pyreflies Unchanged Proof

- **Code**: `PyreFlight.cs` and `FfxuPyreSmoke.shader` have **0 lines changed**. When `_placedActiveCount == 0`, `PyreSmoke.Tick` runs the exact original synchronous burst fast path and `EmitRibbon` executes identical math; EditMode test `ClearPlacedPreservesActiveDeathBurstsAndDeathBurstOutputIsIdentical` proves bit-for-bit vertex/index equality.
- **Live battle check (`--selftest-fx-pyreflies --devsave=7`, 8 shots every 350 ms on `x-boss`)**: PASS before (`a91443dd`) and after (`7bf1f614` and final `e018746d`: `1 event, 1 taken, 1 shown, 5002 classic draws skipped, 1 from body points, 1206 vertices, 602 pass frames, 12 max lights, 129 paused frames with 0 clock drift, 0 owner misses, 0 early draws`). Note: `FxSelfTest` runs formation `3,0,0` (hardcoded; `8,0,4` is Yuna's summon tutorial which never ends under boosters).
- **Pixel comparison (`death-before-vs-after.png`, `death-before-vs-after-zoom.png`)**: strictly diagonal 8×8 MAD match across all 8 frames; non-UI PSNR `28.68–38.11 dB` (frames 03–05: `36.01–38.11 dB`, MAD `0.76–0.83/255`), visually identical flash, spiral cluster, iridescent ribbons, and depth occlusion.

## 6. Other Pyrefly Scenes Across the Game (Survey Only — Not Built Here)

Scanned all 491 `mapout.vpa` field-program tables, 578 `magic_NNNN` overlays, `et_battle.bin`, and 8,527 effect textures:

- **Critical false-positive warning**: 13 files share literal filename `14592_19_0_0_512_256` (PS2 GS VRAM address TBP 14592), but **only 3 are pyreflies** (`znkd06`, `zkrn00`, `zkrn01`); the other 10 (`magic_0069/0155/0164/0289/0299/0313/0434/0609/0610/0613`) are unrelated fire/smoke/explosion sheets. Never match by bare filename stem alone.
- **Exact greenish-gold pyrefly wisps** exist in two layouts of the same art: 32-frame 8×4 (`14592_19_0_0_512_256` in `znkd06/zkrn00/zkrn01`, `14336_` in `genk01`, `14340_` in `bvyt00`) and shared 16-frame 8×2 (`yonishi_data/dat_et/bat_eff/et_tex/.../16032_19_0_0_256_64`, used by 24 field maps and battle deaths).
- **Cheap 1:1 reuse via `EffectReplacements` `<map>-fp<n>` registration — 174 pure field-program emitters across 26 maps** (once the texture filter also accepts `16032_19_0_0_256_64`, `14336_19_0_0_512_256`, `14340_19_0_0_512_256` and pairs companion cores `14496/14272/14944/15456`):
  - **Map-local 8×4 (5 maps, 18 FPs)**: `znkd06-fp12/fp18/fp19` (script-triggered siblings missed alongside `fp5/fp6/fp17`), `zkrn00-fp11/14/15/16`, `zkrn01-fp12`, `bvyt00-fp16..21`, `genk01-fp7`.
  - **Shared `et_tex` 8×2 `16032` (21 maps, 156 FPs)**: `zkrn02` (22 FPs: `fp0..19,30,31`), `zkrn03` (10), `dome00` (28), `dome01` (12), `dome03-fp6` (1), `dome04` (9), `dome05` (10), `dome06-fp15/17` (2), `ikai01-fp48/50..54` (6 — Farplane Gates card wisps), `ikai06-fp8..15` (8), `ikai08-fp8..18` (11 — main playable Farplane), `nagi05-fp67..75` (9 — Cavern of the Stolen Fayth), `maca04-fp4..8/37/38` (7), `kino07-fp4..7/12` (5 — Operation Mi'ihen aftermath), `azit04-fp21..24` (4), `bvyt13-fp3` (1), `znkd05-fp0/1` (2), `znkd07-fp50/51` (2), `znkd10-fp50/51` (2), `sins06-fp23/24/26` (3 pure), `lmyt01-fp1/2` (2 — verify local flash sprites).
- **Not cheap (needs per-draw texture-filtered skipping in `EffectDrawView`, or different look)**:
  - Mixed field FPs containing 3D models/DTT/starbursts: `genk01-fp9/10`, `bvyt05-fp10/11`, `sins05-fp16/20/24/28`, `sins06-fp12/13/25`, `sins07-fp1/2` (13 FPs total).
  - Battle effects: `et_battle.bin` parts `0x2a`/`0x2c` (already `event-death`), unhooked `et_battle.bin` part `0x58` (needs `fxevents.rs`), 62 `magic-XXXX` overlays mixing 8×4 wisps with boss/Aeon death/Yu Yevon/Summon/Requiem/Power Wave geometry (needs per-draw texture-filtered skipping), and Sinspawn Echuilles (`chr/mon/m114` `16128_0_0_8_256_64`).
  - Structurally/visually distinct non-wisp effects: Macalania Woods 4×4 diamond-star motes (`mcfr00..14` + `mcfr00_a`, 304 FPs), Farplane backdrop ribbon models (`ikai01-fp5..41`), Inside Sin/Bevelle/Dome scrolling aurora curtains (`sins04/05/09`, `dome02`, `bvyt09`), Guadosalam glow orbs (`guad00..04`). Kilika's Sending (`ptkl*`/`klyt*`) is an FMV with 0 wisp FPs; `mtgz*` and `nagi00` have 0 wisp FPs.

## 7. Cost (`x-left` `--exclusive`, RX 5700 XT, Vulkan, 1280×720, Unpaused/Uncapped)

Command: `tools/xleft.sh run --exclusive --timeout 240 -- --intro-pyrefly-bench=<file> --intro-clip-start-ef=440 --intro-bench-seconds=6 --skip-opening --mute -screen-width 1280 -screen-height 720 -screen-fullscreen 0`

- **Before (`a91443dd`, B59 cluster bursts)**: `GPU during the run: others 0.7% on average, 1.0% at most (12:03:00 gnome-shell:1.0), over 40 samples; GPU busy 16% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 15% on average, 27% at most`
- **After (`7bf1f614`, B79 1:1 placed flies)**: `GPU during the run: others 0.7% on average, 0.9% at most (12:53:56 gnome-shell:0.9), over 40 samples; GPU busy 16% on average; shader clock 800-800 MHz, memory clock 500-875 MHz; box CPU busy 15% on average, 27% at most`

| Run & Phase (`ef` range) | Frames | Main-thread work mean / p95 (ms) | Render thread mean / p95 (ms) | GPU mean / p95 (ms) | Wall frame time mean / p95 (ms, ref only) |
|---|---:|---:|---:|---:|---:|
| Before `pyreflies_classic` (`485..665`) | 1,833 | `3.001 / 6.501` | `0.772 / 1.054` | `1.488 / 1.543` | `3.274 / 6.568` |
| **Before `pyreflies_remastered` (`711..891`, B59 bursts)** | 878 | **`6.550 / 11.237`** | **`0.826 / 1.097`** | **`2.024 / 2.189`** | `6.837 / 11.257` |
| Before `pyreflies_classic_again` (`936..1116`) | 1,238 | `4.609 / 10.001` | `0.774 / 1.064` | `1.757 / 1.835` | `4.852 / 10.005` |
| After `pyreflies_classic` (`485..665`) | 1,758 | `3.151 / 6.552` | `0.799 / 1.065` | `1.501 / 1.554` | `3.413 / 6.586` |
| **After `pyreflies_remastered` (`711..891`, 5 flies / 5 cards)** | 1,267 | **`4.440 / 9.377`** | **`0.882 / 1.160`** | **`1.940 / 2.047`** | `4.741 / 9.381` |
| After `pyreflies_classic_again` (`936..1116`) | 1,203 | `4.750 / 10.133` | `0.806 / 1.089` | `1.769 / 1.844` | `4.989 / 10.137` |

- **After vs Before (`ef=711..891` Remastered phase, same 800 MHz clock)**: main-thread work **`-2.111 ms` mean / `-1.860 ms` p95** (`-32%`), render thread `+0.056 ms` / `+0.063 ms`, GPU **`-0.084 ms` mean / `-0.142 ms` p95**.
- **After Remastered vs same-scene `classic_again`**: main-thread work `-0.310 ms`, render `+0.076 ms`, GPU `+0.171 ms` (vs Before's `+1.941 / +0.052 / +0.267 ms`). ABA delta (`remastered - avg(classic)`): mainWork `+0.489 ms` (down from `+2.745 ms`), render `+0.079 ms`, GPU `+0.305 ms` (down from `+0.402 ms`).

## 8. Checks Run (Final Commit `e018746d`, Merged with `ffxu-dev` `daa1e752`)

- `tools/unity.sh check`: **PASS** (`FFXU compile ok`, 0 errors)
- `tools/unity.sh test`: **PASS** (`1329` total, `1322` passed, `0` failed, `7` skipped; `PyreSmokeTests` 24/24, `IntroFireTests` 17/17)
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`)
- `tools/unity.sh build linux64`: **PASS** (`Succeeded`, 0 errors)
- `tools/xleft.sh --host x-boss run --headless --timeout 240 -- --selftest-intro-fire=stills-final --mute`: **PASS** (`pyreflies samples=46 cards=7..8 flies=7..8 maxDiff=1 distMed=0.186u distP95=0.299u distMax=0.355u nan=0 passFrames=1243`, black/halfway/campfire stills pass)
- `tools/xleft.sh --host x-boss run --headless --timeout 240 -- --selftest-fx-pyreflies --devsave=7 --shot-dir=death-final --shots=8 --shot-every-ms=350 --mute`: **PASS** (`1 taken, 1 shown, 5002 classic draws skipped, 1 from body points, 0 clock drift, 0 owner misses, 0 early draws`)
- `tools/xleft.sh sweep 7 15 27`: **PASS** (`3/3 self-checks PASS; 3 exact map/update matches; 3/3 within 12/255; mean RGB diffs: 7=9.048, 15=6.901, 27=6.669; median 6.901 / worst 9.048`)
- `tools/xleft.sh clean` & `tools/xleft.sh --host x-boss clean`: emptied run folders on both boxes (`628M` on `x-left`, `351M` on `x-boss`).

## 9. How the Workflow Ran (`.scratch/intro-pyreflies/workflow.py`)

Executed via `run_workflow` in 4 staged invocations with the main agent acting as integrator (reviewing outputs, deciding design, committing per step, running builds/box syncs):

| Stage | Agent | Role & Output | Duration |
|---|---|---|---:|
| `explore_static` (parallel) | `explore_api` | Read `PyreSmoke`/`PyreFlight`/shader/`OpeningPyreflies`/`EffectDrawView`; designed zero-shader-change placed-fly API & deferred `Enqueue` rebuild | `500.8 s` |
| `explore_static` (parallel) | `explore_scenes` | Scanned all 491 maps, 578 `magic_NNNN`, `et_battle.bin`, 8,527 textures; mapped 174 cheap field emitters + `14592` false-positive guard | `2238.0 s` |
| `explore_capture` (parallel w/ `explore_scenes`) | `explore_cards` | Dumped `znkd06` cards, recorded Classic 60 fps clips, captured death & cost baselines, proved `hi32` + 2.0 u NN matching (`100.00%`) | `1408.2 s` |
| `build` | `builder` | Implemented placed-fly `PyreSmoke`, `PyreflyCardTracker`, 1:1 `OpeningPyreflies`, extended self-test & EditMode tests; `check` + `test` green | `1156.8 s` |
| `review` (3 parallel) | `review_death` | Audited diff + 8-frame before/after battle death pixel comparison (`verdict: pass`) | `343.0 s` |
| `review` (3 parallel) | `review_code` | Audited code, allocations, C# 9, edge cases, rules, tests (`verdict: pass`, 4 minor polish items) | `609.2 s` |
| `review` (3 parallel) | `review_clips` | Built side-by-side MP4s/overlays/contact sheets, frame-by-frame count/position/alpha/smoothness audit (`verdict: pass`, 1 minor polish item) | `951.6 s` |
| `fix` | `fixer` | Applied all 5 review polish items (0.50 s `fp6` history, half-degenerate quad fix, NaN depth guard, JSON float sanitization, 3 new tests); `check` + `test` green | `493.3 s` |

## 10. Known Limitations, Next-Lane Notes & `.scratch/` Inventory

- **Known / next-lane notes**:
  - `OpeningPyreflies.cs` currently registers `znkd06-fp5`, `-fp6`, `-fp17`; extending to `znkd06-fp12/18/19` and the other 171 pure field emitters across 25 maps (especially Farplane `ikai08`, Zanarkand Dome `dome00..06`, `zkrn00..03`, `nagi05`, `maca04`) is a direct follow-up once `16032_19_0_0_256_64` / `14336_` / `14340_` texture matching is enabled.
  - The 62 `magic-XXXX` battle overlays and 13 mixed field FPs need per-draw texture-filtered skipping in `EffectDrawView` (not touched here due to lane B76).
  - Neither 5 s clip crosses the `ef=674` hard camera cut (`rem-loopdemo` ends at `ef=647`); hard-cut clearing is proven by `IntroFireTests` and `explore_cards` capture analysis.
- **Kept in `.scratch/`** (`176M` in `.scratch/intro-pyreflies/` + `9M` in `.scratch/sweep/`):
  - `PROMPT.md`, `REPORT.md`, `workflow.py`, `workflow.log`, `workflow-*.json`: workflow script and full agent outputs/timings.
  - `clips/`: 6 60 fps MP4s (`classic-*`, `remastered-*`, `side-by-side-*`) and review contact sheets/overlays (`overlay-*.png`, `contact-sheet-*.png`, `death-before-vs-after*.png`, forensic crops).
  - `baseline/` & `after/`: cited card JSONL dumps, `bench-before.json` / `bench-after.json` + GPU-others logs, 8 before/after death PNGs, `stills-after/`, and final selftest logs (`selftest-intro-fire-final.log`, `death-final.log`).
  - `card-analysis.md`, `card-analysis-data.json`, `review-clips-stats.json`, `death-comparison-metrics.json`, and analysis scripts (`analyze_cards.py`, `review_clips_analysis.py`, `build_review_visuals.py`, `compare_death.py`).
  - `.scratch/sweep/`: sweep `7 15 27` reference comparison outputs.
  - Removed raw 1,200 JPG clip frames (`249M`), temporary VBF inspection sheets (`15M`), temporary editor logs, and all remote box `.scratch` run folders.
