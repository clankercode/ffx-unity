land with follow-ups
reviewed head f6cdab0f7

# B573 walk-model-minigames: the lead's review

Reviewer glm-5.4, effort high. Reviewed `git diff ffxu-dev...HEAD` at the lane's head f6cdab0f7 (code 40a5900d3 and its
REPORT). The branch takes ffxu-dev as it moves (90128fefe at 22845bc28, fb14b675b at b0c5ef5cf, 10f2a7512 at
7eeaf2540, fec3cefa0 at 891519b40, 56a80e2d9 at 3eb89fe4d). fec3cefa0 brings StateView3D.cs,
WalkModelFloorShaderTests.cs, modding.md and dev-tools.md from other lanes; 56a80e2d9 brings BACKLOG.md and
LuaEvalTests.cs only; none brings a change to WalkModel.cs, StateView3D.Walk.cs or WalkModelTests.cs. Four review fix
commits follow (a93041a9b, 13835990e, 6a44d6585, 025d8705d). Head to land: 56a80e2d9 plus this file's commit. The
compile and the EditMode filter last ran at fec3cefa0, one merge below it (the lead's hold; see Checks).

## The rule as it stands

`WalkModel.Decide(chosen, gateOn, battle, rawPad, minigameState, leaderModel)` reads the leader, never a mini-game
but one. Only Tidus (c001, c101) is drawn as the choice, and only while the gate says the story has not taken the
leader (a camera cut or a lasting fade while the player has no control), outside battle and blitzball events, and
outside the Jecht Shot's drop. Every other mini-game state only names why a leader the game swapped (the chocobo
f051) is shown as its own. While no actor is flagged, `WalkModel.LeaderTrack` gives the leader: the flagged actor,
else the actor on the last flagged slot of this room, else, only in a room's walk-in, the visible actor with the
character id led before while it plays a field-table move.

## The seven earlier findings

1. must-fix, the id carry brings the walker back in story scenes entered without control: FIXED by the lane
   (d7b35a17a) and checked here. By id only while `Gate.WalkIn`: a room change that came within WalkInReach (120
   updates, 4 s) after the player last had control, no fade since, at most WalkInTicks (90) without control, never
   after a battle; the actor must be visible and play a field-table move; its slot then leads only while the walk-in
   lasts and it keeps playing them. A scene that fades into another room has held control for longer, and plays its
   own motions there; a battle resets the gate. Both shapes are tested and fail first on the lane's first rule
   (mutation A below): `AStorySceneThatFadesIntoAnotherRoomGetsTheStorysTidus`,
   `TheSceneAfterABattleGetsTheStorysTidus`, `AHiddenActorIsNotTheLeaderById`, `AWalkInEndsAfterItsCapOrWithControl`.
   Residual, pinned by `AShortSceneThatChangesRoomsKeepsTheWalkerForAtMostTheWalkIn`: a scene that fades within 4 s of
   losing control, changes room, and has Tidus walk by field moves draws the walker for at most 89 visible frames.
   No real room-changing scene was run (follow-up).
2. must-fix, no evidence for brief items 3 and 4: MET. The REPORT, the rooms runs and their pictures are there, and
   dev-tools.md no longer shows placeholders. Read by glm53-flash on the lane's pictures: `room-324-rikku.png` and
   `room-204-rikku.png` show Rikku as the leader; `census-w20-3-end.png` shows Tidus riding a yellow chocobo.
3. should-fix, reasons 1 and 3 no longer read: FIXED for reason 1, which is read again and drops the walker whatever
   the player flag says (a93041a9b, 025d8705d). Reason 3 is not a model swap: finding C.
