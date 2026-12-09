ready 596bfb36

# B169 anim-drawn-moment (animation layer lane 5): report

Branch `lane/anim-drawn-moment`, base `ffxu-dev` `185ff896`, merged `ffxu-dev` `60c8f31f`. Commits:
- `58705cf3` Burst decode, fast sockets, cuts/hokan, smoothness diagnostics, tests
- `a5e5e11e` adversarial code review fixes + spherical aim & slerp at large ×4 turns
- `1471c750`, `596bfb36` merges of `ffxu-dev` (`status-page`, `water-edges`, `BACKLOG`)

## What was built

- **Burst element decode (`Runtime/Animation/RetargetJob.cs`, `Runtime/PoseJobs.cs`):** moved game-element decoding off the main thread into `DecodeRetargetElementsJob` (Burst `IJobParallelFor`), writing directly into persistent double-buffered native arrays (`_retargetElemBuf0`/`Buf1`) chained into `RetargetJob` via `JobHandle`. Between-update frames do zero decodes and zero copies; consecutive updates flip `PresentInBuf1` (past reuse); roster rebuilds preserve element buffers via `_rosterRetarget[a]`. Classic allocates no retarget buffers and schedules no jobs.
- **Drawn-moment smoothness at speed (`RetargetJob.cs`, `PoseJobs.cs`):** kept retarget sampling locked to `GameStateView`'s `(Previous, Current, Alpha, Span)` pair (same one-update lag as root, camera, classic props). Added spherical aim interpolation in `RetargetJob.AimDirection` when a limb swings >26° in one update (preventing chord-collapse whip at ×4 when 9 ticks fold into one update) and `SlerpLikeUnity` in `RetargetJob.Blend` (nlerp for `|dot| >= 0.95`, slerp for `|dot| < 0.95`, matching `NativePose.SlerpLikeUnity`) for constant angular speed at large turns.
- **Cuts & hokan at speed (`RetargetRig.cs`, `GameStateView.cs`, `StateView3D.cs`):** `RetargetState.Blends` snaps on `MotionHokan <= 1` (0 and 1 are both 1/1 snaps per B157), clip-span cuts with `MotionHokan <= 1`, and appearing from alpha 0 / zero-size world, while blending `MotionHokan > 1` smoothly at every speed. `GameStateView.IsCut` also catches `World.Battle` flips at every `Span`. `BoneDriver.Invalidate` resets `RetargetState` decode state across room pools/warps.
- **Fast socket placement (`RetargetRig.cs`, `StateView3D.cs`, `PoseJobs.cs`):** `MappedFrame` reads Burst job globals (`TryReadRetargetGlobal`, zero bone Transform reads); unmapped attach points cache their character-space relation per update (`ViaCache`, reusing `Cur -> Prev` on consecutive updates, zero `Matrix4x4.inverse`); `PlaceOnSockets` evaluates current-update grip at `t=1.0` on motion cuts or prop warps so held weapons stay locked to the stand-in hand.
- **Diagnostics & docs (`RetargetReport.cs`, `GameFramesTest.cs`, `StateView3D.cs`, `docs/dev-tools.md`):** `RetargetSmoothness` per-drawn-frame checker in `--selftest-game-frames`; zero-closure `ReportRetarget` with `maxSlerp` and `slerp-peak` logging. Stayed in C#/Burst because Lua never runs per bone/frame (spec §4.6; `ffxu.anim` belongs to lane 7).

## Checks

- `tools/unity.sh check` (dotnet quick compile): 0 errors.
- `tools/unity.sh test EditMode "Rig|Anim|Retarget|Pose|Camera|GroundShadow|Blink|Ragdoll|Motion|UpdateCursor"`: **236 passed, 0 failed, 1 skipped** (`RetargetTests`: 20/20 passed).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Smoothness (`--anim-standin=all`, `--selftest-game-frames`, `a5e5e11e`)

Uncontended runs on `x-boss` (headless, exact 60/90/120/144 fps pacing) across all 16 field + battle cases (`devsave 7` walking Luca, `devsave 12` battle `34,0,0`) recorded **0 repeats, 0 backwards, 0 jumps** over **23,584 moving actor-frames**:

