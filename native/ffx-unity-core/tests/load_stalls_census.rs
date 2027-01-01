// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B206 (`load-stalls`): native-only stall census across developer saves.
//! Runs the game core with `FFX_HOST_HITCH_MS=50` (override with `FFXU_CENSUS_HITCH_MS`)
//! and optional `FFX_HOST_SAMPLE` so every main-thread hitch >= 50 ms is logged with
//! its room, update, duration and native call stack. Ignored by default; run with
//! `--ignored --nocapture`.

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
    fn ffxu_host_cost(g: *mut Game, name: *const c_char, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_set_speed(g: *mut Game, speed: f64) -> f64;
}

fn state(g: *mut Game) -> serde_json::Value {
    let mut bytes = vec![0; 16384];
    let len = unsafe { ffxu_state(g, bytes.as_mut_ptr(), 16384) };
    assert!((0..16384).contains(&len));
    serde_json::from_str(&unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy()).unwrap()
}

fn host_cost(g: *mut Game) -> String {
    let mut bytes = vec![0; 4096];
    let len = unsafe { ffxu_host_cost(g, std::ptr::null(), bytes.as_mut_ptr(), 4096) };
    if len <= 0 {
        return String::new();
    }
    unsafe { CStr::from_ptr(bytes.as_ptr()) }
        .to_string_lossy()
        .into_owned()
}

fn wait_for(g: *mut Game, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) -> bool {
    let deadline = Instant::now() + Duration::from_secs(seconds);
    while !ready() {
        if unsafe { ffxu_is_running(g) } != 1 {
            eprintln!("census: game stopped during {what}: {}", state(g));
            return false;
        }
        if Instant::now() >= deadline {
            eprintln!("census: timeout during {what}: {}", state(g));
            return false;
        }
        sleep(Duration::from_millis(10));
    }
    true
}

/// 31 developer saves spanning every region of the game, including bvyt09 (73) and kino07 (44).
const DEFAULT_SAVES: &[i64] = &[
    73, 44, 41, 1, 7, 11, 15, 18, 22, 27, 30, 36, 46, 48, 51, 52, 54, 56, 62, 66, 68, 71, 72, 76,
    82, 84, 90, 95, 97, 100, 109,
];

#[test]
#[ignore]
fn native_stall_census() {
    let Some(dir) = ffx_import::test_support::game_dir("load_stalls_census::native_stall_census")
    else {
        return;
    };
    let dir = dir.to_str().unwrap().to_owned();
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let hitch_ms = std::env::var("FFXU_CENSUS_HITCH_MS").unwrap_or_else(|_| "50".into());
    // SAFETY: single-test binary, before any threads start.
    unsafe {
        std::env::set_var("FFX_HOST_HITCH_MS", &hitch_ms);
        std::env::set_var("FFXU_HOST_COST", "1");
    }
    let saves: Vec<i64> = match std::env::var("FFXU_CENSUS_SAVES") {
        Ok(s) if !s.trim().is_empty() => s
            .split(',')
            .filter_map(|p| p.trim().parse::<i64>().ok())
            .collect(),
        _ => DEFAULT_SAVES.to_vec(),
    };
    let updates_per_save: i64 = std::env::var("FFXU_CENSUS_UPDATES")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(150);
    let speed: f64 = std::env::var("FFXU_CENSUS_SPEED")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(1.0);

    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap();
    let scratch = root
        .join(".scratch/load-prefetch")
        .join(format!("native-census-{}", std::process::id()));
    let docs = scratch.join("documents");
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(
        docs.join(".ffxu-sandbox"),
        "FFX Unity private documents v1\n",
    )
    .unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();

    if let Ok(prefix) = std::env::var("FFXU_CENSUS_SAMPLE") {
        let p = root.join(".scratch/load-prefetch").join(prefix);
        // SAFETY: before boot.
        unsafe { std::env::set_var("FFX_HOST_SAMPLE", &p) };
    }

    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    eprintln!("=== CENSUS BOOT (hitch_ms={hitch_ms}, speed={speed}, updates={updates_per_save}) ===");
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
            unsafe { ffxu_stop(self.0, 2.0) };
        }
    }
    let _stop = StopOnUnwind(g);

    assert!(wait_for(g, 45, "boot", || {
        (unsafe { ffxu_snapshot_update(g) }) >= 20
    }));
    eprintln!("=== BOOT DONE u={} cost: {} ===", unsafe { ffxu_snapshot_update(g) }, host_cost(g));

    if (speed - 1.0).abs() > 1e-6 {
        unsafe { ffxu_set_speed(g, speed) };
    }

    for &save in &saves {
        let before_u = unsafe { ffxu_snapshot_update(g) };
        let before_map = state(g)["map"].as_i64().unwrap_or(-1);
        eprintln!("=== SAVE {save} REQUEST at u={before_u} (prev_map={before_map}) ===");
        let _ = host_cost(g);
        let req_ok = unsafe { ffxu_request_devsave(g, save) } == 1;
        if !req_ok {
            eprintln!("=== SAVE {save} REFUSED ===");
            continue;
        }
        // Wait for at least `updates_per_save` updates to pass after the request.
        let target = before_u + updates_per_save;
        let ok = wait_for(g, 30, &format!("save {save}"), || {
            (unsafe { ffxu_snapshot_update(g) }) >= target
        });
        let s = state(g);
        let after_u = unsafe { ffxu_snapshot_update(g) };
        let tag = CString::new(format!("save{save}")).unwrap();
        let mut cbuf = vec![0; 4096];
        let clen = unsafe { ffxu_host_cost(g, tag.as_ptr(), cbuf.as_mut_ptr(), 4096) };
        let cost_str = if clen > 0 {
            unsafe { CStr::from_ptr(cbuf.as_ptr()) }.to_string_lossy().into_owned()
        } else {
            String::new()
        };
        eprintln!(
            "=== SAVE {save} DONE ok={ok} map={} story={} ef={} u={before_u}..{after_u} cost: {cost_str} ===",
            s["map"],
            s["story"],
            s["event_frame"],
        );
        if !ok && unsafe { ffxu_is_running(g) } != 1 {
            break;
        }
    }

    drop(_stop);
    let _ = std::fs::remove_dir_all(&scratch);
}
