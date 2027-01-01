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
        // One `write_all` call with the trailing newline keeps each line atomic under O_APPEND
        // when cargo runs tests concurrently (`writeln!` splits text and `\n` into two writes).
        let line = format!("{test}\n");
        let _ = f.write_all(line.as_bytes());
    }
}

/// How many games the tests of one run play at once: each takes about 0.5 GB and 1.3 cores, and `tools/capped.sh` gives a
/// run three cores. `FFXU_TEST_GAMES` is another number.
const GAMES: usize = 2;

/// A place among the games that run now, given back when dropped or when the process ends, however it ends.
#[derive(Debug)]
#[must_use]
pub struct GameSlot {
    _locked: std::fs::File,
}

/// Waits for a place to boot the game in. Whoever boots one takes it, a test's child process too: the places are locked
/// files in the temporary folder, so they count over every process of a run.
pub fn game_slot() -> GameSlot {
    let games = std::env::var("FFXU_TEST_GAMES").ok().and_then(|n| n.parse().ok()).filter(|&n| n > 0);
    slot_in(&std::env::temp_dir(), games.unwrap_or(GAMES))
}

fn slot_in(folder: &Path, games: usize) -> GameSlot {
    loop {
        for n in 0..games {
            let path = folder.join(format!("ffxu-test-game-{n}.lock"));
            let file = std::fs::OpenOptions::new().create(true).append(true).open(&path);
            let file = file.unwrap_or_else(|e| panic!("{}: {e}", path.display()));
            if file.try_lock().is_ok() {
                return GameSlot { _locked: file };
            }
        }
        std::thread::sleep(std::time::Duration::from_millis(50));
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
    fn concurrent_skips_never_interleave_lines() {
        let tmp = std::env::temp_dir().join(format!(
            "ffxu-test-support-threads-{}.txt",
            std::process::id()
        ));
        let _ = std::fs::remove_file(&tmp);
        std::thread::scope(|s| {
            for i in 0..16 {
                let p = &tmp;
                s.spawn(move || {
                    for j in 0..8 {
                        skipped_to(&format!("t::worker_{i}::case_{j}"), Some(p));
                    }
                });
            }
        });
        let body = std::fs::read_to_string(&tmp).unwrap();
        let mut lines: Vec<&str> = body.lines().collect();
        lines.sort_unstable();
        assert_eq!(lines.len(), 128);
        assert!(lines.iter().all(|l| l.starts_with("t::worker_") && !l.is_empty()));
        let _ = std::fs::remove_file(&tmp);
    }

    #[test]
    fn no_more_games_than_places() {
        use std::sync::atomic::{AtomicUsize, Ordering};
        let folder = std::env::temp_dir().join(format!("ffxu-test-slots-{}", std::process::id()));
        std::fs::create_dir_all(&folder).unwrap();
        let (now, most) = (AtomicUsize::new(0), AtomicUsize::new(0));
        std::thread::scope(|s| {
            for _ in 0..6 {
                s.spawn(|| {
                    let _place = slot_in(&folder, 2);
                    most.fetch_max(now.fetch_add(1, Ordering::SeqCst) + 1, Ordering::SeqCst);
                    std::thread::sleep(std::time::Duration::from_millis(20));
                    now.fetch_sub(1, Ordering::SeqCst);
                });
            }
        });
        assert_eq!(most.into_inner(), 2);
        std::fs::remove_dir_all(&folder).unwrap();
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
