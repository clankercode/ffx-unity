land with follow-ups
reviewed head 797eefc82

# B241 cloth-own-cameras: REVIEW

Final head c75c2403b (7 review commits on 797eefc82). The lane's look check passed only after fix 1: measured as
drawn, the lane's held frame failed it (Third orbit 4.08, gate 3). The aim stays missed by 0.10 ms, and the far rule,
the lane's second idea, saves nothing measurable (follow-up 1).

## Findings and fixes
1. **The frame between two half-rate steps drew stretched cloth** (63a3ba0a2, tests 95440f518). Its free slots were
   drawn straight ahead of their state at the last step's velocity; a pin that moved since was not in that velocity,
   so the edges to it drew at 4-9x on the kino07 orbit (rule on: Third orbit 4.08, 0.20 % of edge-steps over 1.3x;
   `--cloth-far=all`: 3.39, x1 peak stretch 9.18, x2 17.22). The lane measured no held frame (edges 0, stretch 0,
   left out of the accuracy), so its checks passed. Now a sub-step's constraint passes hold over the places a held
   frame draws (edges, tethers, capsules packed for holds too); measured, written and counted from them. After:
   Third orbit 1.53 (lane 1.48, full rate 1.49), `--cloth-far=all` 1.49, x1 peak stretch 1.81.
2. **Every full-rate step was counted as a start** (d2108ec7e). `AfterJob` was passed `start = kind == Full`, so
   `Snapped` was true each frame for every surface near the camera (hall window: "started 51.00 a frame"), slip was
   forced to 0 and the pins' speed never recorded: two of the self-test's checks were blind (lane: slip 0, fastest pin
   0; before the lane 39 and 164). A start is now the step's own report. After: slip 38, fastest pin 163.
3. **A teleport on a held frame was drawn a frame late** (4ad6e017d). No warp test ran there. Also there: the warp
   limit's time is now the frame's lag (it was 0 on the first held frame, a teleport-sized limit), and a hold that
   begins again skins its free slots from this frame's skin (it settled from the old place's).
4. **A bone frame was shared over different skeletons** (28d9d0d63). Two surfaces of one renderer with other bones
   or bind poses (a mesh swapped in place, a replaced bone) read the first one's matrices. Shared only over the same
   bones and bind poses now.
5. **A step in flight whose buffers were freed** (d2108ec7e). `ClothFallbackJob.Dispose` between schedule and
   complete left `CompleteStep` reading freed results. It returns nothing now, and the job's own `Complete` is safe
   too; two tests. Also `Free(Texture2D)`: `Destroy` in play, `DestroyImmediate` in the editor.
6. **A renderer's bones replaced mid-room**: `st.Bones` is read at `Prepare` on a mesh change only; no product path
   replaces a model renderer's bones (only `StandInHumanoid` assigns them, before cloth). Nothing to fix.
