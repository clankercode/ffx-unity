ready 5e091530

# B177 minigames-1x-3

## Scenes
- mtgz0700 w22 (ring throw): e6 loop polls `PadIsHeld` per frame, `BtlLabelExe` (0x7002) on a miss.
  Reason 7.
- sins0500 w7-w22 (icicles): e1 loop, distance to player <10 → battle, `WaitFrames 1`. The outer
  loop parks on `WaitForever`, so loops containing one are excluded. Reason 7.
- The Macalania escape is reason 8 (mcyt0000 guards w11-w16): each guard's touch e5 starts a
  battle while e7 walks it (`MoveStart`). Only while walking. maca0100/0200 are the cutscenes
  around it.
- bvyt1100 (Bevelle Cloister conveyor): reason 9, part 2 below. The step-on (w0/w38: hold a
  direction 20 frames, no fail, battle or clock) is not timed, like the cloister pedestals.

## Part 2: the conveyor (owner 2026-12-09: "yes to bevelle conveyor")
The conveyor's real-time trait in bvyt1100:
- Director w15 e7 arms the junction triggers w41-w51 (`WorkerTriggerSetActive(j,1)`, 0x0133).
- Each junction's touch e5 reads the held pad (`PadIsHeld` 0x004c / `PadHeld` 0x0044) and calls
  `WorkerStopMoveAll` (0x0036) on another worker, which turns the platform.
- The player and platform move in frame-counted segments, so each turn is a press window. At ×2
  it is half as long in real time.
- Start: w39's line trigger calls w15 e7. Sign w40 waits for the confirm press
  (`PadIsPressed(5)`), then sets v15=1. The director idles on v15 before its first arm.

Marker: a director entry that arms a junction (a worker whose e5 reads the held pad and stops
another worker). The ride runs from the first arm to the end of the entry. Loops whose only native
is `WaitFrames` are cut out, so the stations and the idle wait stay ×2.

- minigame.rs: `CONVEYOR` :86, `conveyor_rides` :330, `LANE_NOW` 178 :417. The live PC check is
  at :546, behind B170's running-worker gate, after reasons 1-8. State stays a u32 (no ABI change).
- Toast: MinigameSpeed.cs:79 `9 => "the conveyor"`, so it reads "x1 for the conveyor".
- `--minigame-profile=b177` now means every marker except the conveyor (the "before" in a cost
  comparison).
- Unit tests on hand-written bytes: :1161 (a director arming held-pad junctions is a ride, but not
  at its stations), :1176 (a trigger that stops only itself, takes the confirm press, or is
  disarmed is not a ride), :1287 (reason 9 comes after every older reason).

## Census (game-gated, 0 skipped)
- :1231, 329 events: conveyor = bvyt1100 w15 only. Challenge = mtgz0700 w22 + sins0500
  w7..w22. Patrol = mcyt0000 w11..w16. No other matches.
- :1242: 0 of 361 monster scripts match any marker.

## Live (x-boss, headless)
- Conveyor: devsave 71, warp to 306, walk to the start line, confirm the sign. Result:
  "dropped: x1 for the conveyor (state 0x000f0009) in map 306". It held ×1 the whole ride, about
  120 s over 40 ticks. Steps: ×2 → toast → ×1. PASS.
- Return to ×2 not seen live. The self-test can't steer, so the ride doesn't end. A leave warp
  (`--minigame-leave=182,2`) was accepted but ignored while the game holds control. When the
  director's entry ends, the range ends. Sins (part 1) already showed the same return path live.
- Room 182, another Bevelle cloister room (devsave 71, walking): 40 s at ×2. PASS.
- Besaid, devsave 7, walking: ×2 with all markers and with `=b177`. PASS.
- To reach the ride, the self-test needed three additions (commit 5e091530):
  - The warp retries while B95's room-load hold pauses the game.
  - `--minigame-confirm-any` answers the sign's plain mode-0x00 window.
  - Each tick logs the first open window.
  - Runs need `--cloister-skip=off`, or B33's cloister offer panel blocks the walk.
  - Command: docs/dev-tools.md.
- Part 1: Sins, devsave 108 → 324: "x1 for a challenge loop", ×2 7.5 s after leaving to 322.
  Temple, devsave 59 (guards parked): 40 s at ×2. No devsave reaches the ring throw or a walking
  patrol; the census and unit tests cover them.

## Checks
- Native: clippy 0 warnings. Tests 420 passed / 0 failed / 2 ignored; the other crates are ok.
  Build and install-unity ok. `nm -D`: `T ffxu_minigame_state`.
- `unity.sh check` ok (compile ok, again after the self-test change). EditMode
  "Minigame|GameSpeed|Speed" 40/40. Player build ok.
- Sweep 7 15 27 on x-left: 3/3 PASS, exact map/update matches, median/worst 6.896/9.202.

## Cost (scan per field update)
Besaid, 2×600 updates each:
- b177 (no conveyor): mean 43.3 / 42.3 µs; p50 41.9 / 40.5; p99 68.4 / 92.4.
- b178 (all markers): mean 40.3 / 37.7 µs; p50 36.3 / 34.7; p99 92.3 / 68.7.

The conveyor adds nothing measurable. Room 182 mean is 16.0 / 16.8 µs. Every mean is under 0.05 ms.

## Lua
Nothing exposed. It is a read-only native scan, and the drop is B163's C# (`MinigameSpeed` names
7/8/9). Mods have no use for it.

## Owner check
At ×2, enter Inside Sin's icicle room, the Macalania Temple escape (guards, reason 8) or Gagazet's
First Trial. The toast shows ×1 ("a challenge loop" / "a patrol"), and ×2 returns after. In the
Bevelle Cloister, ride the conveyor (confirm the sign). The toast shows "x1 for the conveyor".
Steering is at ×1, and ×2 returns after the ride. The other cloister rooms stay at ×2.
