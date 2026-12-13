ready d607d4852

## Paths & Fix
All Runtime `EffectDrawView.Frame` consumers: `EffectDrawView.Build`, always-1x `EffectDrawView.AtOne` (`AtOneTake`/`AppendBlend`/`AtOneDraw`), `FallingWaterShapes`, `Ui2dOverlay`, `FireScreenProbe`, `PyreflyCardTracker` (`DistortionView`/`ScreenFadeView`/`ClothView` do not consume `Draws`).

- **Shared hold/withhold:** `GrowthHold.Apply(Frame)` stamps `Draw.HeldVertices`/`VisibleVertices` once in `TickCapture`, keeping `Draw.Vertices` whole for blend pairing (`MostApart=4`, same key/n-th/texture). All paths read `VisibleVertices`; `EffectBlend.Begin` and `AtOneTakeAt` share `GrowthHold.Withhold`/`WithholdHeld` (`NeverBlend`) so held slots never blend. Kept in C# (not Lua): zero-GC per-vertex hot loop (5k–8k vertices/update).
- **UV rule:** Headless census over 21 scenes (6,200 captures; `.scratch/effect-hold/uv_census.json` + deep pass): 20,171,697 textured vertices all `< 4` (max `2.991`; 0 `>= 64`). Untextured draws had 921,197/3,309,238 (27.8%) `>= 64`—real effects with unwritten UVs (leftover floats/`0xCDCDCDCD`), including `D0FD58`-class lightning (`0xD0xxxx0000000c`, up to `3921`), Thunder Plains rain (`0x...0003`), save-sphere halos (`0x...0009`, 15/21 scenes). **Decision:** keep `UvLimit = 64`, apply `UvSet` only when `Look.Textured`.

## Tests & Checks
- `tools/unity.sh check`: pass (0 errors).
- `tools/unity.sh test EditMode "FxCaptureCost|GameFrames|AlwaysAtOne|EffectMeshUpload|EffectReplacement|EffectsWire|FallingWater|Underwater|FireScreen"`: **233 passed, 0 failed, 4 skipped** (GPU-only `ScreenOverlayBlendsInGamma`).
- **4 new tests** (`FxCaptureCostTests.cs`), each mutation-verified to fail without its rule: `AlwaysAtOneGrowingDrawHoldsNewVerticesOneUpdate`, `AlwaysAtOneHeldSlotsAreNotBlendedFromOnNextState`, `UntexturedDrawsKeepLargeUnusedUvsWhileTexturedDrawsDropStaleUvs`, `SharedGrowthHoldAppliesToFallingWaterAndUi2dPaths`.

## Live, Cost & Sweep (dev saves only, `d607d4852`)
- **Live (x-boss, visually checked—no bars, no missing parts):**
  - Garuda `--devsave=7 --battle=8,0,4 --falling-water=classic --selftest-room-anim=garuda --room-anim-speeds=1,2`: PASS (x1 30.0/30.0, x2 29.6/59.9 ticks/s, 0 refused uploads); `--battle=8,0,0` (falls visible, x1 30.0, x2 29.8 ticks/s). Pics: `.scratch/effect-hold/live/{garuda,falls}/`.
  - `kami00` `--devsave=51 --selftest-game-frames=kami00 --frames-speeds=1,2`: PASS (x1 121/121, x2 241/241, 0% still); `--fx-verify` x2: PASS (240 captures, 0 mismatches). Pics: `.scratch/effect-hold/live/kami00/`.
- **Cost (`kami00` `--bench=field --devsave=51`, x-left `--exclusive`, 299 updates, `269eeaeaa` → `d607d4852`):**
  - `fx.build-all` mean/p95: **0.557/0.801 → 0.541/0.722 ms** (`fx.build-primitives` 0.122/0.174 → 0.103/0.143 ms; `fx.tick` 1.165/1.620 → 1.196/1.566 ms).
  - Work mean/p95/p99: `main_work_minus_present_wait` 3.382/5.218/6.639 → 3.507/5.278/6.174 ms; `render_thread` 0.853/1.214/1.612 → 0.832/1.162/1.564 ms; `gpu_frame` 2.492/3.647/3.767 → 2.444/3.505/3.740 ms; `frame_gap` mean/p99 3.665/6.581 → 3.786/6.403 ms.
  - Before: `GPU during the run: others 0.7% on average, 1.3% at most (15:04:14 gnome-shell:1.3), over 8 samples; GPU busy 49% on average; shader clock 800-1860 MHz, memory clock 100-875 MHz; box CPU busy 33% on average, 68% at most`.
  - After: `GPU during the run: others 8.2% on average, 17.5% at most (15:24:37 chrome-headless:16.7,gnome-shell:0.8), over 9 samples; GPU busy 49% on average; shader clock 800-2020 MHz, memory clock 500-875 MHz; box CPU busy 58% on average, 63% at most`.
- **Sweep (`tools/xleft.sh sweep 7 15 27`):** **3/3 PASS**, 3 exact map/update matches, RGB means 9.399/6.897/6.681 (median 6.897, worst 9.399 ≤ 12/255).

Known gaps: none. Evidence: `.scratch/effect-hold/{uv_census.json,bench-before-kami00.json,bench-after-kami00.json,live/}`. Both `x-left` and `x-boss` cleaned.
