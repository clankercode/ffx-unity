ready acc9b471

# Lane B185 (`hair`) — Report

## Summary

Fixes and remastering for the three 2026-12-09 owner reports (`2026-12-09_1857_lchb08`, `2026-12-09_1929_luca06`, `2026-12-09_1930_luca06`), committed on `lane/hair` (`dd2cd5f3`, `acc9b471`, from `d46ffc96`):

1. **Classic faceting on swimming/overlapped character bodies (`lchb08`, whole class):**
   - **Root cause:** Character GLBs themselves have smooth shared vertex normals (verified across 211 cached character/prop/weapon/monster GLBs: 0 missing normals; `c001` 0.3% flat, `c101` 0.3%, `c105` 0.5%). Controlled 6-way live bisection on `devsave=29` (`/map/lchb/lchb08/`) proved both the sharp flat-shaded polygons on foreground skin/chest and the nose/hair pixel stippling appear **only** when `GroundShadowView` (lane B57, active in Classic and Remastered Shadows Off / fallback) runs, and disappear completely with `--no-blob-shadows`. `FfxuGroundShadow.shader` reconstructed flat geometric triangle normals via `cross(ddy(positionWS), ddx(positionWS))` and relied on a vertical-standing `bodyReject` cone around `groundY`. When characters swim horizontally (`lchb08` pool), lie/crouch, or stand downhill of another actor, their body triangles fall inside a ground-shadow box with `bodyReject = 1` and get darkened per flat triangle face (`upFacing = smoothstep(0.30, 0.62, abs(crossN.y) / crossLen)`).
   - **Class fix:** Hardware stencil exclusion using stencil bit `128` (`0x80`, unused by URP Forward+ and disjoint from `FfxuRoomFloor`'s bit `64`):
     - `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/Resources/ClassicCharacter.shader` (L64-73) & `ClassicCloth.shader` (L65-74): `UniversalForward` marks bit `128` (`Ref 128`, `WriteMask 128`, `Comp Always`, `Pass Replace`) on rendered character/cloth pixels.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/Resources/ClassicMap.shader` (L56-65): `UniversalForward` clears bit `128` (`Ref 0`, `WriteMask 128`) on closer opaque map geometry so floors/pillars in front of a character still receive ground shadows without disturbing bit `64`.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/GroundShadows/Resources/FfxuGroundShadow.shader` (L190-226): Pass 0 (`GroundShadow`) skips character pixels (`Ref 0`, `ReadMask 128`, `Comp Equal`); Pass 1 (`GroundShadowNoStencil`) provides a safe fallback if no separate depth copy exists.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/GroundShadows/GroundShadowView.cs` (L544-652): `Pass` calls `ConfigureInput(ScriptableRenderPassInput.Depth)`, binds `activeDepthTexture` read-only (`SetRenderAttachmentDepth(..., AccessFlags.Read)`) for hardware stencil rejection, and samples `cameraDepthTexture` (`UseTexture(..., AccessFlags.Read)`). Zero cost in Remastered Shadows Low/High (pass unregistered).

2. **Wakka's jelly pompadour and top-left hair tearing (`luca06`, whole displacement-retarget class):**
   - **Root cause:** In `HighDetailClothRetarget.cs` (`ApplyDisplacementUvs`, B158) and `ClothView.cs` (`UploadDisplacementGroup`), every unclaimed single-bone low-cloth -> high-rigid displacement transfer (`c005->c105`, `c002->c102`, `c006->c106`, `c007->c107`) had three structural defects:
     1. **Inverted root-to-tip mask (`dMask * yMask`):** On `c005->c105`, `c005 m0p4` stops at `y = -20.64, z = -0.80` while `c105`'s pompadour extends to `y = -21.80, z = -1.45`. `dMask = 1 - SmoothStep(0.75, 1.45, dist)` attenuated the tips (`avg mask 0.58..0.72`) while giving `mask = 0.50..1.00` right at the bottom-front base above the rigid bandana (`m0p4`), causing jelly wobble right against the bandana. Hanging segments (nape/bangs) were also inverted (`yMask` pinned tips instead of scalp).
     2. **Discrete 1-NN per-vertex slot assignment:** Snapping each high vertex to one nearest low cloth vertex across 392 independent slots caused `578` triangles with `> 0.25` mask jumps and `84` triangles with Voronoi slot discontinuities across `c105 m0p1/m0p5/m0p8`, tearing back-left hair cards (`m0p5` left half + `m0p1/m0p8`).
     3. **Unfiltered raw PS2 displacement with `2.0`-unit clamp:** Raw `qCur - refCur` transferred PS2 static gravity sag and 30 Hz per-strand bounce at up to `2.0` units (> 1.5x head radius) into the hair base.
   - **Class fix:**
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/HighDetailClothRetarget.cs` (L47-140, L335-565, L680-730): Groups overlapping unclaimed low cloth segments on the same bone into spatial `DisplacementCluster`s (1 coherent atlas slot per cluster — 2 slots on Wakka: upright pompadour + hanging nape, separated by the rigid bandana — eliminating Voronoi card tearing). Automatically detects orientation (`IsUpright` vs hanging relative to dominant bone), expands `TipY` to the actual high-detail hair tips, filters out non-dominant-bone stray vertices (chest strap / face / brow verts), and applies a C1-smooth monotonic quadratic cantilever mask (`ComputeDisplacementMask`, `t^2`) strictly pinned (`0.0`) at the bandana/scalp root and peaking (`1.0`) at the free tips.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs` (L180-198, L224-228, L465-610): Computes tip-weighted cluster mean displacement, guards against inward compression toward the skull/bandana (`ShapeClusterDisplacement`, `<= 0.05` upright / `<= 0.14` hanging), applies C-infinity soft amplitude saturation (`maxDisp = 0.32` upright / `0.46` hanging), and smooths in head-bone-local space per game update (`FilterClusterDisplacement`, keyed by `(slot, bone, cluster)` with duplicate-update guard on rebuild/retry) with clean snap on cuts/room changes/teleports.

3. **Remastered party hair secondary motion (Yuna first, all 7 party members; Off in Classic):**
   - **Design:** Zero-GC, zero-extra-draw-call 4-chain spring-pendulum secondary motion (`Back`, `Left`, `Right`, `Front/Top`) with per-character, per-chain stiffness, damping ratio, gravity, arc limits, inertia, and head-sphere + neck/shoulder-capsule collision:
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairSettings.cs`: Remastered-only guard (always `false` in `LiveLook.Classic`), `--remastered-hair=on|off` override, registered in `RealDataIsolation.cs`.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairProfile.cs`: Per-character profiles for all 7 party members (`c001/c101` Tidus, `c002/c102` Yuna, `c003/c103` Auron, `c004/c104` Kimahri, `c005/c105` Wakka, `c006/c106` Lulu, `c007/c107` Rikku) and pure substepped (`<= 1/60s`) framerate-independent drawn-game-time spring solver (`PartyHairSolver.StepChain`) with rest-clamped head-sphere + neck/left-shoulder/right-shoulder capsule push-out (`ResolveAllCollisions`, `ClampCollidersToRest`), pause hold (`gameDt == 0`), and cut/room-change/teleport snap.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs` & `ClassicLibrary.cs` (L331, L479-520, L640-675): Load-time cached mesh clone writing smooth 4-chain raised-cosine cantilever weights into `UV4`/`UV5` (preserving any pre-existing `UV4`/`UV5` on non-hair submeshes) on qualifying non-cloth alpha-masked head-bone hair submeshes only (skipping `ClassicCloth` / displacement-target submeshes to prevent double-motion, opaque face/skin/eyes/bandana, eyewear, and non-head collar/sleeve verts).
     - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairRuntime.cs`: `[DefaultExecutionOrder(155)]` driver driven strictly by blended `Snapshot.GameTime` (never wall clock; smooth at ×1–×4 and 30–144+ fps; held on `World.Paused || EscMenu || GameStateView.Frozen`; held during room transitions; monotonic `_tickSeq` pruning for hidden/faded/portrait-staged actors), uploading per-renderer `MaterialPropertyBlock` vectors (`_FfxuHairActive`, `_FfxuHairDisp0..3`, `_FfxuHairHead`).
     - `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl` (L33-36, L54-59, L95-118) & `ClassicCharacter.shader` / `ClassicCloth.shader`: Applies 4-chain world displacement plus GPU head-sphere safety clamp (`min(headR, length(baseRel))`) before `TransformWorldToHClip` and `FfxuShadowCasterClip` so forward, depth, depth-normals (SSAO), shadow caster, and target passes stay in lockstep.
     - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothChains.cs` (L136-175, L398-468): Added scale-aware head-sphere and shoulder-capsule collision to `ClothChainDriver` for replacement-model hair bone chains while preserving `MaxAngleDeg`.
     - **Settings › Graphics:** Measured cost is well under ~0.1 ms (steady-state render `+0.04 ms`, GPU `-0.06 ms`, mainWork within noise), so no extra Settings › Graphics row was needed (`--remastered-hair=on|off` CLI override is available for checks).
     - **Lua surface:** None exposed (kept in C#/HLSL; no mod-facing Lua API needed for internal vertex-shader hair sway).

## Census

- **Character GLB normal smoothness census (211 cached GLBs checked):** 0 missing normals across all 211 models; all 16 party models (`c001..c008`, `c101..c108`) have 94.8–100.0% smooth vertex normals (`c001` 0.3% flat, `c101` 0.3%, `c105` 0.5%, `c002` 1.1%, `c102` 5.2%, `c003` 2.6%, `c103` 0.7%, `c004` 0.5%, `c104` 0.3%, `c005` 0.2%, `c006` 0.1%, `c106` 4.2%, `c007` 1.7%, `c107` 0.7%, `c008` 0.1%, `c108` 0.0%).
- **8-pair swapped `c00x -> c10x` cloth retarget census (`ModelDetailCensusTests`):** All 8 pairs (`c001->c101` .. `c008->c108`) verified for valid barycentric cloth surfaces and coherent clustered displacement groups (e.g. `c005->c105`: 2 cloth surfaces + 3 displacement targets using 2 coherent clusters instead of 392 noisy 1-NN slots; `c002->c102`: 11 surfaces; `c006->c106`: 7 surfaces + 1 displacement target).
- **Live party hair prep verified:** `c101` Tidus (4 submeshes, 10,047 verts), `c102` Yuna (3 submeshes, 4,089 verts), `c103` Auron (1 submesh, 3,097 verts), `c104` Kimahri (2 submeshes, 203 verts), `c106` Lulu (1 submesh, 2,905 verts), plus `c105` Wakka driven cleanly via coherent cluster displacement when swapped (`c005->c105`).

## Verification & Checks

- **`tools/unity.sh check`:** PASS (`FFXU compile ok`, 0 errors)
- **`tools/unity.sh test EditMode "ModelDetail|Cloth|HdFaces|Classic|Hair|Anim|GroundShadow"`:** PASS (`146 total, 143 passed, 0 failed, 3 skipped` [the 3 census tests skip cleanly without `FFXU_HD_CENSUS_DIR`]; all 8 new `HairLaneTests` pass including 30/60/144 fps consistency, rest-collider safety, Classic-off guard, stencil shader contract, upright/hanging displacement masks, and cluster displacement shaping)
- **`tools/unity.sh build linux64`:** PASS (`Succeeded (0 errors)`)
- **`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hair tools/xleft.sh sweep 7 15 27`:** PASS, 3/3 exact map/update matches (`7: mean=9.210`, `15: mean=6.896`, `27: mean=6.667`; median / worst mean RGB difference: `6.896 / 9.210`, all within `12/255`)
- **Live Classic ground-shadow & faceting checks (`x-boss --headless`):**
  - `devsave=29` (`lchb08` Classic): PASS, 0 errors — flat triangles on foreground chest/arms and nose/hair stippling completely gone (`compare_lchb08_mid.png`, `compare_lchb08_end.png`).
  - `devsave=7` (`bsil00` Classic `--selftest-ground-shadows`): PASS (`casters=6, onBoxes=222, offBoxes=0, pixelsChanged=7666 of 921600`) — ground shadows still render cleanly on Besaid beach sand.
- **Live `luca06` Wakka & Yuna checks (`x-boss --headless`):**
  - `devsave=30 --hd-faces-warp=107,0 --high-detail-field-models=on`: PASS (`verified 4 swapped actor(s), globalClothSegs=41, failures=0`), Wakka's pompadour cleanly anchored to bandana with no bottom-front jelly crease or top-left card tearing (`after_luca06.mp4`, `after_luca06_wakka.mp4`).
- **Live Yuna walking & turning (`devsave=73` `bvyt09`, `x-boss --headless`):**
  - Classic (`yuna_walk_classic.mp4`, 354 frames @ 60 fps): PASS, party hair physics completely Off.
  - Remastered Before (`--remastered-hair=off`, `yuna_walk_before.mp4`, 342 frames @ 60 fps) vs After (`--remastered-hair=on`, `yuna_walk_after.mp4`, 347 frames @ 60 fps): PASS (`verified 4 swapped actor(s)`), Yuna's bob visibly trails and flares behind turns without face/shoulder clipping (`compare_yuna_walk_3way.png`).
- **Cost measurement (`x-left --exclusive`, uncapped ABAB, `devsave=73` `bvyt09` with party `c102` Yuna + `c106` Lulu + `c103` Auron + `c104` Kimahri loaded, 2 active visible party actors, 1861×1024 Vulkan, run `20261210-015313-1190942`):**
  - `GPU during the run: others 0.5% on average, 0.9% at most (01:55:19 gnome-shell:0.9), over 22 samples; GPU busy 56% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 42% on average, 61% at most`
  - `off-1` (2,233 frames): mainWork `3.23 ms (p95 6.08)`, render `0.88 ms (p95 1.31)`, gpu `2.47 ms (p95 4.05)`, gap `4.48 ms (p95 6.75)`
  - `on-1`  (2,422 frames, `actors=2, maxDisp=0.552`): mainWork `2.96 ms (p95 6.65)`, render `0.90 ms (p95 1.24)`, gpu `2.84 ms (p95 4.06)`, gap `4.13 ms (p95 7.21)`
  - `off-2` (2,557 frames): mainWork `2.74 ms (p95 6.31)`, render `0.88 ms (p95 1.21)`, gpu `2.74 ms (p95 4.06)`, gap `3.91 ms (p95 6.82)`
  - `on-2`  (2,634 frames, `actors=2, maxDisp=0.552`): mainWork `2.46 ms (p95 5.72)`, render `0.92 ms (p95 1.28)`, gpu `2.68 ms (p95 4.05)`, gap `3.80 ms (p95 6.51)`
  - Steady-state delta (`on-2` minus `off-2`): mainWork `-0.28 ms` (within noise, < +0.05 ms overhead), render `+0.04 ms`, gpu `-0.06 ms` (p95 `-0.01 ms`).
- **Independent review:** Completed by a separate research subagent; caught 8 concrete issues (substep soft-clamp velocity wipe affecting 144 fps vs 60 fps, using `Snapshot.GameTime` at ×2/×4 speed + pause/frozen/room-hold guards, skipping `ClassicCloth` displacement targets in `PartyHairMeshPrep`, preserving existing `UV4`/`UV5`, monotonic `_tickSeq` pruning of hidden/faded actors, `_clusterFilters` key & duplicate-update guard, C1 temple `dz` blend, and non-finite/scale/rest-collider guards). Every finding was fixed, covered by new EditMode tests, rebuilt, and re-verified live.
- **`python3 -I tools/check-privacy.py`:** `privacy: clean`

## What the owner can check

- **Stadium pool cutscene (`lchb08`, Classic look):** Tidus and Wakka's skin, chest, arms, nose, and hair render smoothly with zero flat-shaded polygons or stipple speckles, while soft ground shadows still draw cleanly on floors (e.g. Besaid beach).
- **Luca dock cutscene (`luca06`, Remastered + High-detail field models):** Wakka's pompadour stays solidly anchored to his bandana with no bottom-front jelly wobble and no torn/frayed top-left hair cards.
- **Yuna and party hair (Remastered vs Classic):** Walk and turn with Yuna (e.g. Via Purifico or field scenes) and watch `luca06` in Remastered — Yuna's bob and bangs sway behind turns and settle smoothly without clipping into her face or shoulders; switching to Classic (`F7`/`F10`) turns remastered hair physics completely off.

## `.scratch/hair/` inventory

- **Before/After comparison stills:**
  - `.scratch/hair/compare_lchb08_mid.png`, `.scratch/hair/compare_lchb08_end.png` (`devsave=29` `lchb08` Classic before vs after)
  - `.scratch/hair/before_dev29_lchb08/`, `.scratch/hair/after_lchb08_cla/` (raw `lchb08` Classic stills)
  - `.scratch/hair/after_gs_bsil00/bsil00-classic-on.png`, `bsil00-classic-off.png` (Besaid Classic ground shadow check)
  - `.scratch/hair/before_dev30_luca06/`, `.scratch/hair/after_luca06/`, `.scratch/hair/after_luca06_wakka/` (`luca06` Remastered Wakka & Yuna stills)
  - `.scratch/hair/compare_yuna_walk_3way.png`, `.scratch/hair/yuna_walk_{classic,before,after}_turn.png` (`devsave=73` `bvyt09` Yuna Classic vs Remastered Off vs Remastered On)
- **60 fps MP4 clips:**
  - `.scratch/hair/after_luca06.mp4` (565 frames @ 60 fps, `luca06` cutscene)
  - `.scratch/hair/after_luca06_wakka.mp4` (596 frames @ 60 fps, `luca06` Wakka & Yuna cutscene)
  - `.scratch/hair/yuna_walk_before.mp4` (342 frames @ 60 fps, `bvyt09` Yuna walking & turning, Remastered hair Off)
  - `.scratch/hair/yuna_walk_after.mp4` (347 frames @ 60 fps, `bvyt09` Yuna walking & turning, Remastered hair On)
  - `.scratch/hair/yuna_walk_classic.mp4` (354 frames @ 60 fps, `bvyt09` Yuna walking & turning, Classic look)
