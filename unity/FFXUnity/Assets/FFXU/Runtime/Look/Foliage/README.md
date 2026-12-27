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
- **Only the plants in view are drawn** (lane grass-cull, `Look/Flora/PlantCells.cs`). The worker sorts each instanced
  layer's buffer (grass, sea plants, ground cover, bushes, detail, joint plants, crystals) into 6.4 m ground cells, each
  with its plants' box and their `Reach`: the furthest a plant's shader can draw it from its place, sway and all. When
  the world camera starts to render, `PlantView` finds the cells in its frustum and nearer than the layer's fade, and
  each run of neighbours in the buffer is one draw, for the colour pass and the depth-normals prepass alike. A change to
  a plant's mesh size or motion must keep its `Reach` in step (`PlantCellsTests`). `PlantView.DrawAll` draws every plant,
  for the check.
- Under water means below the room's water surface and within its extent over the ground, so a pond above the
  village floor leaves the village's plants in the wind.

## Lane R9 `flora` additions (2026-12-06)

Built on R6 under `Runtime/Look/Flora/` (all generic original procedural meshes, shaders, and a 512×512 procedural botanical atlas synthesized in code; Remastered look only, Classic untouched):

- **R6 fixes**: `ProbeSize` raised 32 → 64 and shape accumulated across all parts per material (fixes missed `bsil03` ground-grass); `FoliageKind.SeaPlant` catches one-sided non-green underwater coral/anemones/sea fans (`+166` tris in `bsil00`, `+1082` tris in `bsil03`); `GrassMaxHeight` lowered 25 m → 4.5 m so tall trees no longer classify as grass; thin-leaf subsurface wrap transmission fixes translucency that previously returned zero when not staring into the sun.
- **Size-matched wind**: `TEXCOORD7.w` packs `kind + stiffness` (0.01 small grass .. 0.98 tall tree) and `Foliage.hlsl` blends two seamless harmonic bands (exact multiples of `2π / 1024 s`) so tall trees sway slowly with small crown amplitude while grass and ferns flutter briskly; warped travelling gusts roll visibly across grass fields with subtle tip sheen.
- **Ground cover + edge boost** (`FloraGroundCover`, `FloraEdgeMap`, `FoliageGrass`): denser, taller grass along walk-mesh path borders and against rock walls, plus alpha-cut small pinnate woodland ferns and 3-lobed clover clusters mixed into grassy ground.
- **Moss and lichen** (`FloraMoss`, `FFXU/Flora/MossMap`): procedural velvety emerald/olive moss and pale crustose lichen on opaque rocks, cliffs, stone ruins, tree trunks and roofs, wrapping `ClassicSurface.hlsl` untouched. Uses the room's walk-mesh distance field (`_FloraWalkField`) so walkable paths and floors never grow moss, and suppresses bright dry beach sand.
- **Fuller bushes and ferns** (`FloraBushes`): volumetric alpha-cut leaf-sprig clusters and full 3D pinnate ferns with darker inner cores anchored around ground-level game bush/fern cards (filtered by `FloraGroundSupport` so every bush sits on a solid, visible, upward-facing, non-water opaque surface within 0.6 m, never on fronds, coral, hanging vines, canopies, or boardwalk towns).
- **Underwater plants** (`FloraUnderwater`): swaying sea-grass meadows, tall undulating kelp ribbons, lacy alpha-cut branching corals/sea fans, and drifting organic plant motes generated on any up-facing seabed below `WaterLevel`.
- **Near-camera detail** (`FloraDetail`, High only): delicate wildflowers, slender wheat-tan grass seed panicles, and fallen leaves resting on ground/paths beneath tall tree canopies (natural rooms only).

## Placement and town rules (lane B100, 2026-12-06)

- **Solid ground support (`FloraGroundSupport`):** every generated above-water bush/fern (`FloraBushes`) must sit directly over a solid, visible (`enabled && activeInHierarchy`), opaque, non-blended, non-alpha-cut, non-water, upward-facing (`normal.y >= 0.60`) room triangle within 0.6 m below its anchor (and above `WaterLevel + 1.5`), snapping onto the surface. `FloraBushes` only anchors on `Leaf` and `Grass` islands (never dry palm/thatch `Frond` or underwater `SeaPlant`).
- **Made-floor / rug rejection (`FoliageRules.AxisStructure`, `FoliageRules.MirrorSymmetry`):** `MeasureTexture` computes both the share of kept-texel luminance variance explained by horizontal rows or vertical columns (`AxisStructure`) and the horizontal/vertical bilateral mirror correlation (`MirrorSymmetry`). Organic soil/grass stays low on both (`AxisStructure <= 0.40`, `MirrorSymmetry <= 0.48`); woven rugs, stall mats, gold-trimmed carpets (`ptkl02 #64`, `luca01 #38`), striped awnings, and bilateral chevron carpets (`ptkl13 #60`) score high (`AxisStructure >= 0.42` or `MirrorSymmetry >= 0.53`) and are rejected from `FoliageKind.Ground`.
- **Natural-room / town gate (`FloraMoss.IsNaturalRoom`):** procedural moss, bushes/ferns, and fallen leaves require substantial natural grassy ground (`>= 2` ground materials after made-floor rejection) or dense wild leaf/grass foliage (`>= 3000` triangles across `>= 6` `Leaf`/`Grass` materials; dry thatch `Frond` and underwater `SeaPlant` are excluded). Port Kilika's boardwalk town rooms (`ptkl00/01/02/06/10/13/16`), Kilika Temple interiors (`klyt03/05/09`), Luca ports/plaza/stadium, and ships stay clean while Besaid, Kilika Woods (`klyt00/01`), and Mi'ihen/Djose keep their full flora.
- **Diagnostics (dev builds):** `--flora-placement-log` logs each room's natural-room verdict, ground-material `AxisStructure` checks, and bush/fern ground-support decisions; `--foliage-cam=tag:ex,ey,ez,tx,ty,tz[,fov];...` captures custom views in both Classic and Remastered.

