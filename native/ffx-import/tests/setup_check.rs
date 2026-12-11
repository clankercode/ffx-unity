use ffx_import::setup::{CacheSpace, GameCheck, Stage, check_game};
use std::path::{Path, PathBuf};

struct Fixture(PathBuf);
impl Fixture {
    fn new() -> Self {
        let path = Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../.scratch/b8")
            .join(format!("setup-check-{}", std::process::id()));
        std::fs::create_dir_all(&path).unwrap();
        Self(path)
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        std::fs::remove_dir_all(&self.0).unwrap();
    }
}

#[test]
fn missing_files_do_not_hide_a_wrong_executable_and_hash_progress() {
    let fixture = Fixture::new();
    let path = &fixture.0;
    let cache = path.join("uncreated/cache");
    let missing = check_game(path, Some(&cache), |_| {});
    assert!(matches!(
        missing,
        GameCheck {
            archive: Err(_),
            executable: Err(_),
            cache: Ok(Some(_)),
            ..
        }
    ));
    let bytes = vec![0_u8; 2_000_000];
    std::fs::write(path.join("FFX.exe"), &bytes).unwrap();
    let mut updates = Vec::new();
    let wrong = check_game(path, Some(&cache), |progress| updates.push(progress));
    assert!(wrong.archive.is_err());
    assert!(!wrong.executable.unwrap().supported);
    let hash: Vec<_> = updates.iter().filter(|p| p.stage == Stage::Hash).collect();
    assert_eq!(hash.first().unwrap().done, 0);
    assert_eq!(hash.last().unwrap().done, 2_000_000);
    assert!(hash.windows(2).all(|p| p[0].done < p[1].done));
    assert!(!cache.exists());
}

#[test]
fn full_and_on_demand_space_thresholds_use_available_bytes() {
    for (free, on_demand, full) in [
        (134_217_727, false, false),
        (134_217_728, true, false),
        (10_415_295_692, true, false),
        (10_415_295_693, true, true),
    ] {
        let space = CacheSpace {
            available: free,
            volume: PathBuf::new(),
        };
        assert_eq!(space.enough(false), on_demand);
        assert_eq!(space.enough(true), full);
    }
}

#[test]
fn supported_copy_has_a_readable_archive_and_expected_hash() {
    let Some(path) = ffx_import::test_support::game_dir(
        "ffx_import::setup_check::supported_copy_has_a_readable_archive_and_expected_hash",
    ) else {
        return;
    };
    let check = check_game(&path, None, |_| {});
    assert!(check.archive.unwrap() > 0);
    assert!(check.executable.unwrap().supported);
}

#[test]
fn missing_startup_runtime_names_the_file() {
    let Some(path) = std::env::var_os("FFXU_TEST_MISSING_RUNTIME") else {
        return;
    };
    let check = check_game(Path::new(&path), None, |_| {});
    assert!(check.archive.is_ok());
    assert!(check.executable.unwrap().supported);
    assert!(check.startup_error.unwrap().contains("msvcr110.dll"));
}
