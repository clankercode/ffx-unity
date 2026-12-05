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

- **The map** (`ClassicMap.shader`, the opaque and cut-out map surfaces): under the global keyword `FFXU_SHADOWS`,
  the fragment samples the main light's cascaded shadow map and darkens the baked colour before the fog and the
  tone curve:
  `colour × (1 − strength × lit × (1 − shadow))`.
  - `lit` grows with the baked colour's brightness (0 below about 0.08, 1 from about 0.45), so lit ground darkens
    and ground the artists already shaded hardly changes.
  - `strength` is per room (below), at most about 0.55: the shade keeps the floor's colour.
  - Surfaces that face away from the light get no shadow term: their baked colour already has it.
- **Characters** (`ClassicCharacter.shader`, `ClassicCloth.shader`): the same sample scales only the key light's
  term (`_ffx_light_colours[0]`), so a character in shade keeps the ambient and the two fill lights and never goes
  darker than the game's own unlit side.
- Water, the 2D layers, the blended map films and effects receive nothing.

### Casters

- **Yes:** characters, fiends and aeons (with their cloth and weapons: the same `chr` models), and the map's
  objects (map parts with an object id: doors, chests, carts, the ones the game moves).
- **No:** effects and UI (they are not `ClassicLibrary` renderers); water and 2D layers (no `ShadowCaster`
  pass); blended or additive map materials (glows, shafts, the baked shadow films).
- **Not the map's own fixed geometry, at first** (trees, walls, roofs). Its shading is already baked into the
  vertex colours, by the artists, for the game's own sun: a second, real shadow from the same walls would double
  the shade and land where the bake disagrees with the key light's direction. Worth trying later per room, with
  the bake divided out.

### The light's direction

- **The game's key light.** Each room's look carries the characters' key light (`Look.Lights[0]`: direction, colour,
  level, the map's yaw and pitch). The characters' shader lights by it, so their lit side and their shadow agree.
  gd-ffx's remastered lighting uses the same light as its sun. The shadow is cast along the reverse of the
  direction the shader lights from.
- **Kept to a sun-like angle.** The key light is made to light faces, and it is often low or frontal. Its height
  is clamped to between 40° and 75° above the horizon, keeping its compass bearing, so shadows stay near the feet
  and never stretch across the room.
- **No key light**, or a level near 0: a default sun, 55° high, at a fixed bearing.
- **A strength per room:** from how much of the character light is the key light against the ambient. Bright
  outdoor rooms get about 0.55, interiors less, dark and night rooms little or none. A small table keyed by the map's
  level name overrides direction and strength where the rule reads wrong (step 4 fills it).
- A change of look inside a room (cutscene lighting) eases over half a second. A room change snaps.

### Stability

- URP's directional shadows use stable sphere-fit cascades with texel snapping, so a moving camera doesn't make
  the edges shimmer. A camera cut refits the cascades on the same frame, which is a cut anyway.
- Soft shadows (URP's soft filtering at the asset's quality) and depth/normal biases are set for game units.
- The clip (step 3) checks it: the walk on the beach and in the village with the camera moving.

### Blob shadows

FFXU draws none (above), so nothing is hidden. If a later lane draws the game's blobs, they belong to Classic. In
Remastered with shadows on they should be faded out under the real shadow (by the same setting).

### Cost and quality levels

| Level | Map size | Cascades | Distance (game units) | Soft |
| --- | --- | --- | --- | --- |
| Off | no shadow pass, keyword off | | | |
| Low | 1024 | 2 | 500 | soft, low |
| High | 2048 | 4 | 900 | soft, high |

They are applied to the runtime copy of the pipeline asset (`OptionsPanel.ApplyGraphics` makes that copy; the
tracked asset is never changed). Only the world camera renders shadows. The costs, measured on test-box, are in the
table below once step 3 has run.
