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
- `RoomGraphView.cs` — Full-screen UI Toolkit viewer drawing grid, region boxes, batched curved/straight edges,
  one-way arrowheads, and room nodes via `generateVisualContent` / `Painter2D`, plus pooled non-overlapping region and
  zoomed room labels. The pinned details card includes a **Warp here** button (with an entrance picker when script
  exits know more than one entrance for the room; otherwise entrance 0), live native refusal text when a warp is unsafe,
  and a warning that the room's own event runs as if walked into and can change story progress (the only undo is a save
  from before the warp: the game rewrites its autosave on arrival). Holds game input (`GameHost.Capture`) and claims
  Escape (`PcMenuRouting.EscapeClaimed`) while open; zero per-frame work while closed except while following an active
  warp. The native gate behind the button is read only while the card asks (about 2 µs a game update then, none else).
- `RoomWarpTracker.cs` — Pure C# entrance-picker rules (`RoomWarpRules`) and arrival follow-up (`RoomWarpTracker`):
  checks that the room changes within 10 s and the party leader regains control, failing immediately with a red banner
  on native/host refusal or when the game stops updating or sits without control for 5 s.
- `RoomGraphSelfTest.cs` — Automated player check (`--selftest-room-graph`).
- `RoomWarpSelfTest.cs` — Automated warp check (`--selftest-room-warp`; `--room-warp-refusals` tries a warp live
  with the field menu open, at a talk box in Kilika port's arrival scene and in a battle (`--battle=8,0,4`);
  `--room-warp-list=M1,M2,...` for multi-room matrix sweeps).

## Controls

- **Drag** (left or middle mouse button): pan
- **Mouse wheel**: zoom around pointer
- **Hover room**: floating card with place name, map number, level, region, and exits (`↔` two-way / `→` one-way)
- **Click room**: pinned details card with **Warp here**, entrance picker (when > 1 entrance is known), clickable exits,
  and one-way incoming links. Pressing **Warp here** closes the graph, releases input immediately, queues
  `ffxu_request_map_jump` at the next native frame boundary, and follows arrival.
- **Search box**: filter by place name, region, level, event name, or map number; press **Enter** or click a match to
  jump
- **F**: fit the whole world map
- **C**: centre on the current room
- **Esc** / mouse back / **×**: close

## Running the self-tests

```bash
tools/test-box.sh (not published) --host local-box run --headless --timeout 180 -- \
  --selftest-room-graph --devsave=7 --assume-focus --mute \
  --room-graph-shots=room-graph-shots

tools/test-box.sh (not published) --host local-box run --headless --timeout 240 -- \
  --selftest-room-warp --devsave=7 --assume-focus --mute \
  --room-warp-shots=room-warp-shots
```
