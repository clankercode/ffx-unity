# Lane B120 `clear-gaps`: no camera clear colour showing through gaps in any room

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance": a one-room bug is a general problem.
- `docs/lanes/BACKLOG.md`, the entry "Kilika's dark-blue band across the sea".
- B115's review, which found the cause: `.scratch/landed/see-through-circle/REVIEW.md` (finding 1) and its picture
  `.scratch/landed/see-through-circle/review/kilika-blue-band.png` (main tree; copy what you need into your
  worktree's `.scratch/clear-gaps/`).
- Where the clear colour comes from: `StateView3D.cs` (`_lookBackground` from `s.Look.Background`, then
  `SkyToggle.Background`), `SkyToggle.cs` (lane B88, `--no-sky`), and the room's sky renderers
  (`StateView3D.SkyRenderers`).

Write in English. One commit per step (or more).

## The problem

In Kilika (map 46 `ptkl13`), from the Third-person camera looking down, a solid RGB(26, 34, 114) band runs across
the sea, in both looks and with every Water setting. It is the camera's clear colour: rays pass over the far straight
edge of the harbour water sheet (mesh 42, flat at y = 0.4, x -171..189, z -11..109) and under the bottom rim of the
distant ocean cylinder (meshes 29/30, radius 1219.6, y -93.7..-0.1) into nothing. With `--no-sky` the band turns
the grey 64 clear, so it is the clear colour, not a mesh.

The game's own camera never looks from there, so the game never shows the gap. FFXU's Free, Third and First person
cameras do, and so will other rooms with the same kind of gap.

## What to do

1. **Find what the game would show there.** Check what the game draws behind its scenery in such rooms: its own
   clear colour per room (`s.Look.Background`), a sky dome, a far sea mesh, fog. Pick the fill that looks right for
   every room, not only Kilika. Candidates, best first:
   - extend the far scenery's bottom rim (a skirt mesh made at load time, below the rim, in the rim's own material
     and fog), so the far sea or land continues down to the horizon;
   - or a horizon fill drawn after opaques where depth is still empty and the camera looks below the horizon: the
     colour of the nearest scenery edge or the room's fog colour, not the clear colour.
   Classic must look exactly like the game from the game's camera (the sweep stays exact), and Classic in FFXU's own
   cameras should not show the clear colour either.
2. **A census of every 3D field room**: for each room, from a few FFXU camera positions (Third person at the
   leader's usual spots, Free at a raised angle), the share of pixels where the clear colour shows below the
   horizon. Do it offline from the room meshes where you can (ray-cast against the room's own triangles), live only
   to confirm. List the rooms with gaps, then show the fix closes them all.
3. **Settings:** none needed unless the fix has a real cost; if it does, put it under Graphics with the cost shown.

## Checks

- EditMode tests for the rule (skirt generation or the fill's decision), `tools/unity.sh check`,
  `tools/unity.sh test EditMode <your filter>`.
- Pictures on x-left windowed, both looks: Kilika `ptkl13` from Third person (before/after, same spot), plus the
  three worst rooms from the census.
- `tools/xleft.sh sweep 7 15 27` stays exact; cost on x-left `--exclusive` in Kilika (main-thread work, render
  thread, GPU, mean and p95/p99).

## When done

Write `.scratch/clear-gaps/REPORT.md` in the worktree, first line `ready <sha>`: the cause, the rule, the census
(rooms with gaps before and after), the pictures, the cost and the test totals. Commit it with `git add -f` as the
last commit, and stop.
