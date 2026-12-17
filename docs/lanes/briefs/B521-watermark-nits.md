# B521 watermark-nits: B494 watermark-font-prewarm review follow-ups (code only)

Source: B494 review `/data/projects/ffx-unity-wt/watermark-font-prewarm/.scratch/watermark-font-prewarm/REVIEW.md`
("Follow-ups (not fixed here)" 1-7). Item 8 (the blur's first draw) is not this lane.

## Do (test-first, one commit per item)

1. **Re-attach test:** split the player's private `Attach()` into "find the root" and "build the layers" so an EditMode
   test can re-attach and check the prepared labels come back.
2. **A counting watermark gets a prepared label too:** its own label is still made on its first visible frame. Prepare
   it like the others (its digits are already warm).
3. **Diagnostics off in the player:** the probes and the ~600-character per-watermark log lines run always. Keep them
   behind a flag (`--watermark-probe` or the existing debug switch), off by default; zero cost when off.
4. **Prepare where it's drawn:** preparation places the label at `x` (`ModHudView.WatermarkWarm.cs` ~l.224), the real
   draw at `drawX` (`ModHudView.cs` `PlaceLabel`). Use the same position so the first real draw doesn't move it.
5. **The gate's patience:** a word that asks on and off in a game that never has three quiet frames waits forever.
   Give it a cap (frames since first ask), with a test.
6. **End the warm scan:** a per-text "warm" flag so the per-character table lookup stops once a text is warm.
7. Remove the unused `_probe` field (`ModHudView.WatermarkWarm.cs:94`).

Allocation rules hold: no per-frame allocation (AllocationWindowsRuleTests).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "ModHud|Watermark|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (check-test-filter first).
- One live x-boss hidden run of the watermark self-test the B494 lane used (see its REPORT), developer saves only.
