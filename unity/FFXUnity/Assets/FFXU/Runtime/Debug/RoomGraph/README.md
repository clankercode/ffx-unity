# Room Graph (Debug Launcher › Room graph)

Full-screen interactive 3D (default) and 2D graph of all Final Fantasy X field rooms, grouped onto a stylized 3D Spira
diorama with region plateaus, linked by their script doorway/loading-zone exits, and colored with live lock, visit,
airship-unlock, and warp-refusal state. Dev builds only (`BuildFlavor.IsDev`), opened from the debug launcher (`~` ›
**Room graph**).

## Files

- `RoomGraphRegions.cs` — Hand-written table mapping FFX 4-letter level prefixes (`bsil`, `ptkl`, `luca`, …) to Spira
  regions, accent colours, and world-map anchor positions (unknown prefixes fall back to `Other`).
- `RoomGraphData.cs` — Loads every field room from `FfxGame.ClassicMapCatalogue(language)` and every room's script
  exits, known entrance numbers, and analyzed Atel `story_progress` exit conditions via `FfxGame.ClassicAllMapExits()`
  (`ffxu_classic_all_map_exits`, cached once per open archive) off the main thread. Merges reciprocal exits (`A↔B`)
  into one two-way edge and keeps one-way exits (`A→B`) directed. Caches the result as JSON under
  `<Paths.Data>/debug/room-graph.json` (schema v4), keyed by `FFX_Data.vbf` and `FFX.exe` sizes/timestamps and language.
- `RoomGraphLockState.cs` — Live lock, visit, airship-unlock, and warp-refusal evaluator shared by both 3D and 2D views:
  - Evaluates each exit's Atel script `story_progress` (`g_SaveData + 0x0bec`, Storage 0 `+0x0a00`) interval condition
    against the live save's `story_progress` into **Open**, **Locked**, or **Unknown** (never guessed).
    `native/ffx-import/src/exits.rs` claims **Open** only for a path from an entry that runs unasked (a worker's init
    and main, or the trigger entries of a trigger nothing can switch off) through story checks alone. A trigger its own
    or another worker's code can disarm (`0x0035`, `0x0056`/`0x005c`, `0x0132`, opcode `79`), an entry run only on
    request (`req*`, type 0 and type 4 workers), a branching init, or a worker that writes `story_progress` itself
    stays Unknown, keeping only the story bounds it proves (Locked outside them). Live census (329 rooms, 677 exits):
    339 always, 32 story, 12 partial, 294 unknown.
  - Reads live save evidence via `ffxu_room_graph_save_state` (`current_room_id`, `last_room_id`, `saved_current_room_id`,
    `saved_last_room_id`, `last_save_sphere_map`, `affection_room_flags` bitfield at `+0x4c`, and
    `unlocked_airship_destinations` at `+0xc81`) plus session-visited rooms (reset on save reload).
  - Loads the native warp-refusal table once via `ffxu_map_jump_refused_rooms` (single source of truth in `map_jump.rs`).
- `RoomGraphLayout.cs` — Deterministic 2D world-map layout (non-overlapping region boxes and intra-region force pass).
- `RoomGraphLayout3D.cs` — Deterministic 3D Spira layout seeded from `RoomGraphLayout` (+X East, +Z North, regional
  elevation from ocean Y=0 to Mt. Gagazet and floating Airship/Sin platforms) with a 3D force and minimum-separation
  pass, plus the pure `RoomGraphOrbitCamera` across three zoom levels (**Spira** → **Region** → **Room**).
- `RoomGraphScene3D.cs` — Procedural 3D Spira renderer on its own layer (layer 29) and URP Base camera (`depth = 50`,
  `renderPostProcessing = false`, `renderShadows = false`) using lightweight vertex-lit shaders
  (`Resources/RoomGraph3DOpaque.shader` and `Resources/RoomGraph3DTransparent.shader`). Keeps the live game running
  underneath; disabled with zero per-frame work when closed or in 2D mode.
- `RoomGraphNavigation.cs` — Pure keyboard and gamepad navigation helpers: directional room picking within ±45° across
  regions (2D world or 3D screen-projected), camera edge-following, details-card row model, cyclic stepping, and
  device- and mode-aware bottom hint text via `ButtonGlyphs`.
