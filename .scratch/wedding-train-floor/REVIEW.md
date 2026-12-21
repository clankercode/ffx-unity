land with follow-ups
reviewed head bb5199718

# B585 wedding-train-floor: review round 3 (Opus, high)

This review covers the whole lane at 8842968f8 plus one review fix (bb5199718). ffxu-dev is 94bd33ad5, the lane's
merge base; it did not move during the review, so no merge was needed. The old review is commit 837fa0b27 (head
330838949, "do not land" for +11 ms main).

## The old review's findings and their state

| # | Old finding | State at 8842968f8 |
|---|---|---|
| 1 | Blocker: cost +11 ms main at hiku19 (+7 ms after 330838949) | **Fixed.** Round 3a cut cloth from 11.1 to 3.43 ms. The REPORT's x-left ABAB against a clean base: cloth 3.35 vs 2.64 ms (+0.71), main 9.95 vs 9.76 ms (+0.19), GPU and render flat. See check 5. |
| 2 | Lift safety confirmed by code | **Still holds.** See check 1. |
| 3 | The floor rule is a class, not one room | **Still holds.** See check 3. |
| 4 | The [Ignore] and the asserts | **Unchanged and honest.** Only `ATrainOnDeckPlatingOverADropDoesNotJump` (0.04/0.07/0.09) is skipped. The limit is still 0.05; the message has the round-3 numbers. |
| 5 | Allocations clean | **Still clean** with the round-3 code. See check 5. |
| 6 | Tests weak on the parent guard | **Fixed** by c1b7c7897 (`ADraggedTrainDoesNotDropThroughTheDeckPlating`, an active red/green guard). |

The old follow-ups:
- **0, cost: done.**
- **1, deck bounce: open.** LastBack went from 0.071/0.125/0.160 to 0.066/0.055/0.090. The limit is 0.05.
- **2, u502 wedge: not a lane bug.** See check 6.
- **3, active parent-guard test: done.**
- **4, nested chains may over-lift by up to DrawLiftMax: open, low risk.**
- **5, bench recipe: done** (docs/dev-tools.md).
- **6, walk clips retaken after the B588 stick fix: done** (pa3/po3).

## Checks 1-6

1. **Lift safety.**
   - The draw-only lift is taken off at the start of every frame. `ClothChainDriver.UnliftAll()` runs first in
     `StateView3D.LateUpdateCore`, before `BeforeActors` and `UpdateActors`, so it comes before every pose, blend,
     ragdoll hand-over, look-at, camera framing, pyrefly anchor and shadow read.
   - `Tick`, `Reset` and `Attach` (`n.ClothChains?.UnliftForDraw()`) also unlift. That covers frames with no new
     game time, F7 Classic, room change, pool/reset and attach/replace.
   - The static `LiftedDrivers` list (capacity 8) is cleared by `UnliftAll` every frame, so it cannot grow.
   - An actor destroyed mid-lift: its transforms die with it, and Unity's null check skips the dead entry.
   - "Restore only if unchanged" compares `localPosition` to `LiftTo` within 1e-12. If anything posed the joint after
     the lift, its value is newer than the lift and is kept, so no stale lift can stay.
   - `MenuFigure` ticks with no actor root, so it has no floor and no lift.
   - Tests guard this: `TheDrawingLiftComesOffWithoutAnotherTick` and `FramesWithNoTickNeitherLoseNorStackTheLift`.
2. **SmoothRestPush and the rest carry.**
   - The ease is `1 - exp(-dt/tau)`, so it is the same at any update rate and game speed. The new test checks this:
     30, 60 and 150 Hz give the same push at 0.1 s (within 1e-4).
   - With dt 0 nothing lets go. A cut, the first tick and an unprimed spring all take the push whole.
   - `Reset` clears `Initialized`, which forces the whole-push path on the next tick, so no state leaks across a reset,
     an attach or a pool.
   - It only touches chains that are both sprung and colliding (`collides && spec.HairSpring`). That means the wedding
     feathers and other sprung ornaments, B534 tails (`TailSpec` sets `HairSpring = true`), and sprung hair with body
     collision.
   - It changes nothing for draped cloth: the FFX-2 skirt, costumes, the B577 ragdoll scarves and sword tassels are
     not `HairSpring`. For the chains it does touch, only a push that shrinks is eased.
   - The rest carry is the floor pass on joints after a lifted tip. It is guarded by
     `ALiftedTipDoesNotThrowTheJointsAfterIt`, which asserts the new carry ≤ 0.10 and the old lever > 0.10 in the
     same test, so it fails without the fix.
   - **NaN: found and fixed** (new finding A).
3. **The floor rule is a class, not one room.**
   - One rule serves every cloth chain over every floor: the walk mesh plus the room's drawn upward opaque triangles
     (normal y ≥ 0.65). The highest triangle wins, and the hint only breaks a tie within 0.01.
   - `DrawnFloor.Tick` rebuilds only when the part list or its count changes. The build runs off the main thread on
     FrameWorkers; a cancelled build is drained; the floor is cleared on battle and title.
   - The `FloorTris` grid is capped at 256×256 cells and the walk `NearTris` grid at 64×64. Moving pieces live in
     their own list.
   - Per-frame work is a refresh over the moving pieces, not a rebuild.
4. **Tests.**
   - No assert was weakened or deleted in any lane commit; I checked the diffs from round 0 to round 3.
   - The [Ignore] is the only red case, and its limit (0.05) is unchanged.
   - Red/green is proven for these:
     - the lift (REPORT, 9abfa6a0e with the call removed: 0.1116 red);
     - the parent guard (c1b7c7897);
     - the rest carry (the old-lever assert inside the test);
     - UnliftAll (the no-tick frames test).
   - **SmoothRestPush had no test that fails without it** (new finding B).
