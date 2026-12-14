ready eb7500e89

# B316 x2-low-hp — FFX-2 Yuna and Rikku Battle Poses Break at Low HP

## 1. Cause

Both FFX (`c002`, `c102`, `c007`, `c107`) and FFX-2 (`x2_c001`, `x2_c201`, `x2_c026`, `x2_c202`) character skeletons use Softimage XSI's **split-pelvis** hierarchy. A common root/COG node (`e1` on FFX, `e3` on FFX-2 — carrying all whole-body translation up to 71.8 u and zero rotation) forks into two **sibling** branches:

1. **Upper waist branch (`Hips`)**: `c002`/`c007` `e3`, `x2_c001`/`x2_c201` `e5`, `x2_c026` `e32`, `x2_c202` `e34` → `Spine` → `Chest` → `Neck`/`Head`/arms.
2. **Lower pelvis branch (`Pelvis`)**: `c002` `e81`, `c102` `e164`, `c007` `e101`, `c107` `e183`, `x2_c001` `e96`, `x2_c201` `e160`, `x2_c026`/`x2_c202` `e5` → `PelvisSplit` → `LeftUpperLeg`/`RightUpperLeg`, plus hip/shorts/belt skinning (200–613 weight) and Yuna's half-skirt chains (`Cloth.2..5`).

In battle, low-HP motions (`c002`: `0x210a7` / `0x210ab` in `resident1.mgrp`; `c007`: `0x710c5` / `0x710c7` in `resident1.mgrp`) drop COG sharply toward the floor (kneeling / W-sit) and rotate the lower pelvis independently of the upper waist (up to `61.7°` on Yuna and `110.5°` on Rikku).

