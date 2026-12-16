ready 6eabaeb7a

# B423 flicker-at-speed

## What changed
- Cause: B331's held-particle key set (cap 512, never pruned) filled in about 1 s at ×3. After that, new particles of held
  lights (owner 0) ran on the game's clock. Speed switches cleared the set, which is why ×1 and back helped briefly.
- Fix (588ee0516, `EffectDrawView.AtOne.cs`): a per-room box per (ppp program, effect), learnt from owned draws at every
  speed (0 B once known). An unowned draw goes to the nearest box for its program. Only a room change clears the map,
  and a newly found light keeps the old holds.
- `--room-anim-atone-log` logs the held draws each second. The self-test fails on any held draw left at game speed
  (docs/dev-tools.md).

## Tests
- Fails first: 3 total, 1 pass, 2 fail (the two new tests). After the fix: 68/68. After merging ffxu-dev: compile ok, 68/68.
- Sweep `7 15 27`: 3/3 PASS, exact; worst mean diff 9.37/255.

## Live (devsave 93 warped, Remastered)
- mtgz07, ×1 then ×3, 60 s: 27 places held, 0 draws at game speed. Glow period ~1.83 s at ×1 and ×3; off at ×3: 0.60 s.
- ×1 then ×3, 0 leaks, PASS: bsyt04 Classic braziers, bvyt09, guad03, bjyt07.
- Pictures read: x1-mtgz07-on, x3-mtgz07-on, x3-mtgz07-off; glows look normal.

## Cost (x-left exclusive, mtgz07 ×3)
- Main work mean/p95/p99: base 3.374/5.636/7.184 ms, fix 3.361/5.365/7.287 ms.
- GPU: base 2.721 ms, fix 2.696 ms.
- `fx.flicker`: base 0.0159 ms, fix 0.0204 ms (+0.005 ms, from `LearnPlaces`).
- GC: base 1.21 KB/frame, fix 0.73 KB/frame.

## Follow-ups
- Single-frame bright pops at ×3 when each kept state arrives are pre-existing: base ~186 per 30 s, fix ~130, off 18 per
  60 s. They are not from unowned draws.
- The period estimator reads 3.0 s in some 10 s windows. That is the 3 s playhead rhythm; per-cell periods stay at 1.83 s.

## Owner check
Gagazet cave (mtgz07), Always 1x on: play at ×3 for a minute and switch ×1/×3 a few times. The crystal lights keep their
slow ~2 s glow and never turn into fast flicker. The Besaid temple and Classic braziers also keep their ×1 pace at ×3.
