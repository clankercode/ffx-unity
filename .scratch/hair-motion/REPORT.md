ready 986a6507e

# B442 hair-motion

## What changed and why
- **Party hair (item 1, all 7 profiles):** `PartyHairSolver.StepChain` pushed against the head's velocity and damped world velocity, so steady walks pinned back chains at their arc limit. Now spring and damping act on the offset from the moving rest tip; inertia comes only from the rest tip's clamped acceleration. Audit (Python port): walk drag +0.20 to +0.49 in all 7 profiles → about 0.005; stops still swing; 30/60/144 fps within 0.022.
- **HD strands (item 2, c107 braids):** stiffness 70/26 → 50/18, damping .55 → .45. After a stop: overshoot 0.245 → 0.313, late swing 0.029 → 0.062, at every frame rate.
- **FFX-2 hair (item 3):** ponytails hang from an unlisted pivot (94 on x2_c026, 110 on x2_c202), so the chain was dropped. `ChainBones` now walks through unmapped pivots. Audit of 4 FFX-2 models: only these 2 chains had the gap. x2_c026 now builds 5 chains (live log; 4 before). FFX-2 Yuna's Hair.0 was already intact. `Hair*` specs use a rest-relative spring (`HairSpring`). Cloth chains (B438) are unchanged.
- No native code touched. C#, not Lua: per-frame solver hot path.

## Tests (item 4: they fail on the old solvers)
New tests:
- steady walk keeps shape;
- stop swings and settles;
- frame rate (rewritten);
- braid swings on;
- ponytail starts at its pivot;
- FFX-2 hair keeps shape and swings.

Results:
- `tools/unity.sh check` OK.
- Filtered EditMode (brief filter + `AnimReaders`): 290 total, 265 pass, 0 fail, 25 skipped.
- Sweep 7 15 27: 3/3 PASS, exact; worst mean 9.2/255.

## Cost
x-left `--exclusive`, devsave 52 (kami01, 7 actors), `--selftest-hair-cost=6`; driver mean (p95/p99):
- **Before** (8b1c79200): 0.289 (0.335/0.483) and 0.290 (0.337/0.536) ms.
- **After:** 0.288 (0.330/0.465) and 0.291 (0.365/0.545) ms.
- GPU on = off (2.38 ms); 0 B allocated.

## Live runs (developer saves only)
- Devsave 73 (bvyt09): Yuna c002 walk; FFX-2 Rikku via `--x2-proto=c002:x2_c026` on x-boss.
- Devsave 52 (kami01): HD c107 with `--high-detail-field-models=on`.

## Stills (60 fps)
In `.scratch/hair-motion/stills/`:
- `yuna-{before,after}.mp4`
- `c107-{before,after}.mp4`
- `x2rikku-{before,after}.mp4`
- `*-sheet.png` contact sheets

## Follow-ups
- No devsave reaches the mtgz08/mtgz02 cutscenes, so c107 is shown idle in kami01 and x2 Rikku in bvyt09; owner check: braids in mtgz08.
- x2_c001 cloth chains name elements missing from the glb (90, 93, 102, 108, 115, 121): B438's.
