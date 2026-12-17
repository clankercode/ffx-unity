// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B490 (devboot-sphere-totals): a developer save's boot runs the menus'
//! load path's rebuild of the sphere grid's totals. The game boots, developer
//! save 108 is asked for, and the frame its copy is served in
//! `eiAbmParaGet()` runs (native/ffx-unity-core/src/devboot.rs): Tidus's
//! Strength before gear is the bonus on top of the grid's from then on, where
//! it read as the bonus alone before the lane (15 where the game's own load
//! gives 55, max HP 520 where it gives 4,420: the file's stored maximum is 100
//! over its bonus and grid), and the line is among the request results. Skipped without `FFX_GAME_DIR`. Its own test binary: the host
//! boots once per process, and this run ends the game.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

use serde_json::Value;

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

// ffx_unity_core's exports (native/include/ffx_unity_core.h, ffx_unity_save_editor.h).
#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_start(
        dir: *const c_char,
        documents: *const c_char,
        error: *mut c_char,
        cap: u32,
    ) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_results(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_save_editor_state(
        g: *mut Game,
        section: *const c_char,
        buf: *mut c_char,
        cap: u32,
    ) -> i32;
}

fn state(g: *mut Game) -> Value {
    let mut bytes = vec![0; 8192];
    let len = unsafe { ffxu_state(g, bytes.as_mut_ptr(), 8192) };
    assert!((0..8192).contains(&len));
    serde_json::from_slice(unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_bytes()).unwrap()
}

/// What the game answered since the last call, oldest first.
fn results(g: *mut Game) -> Vec<String> {
    let mut bytes = vec![0; 16384];
    let len = unsafe { ffxu_request_results(g, bytes.as_mut_ptr(), 16384) };
    assert!((0..16384).contains(&len));
    let text = unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy();
    serde_json::from_str(&text).unwrap_or_else(|e| panic!("request results '{text}': {e}"))
}

/// The save editor's Attributes page of party member `chr` (`stats:0` Tidus).
fn stats(g: *mut Game, chr: u8) -> Value {
    let section = CString::new(format!("stats:{chr}")).unwrap();
    let mut bytes = vec![0; 65536];
    let len = unsafe { ffxu_save_editor_state(g, section.as_ptr(), bytes.as_mut_ptr(), 65536) };
    assert!(len > 0, "the save editor read stats:{chr}: {len}");
    assert!((len as usize) < 65536);
    serde_json::from_slice(unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_bytes()).unwrap()
}

fn wait_for(g: *mut Game, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: {}", state(g));
        assert!(Instant::now() < deadline, "{what}: {}", state(g));
        sleep(Duration::from_millis(15));
    }
}

#[test]
fn a_developer_saves_boot_reads_the_grid_in_the_stats() {
    let Some(dir) = ffx_import::test_support::game_dir(
        "devboot::a_developer_saves_boot_reads_the_grid_in_the_stats",
    ) else {
        return;
    };
    let dir = dir.to_str().unwrap().to_owned();
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap();
    let scratch = root
        .join(".scratch/native")
        .join(format!("devboot-{}", std::process::id()));
    let docs = scratch.join("documents");
    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
    assert!(
        !g.is_null(),
        "{}",
        unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy()
    );
    struct StopOnUnwind(*mut Game);
    impl Drop for StopOnUnwind {
        fn drop(&mut self) {
            unsafe {
                ffxu_stop(self.0, 10.0);
            }
        }
    }
    let guard = StopOnUnwind(g);
    wait_for(g, 120, "boot", || {
        state(g)["event_frame"].as_u64().is_some_and(|n| n > 5)
            && unsafe { ffxu_snapshot_update(g) } > 30
    });

    // The request's own line and the frame's: the totals rebuilt straight after the boundary that
    // copied the save in, before anything else of FFXU read the records.
    let _ = results(g);
    assert_eq!(unsafe { ffxu_request_devsave(g, 108) }, 1);
    let mut lines = Vec::new();
    wait_for(g, 60, "developer save 108's totals rebuilt", || {
        lines.extend(results(g));
        lines.iter().any(|line| line.contains("the sphere grid's totals"))
    });
    eprintln!("devboot results: {lines:#?}");
    assert!(
        lines[0].starts_with("developer save 108 map "),
        "the request's line first: {lines:#?}"
    );
    let rebuilt: Vec<&String> = lines
        .iter()
        .filter(|line| line.contains("the sphere grid's totals"))
        .collect();
    assert_eq!(rebuilt.len(), 1, "rebuilt once: {lines:#?}");
    let line = rebuilt[0];
    assert!(
        line.starts_with(
            "developer save 108: the sphere grid's totals rebuilt after the developers' loader: Tidus Strength 15 -> 55, \
             max HP 520 -> 4420;"
        ),
        "{line}"
    );

    // The save editor's page, as the window reads it: Strength what an in-game load leaves (lane B484's run:
    // 55 before gear and as held). The maximum is the bonus on top of the grid's, 4,420, where the file
    // stored 4,520: the game's own load path works the same 4,420 out of this save.
    let page = stats(g, 0);
    eprintln!("devboot stats:0 after the rebuild: {page}");
    let of = |key: &str| page[key].as_i64();
    assert_eq!(
        (
            of("base_strength"),
            of("strength"),
            of("base_max_hp"),
            of("max_hp"),
            of("hp")
        ),
        (Some(55), Some(55), Some(4420), Some(4420), Some(4420)),
        "{page}"
    );

    // It ran once: nothing waits and nothing more comes of it.
    let settled = unsafe { ffxu_snapshot_update(g) } + 60;
    wait_for(g, 30, "60 more updates", || unsafe { ffxu_snapshot_update(g) } >= settled);
    let later = results(g);
    assert!(
        !later.iter().any(|line| line.contains("the sphere grid's totals")),
        "{later:#?}"
    );
    assert_eq!(stats(g, 0)["base_strength"].as_i64(), Some(55));

    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    std::mem::forget(guard);
    std::fs::remove_dir_all(scratch).unwrap();
}
