# Lane B111 `pause-info`: the pause menu's left panel shows the map and where you are, and an in-game bug report

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the pause (Esc) menu: `Runtime/UI/PauseView.cs` (the left rail with the "FFX Unity" wordmark, the Home rows),
  `PcMenuCore.cs`, `PcMenuBackdrop.cs`, `ffxu-pc-menu.uss` (lane B7, B30);
- the room map and minimap: lane B12 `map` and lane B96 `minimap-kilika` (`.scratch/landed/map/`,
  `.scratch/landed/minimap-kilika/`), the map view and how it draws the room, the leader and the exits;
- saving: the save-anywhere and quick saves (lane B14, B103: `Q-N` names), the F12 dev panel's "Save now" and
  Snapshot (`Runtime/Debug/StateOverlay.cs`), and what a save's `.json` side file holds (map, place, position, party);
- screenshots: how the self-tests and `--shot` take a picture of the game.

Write in English. One commit per step (or more).

## The requests (owner, 2026-12-06)

> "pause menu should show the minimap on the big empty area on the left + info about location, etc. This will make
> it easier to report bugs."

The owner's sketch: `/data/projects/ffx-unity/.scratch/owner-2026-12-06/pause-map-sketch.png` (the Esc menu, its left
panel under "FFX Unity" with a box marked MAP and two lines of text under it).

> "Maybe we can add an in-game dev feature actually. Hotkey -> describe bug -> ctrl+enter (submit). It can attach
> details about most recent save (and make a quicksave if possible), player position, camera, a screenshot, current
> game state, etc. It can save them under a subfolder somewhere with a directory for each new issue (and then group
> files in there)."

## What to do

1. **Pause menu, left panel.** Under the wordmark, the room's map (the same drawing as the room map, the leader and
   facing marked, exits), and under it the place: the area and room names as the game shows them, map number and
   room code (e.g. "Kilika · Pilgrimage Road · map 65 `klyt01`"), play time and the last save (name, how long ago).
   Rooms without a map: the text only. Fits at 16:9, 21:9, 4:3 and every UI scale; both looks. Cheap: drawn once
   when the menu opens, nothing per frame while it is shut.
2. **Bug report** (dev builds, and in release builds if cheap and harmless: say which you chose). A hotkey (pick
   a free one and check the key map; it must work from the field, a battle, a menu and a cutscene) opens a small
   box: type what is wrong, Ctrl+Enter files it, Esc cancels. Filing writes one folder per report under the game's
   data folder (e.g. `reports/2026-12-06_1912_klyt01/`) with:
   - `report.md`: the text, the time, the build (number, commit), the look, settings that matter, the place (as in
     step 1), the leader's position and facing, the camera (mode, position, angles), the battle (formation, turn)
     if one is up, the game speed;
   - a screenshot taken before the box opened (the box not in it), plus the room map picture;
   - a quick save made then if the game allows one there (say where it can't), and a copy of the last save;
   - the last part of the player log;
   - the game-state snapshot the dev panel's Snapshot writes.
   Then a toast "Report saved: <folder>". Never blocks or stutters the game for long (measure it); nothing leaves
   the machine.
3. **The lead's side** (write it in the report; the lead adds it to the tools): how the lead finds new reports
   (the folder path in the owner's data folder), and a short `tools/` script that lists new reports and prints each
   one's `report.md` header, so the lead can group them into lanes.

## Saves

Developer saves only (devsave 7 field and battles, a cutscene save, a 2D room). No owner save is needed.

## Checks

- EditMode tests: the place text for a 3D room, a 2D room and a battle; the report folder's name and contents (a
  fake game state); the hotkey doesn't clash with any binding.
- Live on x-left, both looks: pictures of the pause menu at 16:9, 21:9 and 4:3 in three rooms; one report filed from
  the field, one from a battle and one from a menu, with their folders listed.
- Cost: the pause menu's first frame and per-frame while open; filing a report (main-thread work, the longest frame).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`.

## When done

Write `.scratch/pause-info/REPORT.md` in the worktree, first line `ready <sha>`: what was built, the pictures, an
example report folder, the cost, the EditMode totals, and the lead's script. Commit it with `git add -f` as the last
commit, and stop. A review follows (RULES).
