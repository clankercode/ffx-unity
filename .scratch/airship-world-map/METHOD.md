# B463a airship-world-map: the method

How the game's airship destination screen works today (read from the code and the landed B329/B355/B380/B440/B459
reports on 2026-12-17), and how the new 3D world-map selection screen will be built on exactly the same seams.
Greybox only: every visual choice belongs to the design lane (`lane/airship-map-design`), which builds on the
`AirshipMapLook` seam defined below.

## Today's screen (map 382, `hiku21`)

- **Room/event.** Talking to Cid on the airship bridge (`hiku08`, map 194) loads map **382**, level `map/hiku/hiku21/`,
  event `event/obj/hi/hiku2100/hiku2100.ebp`. It is a 2D "UI prerender overlay" room: 48 layers in the localized
  folder (`hiku21`..`hiku30` per `World.Language`, resolved by `LocalizedAssets.MapLevel`; B329). Under the layers is
  the game's own 3D Spira world map with the airship marker and red route arrow (a blended character card, model f176;
  B459). Left sidebar `L01`, List/Input/Search buttons, HELP bar (game **Window 1**), radar, destination rows
  (map-part image frames 11..25), bottom ticker, the Yes/No travel popup is layer **L29**, the destination list is
  layers **L10..L12**. The game's camera orbits the terrain at −15°/s real time (worker 0 e8, loop `l1`; B380).
- **States the script runs.** NavMap main (3 buttons) → List (rows, Up/Down, Confirm) → fly? popup (L29, Confirm) →
  Cid voice line → `Native_MapChange` to the destination map. Input and Search are the other two main buttons:
  Input opens the password name-entry (FFXU's `NameEntryView` via the name-entry ABI); Search is the coordinate
  cursor over the world map. Six Search box triggers (workers 34..39) and three passwords set the 9 discoverable
  bits in `SaveData+0xc81` (mask `0x07f5`; passwords also write `SaveData+0x451`).
- **What FFXU already reads.** `game.AirshipDestinations()` returns the 9-bit mask (`ffxu_airship_destinations`);
  Modding API 17 exposes the catalog (`ModAirshipDestinations.All`: id, bit, Search display X/Y, password number) and
  localized names read from game text at run time (`scene:hiku2100` msgs 14..19, 8..10; `macro:macrodic` keys
  `11.128`, `11.31`). No game text is stored in git. The bundled `airship-helper` mod is a Lua window over the same
  data. The game's **full** destination list (the story places shown in the game's rows) is not read anywhere yet:
  today only the game's own layer images show it. The existing self-tests reach map 382 from `--devsave=108`
  (Save Sphere → Board airship → walk to Cid) and confirm the list opened via layers 10/11
  (`AirshipHelperSelfTest`, `AirshipLanguageSelfTest`); destinations the game lands on by map id: 49, 258, 21, 92,
  22, 58, 254, 137 for the discoverable set, plus the story rows (Besaid = map 19 per B380's probe).

## How the game gets its selection (the core method)

The event script on map 382 reads the pad itself (scan codes); the rows, cursor and travel result are all its own.
So the new screen does **not** replace the script — it replaces the *picture and the pointer*:

1. The game's screen keeps running underneath, exactly as today. The script, its unlock logic, password entry,
   Search, the voice line and the map change are untouched.
2. Our 3D world-map screen draws over the room (its own overlay stage, like the room graph and the party picker)
   and turns pad/key/mouse navigation on the 3D map into **the same scan-code taps the game's list already takes**:
   moving the 3D cursor to a place drives the game's list cursor to that row (Up/Down taps through the existing
   self-test input path, `GameInput` scan codes), and Confirm/Cancel go to the game unchanged. The game's list
   layers (L10..L12 rows and the left chrome) are hidden while our screen is up; the help bar (Window 1) and the
   Yes/No popup (L29) stay visible because they carry the script's own text.
3. The locked/unlocked state of every row is read the same way the row images are chosen: the game shows a row only
   when its place is available, and the discoverable bits come from `AirshipDestinations()`. For the story rows the
   screen mirrors what the game shows by watching which rows the script has on screen (layer/frame state in the
   snapshot) — the same source B380/B355 already use to tell "list open" from "list closed". Anything this read
   cannot tell apart (e.g. two destinations in one room, like password_2/3 sharing map 21) is kept as separate
   labelled places with the game's own disambiguator suffix, as API 17 already does.

