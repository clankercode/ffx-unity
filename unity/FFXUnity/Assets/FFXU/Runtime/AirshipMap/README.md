# Airship world map (B463)

The 3D overworld destination-selection screen that replaces the airship NavMap list (map 382).
Method and split of work: see the lane's METHOD.md / REPORT.md in the ticket log.

- `AirshipMapCore.cs` — pure mechanics (places, world heightfield, label state/fade/scale/overlap,
  directional picking) and the style seam (`AirshipMapLook`, `IAirshipMapTerrain/Pins/Routes`).
- `AirshipMapData.cs` — the game seam: places/names/mask at run time, Spira's shape sampled from the
  world-map meshes the game draws under map 382 (never stored), procedural fallback when the read fails.
- `AirshipMapScene.cs` — the greybox stage (own layer 29, own URP base camera) and greybox geometry.
- `AirshipMapView.cs` — the host view: screen-space labels, camera, pad/keys/mouse input.
- `AirshipMapSelfTest.cs` — `--selftest-airship-map` (stills in `--airship-map-shots=DIR`;
  `--airship-map-offline` opens the synthetic world; `--airship-map-preview` opens the view alone;
  `--airship-map-warp=MAP[,ENT]` jumps first, e.g. 382 so the live terrain read sees Spira;
  `--airship-map-probe` logs every stage part: readable, enabled, vertex count, world bounds).

Spira's terrain is read only while the shown room is the NavMap (382); anywhere else the procedural
fallback is used, so another room's meshes can never be taken for the world map.

The game's script keeps running underneath: the board view (step 3, `NavMapBoard`/lock-step) drives
the game's own list cursor with the same scan-code taps the list already takes, so the game always
gets the selection its own list would give.

Every visual choice beyond the greybox belongs to the design lane (`Runtime/AirshipMap/Look/`),
which supplies its own `AirshipMapLook` without touching the core files above.
