# Lane R12 `kilika-woods`: Remastered Kilika woods: vines, still air, paving with depth, plants between the stones

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree) and the design spec's sections 7.5
  and 7.6 (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): what ships and what never does (everything
  here is made by FFXU, from code or our own textures; nothing of the game is copied out);
- lanes R6 foliage and R9 flora (`docs/lanes/briefs/R6-foliage.md`, `R9-flora.md`), `Runtime/Look/Foliage/`
  (`FoliageRules.cs`: wind per plant class, `Foliage.hlsl`) and `Runtime/Look/Flora/` (`FloraBushes.cs`,
  `FloraGroundCover.cs`, `FloraDetail.cs`, `FloraMoss.cs`, `FloraMossSurface.hlsl`, `FloraTextures.cs`): how plants
  are placed, drawn and swayed, the moss on surfaces, the per-room rules;
- lane B100 kilika-flora (running): its placement rule (a plant needs solid, visible ground under it) fixes the
  floating plants in Kilika's woods. Build on it: merge `ffxu-dev` when it lands, and until then do the parts that
  don't place plants first (the still air, the paving).

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "also could add for remastered version: some more vine-type stuff, we probably don't need the plants to move like
> in besaid here cause the air will be much stiller. Also could add some bump map to the paved (and overgrown)
> pathways + some vegetation sticking out from in between rocks/paving stones. kilika woods at my save 86."

Kilika's woods are the `klyt` rooms (the owner's save stands in `/map/klyt/klyt00/`).

## What to do (Remastered only; Classic stays exactly the game's)

1. **Still air.** A per-area wind strength: Besaid's coast keeps its breeze; Kilika's woods (and other dense forests:
   Macalania's woods, the Calm Lands' edge where it fits) get a near-still canopy (a slow, small drift, no flutter).
   Say where the value lives (a table by map family) and list which areas get which.
2. **Vines.** Hanging and climbing vines in the woods: from branches and canopy parts down (catenary or hanging
   strands, leaves along them), and up tree trunks and rock faces. Placed from the room's own geometry (trunks,
   branch undersides, rock walls), never over the walk path's head room or through characters, never floating.
   Our own geometry and textures. LODs or a draw distance so the cost stays small.
3. **Paving with depth.** The paved and overgrown paths get a normal map (and parallax or a height-based look if
   cheap) made from the game's own path texture at runtime (a height from its luminance and edges: stones raised,
   joints sunk), lit by the scene light and R7 shadows. It must line up with the stones the texture shows. Only
   path and paving materials (say how you pick them), not walls or wood.
4. **Plants between the stones.** Small grass tufts, moss and tiny ferns in the paving's joints and at the path's
   edges, placed from the same height map (in the sunk joints), sparse in the middle of the path, more at the edges
   and in the overgrown parts. Never on the stones' tops in the walking line.
5. A Graphics › Remastered row for each new part (Vines, Path detail) so the owner can compare, live-switchable
   (B67).

## Saves

The owner's save 86 (Kilika woods, klyt00) is
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-woods-86/ffx_086-kilika-woods` (read-only; copy it into
your run folder for `--loadpack=`, never write or commit it, delete your copies when done). Developer saves for
Macalania's woods and Besaid (to show Besaid's breeze is unchanged).

## Checks

- EditMode tests: the wind table (Kilika woods still, Besaid unchanged), vine placement (hangs from a surface, clears
  the walk path's head room, never floats), the joint finder on a made-up paving texture (tufts only in joints).
- Pictures before and after, Remastered, in the owner's view (klyt00) and two other woods rooms, plus Classic in one
  (unchanged); a 60 fps clip in klyt00 showing the still canopy and the paving under a moving camera.
- Cost (RULES: frame time is work): main thread, render thread and GPU, mean and p95/p99, before and after in klyt00,
  and the room set-up time (the foliage room hitch must stay small: B83 got it to ~2.5 ms worst frame).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` while you work; this touches the shared
  foliage/flora passes, so the full EditMode suite and `tools/xleft.sh sweep 7 15 27` (Classic exact) once before
  ready.

## When done

Write `.scratch/kilika-woods/REPORT.md` in the worktree, first line `ready <sha>`: what was added, the wind table, how
paths are picked, the pictures and clip, the cost, the test totals. Commit it with `git add -f` as the last commit,
and stop. A review follows (RULES).