| Case | Drawn fps | Moving | Rep | Clamp | Back | Jump | Worst excess | Worst frame (`drawn` / `game`) |
|---|---:|---:|---:|---:|---:|---:|---:|---|
| `save7-x1-fps60` | 60.3 | 1064 | 0 | 0 | 0 | 0 | 0.017° | f=56 `n172/Chest` (0.02° / 0.00°) |
| `save7-x2-fps60` | 60.3 | 1075 | 0 | 0 | 0 | 0 | 0.055° | f=60 `n172/Chest` (10.67° / 10.61°) |
| `save7-x4-fps60` | 60.3 | 1077 | 0 | 0 | 0 | 0 | 0.053° | f=170 `c001/Chest` (11.85° / 11.79°) |
| `save7-x1-fps90` | 90.2 | 1608 | 0 | 0 | 0 | 0 | 0.022° | f=225 `n172/Chest` (3.62° / 3.60°) |
| `save7-x4-fps90` | 90.2 | 1611 | 0 | 0 | 0 | 0 | 0.052° | f=21 `c001/Chest` (11.12° / 11.07°) |
| `save7-x1-fps120` | 120.1 | 2142 | 0 | 0 | 0 | 0 | 0.022° | f=171 `n173/Chest` (0.02° / 0.00°) |
| `save7-x4-fps120` | 120.2 | 2150 | 0 | 0 | 0 | 0 | 0.043° | f=334 `n172/Chest` (11.61° / 11.56°) |
| `save7-x1-fps144` | 144.1 | 2581 | 0 | 0 | 0 | 0 | 0.034° | f=149 `n175/Chest` (0.50° / 0.47°) |
| `save7-x2-fps144` | 144.2 | 2584 | 0 | 0 | 0 | 0 | 0.016° | f=25 `n173/Chest` (0.02° / 0.00°) |
| `save7-x4-fps144` | 144.1 | 2580 | 0 | 0 | 0 | 0 | 0.044° | f=291 `n173/Chest` (7.41° / 7.36°) |
| `save12b-x1-fps60` | 60.2 | 626 | 0 | 0 | 0 | 0 | 0.116° | f=219 `c001/Chest` (3.52° / 3.40°) |
| `save12b-x2-fps60` | 60.2 | 644 | 0 | 0 | 0 | 0 | 0.703° | f=223 `c002/Chest` (5.92° / 5.21°) |
| `save12b-x4-fps60` | 60.2 | 298 | 0 | 8 | 0 | 0 | 0.468° | f=14 `c002/Chest` (8.48° / 8.01°) |
| `save12b-x1-fps144` | 143.0 | 1504 | 0 | 0 | 0 | 0 | 0.059° | f=523 `c001/Chest` (1.68° / 1.62°) |
| `save12b-x2-fps144` | 140.4 | 1491 | 0 | 20 | 0 | 0 | 0.315° | f=434 `c002/Chest` (7.24° / 6.92°) |
| `save12b-x4-fps144` | 144.1 | 549 | 0 | 1 | 0 | 0 | 0.000° | f=286 `c001/LeftShoulder` (0.08° / 0.08°) |

- **Before (`185ff896`, `smooth-before/`) vs after (`a5e5e11e`):** `185ff896` (pre-spherical-aim / pre-`SlerpLikeUnity`, before `RetargetSmoothness` existed) had `boneStill = 115–191` matching `rootStill` on field ×4; first after-build (`58705cf3`, linear aim chord + plain nlerp) exposed **8–19 jump frames/case** with `21–33°` worst excess on ×4 when a single 9-tick update swung a limb >100° and linear chord interpolation collapsed near `Alpha = 0.5`. Adding spherical aim interpolation + `SlerpLikeUnity` in `a5e5e11e` dropped jumps to **0** and worst excess to **0.016°–0.055°** (field) / **0.000°–0.703°** (battle).
- **Windowed `x-left` (`live-final/field-smooth/player.log`, under shared-box GPU load at 30–82 fps):** **0 repeats, 0 backwards** across all 10 field cases (0–1 jumps when host updates spiked past 100 ms); `alphaClamped` rose in lockstep with `rootStill` / camera still.

## Cuts at speed (`--anim-standin=all`, x-boss headless, `a5e5e11e`)

- **Room warp (`--selftest-room-warp`, devsave 7 → map 17 → map 104):**
  - ×1: **PASS** (warped 70→17 walked 7.2 u, →104 walked 27.7 u; `f099` placed on `n050` `Weapon.R` socket; room 3 refused).
  - ×4: **PASS** (warped 70→17 walked 62.7 u, →104 walked 129.4 u; `f099` placed on `n050` `Weapon.R` socket; room 3 refused).
- **Battle start and end (`--selftest-results-load-flash`, devsave 7 `--battle=6,0,0`, 2 battles at ×1 and ×4):**
  - **PASS** (`2/2 battles`, `#1 x1` and `#2 x4`, 0 flash frames; `w002`/`w041`/`w066` placed on `Weapon.R`/`Item.L` sockets across transitions).
- **Motion change with hokan (`--selftest-motion-blend`, devsave 7 stand → walk → run → stand):**
  - ×1: **PASS** (leader `motions=3 changes=7 max_hokan=4 blends_checked=7`, live `u97:new h=1 s=0` snapped and `h=4` blended; NPC `h=4` blended).
  - ×4: **PASS** (leader `motions=3 changes=7 max_hokan=4 blends_checked=7`, live `u107:new h=1 s=0` snapped and `h=4` blended; NPC `h=4` blended).

