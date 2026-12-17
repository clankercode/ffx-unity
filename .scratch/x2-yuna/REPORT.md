ready 5ed0d409b

# B507 x2-yuna

## Changes (ClothChains.cs, new ClothSkinLegs.cs, docs/cloth.md)
- Skull rule `DropSkullLinks`: hair joints within 1.2 skull radii of the head stay rigid on it.
- Unmapped-run rule: an unmapped skin run between two canonical bones (boot strap, foot) is not cloth.
- End links: a chain whose last element the model lacks keeps its end link (rig-map rest place on a `ClothEnd` node).
- Skin pass: ≤768 skinned cloth vertices per drape; one deeper in a leg than authored turns its link out (≤60°, 4
  passes); allocation-free.
- Census ratchet `WalkDepthLimit`: x2_c201 0.60, x2_c202 0.60, x2_c026 0.50.

## Causes (census, all FFX-2 models + wedding)
- Crown lump: skull joints turned as chain links, crown 0.9-2.06 head radii → ≤0.022 everywhere.
- Tail flips: unmapped runs became drapes, 35-52 flips/min → 0.
- Skirt panel + rope through legs: links were outside, but the skin between them was 0.92-0.93 of a leg radius in;
  six chains lost their last link. x2_c001 walk 0.93 → 0.000.
- No model worse: x2_c026 0.647 → 0.447, x2_c202 0.652 → 0.547, x2_c201 0.941 → 0.548.

## Tests
- `tools/unity.sh check` OK; check-test-filter OK.
- Filtered EditMode (Hair, Cloth, X2, Costume, guards; `final-checks.sh`): 298 total, 274 passed, 0 failed, 24
  skipped (real-model, run by the census step).
- Census + rules with FFXU_HD_CENSUS_DIR: 6/6 passed.
- Sweep 7 15 27: 3/3 PASS, checkpoints matched, mean RGB difference 9.18 / 6.89 / 6.68 (limit 12).

## Cost (x-left exclusive, devsave 57, x2_c001 leading, 20 s; mean/p95 ms)
Main work minus waits 3.540/4.702 → 3.579/4.771; render thread 0.934/1.182 → 0.943/1.179; GPU 2.709/3.959 →
2.735/3.990; LateUpdate 0.817 → 0.833; GC 0.51 KB/frame both. (`bench/{before,after}.json`)

## Pictures and clips (`.scratch/x2-yuna/live/`, 60 fps)
- `before/before-idle-body.mp4`, `after-idle-body.mp4`: Yuna idle, hair tail and crown.
- `before/before-idle-back-x2.mp4`, `after-idle-back.mp4`, `cmp/back-ba.png`: idle from behind.
- `before/before-walk-side.mp4`, `after-walk-side.mp4`, `cmp/walk-ba.png`: side walk, rope/panel vs legs.
- `rikku/before-rikku-walk-side.mp4`, `rikku/after-rikku-walk-side.mp4`, `cmp/rikku-ba.png`
  (`rikku/{before,after}-57/shots`): Rikku x2_c026 side walk, hips and legs in full view.
- `{before,after}/{x2,ffx,wedding}`, `cmp/views-ba.png`: devsave 105 outfits, unchanged (save sphere in front).

## Follow-ups
- Rikku side panels: x2_c026 Cloth.1 left thigh 0.447 (deepest vertex w0.93 on its first link), x2_c202 Cloth.0 right
  thigh 0.547 (w1.00). The link barely moves the vertex, so the 60° cap holds them; needs a root-link turn or a
  per-vertex push.
- x2_c201 Cloth.2 left shin 0.548 (vertex split w0.42/0.40 over two links, each 0.87 in).
