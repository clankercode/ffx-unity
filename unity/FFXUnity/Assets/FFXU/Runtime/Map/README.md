# The minimap and the room map (lane B12)

The game's own minimap is a flat mesh of the walkable floor with two kinds of marker. FFXU does not port it. It
draws its own: a live 3D picture of the room in the top-right corner, and a room map that grows out of it.

Nothing here comes from the game's files at build time. The room's geometry, textures, walk mesh, exits and place
names are read from the player's own install while the game runs, and the markers are vector shapes drawn by our
own shader.

## What the player sees

- **The minimap** (a circle, top right): the room around the player from an angled camera, turned so that where the
  game's camera looks is up. The walkable floor glows, with a bright rim along its edges and a gate on each exit.
  The room's real geometry sits under it, darkened and outlined, with everything above head height removed so
  interiors open up. The place's name hangs just under the circle. A left click on the circle, or on its name, opens the
  room map.
- **Markers:** the player (gold arrow showing facing), the party, people, creatures (field monsters/aeons),
  the red destination arrow (story objective from `AtelGetGuideMapActorInfo` flag `0x2000`), save spheres, treasure
  chests (closed and opened), untaken Al Bhed primers (a pink book), exits, and small cornflower arrows for the places a
  room's script forces the player's direction one way (lane B579). Save spheres, unopened chests, untaken
  primers, exits and the red destination arrow beyond the circle's edge are pinned to the rim; every marker kind drawn on the map appears in the room map's legend.
- **The room map** (`M`, a left click on the minimap, or the pad's right stick button): the minimap grows into a centred
  panel in about a third of a second while its camera pulls out to frame the whole room in the part of the panel that the
  title and the legend leave free: the floor and the walls the map draws around it, but the floor never fills less than
  about 70% of that area (walls beyond that run off the panel's edge). The view also turns, as little as it takes, so
  that the room's long side lies across the panel (`MapPose.YawToFill`; not when that gains under 8%). A compass
  under the "game held" badge shows where the minimap's up is, also while the map is dragged round. The game is
  held while it is open. Each exit is labelled with the place it leads to.
  - Orbit: drag with the left button, the pad's right stick, or the arrow keys.
  - Zoom: the wheel, the pad's triggers, or a pinch.
  - Pan: drag with the right button, the pad's left stick, or two fingers.
  - Close: `M`, Esc, Backspace, `X`, the foot's `M Close` button, or the pad's B or Start; also a left click that does
    not drag on the dimmed room outside the panel.
  - **Scene blur** (lane B96): while the room map opens, `MapBackdrop` blurs the scene behind the panel using the same
    pass and strength as the Esc menu (`CausticGlass` / `MaskedBlurPass` via `LookPasses`), growing in with the
    opening animation and gone when closed or when only the minimap circle is shown.
  - **Room number** (lane B96): a small tag beside the place name (e.g. `Map 53 · ptkl10`). Shown by default when F12
    developer tools are available (`BuildFlavor.IsDev`), off by default for release players, and toggleable under
    Settings › Interface ("Minimap: room number") or with `--minimap-room-number=on|off`.

The minimap is hidden in battles, events and cutscenes (whenever the player is not in control), in menus, while a
map loads, and in every automated run that takes pictures (`--shot`, `--selftest*`, `--bench`, `-batchmode`).
Whether it may show is asked again of every frame's snapshot (`MapView.FieldAllows`), so nothing hidden carries into
the next room. A save, load or compilation-sphere screen hides it, but the save machine's idle states do not: the
compilation sphere leaves it at `0x14` (merge done, no screen) until the next save or load, and before lane B297
any nonzero state hid the map in every room after it (`SaveLoadView.MachineShowsScreen`).

**With the mouse** (owner, 2026-12-15): a left click on the minimap's circle or on its name opens the room map. The open
map's `M Close` button closes it, and so does a left click on the dimmed room outside the panel that does not drag (a
drag orbits). The minimap takes a click only while it is shown at rest, the room map is closed, the player is in control
and nothing else owns the input, which is the map key's own rule (`FfxuKeys.HotkeysFree`: no menu or view captures the
input, no text field has the keys, the window is focused). That is `MapView.MinimapClickable`, asked afresh every frame
and put into the elements' `pickingMode` only when it changes (`SyncPicking`). Anywhere else (hidden, fading out, under
a menu, a text field focused) and in the four corners of its square beside the circle, a click goes on to the game and
to click-to-move: the hit area is the circle itself (`MinimapTarget`, as the composite draws it). A click the minimap
takes never reaches either: the UI's press handler withholds button 0 from the game, and the game's own mouse poll,
which runs before the UI's events, holds it back on the press frame too (`MapView.ClaimsPress`). Tests:
`Tests/EditMode/MinimapMouseTests.cs`.

