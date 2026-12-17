land with follow-ups
reviewed head 2329706cf (REVIEW.md commit follows it)

# B529 autofill-sweep-legs: review (Sonnet, medium)

## Findings (all on code 9866de307 unless noted)

1. **Double charge of S.Lv in `ApplySweep` (real bug, fixed).** The leg loop priced each segment against
   `Left`, which is the sim's live `SlvAvail` and had already been lowered by earlier segments of the same leg, while
   also adding a running `spent`. A second segment was charged twice, both in the affordability test and in the
   stamped checkpoint `SlvAvail`. Result: legs with 2+ move segments were cut short, or refused, although the
   levels were held.
2. **Affordable-prefix stranded the greedy target (design flaw, fixed).** PlanSweep prices a leg in segments; the
   game's unsplit walk can be cheaper (a travelled leg of 8 links is 2 levels unsplit but 1 + 2 split). When the
   sweep total exceeded the levels held, the old code played a prefix and `PlanSweep` returned a "Needs N S.Lv"
   refusal that `ApplySweep` treated as a hard stop. With 2 held it lit nothing at all (test fails on the old code:
   0 lights). Now: a "Needs" refusal keeps its stops; if the whole leg costs more than held and the unsplit walk
   fits, the unsplit walk is played (the B508 leg), so the target the greedy chose is reached; any other refusal
   drops the sweep stops and plays the unsplit walk.
3. **"Every node Move & Sweep would take"** holds for the cases checked: PlanSweep never crosses locks (the fill
   splits the leg at a mandatory lock and uses the key by B508's held >= locks rule); a leg ending on a lit node
   is a no-op sweep (no spend); lights are only applied when the sphere is still in stock and the node is still
   dark in the sim; S.Lv is only spent on move segments PlanSweep itself plans. The census (below) shows 0 left on the
   route on saves 27 and 109 (7 + 5 members). A character whose stand is not on the route is not a case: the leg
   starts at the character's node.
4. **Checkpoint guard** (driver, unchanged): `StartSweep` refuses a plan unless checkpoints == ops + 1; every move is
   re-stamped against the game's real price before Yes; any difference stops with "Grid changed during Auto-fill"
   and nothing further is played. New test checks checkpoints == ops + 1 on a keyed route.
5. **Plan time.** Planning runs in `Task.Run` (`SphereGridView.PreviewAutoFill`), so it never blocks a frame; only
   `CopyBoard` (fast) runs on the UI thread. Measured: save 109 census, slowest plan 18.6 ms (first plan, warm-up;
   the rest 1.3-2.5 ms); live auto-fill on save 27 before my fix 29.6 ms, after 34.1 ms (x-boss, loaded box).
   Not a hitch the player feels; no change needed.
6. **Keyed route** was unproven: added `AutoFillKeyedRouteTakesTheBranchBeforeTheLockAndKeepsCheckpointsInStep`
   (Lv.2 lock, one key; branch gain before the lock, cluster after it, key used once, 0 left on route,
   checkpoints == ops + 1, live board untouched). Passes.

## Fixes (commits)

- 4e64865fb: `ApplySweep` prices against the levels held at the leg's start; unsplit walk when the sweep costs more;
  new test `AutoFillFallsBackToTheUnsplitWalkWhenTheSweepLegCostsMore` (red on 9866de307: 0 lights; green after).
- a5737bf59: keyed-route test.
- 2329706cf: owner check 456, added by the lead: halting a run with Stop or Esc toasts "Stopped", not "Cancelled"
  (`SphereGridView.HandleEscape`; the driver's "Cancelled by player input" notice, which also reaches the toast,
  now says "Stopped by player input"). Closing the Auto-fill preview is unchanged. Test
  `HaltingARunWithEscapeOrStopToastsStoppedNotCancelled` starts a sweep, halts it through `HandleEscape` (the Stop button
  calls the same), asserts the toast text. Red before: `Expected: "Stopped" But was: "Cancelled"`; green after.
  Other "Cancelled" text on the run path: none; the driver's "Move cancelled" is a finished move the player declined, not a halt, so it stays.
- (merge f5d40cda1: ffxu-dev merged in, no conflicts.)

## Checks

- `python3 -I tools/check-test-filter.py "SphereGridUpgrade"`: ok.
- EditMode "SphereGrid|SphereGridView|SphereGridUpgrade|SphereStock|QuitCodes|SelfTestRetapGuard|FloatSortGuard|
  AllocationWindowsRuleTests|UiOrderTests" after fix 1: **175/175** (rev-test4.log); the new keyed test alone 1/1.
  The test list run before the fix was 174/175 (the new fallback test red, as intended).
- Live x-boss hidden, save 27, `--selftest-sphere-grid=autofill`, built from 4e64865fb: PASS, activated 10/10,
  spent 13/13, stock ok, end node = plan, moves 7, lights 10, 44.0 s, preview `leftOnRoute=0`.
- Census save 109 (7 members): totalLeftOnRoute=0, 26 lights, slowest plan 18.6 ms.
- After the Stopped fix: EditMode `SphereGridViewTests|SphereGridUpgradeTests` (check-test-filter ok) **110/110**
  (stop-red.log red, stop-green.log green).
- `tools/unity.sh check` was not rerun separately: the filtered test run and the player build both compiled clean.
- Not done: separate preview-text vs. run comparison for save 109 (auto-fill run only on save 27; the
  "13 of 13 S.Lv" figure matches `spent=13/13` and the 10 lights).

## Implementer quality (muse-ember lane)

Good: red-first test, the census helper and the live self-test mode; kept B508's greedy and key rules; clear
reports with log names; honest "not verified" list (keys=0).
Bad: missed the double charge of S.Lv (two reads of the same running total); did not test the case the fallback was
written for (full sweep dearer than the unsplit walk), so the first two lines of the fallback were dead in practice;
a 29.6 ms plan time reported with no baseline.

## Follow-ups

- Run auto-fill live on a save that has key spheres (keys=0 on 27 and 109) when the owner has one.
- Census still covers saves 27 and 109 only (not all 110 saves).
- `PlanSweep` returning "Needs N S.Lv" is matched by text prefix; a typed refusal would be sturdier.

## Owner check

Open the Sphere Grid for a character with many S.Lv and spare spheres, press auto-fill, and look at the preview:
the route should now take the side gains it walks past. Run it, then press auto-fill again: nothing reachable on or
beside the walked route should still be dark while spheres of the right kind remain. Try a character with only a
few S.Lv: it should walk to its chosen cluster and light it, not stop at the first stop.
