review fire-sizes: land with follow-ups
283dd42f

## Findings & Fixes

1. **High — `FireCatalogue.cs:336-346`: `MaxHeight` clamp sunk giant fires below their emitter (FIXED in `c62e0f13`).**
   Census inspection confirmed `R 18.0 / H 64.0` caps in `azit00/04/06/07` and `bika04` are real linear `entry.Scale` (`1.8-6.0`) flames (`~43u x ~62u` per unit scale), not halo leaks. However, `BuildSource` clamped `Height` down to `64.0` while keeping the uncapped bottom `OffsetY` (`azit06 fp0`: `measured H=255.4`, `offsetY=-96.0`, putting the entire capped flame at `[-96, -32]` below `entryPos.y=0`; `azit07 fp1`: `-74.2`). Fixed to preserve the measured vertical midpoint when clamping down (`rawOffsetY += (measured.Height - height) * 0.5f`), leaving unclamped and `MinHeight`-clamped bases unchanged. Live re-capture on `azit06` moved `fp0`/`fp6` from `-96.0/-82.2` to `-15.65/+24.41`. Added `BuildSourcePreservesVerticalMidpointWhenMaxHeightClampsGiantFire`.
2. **Medium — `FireDetector.cs:66-88,295-481`: unnamed thresholds, multi-quad `OversizedHalo` risk, and Pass 2 non-indexed gap (FIXED in `e9de4d76`).**
   Named all `MeasureCataloguedFire` thresholds once with reasons; restricted the `>64u` `OversizedHalo` rejection to single-quad halos while flagging wide flat rings (`>30u`, aspect `<1/3`) per-draw before tier selection; added Pass 2 non-indexed triangle handling to match Pass 1. Added `MeasureCataloguedFireKeepsLargeMultiQuadPlumesAndIsolatesBattleAndDelayedLighting` (covering large multi-quad plumes, delayed script lighting, and battle↔field isolation).
3. **Medium — `native/ffx-unity-core/tests/fire_catalogue.rs:188-221`: `pppColor` signed `i16` deltas read as unsigned `u16` (FIXED in `283dd42f`).**
   Against `upstream/ffx-rust/crates/ffx-vfx/src/ppp.rs:378`, `pppColor` adds signed `i16` deltas to a zeroed work register; unsigned `u16` wrapped negative fade-out deltas to `~65535` and flagged cyan/white non-fire programs (`mcfr00_a`, `sins04`, `mtgz01`) as warm. Accumulating signed `i16` deltas cut uncatalogued hits `178 -> 148` while keeping `69/70` primary rules matching.
4. **Verified clean:** `Fp_End` (`g_FpRun + 0x1d`, `FlagEnded` bit 4) matches `upstream/ffx-rust` (`fp.rs:346,378,396,646,720`, `part.rs:1072,1179`), drops Remastered fires on the same frame, and no other reader misinterprets `state_flags`. Safe lifecycle (culled siblings, delayed lighting, F7 toggles, battle↔field transitions, >×1 speeds, 0-byte steady-state allocation).

## Checks (at `283dd42f`)

- **Native:** `tools/native.sh clippy` 0 warnings; `tools/native.sh test` **320 passed, 0 failed, 3 ignored** (`fire_catalogue` 2/2, `78/78` `ExpectedCount` exact, `69/70` primary signature matches); CI-like run with `FFX_GAME_DIR` unset skips archive audit cleanly (`2 passed, 0 failed`).
- **Unity:** `tools/unity.sh check` (`FFXU compile ok`); `tools/unity.sh test EditMode 'IntroFireTests|FireCatalogue'` **32/32 passed, 0 failed** (30/30 before fixes).
- **Sweep (`tools/xleft.sh sweep 7 15 27`):** **3/3 PASS**, 3 exact map/update matches, 3/3 within `12/255` (`7: 9.318`, `15: 6.893`, `27: 6.667`).
- **`azit03` exclusive cost (`x-left --exclusive`, 24 fires + 24 lights, `bypass=on`, `n=2580`):** `mainWork` mean `2.570 ms` (p95 `5.481`, p99 `6.104`), `render` mean `1.028 ms` (p95 `1.470`, p99 `1.596`), `gpu` mean `2.733 ms` (p95 `4.376`, p99 `4.435`). `GPU during the run: others 0.5% on average, 1.1% at most (04:24:48 gnome-shell:1.1), over 16 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 21% on average, 28% at most`
- **Pictures inspected:** `shots-final/` (`klyt01` and `bsyt04` match Classic size and placement closely; `azit00/03/07` and `bika04` sit at measured positions though brighter than Classic's faint smoky wisps; `azit04` and `lchb07` spawn shots did not frame their fires). Additional matched windowed pairs taken on `x-left`: `review-shots/shot-map96-klyt05-{classic,remastered}.png` (Kilika Temple braziers match Classic rims/scale, green sconce untouched, `10/10` active, `0` off-pos), `review-shots/shot-map286-azit06-{classic,remastered}.png` (giant capped fire centered), and `review-btl/{classic,remastered}.png` (`azit03_a` battle stage `9/9` active, `0.0000` drift across `60/60` frames, bomb effects untouched).

## Follow-ups

1. **`WreckageFire` visual opacity/intensity:** Classic Al Bhed Home / Bikanel wreckage fires draw low-alpha (`~0.12`) smoky orange wisps; Remastered's `Intensity = 0.70` shader renders much brighter cones (`azit00`, `azit03`, `azit06`, `bika04`). Consider a smokier/softer `WreckageFire` recipe in a look-tuning pass.
2. **`bsyt05 prog 1` (`fp2`) flat ring:** Dips below `30u` (`21.2u x 8.4u`) on 10/18 captures and clamps `offset_y` to `+12.0` (`pos err = 7.13r`); audit whether `bsyt05 prog 1` should be `hideOnly` or excluded from the catalogue.
3. **Warm-textured uncatalogued candidates:** Archive audit still lists `sins06 p0/8`, `bika04 p13`, `klyt09 p2`, and `klyt10 p13/14/28` for future triage.
