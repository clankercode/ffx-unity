land with follow-ups
reviewed head 7b42184a4

# Review: B316 x2-low-hp — FFX-2 Yuna and Rikku Battle Poses Break at Low HP

## Verdict

**Land with follow-ups.** The split-pelvis retargeting fix (`Pelvis` canonical bone, rig map `FORMAT` 2 → 3, upper-branch `Hips` invariant, `Pelvis` `PositionFromGame` + leg-length `PositionScale`) cleanly solves the root cause across FFX and FFX-2 split-pelvis rigs, matches the FFX low-HP silhouettes smoothly at 60 fps, and carries zero runtime cost or allocation regression. Three review findings (B172 `ClipOverrides` leg double-rotation on split-pelvis rigs, `BindDetachedBodyBranches` skeleton-space tolerance scaling + decoy-sibling guard, and a missing non-unit leg-ratio test for `Pelvis.PositionScale`) were fixed and verified in dedicated commits on this branch.

---

## Findings & Fixes

1. **Mod animation clips (`ClipOverrides`, B172) twisted `Pelvis` and double-rotated legs on split-pelvis rigs — FIXED (`f7edf473f`)**
   - *Cause:* Existing B172 clips author tracks on the 22 canonical bones without a `Pelvis` track. With `Pelvis` now mapped to the game's independent lower-pelvis element, `ClipOverrides.TracksFor` left `Pelvis` unmapped (`-1`), so `ClipLayerJob` kept the game's lower-pelvis rotation (up to 110° in low HP) on `Pelvis` while computing `LeftUpperLeg`/`RightUpperLeg` locals against a rest-oriented `ClipGlobal[PelvisSplit]`, twisting shorts/skirts and double-rotating both legs.
   - *Fix:* In `ClipOverrides.TracksFor`, when a split-pelvis rig (`Pelvis` is not a descendant of `Hips`) plays a clip with a `Hips` track and no explicit `Pelvis` track, `Pelvis` inherits `Hips`'s track (including mask/shape coding); explicit `Pelvis` tracks continue to override independently.
   - *Test:* `ClipOverrideTests.SplitPelvisRigInheritsHipsClipTrackWhenClipHasNoPelvisTrackAndHonorsExplicitPelvisTrack`.

2. **`BindDetachedBodyBranches` used game-unit tolerance in shown-skeleton space & lacked decoy/under-Hips/scale-ratio tests — FIXED (`75a9bbf2d`)**
   - *Cause:* `colocTol = math.max(eps * 10f, 0.05f)` compared game-unit `eps * 10` (`0.14`) against `gPos` in shown-skeleton units (14 cm on a metre-scale `alignScale = 10` glTF rig — wider than the hip-to-thigh offset). Also only the direct child of `cog` was checked rather than strict ancestors on `cog -> limb`.
   - *Fix:* Scaled `colocTol` by `1 / alignScale` into shown-skeleton space and walked strict ancestors on `cog -> limb` (never touching unrelated weapon/cloth decoy siblings under `cog`).
   - *Tests:*
     - `RetargetTests.SplitPelvisWithDifferentLegRatioKeepsPelvisScaledWithHips` (1.25× shown rig — closes the mutation gap below);
     - `RetargetTests.PelvisUnderHipsDoesNotPinOrDoubleLegs` (verifies `PositionFromGame == 0` when `Pelvis` sits under `Hips`, no pinning, no doubling, independent pelvis yaw preserved);
     - `RetargetTests.BindDetachedBodyBranchesIgnoresDecoyWeaponOrClothRootsAtCog` (tests both `alignScale = 1` and `alignScale = 10` with decoy weapon and cloth roots co-located at `COG`).

3. **Mutation gap on `Pelvis.PositionScale = 1f` — CAUGHT & CLOSED (`75a9bbf2d`)**
   - *Before our test:* Temporarily mutating `RetargetRig.cs` to set `bones[pelvisBone].PositionScale = 1f` instead of `hipsRatio` passed all 23 existing `RetargetTests` (because `BuildSplitPelvisPair` had a 1:1 leg scale).
   - *After adding `SplitPelvisWithDifferentLegRatioKeepsPelvisScaledWithHips`:* Re-running the exact same `PositionScale = 1f` mutation failed loudly (`Expected: 1.25f +/- 1e-5f, But was: 1.0f`). Restored and re-verified green.

4. **Extended `--md-low-hp` verification (`2a6f49ae5`, `152d69c4b`)**
   - Added opt-in `--md-extra-poses`, `--md-victory`, and intra-update `Pelvis` blend telemetry in `ModelDetailSelfTest.cs` to directly capture attack, full-to-low transition, KO, and 3D victory poses plus verify smooth drawn-moment blending on live runs.

---

## Visual Verification

