review anim-clip-overrides: land with follow-ups
cdcc56bf

# Review of lane B172 anim-clip-overrides (branch `lane/anim-clip-overrides`)

Reviewed the lane's code a1fc2b34 on the merged base 6c6cd526 (ffxu-dev f6edb821), then each fix below.
Paths are under `unity/FFXUnity/Assets/FFXU/` unless they start with `docs/`.
Test names without a file are in `Tests/EditMode/ClipOverrideTests.cs`.

## Findings and fixes (one commit each)

1. **Clips turned the wrong way on the game's own models** (the largest finding).
   `ClipLayerJob` drew a clip's turn as if the bones hung in the canonical clip frame.
   That holds for the stand-in only. The game's models (the c10x high-detail field models, B176's
   `BuildFromMatch`) hang y-down under an instance root turned half about z, so on them every clip
   was drawn upside down: a wave moved the hand down and back.
   - Fix e9729b91: `RetargetRig.ClipAlign` (`Runtime/Animation/RetargetRig.cs:93`, set at `:103`) is
     the skel to the canonical clip frame (identity for the stand-in). The job draws
     `F⁻¹ · Q · F · rest global` (`Runtime/Animation/ClipLayer.cs:86-87`, `:102`; task field `:37`;
     planner `Runtime/PoseJobs.cs:886`). The in-step check's sampler does the same
     (`Runtime/Animation/ClipStep.cs:116`, `:124`). `docs/modding.md` ("Rotations only, on the
     canonical rig") and `docs/dev-tools.md:1225` say so.
   - Test `AClipTurnsTheSameWayOnAModelWhoseBonesHangYDown` (`ClipOverrideTests.cs:414`): the
     stand-in re-expressed as the game's models. Before the fix the right arm went down (−2.43)
     where the stand-in's goes up (+2.42), 119.87° apart.
   - Live, hidden on x-boss, devsave 7: a probe mod registers the wave clip and reads
     `ffxu.anim.socket` ten times a second. Right hand minus head in world space (min … max):

     | build                   | character              | hand − head, y    |
     |-------------------------|------------------------|-------------------|
     | lane's code (6c6cd526)  | c101, the game's model | −5.92 … −4.12     |
     | reviewed head           | c101, the game's model | +0.42 … +2.63     |
     | lane's code             | stand-in c001          | +3.10 … +3.63     |
     | reviewed head           | stand-in c001          | +3.10 … +3.64     |
     | both                    | slot 1 (c105), no clip | −5.94, still      |

   - The lane's c101 in-step check passed on the same code: it compares the job with a sampler that
     uses the same formula, so it cannot see this (follow-up 5).
2. **Short loops stepped back or stood still at speed.** Between two updates the game's frame can
   wrap more than once on a loop no longer than the step (a 2-frame loop at ×2 and ×4). The lane's
   half-length rule took that for a step back, and a zero step (speed 0) was skipped, so the clip
   went back or froze for an update (worst case in the new test: 4.00 game frames).
   - Fix a2699b7d and 8fce4f20 (`ClipLayer.cs:355-366`): count forward by the step nearest the
     game's own (speed × span), whole loops included, a zero step included.
   - Test `AShortLoopStepsForwardAtEveryPhase` (`ClipOverrideTests.cs:193`): eight loop and step
     pairs at three alphas; the drawn frame is within 1e-3 of the game's.
3. **Sockets read a pose nobody drew.** With a ragdoll BodyOverride (B173) blending over a clip,
   `ApplyBonesJob` draws the blend, but the clip job recomputed the globals from the clip alone.
   - Fix 75e889f4 (`ClipLayer.cs:148-166`; task fields `:38-41`, `:70`; planner
     `PoseJobs.cs:887-888`): the globals are made again from the blended pose.
   - Test `TheGlobalsSocketsReadCarryTheRagdollOverrideBlendOverTheClip`
     (`ClipOverrideTests.cs:635`).
   - dcb73275: the follower test's job now carries the override array the job reads.
4. **A mod's replacement took a new id each time.** A mod registering the same key again (a script
   reload) spent one of its 64 registrations every time.
   - Fix e85d8026 (`Runtime/Animation/ClipOverrides.cs:99-101`): the same owner's replacement keeps
     its id; another owner's is still refused.
   - Test `Api6AModReplacesItsOwnRegistrationUnderTheSameId` (`Tests/EditMode/ModdingTests.cs:2013`):
     70 swaps, no refusal, one id, the mod's clear removes it, another mod's stays.
5. **Malformed clip files.**
   - e77eaf39: test `MalformedClipFilesAreRefusedWithAReason` (`ClipOverrideTests.cs:105`), 23
     inputs (NaN, non-unit, wrong counts, duplicate bones, huge numbers, broken JSON). All were
     already refused with a reason; the commit adds the test only.
   - 020a33c6: a deeply nested file crashed the batch editor (stack overflow in unmanaged code,
     `JsonUtility.FromJson` recurses natively). `AnimClip.NestsTooDeep`
     (`Runtime/Animation/AnimClip.cs:113`, `:148-156`) refuses it first with "nested too deep for a
     clip". Test `ADeeplyNestedClipFileIsRefusedNotFatal` (`ClipOverrideTests.cs:135`).
   - cdcc56bf: JsonUtility reads a number written in quotes, so that case is valid, not malformed.
6. **A pipe as the clip asset would hold the main thread.** `File.Exists` is true for a FIFO and
   the read blocks at the open.
   - Fix 58edf232: `ModHost.RegularFile` (`Runtime/Modding/ModHost.Api6.cs:279`) opens without
     blocking and takes the size by `lseek`; only a regular file passes (`:131`).
   - Test `Api6APipeInTheModsFolderIsRefusedNotRead` (`ModdingTests.cs:2046`).

