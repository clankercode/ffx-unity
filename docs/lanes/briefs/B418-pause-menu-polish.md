# B418 pause-menu-polish: Triangle menu at ×1, Quit to Start Screen, pause screen Confirm + fades + title

Owner reports, builds 197-198, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never
load or copy a report's saves.

1. `.scratch/owner-2026-12-15f/reports/2026-12-15_2208_mtgz00/` (Gagazet - Mountain Gate, map 259 `mtgz00`, speed
   ×3): "when we open the triangle menu, we should run game speed at 1x (and restore it when the triangle menu
   closes)."
2. `.scratch/owner-2026-12-15f/reports/2026-12-15_2210_mtgz00/`: "In the quit to desktop menu, add a "Quit to Start
   Screen" that basically acts like a soft reset. It should go under keep playing and above quit to desktop"
3. `.scratch/owner-2026-12-15f/reports/2026-12-15_2211_mtgz00/`: "On the paused screen, which btw says "cutscene
   paused" even when there's no cutscene, it shows "Resume" like you could press 'C' (confirm) to confirm it and
   resume, but you need to press 'B' (start) instead. Clicking on it resumes like you'd expect. We should make
   confirm button resume as well."
4. `.scratch/owner-2026-12-15f/reports/2026-12-15_2212_mtgz00/`: "the game's pause (when start is pressed) takes a
   few moments (like idk 300ms or something) to transition in/out. in that time, we should fade in the glass bg
   (with subtle blur) + fade in the 'Cutscene Paused / Resume' window/dialog too. Simialrly, when we resume, we
   should fade those two out, also. We should match whatever timing the game uses."

## What is known

- `Runtime/UI/PauseView.cs`: `QuitRows = { "Keep playing", "Quit to desktop" }` (+ "Quick save and quit"); the
  pause card title is a fixed `"Cutscene paused"` (line ~236); `SpeedRows`; `MinigameSpeed` (B163) already holds
  the game at ×1 during timed mini-games and gives the player's speed back after: reuse that hold for the Triangle
  menu (one hold owner, so the two never fight).
- Soft reset: BACKLOG "Load a save from a cutscene (or anywhere)": the game's soft reset is `g_AtelResetRequest = 1`
  (found by B66 room-warp); `AtelJumpGameOver` is used by the saves self-test. The start screen is the game's title.
- The game's own pause: Start pauses with a short transition; the Esc/PC menu glass (B30 menu-blur) has a fade
  already. Earlier: B7 pc-menu, B111 pause-info, B356 esc-music, B42 resume-control.

## Do

1. **Triangle menu at ×1:** while the game's field menu (Triangle) is open, game speed is ×1; the player's speed comes
   back when it closes. Same for any other game menu where speed above ×1 does nothing useful (say which you chose).
   A small notice like the mini-game one is fine; no notice if it's noisy.
2. **Quit to Start Screen:** a row between "Keep playing" and "Quit to desktop" that soft-resets to the title (the
   game's own reset path), with the same confirm rules as Quit to desktop. Refused (greyed, with the reason) where a
   reset isn't safe (during a save/load write). Test that it reaches the title from field, battle and a cutscene.
3. **Pause card:** title says what is paused ("Paused", or "Cutscene paused" only during a cutscene/event, from the
   game's own mode); Confirm (C / pad South / Enter) on the highlighted Resume resumes, as clicking does.
4. **Fades:** measure the game's pause transition (frames from Start to fully paused, and back) and fade the glass
   (with its subtle blur) and the card in and out over the same time; no pop, no flash at ×2/×4.
5. Tests that fail first for each: speed hold set/restored, row order + refusal, title by mode, Confirm resumes,
   fade length = measured transition.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PauseView|PcMenu|MinigameSpeed|FieldMenu|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/pause-menu-polish`, developer saves only: Triangle at ×3 (speed
  readout before/during/after), Quit to Start Screen from field and battle, pause in the field and in a cutscene
  (titles), Confirm resumes, and a short 60 fps clip of the pause fade in and out. Pictures for the lead.
