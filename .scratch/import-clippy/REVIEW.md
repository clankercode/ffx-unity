review import-clippy: land
reviewed head 74678bdd0

## Findings and fixes

None.

Verified every checklist item:
- `tools/native.sh`: `clippy` shares `default_crates` / `default_pkg_args` (`ffx-unity-core`, `ffx-import`, `ffx-state-cs`) with `test`, running one `cargo clippy --all-targets -- -D warnings` under `take_build_lock` and `.ffxu-target.lock`. Explicit `-p`/`--package`/`--workspace`/`--all` and `--test` routing for `test` are unchanged and covered by `tools/tests/test_native_test_routing.sh` (including new case 11 for `clippy`).
- All 13 lint fixes in `ffx-import` preserve behaviour with no `#[allow]` added:
  - `rig.rs:3100-3103,3123-3126` (`u16::try_from(...).unwrap()`): `#[cfg(test)]` only on 30-bone synthetic rigs, never runtime.
  - `lib.rs:2155-2159` (`Path::extension().is_some_and(|ext| ext.eq_ignore_ascii_case("webm"))`): `#[cfg(test)]` only; `Importer::list` lowercases VBF file paths, so behaviour matches on archive entries while rejecting no-dot and `.webm.part` and tolerating uppercase.
  - `main.rs:910-914,1028-1029,1045`: identical renames, `let storage = (loc >> 25) & 7;` (matching `exits.rs:502`), and `.map_or("", String::as_str)`.
  - `chars.rs:691,807,809` and `lib.rs:2626-2627,2634-2667,2689,2747`: `(0u16..20).map(f32::from)`, `assert_eq!(..., Vec::new())`, `assert_ne!(..., "")`, and `assert_besaid_materials` keep every assertion intact and called in place.
- Docs (`native/README.md`, `docs/dev-tools.md`, `docs/lanes/RULES.md`) match `tools/native.sh`; `game/README.md:36` rightly keeps `env -u FFX_GAME_DIR` (`tools/game.sh` does not call `find-game.sh`).

## Checks

- `tools/native.sh clippy`: 0 warnings (`real 0m1.802s`).
- `tools/native.sh build linux`: built `libffx_unity_core.so` (`real 13.36s`).
- `tools/native.sh install-unity linux`: installed plugin built at `74678bdd0` (`real 0.01s`).
- `tools/native.sh test` (with game): 612 passed, 0 failed, 4 ignored (`ffx-import` 71, `ffx-state-cs` 2, `ffx-unity-core` 539); `native test: 0 game-gated tests skipped (game folder present)` (`real 382.36s`).
- `FFX_GAME_DIR="" tools/native.sh test`: 612 passed, 0 failed, 4 ignored; `native test: 48 game-gated tests skipped: no game folder` (`real 39.11s`).
- `tools/tests/test_native_test_routing.sh`: `native.sh test routing: PASS`.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Judged from code only

- `native/ffx-import/src/main.rs` (`destinations`, 0 unit tests): verified by code inspection against `exits.rs:502` and original expressions.
- `tools/release.sh:239` integration: checked caller (`tools/native.sh clippy` with no args); full release script and Unity checks not run (no Unity files touched).

## Follow-ups

None.
