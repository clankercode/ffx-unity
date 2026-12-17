land with follow-ups
reviewed head acbc06209

B527 review-and-fix (lane sin-water-load-flash, branch lane/sin-water-load-flash).
Merged ffxu-dev first (merge d7523a2bb, conflict-free). One review fix commit:
acbc06209 "B527 review: one frame decode budget, remembered failures, bounded families".

Findings (against the six review points):

1. Class coverage — broadly yes. Prefetch + reveal gate: unknown-level entries all
   funnel through UpdateMap -> MayReveal -> IncomingReady (three call sites), so
   load, room change, battle return and warp are covered. The sequence family key
   is the first digit run in any texture name (not trxtex-specific), and the
   missing-texture naming in Build is texture-agnostic. Weak spots: (a) look switch
   (F7) does not go through the reveal hold by design — the rebuild relies on sync
   decode + family warming, so a flash is still possible if a never-decoded sequence
   frame surfaces; bounded by the frame deadline, noted as a follow-up. (b) I did not
   live-run battle-return or ordinary (non-warp) room-change entries; only
   devsave-109 boot + warp 322 (sins00), as the lane ran it.
   Cost with nothing missing is ~0: repeat prefetch probes only an empty
   _missingTextures; warming does hash lookups only. No new per-frame allocations
   (PendingTextureLoads allocates pre-existing, only on hold/log/selftest paths).

2. Sync decode budget — WAS stacked, now fixed. TickCapture warmed families with its
   own 12 ms budget and Build set a fresh 12 ms budget, so one frame could spend
   24 ms of synchronous decode. Now one shared per-frame deadline
   (FrameDecodeDeadline), reset once per TickCapture; EnsureTexture reuses the
   active frame deadline. Warming checks the deadline before each decode (was after).
   Failures: TryImmediateTexture with game == null returned false WITHOUT remembering
   it, so the no-game path could be re-asked forever (in-game this only bites tests,
   but the rule was inconsistent). Now attempts are counted and failures remembered
   after the first attempt (RememberSyncDecodeFailure, capped); the async pool path
   still gets its attempts<3 retries, so transient failures still land.

3. Reveal-hold hang — cannot hang. fxWaiting feeds the existing stillPlacing path in
   MayReveal, capped by HoldLimit = 8 s with the warning log
   "shown after 8s with characters still coming". A texture that never loads reveals
   after at most 8 s, logged.

4. The "holding ... effect textures are ready" log — the gate still never holds on
   sins00. Count across all 9 lane logs in .scratch/xleft/*.log: 0 occurrences;
   my post-fix run: 0. Root timing flaw found and fixed: StateView3D runs Update
   (order 100) before EffectsRuntime LateUpdate (order 150), so the gate could only
   see textures the previous frame's LateUpdate prefetch had already landed — a
   one-frame lag that essentially made the hold inert on the warp path. IncomingReady
   now prefetches same-frame when MapLevel != level. Even so, on sins00 the reveal is
   still granted before any pending texture is recorded (pending names appear only on
   hidden updates 52-53; first visible update 54 draws=8 textured=6 pending=0), so
   the hold logging never fires. The user-visible fix is carried by prefetch + sync
   decode + family warming; the gate is a backstop. Number: gate holds = 0 in every
   recorded run. Older lane frames.txt: 83 visible, 31 visible-with-pending;
   post-fix: 84 visible, 0 visible-with-pending.

5. Tests — pin the rule, not one room. NamesTheTexture builds a capture with a missing
   texture and asserts PendingTextureLoads names it (generic). The lane's red-first
   evidence stands (XML 1/0/1 before). Added 3 tests: AFailedSynchronousDecodeIsNotRetriedForever,
   DecodingTwiceInOneFrameCannotDoubleTheBudget, FamilyWarmingIsBoundedAndStopsAtTheDeadline.
   Caveat: my in-session "red" run compiled already-fixed sources (queued Unity started
   after my edits), so I have no true in-session red for the new tests; the pre-fix
   violations (per-callsite budgets, unremembered no-game failures, unbounded families)
   are verifiable by reading the code at f86390ec1.

6. Checks (all run in this worktree):
   - check-test-filter: ok, selects all 1 changed class (SinWaterFirstFramesTests, 6 tests).
   - tools/unity.sh check: "FFXU compile ok", exit 0 (.scratch/sin-water-load-flash/check.log).
   - tools/unity.sh test EditMode SinWaterFirstFramesTests: 6/6 passed.
   - tools/unity.sh test EditMode with filter
     Water|SinWater|GameFrames|PauseHoldTakeBackGuard|FreeCam|CameraSummaryGuard|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard
     (in .scratch/sin-water-load-flash/filter.txt): 223/223 passed, 0 failed, 0 skipped.
   - tools/unity.sh build linux64: Succeeded (0 errors), exit 0.
   - check-privacy: clean before acbc06209.
   - Hidden x-boss run (developer saves only): devsave 109 + warp 322 --
     selftest-first-frames=ff-final: PASS frames=180/180 texturedDraws=19
     pendingTextures=0; frames.txt 88 lines, 84 visible, 0 visible-with-pending.
   - Boxes cleaned: both sin-water-load-flash run folders emptied (x-boss 1.2G,
     x-left 400M). My sweep (7 15 27) was NOT re-run after the fix commits; the lane's
     3/3 PASS predates them. My changes touch decode budgeting only, and the post-fix
     live run PASSes, but a sweep re-run is a follow-up.

Fixes (commit acbc06209, 3 files +129/-19):
- EffectDrawView.Rendering.cs: one shared per-frame sync-decode deadline (12 ms total,
  not per call site); failures remembered after one attempt even with game == null;
  bounded families (64 frames/family, 32 families) and bounded failure set (256).
- StateView3D.cs: IncomingReady prefetches same-frame while the incoming level differs,
  removing the Update-vs-LateUpdate one-frame lag.
- SinWaterFirstFramesTests.cs: 3 new tests pinning budget, failure-remembering, bounds.

Implementer quality (muse-wonder-1.0 trial):
Strong root-cause work: proved live that sins00's water is an animated FXDR sequence
landing an update late, rebuilt the demo to both water rooms plus znkd12, and shipped
before/after numbers (pendingTextures=31 -> 0, draws 19/17 -> 21/19). Honest REPORT:
flagged the never-appearing hold log instead of hiding it, and the Build signature
break caught only by the full suite was fixed cleanly. Weaknesses: the 12 ms budget
stacking across call sites, the Update(100)/LateUpdate(150) gate lag, and unbounded
family/failure growth were all missed — the shipped gate was effectively inert; the
visible fix rode on prefetch + sync decode. Overall a good trial: correct diagnosis,
usable evidence, candid report; needed the reviewer for budget and timing discipline.

Follow-ups:
- Look switch (F7) has no reveal hold; a flash is theoretically possible there.
- Gate hold still logs 0 times on sins00 warp; if a future room shows it holding,
  verify the 8 s cap path fires (it is code-verified, not live-verified).
- sins02 PhyreWater not exercised (lane REPORT); battle-return and ordinary room
  change not live-run by either lane or reviewer.
- Re-run sweep 7 15 27 on this head.
- Family cap 64 is above trxtex's 32 frames, so sins00 is unaffected either way.

Owner check: load into Sin (sins00) in Remastered and watch the first second — the
water should be there from the first visible frame, no flash-then-good. Then try a
room change into and out of sins00, Gagazet mtgz03 and Zanarkand znkd12, a battle and
return, and an F7 look switch while standing in sins00; report any water pop-in.