Inspected the implementer's `contact-sheet.png`, `before-shots/`, `after-shots/`, `before-lowhp-60fps.mp4`, `after-lowhp-60fps.mp4`, and the owner's original bug report screenshot, then captured fresh live shots on `x-boss --headless` for both standard FFX-2 models (`x2_c001`, `x2_c026`) and HD field models (`x2_c201`, `x2_c202` via `--high-detail-field-models=on` and `--x2-proto=c002:x2_c201,c007:x2_c202`):

- **Full-HP idle, low-HP kneel / W-sit, and full → low transition:** `c002 -> x2_c001`/`x2_c201` holds exact rest hip-to-leg distance (`1.704 / 1.703 u`) across full-HP idle (`0x21048`), transition, and low-HP kneel (`0x210ab`); `c007 -> x2_c026`/`x2_c202` holds exact rest (`1.653 / 1.652 u`) across full-HP crouch (`0x71000`), transition (`0x71014`/`0x710c5`), and low-HP W-sit (`0x710c7`).
- **Attack, victory, KO, and Stone status:**
  - Attack (`0x210bd`): `review-shots/rev-attack-x2-c002-body.png` (`x2_c001`) and `review-shots/rev-hd-btl-attack-x2-c002-body.png` (`x2_c201`) — `hipsToL=1.704 hipsToR=1.703`.
  - Victory (`0x210d2`, `0x710e1`): `review-shots/rev-vic3d-victory-x2-c002-body.png`, `review-shots/rev-vic3d-victory-x2-c007-body.png` — `1.704/1.703` and `1.653/1.652`.
  - KO (`0x71024`): `review-shots/rev-ko-x2-c007-body.png` (`x2_c026`, `1.658/1.655`) and `review-shots/rev-hd-btl-ko-x2-c007-body.png` (`x2_c202`, `1.655/1.651`) — grounded flat with connected waist/shorts/boots.
  - Stone status (`--selftest-petrify=party --devsave=45 --battle=30,0,4`): `review-shots/petrify-party-closeup-remastered.png` (`x2_c001`, PASS, `peakWeight=1.00`, `midRamp=True`) — crisp waist/belt/skirt stone wrapping.
  - HD field room (`devsave=105`, `--high-detail-field-models=on`): `review-shots/rev-hd-on-full.png` (`x2_c201`, `x2_c202`, `c101`, `c105`, `c106` all clean, `followers=0`).
- **Waist skinning (Yuna's skirt & shorts, Rikku's shorts):** Zero stretched or inverted waist skinning in any inspected pose on either standard or HD FFX-2 models.
- **Smoothness (no 30 Hz stepping):** Live 120-frame 60 fps clip logged `frames=120 skipped=0 intraUpdateFrames=85 intraUpdateBlended=82` (96.5% intra-update `Pelvis` interpolation between 30 Hz game updates).

---

## Class-Wide Rig Census & Cache Regeneration

Diffed all **860** `.rig.json` files (856 FFX archive models + 4 FFX-2 models) between pre-B316 (`format: 2`) and post-B316 (`format: 3`):

- **Rigs that gained `Pelvis`:** **302** of 312 `person` rigs (29 `c*` party/costumes, 221 `n*` NPCs, 35 `k*` shared skeletons, 13 `m*` humanoid monsters, 4 `x2_*` FFX-2 models; 0 aeons `s*`, 0 creatures, 0 props).
  - The 10 unchanged `person` rigs are unified-pelvis rigs whose legs already descend from `Hips`: `c008`, `c044`, `c108`, `c122`, `c908`, `c922`, `m124` (Seymour family) and `n048`, `n142`, `n218`.
  - All 302 split-pelvis rigs have `Pelvis` co-located with `Hips` at COG in bind pose (`0` rigs > `0.05 u`).
- **Rigs whose labels changed besides adding `Pelvis`:** **1 rig only** — `x2_c202` (`Hips`: `e5 → e34`, moving `Hips` onto the upper spine branch while `e5` becomes `Pelvis`). Every other bone, chain, socket, kind, source, and alignment across all 860 models is byte-identical.
- **Stand-in figure (`StandInHumanoid`):** Unified pelvis (`Hips` root, no `Pelvis`), completely unaffected.
- **Unity census tests (real game cache):**
  - `RigMapTests.EveryShippedRigMapLoadsAndPassesItsChecks`: **PASS** (`856 maps, person 308, creature 358, prop 190; party+NPC people 259; eyelid chains on 23; failures 0`).
  - `ModelDetailCensusTests` (all 8 `c001..c008 → c101..c108` pairs): **3/3 PASS** (`c001..c007` matcherOnly=23 with `Pelvis`, `c008` matcherOnly=22 unified).
- **Format 2 → 3 cache regeneration:** Pre-populated a cache with format-7 `.glb` + stale format-2 `.rig.json` for `c002`, `x2_c001`, `x2_c202` and ran `import_character`: `.glb` mtimes were untouched (no re-import) while all three `.rig.json` files regenerated atomically from format 2 to format 3 (`hasPelvis=True`); `RigMap.Parse` cleanly refuses stale format-2 JSON with no crash.

---

