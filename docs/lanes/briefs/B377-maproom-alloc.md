# B377 maproom-alloc: MapView.LoadRoom allocates every frame

Follow-up (a) from the B371 map-fog review (BACKLOG, 107750700). The editor's allocation bench measures 64 B per
frame in every room, in every phase, and it predates B371 (base 093da8900 shows the same).

## What is known

- `Runtime/Map/MapView.cs` `LoadRoom(FfxGame game, Snapshot s)` runs every frame. It holds two lambdas,
  `FrameWorkers.Run(() => MapData.ParsePlaces(game.ClassicMapCatalogue(language)))` and
  `FrameWorkers.Run(() => { ... MapData.Parse(game.ClassicMapGameData(level), map) ... })`. They capture the
  parameter `game` and the locals `level`, `map`, `language`, which are declared at the top of the method, so the C#
  compiler allocates their closure object on method entry, on every call, even when neither load starts (the early
  returns).

## Do

1. A test that fails first: `LoadRoom`'s steady path (room ready, no load started) allocates 0 B, measured the way
   the zero-allocation tests do (`Allocations.LeastBytes`, see `AllocationWindowsRuleTests`). If `LoadRoom` can't be
   called from a test without the game, test the seam you make (for example, a static method that builds the work)
   and show by the allocation bench that the frame cost goes away.
2. Fix the class in this file: move each lambda body into its own method that takes its inputs as arguments (or a
   static lambda with explicit state), so the closure is made only when a load really starts. Check the rest of
   `MapView`, `MapFog` and the minimap/room-map/Esc-map views for the same pattern on per-frame paths, and fix those
   too. List what you checked.
3. Optional, small: a settings round-trip test that `Minimap.FogOfWar` survives save and load (B371 follow-up (c)).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Map|Minimap|Fog|Alloc"`.
- The allocation number before and after: the B371 review's finding 6 is in
  `/data/projects/ffx-unity/.scratch/landed/map-fog/REVIEW.md` (64 B/frame in every phase). Show the same
  measure going to 0 with your test, and with a player allocation bench if one fits (developer save 7).
- No player sweep needed unless you change behaviour; this is an allocation-only change.

## Not this lane

- Fog look, marker rules, anything outside the map views.
