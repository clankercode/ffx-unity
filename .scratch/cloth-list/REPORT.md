ready a769a45a6

# B242 cloth-list: report

The cloth list is kept over plain game updates and built again only when something it depends on changes. In the
Great Hall it now costs 0.18 ms a frame under the Game camera and 0.21 under Third person (was 0.34 and 0.38), and
is built again in 1-2 % of the frames that work on it. **The aim is not met:** Third person is +1.13 and +1.28 over
Game in two runs on the lane's builds (+1.03 before, B241: +1.10; the old rule on the final build: +1.22). The list
costs the same under both cameras, so it never was what set them apart: the stamps show the difference is the C#
cloth step, which only runs under FFXU's own cameras (0.58 ms a frame under Third: pose 0.18, job 0.29, texels
about 0.06, upload 0.05), then render (+0.19 before, +0.32 after), other late work (+0.15, +0.23) and the rest (+0.07, +0.10).

kino07 did not get cheaper: its cost run still builds the list on every list frame there (449 of 449; the hall
keeps 98-99 %). I did not find which rule asks for it; that is the first follow-up.

## Changes

- `Runtime/Effects/ClothView.cs`: the kept list (`_entries`, `_keys`, `_scanned`, 297-300); stamps, gated by
  `MeasureList` (416-435); `ActorKey` / `IActorWorld` / `Entry` (451, 480, 547); the rule in `TickList` (590-615);
  `RefreshList` (624), `SegmentOf` (765), `BuildList` (786), `TickSwappedActor` (1697) record entries;
  `WriteGame` decodes once (953), `WriteTransfer` (1029), `AfterGame` (1168), `SetBase` writes a block only on a
  change (1660), `DisableActorCloth` (1673). `--cloth-list=rebuild` is the old rule (A/B).
