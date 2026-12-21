ready 3ebb45a39

# B587 airship-game-menu-mouse: report

Lane branch `lane/airship-game-menu-mouse`, worktree `/data/projects/ffx-unity-wt/airship-game-menu-mouse`.
Code head 3ebb45a39 (merged with ffxu-dev at ba5f24fae, B586 included); this REPORT is the last commit.

## What it does

- **Hover.** On the game's own airship top menu (List / Input / Search; map 382, hiku21), hovering a row walks the
  game's cursor (the script's v7) to it with the game's own Up/Down taps, so the game plays its own cursor sound.
  Only the first step of a walk sounds (B476 rule).
- **Left click.** Picks the row through the game's Confirm (scan 0x1c). If the cursor is not on that row yet, the
  click waits up to 1.5 s for it to arrive, then confirms.
- **Right click and the mouse Back button.** Both are the game's Cancel (0x2d). On the top menu this closes it.
- **Sub-screens.** Under the top menu, the game's own sub-screens also take the mouse's Back as Cancel: its List,
  Input, Search and its yes/no ask. This was added after the first live run, where a right click on the game's list
  did nothing.
- **Shared right-click Back.** It is one rule, `PcMenuRouting.MouseBackPressed(mouse)`: the back button, or a right
  press when no screen has claimed the right button. Every mouse-driven FFXU menu now uses it, including the battle
  menus.
- **Hint.** A "Right Click: Back" hint sits bottom left in the key-icon style (HintLine badge). It shows only after
  the mouse is used, hides 2.5 s after the mouse goes idle (the IntroSkipHint pattern) and never covers the game's
  text windows (checked live). Classic gets the same hint in the Classic badge style.
- **Yielding to FFXU panels.** Over a panel sorted above the game (plugin windows, toasts, bug report, FPS HUD), the
  top-menu mouse yields. It uses B586's `AirshipUiScreen.PointerOverHigherPanel`, the one shared rule from the
  lead's PanelSortOrder note. The hint lives in Ui's document (`PanelSortOrder.GameUi`), uses `PickingMode.Ignore`
  and sets no sort order of its own.
- **The game never sees our clicks.** While the top menu is up, its left and right presses are withheld from the
  game (GameInput.BeforeMousePoll hook), so nothing reaches it twice.

## Commits

- c30e44686 native read `ffxu_completion_navmap_cursor` (cursor row, last row, active)
- df6ba3cd3 shared right-click Back (PcMenuRouting.MouseBackPressed), BeforeMousePoll multicast, [Left/Right Click]
  hint keys
