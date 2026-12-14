ready 6ba7fc6d4

# B331 light-flicker-1x — Final Report

## 1. What flickers in `mtgz07` (Gagazet · Submerged Passage, map 310)

- **How reached:** `--devsave=93` (starts in `mtgz06`, map 272, Story 2585 — the exact preceding room and story state of the owner's bug report) followed by `--room-anim-warp=310,1` (map `0x136`, entrance 1, `ctrl=1`).
- **Source & clock:** Field-program effects **`mtgz07-fp3`, `mtgz07-fp4`, `mtgz07-fp6`, `mtgz07-fp7`, `mtgz07-fp8`, `mtgz07-fp9`, and `mtgz07-fp10`** (the glowing crystal-mushroom columns and their additive glow halos: persistent stationary meshes `14176_19_0_0_128_128`, `14304_19_0_0_128_128`, `14368_19_0_0_256_128` plus transient `15456_19_0_0_256_1024` flares), stepped by the game's `ppp` field-program clock (30 ticks/s at ×1, 120 ticks/s at ×4).
- **Measured before fix (`--always-1x=off`, `probe-mtgz07` / `mtgz07-off-v2`):** mushroom glow period **1.84–1.87 s (0.54 Hz)** at ×1, speeding up to **0.45–0.74 s** at ×4.
- **Ruled out in `mtgz07`:**
  - `Look.Lights` / `Ambient` / `ColourScale`: `0` changes.
  - 3D texture animation `12032_19_000_000` (32 frames on cave-wall water reflections): `playing=False`, stepped by field code.
  - `mtgz07-fp0`, `fp1`, `fp5`: moving underwater bubbles/water sheets (`drift = 38..117 u`).
  - `mtgz07-fp13`, `fp14`, `fp16`, `fp17`, `fp18`: static glows (`cv = 0.000`; `fp13`/`fp14` also `PlacedByMatrix`).

## 2. General rule (the class, not the instance)

Implemented zero-allocation runtime classification in `unity/FFXUnity/Assets/FFXU/Runtime/Effects/FlickerLightClassifier.cs`, wired into `EffectDrawView.AtOne.cs`, `EffectDrawView.Rendering.cs`, `EffectView.cs` (`EffectOwners`), and `EffectReplacements.cs`, while keeping `AlwaysAtOne.Entries` for what the rule cannot see (Besaid falls `bsil05*` and existing `bsyt03-fp0..4` entries):

- **Scope & exclusions:**
  - Static map field programs only: `AlwaysAtOne.IsFieldProgram(id)` accepts `<level>-fp<n>` and rejects `magic-*` battle spells and unowned draws.
  - `EffectOwners.PlacedByMatrixAt(drawIndex)` decodes the `g_FpDisp` flags already present in `_owners.Bytes` (`PLACED_BY_MATRIX = 0x10f`) with zero allocations, rejecting any effect stuck to a character/object (`0x0f`) or placed by script display matrix (`0x100`, e.g. Save Spheres, Bevelle Cloister pedestals, teleporters, script-spawned story effects).
  - Predominantly additive light geometry (`addShare >= 0.50`), excluding room-wide flat horizontal water sheets (`spanY < 1.0 && spanXZ > 250.0`), far-coordinate noise (`|p| > 50000` or draw size `> 2000`), and table-placed Save Spheres whose opaque shell dominates total brightness (`addShare < 0.65 && effCv < 0.035`).
- **Two qualification paths (`MinSamples = 10`, `MinReversals = 2`, `MinCv = 0.035`, rejecting monotonic one-way story fades and static glows):**
  1. **Path 1 (persistent stationary pulsing light draw):** owns at least one persistent additive draw `(Key, Nth)` with stable vertex count (within ±5% / ≥2 verts), stationary centroid (`step <= 0.5 u`, `drift <= 1.5 u`), bounded size drift (`<= min(8, max(2, 0.10 * size))`), and oscillating **mean per-vertex** emitted luminance (`CV >= 0.035`, `Reversals >= 2`).
  2. **Path 2 (compact stationary additive emitter):** `addShare >= 0.75`, `MaxSize <= 48 u`, `MaxDrift <= max(2, 0.20 * MaxSize)`, and oscillating combined emitted luminance (`CV >= 0.035`, `Reversals >= 2`) for multi-particle candles/braziers in Classic.
- **Both looks, Remastered priority, and boundary safety:**
  - In `EffectDrawView.Build` and `AtOneTakeAt`, Remastered falling-water, underwater overlay, and `EffectReplacements.Skips`/`IsSkipped` run ahead of `AlwaysAtOne`, so replaced flames/water keep priority without double-drawing; `lookChanged` resets/retakes `AtOne` on F7 Classic↔Remastered toggles.
  - `AtOnePlayhead.JumpToNewest` cross-fades smoothly when a flickering light is classified mid-room.
  - Pre-allocated `_atKeys`/`_atProgs`/`_nonAtProgs` keeps draws whose `ppp` object expires right before `fxowner`'s update-end snapshot owned by `AtOne` (preventing one-update double-draw flashes at ×4); `AppendBlend` checks `Blendable` on both endpoints.
  - At ×1, `_atActive` is `false`, so rendered frames at ×1 are bit-for-bit unchanged (sweep exact).
- **Why C# (not Lua):** `FlickerLightClassifier.Observe` scans FXDR vertex position/colour arrays on every decoded capture and must run with 0 B managed allocations and IL2CPP speed; Lua cannot directly read native FXDR vertex buffers without per-frame marshaling overhead.

## 3. Full-game census (241 / 253 reachable rooms)

Ran 4 parallel headless shards (`--selftest-flicker-census`, `--flicker-census-all`, `--flicker-census-dwell=2.5`, `--look=classic --always-1x=on`, stamps `20261214-162114-1119244`, `20261214-162114-1119324`, `20261214-162215-1142538`, `20261214-162216-1143004`; all 4 exited 0 with 0 exceptions):

- **Coverage:** 241 of 253 unique `ClassicMapCatalogue` rooms reached (`12` timed out on cutscene/load transitions).
- **Scene `Look` lighting:** 0 rooms have oscillating/flickering `Look` lights (7 cutscene rooms had 1–2 one-time scene cuts).
- **`TextureAnimations`:** 174 total across 241 rooms; 0 3D timer-driven (`playing=1`) animations; 14 2D layer animations had `playing=1` (field-code `rcbgSceneProcLayer` driven, left at game speed per `AlwaysAtOne`'s contract).
- **Flickering lights picked (`2ced41b06` refined rule):** **96 rooms (570 effects)** plus **`bsil05`** (30 hand-listed Besaid falls effects) = **97 rooms total**:

| Map | Level | Count | Effects | Source / Kind |
| ---: | :--- | ---: | :--- | :--- |
| 276 | `azit00` | 5 | `fp9, fp10, fp11, fp12, fp13` | Rule (dCv 0.47..0.47) |
| 219 | `azit04` | 1 | `fp14` | Rule (dCv 0.52..0.52) |
| 286 | `azit06` | 4 | `fp2, fp4, fp7, fp8` | Rule (dCv 0.12..0.39) |
| 275 | `azit07` | 1 | `fp6` | Rule (dCv 0.48..0.48) |
| 48 | `bjyt00` | 1 | `fp75` | Rule (dCv 0.75..0.75) |
| 50 | `bjyt03` | 1 | `fp2` | Rule (dCv 0.17..0.17) |
| 63 | `bjyt04` | 2 | `fp0, fp1` | Rule (dCv 0.08..0.08) |
| 74 | `bjyt07` | 3 | `fp15, fp16, fp18` | Rule (dCv 0.18..0.85) |
| 196 | `bjyt10` | 1 | `fp16` | Rule (dCv 0.62..0.62) |
| 22 | `bsil05` | 30 | `fp3, fp4, fp8, fp9, fp10, fp11 … (30 total)` | Hand list only (falls) |
| 17 | `bsvr00` | 8 | `fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8` | Rule (dCv 0.70..0.70) |
| 100 | `bsvr01` | 8 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6, fp7` | Rule (dCv 0.41..0.72) |
| 68 | `bsvr03` | 14 | `fp1, fp2, fp3, fp7, fp8, fp9, fp10, fp11, fp12, fp13, fp14, fp15, fp16, fp17` | Rule (dCv 0.29..0.87) |
| 144 | `bsvr06` | 1 | `fp0` | Rule (dCv 0.89..0.89) |
| 42 | `bsyt00` | 4 | `fp0, fp1, fp2, fp3` | Rule (dCv 0.15..0.29) |
| 122 | `bsyt01` | 3 | `fp1, fp53, fp64` | Rule (dCv 0.38..0.89) |
| 146 | `bsyt03` | 5 | `fp0, fp1, fp2, fp3, fp4` | Rule (+hand list) |
| 147 | `bsyt04` | 5 | `fp0, fp1, fp2, fp3, fp4` | Rule (dCv 0.62..0.62) |
| 103 | `bsyt05` | 2 | `fp0, fp1` | Rule (dCv 0.14..0.21) |
| 287 | `bvyt06` | 2 | `fp12, fp13` | Rule (dCv 0.09..0.15) |
| 198 | `bvyt09` | 5 | `fp0, fp1, fp2, fp3, fp4` | Rule (dCv 0.13..0.24) |
| 195 | `bvyt10` | 8 | `fp1, fp2, fp6, fp8, fp9, fp10, fp13, fp14` | Rule (dCv 0.09..0.24) |
| 306 | `bvyt11` | 5 | `fp1, fp2, fp3, fp70, fp72` | Rule (dCv 0.21..0.89) |
| 226 | `bvyt12` | 2 | `fp0, fp1` | Rule (dCv 0.10..0.53) |
| 71 | `cdsp00` | 3 | `fp15, fp16, fp17` | Rule (dCv 0.74..0.77) |
| 160 | `djyt04` | 1 | `fp0` | Rule (dCv 1.09..1.09) |
| 161 | `djyt05` | 1 | `fp0` | Rule (dCv 0.92..0.92) |
| 214 | `djyt06` | 4 | `fp17, fp23, fp26, fp70` | Rule (dCv 0.19..0.86) |
| 318 | `dome03` | 1 | `fp3` | Rule (dCv 0.19..0.19) |
| 224 | `dome04` | 1 | `fp7` | Rule (dCv 0.05..0.05) |
| 291 | `genk10` | 1 | `fp4` | Rule (dCv 0.63..0.63) |
| 135 | `guad00` | 13 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8, fp9, fp10, fp26, fp35` | Rule (dCv 0.43..0.65) |
| 243 | `guad01` | 6 | `fp0, fp1, fp2, fp4, fp5, fp8` | Rule (dCv 0.49..0.49) |
| 172 | `guad02` | 2 | `fp0, fp1` | Rule (dCv 0.64..0.64) |
| 173 | `guad03` | 7 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6` | Rule (dCv 0.08..0.87) |
| 174 | `guad04` | 2 | `fp0, fp1` | Rule (dCv 0.49..0.49) |
| 141 | `guad06` | 16 | `fp3, fp4, fp5, fp6, fp8, fp10, fp13, fp14, fp15, fp19, fp27, fp28, fp29, fp33, fp34, fp35` | Rule (dCv 0.12..1.00) |
| 197 | `guad07` | 3 | `fp6, fp7, fp8` | Rule (dCv 0.29..0.35) |
| 265 | `hiku05` | 3 | `fp0, fp1, fp2` | Rule (dCv 0.20..0.24) |
| 194 | `hiku08` | 15 | `fp7, fp8, fp9, fp15, fp17, fp18, fp19, fp20, fp23, fp24, fp26, fp30, fp31, fp34, fp36` | Rule (dCv 0.04..0.29) |
| 261 | `hiku16` | 14 | `fp8, fp9, fp10, fp11, fp12, fp13, fp14, fp15, fp16, fp22, fp23, fp53, fp54, fp55` | Rule (dCv 0.03..0.30) |
| 374 | `hiku19` | 5 | `fp6, fp16, fp17, fp20, fp34` | Rule (dCv 0.10..0.53) |
| 257 | `ikai01` | 8 | `fp5, fp6, fp7, fp8, fp9, fp10, fp11, fp12` | Rule (dCv 0.21..0.29) |
| 140 | `kami00` | 2 | `fp15, fp17` | Rule (dCv 0.89..0.89) |
| 162 | `kami03` | 1 | `fp19` | Rule (dCv 0.96..0.96) |
| 119 | `kino02` | 3 | `fp3, fp4, fp5` | Rule (dCv 0.25..0.25) |
| 18 | `klyt00` | 1 | `fp80` | Rule (dCv 0.68..0.68) |
| 65 | `klyt01` | 9 | `fp4, fp5, fp6, fp7, fp8, fp9, fp10, fp11, fp12` | Rule (dCv 0.19..0.40) |
| 78 | `klyt03` | 7 | `fp0, fp1, fp5, fp6, fp7, fp8, fp16` | Rule (dCv 0.14..0.24) |
| 96 | `klyt05` | 22 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8, fp9, fp12, fp13, fp14, fp15, fp16, fp17, fp18, fp19, fp20, fp21, fp22, fp23` | Rule (dCv 0.27..0.81) |
| 155 | `klyt06` | 5 | `fp1, fp2, fp3, fp4, fp5` | Rule (dCv 0.49..0.49) |
| 156 | `klyt07` | 5 | `fp1, fp2, fp3, fp4, fp5` | Rule (dCv 0.49..0.49) |
| 108 | `klyt10` | 10 | `fp20, fp25, fp26, fp27, fp28, fp34, fp71, fp72, fp73, fp75` | Rule (dCv 0.22..1.02) |
| 45 | `klyt11` | 6 | `fp0, fp1, fp2, fp3, fp4, fp5` | Rule (dCv 0.06..0.94) |
| 85 | `lchb01` | 1 | `fp9` | Rule (dCv 0.42..0.42) |
| 87 | `lchb03` | 8 | `fp5, fp6, fp7, fp8, fp9, fp10, fp11, fp13` | Rule (dCv 0.06..0.28) |
| 55 | `lchb06` | 11 | `fp0, fp1, fp2, fp3, fp4, fp5, fp10, fp11, fp12, fp13, fp17` | Rule (dCv 0.73..0.95) |
| 57 | `lchb07` | 18 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8, fp9, fp10, fp11, fp12, fp13, fp15, fp17, fp21, fp22` | Rule (dCv 0.48..0.75) |
| 158 | `lchb11` | 6 | `fp0, fp1, fp2, fp3, fp4, fp5` | Rule (dCv 0.13..0.22) |
| 184 | `lchb12` | 9 | `fp0, fp1, fp2, fp5, fp6, fp7, fp8, fp9, fp10` | Rule (dCv 0.17..0.54) |
| 72 | `lchb13` | 2 | `fp4, fp8` | Rule (dCv 0.04..0.27) |
| 73 | `lchb14` | 1 | `fp0` | Rule (dCv 0.30..0.30) |
| 104 | `luca01` | 2 | `fp0, fp1` | Rule (dCv 0.25..0.25) |
| 159 | `luca04` | 12 | `fp0, fp3, fp4, fp5, fp6, fp7, fp8, fp9, fp10, fp11, fp12, fp13` | Rule (dCv 0.08..0.83) |
| 215 | `maca01` | 2 | `fp3, fp4` | Rule (dCv 0.05..0.09) |
| 192 | `maca03` | 3 | `fp33, fp34, fp35` | Rule (dCv 0.07..0.78) |
| 248 | `mcfr03` | 1 | `fp2` | Rule (dCv 0.32..0.32) |
| 221 | `mcfr04` | 1 | `fp1` | Rule (dCv 0.64..0.64) |
| 176 | `mcfr05` | 3 | `fp2, fp4, fp5` | Rule (dCv 0.52..0.59) |
| 273 | `mcfr06` | 6 | `fp3, fp4, fp5, fp9, fp15, fp31` | Rule (dCv 0.51..0.73) |
| 177 | `mcfr07` | 7 | `fp5, fp6, fp7, fp8, fp9, fp27, fp30` | Rule (dCv 0.68..0.83) |
| 274 | `mcfr08` | 2 | `fp7, fp27` | Rule (dCv 0.73..0.74) |
| 238 | `mcfr09` | 15 | `fp1, fp3, fp4, fp5, fp6, fp7, fp8, fp10, fp16, fp17, fp18, fp25, fp30, fp31, fp32` | Rule (dCv 0.09..0.84) |
| 183 | `mcfr11` | 7 | `fp14, fp15, fp16, fp17, fp18, fp19, fp20` | Rule (dCv 0.65..0.75) |
| 206 | `mcfr12` | 4 | `fp30, fp31, fp32, fp52` | Rule (dCv 0.10..0.29) |
| 153 | `mcyt00` | 2 | `fp2, fp3` | Rule (dCv 0.22..0.22) |
| 310 | `mtgz07` | 6 | `fp3, fp4, fp6, fp7, fp8, fp9` | Rule (dCv 0.15..1.95) |
| 43 | `ptkl01` | 3 | `fp6, fp7, fp8` | Rule (dCv 0.21..0.21) |
| 53 | `ptkl10` | 44 | `fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8, fp9, fp10, fp11, fp12, fp13, fp14, fp15, fp17, fp18, fp19, fp20, fp21, fp22, fp23, fp24, fp25, fp26, fp27, fp28, fp29, fp30, fp31, fp32, fp33, fp34, fp35, fp36, fp37, fp38, fp39, fp40, fp41, fp42, fp43, fp44, fp45` | Rule (dCv 0.22..0.36) |
| 293 | `ptkl17` | 1 | `fp0` | Rule (dCv 0.16..0.16) |
| 204 | `sins04` | 1 | `fp1` | Rule (dCv 0.24..0.24) |
| 324 | `sins05` | 1 | `fp33` | Rule (dCv 0.53..0.53) |
| 148 | `slik04` | 3 | `fp12, fp13, fp14` | Rule (dCv 0.04..0.15) |
| 149 | `slik07` | 9 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8` | Rule (dCv 0.10..0.15) |
| 150 | `slik08` | 1 | `fp0` | Rule (dCv 0.45..0.45) |
| 209 | `stbv00` | 12 | `fp7, fp15, fp16, fp17, fp18, fp19, fp31, fp32, fp33, fp34, fp35, fp36` | Rule (dCv 0.19..0.57) |
| 237 | `swin04` | 2 | `fp12, fp13` | Rule (dCv 0.15..0.15) |
| 167 | `swin07` | 9 | `fp0, fp1, fp2, fp3, fp4, fp5, fp6, fp7, fp8` | Rule (dCv 0.11..0.15) |
| 168 | `swin08` | 1 | `fp0` | Rule (dCv 0.48..0.48) |
| 169 | `swin09` | 6 | `fp0, fp1, fp2, fp3, fp4, fp5` | Rule (dCv 0.18..0.28) |
| 363 | `zkrn00` | 1 | `fp3` | Rule (dCv 0.51..0.51) |
| 225 | `zkrn02` | 2 | `fp32, fp39` | Rule (dCv 0.17..0.18) |
| 314 | `zkrn03` | 2 | `fp22, fp23` | Rule (dCv 0.04..0.04) |
| 249 | `znkd03` | 19 | `fp25, fp26, fp29, fp30, fp31, fp39, fp40, fp41, fp42, fp43, fp44, fp45, fp48, fp62, fp63, fp65, fp66, fp67, fp70` | Rule (dCv 0.07..0.40) |
| 132 | `znkd06` | 1 | `fp0` | Rule (dCv 0.46..0.46) |
| 134 | `znkd07` | 36 | `fp14, fp15, fp16, fp17, fp18, fp19, fp20, fp21, fp22, fp23, fp24, fp25, fp26, fp27, fp28, fp29, fp30, fp31, fp32, fp33, fp34, fp35, fp36, fp37, fp38, fp39, fp40, fp41, fp42, fp43, fp44, fp45, fp52, fp53, fp54, fp55` | Rule (dCv 0.04..0.74) |
| 368 | `znkd10` | 19 | `fp23, fp24, fp25, fp26, fp27, fp28, fp29, fp30, fp31, fp32, fp33, fp34, fp35, fp36, fp37, fp38, fp39, fp40, fp41` | Rule (dCv 0.11..0.69) |

## 4. Spot-checks at ×1 vs ×4 (6 rooms across required categories + setting off)

| Category | Room | Look / Flag | ×1 Listed (ticks/s) | ×4 Listed / Head (ticks/s) | ×4 Game Clock | Notes |
| :--- | :--- | :--- | ---: | ---: | ---: | :--- |
| Gagazet (bug) | `mtgz07` (310) | Remastered, on | `29.7` (head `29.9`, T=`1.87 s`) | `29.1` / `29.5` (**−2.0%**) | `4.01 s/s` (`120.2 t/s`) | PASS; `fp3/4/6/7/8/9/10` at 1×, bubbles/water `fp0/1/5` & texanim at 4× |
| Gagazet (bug) | `mtgz07` (310) | Classic, on | `29.8` (head `30.0`, T=`1.90 s`) | `29.0` / `29.9` (**−2.7%**, T=`1.74 s`, **−8.4%**) | `4.02 s/s` (`120.7 t/s`) | PASS; real-time period within 10% of ×1 |
| Gagazet (off) | `mtgz07` (310) | Remastered, **off** | `0` frames listed | `0` frames listed | `3.99 s/s` | PASS; setting off returns all lights to game speed |
| Besaid Temple | `bsyt04` (147) | Classic, on | `30.1` (head `30.1`) | `29.6` / `29.8` (**−1.7%**) | `3.99 s/s` (`119.7 t/s`) | PASS; `bsyt04-fp0..4` picked by rule (`hand_list=False`) |
| Besaid Temple | `bsyt04` (147) | Remastered, on | `0` listed (`FireRuntime` owns) | `0` listed (`FireRuntime` owns) | `4.00 s/s` | Verified Remastered fire priority: rule matched `fp0..4`, 0 double-draws |
| Bevelle | `bvyt09` (198) | Remastered, on | `29.9` (head `30.0`, T=`1.63 s`) | `25.4` / `29.2` (head **−2.7%**) | `3.99 s/s` (`119.6 t/s`) | Rule picked `fp0..4` bridge lights; Save Spheres (`fp5/67`) & script glyphs (`fp9/10`) stayed at 4× |
| Town | `guad03` (173) | Remastered, on | `30.0` (head `30.0`, 276 tex chg) | `29.1` / `30.0` (**−3.0%**, 657 tex chg) | `3.98 s/s` (`119.5 t/s`) | PASS; mansion lights at 1×, room texanims & game clock at 4× |
| Cave | `bjyt07` (74) | Remastered, on | `29.8` (head `30.0`) | `28.4` / `30.1` (**−4.7%**) | `3.98 s/s` (`119.5 t/s`) | PASS; Baaj cavern lights at 1×, game clock at 4× |

## 5. Tests & checks

- **EditMode fail-before** (`FlickerLightRuleTests` run before wiring classifier into `EffectDrawView.AtOne`, `.scratch/unity-EditMode.GkG97dHs.xml`):
  - `7 total, 5 passed, 2 failed`:
    - `FAILED FlickeringLightFieldProgramIsPickedByEffectDrawViewAtOne` — *"rule must pick stationary looping additive light flicker"*
    - `FAILED SettingOffPutsEverythingBackAtGameSpeed` — *"picked while setting is on"*
- **EditMode pass-after** (`tools/unity.sh test EditMode "AlwaysAtOne|RoomAnim|Effect|TextureAnim|Fire|FlickerLightRule"`, `.scratch/unity-EditMode.K1ZVd4g1.xml`):
  - **`219 total, 215 passed, 0 failed, 4 skipped`** (4 GPU-only `ScreenOverlayBlendsInGamma` tests).
  - All 8 `FlickerLightRuleTests` pass: stationary flickering light picked + unowned boundary draw stays owned; moving effect excluded; battle spell & one-way story fade excluded; `PlacedByMatrix` (`0x100`/`0x001`) script/actor effects excluded; flat room-wide water sheet / alpha water / constant-brightness ripple excluded; table-placed Save Sphere & sky-scale noise excluded; setting off returns to game speed; `ClassifierAllocatesZeroBytesPerCaptureAfterWarmup` confirms **0 bytes allocated per capture** via `AllocCounter`.
- **Compile check (`tools/unity.sh check`):** `FFXU compile ok` (0 warnings/errors).
- **Native code:** untouched (no native build needed).
- **3-save sweep (`tools/xleft.sh --host x-left sweep 7 15 27`):**
  - `7: PASS, checkpoint matched=True, mean=9.258, 24.6 s`
  - `15: PASS, checkpoint matched=True, mean=6.896, 26.9 s`
  - `27: PASS, checkpoint matched=True, mean=6.68, 24.7 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.896 / 9.258 (0–255).`
- **Cleanup:** cleaned both boxes (`--host x-left clean --all` removed 7.0G; `--host x-boss clean --all` clean).

## 6. Live log excerpts (`x-left`)

- **`mtgz07` Remastered (`20261214-165111-1811905`):**
  - `ffx selftest room-anim: x1 speed running 1, game clock 1.00 s a second, ..., always-1x effects drawn in 231 frame(s), flicker period 1.87 s (0.54 Hz), ..., the source's game ticks 29.7 a second (head 29.9), 0 jump(s) to the newest`
  - `ffx selftest room-anim: x4 speed running 4, game clock 4.01 s a second, ..., always-1x effects drawn in 162 frame(s), ..., the source's game ticks 29.1 a second (head 29.5), 2 jump(s) to the newest`
  - `ffx selftest: PASS (room-anim: ... always-1x: x1@60 listed 29.7 ticks/s, game 29.9 ticks/s; x4@60 listed 29.1 ticks/s, game 120.2 ticks/s; 0 refused mesh upload(s) since the start)`
- **`mtgz07` Classic (`20261214-164556-1694873`):**
  - `ffx selftest room-anim: x1 speed running 1, game clock 1.00 s a second, ..., always-1x effects drawn in 341 frame(s), flicker period 1.90 s (0.53 Hz), ..., the source's game ticks 29.8 a second (head 30.0)`
  - `ffx selftest room-anim: x4 speed running 4, game clock 4.02 s a second, ..., always-1x effects drawn in 364 frame(s), flicker period 1.74 s (0.57 Hz), ..., the source's game ticks 29.0 a second (head 29.9)`
  - `ffx selftest: PASS (room-anim: ... always-1x: x1@60 listed 29.8 ticks/s, game 30.0 ticks/s; x4@60 listed 29.0 ticks/s, game 120.7 ticks/s; 0 refused mesh upload(s) since the start)`
- **`bsyt04` Besaid Temple Antechamber Classic (`20261214-165111-1811807`, NOT on hand list):**
  - `id bsyt04-fp0..fp4: on the always-1x list False, flicker rule True`
  - `ffx selftest: PASS (room-anim: ... always-1x: x1@60 listed 30.1 ticks/s, game 29.9 ticks/s; x4@60 listed 29.6 ticks/s, game 119.7 ticks/s; 0 refused mesh upload(s) since the start)`
- **`guad03` Guadosalam Mansion (`20261214-164826-1749779`):**
  - `ffx selftest: PASS (room-anim: ... always-1x: x1@60 listed 30.0 ticks/s, game 30.0 ticks/s; x4@60 listed 29.1 ticks/s, game 119.5 ticks/s; 0 refused mesh upload(s) since the start)`
- **`bjyt07` Baaj Temple Cavern (`20261214-164836-1752821`):**
  - `ffx selftest: PASS (room-anim: ... always-1x: x1@60 listed 29.8 ticks/s, game 29.8 ticks/s; x4@60 listed 28.4 ticks/s, game 119.5 ticks/s; 0 refused mesh upload(s) since the start)`

## 7. Follow-ups

1. **2D layer lamp texture animations (`kami01`, `kami02`, `hiku05`):** The full-game census confirmed 14 2D layer animations with `playing=1`, all stepped by field code (`rcbgSceneProcLayer`), so they remain at game speed per `AlwaysAtOne`'s contract (and `RoomAnimTest --room-anim-expect-frames` asserts `kami01` follows the game clock). If the owner ever wants 2D pre-rendered lamp layers slowed separately, that would be a distinct setting/opt-in.
2. **Short-lived `ppp` particles born & destroyed within a single heavy ×4 update:** When a slow headless run folds ~10 logic ticks into one update, brand-new transient `15456` flare quads whose `g_pppCurrentProgram` is shared with non-`AtOne` bubble emitters can expire before `fxowner.rs` runs at update end. Resolving owners at draw-record time inside `ffx-host` would remove even that headless-only edge case.

## 8. Owner check

try in build NNN: load Gagazet · Submerged Passage (`mtgz07`) at ×4 in both Remastered and Classic (plus Besaid Temple, Guadosalam Mansion, and Bevelle Highbridge) with Settings › Game › "Flickering lights at normal speed" on — the pulsing crystal-mushroom lights and room lamps now stay at calm ×1 speed while swimming, water reflections, NPCs, and Save Spheres stay at ×4; turning the setting off returns the lights to ×4.
