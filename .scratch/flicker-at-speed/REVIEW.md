land with follow-ups
reviewed head 9f4dab59b

# B423 flicker-at-speed: review (Opus, medium)

## Findings

The cause and the fix match the brief and the report. B331's held-key set (512 keys, never pruned) filled up at ×3, and
each speed switch cleared it. The fix replaces it with a box for each pair of ppp program and effect. The room learns
these boxes from owned draws and clears them only on a room change. No blocking defect.

1. Box matching.
   - An unowned draw goes to the nearest box of its program, and a tie goes to the smaller box. A program shared by a
     held light and an effect at game speed (fp7 flares and fp0 bubbles in mtgz07) is therefore split by place. Both
     new tests cover this, owned and unowned, at ×3.
   - Two lights of one program in one effect share a single box that grows to cover both. They stay held because the
     effect is held.
   - Two effects of one program near each other: the nearest box wins. Overlapping boxes go to the smaller one.
   - A spell (`magic-*`) is never a field program, so the flicker rule never holds it. A pyrefly or a script-placed
     effect is left out by `PlacedByMatrix`.
   - An unowned draw whose program has no box stays at game speed, as it did before.
2. Room, battle and switch paths.
   - Room changes go through `FlickerReset`, both by `levelChanged` in `TickCapture` and by the `ClearForNewRoom`
     restore. This covers battles (`/btlmap/` levels), cutscene room changes and load-anywhere into another room.
   - A reload into the same room keeps the boxes. That is right because the effect ids and places are the same.
   - A look switch (F7) or a falls/underwater flip keeps the boxes. `Replaced` is taken again from the next owned draw.
   - A speed switch no longer clears anything, which is the fix.
3. Growth and cost.
   - The map is capped at 4096 places (Prog, Id, Min, Max, Replaced, Next) and cleared on a room change. New ids reuse
     interned strings from `EffectView.IdAt`.
   - The only allocations are `Array.Resize` while a room's pairs are first found, plus the dictionary's own growth.
     There are none per frame once a room is known, which the report's GC figures confirm (1.21 → 0.73 KB/frame).
   - Lookup walks one program's chain. The report measures `fx.flicker` at +0.005 ms.
4. Classic and setting off.
   - `FlickerObserve` returns early when `AlwaysAtOne.On` is false, and `AtOneSkips` needs `_atActive`. With the
     setting off, Build draws everything as the game does.
   - At ×1 the boxes are learnt but nothing is skipped (`_atActive` false).
   - Classic Besaid braziers passed live in the report (bsyt04).

Minor, not fixed:

- `Replaced` is overwritten by each owned draw of the pair. If only some of an effect's draws are taken by a
  Remastered look, which unowned draws are held follows the last owned draw.
- The doc comment for `AtOneHoldForTest` sits above the `_atStarts` field instead of the method (nit).

## Fixes

None. No defect was found that needs a fix with a test that fails first. Drawing is unchanged by the review, so no
sweep or live run was needed (the report has sweep 3/3 exact and the live mtgz07 ×3 run).

## Checks (head 9f4dab59b)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "FlickerLight|LightFlicker|EffectDraw|RoomAnim|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  48/48 passed.
  - The `RealDataIsolation` teardown was inconclusive: the owner's live player (PID 1206887) rewrote `ffx_000`
    during the run. This is not from the lane.

## Follow-ups

- The report's two: single-frame bright pops at ×3 when each kept state arrives (already there before the lane), and
  the period estimator reading the 3 s playhead rhythm in some 10 s windows.
- `Replaced` for each pair follows the last owned draw. Keep it sticky (any held, not replaced) if a partly replaced
  effect ever shows unowned draws at the wrong clock.

## Owner check

Gagazet cave (mtgz07), "Flickering lights at normal speed" on: play at ×3 for a minute and switch ×1/×3 a few times.
The crystal lights keep their slow ~2 s glow and never turn into fast flicker. The Besaid temple and the Classic
braziers also keep their ×1 pace at ×3.
