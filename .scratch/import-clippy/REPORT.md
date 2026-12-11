ready a8fb5c41c

## What changed

- `tools/native.sh:50-54,115-122,139,199`: shared `default_crates=(ffx-unity-core ffx-import ffx-state-cs)` and `default_pkg_args` between `test` and `clippy`; `tools/native.sh clippy` now lints all three crates in one `cargo clippy` call (`--all-targets -- -D warnings`) under the existing build and target locks.
- `tools/tests/test_native_test_routing.sh:247-258`: added case 11 verifying `tools/native.sh clippy` arguments and build lock handling.
- `native/README.md:24-25,37-42`: replaced `env -u FFX_GAME_DIR tools/native.sh test` with `tools/native.sh test` and `FFX_GAME_DIR="" tools/native.sh test`, and documented `test` and `clippy` crate coverage. (`game/README.md:36` keeps `env -u FFX_GAME_DIR` because `tools/game.sh` does not auto-discover via `find-game.sh`.)
- `docs/dev-tools.md:990` and `docs/lanes/RULES.md:82-83`: noted that `tools/native.sh clippy` lints the same three crates (`--all-targets -- -D warnings`).

## Warnings fixed

`ffx-state-cs` and `ffx-unity-core` had 0 warnings. All 13 warnings in `ffx-import` were fixed directly:

- `clippy::similar_names` — `native/ffx-import/src/main.rs:910-914` (renamed `pushimm`/`pushc`/`pushv` to `push_imm`/`push_const`/`push_var`).
- `clippy::verbose_bit_mask` — `native/ffx-import/src/main.rs:1028-1029` (extracted `let storage = (loc >> 25) & 7;` matching `exits.rs`).
- `clippy::map_unwrap_or` — `native/ffx-import/src/main.rs:1045` (`.map_or("", String::as_str)`).
- `clippy::cast_precision_loss` — `native/ffx-import/src/chars.rs:691` (`(0u16..20).map(f32::from)`).
- `clippy::assert_is_empty` (2x) — `native/ffx-import/src/chars.rs:807,809` (`assert_eq!(cloth_params_in(&chr), Vec::new())`).
- `clippy::cast_possible_truncation` (2x) — `native/ffx-import/src/rig.rs:3100-3103,3123-3126` (`u16::try_from(...).unwrap()`).
- `clippy::case_sensitive_file_extension_comparisons` — `native/ffx-import/src/lib.rs:2155-2159` (`Path::new(p).extension().is_some_and(|ext| ext.eq_ignore_ascii_case("webm"))`).
- `clippy::assert_is_empty` (3x) — `native/ffx-import/src/lib.rs:2626,2627,2689` (`assert_ne!(..., "")`).
- `clippy::too_many_lines` — `native/ffx-import/src/lib.rs:2634-2667,2747` (extracted `assert_besaid_materials` helper from `imports_from_the_players_archive`).

Local `#[allow]` attributes added: none.

## Checks

- `tools/native.sh clippy`: clean, 0 warnings (`real 0m2.371s`).
- `tools/native.sh build linux`: built `libffx_unity_core.so` (`real 0m18.761s`).
- `tools/native.sh install-unity linux`: installed Linux x86_64 plugin (`real 0m0.015s`).
- `tools/native.sh test` (with game): 612 passed, 0 failed, 4 ignored (`ffx-import` 71, `ffx-state-cs` 2, `ffx-unity-core` 539); `native test: 0 game-gated tests skipped (game folder present)` (`real 6m28.694s`).
- `FFX_GAME_DIR="" tools/native.sh test`: 612 passed, 0 failed, 4 ignored; `native test: 48 game-gated tests skipped: no game folder` (`real 0m38.782s`).
- `tools/tests/test_native_test_routing.sh`: `native.sh test routing: PASS`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Unity checks: not run (no Unity files touched).

## Leftovers

Only `.scratch/import-clippy/PROMPT.md` and `.scratch/import-clippy/REPORT.md`.
