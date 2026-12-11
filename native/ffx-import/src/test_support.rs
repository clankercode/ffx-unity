// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lanes B138, B232): shared helper for game-gated native tests across workspace crates.
// A test that needs the player's game files asks for `FFX_GAME_DIR` here:
// - unset or empty: prints `SKIP (no game): <test>` to stderr, appends `<test>` to
//   `FFXU_TEST_SKIPS` when set (so `tools/native.sh test` prints the skipped count), and returns `None`;
// - set to a path missing `FFX.exe` or `data/FFX_Data.vbf`: panics so a misconfigured folder fails
//   instead of skipping silently.

use std::ffi::OsStr;
use std::io::Write as _;
use std::path::{Path, PathBuf};

/// Returns the game folder from `FFX_GAME_DIR`, or `None` after recording `test` as skipped.
///
/// Panics if `FFX_GAME_DIR` is configured (non-empty) but does not hold `FFX.exe` and
/// `data/FFX_Data.vbf`.
#[must_use]
pub fn game_dir(test: &str) -> Option<PathBuf> {
    let raw = std::env::var_os("FFX_GAME_DIR");
    let skips = std::env::var_os("FFXU_TEST_SKIPS").map(PathBuf::from);
    game_dir_from(raw.as_deref(), test, skips.as_deref())
}

fn game_dir_from(raw: Option<&OsStr>, test: &str, skips: Option<&Path>) -> Option<PathBuf> {
    let Some(raw) = raw.filter(|s| !s.is_empty()) else {
        skipped_to(test, skips);
        return None;
    };
    let dir = PathBuf::from(raw);
    assert!(
        dir.join("FFX.exe").is_file() && dir.join("data/FFX_Data.vbf").is_file(),
        "FFX_GAME_DIR is set ({}) but does not hold FFX.exe and data/FFX_Data.vbf",
        dir.display()
    );
    Some(dir)
}

/// Records `test` as skipped for want of the game folder.
pub fn skipped(test: &str) {
    let skips = std::env::var_os("FFXU_TEST_SKIPS").map(PathBuf::from);
    skipped_to(test, skips.as_deref());
}

fn skipped_to(test: &str, skips: Option<&Path>) {
    eprintln!("SKIP (no game): {test}");
    if let Some(list) = skips
        && let Ok(mut f) = std::fs::OpenOptions::new()
            .create(true)
            .append(true)
            .open(list)
    {
        let _ = writeln!(f, "{test}");
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn unset_and_empty_record_skip_without_failing() {
        let tmp = std::env::temp_dir().join(format!("ffxu-test-support-{}.txt", std::process::id()));
        let _ = std::fs::remove_file(&tmp);
        assert_eq!(game_dir_from(None, "t::unset", Some(&tmp)), None);
        assert_eq!(game_dir_from(Some(OsStr::new("")), "t::empty", Some(&tmp)), None);
        let body = std::fs::read_to_string(&tmp).unwrap();
        assert_eq!(body, "t::unset\nt::empty\n");
        let _ = std::fs::remove_file(&tmp);
    }

    #[test]
    #[should_panic(expected = "does not hold FFX.exe and data/FFX_Data.vbf")]
    fn configured_missing_game_dir_panics() {
        let missing = std::env::temp_dir().join(format!(
            "ffxu-test-support-missing-{}",
            std::process::id()
        ));
        let _ = game_dir_from(Some(missing.as_os_str()), "t::missing", None);
    }
}
