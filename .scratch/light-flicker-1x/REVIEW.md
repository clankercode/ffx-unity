land with follow-ups
reviewed head 0bfa36669

# Review — B331 `light-flicker-1x`

Independent review of lane B331 `light-flicker-1x` (implementer head `6ba7fc6d4`, report `06ba91bb0`) in `/data/projects/ffx-unity-wt/light-flicker-1x`. The core design — zero-allocation runtime classification of static `<level>-fp<n>` additive flickering lights feeding `EffectDrawView.AtOne` — is sound and fixes `mtgz07`, **but** the review found and fixed four real issues before landing:

1. **False positives in the census rule** (34 dock water ripples/reflection in `ptkl10`, 6 `FrameBuffer` refraction/heat-haze programs including `znkd03-fp52/54/55/69` and `lchb00-fp6/7` whose draws `AtOneDraw` silently dropped, fast particle streams `znkd03-fp62/63`, far-coordinate/degenerate draws `guad06-fp39`/`fp14..20`, flat water sheets `> 80 u` in `bjyt03`/`lchb13`/`lchb14`/`mcfr12`, 0-reversal monotonic fades like `mcfr09-fp19`, and subtle 3–5% breathing in `hiku16`).
2. **Per-draw replacement priority gap** (`EffectDrawFilter` / `FieldPyreflies` ran after `AtOneTake`, allowing double-draws on replaced pyrefly cards at `>1×`, plus stale `_atKeys`/`_atProgs` across F7 look switches).
3. **1.4–1.8 ms/frame CPU cost regression at ×4** (`AtOneDraw` rebuilt and uploaded `_atMesh` on the CPU every rendered frame at uncapped fps, and `FlickerLightClassifier` rescanned disqualified/settled vertices every update — cut from `+1.83 ms` / `+1.42 ms` mean down to **`+0.03 ms`** mean).
4. **Visit-to-visit stability & mixed-light regression** (ensuring 100%-flat ripple disqualification never kills mixed 3D+flat lights like `mtgz07-fp3/4`, scanning exact vertices during warmup instead of striding, using `MaxSize` instead of `MinSize` for degenerate-quad checks, and widening Path 2 dancing-torch wobble margin).

---

## 1. False-positive audit

Audited the high-count and borderline rooms from the implementer's 241-room census (`06ba91bb0`), inspecting each room live on `x-left` at ×1 and ×4 (screenshots + `EffectProbe` + census TSVs) and re-checking after tightening the rule (`0bfa36669`):

