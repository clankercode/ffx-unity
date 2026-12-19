land with follow-ups 117f97e2a

# Review 2: B561 hero-meshes-match (ddfe8f147, independent, medium)

Read only: `git diff ffxu-dev...HEAD` (5 commits), the brief, REVIEW.md, REPORT.draft.md and the lane's run logs. Nothing was compiled, built
or run in Unity or a player, and no image was opened. The lane's own `look/bylum.py` was run read-only on its frames.
No must-fix. Should-fix 1, 3 and 4 are the lane's closing steps before it says `ready`.

## Round 1

- 1 (must-fix) fixed. The measure reaches the shipped pieces: `FoliageRuntime.cs:1171-1172` samples, `:1190-1191` takes the median, `:1410`
  fills the skin source, `FloraHeroes.cs:432` the skin, `:519` the plan log and `:645` the block. Both placements dropped `texscale=6`.
  Live plan lines in `runs/m1.out` and `runs/c*.log`: maca03 `tex 4.4 m (room's)` (wall, mat 47), maca05 `tex 3.1 m (room's)` (ice, mat 16).
- 2 (should-fix) fixed the way the review offered: `TexelMetresOf` and `ChooseSkins` through to the `PlanRoom` log are tested. Rest in nit 5.
- 3 (should-fix) fixed: `FloraHeroes.cs:48-54`. No "sky" wording is left in the shader, the C#, the README or the placements.
- 4 (should-fix) still open: should-fix 3.

## Should-fix

1. HEAD has not been compiled or tested. The last `check` (21:49) and the EditMode run (100/100, 21:53) are on 84a5ef371; ddfe8f147 (22:02)
   added `bare.Core == 0f` (`FloraHeroesTests.cs:52`), which has never run. By reading it compiles and passes: run `tools/unity.sh check`
   and the filter on HEAD, or let the batch test cover it.
2. `FloraHero.shader:9`: the header still says "the thick core deeper and more saturated", and `_Core` is 0 by default since ddfe8f147. The
   comment at `:112-115`, the README and the XML docs were updated; the header was not.
3. `.scratch/hero-meshes-match/REPORT.draft.md`: line 1 is still `ready SHA`, `:15` "the core x0.82 and more saturated" is stale after
   ddfe8f147, and Checks, Cost, Record page and Follow-ups (`:55-67`) are empty (round 1 finding 4). Put the two live plan lines in it.
4. The brief's cost at maca03 and maca05 (x-left `--exclusive`) and the sweep `7 15 27` had not been run at 22:13: `runs/cost.sh` is there,
   `runs/` has no `cost-*.log` and no `sweep.txt`. B550's heroes were within noise (main −0.031 / −0.003 ms, GPU +0.012 / +0.015 ms).

## Nit

5. `FoliageRuntime.cs:1410`: the census-to-skin line that round 1 found missing has no test. `FloraHeroesTests.cs:236-237` sets the
   source's measure by hand, so deleting `:1410` passes every test and only a live `(fallback)` would show it. `(fallback)` is not asserted.
6. `tools/blender/macalania/wall_seep.py:9`: the docstring's placement line still carries `texscale=6`; the shipped line has none.
7. Round 1 nit 5 is still open: 4.4 m (maca03 mat 47), 3.1 m (maca05 mat 16) and 3.8 m (maca03 mat 89, `runs/i*.log`) were not checked
   against a known surface. They are plausible beside B550's hand-set 6 m. The `--flora-set-log` material line could print it.

## Checked, no finding

- Helper: `len` is twice the world area in units over twice the uv area, root, x 0.1 = metres a repeat; the test's 4 m square at half a
  repeat gives 8 m. A degenerate world triangle is skipped before it (`:1151`); no uv area, NaN or infinity give 0; a seam triangle is left
  to the upper median. The lists are locals of the worker method and the helper is a pure static; nothing IL2CPP-specific. Uv set as
  elsewhere (`:3037`), and the vertex shader passes uv and uv1 through, so one uv unit is one repeat.
- Core default: shader 0, C# 0, parser `Clamp01`. `core=3` reads 1 and `core=0` reads 0 (both tested), so `core=` still opts in. The block
  always sets `_Core`.
- Shader with `_Core` 0: `core` is 0, so `c *= lerp(1, 1.5 .. 2.1, iceK)` and `max(c, 0)`. No division; every `pow` argument is saturated;
  `FfxuMapShadow` reads only the luminance and returns 0..1; the output is saturated.
- The measured reason for the default holds (bylum.py, luminance 0.15-0.55). Game cameras: the room's ice has saturation 0.50-0.54 (maca05)
  and 0.43-0.48 (maca03). All four shots: the pieces read 0.51-0.62 with core 1 (`frames/m1`: the shipped lines on the 84a5ef371 player,
  whose default was 1) and 0.48-0.55 with core 0 (`frames/c0`).
- Docs otherwise match the code: README `:158-177`, XML docs, placements header, `wall_seep.py` defaults.
- Committed: 8 text files; no pictures, frames or data. `maca03-wall-seep.txt` parses (5,286 v, 10,046 t, indices in range, no NaN) and is
  byte-identical to the generator's output in `gen/def` and `gen/a3`.
- ffxu-dev has not moved since the merge-base (a80e0c8c7), so no merge is needed. The tree is clean.

## Lane closing steps done

- Should-fix 1-4 done: `tools/unity.sh check` compile ok; filter
  `FloraHeroes|FloraLake|FloraMacalania|AllocationWindowsRuleTests|UiOrderTests` 82/82 on the ffxu-dev merge 71428e1e1
  (B559 lake-polish in; build Succeeded there too); shader header and generator docstring fixed in 83005a09d; REPORT.md
  filled (checks, live plan lines, cost, record page, follow-ups).
- Sweep `7 15 27` on x-left (merged player): 3/3 PASS, median / worst mean RGB 6.893 / 9.263.
- Cost at maca03 / maca05 (x-left `--exclusive`) within noise: main +0.037 / +0.003 ms, GPU +0.005 / +0.007 ms against the
  pieces off (B550: main −0.031 / −0.003 ms, GPU +0.012 / +0.015 ms).
- Nits 5 and 7 stay as follow-ups (REPORT.md "Follow-ups").
