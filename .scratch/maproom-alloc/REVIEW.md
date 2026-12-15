land with follow-ups
reviewed head 247aede0a

# B377 maproom-alloc: review (glm54, medium)

Implementer ready a0d4ca75f. `ffxu-dev` was 10 commits ahead (B372 mirrored-models; no map file among them, though it
does touch `StateView3D.cs`, whose `Instance` and `MapLevel` this lane reads, and neither changed), so it was merged
first: 247aede0a, no conflicts. Reviewed `git diff ffxu-dev...HEAD`: `Runtime/Map/MapView.cs`, `Map/README.md`,
`MapFogTests.cs` and the new `MapViewLoadRoomTests.cs`. Nothing needed fixing, so there are no fix commits.

## Findings

1. **Behaviour unchanged on every way the frame takes.** The old and the new `LoadRoom` were compared statement by
   statement. No map for this level (the 3D view absent, its `MapLevel` different, or a level outside `/map/`): the
   old room is forgotten only when the level or the map number differs, as before. A new room: `Forget()`, then the
   new `_level` and `_map`, as before. A language change still reloads the place names when
   `language != _placesLanguage && _loadingPlaces == null`. A room that is ready returns; a load in flight returns;
   an answer for the room before is still dropped by `_loadingLevel`/`_loadingMap` and asked for again. `PlaceNamesLoad`
   and `RoomLoad` do what the two lambdas did, on the same frame workers with the same inputs, and a fault is still
   caught by `FrameWorkerPool` and reported when the load completes. The only new statement is the re-read in finding 2.
2. **The early return after a load cannot run from the frame, and is harmless if it did.** The private
   `LoadRoom(game, s)` read `StateView3D.Instance` into `mapIn` a few statements earlier on the same thread, and nothing
   in between waits, pumps or calls into the 3D view. So `if (StateView3D.Instance is not { } world) return;` is
   reachable only through the `internal` overload, and the tests do not reach it either (their loads never complete).
   If it ran it would leave `_loading` null, `_data`/`_walk` set and `_roomReady` false. Nothing is drawn or handed out
   in that state (`Showing`, `ClickToMoveController` and the map self-checks all gate on `RoomReady`), a room change
   forgets it, and the next frame with `mapIn` true starts a fresh load, so the room still builds. No fix needed.
3. **The allocation claim holds.** With `MapView.cs` from 5ec4446a6 (the seam commit: ffxu-dev's two lambdas plus the
   overload the tests call; ffxu-dev's own file has no 3-argument `LoadRoom`, so the tests cannot compile against it)
   `MapViewLoadRoomTests` ran 6 tests: 1 passed (the control) and 5 failed, each `Expected: 0 But was: 262144` over
   4096 frames, which is 64 B a frame on all five ways. At the head all 6 pass. They measure with
   `Allocations.LeastBytes`, the helper the zero-allocation tests use, and the control test shows that the window sees
   a small object a frame. The implementer's player bench (`evidence/bench7-after.json`, read here, not re-run) has
   `map_bytes_per_frame` 0.0 in all 8 phases.
4. **Class check: the other map files are clean.** No file under `Runtime/Map` imports `System.Linq` or calls a LINQ
   method. Real lambdas outside the two fixed ones: `MapView.Awake` passes two to `DebugTools.LauncherEntries.Add`
   (they capture `this` only, so no closure object, and `Add` replaces by id). `MapRenderer.TickFilmProbes` runs every
   frame and holds the `AsyncGPUReadback` callback (line 551): it captures only variables declared inside the loop
   body, so the closure is made once per probe submitted, not on entry, and a frame with no strip makes nothing.
   `MapRenderer` sorts with a `static` lambda (line 379). `MapData.Parse` (line 146) and `WalkGeometry.Outline` (line
   188, no captures) run once a room. `MapFog`, `MapCamera`, `MapMarkers`, `MapSettings` and `MapBackdrop` hold no
   delegates at all: only expression-bodied members and switch arms. The minimap, the room map and the Esc still are
   all `MapView.Tick`; there are no separate minimap or Esc-map files. `MapSelfTest.cs` is self-check code. The
   report's census holds.
5. **The fog-of-war round trip is real.** `MapFogTests.FogOfWarSurvivesSaveAndLoad` calls `UserSettings.Save(dir)` and
   `UserSettings.Load(dir)` on a fresh temp folder: no file gives the default (on), `{"Master":0.8}` (a file from
   before the setting) gives on, and after saving off a load reads off, then on again. `Load` reads `settings.json`
   from that folder every time (only the static `Current` is cached) and `MapSettings.FogOfWar` is a public field of a
   `[Serializable]` class, so the test would fail if the setting stopped being written. The folder is deleted in
   `finally`. It passed in both green runs.
6. **The README note is right.** The first version of `MapView.cs` (a9165d957) already had the two capturing lambdas
   (`Task.Run` then), so "from the first version on" is accurate.

## Fixes

None.

## Checks

- `git merge ffxu-dev --no-edit`: 247aede0a, no conflicts.
- Red, in a scratch commit (9ae993a8d, `MapView.cs` from 5ec4446a6): `tools/unity.sh test EditMode
  "MapViewLoadRoomTests"`: exit 8, 6 tests, 1 passed, 5 failed, 0 skipped. The head was then restored with
  `git reset --hard 247aede0a` (tree clean; the scratch commit is not on the branch).
- `tools/unity.sh test EditMode "Map|Minimap|Fog|Alloc"` at 247aede0a, run 1: 347 tests, 340 passed, 1 failed, 6
  skipped, exit 8. The failure was `EffectAllocTests.FrameDecodeDoesNotAllocateWireIndicesOrFlagsForBattleDraw`
  (384 B), an effects test that the `Alloc` filter brings in; this lane changes no effect code.
- The same command, run 2, same head, nothing changed: 347 tests, 341 passed, 0 failed, 6 skipped, exit 0. The six
  skipped are the same in both runs and in the implementer's: three `LookTests` blur tests, two
  `ModelDetailCensusTests` and one `RigMapTests`. The load average was 10 to 13 during the runs.
- `tools/unity.sh check` at 247aede0a: `FFXU compile ok`, exit 0 (through the editor: the generated projects were
  stale after the merge).
- `python3 -I tools/check-privacy.py` after `git add -f` of this file: clean.
- Not run: native tests (no native change) and any player run (no behaviour change; no picture can differ).

## Follow-ups

1. `Saves/AutosaveKeeper.cs` line 103: `Task.Run(() => _library.CopyAutosaveOnce(classic))` in `Tick` captures the
   parameter `classic`, so every call makes a closure before its early returns, and `Ui.cs` line 709 calls `Tick` every
   frame while `_autosaves.Wants`. Same class as this lane, outside its brief. Read in code by the implementer and by
   this review; not measured.
2. `EffectAllocTests.FrameDecodeDoesNotAllocateWireIndicesOrFlagsForBattleDraw` failed once in two runs at the same
   head (384 B) and passed in the rerun. Its owner could measure it through `Allocations.LeastBytes`, as the map tests
   do. Not this lane's file.
3. Optional tidy, from finding 2: give the `internal` overload the 3D view itself instead of a `bool`, and the
   re-read and its early return go away. Not needed for correctness.

Kept in `.scratch/maproom-alloc/review/`: `red.xml`, `green.xml`, `green2.xml` (the three EditMode result files), `red.log`, the
verdict lines of the three logs, `run1.sh` and `run2.sh` with their `.status` files. The implementer's `evidence/`,
`census/` and logs are untouched.
