# B587 airship-game-menu-mouse: mouse hover/click on the airship's List/Input/Search choices, right click backs out

Owner reports, build 277 (`e9776b6c`), Remastered, Airship bridge (room 382 `hiku21`), the GAME's own airship screen
before our destination list (HELP "List: Select airship destination list.", the List / Input / Search buttons on the
left, compass, world map, Al Bhed text bar). Read only their text, screenshots, `map.png` and `snapshot.txt`; never
load or copy a report's saves.

1. `.scratch/owner-2026-12-21a/reports/2026-12-21_1338_hiku21/`: "the 3 options on the left side there: would be
   great if they reacted to mouse hover and click."
2. `.scratch/owner-2026-12-21a/reports/2026-12-21_1339_hiku21/`: "on the main airship screen (with list/input/search
   options), if we add mouse hover/click support to those 3 choices, let's make RMB cancel out of the menu, then in
   the bottom left there's a good spot for a msg where we can say like "Right Click: Back" type thing."

## What is known

- cursor-menus (305c2b6) and later lanes give many game menus mouse hover/click by reading the game's own cursor
  rows. This screen (the NavMap board's top menu) is not covered.
- The mouse back button already does Back on game menus (23e6776: "game menus tap X"). B572 made Back on our screen go
  through the game's own Cancel (`AirshipMapView.CancelRequested`, NavMapBoardFlow) and read keys from the shared
  bindings.
- Find how the other game menus get mouse support (search the cursor-menus code and `GameInput.cs`), and reuse that
  path for this board. Don't build a one-off hit test unless the shared path can't see this menu's rows.
- B476 menu-cursor-sound: the game plays its own cursor sound when its cursor moves; a hover that moves the game's
  cursor should get it for free. Check this.
- Key hint style: B403/B465 key icons (`KeyRunLabel`) and the hint rows on other screens.

## Do

1. Hover over List / Input / Search moves the game's own cursor to that choice (with its sound). Left click picks it,
   through the game's own Confirm, never by writing the menu state.
2. Right click backs out of this menu, the same as the game's Cancel (keyboard X / pad East / mouse back). Fix the
   class: if right click is not yet Back on the other game menus with mouse support, make it Back there too through
   the one shared input path, unless a menu already uses right click for something else (list any you skip and why).
3. A hint bottom left on this screen, "Right Click: Back" (with the key-icon style of our other hints, translated
   where our hints are), shown only while the mouse has been used, as Skip FMV does. It never covers the game's own
   text bar.
4. The Classic look gets the same mouse support; the hint matches the look.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<classes you touch>"` through `tools/check-test-filter.py`.
  Tests fail first: hover row → cursor index; right click → Cancel.
- Live: a short 60 fps clip of hover, click into List, right click back, both looks:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-game-menu-mouse`, x-left. Developer saves only (an airship devsave).
- Lane by Opus medium. B586 works in `Runtime/AirshipMap/Look/` at the same time; stay out of it, and merge `ffxu-dev`
  before ready.
