ready 986556d7

# B119 `movie-fsr3`: live AMD FSR 3 movie frame generation (30 -> 60 fps)

## Spike finding: Option (A) Unity compute shaders + FSR 3 Optical Flow flow-warped blend
- **Option (A) won over (B):** Porting AMD FidelityFX SDK v2.4.0 (MIT) HLSL shaders to Unity compute shaders (`FfxuFsr3OpticalFlow.compute`, `FfxuFsr3Interpolate.compute`) runs on every compute-capable API (Vulkan, GLCore, DX11/12) at 720p before FSR 1 with ~14 MB VRAM and no Vulkan swapchain plugin.
- **Why stock FSR 3 FI cannot ship without game MVs:** Stock `computeInterpolatedColor` blends optical flow against `gameMv` using `saturate(NormalizedDot3(prev,curr)/NormalizedDot3(prevOF,currOF))` (and forces 100% `gameMv` for 10 frames after reset). With zero game MVs and flat depth, that collapses into an unwarped 50/50 double-exposure (proven in `.scratch/movie-fsr3/spike/character_motion-stock-fsr3fi.png`).
- **Shipped method:** **AMD FSR 3 Optical Flow v5 (7-level pyramid + 3×3 vector median) + FSR 3 Optical Flow Vector Field (priority midpoint splat + disocclusion fill) + bidirectional flow-warped blend + compound SCD+MAD cut guard** (`.scratch/movie-fsr3/spike/character_motion-fsr3-of-blend.png`), MIT notices kept and listed in `THIRD-PARTY-NOTICES.md`. Stayed in C#/HLSL (GPU compute + `VideoPlayer` presentation; no Lua UI).

## Player integration
- `Settings › Graphics › Movies › "60 fps movies (experimental)"` (default **Off**, Remastered only; Classic plays 30 fps unchanged). CLI: `--movie-fg=off|fsr3`, `--movie-clip=DIR` (async JPEG + CSV), `--selftest-movie-fg`.
- Runs at 720p before `MovieUpscaler` (FSR 1); releases all RTs/buffers on movie end, F7 to Classic, room change, and quit; falls back cleanly to 30 fps above ×1, while paused/seeking, or when the frame-budget guard trips.

## Cost (1920×1080 windowed/hidden, 4 B89 excerpts, FSR 1 On, 60 fps cap)
| Box / GPU | Mode | Interp GPU / gen frame | Total GPU mean/p95/p99 | Main work mean/p95/p99 | Render mean/p95/p99 | Pacing (shown interval / drops) | Fits live? |
|---|---|---|---|---|---|---|---|
| x-left RX 5700 XT (excl.) | Off | 0.000 ms | 1.87–2.04 / 2.63–2.71 / 2.72–3.00 ms | 1.72–1.74 / 2.01–2.05 / 2.12–2.25 ms | 0.47–0.52 / 0.63–0.74 / 0.67–0.82 ms | 33.33 ms / 0 dropped | Baseline |
| x-left RX 5700 XT (excl.) | FSR 3 On | **0.535 ms** (8× isol.) | 3.95–4.28 / 4.41–4.77 / 4.86–5.54 ms | 2.20–2.33 / 3.00–3.14 / 3.09–3.59 ms | 0.47–0.51 / 0.62–0.65 / 0.64–0.79 ms | 16.70–16.92 ms / 0 dropped | **Yes** |
| x-left RX 5700 XT (B89) | RIFE v4.26 | 18–26 ms | >18–26 ms | n/a | n/a | Offline cache (~50–90 min) | Marginal live |
| x-boss Radeon 8060S (hidden) | Off | 0.000 ms | 1.21–1.24 / 1.60–1.62 / 1.68–1.71 ms | 1.63–1.72 / 2.01–2.14 / 2.24–2.61 ms | 0.30–0.32 / 0.40–0.42 / 0.46–0.52 ms | 33.33 ms / 0 dropped | Baseline |
| x-boss Radeon 8060S (hidden) | FSR 3 On | **0.452 ms** (8× isol.) | 2.40–2.58 / 3.59–3.81 / 3.99–4.56 ms | 2.11–2.26 / 2.88–3.06 / 3.24–4.03 ms | 0.28–0.30 / 0.38–0.42 / 0.43–0.49 ms | 16.70–16.92 ms / 0 dropped | **Yes (150× faster)** |
| x-boss Radeon 8060S (B89) | RIFE v4.26 | 68 ms | >68 ms | n/a | n/a | 2× slower than real-time | **No** |

x-left exclusive monitor: `others 1.6% avg, 2.6% max (gnome-shell), GPU busy 18% avg, shader 800–2020 MHz, mem 100–875 MHz, box CPU 6% avg, 16% max`.

## Lip sync & artefacts
- **Lip sync (`--selftest-movie --devsave=22 --movie-natural --movie-speed-check`, x-left exclusive, others 0.6%, CPU 19–26%):**
  - FSR 3 On: **1st −19.8 ms / 99th +20.5 ms**, drift +0.5 ms/min, 0 slips (improves on Off's **−24.2 / +23.6 ms** via midpoint half-step + +1-frame decoder lead).
- **Cuts & artefacts:** Compound SCD (`>0.45 && MAD>0.15`) + MAD (`>0.24`) guard catches `fast_camera` 1/1, `shot_cuts` 5/5, and all hard cuts with zero cross-blend. Minor artefact: very fast thin limbs smaller than an 8×8 flow block (e.g. Tidus's raised fingertips in `character_motion`) can split briefly on the midpoint frame.

## Gallery
- **URL:** `http://xsm:10435/ffxu/movie-fsr3/index.html` (all clips captured from the player on x-left at 60000/1001 fps with audio; verified HTTP 200 and `ffprobe`).
- **Answer server:** `choice-server.py` running on fixed port **`42519`** (`~/served-html/ffxu/.movie-fsr3-server.log`, `/health` returns `{"ok": true}`).

## Checks & cleanup
- `tools/unity.sh check`: `FFXU compile ok` (post-merge `986556d7`).
- EditMode: targeted `MovieFrameGenTests|MovieTimingTests|UpscalerTests` **92/92 PASS** (post-merge); full suite **1705/1705 PASS, 7 skipped** (pre-merge).
- Live checks: Classic (`generated=0`, Skip FMV PASS), ×2 fallback (PASS), Esc pause/hold (PASS), `tools/xleft.sh sweep 7 15 27` **3/3 PASS** (median 6.897 / worst 9.201).
- `python3 -I tools/check-privacy.py`: `privacy: clean`. Cleaned both boxes (`x-boss` 455M, `x-left` 903M freed). Left in `.scratch/movie-fsr3/`: `PROMPT.md`, `REPORT.md`, `cost-data.json`, and 5 spike comparison PNGs in `spike/`.
