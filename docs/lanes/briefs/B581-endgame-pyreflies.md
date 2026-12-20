# B581 endgame-pyreflies: more pyreflies for big aeon deaths, clean close-ups

Owner reports, build 270, Remastered, Sin · Dream's End. Read only their text, screenshots, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20y/reports/2026-12-20_1653_sins06/`: "when jechty dies, he's a big aeon but only like 10
   pyreflies get released. let's make that more like 100 or 200."
2. `.scratch/owner-2026-12-20y/reports/2026-12-20_1714_sins06/` (cutscene, Seymour/Maester close-up): "the closeups of
   pyreflies has them going a bit jank/buggy. works fine from a distance just some up close ones". Screenshot: the
   whole frame washed white-grey with lens-flare streaks.

## What is known

- R1b pyreflies, B79 intro-pyreflies, B109 pyrefly-count (count by radius), B202 smoke-cost, B210 pyre-gpu,
  B447 seymour-pyreflies. Count follows the body's radius; Braska's Final Aeon is huge but got ~10, so the count rule
  misses this case (a cutscene death, or a model whose radius we read small).
- Close-ups: a pyrefly near the camera covering the screen (no near fade, or bloom/flare scaling with size).

## Do

1. Fix the count rule so large bodies (aeons, bosses, cutscene deaths) release 100-200, from the body's real size;
   census the big bosses. Cost check for 200.
2. Near-camera rule: pyreflies fade and shrink their glow as they approach the near plane, never washing the frame;
   test with a camera inside the swarm.
3. 60 fps clips before/after (x-left) of both scenes, developer saves.

## Checks

`tools/unity.sh check`; filtered EditMode (`PyreSmoke|Pyrefly`) with `tools/check-test-filter.py`; cost before/after
(main, GPU, mean and p95/p99); `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/endgame-pyreflies`; sweep `7 15 27`.
