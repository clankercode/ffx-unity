# Lane B100 `kilika-flora`: Remastered plants sit on something in Kilika, and the splinters are see-through again

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the Remastered plants: lanes R6 foliage and R9 flora (`docs/lanes/briefs/R6-foliage.md`, `R9-flora.md`),
  `Runtime/Look/Flora/` (`FloraBushes.cs`, `FloraGroundCover.cs`, `FloraDetail.cs`, `FloraBatch.cs`,
  `FloraUnderwater.cs`) and `Runtime/Look/Foliage/`: where each plant is placed (walk mesh, room parts, a height
  test, the water level), and the rule that keeps plants out of towns and indoors (R9 review fix 4b96612);
- the room's materials: alpha cut and blended layers (`ClassicMaterials.cs`, the map's blended-layer count in the
  log line `room part(s) with N blended layer(s)`), and lanes R7/B57/B65/B75 that touched Remastered materials
  since R9.

Write in English. One commit per step (or more).

## The bugs (owner, 2026-12-06)

> "map 46 (residential area), my save 79, you can see some vegetation in the screenshot which is spawned from our
> remastering, but it's spawned in the air so obviously looks a bit out of place. also some of the textures aren't
> properly transparent where they should be now (wood splinters)."

The owner's picture (Remastered, ×?, map 46 `ptkl13`, Kilika's residential area over the water):
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-79/owner-map46-flora-splinters.png`. Circled: six
yellow-green plant tufts floating over the water beside the boardwalk, on nothing. Boxed: the broken wooden posts'
splintered tops, drawn as solid quads where the texture's alpha should cut them out.

## What to do

1. **Plants in the air: find why, with evidence.** Log each plant the room gets (its source: walk-mesh triangle,
   room part, or ground-cover sample; its position and the surface under it). Candidates, not conclusions: plants
   placed on the walk mesh's edge triangles that extend past the boardwalk over water; plants placed on a room
   part that is a blended layer, a water plane, or a hidden/alpha-cut part; the "on ground" ray test hitting
   nothing and keeping the sample's height; Kilika not counted as a town (the R9 rule) so plants grow on boardwalks.
2. **Fix it:** a plant needs a solid, visible, upward-facing, non-water surface under it within a small distance;
   no plants on boardwalks and docks unless they sit on soil or a planter; Kilika's town rooms follow the town rule
   (say which rooms you class as town and why). Keep Besaid's and the Mi'ihen/Djose plants as they are (before and
   after pictures of two rooms there).
3. **Splinters see-through: find why.** Compare Classic and Remastered on the same view, and 060/061/062 if you can
   (the owner says "now": it was right before). Find which material or pass loses the alpha cut (the Remastered
   material swap, the shadow-caster pass, anti-aliasing (MSAA alpha-to-coverage), the depth prepass, the R10
   falling-water or B75 look-switch changes) and fix it so alpha-cut parts cut in every look and every pass.
4. Look at other alpha-cut parts in Kilika's rooms (thatch, banners, ropes) and Besaid's (palm leaves) for the same
   problem.

## Saves

The owner's save 79 is `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-79/ffx_079-kilika` (read-only;
copy into your own run folder for `--loadpack=`, never write or commit it, delete your copies when done). Developer
saves for the rest.

## Checks

- EditMode tests for the placement rule (no surface, water or a blended layer under it: no plant) and for the
  alpha-cut material rule.
- Pictures from the owner's view in map 46, both looks, before and after; two other Kilika rooms; two Besaid rooms.
- The plants' cost before and after (main thread, render thread, GPU; mean and p95/p99).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` (RULES: test only what you touched), `tools/xleft.sh sweep 7 15 27` (exact) if you touch materials or
  shared passes.

## When done

Write `.scratch/kilika-flora/REPORT.md` in the worktree, first line `ready <sha>`: the cause of each bug (with
evidence), the fixes, the pictures, the cost, the EditMode totals. Commit it with `git add -f` as the last commit,
and stop. A review follows (RULES).
