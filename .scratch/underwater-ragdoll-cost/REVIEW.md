land with follow-ups
reviewed head e08b45ce7c7c86c159409d3b438c22ebe5dd7ada

## Findings

No code defects found; no fixes needed. The lane's numbers reproduce on this head.
Checks the lane had not done on its ready head are now done: the ffxu-dev merge
this review added (e08b45ce7, docs-only delta) compiles, the EditMode filter
passes on it, and the player built from it passes the underwater cost self-test
and a genuine x-boss hidden run.

Correctness (item 1):
- c005 stability: two more same-run shadow measurements on the reviewed head
  (x-left, devsave 7, --ragdoll-sway=sim census+afloat). Shipped share 0.28:
  c005 mean root error 6.6 deg (run 1) and 5.6 deg (run 2), vs the lane final
  run 6.8 deg. The 1st-run 26.4 deg anomaly does not recur for the shipped
  constant. It lives in the per-rig inertia shadow, which is unstable run to
  run: c005 inertial share 0.34 -> 0.78, mean error 6.7 -> 11.3 deg, end error
  12.0 -> 30.7 deg between my two runs (lane saw 26.4 deg once). The shipped
  0.28 constant is the stable choice; the inertial variant was rightly not
  shipped.
- Sway kept: hips sway drawn vs simulated, same run, both runs: c001 2.47 vs
  2.45 (101%), c002 2.08 vs 2.05 (101%), c005 2.62 vs 2.62 and 2.63 vs 2.63
  (100%). Hips at most 0.20/0.12/0.06 and 0.20/0.13/0.11 units apart. Lane
  claimed 101/102/100% and within 0.17 units; reproduced.
- Root turn at 0.28, mean errors: c001 9.0 and 9.0 deg (ends 6.9/6.8 vs
  simulated-from-sleep 14.5), c002 5.6 and 5.3 (ends 7.4/7.9), c005 6.6 and
  5.6 (ends 11.9/11.3). Lane final run: 6.4/5.1/6.8. Same band; the residual
  is the follow-up below, not instability.
- No NaN/teleport signatures in any live log (grep for verify:/NaN empty
  across cost and afloat runs). Code-traced [not live-exercised]: leaving
  water wakes via RagdollDirector.Rest (!medium.Water), below-floor asleep
  bodies are roused before rescue in Bounds, Returning bodies always
  simulate, blast Kick rouses first, touch-wake Roused() re-places at the
  drawn pose, pusher/wave pre-wake simulates from the drawn pose before
  contact. Asleep state lives in the per-rig RagdollSway struct, destroyed
  with the rig at battle end/load, so room change/battle end/load cannot
  resurrect a stale sway.
- Air unchanged: air cost run shows 0 of 0 floating steps (Water() gated on
  medium.Water) and air falling/lying 0.331/0.240 ms vs lane after
  0.327/0.241. The air run FAILs only on 2192 bytes first-execution
  allocation, which is pre-existing (lane before-air 2704 B, after-air
  2448 B, after-air2 2704 B); not this lane's regression. Follow-up below.

Cost (item 2):
- Water cost, x-left exclusive, devsave 7, 60 fps: falling 0.382 and 0.389 ms,
  lying 0.210 and 0.205 ms, 0 bytes, PASS twice (lane: 0.379/0.217 and
  0.360/0.192). Under the 0.4 ms accepted cost (RagdollSelfTest.cs:994).
- Lying phase: 0 physics steps, asleep and swaying for 1803 of 1803 steps,
  Physics.Simulate 0.000. Falling: 357-363 steps (0.55/frame), asleep 1170 of
  1965 steps.
- Sleep out of view: by construction sleep needs only calm water for 1 s and
  nothing reaching the body; view state is never consulted, so out-of-view
  bodies sleep by the same rule. I did not run a dedicated out-of-view live
  measurement (no such self-test phase exists); the lying phase above is the
  measured asleep state. Follow-up if the owner wants it proven per-phase.
- Main-thread work (means; p95/p99): water run 1 on 3.565 (5.389/5.846) vs
  off 3.600 (5.388/5.850); run 2 on 3.525 (5.394/6.000) vs off 3.722
  (5.485/6.019). Render on 1.646/1.700 vs off 1.647/1.627; GPU on 3.720/3.766
  vs off 3.754/3.793, all flat. Lane claimed on 3.443 vs off 3.630; reproduced
  within noise. No GPU cost: others <=0.7% avg during runs.
- Sim control (--ragdoll-sway=sim) fails as expected: 0.593/0.581 ms and
  1936 bytes (the shadow machinery), 0 of 1965 steps asleep. That is the
  pre-B488 behaviour the switch exists to compare against, not a regression.