## Field tools (developer players only)

Press `~` or the pad's north button (Y) on the open room map. The drawer uses the map's pause and capture.
Choose **Drag to teleport** (initially off, remembered until you quit), then drag the gold arrow onto walkable
floor. The mint ring marks the position in field coordinates; red means no drop. Hold Shift or LB for fine motion.
For keys or pad, use Up/Down or the D-pad, Enter or A, then **Place player**, arrows or left stick, and confirm.
Esc/B or right-click cancels placement. Esc/B, `~`/Y or × dismisses the drawer. M still closes the whole map.
**Copy position** copies field X,Y,Z (Y down); **Copy room ID** copies the decimal map number.

The preview ray uses the map camera and click-to-move's floor, without its near-miss fallback. The native call
checks the held room, field control, event gates and live walk mesh again, and derives height from the selected
triangle. Nothing is queued for another frame. Normal triggers can still fire at your destination on resume.
Run `--devsave=52 --selftest-minimap-dev=clip --fps-cap=60` in a developer player for an input replay, frame
sequence in the run's data folder and a check against the resumed actor snapshot. Use save 7 for an outdoor room.

## Settings

`UserSettings.Minimap` (`MapSettings`) holds: `Enabled`, `Size` (120 to 260 UI units), `Opacity`, `HeadingUp`,
`Markers`, `FogOfWar` (default on), and `RoomNumber` (`-1` default / `0` off / `1` on). "Minimap: fog of war" (with its
description line) and "Minimap: room number" are under Settings › Interface; each can also be set for one run:

```
--minimap=on|off  --minimap-size=N  --minimap-opacity=0.35..1  --minimap-rotation=heading|fixed  --minimap-markers=on|off  --minimap-fog=on|off  --minimap-room-number=on|off
```

## Fog of war (lane B371)

The game keeps a 64 x 64 bit (512-byte) walk-fog bitmap (`guide + 0x70`) on exactly four field maps
(`rcbgGuideSetWalkFog` `0x0091ce50`): `sins02` (map 203, `0x246`, Sin - Sea of Sorrow), `sins04` (map 204, `0x248`,
Sin - City of Dying Dreams), `omeg00` (map 258, `0x24e`, Omega Ruins) and `omeg01` (map 271, `0x24f`, Omega Ruins),
backed by the four 0x200-byte slots of `g_SaveWalkMap` (`0x0112ff9c`, save `+0x350c`..`+0x3d0c`). Each field frame
`Guide_RevealFog` (`0x0091f420`) marks a radius-2 diamond around `((x - ox*10)/40, (oz*10 - z)/40)` (clamped 0..63),
even when FFXU's minimap is hidden.

- **Native (`ffxu_map_fog`, `abi/map.rs`):** read-only, bounds-checked read of `g_YnMapSystem -> guide (+0x4) -> fog (+0x70)`
  and `Guide_MeshObject(guide)`'s `+0x90`, `+0xa8`. Tracks a generation counter and skips copying the 512-byte bitmap
  when unchanged.
- **Mask (`MapFog.cs`, `MapRenderer.cs`, `MapCommon.hlsl`):** applied to the minimap, the `M` room map and the Esc-menu
  map still via the `FFXU_MAP_FOG` shader keyword (disabled with zero extra shader cost on rooms without fog or when
  toggled off). **Remastered** uses a 2x-upsampled, 3-pass Gaussian-blurred 128 x 128 mask with a subtle world-anchored
  sea-glass mist veil; newly revealed cells ease in over 0.5 s of real time (per-texel start time in
  `MapFogRevealState`, lane B397, so consecutive reveals blend without restarting and game speed multipliers do not
  speed up the fade; room loads, save loads, look switches and toggling the setting on snap immediately; zero per-frame
  work once settled). **Classic** uses a crisp point-filtered 64 x 64 mask updated instantly, matching the game's
  `rcbgGuideUpdateWalk` (`0x0091ecb0`), which renders the raw 1-bit bitmap with no reveal animation.
