ready 77dbb89cf

# B278 ragdoll-crash report

## Cause
- The crash is a SIGSEGV in PhysX `Sc::Scene::collideStep+0xc9`. It happens on the first `Physics.Simulate` after a
  fighter falls while its own kinematic pusher rig still has capsules on the same bones. The fault addresses look
  like pairs of small ints (e.g. `0xb8000000bb`), so PhysX is reading a stale or freed shape pair. The bad value is
  not a NaN or a huge pose. The new `--ragdoll-verify` scanned every body before every step in the crashing run and
  found nothing bad.
- Where the pair came from:
  - A rig given up by the director was removed with `Object.Destroy`, which waits until the end of the frame. The
    LateUpdate `Physics.Simulate` still stepped its bodies and joints in that frame.
  - Two rigs for one character could share a step: when a fighter fell, its kinematic pusher stayed in the scene
    while the limp rig was built on the same bones.
  - Both crash runs had the same order: c006 falls, pushers are built for c003/c007/m125, then c003 falls. The step
    straight after c003's fall crashed.
- The exact native reason PhysX faults is not proven (closed source). Every crash had the order above. Since the fix,
  the owner save has run 11 times with 0 crashes, including 2 runs that hit the same order.

## The class of inputs now guarded
1. **Rigs leave PhysX at once.** `RagdollRig.Destroy()` calls `SetActive(false)` before the deferred destroy, so a
   rig the director has given up is out of the scene before the next step.
2. **A fighter has one rig per step.** When a fighter falls, the director parks its own pusher (`RagdollRig.Park()`,
   SetActive false) before the limp rig is made. `Reach(true)` brings the pusher back when the fighter stands up.
   The pusher is not destroyed and rebuilt, so nothing is allocated.
3. **Bad values never reach PhysX** (`RagdollGuard`, commit ca5adb129). The guard checks every place, turn, speed,
   capsule size and joint anchor the rigs and floor hand PhysX. A rig that fails is refused or dropped before the
   step. `--ragdoll-guard=off` turns it off for A/B runs.
4. **`--ragdoll-verify`** scans every live rig (KO'd and pusher) and the floor before each step and logs the first bad
   body, for example `m125#9 (pusher) body 1 (bone …): no size`. When nothing is wrong, the scan allocates nothing.

## Change (4 commits)
- ca5adb129: RagdollGuard, `--ragdoll-verify`, `--ragdoll-guard=off`; rig and director refuse or drop bad rigs;
  floor guards; 8 tests.
- 071a7daa9: rigs leave PhysX at once, and a fighter's own pusher is out before its fall.
- 77054b0ee: the own pusher is parked rather than destroyed and rebuilt; `Reach(true)` brings it back.
- 77dbb89cf: the verify scan builds names only for a bad value (it was about 0.9 MB/s at ×4); no-allocation test;
  README.

## Repro: owner save 284, Seymour, `--frames-battle=41,0,0 --frames-supercharge`
- **Before the fix:** 2 of 7 runs crashed with exit 139 and `Caught fatal signal - signo:11`, collideStep+0xc9:
  - s3 (the anima-crash review's run).
  - o1 (Rem ×1, guard on, verify on, at ca5adb129). Verify saw no bad value.
  - The 5 runs that passed (r1-r5) had other fall orders.
- **After the fix:** 11 of 11 runs exit 0 with no fatal signal.
  - At 071a7daa9: f1 (Rem ×4), f2 (Rem ×1), f3 (Rem ×4).
  - At 77054b0ee: p1-p8 in both looks at both speeds. Rem ×1: p1, p3, p6. Rem ×4: p2, p5, p8. Classic ×4: p4.
    Classic ×1: p7.
  - f2 and p1 hit the old crash order (c006 falls, then c003) and did not crash.
  - Verify on: p2 3467 steps and p8 2976 steps, 0 bad values.
  - Ragdolls are off in Classic, so in Classic the run only has to show that nothing crashes.

## Other battles (dev saves, with falls)
- Devsave 12, battle 34 (sr), at head 77dbb89cf:
  - k1-k4 (Rem ×4 ×3, Rem ×1): self-test PASS 17/17, verify 0 bad and 0 bytes, hand-back 0.09-0.73.
  - q4 Classic ×1: no crash.
  - Earlier runs d2, d4, e2, h1 PASS.
  - e1 and h2 failed only the hand-back check, at 2.28 units. My Unity builds and tests were loading x-boss at the
    time. On a quiet box, h1 and k1-k4 all pass.
- Ochu, devsave 12 battle 10:
  - q2 Rem ×1: PASS.
  - q1 Rem ×4: everything passed except the grip check, at 0.51 against a limit of 0.5. That check is noisy under
    box load (it read 0.49 at ca5adb129, and failed in both guard-on and guard-off grip runs). No crash.
  - q3 Classic ×4: no crash.
- Stills at head:
  - `stills/head/sr-rem4/*.png` and `stills/head/ochu-rem1/*.png`, plus `*-sheet.png`.
  - They show: before the KO, lying, switched off, lying again, pushed, aeon, party back, back up, after.
  - Ragdolls lie, get pushed and stand up correctly.

## Tests
`tools/unity.sh check` is clean. `tools/unity.sh test EditMode "Ragdoll"` passes 42/42. Each new test fails without
its change:
- With the guard off (test-guardoff.xml), 6 of the 8 guard tests fail: NaN pose, capsule of no size, huge place,
  pusher refusing a bad pose, step out of reason breaks the rig, and the stress test
  `ManyFallsAndRefusalsInARowNeverHandPhysXABadBody`. The other 2 test the guard functions directly.
- Without the leave-at-once change (test-nofix.xml), `ADestroyedRigLeavesThePhysicsSceneBeforeTheNextStep` fails.
- Without the park change (test-nopark.xml), `AParkedPusherIsOutOfTheSceneUntilItComesBackIntoReach` fails.
- `TheVerifyScanOfASoundRigAllocatesNothing` (`Allocations.None`) guards the 0.9 MB/s found live at 77054b0ee. The
  old Scan built a name string per body on every call, so it allocates; this one was reasoned, not run without. The verify-scan naming test checks the `m125#9 (pusher) body 1 … no size` text.

## Sweep
- 7 15 27 at 77dbb89cf: 3/3 PASS with 3 exact map/update matches (sweep2.log). It was also 3/3 exact at ca5adb129.

## Cost
- Guard on against guard off (exclusive, x-left): falling 0.317 against 0.316 ms, lying 0.226 against 0.202 ms. The
  guard adds at most 0.024 ms, under the 0.05 ms limit.
- Park and SetActive cost only at a fall or a drop, not per frame.
- Verify off costs nothing (one bool). Verify on allocates 0 bytes.

## Owner check
Load save 284 (Seymour, Remastered, game speed ×4) and play the battle to the end, until Seymour and Anima are
beaten or the party falls. The game must not crash. KO'd fighters fall limp, lie on the floor, get pushed by other
fighters, and stand up when revived, with no freeze or snap. Do it once more at ×1.

## Clean-up
- The owner save copies are deleted. There is no local copy.
- `xleft.sh clean --all` has run on x-left (1.1 GB) and x-boss (514 MB). None of my PIDs are running.