## Lane R12 `kilika-woods` additions (2026-12-06)

Built on R6/R9 for dense woods and paved paths (Remastered look only; Classic stays exact):

- **Per-area still air (`FoliageWindTable`)**: Map-family wind table (plus room overrides where one family spans open plain and sheltered gorge). Besaid (`bsil`, `bsvr`, `bsyt`) keeps its full R6/R9 coastal breeze (strength `0.55`, flutter `1.0`, speed `1.0`). Dense forests (`klyt` Kilika Woods, `mcfr` Macalania Woods) get a near-still canopy (`0.10`, flutter `0.0`, speed `0.40`): a slow, small drift with zero flutter via `_FoliageWindCalm`. Calm Lands open plain (`nagi00`) keeps a steady breeze (`0.46`) while its gorge edge/valley/cavern (`nagi01`, `nagi04`, `nagi05`, `nagi06`) and Remiem (`lmyt`) are sheltered/still (`0.04..0.14`).
- **Paving with depth (`PathPavingRules`, `PathRelief`, `FloraPathDetail`, `FFXU/Flora/PathMap`, `PathReliefBake`)**: Generative classifier picks opaque level surfaces touching the walk mesh (`UprightShare < 0.44`, walk contact `>= 20%`, `>= 4 m²`) with isotropic stone/block contrast (`Anisotropy < 1.55`, rejecting wooden planks/boardwalks, warm dry sand, walls, sky and uniform grass). At room load, a 2-pass GPU blit (cached per unique source texture) bakes a mipmapped RGBA8 relief map from the game's own path texture. Lane B113 (`relief-strength`): Pass 0 pre-smooths luminance (`r0 ~ 0.65%`) and computes a pure band-pass structural height (rejecting both fine painted colour speckle and slow shading gradients); Pass 1 applies a coherent multi-scale Sobel with a soft noise-floor dead-zone (`0.028..0.11`) so smooth tile interiors flatten out while tile joints and embossed/carved motifs keep crisp normals. Per-material `_PathReliefScale` (`PathPavingRules.ComputeReliefScale`, max `0.85` paved / `0.62` overgrown) scales with structural contrast and attenuates indoors from pure geometry (no room lists: `StateView3D.SkyRenderers` + walk-mesh ceiling coverage) unless the surface is rough stone. `FloraPathSurface.hlsl` computes a screen-space cotangent frame (invariant to Vulkan/GL Y-flip and mirrored UVs), applies distance-faded 2-step parallax, relative directional bevel lighting from the room's key light (modulated by R7 real-time shadows), crevice AO and subtle bevel sheen.
- **Plants between the stones (`FloraJointPlants`, `Hidden/FFXU/Look/FloraJointPlant`)**: Places small grass tufts, low crevice moss cushions and miniature ferns strictly inside sunk joints (`height <= 0.44`, `jointMask >= 0.42`) sampled from the same `PathReliefMap`. Sparse low moss/tufts in the walking line's center (`jointMask >= 0.60`, no ferns); fuller tufts, moss and tiny ferns along path borders and overgrown seams; never on raised stone tops. Lane B126 (`indoor-tufts`): gated by `PathPavingRules.ComputeJointPlantDensityScale(naturalRoom, indoorFactor)` across every room (no room lists) — non-natural rooms (towns, boardwalks, ships, lobbies, temples) and enclosed indoor rooms (`indoorFactor >= 0.85`) skip joint-plant scatter completely (0 worker/upload cost); open natural outdoor rooms (`indoorFactor == 0`) keep 1.0 density unchanged; partly enclosed natural rooms taper linearly down to 0.
- **Hanging and climbing vines (`FloraVines`, `Hidden/FFXU/Look/FloraVine`, `FloraTextures.VineAtlas`)**: Generates vertical hanging strands, overhead catenary garlands and surface-hugging climbing vines in naturally wooded rooms from branch/arch undersides, tall canopy vertices and steep trunks/rock walls. Every hanging/catenary vine enforces strict walk-path headroom (`>= 3.6 m` within `2.6 m` of the walk mesh) and water clearance; every climbing vine snaps each upward step to solid trunk/rock triangles via a 3D spatial grid and stops cleanly when a surface ends. Drawn in one combined procedural mesh in `FloraDrawPass` with distance fade and Low-quality density scaling.
- **Settings & flags**: `Vines: Off / On` (`--vines=on|off`) and `Path detail: Off / On` (`--path-detail=on|off`) under Settings › Graphics, live-switchable (B67) and greyed/Off in Classic.

## The scene classifier (lane B404 `macalania-flora`, 2026-12-17)

The rules above read green: Macalania's blue crystal leaves, ice ground and crystal-wood trunks failed every one of
them, so its woods were not even a "natural" room. `Look/Flora/SceneClassifier.cs` is the general step under every
region's flora: it sorts each material of a room into a kind of surface from what the material draws as, what its
texture looks like and where its geometry sits against the walk mesh, never from a list of rooms:

