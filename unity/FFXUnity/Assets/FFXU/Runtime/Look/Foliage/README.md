# Foliage (lane R6): the game's plants, upgraded by rules

The Remastered look's plants: wind on the game's own leaves and grass, an underwater current, light through the
leaves, variety from plant to plant, and generated grass on the ground the game paints as grassy. Nothing here
names a file of the game's: rules recognise plants in any room by what their materials do and what their textures
look like, so the same system runs in every room. Started on Besaid (2026-12-05).

## What Besaid has (the census)

`tools/foliage-census.py` over the 16 3D rooms of Besaid (beach, port, crossroads, valley, ancient road,
waterfall way, promontory, village slope, village, lodge, temple), 1467 materials:

| Class | Materials | What it is | How the game draws it |
| --- | --- | --- | --- |
| Leaf card | 121 | Bushes, creepers, broad banana-like leaves, ferns, the water plants of the valley | Alpha-tested (cut at 0.5) textured cards, mostly two-sided, lit by painted vertex colours; most carry the game's own morph sway (a two-key blend shape on a 30 Hz clock) |
| Grass card | 71 | Grass tufts, reeds, the village's tall grass | Upright cut cards, a few triangles each; most with the game's morph sway |
| Frond | 6 | Dry palm fronds, palm-head clusters | Cut, two-sided, brown |
| Ground grass | 41 | Grassy ground and grassy path edges | Opaque ground textures, green with earth showing through |

Trees are made of these: a trunk (an opaque bark texture, left as is) under clusters of leaf cards. The valley
(bsil03) and the port's seabed hold the underwater plants: leaf and grass cards whose bounds sit below the room's
water plane (6 units under it in the valley). The temple's rooms hold almost none.

The rules (`FoliageRules.Classify`, same thresholds as the census):

| Rule | Class |
| --- | --- |
| Cut, over 15% of the texture cut away, a ragged edge (> 3), mostly green or yellow-green | Leaf, or Grass when upright, low and very green |
| Cut, ragged, two-sided, coloured (saturation > 0.25) | Frond |
| Not cut, level, mostly green and saturated | Ground (generated grass grows here) |
| Water, anything else | Left as the game draws it |

A straight cut (a fence, a window), a grey cut card (a seagull, cloth) and pale green walls are left alone.

## The approaches (the investigation's proposal)

| | A. Motion and shading on the game's own plants | B. Generated grass on grassy ground | C. Replacement plants |
| --- | --- | --- | --- |
| What | Per-vertex bend weights from each plant's own shape; world-space wind with travelling gusts; an underwater current below the room's water; light through leaves; per-plant tint | GPU-instanced blades scattered on ground the rules call grassy, coloured from that ground's own texture, faded with distance | Recreated trees and bushes placed where the game's plants stand |
| General | Fully: every room, no data per room | Fully: every room with green ground | Needs an asset set and a matching rule per plant type |
| Ships | Shaders and rules only | A generated blade mesh and shaders | Generic original plant assets |
| Cost | A vertex stream per plant part; no new draws | One instanced draw per grassy material | New meshes and draws per plant |
| Risk | Low: the game's art, moving | Medium: colour must sit on the painted ground | High: style mismatch with the game's art |

Proposed and built: A and B together, behind one setting. C is a later lane if the owner wants it.

## How it works

- `FoliageRuntime` (Remastered only; `--look=classic` and the sweep never reach it): when a room is shown, each map
  material is measured once (its cut and two-sidedness from the classic material, its texture from a 32 x 32 copy
  read back once, the shape of its triangles), `FoliageRules` classify it, and each plant part draws with a copy
  of its material on `FFXU/Foliage/Map` and a copy of its mesh with each vertex's bend weight, seed, sway and kind
  in `TEXCOORD7` (`FoliageRules.Weights`: a plant is a welded island of triangles; an upright one is anchored at
  its lowest point, a flat or hanging one at its middle). Grassy ground goes to `FoliageGrass`.
- `FoliageMap.shader` + `FoliageSurface.hlsl`: the classic map surface (`ClassicSurface.hlsl`, unchanged) with the
  wind moved in after its vertex stage and the leaf shading after its pixel stage. The game's morphs, UV
  animations, fog and tone curve all still run.
- `Foliage.hlsl`: the wind (gust fronts that travel along the wind, a per-plant flutter), the underwater current
  (a slow swell, no gusts, chosen per vertex by depth under the room's water) and the shading. The clock is the
  game's update count drawn between updates (`GameStateView.Alpha`): it stops with the game, runs faster at x2,
  and is smooth at any frame rate.
- `FoliageGrass`: the generated grass (lane R6 helper; see its own comments). It grows only on the ground: each
  blade must stand within 8 m of the room's walk mesh and near its height (`FoliageRuntime.OnGround`), and a grassy
  part that is mostly off the ground grows nothing. The beach's only "grassy" material is the flat tops of its tree
  canopies, so the beach grows no blades; the crossroads and the village grow on their real grass.
- Under water means below the room's water surface and within its extent over the ground, so a pond above the
  village floor leaves the village's plants in the wind.

## Settings and flags

- "Foliage: Off / Low / High" on the Graphics page (`UserSettings.Foliage`, default High). Low: less translucency,
  fewer blades, a shorter grass distance.
- `--foliage=off|low|high|on` for a run (before and after pictures).
- `--foliage-grass=off`: the game's plants upgraded (A) without the generated grass (B).
- `--look=classic` forces Off.

## Checks

- `tools/unity.sh test`: `FoliageRulesTests`, `FoliageGrassTests`, `LevelImportGuardTests`.
- `--selftest-foliage=DIR --devsave=7` on the test box: per room, the same held frame in the classic look and the
  foliage look without and with the generated grass (`NN-room-classic.png`, `NN-room-plants.png`,
  `NN-room-foliage.png`), with `--foliage-walk=20,41` to walk on to more rooms (`--devsave=8 --foliage-walk=17/83`
  for the village: the story picks the map), `--foliage-clip=S` for S seconds of every frame at 60 fps while the leader walks, `--foliage-cost=S` for
  the cost (on against off, by turns, uncapped). In each room with plants it also frames, by rule, the densest
  plants above the water, the densest under it (the eye under the surface) and the densest generated grass
  (`FoliageViews`; `NN-room-plants|underwater|grass-{classic,plants,foliage}.png`), because the game's camera often
  looks past them; `--foliage-view-clip=S` adds S seconds of each view at 60 fps with the game running.
  `--foliage-no-views` skips them. Writes `report.txt`; fails when a Besaid room has no plant.

## Applying it everywhere

The rules already run in every 3D room in the Remastered look. Before calling it general, run the census over
every map (`ffx-import map` for each, then `tools/foliage-census.py --import-dir`) and look at the contact sheets
for false positives (green cloth, painted signs) and misses (blue-green or autumn foliage: Macalania's ice
plants, the Calm Lands' grass); then pick saves in those areas for the self-check.
