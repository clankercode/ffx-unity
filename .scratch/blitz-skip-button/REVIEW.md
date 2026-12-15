land with follow-ups
reviewed head 96df9d068

# B385 blitz-skip-button: review (glm-5.4, medium)

The implementer's head was 42acb98c9 (its code 5e3d4c86e; it committed twice more after reporting ready, on top of
this review's first merge ddffa5446). The review adds two fixes, one test fix and a second merge of ffxu-dev (34
commits, no conflict). Every check below ran on 96df9d068.

## Findings

1. **A ninth blitzball room was missing from the set** (important; fixed in a6d9ad156). The set's own comment says
   "a room is one when its event is `bltz*`", but its eight rooms were written down by hand. The map catalogue (the
   lane's `census/maps.json`, 329 events) has nine such events with a script: 62, 212, 340, 347, 352, 354, 355, 356,
   359. 354 is `bl/bltz0004`, a match script with the same 36 workers as 340's, and the team menus end into it too
   (`bltz0200`: `v127 == 2` sends `MapChange(354)`; excerpt in `review/script-excerpts.txt`). In a match there the
   button came up after 4 s and the chord would have started a x16 skip: the owner's report, in the one room nobody
   had listed. The set test compared the set with the test's own table, so it could not see the gap.
2. **The lightning dodge's marker reason made the Thunder Plains unskippable** (medium; fixed in 4480471c5). The
   lane counts the marker's reasons 1 and 5 to 10 as "a mini-game is running, not a cutscene". Reason 10 is not a
   moment: in `ka/kami0000` (room 140) worker 30 parks while `v18` is zero and otherwise reads the raw pad once a
   frame, for the rest of the room (excerpt in `review/script-excerpts.txt`). Live, developer save 51, a hidden run on
   x-boss with `--skip-button-log` (`review/live-thunder.log`): the marker read 10 for all 75 logged seconds of the
   room, the 71 with control and the 4 without. While 10 counted, no later scene in rooms 140 and 162 could be
   skipped and a skip that ran into them ended as `Minigame`. The dodge itself is free roam, control on, where the
   skip never starts, so the reason could not help. The two voiced scenes of the script (the arrival, Rikku's
   tutorial) play while `v18` is zero, so nothing had been lost yet.
3. **Checked, as the prompt asked.**
   - Every room of the set is a game screen or a menu, none a story scene. 62, 340, 352 and 354 are match scripts
     (`blitz.rs`: `bltz0000` the story match and exhibitions, `bltz0002` the later matches); 355 and 356 are the
     tutorial and its drills; 347, 359 and 212 are the team menus, a short screen with three windows and no voice,
     and the half-time card; 382 is `hi/hiku2100`, the NavMap (B380's three reports are in `hiku21`; B355's helper
     windows are over it).
   - The story scenes around them stay cutscenes: Luca's are `lchb*` events (121, 124, 72, 250, 123) and the
     airship's other rooms keep theirs (194 Cid's talk, 211, the rides 374 and 375). `CutsceneSkipRoomTests` covers
     them and is green below. 382 holds Cid's one line after a pick (B380): it cannot be skipped now; one line.
   - The marker cannot stick on: the native observer recomputes it on every game update from the workers that run
     (run flag set, not battle-suspended, controller not paused), so a parked or suspended worker does not count and
     a loop's reason ends with the loop. The dodge (finding 2) is the one loop that lasts the room.
   - No per-frame allocation: `SkipCutsceneButton.MinigameReason` is one call returning an int (`MinigameState() &
     0xff`), read once per frame by the button and only while a skip runs by `PauseView.TickCutsceneSkip`. Strings
     are built only under `--skip-button-log`.
   - One set for all three: the button (`InEngineCutscene`), the chord and the button's click (`OnChord` through the
     same `TriggerCutsceneSkip`) go through `CanStartInEngine`, and the stop reason through `Tick`; both read
     `NotCutsceneReason`. No runtime check for 62 or 382 is left in C#: `BlitzMatchMap` is used by
     `CutsceneSkipTests` alone, and `== 382` appears only in self-tests for their own purposes. A second list exists
     in native (follow-up 1).
   - `PauseView.cs` does one thing: it hands the marker to the skip. `TriggerCutsceneSkip` passes `minigame:
     SkipCutsceneButton.MinigameReason(game)` to `OnChord` (after its `game == null` return), and `TickCutsceneSkip`
     passes it to `Tick` (it returns while no skip is active and reads `game.IsRunning` first). The pause menu's own
     paths (Esc, the held menu, `CancelSkip`) are not touched.

## Fixes (tests red first)

