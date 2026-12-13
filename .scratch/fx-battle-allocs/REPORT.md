ready 14a26c5d4

# B312 fx-battle-allocs Report

## Root causes & fixes

All managed allocations in the battle, field, and opening effects spans (`fx.blend-begin`, `fx.tick`) were traced via `--probe-alloc` on `x-left` and targeted window-only diagnostics, then fixed across `Runtime/Effects/` and the look modules called from `EffectDrawView.Build`:

1. **`Runtime/Effects/EffectBlend.cs:32-42,102,191-192`** — `654.85 B/f` (`593,952 B` in `fx.blend-begin`) + `321.66 B/f` (`291,744 B` in `fx.starts`) in `battle 34,0,0` (`kami00_a`):
   - **Cause:** `_kept*`, `_from*`, `Start*`, and CPU-only `Positions`/`Colours` (never read by the GPU path) started at `1024` vertices; tight-fitting `Grow` (`Math.Max(count, len*2)`) cascaded `1024 -> 2604 -> 5208 -> 10416` mid-battle, allocating `291,744 B` for unused CPU arrays, `302,208 B` for `_kept*`, and `291,744 B` for `Start*`.
   - **Fix (`cc8bb5047`):** Pre-sized active buffers to `EffectDrawView.InitialVertices` (`16384`), moved CPU `Positions`/`Colours` growth lazily into `EffectBlend.Blend()` only, and changed `EffectDrawView.Grow<T>()` to power-of-two `NextCapacity()`.
2. **`Runtime/Effects/EffectBlend.cs:51-52`, `EffectDrawView.AtOne.cs:72-73`, `EffectView.cs:12-14,37`, `EffectDrawView.cs:58,71,250`, `EffectDrawView.Rendering.cs:100-107,131,654`, `FieldPyreflies.cs:34`** — `5.04 B/f` (`13,888 B` in `opening-znkd06` `fx.blend-begin`), `1.47 B/f` (`9,584 B` in `kami00_a` 30s `fx.read-decode`), `160 B` (`fx.read-native`):
   - **Cause:** Zero-capacity dictionaries (`_at`, `_nth`, `_atAt`, `_atNth`, `_ids`, `_materials`, `_names`, `_programs`) and empty `_wireIndices`/`_topologies`/`_flags` resized mid-window; `Look.GetHashCode()` passed uncast `CompareFunction`/`bool`.
   - **Fix (`cc8bb5047`, `14a26c5d4`):** Pre-sized all dictionaries/sets/buffers (`InitialVertices=16384`, `InitialIndices=32768`, `_topologies=256`, `_at`/`_nth`/`_atAt`/`_atNth`=256, `_materials`/`_ids`/`_shownIds`=128, `_names`/`_textures`/`_programs`=64), cached `Shader.PropertyToID("_Tex")`, and cast enum/bool in `Look.GetHashCode()`.
3. **`Runtime/Look/FallingWater/FallingWaterShapes.cs:38-41,86-123,165-222,251-255,315-439` & `Runtime/Effects/Remaster/BodySampler.cs:178-208`** — `129.02 B/f` (`184,880 B` in `battle 8,0,4` `bsil05_a` `fx.build-all`):
   - **Cause:** (a) Unity Mono's `List<float>.Sort()` in `FallingWaterShapes.ScrollOf` (and `Array.Sort<float>` in `BodySampler`) allocated `144 B/call` (`288 B/sheet × 4 sheets × 30` updates); (b) loop turnover & camera-cut drops (`DropAfter=20`) churned empty loop frames into `_pool`, allocated `List<string> gone` and `_history`/`Vector2[]` UV arrays, and used `List.AddRange`; (c) cold fall entry grew `Shape` lists from capacity 0.
   - **Fix (`ffcee937b`, `aeaf4d804`, `14a26c5d4`):** Replaced both float sorts with zero-alloc in-place heapsort (`SortFloats`); reused `kept.Loop[at]` and `kept` in place; separated `_loopPool` from `_pool`; pooled `_gone`, `_historyPool`, `_rawUvPool`, and size-matched `_uvPool` (`TakeUv`), pre-warmed at construction; replaced `AddRange` with `CopyList<T>` using `NextCapacity`.

## Before / after `--probe-alloc` on `x-left` (`10 s`, headless)

| Scene (level) | Span | Before (`6a935ddb1`) | After (`14a26c5d4`) |
|---|---|---:|---:|
| Battle `34,0,0` (`kami00_a`) | `probe/fx.blend-begin` | `654.85 B/f` (`593,952 B`) | **`0.00 B/f` (`0 B`)** |
| Battle `34,0,0` (`kami00_a`) | `probe/fx.starts` | `321.66 B/f` (`291,744 B`) | **`0.00 B/f` (`0 B`)** |
| Battle `34,0,0` (`kami00_a`) | `probe/fx.tick` | `978.31 B/f` (`887,328 B`) | **`1.46 B/f` (`3,072 B`)**\* |
| Battle `8,0,4` auto (`bsil05_a`) | `probe/fx.blend-begin` | `0.00 B/f` (`0 B`) | **`0.00 B/f` (`0 B`)** |
| Battle `8,0,4` auto (`bsil05_a`) | `probe/fx.tick` / `build-all` | `129.02 B/f` (`184,880 B`) | **`12.05 B/f` (`35,904 B`)**\*\* |
| Field save 7 (`bsil00`) | `probe/fx.tick` & `blend-begin` | `0.00 B/f` (`0 B`) | **`0.00 B/f` (`0 B`)** |
| Opening (`znkd06`, warp `132,0`) | `probe/fx.tick` & `blend-begin` | `5.04 B/f` (`13,888 B`) | **`0.00 B/f` (`0 B`)** |

