ready 8fc1b657

# B110 `kilika-road` Report

Branch: `lane/kilika-road` (merged latest `ffxu-dev` at `92601fa9`, including B100 `37ac64f7` and `docs/lanes/RULES.md` `f9ce862d`).
Last code commit: `8fc1b657`.

## Summary of General Fixes

Every fix in this lane was implemented as a general game-wide mechanism in C#/native code (not per-room hardcoding, and not Lua — all four problems live in native `ppp` VFX hooks, `g_FpData` memory layout, URP/mesh rendering, and Remastered look pipelines that sit below the Lua surface).

1. **Whole-game source-based 1-for-1 fire replacement (`4f3de354`, `8fc1b657`, plus earlier fire hardening `0b93c013`, `0571cee9` — Addendum 3 & Addendum 4):**
   - **Root cause:** Screen-space colour/bounding-box clustering (`FireDetector`) caused three general failures across FFX: (a) companion glow halos sitting under braziers (e.g. `klyt05` `fp12..fp19` at `y = 7.0` beneath `fp0..fp7` at `y = 10.0`) were detected as separate fires, doubling the ring fires and mispositioning them; (b) rising smoke/spark particles blew up AABBs to 58–100 u (oversized flames) or missed smaller/angled flames (`lchb06/07`, `bsyt03`, `klyt03`); (c) game-camera culling/pans dropped slots after 3 missed captures and re-registered fires repeatedly (`>1` set-up per fire per visit).
   - **Fix:**
     - **Native telemetry (`native/ffx-unity-core/src/fxowner.rs`, `abi/fx.rs`, `ffx_unity_fx.h`, `FfxGame.Fx.cs`):** Added `ffxu_fx_fp_entries(g, update, out)` reading live `g_FpData` / `g_FpRun` / `g_FpDisp` atomically at each snapshot boundary (`entry_index`, `prog_index`, `entry_id`, `state_flags` matching `pppFpLoop`'s exact `FP_DISP`/hidden/`NOT_STARTED`/`counter <= 0` rules, world position from `run + 0x40` or `disp + 0x3c` matrix when `placed_by_matrix`, and `scale`).
     - **Whole-game fire catalogue (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/FireCatalogue.cs`):** Walked all 491 `mapout.vpa` field-program tables offline (314 maps with FP, 5,910 entries, 2,934 programs) plus all 196 `textureanimation.ags.phyre` files (0 map-mesh fire animations; all 3D fires in FFX are `ppp` field programs). Catalogued all **41** orange-fire maps (40 field maps + `azit03_a` battle stage) grouped into 6 archetypes (`TempleBrazier`, `Torch`, `Candle`, `Campfire`, `WreckageFire`, `HeroCampfire`), each with one shared `FireRecipe`. Non-orange magic flames (Kilika green wall sconces `klyt05` `p1/p2`, Macalania blue ice flames, Bevelle cyan flames) and static 1-frame lamps (`slik04`, `swin04`, `znkd07`) stay untouched in Classic.
     - **Exact 1-for-1 replacement (`FireRuntime.cs`, `FireReplacement.cs`):** Each active catalogued `FpEntry` maps 1-for-1 to one Remastered fire anchored directly to `Gd.Space.Point(entry.Pos)` + recipe `BaseOffsetY` × `scale` (stationary fires have 0.0000 drift across ×1/×2/×4; matrix-attached fires follow frame-for-frame; hidden/ended fires extinguish immediately; mirrored dual-half emitters of the same `progIndex` within `2.5 u` such as `guad03 fp3/fp4` fold into 1 fire; co-located `HideOnly` flame helper layers hide their classic cards without spawning a second flame; `znkd06-fp0` stays on the dedicated `HeroCampfire` path). Each fire's classic card is hidden once per room visit (`1.00` set-up per fire per visit everywhere).
     - **Map 96 vs save 91 clarification:** Map 96 is `/map/klyt/klyt05/` (Kilika Temple Great Hall, `devsave 18`: 8 ring braziers `fp0..fp7` + 2 pedestal braziers `fp22..fp23` = 10 fires; 4 green sconces `fp8..fp11` steady Classic; 10 bowl glow halos `fp12..fp21` never doubled). Save 91 is map 78 `/map/klyt/klyt03/` (Kilika Temple Courtyard: 16 braziers/niches `fp0..fp15`).

2. **Sea plants on dry ground (`97d0b878` — original brief):**
   - **Root cause:** `klyt01`'s tall vertical waterfall (`spanY = 175 u`) had a water shader, setting `WaterLevel = 169.85` for the entire hillside and spawning 24,345 underwater items on dry stairs/grass.
   - **Fix (`FloraUnderwater.cs`, `FloraUnderwater.shader`, `FoliageRuntime.cs`):** Require flat overhead water surface triangles (`|n.y| >= 0.5`, `spanY <= 25 f`) with positive local overhead depth directly above each seabed point.
   - **Census:** Across 280 3D maps in the archive, 103 contain water/wave materials. Across **77 unique live rooms** tested on `x-left` (76 in the census runs + `bsil03`):
     - `klyt01`: `water = none`, `24,345 -> 0` underwater items (dry hillside 100% clean).
     - **21 real water/underwater rooms preserved** with underwater flora intact: `stbv01` (29,279), `kino02` (29,151), `bsil01` (26,783), `cdsp00` (25,376), `kino07` (25,278), `bsil03` (24,491), `mtgz06` (24,309), `bsil00` (24,289), `bjyt02` (23,656), `znkd06` (23,464), `cdsp07` (23,299), `mcyt00` (23,184), `maca04` (22,216), `zkrn00` (15,636), `zkrn01` (15,405), `ptkl01` (2,605), `bvyt09` (2,174), `lchb03` (2,088), `ptkl10` (1,205), `bika00` (1,105), `lchb02` (815).
     - **6 rooms with level water surface and no submerged seabed** (`bsvr00`, `dome07`, `klyt00`, `lchb04`, `mcyt02`, `sins02`): cleanly `0` underwater items.
     - **49 dry rooms** (`bsil02`, `klyt03`, `klyt05`, etc.): `water = none`, `0` underwater items.

3. **Big solid white cone in Kilika Temple Courtyard (`73d73ecd` — Addendum 1):**
   - **Root cause:** Uncolored map meshes whose materials all use `alpha_to_coverage` draw 0 pixels in D3D11 (vertex color defaults to `(0,0,0,0)` -> `alpha = 0` discarded by A2C) but drew solid white in Unity (`Color.white` default).
   - **Fix (`GltfExtras.cs`, `ClassicMaterials.cs`, `ClassicLibrary.cs`):** Suppress map meshes lacking `VertexAttribute.Color` whose materials all enable `alpha_to_coverage` (both Classic and Remastered).
   - **Census:** **296 maps checked** -> **8 affected maps cured** (`klyt03`, `klyt05`, `klyt11`, `mcyt00`, `mcyt00_a`, `sins06`, `slik02`, `guad07`: stray white meshes `-> 0`), **288 unaffected maps unchanged**.

4. **Fires/VFX vanishing outside the game camera in Third/First/Free camera (`363279f4`, `4310724c`, `e3100abb` — Addendum 2):**
   - **Root cause:** Four game-camera culling/fading paths suppressed VFX outside or near the game's fixed camera: `pppCheckViewCylinder` (`0x0072_8f10`), `updateVFXRenderDataShapeField` (`0x0071_a4e0` near-camera fade `obj + 2 & 0x400` and Z-matrix clip `obj + 0x1c`), `JobSchedule_pppPart_fillBuffer_drawShp_00727110` (`0x0072_7110` worker thread `part + 0x44 & 0x400` and `part + 1` zflag), and `updateVFXRenderDataShp_OShapeVu1` (`0x0071_c0b0` Z-matrix clip).
   - **Fix (`native/ffx-unity-core/src/vfx_cull.rs`, `FfxGame.Fx.cs`, `CameraMath.cs`, `CameraModes.cs`):** Bypass all four checks only while an FFXU camera (`Third`, `First`, `Free`) is active; keep `Game` camera 100% untouched (`bypassedDelta = 0` verified on every room).
   - **Census:** Across **76 unique live rooms** in the census, **23 rooms** actively triggered the bypass during Third-person 360° pan (**47,446 bypasses total**; `0` in Game camera).

5. **Statue base plants in Kilika Temple Great Hall (`klyt05`, save 92 — Addendum 2 & Lead note):**
   - Fixed by B100 (`37ac64f7`), which is merged into this branch (`58b0d007`). No statue-plant rule was added in this lane; live screenshot `klyt05-source-after-remastered.png` confirms 0 statue-base plants alongside the 10 Remastered braziers.

---

## Whole-Game Fire Census (Addendum 3 & Addendum 4)

Self-test: `FireCensusSelfTest.cs` (`--selftest-fire-census=...`, `--fire-census-legacy` for matched BEFORE). Each reachable room stood still in Game camera (`2.0 s`), panned 360° in Third person (`1.5 s`, when `PlayerControl` allowed), returned to Game camera (`0.6 s`), and briefly re-entered Third person (`0.5 s`), then checked Classic draw centroids against Remastered bases.

### Aggregate Totals at `8fc1b657`

| Metric | BEFORE (`--fire-census-legacy`, 19 fire rooms) | AFTER (`source-1to1`, 24 fire rooms + 52 non-fire rooms = 76 rooms) |
|---|---:|---:|
| Rooms checked live | 19 fire rooms | **76** (24 fire + 52 non-fire) |
| Expected active game fires | 170 | **187** (across 24 fire rooms) |
| **Doubled fires** | **1** (+ 12 wrong helper swaps on `klyt05`/`klyt09`) | **0** |
| **Missing fires** | **100** / 170 (59% missed) | **0** / 187 |
| **Rooms with `>1` set-up per fire** | **3** (`klyt01`, `bika04`, `azit03`) | **0** / 76 |
| **Extra fire set-ups (churn)** | **+41** (`136` setups for `95` unique) | **+0** (`198` setups for `198` unique, `1.00` per fire/visit) |
| False-positive fires in 52 non-fire rooms | — | **0** |

### Per-Room Fire Census Table (24 Reached Fire Rooms)

*Note on `pos` (`off`): `MeasureClassicDrawCenters` averages all vertices of the Classic effect's draws, including downwind-drifting smoke/ember puffs (`klyt01`, `bika04`, `kino02`, `bsyt05`, `azit03`), which shifts the raw draw AABB centroid away from the flame base even when the flame itself sits dead-center on the brazier/torch (verified visually in `klyt01-source-after-remastered.png`, `bika04-fires-remastered.png`, `azit03-fires-remastered.png`). On non-drifting braziers/torches/candles, every single fire is within `0.00r–0.71r` (`off = 0`). `setups` counts hidden cards registered (including `HideOnly` companion layers on `klyt09`, `klyt10`, `bsyt00`, `bsyt05`, and mirrored halves on `guad03`); `+0` extra setups in every room.*

| Level | Map | Expected Fires (by Type) | BEFORE (Legacy) | AFTER (Source 1-for-1 at `8fc1b657`) |
|---|---:|---|---|---|
| `/map/azit/azit03/` | 280 | 24 (`WreckageFire:24`) | drawn 11/9, dbl 0, miss 20, setups 40/13 (**+27**), 39.9/f/min | drawn 24/24, **dbl 0, miss 0**, pos 16 (off 1 smoke, max 1.34r), setups 24/24 (**+0**) |
| `/map/azit/azit07/` | 275 | 3 (`WreckageFire:3`) | *(warp timeout in legacy run)* | drawn 3/0, **dbl 0, miss 0**, pos 3 (off 0, max 0.66r), setups 3/3 (**+0**) |
| `/map/bika/bika04/` | 130 | 7 (`WreckageFire:7`) | drawn 3/2, dbl 0, miss 5, setups 11/3 (**+8**), 47.6/f/min | drawn 7/7, **dbl 0, miss 0**, pos 5 (off 4 smoke, max 7.51r), setups 7/7 (**+0**) |
| `/map/bsvr/bsvr00/` | 17 | 8 (`Torch:8`) | *(warp timeout in legacy run)* | drawn 8/8, **dbl 0, miss 0**, pos 8 (off 0, max 0.06r), setups 8/8 (**+0**) |
| `/map/bsvr/bsvr06/` | 144 | 1 (`Candle:1`) | drawn 0/0, dbl 0, miss 1, setups 0/0 | drawn 1/1, **dbl 0, miss 0**, pos 1 (off 0, max 0.03r), setups 1/1 (**+0**) |
| `/map/bsyt/bsyt00/` | 42 | 2 (`TempleBrazier:2`) | *(warp timeout in legacy run)* | drawn 2/2, **dbl 0, miss 0**, pos 2 (off 0, max 0.11r), setups 4/4 (**+0**) |
| `/map/bsyt/bsyt03/` | 146 | 5 (`Candle:5`) | drawn 0/0, dbl 0, miss 5, setups 0/0 | drawn 5/5, **dbl 0, miss 0**, pos 5 (off 0, max 0.00r), setups 5/5 (**+0**) |
| `/map/bsyt/bsyt05/` | 103 | 3 (`TempleBrazier:3`) | *(warp timeout in legacy run)* | drawn 3/3, **dbl 0, miss 0**, pos 3 (off 1 smoke, max 8.87r), setups 5/5 (**+0**) |
| `/map/guad/guad03/` | 173 | 1 (`TempleBrazier:1`) | *(warp timeout in legacy run)* | drawn 1/1, **dbl 0, miss 0**, pos 1 (off 0, max 0.71r), setups 2/2 (**+0**) |
| `/map/kino/kino02/` | 119 | 3 (`Torch:3`) | drawn 3/3, dbl 0, miss 0, setups 3/3 (+0) | drawn 3/3, **dbl 0, miss 0**, pos 3 (off 3 smoke, max 10.73r), setups 3/3 (**+0**) |
| `/map/klyt/klyt01/` | 65 | 10 (`TempleBrazier:10`) | drawn 9/9, dbl 0, miss 3, setups 15/9 (**+6**), 21.4/f/min | drawn 10/10, **dbl 0, miss 0**, pos 10 (off 6 smoke, max 13.22r), setups 10/10 (**+0**) |
| `/map/klyt/klyt03/` | 78 | 16 (`TempleBrazier:16`) | drawn 4/4, dbl 0, miss 12, setups 4/4 (+0) | drawn 16/16, **dbl 0, miss 0**, pos 6 (off 0, max 0.21r), setups 16/16 (**+0**) |
| `/map/klyt/klyt05/` | 96 | 10 (`TempleBrazier:10`) | drawn 10/10, **miss 6** (6 glow helpers swapped instead of braziers) | drawn 10/10, **dbl 0, miss 0**, pos 4 (off 0, max 0.24r), setups 10/10 (**+0**) |
| `/map/klyt/klyt09/` | 44 | 6 (`TempleBrazier:6`) | drawn 6/0, **miss 6** (6 helper layers swapped instead of primary) | drawn 6/0, **dbl 0, miss 0**, pos 6 (off 0, max 0.16r), setups 12/12 (**+0**) |
| `/map/klyt/klyt10/` | 108 | 7 (`TempleBrazier:7`) | drawn 6/0, dbl 0, miss 1, setups 7/7 (+0) | drawn 7/0, **dbl 0, miss 0**, pos 7 (off 0, max 0.51r), setups 8/8 (**+0**) |
| `/map/klyt/klyt11/` | 45 | 4 (`TempleBrazier:4`) | drawn 0/0, dbl 0, miss 4, setups 0/0 | drawn 4/4, **dbl 0, miss 0**, pos 4 (off 0, max 0.10r), setups 4/4 (**+0**) |
| `/map/lchb/lchb00/` | 123 | 2 (`Torch:2`) | drawn 2/2, dbl 0, miss 0, setups 2/2 (+0) | drawn 2/2, **dbl 0, miss 0**, pos 2 (off 0, max 0.11r), setups 2/2 (**+0**) |
| `/map/lchb/lchb03/` | 87 | 10 (`Torch:10`) | drawn 10/10, dbl 0, miss 0, setups 10/10 (+0) | drawn 10/10, **dbl 0, miss 0**, pos 10 (off 0, max 0.41r), setups 10/10 (**+0**) |
| `/map/lchb/lchb06/` | 55 | 18 (`Torch:18`) | drawn 0/0, dbl 0, miss 18, setups 0/0 | drawn 18/18, **dbl 0, miss 0**, pos 11 (off 0, max 0.25r), setups 18/18 (**+0**) |
| `/map/lchb/lchb07/` | 57 | 19 (`Torch:19`) | drawn 0/0, dbl 0, miss 19, setups 0/0 | drawn 19/19, **dbl 0, miss 0**, pos 16 (off 0, max 0.17r), setups 19/19 (**+0**) |
| `/map/ptkl/ptkl01/` | 43 | 15 (`Torch:15`) | drawn 15/15, dbl 0, miss 0, setups 15/15 (+0) | drawn 15/15, **dbl 0, miss 0**, pos 15 (off 0, max 0.00r), setups 15/15 (**+0**) |
| `/map/ptkl/ptkl10/` | 53 | 11 (`Torch:11`) | drawn 11/11, dbl 0, miss 0, setups 11/11 (+0) | drawn 11/11, **dbl 0, miss 0**, pos 11 (off 0, max 0.00r), setups 11/11 (**+0**) |
| `/map/zkrn/zkrn00/` | 363 | 1 (`Campfire:1`) | drawn 2/2, **dbl 1**, pos off 7.60r | drawn 1/1, **dbl 0, miss 0**, pos 1 (off 0, max 0.15r), setups 1/1 (**+0**) |
| `/map/znkd/znkd06/` | 132 | 1 (`HeroCampfire:1`) | drawn 1/0, dbl 0, miss 0 | drawn 1/0, **dbl 0, miss 0**, pos 1 (off 0, max 0.16r), setups 0/0 (**+0**) |

### Catalogued Fire Rooms Not Reached Live at `8fc1b657` (17 rooms)
- **No field event / battle-only (2):** `azit02` (unused map, no event), `azit03_a` (Home battle stage, 9 `WreckageFire` entries).
- **Cutscene-triggered fire inactive at devsave spawn (1):** `bjyt04` (devsave 2: Tidus's Baaj campfire `fp34` has `first_frame = -0x1000`, lights only when the cutscene script calls `Fp_Restart`).
- **Story/map-jump gate refused or timed out from devsave (14):** `azit00` (9), `azit04` (4; reached earlier at `4f3de354` with `4/4, dbl=0, miss=0, +0`), `azit06` (4), `bjyt08` (2), `bjyt10` (4; reached at `4f3de354` `4/4, dbl=0, miss=0, +0`), `bsvr01` (9), `bsvr03` (3; reached at `4f3de354` `3/3, dbl=0, miss=0, +0`), `bsyt04` (5; reached at `4f3de354` `5/5, dbl=0, miss=0, +0`), `bvyt10` (1), `guad00` (6; reached at `4f3de354` `6/6, dbl=0, miss=0, +0`), `guad02` (2), `guad06` (18), `guad07` (8; reached at `4f3de354` `8/8, dbl=0, miss=0, +0`), `nagi06` (4; reached at `4f3de354` `4/4, dbl=0, miss=0, +0`).

---

## Exclusive Cost Measurements (`x-left`, `--exclusive`, GPU Quiet)

### 1. Kilika Temple Great Hall (`klyt05`, `devsave 18`, 10 Remastered fires — Addendum 4 §5)
Run `20261206-230821-2083544` at `8fc1b657`:
`GPU during the run: others 0.5% on average, 1.1% at most (23:14:13 gnome-shell:1.1), over 20 samples; GPU busy 54% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 31% at most`

| Mode (`klyt05`, 10 fires) | Previous screen-space (`4310724c`, n≈1870) | **New source 1-for-1 (`8fc1b657`, n=3395–3501)** | Delta |
|---|---|---|---|
| `bypass=off` mainWork | mean 3.189 ms (p95 6.326, p99 6.756) | **mean 2.883 ms (p50 2.623, p95 4.627, p99 4.993)** | **-0.306 ms mean, -1.699 ms p95, -1.763 ms p99** |
| `bypass=off` render / GPU | render 1.159 ms / GPU 2.862 ms | **render 1.014 ms (p95 1.396, p99 1.513) / GPU 2.979 ms (p95 4.493, p99 4.514)** | **-0.145 ms render**, +0.117 ms GPU |
| `bypass=on` mainWork | mean 3.173 ms (p95 6.337, p99 6.897) | **mean 2.944 ms (p50 2.641, p95 4.927, p99 5.234)** | **-0.229 ms mean, -1.410 ms p95, -1.663 ms p99** |
| `bypass=on` render / GPU | render 1.156 ms / GPU 2.838 ms | **render 1.077 ms (p95 1.482, p99 1.568) / GPU 3.052 ms (p95 4.516, p99 4.538)** | **-0.079 ms render**, +0.214 ms GPU (112 vs 68 draws) |

Eliminating per-capture draw-vertex scanning & bounding-box clustering cut `klyt05` main-thread p95/p99 by **1.4–1.7 ms** and lowered render-thread mean by **0.08–0.15 ms**.

### 2. Kilika Road (`klyt01`, `97d0b878` underwater fix + VFX cull bypass)
- Foliage/room setup (`20261206-214837-4103488`):
  `GPU during the run: others 0.5% on average, 1.1% at most (21:49:10 gnome-shell:1.1), over 20 samples; GPU busy 53% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 33% at most`
  - Room setup: `44.0 ms` main-thread (`max 6.6 ms/f` over 85f, arrival `698.5 ms`), `underwater 0`, `water none`.
  - Full Remastered (n=1693): `main-work 2.827 ms (p95 5.774, p99 6.607)`, `render 1.015 ms (p95 1.366, p99 1.526)`, `GPU 3.290 ms (p95 5.376, p99 5.841)`.
- Isolated VFX cull bypass cost on `klyt01` (`20261206-214517-4103489`):
  `GPU during the run: others 0.5% on average, 1.1% at most (21:45:27 gnome-shell:1.1), over 17 samples; GPU busy 50% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 26% on average, 64% at most`
  - Delta (`bypass=on` vs `off`, 1581 bypasses/s): `+0.017 ms` main-work mean (`+0.032 ms` p95, `+0.118 ms` p99), `-0.055 ms` render, `-0.015 ms` GPU.
- Isolated VFX cull bypass cost on `klyt03` (`20261206-214608-4124388`):
  `GPU during the run: others 0.6% on average, 1.2% at most (21:46:37 gnome-shell:1.2), over 22 samples; GPU busy 46% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 20% on average, 27% at most`
  - Delta (`bypass=on` vs `off`, 1590 bypasses/s): `+0.002 ms` main-work mean (`-0.005 ms` p95, `-0.160 ms` p99), `+0.003 ms` render, `+0.023 ms` GPU.

---

## Automated Tests

- **Native (`tools/native.sh test` & `tools/native.sh clippy`):** **303 + 3 passed, 0 failed** (3 ignored), `clippy --all-targets -- -D warnings` 0 warnings.
- **Unity EditMode (`tools/unity.sh test EditMode` at `8fc1b657`):** **1,629 passed, 0 failed, 7 skipped** (total 1,636; stamp `/data/projects/ffx-unity/.scratch/proven/editmode-82ac630b052324a8-96997b26df495646`).

---

## Curated Pictures & Clips in `.scratch/kilika-road/`

- **Kilika Temple Great Hall (`klyt05`, map 96):** `klyt05-fires-before.png`, `klyt05-source-after-remastered.png`, `klyt05-source-after-classic.png`, `klyt05-fires-tp-after.png` (8 ring + 2 pedestal braziers 1-for-1, 0 doubled, 4 green sconces steady, 0 statue plants after B100 merge).
- **Kilika Road (`klyt01`, map 65):** `klyt01-road-before.png`, `klyt01-road-after.png`, `klyt01-source-after-remastered.png`, `klyt01-source-after-classic.png`, `klyt01-vfx-cull-before.png`, `klyt01-vfx-cull-after.png`, `klyt01-walk-before.mp4`, `klyt01-walk-after.mp4` (60 fps).
- **Kilika Temple Courtyard (`klyt03`, map 78):** `klyt03-cone-before-classic.png`, `klyt03-cone-before-remastered.png`, `klyt03-cone-after-classic.png`, `klyt03-cone-after-remastered.png`.
- **Non-Kilika Fire Rooms (both looks, verified live):**
  - **Besaid Temple Antechamber (`bsyt03`, map 146):** `bsyt03-fires-classic.png`, `bsyt03-fires-remastered.png` (5/5 hanging oil lamps).
  - **Besaid Village (`bsvr00`, map 17):** `bsvr00-fires-classic.png`, `bsvr00-fires-remastered.png` (8/8 village torches).
  - **Kilika Port (`ptkl01`, map 43):** `ptkl01-fires-classic.png`, `ptkl01-fires-remastered.png` (15/15 torches + harbour underwater flora).
  - **Al Bhed Home Corridor (`azit03`, map 280):** `azit03-fires-classic.png`, `azit03-fires-remastered.png` (24/24 burning wreckage fires).
  - **Al Bhed Home Exterior (`bika04`, map 130):** `bika04-fires-classic.png`, `bika04-fires-remastered.png` (7/7 burning wreckage fires).
- **Real Underwater Room Check (`bsil03`):** `bsil03-underwater-after.png` (24,491 underwater items preserved).
- **Raw Census TSVs:** `census-fire1-after.tsv`, `census-fire2-after.tsv`, `census-fire-legacy-before.tsv`, `census-nonfire-after.tsv`.

## Follow-ups & Cleanup

- **Follow-ups:**
  - `Candle` recipe on Besaid Temple hanging oil lamps (`bsyt03`, 5 lamps): position is exact (`0.00r`) and count is 5/5, though shrinking `Candle`'s `BaseHeight` slightly (`5.5 -> ~3.2`) would match the tiny saucer wicks even more tightly.
  - 14 story-gated fire rooms (`guad00/02/06/07`, `bsvr01/03`, `bsyt04`, `bjyt08/10`, `bvyt10`, `nagi06`, `azit00/04/06`) and `azit03_a` (battle stage) are already in `FireCatalogue.cs` (7 of them were also verified live in our earlier `4f3de354` census run with 0 missing / 0 doubled) and can be visually spot-checked as saves reach those chapters.
- **Cleanup verified:** `tools/xleft.sh clean` and `tools/xleft.sh --host x-boss clean` ran; owner saves 90, 91, 92 are deleted from both `x-boss` and `x-left`; `.scratch/xleft` removed; Unity auto-saved files restored; `python3 -I tools/check-privacy.py` is clean.