## Identity and explanation of B168 NPC n175/n176 peaks

- **Independent-reference EditMode test (`AnIdentityRigMatchesIndependentSlerpReferenceAtSmallAngles`):** compares `PoseBatch` + `DecodeRetargetElementsJob` + `RetargetJob` against an independent `Matrix4x4` + `Quaternion.Slerp` reference (never calling `RetargetRig.Decode` or `RetargetJob.Blend`) using exact double-precision `4*atan2` angle: worst **0.00002°** (< 0.05°), worst distance **0.0000025 u**.
- **Explanation of B168's single-frame 0.48° / 0.52° peaks on NPCs n175/n176 (devsave 7):** live `slerp-peak` diagnostics on commit `58705cf3` (plain nlerp) recorded `nlerpErr = 0.0000°` on every character, proving no retarget bug. The peaks came from comparing B168's plain `nlerp` against `Quaternion.Slerp` on single-update large bone rotations within the same motion: `n175` `SkeletonNode_29` (`mot=0x60041023`, `step=82.27°`), `n176` `SkeletonNode_2` (`mot=0x60041023`, `step=71.89°`, `slerpDiff=0.42°–0.48°`), and `n174` `SkeletonNode_12` (`mot=0x60041021`, `step=158.69°`, `slerpDiff=3.38°–8.09°`). Switching `RetargetJob.Blend` to `SlerpLikeUnity` (`|dot| < 0.95` -> `math.slerp`) eliminates these peaks while keeping exact nlerp on all normal `< 36°` steps.
- **Live `--rig-seam=identity` (devsave 7, Remastered, `a5e5e11e`, 362 frames, 138,646 bone checks):** `c001`, `f002`, `n172`–`n176` all **max 0.0000°**, **mean 0.0000°**, **maxSlerp 0.0000°**, **maxDist ≤ 0.00005** (budget `< 0.05°`); `retarget: moving=2146 repeats=0 alphaClamped=0 backwards=0 jumps=0 worstExcess=0.000deg`.

## Classic exact

- `tools/xleft.sh sweep 7 15 27`: **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255 — save `7` mean `9.32`, save `15` mean `6.897`, save `27` mean `6.667` (median `6.897` / worst `9.320`, 0–255). Classic allocates no retarget buffers and schedules no retarget jobs.

## Cost (`x-left --exclusive`, 1861×1024, Vulkan, RX 5700 XT)

All four before (`185ff896`) and four after (`a5e5e11e`) runs were clean exclusive captures (other GPU processes 0.5–0.6% avg / 1.2–1.4% max, shader clock 800–895 MHz, box CPU 24–27% avg):

| Scene / mode | Run | FPS | Main work (ms, mean / p95 / p99) | Render thread (ms, mean / p95 / p99) | GPU (ms, mean / p95 / p99) | GC (KB/f) | `actors_total` (mean / p99) | `retarget.pack` (mean / p99) |
|---|---|---:|---:|---:|---:|---:|---:|---:|
| `luca` Classic | before | 384.7 | 2.426 / 3.741 / 4.275 | 0.588 / 0.797 / 0.881 | 1.228 / 1.310 / 1.323 | 9.809 | 0.1748 / 0.4713 | — |
| `luca` Classic | after | 385.5 | 2.435 / 3.743 / 4.318 | 0.574 / 0.792 / 0.876 | 1.223 / 1.309 / 1.327 | 9.786 | 0.1776 / 0.4665 | — |
| `luca` stand-in | before | 461.8 | 2.030 / 3.449 / 3.809 | 0.540 / 0.756 / 0.831 | 1.278 / 1.397 / 1.412 | 8.283 | 0.2221 / 0.6731 | 0.0414 / 0.4299 |
| `luca` stand-in | after | **464.2** | **2.007 / 3.184 / 3.618** | 0.547 / 0.779 / 0.862 | 1.279 / 1.401 / 1.417 | 8.278 | **0.1858 / 0.3445** | **0.0096 / 0.0618** |
| `battle` Classic | before | 311.2 | 2.850 / 4.332 / 4.668 | 0.961 / 1.294 / 1.454 | 1.476 / 1.519 / 1.537 | 0.863 | 0.1699 / 0.3460 | — |
| `battle` Classic | after | 311.8 | 2.844 / 4.261 / 4.682 | 0.958 / 1.258 / 1.349 | 1.464 / 1.505 / 1.521 | 1.211 | 0.1672 / 0.3365 | — |
| `battle` stand-in | before | 376.5 | 2.413 / 3.364 / 3.889 | 0.749 / 1.036 / 1.211 | 1.426 / 1.464 / 1.479 | 0.851 | 0.2555 / 0.4466 | 0.0145 / 0.1372 |
| `battle` stand-in | after | **385.1** | **2.369 / 3.161 / 3.632** | **0.737 / 1.013 / 1.123** | **1.422 / 1.458 / 1.472** | 0.887 | **0.1927 / 0.3041** | **0.0036 / 0.0203** |

