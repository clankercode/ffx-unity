ready 0dcf22793

# B492 message-mark-nits: report

B461's follow-ups 3, 7 and 9, one commit each, merged with ffxu-dev.

## What changed
1. `4da33e15a`: the next-page mark's fade counts its own seconds from the frame it showed (per window), coming in
   from its 20% floor; a page turn does not restart it. The baked mark texture of each window is released by
   `MessageView.Dispose` (`Ui.OnDestroy`).
2. `7083ee9e7`: `BattleEndView`'s frame ring is written only while the new static `BattleEndView.LogFrames` is on;
   `GearExchangeSelfTest`, its one reader, turns it on in `Awake` and off in `Finish`.
3. `41c46a899`, `0dcf22793`: `tools/check-test-filter.py "FILTER"` lists the test classes that gained lines since
   `ffxu-dev` and exits 1 when the filter leaves any out. Its test
   (`tools/tests/test_check_test_filter.py`): 16 of 16.

## Evidence
- Red first: 53 run, 49 passed, 4 failed (three new tests and the 120-character guard on a stub comment).
- Green: 53 of 53; brief's filter, merged tree: 277 of 277. Whole EditMode suite: 5822 run, 5781 passed, 0 failed,
  41 skipped. Compile: `FFXU compile ok`.
- The check on this branch (filter rules measured in the editor; `docs/dev-tools.md`): the brief's filter plus
  `SelfTestRetapGuard` gives `selects all 2`; without `MessagePages` it gives
  `leaves out 1 of 2: FFXU.Tests.MessagePagesTests` (exit 1).
- Live on x-boss (player from `0dcf22793`): `--selftest-gear-exchange --devsave=79 --battle=17,0,1` printed `PASS`,
  412 panel frames logged, 0.0 px of change.

## Ring cost (item 2)
- Before: 44.4-45.1 ns alone (three style reads, four float stores; EditMode, Mono editor). Whole results tick:
  median 1.5 us on and off. 0 B allocated.
- After: one predicted branch, no reads or stores. No player cost run: 45 ns is below what one resolves.

## Owner check
Nothing to confirm. A message's next-page mark always eases in from faint to full (0.7 s) when it appears; before,
one that appeared mid-cycle popped in half faded. "Fade in from 0" was read as phase 0 of the cycle, the mark's 20%
floor: it never vanishes. A clip would show it faintest in its first frames. Results panel: unchanged.

## Follow-ups
- Wire the check into the lane PROMPT, RULES and the land batch (RULES is the lead's).
- It fails when any changed test class is left out: stricter than the brief's "selects none".
- Known limits: base-class tests count only when the base changed; a `partial` class only by its test-holding parts.
- Boxes clean; evidence in `.scratch/message-mark-nits`.
