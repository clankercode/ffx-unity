# B617 mp-marker-alignment: fix multiplayer marker alignment on minimap, room map, and world labels

Owner report, build 301 (`4e37fe0d`), Remastered. Read only its text, screenshots, `map.png` and `snapshot.txt`;
never load or copy a report's saves.

1. `.scratch/owner-2026-12-31a/reports/2026-12-31_1857_omeg00/` — `omeg00` (Omega Ruins, map 258, multiplayer Wander room
   with 2 players `XertroV` and `x2`):
   > "the position of the marker seems wrong, not quite aligned with where i am. this is with multiplayer."

## What is known
- Inspect `.scratch/owner-2026-12-31a/reports/2026-12-31_1857_omeg00/screenshot.png`, `map.png`, and `snapshot.txt`:
  - Local leader `c001` is at `(-59.36, -7.71, -918.84)` in field space (`omeg00`), facing `68.4°`.
  - In `screenshot.png`, the owner's waypoint (`◎ You`, placed via `;` at `me.x, me.y, me.z` in
    `mods/multiplayer/lib/marks.lua`) is visible both on the top-right minimap (orange waypoint circle slightly offset
    from the yellow player arrow) and as a 3D world label (`◎ You`) hovering over the character, while `x2`'s name label
    also hovers noticeably high above the remote figure.
  - In `map.png` (room map), the orange waypoint marker beside the yellow player arrow on the left is visibly offset
    from the player arrow center (and verify how `OtherPlayer` / `Waypoint` / `Ping` markers project in `MapMarkers.cs`,
    `MinimapView`, `RoomMapView`, and `ModWorldLabelsView.cs` vs `GameStateView.FieldPoint`).
- Relevant code:
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/marks.lua`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModHost.Api37.cs` & `ModHost.Api62.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModMapMarkers.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModWorldLabels.cs` & `ModWorldLabelsView.cs`
  - `unity/FFXUnity/Assets/FFXU/Runtime/Map/MapMarkers.cs` (and minimap / room-map marker rendering shaders/views)
  - `unity/FFXUnity/Assets/FFXU/Runtime/Field/RemoteFigureTag.cs` / `RemoteFigureLabel.cs`

## Do
- Reproduce and diagnose the exact alignment discrepancy between the leader's true position (`ffxu.state.leader` /
  `MapMarkers` player arrow) and multiplayer markers (`ffxu.map_markers` waypoint/ping/other-player icons on both
  minimap and room map, plus `ffxu.world.label` 3D screen projection and remote figure name-tag height).
- Check every coordinate conversion step:
  - Field space `(x, y, z)` (`y` down) vs Unity scene space (`GameStateView.FieldPoint` / Y-sign),
  - Icon anchor / pivot / offset in the minimap & room-map marker shader/layout (e.g., center vs corner pivot, quad
    offset, marker layer offset, `AHEAD` offset, or stale pose interpolation),
  - World-label Y anchor (`Field.y` feet vs lifted head offset, `Lift` in `ModWorldLabelRules`, viewport-to-panel scale
    at non-100% UI scale — note the report ran at **UI scale 85% / panel 0.68**, window `2629×1356`!).
- Fix the root cause(s) cleanly across all map markers and world labels (not just Omega Ruins or waypoints) and add
  regression EditMode tests (failing first) covering exact marker-to-leader alignment on minimap, room map, and world
  labels (including non-100% UI scales like 0.68!).

## Checks
- `tools/unity.sh check`
- `tools/unity.sh test EditMode "<MapMarkers / ModWorldLabels / ModMapMarkers / MultiplayerMarks test filter>"` (verify
  with `tools/check-test-filter.py`)
- Live screenshot verification on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mp-marker-alignment`, developer saves
  only) placing a waypoint at the leader's exact position and confirming pixel-accurate alignment on minimap, room map,
  and 3D world label at both 100% and 85% UI scale.
- `python3 -I tools/check-privacy.py`

## Not this lane
- Do not change the multiplayer wire protocol for `MapMark` (channel/encoding must stay compatible with desktop clients).
