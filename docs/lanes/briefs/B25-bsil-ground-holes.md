# Lane B25 `bsil-holes`: square holes in the ground on map 20 (bsil02)

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-05: "some textures on map 20 on the ground don't draw right, leaves square holes. In the middle
of the T intersection." To reproduce, load the owner's save 27.

- **Map 20** is `/map/bsil/bsil02/`, on Besaid island. The reference manifest `.scratch/refs/gd-ffx/manifest.json`
  says so.
- **The owner's save 27** is in the main tree, read-only:
  `.scratch/owner-2026-12-05/map20/ffx_027-map20-holes`. Copy it into your worktree's `.scratch/` and load it with
  `--loadpack`. Delete the copies on x-left when you're done, and never write to the original.
- **Developer save 7** is on the same map in the reference manifest (`ux/autosave.png`). Use it for checks that
  must run without the owner's save.

## What to find

The holes are square, in the ground, and in one place. That points at whole quads or tiles of the ground mesh,
not at a lighting or shading fault. Find which of these causes it, or another cause, with evidence:
- a ground tile's texture is missing or failed to load, and the fallback draws nothing (as Tidus's hood once did:
  B2b `world-fixes`);
- an alpha-tested or blended decal layer drawn with the wrong blend, cutoff or queue, so that it punches through or
  is hidden;
- a texture animation (B19 `room-animations`) leaves a frame empty or uses a wrong UV rectangle;
- the polygons are culled: the winding is wrong, or they are flagged hidden;
- a depth problem between the ground and a decal on top of it.

Compare with the game's own picture: the gd-ffx reference for that map, and a Classic capture. Check the build the
owner played (027, d0480d3) and `ffxu-dev`. `znkd-sky` (4bec9c2) changed transparent render order after 027, so
say whether that changes the holes.

## What to build

The fix at its cause, in the importer, the native reader or the Unity side, whichever it is. The fix must also
cover other maps with the same pattern: say which maps you checked.

## Checks

- **Pictures, before and after:** the T intersection on the owner's save 27 and on developer save 7, in both looks,
  at the same camera.
- **A self-check or EditMode test that fails on the old code:** for example, no ground polygon of the map draws
  with zero alpha, or every ground texture the map names resolves.
- **A sweep of the saves your change can touch.** If the fix is in a shared path (the importer, the materials),
  name the saves and maps it affects and sweep those. No full sweep: the lead runs that.
- **x-left runs** with their GPU lines (the shared lock by default).
- **Gates:** native tests, clippy, EditMode tests, the Unity check, a Linux build and the privacy check.

## Files

You own the fix where its cause is. Keep each change small and named in your report. Don't change the render-order
code `znkd-sky` landed (`ClassicMaterials.EffectiveRenderOrder`) without telling the lead first.

Commit in your worktree as `lane(bsil-holes): ...`. Before "ready", run a review-and-fix pass with an independent
Opus reviewer at effort high or medium (never xhigh). Report only at milestones, in at most 400 words.
