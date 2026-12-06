# B76 fx-capture-cost: report

Lane `lane/fx-capture-cost`. The effects capture's tick went from 3.3-3.4 ms to 1.0 ms of each update frame in
Besaid (both looks), and from 0.60 to 0.28 ms in a battle. The picture is bit-identical: `--fx-verify` found 0
mismatches. The goal was at most half; the result is 30% in Besaid and 47% in the battle.

## Method

The runs used x-left `--exclusive`, 1920×1080 fullscreen, `--mute`, `FFX_NO_STEAM=1` and the bench's 10-second
window.
- **Before:** ffxu-dev d08f798d plus the bench split. These are runs r3 and r4 on a quiet box: CPU 20-27%, other GPU
  work 0.1%. Runs r1 and r2 were at 42-55% CPU, so they were dropped.
- **After:** run r1 and r2 on 5fef9145, and r3 on 3fdc0109 (after merging ffxu-dev). Box CPU was 21-29%.
- **Scenes:** devsave 7 Classic Besaid, Remastered Besaid, and a Remastered battle: `--battle=8,0,4
  --bench-auto-battle`, F4 auto-battle with its spells.
- **Work** is `main_work_minus_present_wait`. Probes are split into update frames and the frames between. All values
  are ms.

## Before/after

| scene | fps | work mean/p95/p99 | update frames mean/p99 | render mean/p99 | GPU mean/p99 | fx tick (update frames) mean/p95/p99 | fx share |
|---|---|---|---|---|---|---|---|
| Classic Besaid before | 265 | 3.52/7.53/8.24 | 7.53/9.38 | 0.71/1.06 | 1.95/1.98 | 3.40/3.87/4.06 | 45% |
| Classic Besaid after | 285 | 3.29/5.16/5.73 | 5.20/6.51 | 0.68/1.09 | 1.95/1.99 | 1.01/1.13/1.28 | 19% |
| Remastered Besaid before | 238 | 3.83/8.15/8.94 | 7.95/9.71 | 0.84/1.28 | 2.87/4.00 | 3.32/3.85/4.02 | 42% |
| Remastered Besaid after | 259 | 3.56/5.80/6.33 | 5.77/7.73 | 0.82/1.24 | 2.66/3.99 | 0.99/1.12/1.23 | 17% |
| Battle before | 325 | 2.82/4.13/4.88 | 4.59/22.87 | 0.69/1.10 | 2.03/2.42 | 0.60/0.74/0.96 | 13% |
| Battle after | 316 | 2.94/4.03/4.88 | 4.47/21.56 | 0.69/1.15 | 2.06/2.44 | 0.28/0.28/0.31 | 6% |

In the battle, fps and work stay within run-to-run noise. The single r3 run gave 325 fps and work 2.83/3.89/4.59.
The battle's update-frame p99 comes from its own spikes, not from the effects.

## Split per step (update frames, mean/p95/p99)

| step | Classic Besaid before → after | Remastered Besaid before → after | Battle before → after |
|---|---|---|---|
| tick | 3.40/3.87/4.06 → 1.01/1.13/1.28 | 3.32/3.85/4.02 → 0.99/1.12/1.23 | 0.60/0.74/0.96 → 0.28/0.28/0.31 |
| read: native | 0.26/0.30/0.34 → 0.26/0.30/0.33 | 0.26/0.30/0.33 → 0.27/0.31/0.34 | 0.05/0.07/0.08 → same |
| read: decode | 0.46/0.52/0.59 → 0.27/0.33/0.36 | 0.46/0.52/0.59 → 0.26/0.32/0.36 | 0.09/0.12/0.15 → 0.06/0.08/0.08 |
| owners | 0.00 → 0.00 | 0.01 → 0.01 | 0.00 → 0.01 |
| blend begin | 0.03/0.04/0.05 → 0.04/0.05/0.06 | 0.03/0.04/0.05 → 0.04/0.05/0.05 | 0.01/0.02/0.02 → same |
| build: primitives | 0.62/0.72/0.74 → 0.03/0.04/0.05 | 0.61/0.72/0.76 → 0.03/0.04/0.04 | 0.10/0.14/0.17 → 0.01 |
| build: material | 0.01/0.02/0.02 → same | 0.01/0.02/0.02 → same | 0.00/0.01/0.01 → same |
| Sanitise | 0.45/0.53/0.55 → 0.00 | 0.44/0.53/0.54 → 0.00 | 0.06/0.09/0.10 → 0.00 |
| blend starts | 1.34/1.59/1.65 → 0.17/0.22/0.25 | 1.29/1.59/1.63 → 0.17/0.21/0.23 | 0.16/0.24/0.28 → 0.02/0.03/0.04 |
| upload | 0.11/0.14/0.15 → 0.12/0.14/0.16 | 0.11/0.13/0.15 → 0.12/0.14/0.15 | 0.03/0.04/0.04 → 0.03/0.04/0.05 |

