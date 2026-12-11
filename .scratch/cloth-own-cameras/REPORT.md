ready c75c2403b

# B241 cloth-own-cameras: REPORT

**The aim is missed by 0.10 ms.** The Great Hall in Third person costs +1.10 ms of main-thread work over the Game
camera (was +1.70); p95 +0.71 ms (was +1.18). Measured at ec61c4eef. The review's fixes change no hall path (no
character is far there), and the hall was not rerun.

## Changes
Lane: 8872886b3, 4103f3c8a, 990da91a7, b2dd969ac, ec61c4eef. Review: 28d9d0d63, 4ad6e017d, d2108ec7e, 63a3ba0a2
(code), 4f1c21a3d, 95440f518 (tests), c75c2403b (README). Paths under `unity/FFXUnity/Assets/FFXU/`.

- `Runtime/Effects/ClothFallback.cs`: `PoseShared` reads a renderer's bones once a frame for all of its surfaces;
  a frame is shared over one skeleton. The far rule (`FarNow`, `StepKindOf`, `StepRan`): under 80 px of body on
  the drawing camera (back at 104) a character's cloth steps every other frame; the frame between draws at this
  frame's pins, a frame ahead at the state's velocity, held to a step's constraints.
- `ClothFallbackJob.cs`: the Burst job writes the atlas texels (`WriteTexels`); `Pack`, `Schedule`, `Complete`.
- `ClothView.cs`, `EffectsRuntime.cs`: the step is scheduled before the effects' work of the frame and completed
  after it (`StepFallbacks`, `CompleteStep`); a start is the step's own report.
- Tests: `Tests/EditMode/ClothOwnCamerasTests.cs`, 14. A/B flags: `--no-cloth-far`, `--cloth-far=all`,
  `--cloth-job=run|abab|noflush`.

## Hall: Great Hall, Game and Third, x-left 1861x1026, 1x, others 0.8% GPU
Scene frames, mean / p95 / p99 ms, main thread.

| build | Game work | Third work | Third - Game |
|---|---|---|---|
| before 5c1ed92fa | 5.34 / 9.04 / 10.19 | 7.04 / 10.22 / 11.55 | +1.70 mean, +1.18 p95 |
| after ec61c4eef | 5.46 / 9.04 / 10.40 | 6.56 / 9.75 / 11.22 | +1.10 mean, +0.71 p95 |

Like for like (scene windows, both cameras): Game 5.41 (p95 8.13) to 5.42 (8.20); Third 7.11 (10.27) to 6.56 (9.48).
First person after: +0.46 mean, +0.13 p95 (no before run in this lane; B240 measured it).

Cloth tick in those Third windows (51 surfaces), ms a frame: pose 0.21 to 0.18; job on the main thread 0.60 to 0.29
(pack 0.14, wait 0.01-0.06, back 0.06); texel writes 0.26 to 0.06; upload 0.05; whole tick 1.49 to 0.95.

## kino07 cost: 15 s, exclusive, Third camera (13 C# surfaces, 8 far)
Main-thread work, mean / p95 ms, two passes each.

| build | cloth off | cloth on, far rule | cloth on, `--no-cloth-far` |
|---|---|---|---|
| before 5c1ed92fa | 3.50 / 5.70; 3.45 / 5.62 | 3.91 / 6.12; 3.91 / 6.09 | - |
| lane ec61c4eef | 3.51 / 5.65; 3.47 / 5.65 | 3.83 / 5.90; 3.84 / 5.91 | - |
| review 95440f518 | 3.48 / 5.65; 3.55 / 5.81 | 3.82 / 5.92; 3.89 / 5.95 | 3.85 / 5.86; 3.88 / 5.96 |

Review, on: posed 0.054, job 0.172 (waiting 0.126), bookkeeping 0.011, upload 0.040; cloth tick 0.37; GC 0 B.
**The far rule's own share is 0.00 ± 0.01 ms here** (on against `--no-cloth-far`, one build), and it never fires
in the hall. The lane's gain is the bone frame, the scheduled job and the job's texel writes.

## Look: kino07 self-test, PASS
| | before 5c1ed92fa | lane, rule on | review, rule on | review, `--cloth-far=all` | review, `--no-cloth-far` |
|---|---|---|---|---|---|
| x1: C# cloth from the game's, mean (p95); bind pose | 0.67 (1.97); 3.55 | 0.69 (2.06); 3.55 | 0.70 (2.06); 3.56 | 0.70 (2.06); 3.56 | 0.70 (2.06); 3.55 |
| x2 | 0.72 (1.95); 3.48 | 0.72 (1.95); 3.51 | 0.72 (1.95); 3.51 | 0.73 (1.95); 3.51 | 0.72 (1.95); 3.51 |
| x4 | 0.71 (2.06); 3.56 | 0.71 (2.06); 3.57 | 0.59 (1.92); 1.76 | 0.58 (1.92); 1.76 | 0.71 (2.06); 3.57 |
| x1 slip against its pin; fastest pin, units/s | 39; 164 | 0; 0 | 38; 163 | 37; 164 | 39; 163 |
| Third orbit: peak stretch (frame back), speed | 1.47 (1.03), 102 | 1.48 (1.03), 84 | 1.53 (1.03), 86 | 1.49 (1.03), 88 | 1.49 (1.03), 94 |
| Free orbit: peak stretch (frame back) | 1.41 (1.02) | 1.42 (1.02) | 1.41 (1.02) | 1.41 (1.02) | 1.42 (1.02) |
| switches: peak stretch, speed | 3.14, 62 | 2.55, 63 | 2.56, 132 | 4.03, 97 | 2.55, 95 |

The lane's slip and pin read 0: it counted every full-rate step as a start (review fix d2108ec7e). The x4 window's
make-up changes from run to run (c006 24k-82k samples, c003 in or out); per surface the means agree within 0.1.
With the lane's held frame, measured as drawn, the Third orbit failed at 4.08 (3.39 with `--cloth-far=all`).

## Where the rest is
With no C# cloth at all the tick still costs 0.09 ms a frame: the cloth list is rebuilt on every game update
(0.55 of the tick's 0.95 is stamped). Next levers: that rebuild, and a surface's state kept in job memory.

## Checks
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Cloth|Camera|BoxHold|HdSleeves"`: 208 cases, 206 passed, 0 failed, 2 skipped.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact (at ec61c4eef; the review changed no game path and did not
  rerun it).

## Owner check
Great Hall in Third person, walking past the other characters, and kino07: the cloth should move every frame, not
trail a walking character, and look as before near the camera.

## Left behind
`.scratch/cloth-own-cameras/`: this report, REVIEW.md, the scripts and logs (hall, kino07: before, after, review).
