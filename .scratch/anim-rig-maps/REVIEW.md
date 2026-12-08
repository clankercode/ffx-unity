review anim-rig-maps: land with follow-ups
9ec553fc

Reviewer: Opus 5.5, effort high. Branch lane/anim-rig-maps, reviewed from ready 93a7267e / REPORT 88ff37f7.
Head 9ec553fc is the merge of ffxu-dev (ba0f3c87, clean) over the last fix c54252de; the checks below ran there.

## Findings and fixes (one commit each)

1. **Inherited maps copied the donor's sides blindly.** 094cb1fd. `native/ffx-import/src/rig.rs:2035`
   `mirrored_limb_groups`, `:2073` `swapped_side_name`, used at `:2091` in `inherit_from`. Five inherited people
   (n199, n200, k213 from n066; k016 from n042; k204 from n072) have their legs mirrored relative to the donor. Their
   own §4.5 foot points and clip frame 0 both confirm it. `LeftUpperLeg` and the bones below it sat on the right.
   Inheritance now compares each limb group (arms, legs) of the donor map with the child's own bind pose and swaps
   the side names and the Hand/Foot sockets of a mirrored group. No case was ambiguous. Test:
   `inherited_map_swaps_sides_mirrored_in_the_childs_own_skeleton` (`:3009`).
2. **Toes kept a frozen helper or a heel.** 4f80466a. `rig.rs:1244` (label_leg), `:1263` `find_toe_child`, `:1295`
   `is_forward_of`, `:1302` `last_colocated`. The merge rule was applied everywhere except toes, which kept the
   *first* bone of a co-located cluster. Checked against every clip, 337 of 506 kept toe bones never animate; on
   n076/k212 the "toe" was a heel helper behind the foot. Toes are now the chain joint only if it lies in front of
   the foot; otherwise the forward child is used, searching through heel helpers. Either way the last co-located
   bone is kept. After the fix: frozen toes 0, toes in front of the foot 308/308. Test:
   `toes_keep_the_last_colocated_bone_and_skip_heel_helpers` (`:2960`).
3. **Eye points off the head became eyes.** eee7dfbb. `rig.rs:1513` (label_person). c005 RightEye was element 0
   (the root); on c007 and c041, LeftEye was element 54, which is not on the head. Eye points 0x0b and 0x0c are now
   mapped only when the bone hangs under Head or Neck. 44 eyes are kept (23 L, 21 R). Test:
   `eye_points_outside_the_head_are_not_mapped` (`:2992`).
4. **JSON not readable by JsonUtility; space not stated; old caches kept.** c54252de. `rig.rs:26` `FORMAT = 2`,
   `:33` `ALIGNMENT_SPACE`, `:196` chain `joints` writer, `:280` reader; docs/dev-tools.md "Character rig maps".
   Chains wrote `rest_positions`/`rest_rotations` as arrays of arrays, which `JsonUtility` can't read. They are now
   `joints: [{element, rest_position, rest_rotation}]`, with `elements` kept. The alignment block's half-turn alone
   was not the conversion: `StateView3D.RowMajor` also mirrors X. The block now carries `mirror_x: true` and a
   `space` string (Unity = K·S·p, K·S·R·S with S = diag(-1,1,1)). FORMAT moves to 2, so caches written by the
   unfixed labeller are rewritten on the next import or `rig-maps` run. A cache of the original lane's files was
   rewritten to format 2 in place. Test: `rig_json_has_no_nested_arrays_and_states_its_space` (`:3101`); the round
   trip now covers chains.

No C# changed.

## What was checked and held

- Report reproduced: person 250 labelled / 55 inherited / 3 overridden / 0 failed (308), creature 354 + 4
  inherited (358), prop 190, people 256 → 259 of §2.4, no skeleton k201/k303/k403. Two full runs: 856 files, byte
  identical (also after fix 4).
