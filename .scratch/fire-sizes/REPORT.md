ready af63dbd5

## Rule & Implementation

Catalogued fires now size and place themselves from their own Classic draws once per room visit; per-rule `scaleMul` and `offsetYMul` are removed from all 78 rules in `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireCatalogue.cs`.

- **Measurement (`FireDetector.MeasureCataloguedFire`, zero alloc):** Keys draws by owner entry id (`<levelKey>-fp<entryIndex>`, plus mirrored/clustered sibling within `3.0 u`). Ranks draws in 7 tiers so multi-quad flame particles (`v > 4`, additive or alpha-blended warm such as Besaid temple candles) always win over single-quad lens-flare/ambient-halo billboards (`v == 4`, e.g. `klyt01`, `klyt03`, `bsyt03/04`); single-quad-only torches strip displaced camera flares and relative wide halos (`dHoriz > 2x minSingleHoriz`). Trims downwind sparks proportionally (`coreLimitXZ = max(2.5, 2.5 * medDist)`, `coreLimitY = max(6.0, 3.0 * medAbsY)`), rejects flat room-wide rings (`horiz > 30 && spanY < horiz / 3`, e.g. `bsyt05 prog 1`), and computes yaw-invariant diameter `2 * maxR`. Converts Classic bounds to `FireSource` via `Radius = 0.30 * horiz`, `Height = 0.65 * spanY`, `OffsetY = (minY + 0.18 * spanY) - entryPos.y` (derived from `FireReplacement`'s 5-quad radial spread `~2.5x R` and `1.12-1.20x H` height against Classic's soft billboard margins).
- **Once-per-visit settle (`FireRuntime`):** Samples up to `MeasuredSettleSamples = 18` captures (`~0.6 s` at 30 Hz) in a pre-allocated 64-slot pool, locks permanently on the median of the warmed-up second half (`samples[9..17]`), propagates normalized `ProgIndex` sizes to initially camera-culled room siblings until they emit draws, preserves locked sizes across F7 toggles, clears on room change, and allocates 0 bytes in steady state.
- **Native `Fp_End` & archive test:** `native/ffx-unity-core/src/fxowner.rs` now reads `g_FpRun + 0x1d` (`PART_STATUS`), setting `FlagEnded` (bit 4) and clearing `FlagActive` when a script ends a fire. `native/ffx-unity-core/tests/fire_catalogue.rs` parses all 78 rules from `FireCatalogue.cs`, walks all 491 `mapout.vpa` tables (`314` with FP, `2,934` programs, `5,910` entries), verifies `78/78` `ExpectedCount` exact, and lists uncatalogued fire-like programs (`69/70` primary rules match the signature; only unused `azit02` lacks HD `fp/tex/`; uncatalogued warm-texture hits are deliberately excluded magic-tint flames in `klyt05`/`maca03/05`/`mcyt00`/`stbv01`/`bvyt10`/`lchb07`, `klyt03 p3` sunken pit, `klyt01 p4-6` shimmer, and minor candidates in `sins06`/`bika04`/`klyt09`/`klyt10`).

## Live Census (Old Hand vs Measured)

Reached **40/41** catalogued maps live on `c023bb52` (`38` active field rooms + `bjyt04` unlit campfire at `devsave 2` + `azit03_a` battle stage; only unused `azit02` has no event). Across all **249** active field fires (`v3-b1` + `v3-b2`): **0 unreachable, 0 doubled, 0 missing, +0 extra setups**; `216/249` differ from old hand guesses by `>25%` (full per-room table in `.scratch/fire-sizes/size-census-final.md`, per-fire data in `.scratch/fire-sizes/fire-sizes-final.tsv`). **Kilika's road (`klyt01`)**: `10/10` measured within `+14% R / +12% H` (`0/10` flagged) with zero hand tuning.

Top 5 biggest changes (`old -> new`):
1. `azit00` (map 276): `+196% R / +229% H` (`R 3.3-13.2, H 10.6-42.2 -> R 9.2-18.0, H 32.0-64.0`)
2. `azit04` (map 219): `+174% R / +121% H` (`R 5.4-8.4, H 17.3-32.4 -> R 7.8-18.0, H 25.4-55.8`)
3. `azit07` (map 275): `+107% R / +105% H` (`R 3.0-16.0, H 10.0-56.0 -> R 6.2-18.0, H 20.5-64.0`)
4. `klyt03` (map 78): `+91% R / -37% H` (`R 3.5-12.6, H 12.7-45.4 -> R 4.1-16.6, H 9.7-43.2`)
5. `bika04` (map 130): `+82% R / +63% H` (`R 3.0-16.0, H 10.0-56.0 -> R 3.3-18.0, H 9.4-64.0`)
*(Followed closely by `azit03` `+77% / +71%`, `lchb07` `-64% / -71%`, `bsyt05` `-70%`, `bsyt04` `-70%`.)*

## Pictures (`x-left` Windowed, Matched Camera Pairs)