- **Fog volume (lane B501, `MapFog.BuildVolumeWalls`, `MapFog.shader`):** the mask alone only tinted the floor, so at
  steep map tilts unrevealed geometry peeked over its top. Now the renderer draws an actual mist volume: one masked top
  quad at the room's top height, plus vertical walls down to the room's lowest point along every revealed/unrevealed
  cell edge (grid border counts as unrevealed), built in C# from the bitmap on each reveal batch and drawn into the
  scene + aux targets after the room layers (aux w = negative mist strength marks fog: the top writes
  `-(1-fogVis)·.85`, the walls -1 when opaque). The composite pass no longer paints a flat screen
  veil: ink fades out with the mist standing in front, and `MapWalk`'s floor/rim/gates are discarded where the fog
  volume stands in front of them, so nothing ghosts through a wall. Both looks share the volume (Classic crisp cells,
  Remastered the soft mask), and the reveal fade still animates it.
- **Relief under ground mist (lane B539, `MapCommon.hlsl`):** the B501 box read as a slab once orbited (flat lid, cell
  walls as a staircase, the room's shape gone), so it is off (`MapRenderer.DrawFogVolume`, neither built nor drawn).
  `MapSurface`/`MapSlab` keep drawing unexplored geometry, but only as form: a cold relief tone lit by the normal
  (`MapFogReliefTone`), no texture or hue; ink presence is capped (`MapFogShapePresence`, .30 at fully unexplored).
  A mist layer `MapFog.MistHeight` (34) deep lies on the floor field, its density the unexplored share sampled 3 times
  along the view ray inside the layer (`MapFogMist`), with a .30 floor on every unexplored surface. Remastered reads the
  reveal with 4 extra taps 22 units out (`MapFogRevealSoft`) to round cell corners; a bright frontier band
  (`MapFogFrontier`, Classic from its own bilinear tap) marks where explored meets unexplored in both looks; it keeps
  to the ground (`MapFogFrontierGround`, gone 14 units above or below the floor field), so a wall at the edge gets a lit
  foot, not a lit face. Geometry the map fades (far, high, deep) takes its mist out with it. Over explored ground the
  mist is capped at `MapFog.MistRevealedCap` (.8), and the walk layer sits under the same mist. The
  `--map-fog-walls` census now also counts *shape kept* (unexplored pixels still drawing a faint shape, ≥ .35), and its
  hidden direction counts explored fragments whose presence the mist cut under half (`CensusMistBuried`).
- **Markers:** the player's own spot, the red story objective arrow (`Destination`, drawn unmasked by `rcbgGuideDrawPlayer`),
  party members and pings always show; discovery markers (chests, primers, exits and their room-map labels, one-way arrows,
  save spheres, people and creatures) stay hidden in unrevealed cells until walked near.
- **Lua (`ffxu.map`, API 19):** `ffxu.map.fog()` and `ffxu.map.revealed_share()` expose the fog state and walkable revealed share.

## How it is drawn

| File | What it does |
| --- | --- |
| `MapData.cs` | Parses `ffxu_classic_map_game_data`: the walk mesh, entrances, exits and event line triggers of the current map's event. `MapForcedLines` (B579): where the room's one-way arrows stand and which way they point. |
| `MapFog.cs` | Lane B371: native fog cell transform, Classic 64x64 / Remastered 128x128 smooth mask builders, marker rule, walkable revealed share. |
| `WalkGeometry.cs` | Builds the floor mesh, its rim, the exits' gates and the floor field, off the main thread. |
| `MapCamera.cs` | The camera pose and projection, the open and close state, and who owns the pause. |
| `MapMarkers.cs` | Which actors are marked and how; the markers' mesh. |
| `MapRenderer.cs` | The command buffers that draw the picture. |
| `MapBackdrop.cs` | Full-screen backdrop blur behind the room map (`CausticGlass` / `MaskedBlurPass` via `LookPasses`). |
| `MapView.cs` | The component: loads the room, reads input, holds the pause, places the UI. |
| `native/ffx-unity-core/src/abi/map.rs` | `ffxu_save_place`: the place the game's save screen names this spot (header `ffx_unity_map.h`, binding `Interop/FfxGame.Map.cs`). `ffxu_walk_kind_map` (B167): what the walk mesh's switch kinds 0x30..0x3f stand for now, for click-to-move. `ffxu_map_destinations` (B183): active field minimap destination markers (`AtelGetGuideMapActorInfo`, flag `0x2000`). `ffxu_map_fog` (B371): read-only guide fog bitmap (64x64 bits) and cell transform, generation-gated. `ffxu_forced_lines` (B579): the event lines of a room whose script forces the player's direction, each with the floor it leads to (the room's script, read on a thread the first time its map is asked for). |
| `MapSelfTest.cs` | The player checks (`--map-shots`, `--map-bench`, `--map-chest-check`, `--map-primer-check`, `--map-fog-check`), and the walk to another room (`MapRoute` in `MapData.cs`). |