- **Kinds**: sky, painted backdrop, water, light; ground by type (soil, grass, sand, rock, crystal, ice, wood, paving);
  wall, trunk, mound (low lumps with an unpatterned texture: roots, root mounds, boulders; straight bands or a
  mirrored motif mean built trim, which is a prop), canopy, crystal tree, crystal foliage, undergrowth, prop.
- **Facts per material** (metres): height range and width, upright share, level area, welded islands (count and the
  median height, width and triangles of a piece), the median height above and distance from the walk mesh, the
  texture's mean colour, hue and saturation, cut share and raggedness, and the material's effects (water, additive,
  blended, scrolling, the game's ice shader, the runtime's sky test).
- **Per spot** (`ScenePatchRules.Density`): none on the walk mesh, rising past its edge, fuller off to the sides than
  along the camera's line, thinner near the camera, none on steep faces.
- **Exceptions**: one small table (`SceneClassifier.Exceptions`), empty: every misreading so far was a rule to fix.

`tools/scene-census.py` applies the same rules to every 3D room offline (`docs/scene-census.md`: counts per kind per
region and per room; contact sheets with `--sheets`). What a look over the sheets found: Macalania's woods now read
as crystal ground, mounds (roots), crystal-wood trunks (stacked segments), crystal trees and crystal foliage; the lake and road
(`maca`) as ice ground and mounds; the leftover large props there are the bark walkways and crystal arches (built
things, correctly not ground or plants). Kilika, Besaid and the Moonflow keep their green kinds. Two yellow-green
ground textures (`djyt00`, `mihn05`) sit on the green rule's edge (hue 55) and read as grass.
A bank of roots or rocks made of 40 or more welded pieces, each at least a metre tall and across and none of them
a bare quad, is a mound too (`IsBank`): the spring's root banks (`mcfr03`, `mcfr04`, `mcfr12`, `mcfr13`) and a few
Moonflow, Djose, Guadosalam and Calm Lands root banks; nothing in Kilika, Luca or the airship moved.
`FloraRegions` picks a region's flora set from the room's region (`RoomGraphRegions`); only Macalania has one so far.

### The Macalania set (`Look/Flora/FloraMacalania.cs`, `FloraCrystal.shader`)

Five original faceted pieces, at most 48 triangles each, instanced: crystal-leaf ground cover (rosettes), tall
crystal sprays, small luminous flowers, ice and crystal shards gathered at the walk mesh's edge, and motes drifting
over the ground and still water. They grow only on the ground kinds the classifier names (crystal, ice, soil, rock,
mounds), never on the walked floor. Density falls off near the path and the camera and rises at the sides and in the
distance; ground far below the walk (mcfr00's lower forest floor, 10 m down) gets about a third. Towards the camera
each rooted piece leaves once it would cover 12-24% of the view's height (its own share, by seed), so the foreground
keeps a few small pieces and none stands between the camera and the path; a mote never grows past a spark of about 1%
of the view and keeps 3-8 m clear of the lens. Every piece wears a window of one of the room's own textures (round
4): the worker's 64² probe tile of each crystal and ground texture gives up to six square windows, 3/8 of the
texture wide, the most opaque and brightest first (`TextureWindows`), and the texture's glow (the mean of its
brightest tenth). Each piece projects its faces onto its window (`PieceData.Uvs`); draws go per kind and texture
(`BuiltData.Groups`), each with the material's own `_Tex`, colour, emissiveness and scroll. The piece's colour tints
the texel by its ratio to a mean (hue kept): leaves, sprays and flowers against the texture's mean, so the lit
windows read luminous like the room's crystal cards; shards against the mean of the windows they wear (`Worn`), so
they average to their ground. Light comes from the ground's baked vertex colour, raised toward the light the room
bakes into its own crystal cards (`Lift`, never darker; leaves .7, shards .3), and the rim, back light, glint and tip
glow take the texture's own glow colour, scaled by that light, so a
piece in a dark hollow is never brighter than its place. Sway comes from the room's wind (`FoliageWindTable`, calm in
`mcfr`). The vines (`FloraVine.shader`) take the region's leading crystal texture: the atlas gives the leaf's shape
and a soft vein shading, the room texture (`_Tex` window) its surface, and its glow shines toward the tip; a strand
that would fill the view fades (`FloraViewFade`); Kilika's vines keep their look. Story rooms use no flag: the set
reads only the room's geometry, so every visit to a room looks the same.

Dev flags: `--flora-crystal=off` (the set off for a before picture), `--flora-set=default` (the general flora
in a region that has its own set; `auto` or nothing follows the region), `--flora-set-log` (one log line per
material: kind, facts, pieces). `--foliage-cost` adds a last `+crystal` phase in a room with a region set.

### Macalania's hero pieces (`Look/Flora/FloraHeroes.cs`, `FloraHero.shader`)