- 732f264ea top-menu mouse (pure NavMapTopMenuMouse + host), hint, tests
- de4e4cbdf, 0259d0794 live check `--airship-top-mouse` (virtual mouse, 60 fps clip); 150 s to reach the menu
- 635bd4da1 red test, then 441223b0a: the game's sub-screens take the mouse's Back as Cancel
- 3ebb45a39 yield to panels above the game (B586's PointerOverHigherPanel), plus a test
- merges of ffxu-dev: 1ec6e9d11 (B586 airship-glass-mouse)

## Checks

- `tools/unity.sh check` on x-left: ok (after the last merge).
- EditMode, filter `NavMapTopMenuMouseTests|HintLineTests|PcMenuTests|AirshipMap|IntroSkipHintTests` (passes
  `tools/check-test-filter.py`): **210/210** on 3ebb45a39 (`.scratch/unity-EditMode.SAqjycxu.xml`).
  NavMapTopMenuMouseTests has 19 tests.
- Tests were written to fail first: 17/18 with the sub-screen test red before 441223b0a
  (`.scratch/unity-EditMode.v8VleuXU.xml`).
- The full suite was not run: the lead dropped it (x-left lock), so only touched classes were tested.
- Live on x-left, devsave 108, player built from 3ebb45a39, both looks **PASS**:
  - Remastered (run 20261221-170312-919387) and Classic (run 20261221-170341-932822) each did the same steps:
    - Hover walked the cursor to rows 2, 1 and 0. Each row was reached the same frame.
    - Hint at (14,868, 152x25) was clear of the game's HELP window w1 (225,91, 345x47).
    - A left click on List opened the list in 0.05 s.
    - A right click on the list went back to the top menu in 0.03 s (Remastered) and 0.02 s (Classic). The log
      shows "back on the game's sub-screen: tap=0x2d".
    - A right click on the top menu closed it through the game's Cancel in 0.05 s (Remastered) and 0.03 s
      (Classic).
  - Log scan: 0 exception/error lines.

## Pictures and clips (game frames: not in the repo)

The clips are 60 fps, frames stored rows-from-the-bottom, flipped when encoding (`frames.csv` "rows from the top:
False").

Shared copy: `/data/shared/ffxu-runs/airship-game-menu-mouse/evidence/`
- `top-mouse-remastered.mp4`: hover 2-1-0, click List, right click back, right click out. 437 frames, 60 fps.
- `top-mouse-classic.mp4`: the same in Classic. 438 frames, 60 fps.
- `top-mouse-hover-remastered.png`, `top-mouse-hover-classic.png`: the top menu with the hint bottom left.
- `frame200-remastered.png`, `frame200-classic.png`: the game's List opened by the click.

Lane copy: `.scratch/airship-game-menu-mouse/evidence/` (same files). The raw frames are in `.scratch/xleft/top-clip/`.

I looked at the pictures:
- Both looks show the game's top menu with the cursor on List.
- The hint is bottom left, below the compass, clear of the HELP bar and the map.
- The Classic badge uses the plain white-outline style.
- The List frames show the game's own destination list.

## Decisions (made without asking, per the owner's 2026-12-19 note)

1. **Rows use our own band hit test, not MenuList.** The top menu is drawn by the game's script as 2D layers
   (4/5/6) that FFXU's MenuList cannot see. The hit test uses x band −3.6..143.5 and y from 102.4 in 32.633 px rows,
   mapped through `MapLayers.UiOverlayViewX` and `NavMapTopMenuMouse.ViewY`. The docked ultrawide layout is tested.
2. **How "the top menu is the screen" is decided.** All of these must hold:
   - Layers 4/5/6 are shown.
   - None of these is shown: the list (10–12), Input (26), Search (27) or the ask (29).
   - The native cursor read is active with last row 2.
   Nothing writes the menu's state; we only send the game's own taps.
3. **Right-click Back lives in the shared `PcMenuRouting`.** One rule for every mouse menu, so new menus get it
   free.
4. **Menus skipped by the shared Back,** because they already use the right button:
   - SphereGridView has its own right-click back.
   - RoomGraphView uses right-drag to orbit.
   - MapView uses right/middle-drag to slide.
   - MapDev uses right click to cancel a drag.
   - Mod windows under the pointer.
   - AirshipUiScreen (B586's folder) already handles right/back itself, and B587 did not edit it.
   - IntroSkipHint: a right press counts as a non-skip press.
   - BackgroundPower and Ui.cs read the buttons only as "activity".
5. **No translation table for FFXU hints.** The "Right Click" badge comes from HintLine's per-device key names, and
   "Back" reuses the existing hint word.
6. **Hint timing** follows IntroSkipHint: show on mouse use, hide 2.5 s after the mouse goes idle, and stay hidden
   until the mouse moves again after leaving the menu.
7. **Only a change of hovered row starts a walk.** A resting pointer never pulls the cursor back from the keys.
   Walks take the short way round the wrapping list.
8. **When FFXU's board is up, Back is the board's.** With "Airship map: Glass/Minimal" (AirshipMapBoardHost active),
   the board owns the screen and its own Back handling. The host steps aside (its `Free()` check).

## Notes and follow-ups

- **Parallel runs stall the language check.** Running both looks at once on x-left stalled the language check's
  bridge walk on map 374 ("stalled for 5 s ... waiting for map=374"). Each look passed when run alone, so I ran them
  one after the other. This is load-related and not from this lane; follow-up: give
  `AirshipLanguageSelfTest`'s walk a longer stall window under load.
- **The self-test does not exercise the Glass/Minimal board.** In self-ending runs the board host installs only with
  `--airship-map-board` or `--airship-map=glass|minimal`, so the check used the game's own list. B586 owns that
  board's mouse.
- **`xleft.sh fetch` takes paths only.** It copies into `.scratch/xleft/<last path parts>`, so a second fetch of the
  same name overwrites the first. That was harmless here (per-look subfolders) but worth knowing.
