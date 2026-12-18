# Real-time shadows (lane R7)

The sun, or the room's key light, casts from characters, fiends and props onto the room and onto each other in the
Remastered look. Settings › Graphics › Shadows: Off / Low / High (`--shadows=off|low|high` for one run). Classic
(`--look=classic`) never draws them: the keyword below is off, the light casts nothing and no renderer is a caster,
so Classic draws exactly what it drew before.

## What was there before

- **No light was used.** The Boot scene has one directional light, but no FFXU shader samples it: the map's shader
  draws the game's baked vertex colours, and the characters' shader lights itself with the game's three character
  lights (`_ffx_light_dirs`, `_ffx_light_colours`, from the snapshot's `Look.Lights`).
- **No casters.** `ClassicLibrary` turned casting and receiving off on every renderer, and no classic shader had a
  `ShadowCaster` pass.
- **The URP asset** had main-light shadows on (2048, 4 cascades, distance 50, soft). The world is in game units
  (a person is about 18 units tall), so 50 units would cover three body heights.
- **The game's blob shadows are not drawn by FFXU.** The game draws one as a quad per character
  (`Ch_DrawShadowQuad` → `Ch_DrawQuad`), appended to the character shader's dynamic vertex list. ffx-rust records
  that list (`SceneInputs.chars.dyn_geo`), but FFXU's effect capture reads only the effects' dynamic geometry, and
  nothing reads the characters' list. So there is nothing to hide or fade today. Drawing the blobs in Classic is a
  Classic-fidelity matter for another lane.

## The plan

### Receivers

- **The map** (`ClassicMap.shader`, `ClassicProjectedLayer.shader`, and the Foliage/Flora map copies): under the global
  keyword `FFXU_SHADOWS`, the fragment samples the main light's cascaded shadow map and darkens the baked colour before
  the fog and the tone curve:
  `colour × (1 − strength × lit × facing × (1 − shadow))`.
  - `lit` grows with the pre-curve baked brightness from a 0.55 contact-shadow floor at `0.04` to `1.0` at `0.26`
    (lane B114: `ClassicSurface.hlsl` multiplies by ~2.1× in `Curve()`, so `0.04..0.26` spans dark indoor stone through
    daylight dirt while `0.45` is bright beach sand), keeping characters grounded on shaded, indoor and dusk floors
    without crushing near-black surfaces.
  - `strength` is per room (below), from `ShadowRule.MinStrength` (0.34) to `MaxStrength` (0.58).
  - Horizontal double-sided floors with inverted downward normals viewed from above (`dot(n, view) < 0`) flip upward to
    receive downward shadows; ceilings, undersides viewed from below, and vertical back-facing walls keep their baked
    shade.
- **Cut surfaces drawn blended** (lane B401, `ShadowSettings.IsCutSurface`): a map material the game draws blended
  over (SrcAlpha, OneMinusSrcAlpha) with an alpha cut above 0 and the depth write receives too: grass tufts, leaf
  cards and most of the ground's layers (2,108 such materials in 276 maps; before B401 only One/Zero materials
  received, so the Calm Lands tufts stayed lit in the chocobo's shadow). Additive, premultiplied, uncut and
  non-depth-writing materials (glows, shafts, films) still don't. Every grass and plant kind receives: the plant
  copies (`FFXU/Foliage/Map`) take the shadow with an up normal (as the ground under them and the generated grass
  and flora do), their backlit glow goes out in shadow (`FfxuSunVisible`), and the sea flora receives as well.
  `--shadows-legacy-plants` (dev) keeps the old rule for before pictures.
- **Characters** (`ClassicCharacter.shader`, `ClassicCloth.shader`): the same sample scales only the key light's
  term (`_ffx_light_colours[0]`), so a character in shade keeps the ambient and the two fill lights and never goes
  darker than the game's own unlit side.
- Water, screen-aligned 2D layers, blended map films and effects receive nothing.
- A painted 2D room rebuilt in 3D (lane R13, `Runtime/Rooms3D`; lane B149, `room-shadows`) receives on its walk-mesh
  floor (`FfxuRoomFloor`, multiplied into the painting with stencil deduplication across a soft-faded boundary skirt
  and `Offset 1, 1` / `_FloorPull = 0` so boots and foreground planes win depth). Because painted 2D rooms often use
  near-horizontal character fill lights and already carry diffuse indoor shading, rebuilt rooms clamp key-light
  elevation to `58°–72°` (`ShadowRule.RebuiltMinElevation`/`RebuiltMaxElevation`) and cap shadow strength at `0.42`
  (`ShadowRule.RebuiltMaxStrength`) in both real-time and B57 ground-shadow modes. Hybrid 3D+2D rooms whose 3D model
  contains only small props (`slik04`, `swin04`) are detected by `ShadowSettings.Has3DFloorReceiver` (`StateView3D.HasShadowFloor`)
  so they receive real-time shadows on the rebuilt floor and fall back cleanly to B57 whenever drawn flat.

### Casters

- **Yes:** characters, fiends and aeons (with their cloth and weapons: the same `chr` models), and the map's
  prop-sized parts. Every map part carries an object id (cliffs and walls too), so a map part casts only when its
  placed bounds are under 45 game units across (`ShadowSettings.PropSize`, about 2.5 body heights): palms, fronds,
  crates, pots, the save sphere. Map parts start with casting off and are classified on the room's first frame from
  their placed mesh bounds (`ShadowSettings.ApplyMapCasters`, valid even for parts initially culled off-camera). On the
  beach that keeps prop-sized parts and drops the larger cliffs, walls and ground. The classic map shader and the
  copies Foliage and Flora swap in (`FFXU/Foliage/Map`, `FFXU/Flora/MossMap`, `FFXU/Flora/PathMap`,
  `FFXU/Flora/LakeMap`) all count, so
  switching Shadows on inside a planted room keeps those props (lane B65: `bsvr00` had dropped from 21 casters to 6).
- **No:** effects and UI (they are not `ClassicLibrary` renderers); water and 2D layers (no `ShadowCaster`
  pass); blended or additive map materials (glows, shafts, the baked shadow films).
- **Yes: the game's plant cards** (lane B401). The foliage look's copy of a plant material (grass tuft, leaf card,
  frond, sea plant) casts whenever the game's material is solid or a cut surface (`ShadowSettings.PlantCasts`), from
  both faces and swaying with the wind (`FoliageVert` in the caster pass). A plant in a part too big to cast (the
  Calm Lands tufts share one 260-unit mesh with the ground's layers) has its plant submeshes alone drawn into the
  shadow map (`FoliageRuntime.DrawPlantShadows`, shadows only), so the grass casts while the ground and walls don't.
  The room's log line: `plant shadows: N submesh(es) cast alone, M with their part`.
- **No: flat cards** (lane B165). A prop-sized map part whose thinnest side, along its own axes once placed, is at
  most 2 units and at most a tenth of its longest (`ShadowSettings.IsFlatCard`): door leaves, posters, banners,
  flags, signs, rugs and floor decals. The painting already shades them, and a sheet with no depth throws a long hard
  blade across the floor (owner report, `lchb13`'s door) or a copy of itself onto the floor it lies on. A thin part
  is a card only if it is also a low-detail sheet: at least 70% of its triangle area faces along the thin axis
  (`SheetShare`, `CardSheetShare`) and it has at most one triangle per unit² of face (`CardDensity`), so gates of
  bars, wheels and carved reliefs keep casting (`bvyt10`, `slik03`, `swin03`, `swin09`). An unreadable mesh keeps
  casting (its bounds alone cannot tell bars from a door). The rule reads only the mesh, so it holds in every room
  (census over 224 maps: 384 casters off in 82 maps); `--shadows-keep-cards` (dev builds) lets them cast again
  for a before picture. The log line counts them: `N map props cast, M map parts too big to cast, K flat cards`.
- **Not the map's own fixed geometry at floor level** (ground, walls beside the path, roofs over a room). Its
  shading is already baked into the vertex colours, by the artists, for the game's own sun: a second, real shadow
  from the same walls would double the shade and land where the bake disagrees with the key light's direction.
- **Yes: what hangs over the walk mesh** (lane B474, `OverheadCasters` + `OverheadCasterView`). A part too big to
  cast whole still has its triangles over the path drawn into the shadow map (shadows only, its own materials, layer
  and transform): bridges, beams, arches, branches. A triangle counts when walkable floor lies at least
  `Clearance` (18 units, a person's height) under its lowest corner, judged at its centre or (for faces that are not
  steep walls) any corner. The walk mesh's blocked kinds (1, 14) are not floor. A part whose overhead triangles cover
  more than `PartMax` (25%) of the floor is a ceiling or dome and is left out; a room whose non-sky overhead parts
  (ceilings included) together cover more than `RoomMax` (50%) is roofed (indoors) and nothing overhead casts there,
  so beams under one big ceiling cast nothing. Sky parts,
  bone-skinned and blend-shape parts, and plant submeshes foliage already casts (`DrawsPlantShadow`) are skipped. The
  cut is planned on a worker from the walk mesh and a snapshot of the parts' meshes; meshes are built about 1 ms a
  frame. Census over 224 rooms: uncast overhead triangles 382,936 → 253,231, rooms with any 196 → 117 (68 roofed);
  `mihn05`, the Oldroad bridge, 1,887 → 0. Log line: `overhead casters: N parts, T triangles cast of O overhead in S
  room-sized parts; room share X`. `--shadows-no-overhead` (dev builds) restores the earlier rule for a before
  picture.
- **Cut map surfaces get the caster pass** (lane B474). A map material that is a cut card (SrcAlpha /
  OneMinusSrcAlpha with an alpha cut, writing depth: the bridge's planks and rails) casts through its cut, culled as
  the game draws it (`Cull [_Cull]`, two-sided where the game's is). A part made only of cut cards still never casts
  whole (`HasMapShadowMaterial` needs a solid material), so grass props keep the B401 rule. Classic has no caster
  pass on them.

### The light's direction

- **The game's key light.** Each room's look carries the characters' key light (`Look.Lights[0]`: direction, colour,
  level, the map's yaw and pitch). The characters' shader lights by it, so their lit side and their shadow agree.
  gd-ffx's remastered lighting uses the same light as its sun. The shadow is cast along the reverse of the
  direction the shader lights from.
- **Kept to a sun-like angle.** The key light is made to light faces, and it is often low, frontal, or steep overhead.
  Its height is clamped to between 38° and 62° above the horizon (lane B114), keeping its compass bearing, so shadows
  stay near the feet without stretching across the room or hiding straight beneath the boots.
- **No key light**, or a level near 0: a default sun, 52° high, at a fixed bearing.
- **A strength per room with a floor and blob fallback (lane B114):** rooms with a clear directional key light
  (`ShadowRule.HasClearKeyLight`: finite non-zero direction, key luminance ≥ 0.12, key share ≥ 0.25) scale smoothly
  between `MinStrength` (0.34) and `MaxStrength` (0.58). When a room has no clear key light or is 2D-layer-only
  (`ShadowRule.ShouldFallbackToGroundShadow`), real-time shadow mapping steps aside and B57's soft analytical ground
  shadows (`GroundShadowView`) draw under characters instead of nothing. Room changes, 2D-layer switches and look
  changes snap immediately; within the same room, hysteresis (`MinKeyLuminanceExit` 0.08, `MinKeyShareExit` 0.18) plus
  a 0.75 s dwell (`ShadowRule.UpdateFallback`) prevent popping while walking across lighting zones or flashes. A small
  table keyed by the map's level name still overrides direction and strength where needed.
- A change of look inside a room (cutscene lighting) eases over half a second. A room change snaps.

### Stability

- URP's directional shadows use stable sphere-fit cascades with texel snapping, so a moving camera doesn't make
  the edges shimmer. A camera cut refits the cascades on the same frame, which is a cut anyway.
- Soft shadows (URP's soft filtering at the asset's quality) and depth/normal biases are set for game units.
- The clip (step 3) checks it: the walk on the beach and in the village with the camera moving.

- **Strength table** (`ShadowRule.Table`): Besaid's huts and lodge (`bsvr01`..`bsvr06`) at 0.3. Their key light is
  as bright as the beach's, so the rule alone gave them full outdoor shade.

- **What the rule gave in practice** (`--selftest-shadows` over developer saves 3, 7, 8, 13, 15, 22, 30, 33, 39,
  46, 53, 62, 84, 95, 2026-12-05). The game's key light is bright against its ambient in every room logged, so the
  strength formula gave the full 0.55 everywhere: it doesn't tell rooms apart. What keeps dark rooms dark is the
  receive term. The baked colour's brightness gates the shade, so in the temple's great hall (`bsyt00`), Zanarkand at
  night (`zkrn00`), the ship (`cdsp00`) and the Calm Lands' gorge (`kami03`) fewer than 1,300 pixels change. Rooms
  that read too dark go in the table.
- **Clamped light** (the lead's check): Zanarkand's key light sits at −5° (from below) and is clamped to 40°; Luca's
  `luca06` key light is 9° from the camera's view (behind the camera; logged during save 30's opening scene, no
  picture: that save gives no control within 4 minutes); Kilika's woods (`klyt00`) is the steepest
  seen, at 64°. None of the pictures taken shows a shadow that reads wrong.

### Blob shadows

In Classic and in Remastered with Shadows Off, B57's soft analytical ground shadows (`Runtime/Look/GroundShadows/`) draw
under characters. In Remastered with Shadows Low or High, real-time shadows draw by default and B57 stays inactive —
except in rooms where `ShadowRule.ShouldFallbackToGroundShadow` triggers (no clear key light or 2D-layer-only rooms),
where B57 takes over for that room instead of leaving characters ungrounded (lane B114).

### Cost and quality levels

| Level | Map size | Cascades | Distance (game units) | Cascade splits | Depth / Normal bias | Soft |
| --- | --- | --- | --- | --- | --- | --- |
| Off | no shadow pass, keyword off | | | | | |
| Low | 1024 | 2 | 400 | 0.36 (144 u) | 0.32 / 0.30 | soft, low (3×3) |
| High | 2048 | 4 | 560 | 0.22 / 0.45 / 0.72 (123 / 252 / 403 u) | 0.14 / 0.14 | soft, high (7×7) |

Cascade 0 keeps the party leader in the sharpest cascade across third-person zooms (~85–95 u) and most fixed field
cameras. Depth and normal biases are calibrated against URP's `ShadowUtils.GetShadowBias` soft-shadow PCF multiplier
(3.5× on High, 1.5× on Low) so feet stay grounded and thin limbs never collapse in cascades 1–2.

They are applied to the runtime copy of the pipeline asset (`OptionsPanel.ApplyGraphics` makes that copy; the
tracked asset is never changed). Only the world camera renders shadows (`renderShadows` on its URP data follows the
setting).

Measured on test-box (Radeon RX 5700 XT, Vulkan, 1920 x 1080 fullscreen, `--exclusive`, 2026-12-05), the beach
(developer save 7) held, 20 s each, uncapped (`--shadow-cost=20`). GPU during the run: others 2.0% on average,
box CPU 23%; shader clock 800-1025 MHz.

| Level | Frames | Mean | p95 |
| --- | --- | --- | --- |
| Off | 7054 | 2.836 ms | 3.269 ms |
| Low | 6550 | 3.054 ms (+0.22) | 3.555 ms |
| High | 6473 | 3.090 ms (+0.25) | 3.478 ms |
| Off again | 7043 | 2.840 ms | 3.309 ms |

High costs a quarter of a millisecond over Off and stays above 320 frames a second, so High is the default.

## Checks

- `--selftest-shadows` (docs/dev-tools.md, "Shadows check"): pictures with Off, Low and High at one held update.
- The sweep (`tools/test-box.sh (not published) sweep 7 15 27`) runs `--look=classic`: nothing casts, the keyword is off.
  3/3 PASS, exact map and update (2026-12-05).
- The clip: `--shadow-walk=8` on the beach (developer save 7), Third person with the view turning: the running
  shadow stays crisp and steady. The village walk from the lodge (save 8) stopped twice at the same spot in
  `bsvr02` (the walker's path is blocked at story 134), so there is no village clip.
