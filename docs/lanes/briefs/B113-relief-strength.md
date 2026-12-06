# Lane B113 `relief-strength`: surface bumps far too strong on smooth tiles (every room, not one floor)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; "Fix the general problem, not the one room" applies directly);
- the relief code: `Runtime/Look/Flora/FloraPathDetail.cs` (R12, the paving/path relief bake and its per-kind
  `_PathReliefScale`, `PathKind.PavedStone` 1.45 / parallax .012 / crevice AO .28), `PathPavingRules.cs`
  (`Classify`: what counts as paving), `PathRelief.cs`, `Resources/PathReliefBake.shader`, `FloraPathSurface.hlsl`,
  `Resources/FloraPathMap.shader`; and anything else in Remastered that derives normals from the colour texture
  (search `ddx`/`ddy`, height-to-normal, Sobel; e.g. `Look/Underwater`, `Map/Resources/MapSlab.shader`).
- R12's brief and review: `docs/lanes/briefs/R12-kilika-woods.md`, `.scratch/landed/kilika-woods/REVIEW.md`.

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06 22:05)

> "the bump mapping that is on kilika temple cloister of trials floor is intense. I suspect this might be general
> but haven't checked other places yet. The outdoors steps at kilika aren't as bad as inside but still probably too
> much. there are parts that should look bumpy (like embossed logos) but the general tile should seem smoother than
> it does."

## What to do

1. **Find every surface that gets FFXU relief** and why: run the classifier over every room (offline from the classic
   library, or a census self-test over the rooms the developer saves and `--warp` reach): per room, materials taken as
   PavedStone / OvergrownPath, their triangle counts, indoor or outdoor. Note which are smooth made floors (temple
   tiles, cloister floors, polished stone) that were never meant to look like rough paving.
2. **Relief from the texture's real structure, not its colour noise.** A smooth tile with painted speckle or a
   gradient must come out nearly flat; joints between tiles and real raised shapes (embossed logos, carved reliefs)
   keep their relief. For example: strength from the texture's large-scale structure (band-pass the height, keep the
   joint/edge signal, drop high-frequency colour noise), an overall strength well below today's, and a per-material
   strength that falls with how uniform the tile is. Indoors (no sky, a ceiling over the walk mesh) gets less than
   outdoors unless the surface is rough stone.
3. **Same rule everywhere.** No room or material lists. The census from step 1 shows, per room, the mean and max
   relief strength before and after.
4. Keep the cost (bake time per room, main-thread, render, GPU; mean and p95/p99) at or below today's.

## Checks

- EditMode: the strength rule on synthetic tiles (smooth speckled tile → near flat; tiled grid → joints kept;
  embossed motif → kept). `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`.
- Pictures, Remastered, x-left windowed, before and after at the same view: the Kilika cloister of trials floor (the
  owner's room; find it from the room list, e.g. `klyt`/Kilika temple trials), the Kilika outdoor temple steps,
  Kilika woods paving (R12's own, must still read as paving), Besaid temple floor, and one Luca or Mi'ihen surface.
  Crops at 2x where the bumps show.
- `tools/xleft.sh sweep 7 15 27` (Classic unchanged).

## When done

Write `.scratch/relief-strength/REPORT.md` in the worktree, first line `ready <sha>`: the census table, the rule,
the pictures, cost, test totals. Commit it with `git add -f` as the last commit, and stop.
