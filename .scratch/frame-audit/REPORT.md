# B71 frame-audit: report

Branch `lane/frame-audit`, ready at the merge after this file's commit (ffxu-dev 4a918030 merged). Full write-up:
`docs/performance.md`, "Unity's frame at HEAD (lane B71)". All timing on x-left, `--exclusive`, 1920×1080 fullscreen,
10 s uncapped bench window. "GPU during the run": others 2.0-2.3% on every run. Box CPU 26-34% unless noted.

## Definition of done

**Measured HEAD** (a8d0d8c player). Six scenes × both looks × 2 runs: Besaid, Besaid walk (room change), Luca,
battle, kami01 (2D room, devsave 52), Valefor summon (devsave 12). Results are in the tables below.

- Both looks clear their fps targets and the 6.5 ms mean everywhere: Classic 222-343 fps, Remastered 212-293.
- Every scene is bound by the main thread. Work is 3-4.5 ms mean; render under 0.9; GPU 1.2-3.0. GC is 0 KB a frame.
- The miss is the 1% low. Work p99 is 9-11 ms in Besaid, Luca and kami01, because each game update (30/s) costs a
  frame 8-9.5 ms of work. The frames between cost about 3 ms. Bench fields `work_update_frames` and
  `work_between_frames` (commit 7c597ba) split them.

**Fixed** (one commit each, before/after the same scene, exclusive; work mean/p99, fps):

1. 257f0e1a, bones reuse the last update's locals as the past (`StateView3D.cs` BoneDriver):
   - Classic Besaid: 3.85/9.67 (245) → 3.62/8.41 (259).
   - Classic kami01: 4.37/10.12 (222) → 4.16/8.74 (232).
   - Remastered Besaid: 4.15/10.13 (224) → 4.04/9.24 (230).
2. 54f4821a, cloth measures its motion only for `--selftest-effects` (`Effects/ClothView.cs`):
   - Classic kami01: 4.16/8.74 → 4.07/8.21 (237).
   - Effects self-test still PASS, with 104 of 198 cloth points moving.

After both, every scene has a work p99 under 10 ms except the room change. Classic Luca 10.01 → 8.56, Remastered
kami01 10.46 → 8.57, Remastered Luca 10.35 → 9.00.

**Follow-ups, ranked** (all in BACKLOG):

1. Effects capture rebuild, about 2 ms per update frame (`Effects/EffectDrawView.Rendering.cs`).
2. IL2CPP players (Mono today).
3. Bone posing, 1-2 ms per update frame (`StateView3D.cs`).
4. Blob shadows, 0.48 ms of Classic kami01 work (`GroundShadowView.cs`).
5. Remastered room-change foliage set-up, 61 ms (`FoliageRuntime.cs`).
6. Static map objects (0.17 ms).
7. `Actors()` cache (0.06 ms).

**Checks** (on merge 46beb811; the later merge added only a brief):

- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches.
- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test`: 1276 total, 1269 passed, 0 failed, 7 skipped.
- `check-privacy.py`: clean at every commit.

## HEAD, both looks (work, render, GPU mean/p95/p99 ms)

| look | scene | fps r1/r2 | work | render | GPU | draws |
|---|---|---|---|---|---|---|
| Classic | Besaid | 255/257 | 3.67/8.38/9.06 | 0.69/1.10 | 1.96/2.00 | 201 |
| Classic | walk | 343/343 | 2.75/3.54/9.09 | 0.58/1.00 | 1.64/2.08 | 163 |
| Classic | Luca | 239/216 (r2 CPU 43%) | 3.99/9.03/10.01 (r1) | 0.62/1.03 | 1.67/1.84 | 213 |
| Classic | battle | 307/313 | 3.03/4.59/5.16 | 0.73/1.19 | 1.88/1.92 | 264 |
| Classic | kami01 | 222/222 | 4.37/9.56/10.24 | 0.54/0.93 | 1.24/1.29 | 202 |
| Classic | summon | 319/314 | 2.94/5.33/6.43 | 0.72/1.19 | 1.77/2.45 | 197 |
| Remastered | Besaid | 219/222 | 4.19/9.35/10.15 | 0.84/1.36 | 2.98/4.02 | 313 |
| Remastered | walk | 263/268 | 3.43/4.36/21.63 | 0.87/1.35 | 2.39/4.49 | 236 |
| Remastered | Luca | 232/234 | 4.04/9.27/10.35 | 0.74/1.17 | 2.33/2.61 | 261 |
| Remastered | battle | 283/284 | 3.27/4.81/5.40 | 0.87/1.33 | 2.38/3.46 | 309 |
| Remastered | kami01 | 212/213 | 4.50/9.59/10.46 | 0.69/1.41 | 2.82/2.94 | 611 |
| Remastered | summon | 288/293 | 3.17/5.67/6.86 | 0.83/1.30 | 2.19/2.74 | 240 |

Render and GPU are mean/p99. Values are the mean of the two runs.

## After the fixes (54f4821a + ffxu-dev; one run; work mean/p95/p99)

| look | scene | fps | work | box CPU |
|---|---|---|---|---|
| Classic | Besaid | 255 | 3.67/7.73/8.25 | |
| Classic | walk | 351 | 2.67/3.39/8.30 | |
| Classic | Luca | 254 | 3.73/7.56/8.56 | |
| Classic | battle | 312 | 2.99/4.13/4.57 | |
| Classic | kami01 | 235 | 4.11/7.76/8.57 | |
| Classic | summon | 308 | 3.07/5.35/6.32 | 41% |
| Remastered | Besaid | 228 | 4.06/8.40/9.11 | (r2; r1 at 46% CPU) |
| Remastered | walk | 260 | 3.52/4.22/22.42 | 41% |
| Remastered | Luca | 242 | 3.88/8.10/9.00 | |
| Remastered | battle | 285 | 3.23/4.32/4.80 | |
| Remastered | kami01 | 228 | 4.17/7.71/8.57 | |
| Remastered | summon | 289 | 3.18/5.22/6.43 | |

## Cost by feature (Remastered Besaid, all on minus the feature off; 2 runs each)

| feature | work ms | GPU ms |
|---|---|---|
| shadows + blob shadows | +0.38 | +0.28 |
| foliage | +0.23 | +0.36 |
| smooth 3D | +0.20 (update-frame p99 +1.6) | +0.10 |
| SMAA | +0.13 | +0.14 |
| remastered effects | +0.07 | +0.02 |
| flora at kami01 (Remastered) | +0.03 | 0.00 |
| blob shadows, Classic kami01 (3+3 runs) | +0.48 | +0.07 |
