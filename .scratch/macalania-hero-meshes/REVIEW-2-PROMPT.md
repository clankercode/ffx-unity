# Delta review: lane B550 macalania-hero-meshes, round 2 (c4f9e44d1..d47fc08e9)

You are the independent reviewer for the second half of lane B550 in the FFX-in-Unity port. An earlier review
(`.scratch/macalania-hero-meshes/REVIEW.md`, muse-ember) covered the lane up to c4f9e44d1 and its fixes are in. Review
only what changed after it. **Do not edit code, commit, merge, build, run Unity (`tools/unity.sh`) or run players.**
The implementer has stopped; the lead lands it after your verdict.

Worktree: `/data/projects/ffx-unity-wt/macalania-hero-meshes`, branch `lane/macalania-hero-meshes`, head d47fc08e9.
Read `docs/lanes/RULES.md`, the brief `docs/lanes/briefs/B550-macalania-hero-meshes.md`, the earlier REVIEW.md and the
lane's `.scratch/macalania-hero-meshes/REPORT.md` first.

## The delta

```
git log --no-merges -p --grep='^lane(macalania-hero-meshes)' c4f9e44d1..d47fc08e9 -- . ':!.scratch'
```

Nine commits: the hero ice colour now comes from the room's ice texture (lit mean hue) and its sky light, not a fixed
tint; the maca05 icicle fringe was rebuilt (ice starts at the lip's silhouette, glaze flutes run into icicles, curtain
ends break into ragged fingers). Files:

- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/Resources/FloraHero.shader` (the main code change, ~96 lines)
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Flora/FloraHeroes.cs` (7 lines)
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/FloraHeroesTests.cs` (8 lines)
- `tools/blender/macalania/icicle_fringe.py` (generator, ~590 lines changed)
- `Resources/Heroes/maca05-lip-icicles.txt` (generated mesh: check only its header, counts and format; do not read
  all 35k lines) and `placements.txt` (one line)
- `Runtime/Look/Foliage/README.md` (the hero colour section)

## Look hardest at

1. Shader: division by zero or NaN (normalising a zero vector, a lit mean of black, luminance 0), values that can go
   out of range, the sky/texture inputs being unset in a room (what colour then), cost per pixel (no loops over
   texture taps beyond what the comment claims), OpenGL/Vulkan differences, and that Classic still draws nothing.
2. The C# change: does it keep the earlier review's fixes (statics reset, floor clearance on all vertices, unknown
   records refused, the wall skin refusal)?
3. Generator: still seeded and reproducible, reads no game files, the documented command reproduces the shipped mesh
   (compare the mesh header's recorded command or parameters with the defaults), and the exported format matches
   `ParseMesh`. The mesh header counts must match the REPORT (13,840 triangles, 7,399 vertices) and the indices must
   be in range (a quick script over the file is fine).
4. Tests: do the changed tests still test the real rule?
5. RULES: IL2CPP-safe C# 9; no game data, home paths or user names in tracked files.

## Output

Append a section `## Delta review c4f9e44d1..d47fc08e9 (glm54)` to `.scratch/macalania-hero-meshes/REVIEW.md` with
findings, most severe first. For each: file:line, what is wrong, a concrete failing scenario, the fix you suggest,
and a tag `must` / `should` / `nit`. Keep it under 400 words, and say briefly what you checked and found sound.
Then replace line 1 of REVIEW.md with your overall verdict for the whole lane: `land`, `land with follow-ups` or
`fix first` (`fix first` only for a `must`). Do not commit. Finish with one line naming the verdict.
