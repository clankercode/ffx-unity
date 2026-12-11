// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lanes B138, B232): delegate to `ffx_import::test_support` so every game-gated native
// test across the workspace reports skips to `FFXU_TEST_SKIPS` and fails on a missing configured
// `FFX_GAME_DIR` in one place.

pub use ffx_import::test_support::{game_dir, skipped};
