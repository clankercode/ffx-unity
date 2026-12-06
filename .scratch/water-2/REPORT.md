ready e3ab772b

# B127 water-2

## What changed
- **Mirror only where the water shows** (one rule, every room): after the opaque pass a 128×72 grid marks cells where
  the view ray meets a level water sheet before the scene; `AsyncGPUReadback`, hysteresis (show at once, hide after 8
  low results), camera cut = shown, 0.25 s fade-in, generation-tagged results (never stale or black). The mirror's
  culling is narrowed to the water's screen rectangle; water-only and sunken parts are left out.
- **Low**: tried a coarser cull (parts <4 px) plus the quarter-size target. Not worth it: an empty mirror
  (`probe-empty-mirror`) already costs 0.69 of the 0.87 ms main-thread call; the second camera's fixed cost dominates.
  **The "Reflection quality" row is gone**; Reflections On/Off is the Water row (Clear / Clear with reflections).
  `--water-quality=low` stays for the gallery.
- README:43 fixed (`slik00`, `lchb18` mirror; confirmed live), plus the gate, flags `--water-vis=off`,
  `--water-census=S`, `--water-low-cull=PX`.
- Self-test: visibility checks (hidden, half hidden, back + fade, scene-hidden at lchb05's game camera).

## Census (x-boss, full turn, 8 s, before → after)
Skipped where hidden: bsil00 650/1277 frames, 0.561 → 0.299 ms/frame; lchb05 350, 0.377 → 0.260; lchb02 19.
No change where the sea fills the turn (ptkl01/02/06/13/16, klyt00, bsil01, mcyt00, maca04, slik00, lchb18).
mtgz06/07: camera below the pools, no mirror either way. bsil05_a, cdsp00_a: battle rooms, not warpable.

## Cost (x-left exclusive, 1861×1024; main work / render / GPU, mean, p99)
- Dock High: before 2.697/4.370, 1.063, 2.872/2.908 → after 2.697/4.351, 1.053, 2.960/3.548 (GPU p95/p99 spikes
  in every option, Classic too). Low after 2.749, GPU 2.971: same as High.
- lchb05 game camera High: before 1.621/3.279, 0.786, 1.925/2.072 → after **1.138/2.782, 0.622, 1.684/2.951**
  (Classic 1.090). Gate off: 1.662.
- lchb05 gallery camera High: 1.622 → 1.639 (water in view).

## Checks
compile ok; EditMode `Water|UserSettings|Options` 71/71; `--selftest-water` PASS ×1/×2/×4 + visibility at dock,
Besaid, lchb05; sweep 7 15 27 3/3 exact; gallery headless check: 0 404s, no black frames.

## Gallery (~/served-html/ffxu/water/)
47 assets replaced (16 dock, 15 Besaid, 16 Luca: stills, 21 60 fps clips, look-classic, 2 cost pages); manifest
rebuilt with the same ids, "Re-taken 2026-12-07" summary; answers untouched; galleries.html line marked.
New pictures: Clear and Clearer now see into the water (dark floor near the dock boardwalk), screen-space finds
the posts, the planar mirror shows the posts' undersides and the ship; Besaid's shore is soft.

Save copy deleted; boxes cleaned.