Why this shape: it is the only replacement that cannot pick a place the game would not, travel on a locked row, or
desync from the script's own travel branches (story flags, Sin availability, the Blackdock/Ω special cases are all
inside `hiku2100`). It also needs no new native writes: input in, snapshot reads out — the same contract the
self-tests already prove on devsave 108.

## Place coordinates (run time, never in git)

Every destination needs one precise point on the (flat, north-up) world map. Sources, all read at run time:

- The 6 Search places carry exact display coordinates in the catalog already (`SearchX/SearchY`, the numbers the
  game's Search mode shows, X 0..80-ish, Y 0..80-ish; `abs(x)/abs(z)` of the script's box triggers, B355).
- The 3 password places have no Search coordinate; their point comes from their landing map's place in the same
  display space (measured once at run time from the game's own Search cursor mapping — see "Open points").
- The story places: points are ordered the same way as the game's rows (the game's list order is geographic,
  south→north roughly), and each row's point is read from the game's red-arrow/marker position for that row: when a
  row is highlighted the game moves the airship marker over the place on its 3D map. The marker's world position is
  in the snapshot's actor/part data (the f176 card), so the screen can calibrate its point set from the game's own
  geometry the first time each row is highlighted, and interpolate for rows never highlighted. If the marker read
  proves unreliable, the fallback is a fixed display-space point per row index measured live in the step-2 probe
  (drive the list, record the marker, ship the *measuring code*, not game data — the numbers are FFXU's own
  calibration of a licensed copy at run time, recomputed per install).

Normalization: display space → our map's unit square `(u, v) = (x/80, y/80)` with north up; our own greybox island
is drawn in that square. The design lane's island must be authored in the same square; the seam hands them `uv` per
place, never game units.

**Spira's real shape (lead, 2026-12-17).** The island is not invented: the game's own 3D world map is already drawn
under map 382 (`StateView3D.MapParts`, `ClassicLibrary` parts). At open, the core samples those parts' world-space
vertices into a heightfield in the same unit square (`AirshipMapWorld.SampleHeightfield`: per-cell max
height, x/z → u/v over the parts' bounds) and hands it to the look as `AirshipMapWorld` (`Heights`, `SeaLevel`,
`FromGame`, plus the places with their `uv`s). Read at run time from the player's own install, never written to git
or disk. The procedural greybox relief is only the fallback when that read yields no land (`FromGame = false`), and
the view logs which source it used (`ffx airship-map: terrain source=game|procedural-fallback …`).

## Scene, camera, labels (the greybox)

- **Where it lives.** `Runtime/AirshipMap/` (core) + `Runtime/AirshipMap/Look/` (design lane only). Built in code at
  open time into an off-screen-stage island far from the room (the RoomGraphScene3D pattern: own root, own camera),
  rendered into the main frame by the world camera's context render (the `OffscreenStage` + `OffscreenCameraGlobals`
  rule) or shown as the only camera while open (the room graph does the latter and restores on close). One scene
  total; no additive Unity scene (the project has one scene, `Boot.unity`).
