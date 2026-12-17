# B535 capture-region-rooms: the "Captures here" window shows in every room with arena fiends (URGENT)

Owner report, build 236, Remastered, ×2. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-18c/reports/2026-12-18_0156_mcfr04/` (Macalania Woods - Lake Road, `mcfr04`): "Captures
   here only shows up in this room for macalania (even though i'm not sure there are any encounters here). Anyway the
   captures here thing needs fixing ASAP cause it's really annoying not having it." The shot shows the window in
   mcfr04 with seven fiends (Gandarewa, Thunder Flan, Raptor, Garuda, Lamashtu, Red Element, Funguar), so the window
   works there and is missing in the other Macalania Woods rooms (e.g. mcfr02 at 01:55, same session, no window).

## What is known

- The window is the Capture helper mod's region window (`StreamingAssets/mods/capture-helper/region.lua`, B473
  mods-requests-2, API 41). It hides when `ffxu.state.arena_region` is unknown or lists no fiends.
- The region comes from `Runtime/Modding/ArenaRegion.cs`: `ArenaRegionReader.Read(map, ...)` reads the room's random
  encounters through the enemy editor (`FfxGame.EditorFieldsList(..., map)` → `ArenaRegion.CurrentFields` →
  `EditorFieldGet` → `FieldMonsters`), then `ResolveInto` picks the Area Conquest area of the lowest arena row among
  the room's monsters. A room whose encounter read finds no arena fiend gets area 0 and the window hides.
- So in Macalania only one room resolves. Likely causes to check, not assume: the map number used to look up the
  room's fields differs from the encounter list's key (the game keys encounters per map/entrance or by another id);
  `current_fields` is empty in rooms whose encounters come from another list; or an exception (caught, `Ok = false`)
  in other rooms. mcfr04's own encounters are in doubt (the owner thinks it has none), which points at a lookup by
  the wrong key rather than a missing region.

## Do

1. Find the cause with numbers: for every room in the game with random encounters (the game's encounter tables, or
   ffx-rust's), list what `Read` returns today (Ok, field ids, monsters, area) next to what the game rolls there.
   Write the census as a table into REPORT.md (room id, name, expected area, got area). This is the class: every
   region, not only Macalania.
2. Fix the lookup so every room with random encounters resolves to its region, and rooms without encounters (towns,
   boss rooms) stay hidden. If a room has no encounters but sits inside an area (a save sphere room between two
   encounter rooms), keep the window hidden: the owner's wish is "captures here" where captures can happen.
3. Tests that fail first: the resolve from real-shaped field lists for a few rooms (Macalania Woods rooms incl.
   mcfr02 and mcfr04, Mi'ihen, Thunder Plains) with fixtures that hold no game text or bytes (numbers only), and the
   census as a test over all rooms when the game folder is present (skipped without it).
4. Keep it cheap: one read per room on the worker thread, as now; no per-update work.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py`, then `tools/unity.sh test EditMode` with the
  filter it accepts (ArenaRegion|ModdingApi41|CaptureHelper plus `AllocationWindowsRuleTests|UiOrderTests`).
- Live on x-boss hidden with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-region-rooms`, developer saves only,
  with the region window turned on: mcfr02 and mcfr04 (or the nearest developer saves in Macalania Woods), one Mi'ihen
  room and one town. Save stills of the window (or its absence) and list them in REPORT.md for the lead.

## Not this lane

- The window's look and layout (it is fine in the shot).
