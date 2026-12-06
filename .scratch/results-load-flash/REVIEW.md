review results-load-flash: land with follow-ups
ebd512e8

Review fixes sit on top of it: the branch head before this file is 0fb12327.

Reviewer: Opus (medium). Reviewed ebd512e8 (+ report 44d7510f), merged ffxu-dev 95a39a1f (B95 load-hold) and fixed.

## Merge with B95 load-hold (ea98711d)
`LoadingScreen.cs` conflicted in two places; both sides kept: B106's `Waiting`/`Alpha` and B95's `FullyShown`
properties, and the `_off` guard now exempts `--selftest-popin`, `--selftest-load-hold` and
`--selftest-results-load-flash`.

How the two holds work together: B95's `RoomLoadHold` pauses the game and its sound while FFXU's assets for the
incoming room load (it is driven from `StateView3D`, and lets go when the map shows or after 15 s). B106 only decides whether
`LoadingScreen` counts a wait. Neither one reads or releases the other: the results screen stays up as long as the
game's results menu is open (a B95 hold during the restore only keeps the game paused under it), and B106 never
touches `HoldPause`/`AudioPause`. What changes when they run together: a B95 hold can make the field restore
outlast the results screen. At ebd512e8 that uncovered tail was exempt for any length, so the player would see a
frozen battle frame with no loading screen. That is the fix below.

## Findings
1. **Fixed (important): the return to the pre-battle room was let off without a bound** (`LoadingModel.cs`
   `LoadingWaitRule.ShouldWait`). Any frame with arena shown → pre-battle field target returned false forever.
   A restore that runs past the results (×4 closes them early; a slow cold import; a B95 room-load hold; a save
   of the same room loaded from a battle) showed a frozen battle frame for as long as it took, with no loading
   screen. Now the let-off lasts `ReturnGrace` = 0.5 s of *uncovered* time (the timer restarts whenever the results,
   welcome or a movie covers it). After that it is a normal wait, so the screen comes up at ≥ 1.0 s uncovered (grace + `Delay`).
   The lane's measured restores (466-815 ms, mostly behind the results) stay under it.
   Commit 3501d849; test `ALongReturnToThePreBattleRoomStillShowsTheScreen`.
2. **Checked, no change: `Covering` cannot stick.** `GlassFade` is stepped in `Application.onBeforeRender`
   every frame toward `_fadeTarget`, which `Stop()` sets to 0 (0.2 s). Esc menu over it, Classic and
   `SuppressBackdrop` call `StopImmediate()` (fade cut to 0 that frame). `CausticGlass` unsupported zeroes it. `Ui`
   ticks the backdrop with `open=false` on no-game/startup frames. `_open` follows the game's `BattleEnd.Open` + mask on
   every decode. A fast ×4 skip or Esc closes through the same paths. While paused, unscaled time still moves the fade.
3. **Checked: Classic.** The loading screen is FFXU's own, so the rule applies in both looks. In Classic `_backdropOpen` stays false
   and `GlassFade` stays 0, so `Covering` = `_open`. That is consistent: the screen is held off only while the results are up, as in Remastered.
4. **Cost:** two bool reads and one string-prefix check per frame in `LateUpdate`; the prefix checks run only when
   shown ≠ target. No allocations.
5. **Tests are real:** `LoadingScreenTests` drive the real `LoadingWaitRule` through battle enter / results / flee /
   story-battle-to-other-room / game-over / setup / movie sequences. `ResultsBackdropTests` cover the backdrop.
   No tautologies. `Covering` itself is a one-line read and has no unit test (it needs a panel), so it is covered live.

## Paths traced (static, against B95)
- **Win, same room:** results cover the restore (`resultsCovering`); after they close, 0.5 s grace, then a normal
  wait. Before 1 s uncovered, no screen (the lane's 466-815 ms restores stay clean).
- **Story battle to another room:** held off only while the results cover it; once they close it is a normal wait
  (screen after `Delay`), as before the lane.
- **Game over:** target is the title/another room, so no exemption: normal wait once uncovered.
- **Flee (no results):** same-room return, so the 0.5 s grace applies, then a normal wait.
- **Long restore / B95 hold:** a hold keeps the game paused; it doesn't touch `BattleEnd.Open`, so it never takes
  the results down early, and B106 never releases B95's pause. Once uncovered, the grace runs out and the screen comes up
  (this was the bug fixed above). B95's 15 s cap releases on its own; `SetupFlow`/`MovieView` suppress both lanes alike.
- **Possible B95 interaction (follow-up, not B106's code):** if B95's `RoomLoadHold` engages during `TkBtlEnd`
  (the field's scene load done, FFXU's assets still coming, and the room counted as initialised), the game is paused
  under an open results screen, so confirm taps would do nothing until the assets are ready. Check it in the per-frame CSV
  (`hold-start` in the log during `results_open=1`).

## Follow-ups (lead)
- Story battle ending in a different room, and game over, were checked in EditMode only (same as the lane). No developer
  save reaches one quickly with `--battle`. Not run live.

## Checks
- `tools/unity.sh check` (on the merge ea98711d): `FFXU compile ok` (after a 240 s+ build-slot wait).
- `tools/unity.sh test EditMode "LoadingScreenTests|ResultsBackdropTests"` (with the fix): **57/57 passed**, 0 failed
  (lane: 56/56; +1 new test), 0.19 s.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Live on x-boss (hidden, player at 3501d849): `--devsave=7 --battle=3,0,0 --selftest-results-load-flash
  --rlf-battles=10 --rlf-speeds=1,4 --rlf-always1x=both`: **`ffx rlf: PASS (win: 10/10 battles,
  totalShownFrames=0, flashEvents=0, maxAlpha=0.000)`**, and every battle shows `waitF=0` (×1 battles 1-5, ×4 battles 6-10,
  Always 1× on and off alternating). The per-frame CSV (`review/after-review-win-10.csv`, 6100 rows) has waiting and shown
  frames only on the way *into* a battle (game in the arena, field still drawn: a real arena load, unchanged by
  the lane). There are none at a battle's end. B95's hold fired only on the arena entry (15 ms, 3234 ms cold, 6 ms, 6 ms), never during the
  restore behind the results, so the possible B95 follow-up above did not show here.
- Live flee on x-boss: `--rlf-mode=flee --rlf-battles=2 --rlf-speeds=1,4`: **`ffx rlf: PASS (flee: 2/2 battles,
  totalShownFrames=0, flashEvents=0, maxAlpha=0.000)`**, with the grace in place (a flee is the path it changes most).
- Not run: Classic live (the lane ran it, 4/4 battles, 0 shown; the rule does not branch on the look), and the
  cold room change (`--rlf-mode=room`). My change only adds a let-off on the arena→pre-battle-room return, so a
  door is untouched, as the EditMode test `RealRoomChangeSetupAndMovieGuardsStillHold` shows.
- Commits of this review: ea98711d (merge ffxu-dev, B95 conflict resolved), 3501d849 (fix), 0fb12327 (README).
- Run folders cleaned on x-boss and x-left (`clean --all`).

## Left in .scratch/results-load-flash/
The lane's evidence (see REPORT.md), `review/` (logs of this review's checks), and this file.