6c6cd526 is the merge of ffxu-dev, not a fix.

## Checks (on cdcc56bf)

- `tools/unity.sh check`: ok.
- `tools/unity.sh test EditMode "ClipOverride|Modding|Retarget|PoseBatch|Anim|HdFaces|ModelDetail"`:
  201 tests, 198 passed, 0 failed, 3 skipped. On the merged lane code 6c6cd526: 194, 191, 0, 3.
- `tools/unity.sh build linux64`: ok (Mono).
- In-step check, hidden on x-boss, the anim-wave pack, devsave 7:

  | case                      | result | frames        | worst gap | backward | still | worst pose |
  |---------------------------|--------|---------------|-----------|----------|-------|------------|
  | stand-in 60 fps ×1 ×2 ×4  | PASS   | 361 each      | 0.00000   | 0        | 0     | 0.0000°    |
  | stand-in 144 fps ×1 ×2 ×4 | PASS   | 854, 857, 860 | 0.00000   | 0        | 0     | 0.0000°    |
  | c101 60 fps ×1 ×4         | PASS   | 359, 361      | 0.00000   | 0        | 0     | 0.0000°    |

  Every run had `fading = 0`: no live case crossed a fade (see "Not verified").
- `tools/xleft.sh sweep 7 15 27` on x-left: 3/3 PASS, 3 exact map and update matches, means
  9.212 / 6.897 / 6.667 of 255 (the same as on the merged lane code: 9.248 / 6.896 / 6.666).
- Bench, x-left, exclusive, 20 s, one round each. Frame time as work (main-thread work minus the
  present wait, render thread, GPU):

  | run   | frames | main work mean / p95 / p99 | render mean / p95 | GPU mean / p95 |
  |-------|--------|----------------------------|-------------------|----------------|
  | plain | 4821   | 3.778 / 5.083 / 5.588 ms   | 1.230 / 1.630 ms  | 2.954 / 4.125 ms |
  | pack  | 4843   | 3.766 / 5.029 / 5.545 ms   | 1.231 / 1.607 ms  | 2.931 / 3.997 ms |

  The pack costs nothing measurable. On the merged lane code, two rounds: pack minus plain main
  −0.013 ms mean, p95 +0.019 ms, GC +0.035 KB a frame (within the round spread).
- No change without a mod, by reading: `PlanClipLayer` runs only with a registration or a fade
  left (`PoseJobs.cs:793`) and the job only with tasks (`:823`); that path allocates nothing.
- Native-array lifetime, by reading: the batch completes its job chain in the same frame
  (`PoseJobs.cs:843`) before any registration changes the clip array (`ClipOverrides.cs:152-171`).
- Lua budgets: the probe's 8 socket calls every 6 updates ran without a refusal.
- The filter's three failures on the way (a zero step, the follower test's job, a quoted number)
  are the fixes 2, 3 and 5 above.

## Not verified

- The fades live (the game's hokan and the 4-frame registration fade): EditMode tests only.
- No picture of a clip on a game model: the evidence is the socket numbers in finding 1.
- The watcher-only reload (a1fc2b34) was not run live.
- No IL2CPP build. By reading there is no reflection on the hot path.
- "Bit-identical without a mod" is by reading and the unchanged sweep means, not a pixel
  comparison against a ffxu-dev player.

## Follow-ups

1. `ModRuntime.RegisterClipOverride` reads the clip again by path after `AnimOverride` has checked
   it (`Runtime/Modding/ModRuntime.cs:912`). Read it once, inside the check.
2. B62's readers have the shape a pipe would block: `Runtime/Modding/ModHost.cs:283`, `:329`,
   `:360` and `ModHost.Api2.cs:292`, `:588`, `:594`. `ModHost.RegularFile` is the guard.
3. `JsonUtility` recurses natively: any other place that parses untrusted JSON with it needs a
   depth guard like `AnimClip.NestsTooDeep`.
4. `ClipOverrides._native` (`ClipOverrides.cs:49`) is freed on quit and by the tests' reset only;
   an editor domain reload with a clip registered leaks it.
5. The in-step `clip:` pose check shares the job's formula, so a wrong frame passes it. Add one
   that does not depend on the formula (a socket that must be above another for the sample pack).
6. A live fade case for the in-step check: a motion change and a registration while on screen.
7. Commit a2699b7d's message says nothing changes where the old rule already went forward; that is
   true only with 8fce4f20.

## Run folders and what is left in `.scratch/`

- Run folders are removed from both boxes: the review's own (`anim-clip-overrides-review`, 499M on
  x-left and 923M on x-boss) and the worktree's default one on x-boss (`anim-clip-overrides`,
  456M). The default one was mine too: the first probe script did not set `FFXU_XLEFT_DIR`, so it
  recreated that folder today. Nothing in it was older than today.
- Left in `.scratch/`:
  - `anim-clip-overrides/review/` (1.1 MB): scripts, logs, the probe pack, the in-step, sweep and
    bench outputs, the old and new build probe outputs.
  - `xleft/` (8.2 MB, 85 player logs; 18 from this review).
  - `unity-EditMode.*.xml` and `unity-*.log.*`: Unity run results (this review's last filter is
    `unity-EditMode.fxFWLpRw.xml`).
  - The lane's own files (`REPORT.md`, `REVIEW-PROMPT.md`, its evidence) are untouched.
- `.build/player/linux64` (183 MB) holds the player built from cdcc56bf.
- Nothing derived from the game was committed; the probe pack lives in `.scratch/` only.
