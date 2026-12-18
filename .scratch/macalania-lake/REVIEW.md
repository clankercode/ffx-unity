# B548 macalania-lake review (Opus, review-and-fix)

Verdict: **land with follow-ups**

Checks on f905af7ad: `unity.sh check` OK; filter (check-test-filter ok, 5 classes) 277/277. After the fix:
check OK, 277/277 (one new test assertion).

## Findings

1. **Bug, fixed (59fa6ff82).** `FloraLakeSurface.hlsl` LakeFrag: blended ground of any source factor is accepted
   (`FloraLake.cs:66`), so premultiplied sheets (`FFX_PREMUL`) wear the lake. Frag's rgb is premultiplied there,
   but the sheen, glints and wind were added straight, which brightens the clear fringe. The lake now works on the
   straight colour and premultiplies again. The census logs no source factor, so whether any lake sheet is premultiplied is unknown; straight-alpha sheets are unchanged.
2. **Cost, follow-up.** +2.2 to 2.5 ms GPU (lead's split: ice about 1.1, fixed about 0.55, wind 0.37, snow 0.14).
   Cuts that keep the look:
   (a) Put the deep-ice block behind a local keyword set only on deep copies (`_FloraLakeMat.x` is already per
   material). Non-deep materials then drop its register pressure, which is most of the fixed share.
   (b) Skip `LakeCurtain` for the long network when depth > 700. Its factor is already 0 there.
   (c) Measure dropping `LakeWarp`'s 5 cm octave for the far networks. This moves cracks under a pixel, so it needs
   before/after pictures.
   I didn't apply any of these: each needs x-left pictures and a cost run, and the lane's own runs hold x-left.
3. **Minor, not fixed (shared with Moss/Path/Foliage maps).** The forward pass has no `Stencil` block clearing bit 128,
   which ClassicMap has (B185), so ground shadows can skip lake pixels drawn over a character. `_FloraLakeMat` lies
   outside `UnityPerMaterial`, as `_PathReliefScale` does, which breaks SRP batching. Fix this class in one lane.
4. **Info.** Ground kinds have no colour gate (maca00 m37 Mound hue 4, maca04 m22). The shader's cool mask leaves
   their texels alone, but they still pay the fixed cost.

## Verified clean

Classic, foliage Off and F7: master 0, copies restored and destroyed in DropRoom. The owner rule holds:
MapRenderer only adds LakeMap to the family list, and nothing touches colliders, walk mesh, camera collision or
game state. The depth, DepthNormals and shadow passes cut the same way as the forward pass. No per-frame
allocation, no reflection. The privacy check is clean, and no Settings, ProjectSettings or Packages files changed.
