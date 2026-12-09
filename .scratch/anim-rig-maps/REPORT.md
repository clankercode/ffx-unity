ready 93a7267e

# B156 anim-rig-maps Report

## Rules as Built

Implemented in `native/ffx-import/src/rig.rs` (reusing `chars.rs` `character_skeleton` and `character_points`):

- **Left/right from §4.5:** `0x04 = Hand.L`, `0x05 = Hand.R`, `0x07 = Foot.L`, `0x08 = Foot.R`, `0x13 = Shoulder.R`, `0x14 = Shoulder.L`, `0x0e = Weapon.R`, `0x0f = Item.L`, plus `0x0c = LeftEye`, `0x0b = RightEye`, `0x16 = Eyelid.L`, `0x15 = Eyelid.R`.
- **Person labeller:** Computes global bind poses (`T·Rz·Ry·Rx·S`), measures `body_height = feet_y - head_y` (fixing tall hair/dress outliers `c043`, `c121`, `n248` generally without overrides), merges co-located bones within `1%` of `body_height` keeping the **last** bone of each co-located cluster (capturing accumulated helper rotations before the outgoing segment), stops legs at `lca(foot_l, foot_r)`, names spine (`Hips`, `Spine`, `Chest`, optional `UpperChest`, `Neck`, `Head`, `Jaw`, `LeftEye`, `RightEye`) and limbs using Unity `HumanBodyBones` names, and extracts non-overlapping FFXU chains (`Eyelid.L`/`Eyelid.R` from `0x16`/`0x15`, horizontal backward pelvis `Tail` with `dz > |dy|`, `Hair.*`, `Cloth.*`).
- **Wakka decision (`c003`, `c045`, §8 risk 1):** Chose **skeleton-shape symmetry** over a looser hand-mirror tolerance. Wakka's right arm is folded across the chest (`dx ≈ 41%` of height), so loosening hand mirror tolerance would weaken the check across monsters. Instead, when hands fail the 5% mirror test, a skeleton passes if feet mirror within 5% in X/Y on opposite sides, head is centered within 10% X, and left/right arm and leg long-segment lengths match within 3% of `body_height` (Wakka's match to 3 decimals). Tilted/swapped models (`n199`/`n200`) still fail and cleanly inherit from `n066`.
- **Pipeline:** (1) direct labelling (people/props; monsters/aeons/families tried as people first), (2) parent-list inheritance (`c90x` from `c10x`, `n199`/`n200` from `n066`, `m112` from `c004`, humanoid `k*`/`m*`), (3) checked-in `OVERRIDES` + inheritance from overrides, (4) creature rigs (`Root`, `Hips`, `Body`, `Head`, `Jaw`, `Limb.<side><n>.<seg>` split at paired-limb LCAs, `Tail`, `Wing.L`/`Wing.R`, `Chain.<n>`). Inherited/overridden maps recompute rest poses and alignment from the target model's own bind pose.

## JSON Format (`<cache>/chr/<model>.rig.json`, format v1)

Written beside `<cache>/chr/<model>.glb` by `Importer::import_character` and `setup::import_all`, and standalone via `ffx-import --out CACHE rig-maps` or `setup::import_rig_maps` (updates existing caches without re-importing `.glb` files; checks `"format": 1`). Top-level fields: `format`, `model`, `kind` (`person|creature|prop`), `source` (`labelled|inherited|overridden`), `inherited_from`, `bone_count`, `alignment` (`rotation: [0,0,1,0]`, `y_down: true`, `height`, `feet_y`, `hips_height`), `bones` (`[{name, element, rest_position, rest_rotation}]`), `chains` (`[{name, elements, rest_positions, rest_rotations}]`), `sockets` (`[{name, point, kind, element, offset}]`).

## Real-Data Census vs §2.4 (859 `.chr` models; 0.82 s total write)

| Kind | Labelled | Inherited | Overridden | Failed | Total |
|---|---:|---:|---:|---:|---:|
| `person` | 250 | 55 | 3 | 0 | 308 |
| `creature` | 354 | 4 | 0 | 0 | 358 |
| `prop` | 190 | 0 | 0 | 0 | 190 |
| **No skeleton** | — | — | — | — | 3 (`k201`, `k303`, `k403`) |