## Cost Re-Measurement (Swap On, `x-boss --headless`, 1280×720 Remastered Vulkan)

Command: `--devsave=105 --battle=34,0,0 --party=01060200030405ff --x2-yuna --x2-rikku --bench=battle --bench-seconds=10` (twice each way; BEFORE measured with `Pelvis` and `BindDetachedBodyBranches` disabled to reproduce exact pre-B316 `22 bones, followers=5/1`, AFTER on `23 bones, followers=0/0`):

| Run | Frames | Box load 1m | Main work mean / p95 / p99 | Render mean / p95 | `probe/pose/retarget` mean / p95 | `probe/pose/actors_total` mean / p95 | GC alloc / frame |
|---|---:|---:|---:|---:|---:|---:|---:|
| BEFORE #1 | 2504 | 11.6→14.9 | 3.87 / 5.57 / 6.93 ms | 0.83 / 1.13 ms | 0.032 / 0.054 ms | 0.296 / 0.445 ms | 1.07 KB |
| BEFORE #2 | 2670 | 11.6→14.9 | 3.61 / 5.59 / 7.13 ms | 0.78 / 1.12 ms | 0.031 / 0.054 ms | 0.277 / 0.443 ms | 1.04 KB |
| AFTER #1 | 2538 | 18.3→17.6 | 3.82 / 5.17 / 5.98 ms | 0.82 / 1.07 ms | 0.030 / 0.048 ms | 0.287 / 0.435 ms | 1.05 KB |
| AFTER #2 | 2570 | 21.9→20.6 | 3.76 / 5.18 / 6.14 ms | 0.81 / 1.07 ms | 0.029 / 0.045 ms | 0.281 / 0.417 ms | 1.00 KB |

*Conclusion:* The report's `6.72 → 7.68 ms` p95 uptick was box-load noise (verified directly when two extra BEFORE runs taken during a box load spike to 29–32 hit `7.5 / 12.4 ms`). Under comparable load, AFTER is slightly faster (`probe/pose/retarget` `0.032/0.054 → 0.030/0.047 ms`, main work p95 `5.58 → 5.18 ms`, because eliminating the 6 detached helper followers skips the `RetargetJob` follower pass) and allocations did not grow (`1.06 → 1.03 KB/frame`).

---

## Checks (on `7b42184a4`)

- `tools/native.sh clippy`: **PASS** (0 warnings).
- `tools/native.sh test linux`: **PASS** (`ffx-import` 71/71, `ffx-unity-core`, `ffx-state-cs`; **0 game-gated tests skipped**).
- `tools/native.sh build linux && tools/native.sh install-unity linux`: **PASS** (`libffx_unity_core.so` installed at `7b42184a4`).
- `tools/unity.sh check`: **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "X2|ModelDetail|Anim|BattleModel|Retarget|RigMap|Cloth|ClipOverride"`: **PASS** (`253 total, 245 passed, 0 failed, 8 skipped` game-cache tests; separately ran all 4 census tests with real game cache: **4/4 PASS**).
- `tools/unity.sh build linux64` + `xleft.sh sync`: **PASS** (0 errors).
- Live on `x-boss --headless` (`7b42184a4`):
  - `--md-low-hp`: **PASS** (0 log-scan errors).
  - `--md-victory`: **PASS** (0 log-scan errors).
  - `--selftest-model-detail` (FFX-2 ON): **PASS** (0 log-scan errors).
  - `--selftest-model-detail` (FFX-2 OFF): **PASS** (0 log-scan errors).
  - `--selftest-petrify=party` (FFX-2 ON): **PASS** (0 log-scan errors).
- Live on `x-left` (`7b42184a4`): `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-low-hp-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS exact** (`7`: `matched=True mean=9.18`, `15`: `matched=True mean=6.891`, `27`: `matched=True mean=6.681`).
- `python3 -I tools/check-privacy.py`: **PASS** (`privacy: clean`).
- Box cleanup: `x-left clean --all` (removed 293M), `x-boss clean --all` (removed 671M).
- Scratch files kept in `.scratch/x2-low-hp/`: implementer's `contact-sheet.png`, `before-shots/`, `after-shots/`, `before-lowhp-60fps.mp4`, `after-lowhp-60fps.mp4`, plus review captures in `review-shots/` (not committed to git).

---

## Follow-ups

- In Yuna's deep kneeling low-HP pose (`0x210ab`), her back-mounted braid (`Cloth.0`) still drapes forward across her shoulder/chest when her torso pitches far forward — separate `ClothChainDriver` gravity-drape side-preservation edge case, not skeletal retargeting.

---

## Owner Check

try in next build: enable FFX-2 Yuna and Rikku (`Settings › Graphics › Character models`), enter a battle, drop both below 50% HP into their kneeling/W-sit low-HP stances, and verify that hips, legs, Yuna's half-skirt, and Rikku's shorts stay grounded and move smoothly across full-HP idle, low-HP kneel/W-sit, attacks, KO, Stone status, and victory poses (and in HD field rooms).
