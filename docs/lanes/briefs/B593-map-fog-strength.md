# B593 map-fog-strength: the room map's fog of war hides too little of the unexplored rooms

Owner report, build 281, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-22b/reports/2026-12-22_0249_omeg00/` (Omega Ruins `omeg00`, map 258, room map open):
   "the fog of war here may not be sufficient. kind of doesn't obscure much..." In the screenshot, the unexplored
   parts of the room read clearly as shapes: cliff edges, ledges, a round platform at the lower left and the outline
   of every unwalked corridor, all lit and nearly as legible as the explored path.

## What is known

- Build 281 already has B539 map-fog-angles (8350a02fb): unexplored geometry is drawn as untextured teal relief under
  a 34-unit ground mist (`Runtime/Map/MapFog.cs`: `MistHeight` 34, `MistDensity` .028, `MistFloor` .30; HLSL twins in
  `MapCommon.hlsl`). So the fog that leaves too much readable is B539's, not B501's box. Earlier fog lanes: B371
  map-fog, B397 fog-reveal, B501 map-fog-walls, B539 (see BACKLOG and owner checks 336, 357, 483 and 492).
- The relief keeps its lighting and silhouette, so the shape of every unexplored corridor stays readable from a
  top-down view. The mist is thin from above (its path is short when the sight line is steep) and has a floor of only
  .30.
- B539's census judges leaks, hidden share and shape kept. "Shape kept" is the property the owner finds too strong:
  the intent is fog that tells you something is there without giving away the layout.

## Do

1. Look at `omeg00` and two other rooms with large unexplored parts (e.g. `omeg01` and a Calm Lands or Gagazet room),
   top-down and at a low tilt, both looks, before any change.
2. Make unexplored ground obscure its layout at every angle: e.g. raise the least mist and its strength, flatten the
   relief's lighting, blur or quantise its height, or lower its contrast toward the fog colour. Pick the method, keep
   it one rule for every room and every angle, and keep explored ground, the mint frontier band and the markers'
   fog rules (chests hidden by fog) as they are. Classic keeps its crisp cells.
3. Add a census measure (and a test with a threshold) for how legible unexplored ground is (e.g. edge contrast or
   luminance variance inside the unexplored mask against the explored path) that fails on today's numbers.
4. If two strengths both look right, make it a setting (Interface › Minimap: fog strength) with the stronger one as
   the default. Decide yourself; write the choice and why in REPORT.md.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, then
  `tools/unity.sh test EditMode "<filter>"` (Map|MapFog|your new tests).
- Live: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-strength` on x-left, developer saves only, room map pictures
  before and after (top-down and low tilt, both looks, 3 rooms). GPU cost of the map before and after.

## Not this lane

- The minimap's markers and B539's census code, beyond the new legibility measure.

Runner: Opus high (pictures and a look judgement).
