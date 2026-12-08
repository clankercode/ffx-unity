# Carried ffx-state change: actor motion blend, live clip range, and loop counts

`ffx-state-motion-blend.patch` applies to the pinned `ffx-rust` revision (`0bdfabe`), listed last in
`docs/upstream/carried-patches.txt` (it touches only `crates/ffx-state/src/lib.rs`, `crates/ffx-state/src/read.rs`, and
`docs/state-api.md`). Written by lane B157 (`anim-snapshot`), 2026-12-08, with the owner's approval of Q7 in the
animation layer design (`docs/superpowers/specs/2026-12-07-animation-layer-design.md`). FFXU carries it at build time;
`upstream/ffx-rust` stays untouched and read-only. Whether to offer it upstream is the owner's call.

## Why

The animation layer (`docs/superpowers/specs/2026-12-07-animation-layer-design.md`, §2.1, §4.3, §4.4) samples clip
overrides at the game's motion frame and speed, scales a clip to the active motion's frame count, and cross-fades from
its last drawn pose across a motion change over the game's blend window (`HOKAN` frames).

At `ffx-state` API 13, `Actor` carried only `motion` (`+0x72c`), `motion_frame` (`+0x740`, 8.8 fixed), and
`motion_speed` (`+0x750`, 8.8 fixed). The character record in game memory (`g_ChrArray`, `ffx_chara::layout` and
`ffx_chara::motion::bridge::ch_set_motion_seq` / `ch_motion_loop_frame`) already holds the blend window, live countdown,
active clip bounds, and loop counts on the same 64-byte region (`+0x718..+0x754`), so exposing them in the snapshot
lets lanes 4, 5, and 7 drive retargeting, drawn-moment sampling, and clip overrides without reading game memory or
hardcoding a fallback 4-frame cross-fade.

## What the patch does

Raises `ffx_state::API_VERSION` from `13` to `14`, pins the updated schema hash (`0xfb5b_14ad_1f32_c65f`), updates the
schema block in `docs/state-api.md`, and appends eight fields to `Actor` (22 bytes per actor in the encoded snapshot):

| Field (`Actor`) | C# (`GameStateApi.g.cs`) | Type | Offset / constant | Meaning |
| --- | --- | --- | --- | --- |
| `motion_hokan` | `MotionHokan` | `u16` | `+0x73a` (`l::HOKAN`) | Blend (interpolation) frames into the next clip (`Ch_MotionSetHokan`; default 4 on a sequence). |
| `motion_next_hokan` | `MotionNextHokan` | `u16` | `+0x73c` (`l::NEXT_HOKAN`) | Pending blend frames for the next motion (`Ch_MotionSetNextHokan`; 0 none, consumed into `HOKAN` when the next sequence starts). |
| `motion_hokan_left` | `MotionHokanLeft` | `u16` | `+0x752` | Remaining blend countdown frames (`Ch_SetMotionSeq` loads `HOKAN.max(1)` and each update steps by `1 / left` and decrements it down to `1`, which is steady state / 100% target pose; `> 1` while actively blending). |
| `motion_start` | `MotionStart` | `f32` | `+0x718` | Active clip's live start frame (8.8 fixed `i32 / 256.0`, frames of 1/30 s; `Ch_SetMotionSeq`). |
| `motion_end` | `MotionEnd` | `f32` | `+0x71c` | Active clip's live end frame (8.8 fixed `i32 / 256.0`; `Ch_SetMotionSeq` stores `end - 1`, i.e. 1/256 below the exclusive end, and `Ch_MotionLoopFrame` wraps past it). |
| `motion_length` | `MotionLength` | `f32` | `+0x720` | Active clip's live loop length (8.8 fixed `i32 / 256.0`, `end - start`; `Ch_SetMotionSeq` / `Ch_MotionLoopFrame`). |
| `motion_loops_left` | `MotionLoopsLeft` | `i16` | `+0x724` (`l::MOTION_LOOPS_LEFT`) | Loops left of the active motion (`Ch_MotionGetLoop`; 0 loops forever, decremented on wrap in `Ch_MotionLoopFrame`). |
| `motion_loop` | `MotionLoop` | `u16` | `+0x726` (`l::MOTION_LOOP`) | Pending loop count for the next motion (`Ch_MotionSetLoop`; `0xffff` when none is pending). |

All eight reads are pure read-only `Mem` reads using `ffx_chara::layout` constants where present (`HOKAN`,
`NEXT_HOKAN`, `MOTION_LOOPS_LEFT`, `MOTION_LOOP`) and local constants in `crates/ffx-state/src/read.rs` for the four
offsets not yet in `ffx_chara::layout`. Signed `i32` decoding for `+0x718`/`+0x71c`/`+0x720` matches `u32` for every
positive frame count and avoids wrapping `end - 1 == -1` (a zero-length clip) to `16777216.0`.

## Tests

- `ffx-state` unit tests:
  - `the_motion_blend_and_clip_range_fields_decode_from_an_actor_record` in `crates/ffx-state/src/read.rs` verifies all
    eight fields from fixed actor records (normal active clip and zero-length / endless-loop edge cases).
  - `a_snapshot_encodes_its_fields_in_order`, `the_version_pins_the_schema`, `the_schema_lists_every_field`, and
    `doc_tests::the_doc_lists_the_schema` in `crates/ffx-state/src/lib.rs` verify the API 14 encoding, pinned schema
    hash, and `docs/state-api.md` match.
- FFXU native tests: `ffx-state-cs`'s `the_bindings_are_current` verifies `GameStateApi.g.cs` matches the schema;
  a patch-apply check verifies `ffx-state-motion-blend.patch` applies cleanly with `git apply --check` on a clean
  export of the pinned `ffx-rust` revision.
- Unity EditMode & live checks: `StateReaderTests` verifies C# decode round-trip of the new fields;
  `--selftest-motion-blend --devsave=7` verifies live hokan countdown and clip bounds across a stand -> walk -> stand
  motion change on Besaid.

## Dropping it

Drop this patch once `upstream/ffx-rust` is bumped to a revision whose `ffx-state` exposes these actor motion blend,
clip range, and loop fields:

1. Remove `ffx-state-motion-blend.patch` from `docs/upstream/carried-patches.txt`.
2. Run `tools/ffx-rust-source.sh --write-config` and regenerate `unity/FFXUnity/Assets/FFXU/Api/GameStateApi.g.cs` with
   `cargo run -p ffx-state-cs` (updating any field names in FFXU if upstream chose different ones).
3. Run `tools/native.sh clippy`, `tools/native.sh test`, `tools/native.sh build linux`,
   `tools/native.sh install-unity linux`, `tools/unity.sh check`, and `tools/unity.sh test EditMode "StateReader|GameState"`.
4. Move this entry out of the "Currently carried" table in `docs/upstream/README.md` and remove the `.patch` file.
