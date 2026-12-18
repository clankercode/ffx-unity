ready 72ee58335

# B523 post-land fix — the worst profile's turn no longer stops the mod for its budget

## Cause (measured, per resume)

Merged `ffxu-dev` (8350a02fb) into this lane at `6f0841192` and reproduced with
`B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast`. The merge itself changed
nothing in the mod path. The overshoot is the lane's own landed Lua, marginal by
design — not a host change:

- Turn 1, first resume: **20,501 steps / 4.09 ms**; turn 2: 17,573. Every later
  walk slice: 3,496 steps. Better than 1 resume in 40 was over the host's
  `ModBudget.FreeSteps` (20,000), the floor past which the 4 ms task clock is
  enforced to the instruction — so on a loaded box the budget stop was a coin toss
  (stopped at load 16 and 50, passed at load 15 at the lane head). Exactly one
  resume per turn crossed it.
- The bundle: the decide's gathering (~17,000 steps by itself — enemy/command
  facts read field-by-field from the host's read-only tables, the 120-rule chest
  scan, the auto-revive `learn`) sharing one resume with the walk's first slice
  of 3 rules (3,496 steps).Yielding before the gathering alone left that resume
  at 20,984 steps (turn 1) — gathering alone is most of it.
- Host diff since the merge base ruled out: `ModBudget.cs`, `ModHost.cs`,
  `ModHost.Api23.cs`, `ModHost.Api31.cs` unchanged; a grep for
  `Charge`/`BeginHost`/`EndHost` over every `Modding/` file `28f0b4eed..HEAD`
  is empty. The ffxu-dev commits in between (B538 fold 93553c87c/dd804a4af,
  B547 `EncounterMapTracker` c6b1a5d3b/ecc21c720, Api17 destinations dfc98d31f,
  Api27 fold-remember) add window/host-frame logic the harness never ticks.
  No commit made a host call more expensive; the lane's Lua always sat ~500
  steps over the floor on turn 1.

## Fix (Lua layer, commit 72ee58335; no budget raised, no test loosened, profile unchanged)

1. `main.lua` `release_turn`: yield before the gathering, so the facts are the
   turn's setup on their own resume and never share one with the walk's first
   slice.
2. `lib/rules.lua` `decide_inner`: slice the gathering at `<pause>` checkpoints
   — before `command_maps`, before the `ctx` table, before the auto-revive
   `learn` — same nil-return semantics as a walk slice.
3. `lib/rules.lua` `chest_guard_enabled`: cache keyed by the rules table plus a
   fingerprint of every rule's `when`/`enabled`/`target` (the three fields the
   scan reads), so in-place editor edits invalidate and a 120-rule profile pays
   the scan once per distinct text, not once per turn.
4. `lib/rules.lua` `find_command`: with the turn's command maps supplied, a map
   miss is definitive (the maps hold usable commands only, exactly what the
   scan matches) — return it instead of rescanning all 40 commands,
   lower-casing every name, for a command that is not there. Callers without
   maps keep the scan.
5. `DECIDE_A_SLICE` 3 → 1: the whole-turn 50 ms clock. A 3-rule slice cost
   3,496 steps but ~0.8 ms of wall under load (host table reads are native
   calls, not instructions); forty of them took the worst turn to 54.7–126 ms
   across loaded reruns even after the budget stop was gone. One rule per
   resume (1,176 steps) brings the whole decision back under the clock; a
   deciding walk still ends on its first match.

## After (measured)

- Worst resume: **20,501 → 9,456 steps** (turn 2: 17,573 → 7,761); gathering
  chunks 9,456 / 3,971 / 3,224 / 5,115; walk slices 1,176. Budget stop gone —
  no resume passes the free floor, so no loaded box can stop the mod mid-turn
  for time; the stop stayed gone in a 558-test run at load 24 (worst single
  resume 20.8 ms of wall under that load, still under the floor).
- `B523WorstProfile...`: 36.5 ms at load 10, 40.5 ms in the final filter run.
  (Residual variance note: at load ~16 with three other Unity holders the same
  turn measured 54.7 ms once with slice-3 — the 50 ms assert is a wall clock on
  a shared box; slice-1 is what brings it under. The load-independent pins —
  steps and budget stop — hold in every run.)
- Default profile review test: worst resume 13,519 → 6,790 steps, picks
  unchanged (t1 2/12368@20, t4 auto-revive still first-slice).

## Test added (red first)

`B523PostlandWorstProfileResumesAreMeasured`
(`SmartAutobattle2ReviewBudgetTests.cs`): two worst-profile turns on the big
battle, logging every resume's steps and ms; asserts the mod survives, no
budget stop, worst resume under `FreeSteps`. Red before (20,501 > 20,000),
green after.

## Checks (on commit 72ee58335's tree, load 10–24)

- `tools/unity.sh check` — compile ok, exit 0.
- `tools/unity.sh test EditMode 'SmartAutobattle|Modding|LuaApi|ModWindows|CaptureFloat|AbilitiesUnlearn|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard'`
  — **558 total, 557 passed, 0 failed, 1 skipped** (final2 run; the earlier
  slice-3 run of the same filter failed only the 50 ms wall assert, since
  fixed by slice-1 above).
- `python3 -I tools/check-test-filter.py "<same filter>"` — ok, selects the
  new test's class.
- `python3 -I tools/check-privacy.py` — clean. Settings/Packages restored
  before each commit.
