# Lane R6 `foliage`: upgraded foliage, trees and grass, generated and dynamic, starting with Besaid

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines). Read the design spec's sections
7.5 and 7.6 (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): what ships and what never does.

## Why

The owner, 2026-12-05: "investigate and maybe do a small experiment for some new upgraded graphics around foliage,
trees, grass, etc. Particularly on Besaid, though if it goes well we can do other places later. Ideally we can do this
in a generative and dynamic way so that we can just apply it everywhere. There are numerous types of foliage and
plants in besaid, including some underwater. If it helps, you can import the FFX levels into Unity itself (though we
don't want to ship these in the release version). But having that tooling might make finding particular
materials/textures/items/models/etc easier. Any kind of instrumental tooling that is written should be kept and
merged back along with the test."

This is an investigation with a small experiment, not a finished feature. Its outputs: a written finding, kept
tooling, one working experiment on Besaid, and pictures for the owner.

## The shape of it

- **Generative and dynamic, not hand-placed.** The upgrade should come from rules that recognise foliage in any
  room (by its textures, materials, alpha-cut shape, mesh layout, or a small table by texture or material id) and
  upgrade it where it stands. The goal is one system that can later be switched on everywhere, not a remake of
  Besaid. Possible directions, to be judged in the investigation:
  - **Better shading of the game's own foliage meshes:** alpha-to-coverage or dithered cut-outs instead of hard alpha
    tests, two-sided translucency (light through leaves), normal and wind response, ambient occlusion at the base.
  - **Wind:** vertex animation from a world-space wind field, scaled by a height or vertex-colour mask, on the game's
    own leaves and grass; it must stay smooth at any game speed (the owner's rule: no 30 Hz steps).
  - **Generated detail:** GPU-instanced grass or small plants scattered on the walkable ground that the game marks
    as grassy (by its ground texture), with distance fade, so the classic patches gain density; generated from
    generic original assets, never copies of the game's art.
  - **Underwater plants** (Besaid has them): a swaying response under water, matching the water's look.
- **The Remastered look only.** Classic keeps the game's look exactly. A setting (Off/Low/High or similar) if the cost
  shows. The budget is a guide (>100 fps on x-left): measure and report it.
- **What ships:** the shaders, the rules and generic original assets (a grass blade, a noise texture) ship. Anything
  derived from the game's files (imported levels, textures, meshes) is made on the player's machine or stays local;
  it is never committed or shipped (`.gitignore`: `/extracted/`, `/assets-cache/`, `*.dds`, `*.ktx2`, `.scratch/`).

## Tooling (keep and merge it)

- **Import a level into the Unity editor, editor-only, for finding things.** `native/ffx-import` already writes a map
  as glTF (`ffx-import --game-dir DIR --out DIR map /map/bsil/bsil00/`; see `native/ffx-import/src/main.rs` and
  `maps.rs`). An editor menu or command (under `Assets/FFXU/Editor/`) that imports a chosen room's glTF into a
  scratch scene would let you click through Besaid's meshes, materials and textures and find the foliage. The
  imported data must live in an ignored folder (`/extracted/` or `.scratch/`), never under tracked `Assets/` paths,
  and nothing of it may reach a player build. Guard both (a check in `BuildChecks.cs` or the privacy check).
- **A foliage census:** a command that lists, per room, the materials and textures that look like foliage (alpha-cut,
  green-dominant, named or laid out like leaves), with counts and a contact sheet of the textures. Run it on every
  Besaid room. That list is the input to the generative rules.
- Anything else you build to measure or look (a capture command, a cost probe) is kept, documented in
  `docs/dev-tools.md`, and merged with the experiment.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Investigate.**
   - Read how FFXU draws map meshes now (`Runtime/Map/`, `MapSurfaces`, its README: how alpha-blended and
     alpha-cut surfaces are told apart).
   - Build the level-import tooling and the foliage census, and run them on Besaid's rooms: the beach, the village,
     the temple, the paths, the waterfall and underwater rooms. Developer save 7 is Besaid beach; `tools/sweep.py`
     and `ffx-import maps` name the rest.
   - Write `docs/research/foliage-besaid.md` (ignored by git: it may name local paths) and a tracked summary in
     `Runtime/Look/` or `docs/` (no local paths). Cover what kinds of foliage exist, how the game draws each, and
     which upgrade fits each.
   - Propose 2 or 3 approaches, with their cost and how general each is.
2. **Show the options.** Put pictures of the classic look and of quick mock-ups or prototypes of each approach on
   the same Besaid spots (beach, village, an underwater spot) on a choice gallery: `~/served-html/ffxu/foliage/`,
   following the choice-gallery skill (`~/.llm-general/skills/choice-gallery/SKILL.md`). Give the owner the URL
   through the lead. Use a served gallery (`served-gallery` skill) for pictures that are progress, not choices.
3. **The experiment.** Build the most promising approach for Besaid in the Remastered look, generatively (rules, not
   placement), behind a setting and a `--foliage=off|on` flag for before and after. If the owner has picked on the
   gallery by then (the lead passes the pick on), build that one.
4. **Live on the test box.** Besaid beach and village, and one underwater spot, in both looks: before and after
   pictures, a 60 fps clip of wind on the foliage while walking, and the cost (exclusive run, at most 300 s).

## Helpers

You may run up to 2 subagents of your own at a time (Opus, high or medium effort, never xhigh), for example one on
the import tooling while you investigate. Give each a narrow brief, keep them inside this worktree, and close them
when they're done. They follow the same rules.

## Checks

- Classic look unchanged; the 3-save sweep (7, 15, 27) stays exact at ×1 (the sweep's picture check runs in its own
  look; say how you kept it comparable if it uses Remastered).
- No game-derived file tracked: `git status` and `python3 -I tools/check-privacy.py` before every commit, and a
  check that a player build contains no imported level.
- Gates: `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed); native gates if `ffx-import` changes.

## Files you own

New files under `Runtime/Look/Foliage/` (or similar), `Assets/FFXU/Editor/` (the import tool and census), the shaders
you add, the setting (one row), and your tests. `Runtime/Map/` only for the hook that hands foliage surfaces to the
new look, kept small. Other lanes now: smooth-3d (effects and `StateView3D.cs` blending), ctb-portraits (battle
avatars), battle-polish (battle outlines), cloister-all (cloister skip), a Kiro sphere-grid job: don't edit their
files. Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during
checks: restore them before committing (RULES).

## When done

Commit on `lane/foliage`, then message the lead "ready foliage <sha>" with:
- the findings (the census, the approaches);
- the gallery URL and the owner's pick if any;
- what the experiment does;
- the before/after pictures and the clip (paths);
- the checks and the cost;
- what it would take to apply everywhere.

Send a short progress note to the lead when the gallery is up.
