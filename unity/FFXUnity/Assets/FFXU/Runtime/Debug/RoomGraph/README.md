# Room Graph (Debug Launcher › Room graph)

Full-screen interactive graph of all Final Fantasy X field rooms, grouped into Spira world-map regions and linked by
their script doorway/loading-zone exits. Dev builds only (`BuildFlavor.IsDev`), opened from the debug launcher (`~` ›
**Room graph**).

## Files

- `RoomGraphRegions.cs` — Hand-written table mapping FFX 4-letter level prefixes (`bsil`, `ptkl`, `luca`, …) to Spira
  regions, accent colours, and world-map anchor positions (unknown prefixes fall back to `Other`).
- `RoomGraphData.cs` — Loads every field room from `FfxGame.ClassicMapCatalogue(language)` and every room's script
  exits via `FfxGame.ClassicAllMapExits()` (single-pass native export `ffxu_classic_all_map_exits`, with a bounded
  4-in-flight `MapExits` fallback for older native builds) off the main thread. Merges reciprocal exits (`A↔B`) into
  one two-way edge and keeps one-way exits (`A→B`) directed. Caches the result as JSON under
  `<Paths.Data>/debug/room-graph.json`, keyed by `FFX_Data.vbf` and `FFX.exe` sizes/timestamps, language, and schema
  version.
- `RoomGraphLayout.cs` — Deterministic world-map layout: sizes region boxes to room counts, places them near Spira
  world-map anchors, separates overlapping boxes, then lays out rooms inside each box using deterministic BFS ordering,
  Fruchterman-Reingold force relaxation (with gentle cross-region border affinity), and a minimum-separation pass.
- `RoomGraphView.cs` — Full-screen UI Toolkit viewer drawing grid, region boxes, batched curved/straight edges,
  one-way arrowheads, and room nodes via `generateVisualContent` / `Painter2D`, plus pooled non-overlapping region and
  zoomed room labels. Holds game input (`GameHost.Capture`) and claims Escape (`PcMenuRouting.EscapeClaimed`) while
  open; zero per-frame work while closed.
- `RoomGraphSelfTest.cs` — Automated player check (`--selftest-room-graph`).

## Controls

- **Drag** (left or middle mouse button): pan
- **Mouse wheel**: zoom around pointer
- **Hover room**: floating card with place name, map number, level, region, and exits (`↔` two-way / `→` one-way)
- **Click room**: pinned details card with clickable exits and one-way incoming links
- **Search box**: filter by place name, region, level, event name, or map number; press **Enter** or click a match to
  jump
- **F**: fit the whole world map
- **C**: centre on the current room
- **Esc** / mouse back / **×**: close

## Running the self-test

```bash
tools/test-box.sh (not published) --host local-box run --headless --timeout 180 -- \
  --selftest-room-graph --devsave=7 --assume-focus --mute \
  --room-graph-shots=room-graph-shots
```
