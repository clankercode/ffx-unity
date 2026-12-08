# B143 faceted-models: smooth shading on high-detail and smoothed models

Owner bug (2026-12-07): "high res models sometimes don't have smoothed normals maybe? looks polygonal sometimes."
In `docs/lanes/BACKLOG.md` under the B116 `hands-smooth` follow-ups, item (4).

## What is known

- B116 `hands-smooth` (8796b7e1) added smoothed hands by default and an experimental High-detail field-model setting
  that swaps in the `c10x` models (never in battle). Its code: `LoopSubdivider`, `NormalSmoother`
  (`SplitNormalPositions`, a backface cutoff for cards), `ModelRetarget`, `HighDetailClothDrape`. Review notes:
  `.scratch/landed/hands-smooth/REVIEW.md`.
- The owner didn't say which character or room; they said "sometimes", in field play.

## Do

1. **Find the faceted faces.** For each party member and a few NPCs, with High detail on and off, in both looks, take
   close-ups (x-left, a fixed camera, flat lighting and a raking light) and measure: per mesh, the share of
   vertices whose normal differs from the smooth (angle-weighted) normal at the same position by more than, say,
   20°, excluding real creases. Check the candidates: `NormalSmoother` splitting at UV seams or by position keys
   that don't match, the backface cutoff hitting non-card meshes, the swapped `c10x` models' own flat normals,
   skinning or the cloth drape replacing the smoothed normals each frame, normals not renormalised after skinning,
   tangents left from before smoothing, and the Classic and Remastered shaders using vertex or face normals.
2. **Fix the shared cause for every model** (RULES), keeping hard edges that are meant to be hard (armour, weapon
   blades) and costing nothing per frame where possible (do it at load).
3. **Prove it.** Before/after close-ups of each party member in both looks (copied under
   `.scratch/faceted-models/`), the per-mesh measure before/after, load time and per-frame cost, `tools/unity.sh check`
   and `tools/unity.sh test EditMode ModelDetail` (plus filters for code you touch).

## When done

`.scratch/faceted-models/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): which models were faceted and
why, the fix, the measure and pictures before/after, cost, files changed, tests run.
