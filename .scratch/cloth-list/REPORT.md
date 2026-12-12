ready 8c4805921

# B242 cloth-list: report

**Built.** The cloth list (each surface's game segment or C# fallback, texel base, property block) is kept over plain
game updates and built again only on a change. Stamps split its cost (`ClothView.MeasureList`), `--cloth-list=rebuild`
keeps the old rule, and the self-tests say why it was built again (`ClothView.ListRebuildWhy`). Fixes: `REVIEW.md`.

**Result.** In the hall the list costs 0.18 ms a frame under Game and 0.21 under Third person (was 0.34 and
0.38), built again in 1-2 % of the frames that work on it. **The aim is not met:** Third person is +1.20 ms of work
over Game (limit 1.00; +1.03 before; the old rule: +1.22). The list costs the same under both cameras; the difference
is the C# cloth step, which runs under FFXU's own cameras only.

kino07 keeps its list now (0 of 449 list frames built again; was 449) but is no cheaper: a list frame is 0.54-0.58 ms,
0.40-0.43 of it HD hair group texels, written again on every update (the list's own part: 0.11 ms).

## Stamps (hall, like for like; ms a frame, mean / p95)

| | Game before | Game after | Third before | Third after |
|---|---|---|---|---|
| the list | 0.337 / 0.839 | 0.183 / 0.448 | 0.380 / 1.029 | 0.214 / 0.672 |
| native read | 0.041 / 0.105 | 0.042 / 0.097 | 0.042 / 0.101 | 0.041 / 0.102 |
| match | stamp wrong in that build | 0.014 / 0.035 | stamp wrong in that build | 0.021 / 0.050 |
| decode and texels | 0.199 / 0.501 | 0.089 / 0.227 | 0.191 / 0.490 | 0.091 / 0.262 |
| game (hand-off, bookkeeping) | 0.016 / 0.038 | 0.015 / 0.036 | 0.030 / 0.209 | 0.030 / 0.270 |
| built again / kept (frames) | 970 / 0 | 18 / 956 | 782 / 0 | 9 / 777 |

Before: ffxu-dev 8dc89e9db with stamps; after: the review's run on bfd81b13a (the lane's agrees). Built frame: Game
0.67 → 0.36 ms, Third 0.77 → 0.43; old rule 0.189, 0.242.

## The hall (B240's `hall.sh`, Q-68 save, x1, Remastered)

All scene frames, mean / p95 / p99 ms.

| build, run | camera | work | render | GPU | own camera minus Game |
|---|---|---|---|---|---|
| before 8dc89e9db | Game | 5.46 / 9.11 / 10.44 | 1.11 / 1.40 / 1.60 | 4.66 / 5.25 / 5.65 | |
| before 8dc89e9db | Third person | 6.49 / 9.57 / 11.06 | 1.22 / 1.55 / 1.88 | 4.68 / 5.13 / 5.34 | **+1.03 OVER** (p95 +0.46) |
| lane's final a769a45a6 | Game | 5.27 / 8.31 / 9.52 | 1.15 / 1.43 / 1.67 | 4.66 / 5.32 / 5.66 | |
| lane's final a769a45a6 | Third person | 6.55 / 9.21 / 10.36 | 1.29 / 1.63 / 1.96 | 4.68 / 5.09 / 5.30 | **+1.28 OVER** (p95 +0.89) |
| a769a45a6, old rule | Game | 5.27 / 8.41 / 9.68 | 1.11 / 1.44 / 1.68 | 4.68 / 5.33 / 5.66 | |
| a769a45a6, old rule | Third person | 6.49 / 9.28 / 10.22 | 1.23 / 1.65 / 1.96 | 4.70 / 5.10 / 5.35 | **+1.22 OVER** (p95 +0.87) |
| review bfd81b13a | Game | 5.20 / 8.48 / 9.41 | 1.11 / 1.41 / 1.60 | 4.66 / 5.31 / 5.63 | |
| review bfd81b13a | Third person | 6.40 / 9.11 / 10.75 | 1.22 / 1.57 / 1.93 | 4.69 / 5.11 / 5.31 | **+1.20 OVER** (p95 +0.62) |
| before 8dc89e9db, First | Game | 5.31 / 9.01 / 10.50 | 1.12 / 1.46 / 1.68 | 4.69 / 5.41 / 5.80 | |
| before 8dc89e9db, First | First person | 6.08 / 9.23 / 10.97 | 1.19 / 1.51 / 1.76 | 4.17 / 4.60 / 4.94 | +0.77 within (p95 +0.22) |
| lane's final, First | Game | 5.31 / 8.32 / 9.47 | 1.13 / 1.42 / 1.68 | 4.68 / 5.34 / 5.67 | |
| lane's final, First | First person | 5.90 / 8.74 / 9.77 | 1.22 / 1.57 / 2.05 | 4.16 / 4.59 / 4.94 | +0.59 within (p95 +0.42) |

Cloth tick a frame: Game 0.37 → 0.22, Third 0.93 → 0.79, First 0.80 → 0.60. Other players' GPU 0.7-1.1 %.

## Look (B208's `--selftest-hd-sleeves` in kino07; all PASS)

| run | x1 accuracy mean / median / p95 | bind pose | x1 peak stretch | x1 peak speed | fastest pin | Third orbit stretch, wild slot |
|---|---|---|---|---|---|---|
| before 1 | 0.68 / 0.60 / 2.06 | 3.55 | 1.68 | 172 | 163 | 1.49, 42 |
| before 2 | 0.70 / 0.64 / 2.06 | 3.55 | 1.87 | 171 | 163 | 1.50, 27 |
| lane's final a769a45a6, run 2 | 0.72 / 0.66 / 2.07 | 3.57 | 1.65 | 169 | 164 | 1.51, 31 |
| lane's final a769a45a6, run 3 | 0.72 / 0.66 / 2.07 | 3.58 | 1.53 | 169 | 164 | 1.51, 61 |
| review bfd81b13a | 0.68 / 0.59 / 2.06 | 3.55 | 1.70 | 169 | 164 | 1.48, 47 |

All within run-to-run spread.

## Checks (8c4805921; players on bfd81b13a: stamps only differ)

- `tools/unity.sh check`: compile ok.
- `tools/unity.sh test EditMode "Cloth|Camera|BoxHold|HdSleeves"`: 232 run, 230 passed, 0 failed, 2 skipped.
- Each rule broken in turn fails its tests (`mut.py`, `rmut.py` in `.scratch/cloth-list/`).
- x-left (`kino.sh`, `hall.sh`): look PASS; sweep 7 15 27: 3/3 PASS, exact, within 12/255; kino07 cost: GC 0 B a frame.

## Open

Third person within 1 ms of Game needs the C# cloth step down: B241's follow-up 3 (pack 0.13-0.17, copy back
0.05-0.07) and the pose in the job (0.18).

## For the next lane

- `RefreshList` refuses with a reason (`ClothView.ListRebuildWhy`); tests set FFXU's own camera through
  `GameStateView.OwnCameraForTest`.
- `.scratch/cloth-list/`: the scripts and `logs/`, the runs behind these tables.
- Owner check: nothing new: the cloth draws the same texels.
