# B548 macalania-lake review (Opus, review-and-fix)

Verdict: **land with follow-ups**

Checks: f905af7ad `unity.sh check` OK, filtered EditMode 277/277. After the fix: check OK, 277/277.

## Findings

1. **Bug, fixed (59fa6ff82).** `FloraLakeSurface.hlsl` LakeFrag: blended ground of any source factor wears the lake
   (`FloraLake.cs:66`), so premultiplied sheets (`FFX_PREMUL`) can. Their Frag rgb is premultiplied, but the sheen,
   glints and wind were added straight, which brightens the clear fringe. The lake now works on the straight colour
   and premultiplies at the end. Straight-alpha sheets are unchanged. The census doesn't log the source factor, so
   it can't show whether any lake sheet is affected.
2. **Cost, follow-up.** +2.2 to 2.5 ms GPU (lead's split: ice about 1.1, fixed about 0.55, wind 0.37, snow 0.14).
   Candidates:
   (a) A local keyword on the deep copies for the deep-ice block, so non-deep copies don't compile it in (fewer
   registers).
   (b) Skip the long network's `LakeCurtain` beyond depth 700, where its factor is already 0.
   (c) Fewer `LakeWarp` octaves far off.
   (c) moves cracks, so it needs pictures. I applied none: each needs x-left pictures and an exclusive cost run, and
   the lane's own runs hold x-left.
3. **Minor, not fixed (shared with MossMap, PathMap and FoliageMap).** The forward pass has no ClassicMap `Stencil`
   block clearing bit 128 (B185). `_FloraLakeMat` lies outside `UnityPerMaterial`, as `_PathReliefScale` does,
   which breaks SRP batching. Fix this class in one lane.
4. **Info.** Ground kinds have no colour gate (maca00 m37, maca04 m22 are warm). The shader's cool mask leaves their
   texels alone, but they still pay the fixed cost.

## Verified clean

- Classic, foliage Off and F7: master is 0, and the copies are restored and destroyed in DropRoom.
- Owner rule: MapRenderer only adds LakeMap to the family list. Nothing touches colliders, walk mesh, camera
  collision or game state.
- The depth and shadow passes cut the same way as the forward pass.
- No per-frame allocation and no reflection.
- Privacy check clean. No Settings, ProjectSettings or Packages changes.