| Room | Map | Before (`06ba91bb0`) | After (`0bfa36669`) | Effects & what they are live | Verdict |
| :--- | ---: | ---: | ---: | :--- | :--- |
| **`ptkl10`** (Port Kilika destroyed, sunset) | 53 | 44–45 | **11** | `fp1..fp34` (33 effects, `y=0.0`, `xz=10.4..17.4`, scrolling UVs `uvChg=94/95`, drifting `0.25..0.54 u`) are **dock piling water ripple rings**; `fp53` (`xz=150.7, y=0.0`) is a **flat water reflection sheet**. `fp35..fp45` (11 effects, `p=2`) are the **11 standing wooden pier torches**. | **Dropped 34 water false positives; kept 11 pier torches** (Remastered `FireRuntime` owns them; 0 double-draws). |
| **`znkd07`** (Dream Zanarkand overpass) | 134 | 36 | **36** | 28 `p=1`, 3 `p=7`, 2 `p=2`, 2 `p=3`, 1 `p=6` (`15456` glow halos, `drift=0.00`): stationary overpass/stadium spotlight & city glow halos. | **Kept all 36** (genuine stationary lights). |
| **`klyt05`** (Kilika Temple Great Hall) | 96 | 22 | **22** | 10 orange temple braziers (`p=0/5/6`, owned by Remastered `FireRuntime`), 2 green/teal pillar sconces (`p=1`), 10 brazier/sconce glow halos (`p=3/4`). Blue Save Sphere is NOT picked. | **Kept all 22** (genuine temple flames/glows). |
| **`znkd03`** (Dream Zanarkand overpass, Sin attack) | 249 | 19–22 | **16** | `fp52/54/55/69` (77–88% `FrameBuffer` distortion/heat-haze) were falsely picked AND silently dropped by `AtOneDraw` (`d.Texture == FrameBufferName`); `fp62/63` (`vStp=27..34 u/tick`, `drift=1.74..2.70 u`) are fast particle streams; `fp70` (`xz=364.8`) is wide haze. Remaining 16 (`fp25..48, 65..67`) are stationary street/overpass glow halos. | **Dropped 6 (`FrameBuffer` + particle streams + haze); kept 16 lights.** |
| **`znkd10`** (Dream Zanarkand houseboat dock) | 368 | 19 | **10** | `fp24..33` (10 effects) are visible dock/city spotlight halos; `fp34..41` were distant skyline 15 Hz culling jitter (`fp2` static 320-vert mesh also verified `0`). Water reflection stays at ×4. | **Dropped 9 skyline noise; kept 10 visible lights.** |
| **`lchb07`** (Luca Stadium VIP stands) | 57 | 18 | **19** | 17 stadium balcony torches (`p=0`, confirmed by `FireCatalogue`) + 2 blue crystal lamp sconces flanking the balcony (`p=2`, `fp21/22`). | **Kept all 19** (genuine torches/sconces; `fp15` now 100% stable across visits). |
| **`guad06`** (Seymour's Mansion Banquet Room) | 141 | 15–16 | **9** (Classic) / **9–12** (Remastered) | `fp39` (`xz=527245`, `eCv=0.021`) is far-plane/uninitialized clutter; `fp15..20` carry degenerate/uninitialized `float.MaxValue` vertices on off-frames. `fp3..5, 27..29, 33..35` (9 `p=1` effects, `1.0 Hz`, `drift=0.00`) are the candelabra glow halos (+ `fp12..14` candelabra flames when on-screen). | **Dropped `fp39` and degenerate draws; kept candelabra lights.** |
| **`hiku08`** (Airship Bridge/Corridor, `devsave=108`) | 194 | 15 | **10–11** | Neon pink/cyan doorframe panels and overhead bridge console/monitor glows (`fp15,17,18,19,20,23,24,26,30,31,34`). Save Sphere (`fp0`, `pl=1`), exterior clouds (`fp3..5`), subtle `<6%` glow (`fp9`), and flat floor strip (`fp36`) excluded. | **Dropped `fp9`/`fp36`; kept 10–11 pulsing neon/console lights.** |
| **`bsvr03`** (Besaid Crusaders Lodge) | 68 | 14 | **14** | 3 lantern flames (`fp1..3`, owned by Remastered `FireRuntime`) + 11 warm flickering light pools cast on the wooden table, counter, and walls (`fp7..17`, `y=0.0`, static UVs `uvChg=0`, `drift=0.00`, `dCv=0.30..0.48`, `1.2–1.5 Hz`). | **Kept all 14** (static-UV horizontal light pools explicitly preserved while UV-scrolling water ripples drop). |
| **Other census checks** (`hiku16`, `lchb13`, `lchb14`, `bjyt03`, `mcfr09`, `mcfr12`, `lchb00`) | — | — | — | Dropped 12 subtle 3–4% breathing/drifting strips in `hiku16` (`14 -> 2`), flat water sheets `> 80 u` in `lchb13-fp4`/`lchb14-fp0`/`bjyt03-fp2`/`mcfr12-fp30`, `FrameBuffer` in `lchb00-fp6/7`, and 0-reversal monotonic fade `mcfr09-fp19`. | **All false positives dropped; `mtgz07` keeps all 7 mushroom glows (`fp3,4,6,7,8,9,10`) and `bsyt03` keeps all 5 temple lights.** |

### Rule thresholds, contract, and visit-to-visit stability

- **Thresholds:** Raised `MinCv` from `0.035` to `0.06`, required `MinEffCv = 0.035` unconditionally (no low-overall-CV steady mixed objects), added `MinPeakSwingRatio = 0.15`, replaced `UpdateTrend` with extremum-tracking hysteresis (`deadband = max(15% span, 5% mean)`), lowered `FlatWaterMinXZ` from `250 u` to `80 u`, added `HasFlatRipple` (flat horizontal `spanY < 1.0`, `spanXZ >= 4.0` with `UvChanged || MaxDrift > 0.1 || MaxSizeDrift > 0.2`), disqualified `FrameBuffer`/`VideoTexture` and far-coord (`|p| > 50000`) / degenerate (`MaxSize < 0.5`) draws, and tightened Path 2 compact emitters (`MaxCompactEmitterSize = 32 u`, `MaxCompactEmitterStep = 2.0 u`, `MaxCompactEmitterDriftCap = 1.5 u`).
- **`AlwaysAtOne` contract:** Verified against `upstream/gd-ffx/rust/ffx-gd/src/fxowner.rs` and `EffectOwners.PlacedByMatrixAt`: `PLACED_BY_MATRIX = 0x10f` filters every actor/object-attached (`0x0f`) and script-placed (`0x100`, `rcbgFPmRestart`/`rcbgFPmStartList`) field program; `AlwaysAtOne.IsFieldProgram` rejects `magic-*` battle spells and unowned draws; 2D field-code texture animations remain at game speed. No script-waited or story effect is placed at 1×.
- **Visit-to-visit stability (`stab-v2-1` vs `stab-v2-2`, 3.0 s dwell, `0bfa36669`, stamps `20261214-183458-26630` & `20261214-183611-58754`):** **7/8 rooms are 100% identical across visits** (`bsvr03` 14/14, `guad06` 9/9, `klyt05` 22/22, `lchb07` 19/19, `mtgz07` 7/7, `ptkl10` 11/11, `znkd10` 10/10); only `hiku08-fp24` (16-vert neon panel at `dCv = 0.086`, entering mid-phase on `devsave=108`) varied (`10` vs `11`).

---

## 2. Fixes made (5 commits on `lane/light-flicker-1x`)

1. **`a2f5ceab3`** — `lane(light-flicker-1x): tighten flicker rule against false positives`
   - Disqualified `FrameBuffer`/`VideoTexture` programs, far-coord (`|p| > 50000`) & degenerate draws, flat water `> 80 u`, and animated/UV-scrolling flat horizontal ripples (while preserving static-UV table light pools like `bsvr03`). Raised `MinCv` to `0.06`, enforced `MinEffCv = 0.035` and `MinPeakSwingRatio = 0.15`, added extremum-tracking hysteresis in `UpdateTrend`, tightened Path 2 compact emitters, and added 3 EditMode tests (`FrameBufferRefractionEffectIsNotPicked`, `FlatHorizontalWaterRippleExcludedWhileStaticTableLightPoolIsPicked`, `SubtleBreathingMonotonicSettleZeroSizeAndFarCoordAreNotPicked`).
2. **`41ca8532e`** — `lane(light-flicker-1x): give EffectDrawFilter priority over AtOne`
   - Added read-only `EffectDrawFilter.IsDrawSkipped(int)` (`FieldPyreflies.SkipsDrawQuiet`) and `EffectReplacements.IsDrawSkipped(int)`, ran `EnsureDrawFiltersCaptured()` once per `(Revision, _lookRevision)` before `AtOneTake` and on `lookChanged`, checked `IsDrawSkipped` in `AtOneReplaced`, and added `PerDrawReplacementFilterPreventsAtOneDoubleDraw`.
3. **`8f940e3a7`** — `lane(light-flicker-1x): GPU-blend AtOne mesh and probe classifier cost`
   - Switched steady-state `EffectDrawView.AtOne` rendering to `ClassicEffect.shader` GPU blending (`_ffx_fx_t` via `MaterialPropertyBlock _atProps`), uploading `_atMesh` once per 30 Hz state bracket instead of every rendered frame; capped 0.2 s cross-fade CPU re-uploads to 60 Hz; marked `_atMesh` dynamic; used `Frame.VertexFlags()`; cleared `_atKeys`/`_atProgs`/`_nonAtProgs` on `AtOneReset()` and `_flicker.Changed`; added `BenchProbe` `"fx.flicker"`; updated docs (`docs/dev-tools.md`, `Runtime/Effects/README.md`); added `AtOneGpuBlendSkipsRedundantUploadsAndAllocatesZeroBytes`.
4. **`22c3dd3e2`** — `lane(light-flicker-1x): cut classifier steady-state vertex scans to zero`
   - Permanently disqualified confirmed flat water ripples (after `MinSamples`) and settled non-flickering effects (after `SettleDisqualifySamples = 180` captures, ~6 game s) so steady-state vertex scanning drops to 0, inlined `Clamp01` in `EmittedLum`, exposed `LastObservedVertices`, and added `SettledAndDisqualifiedEffectsStopScanningVertices`.
5. **`0bfa36669`** — `lane(light-flicker-1x): preserve mixed 3D lights and fix visit stability`
   - Required `ef.FlatHorizDraws == totalDraws` before `HasFlatRipple` disqualifies an entire effect (preserving mixed 3D+flat lights `mtgz07-fp3/4` while still disqualifying 100%-flat dock water ripples `ptkl10-fp1..34`), removed `MaxSampledVerts = 64` stride sampling (which caused static 320-vert `znkd10-fp2` to alias), checked `ds.MaxSize >= MinDrawSize` instead of `ds.MinSize` (preventing a single birth-frame quad from poisoning a light), widened `MaxCompactEmitterStep = 2.0f` / `driftLimit = min(1.5, max(0.8, 0.15*MaxSize))` for stable dancing torches (`ptkl10-fp43`, `lchb07-fp15`), and added `MixedFlatFlaresAnd3DGlowPlusDancingTorchStayPicked`.

---

## 3. What I saw live (`x-left`, head `0bfa36669`, both looks)

Visually inspected live screenshots and `RoomAnimTest` traces on `x-left` in **both Remastered and Classic** looks at `0bfa36669`:

| Room | Look / Flag | Stamp | Listed / Head (ticks/s) | Game Clock | Visual & behaviour observation |
| :--- | :--- | :--- | ---: | ---: | :--- |
| **`mtgz07`** (310,1) | Remastered, **on** (`×1,×4`) | `20261214-183951-149284` | ×1 `29.9`/`29.9`; ×4 **`28.0`/`29.6`** | ×1 `29.8`; ×4 `115.0` | **PASS.** All 7 crystal-mushroom glows (`fp3,4,6,7,8,9,10`) pulse calmly at 1×; Tidus, bubbles (`fp0/1/5`), and cave water texanim run at ×4; zero pop/double-draw/flash. |
| **`mtgz07`** (310,1) | Classic, **on** (`×1,×4`) | `20261214-184021-163470` | ×1 `30.0`/`30.0`; ×4 **`31.2`/`29.9`** | ×1 `29.7`; ×4 `118.6` | **PASS.** Same 7 mushroom glows at 1×; clean glow rendering, 0 refused mesh uploads. |
| **`mtgz07`** (310,1) | Remastered, **off** (`×4`) | `20261214-183832-115389` | `0` frames listed | `4.04 s/s` (`115.5`) | **PASS.** Setting off returns all lights to ×4 game speed. |
| **`ptkl10`** (53) | Classic, **on** (`×4`) | `20261214-184049-178619` | **`28.2`/`29.9`** | `3.97 s/s` (`119.1`) | **PASS.** Exactly the 11 pier torches (`fp35..45`) at 1×; all 34 water ripples/reflections and NPCs stay at ×4. |
| **`ptkl10`** (53) | Classic, **off** (`×4`) | `20261214-184110-192658` | `0` frames listed | `4.02 s/s` (`118.7`) | **PASS.** Torches return to ×4. |
| **`ptkl10`** (53) | Remastered, **on** (`×4`) | `20261214-184442-284218` | **`30.1`/`30.0`** | `4.00 s/s` (`119.9`) | **PASS.** Remastered `FireRuntime` owns pier torches cleanly with zero double-draws; sunset water at ×4. |
| **`ptkl10`** (53) | Remastered, **off** (`×4`) | `20261214-184502-292759` | `0` frames listed | `3.95 s/s` (`118.6`) | **PASS.** Returns to ×4. |
| **`bsvr03`** (68) | Classic, **on** (`×4`) | `20261214-184154-212973` | **`28.9`/`30.0`** | `4.00 s/s` (`120.0`) | **PASS.** All 3 lantern flames + 11 table/counter/wall light pools (`fp1..3, fp7..17`) glow smoothly at 1×. |
| **`bsvr03`** (68) | Classic, **off** (`×4`) | `20261214-184212-221900` | `0` frames listed | `4.00 s/s` (`130.0`) | **PASS.** Returns to ×4. |
| **`bsvr03`** (68) | Remastered, **on** (`×4`) | `20261214-184522-302376` | **`29.8`/`30.0`** | `3.97 s/s` (`119.0`) | **PASS.** Remastered `FireRuntime` owns lantern flames (0 double-draws) while `AtOne` keeps table/wall light pools at 1×. |
| **`bsvr03`** (68) | Remastered, **off** (`×4`) | `20261214-184543-312995` | `0` frames listed | `3.97 s/s` (`140.7`) | **PASS.** Returns to ×4. |
| **`guad06`** (141) | Classic, **on** (`×4`) | `20261214-184255-241823` | **`28.5`/`29.8`** | `4.00 s/s` (`119.9`) | **PASS.** 9 candelabra glow halos (`fp3..5, 27..29, 33..35`) at 1×; `fp39` excluded; clean lighting. |
| **`guad06`** (141) | Classic, **off** (`×4`) | `20261214-184313-249739` | `0` frames listed | `4.02 s/s` (`138.9`) | **PASS.** Returns to ×4. |
| **`guad06`** (141) | Remastered, **on** (`×4`) | `20261214-184603-322373` | **`28.6`/`29.5`** | `3.98 s/s` (`119.3`) | **PASS.** Remastered candelabra flames + halos clean, 0 double-draws. |
| **`guad06`** (141) | Remastered, **off** (`×4`) | `20261214-184624-332925` | `0` frames listed | `3.98 s/s` (`150.4`) | **PASS.** Returns to ×4. |

---

## 4. Cost (`--exclusive` at ×4 Classic, `1861×1024`, `x-left`)

### Before fixes (`06ba91bb0`, `others 0.6%`, shader `800-800 MHz`, box CPU `25–27%`)
- **`ptkl10` on** (`20261214-171044-2270606`): `220.0 fps`, `main_work_minus_present_wait` **`4.32 / 5.79 / 7.05 ms`** (mean/p95/p99), `1.0 KB` GC/frame.
- **`ptkl10` off** (`20261214-171111-2280949`): `372.6 fps`, `main_work_minus_present_wait` **`2.49 / 3.73 / 3.98 ms`**, `0.5 KB` GC/frame.
  - **Pre-fix delta:** **`+1.83 ms` mean, `+2.06 ms` p95, `+3.07 ms` p99** (18× over the ~0.1 ms budget).
- **`guad06` on** (`20261214-171138-2290384`): `249.3 fps`, `main_work_minus_present_wait` **`3.81 / 5.97 / 6.79 ms`**, `0.8 KB` GC/frame.
- **`guad06` off** (`20261214-171206-2299537`): `390.8 fps`, `main_work_minus_present_wait` **`2.39 / 3.70 / 4.13 ms`**, `0.5 KB` GC/frame.
  - **Pre-fix delta:** **`+1.42 ms` mean, `+2.27 ms` p95, `+2.66 ms` p99**.

### After fixes (`22c3dd3e2` full pair + `0bfa36669` confirmation)
Matched conditions across `on`/`off` pairs (`others 10.6–10.9%` from a background `chrome-headless` soak on the box, shader `800-800 MHz`, box CPU `58–60%`):
- **`ptkl10` on** (`22c3dd3e2`, `20261214-175327-3280742`): `283.3 fps`, `work` **`3.333 / 5.102 / 6.286 ms`**, `GC 0.574 KB/f`; `probe/fx.tick 0.1029 ms` (`fx.atone-frame 0.0346`, `fx.flicker 0.0047`, `fx.atone-take 0.0036`).
- **`ptkl10` off** (`22c3dd3e2`, `20261214-181202-3705591`): `284.6 fps`, `work` **`3.303 / 4.897 / 6.049 ms`**, `GC 0.565 KB/f`; `probe/fx.tick 0.0645 ms`.
  - **Delta (`on - off`):** **`+0.030 ms` mean** (`probe/fx.tick +0.038 ms`), `+0.009 KB/f` GC (61× reduction).
- **`guad06` on** (`22c3dd3e2`, `20261214-181603-3795211`): `288.5 fps`, `work` **`3.228 / 5.433 / 6.864 ms`**, `GC 0.501 KB/f`; `probe/fx.tick 0.2853 ms` (`fx.atone-frame 0.0093`, `fx.flicker 0.0227`, `fx.atone-take 0.0095`).
- **`guad06` off** (`22c3dd3e2`, `20261214-181800-3837400`): `291.8 fps`, `work` **`3.197 / 5.263 / 6.760 ms`**, `GC 0.506 KB/f`; `probe/fx.tick 0.2478 ms`.
  - **Delta (`on - off`):** **`+0.031 ms` mean** (`probe/fx.tick +0.038 ms`), `-0.005 KB/f` GC.
- **`0bfa36669` `ptkl10` confirmation (`on` vs `off`, removing striding):**
  - `on` (`20261214-184739-374951`, `others 10.7%`, CPU `59%`): `270.6 fps`, `work` **`3.465 / 5.473 / 7.195 ms`**, `GC 0.571 KB/f`; `probe/fx.tick 0.0995 ms` (`fx.atone-frame 0.0343`, `fx.flicker 0.0043`, `fx.atone-take 0.0035`).
  - `off` (`20261214-184850-408770`, `others 10.6%`, CPU `69%`): `263.2 fps`, `work` **`3.546 / 5.560 / 7.105 ms`**, `GC 0.563 KB/f`; `probe/fx.tick 0.0610 ms`.
  - **Delta (`on - off`):** **`probe/fx.tick +0.0385 ms/frame`** (`main_work` mean `-0.081 ms`, within CPU noise), `+0.008 KB/f` GC — confirms exact warmup scanning preserves the ~0.04 ms/frame budget.
- **`AllocCounter` (EditMode, steady frame):**
  - `ClassifierAllocatesZeroBytesPerCaptureAfterWarmup`: **0 B/capture**.
  - `AtOneGpuBlendSkipsRedundantUploadsAndAllocatesZeroBytes`: **0 B/frame** (and 1 mesh upload per 30 Hz bracket instead of 1 per rendered frame).
  - `SettledAndDisqualifiedEffectsStopScanningVertices`: **0 vertices/capture** once settled.

---

## 5. Checks (`0bfa36669`)

- `tools/unity.sh check`: `FFXU compile ok` (0 errors).
- `tools/unity.sh test EditMode "AlwaysAtOne|RoomAnim|Effect|TextureAnim|Fire|FlickerLightRule"` (`.scratch/unity-EditMode.s0n9Dk0L.xml`): **`226 total, 222 passed, 0 failed, 4 skipped`** (4 GPU-only `ScreenOverlayBlendsInGamma` tests; all 15 `FlickerLightRuleTests` passed).
- `tools/unity.sh build linux64` + `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/light-flicker-review tools/xleft.sh --host x-left sync`: `FFXU build linux64: Succeeded (0 errors)`, synced `0bfa36669` to `x-left`.
- Live `mtgz07` room-anim self-test in both looks: **PASS** Remastered (`20261214-183951-149284`), **PASS** Classic (`20261214-184021-163470`), **PASS** Remastered `--always-1x=off` (`20261214-183832-115389`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/light-flicker-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS**, exact map/update matches, 3/3 within 12/255:
  - `7: PASS, checkpoint matched=True, mean=9.457, 26.0 s`
  - `15: PASS, checkpoint matched=True, mean=6.904, 32.5 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 27.0 s`
  - Median / worst mean RGB difference: `6.904 / 9.457` (0–255).
- Privacy & cleanup: `python3 -I tools/check-privacy.py` (`privacy: clean`); cleaned both boxes (`--host x-left clean --all` removed `1.8G`; `--host x-boss clean --all` clean).

---

## 6. Follow-ups (non-blocking)

1. **`RoomAnimTest --room-anim-warp` wait for unpaused:** On `devsave=7` in Remastered look, `bsil00`'s initial rig/model import can briefly hold the game paused past the fixed `0.75 s` settle delay in `RoomAnimTest`, causing `RequestMapJump` to be refused (`cannot warp while the game is paused`). Waiting for `host.Game?.IsPaused == false` before calling `RequestMapJump` will make `--room-anim-warp` reliable from any save in Remastered.
2. **2D layer lamp texture animations (`kami01`, `kami02`, `hiku05`) and heavy-×4 `fxowner` boundary:** Retained from the implementer's report; field-code 2D layer animations stay at game speed per `AlwaysAtOne`'s contract.
3. **Borderline mid-phase room entry (`hiku08-fp24`):** One 16-vert neon panel (`dCv = 0.086`) in `hiku08` sat right at the 3.0 s census dwell boundary (`10` vs `11` across two visits); settles cleanly with slightly longer dwell.

---

## 7. Owner check

try in build NNN: load Gagazet · Submerged Passage (`mtgz07`) at ×4 in both Remastered and Classic (plus Port Kilika dock `ptkl10`, Besaid Crusaders Lodge `bsvr03`, and Guadosalam Banquet Room `guad06`) with Settings › Game › "Flickering lights at normal speed" on — the pulsing crystal-mushroom lights, pier torches, lantern table light pools, and candelabra glows now stay at calm ×1 speed with no double-draw or framerate drop, while water ripples/reflections, bubbles, NPCs, and Save Spheres stay at ×4; turning the setting off returns all lights to ×4.
