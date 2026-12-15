ready dd86f4c21

## 1034 — Underwater flora on the dry path in `mtgz07` (Remastered)
- **System & root cause**: `FloraUnderwater` (`Runtime/Look/Flora/FloraUnderwater.cs`) under `FoliageRuntime` drew kelp, seagrass, coral, and motes on `mtgz07`'s dry tunnel (`cave0Shape1`, `y = -117`) because upper pool `water0Shape3` sits overhead at `y = +51.1` separated by solid rock (`cave0Shape5`, `y = -2.5..+36.2`). `WaterSurface.TryWaterAbove` checked only for water above `(x, y, z)` without testing for opaque rock/ceilings in between. Second, `FoliageRuntime` skipped parts taller than 450 u (`MaxSkyPartHeight`) and culled parts when computing `indoorFactor` (breaking `mtgz06`: `ceil=0.05, indoor=0.00`), while `FoliageWindTable` gave `mtgz06`/`mtgz07` `ExposedWind (0.66)` instead of `Indoors (0.04)`, so any `indoorFactor < 0.85` dip flipped `AllowsSeaFlora` true.
- **General fix (C#; Lua skipped because `FloraUnderwater`/`FoliageRuntime` run hot per-triangle/per-frame mesh extraction and GPU instancing)**:
  1. `FloraUnderwater.SolidOccluder`: 2D XZ cell index of opaque non-water map triangles (`|n.y| >= 0.05`, clipped to water XZ and `< maxWaterY - 1.5 u`) checked via `TryOpenWaterAbove(..., OcclusionClearance = 1.5f)`. Rejects dry surfaces below upper pools even if `--flora-legacy-b295` bypasses the room gate (0 pixel diff on `mtgz07`'s dry path with 23,939 items in the upper pool).
  2. `FoliageRuntime`: removed the `> 450 u` and `!p.Visible` skips in ceiling coverage (still skipping `p.IsSky`).
  3. `FoliageWindTable` + `tools/foliage-census.py`: marked `mtgz06` and `mtgz07` `Indoors (0.04)`. Game's own plants are untouched.
- **Census (85 water rooms; 62 with level water & opaque seabed)**:
  - Room-gate flips: `mtgz06` (`ceil 0.05 -> 0.89`, `indoor 0.00 -> 1.00`, `underwater 24,309 -> 0`, setup `48.1 -> 3.0 ms`), `mtgz07` (`wind 0.66 -> 0.04`, `underwater 24,536 [legacy] -> 0`, setup `1.5 ms`).
  - Occluded dry/covered area removed (`>=5%`, 35 rooms; live verified on changed rooms): `znkd09` (43.4% area; live `560 -> 274`), `swin00` (21.1% area; live `413 -> 390`), `lchb02` (13.5% area; live `815 -> 402`), `mtgz07` (18.3%), `mtgz06` (16.5%), `bjyt02` (68.0%), `ptkl06` (60.7%), `cdsp08` (49.5%), `cdsp07` (41.9%), `genk09` (32.5%), `maca04` (32.4%), `bika00` (30.1%), `slik00` (19.5%), `slik11` (15.7%).
  - Open seabeds preserved (`<5%` removed, 27 rooms): `bsil00` (99.9% kept; live `24,289 -> 24,298`), `bsil01` (99.6%), `mihn02` (100.0%), `kino03` (100.0%), `znkd03`/`znkd07` (100.0%).
- **Pictures** (all visually inspected, Classic & Remastered, under `.scratch/gagazet-trial/pics/`):
  - `mtgz07-c1034-{before,after}-{classic,remastered}.png`, `mtgz07-c1035-{before-remastered,after-remastered,after-classic,after-occluder-only}.png`
  - Changed rooms & control: `{mtgz06,swin00,lchb02,znkd09}-{before,after}.png`, `bsil00-after-control.png`.

## 1035 — Wakka's ring trial in `mtgz07` (game vs drawn angles)
- **Live measurement (`--room-anim-warp=310,3 --room-anim-objects=8..17 --room-anim-fps=60 --room-anim-seconds=4` at ×1 & ×2; 252 frames each; `.scratch/gagazet-trial/rings/x{1,2}-fps60-objects.csv` & `pics/rings-mtgz07-x{1,2}.png`)**:
  - **Outer ring (`obj 8/9`, w5/w6, yaw +1.875°/game-tick, period 192)**: `|drawn - Slerp(prev, cur, alpha)|` mean **0.0034°**, max **0.0089°** (×1); `|drawn - cur|` mean **0.715°**, max **1.773°** (×1) and mean **0.279°**, max **1.852°** (×2) — exact `(1 - alpha)` sub-tick interpolation of one 30 Hz step.
  - **Inner ring (`obj 10/11`, w7/w8, roll `0x002a` +1.250°/game-tick, fixed yaw 0°, period 288)**: `|drawn - Slerp|` mean **0.0025°**, max **0.0050°** (×1); `|drawn - cur|` mean **0.454°**, max **1.182°** (×1) and mean **0.161°**, max **1.235°** (×2).
  - **Center orb (`obj 12`, w9, yaw 40.0°)**: **0.000°** error at ×1 and ×2.
  - **Verdict**: FFXU draws every ring layer accurately (no skipped layer, wrong pivot, wrong axis, or extra smoothing; Classic and Remastered identical). `StateView3D.ObjectMatrix` is exact `Mirror * M * Mirror`.
- **Why bounces happen with nothing visibly obstructing the inner ring (both looks & original game)**:
  1. `mtgz0700.ebp` `w22` checks only `(v2[2] & 0x40) && (v2[2] & 0x80)` after wind-up + flight (~30–45 game frames, shifting the inner ring ~37–56°). While outer bit `0x80` (`yaw ∈ [25..55°] ∪ [205..235°]`) matches the 3D gap (`[20..60°] ∪ [200..240°]` along throw yaw 39.9°), inner `obj 10/11` spins at fixed `yaw = 0°` (not `40°`) with narrow arcs that leave the center orb visually unobstructed for **280°/360°**, whereas `w7` sets `0x40` for only **120°/360°** (`roll ∈ [330..30°] ∪ [150..210°]`) — **160°/360° (44% of each turn)** looks clear yet bounces.
  2. Bug 1034's kelp previously also obscured the lower rings in Remastered.

## Cost (`mtgz07`, `x-left --exclusive`, 1861×1024 uncapped, 3 s ×2 rounds)
- **Before** (`--flora-legacy-b295`, 24,536 underwater items, `.scratch/gagazet-trial/cost-before-mtgz07.log`):
  - `GPU during the run: others 0.5% on average, 1.2% at most (10:13:53 gnome-shell:1.2), over 26 samples; GPU busy 54% on average; shader clock 805-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 32% at most`
  - `off`: main-work 1.642 ms (p95 2.825), render 0.847 ms (p95 1.062), GPU 1.931 ms (p95 2.944, p99 3.011), n=2110
  - `+underwater`: main-work 1.667 ms (p95 2.823, d+0.027), render 0.880 ms (p95 1.133), GPU 2.018 ms (p95 2.676, p99 3.279, d+0.085), n=2036
- **After** (0 underwater items, `.scratch/gagazet-trial/cost-after-mtgz07.log`):
  - `GPU during the run: others 0.5% on average, 1.0% at most (10:17:23 gnome-shell:1.0), over 24 samples; GPU busy 56% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 30% at most`
  - `off`: main-work 1.631 ms (p95 2.839), render 0.861 ms (p95 1.069), GPU 1.957 ms (p95 2.955, p99 3.011), n=2070
  - `+underwater`: main-work 1.692 ms (p95 2.962, d-0.027), render 0.845 ms (p95 1.062), GPU 1.956 ms (p95 2.937, p99 3.002, d+0.016), n=2094 (-0.062 ms GPU, -0.035 ms render, -0.277 ms p99 GPU).

## Tests, live logs, and checks
- **Fail-first EditMode tests**: `DryFloorBeneathUpperPoolGetsNoUnderwaterFlora` failed red before fix (`Expected: 0, But was: 4207`); `GagazetCavesAreIndoorsWithNoSeaFlora` failed red (`Expected: <= 0.05, But was: 0.66`). Added `GagazetRingObjectMatrixAndInterpolationMatchOuterYawAndInnerRoll`.
- **Checks after final edit**: `tools/unity.sh check` PASS (15 projects, 0 errors); `tools/unity.sh test EditMode "Foliage|Flora|CharacterPoseTests"` **140/140 PASS**; `tools/unity.sh build linux64` PASS (0 errors); `python3 -I tools/check-privacy.py` clean.
- **Live logs**: `.scratch/gagazet-trial/live-after-mtgz07.log` (`exit 0`, 0 errors, `underwater 0`, `wind Indoors`, 0 pixel diff) and `live-after-occluder-only.log` (`exit 0`, 0 errors, 0 pixel diff on dry path under `--flora-legacy-b295`).
- **Sweep (`x-left`)**: `sweep 7 15 27` **3/3 PASS** (`7: mean=9.184`, `15: mean=6.889`, `27: mean=6.681`, 3 exact map/update matches).
- **Cleanup**: Both boxes cleaned (`x-left` 379M, `x-boss` 818M removed). Leftovers kept only under `.scratch/gagazet-trial/` (`pics/`, `rings/`, and the 4 cited `.log` files) plus `.scratch/sweep/`.
