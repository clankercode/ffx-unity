// SPDX-License-Identifier: MIT OR Apache-2.0

//! Live-game integration test for direct character & aeon renaming:
//! 1. Boots FFX on `devsave 11` (Besaid Falls: Tidus, Yuna, Wakka, Lulu, Valefor).
//! 2. Refreshes and reads the 18-character rename catalog (`0..=17`).
//! 3. Renames Tidus (0), Yuna (1), and Valefor (8) — including while paused
//!    (matching the Esc menu's paused boundary).
//! 4. Restores Tidus via blank submission and Yuna via default name, verifying
//!    the default-match flag (`is_default`) flips back to true.
//! 5. Rejects invalid characters, over-length names, and out-of-range targets.
//!
//! Skipped without `FFX_GAME_DIR`. Own test binary because the host boots once
//! per process.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

#[repr(C)]
struct Buf {
    ptr: *const u8,
    len: u32,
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
    fn ffxu_set_speed(g: *mut Game, speed: f64) -> f64;
    fn ffxu_set_paused(g: *mut Game, paused: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_classic_open(g: *mut Game, dir: *const c_char, cache: *const c_char) -> i32;
    fn ffxu_char_rename_refresh(g: *mut Game) -> i32;
    fn ffxu_char_rename_seq(g: *mut Game) -> u32;
    fn ffxu_char_rename_catalog(g: *mut Game, out: *mut Buf) -> i32;
    fn ffxu_char_rename_apply(
        g: *mut Game,
        target: i32,
        name_utf8: *const c_char,
        err: *mut c_char,
        err_cap: u32,
    ) -> i32;
}

fn text(g: *mut Game, f: unsafe extern "C" fn(*mut Game, *mut c_char, u32) -> i32) -> String {
    let mut bytes = vec![0; 8192];
    let len = unsafe { f(g, bytes.as_mut_ptr(), 8192) };
    assert!((0..8192).contains(&len));
    unsafe { CStr::from_ptr(bytes.as_ptr()) }
        .to_string_lossy()
        .into_owned()
}

fn wait_for(g: *mut Game, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while !ready() {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "{what}: {}", text(g, ffxu_state));
        assert!(Instant::now() < deadline, "{what}: {}", text(g, ffxu_state));
        sleep(Duration::from_millis(15));
    }
}

fn read_catalog(g: *mut Game) -> serde_json::Value {
    let mut buf = Buf {
        ptr: std::ptr::null(),
        len: 0,
    };
    assert_eq!(unsafe { ffxu_char_rename_catalog(g, &mut buf) }, 1);
    assert!(!buf.ptr.is_null() && buf.len > 0);
    let slice = unsafe { std::slice::from_raw_parts(buf.ptr, buf.len as usize) };
    serde_json::from_slice(slice).expect("valid rename catalog json")
}

fn apply_name(g: *mut Game, target: i32, name: &str) -> Result<(), String> {
    let c_name = CString::new(name).unwrap();
    let mut err = [0 as c_char; 512];
    let ok = unsafe { ffxu_char_rename_apply(g, target, c_name.as_ptr(), err.as_mut_ptr(), 512) };
    if ok == 1 {
        Ok(())
    } else {
        let msg = unsafe { CStr::from_ptr(err.as_ptr()) }
            .to_string_lossy()
            .into_owned();
        Err(msg)
    }
}

fn entry_at(cat: &serde_json::Value, target: usize) -> &serde_json::Value {
    &cat["entries"].as_array().unwrap()[target]
}

struct Cleanup {
    g: *mut Game,
    docs: std::path::PathBuf,
}

impl Drop for Cleanup {
    fn drop(&mut self) {
        if !self.g.is_null() {
            unsafe {
                let _ = ffxu_set_paused(self.g, 0);
                let _ = ffxu_stop(self.g, 20.0);
            }
        }
        let _ = std::fs::remove_dir_all(&self.docs);
    }
}