Lane B550. A few large authored pieces, each placed by hand where it composes its room's shot: an icicle fringe under
maca05's rock lip and a frozen seep down maca03's gorge wall. The meshes are generated in Blender by
`tools/blender/macalania/*.py` (our own shapes, no game data) and ship as text in `Resources/Heroes/` (`v x y z nx ny nz
r g b` in metres on Unity's axes, `t a b c`), with one line per piece in `placements.txt` (room, name, mesh, position in
scene units, angles, scale, skin, optional `texscale=`, `tint=`, `rim=`, `glint=`, `pale=`, `core=`, `ice=`,
`clear=`). Each piece wears one of the room's own materials (ice, snow, crystal or wall, picked by how they look) in
world space, at the room's own texel density (lane B561: with no `texscale=`, the metres one repeat of that texture
covers on the room's surfaces, the median over the worker's sampled triangles, held to 1-40 m), and is drawn the way
the room draws that material: texel × colour × the light the room bakes into it, the room's shadow, fog and colour
curve, so it keeps the room's palette, its painted strokes at full contrast and its value range. A wall piece wears
only the room's wall. Ice (`ice=1`, the default) is that material lit as the room lights its ice (B561; B550 painted a
flat sky-level colour that read pale and smooth): about 1.5x the material's light in the thick body and 2.1x where
the mesh's vertex colour says it thins (its hue from the lit colour before the curve, so a bright skin never clamps
grey), and the texture's own brightest colour added before the curve as light through it, so thin edges and tips clip
to the room's cyan-white: `rim=` on thin edges the eye grazes, `glint=` for light through thin ice and a gloss on the
lit side, `pale=` for the thin tips (each 1 by default, 0 off); `core=` (0 by default, up to 1) makes the thick core
deeper and more saturated, which Macalania's own ice is not (B561: at equal value its ice has the lit texel's
saturation); `tint=` scales the room's light on the piece. `ice=0` draws the room's own lit material and nothing
else. Remastered only and visual only: no collider, walk mesh or camera change. A piece nearer the
walked floor than its `clear=` distance is not drawn.

Dev flags: `--heroes=off` (none), `--heroes=a,b` (only those), `--hero-dir=DIR` (a folder of placements and meshes
that replaces the build's, for trying a piece without a build; in dev builds it loads pieces in any region set,
not only Macalania's). `--foliage-cost` adds a last `+heroes` phase in a room
with pieces.

### Macalania's frozen lake (`Look/Flora/FloraLake.cs`, `FloraLakeMap.shader`, `FloraLakeSurface.hlsl`)

Lane B548 (owner pick L3 "deep ice + wind", and "enhance the snow too"). A frozen-lake room is one of Macalania's set
with at least 800 triangles of level ice (`SceneKind.GroundIce`) and no crystal-tree materials (`FloraLake.IsLakeRoom`):
maca00 and maca02-maca05; the woods (`mcfr*`, crystal trees) and the temple road are not. In a lake room the
scattered pieces above are gone (`FloraMacalania.RoomLook` gives `Lake`, the set places 0 pieces) and the room's own
opaque ice, snow, bank, wall and cool-textured block materials are swapped for `FFXU/Flora/LakeMap` copies
(`FloraLake.IsCandidate`; never water, sky, blends, glows, plants or warm props). The shader wraps
`ClassicSurface.hlsl` untouched and changes only texels whose lit colour is the lake's: ice (saturated cool blue) or
snow (pale, low saturation, cool), so soil, roots and wood in the same texture keep the game's colour.

- **Deep ice** (cool ice or crystal ground, `IsDeepIce`; per texel only the lake's dark saturated blue): a broken
  world-space fracture network (80-unit warped cells, long cracks on their own turned 190-unit axes, 26-unit small
  plates) traced as vertical planes hanging into the ice; each crack is a thin bright line with a blue-green curtain
  seen down into it by a refracted ray (parallax), frost fronds in stretches along it, and a sky sheen at grazing
  angles. Faded on slopes (by the normal), with distance, and against the nearest walk floor (the moss's walk-mesh
  field, uploaded for lake rooms too; `FloraLake.DeepFloorFade`): by height above it (whole to 1.5 m, none from 5 m)
  and, the further from it, by flatness (within 10 m any level ice, from 40 m only ice within about 10 degrees of
  level), so a snow mountain's faces and foot and the far drifts keep sheen and sparkle but no cracks.
- **Snow** (lane B559 polish): a soft powder lift (darker painted grey lifts most), broad non-periodic drifts that
  lie flatter on the walk floor, cool blue in the shade and a fine soft sparkle; never a new palette. B548's sine
  sastrugi and value-noise grain normal drew regular ridges across the walk paths, so neither is kept.
- **Wind**: thin streaks of snow snaking low along the room's wind direction (`_FoliageWind`) in gusts, and a light
  distance haze, both on the surface itself (no extra overdraw). Every moving pattern moves whole periods per
  1024 s wind clock, so the wrap is seamless.

Switches: `--flora-lake=off|subtle|strong|ice|wind|snow|a,b,c` (deep ice, wind and snow strengths 0..2);
`--crystal-look=current|frost|rooted|accents` forces an old look (pieces, no lake) for comparison, `lake` or nothing
follows the room. Foliage Low draws the lake at 0.8. `--flora-set-log` prints one `ffx flora lake:` line per room
with the kinds and triangles that got it.

Cost (lane B558). The lake costs about +2.1 ms GPU at maca00 and +2.4 ms at maca02 (x-left, 1080p), almost all of it
the deep-ice fracture trace on the dark lake ice. Cheaper paths that keep the picture:
- the long cracks' veil is skipped beyond depth 700, where its fade is already 0;
- the two fine `LakeWarp` octaves fade out once a pixel spans more than their wavelength, so far pixels skip them.
`--lake-cuts=off` draws the long veil and fine octaves everywhere (the before picture).
Warm ground the cool mask never touches keeps the game's material. At room load, `FloraLake.MaskShare` runs the
shader's mask over the material's texture, under its colour and its sampled vertex lights (up to 8, each also at
0.7x and 1.4x). A share below 0.2% means no lake copy; the `ffx flora lake:` line ends with `N warm mat(s) keep the
game's`. Ground the mask touches even in a few texels keeps its copy, because the picture must not change.
`--lake-warm-gate=off` turns the gate off.
The four flora map shaders (FloraLakeMap, FloraMossMap, FloraPathMap, Foliage/Map) keep ClassicMap's stencil (clear bit
128, lane B185) and declare their own vectors (`_FloraLakeMat`, `_PathReliefScale`) inside ClassicSurface.hlsl's
UnityPerMaterial. The SRP Batcher takes a shader only when every Material property it lists is declared in that one
buffer; left loose beside it, the two vectors made every lake copy a batch of its own. Their eight shared
FFX keywords stay plain `multi_compile_local`: per-stage keywords compiled as many variants and made the Vulkan
shader blobs about 5x bigger, and a deep-ice keyword doubled FloraLakeMap's variants for no GPU gain (lane B558).
Lane B563: those four also carry ClassicMap's TargetMask and TargetId, via UsePass (an include-only program is dropped:
Unity reads #pragma before expanding includes). `FloraLakeTests.MapReplacingShadersHaveClassicMapTargetPasses` holds every
map-replacing shader to it. The outline draws battlers and depth-tests the scene depth, so no draw goes through those
passes today: a renderer wearing one of these shaders would take ClassicMap's pass instead of the outline's fallback.
The other flora shaders' Material floats (`_MaxDistance`, the crystal and hero skin floats, `_GrassCut`, `_UseGreenMask`)
sit in the same buffer, so each of those shaders has the one layout the SRP Batcher asks of a shader. Every draw of those
shaders sets its values through a MaterialPropertyBlock, and Unity keeps a draw that uses one on its standard path, so
the move alone changes no SetPass calls (none measured: the lane's report has after numbers only). Instancing offsets
and per-draw values that are not Properties stay outside the buffer.

### The Moonflow set (`Look/Flora/FloraMoonflow.cs`)

Lane B578. The Moonflow's rooms (`genk*`, region `moonflow`) take their own set: the generic Remastered ferns and
meadow clumps do not belong on its dark still water, and the room's own plants (lily pads lying in the surface,
moonflow blossoms and reeds standing in the shallows, small tufts on the banks) are the right ones. The set:

- classes the room as Field (no generic ferns), draws no generated bushes, and keeps only the Forest-density
  wildflowers and grass;
- copies the room's own small plant islands (`ClassifyIsland`: at most 48 triangles and 2.5 m tall; a water plant by
  `FoliageRules.IsStillWaterPlant` and at most 2 m wide, a bank plant a grass or leaf card 0.2-2.5 m tall above the
  water) as world-baked meshes with their own material copy (`CreatedPlantMats`), texture, baked light and sway
  weights. Only a water plant the room has on open water is copied (one ashore is left out). A water copy is set near
  another water plant, at its donor's height, only where its whole turned footprint lies on water over no ground and
  0.2 m off the walk; a bank copy is set near another bank plant on the ground (`FloraGroundSupport`) and draped on it. Copies keep 0.8 m off the walked floor (water copies up to
  32 m out, bank copies up to 7 m), one per 0.4 m (water) or 0.5 m (bank) cell, each turned, sized 0.85-1.15 and
  given its own sway seed. Low quality makes half as many; at most 2400 copies (900 on Low) and 200,000 vertices.
