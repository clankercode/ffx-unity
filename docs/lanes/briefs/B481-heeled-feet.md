# B481 heeled-feet: heeled shoes stand on the ground (Yuna's wedding outfit and every heeled swap)

Owner report, build 216, Remastered. Read only its text, screenshot and `snapshot.txt`; never load or copy a report's
saves.

1. `.scratch/owner-2026-12-16i/reports/2026-12-16_1942_omeg00_a/` (Omega Ruins, battle, ×2, free camera at floor
   level): "yuna feet still off the ground. this is a battle in omega ruins. build 216." The screenshot shows her
   heeled shoes clearly above the floor, soles and heels both in the air.

## What is known

- B438 costume-cloth review follow-up (1): "heeled feet: nagi00_a repro, then anchor soles from the mesh in
  `RetargetRig.Build`". Owner check 419 warned that heeled shoes may still sink or float. Earlier report 13:59 (see
  commit 887aa91da, B438 brief) asked for the wedding dress's battle hands and feet.
- Retargeting: `RetargetRig` (canonical swaps: FFX-2 models, the wedding outfit B439). The game places the feet by
  its own skeleton's ankles/toes for a flat-footed model; a heeled swap's soles sit at a different height from the
  ankle, so it floats (or sinks).
- B469 wedding-dress-cloth (running) owns the dress cloth only; this lane must not touch cloth.

## Do

1. Measure the sole/heel contact height of each swapped model from its mesh (lowest sole and heel vertices per foot
   in the bind pose, against the source model's), and anchor the feet so soles touch the ground the game uses, in
   battle and field, idle, walking and running.
2. Fix the class: every canonical swap with shoes that differ from the original model (heels, platform, barefoot),
   not just Yuna. Census table: model, offset before/after, battle and field.
3. Tests that fail first: a swap with a heel offset stands on the floor; a flat-footed swap is unchanged.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Retarget|WeddingOutfit|ModelDetail|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/heeled-feet`, developer saves only: a floor-level free-camera
  picture of Yuna (wedding outfit and an FFX-2 outfit) in a battle (Omega Ruins if a developer save reaches it,
  else nagi00_a) and in the field, both looks; sweep `7 15 27`.

## Not this lane

- The dress cloth (B469).