Inspected in `.scratch/fire-sizes/shots-final/` (same camera spot, Remastered vs Classic):
- `shot-map65-klyt01-{classic,remastered}.png` (Kilika's road: sits dead-center on brazier rim at Classic height/width)
- `shot-map276-azit00-{classic,remastered}.png`, `shot-map219-azit04-{classic,remastered}.png`, `shot-map275-azit07-{classic,remastered}.png`, `shot-map130-bika04-{classic,remastered}.png`, `shot-map280-azit03-{classic,remastered}.png` (biggest growth changes)
- `shot-map147-bsyt04-{classic,remastered}.png` (5 hanging candles shrunk cleanly inside brass lantern cups) and `azit03a-btl/{classic,remastered}.png` (live battle stage behind Auron)

## Sweep & Exclusive Cost (`x-left --exclusive`)

- **Sweep (`tools/xleft.sh sweep 7 15 27` on `c023bb52`):** **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 (`7: 9.244`, `15: 6.896`, `27: 6.669`).
- **Uncapped 10 s Third-person (`bypass=on`) cost on `x-left --exclusive`:**
  - **`azit03` (24 fires + 24 lights ON, `n=2498`):** `mainWork` mean `2.653 ms` (p95 `5.571`, p99 `6.148`), `render` mean `1.066 ms` (p95 `1.477`, p99 `1.590`), `gpu` mean `2.782 ms` (p95 `4.098`, p99 `4.126`). `GPU during the run: others 0.5% on average, 1.1% at most (03:19:19 gnome-shell:1.1), over 16 samples; GPU busy 53% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 32% at most`
  - **`azit03` (`--fire=off`, `n=2845`):** `mainWork` mean `2.384 ms` (p95 `3.185`, p99 `6.273`), `render` mean `0.990 ms` (p95 `1.397`, p99 `1.646`), `gpu` mean `2.387 ms` (p95 `2.837`, p99 `2.885`). `GPU during the run: others 0.6% on average, 1.0% at most (03:23:23 gnome-shell:1.0), over 16 samples; GPU busy 47% on average; shader clock 800-1545 MHz, memory clock 100-875 MHz; box CPU busy 32% on average, 46% at most`
  - **Isolated cost of `azit03`'s 24 fires + lights:** `+0.269 ms` mainWork, `+0.076 ms` render, `+0.395 ms` GPU mean (`+1.261 ms` GPU p95) — ~16.5 µs GPU per fire+light.
  - **`klyt01` (Kilika's road, 10 fires, `n=2321`):** `mainWork` mean `3.237 ms` (p95 `5.255`, p99 `5.586`), `render` mean `1.048 ms` (p95 `1.379`, p99 `1.495`), `gpu` mean `2.999 ms` (p95 `4.505`, p99 `4.550`). `GPU during the run: others 0.5% on average, 1.1% at most (03:25:49 gnome-shell:1.1), over 16 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 28% at most`
  - **`klyt05` (Kilika Temple, 10 fires, `n=2309`):** `mainWork` mean `2.940 ms` (p95 `4.894`, p99 `5.264`), `render` mean `1.026 ms` (p95 `1.436`, p99 `1.562`), `gpu` mean `2.962 ms` (p95 `3.837`, p99 `3.850`). `GPU during the run: others 0.5% on average, 1.1% at most (03:28:13 gnome-shell:1.1), over 16 samples; GPU busy 46% on average; shader clock 800-1790 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 31% at most`

## Review Follow-ups

1. **17 unreached rooms & `azit03_a` battle stage:** 16/17 reached live (all 14 story/warp rooms via `devsave 17`, `bjyt04` at `devsave 2`, and `azit03_a` via `--devsave=66 --battle=49,0,0`). Confirmed live that `g_FpData` holds `azit03_a`'s 9 `WreckageFire` entries during battle (`60/60` frames, `0` drift). Widened stacked-cluster merge `2.5 -> 3.0 u` to fix `guad06`'s 6th sconce (`2.51 u` apart, now `6/6, dbl=0, miss=0`).
2. **`Fp_End` (`run + 0x1d`):** Fixed in `fxowner.rs` and `FireCatalogue.cs`; tested in Rust and C#.
3. **`rd + 0xb6` after camera switch:** Verified in `upstream/ffx-rust` that `rd + 0xb6` only feeds Phyre's `SOFT_PARTICLE` uniform (`h4_m6.rs:340`, `h4_m7.rs:231,237`), never read by `ffx-host/src/vfx.rs`. Live Game -> Third -> First -> Game -> Free switches on `bsil05` waterfall and `bsvr00` save sphere showed zero stuck/dropped effects.
4. **Shadow-only floor blockers (`guad07`, `klyt05`, `klyt11`):** Inspected via `ffx-import`; world bounds are `428.6 u`, `329.8 u`, and `211.6 u` (all `>> ShadowSettings.PropSize = 45 u`, where `ApplyMapCasters` already disables shadow casting), none have a shadow pass, and all sit at/below floor Y (`<= 0.8` local). Remastered loses zero shade there.
5. **`azit03` 24-fire cost:** Measured above (`+0.40 ms` GPU mean).

## Tests, Lua Note & `.scratch/fire-sizes/` Inventory

- **Tests:** `tools/native.sh clippy` 0 warnings; `FFX_GAME_DIR=/data/shared/ffx-game tools/native.sh test` **320 passed, 0 failed, 3 ignored** (including `fire_catalogue` 2/2 and `fp_end_marks_entry_inactive`); post-merge `tools/unity.sh check` clean and `tools/unity.sh test EditMode IntroFireTests` **30/30 passed, 0 failed**.
- **Why C#/native instead of Lua:** Reading native `g_FpData`/`g_FpRun` structs, scanning `EffectDrawView` capture vertex buffers at zero GC allocation, and driving the URP volumetric fire pass all sit below the Lua modding surface.
- **`.scratch/fire-sizes/` kept files:** `REPORT.md`, `PROMPT.md`, `size-census-final.md`, `fire-sizes-final.tsv`, `v3-b1/`, `v3-b2/`, `shots-final/`, `azit03a-btl/`, `rd0xb6-bsil05/`, `rd0xb6-bsvr00/`, `cost-{azit03-on,azit03-off,klyt01,klyt05}{,-run.log}`, `sweep-final-7-15-27.log`, `native-{clippy,test}-final.log`, `fire-catalogue-audit.log`, `{unity-check,editmode}-postmerge.log`. Both `x-left` and `x-boss` lane run folders cleaned (`--all`).