The picture is made in two steps, so the costly one need not run every frame:

1. **The room's picture** (`MapRenderer.DrawRoom`). The room's own renderers are drawn with `MapSurface.shader`
   into a private target from the map's camera. The game's camera and targets are never touched. The shader
   reduces each surface to a two-tone ramp with a little of its own hue, and writes normals and depth to a second
   target. `MapComposite.shader` then inks lines where the depth breaks or the surface turns. `MapWalk.shader`
   draws the floor, rim and gates on top; where the room's geometry hides them they still show, dimmer.
2. **The frame's picture** (`MapRenderer.DrawPicture`), every frame. The room's picture is carried into the current
   view by a homography of the ground plane, which is exact for points at the player's height. The markers and the
   frame (vignette, ring, shape in alpha) are drawn over it.

### Which of the room's materials are drawn

Measured over all 163 imported maps: every blended pass in the game's map files is the same blend, source alpha
over the picture. No map file has an added pass. Of 2065 blended materials, 1835 write depth and reach full alpha:
real surfaces (ground mixes, a plaza's emblem, planks, grass, ice) that blend only to soften their edges. The light
shafts, glows and shadow layers use the very same blend, so the blend cannot tell them apart. `MapSurfaces` goes by
what a material does:

| Material | Drawn |
| --- | --- |
| No blend (`FFXU/Classic/Map`, `FFXU/Foliage/Map`, `FFXU/Flora/MossMap`, `FFXU/Flora/LakeMap`) | Whole (pass 0), cut by its texture's alpha where the game cuts it. |
| Water (`FFXU/Classic/Water`) | Whole, as a flat tone. |
| Sky domes / horizon shells (`m_DObjKind == 1` non-water, or `SkyToggle` sky renderers such as Besaid Falls' unmarked cloud dome) | Excluded on room load (`MapSurfaces.IsSky`, `StateView3D.SkyRenderers`): never drawn and never widen `RoomShell`. Far-class `FFXU/Classic/Water` sea planes still draw as water without widening `RoomShell`. |
| Source alpha over the picture, depth written | As a layer (pass 1), after the solid parts, in the game's render-queue order, with the game's depth test and depth write. Each pixel covers what is below it by its alpha: nothing under 0.5, everything from 0.9. |
| The same, no depth written | Left out: a film over the scene. |
| Any other blend or blend operation | Left out. |
| A layer whose texture is one flat colour that is dark, or shaped only by its alpha | Left out: a shadow or a blob of light (`MapSurfaces.Film`; 7 materials in the whole game). |
| The 2D rooms' painted layers | Left out. |

Two-sided parts (cloth, thatch, leaves) are cut above head height only where they hang over the walkable floor,
within 4 units of it: there they would hide the room (a ceiling, an awning over the path). Beside the floor they
are kept. The first version cut them everywhere, which left a patchwork of holes in the roofs of Besaid Village's
huts (their domes are part single-sided, part two-sided).

Known: each of those huts still shows a small opening in its roof over the doorway. The walkable floor runs in
through the door, so the roof above it counts as hanging over the floor. It shows the door from above and was
accepted for this slice.

An interior's reach beyond its floor stops half way to its geometry's furthest side (`WalkGeometry.ReachWithin`):
its walls stand at the floor's edge, and what lies further out is the view through a door or a window.

The alpha cut is what keeps the shafts out: the lodge's light shaft reaches alpha 0.31 and its window light on the
floor 0.47, while a surface reaches 1. Leaving every blended material out, as the first version did, left holes in
the ground and the huts of Besaid Village. A film's texture is not readable, so its tone is read once per texture
when the room is set (one 64 x 64 mip drawn and read back), never per frame.

While the player walks, the room's picture is redrawn at 20 Hz, a little wider than the circle; the markers and the
glide between redraws run at the full frame rate. When neither the camera nor any marker moved, both pictures are
drawn again only about twice a second (so that a door that opened or a light that changed still shows). While the
room map opens the room is redrawn every frame; once open, when the view is dragged (up to 60 Hz), and its markers
every frame (the ring around the player moves).

## Cost

Measured with `--map-bench`, 1920x1080, Vulkan, on a Radeon RX 5700 XT (RADV), six seconds a phase, each beside a
baseline without the map (2026-12-04). Two rooms: Besaid's beach (developer save 7; 73 parts, 24 of them blended
layers) and Besaid Village (reached on foot with `--map-walk=17` from developer save 8; 79 parts, 53 blended layers,
seven exits), which is the heaviest room measured so far.

| | Beach: GPU, over the baseline | Beach: main thread | Village: GPU, over the baseline | Village: main thread |
| --- | --- | --- | --- | --- |
| Minimap, standing | 0.01 ms | 0.18 ms | 0.02 ms | 0.33 ms |
| Minimap, walking | 0.03 ms | 0.28 ms | 0.07 ms | 0.33 ms |
| Minimap, the room redrawn every frame (worst case) | 0.16 ms | 0.71 ms | 0.28 ms | 1.24 ms |
| Room map, open | 0.27 ms | 0.22 ms | 0.27 ms | 0.26 ms |
| Room map, the room redrawn every frame (dragging) | 0.73 ms | 0.65 ms | 0.96 ms | 1.20 ms |

The baselines were 1.56 ms of GPU time a frame at the beach and 1.43 to 1.51 ms in the village; other lanes' players
were running on the same card during the runs, so read the village's GPU column to about 0.05 ms. The map allocated
nothing in any phase (0 bytes a frame). From the first version on, `MapView.LoadRoom` in fact made a closure on every
frame (64 B a frame in every room; the B371 review's finding 6): its loads' work is now an object made when a load
starts (`PlaceNamesLoad`, `RoomLoad`), and `MapViewLoadRoomTests` holds the ways `LoadRoom` takes frame after frame
to 0 B.

The blended layers are cheap: with `--map-layers=off` the village's worst cases were 0.23 ms (minimap) and 0.93 ms
(room map) of GPU time, so the layers add 0.02 to 0.06 ms.

A second run after the frame's later changes (the same room, a busier box: 3.9 ms a frame without the map, where
the first run had 2.8 ms) gave the same GPU cost (0.03, 0.04, 0.24, 0.27 and 0.95 ms down the village's column) and
a main thread about a third slower in every phase, the baseline without the map included (0.45, 0.42, 1.56, 0.34
and 1.51 ms).

Known:

- The village's minimap costs 0.33 ms on the main thread, standing or walking, just over the 0.3 ms the lane aimed
  for. At the beach, drawing accounts for 0.03 of the 0.18 ms; the rest is the per-frame work around it (the state
  checks, the actors' places, placing the UI) and has not been split further.
- Dragging the village's room map costs 0.96 ms of GPU time, close to the 1 ms budget. A larger room than this one
  may go over it.

**The floor field.** `WalkGeometry` bakes a small texture over the room: for each texel, the distance to the walkable
floor and the height of the nearest floor. `MapSurface.shader` reads it to drop everything far from the floor and
everything more than about 7 m above it. That removes ceilings, upper storeys, skies and distant scenery without
knowing anything about a particular room.

**Rooms without 3D geometry** (the game's painted rooms) are drawn from the walk mesh alone, as a lit slab with a
grid (`MapSlab.shader`).

## The place's name

The title and the minimap's caption show the place the game's own save screen would name a save made on this spot:
`ffxu_save_place` (the game's `AtelGetSaveDic`: the place a script forced, else the running script's own), then
`FfxGame.PlaceName`, which is what the save screens read. So the map and the save screens always agree. The name
can change inside one room: Besaid's first map is "Besaid - Beach" on the sand, though its script's header says
"Besaid - Port". The map catalogue's name for the room is used only where the game has no place for the spot.

## Markers: what is real

Markers come only from the game's live state and the room's own script. Nothing is guessed:

- **Player, party, people, creatures:** the snapshot's actors, by kind. An actor hidden by an event or faded out is
  not marked; one that is only culled by distance is.
- **Save spheres:** actors with the model `f001`, the save sphere's model on every map.
- **Treasure chests:** actors with the model `f002` or `f170`. These are the only two models the game's scripts give
  the chest's open stand (`0x50021002`) to. Every chest script sets that stand via `Native_ChrSetAutoMotion` (`0x5025`)
  both when opened and on room load when its per-room save bit is set, and `Ch_MoveMotion` writes it into
  `Actor.Motion` (even for distance-culled chests). Closed chests stay solid gold and pinned to the minimap rim;
  opened chests (`0x50021002`, or while playing the opening motion `0x50021000` / `0x50021003`) are drawn as a dimmer
  hollow outline and are not pinned to the rim.
- **Al Bhed primers** (lane B297): actors with the model `f011` in the stand motion `0x500b1000`. Every primer's
  script sets that motion, reads its own bit of the game's primer flags (`Native_010e`) on room load and hides the
  model with the event hide bit (`Native_ChrHide 1`) once it was taken, and again as it is picked up; so a present
  primer is an untaken one and a taken one is left out like any actor hidden by an event. The census
  (`native/ffx-unity-core/src/primers.rs`, run with the game) holds the rule over every event script: 30 primer workers
  in 27 rooms on 25 flag bits, exactly bits 0-25 but 7; Primer VIII (bit 7) is never placed, Rin gives it in Mi'ihen's
  agency (`mihn0300`). The only other `f011` actors, two props in the Thunder Plains agency (`kami0100`), never get the
  stand motion and are not marked.
- **Exits:** the room script's triggers that change the map and have a line or a point in the script's constants.
  Triggers with no place are left out. The label is the destination's place name from the map catalogue; an exit
  whose destination has no name gets a marker and no label.
- **One-way arrows** (lane B579): the places a room's event script forces the player's direction (Sin's banks, for
  one). Two sources, both the game's own, and nothing is guessed.
  - *The lines* are the event's line triggers: workers of type 2 with a line and no exits (`MapData.EventLines`), read
    from the same game data as the exits. A line that changes the map is an exit, not an event line.
  - *The verdict* comes from the native reader of the room's script (`ffxu_forced_lines`): one row per decided line,
    naming its worker, the floor the player is carried to (1 = the higher floor only, 2 = the lower floor only) and
    where its first carry lands, x and z from the line's middle, when the script fixes them. A line the reader cannot
    decide is not listed and draws nothing; nor is one whose trigger a scene switches off once it has fired or on
    only in one story state, nor one whose crossing asks only behind a condition or off the entry's straight path.
  - *The arrow* stands at the line's middle and points towards that floor. Which side of the line lies higher is read
    from the walk mesh, exactly (`MapFloorNear`): the floor's height 12 units on either side of the line across it, at
    nine points along the line; the middle's own answer when it has one, else the side more points agree on. A rise
    under a fifth of the way (2.4 units) is flat to the map. A line whose floor says nothing across it (flat, no floor
    within 12 units of a side, or points that disagree) points towards the place its first carry lands, when the row
    names one at least 8 units from the line's middle; with neither it draws nothing, and its worker is named in the
    room's `ffx: map: ... forced lines:` log line, once per room.
  - It is a ground marker like an exit: never pinned to the rim, spread from other markers and the player's arrow, left
    under that arrow when the player stands on it; found with the fog like a chest; in the legend as "One way", only in
    a room that has one. The verdict is asked for once the room is in (again every quarter of a second while the
    script is still being read) and kept for the room, so no frame allocates. The floor is read once per room too: the
    mesh is passed over once for the asked lines' patch of ground, not once per point. A plug-in without the export, a
    missing archive or no game gives no arrows and raises nothing.
- **Mod markers** (lane B436, mod API 37): what Lua mods place with `ffxu.map_markers.set` (`docs/modding.md`), held
  by `ModMarkerRegistry`, the marker source beside the game's own. The map asks it only while a mod holds a marker,
  and only for the room shown: markers of other rooms stay held and are not drawn, and a stopped mod's go with it.
  A mod's marker is a `MarkerKind.Mod` with a `Look` (the star, shape 8 in `MapMarkers.shader`, or one of the game's
  own icons), its own colour and size, and the label the room map draws beside it; `"done"` is an alpha of 96 on the
  colour. It is drawn as a thing to walk to (`Layer` 2): spread aside with the rest, like the other sources it is
  collected only while the *Markers* setting is on, hidden under fog like a chest, and it is not in the legend.

**When markers meet.** The player's arrow is drawn last and never moves. An exit, a one-way arrow, a save sphere or a chest
that overlaps it, or one another, is moved aside on the screen (`MapMarkers.Spread`); people stay where they stand. A
thing the player stands on (its middle within half the arrow's radius) is not moved: it stays under the arrow.
Known: because people are never moved, a person's dot can sit half under a chest or an exit beside it.

**Under the room map's frame.** A marker under the legend bar, the title, the badge or the compass is not drawn
(`MapView.UnderChrome`): the frame would be drawn over it. The player's arrow always is, and the compass fades back
while the arrow is under it. The title and the compass sit on dark backings, so they stay readable when the room is
zoomed or slid under them.

Known, from the layout review (all polish): with the arrow at the compass the "YOU" tag is not shown, because the
compass still counts as taken while it is faded; the arrow itself is dimmed when the room is slid until it lies under
the title, the badge or the legend bar; and `UnderChrome` is asked with a marker's radius, so a save sphere's ring
can reach a few units under the edge of the title or the legend.

**Labels.** In the room map `MapLabels.Place` puts each exit's label above, below, right or left of its marker, near
or further off, on the side with the most room, and joins the two with a line from the marker's edge. Neither the
label nor its line may touch the player's arrow, its tag, another marker, or a label or line placed before. An exit
the player stands on is named beside the arrow and its tag as one group, never through them. Two names keep 6 units
apart. A name with no free place is not shown. The player's "YOU" tag goes below the arrow, or above, right or left
of it when a marker, the compass or the legend is in the way (`MapLabels.TagSide`), and is hidden when none is free.

Not shown, because the data is not in the state API yet: the current objective's direction (the game's guide map
destination marker) and the game's own "minimap off" flag. Both need a small native read.

## The pause

The room map holds the game through `GameHost.HoldPause` with its own owner (lane B31), so letting go never resumes
a hold of another owner (the Free camera, the operations menu's Pause row, F12's "Pause updates"). `MapPauseClaim`
still decides when: the map asks for the pause only when nobody has it, never acts while a menu is up, and resumes
only what it paused itself. Opening the Esc menu over the room map shuts the map at once.

`M` never reaches the game: `GameInput.OwnKey` keeps it back (the key is the Controls page's FFXU column's, `FfxuAction.RoomMap`, rebindable; lane B54). The game's default bindings leave M free.

## Checks

```sh
tools/unity.sh test                       # EditMode: RoomMapTests
tools/unity.sh test EditMode MapForcedLineTests   # the one-way arrows over synthetic rooms (lane B579): no game needed
```

Player checks need the game folder (`FFX_GAME_DIR`), `FFX_NO_STEAM=1` and a private display:

```sh
# pictures: the minimap, eight frames of the opening, the room map, two orbited views, and one with the room slid
# until the player is under the compass
FFXUnity.x86_64 --devsave=7 --language=en --assume-focus --mute --data-dir=<scratch> --map-shots=<dir>
# another room first (decimal or 0x): --map-jump=MAP,ENTRANCE
# or on foot, through this room's exit to that map (for rooms no developer save starts in): --map-walk=MAP (or MAP/MAP/..., one room after another: in and back out)
# the room as the first version drew it (no blended layers, two-sided parts cut everywhere), for a before-and-after pair: --map-layers=off
# a name shown in place of the place's (a long one, to see that it fits): --map-name=TEXT
# opened-chest check (lane B58): opens a chest on Besaid beach, saves and reloads, and captures before/after/reload pictures
FFXUnity.x86_64 --devsave=6 --language=en --assume-focus --mute --data-dir=<scratch> --map-chest-check=<dir>
# primer check (lane B297): on Bikanel (devsave 64, bika02) walks to the untaken primer, takes it, saves and reloads;
# the primer is marked before and left out after and after the reload; before/after/reload pictures of both maps
FFXUnity.x86_64 --devsave=64 --language=en --assume-focus --mute --data-dir=<scratch> --map-primer-check=<dir>
# fog-of-war check (lane B371): in Sin (devsave 109, sins02) or Omega Ruins (--map-jump=0x102,0): captures minimap,
# room map and Esc map before/after walking in both looks, verifies hidden-minimap reveal, toggle off, and save/reload
FFXUnity.x86_64 --devsave=109 --language=en --assume-focus --mute --data-dir=<scratch> --map-fog-check=<dir>
# fog census at every angle (lanes B501, B539): top, mid (45°) and low poses in both looks; FAIL on any leak
# (unexplored ink at half strength or more), any explored pixel the mist cut under half, or shape kept under .35.
# The other poses are pictures only. --map-fog-paint=R
# (developer builds only) reveals a radius around the player first, so a fresh save has a frontier to look at
FFXUnity.x86_64 --devsave=108 --map-jump=0x10f,0 --mute --data-dir=<scratch> --map-fog-walls=<dir> --map-fog-paint=260
# the cost on the GPU and the main thread, as JSON (run on a real GPU, not Xvfb): the minimap standing and
# walking, the room map, each beside a baseline without the map
FFXUnity.x86_64 --devsave=7 --language=en --assume-focus --mute --data-dir=<scratch> --map-bench=<file.json>
```

`--map-shots` also checks the pause: the game's update number must stand still while the room map is open and move
again after it closes. It ends with `ffx map: PASS` or `FAIL` in the log and the matching exit code.

## For lane B11 (viewport)

`MapView.Corner` is the minimap's container: an absolutely placed element, 22 units from the top-right corner of
the game UI's root. Move or re-parent it into the safe area; the map follows its `worldBound`. The place's name
hangs under it (5 units below, about 30 high, up to 60 wider on each side), so leave that much room below.
It is also the minimap's click target (2026-12-15): its hit area is the circle inscribed in its own bounds, wherever
it is moved to.

## A still for the Esc menu (lane B111)

`MapView.DrawStill(width, height, scale)` draws the current room once, for the
Esc menu's left rail (`UI/PauseInfoView.cs`) and for an in-game bug report: the
room framed as the room map frames it (`MapPose.YawToFill` on the picture's
aspect), the leader with facing, the exits and the other markers the player has
on, and none of the panel's chrome (`Mark` with `still: true`: nothing hides
under a title or a legend). It goes into the renderer's own still targets
(`MapRenderer.DrawStill`, a second `Targets` set), so the minimap's targets and
what they hold are untouched; the minimap's own picture is not redrawn for it.
Null when the room's map is not in (a 2D room, a battle arena).

A player's run reads the room from the start. An automated run (any self-test or
bench flag, `--minimap=on` aside) shows no minimap, so its checks' pictures stay
as they were, and reads the room only from the Esc menu's first open on
(`MapView.WantRoom`): nothing else of the map runs there.

`MapView.KeepStill` runs each frame from two frames after the room is
in (and after any deferred async blended-layer film probes finish). While the
room, window and UI scale are as they were and the still has the rail's size,
it is four compares. On a room change, or after a window or UI-scale change
(waiting four frames so `PauseInfoView.SyncClosedLayout` and Yoga settle the
rail's layout first), it warms the still off the open frame. `MapRenderer.DrawStill`
reuses its cached room base (`_still.HasBase`) when the target size, pose and
room textures match, redrawing only the markers and composite quad on open.
`MapView` also keeps its `_live` targets at the full room-map size across `M`
open/close so toggling the room map allocates no render targets, and rebinds
`MapRenderer._textured` to the renderers' live `sharedMaterials` whenever
`LiveLook.Revision` or `FoliageRuntime.MaterialRevision` changes so animated
textures keep running after F7 or Foliage Quality changes.
