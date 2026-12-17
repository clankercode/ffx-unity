ready e12984140

B491 boss-bars-nits: four commits, one per item; ffxu-dev merged.

**Changed**
1. c6b635b60 warm-up: `UiFilterShaderWarmup` warms every pass type of Hidden/UIR/GaussianBlur and Hidden/UIR/ColorEffect. Boot: `ffx ui: UI filter shaders Hidden/UIR/GaussianBlur warmed, Hidden/UIR/ColorEffect warmed (30 variants, 1.3 ms); warmed with no keywords (...)`.
2. 39d063b79 pad: `WatermarkBox` grows the word's box by `WatermarkBoxPad` (ring + shadow, 21 px a side at 54 px text); the word stays put.
3. f0c74ed10 Cinzel pin: `CinzelFontTests` reads the font's `hmtx`; other bundled fonts differ on 25-26 of 26 capitals.
4. d11b2bd5a plate names: seven plates at 720p and 1080p; 120 updates of fit, draw and `FollowPlateWidth`: 0 B.

**Tests**
- Red first: the brief's filter before any fix, 73 run, 67 passed, 6 failed (pad, Cinzel pin, plate setup). Item 4 with a planted allocation: 72,960 B.
- Final tree (ffxu-dev merged): check compile ok; test-filter check ok; EditMode, brief's filter plus `UiFilterShaders`: 76 run, 76 passed, 0 failed (`unity-EditMode.mFfcsFYP.xml`).

**First-use hitch: measured, not removed** (headless x-boss, devsave 100, battle 72; 2 runs without, 4 with)
- 1st frame interval: 18.5 and 19.6 ms without; 18.7, 18.9, 33.2 ms with.
- 1st frame main work: 6.2-6.6 ms with (not logged without).
- 4th frame main work: 18.5, 19.3 ms without; 18.2, 18.8, 32.9 ms with.
- Settled hold, main work: median 4.4-4.7 ms without; mean 5.10, p95 8.80, p99 9.48 ms with.

So the spike is not these shaders' no-keyword variants. The instrumented run shows 207 KB allocated on the 1st frame, 4.98 MB on the 8th, at most 1.6 ms on the render thread and 1.5 ms GPU there; the collection counter reads 0 in this player.

**Owner check**: at a boss's final form the FINAL FORM glow should fade out on all four sides and show no straight cut. Stills (not read by me): `.scratch/boss-bars-nits/shots/before1-p3.png` and `after1-p3.png`.

**Lua**: nothing exposed (engine-side work).

**Follow-ups**
- Profile the watermark's first frames in a development player (the 207 KB and 4.98 MB allocations, the 4th frame's 18-33 ms), then keep or drop the warm-up (1.1-13.6 ms at boot, no measured gain).
- Shader keyword variants cannot be listed at run time.
- Following plates are not placed by the EditMode harness; their fit is tested directly.
- The blur's cost while the watermark shows is not measured.

**Left in `.scratch/boss-bars-nits`**: shots, logs, XMLs, `tools/`. Run folders cleaned on both boxes.
