review import-tests: land
reviewed head 6613bc97f

## Findings and fixes

1. **Medium — `tools/native.sh:111-138` (fixed `b5be2df08`):** Unqualified `--test NAME` routing silently picked `ffx-import` on duplicate names, routed unknown targets to `-p ffx-unity-core` after locking, overwrote earlier `--test` flags, missed `tests/NAME/main.rs` and `-p<crate>`/`--all`, and misparsed flag-like values (`--test --workspace`). Moved routing before `take_build_lock`, checked all three default crates (exit 2 on 0/>1 owners, invalid names, or cross-crate targets), and added `tools/tests/test_native_test_routing.sh`.
2. **Low — `tools/native.sh:104,149` (fixed `6613bc97f`):** `$skips` temp file lacked an `EXIT` trap and leaked on early exit. Added `_native_test_cleanup` on `EXIT` removing `$skips` and chaining `build_lock_exit`, tested in `tools/tests/test_native_test_routing.sh`.

## Checks

Merged `ffxu-dev` (`894672da9` -> `d05a230ba`, +5 `movie-quit` tests).

- **Before (`d05a230ba`):** `clippy`, `build` (20.20 s), `install-unity` pass; `--test setup_check` 4/4 (0.03 s); `FFX_GAME_DIR=/nonexistent` exit 1 (0.005 s); `FFX_GAME_DIR=""` 612 passed / 4 ignored (44.38 s, `native test: 48 game-gated tests skipped: no game folder`); full `test` 612 passed / 4 ignored (6m22.77 s, `native test: 0 game-gated tests skipped (game folder present)`).
- **After (`6613bc97f`):** `test_native_test_routing.sh` PASS (0.54 s); `--test nonexistent_suite` exit 2 (0.010 s); `FFX_GAME_DIR=/nonexistent` exit 1 (0.005 s); `clippy` (1.84 s), `build` (13.27 s), `install-unity` pass; `--test setup_check` 4/4 (0.22 s); `FFX_GAME_DIR=""` 612 passed / 4 ignored (38.99 s, `native test: 48 game-gated tests skipped: no game folder`); full `test` 612 passed / 4 ignored (6m22.33 s: `ffx-import` 71 in 6.69 s, `ffx-state-cs` 2, `ffx-unity-core` 539; `native test: 0 game-gated tests skipped (game folder present)`); `check-privacy.py` `privacy: clean`.

## Judged from code only

Audited all 29 original diff files: no assertions weakened; no release cost from `#[doc(hidden)] pub mod test_support`; `tools/release.sh`, `tools/fast-paths-census.sh`, `docs/dev-tools.md:990`, and `docs/lanes/RULES.md:80-82` match script behavior. Unity check not run (no Unity files touched).

## Follow-ups

- Optional: `native/README.md:24` still shows `env -u FFX_GAME_DIR` (auto-discovers via `find-game.sh`) instead of `FFX_GAME_DIR=""`.
- Optional: `tools/native.sh clippy` lints `ffx-unity-core` only (`ffx-import` has 10 pre-existing pedantic warnings; `test_support.rs` is clean).
