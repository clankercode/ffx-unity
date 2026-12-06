# Lane B90 `model-detail`: high-poly models all the time, and smoother fingers (investigation)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- how a character's model is chosen and loaded: `Runtime/StateView3D.cs` (actors, model ids), `ClassicLibrary.cs`,
  `GltfExtras.cs`, the import tooling (`docs/dev-tools.md`, the model export), and the game-side model tables
  (ffx-rust read-only, `docs/formats/`);
- the posing and cloth paths that any new mesh must keep working: `PoseJobs.cs` (B77), `Effects/ClothView.cs`,
  `HiddenParts.cs`, and the outline/portrait passes (`BattleTargetOutline`, `BattlePortraits`);
- the pose tools: `--pose-closeup`, `--pose-shots`, `--pose-size`, `--pose-watch-actor` (`docs/dev-tools.md`).

Write in English. This is an investigation: the output is a report with pictures for the owner, plus prototypes on
this branch. Nothing lands until the owner picks a direction.

## The questions (owner, 2026-12-06)

> "Some of the time, the characters use lower poly models, and other times higher poly models. Is it possible to use
> the high poly models all the time? Also possibly could we increase the fidelity of some of the models, esp around
> blocky parts like fingers, etc? How might we do that and what kind of results might we expect for each possible
> method? Show images along with the report."

## Part 1: when does the game use which model, and can FFXU always use the high one?

- Find out, with evidence, which models a character has (the HD remaster's high-poly model, the PS2-era low-poly one,
  any others) and when the game picks each: field, battle, cutscenes, menus, distance, story points, NPCs vs party.
  Name the model ids and their vertex/triangle counts for the main party (Tidus, Yuna, Wakka, Lulu, Kimahri, Auron,
  Rikku) and a few NPCs.
- Say whether FFXU can swap in the high model everywhere: does it share the low model's skeleton and animations (bone
  count, names, rest pose)? If not, can the animation be retargeted? What breaks (cloth, hidden parts, attachments,
  weapons, facial animation, the outline passes)?
- Prototype the swap if it is feasible (behind a setting or a flag, Remastered only), and show the same scene before
  and after: a field scene where the low model is used today, and a battle.

## Part 2: smoother blocky parts (fingers, hands, hair, joints)

Try each method on close-ups of hands and fingers (Tidus, Yuna, Wakka at least), still and animated:
1. **Better normals only:** smooth shading across split normals where the game splits them, so facets read less.
2. **Subdivision at load time** (Loop or Catmull-Clark, one level, on the hands or on the whole body), with skin
   weights, UVs and blend shapes carried over; adaptive (only small, sharp parts).
3. **GPU tessellation in the shader** (Phong or PN triangles), with a distance falloff.
4. **Hand-made or replacement meshes** (a mod path): what it would take; no assets made in this lane.
Anything else you think is worth showing (say why). For each method: pictures (before/after, same pose and camera,
both looks where it applies), what still looks wrong (candy-wrapper joints, UV seams, swimming textures, silhouettes
that don't change), the cost (vertex counts, load time, main-thread work, GPU mean and p95/p99 in a battle and a
field scene on x-left `--exclusive`), and whether it survives posing, cloth and the outline passes. Licences: no GPL or
LGPL code; name each library and its licence.

## The report

- A served-html page at `~/served-html/ffxu/model-detail/index.html` (the modest theme; source lines at most 120
  characters; images in `assets/`): the findings for part 1, one section per method in part 2 with its pictures,
  cost and verdict, and a recommendation. Close-ups large enough to see fingers; a clip for any method whose result
  differs in motion. Give its URL: `http://xsm:10435/ffxu/model-detail/index.html`.
- `.scratch/model-detail/REPORT.md` in the worktree with the same findings in text and the picture paths.

## Rules for this lane

- Pictures and clips of the game stay on this machine, x-left and `~/served-html/ffxu/` only; never commit them or any
  game data. Commit only code, scripts and the report.
- This machine is short on memory: at most one Unity build of yours at a time (the build slots allow two in total).

## When done

Write `.scratch/model-detail/REPORT.md`, first line `ready <sha>`, commit it with `git add -f` as the last commit,
and stop. The lead shows the page to the owner.
