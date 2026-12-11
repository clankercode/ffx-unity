ready 45004fa09

# B232 import-tests report

## What changed

- `tools/native.sh:16-25,50-68,103-151`: `tools/native.sh test` now runs `-p ffx-unity-core -p ffx-import -p ffx-state-cs` by default (still honoring explicit `-p`/`--package`/`--workspace`, and routing unqualified `--test NAME` to the owning crate so `tools/fast-paths-census.sh` and `--test setup_check` work). Resolves `FFX_GAME_DIR` via `tools/find-game.sh` when unset, fails immediately (exit 1, before taking the build lock) if `FFX_GAME_DIR` is configured but missing `FFX.exe` or `data/FFX_Data.vbf`, treats `FFX_GAME_DIR=""` as explicitly no game folder, and prints one summary line at the end (`native test: N game-gated tests skipped: no game folder` or `native test: 0 game-gated tests skipped (game folder present)`).
- `native/ffx-import/src/test_support.rs:1-108`: shared `game_dir(test)` / `skipped(test)` helper (`#[doc(hidden)] pub mod test_support` in `native/ffx-import/src/lib.rs:42-43`) that panics on a missing configured `FFX_GAME_DIR` and atomically appends skip names (`write_all` under `O_APPEND`, fixing parallel `writeln!` line interleaving) with 3 unit tests.
- `native/ffx-import/src/{lib,chars,maps,rig,texanim}.rs` and `native/ffx-import/tests/setup_check.rs`: routed all 16 game-gated tests through `test_support::game_dir`.
- `native/ffx-unity-core/src/test_support.rs:1-6`, `src/{abi/classic,abi/core/tests,abi/message_text,abi/setup,atel_view,classic/save_picture,map_jump,message_text/tests}.rs`, and `tests/{ap_share,battle_cameras,battle_view,char_rename,fast_paths_battle_ab,fast_paths_common/mod,fast_paths_verify,fire_catalogue,load_stalls_census,save_guard}.rs`: delegated to `ffx_import::test_support::game_dir` so all 32 `ffx-unity-core` game-gated tests also report skips and fail on a misconfigured path.
- `docs/dev-tools.md:963` and `docs/lanes/RULES.md:80-82`: documented `tools/native.sh test` crates, `FFX_GAME_DIR` handling, and skip summary. No Unity or Lua code was touched.

## Counts, times, and failures

- **Before (`c7064abd3`):** `time ./tools/native.sh test` -> **534 passed**, 0 failed, 4 ignored (`ffx-unity-core` only; 0 `ffx-import`, 0 `ffx-state-cs`), `real 6m23.601s` (42.63 s compile + ~341 s tests).
- **After (`45004fa09`, with game):** `time ./tools/native.sh test` -> **607 passed**, 0 failed, 4 ignored (`ffx-import` 71 in 6.56 s, `ffx-state-cs` 2 in 0.00 s, `ffx-unity-core` 534), `real 6m23.664s` (35.79 s compile + ~348 s tests). Summary: `native test: 0 game-gated tests skipped (game folder present)`. No `--slow` split needed (`ffx-import` total is 6.56 s, well under 60 s).
- **After (without game, `FFX_GAME_DIR=""`):** `time FFX_GAME_DIR="" ./tools/native.sh test` -> **607 passed**, 0 failed, 4 ignored, `real 0m43.546s`. Summary: `native test: 48 game-gated tests skipped: no game folder` (16 `ffx-import` + 32 `ffx-unity-core`).
- **Tests fixed/ignored:** none failed once run; 0 ignored.

## Checks (`45004fa09`)

- `./tools/native.sh clippy`: pass (1.67 s).
- `./tools/native.sh build`: pass (13.76 s).
- `./tools/native.sh install-unity`: pass (`libffx_unity_core.so`, built at `45004fa09`).
- `./tools/native.sh test --test setup_check`: pass (4/4, 0.03 s, 0 skipped).
- `FFX_GAME_DIR=/nonexistent/ffx-dir ./tools/native.sh test`: failed immediately (exit 1, `native test: configured FFX_GAME_DIR is missing FFX.exe or data/FFX_Data.vbf`).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/unity.sh check`: not run (no Unity-read files touched).

## Left in `.scratch/`

- `.scratch/import-tests/PROMPT.md` (lane prompt) and `.scratch/import-tests/REPORT.md` (this report). Temporary test logs deleted.
- Main tree `/data/projects/ffx-unity/.scratch/build-waits/import-tests.md` (lock-wait measurements collected while queued behind another lane).
