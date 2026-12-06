# Lane B136 `fire-screen`: fire strength measured from what the game draws on screen

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance", "Frame time is work, not the gap" and "Cost budgets are guides".
- `docs/lanes/BACKLOG.md`, the entry "B122 `fire-sizes` landed c39a08e9" and its B131 done-note (follow-ups (a)-(d)).
- `docs/lanes/OWNER-CHECKS.md`, item 127 (what the owner is asked to look at).
- B131's report and review in the main tree, read only: `.scratch/landed/fire-looks/REPORT.md` and `REVIEW.md`, and
  the reviewer's tools in `.scratch/landed/fire-looks/review/` (`fire_screen.py`, `boxlum.py`: a first try at
  measuring fires from screenshots).
- The code in `unity/FFXUnity/Assets/FFXU/Runtime/Look/Fire/`: `FireCatalogue.cs` (`ApplyStrengthRule`),
  `FireDetector.cs` (`MeasureEffect`, `MeasureCataloguedFire`), `FireRuntime.cs` (`MeasuredSlot`),
  `FireReplacement.cs` (`MeasureRemasteredFire`), `FireCensusSelfTest.cs`, and the shader
  `Resources/FfxuRemasterFire.shader`.

Write in English. One commit per step (or more).

## The problem

B131 made every Remastered fire's strength follow one rule from the game's own fire, which fixed Al Bhed Home and
Bikanel. But the rule's input is each fire's mean vertex colour, taken before the fire's texture and before its
stacked additive quads add up on screen. So fires whose look comes from a bright texture or many stacked quads read
fainter than they are: the Kilika temple braziers (`klyt05`), Besaid's braziers and lanterns (`bsyt05`, `bsyt04`)
and Remiem's brazier (`nagi06`, nearly gone) are now dimmer than the game's. The census can't see it, because it
compares vertex colour with the shader's profile, not screen pixels; for the same reason its warmth column means
little. The faint-wisp smoke term also adds smoke where the game has none (`bjyt08`, `nagi06`).

## What to do

1. **Measure what is drawn.** Give the rule an input that matches what the player sees: each fire's own
   contribution on screen in Classic (its quads with their texture and blend, summed as the game draws them), as
   luminance, opacity/coverage, colour and flicker. Either render each catalogued fire's Classic quads alone into
   a small offscreen target when it is first measured, or weight the vertex colours by the texture's own sampled
   brightness and the stack depth; pick by accuracy against screenshots and by cost, and say why. It runs once per
   fire per visit (settled, then locked, as `MeasuredSlot` does today), never every frame, and never in Classic.
2. **One rule, refit.** Refit `ApplyStrengthRule` to the new input so Remastered matches Classic on screen. Still
   one rule, no per-room or per-type constants. Revisit the faint-wisp smoke term so it adds smoke only where the
   game's fire is smoky.
3. **A census that compares screens.** Change the census to compare Classic and Remastered fire pixels on screen
   (a box around each fire, from the same camera, both looks), and report mean/peak luminance, coverage and hue
   per fire, before and after. Cover every catalogued room the census can reach.
4. **Colour.** Today the rule has no colour output: every fire is orange. Add the fire's measured hue as an input
   the shader can use (Remiem's blue-violet brazier is the known case), but keep orange as the default until the
   owner answers whether Remiem stays blue-violet (OWNER-CHECKS 127): a setting or a rule input, not a per-room
   switch.
5. The nit from B131's review: `DetectExtraFires` guesses a peak (mean × 1.6) and a fixed flicker (0.08); measure
   them like the catalogued fires.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode 'Fire|IntroFire|TorchBob'` with tests for the new measure
  and the refit rule.
- The screen census on x-left over all reachable catalogued rooms, with a before/after table in the report, and
  pictures (Classic and Remastered, same view) of `klyt05`, `bsyt04`, `bsyt05`, `nagi06`, `azit03`, `bika04` and
  `klyt01` in `.scratch/fire-screen/`.
- Cost on x-left `--exclusive` in a room with many fires (`azit03`, `klyt01`): main-thread work, render thread and
  GPU (mean, p95, p99) before and after, and the frame each fire is measured in (no hitch on room entry: spread the
  measuring if needed).
- `tools/xleft.sh sweep 7 15 27` stays exact (Classic untouched).

## When done

Write `.scratch/fire-screen/REPORT.md` in the worktree, first line `ready <sha>`: the measure and why, the refit
rule, the screen census before/after, the pictures, the cost, and what is left. Commit it with `git add -f` as the
last commit, clean your run folders on both boxes, and stop.