- copies only plant families the room repeats (`Families`: 4 or more islands of one material with the same triangle
  count and about the same height and spread), within reach of the walk. The game's lilies, blossoms and tufts come in
  dozens; a bush clump, a broken piece of a tree card or a leaning reed bank comes once, and a copy of it on open water
  reads as floating debris (round 1 on genk01 showed exactly that).
- Every water plant in every room (not only here) takes the still-water sway profile (`FoliageRules.StillWaterProfile`):
  tree-like stiffness and a third of the amplitude, so lilies drift instead of fluttering. A still-water plant has its
  foot at most 0.5 m above the level and 4.5 m below it, its top no deeper than 1 m (the Moonflow's pads lie in a sunken surface
  sheet up to 0.7 m under the drawn level), its foot inside the water's
  extent, and is at most 2.5 m tall; sea grass (`SeaPlant`) never takes it. The room log line counts the islands that
  took it (`N still-water island(s)`).
- A room's copies are placed from a seed of its name (`RoomSeed`: FNV-1a), the same on every runtime.

Visual only: no collider, walk mesh or game state. The copies are drawn in the flora pass (and its depth-normals
prepass), frustum-culled per material, with no shadow caster. `--moonflow-look=native|lush|field` picks the look
(native, the default: the copies as above; lush: twice the copies plus the generated meadow clumps; field: no
copies), `--flora-moonflow=off` turns the copies off, and `--flora-set=default` gives the general flora back. The
log prints `moonflow <look>: N water + M bank donor(s) (K one-off or far piece(s) left out, A ashore) -> ... cop(ies)
(B refused off level ground, W off open water), draw(s), triangle(s)` per room. Placement is its own asset step,
timed as `Assets:moonflow`.

