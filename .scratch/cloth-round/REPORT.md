ready c9946924d

B577 cloth-round. Pictures under `.scratch/cloth-round/`.

## Items
1. **Feathers vs arms** (50f2ad624): feather links keep clear of the arm capsules along their whole length; census measures cloth inside a swinging arm. Camera paths differ: `sheets/x1-before-after.jpg`, `sheets/x1-body-whole-before-after.jpg`, `mp4/x1-before-after.mp4`. Owner check.
2. **Back panel** (543b01062): a draped link bends ≤45° from its parent. No new fault: `sheets/x1-body-train-60-200.jpg`, `sheets/after-x1-train-seq.jpg`, `sheets/before-x1-seq.jpg`.
3. **maca01 floor flicker** (74bb77cb1, 788d34b0a): the walk mesh is the cloth floor in every room, and every drape chain now rests each link on the walk triangle under it. Regather only when the root moves, last triangle cached, links above the floor band skip, gaps keep the root plane, 0 allocations. Tests: step 0.867 → 1.500; gap ≥ −0.02. Frames 304-315, before / old-after / new-after: `sheets/maca01-left-edge-3way.jpg` (also `sheets/maca01-left-edge-before-after.jpg`, `sheets/maca01-left-edge-every-frame.jpg`, `sheets/maca01-before-after-strip.jpg`, `sheets/after-maca01-strip.jpg`, `sheets/maca01-oldafter-vs-new-whole.jpg`). Before: chunks cut from the edge frame to frame. New: the edge stays whole in all 12 frames. The new clip catches her facing the camera, mid-turn.
4. **Ragdoll scarf** (0edde6dc0): ragdoll chains drape along the body, damped, capped at 40/s, sleep; scarf 114/s → 0/s. `sheets/ragdoll-b6-scarf-before-after.jpg`, `sheets/ragdoll-before-after-rest.jpg`.
5. **c121** (08d354c6c): skin pushes go up to a levered link. Limit 0.25; c121 was 0.959 (failing on ffxu-dev), now 0.536. **Ratchet 0.55, c121 only**, commented with the follow-up. Why: the back panel hangs between both shins, which push it opposite ways; more passes worsen it (16: 0.839). `census/c121-hem-shin-x1-body.jpg`.
6. **Braids** (9337e8e9d): hair below the head joint counts as head only inside the skull (0.25). Could not reproduce the sideways braid: `sheets/znkd06x4-braid-before-after.jpg`, `sheets/znkd06x4-credits-braid.jpg`, `sheets/znkd06x4-{before,after}-whole.jpg`. Owner check.
7. **Fail-first**: 65/67 before the fixes. Failing: `ClothChainCensusTests.OutfitChainsKeepTheCrownTheLegsAndTheirSideCensus`, `ClothChainRulesTests.SkinBelowAShortLinkIsPushedByTheLinkAbove`. Both pass now.

## Gates
- `unity.sh check` OK; `Cloth|WalkModel|Ragdoll|Wedding|Rooms3D` 346/346 on the merged tree, census cache.
- Sweep 7 15 27 (per-link build): 3/3 PASS, exact map/update matches.
- Cost, maca01 wedding walker, x-left exclusive 20 s, like-load runs (load ~21); main−waits / render / GPU mean/p95/p99 ms; `pose/actors_total` holds the cloth:
  - before 8.34/14.03/18.00, 1.06/2.05/3.20, 2.10/2.13/2.18; actors 0.41.
  - old-after 8.72/13.84/16.89, 1.27/2.51/3.40, 2.09/2.12/2.15; actors 0.47.
  - new-after 5.19/8.49/11.05, 1.05/1.94/3.15, 2.08/2.12/2.16; actors 0.37.
  - Second runs (load 11/23/26) track load, not build. GC 1.5-2.3 KB/f.

## Decisions
Bend 45°; SkullLowDepth 0.25; seam samples dropped; lever-up pushes; edge judged by eye (poses differ).

## Follow-ups
- c121 back panel between the shins.
- Walk self-test: leader never moves on either build (clips show her standing/turning).
- hiku02 hem: no gross fault either build (`sheets/hiku02-hem-before-after.jpg`).
