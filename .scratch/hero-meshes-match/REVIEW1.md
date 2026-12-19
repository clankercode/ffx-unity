fix first

# Review B561 hero-meshes-match (4a84294b2, independent, medium)

Read only: `git diff ffxu-dev...HEAD`, the brief, the draft report. Nothing was compiled, run or viewed (no Unity, player, build or test; no image opened).

## Must-fix

1. `Runtime/Look/Foliage/FoliageRuntime.cs:1398-1409`: the heroes' own skin sources never get the measure. `TexelMetres` is set only on
   the Macalania `PaletteSource` (`:1243`); the `FloraHeroes.SkinSource` list that `ChooseSkins` (`:1411`) reads leaves it 0. So in the
   game every piece, ice or wall, draws at `FallbackTexScale` 8 m and the plan log says `(fallback)`. The lane's main change (the room's
   own texel density) does not reach a shipped piece, and both placements dropped their `texscale=6` for it. One line: add
   `TexelMetres = Median(texelMetres[mi]),` to that initializer. `texelMetres` is in scope (same method).

## Should-fix

2. `Tests/EditMode/FloraHeroesTests.cs:224-243`: the new test sets `src.TexelMetres = 6.4f` by hand, so it passes while 1 is broken and
   cannot see the fix. Test the real path: a test that plans heroes from the same census (or a small pure helper for the measure that both
   sources call), and after the fix one live plan log line reading `(room's)` for maca03 and maca05 in the report.
3. `Runtime/Look/Flora/FloraHeroes.cs:48` (`Rim` "the sky's light in a bright rim") and `:52` (`Pale` "pale toward the sky's colour"):
   stale. Both now add the texture's brightest colour (`_SkinGlow`) before the curve, as the shader property and README say. B550 (c) is
   half done.
4. `.scratch/hero-meshes-match/REPORT.draft.md:40-48`: Checks, Cost, Record page and Follow-ups are empty, first line is still `ready SHA`.

## Nits

5. `FoliageRuntime.cs:1168-1173`: a triangle that crosses a UV wrap seam (duplicated seam vertices) gets a large spurious uv area and a
   tiny sample. The median covers a few; check the two rooms' logged metres against a known surface once 1 is fixed.
6. No shipped placement uses `ice=0`, so the `_Ice 0` path (the `[branch]` else side) has no in-game coverage; `wall-seep` is a wall skin
   lit as ice. Fine if that is the intent, only reachable through `--hero-dir` today.

## Checked, no finding

- Shader: same order as ClassicSurface's default path and FloraCrystal:157-160 (texel x colour x emissive, shadow, fog, curve); every `pow`
  argument is `saturate`d; the branch is on the uniform `saturate(_Ice)`, target 4.5; `FfxuMapShadow` as the other flora shaders;
  `_FogEffect` is still read inside `Fog()`; the added light is before `Curve` and passes through fog and shadow; `max(.., 0)` after the
  saturation step.
- B550 (a): no hue is read back any more; the colour is the lit colour itself. (b): `[branch]` on `_Ice`.
- Measure: doubled world area over doubled uv area, square root, x 0.1 = metres per repeat; zero-area and tiny-uv triangles skipped;
  uv set picked as elsewhere (`:3035`); every stride-th triangle (about 256 a material); upper median; lists are worker-local.
- `TexScaleMetres`: no allocation, NaN and infinity guarded, 1-40 m clamp; plan log and draw call it on the worker and main thread.
- Docs: shader header, README paragraph, `Ice` doc, placements header, `wall_seep.py` docstring and default match the code.
- Committed: 8 text files, no pictures, frames or data. `maca03-wall-seep.txt` parses (5,286 v, 10,046 t, indices in range, no NaN).
