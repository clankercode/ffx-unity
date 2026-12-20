# B549 macalania-forest: more of the game's own plants, light and living wood in Macalania Woods

Round 3 of B532 for the Forest, built from the owner's picks on the redesign gallery
(http://x-boss:10435/ffxu/macalania-redesign/index.html, answers in
`~/served-html/ffxu/macalania-redesign/answers.json`, 2026-12-18 01:51):

- Forest: **F3 "More of the game's own plants"**. The owner's note: "also some of light + living wood" (F1 and F2).
- Build: **"Shader work first, keep the current look until it lands"**. Blender hero meshes are B550.

Starts after B548 macalania-lake is ready. Branch from `lane/macalania-crystal-look` (both lanes touch
`FloraMacalania.cs`; merge B548's branch whenever it moves). Leave `maca*` rooms to B548.

Also (2026-12-20 report audit): `.scratch/owner-2026-12-20z/reports/2026-12-18_0152_mcfr00/` (build 236): "on the
branch to the left of yuna, there is a few crystals that are hovering in the air and look a bit weird." Every crystal
piece in the forest sits on its branch or the ground (root it to the surface under it), checked in mcfr00 at the game
camera. This lane was briefed 2026-12-18 but never started; start it from `ffxu-dev` now (B548 has landed).

## Read first

- `docs/lanes/briefs/B532-macalania-crystal-look.md`: the owner's report in mcfr02 ("the textures for the remastered
  plants and things in macalania are a bit off and noticeable") and the visual-only rule.
- `.scratch/macalania-crystal-look/fable/REVIEW.md` in the B532 worktree: no carpet, no flowers, no cut-out leaves;
  re-instance the game's own plant meshes; light pools of each crystal's own colour; bark grain glowing in patches.
- The mockups: `fable/out/F3-*.png` (picked), `F1-*.png` (light), `F2-*.png` (living wood). mcfr02 is the fair shot.
- `docs/lanes/briefs/B548-macalania-lake.md`: the sister lane; share its tools and census format.

## Do

1. **More of the game's plants.** Find the game's crystal-plant submeshes in the forest rooms. Place more instances of
   them at trunk bases, root joins and path edges, off the walk mesh, with the near-camera clear zone. They are the
   same models and textures, so they match by construction. Vary scale and rotation within what the game does. No
   2D cut-outs.
2. **Light.** Each game crystal (ours and theirs) casts a soft pool of its own colour on the ground and bark nearby;
   faint shafts through canopy gaps; a few slow motes near the plants. The room gets richer, not brighter overall.
3. **Living wood.** The bark's own grain glows faintly in patches along trunks and roots (an emission term from the
   albedo's high-pass, masked by noise and height), like mcfr04 already does in the game. Patchy, never a uniform
   glow, never reading as moss.
4. **Replace the current look in `mcfr*` only when the new one lands**; keep the old looks behind `--crystal-look=`.
5. **Fix the class.** Every `mcfr*` room (B532 census: mcfr00-mcfr04, mcfr12-mcfr14), with a census of plants added,
   lights and wood per room. mcyt rooms stay at 0.
6. **The bar is high** (the owner called round 2 "20% of the way"). Judge your own frames against Classic and the
   mockups at the game camera before showing anything.

## Owner gallery

A choice gallery at `~/served-html/ffxu/macalania-forest/` (per-shot compare viewer, Classic as reference media),
listed in `galleries.html`, shots mcfr00, mcfr02 and one more room. Run its server with `setsid` on a fixed free port,
logging to `~/served-html/ffxu/.macalania-forest-server.log`. Tell the lead the URL.

## Checks

As B548: `tools/unity.sh check`, filtered EditMode with `tools/check-test-filter.py`, live on x-left with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-forest`, developer saves only, sweep `7 15 27`, cost before/after in
mcfr00 and mcfr02, Classic unchanged.

## Owner rule

Visual only: no colliders, walk-mesh, camera-collision, map or game-state change.

## When done

`.scratch/macalania-forest/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
