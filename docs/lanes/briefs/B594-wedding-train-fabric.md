# B594 wedding-train-fabric: Yuna's wedding train moves like jelly, not fabric

Owner report, build 285, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-22b/reports/2026-12-22_0903_hiku05/` (Airship corridor `hiku05`, map 265, field, ×1):
   "yuna's wedding train is kinda like a jellyfish in elasticity and movement. would be nice if it were a bit more
   like fabric." In the screenshot Yuna stands in the wedding dress; the train is spread wide on the deck behind and
   beside her, like a flat sheet.

## What is known

- The train is a set of cloth chains: `Runtime/Animation/ClothChains.cs` (chain physics, floor rule), the driver,
  `Runtime/Effects/ClothFallback*.cs`, `ClothView.cs`. Earlier lanes: B469 wedding-dress-cloth, B577 cloth-round
  (train edge), B585 wedding-train-floor (floor rule, SmoothRestPush, rest carry; owner check 532). Read their BACKLOG
  entries and evidence under the main tree's `.scratch/landed/` (read only).
- "Jellyfish" points at the chain settings, not the floor: springy stretch (links that lengthen and snap back), slow
  wobbling settle (low damping, high stiffness toward the rest pose), and the whole train pulsing together. Fabric
  hangs and drags: links barely stretch, it follows the body with a little lag, it folds and settles without
  bouncing, and the end drags on the floor.
- B585 follow-ups still open: (a) the 0.05 deck bounce (`ATrainOnDeckPlatingOverADropDoesNotJump` [Ignore]d), (e)
  SmoothRestPush may make pulls slow to let go. Both may be part of the jelly look.

## Do

1. Measure first, at ×1 and ×2, in hiku05 and on the deck (hiku19), walking, turning and standing: per link,
   stretch against rest length (max and RMS), how long the train takes to settle after she stops and how many times
   it overshoots, and how far the tip lags. Take 60 fps clips before any change.
2. Make the train behave like fabric, for every cloth chain that uses the same settings class (not only this
   dress): near-inextensible links (length constraint), critical or over-damped settling (no overshoot), less pull
   toward the rest pose so it hangs by gravity, and any bend/fold stiffness that reads as cloth. Keep B585's floor
   rule (no clipping, tail on the plating) and keep the back feathers still while she stands.
3. Tests that fail first: link stretch under a walk-turn-stop trace stays under a limit, and the settle after a stop
   has no more than one overshoot above a small amplitude. Fix B585 follow-up (a) if it is the same cause.
4. Cost: cloth main-thread time before and after (x-left ABAB), mean and p95.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`, then
  `tools/unity.sh test EditMode "<filter>"` (Cloth|Wedding|your new tests).
- Live: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/wedding-train-fabric` on x-left, developer saves only (Yuna in the
  wedding dress), 60 fps clips before and after at ×1 and ×2 in hiku05 and hiku19, Remastered. Sweep `7 15 27`.
- List every clip path in REPORT.md and give the lead a side-by-side (before/after) to judge.

Runner: Opus high (motion judgement from clips).