#[test]
fn char_rename_renames_tidus_party_and_aeons_and_restores_defaults() {
    let Some(game_dir) = ffx_import::test_support::game_dir(
        "char_rename::char_rename_renames_tidus_party_and_aeons_and_restores_defaults",
    ) else {
        return;
    };
    let game_dir = game_dir.to_str().unwrap().to_owned();
    assert!(Path::new(&game_dir).is_dir(), "FFX_GAME_DIR not a dir");

    let root = std::env::temp_dir().join(format!(
        "ffxu-char-rename-test-{}",
        std::process::id()
    ));
    let _ = std::fs::remove_dir_all(&root);
    let docs = root.join("docs");
    let cache = root.join("classic-cache");
    std::fs::create_dir_all(&docs).unwrap();
    std::fs::create_dir_all(&cache).unwrap();

    let c_game = CString::new(game_dir).unwrap();
    let c_docs = CString::new(docs.to_str().unwrap()).unwrap();
    let c_cache = CString::new(cache.to_str().unwrap()).unwrap();
    let mut err = [0 as c_char; 512];
    let _slot = ffx_import::test_support::game_slot();
    let g = unsafe { ffxu_start(c_game.as_ptr(), c_docs.as_ptr(), err.as_mut_ptr(), 512) };
    assert!(
        !g.is_null(),
        "ffxu_start failed: {}",
        unsafe { CStr::from_ptr(err.as_ptr()) }.to_string_lossy()
    );
    let _cleanup = Cleanup { g, docs: root };
    assert_eq!(
        unsafe { ffxu_classic_open(g, c_game.as_ptr(), c_cache.as_ptr()) },
        1,
        "ffxu_classic_open failed"
    );

    wait_for(g, 60, "boot snapshots", || {
        unsafe { ffxu_snapshot_update(g) > 10 }
    });
    unsafe { ffxu_set_speed(g, 4.0) };

    // Load devsave 11 (Besaid Falls: Tidus, Yuna, Wakka, Lulu + Valefor).
    assert_eq!(unsafe { ffxu_request_devsave(g, 11) }, 1);
    wait_for(g, 45, "devsave 11 loaded", || {
        let before = unsafe { ffxu_char_rename_seq(g) };
        if unsafe { ffxu_char_rename_refresh(g) } != 1 {
            return false;
        }
        let deadline = Instant::now() + Duration::from_secs(3);
        while unsafe { ffxu_char_rename_seq(g) } == before && Instant::now() < deadline {
            sleep(Duration::from_millis(15));
        }
        if unsafe { ffxu_char_rename_seq(g) } == before {
            return false;
        }
        let cat = read_catalog(g);
        cat["save_valid"].as_bool() == Some(true)
            && entry_at(&cat, 0)["in_party"].as_bool() == Some(true)
    });

    let cat = read_catalog(g);
    let entries = cat["entries"].as_array().unwrap();
    assert_eq!(entries.len(), 18, "all 18 party/aeon slots present");
    assert!(
        !cat["pages"].as_array().unwrap().is_empty(),
        "allowed key pages loaded"
    );
    let tidus_def = entry_at(&cat, 0)["default_name"].as_str().unwrap().to_string();
    let yuna_def = entry_at(&cat, 1)["default_name"].as_str().unwrap().to_string();
    let valefor_def = entry_at(&cat, 8)["default_name"].as_str().unwrap().to_string();
    assert!(!tidus_def.is_empty(), "Tidus default_name non-empty");
    assert!(!yuna_def.is_empty(), "Yuna default_name non-empty");
    assert!(!valefor_def.is_empty(), "Valefor default_name non-empty");
    assert_eq!(entry_at(&cat, 0)["is_aeon"].as_bool(), Some(false));
    assert_eq!(entry_at(&cat, 8)["is_aeon"].as_bool(), Some(true));
    let jp = cat["language"].as_str() == Some("jp");
    let expect_display = |ascii: &str| -> String {
        if jp {
            ascii
                .chars()
                .map(|c| char::from_u32(c as u32 + 0xFEE0).unwrap_or(c))
                .collect()
        } else {
            ascii.to_string()
        }
    };

    // Pause the game (matching Esc menu) and wait for boundary acknowledgement.
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, 10, "game paused", || unsafe { ffxu_is_paused(g) == 1 });
    // JP FFX's ABC page contains uppercase fullwidth A-Z (no lowercase), so use
    // uppercase ASCII which is valid across all languages (and exercises JP fullwidth aliasing).
    for (target, new_name) in [(0, "ACE"), (1, "LUNA"), (8, "SKYWING")] {
        let prev_seq = unsafe { ffxu_char_rename_seq(g) };
        apply_name(g, target, new_name)
            .unwrap_or_else(|e| panic!("rename target {target} to {new_name} failed: {e}"));
        wait_for(g, 10, "rename catalog updated while paused", || {
            unsafe { ffxu_char_rename_seq(g) != prev_seq }
        });
        let updated = read_catalog(g);
        let expected = expect_display(new_name);
        assert_eq!(
            entry_at(&updated, target as usize)["current_name"].as_str(),
            Some(expected.as_str()),
            "target {target} current_name"
        );
        assert_eq!(
            entry_at(&updated, target as usize)["is_default"].as_bool(),
            Some(false),
            "target {target} custom flag"
        );
    }

    // Reject invalid character, over-length, and out-of-range targets without mutating.
    assert!(apply_name(g, 0, "Ti@dus").is_err(), "disallowed char rejected");
    assert!(apply_name(g, 1, "WayTooLongName").is_err(), "over max_chars rejected");
    assert!(apply_name(g, -1, "Bad").is_err(), "negative target rejected");
    assert!(apply_name(g, 18, "Bad").is_err(), "target 18 rejected");

    // Restore Tidus with blank string and Yuna with her exact default name.
    let prev_seq = unsafe { ffxu_char_rename_seq(g) };
    apply_name(g, 0, "").expect("blank restores Tidus default");
    wait_for(g, 10, "Tidus restored", || {
        unsafe { ffxu_char_rename_seq(g) != prev_seq }
    });
    let prev_seq = unsafe { ffxu_char_rename_seq(g) };
    apply_name(g, 1, &yuna_def).expect("default name restores Yuna default");
    wait_for(g, 10, "Yuna restored", || {
        unsafe { ffxu_char_rename_seq(g) != prev_seq }
    });

    let final_cat = read_catalog(g);
    assert_eq!(entry_at(&final_cat, 0)["current_name"].as_str(), Some(tidus_def.as_str()));
    assert_eq!(entry_at(&final_cat, 0)["is_default"].as_bool(), Some(true));
    assert_eq!(entry_at(&final_cat, 1)["current_name"].as_str(), Some(yuna_def.as_str()));
    assert_eq!(entry_at(&final_cat, 1)["is_default"].as_bool(), Some(true));
    let expected_valefor = expect_display("SKYWING");
    assert_eq!(entry_at(&final_cat, 8)["current_name"].as_str(), Some(expected_valefor.as_str()));
    assert_eq!(entry_at(&final_cat, 8)["is_default"].as_bool(), Some(false));
}
