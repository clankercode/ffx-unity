ready 44d0002c

## What shipped
- **Smooth hands by default (Remastered):** Ported B90's load-time Loop subdivision (`subdiv-hands`, cloth submeshes locked, UV seams welded, skin weights blended/sanitized) for all humanoid `c*`/`n*` models in field and battle (`Runtime/Look/ModelDetail/`). Classic keeps original meshes. Runs once per character asset on a worker thread (`Task.Run`) and exposes **Settings › Graphics › "Smooth hands: On / Off"** (default On, live-switchable, `--smooth-hands=on|off`). Fixed asymmetric hand-bone detection (`medianX`/`maxAbsX`) for tucked arms (`c103`).
- **High-detail field models (experimental):** **Settings › Graphics › "High-detail field models (experimental)"** (default Off, live-switchable, `--high-detail-field-models=on|off`). In **field rooms only** (Remastered), swaps `c001`–`c008` to `c101`–`c108` with Burst skeleton retargeting; **battle always uses normal models**, and native cutscene `c10x` models are untouched. Addressed all three B90 breaks:
  1. Cloth: `HighDetailClothDrape` drapes unsimulated single-bone horizontal strips downward (Yuna `c102` earring + 2 obi tassels, Auron `c103` 2 straps; multi-bone braids/scarves and arm sleeves untouched).
  2. Blinking: `ProceduralBlink` drives eyelid bones at framerate-independent wall time for `c101`–`c106` and `c108` (`c107` uses native `txAn`).
  3. `HiddenParts`: `ModelDetailSettings.RemapHiddenPartsMask` remaps `c001→c101` bits 0↔1 and strips incompatible `c003`/`c006`/`c007` toggles.
- **Independent review fixes (`6581707e`):** Fixed mid-flight cancellation leak, 120 fps / pause blink timing, Lulu `c106` blink, `CameraModes` cache key collision with cutscene `c10x`, post-await setting re-read, and pool-key disposal on live toggles.
- **Why C# (not Lua):** Mesh Loop subdivision, Burst skeleton retargeting, cloth vertex draping, and `SkinnedMeshRenderer` lifecycle require engine/Burst access outside Lua's read-only UI sandbox.

## Verification
- **Compile & EditMode (`44d0002c`):** `tools/unity.sh check` -> `FFXU compile ok`; `tools/unity.sh test EditMode "ModelDetailTests|PcSettingsTests|CharacterPoseTests|LiveLookTests|BaajModelsTests"` -> **79/79 passed** (0 failed, 0 skipped; `ModelDetailTests` 12/12).
- **Pictures (`x-left` windowed Remastered, `cdc446a2`, 62 PNGs in `.scratch/hands-smooth/shots/`):**
  - All 7 party members' hand close-ups (`hands-g{1,2,3}-{off,on}-c00{1..7}-hand-{l,r}.png`): smooth hands, intact cloth/weapons.
  - Besaid Village (`besaid-village-high-{off,on}-*.png`) & Kilika (`kilika-high-{off,on}-*.png`): upgraded faces, naturally draped Yuna tassels/earring, intact Lulu body.
  - Battle with option On (`battle-high-on-*.png`): `IsModelSwapped == false` for all actors; normal battle models rendered.
- **Live F7 & 20-room memory (`x-boss --headless`, `ff3b81df`/`cdc446a2`):** Live toggle PASS (`c001` 8769v↔10798v, `c001`↔`c101`, Classic F7 restores 8769v). 20 Besaid room changes with F7 toggles PASS: Unity `Mesh` count flat at `217` across steps 6–20 (0 drift), managed heap `108100 KB -> 100772 KB`.
- **Classic sweep (`cdc446a2`):** `tools/xleft.sh sweep 7 15 27` -> **3/3 PASS** (mean diffs `9.125`, `6.893`, `6.669`, all `<12/255`).

## Cost (`x-left --exclusive`, 1920x1080 fullscreen Remastered, `--bench=besaid --bench-seconds=10`, `cdc446a2`)
| Config | Work mean/p95/p99 (ms) | Render mean/p95/p99 (ms) | GPU mean/p95/p99 (ms) | Gap mean/p95 (ms) | Draws |
|---|---:|---:|---:|---:|---:|
| Smooth Off / High Off | 3.09 / 4.84 / 5.30 | 0.81 / 1.10 / 1.20 | 2.43 / 3.88 / 4.04 | 3.41 / 5.53 | 316 |
| Smooth On / High Off (default) | 3.07 / 4.82 / 5.29 | 0.83 / 1.11 / 1.23 | 2.44 / 3.91 / 4.04 | 3.42 / 5.50 | 316 |
| Smooth Off / High On | 3.14 / 4.87 / 5.36 | 0.82 / 1.12 / 1.23 | 2.48 / 3.96 / 4.06 | 3.49 / 5.60 | 314 |
| Smooth On / High On | 3.13 / 4.84 / 5.34 | 0.82 / 1.11 / 1.21 | 2.46 / 3.86 / 3.90 | 3.46 / 5.56 | 314 |

- Smooth Off/High Off: `GPU during the run: others 0.1% on average, 0.5% at most (23:28:55 gnome-shell:0.5), over 9 samples; GPU busy 56% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 29% at most`
- Smooth On/High Off: `GPU during the run: others 0.1% on average, 0.5% at most (23:30:06 gnome-shell:0.5), over 9 samples; GPU busy 53% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 26% at most`
- Smooth Off/High On: `GPU during the run: others 0.1% on average, 0.5% at most (23:30:57 gnome-shell:0.5), over 9 samples; GPU busy 50% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 26% at most`
- Smooth On/High On: `GPU during the run: others 0.1% on average, 0.7% at most (23:32:07 gnome-shell:0.7), over 9 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 23% on average, 26% at most`
- **Worker-thread subdivision load time (once per asset, off main thread):** uncontended `c001` 44.7 ms, `c005` 66.2 ms, `c101` 72.3 ms, `c105` 58.5 ms, NPCs `n172`–`n176` 4.6–54.6 ms; across all party captures (min/median): `c001` 16.7/93.7, `c002` 24.1/45.6, `c003` 38.3/62.2, `c004` 23.7/69.7, `c005` 29.2/71.2, `c006` 51.5/70.2, `c007` 48.7/59.6 ms.

## Known gaps & leftovers
- Swapped `c10x` cloth submeshes are statically posed (draped strips hang naturally; sleeves/skirts remain rigid rather than PS2-simulated).
- Kimahri `c004→c104` finger retargeting leaves fingers in rest pose (`fingers=0`).
- Live player runs and sweep were executed at `cdc446a2`; post-review fixes (`6581707e`..`44d0002c`) were verified with `tools/unity.sh check` and EditMode tests (79/79).
- Left in `.scratch/hands-smooth/`: `shots/` (62 cited PNGs + diag logs, 181 MB), `bench/` (4 cited exclusive bench JSONs + logs, 236 KB), `PROMPT.md`, and `REPORT.md`. Temporary player, sweep, xleft logs, and remote run folders on `x-left` and `x-boss` are cleaned.
