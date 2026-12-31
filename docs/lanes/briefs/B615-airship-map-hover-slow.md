# B615 airship-map-hover-slow: smoothly slow Airship Destination globe spin while mousing over locations

Owner report, build 301 (`4e37fe0d`), Remastered (2× speed). Read only its text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-31a/reports/2026-12-31_1457_hiku21/` — `hiku21` (Airship · Bridge, map 382, Glass/Minimal
   Airship Destination map):
   > "it's hard to select a location with the mouse when the map is spinning. we need a smooth ergonomic way to make it
   > easier. like when mousing over locations the map slows rotation greatly and holds it at that angular speed for a
   > while before returning to default after like 10s or something. idk you can come up with something better if you
   > like."

## What is known
- Lane B586 already added continuous globe orbit speed scaling in
  `unity/FFXUnity/Assets/FFXU/Runtime/AirshipMap/Look/AirshipUiCameraHop.cs` (`speedScale`, default `0.5f` = 50% of the
  game's continuous world-map orbit around the vertical axis via accumulated counter-rotation
  `-(1 - speedScale) * deltaYaw`).
- Mouse hover/click on the Glass/Minimal Airship Destination screen lives in
  `unity/FFXUnity/Assets/FFXU/Runtime/AirshipMap/Look/AirshipUiScreen.cs`, `AirshipUiBoardScreen.cs`, and
  `AirshipUiLabelPlanner.cs` (also check `AirshipMapScene.cs` if the board stage orbits independently).
- Screenshot confirms the Glass/Minimal Destination screen with 16+ pinned destination pills drifting across the spinning
  3D globe while the player tries to aim the cursor at a pill or pin.

## Do
- Add an ergonomic hover/pointer-driven orbit-slowing controller on the Airship Destination map (reusing B586's rigid
  vertical-axis counter-rotation so height, radius, pitch, and projection stay exact):
  - When the mouse hovers a destination pin/label (or actively aims/moves over the map area, not the side list),
    smoothly ease the effective angular speed down to near-zero (e.g. `0.05`–`0.10` of default, or a clean near-stop
    that never feels frozen/broken) without any jerk or snap.
  - Hold the slowed angular speed while hovering a location and for a generous grace window after leaving/stopping
    pointer movement (e.g. ~8–10 s, reset on any hover or map pointer activity) so the player can move between nearby
    pins without the globe lurching away.
  - After the hold expires (or when navigating solely by keyboard/pad without mouse activity over the map), smoothly
    ease angular speed back up to the normal Glass/Minimal idle speed (`0.5` of the game's orbit), preserving current
    phase/angle with zero snap-back.
  - Keep camera cuts (`>= 30°`) and cursor-hop glides (`AirshipUiCameraHop`) working cleanly alongside the variable
    orbit speed; ensure zero per-frame managed allocations.
- Write unit tests (failing first) covering: hover deceleration easing, hold timer persistence & reset, smooth ramp-up
  after hold expiry, zero phase jump/snap-back on speed transitions, keyboard-only path unchanged, and camera-cut
  handling.

## Checks
- `tools/unity.sh check`
- `tools/unity.sh test EditMode "<AirshipUi / AirshipMap test filter>"` (verify with `tools/check-test-filter.py`)
- Live check on `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-map-hover-slow`, developer saves only) verifying
  hover-slow behavior and clean visuals on the Airship Destination screen.
- `python3 -I tools/check-privacy.py`

## Not this lane
- Do not change the game's own native Airship menu cursor or `ffxu.game_menu` (API 67).
- Do not alter the Glass/Minimal label layout or panel visual design beyond the orbit-speed ergonomics.
