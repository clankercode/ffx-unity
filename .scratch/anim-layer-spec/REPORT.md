ready 9d18b9b9

# B132 anim-layer-spec: report

**Spec:** `docs/superpowers/specs/2026-12-07-animation-layer-design.md` (commit c7008543; BACKLOG pointer 66165174;
ffxu-dev merged at 9d18b9b9, `git log HEAD..ffxu-dev` empty; diff vs ffxu-dev: the spec and BACKLOG only).

## Recommendation (approach B of three)

- FFXU's own canonical rigs, not Mecanim Humanoid at run time. People use Unity's `HumanBodyBones` names so authors
  can use Humanoid tools; monsters get creature rigs. Sockets are named from the game's own attachment points.
- Each model's rig map is made by a tool at import, never by hand per model.
- Each frame a Burst job retargets the game's pose, sampled at the drawn moment, onto the shown model (gd-ffx R6's
  method).
- Clip overrides are keyed by motion id and sampled at the game's `MotionFrame` and `MotionSpeed`.
- Every bone reader moves to sockets through one `IRigView` seam.
- Classic keeps `BoneDriver` exactly, and the sweep stays exact.

## Numbers

- Census: 856 skinned models, 283 parent lists. Motion families share channels by index, not meaning (n003 against
  k004: 52 of 68 parents match), so maps are per model.
- Maps by tool: 241 of 259 people label automatically, 250 with shared parent lists. About 7 need an override file
  and 2 (Wakka) a looser mirror test. Ronso `m112` = Kimahri's parent list, and his pose on it is within 0.03°.
- Prototype (Rust, 1 core, ns per character): retarget at the drawn moment 2.0-6.9 µs per frame, decode 1.0-3.5 µs
  per update (today's locals 4.3-12.7 µs); identity rig exact to 0.028°.
- Baseline (x-left exclusive, Classic, pose step per update frame, mean/p95/p99 ms): Luca 0.40/0.48/0.82, kami01
  0.47/0.54/0.70, Garuda battle 0.24/0.28/0.35. Self-tests: 14 field characters (390 bones) 0.19 ms; 10 battle
  characters (369 bones) 0.15 ms.
- Budget proposed: +0.25 ms main-thread mean and +0.5 ms p99, 0 B GC.

## Open questions (spec §10)

1. Humanoid names for the person rig?
2. An override file of element numbers for about 7 models in git?
3. Clips stretched to the game's motion length, with no root motion?
4. How far monster rigs should go.
5. The default cloth mode on replacements.
6. Dropping the one-update lag for retargeted characters?
7. A carried ffx-state patch for the blend (hokan) frames?
8. Should B90's c10x models move onto the layer?

## Lanes (spec §9)

1. rig-maps
2. snapshot
3. rig-seam
4. retarget
5. drawn-moment
6. b90-onto-layer
7. clip-overrides
8. readers-2
9. creatures
10. pack-sdk

## Notes

- The Echuilles battle bench (save 9, 9,1,0) failed: "scene did not become ready". This is for the lead.
- The pose self-tests for saves 7 and 22 ran to their time limit; save 9 passed.
- The extracted `chr/` files and the raw skeleton dumps were deleted.
- Kept in `.scratch/anim-layer-spec/`: the tools, the prototype source, the bench JSONs and logs, and the summaries.
- Both boxes' run folders are cleaned.