5. **Cost and allocations.**
   - The new paths allocate nothing per frame:
     - the per-chain arrays are made in the `ChainState` constructor;
     - the floor queries use local functions, not delegates;
     - there is no LINQ;
     - the only static list is cleared every frame.
   - Nothing is IL2CPP-unsafe: no reflection and no dynamic code.
   - +0.71 ms cloth is believable against the REPORT's stage split (step 2.59, skin 0.57, rest 0.11, lift 0.82 ms).
     The footprint is now taken once per link per tick (`FootTick`), and the drawn-floor query walks the XZ grid
     instead of every triangle.
   - +0.19 ms main sits within run-to-run noise beside the round-3 base mean (+0.59). The old +11 ms is gone.
   - I did not re-run the bench. My fix adds one function call and two finiteness checks per sprung link per tick,
     which is negligible.
6. **u502: not a lane regression.**
   - In pa3 (lane), f737-741 at u502 show a light piece of train past the console, lower right, that looks detached.
   - In po3 (fixes off) at the same moment (f746-750), the same piece shows, and the train flares wider.
   - The console hides the middle of the train, so the visible end reads as detached in both clips.
   - Evidence: `review3/look/u502-zoom.jpg` (6 crops, rotated upright), `pa3-u498-505.jpg` and `po3-u498-505.jpg`.
   - It does not block. It stays a follow-up to confirm with a camera that sees past the console.

## New findings

- **A. (fixed) A NaN rest push stuck until the next cut.** `SmoothRestPush` stored whatever the eased path returned.
  One non-finite push (from the body-collision rest tip) put NaN into `PrevRestPush[i]`. Every later tick's ease then
  started from NaN, so the push stayed NaN. A NaN vector normalizes to zero, so the rest tip collapsed onto the link's
  root every tick until a cut, and the spring pulled the feather towards it. This is by code reading; I did not see it
  live. The fix keeps the last finite push and replaces a stored NaN.
- **B. (fixed with A) The spray twitch test did not guard SmoothRestPush.**
  - I measured `WeddingSpraysDoNotTwitchStandingStill` with `SprayPushOld = true`: it still passes. The worst step is
    x1 0.44° (limit 1°) and x2 0.45° (limit 2°). Its idle breath never makes the body's push let go for a single
    tick, so it cannot see the twitch.
  - Log: `review3/test-spray.log`. That experiment was reverted, not committed.
  - The new rule test covers the ease directly: it pins grow-whole, rate independence, dt 0 and tau 0, and the NaN
    guard.
  - The live A/B evidence for the twitch is the REPORT's jump-trace table. Standing jolts over 0.2 went 11 → 0 at x1,
    and 14 → 1 and 8 → 1 at x2.
- **C. (note) SmoothRestPush reaches more chains than the feathers.** It also applies to B534 tails and to sprung
  hair with body collision. That is safe by design: only a push that lets go is eased, over 60 ms. Owners should
  still know it is there if a tail or hair pull against the body looks slow to let go.

## Fixes

- **bb5199718** `review(wedding-train-floor): rest-push ease never keeps a NaN; rule test for its rate independence`.
  - The ease moves into `ClothChainDriver.EaseRestPush` with a finiteness guard; its behaviour is otherwise
    unchanged.
  - The new test is `ARestPushLetsGoSmoothlyAtAnyRateAndNeverKeepsANaN`.
  - Red on the old rule (the finiteness guards removed by hand): ClothChainRulesTests 30 tests, 26 passed, 1 failed
    (the new test: `kept (NaN, 0.23, 0.00)`), 3 skipped.
  - Green with the fix: see the checks.

## Checks (x-left)

- `FFXU_UNITY_HOST=x-left tools/unity.sh check` passed: **FFXU compile ok** (`review3/check2.log`).
- `check-test-filter.py --base ffxu-dev "ClothChainRulesTests|ClothSideTests|Rooms3DTests"` passed: all 3 classes
  selected.
- EditMode on that filter, after the fix: **98 total / 95 passed / 0 failed / 3 skipped**
  (`review3/editmode-2.xml`). The 3 skips are the deck [Ignore] at 0.04/0.07/0.09.
- Before the fix the run was 97 total / 94 passed / 0 failed / 3 skipped (`review3/editmode-1.xml`), which matches
  the lane's figure.

## Follow-ups

1. **The 0.05 deck bounce.** `ATrainOnDeckPlatingOverADropDoesNotJump` stays [Ignore]d, with LastBack
   0.066/0.055/0.090 against a 0.05 limit. Don't loosen the limit; find the joint that bounces.
2. **u502.** The piece past the console in the hiku19 walk is older than this lane: it is in po3 too. Retake it with
   a camera that sees past the console, then decide whether it is occlusion only or a real gap in the train.
3. **Nested chains could over-lift by up to DrawLiftMax** (old follow-up 4). This is low risk because the dress's
   chains hang from the hips, not from each other.
4. **A live twitch guard.** An EditMode test that reproduces the one-tick capsule on/off from the hiku19 trace would
   guard SmoothRestPush end to end. Today the guard is the rule test plus the REPORT's jump-trace table.

## Owner check

hiku19 wedding: at x1 and x2, the train's tail lies on the deck while Yuna walks and stands. Look for no flicker and
no clipping into the plating, and check that the back wings stay still while she stands.
