# B548 macalania-lake: leftovers and follow-ups

- **Indoor Macalania rooms (`mcyt*`)** have no region set, so the lake never applies there (census: "no region set").
  The temple's ice interiors could share the snow sparkle and sheen in a later lane; out of scope here (lake only).
- **Gagazet (`mtgz*`)** is snowy but not Macalania's set: the lake gate stays off there (census). If the owner wants
  the snow sparkle/detail normal on Gagazet, the shader's snow half could be offered to other snowy region sets.
- **The forest (`mcfr*`)** keeps the round-2 crystal pieces (B549 owns the forest).
- **Blender hero pieces** are B550 (Opus xhigh); nothing stands on the lake in this lane.
- **Variant count:** `FFXU/Flora/LakeMap` compiles 1024 forward variants (the classic surface's keyword set, same as
  the moss and path map shaders). A shared trimmed keyword set for all flora map shaders would shorten builds.
- **Classic proof shots:** the self-test's game-camera `-classic` shot is `foliage.Apply(false)` with Remastered still
  on (not true Classic); the `-owner-classic` shot is true Classic. A clearer name would help future lanes.
- **GPU cost (biggest follow-up):** +2.2 ms GPU at maca00 and +2.5 ms at maca02 (1861×1024, x-left), against +0.24-0.31
  ms for the old crystal pieces. Split at maca00: ice alone +1.64, wind +0.92, snow +0.69 (fixed ≈0.55). The parts do
  not add up, so part of the cost is fixed by swapping in the lake shader: likely register pressure from the
  deep-ice block lowering occupancy even where its branch is skipped, plus the second texture sample. Cheap cuts
  to try: fewer LakeWarp octaves far away, skip the long/small networks past ~200 m, bake the warp/crack field
  into a per-room texture (one sample instead of ~100 hashes), and split ice and snow into separate shader
  variants by material.
- **Main-thread +0.43-0.48 ms in the cost runs** comes from GPU-bound frames (frame gap = GPU time), not CPU work:
  `FloraLake.UpdateGlobals` only sets two globals. It should fall with the GPU cost.
- **Wind clip** is 960×540 (the self-test clip size); a 1920×1080 clip would need the clip self-test at full size.
- **Classic owner-camera frames** exist only for maca00 (the owner camera is maca00's).
- **tools/clip.sh** reads JPG frames (the self-test writes .jpg), fixed in .scratch.
- **viewer-check "key 3 flips (new->new)"** is a check artifact: with 2 references, item 3 is "new", which is
  already shown.
- **Opus review follow-ups (REVIEW.md):** (a) cost cuts in review order: a local keyword so only deep-ice copies
  compile the crack block (likely most of the ~0.55 ms fixed share, from register pressure); skip the long network's
  `LakeCurtain` beyond depth 700 (its factor is already 0 there, so the picture cannot change); fewer `LakeWarp`
  octaves far off (moves cracks slightly, needs before/after pictures). (b) The forward pass has no ClassicMap
  stencil block clearing bit 128 (B185), and `_FloraLakeMat` sits outside `UnityPerMaterial` (breaks SRP batching);
  MossMap, PathMap and FoliageMap share both, so fix the class in one lane. (c) Ground kinds have no colour gate:
  warm materials (maca00 m37, maca04 m22) get lake copies the cool mask leaves alone but still pay the fixed cost.
  (d) The census does not log source factors, so how many premultiplied (`FFX_PREMUL`) sheets wear the lake is
  unknown; the review's fix covers them either way.
