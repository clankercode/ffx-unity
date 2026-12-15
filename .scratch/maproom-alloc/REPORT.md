ready 19dbf330f

**Cause.** `MapView.LoadRoom` runs every frame. Its two `FrameWorkers.Run` lambdas captured `game`, `language`, `level` and `map`, and C# makes a method's closures on entering it: 64 B every frame, in every room and phase.

**Fixes** (`lane/maproom-alloc`)
- `5ec4446a6`: the tests, and a seam `LoadRoom(game, s, bool mapIn)` so the frame's code runs without the 3D view.
- `77a720f9d`: the teardown finds `MapView.Instance` (public, private setter).
- `7e6c3cb22`: the fix: the lambdas' bodies are methods of two state objects (`PlaceNamesLoad`, `RoomLoad`), made only when a load starts.
- `19dbf330f`: `MapFogTests.FogOfWarSurvivesSaveAndLoad` (B371 follow-up c) and a README note.

**Failed first.** `MapViewLoadRoomTests`: 6 of 6 red before the fix. Every way (room ready, no room with a map ×2, load in flight ×2) read `Expected: 0 But was: 262144` over 4096 frames, 64 B a frame (`evidence/red.xml`). After: all 0 B (control: one planted object a frame reads above 0).

**Player bench.** `tools/xleft.sh run --exclusive --timeout 300 -- --devsave=7 --language=en --assume-focus --mute --map-bench=<json>` on x-left, 1861×1024 Vulkan: `map_bytes_per_frame` 64.0 → **0.0 in all 8 phases**. Before: B371's bench JSON; after: `evidence/bench7-after.json`: main-thread work 2.15-3.35 ms mean, render 1.16-1.22, GPU 2.79-3.62 (p95/p99 in the JSON). Frame time not compared.

**Checks**
- `tools/unity.sh test EditMode "Map|Minimap|Fog|Alloc"`: run 1: 346, 339 pass, 1 fail, 6 skipped (`AllocationsTests.LeastBytesIsNotMovedByAnotherThreadsAllocations`, 56224 B; B367's own helper test, load average 18). Run 2: 346, 340 pass, 0 fail, 6 skipped.
- `tools/unity.sh csproj` and `check`: exit 0 (`FFXU compile ok (dotnet: 15 projects, 35s)`).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Not run: native tests, sweep (no native change, none asked). Privacy clean each commit; x-left cleaned.

**Census** (a lambda capturing method-level state on a per-frame path)
- Fixed: `MapView.LoadRoom`, 2.
- Clean: `MapView.Awake` (captures `this`, once); `MapRenderer` (static sort, a callback per probe); `MapData.Parse` and `WalkGeometry.Build` (once a room, on the worker); `MapFog`, `MapCamera`, `MapMarkers`, `MapSettings`, `MapBackdrop`, `PauseInfoView` (no delegates); `HudAvoidance`, `ModWindows`, `ModRuntime` (statics only). The rest of the `Runtime` scan (85 hits, `census/frame-lambdas.tsv`): switch arms, local functions, self-test code, closures made only where a bake or save starts (`RoomColliders`, `SaveController`).
- Found, not fixed: `Saves/AutosaveKeeper.cs:103` `Task.Run(() => _library.CopyAutosaveOnce(classic))` captures a parameter, so `Tick` allocates every call while autosave copying is on (`Ui.cs:709`). Read in code, not measured; outside this brief.

**Pictures:** none; nothing visible changes. **Lua:** nothing to expose.

**Kept in `.scratch/`:** `evidence/` (red, green, green2 XML, bench JSON), logs and `census/`, for the reviewer.
