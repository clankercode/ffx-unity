// SPDX-License-Identifier: MIT OR Apache-2.0

//! The empty-save gate (lane B14; the owner's 0-byte autosave, 2026-12-04):
//! the game is stopped between its save writer's open, which empties the
//! file, and its write. The slot is then empty on disk, and its last good
//! copy is beside it as `ffx_000.bak`, byte for byte the save that was there.
//! Skipped without `FFX_GAME_DIR`. Its own test binary: the host boots once
//! per process, and this run ends the game.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

// ffx_unity_core's exports (native/include/ffx_unity_core.h).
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
    fn ffxu_save_availability(g: *mut Game) -> i32;
    fn ffxu_request_save_pack(g: *mut Game) -> i32;
    fn ffxu_take_save_pack(
        g: *mut Game,
        bytes: *mut u8,
        cap: u32,
        metadata: *mut c_char,
        metadata_cap: u32,
    ) -> i32;
    fn ffxu_request_load_pack(g: *mut Game, bytes: *const u8, len: u32, book: i32) -> i32;
    fn ffxu_take_save_load(g: *mut Game, text: *mut c_char, cap: u32) -> i32;
    fn ffxu_take_save_guard(g: *mut Game, text: *mut c_char, cap: u32) -> i32;
    fn ffxu_saves_test_hook(g: *mut Game, action: i32) -> i32;
}

fn state(g: *mut Game) -> serde_json::Value {
    let mut bytes = vec![0; 8192];
    let len = unsafe { ffxu_state(g, bytes.as_mut_ptr(), 8192) };
    assert!((0..8192).contains(&len));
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
fn a_stop_between_open_and_write_leaves_the_backup() {
    let Some(dir) = ffx_import::test_support::game_dir(
        "save_guard::a_stop_between_open_and_write_leaves_the_backup",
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
        .join(format!("save-guard-{}", std::process::id()));
    let docs = scratch.join("documents");
    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    // game time goes by the updates alone, as fast as the machine makes them. SAFETY: set before the host starts any
    // thread; this test binary has one test.
    unsafe { std::env::set_var("FFXU_VIRTUAL_CLOCK", "1") };
    let _slot = ffx_import::test_support::game_slot();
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
    wait_for(g, 60, "boot", || {
        state(g)["event_frame"].as_u64().is_some_and(|n| n > 5)
            && unsafe { ffxu_snapshot_update(g) } > 30
    });
    // Lane B468: the answer comes before the move. The save block names Besaid in the update
    // that answers; the event frame is reset in that same update, whose end advances `updates`.
    // So map and frame alone can pass inside it, and a pack asked for there is refused (before
    // Besaid gives control; see `landed` in the library's tests). Wait for a later update than
    // the one that answered, and for the game's save rule. `updates` is read after the request,
    // plus one: read before it, a slow test thread lets the ask slip past updates, and the
    // window opens again.
    assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
    let asked = state(g)["updates"].as_u64().unwrap();
    let in_besaid = |answered: u64| {
        let s = state(g);
        s["map"] == 0x46
            && s["updates"].as_u64().is_some_and(|n| n > answered)
            && s["event_frame"].as_u64().is_some_and(|n| n > 30)
            && unsafe { ffxu_save_availability(g) } == 1
    };
    wait_for(g, 60, "the developer save", || in_besaid(asked + 1));
    let mut packed = vec![0_u8; 0x6900];
    let mut text = [0; 1024];
    assert_eq!(unsafe { ffxu_request_save_pack(g) }, 1);
    wait_for(g, 30, "a save of this place", || {
        match unsafe { ffxu_take_save_pack(g, packed.as_mut_ptr(), 0x6900, text.as_mut_ptr(), 1024) } {
            0 => false,
            1 => true,
            other => panic!(
                "no save packed: {other} ({})",
                unsafe { CStr::from_ptr(text.as_ptr()) }.to_string_lossy()
            ),
        }
    });
    let auto = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster/FINAL FANTASY X/ffx_000");
    let backup = auto.with_file_name("ffx_000.bak");
    let events = || -> Vec<serde_json::Value> {
        let mut out = [0; 4096];
        match unsafe { ffxu_take_save_guard(g, out.as_mut_ptr(), 4096) } {
            0 => Vec::new(),
            n => {
                assert!(n > 0, "save guard: {n}");
                serde_json::from_slice(unsafe { CStr::from_ptr(out.as_ptr()) }.to_bytes()).unwrap()
            }
        }
    };
    // A load's answer comes before its move as well (lane B468): the update read with the reply
    // queued the jump at the earliest, so it anchors the wait for the map after it.
    let load = |what: &str| -> u64 {
        assert_eq!(unsafe { ffxu_request_load_pack(g, packed.as_ptr(), 0x6900, 0) }, 1);
        let mut reply = [0; 1024];
        let mut code = 0;
        wait_for(g, 45, what, || {
            code = unsafe { ffxu_take_save_load(g, reply.as_mut_ptr(), 1024) };
            code != 0
        });
        assert_eq!(code, 1, "{what}: {}", unsafe { CStr::from_ptr(reply.as_ptr()) }.to_string_lossy());
        state(g)["updates"].as_u64().unwrap()
    };
    // Two loads: the game autosaves on the map entry after each (the first
    // writes the slot, the second finds a good save there to back up).
    let mut seen = Vec::new();
    for round in 1..=2 {
        let answered = load("a load in the field");
        wait_for(g, 60, "the autosave after a load", || {
            seen.extend(events());
            seen.len() >= round
        });
        wait_for(g, 60, "the map after a load", || in_besaid(answered));
    }
    assert!(
        seen.iter().all(|e| e["book"] == 0 && e["slot"] == 0 && e["kind"] == "saved"),
        "{seen:?}"
    );
    let good = std::fs::read(&auto).unwrap();
    assert_eq!(good.len(), 0x6900);
    assert_eq!(std::fs::metadata(&backup).unwrap().len(), 0x6900);

    // The gate: the next write stops after the open.
    assert_eq!(unsafe { ffxu_saves_test_hook(g, 2) }, 1);
    assert_eq!(unsafe { ffxu_request_load_pack(g, packed.as_ptr(), 0x6900, 0) }, 1);
    let deadline = Instant::now() + Duration::from_secs(90);
    while unsafe { ffxu_is_running(g) } == 1 {
        assert!(Instant::now() < deadline, "the game did not stop: {}", state(g));
        sleep(Duration::from_millis(15));
    }
    let stopped = state(g);
    eprintln!(
        "save guard gate: stopped '{}', outcome '{}'; ffx_000 is {} bytes, ffx_000.bak {} bytes",
        stopped["stopped"].as_str().unwrap_or_default(),
        stopped["outcome"].as_str().unwrap_or_default(),
        std::fs::metadata(&auto).unwrap().len(),
        std::fs::metadata(&backup).unwrap().len()
    );
    assert!(
        stopped.to_string().contains("MSVCR110.dll!fwrite"),
        "stopped elsewhere: {stopped}"
    );
    assert_eq!(
        std::fs::metadata(&auto).unwrap().len(),
        0,
        "the stop came after the open emptied the slot"
    );
    assert_eq!(
        std::fs::read(&backup).unwrap(),
        good,
        "the backup is the save that was in the slot"
    );
    assert!(!auto.with_file_name("ffx_000.bak.tmp").exists());
    std::mem::forget(guard);
    unsafe { ffxu_stop(g, 10.0) };
    std::fs::remove_dir_all(scratch).unwrap();
}
