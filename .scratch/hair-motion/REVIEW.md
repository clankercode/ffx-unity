land with follow-ups
reviewed head ff0307ae8

# B442 hair-motion review (Opus, medium)

Merged ffxu-dev first (75971f4aa). One fix commit; the rest of the lane holds up.

## Findings

1. **Fixed: the stop swing depended on draw rate when the game moves in 30 Hz steps.**
   The game updates at 30 Hz and drawn frames interpolate, so the drawn rest velocity changes in steps, and the
   rest-tip acceleration (the inertia source) arrives as spikes whose size depends on fps. The lane's 30/60/144
   test moved the head smoothly per drawn frame, so it missed this. With stepped motion the party-solver stop swing
   was 30 fps −0.294, 60 fps −0.172, 144 fps −0.135; the FFX-2 spring 1.187 vs 0.750 at 60. Fix ff0307ae8:
   low-pass the rest velocity (τ = 1/30 s) in `PartyHairSolver.StepChain` and `ClothChainDriver.StepHairSpring`
   (shared `SmoothRestVelocity`). After the fix: about −0.43 at every fps, smooth or stepped. Two tests fail
   before and pass after (red run: unity-EditMode.BBnnixQQ.xml 2 failed):
   `PartyHairStopSwingsTheSameAt30_60_144FpsWhenTheGameMovesIn30HzSteps`,
   `Ffx2HairStopSwingsTheSameAtEveryDrawRateWhenTheGameMovesIn30HzSteps`.
2. **Stability (pure-function port of the solver, with the fix):** 20,000 random frames with dt 0..0.30 s
   (including 1e-7 and paused frames), ×16 motion and 9-unit jumps stay finite; worst |offset| 0.72 = the 0.72
   cap. A 250 ms hitch snaps above 0.30 s and holds below; pause holds. Snap/reset paths (jump > 10 units,
   gameDt > 0.30, non-finite, room change/cut, new ChainState on an FFX-2 costume switch, F7 rebuild) all clear
   `HasRestVelocity`/`RestPrimed`, so no old velocity carries across. A 180° head turn in 0.5 s peaks at 3.6-4.5°
   at 20-144 fps, settling the same way: no kick.
3. **Pivot walk census:** I parsed every canonical-swap model `BuildSpecsFromRigMap` sees (x2_c001, x2_c026,
   c043, c121) from the rig maps and glbs. Only x2_c026 Hair.0 changes, [75] → [94,95,96,97,98], and its chains go
   4 → 5. x2_c001 6/6, c043 6/6, c121 6/6, and every other chain is unchanged. Party/HD hair does not use
   ChainBones. Live, x-boss logs `retarget c002 -> x2_c026 ... chains=5`.
4. **Feel (live 60 fps clips, walk, turn and stop):** Yuna's hair follows the head with no wind-sock trail and no
   jitter. FFX-2 Rikku's ponytail is attached at the crown, hangs, and keeps its shape through the turn (before, it
   trailed flat). c107's HD braids hang with weight; c107 is idle in kami01 (not the leader), as the lane
   noted. The constants look right; no change suggested.
5. **Cost (x-left --exclusive, devsave 52 kami01, 7 actors, with the fix):** driver 0.291 / 0.292 ms mean
   (p95 0.336, p99 0.494/0.517), 0 B over 1318/1312 frames; GPU 2.364 ms on = off. Matches the lane's 0.29 ms.

## Checks
- `tools/unity.sh check`: FFXU compile ok (before and after the fix).
- Filtered EditMode (brief filter): 291 total, 266 passed, 0 failed, 25 skipped (unity-EditMode.JZ4n5mZJ.xml).
- Live, developer saves only: devsave 73 Yuna walk clip (x-left) PASS; devsave 73 `--x2-proto=c002:x2_c026`
  (x-boss hidden; x-left has no FFX2_Data.vbf) PASS; devsave 52 HD c107 (x-left) PASS. log-scan 0 exceptions.
- Sweep 7 15 27: 3/3 PASS, exact map/update matches, worst mean 9.222/255.

## Follow-ups
- Owner check: c107 braids in the mtgz08/mtgz02 cutscenes (no devsave reaches them).
- x2_c202 / FFX-2 Yuna were not in the census cache; check that its chain count is unchanged when available.
- x2_c001 cloth chains name elements missing from the glb (B438's).
- x-left's game folder has no FFX2_Data.vbf, so FFX-2 model runs need x-boss.

## Still paths (lead)
- `.scratch/hair-motion/review/live/{yuna,x2rikku,c107}-after-live.mp4` and `*-sheet.png`
- `.scratch/hair-motion/review/frames/*-compare.png`, `census.txt`, `stress.py`, `stepped2.py`, `turn.py`
