ready c5a96a22

## Patch and write-up

- Carried patch: `docs/upstream/ffx-state-motion-blend.patch` (listed 5th in `docs/upstream/carried-patches.txt`, pinned `ffx-rust` rev `0bdfabe`), write-up in `docs/upstream/ffx-state-motion-blend.md`, table row in `docs/upstream/README.md`. `upstream/ffx-rust` untouched.
- Raises `ffx_state::API_VERSION` 13 → 14 (schema hash `0xfb5b_14ad_1f32_c65f`), updates `docs/state-api.md` in the patch, and regenerates `unity/FFXUnity/Assets/FFXU/Api/GameStateApi.g.cs` via `cargo run -p ffx-state-cs`.
- Stays in Rust + generated C# (binary snapshot wire ABI); lane 7 exposes `ffxu.anim` to Lua per spec §4.6.

## Fields added to `Actor` (+22 B/actor)

- `motion_hokan` / `MotionHokan` (`u16`, `l::HOKAN` `+0x73a`): blend frames into next clip (default 4 on sequences).
- `motion_next_hokan` / `MotionNextHokan` (`u16`, `l::NEXT_HOKAN` `+0x73c`): pending blend frames for the next motion (`0` none).
- `motion_hokan_left` / `MotionHokanLeft` (`u16`, `+0x752`): live blend countdown (`Ch_SetMotionSeq` loads `hokan.max(1)`; counts down to `1` steady state, `> 1` while blending).
- `motion_start`, `motion_end`, `motion_length` / `MotionStart`, `MotionEnd`, `MotionLength` (`f32`, `+0x718`/`+0x71c`/`+0x720`, signed 8.8 fixed `i32 / 256.0`): active clip start, `end - 1/256`, and loop length (`end - start`).
- `motion_loops_left` / `MotionLoopsLeft` (`i16`, `l::MOTION_LOOPS_LEFT` `+0x724`): loops remaining (`0` endless).
- `motion_loop` / `MotionLoop` (`u16`, `l::MOTION_LOOP` `+0x726`): pending loop count (`0xffff` none).

## Live numbers (`--selftest-motion-blend --devsave=7`, x-boss hidden)

- Leader `#0 c001` (stand → walk → run → stand):
  - Stand `0x00011040`: `clip=[0.00..39.996 len=40.00]`, `loops_left=0`, `left=1` steady.
  - Walk `0x00011094` (`u=54`): `hokan=4`, `left=3`, `clip=[0.00..27.996 len=28.00]`.
  - Run `0x00011093` (`u=55..57`): `hokan=4`, `left` **3 → 2 → 1**, `clip=[0.00..23.996 len=24.00]`.
  - Return to stand `0x00011040` (`u=99..101`): `hokan=4`, `left` **3 → 2 → 1**, `clip=[0.00..39.996 len=40.00]`.
- NPC `#2 n172` (`u=37..91`): `mot=0x60041027`, `frame=5.00..59.00`, `hokan=4`, `left=1`, `clip=[0.00..59.996 len=60.00]`, `loops_left=1`, `loop=0xffff`.
- Result: `PASS` (`leader_samples=105 npc_samples=55 distinct_motions=3 countdown_steps=4 reached_steady=True`).

## Cost and sweep (`x-left`, RX 5700 XT, Vulkan, 1861×1024, Classic, `--exclusive`)

- Before (`7cea49cb`, API 13): work **2.35 / 3.66 / 3.97 ms**, render 0.65 / 0.86 / 0.94, GPU 1.40 / 1.43 / 1.43 (mean/p95/p99), 391.0 fps, 219 draws, 0.5 KB GC. `GPU during the run: others 0.6% avg, 1.2% max, 9 samples; GPU busy 42%; shader 800-800 MHz, mem 100-875 MHz; box CPU 24% avg, 33% max`.
- After (API 14): work **2.36 / 3.68 / 4.01 ms** (+0.01 mean / +0.02 p95, in noise), render 0.64 / 0.86 / 0.93, GPU 1.39 / 1.41 / 1.42, 390.6 fps, 219 draws, 0.6 KB GC. `GPU during the run: others 0.6% avg, 1.2% max, 9 samples; GPU busy 41%; shader 800-805 MHz, mem 100-875 MHz; box CPU 23% avg, 30% max`.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches (mean RGB diff 9.240 / 6.896 / 6.667, all ≤ 12/255).

## Tests and checks

- Patched `ffx-state`: `cargo test -p ffx-state --lib` 21/21 passed; `cargo clippy -p ffx-state --all-targets -- -D warnings` clean.
- `ffx-state-cs`: `cargo test -p ffx-state-cs` 2/2 passed (`the_bindings_are_current`).
- Native: `tools/native.sh clippy` clean; `tools/native.sh build linux` + `install-unity linux`; `tools/native.sh test` 351 passed, 0 failed (0 skipped game-gated); `motion_blend_snapshot` re-run on merged HEAD 2/2 passed (clean export `git apply --check` + fixed-record decode/encode).
- Unity: `tools/unity.sh check` ok; `tools/unity.sh test EditMode "GameState|Snapshot|StateReader"` 21/21 passed on merged HEAD.
- `python3 -I tools/check-privacy.py`: clean. Run folders cleaned on `x-left` and `x-boss`.

## Files changed

- `docs/upstream/ffx-state-motion-blend.patch`, `docs/upstream/ffx-state-motion-blend.md`, `docs/upstream/carried-patches.txt`, `docs/upstream/README.md`, `docs/dev-tools.md`
- `native/ffx-unity-core/tests/motion_blend_snapshot.rs`
- `unity/FFXUnity/Assets/FFXU/Api/GameStateApi.g.cs`
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/MotionBlendSelfTest.cs` (+ `.meta`)
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/SnapshotMotionBlendTests.cs` (+ `.meta`)

## Notes for lanes 4–7

- **`MotionHokanLeft` (`+0x752`) rests at `1`, not `0`.** The game steps bones by `1 / left` and decrements while `left > 1`. At the post-update snapshot boundary, a `hokan = 4` transition reads `3 -> 2 -> 1`; treat `MotionHokanLeft > 1` as actively blending and `<= 1` as steady state.
- **`MotionEnd` stores `end_exclusive - 1/256`.** Use `MotionLength` (`end_exclusive - MotionStart`) directly as the clip's frame span; `MotionEnd == -1/256` indicates a zero-length clip (`MotionLength == 0`).
- **API 14 plugin required.** Rebuild and install `libffx_unity_core.so` (`tools/native.sh build linux && tools/native.sh install-unity linux`) after merging this lane; older API 13 plugins fail `StateApi.Decode` with a version mismatch.

## Left in `.scratch/anim-snapshot/`

- `PROMPT.md`, `BRIEF.md`, `REPORT.md`; cited evidence logs: `selftest-motion-blend.log`, `bench-before.log`, `bench-after.log`, `xleft-sweep.log`.
