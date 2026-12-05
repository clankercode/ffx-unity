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
  prop-sized parts. Every map part carries an object id (cliffs and walls too), so a map part casts only when its
  placed bounds are under 45 game units across (`ShadowSettings.PropSize`, about 2.5 body heights): palms, fronds,
  crates, pots, the save sphere. Map parts start with casting off and are classified on the room's first frame from
  their placed mesh bounds (`ShadowSettings.ApplyMapCasters`, valid even for parts initially culled off-camera). On the
  beach that keeps prop-sized parts and drops the larger cliffs, walls and ground. The classic map shader and the
  copies Foliage and Flora swap in (`FFXU/Foliage/Map`, `FFXU/Flora/MossMap`) all count, so switching Shadows on inside
  a planted room keeps those props (lane B65: `bsvr00` had dropped from 21 casters to 6).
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

FFXU draws none (above), so nothing is hidden. If a later lane draws the game's blobs, they belong to Classic. In
Remastered with shadows on they should be faded out under the real shadow (by the same setting).

### Cost and quality levels

| Level | Map size | Cascades | Distance (game units) | Soft |
| --- | --- | --- | --- | --- |
| Off | no shadow pass, keyword off | | | |
| Low | 1024 | 2 | 500 | soft, low |
| High | 2048 | 4 | 900 | soft, high |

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
