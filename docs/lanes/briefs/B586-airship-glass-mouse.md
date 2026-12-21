# B586 airship-glass-mouse: wheel scrolls the destination list, hover highlights, cursor sound, more labels, HUD order, clearer marks, slower spin

Owner reports, build 277 (`e9776b6c`), Remastered, Airship bridge (room 382 `hiku21`), destination screen with the
Glass look. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-21a/reports/2026-12-21_1333_hiku21/`: "on our new destination / menu for the airship, we
   should scroll with the mouse wheel like a normal scrollable thing. moving the mouse over the list, or scrolling
   while mouse is hovered over destination list should update to highlight whatever the mouse is focused on."
2. `.scratch/owner-2026-12-21a/reports/2026-12-21_1334_hiku21/`: "It would be cool if we had more place labels showing
   on this map. maybe a rotation of them, and or selectively showing when not covered by something. also the airship
   list UI appears drawn over other UI elements but it should be under the other HUD parts like plugin windows, bug
   report etc."
3. `.scratch/owner-2026-12-21a/reports/2026-12-21_1336_hiku21/`: "one reason we want to scroll the list and not the
   selection (in the destiunation list) is that when we scroll the selection a small mouse movement resets to what is
   under the cursor. Also, plyaing a short sound from the game when moving would be nice and players will expect that.
   ideally the same one as when navigating normally."
4. `.scratch/owner-2026-12-21a/reports/2026-12-21_1340_hiku21/`: "the points on the world map you can travel too should
   be more obvious when not selected, and hovering them should bring up their place name so it's easier to see what
   they are. Also let's slow the rotation of the world map to like 50% of what it is currently." The screenshot shows
   small white diamonds for unselected places, four name tags (Besaid Falls, Mi'ihen Ruins, Omega Ruins, Sanubia
   Sands) and the Moonflow row selected.

## What is known

- B463b (deae214b7) and B572 (0c0f101f0) built and fixed this screen. The code is in `Runtime/AirshipMap/Look/`:
  - `AirshipUiScreen.cs`. `Wheel(int notches)` at ~line 297 calls `Cursor.Wheel`, and lines ~442-443 turn the scroll
    into `Wheel(±1)`, so today the wheel moves the SELECTION, not the list. `_settings.sortingOrder = PanelOrder` (12)
    at ~line 214.
  - `AirshipUiCursor.cs`: `Wheel`, `Hover(row)` (moves the cursor without scrolling), `Place`, `Top`/`Visible`.
  - `AirshipUiExtras.cs`, `AirshipUiTakes.cs`, `AirshipUiSelfTest.cs` (wheel clip test at steps ~276/288/300).
  - `AirshipUiCameraHop.cs`: `TravelOmega 6.5, CloseOmega 5.5, SpinOmega 4.5, LiftOmega 7`. Find which motion the owner
    calls "rotation" (the idle turn of the globe, or the hop's spin) before you change a number. Slow that motion to
    50%, and keep the others unless they read as the same motion.
- Sort orders today:
  - `ModPanels` (plugin windows) is 5. Its comment says "over the world, under FFXU's game UI and menus (10)".
  - `Ui` (bug report, Esc menu, toasts) is 10; FPS HUD 40-42.
  - The airship panel (12) sits above all of them.
  - The owner wants it under plugin windows and the bug report. Put it under the mod panels, and check the
    Completionist card (B572 item) still reads.
- Menu cursor sound: B476 menu-cursor-sound (c94bb6fc7). The helpers are in `Runtime/GameInput.cs` (`CursorSoundQuiet`
  ~line 1163) and `FfxGame.CursorSoundStats`. Use the same sound the game's own destination list plays, and keep it
  quiet on held repeat as B476 does.

## Do

1. Wheel over the list scrolls the LIST (the view's `Top`), the way any scroll list does. The selection follows the
   mouse: after a scroll, the row now under the pointer is highlighted. Pad/keys keep moving the selection. The wheel
   over the map does whatever it does today, unless it fights this.
2. Hover: moving the mouse over a list row highlights it (already `Hover`; check it still holds after a wheel scroll
   and a small mouse move). Hovering a place mark on the map shows its name tag and highlights its row.
3. Sound: each selection move (keys, pad, hover change, wheel scroll that changes the highlighted row) plays the
   game's cursor sound, the same one its destination list uses. No sound burst on a fast wheel spin: at most one a
   frame, and none for a row that didn't change.
4. Labels:
   - Show more place name tags.
   - Every place whose tag would not overlap another tag, a panel, or the selected place's card gets its tag.
   - The rest take turns (a slow rotation, a few seconds each, a soft fade).
   - Never over the list, the Destination card, plugin windows or the bug report.
   - Pick the rule and say why in REPORT.md.
5. Marks: unselected places read clearly at a glance. Make the mark bigger, give it a contrasting ring, and keep it
   consistent with the Glass style. Minimal gets the same rule in its own style.
6. HUD order: the airship UI draws under plugin windows (mod panels), the bug report, toasts and the FPS HUD. Fix it
   by one shared order list, not by one more magic number. Clicks pass the same way: a plugin window over the list
   takes the click.
7. Rotation 50% (see What is known).
8. Glass and Minimal both; "The game's" choice is unchanged.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AirshipUi|AirshipMap"` (plus any class you add, through
  `tools/check-test-filter.py`). Tests fail first:
  - the wheel changes `Top` and not `Index` except through the row under the pointer;
  - one sound per row change;
  - label placement never overlaps.
- The airship self-test (`AirshipUiSelfTest`) extended for wheel scroll and hover-name. Live pictures and a short
  60 fps clip of wheel + hover, Glass and Minimal: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-glass-mouse`,
  x-left. Developer saves only (an airship devsave). Sweep `7 15 27`.
- Lane by agy Gemini 4 Neon (pictures). B587 touches the game's own airship screen at the same time. Keep to
  `Runtime/AirshipMap/Look/` and the shared sort-order list, and merge `ffxu-dev` before ready.
