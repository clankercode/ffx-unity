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
| `motion_hokan` | `MotionHokan` | `u16` | `+0x73a` (`l::HOKAN`) | Blend (interpolation) frames into the next clip (`Ch_MotionSetHokan`; `Ch_MotionSet` sets 4 or the pending `NEXT_HOKAN`). |
| `motion_next_hokan` | `MotionNextHokan` | `u16` | `+0x73c` (`l::NEXT_HOKAN`) | Pending blend frames for the next motion (`Ch_MotionSetNextHokan`; 0 none, a request for 0 is stored as 1; taken into `HOKAN` and cleared by the next `Ch_MotionSet`). |
| `motion_hokan_left` | `MotionHokanLeft` | `u16` | `+0x752` | Blend steps left (`Ch_SetMotionSeq` loads `HOKAN`, 0 as 1). Each applied update moves every bone `1/left` of the way to the new clip (`SG_BlendToTarget`), then counts it down while above 1. With hokan 4 the snapshots read 3, 2, 1 (3/4, 2/4, 1/4 of the old pose left); the first 1 is still 1/4 short. The next update lands and sets `flags` bit 16 (`0x10000`): `left == 1` with that bit is steady, without it the last step is still to come. |
| `motion_start` | `MotionStart` | `f32` | `+0x718` | Active clip's live start frame (8.8 fixed `i32 / 256.0`, frames of 1/30 s; `Ch_SetMotionSeq`). |
| `motion_end` | `MotionEnd` | `f32` | `+0x71c` | Active clip's live end frame (8.8 fixed `i32 / 256.0`; `Ch_SetMotionSeq` stores `end - 1`, i.e. 1/256 below the exclusive end, and `Ch_MotionLoopFrame` wraps past it). |
| `motion_length` | `MotionLength` | `f32` | `+0x720` | Active clip's live loop length (8.8 fixed `i32 / 256.0`, `end - start`; `Ch_SetMotionSeq` / `Ch_MotionLoopFrame`). |
| `motion_loops_left` | `MotionLoopsLeft` | `i16` | `+0x724` (`l::MOTION_LOOPS_LEFT`) | Loops left of the active motion (`Ch_MotionGetLoop`; 0 loops forever). `Ch_MotionLoopFrame` takes one off at each wrap; on the last loop (1) it parks the frame on the clip's last whole frame instead of wrapping. |
| `motion_loop` | `MotionLoop` | `u16` | `+0x726` (`l::MOTION_LOOP`) | Pending loop count for the next motion (`Ch_MotionSetLoop`; `0xffff` none, written by `Ch_MotionSet` and once `Ch_SetMotionSeq` has taken it). |

All eight reads are pure read-only `Mem` reads using `ffx_chara::layout` constants where present (`HOKAN`,
`NEXT_HOKAN`, `MOTION_LOOPS_LEFT`, `MOTION_LOOP`) and local constants in `crates/ffx-state/src/read.rs` for the four
offsets not yet in `ffx_chara::layout`. Signed `i32` decoding for `+0x718`/`+0x71c`/`+0x720` matches `u32` for every
positive frame count and avoids wrapping `end - 1 == -1` (a zero-length clip) to `16777216.0`.

## For the animation layer (lanes 4-7)

- **Blend weight.** The game's blend is linear over `motion_hokan` applied updates. The weight toward the new clip at a
  snapshot is `1 - motion_hokan_left / motion_hokan` while `(flags & 0x10000) == 0`, and exactly 1 once the bit is set
  (the bit is cleared again by the next `Ch_SetMotionSeq`). Don't treat `motion_hokan_left <= 1` as finished: that
  ends the blend one update early.
- **Clip span.** `motion_length` is the clip's playing span in frames (`end_exclusive - start`); use it directly.
  `motion_end` is the game's stored `end_exclusive - 1/256`; `motion_start + motion_length` is the exclusive end.
- **Loops.** `motion_loops_left` is the game's `i16` (0 endless). A clip on its last loop (1) stops on its last whole
  frame rather than wrapping: a 1 whose frame has stopped at `motion_start + motion_length - 1` has finished.
- **When the countdown holds.** `+0x752` only moves on an update that applies the character's motion
  (`SG_UpdateMotion(chr, apply)` with `apply` non-zero); otherwise it keeps its value.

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
  `--selftest-motion-blend --devsave=7` verifies on Besaid, for the leader (stand -> walk -> run -> stand) and an
  NPC: the first count after a change is hokan-1, one step per update until the done bit, each clip's bounds, and
  loops_left only dropping at a wrap. `SnapshotMotionBlendTests` checks the same rules on fixed samples.

## Offering it upstream

The patch is already in upstream form. It is additive, touches only `ffx-state`, and reads memory without writing it.
It adds eight `Actor` fields at the end of the motion group, bumps `API_VERSION` 13 → 14, updates the pinned schema
hash and `docs/state-api.md`, and adds one unit test. The doc comments state the game's rules: the countdown with the
`flags` bit 16 done bit, the last loop parking at 1, and `0xffff` for no loop. Upstream needs no FFXU code to use it.
To offer it, export the pinned revision, apply the four patches above it, then apply this one and commit it alone; the
result is a single commit on `0bdfabe`. FFXU accepts upstream's field names if they differ (see "Dropping it").
The choice is between offering it now, so upstream carries API 14 and FFXU drops its fifth patch, and carrying it
until upstream adds motion data of its own.

## Dropping it

Drop this patch once `upstream/ffx-rust` is bumped to a revision whose `ffx-state` exposes these actor motion blend,
clip range, and loop fields:

1. Remove `ffx-state-motion-blend.patch` from `docs/upstream/carried-patches.txt`.
2. Run `tools/ffx-rust-source.sh --write-config` and regenerate `unity/FFXUnity/Assets/FFXU/Api/GameStateApi.g.cs` with
   `cargo run -p ffx-state-cs` (updating any field names in FFXU if upstream chose different ones).
3. Run `tools/native.sh clippy`, `tools/native.sh test`, `tools/native.sh build linux`,
   `tools/native.sh install-unity linux`, `tools/unity.sh check`, and `tools/unity.sh test EditMode "StateReader|GameState"`.
4. Move this entry out of the "Currently carried" table in `docs/upstream/README.md` and remove the `.patch` file.
