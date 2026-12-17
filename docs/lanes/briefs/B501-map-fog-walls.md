# B501 map-fog-walls: the map's fog of war needs sides, so it hides what is behind it at an angle

Owner reports, build 219, Classic then Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`;
never load or copy a report's saves.

1. `.scratch/owner-2026-12-17b/reports/2026-12-17_0030_omeg00/` (Omega Ruins, omeg00): "Minimap fog of war isn't visible when i open the minimap. not
   sure if that's a me thing or if it was broken at some stage."
2. `.scratch/owner-2026-12-17b/reports/2026-12-17_0039_omeg00/` (same room, 9 min later): "ahh okay, the fog is there, it's just like directly over the
   top, whereas to view it properly from an angle we need it to go vertically down too. But yeah fog of war does seem
   to work."

## What is known

- Fog of war: lane B371 map-fog (e2e8ac811) and B397 fog-reveal (2239fdce0), both in build 219. `Runtime/Map/MapFog.cs`
  (64×64 native grid, Remastered 128×128 soft mask), drawn by `Map/MapRenderer.cs` (`FogPassActive`), state in
  `Map/MapView.cs`. Evidence: main tree `.scratch/landed/map-fog/`.
- The fog is a flat layer over the room's top. The room map is tilted (3D room map, R13/B137), so from an angle the
  unrevealed parts of a tall room (walls, lower floors, stairs) show beside or under the flat fog: in 0030 the owner
  thought the fog was missing.

## Do

1. Make unrevealed cells hide their whole column at every map angle and zoom the map allows: a fog volume (top plus
   vertical sides along each revealed/unrevealed edge, down to the room's lowest point), or masking the room geometry
   itself by cell in the map's shader (likely cheaper and exact). Pick one, give the reason in the REPORT.
2. Both looks (Classic crisp 64×64 edges, Remastered soft edges); the minimap and the full map; the reveal animation
   (B397) keeps working.
3. Fix the class: every room with fog, not only omeg00. A census over rooms that have fog: at the map's steepest tilt,
   share of unrevealed geometry pixels visible (should be 0).
4. Tests that fail first (EditMode): the per-cell mask/side builder (edges between revealed and unrevealed cells get
   sides, inside edges don't), the height range.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "MapFog|MapRenderer|MapView|MapSelfTest|Minimap|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ classes you add) and `python3 -I tools/check-test-filter.py` on it.
- Live pictures on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-walls`, developer saves only (a save in
  Omega Ruins if one exists, plus one multi-level room such as Luca or Bevelle): the map open at the default tilt and at
  the steepest, before and after, both looks. The lead looks at the pictures (you don't read images): list them in the
  REPORT with what each should show.
- Map open cost (main and GPU, mean/p95) before and after.

Runner: DeepSeek-Flash (trial); Opus-high review; the lead checks the pictures.
