// SPDX-License-Identifier: MIT OR Apache-2.0

//! Review of lane B195 (`cutscene-smooth`): the two native fast paths (`updateBoundsFromSkeleton`
//! 0x004f96a0 and `Ch_CalcElement` 0x00832760) write exactly what the game's own functions write.
//! With `FFXU_FAST_VERIFY=1` every fast call is run twice on the same input, the fast path then the
//! game's function, and every byte either may write is compared (`src/fast_verify.rs`). This drives
//! the game through crowded cutscenes (Mushroom Rock Ridge, developer saves 41 and 42; the Moonflow,
//! 44) and a Besaid battle (developer save 7, battle 6), then asks for no mismatch over thousands of
//! calls with every branch the replacements handle taken. Skipped without `FFX_GAME_DIR`. Its own
//! test binary: the host boots once per process.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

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
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_fast_paths_verify(buf: *mut c_char, cap: u32) -> i32;
}

fn state(g: *mut Game) -> serde_json::Value {
    let mut bytes = vec![0; 16384];
    let len = unsafe { ffxu_state(g, bytes.as_mut_ptr(), 16384) };
    assert!((0..16384).contains(&len));
    serde_json::from_str(&unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy()).unwrap()
}

/// `name -> value` of one fast path's verify line (`fast_verify::Stats::line` + its call counts).
fn counts(name: &str) -> std::collections::BTreeMap<String, u64> {
    let mut bytes = vec![0; 4096];
    let len = unsafe { ffxu_fast_paths_verify(bytes.as_mut_ptr(), 4096) };
    assert!((0..4096).contains(&len));
    let text = unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy().into_owned();
    let line = text
        .lines()
        .find(|l| l.starts_with(name))
        .unwrap_or_else(|| panic!("no {name} line in {text}"));
    let words: Vec<&str> = line.split_whitespace().skip(1).collect();
    words
        .chunks(2)
        .map(|kv| (kv[0].to_owned(), kv[1].parse().unwrap()))
        .collect()
}

fn line(name: &str) -> String {
    format!("{:?}", counts(name))
}

fn wait_for(g: *mut Game, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: {}", state(g));
        assert!(Instant::now() < deadline, "{what}: {}", state(g));
        sleep(Duration::from_millis(20));
    }
}

/// Lets the game run `updates` updates (at most `seconds`), then checks no mismatch so far.
fn play(g: *mut Game, updates: i64, seconds: u64, what: &str) {
    let from = unsafe { ffxu_snapshot_update(g) };
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while unsafe { ffxu_snapshot_update(g) } < from + updates && Instant::now() < deadline {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: {}", state(g));
        sleep(Duration::from_millis(50));
    }
    let s = state(g);
    eprintln!(
        "{what}: {} updates, map {} event_frame {}",
        unsafe { ffxu_snapshot_update(g) } - from,
        s["map"],
        s["event_frame"]
    );
    eprintln!("  skeleton_bounds {}", line("skeleton_bounds"));
    eprintln!("  calc_element {}", line("calc_element"));
    assert_eq!(counts("skeleton_bounds")["mismatches"], 0, "{what}: skeleton_bounds");
    assert_eq!(counts("calc_element")["mismatches"], 0, "{what}: calc_element");
}

#[test]
fn the_fast_paths_write_what_the_games_functions_write() {
    let Some(dir) = ffx_import::test_support::game_dir(
        "fast_paths_verify::the_fast_paths_write_what_the_games_functions_write",
    ) else {
        return;
    };
    let dir = dir.to_str().unwrap().to_owned();
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    // SAFETY: set before the host starts any thread; this test binary has one test.
    unsafe { std::env::set_var("FFXU_FAST_VERIFY", "1") };
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap();
    let scratch = root.join(".scratch/native").join(format!("fast-paths-verify-{}", std::process::id()));
    let docs = scratch.join("documents");
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
    assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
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
        state(g)["event_frame"].as_u64().is_some_and(|n| n > 5) && unsafe { ffxu_snapshot_update(g) } > 30
    });
    assert_eq!(counts("skeleton_bounds")["mismatches"], 0);

    // Mushroom Rock Ridge's crusade gathering, the 25-actor command post, the Moonflow
    for (save, what) in [(41, "devsave 41 (kino02 gathering)"), (42, "devsave 42 (kino02 command post)"), (44, "devsave 44 (kino07)")] {
        assert_eq!(unsafe { ffxu_request_devsave(g, save) }, 1);
        let from = unsafe { ffxu_snapshot_update(g) };
        wait_for(g, 120, what, || unsafe { ffxu_snapshot_update(g) } > from + 30);
        play(g, 900, 150, what);
    }
    // Besaid's beach, then battle 6 (bsil07_00): the battle's characters and monster through both
    // Lane B468: the answer comes before the move. The save block names Besaid in the update
    // that answers; the event frame is reset in that same update, whose end advances `updates`.
    // So map and frame alone can pass inside it (see `landed` in the library's tests). `updates`
    // is read after the request, plus one: read before it, a slow test thread lets the ask slip
    // past updates, and the window opens again.
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    let asked = state(g)["updates"].as_u64().unwrap();
    wait_for(g, 120, "devsave 7", || {
        let s = state(g);
        s["map"] == 0x46
            && s["updates"].as_u64().is_some_and(|n| n > asked + 1)
            && s["event_frame"].as_u64().is_some_and(|n| n > 45)
    });
    play(g, 150, 60, "devsave 7 (Besaid beach)");
    assert_eq!(unsafe { ffxu_request_battle(g, 6, 0, 0) }, 1);
    play(g, 1200, 180, "battle 6 (bsil07_00)");

    let sb = counts("skeleton_bounds");
    let ce = counts("calc_element");
    // thousands of real calls, each compared byte for byte, and every branch the fast paths handle
    assert!(sb["checked"] > 10_000, "skeleton_bounds checked {sb:?}");
    assert!(ce["checked"] > 2_000, "calc_element checked {ce:?}");
    assert!(sb["full"] > 1_000 && sb["boxes"] > 10_000, "skeleton_bounds branches {sb:?}");
    for k in ["parent", "own_world", "pitch", "elements", "angles", "uploads"] {
        assert!(ce[k] > 0, "calc_element never took {k}: {ce:?}");
    }
    assert_eq!((sb["mismatches"], ce["mismatches"]), (0, 0));
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    std::mem::forget(guard);
    let _ = std::fs::remove_dir_all(&scratch);
}
