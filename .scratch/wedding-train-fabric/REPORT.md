ready cc15c5691

B594 wedding-train-fabric. Owner: "yuna's wedding train is kinda like a jellyfish … a bit more like fabric."

**Cause.** The train panels are separate drape chains sharing skin, and nothing held them together: seams stretched
+309-752 % walking, +202 % standing. An underdamped rest spring overshot 1-6 times per stop. Together: jellyfish.

**Fix (every drape chain; ragdolls get none of it).**
- Seams (`ClothFabric.cs`): panels sharing ≥ 3 skin vertices keep matching joints within 1.1× their bind gap
  (4 passes, root-first re-projection, floor kept); velocity kept only after physics, not on cuts, clamped.
- Damping ≥ 3× critical; rest pull ×0.6 with gravity ×0.6; seamed panels lean along their authored direction;
  side samples ignore ledges above the link's floor (B585 floor rule kept).
- `--no-cloth-seams` gives the old drapes.

**Measured** (walk-turn-stop, c121 train, ×1/×2): links +0.1 % max; seams ≤ +10.4 % (was +309-752 %), standing 10 %
(202 %); overshoots 0 (1-6); settle 2.1-2.2 s; tip lag 0.23-0.29 units (was up to 17.7). Feathers still.

**Tests.** `ClothChainRulesTests.Fabric` (fail-first e29d94135) pass; `Cloth|Wedding|Fabric` 235/222/0/13;
`unity.sh check` ok. Census (now run with `FFXU_HD_CENSUS_DIR`) passes; walk leg depth off → on: c121 0.536 → 0.205,
x2_c201 0.279 → 0.115, x2_c001 0.150 → 0.137, c006 0.959 → 0.898.

**B585 (a) deck bounce:** different cause (still 0.066-0.085), stays [Ignore]d. **(e)** untouched.

**Cost (x-boss, hidden, pre-review):** cloth probe 0.120 → 0.121 ms; main minus waits 1.68/2.97 → 1.69/3.01 ms.

**Sweep 7 15 27 (x-left, after the land, a8ab017ba): PASS.** 3/3 self-checks, 3/3 exact map/update, all within
12/255 (7 9.18, 15 6.89, 27 6.68).

**Cost on x-left (after the land; windowed, `--exclusive`, real GPU).** hiku19 ABAB 2×20 s, `--no-cloth-seams` → default:
pose/actors 0.516 → 0.510 ms; main minus waits mean/p95 9.28/17.12 → 9.00/14.80; render 1.16/1.54 → 1.16/1.59;
GPU 4.29/4.90 → 4.28/4.77; GC 4.5 → 4.3 KB/f. No measurable cost (`bench-xleft/`).

**Review** (Opus high): fix first → fixed 0348a56eb, cc15c5691 (census, velocity kick, bind gaps, 3-vertex seams,
ragdoll gate, side-ledge floor, nits). Follow-ups: tests switching `SideLedgeLimit`/`DrapePullScalesGravity`/
`FabricAuthoredLean`; owner to judge the slow-walk settle (0.6 → 2.2 s).

**Clips** (`.scratch/wedding-train-fabric/clips/`, 60 fps, before left/after right): `sbs-hiku19-x1.mp4`,
`sbs-hiku19-x2.mp4`, `sbs-hiku05-x1.mp4`, `sbs-hiku05-x2.mp4`; singles `{before,after}-{hiku19,hiku05}-x{1,2}.mp4`.

**Pictures** (`pics/`): `sbs-hiku19-x1-walk.jpg` (best), `sbs-hiku19-x2-sheet.jpg`, `sbs-hiku05-x{1,2}-sheet.jpg`,
`hiku19-x1-sheet.jpg`, `hiku19-x1-t{6,10,14,18}.jpg`, `before-hiku19-x1-{down-stop,overview}.jpg`.

**Decisions.** Seam limit 1.1 (1.0 snagged hems), ζ 3 (no ×2 overshoot), pull 0.6 with gravity scaled (same rest),
authored lean (torso lean fanned panels apart).
