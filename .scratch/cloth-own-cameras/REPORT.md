ready ec61c4eef

# B241 cloth-own-cameras: REPORT

**The aim is missed by 0.10 ms.** The Great Hall in Third person costs +1.10 ms of main-thread work over the Game
camera (was +1.69), so the rule line still says OVER. p95 is within: +0.71 ms (was +1.18). Nothing else moved: the
look self-test passes with B208's numbers, the sweep is exact, compile and 198 tests pass.

## Changes
Commits 8872886b3, 4103f3c8a, 990da91a7, b2dd969ac, ec61c4eef. Paths under `unity/FFXUnity/Assets/FFXU/`.

- Pose: `Runtime/Effects/ClothFallback.cs:1083` (`PoseShared`; `BoneFrame` :1132). Each renderer's bones are read
  once a frame for all of its surfaces.
- Writes: `Runtime/Effects/ClothFallbackJob.cs:480` (`WriteTexels`). The job writes the atlas texels; the main thread
  copies a surface once (`ClothView.cs:914`).
- Job: `ClothFallbackJob.cs:152` (`Pack`), `:245` (`Schedule`), `:272` (`Complete`).
  `Runtime/Effects/EffectsRuntime.cs:73` and `:98` schedule it before the effects' work of the frame and complete it
  after (`ClothView.cs:709` `StepFallbacks`, `:847` `CompleteStep`). `:262` flushes the job system's batch: without
  that the workers began the step only when the main thread came back for it.
- Far rule: `ClothFallback.cs:122-231`, decided in `ClothView.cs:1006` and `:1032`. Under 80 pixels of body height on
  the drawing camera (back to every frame at 104) a character's cloth steps every other frame, over both frames'
  game time, in substeps of 1/30 s. The frame between draws the cloth ahead of the last step at that step's velocity,
  so it moves every frame and does not trail its pins. The step back near covers the time the held frames owed.
  Forced and off-screen characters are never far. A/B flags: `--no-cloth-far`, `--cloth-far=all`,
  `--cloth-job=run|abab|noflush`.
- Tests: `Tests/EditMode/ClothOwnCamerasTests.cs`, 6 tests: bones read once; job texels as the managed write, and its
  clears; the half rate moves every frame and leaves without a pop or a jolt; scheduled and completed apart; the
  rule's two sizes and the body's size on screen.
- Counters: `Runtime/SelfTests/CameraCutsceneSelfTest.cs:1683` (window line), `HdSleevesSelfTest.cs:627`
  (`cloth split` lines); `Runtime/Effects/README.md:41`.

## Hall: Great Hall, Game,Third, x-left 1861x1026, 1x, others 0.8 % GPU
Scene frames, mean / p95 / p99 ms. Same save and flags as B240 (`hall.sh`).

| build | Game work | Game render | Game GPU | Third work | Third render | Third GPU | Third - Game |
|---|---|---|---|---|---|---|---|
| before 5c1ed92fa | 5.34 / 9.04 / 10.19 | 1.12 / 1.42 / 1.64 | 4.65 / 5.35 / 5.70 | 7.04 / 10.22 / 11.55 | 1.24 / 1.58 / 1.92 | 4.68 / 5.07 / 5.30 | +1.70 mean, +1.18 p95 |
| after ec61c4eef | 5.46 / 9.04 / 10.40 | 1.11 / 1.41 / 1.62 | 4.66 / 5.31 / 5.65 | 6.56 / 9.75 / 11.22 | 1.23 / 1.58 / 1.89 | 4.68 / 5.11 / 5.33 | +1.10 mean, +0.71 p95 |

Like for like (scene windows both cameras drew: Game 16 windows 1915 frames, Third 13 windows 1559): Game work
5.41 (p95 8.13) before, 5.42 (8.20) after, cloth 0.36 both; Third 7.11 (10.27) before, 6.56 (9.48) after.
First person after: +0.46 mean, +0.13 p95, both within.

Cloth tick in those Third person windows, ms a frame (51 surfaces, 2,444-2,458 vertices):