## Settings and flags

- "Foliage: Off / Low / High" on the Graphics page (`UserSettings.Foliage`, default High). Low drops near-camera detail and drifting underwater motes, and reduces grass, ground-cover, bush and seabed density.
- `--foliage=off|low|high|on` for a run (before and after pictures).
- `--foliage-grass=off`, `--flora-cover=off`, `--flora-moss=off`, `--flora-bushes=off`, `--flora-underwater=off`, `--flora-detail=off`, `--flora-r6-only`: isolate individual layers for visual checks and per-kind cost benchmarks.
- `--look=classic` forces Off.
- Lane B401 (`calm-lands-grass-shadows`): the game's plant cards receive the room's shadow with an up normal (the
  ground's), their backlit glow goes out in shadow, and their copies cast from both faces with the sway
  (`FoliageVert` in the ShadowCaster pass). Plants in parts too big to cast are drawn shadow-only each frame
  (`DrawPlantShadows`). See `../Shadows/README.md`; `--shadows-legacy-plants` (dev) shows the old look.
- Lane B141 (`foliage-distance`): every layer fades at twice its pre-B141 distance (`FoliageDistances`, `Scale` 2:
  grass 800/440, ground cover 600/360, bushes 840/480, underwater 920/560, detail 350, vines 760/480, joint plants
  480/300, High/Low), still shrinking over the last 25-30% in each shader. Underwater motes keep their 220 cap.
  `FoliageRuntime.DistanceScale` changes them live (a shader constant); `--foliage-distance-scale=F` sets it for a run.
- Lane B141/B279: a room shown under a full cover holds the game's updates (never its sound) at that update until its
  foliage is revealed (`FoliageRevealHold`, capped at 2 s, set-up budget 6 ms a frame while held), so the picture the
  cover lifts to has its plants. The cover is the game's own room fade (`Sg_FadeOut`/`Sg_FadeIn`, the screen filter's
  fade slot 4, modes 2-5), the effects' black, or the full loading screen. While held, `ScreenFilterView.HoldBlack`
  draws the fade slot opaque black (the update in flight steps the fade-in once). A room the game entered under its
  black but FFXU has not shown yet (StateView3D waits for its map or characters while the game runs on and starts its
  fade-in) keeps that black drawn until it shows (at most 3 s), and then holds as above. Uncovered arrivals (warps),
  Classic, Foliage Off and rooms with nothing to set up never hold. `--no-foliage-hold` (or `--no-hold`) turns it off.
- Lane B179 (`field-flora`):
  - **Biome-driven flora kinds (`FloraBiome`, `FloraBiomeRules`):** each room's biome (`Field` vs `Forest`) is derived
    from its own shelter profile (`FoliageWindTable`) and measured census geometry (water, tall canopy leaf materials
    and triangles vs grassy ground/grass triangles), never a room list; `tools/foliage-census.py` applies the same rule
    offline. Dense forests (`klyt`, `mcfr`), sheltered wooded valleys (`genk`), and wet tropical jungles (`bsil00/01/03/04/05/07`)
    keep woodland ferns, 3D ferns, and crevice ferns unchanged. Open grass fields (Mi'ihen `mihn*`, Calm Lands `nagi00`,
    Besaid slopes & village `bsil02/06`, `bsvr00/01`, Thunder Plains `kami*`, Mushroom Rock `kino*`) generate zero ferns:
    `FloraGroundCover` replaces ferns with tall arching meadow-grass tufts (`FieldTuftMesh`), `FloraBushes` replaces 3D
    ferns at grass-card anchors with tall grass clumps (`TallGrassClumpMesh`), `FloraDetail` raises wildflower and
    seed-head density on walkable field ground, and `FloraJointPlants` replaces crevice ferns with grass tufts.
  - **Cutscenes & post-battle/cutscene visibility recovery (`FloraVisibilityGate`):** `FoliageRuntime` never gates
    drawing on `PlayerControl` (cutscenes draw flora at the same density). When a room loads or unparks from battle
    with all non-sky renderers disabled (`m.Drawn == false` during the fade-in), `FoliageRuntime` defers setup (without
    pause-locking the game) until the first non-sky part becomes visible (1.5 s safety cap), tracks `MapParts`
    reference reloads, and monotonically rebuilds once if previously hidden flora-relevant parts turn visible later.
    Dev flags `--flora-legacy-biome` and `--flora-legacy-visibility` restore pre-B179 behaviour for A/B checks.
- Lane B427 (`foliage-after-battle`):
  - **Keep field foliage parked across battles (`FoliageBattlePark`):** when leaving a ready field room (`/map/...`)
    for a battle arena (`/btlmap/...`) whose pre-battle map stays parked in `StateView3D`, `FoliageRuntime` hands
    Classic materials/meshes back to the parked renderers (`Apply(false, false, false)`), clears moss/path shader
    globals and room water/stats, and keeps all foliage materials, meshes, RTs, and GPU buffers dormant (zero draws
    and zero per-frame work during battle). On the first frame back in that parked field room (win, flee, auto battle),
    `ResumeFromBattle` re-applies the kept foliage, grass, flora, moss, vines, joint plants, and plant shadows
    immediately with zero rebuild and zero pop-in. Any other room transition, second battle arena evicting `_parked`,
    look switch (F7), quit, save load during battle (including same-room loads), cold reload (game-over retry), or
    quality/layer build-config change evicts the parked foliage cleanly.
    Dev flag `--foliage-legacy-battle-rebuild` restores teardown-and-rebuild on battle entry for before/after checks
    and battle-cost measurement.
  - **Non-parked return guards:** `TickRevealHold` lets non-parked setup run in the background while Battle Results
    covers the screen without pause-locking results input or burning the reveal-hold decision; `FoliageRevealHold.Reset()`
    allows same-room reloads and covered visibility rebuilds to engage a reveal hold; and
    `FloraVisibilityGate.ShouldSettlePartialVisibility` briefly settles covered non-parked loads when fewer than half of
    the room's non-sky parts are enabled on frame 0 (0.12 s cap).
