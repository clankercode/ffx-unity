land with follow-ups
reviewed head 4b33bd82b

Reviewer (muse-ember-1.1) independent review of lane B533 fiend-plate-entry. Work done in
/data/projects/ffx-unity-wt/fiend-plate-entry only. Merged ffxu-dev (834b46768) in during the review
(merge 4b33bd82b, no conflicts) and re-ran the checks at that head.

## Findings

1. **Divergence snap (ModBadges OverheadAnchorSmoother.StepWorld, >2h) — sound, no fix.**
   The B402/B429 swing census in OverheadBadgeTests (fast bob ±4/±3, slow orbit ±6/±4, irregular
   sums, amorphous heave ±5/±2 around an 18-unit body) peaks at ~10 units peak-to-peak, well under
   2h=36; a settled offset cannot sit >2h from the raw swing unless the held envelope itself was
   poisoned (exactly the spawn-pose case). A real attack swing that crossed 2h would snap once and
   then re-settle on the raw head; it cannot oscillate every frame, because after the snap
   slot.Offset == offset, and the swing would have to jump >2h again in one frame to re-fire.
   Party members, multi-part bosses and flying fiends all ride the same StepWorld, but the threshold
   is in units of each battler's own height (clamped 8..45), so it scales. A dying/shattering target
   is handled by the pre-existing identity/body-jump/dt resets, not by this branch. The lane's live
   trace (rawY ~390-445 sane from f146 while the published headY sat at -76..-115) is exactly the
   poisoned-envelope case the snap fixes.

2. **Place filter (ModHudAnim HudFollowLayout.Place) — side-effect free, no fix.**
   The filter compacts `inputs` in place before the sort, so a non-finite/behind/off-layer head
   cannot poison IsFrontOf ordering (NaN comparisons would otherwise corrupt the insertion sort).
   Rejected groups get no Output; ModHudView pass 2 then resets every _followGroups[i].FollowPlaced
   to false for i<followCount, so a filtered group's HudAvoidance StepOffset snaps on its first valid
   frame (wasPlaced=false returns the target offset) instead of travelling from its old spot — the
   leave-and-return case is covered by AnOffScreenHeadDrawsNothingUntilItEntersTheLayer. No pooled
   element is leaked: ShowGroups resets gs.Shown=false every frame for all groups, and the unused
   labels are hidden at the end of the tick. Other HudFollowLayout.Place consumers: the only
   production caller is ModHudView pass 2 (fiend plates). The encounters mod's follow= window uses
   the ModWindows/FollowPlacement path, not HudFollowLayout.Place, and FollowPlacement already hides
   non-finite/behind heads — so no label that was meant to clamp to the edge loses its clamp here;
   every Follow group routed through Place is a fiend-plate-style group whose whole point is to sit
   above a head.

3. **Cost — clean.** Place adds one pass of ~7 compares per input and StepWorld one magnitude
   compare per battler; no allocations (inputs/outputs are reused arrays; the filter writes into the
   existing input array). OverheadBadgeTests' zero-allocation steady-state test still passes.

4. **Tests pin the rules — verified red-first by the reviewer.** With ModHudAnim.cs and ModBadges.cs
   temporarily restored to ffxu-dev, FiendPlateEntryTests went 1 pass / 4 fail (all but
   AValidHeadNearTheTopStillPlacesInsideTheLayer, which correctly passes on old code too — it pins
   the not-skipped edge case). Restored and re-verified green. The self-test quits via
   SelfTestExit.Quit, satisfying QuitCodes.

5. **Residual (40,0,1 Flan emergence swing, ~4 spawn frames) — acceptable, no one-liner.**
   The plate faithfully tracks an on-screen raw head; gating it would need a spawn-pose detector
   (e.g. waiting for the model to be posed) that risks hiding plates in other battles. It is
   pre-existing behaviour, unchanged by this lane, and the lane's after2 stills (lead-checked) show
   plates just above each fiend on first draw. Left as a follow-up below.

6. **Off-layer gate vs the segment rule — noted, acceptable.** ModRuntime.BattlerVisibility keeps a
   battler "on screen" when the head is off-layer but the body segment crosses the layer; such a
   fiend's plate is now hidden until its head itself enters. That is the brief's rule (not drawn
   until a valid screen point) and matches the live Evil Eye evidence (off-screen headY=-95 drew
   nothing). Float words (ModHudFloatWord) use their own path and are unaffected — their tests pass.

## Fixes

- d8d3ea25b lane(fiend-plate-entry): clarify divergence test comment — moved a misplaced comment in
  FiendPlateEntryTests.cs to the test it describes. Comment-only; no behaviour change.
- 4b33bd82b merge ffxu-dev into lane/fiend-plate-entry (834b46768; docs-only conflicts none).

No code fixes were needed beyond the comment nit.

## Checks (reviewer-run, this worktree)

- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` -> ok (selects FiendPlateEntryTests, 5 tests).
- `tools/unity.sh check` -> PASS (FFXU compile ok), before and after the merge.
- `tools/unity.sh test EditMode` with filter
  `FiendPlateEntry|ModHudFloatWord|OverheadBadge|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
  -> 96 total, 96 passed, 0 failed, 0 skipped (both pre- and post-merge runs). Final filter in
  .scratch/fiend-plate-entry/filter.txt.
- Red-first proof: FiendPlateEntryTests against ffxu-dev sources -> 4 failed / 1 passed, as required.
- Live: hidden x-boss run of the lane self-test exactly as the lane ran it
  (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/fiend-plate-entry tools/xleft.sh --host x-boss sync`, then
  `run --headless --fresh --timeout 180 -- --selftest-fiend-plate-entry --devsave=58 --battle=40,0,1 --mods --assume-focus --mute`)
  -> `ffx selftest: PASS (fiend-plate-entry: plates first drawn at their fiends)`, exit 0. PIDs
  2496191/1664712 untouched (never signalled; the run's folder was removed afterwards).
- `python3 -I tools/check-privacy.py` -> clean before the fix commit.

## Implementer quality (muse-ember-1.1 trial)

What the lane did well: it found the real two-part cause instead of papering over the brief's guess
(the spawn-pose envelope poisoning in StepWorld, not just a missing point at entry), proved it with
an enriched numeric trace before fixing, wrote failing tests first, and fixed the class in the host
so every follow group benefits. The off-screen gate (e3ff15452) was a sound generalisation beyond
the report, verified live on three battles with first-drawn plate bottoms exactly the gap above
each head. Reporting was honest about the residual swing and pixel tolerances match between code,
tests and report.

What it did badly: minor only. One test comment sat over the wrong test (fixed above). The report's
"within 6px" vs the code's 1.5px tolerance vs the live 6.7px gap figures are consistent but easy to
misread; and the lane did not itself note the segment-rule interaction in finding 6 (harmless, but a
reviewer had to derive it). No rework needed.

## Follow-ups

- The 40,0,1 spawn-frame in-layer swing (~4 frames): if the owner ever notices it, gate plate
  drawing on the battler model being posed during battle entry. Not blocking.
- None other. Boxes cleaned: x-boss run folder removed (clean --all); no player left running by this review.

## Owner check

In the next build, enter the Lake Macalania battle (Snow Wolf, Ice Flan, Mafdet) with boss-bars on:
no fiend plate should appear at the top of the screen or float down — each plate should simply be
above its fiend from its first frame. Also spot-check a flying fiend (e.g. an Evil Eye) whose plate
now appears only once the fiend is actually on screen, and a normal battle to confirm plates still
track attacks, deaths and summons as before.