Key wins against the §4.8 budget (+0.25 ms mean, +0.50 ms p99, 0 B GC vs Classic):
- **Burst element decode:** `retarget.pack` p99 dropped **86%** on Luca (**0.4299 → 0.0618 ms**, update-frame p99 `0.4831 → 0.1021 ms`) and **85%** on battle (**0.1372 → 0.0203 ms**, update-frame p99 `0.1796 → 0.0321 ms`). `probe/pose/retarget` p99 dropped `0.4792 → 0.1391 ms` (Luca) and `0.1566 → 0.0518 ms` (battle).
- **Fast socket placement:** on battle (multiple held weapons), `actors_total` between-update mean dropped **0.2452 → 0.1876 ms (-57.6 µs/frame)** and overall `actors_total` p99 dropped **0.4466 → 0.3041 ms** (now lower than Classic's `0.3365 ms`).
- **Stand-in vs Classic (after):** main work is **−0.428 ms mean / −0.700 ms p99** on Luca and **−0.475 ms mean / −1.050 ms p99** on battle; 0 B retarget GC/frame. Classic schedules no retarget markers and keeps identical timings (`luca` 385.5 vs 384.7 fps; `battle` 311.8 vs 311.2 fps).
- **After `GPU during the run` lines:**
  - `luca-classic`: `others 0.5% on average, 1.2% at most, over 24 samples; GPU busy 40%; shader 800-805 MHz; box CPU busy 24% avg, 36% max`
  - `luca-standin`: `others 0.6% on average, 1.2% at most, over 24 samples; GPU busy 44%; shader 800-805 MHz; box CPU busy 24% avg, 36% max`
  - `battle-classic`: `others 0.6% on average, 1.3% at most, over 11 samples; GPU busy 33%; shader 800-800 MHz; box CPU busy 25% avg, 38% max`
  - `battle-standin`: `others 0.6% on average, 1.3% at most, over 11 samples; GPU busy 41%; shader 800-800 MHz; box CPU busy 26% avg, 38% max`

## Clips and left in `.scratch/anim-drawn-moment/`

- `clips/save7-x1-fps60.mp4` (5.0M), `clips/save7-x4-fps60.mp4` (9.0M), `clips/save12b-x1-fps60.mp4` (2.7M), `clips/save12b-x4-fps60.mp4` (3.8M): 60 fps H.264 (`1280×720`, 4.0 s / 240 frames, raw frames removed), plus visually verified stills `clips/still-field-x4.jpg` and `clips/still-battle-x4.jpg`.
- `bench-before/` (`185ff896`) and `bench-after/` (`a5e5e11e`): exclusive cost-bench JSONs and logs.
- `smooth-before/` (`185ff896`) and `live-final/` (`a5e5e11e`): field (`field-smooth-xb`, `field-smooth`), battle (`battle-smooth-xb`, `battle-144-x1`, `battle-144-x2`), and live identity (`id7-xboss`) logs.
- `cuts-final/` (`a5e5e11e`): `warp-x1`, `warp-x4`, `hokan-x1`, `hokan-x4`, `battle-start-end` logs.
- `id7-plain-nlerp.log` (`58705cf3` `slerp-peak` evidence), `sweep.log` (`tools/xleft.sh sweep 7 15 27`), `test-merged.log` (EditMode tests).
- Run folders on `x-left` and `x-boss` cleaned (`tools/xleft.sh clean --all`).

## Follow-ups for lanes 6–8

1. **Unmapped helpers (tail, hair, cloth chains):** still at rest on the stand-in; lanes 6/8 should drive them from nearest mapped bones or cloth.
2. **NPC and battle foot slide:** unchanged from B168's baseline (leg-length hips); IK foot planting belongs to lane 7.
3. **Host update cadence at ×2/×4:** when a slow update pushes `update_ms` above the smoothed EMA interval (`snapshots.rs`), `Alpha` clamps at `1.0` for 1+ drawn frames in lockstep across camera, character roots, and retargeted bones (`alphaClamped`). Keep locked to `Alpha`; improving host update pacing is outside the animation layer.
4. **Socket placement with non-direct `BodyOverride` (ragdoll return):** `MappedFrame` reads pre-override job globals; lane 8 (ragdoll reader migration) should blend overrides before socket reads if a ragdolling replacement holds a prop.
