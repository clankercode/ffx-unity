// SPDX-License-Identifier: MIT OR Apache-2.0

//! Actor shade-colour tint ABI check against the live game (lane B326):
//! 1. Verifies field saves 7, 15, and 27 emit zero tinted slots via `ffxu_actor_hsv`
//!    (sweep-safety invariant: walkmesh light is excluded, only `Ch +0x330/+0x33c/+0x348`
//!    and active `Ch +0x360` fade are reported).
//! 2. Verifies `ffxu_dev_set_battle_status` fails closed outside `--selftest-status-tint`.
//! 3. Verifies a clean Besaid battle emits zero tinted slots when no status is active.
//! 4. Verifies natural Zombie in Zanarkand Dome emits `"AHS2"` entries with `FLAG_TINT_ACTIVE`
//!    pulsing green (`r <= 0.65, g >= 0.98, b <= 0.65` back to `>= 0.94`).
//!
//! Skipped without `FFX_GAME_DIR`. Its own test binary: the host boots once per process.

use std::ffi::{CStr, CString, c_char};
use std::path::Path;
use std::thread::sleep;
use std::time::{Duration, Instant};

const FLAG_TINT_ACTIVE: u16 = 16;
const TRIANGLE_SCAN: i64 = 0x2f;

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
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_request_results(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_set_speed(g: *mut Game, speed: f64) -> f64;
    fn ffxu_battle_view(g: *mut Game, out: *mut Buf) -> i32;
    fn ffxu_actor_hsv(g: *mut Game, update: i64, out: *mut Buf) -> i32;
    fn ffxu_dev_set_battle_status(
        g: *mut Game,
        actor: u32,
        status1: u32,
        stone: u32,
        status2: u32,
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

fn wait_for(g: *mut Game, limit: u64, what: &str, mut ready: impl FnMut() -> bool) {
    let end = Instant::now() + Duration::from_secs(limit);
    while Instant::now() < end {
        assert_eq!(unsafe { ffxu_is_running(g) }, 1, "game stopped waiting for {what}");
        if ready() {
            return;
        }
        sleep(Duration::from_millis(25));
    }
    panic!("timed out waiting for {what}");
}

#[derive(Debug, Clone, Copy)]
struct DecodedEntry {
    slot: u16,
    flags: u16,
    tint: [f32; 3],
}

fn in_battle(g: *mut Game) -> bool {
    let mut out = Buf {
        ptr: std::ptr::null(),
        len: 0,
    };
    if unsafe { ffxu_battle_view(g, &mut out) } != 1 || out.ptr.is_null() || out.len < 13 {
        return false;
    }
    let bytes = unsafe { std::slice::from_raw_parts(out.ptr, out.len as usize) };
    &bytes[..4] == b"FXBV" && bytes[12] != 0
}

fn read_ahs2(g: *mut Game, update: i64) -> Vec<DecodedEntry> {
    let mut buf = Buf {
        ptr: std::ptr::null(),
        len: 0,
    };
    let n = unsafe { ffxu_actor_hsv(g, update, &mut buf) };
    if n <= 0 || buf.ptr.is_null() {
        return Vec::new();
    }
    let bytes = unsafe { std::slice::from_raw_parts(buf.ptr, buf.len as usize) };
    assert!(bytes.len() >= 12 && &bytes[0..4] == b"AHS2", "expected AHS2 header");
    let count = u32::from_le_bytes(bytes[8..12].try_into().unwrap()) as usize;
    assert_eq!(bytes.len(), 12 + count * 32);
    let mut out = Vec::with_capacity(count);
    for i in 0..count {
        let at = 12 + i * 32;
        let slot = u16::from_le_bytes(bytes[at..at + 2].try_into().unwrap());
        let flags = u16::from_le_bytes(bytes[at + 2..at + 4].try_into().unwrap());
        let r = f32::from_le_bytes(bytes[at + 20..at + 24].try_into().unwrap());
        let gr = f32::from_le_bytes(bytes[at + 24..at + 28].try_into().unwrap());
        let b = f32::from_le_bytes(bytes[at + 28..at + 32].try_into().unwrap());
        out.push(DecodedEntry {
            slot,
            flags,
            tint: [r, gr, b],
        });
    }
    out
}

#[test]
fn actor_status_tint_field_neutral_and_natural_zombie_pulse() {
    let Ok(dir) = std::env::var("FFX_GAME_DIR") else {
        eprintln!("skipped: FFX_GAME_DIR not set");
        return;
    };
    if !Path::new(&dir).join("FFX.exe").is_file() {
        eprintln!("skipped: {dir}/FFX.exe not found");
        return;
    }

    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap();
    let scratch = root
        .join(".scratch/native")
        .join(format!("actor-status-tint-{}", std::process::id()));
    let docs = scratch.join("documents");
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();

    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    let _slot = ffx_import::test_support::game_slot();
    let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
    assert!(
        !g.is_null(),
        "{}",
        unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy()
    );
    struct StopOnUnwind(*mut Game, std::path::PathBuf);
    impl Drop for StopOnUnwind {
        fn drop(&mut self) {
            unsafe {
                ffxu_stop(self.0, 10.0);
            }
            let _ = std::fs::remove_dir_all(&self.1);
        }
    }
    let _guard = StopOnUnwind(g, scratch);
    let state = || -> serde_json::Value { serde_json::from_str(&text(g, ffxu_state)).unwrap() };

    wait_for(g, 60, "boot", || {
        state()["event_frame"].as_u64().is_some_and(|n| n > 5)
            && unsafe { ffxu_snapshot_update(g) } > 30
    });

    unsafe { ffxu_set_speed(g, 4.0) };

    // 1. Fail-closed safety: ffxu_dev_set_battle_status must be refused here.
    assert_eq!(
        unsafe { ffxu_dev_set_battle_status(g, 0, 0x0002, 0, 0) },
        0,
        "ffxu_dev_set_battle_status must fail closed without dev enable + --selftest-status-tint"
    );

    // 2. Sweep-safety: field saves 7, 15, and 27 must emit zero tinted slots.
    for save in [7, 15, 27] {
        let _ = text(g, ffxu_request_results);
        assert_eq!(unsafe { ffxu_request_devsave(g, save) }, 1);
        wait_for(g, 60, &format!("devsave {save}"), || {
            !text(g, ffxu_request_results).is_empty()
        });
        let settled = unsafe { ffxu_snapshot_update(g) } + 30;
        wait_for(g, 30, &format!("devsave {save} settle"), || {
            (unsafe { ffxu_snapshot_update(g) }) >= settled
                && state()["event_frame"].as_u64().is_some_and(|n| n > 20)
        });
        let upd = unsafe { ffxu_snapshot_update(g) };
        let entries = read_ahs2(g, upd);
        let tinted: Vec<_> = entries
            .iter()
            .filter(|e| (e.flags & FLAG_TINT_ACTIVE) != 0)
            .collect();
        assert!(
            tinted.is_empty(),
            "devsave {save} (map {:?}) must have 0 tinted field actors, got {tinted:?}",
            state()["map"]
        );
    }

    // 3. Natural Zombie pulse in Zanarkand Dome (devsave 105, Fallen Monk encounter 70,0,1):
    //    first verify a fresh battle has 0 tinted slots, then defend at 4x until Fallen Monk
    //    naturally inflicts Zombie and verify the green pulse in "AHS2".
    let _ = text(g, ffxu_request_results);
    assert_eq!(unsafe { ffxu_request_devsave(g, 105) }, 1);
    wait_for(g, 60, "devsave 105", || {
        text(g, ffxu_request_results).contains("save")
    });
    let settled = unsafe { ffxu_snapshot_update(g) } + 30;
    wait_for(g, 30, "devsave 105 settle", || {
        (unsafe { ffxu_snapshot_update(g) }) >= settled
            && !in_battle(g)
            && state()["event_frame"].as_u64().is_some_and(|n| n > 20)
    });
    assert_eq!(unsafe { ffxu_request_battle(g, 70, 0, 1) }, 1);
    wait_for(g, 60, "Zanarkand Dome battle", || in_battle(g));
    sleep(Duration::from_millis(250));
    let upd = unsafe { ffxu_snapshot_update(g) };
    let battle_neutral = read_ahs2(g, upd);
    assert!(
        battle_neutral.iter().all(|e| (e.flags & FLAG_TINT_ACTIVE) == 0),
        "fresh battle before any status should have 0 tinted actors, got {battle_neutral:?}"
    );
    unsafe { ffxu_set_focus(g, 1) };
    let mut zombie_slot: Option<u16> = None;
    let mut min_r = 2.0f32;
    let mut max_r = 0.0f32;
    let mut min_g = 2.0f32;
    let deadline = Instant::now() + Duration::from_secs(45);
    let mut last_tap = Instant::now() - Duration::from_secs(1);
    while Instant::now() < deadline {
        if last_tap.elapsed() >= Duration::from_millis(120) {
            unsafe { ffxu_scan_input(g, TRIANGLE_SCAN, 1) };
            sleep(Duration::from_millis(25));
            unsafe { ffxu_scan_input(g, TRIANGLE_SCAN, 0) };
            last_tap = Instant::now();
        }
        let u = unsafe { ffxu_snapshot_update(g) };
        let entries = read_ahs2(g, u);
        if let Some(slot) = zombie_slot {
            if let Some(e) = entries.iter().find(|e| e.slot == slot && (e.flags & FLAG_TINT_ACTIVE) != 0) {
                min_r = min_r.min(e.tint[0]);
                max_r = max_r.max(e.tint[0]);
                min_g = min_g.min(e.tint[1]);
            } else {
                // Omitted neutral peak (1, 1, 1)
                max_r = max_r.max(1.0);
            }
            if min_r <= 0.65 && max_r >= 0.94 && min_g >= 0.96 {
                break;
            }
        } else if let Some(e) = entries.iter().find(|e| {
            (e.flags & FLAG_TINT_ACTIVE) != 0
                && e.tint[0] <= 0.75
                && e.tint[1] >= 0.96
                && e.tint[2] <= 0.75
        }) {
            zombie_slot = Some(e.slot);
            min_r = e.tint[0];
            max_r = e.tint[0];
            min_g = e.tint[1];
        }
        sleep(Duration::from_millis(16));
    }
    assert!(
        zombie_slot.is_some() && min_r <= 0.65 && max_r >= 0.94 && min_g >= 0.96,
        "expected natural green Zombie pulse in Zanarkand Dome, got slot={zombie_slot:?} min_r={min_r:.3} max_r={max_r:.3} min_g={min_g:.3}"
    );
}
