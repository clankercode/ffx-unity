ready 6eabaeb7a

# B423 flicker-at-speed

## What changed
- Cause: B331 kept the held lights' particle keys in `_atKeys` (cap 512, never pruned). At ×3 it filled in about 1 s, then
  every new particle of a held light (owner 0: born and gone between updates) went to the game's clock. Each speed switch
  and each newly found light cleared it, so ×1 and back "fixed" it for a few seconds.
- Fix (class, `EffectDrawView.AtOne.cs`, 588ee0516): a per-room place map per (ppp program, effect) holds a box of where
  its owned draws were, learnt from every capture at every speed (cap 4096, 0 B once known). An unowned draw goes to the
  effect with the nearest box for its program. Only a room change clears it. A new light joins the hold without
  dropping the old ones.
- `--room-anim-atone-log`: the held draws, logged each second. The self-test fails on any held draw left at game speed.
  Documented in docs/dev-tools.md.

## Tests
- Fails first: 3 total, 1 pass, 2 fail (`HeldLightStaysHeldForEveryParticleAtX3AfterAnX1Hold`,
  `TransientFlareAndANewlyFoundLightDoNotDropTheHold`).
- After the fix: 68/68. Rerun: 68/68. After merging ffxu-dev (6eabaeb7a): `unity.sh check` ok and 68/68.
- Sweep `7 15 27`: 3/3 PASS, exact map/update matches, worst mean 9.37/255.

## Live (x-boss hidden, devsave 93 warped to mtgz07, Remastered)
- mtgz07, ×1 then ×3, 60 s each: 27 of 37 program places held, 0 unowned draws at game speed, 0 leak frames.
  Per-cell glow period is ~1.83 s at both ×1 and ×3. With the setting off it is 0.60 s at ×3.
- Other B331 rooms, ×1 then ×3, all PASS with 0 leaks: bsyt04 Classic (Besaid temple braziers), bvyt09, guad03, bjyt07.
- Pictures (read): x1-mtgz07-on.png, x3-mtgz07-on.png, x3-mtgz07-off.png. The crystal glows look normal in each.

## Cost (x-left exclusive, mtgz07 ×3, 1861×1024)
| run | main work mean/p95/p99 ms | GPU mean ms | fx.flicker ms | GC KB/frame |
|---|---|---|---|---|
| base | 3.374 / 5.636 / 7.184 | 2.721 | 0.0159 | 1.21 |
| fix | 3.361 / 5.365 / 7.287 | 2.696 | 0.0204 | 0.73 |
| off | 3.220 / 4.934 / 5.577 | 2.595 | 0 | 0.48 |

`LearnPlaces` adds about +0.005 ms; the rest is flat.

## Follow-ups
- ×3 bright pops when each kept state arrives are pre-existing and not from unowned draws: about 186 per 30 s on the base
  build and about 130 with the fix (18 per 60 s with the setting off). `fx.atone-frame` p99 is about 3.6 ms on both.
- The room-anim period estimator reads 3.0 s in some 10 s windows. That is the 3 s playhead rhythm (SegmentTicks 90), not
  the light: per-cell periods stay at 1.83 s.

## Owner check
Gagazet trial cave (mtgz07), Always 1x on: play at ×3 for a minute, switching ×1/×3 a few times. The crystal lights keep
their slow ~2 s glow the whole time and never start flickering fast a few seconds after speeding up. At ×3 the Besaid
temple and Classic braziers also stay at their ×1 pace.