- \*Remaining `3,072 B` across `2,107` frames in `kami00_a` are one-time lazy first-sighting loads during the 10 s window: `640 B` (`fx.read-decode`, 2 new UTF-8 texture names interned into `_names`), `2,304 B` (`fx.build-material`, 2 `TextureFetcher.Load` `Task<TextureResult>` + `new Material`), and `128 B` (2 one-time `EffectOwners` ID strings cached in `_ids`). Steady state is `0 B/frame`.
- \*\*Remaining `35,904 B` across `2,980` frames in `bsil05_a` are one-time `Shape` list growth above the pre-warmed `256`-vert/`384`-tri floor when a larger fall sheet first enters camera view after tutorial dialogue (verified on 10 s vs 30 s runs at `802c93b94`: `74,960 B` in 10 s vs `77,744 B` in 30 s — `0 B/frame` steady state).

## Tests & mutations

- `tools/unity.sh check`: passed (`0` errors).
- `tools/unity.sh test EditMode "Effect|EffectDraw|AllocCounter|BenchProbe|PyreSmoke|Fire"`: **242 total, 238 passed, 0 failed, 4 skipped** (the 4 `ScreenOverlayBlendsInGamma` float-RT shader tests skip under `-nographics`).
- Added `Tests/EditMode/EffectAllocTests.cs` (8 `AllocCounter` tests; also ran with `FallingWaterShapesTests|FxCaptureCostTests|GameFramesTests`, 91/91 passed).
- Mutations (each fix reverted once against `EffectAllocTests`):
  - **M1** (`EffectBlend` vertex arrays `1024` + eager CPU `Positions`/`Colours` grow) → failed `EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures`, `EffectBlendCpuBlendLazilyAllocatesAndInterpolates`.
  - **M2** (`EffectBlend._at`/`_nth` capacity `0`) → failed `EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures`, `EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount`.
  - **M3** (`EffectDrawView.cs` base `Frame` buffers & tight `Grow`) → failed `FrameDecodeDoesNotAllocateWireIndicesOrFlagsForBattleDraw`, `GrowRoundsToPowerOfTwoWithHeadroom`.
  - **M4** (`FallingWaterShapes.ScrollOf` reverted to `dx.Sort(); dy.Sort();`) → failed `FallingWaterScrollOfDoesNotAllocate`, `FallingWaterShapesLoopTurnoverAndReentryDoNotAllocate`.
  - **M5** (`FallingWaterShapes` base loop/pool/history/drop churn, keeping `SortFloats`) → failed `FallingWaterShapesLoopTurnoverAndReentryDoNotAllocate`.

## Visual correctness & exclusive timing (`x-left`)

- **Field sweep (`tools/xleft.sh --host x-left sweep 7 15 27`):** **3/3 PASS**, 3 exact map/update matches (`7: mean=9.302`, `15: mean=6.893`, `27: mean=6.681`; median `6.893` / worst `9.302`, all within `12/255`).
- **Battle look & parity checks:**
  - `--selftest-effects-battle --devsave=7 --shot=battle-fx.png --shots=3 --fx-verify`: **PASS** (`/btlmap/cdsp/cdsp00_a/`: 24 textured effect draws, 0 mismatches).
  - `--bench=battle --devsave=105 --battle=34,0,0 --fx-verify --bench-seconds=10`: `ffx fx-verify: 360 captures, 354 blended starts, 0 mismatches (last: 52 draws, 3833 vertices)`.
- **Exclusive windowed timing (`--exclusive`, 10 s, `--bench=battle --devsave=105 --battle=34,0,0`):**
  - **Before (`6a935ddb1`, `2,297` frames, `229.7` fps, `gc 1.381 KB/f`):**
    `GPU during the run: others 0.5% on average, 1.2% at most (08:31:36 gnome-shell:1.2), over 9 samples; GPU busy 46% on average; shader clock 800-1075 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 29% at most`
    `main_work_minus_present_wait`: mean `3.831` / p95 `4.955` / p99 `5.558` ms; render `1.376/1.752/1.938` ms; gpu `2.958/3.239/3.261` ms; **`probe/fx.tick`**: mean `0.0712` / p95 `0.5263` / p99 `0.6976` ms (upd `0.5269/0.7492`); **`probe/fx.blend-begin`**: `0.0037/0.0280` ms.
  - **After (`14a26c5d4`, `2,360` frames, `235.9` fps, `gc 1.060 KB/f`):**
    `GPU during the run: others 0.6% on average, 1.2% at most (09:08:31 gnome-shell:1.2), over 10 samples; GPU busy 48% on average; shader clock 800-1270 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 32% at most`
    `main_work_minus_present_wait`: mean `3.735` / p95 `4.818` / p99 `5.313` ms; render `1.342/1.656/1.738` ms; gpu `2.905/3.233/3.255` ms; **`probe/fx.tick`**: mean `0.0663` / p95 `0.4983` / p99 `0.6607` ms (upd `0.5007/0.6989`); **`probe/fx.blend-begin`**: `0.0032/0.0257` ms.

## Lua note & cleanup

- **Why work stayed in C#:** This lane optimizes native-interop VFX capture decoding, GPU vertex-buffer blending, and falling-water mesh pooling inside `EffectDrawView` and `FallingWaterShapes`; none of this hot-path buffer management belongs in Lua.
- **Boxes cleaned:** `x-left` (`Removed /data/shared/ffxu-runs/fx-battle-allocs (494M)`) and `x-boss` (`Nothing on the box`).
- **Kept in `.scratch/fx-battle-allocs/`:** `PROMPT.md`, `STATE.md`, `REPORT.md`, and the cited `before/*.json` (8 files) and `after/*.json` (6 files) bench outputs.