- Lane B215 (`skip-nits`), the set-up's cost and where it goes:
  - **The room's log line.** After "set up in N ms main-thread" the next line, `set-up time:`, splits those ms by
    step (each without the parts it timed itself) with the process's bytes allocated meanwhile, and names
    `unattributed`, what no step timed (in dev builds followed by the phases of the frames it fell in, the largest
    first: `unattributed 8.5 (Wait 5.0, Extract 2.1)`); it says how long the main thread took to release the mesh
    snapshots, what ran on the worker (its time, bytes, the mesh copies: their ms together, the first's and the
    longest's), how much the process allocated meanwhile, after which steps a garbage collection was noticed, the
    longest set-up frames (in dev builds with the ms of each that no step timed) and the last room's teardown. The
    first room of a run pays the engine's first use of each material, render target and mesh copy (in `klyt00`
    43.6 ms as the first room and 15.5 ms as the second on the player before this lane's change; 39.1 ms as the
    first room after it). A run with `--foliage-gc-watch` is no measurement of the set-up either: the spinner costs
    the main thread 3-8 ms of a set-up.
  - **Mesh copies on the worker (`FoliageMeshCopy`).** The main thread no longer copies every part's mesh out with
    `Mesh.vertices` and the like (1.4 to 12.1 ms of a room's set-up): it takes a read-only snapshot of the mesh's
    buffers (`Mesh.AcquireReadOnlyMeshData`) and the set-up worker copies it, value for value (a position, a colour
    and a texture coordinate stored as Float32, as the importer's room meshes store them, are each read as one
    value; other layouts go component by component; an attribute with fewer components than the value read, a texture
    coordinate of one or a colour without its alpha, gives 0 for the rest, as the Mesh API does). The snapshot is
    released on the main thread the frame after its read (Unity refuses `MeshDataArray.Dispose` from any other
    thread), and a set-up cancelled while its worker still reads has its snapshots released once that worker has
    ended. A mesh with a submesh that is not triangles is still read on the main thread. A submesh's indices get
    its `baseVertex`, as `Mesh.GetTriangles` gives them: the importer (glTFast) builds a room mesh's later submeshes
    behind their own vertex block, and without it the rules read wrong triangles (the live check below counted 27-123k
    index values in 10-24 of a room's meshes, and `bsil00` lost its underwater flora).
  - Dev flags: `--foliage-mesh-read=main` reads every mesh on the main thread as before; `--foliage-verify-mesh-read`
    reads every mesh the old way too and logs `mesh read check: N mesh(es) copied by the worker, D differ`, each
    mesh that differs and where (`mesh differs: …`), and each layout the room's meshes use. Its cost lands in the
    Worker:consume step, so a run with it is no measurement of the set-up. `--foliage-gc-watch` has a spinning
    thread measure the garbage collector's stops (`GcPauseWatch`: a stop suspends every thread, so the spinner
    stalls for its length) and adds to the log line how often and how long the collector stopped the process; the
    spinner takes a core while a set-up runs.
- Lane B199 (`flora-rooms`):
  - **Vegetation-only ground grass (`FoliageRules`, `FoliageGrass`, `FloraCover`, `FloraDetail`):** ground-grass
    classification requires true vegetation hue (`VegGreenShare >= 0.45` in `56-120°`, rejecting `45-56°` dry
    brown/tan dirt and bronze and `CyanShare >= 0.25` in `120-180°` aqua/cyan marble and crystal), fine organic
    blade grain (`FineGrain >= 0.018`, rejecting flat painted trim), and no dark-crevice stone/crack network
    (`IsCrackedOrSmoothNonGrass`: `DarkCreviceShare < 0.082`, and not both `DarkTailRatio < 0.60` and
    `DeepDarkShare >= 0.045`, rejecting cracked green flagstones, mossy boulders, and ornate carved tiles such as
    Moonflow North Bank Road `genk16`). Per-texel `GrassMask` / `CoverGreenMask` / `DetailGreenMask` tighten hue
    to `46-56° .. 118-128°` so bare dirt roads stay bare and grass feathers sparsely at their edges. (The lane's
    `52-62°` ramp cut sunlit yellow-green blades: Besaid's alive share fell 13%, `bsil03` 28%; review moved it to
    `46-56°`, which keeps 94-100% in the grass rooms and still thins Kilika's dirt verges to 0.53 of before.)
  - **Indoor room gate (`FloraBiomeRules.IsIndoorRoom`):** geometric ceiling coverage and `IndoorFactor` run
    whenever foliage or path detail is built; rooms with indoor wind (`<= 0.05`) or enclosed ceilings
    (`IndoorFactor >= 0.85`, e.g. `lchb13/14`, `guad00/06`, `bjyt10`, `dome03/07`) never grow outdoor ground
    grass, wildflower meadows, or room-wide outdoor moss. `tools/foliage-census.py` applies the matching texture
    rules offline.
- Lane B295 (`flora-wrong-places`): no greenery on desert sand or in roofed stone tunnels, and no flora over the
  camera. Every rule reads the room's own measures (no room lists):
  - **Sand surface (`FoliageRules.IsSandSurface`):** at least 85% of texels sand-coloured (hue 25-56°, saturation
    .12-.75, value > .30), mean luminance ≥ .44, saturation ≥ .22, crevice share < .03, dark tail ≥ .75. Sand
    never takes room moss (`FloraMoss.IsCandidate`). The moss shader's own warm-sand guard reads the lit colour, so a
    shaded dune passed it (the Oasis, `bika00`). Dirt paths (`mihn06`, lum .41) keep their moss.
  - **Desert room (`FloraBiomeRules.IsDesertRoom`):** no ground-grass materials and ≥ 75% of the level opaque floor
    area is sand. A desert is never a natural room, so its palms don't bring moss, tufts or meadows.
  - **Sea flora gate (`FloraBiomeRules.AllowsSeaFlora` & `FloraUnderwater.SolidOccluder`):** the seabed scatter
    (`FloraUnderwater`) grows only under open water: the room's live `IndoorFactor < .85` and (a sky or wind > .05).
    Roofed, still water gets none: Via Purifico (`bvyt10`, indoor 1.00, no wind), Luca's covered pools (`lchb04/05`),
    and Gagazet's underground caves (`mtgz06/07`, lane B369: `Indoors` wind override and ceiling coverage counts
    visible tall >450 u shells and zone-culled static map sections `ObjId <= 0`, while skipping sky domes and hidden
    dynamic `ObjId > 0` objects). Per surface, `FloraUnderwater.SolidOccluder` (lane B369) rejects any
    candidate seabed point separated from the water plane above it by an opaque non-water map triangle (clearance 1.5 u),
    preventing dry lower walkways/decks beneath an upper water surface (`mtgz07`, `mtgz06`, `swin00/02`, `slik00/11`,
    `znkd08/09`, `lchb02/03`) from ever receiving underwater flora.
  - **View fade (`Foliage.hlsl` `FloraViewFade`):** an item that would cover > 40% of the drawing camera's view height
    fades, gone at 70%, in every flora instance shader (grass, bushes, cover, detail, joint plants, sea plants). It
    follows the camera's lens, so the game's narrow cutscene cameras are never blocked.
  - Dev `--flora-legacy-b295` turns all four off (one player for before/after). The foliage log line and the
    self-test report give `sand refused`, `desert`, `sand ground` and `sea flora refused/allowed`.

## Checks

- `tools/unity.sh test EditMode "Foliage|Flora|KilikaFlora"`: `FoliageRulesTests`, `FoliageGrassTests`, `FloraTests`, `FoliageRevealHoldTests`, `FoliageBudgetSplitterTests`.
- Battle-return & cutscene checks (lane B179, B427): `--selftest-foliage=DIR --devsave=32 --foliage-return-check`
  (launches and wins a battle, verifies zero ferns in `mihn00` and full flora preserved on return; fails with
  `--flora-legacy-visibility`); `--selftest-foliage=DIR --devsave=32 --foliage-cutscene-check` (walks into a `mihn00`
  cutscene, verifies flora draws during the cutscene and survives returning to the field);
  `--selftest-foliage=DIR --devsave=10 --foliage-jump=69,2 --foliage-after-battle=win,flee,auto,retry` (records frame-by-frame
  CSVs and frame strips on every battle return path, verifies kept foliage resumes on frame 0 with zero rebuild/pop-in on
  win/flee/auto and clean covered rebuild on game-over retry, and measures battle-phase cost with `--foliage-battle-cost=S`;
  fails with `--foliage-legacy-battle-rebuild`).
- Pop-in (lane B141): each room line in `report.txt` ends `pop-in Nf uncovered before the reveal (hold M ms)`;
  `--foliage-popin-check` fails a planted room with N above 0. `--foliage-room-clip=S` reports the same for bsil00 to bsil02.
- Distances (lane B141): `--foliage-distance-ab=S` takes a held picture of each room at 1x and 2x (and each
  `--foliage-cam` view), then S s of each, two rounds: main-thread work, render thread and GPU, mean and p95/p99.
- `--selftest-foliage=DIR --devsave=7 --foliage-walk=20,41` (and `--devsave=10 --foliage-walk=69,17/83` for Besaid village): captures `classic`, `r6`, and full `foliage` stills per view (`FoliageViews`), verifies each flora kind is present and drawn in Remastered only; `--foliage-audit` adds per-class material counts and isolated feature diff×8 pictures; `--foliage-view-clip=S` records S seconds at 60 fps per view; `--foliage-cost=S` measures step-by-step per-frame work (main work, render thread, GPU Frame Time, mean and p95) for `off`, `r6`, `+cover`, `+moss`, `+bushes`, `+underwater`, `+detail`.

## Applying it everywhere

The rules already run in every 3D room in the Remastered look. Before calling it general, run the census over
every map (`ffx-import map` for each, then `tools/foliage-census.py --import-dir`) and look at the contact sheets
for false positives (green cloth, painted signs) and misses (blue-green or autumn foliage: Macalania's ice
plants, the Calm Lands' grass); then pick saves in those areas for the self-check.
