ready 1ce3cde42

# B564 autorun-item-stop — REPORT

**Built.** Auto-run Until gets a third condition, **Item count**: an item row (name ×held), −/+ and a typed goal, a search line and a picker of every named item (held first with ×count); the choice saves in the mod's settings. The loop stops on `mix_changed` when the count reaches the goal, never per frame; the toast names the item and its count. Mod API 53 adds `ffxu.mix.item_names()`, the sorted item table in one host call: live round 1 stopped the whole mod ("over its 4 ms budget") after 112 single-name calls. The bag is read every update while a mod handles `mix_changed`, so loot is news at once.

**Commands and results.**
- x-left `tools/unity.sh check`: compile ok on the merged tree.
- `tools/unity.sh test EditMode "<filter>"` (local, `check-test-filter.py` ok): 644 / 643 passed / 0 failed / 1 skipped, twice; new `AutoRunItemStopTests` (14), four API pins at 53.
- x-left `build linux64`: ok (first fetch: 1760 s, rc 1; since 34-97 s).
- Live, x-boss, devsave 64, `--selftest-auto-run-until=item`: PASS four times, last on 1ce3cde42: Ability Sphere 34->35, goal 35, `lastEnd=stopped`, status "Stopped: Ability Sphere ×35" (`.scratch/xleft/20261220-034636-1113272.log`).
- Allocation: EditMode `ARunningItemConditionLoopAllocatesNothingPerUpdate` reads 0 B an update; live `--mods-alloc-log` shows 1,473,936 B per 600 frames with the Item rows, the same as B553's `run` mode without them. One-off: the picker's first draw is one 3.58 MB frame.
- Stills, not judged by me: `.scratch/xleft/item_window_rem.png`, `item_stopped_rem.png`, `window_rem.png`.

**Known not to work.** Loot on a results page has EditMode proof only: live, a grant ends the run while the loop walks. A developer-save run has the results skip Off, so a battle's results page waits for the player: round 2 never resumed, and B553's `run` mode on devsave 64 fails the same way; such runs need `--auto-battle-results=on`, and the held run now fails within a minute and says so.

**Decisions.** The bag is polled on the field; the brief's "never per frame" is the check, which runs on `mix_changed` only.

**For the lead.** API 53 is taken. For B566: the first-fetch bug; x-left's editor segfaults in UI-building EditMode tests (no display); `/data` is 97% full. Follow-up: a smaller first draw for the picker.

**Left in `.scratch/`.** Fix and chain scripts, test and run logs (3 MB) and `.scratch/xleft/` logs and stills (5.7 MB): evidence until the lane lands. Run folders on both boxes are cleaned.
