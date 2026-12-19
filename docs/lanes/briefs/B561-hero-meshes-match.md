# B561 hero-meshes-match: ship maca03 option A and match the hero pieces to the room's art

The owner on the hero-pieces gallery (2026-12-19 19:20): **maca05: round 2** ("This is cool. I like it, but the
colour, textures, etc. need a little better matching") and **maca03: A, three frozen ledges with candles** ("Make
sure to match the colour and textures a bit better"). B550 shipped maca03 as option B (plain sheet).

No new owner round: build A, match both, ship. Blender work, high aesthetic bar. Visual only.

## Read first

- `docs/lanes/briefs/B550-macalania-hero-meshes.md`; `.scratch/landed/macalania-hero-meshes/` (REPORT, REVIEW,
  `seep*`, `crops/`) and BACKLOG "B550" follow-ups (a)-(d).
- Code: `Runtime/Look/Flora/FloraHeroes.cs`, `Resources/FloraHero.shader`, `Resources/Heroes/`,
  `tools/blender/macalania/`.
- Gallery: `~/served-html/ffxu/macalania-hero-meshes/`.

## Do

1. **maca03: switch to option A** (three frozen ledges with candles) from the round-1/2 generator; keep it seeded.
2. **Match colour and texture** for both pieces against the room's own art at the game cameras: sample the
   surrounding ice/rock texels (hue, value, saturation, painted texture scale, facet size, glow), and make the
   pieces sit in them: same palette and value range, a painted texture at the room's texel density (not smooth CG),
   matching rim/glow. Fix BACKLOG B550 (a) (hue from the unclamped lit colour, bright skins no longer clamp grey),
   (b) (branch on `_Ice`) and (c) (docs).
3. Judge with crops at 1:1 and 2x beside the nearby game art; a record page `~/served-html/ffxu/hero-meshes-match/`
   with a compare viewer per shot (Classic, B550 as shipped, matched).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FloraHeroes|FloraLake|FloraMacalania|AllocationWindowsRuleTests|UiOrderTests"`
  with `tools/check-test-filter.py`. Sweep `7 15 27`. Cost at maca03 and maca05 (x-left `--exclusive`).
- Live runs: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hero-meshes-match`, developer saves only.
- If B559 lake-polish lands first, merge ffxu-dev before your final shots.

## When done

`.scratch/hero-meshes-match/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
