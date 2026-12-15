# B447 seymour-pyreflies: Seymour's death on Gagazet releases a flood of Remastered pyreflies

Owner request, build 202, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0640_mtgz02/` (Gagazet, the cutscene after the Seymour Flux fight): "when seymour dies on gagazet
   after boss fight, we should release a whole bunch of remastered pyreflies"

## What is known

- Remastered pyreflies: R1b pyreflies, B79 intro-pyreflies, B109 pyrefly-count, B210 pyre-gpu
  (`Runtime/Effects/Remaster/PyreSmoke*.cs`). B428 does boss deaths in battle; this one is a cutscene.

## Do

1. Find the cutscene's own fade or pyrefly effect for Seymour and drive a large PyreSmoke burst from it, bound to his
   body as he fades. Make it data-driven, so other cutscene deaths (Seymour's earlier ones, Yunalesca) can be added as
   a table row.
2. Classic is untouched. Cost within the B210 budget.
3. A test that fails first for the table lookup.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PyreSmoke|Pyrefl|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- A 60 fps clip with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/seymour-pyreflies`, developer saves only. GPU cost.

Runner: Opus high (needs clips).
