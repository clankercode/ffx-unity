# B156 anim-rig-maps: a rig map per game model, made by the importer (animation layer, lane 1)

The owner approved the animation layer (2026-12-08 20:4x: all eight questions in §10 of the spec as recommended).
This lane is §9 lane 1. The spec is `docs/superpowers/specs/2026-12-07-animation-layer-design.md`; read §1, §2.1,
§2.4, §4.1, §4.5, §7 and §8 first. Lane 2 (B157 anim-snapshot) runs beside this one and touches other files.

## What to build

A **rig map** per game model, made by tool at import time (never by hand per model), written as
`<model>.rig.json` into the data folder beside the classic model. Nothing of the game's element tables goes in git
except the short override table the owner approved (§10 Q2).

1. **Native, in `native/ffx-import`** (a new module, e.g. `rig.rs`; reuse `chars.rs`: `points_in`,
   `character_points`, `character_skeleton`):
   - read each model's parent list, bind pose (`.chr`, local = T·Rz·Ry·Rx·S) and attachment points;
   - people: anchors at points 0x9 (head), 0x6 (hips), 0x4/0x5 (hands), 0x7/0x8 (feet); walk each limb up to the
     spine, merge bones at one place, name joints by their long segments; name the spine from the hips to the head;
     canonical names are Unity `HumanBodyBones` names (§4.1, §10 Q1), plus FFXU's chains (`Tail`, `Hair.*`,
     `Cloth.*`, `Eyelid.*`);
   - checks: each arm two long segments, each leg two or three; the hands mirror about the body within 5% of the
     height; the head above the hips. **Left and right come from the spec's socket table (§4.5: 0x4 = `Hand.L`,
     0x5 = `Hand.R`, 0x7 = `Foot.L`, 0x8 = `Foot.R`, 0x13/0x14 shoulders), not from the throwaway
     `.scratch/landed/anim-layer-spec/tools/label.py`** (review follow-up (c));
   - Wakka (`c003`, `c045`): the bind pose holds a hand at the body. Decide from the skeleton's shape or a looser
     mirror tolerance (§8 first risk); say which and why;
   - a model with no points, or one that fails, takes the map of a model with exactly the same parent list
     (`c90x` from `c10x`, `n199`/`n200` from `n066`), then the override file;
   - creatures (monsters): `Root`, `Hips`, `Body`, `Head`, `Jaw`, `Limb.<side><n>.<segment>`, `Tail`, `Wing.<side>`,
     `Chain.<n>`, anchored on their points (§4.1). Props: `Root` plus sockets;
   - sockets (§4.5) from the attachment points: element plus offset;
   - the alignment `K` (half a turn about z as `StateView3D.GameRoot` places models, the game's y-down, the height
     from the feet) and each mapped bone's rest offset data needed later (§4.1 "rest-pose correction").
2. **The override file**: a short checked-in table of element numbers for the 6 entries covering 7 models (`c043`,
   `c051`, `c121` (+`c921` by parent list), `c999`, `n240`, `n248`), like `ProceduralBlink.cs`'s eyelid elements.
   Find the element numbers by reading the skeletons with your tool, not by guessing.
3. **The import step**: write `<model>.rig.json` for every character and monster model at first run, beside the
   classic models (follow how `ffx-import` writes its other per-model files and how the first-run import calls it).
   An existing data folder gets the maps on the next import without a full re-import, if the importer allows a step
   on its own; say how.
4. **The import report**: counts of labelled, inherited, overridden and failed maps, per kind (person, creature,
   prop), and the list of failures. Target from §2.4: 250 of 259 people labelled or inherited before overrides, all
   259 after; creature rigs for the monsters.
5. **A reader in C#** is lane 3's job (`CanonicalRig`, `RigMap`, `IRigView`). This lane may add only a small parser
   test fixture if it helps prove the JSON shape; don't build the seam here.

## Checks

- Native unit tests: the labeller on synthetic skeletons (a person, a mirrored pair, Wakka's asymmetric bind pose,
  a creature, a failure that falls back by parent list, an override); the JSON shape. `tools/native.sh clippy`,
  `build linux`, `install-unity linux`, `test`.
- The real data: run the import step on this machine's game data (`FFX_GAME_DIR`, read-only) into a scratch data
  folder under `.scratch/anim-rig-maps/` and report the counts against §2.4; spot-check Tidus (`c001`), Kimahri
  (`c004`, tail chain; `m112` inherits it), Wakka (`c003`), an NPC (`n066`) and two monsters by printing their
  maps. Delete the scratch data folder when done (it holds game-derived data; never commit it).
- `tools/unity.sh check` if any C# changes. The sweep stays exact (`tools/xleft.sh sweep 7 15 27`) only if runtime
  code changed; this lane should not change what the player draws.

## When done

`.scratch/anim-rig-maps/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the rules as built (with the
Wakka decision), the JSON format, the counts table against §2.4, the override table, the spot-check maps (names
only, no game data), files changed, tests, and notes for lane 3.