The always-1x frame (`fx.atone-frame`) costs 0.00 in all three scenes.

## What changed and why

- **Flags once, in the decode** (`EffectDrawView.cs`, `Frame.Decode`). Positions, colours, UVs and indices are now
  block copies. One loop mirrors X and writes a per-vertex flag byte: point in range, colour set. The same loop
  counts the points out of range. Mono doesn't inline `ValidPoint` or `Unset`, and the old code called them once per
  corner in primitives, once per vertex in Sanitise, and twice per vertex in the starts.
- **Primitives read the flags** (`AppendPrimitives` overload). The old overload stays for AtOne and Ui2d.
- **Sanitise is skipped when no point is out of range**, which is the case in every bench scene.
- **The blend's starts read the flags.** The blend keeps the flags of the update it blends from, copied in `Begin`
  before Sanitise, as the old order did. Locals and written-out loops replace the per-vertex calls. The colour-start
  copy in `Upload` is one `MemoryMarshal` block copy.
- **The bench** splits every probe into update frames and frames between. It adds 13 `fx.*` probes, `--battle` for
  the battle scene and `--bench-auto-battle`. These are documented in `docs/dev-tools.md`, under "Lane B76 added".
- **`--fx-verify`** (`EffectDrawView.Verify.cs`) runs the old code beside the new on every live capture and compares
  them bit for bit.

The worker decode wasn't needed to reach the goal, so I didn't build it.

## What's left

About 1.0 ms of each Besaid update frame is left:
- **Native read, 0.27 ms.** `ffxu_effect_draws_with_topology_held` re-encodes the capture on every call
  (`fxglow::encode_with_topology`). This is a **native change**, not made here: cache the encoded bytes per update in
  the plug-in.
- **Decode, 0.26 ms.** It could move to a worker, with the main thread as the fallback.
- **Blend starts, 0.17 ms.**
- **Upload, 0.12 ms.** Options: one interleaved `SetVertexBufferData`, or no upload when the bytes equal the last
  update's.

## Checks

- **`tools/unity.sh check`:** compile ok on the final head, after merging ffxu-dev 8484710e.
- **`tools/unity.sh test` (EditMode):** 0 failed throughout.
  - Final head: 1326 total, 1319 passed, 0 failed, 7 skipped.
  - Earlier merge cebc5ace: 1303 total, 1296 passed, 0 failed, 7 skipped.
- **Byte-for-byte tests** in `FxCaptureCostTests`. Each one checks a fast path against the old code on synthetic
  captures with NaN, out-of-range points and unset colours:
  - decode, clean and odd;
  - primitives;
  - Sanitise;
  - blend starts;
  - a frame filled by hand.
- **`--fx-verify` live:** 0 mismatches.
  - On 5fef9145: Besaid 720 captures / 706 blended starts, battle 720 / 708.
  - On the merged cebc5ace: Classic Besaid 720 / 710, battle 720 / 710.
- **Sweep `tools/xleft.sh sweep 7 15 27`:** 3/3 PASS, exact map and update, means 9.385/6.910/6.667. B71 measured
  9.352/6.912/6.668.
- **`--selftest-effects --devsave=7`:** PASS on x-boss: 30 effect draws, cloth 104 moving.
- **×2/×4 battle with effects** (devsave 7 `--battle=8,0,4`, B71's room-anim battle run, x-boss): PASS, 0 refused
  uploads. Frame-to-frame difference, before vs after:
  - ×2: median 0.497/0.484, max 5.27/5.31. In both, one step is over 4× the median: the camera cut.
  - ×4: median 0.587/0.572, max 0.76/0.83, 0 large steps.
  - No snap and no missing draw. Three frames from each run are in `pics/`.
- **`python3 -I tools/check-privacy.py`:** clean on every commit.

## Left in `.scratch/fx-capture-cost`

- `json/`: every bench JSON, its output and its player log (16 MB).
- `pics/`: 12 battle frames (17 MB).
- The run scripts (`bench-run.sh`, `before*.sh`, `after*.sh`) and their logs.
- The analysis scripts `table.py`, `steps.py`, `summ.py` and `snaps.py`.
- The final check, test, sweep and build logs.

The run folders on x-left and x-boss are cleaned.
