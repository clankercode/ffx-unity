# B572 airship-map-fixes: the game's old route marks under our map, keys leaking from the bug report, off-screen routes

Owner reports, build 270, Remastered, Airship bridge (room 382 `hiku21`), destination screen with the Glass look.
Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20z/reports/2026-12-20_1631_hiku21/`: "the old base game destination arrow shows up
   still (yellow balls and big red arrow pointing down). They should only show up when this new world map menu is
   disabled in settings. also, pressing space or various keys (ie typing here) will move things around or do
   things."
2. `.scratch/owner-2026-12-20z/reports/2026-12-20_1634_hiku21/`: "if the destination or origin of the arrow
   indicating travel is off the screen, the arrow and path isn't drawn, but should be."
3. `.scratch/owner-2026-12-20z/reports/2026-12-20_1635_hiku21/`: "pressing 'up' when at top of list of airship
   destinations should go to bottom of list (so the list loops around in both directions)"

Both screenshots show the game's yellow ball trail and red cone (`f176`, see `AirshipMapArrowProbe`) beside our
Glass overlay's dotted route and Fahrenheit tag.

## What is known

- B463b (landed deae214b7) put FFXU's own overlay (Glass/Minimal) over the game's 3D world map; Settings › Interface
  › "Airship map" picks The game's, Glass or Minimal (`AirshipMapChoice`). Code `Runtime/AirshipMap/` and
  `Runtime/AirshipMap/Look/`; README there. B459 (ba6d6abde) fixed the red arrow's draw order under the sea.
- Its review follow-up (1) is report 2: the hop can turn far places or the ship off screen
  (`.scratch/landed/airship-map-design/REVIEW.md`).
- Keys: `AirshipUiScreen.ReadInput` reads `Keyboard.current` directly (Space/C/Enter confirm, W/S/arrows step,
  Backspace back) with no check of `FfxuKeys.TextFieldFocused()`; the bug report box (UI Toolkit, registered with
  `FfxuKeys`) is open over it. About 42 runtime files read `Keyboard.current` directly.

## Do

1. Our look on (Glass or Minimal): hide the game's route marks (yellow ball trail and red arrow, and any other
   route/selection marks the game draws for its own list) without touching the game's state; "The game's" keeps
   them. Find them by model/worker, not by screen position; Classic and Remastered both.
2. Keys while a text field has focus: fix the class. Any FFXU screen that reads the keyboard directly takes no
   key while `FfxuKeys.TextFieldFocused()` is true (one shared gate, e.g. an `FfxuKeys` reader the screens call,
   not a copy per screen). Census the direct `Keyboard.current` readers and move the screen-local ones onto it;
   list any you leave and why. The game's own input is already blocked while the bug report is open; check that
   holds here in a cutscene/event too.
3. Off-screen route: when the origin, the destination or both are off screen, still draw the route clipped at the
   screen edge, with an edge arrow (and the place's name) pointing to the off-screen end; or keep both in view if
   the hop allows. Pick one, say why in the report.
4. The destination list wraps both ways (up at the top goes to the bottom, down at the bottom to the top), with
   held-key repeat stopping at the wrap for one beat so a held key doesn't spin past it.
5. Tests that fail first: the list wraps both ways; the game marks hidden for Glass/Minimal and kept for The game's; a key read refused while
   a text field is focused (the shared gate, plus the airship screen); the route drawn with one/both ends off
   screen.

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"` then `tools/unity.sh test EditMode
"AirshipMap|AirshipUi|FfxuKeys|BugReport|Hotkey"` (adjust to what you touch); `--selftest-airship-ui` and
`--selftest-airship-ui-board` live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-map-fixes`, developer saves
only: pictures before/after with Glass, Minimal and The game's, a far destination (Besaid Falls, Baaj) with each end
off screen.

## Not this lane

The look of the map itself, the place list, recents.