- x-boss hidden run (genuine, this review): sync stamp e08b45ce7, headless
  1280x720 on Radeon 8060S (RADV STRIX_HALO): falling 0.366, lying 0.156 ms,
  1803 of 1803 lying steps asleep, 0 bytes, PASS; mainWork on 4.562 (p95
  7.574, p99 9.827) vs off 4.856 (7.359/9.316), gpu 1.286 vs 1.766.
  Note: my two earlier "xboss" cases in the live chain actually executed on
  x-left (their stamps are in x-left's folder); they are x-left
  measurements and are reported as such above. The x-boss requirement is
  met by this run.

Tests (item 3):
- EditMode on reviewed head: filter check passed, then 112/112 passed,
  0 failed (review-tests.xml), including AllocationWindowsRuleTests and the
  lane's four test classes. The lane's filter last ran on 4fb3c5f20; now run
  on e08b45ce7.
- Spot-check performed: TheDrawnRootTurnsAloneAndStopsWhereItsJointsHoldIt
  fails when the Held clamp in Swayed() is removed (Unity exit 2,
  REVERT_TEST_EXIT:8 in review-revert.log); restored exactly, tree clean.
  The other new tests were not individually reverted (residual risk, see
  Implementer quality).
- RagdollJitGuardTests invokes the real reflection count (>200 methods), so
  the JIT-prepare guard is exercised, not just source-scanned.

Hygiene (item 4): git ls-files .scratch/underwater-ragdoll-cost = REPORT.md
only (the tracked lane report, same pattern as other lanes). No logs tracked;
nothing to git rm --cached. Reviewer logs stay untracked in .scratch.

Joint-limit follow-up (item 6): NOT implemented - it is not small or safe.
The drawn root is already clamped to the plan joint limits by Held/Within
with a dedicated test. The divergence is a property of the simulated PhysX
rig: its root reaches 22.7 deg in 2 s on c001 where a child joint's swing
sits at its 18 deg plan limit (limits are relative to moving children, and
fall-pose widening eases over EaseTime), so the simulated root can sit past
the nominal limit while the drawn root is held inside it. Raising plan swing
limits would change simulated falls and poses for every body, air included,
with no test basis. Precisely: to close the remaining 5-9 deg mean root
error someone must decide whether the simulated root's limit-relative
excursion or the drawn root's plan-limit clamp is the intended look, then
change RagdollPlan limits or Held's reference frame accordingly, with a
fall-pose census. A constant tweak (0.6) was measured worse on c005 in my
runs (24.1/24.5 deg end errors) and is not the fix.

## Fixes

None. No code commits by this review; reviewed head is the lane head plus the
ffxu-dev merge e08b45ce7 (docs-only ffxu-dev delta: OWNER-CHECKS + briefs
B531-B534, conflict-free).

## Checks with numbers

All on e08b45ce7 unless stated:
- tools/unity.sh check: FFXU compile ok (CHECK_EXIT:0). First attempt died on
  a shared.sh /proc race in another lane's holder scan; reran clean.
- python3 -I tools/check-test-filter.py: accepted (4 classes); EditMode
  112/112 passed, 0 failed, incl. AllocationWindowsRuleTests.
- tools/unity.sh build linux64: Succeeded (0 errors).
- x-left exclusive cost runs (devsave 7, --ragdoll-cost=20): water
  0.382/0.210 and 0.389/0.205 ms falling/lying, 0 B, PASS x2; sim control
  0.593/0.581 ms, 1936 B, FAIL (expected); air 0.331/0.240 ms, 2192 B
  first-execution (pre-existing), cost checks pass.
- x-left afloat shadow runs x2 (--ragdoll-sway=sim): sway 100-101% kept all
  bodies; 0.28-share root means c001 9.0/9.0, c002 5.6/5.3, c005 6.6/5.6 deg.
- x-boss hidden run (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/underwater-ragdoll-cost,
  devsave only): 0.366/0.156 ms, 0 B, PASS.
- Native tests/clippy: not run - no native code changed in the diff.
- Boxes cleaned: both lane run folders emptied (500M x-left, 272M x-boss);
  player copies remain per xleft clean defaults.

## Implementer quality

Well: measured end-to-end (before/after cost, same-run sway comparison,
shadow shares in one run), named the root cause of the residual error
instead of tuning a constant to hide it, shipped the stable constant share
after the inertial variant showed instability, first-execution JIT handled
explicitly, guard tests hit the real mechanisms (clamp, reflection count,
literal scan), and the report states plainly what was not verified (merge
compile, sleep out of view).
Badly: ready head e611e0413 was never compiled and the EditMode filter had
not run since 4fb3c5f20 - the lane handed over an unverified merge; two
follow-ups (sim-control 1936 B, air first-execution bytes) were left as
prose without a tracking home stated; the inertial-share instability
(8.0/3.1/26.4 vs final) is reported but my reruns show it is the shadow
variant that swings, which the report does not isolate. One stray leading
space in RagdollRig.Sleep (cosmetic, untouched).

## Follow-ups

1. Root joint-limit divergence (item 6 above): decide intended look, then
   change plan limits or Held reference frame with a fall-pose census. Not
   small/safe; not done here.
2. Air first-execution allocation 2192-2704 B in the cost self-test
   (pre-existing, before and after this lane). Worth a RagdollJit-style
   prepare for the air path or an accepted-bytes note in the self-test.
3. Sim-control (--ragdoll-sway=sim) allocates 1936 B in the cost phase; only
   matters if that switch is ever used outside the census. Note in dev-tools
   or accept.
4. Sleep out of view has no dedicated live phase; add one to the self-test
   (body off-camera, assert asleep steps) if the owner wants it proven.
5. Battle-end/load/room-change wake paths are code-traced only; a live
   room-change-with-sleeper check would close item 1 fully.
6. Remaining 16 new tests not individually reverted by this review.

## Owner check

Owner check 465 stands: in an underwater battle, KO bodies should keep
swaying and slowly turning after they settle, limbs holding their pose, and
nothing should jump when a body is shoved or blasted awake; on land nothing
changes. Worth your eyes on: whether a settled underwater body's slow root
turn (about 0.28 of a free body's turn, stopping where its joints hold it)
looks right, and whether shoving a settled body wakes it without a snap.
