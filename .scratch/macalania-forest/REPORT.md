ready 2177c7388

# B549 macalania-forest: more of the game's own plants, light and living wood (F3)

**Choices.**
- **Plants.** Up to 30 copies of the room's own crystal plant meshes per room, at trunk bases, root joins and path edges. They are kept off the walk mesh and thinned within 5 m of the game camera. Hanging, jutting and lying crystals are never used as sources, so nothing hovers.
- **Light.** An additive overlay on copies of the ground, root and bark meshes. It finishes the room's colour with and without the crystal light, before the tone curve, and adds the difference: "richer, not brighter". There are also soft pools in each crystal's own colour, faint shafts and slow motes.
- **Living wood.** The bark texture's own grain, in noise patches, strongest at the floor and gone by 2.5 m. It is never moss.
- `--crystal-look=` keeps the old looks, and Classic draws none of this. Only mcfr rooms; visual only.
- **C#, not Lua.** The placement runs on a worker thread over the room's meshes, and the draws are a per-frame URP pass. Neither is in the Lua API.

**Census (copies / refused / lights / bark materials).** mcfr00 30/83/32/15, mcfr01 30/82/32/14, mcfr02 30/85/32/19, mcfr03 30/14/32/7, mcfr04 30/153/32/8, mcfr12 30/44/32/9, mcfr13 30/37/32/15, mcfr14 1/199/20/2. mcfr14 is the grotto, where nearly every crystal hangs overhead.

**mcyt and maca stay at 0.** The r9 census jumped from devsave 54 to mcyt00, 02, 03, 04, 05 and 06. The self-test walk also reached maca03. In each run the one `flora forest:` line is mcfr00's, logged before the jump, so logging was working; no mcyt or maca room built a forest. mcyt07 has no jump in my list and was not run (`runs/y-mcyt*`).

**Cost.** Every run is on x-left with `--exclusive`, devsave 54 and `--foliage-cost=6`. "Look" is the new look's `+forest` phase or today's `+crystal` phase. Each delta (d) is the phase minus the phase before it in the same run; means are given with p95/p99. Two columns are controls:
- The `+underwater` delta is the phase just before the look, which this lane never touches. On a quiet box it should sit near 0.
- CPU is the box's busy share, average/peak. "Others" is other processes' share of the GPU.

