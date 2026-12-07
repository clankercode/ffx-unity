// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B138, kernel-text-editor): what the game-gated native tests share. A test that needs
// the game asks for its folder here. Without one it says so on stderr and, when
// `FFXU_TEST_SKIPS` names a file, appends its name there: `tools/native.sh test` counts those
// lines, so a run that skipped game tests says how many (B134 follow-up: they used to pass
// silently in lanes and releases).

use std::io::Write as _;
use std::path::PathBuf;

/// The game folder from `FFX_GAME_DIR` (when it holds `data/FFX_Data.vbf`), or `None` after
/// recording `test` as skipped.
#[must_use]
pub fn game_dir(test: &str) -> Option<PathBuf> {
    let dir = std::env::var_os("FFX_GAME_DIR")
        .map(PathBuf::from)
        .filter(|d| d.join("data/FFX_Data.vbf").is_file());
    if dir.is_none() {
        skipped(test);
    }
    dir
}

/// Records `test` as skipped for want of the game.
pub fn skipped(test: &str) {
    eprintln!("SKIP (no game): {test}");
    if let Some(list) = std::env::var_os("FFXU_TEST_SKIPS")
        && let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(list)
    {
        let _ = writeln!(f, "{test}");
    }
}
