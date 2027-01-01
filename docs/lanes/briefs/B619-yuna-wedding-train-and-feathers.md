# B619 yuna-wedding-train-and-feathers: Yuna's wedding dress train load glitch, idle drift, folds, and under-arm feather flicker

Owner reports, build 304 (`b0d26c48`), Remastered, game speed 2×. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01a/reports/2027-01-01_1617_omeg00/` — `omeg00` (Omega Ruins, map 258, leader `c001` with
   `walk-model` set to Wedding Yuna `c121`, standing at `(-113.9, -33.2, -1051.7)` facing `65.6°` next to the save
   sphere):
   > "yuna's dress train can still be a little glitchy, see screenshot, but also when i loaded in here the train was
   > glitching pretty hard till i moved a bit."
   Screenshot shows a sharp buckled/inverted triangular crease sticking up on the right half of the train while Yuna
   stands still.
2. `.scratch/owner-2027-01-01a/reports/2027-01-01_1618_omeg00/` — `omeg00` (same spot & facing, one minute later):
   > "also the features under yuna's arms can like flicker a bit or act a bit glitchy. for the agent fixing this, try
   > using gpt-6.3-astra high via claude-code. group it with the prior bug too"
   ("features" = the white feather sprays under Yuna's arms on the wedding dress `c121`.)
3. `.scratch/owner-2027-01-01a/reports/2027-01-01_1620_omeg00/` — `omeg00` (exact same spot `(-113.9, -33.2, -1051.7)`
   and facing `65.6°`, two minutes later):
   > "dress train definitely gets a bit weird, don't think i've moved since prior bug reports but the train definitely
   > did (see screenshot)"
   Screenshot shows the entire train has crept/swept far off to Yuna's left despite her standing completely still.
4. `.scratch/owner-2027-01-01b/reports/2027-01-01_1910_nagi00_a/` — `nagi00_a` (Build 305 `138a753b`, Remastered, 2×,
   Calm Lands battle arena, Wedding Yuna `c121` lying KO'd on the ground, log `ffx ragdoll-cloth: c002 -> c121 7 chain(s)`):
   > "yuna's dress physics going a bit nuts here (for the wedding dress train)"
   Screenshot shows KO'd Wedding Yuna lying on the grass with the train bunched/twisted weirdly around her body.

## What is known

- Earlier lanes: B585 (`wedding-train-floor`), B594 (`wedding-train-fabric`), and B616 (`wedding-train-slope-friction`,
  landed in `045e7cb66`).
- Relevant runtime files:
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothChains.cs` (note B585 comments on `wedding-dress feathers` /
    `0207_hiku19, the wings twitch`, lines ~111, 150, 632–645; and initial-step/cut settling)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothSlope.cs` (B616 slope friction, `SetStairsApart`, `RiseByDegrees`,
    tangential grip/ground contact)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothFabric.cs` (cross-chain seam / sheet constraints)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Animation/ClothSkinLegs.cs` (leg/body push-out)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothFallback.cs`, `ClothFallbackJob.cs`, `ClothView.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Rooms3D/FloorTris.cs`, `WalkFloor.cs`
- Player log for `1617_omeg00`:
  `ffx cloth skin: 566 samples on 32 links; leg skin radii 0.93 0.47 0.98 0.47`
  `ffx cloth seams: 56 joint pairs over 5 chains`
  `ffx x2-models: retarget c001 -> c121 (63 canonical bones, 33 game elements, hips x0.9092, followers=0, cloth=2, chains=7)`
- Three distinct symptoms on `c121` (Wedding Yuna) that share the same cloth/chain solver pipeline:
  1. **Severe initial-load glitching until moving**: on room load / save load / cut before the leader moves, the train
     starts or settles into a bad/tangled state until walking pulls it out.
  2. **Buckled/folded crease and slow sideways drift while standing still**: on slightly sloped or uneven drawn floors
     like `omeg00`, the train either buckles/folds onto itself (right side in `1617`/`1618`) and/or steadily creeps
     sideways while the character stands completely still (`1620`, zero leader displacement). Suspect asymmetric/unclamped
     floor normal projection, cross-slope static friction leak, seam/leg-push impulse asymmetry, or floor-triangle edge
     snagging in `ClothSlope.cs` / `ClothChains.cs` / `ClothFabric.cs`.
  3. **Under-arm feathers flicker/twitch**: the feather sprays authored standing out under Yuna's arms (`c121`) twitch
     or flicker while standing/idle (re-check B585 body-push rest offset / arm collider / chain angle clamping / seam
     interactions).

## Do

- Fix each root cause cleanly at the solver/class level (not a `c121`-only hack):
  1. **Load/cut initialization & settling:** trace what happens on room load / first frames before movement (floor mesh
     availability, initial particle placement, seam + slope + floor-lift cold-start) so a ground-draped train initializes
     smoothly behind the character with zero wild glitching on load.
  2. **Standing stability & fold prevention:** eliminate idle sideways/downhill creep on flat and sloped floors (zero
     runaway drift over hundreds of idle frames at 1×/2×/4×) and prevent the train sheet from buckling/inverting into a
     sharp upward crease while standing or after settling. Preserve B616's stairs stability (`hiku19` flips must not
     regress!) and smooth trailing when walking.
  3. **Under-arm feather stability:** diagnose why the feathers under Yuna's arms flicker/twitch (body/arm collider
     oscillation, rest-direction flip, or bone/chain constraint fighting at 2× speed) and stabilize them so they sway
     smoothly without flickering or snapping.
- Add deterministic EditMode tests (failing first) covering:
  - Cold-start / room-load settling of a draped multi-chain train with zero movement (no wild spike/fold on initial frames).
  - Multi-hundred-frame idle stability on sloped and cross-sloped floors at 1×/2×/4× (train stays stationary behind the
    character, zero sideways creep, no inverted fold/crease).
  - Under-arm / outward-authored feather chains near moving/breathing arms & torso (zero high-frequency flicker/oscillation).

## Checks

- `tools/unity.sh check`
- `tools/check-test-filter.py` then `tools/unity.sh test EditMode "ClothChainRulesTests"` (and any new/related cloth tests)
- Live pictures on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yuna-wedding-train-and-feathers`, developer saves
  only): Wedding Yuna `c121` in `omeg00` (right on load before moving, standing idle after several seconds at 2×, walking
  on slope, plus close-up on under-arm feathers) AND `hiku19` stairs check (confirm B616 flip counts do not regress) +
  sweep `7 15 27` if shared cloth/drawing code changes.
- `python3 -I tools/check-privacy.py`

## Not this lane

- Do not break B585/B594/B616 tests, cloth performance budgets, or Auron's arm/jacket tails (`B620`).