7. **The report's numbers** hold against the logs: hall Third +1.10 ms mean over Game (p95 +0.71; before +1.70 and
   +1.18), like for like Third 7.11 to 6.56; kino07 x1 0.69 against 0.67; cost on 3.83/5.90 and 3.84/5.91; others'
   GPU 0.5-0.9 %. Two corrections: there is no "before First" run in this lane (+0.46 is B240's to compare), and
   the lane's slip and pin numbers were 0 (finding 2).
8. **The far rule's own share is 0.00 ± 0.01 ms.** On one build, rule on against `--no-cloth-far`: main work
   3.82/3.89 against 3.85/3.88, cloth tick 0.37 both (kino07, 8 of 13 surfaces far). The lane's own before and after
   agree (on minus off 0.32-0.37 in every run). It never fires in the hall (far 0.0). The gain is the bone frame, the
   scheduled job and the job's texel writes.
9. **"About 0.4 ms of the tick my stamps don't cover"**: `Tick` outside `StepFallbacks`, the cloth list rebuilt on
   every game update (native `ClothInto` and the actor-by-binding loop). With no C# cloth at all the tick costs
   0.087-0.092 ms mean and 0.6 at p95 (0.10 with 13 surfaces at x2). Not fixed: it needs a stamp inside `Tick` and a
   hall rerun. Follow-up 2.

## Tests
- `ClothOwnCamerasTests`: 14 (the lane's 6, 8 from the review). `tools/unity.sh test EditMode
  "Cloth|Camera|BoxHold|HdSleeves"`: 208 cases, 206 passed, 0 failed, 2 skipped (lane: 200, 198, 0, 2).
- Each rule broken in turn (`review-mut.py`, file restored and compared after): the lane's, spot-checked three:
  bones read once (`once`) fails `SurfacesOfOneRendererReadEachBoneOnce`; job texels at the surface place (`texels`)
  fails `TheJobWritesTheAtlasTexelsAsTheManagedWrite`; a far character steps at half rate (`kind`) fails
  `AFarSurfaceStepsEveryOtherFrame...`. The review's: `share`, `holdwarp`, `holdskin`, `copyback`, `books`, and for
  fix 1 `holdpass` (fails `AHeldFrameKeepsItsClothWithAPinThatMoved`) and `ahead` (fails
  `AHeldFrameDrawsItsClothAFrameAheadAtItsVelocity`). With the constraints in place the lane's far test no longer
  sees `ahead` alone.
- Not unit-tested: capsules on a held frame (the test topologies have none); the live runs cover it.

## Players (x-left through `tools/xleft.sh`, build from 95440f518)
- Look, rule on: PASS. Third orbit 1.53 (lane 1.48), 0.04 % of edge-steps over 1.3x (0.03 %); Free 1.41; x1 0.70
  (p95 2.06) against the bind pose's 3.56 (lane 0.69, before 0.67); x2 0.72; x4 0.59; switches 2.56.
- Look, `--cloth-far=all`: PASS. Third 1.49; x1 0.70; x4 0.58; switches peak 4.03 (lane 2.58): forced far on
  close-up characters in the switch phase, a checks-only flag.
- Look, `--no-cloth-far`: PASS. Third 1.49; x1 0.70; x2 0.72; x4 0.71.
- Before fix 1, the lane's held frame measured as drawn (4f1c21a3d): FAIL, Third orbit 4.08 and 3.39 (`rv-look*`).
- Cost, 15 s exclusive, main work mean / p95: off 3.48/5.65 and 3.55/5.81; on 3.82/5.92 and 3.89/5.95 (lane 3.83/5.90
  and 3.84/5.91); rule off: on 3.85/5.86 and 3.88/5.96. On: posed 0.054, job 0.172 (waiting 0.126), bookkeeping
  0.011, upload 0.040; cloth tick 0.37; GC 0 B.
- Others' GPU: 0.5-0.9 % on average, 1.6 % at most. Both boxes cleaned.

## Not verified
- The hall was not rerun: the lane cleaned its run folder and the owner's save copy is gone from the box. Its table
  is the lane's at ec61c4eef. Fixes 2-5 do not change the hall's path (no character is far there); its "started"
  window line will now read about 0 instead of 51.
- The sweep (3/3 exact) is the lane's at ec61c4eef; the review changed no game path.
- No image was opened.

## Follow-ups
1. **The far rule**: no measured gain (finding 8) against a half-rate step in 1/30 s sub-steps and the held-frame
   code. Decide whether it stays on by default or off (`--no-cloth-far`) until a scene shows a gain.
2. **Cloth list rebuilt every game update** (finding 9): stamp it, then rebuild on change. The hall's unstamped
   0.4 ms a frame.
3. A surface's state in job memory: pack and the copy back go (about 0.2 ms in the hall).
4. The self-test's x2 and x4 accuracy windows change make-up from run to run (c006 24k-82k samples, c003 in or out),
   so x4 reads 0.58-0.76: fix what the windows cover.
5. After landing: the hall's Third and First table on the landed build, and a First "before" run.

## Owner check
Great Hall in Third person, walking past the other characters, and kino07 with the party at a distance: cloth on
small far characters should move every frame, with no sleeve left behind when an arm swings, and look as before
near the camera.

## Left behind
`.scratch/cloth-own-cameras/` (6.5 MB): REVIEW.md, REPORT.md, REVIEW-PROMPT.md, the lane's and the review's scripts,
`logs/` (hall and kino07 before and after; `rv-*` before fix 1, `rv2-*` after; `rv-check*.log`, `rv-mut.log`,
`mut-*.log`, `rv-run*.log`).
