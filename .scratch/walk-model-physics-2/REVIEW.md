land with follow-ups
reviewed head 09b8cf2a3

# B534 walk-model-physics-2: review (independent, glm-5.4; the fixes are the reviewer's)

Reviewed head 09b8cf2a3 (the lane's ready 9e883e0c0 with ffxu-dev merged). Final head, the one to land: a165d790e.
Commits on top, on lane/walk-model-physics-2:

- 792c67a91 the body wins last on a start too (`--no-cloth-body-last`, ClothBodyLastTests)
- 6e642f593 the hang sampler logs per window (walk start / walk steady / stand)
- 2dd50db8f a character's own model and outfits are never foreign (test)
- c7877d8a3 the body's last word moves, it does not throw (the review's fix; reverted)
- 5587f67e7 the substeps end with the tether again (the review's try; reverted)
- a165d790e the substeps end with the body again (the lane's order, kept)

## Findings

1. `ClothFallback.Foreign` is right. Only two different party characters count (c001 via c101, x2_c001, c043 on c002 keep the game's cloth path; NPCs never). Test 2dd50db8f. The game path adds `IsCrossCharacter` string compares and a cached `BodyOf`, no allocation. No native file is in the diff. The walker was already on the C# fallback in release 244 in all three looks (Fallback x17 / x16 / x13), so Classic is not moved onto another path; the fallback's own rules now apply to it. Classic untouched, by run: the sweep on the final head is 3 of 3 exact against the oracle.
2. What the sampler measures: one angle per surface per frame, from the pins' centroid to the free slots' centroid (0 plumb, 180 above). It is not a per-arm angle. Depth is a share of the capsule radius. It does measure what it says; the lane's first version mixed the walk's start and stop into the steady walk.
3. Sleeve angle per window on the final head (walker Yuna c102 on c001, mcfr02; sub 10 and sub 11, mean / p95, degrees). x0.5 walk steady: 16.6-19.5 / 28.7-33.7 and 15.0-23.2 / 27.8-41.0; stand 17.1 / 27.2 and 12.3-12.7 / 23.1-23.5; walk start 19.6-24.4 / 35.3-40.2 and 12.7-13.8 / 21.4-22.8. x1 walk steady: 18.6 / 32.3 and 14.6 / 25.0; stand 11.3 / 19.8 and 7.0 / 18.0; walk start 34.7 / 56.6 and 14.3 / 22.8. The brief's p95 of 30 or less is met in the stand and in about half of the steady walks, missed in the rest; the whole-walk p95 of 48-55 that the lead read can only come from the start of the walk, the one window above 41.
4. The lane's closing `Collide` is what keeps the drawn frame outside the body, and it stays. The review took it out for one commit (5587f67e7): that head fails the lane's own test (0.137 of a radius against 0.016), and in the walker the deepest free slot is 0.93 of a capsule radius at x1, 0.60 at x0.5, 0.70 at x2, 0.61 on one frame of a fast turn (stick 1, x2), 0.54 at x4. With the pass (the final head): 0.03-0.08 in 13 runs.
5. The throw: a substep's speed is its end position against its start, so the lane's push after the closing passes leaves a pushed slot at depth / substep. In one batch of 8 first runs at x0.5 on the reviewed head, 2 sent the walker's cloth above its pins for about a second at the first frames of the walk (worst 6-frame mean hang 179 and 176 degrees; normal 82-87); 0 of 6 with the pass off; no clip run showed it, so there is no picture. On the final head (the same push) 12 first runs at x0.5 show none (82-87), 4 with the start's `Collide` and 8 with `--no-cloth-body-last`, so it is rare and intermittent: 2 of 20 first runs in all. The review's fix (c7877d8a3: the speed is taken before the push, the push takes the slot's speed along it) removed it in 8 of 8, but made the walker's sleeves ride up the arms at x0.5 (stand 54 degrees against 17, steady p95 75 against 33; x1 unchanged) for a reason the review did not find. It is not on the head.
6. Hair and Kimahri's tail (brief items 1-2) are covered, but the final report has no numbers for them. Review's numbers: real Yuna in bvyt09 (devsaves 73 and 74, leader c002): strand resets 0, tip swing p95 0.104/0.113 at x0.5 and 0.167/0.158 at x1, game cloth Transfer x9 plus Fallback x4, depth 0.00. Walker Kimahri (c104): tip swing p95 0.159/0.186/0.400, resets 0/0/1, tail down behind in the side still; one surface (sub 3, not decoded) is 0.30-0.34 of a radius deep in its body.
7. Tests: the lane's 6 new tests fail 6 of 6 on the old code. The two garment failures (c008, c005) show the same messages on ffxu-dev and on the branch in runs with the incomplete hd-sleeves census folder; that they happen only with that folder is the lane's statement, not verified here. The review's two tests (a start ends outside the body, the per-frame depth equals the list's) are written against the lane's start, which ends with the tether pass; they were not re-run on the old code.
8. Capsules are posed once per frame, not between substeps. At x2 and x4 a sleeve can be 0.3-0.6 of a radius inside for a frame or two.
9. c121's dress at 0.959 deep is the same on c002 and on c001 (pre-existing, B469).

## Fixes

- 792c67a91: both twins end a start (a cut, a warp, a load, a room change) with the body; the start then gives every slot speed zero, so that push is a place, not a speed. `--no-cloth-body-last` turns it off. `ClothFallbackJob.Deepest` reads the drawn depth without allocating. Two tests in ClothBodyLastTests.
- 6e642f593: `WalkModel.HangWindow` (walk start = first 0.5 s of game time, walk steady, stand); `--walk-trace=DIR` writes hangs.csv without a clip's frames; `--walk-seconds=S`.
- 2dd50db8f: test only.
- c7877d8a3, reverted: red test (two rigs, one substep, the switch off and on): a pushed slot was 65.7 units/s faster than the lane's order leaves it; after the fix 0.0. Reverted for finding 5.
- 5587f67e7, reverted: the lane's closing `Collide` taken out of the substeps; wrong for finding 4.
- a165d790e: the lane's order back in both twins, with a comment that says what the pass buys and what its speed costs.

## Checks (on the final head a165d790e unless said otherwise)

- `tools/unity.sh check`: exit 0, compile ok
- filter check (`--base ffxu-dev`): exit 0; it selects all 7 test classes with lines added on the branch (ClothBodyLastTests, 2 tests; ClothChainCensusTests and five more)
- EditMode with the filter below: total 295, passed 285, failed 0, skipped 10 (the census skips). The head before it, 5587f67e7: 295 / 284 / 1, the lane's own skirt test.
- `tools/unity.sh build linux64`: exit 0
- the lane's new tests on the old code: 6 run, 6 failed (red-lane.xml)
- walk self-test: exit 0, 27 lines, 14 pictures (Yuna, Auron and Rikku in Classic, Remastered and Remastered HD; Yuna's wedding dress; the x2 thief)
- sweep `7 15 27` on x-left: 3/3 self-checks PASS, 3 exact map/update matches, median / worst mean RGB 6.893 / 9.262
- x-left side clip, Yuna then Kimahri at x1: exit 0, 500 frames
- first runs on x-boss, x0.5: 12 runs, worst 6-frame mean hang 82-87 degrees, no flip; x1: 75. Deepest drawn slot 0.03-0.08 of a radius in all 13.
- cost (x-left, exclusive, vsync off, `--walk-cost=8`, devsave 7): main-thread work mean/p99 4.060/6.820 ms with the closing pass, 4.056/6.723 without it, 2.825/5.805 with no walker; GPU 3.91 against 3.13. The pass costs nothing measurable. The diagnostics run only in the self-test; no per-frame string or array allocation was found.
- `git diff --name-only ffxu-dev...HEAD`: 19 files, all .cs, .md and .meta; no picture, frame, clip or dump.

Filter: `Cloth|HairStrand|WalkModel|PartyHair|Costume|X2|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard` (also in `.scratch/walk-model-physics-2/filter.txt`).

## Implementer quality (Opus)

Good: the cause was found and fixed at the source (the cloth's own retention and compression on a cross-character surface), the Foreign rules are narrow and right, the new tests fail on the old code, the closing `Collide` is the right call and is guarded by a test, and the report says plainly that the sleeve angle misses the brief's number and lists its follow-ups. The per-frame depth and hang measures made the lane's own claims checkable, which is how findings 2-4 came out. Weak: the "depth 0.00" claim was not checked against the drawn frame (it holds: 0.03-0.08 with the pass, up to 0.93 without it); the first sampler mixed the walk's start and stop with the steady walk; the final report dropped the hair and tail numbers that round 1 had; the census-folder explanation of the two garment failures is stated but not shown; and the closing pass's throw at x0.5 (finding 5) did not show in the lane's batches. Careful, honest work; the gaps are in what was measured and reported, not in the code's structure.

## Follow-ups

1. The throw of the closing `Collide` (finding 5): cap the speed its push gives (depth times 60 instead of depth over the substep, or a clamp) and measure the sleeves at x0.5 and x1. The review's "no throw at all" variant is not usable: the sleeves ride up at x0.5.
2. Capsules between substeps (finding 8), so x2 and x4 do not put a sleeve inside for a frame.
3. The first 0.5 s of a walk and the stop (finding 3): the remaining part of the brief's number.
4. Kimahri: decode which surface sub 3 is and why it sits 0.30-0.34 of a radius deep in his body (finding 6).
5. The census folder: complete it, then the two garment tests (c008, c005) should pass without a skip.
6. Rig maps for the x2 models (the lane's own), c121's dress (finding 9).
7. The final report should carry the hair and tail numbers.

## Owner check

Macalania mcfr02, walking model on, Yuna then Kimahri, x0.5 and x1: hair calm (no strands thrown, none reset), sleeves hang along the arms and swing with them, skirt outside the legs, Kimahri's tail moves with him. Look at the first second of each walk and at the stop: the skirt must not jump up, and the sleeves must not stick out. At x0.5 that jump was seen in 2 of 20 first runs across the review, for about a second; please say if you see it. Please also look at the Classic look, which runs the same C# cloth.

## Stills

- `.scratch/xleft/fin/` (14 walk self-test pictures on the final head: `yuna-classic.png`, `yuna-remastered.png`, `yuna-remastered-hd.png`, `auron-*`, `rikku-x2-thief-*`, `yuna-wedding-*`)
- `.scratch/xleft/walk-shots/hair-yuna-x1.png`, `.scratch/xleft/walk-shots/hair-kimahri-x1.png` (side stills at x1, taken on the reviewed head)
- `.scratch/walk-model-physics-2/review/sheet-clip-side.jpg` (strip of the x1 side clip; too dark to judge the cloth)
