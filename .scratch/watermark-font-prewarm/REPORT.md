ready 5b681bb65

# Lane B494 watermark-font-prewarm

**Changed.** `ModFontRegistry` warms watermark font assets (API and counters; a character the asset cannot take is
remembered). `ModHudView` adds a few characters a frame from a watermark's declaration (as declared, both cases,
digits; 0.75 ms a frame), then draws the label once unseen on a quiet frame (`WatermarkPrepareGate`); the first real
draw takes that label. The hitch line reads each frame's own numbers. `--no-watermark-prepare` is the A/B switch.
No Lua change: mods only declare the watermark.

**Cause.** Two first uses on the frame the word was placed on: the font's glyphs (smaller) and the label's first
layout and blurred draw (larger). B491's recorders ran 5 frames late, so its "4th frame" was that frame.

**Checks.** `tools/unity.sh check`: "FFXU compile ok". `python3 -I tools/check-test-filter.py "<brief filter>"`: ok.
`tools/unity.sh test EditMode "<brief filter>"`: 108/111 red, 112/112; 1/3 red, 114/114; 1 failed red
(`WatermarkPrepareWaitsForQuietFramesButNotForever`), 115/115 on b7bf0bed4 and on the merged tree (8be4d5098;
one docs commit follows). Tests:
`BossBarsHitchLineTests` (2), five in `BossBarsApi14Tests`.

**Live**, x-boss headless. Frame P (the word placed): main work ms / managed B.
- before 7cf94d27a, 3 runs: 20.4, 22.1, 22.6 / 143080, 137048, 143080
- font warmed only, 2 runs: 18.0, 18.0 / 101536, 95296
- prepared, 3 runs: 6.6, 14.3, 7.7 / 66928, 131968, 69328 (the watermark's draw: 0.05 ms, 0 B)

Glyphs added by draws: 0. B491's 1st/4th/8th frame: P-4/P-1/P+3 for work, P/P+3/P+7 for bytes. The brief's command;
the last three at `--timeout 300` (shared box; two hit 180).

**Warm-up cost.** 17 characters in 17 slices, 7.5-12.5 ms of glyphs (45.5 ms once, shared box). The preparation's
frame at battle start: 21.0, 26.2, 71.6 ms (HUD's own code 2.3-2.9 ms, 61 KB); without it, the same moment: 35.3,
42.3, 56.9 ms. The gate waited 0 frames.

**Not the watermark's.** A ~64 KB allocation that is not the watermark's (its draw takes 0 B) lands 0 to 8 frames
after the word in all ten runs with per-frame rows; the 4.98 MB lands the frame after it in the two whose rows reach
it. The first visible frame's other ~67 KB come after the watermark's draw.

**In `.scratch/watermark-font-prewarm`:** `tools/` and the evidence logs.

**Follow-ups.** B491 follow-up 2 (the blur's cost); the ~67 KB that are not the watermark's; a first blurred draw
costs some 10 ms wherever it falls: if once a process, one unseen draw at boot.
