# Lane R11 `water`: Remastered water you can see into, with real reflections

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree) and the design spec's sections 7.5
  and 7.6 (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): what ships and what never does;
- how FFXU draws the game's water today: `Runtime/ClassicMaterials.cs` (`IsWater`, `Apply`: the "Water" family,
  `REFRACTION_ENABLED` drawn post-transparent with premultiplied blend, `RenderQueue`), `Shaders/Resources/
  ClassicWater.shader` (two water textures, two normal maps, the reflection cube `_Cube`), `TextureFetcher.BindWater`
  (the game's cube, or the map's `tex/reflection*.dds`);
- the Remastered passes that touch water: R3 caustic-glass and `Look/Caustics/`, R8 underwater and B93
  underwater-2 (under the surface; not yours), R10 falling-water, R6/R9 foliage and flora (`FoliageRuntime.WaterLevel`,
  `WaterArea`), B65 look-fixes (Kilika's river already has a mirrored "reflection" part from the game:
  `FloraUnderwater.cs`, aeda147b), lane fx-reflections (0f7cc0e, the framebuffer-copy flip), `Look/LookPasses.cs`,
  and B67/B75 (live look switch: every Remastered pass turns on and off live);
- lane B100 kilika-flora (running): distant picture cards over the water draw as solid navy rectangles; it may move
  the water's or the cards' render queue. Merge `ffxu-dev` often and keep its fix.

Write in English. One commit per step (or more).

## The request (owner, 2026-12-06)

> "here, we can see through the water a bit to the sea floor which is useful in this case because it makes me think
> we should be able to see through the water more in general. also in remastered gfx the water should show some
> actual reflections like it would irl."

The owner's picture (Remastered, Kilika dock, map 43, from above):
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-water/owner-map43-dock-water.png` (read-only). The sea
floor shows faintly through the water near the boardwalk; elsewhere the water is a flat, opaque blue texture with
no reflection of the boardwalk, the huts, the palms or the sky.

## What to do (Remastered only; Classic keeps the game's water exactly)

1. **Survey.** List every water surface kind the game has (sea, lagoons, rivers, pools, Luca's harbour, Macalania's
   lake, the Moonflow, battle-scene water): its material switches, whether a sea floor is modelled under it, whether
   the room already has the game's own mirrored reflection geometry. Pictures of six of them in both looks.
2. **See into the water.** Clear water in shallows, tinted by depth: how much shows through depends on the depth of
   the scene behind the surface (the camera depth texture) and the view angle (Fresnel), with an absorption colour
   from the game's own water colour so each place keeps its colour. Deep water stays deep. Where no floor is
   modelled, fall back to the game's look (no void showing through).
3. **Real reflections.** The boardwalk, huts, palms, characters and sky reflected on the water, rippled by the game's
   own normal maps, strongest at grazing angles. Pick the method by cost and quality, with evidence: a planar
   reflection (the room drawn once more mirrored about the water plane, at reduced resolution, characters
   included), screen-space reflections with the cube as fallback, or both. Never double a room's existing mirrored
   reflection parts (drop or blend them). Reflections move smoothly at 60+ fps and every game speed (the owner:
   all 3D animation smooth).
4. Keep the game's waves, colours, foam and refraction look; this adds depth and reflections, it does not replace
   the water's character. A Graphics setting "Water: Classic / Clear / Clear with reflections" (default the last in
   Remastered), live-switchable (B67), with a low-cost reflection quality step if the planar route is chosen.
5. **Show the owner options** with the choice-gallery skill on served-html: the owner's view and two others
   (Besaid's lagoon, Luca or Macalania), as stills and a short 60 fps clip each: the game's water, two clarity
   levels, and the reflection method(s) you tried, each with its cost. Give the lead the URL.

## Saves

The owner's saves 71 and 72 (Kilika dock, the room in the picture) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/` (read-only; copy into your run folder for
`--loadpack=`, never write or commit them, delete your copies when done). Developer saves for Besaid, Luca,
Macalania and a battle on water.

## Checks

- EditMode tests: the depth-to-clarity rule (shallow clearer, deep tinted, no floor falls back), the reflection
  plane from a room's water (height, area), Classic untouched (the water material's state in Classic equals today's).
- Cost (RULES: frame time is work): main thread, render thread and GPU, mean and p95/p99, before and after, in the
  owner's room and a big open water room; aim for about 0.5 ms of GPU at 2560×1440 and say plainly if the
  reflections need more.
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your test classes>` while you work; this touches shared
  look passes and materials, so the full EditMode suite once before ready and `tools/xleft.sh sweep 7 15 27`
  (Classic exact).

## When done

Write `.scratch/water/REPORT.md` in the worktree, first line `ready <sha>`: the survey, the method and why, the
gallery URL, the pictures and clips, the cost, the test totals. Commit it with `git add -f` as the last commit, and
stop. A review follows (RULES).
