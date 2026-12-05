# Lane B64 `room-graph`: Debug launcher › Room graph

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

The owner, 2026-12-05 evening: a room graph in the debug launcher that "shows all the rooms on a graph, roughly
corresponding to a world map; each region should be grouped together. The rooms are visually linked by edges
indicating doors/loading zones between the rooms (like what the minimap shows)". BACKLOG, Dev tools: "Debug launcher ›
Room graph". The launcher (lane B44, landed b25e548) is in `Runtime/Debug/Launcher/`; a feature adds itself with one
`LauncherEntries.Add(...)` call (read `LauncherEntries.cs` and `LauncherBuiltIns.cs`).

## What FFXU knows already (read it first)

- **Every room and its place name:** `game.ClassicMapCatalogue(language)` (JSON: `levels[]`, each with `events[]` of
  `map` and `place`), parsed by `MapData.ParsePlaces` (`Runtime/Map/MapData.cs`). The room map
  (`Runtime/Map/MapView.cs`, near line 348) loads it off the main thread.
- **A room's exits:** `game.MapExits(map)` (`Interop/FfxGame.Content.cs`): the level and the maps its event script
  jumps to, read by `ffx_import::Importer::map_exits` (`native/ffx-import/src/lib.rs`) on a native thread on the first
  ask, `null` until ready. `Runtime/MapPrefetch.cs` is a user. Asking for all rooms one by one starts one thread per
  map (`native/ffx-unity-core/src/classic.rs`, `Classic::map_exits`): don't fire hundreds at once; ask in a small
  queue, or add one batch export if that's much simpler (say so in the report if you touch native code).
- **The room map's exits** (`MapExit` in `MapData.cs`, walk-mesh exit lines): same idea per room, with positions.
- **The UI:** the launcher and test helper are UI Toolkit (`TestHelper.cs`: `Build(VisualElement root)`), dev builds
  only (`BuildFlavor.IsDev`), they hold input while open and chain `PcMenuRouting.EscapeClaimed`. Follow them.

## What to build

1. **The graph's data.** Every room (map number) with its place name and its region (Besaid, S.S. Liki, Kilika, Luca,
   Mi'ihen, Mushroom Rock, Djose, Moonflow, Guadosalam, Thunder Plains, Macalania, Bikanel, Bevelle, Calm Lands,
   Gagazet, Zanarkand, Airship, Sin, Baaj, Zanarkand (dream), Omega, other) from the level's name (`bsil`, `kilk`,
   `luca`, ...: one table, with a test), and its exits to other rooms. Read once, on first open, off the main thread;
   cache the result as JSON under the data folder (`Paths.Data`, e.g. `debug/room-graph.json`, keyed by the game
   files' identity so a new install rebuilds it). Nothing of the game in the repository or the build.
2. **The layout.** Regions placed roughly as on the world map (a hand-written table of region centres, Besaid lower
   left of Kilika and so on, from the game's world map); rooms of a region laid out inside its box by a small
   deterministic force or layered layout so linked rooms sit near each other. Deterministic: the same picture every
   open.
3. **The view.** Launcher entry "Room graph": a full-screen panel. Region boxes with their names; each room a dot or a
   small box; edges for exits (one line for a two-way pair, an arrow for one-way). Mouse wheel zooms around the
   pointer, drag pans, `F` fits all, Esc closes. Hover a room: its place name, map number and level, its exits listed.
   The current room is marked and centred on open. Search box: type a place name or map number to jump to it.
   Click a room: show its details (no warp in this lane; a "Warp" button is a follow-up for later).
4. **Cost.** Closed: nothing per frame. Open: smooth panning at 1080p (draw with `generateVisualContent`/`Painter2D`
   or a mesh, not a VisualElement per edge if that is slow); report the open cost.

## Checks

- EditMode tests: the region table (every level prefix the catalogue has maps to a region or "other"), the cache
  round trip, the layout is deterministic, two-way edges merge.
- A self-test `--selftest-room-graph --devsave=7 --assume-focus`: opens the launcher, opens Room graph, waits for the
  data, checks the room count and that the current room is marked, saves a picture, closes. Hidden x-boss runs
  (`tools/xleft.sh --host x-boss run --headless`) at 1280×720 and 1920×1080; pictures of the whole graph, a zoomed
  region (Besaid) and the hover card in `.scratch/room-graph/`. Look at them and fix anything overlapping or unreadable.
- `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed), `python3 -I tools/check-privacy.py`.
- A small change to drawing nothing in the game: no sweep needed unless you touch the game's picture.

## Files you own

- New: `Runtime/Debug/RoomGraph/` (data, layout, view, self-test, README), its tests.
- One `LauncherEntries.Add` call (in your own code, or one line in `LauncherBuiltIns.cs`).
- If needed: one batch export for exits (native `ffx-unity-core` + `Interop/`), kept small, with a native test.

Other lanes now: falling-water (R10; `Runtime/Look/FallingWater/`), anti-aliasing (B63, under review), background-power
(B61; a Display row), battle-cameras (B52; a Battle row, `BattleHudView.cs`), lua-mods (B62; a Mods page). Don't edit
`DebugLauncher.cs`, `TestHelper*.cs` or `Runtime/Map/` beyond reading; if you need a hook there, say so.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only.

## When done

Write `.scratch/room-graph/REPORT.md` in the worktree: what the graph shows, how the data is read and cached, the
pictures' paths, the open cost, the checks with their numbers, and what still reads wrong. Commit on
`lane/room-graph`.
