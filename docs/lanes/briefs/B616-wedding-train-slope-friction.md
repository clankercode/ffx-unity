# B616 wedding-train-slope-friction: ground friction and slope stability for Yuna's wedding dress train

Owner reports, build 301 (`4e37fe0d`), Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`;
never load or copy a report's saves.

1. `.scratch/owner-2026-12-31a/reports/2026-12-31_1502_omeg00/` — `omeg00` (Omega Ruins, map 258, Yuna wedding dress
   `c121` via `walk-model` on sloped cobblestone corridor):
   > "Yuna's dress train physics needs a little work cause it clips and acts weirdly on sloped terrain. it should be less
   > elastic in that it should have like higher friction against the ground almost so it trails correctly. when facing
   > looking downhill, for example, the train will like slide down in front of her, which is unrealistic."
2. `.scratch/owner-2026-12-31a/reports/2026-12-31_1503_omeg00/` — `omeg00` (Omega Ruins, map 258, one minute later):
   > "see how the train has now slid down the slope to be in front of her (relates to prior bug report)"

## What is known
- Earlier lanes B585 (`wedding-train-floor`) and B594 (`wedding-train-fabric`) built the multi-chain sheet simulation
  and drawn-floor contact in:
  - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallback.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallbackJob.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothChains.cs`
- Both screenshots show Yuna (`c121`) on the sloped floor of `omeg00` (player log: `ffx cloth floor: the drawn floor is
  13595 triangle(s) in 33 piece(s)`): gravity's tangential component along the floor slope overcomes the current ground
  damping/friction, causing the fabric to slide downhill past her legs/feet when facing downhill and clip awkwardly on
  slopes, while excess stretch/elasticity lets the hem creep forward instead of resting and trailing behind her.

## Do
- Fix the class of sloped-floor sliding & elasticity issues in the cloth floor-contact solver (`ClothFallbackJob.cs` /
  `ClothFallback.cs` / `ClothView.cs`):
  - Add real **static + kinetic Coulomb-like floor friction** (or high tangential ground grip/damping when a particle is
    in floor contact) so gravity along ordinary walkable room slopes (e.g. 10°–35°) does NOT make resting fabric slide
    downhill past the character when standing still, while still sliding smoothly behind the character when pulled by
    walking motion.
  - Reduce excess stretch/elasticity in the train's longitudinal/sheet constraints (and check behind-legs/body collider
    containment) so the train trails cleanly behind Yuna on slopes instead of bunching/creeping forward in front of her
    feet or clipping into sloped floor triangles.
  - Keep the B594 coherent single-sheet fabric look (no jellyfish bounce, no twitching when standing still) and zero
    per-frame GC allocations / flat main-thread cloth cost.
- Add deterministic EditMode tests (failing first) simulating a wedding train resting and walking on a sloped floor
  (facing downhill, uphill, and cross-slope): verify the train stays behind the character on a downhill slope when
  standing still, does not slide in front of her feet, does not clip below the sloped floor plane, and trails smoothly
  when walking downhill/uphill.

## Checks
- `tools/unity.sh check`
- `tools/unity.sh test EditMode "<Cloth / WeddingTrain test filter>"` (verify with `tools/check-test-filter.py`)
- Live pictures on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/wedding-train-slope-friction`, developer saves only,
  including sloped rooms + sweep `7 15 27`) inspecting Yuna's wedding train standing facing downhill and walking on
  slopes.
- `python3 -I tools/check-privacy.py`

## Not this lane
- Do not break B585/B594 deck-plating tests, cloth performance budgets, or non-train cloth (hair, Rikku's braids,
  Kimahri's mane, Auron's coat).
