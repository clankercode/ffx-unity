land with follow-ups
reviewed head 2fdc27caf

Lane report 64ad503a8, merged with ffxu-dev at 6f0433b93; the review's fixes are on top.

# B418 pause-menu-polish: review

## Findings
1. **Quit to Start Screen was allowed under the game's own pause (fixed).**
   - Start sets `g_PauseOn` (0x01340828), stops the timers and sounds, and fades in over 16 updates.
   - The game's title jump (`AtelJumpGameOver`, 0x0086da10) clears none of that.
   - Native `eligibility()` returns 2 while paused, so `load_rule` gave 7 and the jump went ahead. The title would have come up still paused.
   - Fix: native `title_rule` refuses while `g_PauseOn != 0`. The Quit page greys the row with "Resume the game first" while the game is paused or the pause is still fading out.
2. **The speed blipped to ×1 on the sphere grid (fixed).**
   - The sphere grid opens and closes with 0x80002 (its board slot over the main menu's bit), so the held-menu rule saw Triangle and dropped Move & Sweep to ×1 for those frames. The speed came back 0.3 s later.
   - Fix: a slot that keeps the speed (results 0x20000, board 0x80000, blitzball 0x400000) now wins over the main menu's bit.
3. **The Esc Home row still read "Quit to desktop" (fixed).** It now reads "Quit…", because its page offers both choices.
4. **A repeat quit gave the wrong reason (fixed).**
   - `SaveController.Busy` counts a pending return to the title, so a second quit was greyed with "Not while a save or load is being written".
   - It now reads "Already going to the start screen", on both the row and the notice.
   - The save/load text is now "Not while a save or load is under way", because a waiting load is not being written.

## Checked, no change needed
- **The lead's ×1 scope:** Triangle, config (0x400), both shops (0x1000/0x2000), name entry (0x4000), save (0x8000) and load (0x10000) are all in `MenuMask`.
  - Every exit path gives the speed back. Close: after the 0.3 s release. Hand-off to another held menu: ×1 throughout, and the speed back once at the end. Into a battle: the reason is 0 in a battle, so the speed comes back.
  - Esc over a held menu: `TickMinigame` runs every frame under the Esc menu as well, so the hold and release still count.
  - Focus loss: the same tick runs.
  - The saved speed setting is never written from `game.Speed`, so a hold can never be saved as ×1.
  - New tests pin each menu bit on each path.
- **Greyed reasons:** "Already going to the start screen", then the save/load text, then "Already at the start screen", then "Resume the game first", then the game's load refusals. The game's refusals cover its save screen, name entry, blitzball, game over and booting.
  - Title 0x17 and the logo 0x15c are refused as "Already at the start screen".
  - 0x15d (LoopDemoMap) is also the New Game opening (znkd06), so it is correctly not refused.
- **The reset:** it uses the load route (battle left, movie skipped, menus closed, map change waited out) under LoadCover, then the game's own game-over jump to the title. That jump resets the music, sounds and filters. Autosave is off at the title. The FFXU room and battle views are rebuilt on the map change, as for any load.
- **Fades:** the card, dim and glass follow `ffxu_pause_fade` (depth 0..64). `Ui.Text` skips unchanged text, so there is no per-frame allocation. Both looks use the same MapBackdrop glass. The lane's ×1/×4 traces show the largest step is one game update (no flash).

## Fix commits
- `d32e3d357` Esc Home row reads "Quit…"
- `92228545a` no Quit to Start Screen under the game's pause (native + C#)
- `3033c9027` self-test the refusal under the game's pause
- `be17fd4ff` sphere grid hand-off keeps the player's speed (+ the held-menu exit-path tests)
- `2fdc27caf` a repeat quit says the first is on its way

## Tests
- **Before the fixes, the new tests fail:** `title_rule` had no pause input, so 7 under the pause passed. `MenuReasonOf(0x80002)` returned 11. HomeLabels ended in "Quit to desktop". A repeat quit gave TitleBusy.
- **Native:** `tools/native.sh clippy` clean. `test linux`: 883 passed, 0 failed, 4 ignored, including `title_jump_waits_for_the_games_own_pause_to_end`.
- **Unity:** `tools/unity.sh check` compile ok. EditMode `PauseView|MinigameSpeed|SavesMenu|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`: 113/113 passed, including the 5 new tests.
- **Live:** x-left headless run 20261216-024412, player synced from 2fdc27caf, `--selftest-pause-polish --devsave=7 --assume-focus --fps-cap=60`. PASS:
  - Triangle at ×3: ×3 before, ×1 while open, ×3 after closing.
  - Field ×1 fade in and out 0.500 s; field ×4 0.117 s (want 0.125); cutscene 0.504 / 0.485 s. The largest step is 0.063 at ×1 and 0.188 at ×4 (one game update).
  - **New:** under the game's own pause, the row is greyed with "Resume the game first", the cursor skips it and the map stays.
  - Title reached from the field in 1.2 s, from a battle in 9.2 s, from a cutscene in 1.0 s.
- **Stills viewed:**
  - quit-page-paused: the row is greyed, the note reads "Resume the game first", the cursor is on Keep playing.
  - quit-page-field: the row is enabled and selected.

## Follow-ups
- A Lua hook for the card titles and Quit rows (from the lane's report).
- The reset follows the game's own start-up route (title, logo, opening), as a game over does.