| Run | Room | Look | Main work (d) | Render | GPU (d) | `+underwater` d main/GPU | Box CPU | Others on GPU |
|---|---|---|---|---|---|---|---|---|
| r4 | mcfr00 | today | 3.34 (6.08/8.47), +0.38 | 1.12 | 3.82 (4.99/5.02), +0.63 | **+1.34 / +0.72** | 39/**98%** | 0.5% |
| r4 | mcfr00 | new | 4.52 (10.66/16.25), +1.65 | 1.97 | 3.94 (4.98/5.79), +0.85 | **+0.86 / +0.49** | 47/**97%** | 0.5% |
| r4 | mcfr02 | today | 2.39 (3.23/3.73), +0.08 | 0.99 | 2.51 (3.69/4.04), +0.19 | -0.12 / -0.05 | 38/77% | 0.4% |
| r4 | mcfr02 | new | 4.84 (8.19/9.88), +0.05 | 1.79 | 4.59 (4.65/5.04), +0.82 | **+1.06 / +0.73** | 59/88% | 5.4% (peak 20%) |
| r5 | mcfr00 | today | 7.75 (14.69/22.77), +0.23 | 2.83 | 5.03, +0.89 | -0.03 / 0.00 | **90/95%** | **16.6%** |
| r5 | mcfr00 | new | 8.70 (17.57/27.07), +1.05 | 3.54 | 4.68, +0.44 | -0.56 / -0.01 | **91/98%** | **15.9%** |
| r7 | mcfr00 | today | 2.56 (4.29/4.82), -0.02 | 1.08 | 2.85 (3.95/4.87), +0.20 | +0.01 / -0.01 | 30/40% | 0.4% |
| r7 | mcfr00 | new | 2.58 (4.25/4.79), +0.23 | 1.12 | 2.79 (4.25/4.51), +0.22 | -0.06 / -0.03 | 30/43% | 0.4% |
| r7 | mcfr02 | today | 2.90 (5.78/9.48), -0.08 | 1.06 | 3.58 (4.25/4.66), +0.26 | -0.62 / -0.01 | 43/97% | 0.6% |
| r7 | mcfr02 | new | 2.34 (3.16/3.45), +0.10 | 1.05 | 2.50 (3.23/4.06), +0.22 | +0.03 / +0.01 | 31/40% | 0.4% |
| r8a | mcfr00 | today | 2.94 (4.90/5.60), +0.11 | 1.08 | 2.99 (4.47/4.99), +0.20 | +0.08 / +0.02 | 43/51% | 0.4% |
| r8a | mcfr00 | new | 3.10 (4.98/5.64), +0.17 | 1.23 | 3.43 (4.54/4.57), +0.23 | -0.06 / -0.05 | 42/50% | 0.5% |
| r8a | mcfr02 | today | 2.68 (3.59/4.05), +0.17 | 1.02 | 2.67 (4.00/4.08), +0.22 | -0.07 / -0.03 | 42/49% | 1.4% (one 48% sample: the player itself) |
| r8a | mcfr02 | new | 2.69 (3.56/3.96), +0.10 | 1.08 | 2.67 (3.83/4.41), +0.21 | -0.03 / -0.01 | 42/53% | 0.4% |
| r8b | mcfr00 | today | 3.18 (5.15/6.46), +0.02 | 1.16 | 3.18 (4.87/4.96), +0.19 | -0.07 / 0.00 | 43/51% | 0.5% |
| r8b | mcfr00 | new | 3.30 (5.31/7.12), +0.07 | 1.27 | 3.21 (4.52/4.55), +0.18 | +0.04 / +0.02 | 43/50% | 0.4% |
| r8b | mcfr02 | today | 5.87 (10.35/12.89), +0.49 | 2.34 | 4.18 (4.58/4.90), +0.47 | **-0.37** / -0.02 | **76/92%** | **5.6% (peak 24.5%)** |
| r8b | mcfr02 | new | 3.51 (7.64/11.36), -0.07 | 1.22 | 4.47 (4.70/5.11), +0.62 | **-0.27** / +0.05 | 50/**99%** | 0.6% |
| r8c | mcfr02 | today | 2.17 (2.98/3.26), +0.06 | 0.99 | 2.41 (3.12/3.83), +0.17 | +0.03 / +0.01 | 24/36% | 0.4% |
| r8c | mcfr02 | new | 2.30 (3.13/3.43), +0.05 | 1.03 | 2.46 (3.11/3.83), +0.18 | 0.00 / -0.01 | 33/46% | 0.4% |

**Why r4 measured more: the box, not the overlay.** In r4 I called the box quiet because the GPU had no other users. Its CPU did not: three of the four r4 runs peaked at 88-98% box CPU. In the same three runs the `+underwater` phase, which this lane never touches, grew by as much as the look itself (+0.86 to +1.34 ms main, +0.49 to +0.73 ms GPU). In r7, at 40-43% CPU, that phase moved by ±0.06 ms. The exception is r7 mcfr02 today, which also peaked at 97%: its control phase moved by -0.62 ms main, so that row is less sound than its pair.

The one clean r4 run (mcfr02 today, 77% peak) agrees with r7. r5 ran on a box that was also busy (90% CPU, 16% of the GPU taken by headless browsers), and its main and GPU totals are 2-3 times r7's. Each r8 row gives that run's own box CPU.

**r8 verdict.** On a quiet CPU (r8a both rooms, r8b mcfr00 and r8c mcfr02, all at 24-43% average and ≤53% peak box CPU), the new look costs:
- +0.05 to +0.17 ms of main-thread work and +0.18 to +0.23 ms of GPU;
- against today's look at +0.02 to +0.17 ms main and +0.17 to +0.22 ms GPU, in the same runs.

The `+underwater` control stayed within ±0.08 ms in all eight runs. That is r7's result, not r4's, so no pass needs chasing.

The extra main-thread work is culling and queueing about 50 more draws (515 against 492 in mcfr00, with 23 more set-pass calls). The render thread rises 0.15-0.25 ms over `+underwater`, against 0.15-0.17 ms for today's look.

The r8b mcfr02 pair is not clean. My own x-left compile check started during it, and headless Chrome took up to 24% of the GPU. Its control phase moved by -0.27 to -0.37 ms. I reran the pair as r8c on a quiet box (24-33% CPU): new +0.05 ms main / +0.18 ms GPU against today's +0.06 / +0.17, with the control within ±0.03 ms.

In every quiet run the new look's p99 sits within 0.7 ms of today's. Its GPU p99 is 4.4-4.6 ms against 4.1-5.0 ms.

**Review.** Opus high: land with follow-ups (REVIEW.md). Three fixes:
- 7a74830da: the overlay's normal is guarded, so no NaN, and it returns alpha 0.
- 0ec5c17f6: the copies' depth-normals prepass thins with the colour pass, so no SSAO ghost.
- 742dc6cd0: forest sources use the material's UV set (`FFX_UV1`).

Follow-ups:
- the overlay is `Cull Off` on single-sided roots, and needs a per-cull-mode material;
- morph keywords are not compiled into the plant copies;
- the census counts copies when the shader is missing;
- the asset-step-8 spike is unmeasured.

**Checks.**
- Final tree 2177c7388 (review fixes plus ffxu-dev), on x-boss: `tools/unity.sh check` compiled clean. EditMode `FloraForest|ShadowRule` passed 63/63; check-test-filter.py says the filter selects both changed classes. The same filter passed 63/63 earlier at 04397b0b1 (x-left) and aeca64049.
- Sweep `7 15 27` on the r9 build (final tree 2177c7388): passed 3/3 with exact map/update matches. Mean RGB difference: 6.9 median, 9.1 worst, all within 12/255 (`sweep-r9.txt`). It also passed 3/3 on r7.

**Gallery.** http://x-boss:10435/ffxu/macalania-forest/index.html (server on xsm:10510; log `~/served-html/ffxu/.macalania-forest-server.log`). It is rebuilt from r9 and has flip viewers (Classic / today / new) for:
- mcfr00, at the game camera and at the owner's camera;
- mcfr02;
- mcfr13.

**Pictures.**
- `.scratch/macalania-forest/runs/r0-*` (today) and `runs/r9-*` (new, the final tree). r9's brightness matches r8's to within 0.1.
- Comparison sheets in `look/`.
- Cost logs in `cost/`.

**Left in .scratch.** Build, round and cost scripts, the gallery builder (`page/`), and run folders r0-r9 and y-mcyt*. No game files are tracked.

**Note.** The B532 REVIEW.md and its mockups were not in the brief. I found them in `.scratch/landed/macalania-crystal-look/fable/` in the main tree.
