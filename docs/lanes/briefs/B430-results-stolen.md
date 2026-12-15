# B430 results-stolen: the battle results list what was stolen, under its own STOLEN heading

Owner answer, 2026-12-16, to the note in owner check 370 (B402 battle-ui-polish): after a steal the results screen
still opens and reads "No items", because the game puts stolen items straight into the bag, not into the spoils.
Owner: "Yeah we can list them under a 'STOLEN' subheading or something. should look nice and be obvious that it
wasn't a drop."

## What is known

- B402 (a8d93bca7) made empty results skip (`EmptyResultsSkip`, `IsEmpty`): it watches the inventory and gil from the
  battle's start, so a steal or Mug counts as "gained" and the screen shows, but the screen lists nothing for it.
  See `.scratch/battle-ui-polish/REPORT.md` (steal-then-flee runs, devsave 82 `--battle=6,0,0`
  `--battle-ui-command=Steal --battle-ui-then-flee`) and `REVIEW.md`.
- Review follow-up: a steal of an item already held at 99 doesn't raise the count, so `Gained` stays false and the
  screen is skipped though the game said "Stole X!". Counting steals from the inventory is the wrong source.
- Results screens: B50 results-glass, B107 drops-3d (3D spoil models, tray), B121 spoils-classic, B360 results-gear.
- B411 auto-battle-results (pending) also changes when results show; keep one skip seam (`EmptyResultsSkip`).

## Do

1. Record each steal and Mug from the game's own event (the battle's steal/Mug result: item id and count, gil for
   Mug/Steal Gil, which character stole it), not from inventory deltas. Find where the game sets the "Stole X!"
   text or adds the item; `upstream/ffx-rust` (read-only) may name it.
2. The results screen gets a **STOLEN** section, apart from the drops: a clear heading, each item with its count
   and the thief's portrait or name, styled so it can't be read as a drop (own accent colour/icon, not in the 3D
   spoil tray). Both looks. Stolen gil (Mug, Steal Gil) is listed here too, not added to the gil won.
3. `IsEmpty` uses the recorded steals: a battle with only a steal shows the results (with only STOLEN filled);
   the 99-count steal now shows too. Results with nothing at all still skip.
4. Tests that fail first: steal-only results not empty; 99-count steal recorded; STOLEN rows apart from drops;
   Mug gil separate from won gil.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Results|Spoil|EmptyResults|Steal|BattleUi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-stolen`, developer saves only: steal-then-flee and
  steal-then-win (devsave 82 as B402 did), a Mug if a developer save has it; pictures of the results in both looks
  at 16:9 85% and 150%; list still paths for the lead.

Runner: glm54 (the lead views the pictures).