- **§2.4 people target (`c*` 35 + `n*` 224 = 259):** **256 / 259** before overrides (target ≥ 250), **259 / 259** after overrides, **0 failures**. All 308 people contain all 17 core `HumanBodyBones` with 0 duplicate elements, 0 overlapping chains, and 0 bad alignments; all 358 creatures have 0 duplicate limb elements.

## Override Table (`rig::OVERRIDES`, 3 entries)

Fixing `body_height` eliminated overrides for `c043`, `c121` (+`c921`), and `n248`. Only 3 models remain:

- `c051` (0 points, unique parent list): core 22 bones + 14 sockets.
- `c999` (0 points, unique parent list): core 24 bones (incl. eyes) + `Eyelid.L`/`Eyelid.R` + 14 sockets.
- `n240` (broken `0x04/0x05/0x0e/0x0f` set to 0): core 22 bones + 4 hand/item sockets.

## Spot-Check Maps (names only)

- `c001` (`person`, `labelled`): 22 bones (`Hips`, `Spine`, `Chest`, `Neck`, `Head`, `Jaw`, `Left/Right Shoulder/UpperArm/LowerArm/Hand/UpperLeg/LowerLeg/Foot/Toes`), chains `Cloth.0`, 14 sockets.
- `c004` (`person`, `labelled`) & `m112` (`person`, `inherited` from `c004`): 22 bones, chains `Tail`, `Cloth.0`, 14 sockets.
- `c003` & `c045` (`person`, `labelled` via shape symmetry): 22 bones, chains `Cloth.0`, 14 sockets.
- `n066` (`person`, `labelled`; `n199`/`n200` inherit from `n066`): 22 bones, 0 chains, 11 sockets.
- `m001` (`creature`, `labelled`): `Root`, `Hips`, `Head`, `Limb.L0.0..4`, `Limb.R0.0..4`, chains `Tail`, `Chain.0`, 6 sockets.
- `m009` (`creature`, `labelled`): `Root`, `Hips`, `Body`, `Head`, `Limb.L0.0..5`, `Limb.R0.0..5`, chains `Tail`, `Chain.0..2`, 6 sockets.

## Files Changed & Tests

- Changed: `native/ffx-import/src/rig.rs`, `native/ffx-import/src/lib.rs`, `native/ffx-import/src/setup.rs`, `native/ffx-import/src/main.rs`, `docs/dev-tools.md`. (No C# changes; runtime/Lua `ffxu.anim.rig` stays for lanes 3 and 7 because map generation is native archive import work.)
- `cargo clippy -p ffx-import --lib --bins -- -D warnings`: pass (0 warnings).
- `cargo test --release -p ffx-import rig::`: **7 passed, 0 failed** (synthetic person, left/right & asymmetry rejection, Wakka shape symmetry, creature & prop, parent-list inheritance + override + failure report, JSON round-trip & sidecar format check, real-archive census).
- `tools/native.sh clippy`, `build linux`, `install-unity linux`, `test`: pass (**349 passed, 0 failed, 3 ignored, 0 skipped** game-gated tests).
- `python3 -I tools/check-privacy.py`: clean. No Unity C# changed, so `unity.sh check` / sweep not run.
- Scratch leftovers: `.scratch/anim-rig-maps/` contains only `BRIEF.md`, `PROMPT.md`, `REPORT.md` (all game-derived test caches deleted; x-left/x-boss run folders clean).

## Notes for Lane 3 (`anim-rig-seam`)

- `bones`, `chains`, and `sockets` are JSON arrays of objects so C# can parse with either `UnityEngine.JsonUtility` (IL2CPP-safe, zero reflection) or `Newtonsoft.Json.Linq.JObject`.
- Per-bone `rest_rotation` (`[x,y,z,w]`) and `rest_position` are in game character space (y-down); `alignment.rotation` is `K = [0,0,1,0]` and `alignment.hips_height` provides leg length directly for §8 foot-planted scaling.
- `Eyelid.L`/`Eyelid.R` are already emitted for `c101..c108`, `c121`, `c122`, `c307`, `c901..c908`, `c921`, `c922`, `c999`, `k998`, ready to replace `ProceduralBlink.cs`'s hardcoded element table.
