# B625 seymour-robe-cloth: Stabilize Seymour's cloak/robe cloth physics (wild spazzing/flipping)

Owner reports, build 305 (`138a753b`), Remastered, game speed 2×. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01b/reports/2027-01-01_1912_omeg00/` — `omeg00` (Omega Ruins, map 258, leader `c001` with
   `walk-model` set to Seymour HD `c108`, standing still at `(-79.1, -22.9, -1007.7)` facing `58.1°`):
   > "woah seymour's cloth physics are wild and spaz out"
2. `.scratch/owner-2027-01-01b/reports/2027-01-01_1913_omeg00/` — `omeg00` (exact same spot/facing):
   > "like another screenshot of his outfit"
   Screenshot shows Seymour's entire lower robe violently flipped sideways/upward to the right, exposing the bright red
   inner lining sticking straight out horizontally!
3. `.scratch/owner-2027-01-01b/reports/2027-01-01_1913_omeg00_2/` — `omeg00` (same spot, a few frames later):
   > "and a few frames later"
   Robe slams back down into a wide flared bell.
4. `.scratch/owner-2027-01-01b/reports/2027-01-01_1913_omeg00_3/` — `omeg00` (same spot, a few frames later):
   > "and again"
   Robe whips violently upward/right again!
5. `.scratch/owner-2027-01-01b/reports/2027-01-01_1913_omeg00_4/` — `omeg00` (same spot, a few frames later):
   > "so yeah seymour's cloak/robe needs work for sure."

## What is known

- Player log for `1912_omeg00`:
  ```
  ffx cloth skin: 339 samples on 7 links; leg skin radii 1.17 0.93 1.25 0.93
  ffx cloth seams: 1 joint pairs over 2 chains
  ffx x2-models: retarget c001 -> c108 (62 canonical bones, 32 game elements, hips x1.0825, followers=0, cloth=5, chains=3)
  ffx model-detail: retarget c008->c108: exact=129, chain=11, fingers=40, jaw=1 (H[99]<-L[91]), eye_rest_fix=0, unmatched_skinned=33
  ```
- Relevant files:
  - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallback.cs`, `ClothFallbackJob.cs`, `ClothView.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothChains.cs`, `ClothFabric.cs`, `ClothSkinLegs.cs`, `ClothSlope.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/HighDetailClothDrape.cs`, `HighDetailClothRetarget.cs`
  - `docs/cloth.md`
- Notice `cloth=5, chains=3` on `c108` (Seymour): HD Seymour has **both** `ClothFallback` mesh cloth (`cloth=5`:
  sleeves/robe) AND `ClothChains` (`chains=3` with `1 joint pairs over 2 chains` + `leg skin radii 1.17 0.93 1.25 0.93`)
  active while standing completely still! And even in Build 304/305 release notes, Seymour's avatar robe was noted to
  flare out in both Standard (`c008`) and HD (`c108`) looks.
- The 5 sequential screenshots (`1912` through `1913_4`) show high-energy oscillatory flipping (robe inverting/whipping
  horizontally to the right, slamming back down, whipping right again every few frames at 2× speed with zero player
  movement). Likely causes to investigate immediately:
  - Double-simulation or bone-vs-vertex cloth fighting between `ClothChains` and `ClothFallback` on `c108` (or `c108`
    robe skinned to cloth bones that are simultaneously driven by `ClothChains` AND `ClothFallback`!).
  - Unstable leg-capsule / `ClothSkinLegs` / floor-contact impulse kicking the robe outward/sideways at 2× speed, or
    wrong bind-pose pin/rod/seam constraints on `c008`/`c108`'s robe.

## Do

1. Reproduce locally on a developer save (Remastered HD `c108` AND Classic `c008`, standing still at 1×/2×/4× and
   walking/turning, both via `walk-model` and as multiplayer avatar / real party model where applicable).
2. Diagnose the exact physical/rig cause of Seymour's robe spazzing, violent sideways flipping, and excessive flaring.
3. Fix the root cause at the class level (never break Yuna's wedding train `B619`, Auron's coat `B620`, or other HD
   characters' cloth!):
   - Eliminate violent oscillation/flipping while standing still or walking at 1×/2×/4×.
   - Make Seymour's cloak/robe drape naturally around his legs without exploding/flaring outward or clipping wildly.
4. Add deterministic EditMode tests (failing first) reproducing the instability class (e.g., high-radius leg push-out /
   double-driven robe / multi-frame standing stability at 1×/2×/4×) and verifying bounded angular velocity, zero
   inversion/flipping, and settled drape.

## Checks

- `tools/unity.sh check`
- `tools/check-test-filter.py` then targeted EditMode tests (`Cloth|HighDetailCloth|Retarget`)
- Live screenshots on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seymour-robe-cloth`, developer saves only):
  before/after multi-frame sequence of Seymour HD `c108` and Classic `c008` standing at 2× (and walking/turning),
  confirming zero spazzing/flipping and natural drape, plus sweep `7 15 27` if shared cloth/drawing code changes.
- `python3 -I tools/check-privacy.py`

## Not this lane

- Do not touch Yuna's wedding dress train/feathers (`B619`) or Auron's arm/jacket tails (`B620`) — avoid editing shared
  code in ways that conflict with those active lanes unless strictly required by the root cause.