- **Camera.** Perspective, fixed polar pose over the island centre (greybox default: azimuth 0 (north-up), elevation
  50°, distance fitting the unit square at 16:9 with margin); eased move to a place pose (same angles, centre on the
  place, distance ×0.55) when a place becomes active. All motion on real time (`Time.unscaledDeltaTime`), never game
  speed (B380's class rule). Zoom: wheel/triggers/PageUp/PageDown scale distance in a clamped band.
- **Terrain (greybox).** Built from `AirshipMapWorld.Heights` (the game's Spira, see above): one heightfield mesh +
  a flat sea quad, plain lambert-ish grey materials, no textures. When the run-time read fails, the same builder
  takes the procedural fallback heightfield (radial island, north massif). Either way the looks have Spira's
  silhouette to stylise (contour layers, inked coastline, relief) and the seam's terrain builder has a default.
  Place pins are small grey discs at each `uv`; the route from the airship's current point to the active place is a
  thin line mesh.
- **Labels.** Screen-space UIElements panels (Ui's `UIDocument`), one per place, positioned each frame by projecting
  the place anchor (pin + height offset) with the stage camera. Screen-space (not world sprites) because text must
  stay crisp at any zoom and the whole font stack (Ui's bundled faces + CJK fallbacks) already works in UIElements.
  Mechanics, all pure and unit-tested:
  - *State machine* per label: Idle → Hover (pointer over pin/label, or nearest-by-cursor) → Active (the row the
    game's cursor is on) → Selected (Confirm pressed, until the game's popup answers). Each state has a target
    `(scale, alpha, colourMix)` from the look; values ease toward it with a critically-damped approach (rate from the
    look), so no state ever pops.
  - *Scale* = look's per-state size × `clamp(referenceDistance / cameraDistance)` — grows coming in, shrinks going
    out, clamped both ends; idle labels also shrink with their distance from the active place (look's falloff).
  - *Fade* = look's per-state alpha × edge fade (0 outside the viewport + margin, 1 inside) × occlusion fade: a
    label whose anchor is behind terrain (one raycast-free depth test: anchor height vs. heightfield along the view
    ray, sampled from the same heightfield that built the mesh) fades to the look's occluded alpha, never to 0 for
    Active/Selected.
  - *Overlap*: after projection, labels are laid out in screen rects; idle labels that overlap a higher-priority
    label (Selected > Active > Hover > Idle; ties: nearer the active place) are nudged along screen-Y by the smallest
    offset that clears it (max 3 passes, then idle ones fade to the look's "crowded" alpha). Deterministic, no
    allocation per frame (rects in a pre-sized array).
  - Locked places (discoverable, not found) get the look's Locked treatment and are not selectable; undiscovered
    Search points are not drawn at all (the game does not show them either).

## Input

One input layer, three devices, no leak to the room behind:

- **Pad/keys:** left stick/dpad/arrows move a 2D cursor over the map; the *target* is the place whose screen
  position is nearest the cursor in the stick's direction (directional pick, as the room graph's
  `RoomGraphNavigation` does); South/Enter/C confirms, East/X/Esc cancels (closes our screen back to the game's
  main buttons by tapping Cancel to the game), PageUp/PageDown/triggers zoom.
- **Mouse:** hover = nearest place within a pixel radius of the pointer's projected pin; click confirms; wheel zooms;
  drag pans the camera centre (clamped to the island).
- While our screen is open, raw device input is read by us and **withheld from the game** (`GameInput.Withhold…`
  pattern); the only scan codes the game receives are the synthesized Up/Down/Confirm/Cancel taps that keep its list
  cursor in lock-step with our active place. Esc still opens FFXU's own menu above everything (existing order).

## The style seam: `AirshipMapLook` (for the design lane)

A plain C# class (no ScriptableObject authoring needed; one default greybox instance in the core, looks register
from `Look/`):

```csharp
public sealed class AirshipMapWorld {          // built by the core at open, handed to the look
    public float[] Heights; public int GridN;  // heights in the unit square (u,v), row-major, v north
    public float SeaLevel; public bool FromGame;   // false = procedural fallback (logged)
    public AirshipMapPlace[] Places;           // every destination: Id, Name (game text), Uv, Found, Row, Bit
}
public sealed class AirshipMapLook {
    public string Id;                              // "greybox", "papercraft", ...
    public IAirshipMapTerrain Terrain;             // Build(AirshipMapWorld world) -> island+sea under a parent
    public IAirshipMapPins Pins;                   // pin/flag/marker meshes per place state
    public IAirshipMapRoutes Routes;               // airship→active route line rendering
    public AirshipLabelStyle Idle, Hover, Active, Selected, Locked;   // size px, colour, bg colour, alpha
    public float LabelEaseRate, CameraEaseRate;    // per-second approach rates
    public float OccludedAlpha, CrowdedAlpha;      // label mechanics, look-tuned
    public Color Sky, Fog;                          // stage ambience
}
```

The core owns: scene graph, camera, projection, label layout/overlap/occlusion, input, game lock-step, state reads.
A look owns: every mesh's shape beyond the pins' anchor points, every material/shader, label typography (font choice
from Ui's stack, sizes, colours, backgrounds), easing feel (rates), and any decoration meshes. The core must render
acceptably with the greybox look alone — the design lane never has to touch core files; seam changes come back to
this lane via the lead.

## Cost plan

Open-screen budget (owner-scale: this is a menu, frame work is what matters): terrain ≤ 20k tris in 2 draws, pins
≤ 1 instanced draw, route 1 draw, labels are UIElements (one panel repaint only when transforms change — they change
only while the camera or a state is moving, and settle to zero). No per-frame allocation (allocation-window rule),
no shadow pass of our own (URP main light shadows off on the stage camera), no post. Target: main-thread work
< 0.5 ms and GPU < 0.5 ms mean at 1920×1080 with the greybox; measured on x-left `--exclusive` with the work-based
frame times (main−waits + GPU, mean + p99), before/after against the game's own screen open on the same save.

## Build order (this lane)

1. **This method** (done; "method <sha>").
2. **Greybox + seam + tests + self-test**: `Runtime/AirshipMap/` core with the greybox look, EditMode tests for the
   pure mechanics (projection/scale/fade/overlap/state machine/directional pick — red first), and
   `--selftest-airship-map` that boots devsave 108, opens the screen, hovers and selects every unlocked place in
   turn, flies to one, and FAILs fast if stuck ("greybox <sha>" → the design lane merges here).
3. **Full replacement**: the game lock-step on map 382 (hide the game's rows, drive its cursor, keep Window 1/L29),
   all destinations with locked/unlocked states, stills at 16:9 and 21:9 with label rects + overlap counts, cost
   A/B on x-left, then the brief's checks and REPORT.

## Step H changes (from the step G live runs)

- **Stage into a texture, on an opaque layer.** The stage camera draws into a screen-size texture (B10G11R11, MSAA
  up to 4, depth 24; RGBA8 sRGB fallback) shown as the background of the screen's own UI layer, held through `LivePicture`
  (a lost texture hides, never shows stale). The layer's colour is the look's sky. The layer is kept each frame over
  the safe area (the game's list and help line) and under FFXU's front tier (Esc menu, toasts, bug report)
  (`PlaceOverGameUi`); the stage takes the pointer so a click never reaches the hidden list. Without a texture the
  camera falls back to the back buffer and the layer stays see-through (logged).
- **Labels in panel units.** Rects are laid out in screen px (anchors, overlap, picking, census) and written to the
  styles through `ScreenToPanelRect`; the self-test reads each drawn label back and holds it within 3 px.
- **Opens on the whole map.** `FitDistance` gives the nearest orbit distance at which every pin and its label are on
  screen (two passes: label scale depends on distance). The census runs there and requires every found label on
  screen. Tab / Home / pad North return to it; activating a place flies in as before.
- **Land from triangles.** The map-382 land is rasterised triangle by triangle onto the board grid (`SampleBoardMesh`),
  and the sea is the board plane's own height (`BoardPlaneY` → `SeaFromBoard`), not a fixed share of the range.
- **One place table (lead's design note; chosen: move, no pin test).** The 9 discoverable places' facts (id, bit,
  Search X/Y, password number, hiku2100 message index, macrodic key, suffix) live once, in Runtime
  (`AirshipMapData.Destinations`). The API-17 catalog `ModAirshipDestinations.All` is built from that table at type
  load (`FromRuntimeTable`; FFXU.Modding already references FFXU.Runtime and sees its internals), so the Lua API and the
  3D map cannot disagree. The earlier second table and its field-by-field pin test are gone;
  `Api17CatalogIsBuiltFromTheOnePlaceTable` checks the build carries every field (red step `catalog-no-suffix`).

## Open points (measure at step 2, do not guess)

- The full row list and per-row marker position: drive the game's list on devsave 108 (and a late save with all
  destinations), log rows shown, cursor row, and the f176 marker's snapshot position per row. This decides whether
  places calibrate from the marker or from a per-row measured point.
  *Found 2026-12-18:* lane B400 (completionist, not landed yet) already reads the list natively from `hiku2100`'s
  own variables (`v7` cursor row, `v16` last row, `v18[]` destination ids 1..26, id → map table). Step 3 builds on
  that read once it lands instead of adding a second one; the row list then comes from the script, not from layers.
- Search display bounds (is the game's display square 0..80 on both axes?) and the password places' points in that
  space — from the same probe (Search cursor read-out vs. marker position).
- Whether hiding L10..L12 (and the left chrome) while keeping Window 1 + L29 is clean in both looks (Classic draws
  the same layers through the same overlay pass; B380).
- Lua: mods already read destination state via API 17 (`ffxu.airship.destinations()`); the new screen adds no Lua
  surface. If the review wants an "airship map open/place changed" event, that is a new API number — ask the lead,
  don't take one (per the brief).
