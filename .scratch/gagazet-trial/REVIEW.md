land
reviewed head e30b4ebf5

## Summary

Independent review of lane B369 (`gagazet-trial`, submitted at `dd86f4c21`, rebased/merged with `ffxu-dev` at `3d535ffd5`).

Two defects were found in Bug 1034's implementation and fixed on the branch, each in its own commit with a fail-first EditMode test:
1. **Severe worker-thread setup regression in `FloraUnderwater.SolidOccluder`** on dense underwater rooms (`bjyt02` 373.7 -> 2,608.7 ms, `bsil03` 353.2 -> 941.5 ms, `cdsp07` 1,098.1 ms, `cdsp08` 826.9 ms) — fixed in `c097e1c48`.
2. **Over-broad ceiling coverage when `!p.Visible` was dropped unconditionally** in `FoliageRuntime` — counting hidden dynamic/script objects (`ObjId > 0`) as ceilings, not just zone-culled static map sections (`ObjId <= 0` / `null`) — fixed in `e30b4ebf5`.

For Bug 1035 (`mtgz07` ring trial), independent re-verification of the CSVs, `mtgz0700.ebp` disassembly, `mtgz07.glb` meshes, and `StateView3D.ObjectMatrix` confirms the lane's conclusion: rendered ring orientation matches game state, and the bounces come from the original game's `w22`/`w7` check (aggravated in Remastered by 1034's stray kelp hiding the lower rings).

---

## Findings

### 1. Bug 1034 — `FloraUnderwater.SolidOccluder` visual accuracy

- **Why overhangs/bridges above water are safe:** `SolidOccluder` clips candidate occluders to `y < waterSurface.MaxY - 1.5f` and only tests between the seabed point (`y + 0.5f`) and `waterY - 1.5f`. Bridges, walkways, arches, and floating islands *above* the water plane never enter the occluder and cannot strip flora from open seabeds beneath them. Only submerged solid structures or upper seabeds/ceilings below the water plane occlude.
- **Full 224-room offline census** (all valid 3D `/map/` GLBs): 63 water rooms have non-zero opaque seabed area; 32 lose `>= 5%` seabed area under `SolidOccluder` (28 with `AllowsSeaFlora = true`).
- **Live before/after visual inspection (both looks):** The implementer's pictures (`znkd09`, `lchb02`, `swin00`, `mtgz06`) showed dry decks/entrances rather than underwater seabeds. We captured true before/after underwater views (with vs without `SolidOccluder`) on `x-boss` in both Classic and Remastered looks for three high-loss rooms from the census, plus post-fix `mtgz07`:
  - `bjyt02` (-57.9% seabed area offline; live seagrass `19,668 -> 20,518`): open seabed stays lush; only submerged dark undercuts/undersides lose stray blades (`.scratch/gagazet-trial/review-pics/bjyt02-{before,after}-{classic,remastered}.png`).
  - `bsil03` (-9.8% area; live seagrass `20,297 -> 20,314`): no visible thinning on the waterfall pool seabed; only tight rock undersides are cleared (`.scratch/gagazet-trial/review-pics/bsil03-{before,after}-{classic,remastered}.png`).
  - `bika00` (-25.4% area; live seagrass `950 -> 765`): oasis/water floor stays populated where open; occluded rock undersides clear cleanly (`.scratch/gagazet-trial/review-pics/bika00-{before,after}-{classic,remastered}.png`).
  - `mtgz07` post-fix (`e30b4ebf5`, owner 1034 camera): completely clear cave floor and tunnel in both Classic and Remastered; zero floating kelp/seagrass/coral/motes (`.scratch/gagazet-trial/review-pics/mtgz07-fixed-{classic,remastered}.png`).

### 2. Bug 1034 — Setup cost and per-frame cost (fixed in `c097e1c48`)

- **Per-frame cost:** Strictly zero. `SolidOccluder` is allocated on the foliage worker thread during room setup and discarded before reveal; no runtime `Update` work was added.
- **Setup cost finding:** The implementer only timed `mtgz06` (`48.1 -> 3.0 ms`), which merely measured `mtgz06` skipping underwater flora (`24,309 -> 0`). On real underwater rooms with dense geometry below water, B369's original `SolidOccluder` (`32 u` cells, `MaxCellsPerTriangle = 256`, no per-cell Y bounds, called before normal/noise rejection, queried twice per triangle in `SeabedArea`) caused large worker-thread regressions:

| Room | Pre-B369 (no occluder) worker | B369 (`dd86f4c21`/`3d535ffd5`) worker | Post-fix (`e30b4ebf5`) worker (wall) | Delta vs B369 |
| --- | ---: | ---: | ---: | ---: |
| `bjyt02` | 373.7 ms | 2,608.7 ms (2,659.7 ms wall) | **480.7 ms** (554.5 ms wall) | **-2,128.0 ms (5.4x faster)** |
| `bsil03` | 353.2 ms | 941.5 ms (1,073.0 ms wall) | **363.4 ms** (539.2 ms wall) | **-578.1 ms (2.6x faster)** |
| `cdsp07` | — | 1,098.1 ms | **496.6 ms** (659.3 ms wall) | **-601.5 ms (2.2x faster)** |
| `cdsp08` | — | 826.9 ms (934.6 ms wall) | **531.8 ms** (620.0 ms wall) | **-295.1 ms (1.6x faster)** |
| `bsil00` | 455–475 ms | 444–524 ms | **434.4–479.3 ms** (627–661 ms wall) | Parity (zero overhead) |
| `mtgz07` | — | — | **82.2 ms** (149.5 ms wall, 2.7 ms main) | Fast |
| `mtgz06` | — | — | **376.4 ms** (548.0 ms wall, 4.0 ms main) | Fast |

- **Fix (`c097e1c48`):** Tightened `SolidOccluder` to `16 u` cells (`MaxCellsPerTriangle = 64`), added per-cell `MinY/MaxY` and global/`_large` Y-bound short-circuits, precomputed edge deltas, reordered `SeabedUpFacing` to reject non-upward normals (`n.y < 0.48f`) before calling `TryOpenWaterAbove`, stopped `SeabedArea` from calling `TryOpenWaterAbove` twice per triangle, and rejected patch/detail noise in `ScatterSeabed` before `HasSolidBetween`.

### 3. Bug 1034 — Removing `> 450 u` and `!p.Visible` ceiling skips (refined in `e30b4ebf5`)

- **Removing `> 450 u` (`MaxSkyPartHeight`):** Sound. `MarkCeilingTriangles` already enforces per-triangle clearance `22..450 u` above walk cells, so dropping an entire multi-level cave shell just because its bounding box spans `> 450 u` was a bug. Across all 224 rooms, 35 change `ceil` by `>= 0.005`, and only 6 move `IndoorFactor` by `>= 0.01`:
  - `mtgz06`: `0.00 -> 1.00` (indoor + sea flora refused; live `ceil=0.89, indoor=1.00`)
  - `dome04`: `0.08 -> 1.00` (indoor Zanarkand Dome hall)
  - `dome05`: `0.00 -> 1.00` (indoor Zanarkand Dome hall)
  - `bvyt11`: `0.00 -> 0.80` (Bevelle cloister)
  - `omeg00`: `0.76 -> 1.00` (Omega Ruins cave)
  - `cdsp07`: `0.00 -> 0.86` offline; live `indoor=0.84 [sky=False, ceil=0.55]`, `sea flora allowed` (`12,599 seagrass + 981 kelp + 408 coral + 721 motes`)
  - `kino08`: `0.00 -> 0.04` (negligible)
  - Zero `sky=True` rooms move above `indoor=0.00`. (`djyt01` live `indoor=1.00 [sky=True, ceil=1.00]` is caused by the visible floating temple island `obj 12` at `y=341..495`, height `154 u <= 450 u`, unchanged from pre-B369.)
- **Removing `!p.Visible` unconditionally (finding, fixed in `e30b4ebf5`):** Static map sections (`ObjId <= 0` or `null`, e.g. `mtgz07`'s `cave0Shape1..5`) are hidden only by the game's active camera-zone culling while the walk mesh spans the entire room, so counting them matches the room-wide `walkCells` denominator. However, hidden dynamic/script objects (`ObjId > 0`, `!Visible`) can be off-screen debris, cutscene props parked at `(0,0,0)`, or objects toggled on later. `e30b4ebf5` introduces `FoliageRuntime.CountsTowardCeiling(bool isSky, bool visible, long? objId) => !isSky && (visible || objId == null || objId.Value <= 0)` and passes `p.Meta.ObjId` through `ExtractedPart`.
- **Wind/biome census (`tools/foliage-census.py`):** Across the entire map corpus, **only `mtgz06` and `mtgz07`** change wind/indoor class (`field 0.66 -> indoor 0.04`).

### 4. Bug 1034 — Fail-first tests

- Verified B369's two new tests (`DryFloorBeneathUpperPoolGetsNoUnderwaterFlora` and `GagazetCavesAreIndoorsWithNoSeaFlora`) genuinely fail without their respective fixes and pass with them.
- Added two fail-first EditMode tests for our review fixes:
  - `SolidOccluderOpenSeabedQueriesStayFastAtScale` (`c097e1c48`): failed red before fix (`359 ms`, expected `< 50 ms`); passes green after (`7.2 ms`).
  - `HiddenDynamicObjectsDoNotCountTowardCeiling` (`e30b4ebf5`): failed red against B369's `!isSky` rule (`objId: 12, visible: false`); passes green after fix.

### 5. Bug 1035 — Wakka's ring trial (`mtgz07`)

**Verdict: The evidence proves drawn = game, and the unexplained bounces come from the original game's `mtgz0700.ebp` `w22`/`w7` check.**

Independent verification against the CSVs (`.scratch/gagazet-trial/rings/x1-fps60-objects.csv`, `x2-fps60-objects.csv`), `mtgz0700.ebp` bytecode disassembly, `mtgz07.glb` meshes (`obj 8..12`), `StateView3D.ObjectMatrix` vs `upstream/gd-ffx` `GameStateView.CameraTransform`, and `upstream/ffx-rust` (`Native_002a` / `atel_set_bind_object` / `yi_set_rot_trans_group`):

1. **Rendered orientation matches game state (both `x1` and `x2`, 252 frames each):**
   - Outer ring (`obj 8/9`, `+1.875 deg/tick`): `|drawn - lerp(prev, cur, alpha)|` mean `0.0034 deg`, max `0.0089 deg` (`x1`); mean `0.0032 deg`, max `0.0105 deg` (`x2`) — pure CSV `F2` formatting rounding.
   - Inner ring (`obj 10/11`, `-1.250 deg/tick` in Unity space): mean `0.0025 deg`, max `0.0050 deg` (`x1` and `x2`).
   - Orb (`obj 12`): `0.000 deg`.
   - *(Note on CSV `ang_diff_deg`: that column compares drawn against uninterpolated `cur` and `Quaternion.Angle` floors `< ~0.16 deg` to `0.000`, so the interpolated check above is the stronger proof.)*
2. **Why clear-looking shots bounce in the original game:**
   - `w22` waits **34 frames** (`w1 e9` throw wind-up) + **10 frames** (`w4 e8` ball flight to `(337.6, 102.5, 334.0)`, 52 u in front of ring center `(371.1, 101.2, 374.1)`) = **44 game frames** (~1.47 s; during which outer rotates `82.5 deg` and inner `55 deg`), then checks only `(v2[2] & 0x40) && (v2[2] & 0x80)` — not a 3D mesh collision.
   - `w7` calls `SetYaw(0.0)` and rotates roll (`0x002a`), setting `0x40` for only `120 deg / 360 deg` (`[330..30 deg] U [150..210 deg]`), while `obj 10/11` spinning around Z at `yaw=0 deg` against the throw ray (`yaw 39.9 deg`) only physically block the center line for `~70 deg / 360 deg` (`[65..95 deg] U [245..275 deg]`). That leaves a wide visually open band that still bounces identically in Classic, Remastered, and original FFX.
   - In addition, Bug 1034's stray kelp previously grew over the dry cave floor and obscured the lower rings in Remastered; fixing 1034 removes that visual obstruction.

**Owner check recommendation:** State this plainly to the owner — no render/simulation desync exists for Bug 1035; the remaining bounces when throwing near the edge of the gap are original FFX `mtgz0700.ebp` `w22`/`w7` timing/angle-window behavior, while Bug 1034's fix clears the kelp that had been hiding the rings in Remastered.

---

## Fixes Committed

- `3d535ffd5` — `Merge branch 'ffxu-dev' into lane/gagazet-trial` (merged 13 commits including `native/` changes; rebuilt & installed `libffx_unity_core.so`).
- `c097e1c48` — `lane(gagazet-trial): speed up underwater solid occluder setup`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraUnderwater.cs`
  - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/FloraWrongPlacesTests.cs` (`SolidOccluderOpenSeabedQueriesStayFastAtScale`)
- `e30b4ebf5` — `lane(gagazet-trial): skip hidden dynamic objects in ceiling coverage`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Foliage/FoliageRuntime.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/Foliage/README.md`
  - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/FloraWrongPlacesTests.cs` (`HiddenDynamicObjectsDoNotCountTowardCeiling`)

---

## Checks (on `e30b4ebf5`)

- `tools/unity.sh check`: **PASS** (`FFXU compile ok`, 0 errors).
- `tools/unity.sh test EditMode "Foliage|Flora|CharacterPoseTests"`: **142/142 PASS** (7.47 s).
- `tools/unity.sh build linux64`: **PASS** (0 errors), synced to `x-boss` and `x-left`.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/gagazet-trial-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS** (`7: mean=9.224`, `15: mean=6.891`, `27: mean=6.681`, exact map/update matches).
- Live `x-boss` runs on `e30b4ebf5` (`bsil00`, `bjyt02`, `bsil03`, `cdsp07`, `cdsp08`, `mtgz06`, `mtgz07`): all exited 0 with 0 exceptions/errors; underwater and `mtgz07` pictures visually inspected in both looks.
- `python3 -I tools/check-privacy.py`: **PASS**.
- Run folders cleaned on both `x-boss` (856 MB) and `x-left` (295 MB); temporary scratch files removed.

---

## Follow-ups

- **Bug 1035 owner check:** Explicitly note in the owner reply/check that rendered rings match game state (`< 0.011 deg`) and that edge bounces come from original FFX's `mtgz0700.ebp` `w22`/`w7` flag window (not a port desync), while Bug 1034's fix clears the Remastered kelp that hid the lower rings.
- **Minor observation (no action required):** `cdsp07` moved to `indoor=0.84` live (`ceil=0.55`), just under the `0.85` sea-flora cutoff so its sunken salvage hull keeps underwater flora (`12,599` seagrass). Worth keeping in mind only if `IndoorFactor` thresholds are ever tuned.
