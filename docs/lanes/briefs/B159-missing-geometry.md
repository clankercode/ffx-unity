# B159 missing-geometry: scenery that should be drawn always is (both looks, every aspect)

Owner bug reports (2026-12-08, builds 090/091):
- ptkl02 (Remastered): "building is invisible in remastered mode. with classic gfx it renders fine" (picture of
  Classic in the next report); "Can see through a bunch of stuff in bg here"; "the ship/boat isn't rendering in
  remastered (this is classic)".
- cdsp02 (the Oblitzerator fight): "invisible part of crane"; "crane is invisible in both remastered and classic,
  btw".
- lchb01 (Remastered, widescreen): "the flag on far left will appear and disappear depending on its position when
  viewed on widescreen".
- ptkl16 (Remastered): "lady will pop in at end of pier ... culling or npc visibility sometimes is a bit too eager"
  (the next report shows her far left of the screen).

These are one class: geometry the game draws that FFXU doesn't, or culls too early. Fix the shared causes, then
prove it on every room, not only these.

## Do

1. **Diagnose each case** with the room loaded: is the mesh imported, created, enabled, culled (CPU frustum,
   bounds, occlusion, `camera-cull` B35, the room-aspect/widescreen frustum B51/B11), hidden by a Remastered pass
   (relief, see-through B104/B115, rooms-3d R13, water, flora, SSAO/depth prepass, a material with alpha 0 or a
   failed shader), drawn behind the backdrop, or never read (a map layer, a setup/battle-scene object, a texture
   animation that hides it)? Classic draws ptkl02's building and ship, so compare the two looks' draw lists there.
   The crane is missing in both looks: compare against the game's own draw list for that battle scene.
2. **Fix the causes generally**: e.g. bounds that don't cover skinned or animated parts, a frustum built from 4:3
   while the window is 21:9, a Remastered replacement that drops a submesh, an object class not loaded in battle
   scenes. Each fix covers every room with the same cause.
3. **NPC pop-in** at ptkl16: an NPC visible to the game but culled by FFXU's distance/visibility rule. The game's
   clip distance (`ChrSetClipZ`) hides characters on purpose; only FFXU's own early culling is the bug.
4. **An all-rooms census** (RULES "fix the class"): for every field room (and the battle scenes reachable from a
   devsave), count the game's drawn meshes vs FFXU's drawn meshes in each look at 16:9 and 21:9, and list rooms
   where FFXU draws fewer. Fix what the census finds with the same causes; list the rest in the report.

## Saves

Owner save copies (read-only; copy into your run folder for `--loadpack=`, never write or commit them, delete your
copies when done), under `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/`:
- `2026-12-08_1826_ptkl02/last-save/ffx_109` (+ `quick-save/`), `2026-12-08_1839_ptkl02/last-save/ffx_113`;
- `2026-12-08_1947_cdsp02/last-save/ffx_180` (just before or after the Oblitzerator fight; use the battle self-test
  options to start the fight if needed);
- `2026-12-08_1935_lchb01/last-save/ffx_158` (the flag);
- `2026-12-08_1732_ptkl16/last-save/ffx_000` (the pier).
Each folder has the owner's `screenshot.png` (and `map.png`) and `report.md`. Developer saves for the census.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode <your filters>` (culling, viewport, the touched passes).
- Live: before/after pictures of each case, both looks, 16:9 and 21:9, under `.scratch/missing-geometry/` (never in
  git); the census table; `tools/xleft.sh sweep 7 15 27` exact; cost (main-thread work, render, GPU; mean, p95) in
  two busy rooms before/after.

## When done

`.scratch/missing-geometry/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): each case's cause and fix,
the census before/after, pictures, cost, files changed, tests, owner-check text.