| step | before | after |
|---|---|---|
| pose: bones, far decision | 0.21 | 0.18 |
| job on the main thread: pack, waiting for the workers, state back | 0.60 | 0.29 (pack 0.14, wait 0.01-0.06, back 0.06) |
| texel writes | 0.26 | 0.06 |
| atlas upload | 0.05 | 0.05 |
| whole tick | 1.49 | 0.95 |

Each step was measured in the hall (Third minus Game, mean): bones, job texels, scheduling and the far rule without
the flush (b2dd969ac) +1.46, with the main thread waiting 0.39 ms; the flush (ec61c4eef) +1.10.

## kino07 cost: 15 s, exclusive, Third camera (13 C# surfaces, 642 free slots, 8 of the 13 far)
Mean / p95 ms, two passes each (this pass prints no p99).

| | off before | on before | off after | on after |
|---|---|---|---|---|
| main work | 3.50 / 5.70; 3.45 / 5.62 | 3.91 / 6.12; 3.91 / 6.09 | 3.51 / 5.65; 3.47 / 5.65 | 3.83 / 5.90; 3.84 / 5.91 |
| render | 1.01 / 1.34; 1.03 / 1.36 | 1.01 / 1.32; 1.02 / 1.35 | 1.02 / 1.36; 1.04 / 1.37 | 1.02 / 1.35; 1.03 / 1.36 |
| GPU mean | 3.26; 3.27 | 3.51; 3.53 | 3.26; 3.27 | 3.49; 3.50 |
| cloth tick | 0.09 / 0.61; 0.09 / 0.62 | 0.44 / 0.99; 0.44 / 0.99 | 0.09 / 0.62; 0.09 / 0.64 | 0.37 / 0.79; 0.37 / 0.79 |

After, on: posed 0.053, job 0.168 (waiting 0.124), bookkeeping 0.009, upload 0.040; GC 0 B a frame.

## Look: B208's kino07 self-test, PASS in all three runs

| | HEAD (B208) | after, rule | after, `--cloth-far=all` |
|---|---|---|---|
| x1: C# against the game's cloth, mean (p95); bind pose | 0.67 (1.97); 3.55 | 0.69 (2.06); 3.55 | 0.69 (2.06); 3.55 |
| x2 | 0.72 (1.95); 3.48 | 0.72 (1.95); 3.51 | 0.73 (1.95); 3.51 |
| x4 | 0.71 (2.06); 3.56 | 0.71 (2.06); 3.57 | 0.76 (2.06); 3.56 |
| peak stretch x1 / x2 / x4 | 1.70 / 1.86 / 2.05 | 1.86 / 1.65 / 2.02 | 1.78 / 2.12 / 2.05 |
| switches: peak stretch, peak speed | 3.14, 62 | 2.55, 63 | 2.58, 111 |
| Third orbit: re-entries, peak stretch (re-entry), speed | 6, 1.47 (1.03), 102 | 6, 1.48 (1.03), 84 | 6, 1.49 (1.03), 85 |
| Free orbit: peak stretch (re-entry) | 1.41 (1.02) | 1.42 (1.02) | 1.42 (1.02) |

Near the camera nothing changes but the timing of the job: the solver code and its steps are the same.

## Where the rest is
The far rule never fires in the hall (far 0.0 a frame: every body is over 80 pixels), and where the job is hidden it
saves the main thread little (a held frame skips the state copy back). Per frame with 51 surfaces the stamps above
sum to 0.55 of the tick's 0.95. The list rebuild on every game update is the likely rest: with no C# cloth at all the
tick still costs 0.09 ms a frame and 0.6 at p95, in both cameras. Next levers: a surface's state kept in job memory
(pack and the copy back go, about 0.2 ms) and that rebuild path.

## Checks
- `tools/unity.sh check`: FFXU compile ok.
- `tools/unity.sh test EditMode "Cloth|Camera|BoxHold"`: 200 cases, 198 passed, 0 failed, 2 skipped.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches (exact before too), within 12/255.

## Owner check
Great Hall in Third person, walking past the other characters, and kino07: the cloth should move every frame (no
30 Hz stepping), not trail a walking character, and look as before near the camera.

## Left behind
`.scratch/cloth-own-cameras/`: this report, the lane's scripts, and the before and after logs (hall, kino07). Both
boxes are clean (the run folder with the save copy is gone), and the two local player builds are deleted.