- **Merge rule.** Except for toes, keeping the last bone of a co-located cluster is right. The retarget offset uses
  global rotations, and the last bone's global rotation includes the helpers' rotations. 381 of 3,091 kept bones
  are static while a co-located ancestor animates. Most are Chest (the arms' branch point) and Neck. A global
  retarget handles them, but a local-rotation copy would not (note for lane 3).
- **Wakka rule.** It fires only on c003 and c045 (hand mirror dx/bh 0.464); the sides match the points and clip
  frame 0. The four monsters labelled as people (m124, m248–m250) passed the strict hand test, not the Wakka rule.
  The rule never accepted a non-person.
- **Inheritance/overrides.** Parent lists match the spec (k←n 34, m←n 9, c←c 8, n←n 2, k←c 1, m112←c004, creature 4).
  Bone count is checked; geometry is now checked per limb group (fix 1). Overrides c051, c999 and n240 load as
  Overridden, are documented in `rig::OVERRIDES`, and pass the geometry check.
- **Pipeline cost.** The catalog is built once per Importer, about 0.8 s on a worker thread. `rig-maps` runs in
  0.77 s.

## Geometry check per sampled model (bind pose, names only)

c001 pass, c002 pass, c003 pass, c004 pass, m112 pass, c005 pass, c006 pass, c007 pass, c008 pass, c101 pass,
c104 pass, n066 pass, n211 (child) pass, n249 (robed) pass, m130 (biggest creature) pass, m006 (winged, Wing.L/R)
pass.
Census of all 308 person maps: 7 failing before the fixes, 3 after. The 3 left (n199, n200, k213) are arm flags
from a tilted bind pose; at clip frame 0 the arms are on the right sides, so these are false positives of the check.

## Checks

- `cargo clippy -p ffx-import --lib --bins -- -D warnings`: clean
- `cargo test --release -p ffx-import` (FFX_GAME_DIR set; census test real, 0.7 s): 58 + 4 passed, 0 failed
- rig tests: 11/11 (lane 7 + review 4)
- `tools/native.sh clippy`: clean; `build linux`: ok; `install-unity linux`: ok;
  `test`: 366/0/3 (pass/fail/ignored; lane had 349/0/3 before the ffxu-dev merge and review tests)

## Follow-ups (not blocking)

1. `ffx-import doctor` and first-run do not notice missing or stale rig maps. A cache made before this lane, or at
   format 1, is only refreshed by `import_character` (which skips models whose `.glb` is current but writes the
   `.rig.json`), `import_all` or `rig-maps`. A doctor line counting `chr/*.glb` without a current `.rig.json` would
   close this.
2. `tools/release.sh` ships no cache; maps are made at the player's first run by `setup::import_all`, which
   includes `import_rig_maps`. No manual step is needed, but nothing checks it either (see 1).
3. Lulu c005: only `Cloth.0` [98, 99] is found as a chain. Her skirt and hair bones are not chained.
4. Creatures: in 31 of 427 limbs (m022–m027, m035–m038, m084, m103, m117 and others) the tip lies on the opposite
   side from the limb's point. Harmless now, since no lane retargets creatures, but check before one does.
5. rig.rs was not rustfmt-clean at the lane's head (24 diffs); the formatting was left alone.

## Notes for lane 3 (retarget) and lane 6 (faces, hands)

- Convert once: Unity position = K·S·p, rotation = K·S·R·S, S = diag(-1,1,1), K = `alignment.rotation`. This is
  exactly `StateView3D.GameBone`/`RowMajor`. +X in game space is the character's left.
- `rest_rotation` is the **global** bind rotation, with scale stripped. Build offsets from global rotations
  (O = R(G_rest)^-1 · R(T)). A local copy freezes limbs below static helpers (Chest, Neck, some Spine).
- Sides come from §4.5 points, never names. Inherited maps now follow the child's own sides (fix 1).
- Toes are now animated bones. A model with no forward toe child has no Toes entry.
- Eyes exist only when their point hangs under the head (44 models). Jaw is socket 0x0d. Eyelids (0x15/0x16) come
  through as sockets/chains as the lane wrote them; c101's {131, 132} match ProceduralBlink.
- Read with JsonUtility into `[Serializable]` classes. Every array holds numbers, strings or objects. Check
  `format == 2`.
