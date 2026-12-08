# B157 anim-snapshot: the game's motion blend data in the snapshot (animation layer, lane 2)

The owner approved the animation layer (2026-12-08 20:4x: all eight questions in §10 as recommended; Q7 "yes": a
carried patch to `ffx-state` is acceptable). This lane is §9 lane 2. Spec:
`docs/superpowers/specs/2026-12-07-animation-layer-design.md`; read §2.1, §4.3, §4.4 and §8 first. Lane 1 (B156
anim-rig-maps) runs beside this one in `native/ffx-import`; stay out of it.

## What to build

1. **A fifth carried patch** to ffx-rust's `ffx-state`, `docs/upstream/ffx-state-motion-blend.patch`, listed last in
   `docs/upstream/carried-patches.txt`, with a write-up `docs/upstream/ffx-state-motion-blend.md` and a row in
   `docs/upstream/README.md`'s "Currently carried" table (why, pinned rev, how to drop it). Follow the four patches
   already carried exactly (`tools/ffx-rust-source.sh` applies them strictly; check yours applies with
   `git apply --check` on a clean export). `upstream/` itself stays read-only.
2. **The fields**, added to the actor record that `upstream/ffx-rust/crates/ffx-state/src/read.rs` `actors()` fills,
   from `upstream/ffx-rust/crates/ffx-chara/src/layout.rs`:
   - `HOKAN` (`+0x73a`): the blend frames into the next motion, and `NEXT_HOKAN` (`+0x73c`);
   - the remaining hokan countdown (`+0x752`);
   - the active clip's live start, end and length (`+0x718`, `+0x71c`, `+0x720`, 8.8 fixed; see `Ch_SetMotionSeq`);
   - the loop count `MOTION_LOOPS_LEFT` (`+0x724`) and `MOTION_LOOP` if cheap.
   Use the layout constants, decode 8.8 fixed the way `MOTION_FRAME`/`MOTION_SPEED` already are, and bump the API's
   minor version the way ffx-state does for an added field.
3. **The C# bindings**: regenerate `unity/FFXUnity/Assets/FFXU/Api/GameStateApi.g.cs` with `native/ffx-state-cs`
   (`cargo run -p ffx-state-cs`, see its header); never hand-edit the generated file. Nothing reads the new fields
   yet except a test and a small diagnostic (below); lanes 4, 5 and 7 will.
4. **A diagnostic** so later lanes can see it: the F9/dev overlay or a `--selftest-motion-blend` self-test that logs,
   for the leader and one NPC, motion id, frame, speed, hokan, remaining hokan, clip start/length and loops across a
   motion change (e.g. stand → walk → stand in a field room). Keep it off and free when not asked for.

## Checks

- Native: `tools/native.sh clippy`, `build linux`, `install-unity linux`, `test`; a test that the patch applies to a
  clean export of the pinned revision and that the new fields decode from a fixed actor record.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "GameState|Snapshot"` (the decoder round-trip, if such
  tests exist; add one for the new fields).
- Live, hidden on x-boss: the self-test on devsave 7 (Besaid) shows the hokan countdown running down across a motion
  change and the clip range matching the motion; numbers in the report. The sweep stays exact
  (`tools/xleft.sh sweep 7 15 27`): the snapshot grows, the picture must not change. Snapshot cost before/after
  (main-thread work, mean and p95): the read is a few bytes per actor and should be in the noise.

## When done

`.scratch/anim-snapshot/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the patch and write-up, the
fields and their meaning, the live numbers across a motion change, cost, files changed, tests, notes for lanes 4-7.