Red run: the review's new tests on the unfixed head 42acb98c9, the class `CutsceneSkipRoomTests` alone. 7 of its 34
cases fail there (`review/red.log`, `review/red-42acb98c9.xml`).

- **a6d9ad156** the ninth blitz room 354 and the bltz event rule. `NoCutsceneRooms` holds 354.
  `NotCutsceneReason(Snapshot)` is the room's reason, else `Blitzball` when the running event is a blitzball script
  (`MessageView.IsBlitzEvent`, which the radar, the cards and the hover already read); `CanStartInEngine` and `Tick`
  take it. So the rule is read as well as the list, and a room missed by hand is no longer a hole. Tests: 354 joins
  the room test (red: the button up at t=4.0), the table lists the nine events (the set test, red), and
  `ABlitzEventIsNotACutsceneInAnyRoom` puts a `bltz` event in a room outside the set (red). Comments: 352 is the later
  matches, not an unused copy.
- **4480471c5** the lightning dodge leaves the skip's loop set. `MinigameLoop` is 1 and 5 to 9. Tests: 10 leaves
  `AMiniGameLoopIsNotACutsceneThoughNothingIsAsked` and joins the no-loop list;
  `TheLightningDodgesCounterIsNotASceneBreak` shows the button and the chord on a scene in rooms 140 and 162 with the
  reason on (red). Nothing else reads the reason for the skip.
- **96df9d068** a test fix. The any-room cases first stood in room 348, which is the title map: with the fix in, their
  last step got `Title` (on 58f7eb032: 322 of 324, `review/green-58f7eb032-run1.xml`). They stand in room 17 now.
  Those two cases were run red in their first form only: the room change touches their last step, which the red run
  never reached, and their first step (the button at 4 s) does not read the room.
- **ddffa5446** and **58f7eb032**: the two merges of ffxu-dev (43 and 34 commits; `docs/dev-tools.md` auto-merged).

## Checks (on 96df9d068)

- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "CutsceneSkip|SkipCutscene|SkipFmv|Blitz|Minigame|Airship|NavMap|Pause"`: 324 of 324,
  0 failed, 0 skipped (`review/green-96df9d068.xml`); the room class 34 of 34.
- `tools/check-privacy.py` clean before each commit.
- Live: one hidden run on x-boss on developer save 51 (finding 2); its log has no exception or error line.
- Not run by the review: the full EditMode suite (the implementer had it 4383/0/39 twice, before the airship change),
  a player build, and any live look at room 354 (no save is there; tests cover it).

## Follow-ups

1. The native pacer keeps a list of its own, `NEVER_PRESS_MAPS` (`cutscene_skip.rs:82`: title, boot, 62), and has no
   mini-game guard. In practice no skip can be running when the game enters another blitz room or 382, so this is
   defence in depth: let the pacer refuse on a `bltz` event (`g_EventName`, as `blitz.rs` reads it) and on the marker.
2. The rides' story destination lists (374, 375): the lane's open row. A room rule would end the rides' own scenes;
   the lists need a window signal.
3. Reason 6 (`BLITZ`) is never produced (`BLITZ_HOLDS = false`): a reserved number in `MinigameLoop`, harmless.
4. `CutsceneSkipSelfTest` (lines 469 and 588) calls the rule without the marker, so the skip self-test still takes
   the conveyor's loop for a scene.
5. `CutsceneSkip.BlitzMatchMap` is test-only now; its comment still speaks of rules that name the pool.
6. A game-gated census test could tie the catalogue's `bltz*` events to the test's table.
7. Known and unchanged: the seconds before a loop begins while control is already off (the start of the conveyor's
   ride) look like a scene, and with reason 10 out the control-off seconds of a Thunder Plains arrival are judged by
   the scene rule alone, as in every other room. Between two Jecht Shot attempts the marker drops for a moment, and
   the chord pressed there starts a skip that ends when the next attempt's loop is seen.

## Left in `.scratch/`

- `blitz-skip-button/review/` (about 1.3 MB): `red.log`, `red-42acb98c9.xml`, `green-58f7eb032-run1.xml`,
  `green-96df9d068.xml`, `final-check.log`, `final-test.log`, `check-a.log`, `live-thunder.log`, `xb-sync.log`,
  `xb-thunder.log`, `xb-clean.log`, `script-excerpts.txt`.
- The implementer's files in `blitz-skip-button/` (about 8.5 MB: `REPORT.md`, `REVIEW-PROMPT.md`, scripts, logs,
  `census/`) are as the lane left them; `xleft/` (4.7 MB) holds the run logs.
- The full script listings (65 MB, game-derived) are deleted; the x-boss run folder and player copy are cleaned.