Before this fix:
- `ffx_import::rig` had no canonical `Pelvis` bone, and `RetargetRig.Build` only gave `PositionFromGame = 1` to `Hips`.
- The sibling lower-pelvis branch (pelvis/shorts, both legs, Yuna's skirt) had **no `PositionFromGame` ancestor**, so it stayed pinned at standing rest height whenever COG moved and missed independent pelvis rotation. At low HP, the torso dropped down to the ground while the shorts and bent legs floated overhead, stretching the waist across the character's head.
- Yuna stood upright in her full-HP battle idle (`0x21048`), so she looked mostly normal until low HP; Rikku's normal battle idle (`0x71000`) already crouched, so her hips/legs were noticeably compressed even at full HP (`hipsToL=1.333, hipsToR=0.671` vs rest `1.652`).
- Additionally, on HD FFX-2 Rikku (`x2_c202`), attachment point `0x06` sits on the lower pelvis (`e5`), causing `label_person` to place `Hips` on the lower branch and leave `Spine`/upper body detached instead.

---

## 2. Change (Class-Wide Fix)

All FFX-2 battle, field, and cutscene animations are driven live from `Actor.Bones` through `DecodeRetargetElementsJob` + `RetargetJob` (smooth drawn-moment `Alpha` blending between 30 Hz game updates; battle uses no `ClipOverrides`). Fixing split-pelvis retargeting fixes every motion bank uniformly:

- **`native/ffx-import/src/rig.rs`**:
  - Bumped rig map `FORMAT` from `2` to `3`.
  - Fixed `label_person` so `Hips` always sits on the upper spine branch (fixing `x2_c202` → `Hips=e34, Pelvis=e5`).
  - Added `split_pelvis_bone` to emit canonical `"Pelvis"` on the rotating lower-pelvis branch in both `label_person` and `apply_override` (`inherit_from` copies it automatically).
  - Added unit test `labels_split_pelvis_person_with_hips_on_spine_and_pelvis_on_legs` covering both upper-branch and `x2_c202`-style lower-branch `0x06`.
- **`native/ffx-import/src/lib.rs`**:
  - Strengthened `x2_default_models_import_rig_points_cloth_and_idle` to assert `>=23` canonical bones, distinct `Hips` and `Pelvis`, and `x2_c202` `Hips=34, Pelvis=5`.
- **`unity/FFXUnity/Assets/FFXU/Runtime/Animation/CanonicalRig.cs`**:
  - Added optional `Pelvis = "Pelvis"` to `PersonBones` (excluded from `PersonRequired` so non-split rigs stay valid).
- **`unity/FFXUnity/Assets/FFXU/Runtime/Animation/RigMap.cs`**:
  - Bumped `RigMap.Format` from `2` to `3` (forces clean regeneration of cached `.rig.json` files).
- **`unity/FFXUnity/Assets/FFXU/Runtime/Animation/RetargetRig.cs`**:
  - In `RetargetRig.Build`, split-pelvis `Pelvis` receives `PositionFromGame = 1` and `PositionScale = hipsBone.PositionScale` (ankle-anchored leg-length scaling) and tracks independent lower-pelvis rotation smoothly through the Burst drawn-moment `DecodeRetargetElementsJob` / `RetargetJob` path (never 30 Hz stepped).
  - Added class-wide guard `BindDetachedBodyBranches`: if a split-pelvis shown rig is ever paired with a game map lacking `Pelvis`, its COG-co-located sibling body root binds to `Hips` so torso and legs can never detach.
- **`unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/ModelDetailSelfTest.cs`**:
  - Added `--md-low-hp` verification mode (captures full-HP FFX-2, brings Yuna & Rikku below 50% HP in battle, logs `hipsToL`/`hipsToR`, records a 60 fps clip and low-HP FFX-2 shots, then toggles FFX-2 off live for FFX low-HP control shots).
- **`unity/FFXUnity/Assets/FFXU/Tests/EditMode/RetargetTests.cs`, `AnimReadersTests.cs`, `RigMapTests.cs`**:
  - Added `SplitPelvisKeepsLegsLockedToHipsAndRotatesPelvisIndependently` (verifies COG drop, independent 40° pelvis yaw, and `Alpha=0.5` drawn-moment blending) and `SplitPelvisWithoutPelvisInGameMapStillKeepsLegsAnchoredToHips`.
  - Updated `AnimReadersTests` and `RigMapTests` to reference `RigMap.Format` instead of hardcoded `2`.

*Why C#/Rust instead of Lua:* Canonical `.rig.json` labelling runs in native `ffx-import` at character import time, and per-frame skeleton retargeting runs in Unity Burst jobs (`RetargetJob`) inside the animation layer.

---

## 3. Motion Bank Census (All Battle Party Banks `resident0..3`)

Offline census across every animation clip in all four resident motion banks (`resident0..3.mgrp`) that `c002` (Yuna) and `c007` (Rikku) can play in battle (idles, low-HP weak poses, status poses such as sleep/stone/poison, KO, victory, entry, escape, attacks, casts, overdrives). A clip is counted as broken if hip-to-upper-leg (or hip-to-spine on `x2_c202`) detachment exceeds `0.5 u` from rest:

| Pair | Bank | Total clips | Broken BEFORE (>0.5 u) | Max err BEFORE | Broken AFTER (>0.5 u) | Max err AFTER |
|---|---|---:|---:|---:|---:|---:|
| `c002 -> x2_c001` / `x2_c201` | `resident0.mgrp` | 3 | 1 | 1.06 u | 0 | 0.00 u |
| `c002 -> x2_c001` / `x2_c201` | `resident1.mgrp` | 109 | 74 | 73.15 u | 0 | 0.00 u |
| `c002 -> x2_c001` / `x2_c201` | `resident2.mgrp` | 2 | 0 | 0.00 u | 0 | 0.00 u |
| `c002 -> x2_c001` / `x2_c201` | `resident3.mgrp` | 1 | 0 | 0.00 u | 0 | 0.00 u |
| **`c002` total** | **all 4 banks** | **115** | **75** | **73.15 u** | **0** | **0.00 u** |
| `c007 -> x2_c026` | `resident0.mgrp` | 3 | 1 | 0.89 u | 0 | 0.00 u |
| `c007 -> x2_c026` | `resident1.mgrp` | 52 | 49 | 11.72 u | 0 | 0.00 u |
| `c007 -> x2_c026` | `resident2.mgrp` | 3 | 3 | 10.24 u | 0 | 0.00 u |
| `c007 -> x2_c026` | `resident3.mgrp` | 42 | 42 | 17.60 u | 0 | 0.00 u |
| **`c007 -> x2_c026` total** | **all 4 banks** | **100** | **95** | **17.60 u** | **0** | **0.00 u** |
| `c007 -> x2_c202` (HD) | `resident0.mgrp` | 3 | 1 | 0.87 u | 0 | 0.00 u |
| `c007 -> x2_c202` (HD) | `resident1.mgrp` | 52 | 52 | 12.37 u | 0 | 0.00 u |
| `c007 -> x2_c202` (HD) | `resident2.mgrp` | 3 | 3 | 13.35 u | 0 | 0.00 u |
| `c007 -> x2_c202` (HD) | `resident3.mgrp` | 42 | 42 | 19.54 u | 0 | 0.00 u |
| **`c007 -> x2_c202` total** | **all 4 banks** | **100** | **98** | **19.54 u** | **0** | **0.00 u** |

---

## 4. Visual Evidence (Live Captures & 60 fps Clips)

Because `FFX2_Data.vbf` is installed on `x-boss` and absent on `x-left` (same layout as B302), live FFX-2 battle captures and benchmarks ran on `x-boss --headless` (`--devsave=58 --battle=8,0,0 --party=01060200030405ff --x2-yuna --x2-rikku --selftest-model-detail --md-low-hp`), while the regression sweep ran on `x-left`. All pictures and clip frame strips were inspected directly.

### Contact Sheet & 60 fps Clips
- **Contact sheet (5×2 grid — Full HP Before / After, Low HP Before / After, Low HP FFX Control for Yuna & Rikku):**
  `.scratch/x2-low-hp/contact-sheet.png`
- **60 fps clip BEFORE (180 frames, 1280×720, 60 fps):**
  `.scratch/x2-low-hp/before-lowhp-60fps.mp4`
- **60 fps clip AFTER (180 frames, 1280×720, 60 fps):**
  `.scratch/x2-low-hp/after-lowhp-60fps.mp4`

### Live Hip-to-Upper-Leg Measurements & Individual Shots

| Actor / Visual | State & Motion | HP | Rest `hipsToLeg` | BEFORE (`hipsToL` / `hipsToR`) | AFTER (`hipsToL` / `hipsToR`) | Shots |
|---|---|---|---:|---:|---:|---|
| Yuna `c002 -> x2_c001` | Full HP (`0x21048`) | 1182/1182 | 1.704 u | 1.526 / 1.596 u (`followers=5`) | **1.704 / 1.703 u** (`followers=0`) | `.scratch/x2-low-hp/before-shots/before-fullhp-x2-c002-body.png`, `.scratch/x2-low-hp/after-shots/after-fullhp-x2-c002-body.png` |
| Yuna `c002 -> x2_c001` | Low HP (`0x210ab`) | 171/1182 | 1.704 u | **4.624 / 4.586 u** (+2.92 u detached!) | **1.704 / 1.703 u** (0.000 u err) | `.scratch/x2-low-hp/before-shots/before-lowhp-x2-c002-body.png`, `.scratch/x2-low-hp/after-shots/after-lowhp-x2-c002-body.png` |
| Yuna `c002` (FFX control) | Low HP (`0x210ab`) | 171/1182 | — | — | matches kneeling silhouette | `.scratch/x2-low-hp/after-shots/after-lowhp-ffx-c002-body.png` |
| Rikku `c007 -> x2_c026` | Full HP (`0x71000`) | 378/378 | 1.652 u | **1.333 / 0.671 u** (-0.98 u crushed!) | **1.653 / 1.652 u** (`followers=0`) | `.scratch/x2-low-hp/before-shots/before-fullhp-x2-c007-body.png`, `.scratch/x2-low-hp/after-shots/after-fullhp-x2-c007-body.png` |
| Rikku `c007 -> x2_c026` | Low HP (`0x710c5`/`0x710c7`) | 15/378 | 1.652 u | **1.080 / 0.620 u** (-1.03 u inverted!) | **1.653 / 1.652 u** (0.000 u err) | `.scratch/x2-low-hp/before-shots/before-lowhp-x2-c007-body.png`, `.scratch/x2-low-hp/after-shots/after-lowhp-x2-c007-body.png` |
| Rikku `c007` (FFX control) | Low HP (`0x710c7`) | 15/378 | — | — | matches W-sit silhouette | `.scratch/x2-low-hp/after-shots/after-lowhp-ffx-c007-body.png` |

- Also verified full battle views (`.scratch/x2-low-hp/before-shots/before-lowhp-x2-full.png`, `.scratch/x2-low-hp/after-shots/after-lowhp-x2-full.png`) and HD field models (`--devsave=105 --x2-yuna --x2-rikku --high-detail-field-models=on --selftest-model-detail`): both `x2_c201` and `x2_c202` bound cleanly with `23 canonical bones, 23 game elements, followers=0` (PASS, 0 log-scan errors).

---

## 5. Checks, Tests & Mutation

- **Native (`eb7500e89`)**:
  - `tools/native.sh clippy`: **PASS** (0 warnings).
  - `tools/native.sh test linux`: **PASS** — `ffx-import` 71/71 (including `labels_split_pelvis_person_with_hips_on_spine_and_pelvis_on_legs`, `x2_default_models_import_rig_points_cloth_and_idle`, and 259-person `real_archive_rig_census_meets_spec_targets`), `ffx-unity-core` 235/235 + integration tests, `ffx-state-cs` 24/24; **0 game-gated tests skipped**.
  - `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`libffx_unity_core.so` installed).
- **Unity (`eb7500e89`)**:
  - `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
  - `tools/unity.sh test EditMode "X2|ModelDetail|Anim|BattleModel|Retarget"`: **PASS** (`98 passed, 0 failed`, 3 skipped game-census tests in `ModelDetailCensusTests`).
- **Mutation run (self-executed)**:
  - Temporarily mutated `RetargetRig.cs` to skip `CanonicalRig.Pelvis` and disable `Pelvis` `PositionFromGame` + `BindDetachedBodyBranches` (pre-fix behavior).
  - Ran `tools/unity.sh test EditMode "RetargetTests"`: **21 passed, 2 failed** (both new tests caught the regression):
    - `SplitPelvisKeepsLegsLockedToHipsAndRotatesPelvisIndependently`: *Expected < 0.001f, But was 3.21558714f*
    - `SplitPelvisWithoutPelvisInGameMapStillKeepsLegsAnchoredToHips`: *Expected < 0.001f, But was 0.55610311f*
  - Restored `RetargetRig.cs`, re-ran `tools/unity.sh check` and the full EditMode filter — all green.

---

## 6. Cost (Swap On, Before vs After)

Measured via `--devsave=105 --battle=34,0,0 --party=01060200030405ff --x2-yuna --x2-rikku --bench=battle --bench-seconds=10` (1280×720 Remastered Vulkan on `x-boss --headless`, 2052 vs 2070 frames):

| Metric | BEFORE (22 bones, `followers=5/1`) | AFTER (23 bones, `followers=0/0`) |
|---|---:|---:|
| Main-thread work (mean / p95) | 4.73 ms / 6.72 ms | 4.66 ms / 7.68 ms |
| Render thread (mean / p95) | 0.96 ms / 1.39 ms | 0.97 ms / 1.46 ms |
| `probe/pose/retarget` (mean / p95) | 0.040 ms / 0.067 ms | 0.037 ms / 0.069 ms |
| `probe/pose/actors_total` (mean / p95) | 0.364 ms / 0.515 ms | 0.344 ms / 0.540 ms |
| GC alloc / frame | 1.13 KB | 1.07 KB |

No performance regression; retargeting both FFX-2 models remains ~37 µs/frame.

---

## 7. Sweep & Box Cleanup

- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-low-hp tools/xleft.sh --host x-left sweep 7 15 27` on `eb7500e89`: **3/3 PASS exact**
  - `7`: PASS `matched=True` `mean=9.221` (23.6 s)
  - `15`: PASS `matched=True` `mean=6.886` (25.9 s)
  - `27`: PASS `matched=True` `mean=6.681` (23.9 s)
- Cleaned both test boxes:
  - `tools/xleft.sh --host x-left clean --all` (removed 293M)
  - `tools/xleft.sh --host x-boss clean --all` (removed 521M)

---

## 8. Follow-ups

- In Yuna's deep kneeling low-HP pose (`0x210ab`), her back-mounted braid (`Cloth.0`) drapes forward across her shoulder/chest when her torso pitches far forward. That is a `ClothChainDriver` gravity-drape side-preservation edge case at extreme torso pitch, separate from skeletal retargeting.

---

## 9. Owner Check

try in build 169: enable FFX-2 Yuna and Rikku (`Settings › Graphics › Character models`), enter a battle, drop both below 50% HP so they enter their kneeling/crouched low-HP stances, and check that their hips, legs, skirts, and boots stay grounded and match the FFX low-HP poses smoothly (and that Rikku's normal crouched battle idle and any KO/status/victory poses look right too).
