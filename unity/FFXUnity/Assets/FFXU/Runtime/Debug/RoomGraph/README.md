# Room Graph (Debug Launcher › Room graph)

Full-screen interactive graph of all Final Fantasy X field rooms, grouped into Spira world-map regions and linked by
their script doorway/loading-zone exits. Dev builds only (`BuildFlavor.IsDev`), opened from the debug launcher (`~` ›
**Room graph**).

## Files

- `RoomGraphRegions.cs` — Hand-written table mapping FFX 4-letter level prefixes (`bsil`, `ptkl`, `luca`, …) to Spira
  regions, accent colours, and world-map anchor positions (unknown prefixes fall back to `Other`).
- `RoomGraphData.cs` — Loads every field room from `FfxGame.ClassicMapCatalogue(language)` and every room's script
  exits and known entrance numbers via `FfxGame.ClassicAllMapExits()` (single-pass native export
  `ffxu_classic_all_map_exits`, with a bounded 4-in-flight `MapExits` fallback for older native builds) off the main
  thread. Merges reciprocal exits (`A↔B`) into one two-way edge and keeps one-way exits (`A→B`) directed. Caches the
  result as JSON under `<Paths.Data>/debug/room-graph.json`, keyed by `FFX_Data.vbf` and `FFX.exe` sizes/timestamps,
  language, and schema version.
- `RoomGraphLayout.cs` — Deterministic world-map layout: sizes region boxes to room counts, places them near Spira
  world-map anchors, separates overlapping boxes, then lays out rooms inside each box using deterministic BFS ordering,
  Fruchterman-Reingold force relaxation (with gentle cross-region border affinity), and a minimum-separation pass.
- `RoomGraphNavigation.cs` — Pure keyboard and gamepad navigation helpers: directional room picking within ±45° across
  regions, camera edge-following, details-card row model (entrance picker, Warp here, exits/incoming links), cyclic
  stepping, and device-aware bottom hint text via `ButtonGlyphs` (Keyboard, Xbox, PlayStation).
- `RoomGraphView.cs` — Full-screen UI Toolkit viewer drawing grid, region boxes, batched curved/straight edges,
  one-way arrowheads, and room nodes via `generateVisualContent` / `Painter2D`, plus pooled non-overlapping region and
  zoomed room labels. Supports mouse, keyboard, and gamepad navigation with a live device-aware hint strip. The pinned
  details card includes a **Warp here** button (with an entrance picker when script exits know more than one entrance
  for the room; otherwise entrance 0), live native refusal text when a warp is unsafe, and a warning that the room's
  own event runs as if walked into and can change story progress (the only undo is a save from before the warp: the game
  rewrites its autosave on arrival). Holds game input (`GameHost.Capture`) and claims Escape
  (`PcMenuRouting.EscapeClaimed`) while open; zero per-frame work while closed except while following an active warp.
  The native gate behind the button is read only while the card asks (about 2 µs a game update then, none else).
- `RoomWarpTracker.cs` — Pure C# entrance-picker rules (`RoomWarpRules`) and arrival follow-up (`RoomWarpTracker`):
  checks that the room changes within 10 s and the party leader regains control, failing immediately with a red banner
  on native/host refusal or when the game stops updating or sits without control for 5 s.
- `RoomGraphSelfTest.cs` — Automated player check (`--selftest-room-graph`; `--graph-keys` for keyboard navigation and
  card/Warp flow, `--graph-pad` for virtual gamepad navigation and pad glyphs).
- `RoomWarpSelfTest.cs` — Automated warp check (`--selftest-room-warp`; `--warp-keys` for keyboard-only search + Enter
  warp, `--warp-pad` for virtual gamepad link-walk + South warp; `--room-warp-refusals` tries a warp live with the field
  menu open, at a talk box in Kilika port's arrival scene and in a battle (`--battle=8,0,4`);
  `--room-warp-list=M1,M2,...` for multi-room matrix sweeps).

## Controls

The graph tracks three input states (**Graph**, **Card**, **Search**) and shows the active bindings in the bottom hint
strip, switching to Xbox or PlayStation glyphs (`ButtonGlyphs`) when a gamepad is used. Moving the mouse hands selection
back to hover immediately.

### Graph

- **Select room**: Arrow keys / **WASD** / D-pad / Left stick (picks the nearest room within ±45°, across regions; the
  view follows when the selection nears the edge; starts on the current room) · or **hover** with mouse
- **Pan**: Right stick · or **drag** (left or middle mouse button)
- **Zoom**: **PageDown** / **PageUp** (numpad `-` / `+`; `-` / `=` only when rebound away from FFXU's keys: `-`
  is the FPS display) / **LT** (`L2`) & **RT** (`R2`) around the selected room · or **mouse
  wheel** around the pointer
- **Open details card**: **Enter** / **Space** / **A** (`×`) · or **click** a room
- **Focus search**: `/` / **Y** (`Δ`) · or click the search box
- **Fit all**: **F** / **X** (`□`) · or top-bar button
- **Centre on current**: **C** / **RB** (`R1`; not R3, the room map's key) · or top-bar button
- **Close**: **Esc** / **B** (`○`) / **View** (`Share`) / mouse back / **×**

### Details card

- **Walk rows**: `↑` `↓` / **W** **S** / D-pad / Left stick (walks the entrance picker, **Warp here**, exits, and
  one-way incoming links)
- **Cycle entrance**: `←` `→` / **A** **D** / D-pad / Left stick on the Entrance row (when > 1 entrance is known)
- **Apply row**: **Enter** / **Space** / **A** (`×`) (selects an exit room, cycles entrance, or triggers **Warp here**;
  pressing **Warp here** closes the graph, releases input immediately, queues `ffxu_request_map_jump` at the next native
  frame boundary, and follows arrival)
- **Unpin card**: **Esc** / **B** (`○`) / mouse back / card **×** (a second **Esc** / **B** closes the graph)
- **Focus search**: `/` / **Y** (`Δ`)

### Search

- **Filter**: type place name, region, level, event name, or map number
- **Walk matches**: `↑` `↓` / D-pad / Left stick
- **Jump to match**: **Enter** / **A** (`×`) or click a match (centres and pins its details card)
- **Cancel search**: **Esc** / **B** (`○`) (returns to the graph without closing it)

## Running the self-tests

```bash
tools/test-box.sh (not published) --host local-box run --headless --timeout 180 -- \
  --selftest-room-graph --devsave=7 --assume-focus --mute \
  --room-graph-shots=room-graph-shots

tools/test-box.sh (not published) --host local-box run --headless --timeout 180 -- \
  --selftest-room-graph --graph-keys --devsave=7 --assume-focus --mute \
  --room-graph-shots=graph-keys-shots

tools/test-box.sh (not published) --host local-box run --headless --timeout 180 -- \
  --selftest-room-graph --graph-pad --devsave=7 --assume-focus --mute \
  --room-graph-shots=graph-pad-shots

tools/test-box.sh (not published) --host local-box run --headless --timeout 240 -- \
  --selftest-room-warp --devsave=7 --assume-focus --mute \
  --room-warp-shots=room-warp-shots

tools/test-box.sh (not published) --host local-box run --headless --timeout 240 -- \
  --selftest-room-warp --warp-keys --devsave=7 --assume-focus --mute \
  --room-warp-shots=warp-keys-shots

tools/test-box.sh (not published) --host local-box run --headless --timeout 240 -- \
  --selftest-room-warp --warp-pad --devsave=7 --assume-focus --mute \
  --room-warp-shots=warp-pad-shots
```
