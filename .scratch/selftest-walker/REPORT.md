ready 576615975

B244: B240 follow-ups (b), (c), (d). The live run is of c331f60aa's player; after it came comments, test wording and docs only (d579ef856), then ffxu-dev's two docs commits.

**Changes**
- (b) Walker, every room. `ClickToMoveMath.cs:87` `WalkProgress`: stuck is no net movement for 1.1 s **or** no `ProgressDistance` closer to the current waypoint for 3.3 s. `ClickToMoveMath.cs:257` `CornerKeptAway`: an intermediate corner is passed once the leader is within `AvoidRadius − |corner − character|` of it, only when that exceeds `CornerRadius`. `ClickToMoveController.cs:678,842,881`. Both: the second lets the walk arrive where the avoid circle lets it, the first ends every other walk. Ordinary walks are unchanged (such a corner is passed only by reaching it; the goal is never passed as kept away); click-to-talk is untouched. README item 7 and a new section.
- (c) talk-all, `CameraCutsceneSelfTest.cs`: `:600` `NewRound` keeps who was talked to (a room change and a give-up start-over still clear it); `:546` `TalkPaths` asks each path once a pick, `:648` `PathsFrom` none again within 0.5 units in the same room; `:534` `TalkFailed`: a stick walk that did not arrive is a failed walk at any time.
- (d) Counters `:1876`, `:1898`. Cause: a release player keeps three of the four (`Total Batches Count` nowhere, not in the Editor either), and B240 read them only when all four were valid, so zeros. Each is read where it exists and says `n/a` where not; a player keeping none says `counters: n/a (release)`.

**Tests** (EditMode `ClickToMove|CameraCutscene|Camera`: 172/172), each seen failing with its rule broken:
- kept corner never passed: `ACornerKeptByAStandingCharacterIsPassedAndTheWalkArrives` ×2 (Stuck for Arrived); eager pass: `AnOrdinaryDetourRoundACharacterStillArrivesByItsCorner` ×3; stuck by net movement only: `AWalkThatCirclesWithoutClosingOnItsCornerIsStuck`, `WalkProgress_KeepsTheRuleForALeaderThatStopsAndLetsAWalkTurnRound`.
- `TalkAllKeepsWhoWasTalkedAcrossARound`, `APickAsksEachPathOnceAndTheSamePlaceNoneAgain` (15 searches a pick, 24 before), `AShortWalkTheWalkerEndedItselfIsAFailure`, `TheWindowLineSaysReleaseCountersAreNotThereInsteadOfZeros`; `TheRenderCountersExistWhereTheProfilerDoes` is the Editor's three.

**Live** (x-left, windowed, shared, ×1, `Game,Third`, the owner's Q-68 save): `ffx selftest: PASS`; `PRO_us.webm` closed after 77.76 s.
- `talk-all c002/w1: the walk ended 0.0 s … stop ControlLost`, then `talk-all round 2 (talked to before, and still: 3)`.
- Walks: c003 1.9 s, c007 2.1 s, c006 1.2 s, c002 0.9 s, c004 0.2 s, c003 again 1.6 s (a stone), c005 1.8 s: all `Arrived`, none Stuck, longest 2.1 s (B240: 15.0 s). Nobody talked to was walked to again. Path searches a pick: 6, 5, 4, 3, 0, 2, 8, 1.
- `render counters (lane B244): draws True, batches False, setpass True, tris True … a release player`; 122 of 122 window lines: `| rendered 1.0 cameras a frame (Main Camera) | counters: draws 513 batches n/a setpass 314 tris 272k a frame`.

**Checks**: compile ok; sweep `7 15 27`: 3/3 PASS, 3/3 exact. **The click-to-move self-test fails at its idle gate on x-left, and the lane's base player fails the same way** (`idle allocated`: lane 18576, 640, 17536 bytes; base 32944, 48). The gate reads every main-thread allocation of its idle second, which varies run to run; the walker runs nothing there. Its walk stages did not run. Not this lane's change; it wants a lane.

**Owner check**: click-to-move near people. A walk may now end `Stuck` after 3.3 s of circling a bend it cannot reach; the log says when a corner was passed as kept away.

Logs: `.scratch/selftest-walker/logs/`.
