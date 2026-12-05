# B67 live-look: report

**Built.** `LiveLook` holds the one Classic/Remastered state. F7 and the Settings › Graphics › Look row set it.
`--look=` pins it: the row shows "(command line)" and F7 does nothing. Pinned Classic builds nothing Remastered.
`ForceClassic` has no readers left; it stays `[Obsolete]` and reads the live state.

**Live vs room load.** Everything switches on the press frame. Nothing waits for a room load: unpinned runs keep
the Remastered parts resident (`Runtime/Look/README.md`).

**Proof** (x-left), mean RGB difference /255:

| save | press vs `--look=classic` | two Remastered runs | Classic vs Remastered |
|---|---|---|---|
| 7 | 0.003 | 0.017 | 4.084 |
| 15 | 0.054 | 0.036 | 4.322 |
| 27 | 0.078 | 0.174 | 0.546 |

The press frame and the second frame after it are identical (0.000). In pinned runs F7 changed nothing.

**Resident cost in Classic** (save 7, `--exclusive`, ~7,500 frames, GPU-others 2.7%), unpinned vs pinned:

| | mean / p99 (ms) |
|---|---|
| main work | 2.96/8.89 vs 3.06/9.15 |
| render thread | 0.733/1.166 vs 0.696/1.114 |
| GPU | 1.859/1.904 vs 1.842/1.889 |

Memory: +18 MB process, +25 MB Unity-allocated.

**Press cost** (20 presses, `--exclusive`): frames over 16 ms of work.

| room | near a press | away from presses |
|---|---|---|
| Besaid | 0 | 2 of 4842 |
| Kilika | 2 | 3 of 4047 (up to 35 ms) |
| campfire | 1 | 7 of 3989 (up to 106 ms) |

**Known item, accepted by the lead.** The first switch to Classic goes over 16 ms on one or two frames: Kilika
17.4/18.3 ms, campfire 20.4 ms. Main-thread time minus named waits on those frames is 2.4–4.1 ms. On frames +3..+5,
frame time reaches 16.5–19.8 ms while the player loop is 3.2–5.4 ms (`--live-look-markers`); the gap is a wait with
no profiler name. An effect warm-up did nothing and was reverted. The 33–106 ms spikes come with no press near, so
they are the scenes' own.

**Wipe.** Designed in `docs/dev-tools.md`, not built.

**Checks.**
- Compile ok.
- EditMode: 1268 tests, 0 failed, 7 skipped.
- Sweep `7 15 27`: 3/3 PASS, exact; means 9.317/6.904/6.669.

**Risks.**
- A future Remastered part built on first use would hitch on its first press.
- R10 falling water must follow F7 (read `LiveLook.Classic` or `Changed`).

**Left in `.scratch/live-look/`:** this report, `proof/` (74 MB pictures), `cost/` and `cost2/` lines, scripts.