- `RoomGraphView.cs` — Unified 3D (default) and 2D viewer sharing one data model, one live lock/visit state, one
  selection, one search box, and one details card. Switching via **Tab** / pad **LB** (`L1`) / top-bar button keeps the
  selected room and open details card. Holds game input (`GameHost.Capture`) and claims Escape
  (`PcMenuRouting.EscapeClaimed`) while open; zero per-frame work while closed except following an active warp.
- `RoomWarpTracker.cs` — Pure C# entrance-picker rules (`RoomWarpRules`) and arrival follow-up (`RoomWarpTracker`).
- `RoomGraphSelfTest.cs` — Automated player check (`--selftest-room-graph`; default captures 3D Spira/Region/Room+card
  and 2D switched pictures; `--graph-keys` for keyboard navigation; `--graph-pad` for virtual gamepad;
  `--room-graph-cost` for frame-work profiling across zoom levels and cold/warm open times).
- `RoomWarpSelfTest.cs` — Automated warp check (`--selftest-room-warp`, `--warp-keys`, `--warp-pad`,
  `--room-warp-refusals`, `--room-warp-list=M1,M2,...`).

## Controls

The graph opens in **3D** by default and tracks three input states (**Graph**, **Card**, **Search**), updating the
bottom hint strip for the active mode (3D/2D), state, and last input device (`ButtonGlyphs`).

### Graph (3D & 2D)

- **Select room**: Arrow keys / **WASD** / D-pad / Left stick (picks nearest room within ±45° in screen space across
  regions; view follows near the edge; starts on current room) · or **hover** with mouse
- **Pan**: Left or middle mouse **drag** (ground point stays pinned under the pointer in 3D) · Right stick in 2D
- **Orbit (3D)**: Right mouse **drag** · **Q** / **E** · Right stick (map-viewer "grab the world" convention: drag/push
  right turns the world right / camera orbits left; drag/push up tilts the camera more downward)
- **Zoom**: **Mouse wheel** (toward pointer) · **PageUp** / **PageDown** (numpad `+` / `-`; `-` stays withheld for FPS HUD) · **LT**
  (`L2`) & **RT** (`R2`) — smoothly moves through **Spira** → **Region** → **Room** levels (room labels appear as you
  zoom in)
- **Switch 3D ↔ 2D**: **Tab** · **LB** (`L1`) · top-bar **2D / 3D (Tab)** button (preserves selection and open card)
- **Open details card**: **Enter** / **Space** / **A** (`×`) · or **click** a room
- **Focus search**: `/` / **Y** (`Δ`) · or click the search box
- **Fit all of Spira**: **F** / **X** (`□`) · or top-bar **Fit (F)** button
- **Centre on current**: **C** / **RB** (`R1`; not R3, the room map's key) · or top-bar **Current (C)** button
- **Close**: **Esc** / **B** (`○`) / **View** (`Share`) / mouse back / **×**

### Details card

- **Walk rows**: `↑` `↓` / **W** **S** / D-pad / Left stick (entrance picker, **Warp here**, exits with live lock
  status, and one-way incoming links)
- **Cycle entrance**: `←` `→` / **A** **D** / D-pad / Left stick on the Entrance row (when > 1 entrance is known)
- **Apply row**: **Enter** / **Space** / **A** (`×`)
- **Switch 3D ↔ 2D**: **Tab** / **LB** (`L1`) (keeps card pinned)
- **Unpin card**: **Esc** / **B** (`○`) / mouse back / card **×** (a second **Esc** / **B** closes the graph)

### Search

- **Filter**: type place name, region, level, event name, or map number
- **Walk matches**: `↑` `↓` / D-pad / Left stick
- **Jump to match**: **Enter** / **A** (`×`) or click a match (centres and pins its details card)
- **Cancel search**: **Esc** / **B** (`○`)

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

# 1920x1080 exclusive cost benchmark on test-box:
tools/test-box.sh (not published) run --exclusive --timeout 180 -- \
  --selftest-room-graph --room-graph-cost --devsave=7 --assume-focus --mute
```
