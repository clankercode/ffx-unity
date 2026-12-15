# B393 desert-sand: Sanubia's sand effect (a sphere of faces) and the sand flicker

Owner reports, build 193/194, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied):

1. `.scratch/owner-2026-12-15c/reports/2026-12-15_1740_bika03/` (a cutscene): "some flickering issues with the sand. hard to pin down exactly what, but looks bad."
2. `.scratch/owner-2026-12-15c/reports/2026-12-15_1743_bika03/`: "re flash of sand textures ... happens like once a second maybe, or more." The owner recorded
   it: `~/2026-12-15 17-42-13.mp4` (last ~5 s, ×1) and `~/Videos/Screencasts/Screencast_20261215_174048.webm`.
   You may read these two files (extract frames with ffmpeg into this worktree's `.scratch/desert-sand/`, gitignored;
   never copy them anywhere else, never commit them).
3. `.scratch/owner-2026-12-15c/reports/2026-12-15_1747_bika03/`, `.scratch/owner-2026-12-15c/reports/2026-12-15_1747_bika03_2/`: "there's like a sand effect on the screen in a sphere kinda
   shape and some of the faces show and some don't, so it's kinda obvious and ugly". In the screenshot a faceted
   translucent shell hangs in the sky left of Tidus.

## What is known

- Sanubia Desert West, map 138 `bika03`. Likely the game's sand-wind effect drawn through FFXU's effect path (effect
  replacements, `EffectDrawFilter`, B331's flicker classifier, B67/B76 effect capture) or its sort/cull in the
  Remastered look; compare Classic in the same spot. The flicker may be the same effect (faces popping in and out) or
  ground textures (mips, relief B113, flora B199).

## Do

1. Reproduce in a developer save at Sanubia (`docs/rooms-3d-census.md`, the debug launcher) in both looks; find what
   draws the shell and why faces appear and vanish (sort, cull, depth, alpha, per-face fade); find what flashes about
   once a second.
2. Fix the cause for the class (every room's effects of that kind), not one room; Classic must match the game.
3. Tests that fail first where the cause allows (the rule, the effect id).

## Checks

- `tools/unity.sh check`; touched tests; live pictures/clips before/after at the owner's spot, both looks (60 fps clip
  for the flicker); sweep 7 15 27 exact.