4. should-fix, the rooms self-test cannot catch owner bug 1: FIXED (the lane's walked-exit leg; 6a44d6585). The test
   counts what the renderer draws (its walk slot), judges the visible entry frames before control, leaves battle
   frames out before any count, and fails a room it could not reach or count. `--walk-choice=story` counts nothing.
   The REPORT says plainly that the walked exit 327 to 204 cannot be driven: Rikku 15 walks and 15 pushes, Tidus with
   the walk model off 15 and 15, no room change in 60 s either way; the path cannot reach Sin's one-way event-line
   trigger (B579). It leaves the walked 204 transition as an owner check.
5. should-fix, false flips near battles: FIXED (6a44d6585).
6. nit, tautological tests: MET. The gate halves pass the state to `Gate.Step` and its `RawPad` to `Decide`, the
   loop test runs per reason, and the negative cases of finding 1 exist.
7. nit, docs and small code points: FIXED. modding.md and main.lua no longer tie riding to "minigame" (the lane);
   `LeaderTrack.Reset` runs with the gate's on choice-off and on a queued save load (13835990e); hidden actors are
   skipped (the lane).

## Findings of this review

A. The review's own first fix could flicker (fixed, 025d8705d). a93041a9b read the raw-pad reason frame by frame.
   The native state is transient: minigame.rs recomputes it every update from a running worker's PC, so it leaves and
   returns between two kicks and between two attempts. While the gate was on, the leader would have flipped Rikku,
   Tidus, Rikku. The gate now holds it (`Gate.RawPad`): seen while the player had no control, the drop lasts until the
   player has control again; seen with control, it lasts RawPadHold (60) updates after the loop was last seen. A
   battle, another room or a reset ends it.
B. A seven-argument call bound to the wrong overload (fixed, 025d8705d). With the state defaulted on the
   update-taking `Gate.Step`, a call that passes only the update number bound to the one-tick overload and read the
   number as the state: `TheGateCountsGameUpdatesNotDrawnFrames` failed on the first working-tree run (108 tests,
   1 failed). The argument is required there now, that test names its arguments, and the renderer's form is tested
   for the Jecht Shot (`TheJechtShotDropIsReadByTheUpdateTakingStep`), which the tick-by-tick tests alone left
   untested.
C. Reason 3 is the PC port's booster-off table, not a model swap (the premise of check 2; owner check). In
   minigame.rs, BOOSTER_MAP (3) is `g_SpdCtrlExcludedMaps`, read live: the blitzball pool (maps 62 and 355), the
   chase of Sin under water (385), Home's corridor during its timed escape. The table is about the speed booster.
   Nothing in it or in the rule says those maps swap the leader's model or pose set, and none was run: no developer
   save is there. By the class rule the walker stays while the player walks Tidus with control on 385 and in Home's
   escape, and gives way in their scenes and battles, as in any field room. If one of them does swap the model, it
   needs its own reason in the gate, not reason 3.
   Why the walker still gives way, mini-game by mini-game:
   - Jecht Shot (swin0000, swin0200; reason 1, a raw-pad loop that plays Tidus's kicks): the gate reads the loop and
     drops the walker from its first update until the player has control again.
   - Blitzball (reasons 6 and 3): `UI.MessageView.IsBlitzEvent` (the event name has bltz) gives the battle status,
     which draws the game's own party. Real matches play on the pool maps, under reason 3.
   - Chocobo (the Calm Lands trainer and the Remiem race, reason 5): mounting runs ChrLoadAlias(f051) on the player
     worker, so the leader's own model is f051, which is not swappable: the game's chocobo and rider are drawn
     ("minigame" while the clock runs, "story" while just riding). Riding as the choice is the lane's follow-up.
   - The Sin chase (385) and Home's escape (reason 3): they do not give way while the player walks (finding C).
   - The loops the player walks Tidus through keep the walker, control or not: Sin's icicles and Gagazet's ring
     throw (7), the Macalania Temple patrol (8), the Bevelle conveyor (9), the butterfly and cactuar hunts (5, on
     foot), the lightning dodge (10: a raw-pad loop of kami0000 and kami0300, reported as 10 by its event name). The
     native census of all 329 event scripts (`only_the_jecht_shot_and_the_thunder_plains_poll_the_raw_pad_in_a_loop`)
     finds raw-pad loops in four scripts only: kami0000, kami0300, swin0000, swin0200.

## Checks

- Editor and players on x-left only (the lead's x-boss hold; local EditMode was also under the 10 GB gate when the
  review began). No x-boss player, no local Unity or cargo.
- `tools/unity.sh check`: `FFXU compile ok` at 10f2a7512 and at fec3cefa0.
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok at 10f2a7512, at fec3cefa0 and at 56a80e2d9.
- Not run at 56a80e2d9, the head to land: the compile and the EditMode filter. It was merged under the lead's hold
  (ff33's joint run 9 live on x-left: no Unity or dotnet on x-left or x-boss), so there only the privacy check (clean)
  and the filter check ran. Its ffxu-dev side is BACKLOG.md and LuaEvalTests.cs; the numbers below are those of
  fec3cefa0, which has the same lane files.
- Filter: `WalkModel|MinigameSpeed|StateView3D|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
- EditMode at the lane's head f6cdab0f7: total 104, passed 102, failed 0, skipped 2.
- EditMode at 10f2a7512: total 109, passed 107, failed 0, skipped 2 (0 `error CS` lines).
- EditMode at fec3cefa0, the last head compiled and tested: total 109, passed 107, failed 0, skipped 2 (0 `error CS`
  lines). Skipped:
  `WalkModelHairTests.ModelsWithHairSheetsKeepTheirStrands`, `TheFfx2WeddingYunasLocksHang`.
- Fail-first, the literal check: `WalkModel.cs` as ffxu-dev has it (b2070e9b9 at the time) does not compile against
  the lane's tests and view (3 x CS0426: `WalkModel.LeaderTrack` does not exist), so no test can run there. The
  evidence is by mutation, each applied to the committed tree (A, B, D, G and the combined run at 10f2a7512; C alone
  at fec3cefa0, which has the same WalkModel.cs), run on x-left with the same filter, and restored after. Every run
  compiled (0 `error CS` lines); every total is 109 with 2 skipped.
  - A, the lane's first rule (the leader by id without the hidden and field-move checks, its slot kept after the
    walk-in): passed 101, failed 6: AStorySceneThatFadesIntoAnotherRoomGetsTheStorysTidus,
    TheSceneAfterABattleGetsTheStorysTidus, AHiddenActorIsNotTheLeaderById, AWalkInEndsAfterItsCapOrWithControl,
    AShortSceneThatChangesRoomsKeepsTheWalkerForAtMostTheWalkIn, TheOldRuleDrewTidusOnASinWalkIn.
  - B, the rule before the lane (no walk-in; every mini-game state drops the walker): passed 100, failed 7:
    ARoomChangeInSinKeepsTheWalker, ABackgroundLoopWithControlKeepsTheWalker, NoFlickerWhenTheMinigameStateToggles,
    ARealMinigameDropsTheWalker, TheJechtShotDropsTheWalkerWhateverThePlayerFlagSays,
    AWalkInEndsAfterItsCapOrWithControl, AShortSceneThatChangesRoomsKeepsTheWalkerForAtMostTheWalkIn.
  - D, the walk-in's tick cap removed: passed 105, failed 2: AWalkInEndsAfterItsCapOrWithControl,
    AShortSceneThatChangesRoomsKeepsTheWalkerForAtMostTheWalkIn.
  - C, G, E, F, H in one run (Decide ignores the gate's raw-pad verdict and the state; the drop read per frame
    again; `LeaderTrack.Reset` keeps the slot; the view's load branch emptied; the renderer's step passes no state):
    passed 102, failed 5: AResetForgetsTheLeaderLedBefore, TheLeaderIsTheFlaggedActorItsSlotOrTheIdLedBefore,
    ASaveLoadStartsTheWalkGateAndTheLeaderTrackOver, TheJechtShotDropsTheWalkerWhateverThePlayerFlagSays,
    TheJechtShotDropIsReadByTheUpdateTakingStep. E is the only one of the five that can fail the two LeaderTrack unit
    tests, F the only one that can fail the source scan of the view.
  - C alone, at fec3cefa0 (Decide ignores the gate's raw-pad verdict): passed 105, failed 2:
    TheJechtShotDropIsReadByTheUpdateTakingStep, TheJechtShotDropsTheWalkerWhateverThePlayerFlagSays.
  - G alone, at 10f2a7512 (the drop read per frame again): passed 105, failed the same two. So each failure of the
    combined run is one of C's or G's two, E's two or F's one.
  - H alone (the update-taking Step, the renderer's form, passes no mini-game state on): NOT RUN. By reading it fails
    TheJechtShotDropIsReadByTheUpdateTakingStep, the one test that steps the gate by update number with the Jecht
    Shot's state; the tick-by-tick tests use the other Step, which H leaves alone. In the combined run it sat under C
    and G, which fail that test too. How it was left: the sequence that ran C, G and H one at a time (started at
    02:56, before the lead's hold message) finished C at 04:03:45 and started G's run at 04:04:00, after that
    message: one run more than the hold allows, about a minute of editor start and script compile. The sequence was
    then ended by SIGTERM (its sender is not known here); that run left no result, and H never started. A read-only
    probe at 04:06:45 showed the editor lock on x-left free and nothing of this lane running there. `review-h.sh` in
    this folder runs H alone.
- No assertion weakened. WalkModelTests.cs from the lane's head to the head to land: 20 assertion lines went, 56
  came, 48 tests became 53. Those that went make the same claims with the new arguments
  (`ARealMinigameDropsTheWalker` keeps its eight; `TheGateCountsGameUpdatesNotDrawnFrames` names its arguments), or
  moved into the per-reason loop test. One lane assertion changed with the rule on purpose: the Jecht Shot's loop
  seen while the player kept control now drops the walker for RawPadHold updates (the lane: keeps it), as the
  earlier finding 3 asked.
- Live, the lane's rooms self-test on the review's player (x-left, developer saves 110 and 82 only), Rikku chosen.
  Both runs PASS (exit 0, no exception line in the player's log). The player was built from the sources of 025d8705d;
  the merges after it change none of this lane's files.
  - Save 110, `--walk-rooms="324,0;204,0"`: room 327 /map/sins/sins09/ walking 386/386 drawn as the walker; room 324
    /map/sins/sins05/, the Sin challenge loop (mini-game states 0x00070007 to 0x000e0007: reason 7), entry 2/2 visible
    frames and 77/77 while fading, walking 383/383; room 204 /map/sins/sins04/, entry 2/2 visible frames and 51/52
    while fading, walking 497/497.
  - Save 82, its own room 223 /map/nagi/nagi00/: walking 400/400.
  Every room: 0 Tidus frames under control, 0 flips. Read by glm53-flash on this player's pictures: Rikku is the
  leader in room-324-rikku.png and room-204-rikku.png (high) and in room-223-rikku.png (medium: a second Rikku-like
  figure stands further left, with the other party members). The walk window is 12 s, so these runs drew 32 to 41
  frames a second where the lane's drew 96 to 157: the box ran this review's EditMode checks at the same time. The
  one fading frame of room 204 not drawn as the walker is logged, not judged.
- Sweep 7 15 27: not rerun. The lane ran 3/3 on its head, and the review's changes read state only (the mini-game
  state, the load cover) or count what the self-test draws; none writes to the game.

## Follow-ups

- Riding as the choice (the lane's REPORT): seat bone, rider sub-mesh hidden, a sitting pose. Medium, one lane.
- The Jecht Shot (swin00, swin02), the Sin chase (385) and Home's escape were not run live: no developer save there.
- A real room-changing scene across the walk-in (fade, other room, Tidus walking): not run live; covered by tests only.
- After a save load the story's Tidus is drawn until the player is flagged in the loaded room (as at boot).
- The lane's REPORT numbers count every decided frame; the live numbers above count the walk slot the renderer draws.
- Room 223's picture shows a second Rikku-like figure to the left of the leader, among the other party members:
  most likely the game's own Rikku. Not changed here; worth a look in the build.
- H alone was not run (the lead's hold on x-left and x-boss): `.scratch/walk-model-minigames/review-h.sh` runs it
  with the filter when x-left is clear. Expected: TheJechtShotDropIsReadByTheUpdateTakingStep fails, nothing else.
- The lane's run folder on x-left is still there: the review's player, the run logs and the project mirror, which
  holds the cut-off run's mutated WalkModel.cs. The next tools/unity.sh run from this checkout writes the mirror
  again; the folder goes with the worktree.

Owner check: in a build, choose Rikku and walk sins09 into sins04 (the walker stays through the entry and the Sin
challenge loop); play the Jecht Shot on the boat (Tidus kicks, Rikku is back when control returns, no flip between
attempts); ride a chocobo in the Calm Lands (Tidus rides, Rikku walks before and after); walk the chase of Sin and
Home's escape with Rikku chosen (the walker stays while you walk, gives way in scenes); load a save made in a scene
with Rikku chosen (Tidus until you move).
