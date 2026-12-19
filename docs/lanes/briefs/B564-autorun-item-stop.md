# B564 autorun-item-stop: Auto-run Until an item count is reached

BACKLOG "B524 auto-run-until": the owner's request (build 231, Sanubia Desert West) for a third Auto-run Until
condition beside None and Captured all: **stop when an item's count reaches a threshold** (farming drops until stocks
are full). B524 left it for a separate ticket.

## Read first

- BACKLOG entries B524, B553 (auto-run pauses for battles); `StreamingAssets/mods/smart-autobattle/lib/autorun.lua`
  and its UI; the mod API docs for inventory reads and events.

## Do

1. A third Auto-run Until row "Item count" with an item picker (from the items the party has or can get; searchable
   list) and a threshold control (+/-, typed number; default 99).
2. Stop when the count reaches the threshold: check on the inventory-changed event if one exists, else after each
   battle's loot (`battle_end`), never per frame. Stop toast names the item and count. Works with B553's battle pause.
3. Save the choice in the mod's settings like the other rows.
4. Tests: rule tests for the stop condition (below, at, above, item missing); a Lua/EditMode test that the row saves
   and restores; zero per-update allocation while running.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<smart-autobattle / autorun / Modding test classes you touch>"`
  with `tools/check-test-filter.py`. Live hidden on x-boss with a developer save in a battle area (devsave with
  encounters): auto-run until an item count stops it.
- Live runs: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/autorun-item-stop`.

## When done

`.scratch/autorun-item-stop/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
