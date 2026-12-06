# Lane B131 `fire-looks`: every Remastered fire matches the game's own fire in strength, not only in size

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance" and "Cost budgets are guides".
- `docs/lanes/BACKLOG.md`, the entries "B122 `fire-sizes` landed c39a08e9" (its three follow-ups) and "Fires, after
  B110 `kilika-road` landed 665d66dc".
- `docs/lanes/OWNER-CHECKS.md`, items 106 and 119 (what the owner was asked to look at).
- The code in `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/`: `FireCatalogue.cs` (the `FireRecipe` per
  `FireType`, and the rules), `FireDetector.cs` (`MeasureEffect`), `FireReplacement.cs`, `FireLook.cs`,
  `FireRuntime.cs` and `FireCensusSelfTest.cs`.
- B122's report and review in the main tree (`/data/projects/ffx-unity/.scratch/landed/fire-sizes/`; read only;
  if the folder holds nested copies of other lanes, use only its own `REPORT.md`, `REVIEW.md` and logs).

Write in English. One commit per step (or more).

## The problem

B122 made each Remastered fire take its **size** from the game's own fire in that spot. Its **strength** still comes
from one hand-set recipe per fire type. So the burning wreckage at Al Bhed Home (`azit*`) and in the Bikanel desert
is a big bright blaze, where the game shows faint smoky wisps. Some other fires may be too strong or too weak in the
same way; nobody has measured it. Also:
- `bsyt05` program 1 (`fp2`) is a flat ring that the catalogue treats as a fire.
- Warm-textured programs that are not in the catalogue still need deciding: `sins06` p0/p8, `bika04` p13, `klyt09`
  p2 and `klyt10` p13/14/28.

## What to do

1. **Measure the class.** For every catalogued fire, measure the game's own fire from its Classic draws: brightness
   (mean and peak luminance of its quads), how opaque it is, its colour (warm orange or grey smoke), how much it
   flickers, and its height against its width. Extend `FireDetector.MeasureEffect` if it doesn't give these.
   Measure the Remastered fire in the same spot the same way. Make a census table with one row per rule, Classic
   against Remastered.
2. **One rule for strength.** Make the Remastered fire's intensity, alpha, smoke share and ember count follow the
   game's measured values, in the same way B122 made the size follow, so a faint game fire stays faint and a strong
   one stays strong. Keep the per-type recipes for the *style* only (flame shape, ember style), not hand-set
   strength. No per-room numbers.
3. **The rest of the class.** Decide `bsyt05` p1 from what it looks like in Classic (hide only, or drop it from the
   catalogue). Triage the warm programs not in the catalogue against the same detector: add the ones that are
   fires, and list the rest with the reason.
4. **Pictures.** Classic against Remastered, before and after, at the Kilika road and temple, Besaid, Al Bhed Home
   and the Bikanel wreckage. Reach rooms with a developer save plus the room warp (`--water-warp=`, or the room
   graph's `--room-warp-list`/`--room-warp-shots`, as `FireCensusSelfTest` and B122 did); developer saves only.
   Put them in `.scratch/fire-looks/pictures/` and say in the report where to look.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode 'Fire|IntroFire|TorchBob'` plus tests for the strength rule.
- `--selftest-fire-census` over every catalogued room: counts still match.
- Cost on x-left `--exclusive` at the Kilika road and at Home: main-thread work, render thread and GPU (mean,
  p95/p99), before and after.
- `tools/xleft.sh sweep 7 15 27` stays exact; Classic is untouched.

## When done

Write `.scratch/fire-looks/REPORT.md` in the worktree, first line `ready <sha>`: the census table, the rule, the
`bsyt05` and triage decisions, the pictures, the cost and the test totals. Commit it with `git add -f` as the last
commit, clean your run folders on both boxes, and stop.
