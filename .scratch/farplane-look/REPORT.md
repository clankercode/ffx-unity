blocked 6b39c15a9

# B249 farplane-look: hand-over (2026-12-13)

Branch `lane/farplane-look`, worktree `/data/projects/ffx-unity-wt/farplane-look`, base `eebff4f53`. Nothing here is proven live: until this session's last hours the probe could not reach the owner's scenes, and no player was built since. Proven: the tree compiles (`tools/unity.sh check`), and the lane's EditMode filters end with no failure (EXIT 0 / xml: total 62 passed 60 failed 0 inconclusive 0 skipped 2).

| item | state | what is missing |
|---|---|---|
| 1 pyrefly in Chappu | not diagnosed | a probe run at the ghosts |
| 2 ghosts show their inside | rule written, two real bugs fixed, no pixel proof | a player and the A/B stills |
| 3 far pyreflies | rule written and unit-tested, not measured | stills at the owner's camera |
| 4 Jyscal and the boundary | Jyscal: spawned and flagged drawn, not fixed. Boundary: untouched | the fixed dump's run |

## Item 2
- Cause: `ActorFader`'s clones draw alpha-over with the depth write off, so every layer of the model blends.
- Rule: `Runtime/ActorFadeDepth.cs` (a half-resolution R32F depth per faded character, nearest surface by a min blend, drawn before the transparents), the `FFXU_FadeDepth` pass of `ClassicCharacter` and `ClassicCloth`, `ClassicSurface.hlsl` (while `_FaderDepthOn` the front pass drops a fragment behind that surface), `ActorFader.cs` (Capture, BindDepth). `--no-fade-depth` is the old look.
- Bug found and fixed: the gate was never set. `Material.HasProperty` is false for `_FaderDepthOn` (it is not in the Properties block), so build b's "after" stills were taken with the rule off.
- Where it turns itself off: a device that cannot blend R32F (the Editor's test run on this machine is the null device) takes no depth and draws as before.
- Tests, `ActorFadeDepthTests`: the shader census passes; the slot and pixel tests ignore themselves without an R32F min blend.
- The failing test's numbers before that guard: with the depth test on, the far quad still drew, red 0.8039 against 0 expected; the same 0.8039 came from every setup, also with a depth texture of all zeros. t10 printed why: `Null: R32F render True, R32F blend False`. This machine's EditMode run has no graphics device, and R32F cannot be read back there either (t9: `'R32_SFloat' doesn't support ReadPixels usage on this platform`). So the mechanism is untested, not shown wrong.
- To prove it: build, run `run2.sh`, then `ab.py DIR` on `remastered.png` against `remastered-nodepth.png` (the same held frame with the pre-pass suspended): the changed pixels must lie inside the faded actors' rects.
- Look first at the margin: 0.02 + 0.4% of the eye depth. Too small makes speckles on slopes, too large keeps inner layers.

## Item 3
- Cause: a far placed fly's quad was held at 13 px of 540 with all its light, at any distance.
- Rule, on both build paths: `PyreSmokeMath.PlacedGlow` (the quad is the card's own size, never under 1.5 px), kind 1.25 on the placed fly's quad, which low-passes `FragLight` in `FfxuPyreSmoke.shader`, and a trail thinner than its floor loses light with its width. `--no-far-fly-fade` is the old look.
- Bug found and fixed: the switch was a static of `PyreSmokeMath`, whose constructor Burst compiles (BC1016). It lives in `PyreSmoke` now; the jobs get both values as fields.
- Tests: `PyreFarFlyTests` passes. The kind rule in `PyreSmokeTests` now tells the placed fly by its seed and passes; its run with the rule broken (`kind-rule2.sh`) has not been made since the rewrite.
- Not measured: the earlier probes met 0 cards in ikai06 at the entrance, so there was no fly to measure. The walk fix that reaches the ghosts is untested.

## Item 4
- Jyscal (n255): spawned, `hidden 0`, `drawn True`, alpha 0.4 (the owner's frame: 0.6), at the owner's place (2.193, -97.263, 238.563), event `ik/ikai0101`; the camera equals the owner's.
- By that camera he is about 61 degrees below the frame's axis (half field of view 15.4) and c002 is 66: check this first. The probe's dump looked for model roots under a name the state view never gives (it names them "Actor n255"); fixed, untested (`model-root` lines of `actors.txt`).
- The boundary: not looked at.

## Checks not made
`sweep 7 15 27`; cost numbers (the probe now logs main work, render thread, GPU and GC after the held view: untested); owner-check text.

## Probe runs and pictures (build b, at the room entrance: no ghosts, no flies, the item-2 rule off)
- `unity/FFXUnity/.scratch/xleft/b-q69r/`: cards.png, remastered.png (with `actors.txt`, `flies.tsv`, `groups.tsv`)
- `unity/FFXUnity/.scratch/xleft/b-q69c/`: classic.png (with `actors.txt`, `flies.tsv`, `groups.tsv`)
- `unity/FFXUnity/.scratch/xleft/b-q70r/`: cards.png, remastered.png (with `actors.txt`, `flies.tsv`, `groups.tsv`)
- `unity/FFXUnity/.scratch/xleft/b-q70c/`: classic.png (with `actors.txt`, `flies.tsv`, `groups.tsv`)
- `unity/FFXUnity/.scratch/xleft/b-jyr/`: cards.png, remastered.png (with `actors.txt`, `flies.tsv`, `groups.tsv`)
- `unity/FFXUnity/.scratch/xleft/b-jyc/`: classic.png (with `actors.txt`, `flies.tsv`, `groups.tsv`)

Player logs `.scratch/farplane-look/b-*.player.log`; test results `t2.txt` to `t11.txt`, checks `check-*.txt` in the same folder. Ready scripts there: `chain.sh` (commits, kind rule, build, `run2.sh` after, `run3.sh` before, sweep), `run2.sh`, `run3.sh`, `probe.sh`, `ab.py`, `flies.py`, `trace.py`.

Commits on the branch: 6b39c15a9 lane(farplane-look): probe walks the walk mesh, cites frame cost; 83725a0fd lane(farplane-look): far-fly switch off Burst's compiled class; 1898f9695 lane(farplane-look): fade depth on; silent without R32F blend; c24863e2c lane(farplane-look): wip: fade depth, far flies, Farplane probe

## Leftovers
Owner save copies are still on x-boss, `/data/shared/ffxu-runs/farplane-look/saves/` (q69-chappu, q70-farflies, c219-jyscal): the next probes need them; delete them on both boxes when the lane is done. Baseline player in `.build/player-before`. Background jobs of this lane still running: none.
