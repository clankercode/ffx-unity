review guad-candles: land
reviewed head 5b502ffc

## Findings (no bugs found, no fixes made, no runtime change so no sweep)
1. Merge paths: the 3.0 u stacked-half test existed only in FireRuntime (mirroredHalf loop, partner loop) and
   FireCensusSelfTest. All three now call FireCatalogue.StacksWith (FireCatalogue.cs:441). FireDetector, FireAnchor,
   FireScreenCensus and WeaponFireTracker have no position merge of catalogued entries (grep). OneFirePerEntry is true
   only for Candle, so only candle rooms change (guad06 + bsvr03/bsvr06/bsyt03/bsyt04, whose wicks were never within
   3 u per the lane census). guad03 (TempleBrazier) still merges (test + census).
2. Census doubled 2.5 -> 0.5 u: applies only when both flames are catalogued candle wicks. Two flames on one wick
   (distance ~0) are still caught, and the drawn-count check (drawnMax - expected) is unchanged, so a real double
   would still show in either. Other fires keep 2.5 u. Fine.
3. Cost: 18 candle fires vs 6 torches. Candle recipe has 0 rising sparks (Torch 10), so particle count goes down
   (0 vs 60); 18 fires is under FireDetector.MaxDetected 32. The catalogue pass is per rebuild, not per frame; no new
   allocations in StacksWith (static, by-ref). Per-fire flame quad/light work is 3x in count but each is the
   smaller recipe. Not measured in a player.
4. Tests: the 5 tests call the real FireCatalogue.TryMatch / Rules / StacksWith (the same function the runtime and
   census call); not copies. Gap: no test drives FireRuntime's loop itself (needs a live scene); the census run covers it.

## Checks
- tools/unity.sh check: FFXU compile ok.
- tools/unity.sh test EditMode "Fire|IntroFire|TorchBob|FireCandle": 76/76 passed.
- Lane's sweep 7 15 27 (3/3) and census (only 141 guad06 changed, 6 Torch -> 18 Candle) taken from REPORT.md; not rerun.

## Follow-ups
- Owner check from the REPORT (Great Hall candles, other candle rooms and fireplaces unchanged).
