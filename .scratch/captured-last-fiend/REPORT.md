ready d6fe0dfe5

B478 captured-last-fiend. Commits: 7134155a8 tooling, c59607db8 tests (red), 66051f84b fix, 022204e01 capture-helper 1.3.0, d6fe0dfe5 docs.

**Cause**, logged before the fix (developer save 7, ×4, `.scratch/xleft/20261216-233719-3972774.log:2895`): `ffx words: ... x4.00 battle=0 ev=BattleEnd | did: cleared 1 live word(s)`, "the battle ended 1.477 s after the last death; last word 'CAPTURED 2/10' live to age 1.47 s". The battle's flag going down cleared the view's words. Two more by code reading: a capture reaching the mod with `battle_end` was never worded (`float_word` refused, the mod cleared first); kept places were forgotten at the flag drop, on wall time.

**Fix**: a live word outlives its battle, drawn to the end of its time with the mod HUD layer just over the results' backdrop (`UiOrder.PlaceOverResults`); `float_word` is taken for 2.5 s after `battle_end`; kept places survive the battle on a hitch-free clock (a frame is 0.25 s at most); the mod words every tracked fiend still owing one in `battle_end`. Mid-battle captures are unchanged.

**Tests that failed first** (at c59607db8, `logs/red-b2.out`: 364 run, 8 failed): `TheLastCaptureOfABattleIsWordedWhenTheBattleEndsInTheSameUpdate`, `FloatWordIsTakenFromBattleEndUntilTheNextBattleBegins`, `AWordOutlivesItsBattleAndEndsWhenItsModStopsOrClears`, `AWordPlaysToTheEndOfItsTimeOverTheResultsAfterItsBattleEnds`, `AWordQueuedAsItsBattleEndsIsStartedAndPlaysOn`, `AWordAfterItsBattleIsNotCutByALongHitch`, `AKeptPlaceIsKeptOverALongHitch`, `AKeptPlaceOutlivesTheBattleUntilTheRoomChangesOrANewBattleBegins`.

**Checks**
- `tools/unity.sh test EditMode "<the brief's filter>"`: 364 passed, 0 failed (`logs/c2-tests.out`, `logs/green.xml`).
- `tools/unity.sh check`: `FFXU compile ok (dotnet: 15 projects, 48s)`.
- `build linux64`: up to date; `xleft.sh sync` ok.
- Live (`--capture-kill-all --float-word-trace`), all "kill ok": one fiend `3,0,1` ×4, `20261217-005527-3693403.log:2339` `battle=0 ev=Update,BattleEnd,MenuOpened | live=1 'CAPTURED 1/10'@20 age=1.815 alpha=0.34 drawn`, word live to 2.09 s (battle ended 1.806 s after the death); two `3,0,0` ×4: ended 1.447 s after, word live to 2.10 s; ×1 both: 2.11 s.

**Pictures for the lead** (not read by me), in `.scratch/xleft/`: `one4-last-1..4.png`, `one4-last-end.png` (battle over, word at alpha 0.14); `two4-last-1..4.png`, `two4-last-end.png`, `two4-last-end2.png`; `one1-last-*.png`, `two1-last-*.png`.

**Lua**: nothing new exposed; the rule is the host's (C#); the mod's change is its own Lua.

**Follow-ups**
1. The owner's Garuda (`25,0,6`) was not run to the end: on developer save 7 its HP reaches 0 but it never leaves the list; `8,0,4` has no arena row.
2. At ×4 the one-fiend word is fading when its battle ends: judge `one4-last-end.png`.
3. A count that rises after `battle_end` is out of scope.

**Owner check** (OWNER-CHECKS 425): capture-helper on, capture the only fiend of a battle (Garuda in `kino01_a`) at ×1 and ×4: `CAPTURED n/10` stays about two seconds, over the results once the battle has ended.

`.scratch`: scripts, `logs/`, cited evidence; box cleaned.