- `Runtime/Effects/ClothFallback.cs:897`: `MeshOf` (a renderer's mesh, cached).
- `Runtime/SelfTests/HdSleevesSelfTest.cs`, `CameraCutsceneSelfTest.cs` (1708, 1830): the list's split in the
  window lines; `Tests/EditMode/ClothListTests.cs`: 19 tests.
- `Runtime/Effects/README.md`: the list's section.
- Stays in C#: it binds renderers' property blocks and decodes the native frame inside LateUpdate, next to the
  rest of `ClothView`; Lua reaches neither, and there is no owner-tunable constant.

## Stamps: the list, hall, like for like, ms a frame (mean / p95)

| | Game before | Game after | Third before | Third after |
|---|---|---|---|---|
| the list | 0.337 / 0.839 | 0.184 / 0.479 | 0.380 / 1.029 | 0.209 / 0.692 |
| native read | 0.041 / 0.105 | 0.042 / 0.107 | 0.042 / 0.101 | 0.042 / 0.104 |
| match | (stamp wrong in that build) | 0.014 / 0.036 | (same) | 0.019 / 0.052 |
| decode and texels | 0.199 / 0.501 | 0.091 / 0.247 | 0.191 / 0.490 | 0.089 / 0.252 |
| game (handoff, bookkeeping) | 0.016 / 0.038 | 0.015 / 0.039 | 0.030 / 0.209 | 0.030 / 0.240 |
| blocks | 0.001 / 0.004 | 0.000 / 0.000 | 0.000 / 0.000 | 0.000 / 0.000 |
| unmatched scan | 0.001 / 0.005 | 0.000 / 0.000 | 0.001 / 0.006 | 0.000 / 0.000 |
| built again / kept (frames) | 970 / 0 | 17 / 956 | 782 / 0 | 9 / 778 |

Before = ffxu-dev 8dc89e9db with stamps (ee80d26e2); after = final build. Per frame that works on the list: Game
0.672 -> 0.367 (read 0.084 -> 0.086, decode 0.396 -> 0.179), Third 0.769 -> 0.422 (0.084 -> 0.085, 0.388 -> 0.180).
The old rule on the final build (`--cloth-list=rebuild`) costs 0.189 (Game) and 0.242 (Third) a frame: half of the
gain is the single decode in `BuildList`, half the kept list. Stamps off cost clock reads only.

kino07 (`--sleeves-cost-only`, Third camera, 13 C# surfaces): cloth tick with the C# cloth on 0.368-0.376 ms before,
0.376-0.389 after (off: 0.09 both); mean p95 0.78-0.81. The before stamps run put the list at 0.097 ms a frame
there (0.627 a built frame: swapped 0.494, read 0.091).

## The hall (B240's `hall.sh`, Q-68 save, x1, Remastered): rule's numbers, all scene frames, mean / p95 / p99 ms

| build, run | camera | work | render | GPU | Third or First minus Game |
|---|---|---|---|---|---|
| before 8dc89e9db | Game | 5.46 / 9.11 / 10.44 | 1.11 / 1.40 / 1.60 | 4.66 / 5.25 / 5.65 | |
| before 8dc89e9db | Third person | 6.49 / 9.57 / 11.06 | 1.22 / 1.55 / 1.88 | 4.68 / 5.13 / 5.34 | **+1.03 OVER** (p95 +0.46) |
| after bde1f96ee | Game | 5.31 / 8.38 / 9.70 | 1.13 / 1.44 / 1.72 | 4.65 / 5.31 / 5.63 | |
| after bde1f96ee | Third person | 6.44 / 9.24 / 10.61 | 1.24 / 1.60 / 1.91 | 4.72 / 5.23 / 5.31 | **+1.13 OVER** (p95 +0.86) |
| final a769a45a6 | Game | 5.27 / 8.31 / 9.52 | 1.15 / 1.43 / 1.67 | 4.66 / 5.32 / 5.66 | |
| final a769a45a6 | Third person | 6.55 / 9.21 / 10.36 | 1.29 / 1.63 / 1.96 | 4.68 / 5.09 / 5.30 | **+1.28 OVER** (p95 +0.89) |
| final, old rule | Game | 5.27 / 8.41 / 9.68 | 1.11 / 1.44 / 1.68 | 4.68 / 5.33 / 5.66 | |
| final, old rule | Third person | 6.49 / 9.28 / 10.22 | 1.23 / 1.65 / 1.96 | 4.70 / 5.10 / 5.35 | **+1.22 OVER** (p95 +0.87) |
| before 8dc89e9db | Game | 5.31 / 9.01 / 10.50 | 1.12 / 1.46 / 1.68 | 4.69 / 5.41 / 5.80 | |
| before 8dc89e9db | First person | 6.08 / 9.23 / 10.97 | 1.19 / 1.51 / 1.76 | 4.17 / 4.60 / 4.94 | +0.77 within (p95 +0.22) |
| final a769a45a6 | Game | 5.31 / 8.32 / 9.47 | 1.13 / 1.42 / 1.68 | 4.68 / 5.34 / 5.67 | |
| final a769a45a6 | First person | 5.90 / 8.74 / 9.77 | 1.22 / 1.57 / 2.05 | 4.16 / 4.59 / 4.94 | +0.59 within (p95 +0.42) |

The cloth tick a frame (like for like): Game 0.37 -> 0.22, Third 0.94 -> 0.79, First 0.60 (34 C# cloth surfaces).
Under Third that is list 0.21 and the C# cloth step 0.58. Other players' GPU: 0.7-0.9 % in every run (limit 2 %).
Game's work fell by the list's saving; Third's did not in these runs (other late work and render came out 0.1-0.2 ms
higher than in the before run, under the old rule too).

## Look (B208's `--selftest-hd-sleeves` in kino07; all PASS)

| run | x1 accuracy: mean / median / p95 | bind-pose reference | x1 peak stretch | x1 peak speed | fastest pin | Third orbit: peak stretch, wild slot |
|---|---|---|---|---|---|---|
| before 1 | 0.68 / 0.60 / 2.06 | 3.55 | 1.68 | 172 | 163 | 1.49, 42 |
| before 2 | 0.70 / 0.64 / 2.06 | 3.55 | 1.87 | 171 | 163 | 1.50, 27 |
| after 1 | 0.71 / 0.66 / 2.07 | 3.57 | 1.67 | 170 | 163 | 1.48, 29 |
| after 2 (final) | 0.72 / 0.66 / 2.07 | 3.57 | 1.65 | 169 | 164 | 1.51, 31 |
| after 3 (final) | 0.72 / 0.66 / 2.07 | 3.58 | 1.53 | 169 | 164 | 1.51, 61 |

Stretch, speed, slip (edges over 1.3x in 0.10-0.11 % of x1 steps), the fastest pin and re-entry (6 surfaces each
run) are within run-to-run spread. The x1 mean and median sit 0.02-0.03 and 0.02-0.06 higher after; the bind-pose
reference, which the C# cloth does not touch, is 0.02-0.03 higher too. Watch it in the next cloth run.

## Checks (final build a769a45a6)

- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Cloth|Camera|BoxHold|HdSleeves"`: 227 run, 225 passed, 0 failed, 2 skipped
  (`ClothList` 19/19).
- Each test fails with its rule broken (the lane's `mut.py`, one rule at a time): keys 3 tests, actor count 2,
  surface taken over 1, segment gone or resized 2, cut 1, room 1, late frame 1, texel refill 3. The ninth (a
  transferred segment of another size) changes nothing the tests can see: `Frame.Find` already keys on the point
  count, so the lookup misses and the list is built again.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, 3/3 within 12/255. Mean RGB difference
  6.68-9.22 before, 6.68-9.30 after: same build pair, within B208's tolerance.

## Follow-ups

1. kino07 builds the list on every list frame (449 of 449); a counter a rule would show which one.
2. Third within 1 ms of Game needs the C# cloth step down: B241's follow-up 3 (a surface's state in job memory:
   pack 0.13-0.17 and the copy back 0.05-0.07) and the pose in the job (0.18).

## Owner check

Nothing new to look at: the cloth draws the same texels (look numbers above). The hall self-test still prints
OVER for Third person. Logs: `.scratch/cloth-list/logs/` (`report.py` prints the tables).
