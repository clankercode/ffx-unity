# Developer tools

- **-** toggles the compact FPS HUD (top left: FPS over the last 0.5 s and a 240-frame graph); on by default in dev builds, off in release; `--fps`/`--no-fps` override it for one run, and F9 hides it.
- **F9** toggles display frame timings: the last 240 samples, FPS, mean, p50, p99, and worst. The line chart has guides at 6.25 ms (160 fps) and 10 ms (100 fps). The chart clips at 16.7 ms; the numbers do not.
- **Shift+F12** toggles compact field/battle state. **F12** opens the developer panel. It captures game input while open and provides actor and snapshot views, developer-save and battle requests, and native speed. Hold and Next lock or refresh the view only: they do not stop or single-step the native game.

## Benchmarks

Build a Linux player (`FFXU_UNITY_SOURCE=head tools/unity.sh build linux64`) and set `FFXU_GUI_ISOLATION` to the directory of the `isolating-gui-runs` skill. Then:

```sh
tools/bench.sh besaid
tools/bench.sh besaid-walk luca battle
```

The runner uses a private 1920×1080 KWin session, Vulkan and a private data directory. It refuses software-rendered and wrong-resolution results. On a machine with a dedicated Agent desktop, `FFXU_BENCH_AGENT=1` permits fallback to that desktop. Do not run it on a desktop that lacks the dedicated Agent desktop. Set `FFXU_PLAYER_DIR` to use a different build root.

Standalone options: `--bench=besaid|besaid-walk|luca|battle` and optionally `--bench-json=PATH`. A ready scene settles for 4 seconds, then records a 10-second VSync-off, uncapped window. JSON under `.scratch/b5/bench/` contains wall frame timing, budget misses, GC counts and available Unity counters. `-1` means the counter was unavailable, not that its cost was zero.

## Developer-save sweep

See [the reference oracle](reference-oracle.md) for the required Classic map-only manifest and images. With the Linux build ready:

```sh
tools/sweep.sh 7 22
tools/sweep.sh all
```

The sweep runs once per save, serially in CPU-rendered Xvfb. The local Markdown and JSON reports (`.scratch/sweep/`) distinguish successful captures from exact map/update matches. Mean difference is a diagnostic, not a PASS threshold; compare exact matches first. Missing images and timed-out games are reported, not silently skipped. Use `--timeout SECONDS` to change the per-player deadline.

## Manual save round trip

Run two player processes sequentially under `timeout` in private GUI isolation. For both, set `FFX_NO_STEAM=1` and use the same explicit `--data-dir` below `.scratch` (empty before the first run). With private Xvfb pass `--assume-focus`; without a window manager the native input device may not acquire focus. Run `--selftest-saves` first to write a manual Besaid save, then `--selftest-saves=load` to check loading that save from the title menu. Keep the resulting private test folder out of git.
