# B529 autofill-sweep-legs — REPORT

Code 9866de307, merge dc5a6056c, on lane/autofill-sweep-legs.

## What changed

Auto-fill now plays each greedy leg with Move & Sweep's forward activation pass
(`PlanSweep` to the same leg target) instead of one unsplit move. The B508 greedy
choice (value per S.Lv, one-hop look-ahead), key rule (held >= locks board-wide),
allow-lists, stop reasons and off-thread planning are unchanged. A leg whose
segment-priced sweep exceeds the levels left is played as its affordable prefix
of segments, falling back to the unsplit walk when no segment fits; every move
is still checkpoint-stamped and re-checked by the driver against the game's
actual price before Yes/No.

Files: `SphereGridAutoFill.cs` (`ApplySweep`, `LegLinks`, `AutoFillLeftOnRoute`
census helper), `SphereGridSelfTest.cs` (census mode + auto-fill leftOnRoute/
planMs logging + after picture), `SphereGridUpgradeTests.cs` (3 B529 tests).

## Why nodes were skipped

B508's search only lit gains on/next to the stands it chose. A leg to a rich
cluster walked in one move past intermediate/branch gains; with levels spent at
the cluster it never came back, though Move & Sweep stops forward-order along
the same route and lights them.

## Tests (red first, then green)

- Red (test-red3.log, exit 8): `AutoFillTakesEveryGainOnOrNextToItsLegs` —
  expected node 7 lit, got lights {4,5,6}.
- Final filter on merged HEAD dc5a6056c: `SphereGrid|SphereGridView|SphereGridUpgrade|SphereStock|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  -> 174/174 passed (test-final.log EXIT 0; .scratch/unity-EditMode.U43aTbmU.xml).
  `tools/unity.sh check` EXIT 0 (check1/check2.log).

## Census (live, x-boss, --selftest-sphere-grid=census)

- Devsave 27: 5 members, 3 planned, 16 lights, **totalLeftOnRoute=0**, slowest plan 19.8 ms. PASS.
- Devsave 109: 7 members, 7 planned, 26 lights, **totalLeftOnRoute=0**, slowest plan 18.5 ms. PASS.

## Live auto-fill (devsave 27, x-boss hidden)

`nodes=828 chr=1 levels=13 gains=10 cost=13 keys=0 stops=7 reason=Levels`;
`leftOnRoute=0 planMs=29.6`; finished PASS: activated 10/10, spent 13/13,
stock ok, end on planned target (log 20261218-010952-1644793.log).

## Plan times

After: census 0.6-19.8 ms per character (first plan per board ~19 ms incl.
warm-up; later plans 0.6-2.1 ms); live auto-fill plan 29.6 ms. Before (B508)
was not re-measured in this lane; no numbers claimed.

## Pictures (lead to look)

- `.scratch/autofill-sweep-legs/auto-27-preview.png` (before)
- `.scratch/autofill-sweep-legs/auto-27-after.png` (after)
- `.scratch/autofill-sweep-legs/census-27-before.png`, `census-109-before.png`

## Not verified / follow-ups

- No live route needed a key (keys=0 both saves) — keyed legs still unproven live.
- Census covers saves 27 and 109 only (all joined members each); not all 110.
- PlanSweep segment pricing can exceed the game's unsplit walk price; the
  affordable-prefix + fallback + checkpoint guard covers it, driver stops cleanly
  on any mismatch.

Left here: this report, 4 pictures, run logs, notes.txt, probe.py (throwaway
greedy simulation that found the reproduction shape).
