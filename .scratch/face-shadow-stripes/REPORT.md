ready 0f6b57adc

## B513 — Remastered face stripes

URP's SSAO interleaved gradient aliases into a 9.69-pixel diagonal. Its predicted frequency
(0.09025, −0.05010 cycles/pixel) matched the reported cheek (0.0905, −0.0500).
The picture probe failed on build 229 Remastered (.2383/255; Classic .0134; limit .12).

On held Besaid Tidus, Vulkan, the stock amplitude stayed .2134 with directional shadows off,
either bias raised from .14 to 1, resolution halved to 1024, or blobs disabled (already inactive).
Hover outlines were disabled; enabling click-to-move separately gave .2106. Only disabling SSAO
removed the pattern (.0601).

StableSSAO changes only tap phases for every receiver. Every sliding 4×4 window covers 16 phases,
rotated per tap, never per frame. URP retains its radii, estimator, filters and composite.
No shadow tweaks or Lua surface. Recheck `PickSamplePoint` and pass indices on URP upgrades.

![Tidus cheek ×3, stock .2134 versus fixed .0617; AO residual amplified ×35](cheek-3x.png)

`pairs.png`, `noiseFinal.png`: Tidus OpenGL .1667→.0556; Vulkan Yuna .2190→.0481,
Lulu control .0446→.0355. Vulkan cheek high-pass SD excluding borders .4499→.2411.
Separate launches differed by one update; each ablation held its pose. `ground.png`: no visible
foot gap, mean foot AO darkening 14.19→14.36; directional face shadow p95 15.93→15.34.
`deck.png`: ssbt01 OpenGL **Classic .0136, fixed Remastered .0387**, not before/after.
Developer save 106, `--md-jump=200,0`, model-detail camera; owner to recheck the exact cinematic.

`held.mp4` (Vulkan, save 7): 120 consecutive renders at paused update 66, AO active, no skips
or refusals. `held/clip/frames.csv`: 60 fps cap, 58.37 measured (16.6 ms median), encoded at 60.
`shimmer.log`: no detectable shimmer; maximum cheek luma change zero across source JPEGs.
Discarded the contended 11 fps attempt and raw frames.

Exclusive x-left Besaid Vulkan, 1861×1024 RX 5700 XT, 10 s, other GPU clients 0.5% mean.
Before→after ms (mean/p95/p99), effectively flat:

- Main work excluding waits 4.12/6.50/7.32→4.12/6.53/7.52
- Render 1.20/1.69/1.97→1.16/1.67/1.94
- GPU 3.30/4.90/5.73→3.27/4.92/5.65

`tools/unity.sh check` and `build linux64` passed. `python3 -I tools/check-test-filter.py "$filter"` covered 1/1.
`tools/unity.sh test EditMode "$filter"`: material guard failed first, then 130/130 passed;
unfiltered 5,801 passed, 41 skipped, zero failures. `tools/xleft.sh --host x-left sweep 7 15 27`:
3/3 exact checkpoints, median/worst RGB 6.889/9.179.

Lane scratch retains commands.txt, filter, diagnostic patches, analysis scripts, measured PNGs,
metrics-final, controls, test, player and cost logs for reproduction. Both run folders cleaned.
