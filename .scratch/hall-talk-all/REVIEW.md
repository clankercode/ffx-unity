land with follow-ups
reviewed head 86dc35a01

# Review B240 hall-talk-all (glm-5.4, medium, 2026-12-12)

Branch `lane/hall-talk-all` from a9b437013 (the lane's report). Two fix commits, 625690ba8 and 86dc35a01; the report's
corrections ride with this file. No player was run and no image opened.

## Product code: fine
- `ClothView.cs`: four static doubles, reset in `Tick`. `StepFallbacks` takes three clock reads and three in `MsSince`,
  `Upload` two when an upload happens: at most nine `Stopwatch.GetTimestamp()` a frame, no allocation, no string, no
  Stopwatch object and nothing per surface. The self-test reads them only under its probes. No cloth behaviour changes.
- `ClickToMoveMath.cs`: `AvoidRadius = 9.5f` names the literal `DeflectAroundObstacle` already took as its default; the
  value and the behaviour are the same (the 16 ClickToMove tests pass). It belongs in the walker: the walker and the
  self-test's `PathClear` must agree on one number. Only its comment overstated; rewritten in 625690ba8.

## Talk-all: three faults, fixed in 625690ba8
1. **A room could repeat a failing walk until the run's time was up.** With every un-talked character one whose walk
   ended where the leader stands, the last resort of `NextTalkTarget` returns the same pick, each walk fails at once
   when the walker refuses, and nothing stopped the loop (RULES: a check that walks stops when it is stuck). Now
   `TalkGivesUp`: more failed walks in a row than people not talked to and three more gives the room up, with a line
   naming who was never reached. The give-up stands while the game is in the same event part of the room; in another
   part, or another room, the walks start over (86dc35a01), so a later part is still walked through.
2. **A regression against B239.** A stick walk that arrived in the talk range counted for nothing in a room without a
   walk mesh: `stickInRange` also asked `StartWalkToTalkTarget`, which returns false without a nav mesh, so the stand's
   Confirm was never given. `StickArrived` counts that arrival; with a walk mesh the walker's word still decides. Both
   judge the range from the player's own origin, and the stick walk stops within 6 units of the character (reach 13 in
   the hall), so they agree where it counts.
3. **A spent "stone".** A talked-to character walked to again as a way to another stayed in `_stonesTried` when the
   game cut that walk short; taken out there.

The rest holds: a talk counts on the walker's confirm or the stick walk's arrival; the farthest clear path first (a
path corner within `AvoidRadius` of a standing non-target is unclear); the walk-end point is the first path point in
talk range; the sets are cleared per round and per room; every walk is bounded (15 s, the stick walk by `ExitWait`).
It runs only under `--selftest-camera-cutscene` with `--camera-cutscene-talk-all`; no other file names the class.

## Tests
The lane's six new cases each fail without their rule. Three, by reasoning:
- `ATalkIsCountedOnlyWhenTheWalkArrived`: `TalkCounts(false, false)` must be false; before, any ended walk counted.
- `TalkAllTakesTheFarthestCharacterFirstAndTriesAFailedWalkFromElsewhere`: 15 units from c004's failed end c004 is
  the farthest un-talked (58 against c002's 55); the case expects c002 there, and c004 from 15.1 units.
- `TalkAllGoesToATalkedCharacterBesideWhomThePathIsClear`: with only c005 un-talked and its path unclear it expects
  c003, talked to before; without the "stone" rule the pick is c005 or nobody.
Mine: `TalkAllGivesARoomUpWhenWalksKeepFailing` (the give-up's boundaries and where it stands) and
`AStickWalksArrivalCountsWhereTheWalkerCannotRun` (the old conjunction gives false where the case expects true).

## The report's claims, against `logs/hall-v5-{third,first}.{log,out}`
- Both runs reach `PRO_us.webm` (123.8 s and 134.3 s), as all ten hall runs do.
- Third +1.48 ms mean OVER the 1 ms rule, p95 +0.64 within; First +0.93 and +0.73 within. Like for like +1.57 / +1.65
  and +0.96 / +0.69. Third's extra: `frame/late` +1.23, `render/frame` +0.24, rest +0.09; cloth 1.46 against 0.36.
- Cloth: 55.3 surfaces of 2,521 vertices under Third (34.2 of 1,570 under First). The C# cloth's own parts fit
  0.11 ms a frame + 18.4 µs a surface over the 19 windows that step a surface, 0.03 ms + 20.0 µs over all 35
  (`review/clothfit3.py`), so "about 0.1 ms plus 18–20 µs" holds. The other 0.36 ms is the scene's own cloth.
- Other players 0.8% of the GPU in both (averages; max 1.0% and 1.4%). An earlier run, hall-v2-first, had one sample
  at 19.8% from another FFXUnity player.
- The BACKLOG-ready note on cloth is accurate (the solver is 56% of the parts; `PoseNow` reads each surface's skin
  matrices) and actionable; it now names the three places.

Report corrections: Third's table said +1.49 where the rule line says +1.48; the cloth fit says what it is over; the
windows hold 460–3,478 vertices, not "one"; the `Changes` line numbers are those of 86dc35a01; a known gap is added.

## Not verified
The fixes have not run in a player: the give-up, its start-over and a stick walk without a walk mesh were checked by
the rule tests only.

## Follow-ups (not fixed)
1. A round ends at a moment without talk targets once it has walked to someone (`NoTarget`, lane B239). In the First
   run the game cut the walk to c002, and round 2 walked to c003, c007 and c006 again: 11 walks against the Third
   run's 6. The round could keep its talked list across a control gap in the same room.
2. The walker's corner problem (in the BACKLOG-ready note): the walker circles a path corner within `AvoidRadius` of a
   standing character, and `Stuck` never fires.
3. `NextTalkTarget` makes O(people²) `FindPath` calls on the main thread per pick: fine for six, a cost in a crowd.
4. A stick walk that ends in under 1 s without arriving is no failure (`TalkFailed`), so the next window makes it
   again until the run's deadline.
5. The window line's draw, batch, setpass and triangle counters are zero in release players.
6. REPORT.md is about 1,700 words against RULES' 400.

## Checks (on 86dc35a01)
- `free -g`: 11 GB free.
- `tools/unity.sh check`: `FFXU compile ok (dotnet: 15 projects, 20s)`.
- `tools/unity.sh test EditMode "Camera|BoxHold|Cloth|ClickToMove"`: exit 0; `unity-EditMode.MF1VdARA.xml`: 208
  cases, 206 passed, 0 failed, 2 skipped (the known `ClothFallbackTests.EveryPartyClothPartIsDriven` and
  `ModelDetailCensusTests.EverySwappedPairClothTransferStaysInsideItsLowSegment`). The lane's filter alone: 194, its
  192 and the review's 2. A first run failed on my new test's wrong expectation; the test was corrected, not the rule.
- `python3 -I tools/check-privacy.py`: clean after each `git add`.
