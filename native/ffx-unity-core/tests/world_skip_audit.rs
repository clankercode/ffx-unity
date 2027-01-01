// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane N3 (`host-cost`): one audit run of the world skip's proof
//! (`src/world_audit.rs`). Ignored: CI and `tools/native.sh test` never run
//! it. A run is one process (the host boots once per process), driven by the
//! environment:
//!
//! - `FFX_GAME_DIR` (read-only), `FFX_NO_STEAM=1`, `FFX_HARNESS_SEED`, and
//!   `FFX_HARNESS=<port>` for ffx-rust's lockstep (seeded jobs, cloth order);
//! - `FFXU_AUDIT=<file>`: the lines; the game's documents folder is made
//!   beside it (`<file>.documents`);
//! - `FFXU_AUDIT_SCENE` (`save:N`, `walk:N`, `battle:N`), `FFXU_AUDIT_AT`,
//!   `FFXU_AUDIT_FROM`, `FFXU_AUDIT_UPDATES`, and for the A/B
//!   `FFXU_GAME_WORLD_RENDER=1` (the draw kept) or `FFXU_AUDIT_SKIP_FROM`;
//!   for the effects' A/B, `FFXU_SKIP_VFX_DRAW=1` with `FFXU_AUDIT_VFX_FROM`.
//!
//! No window and no audio device: the core's platform makes neither unless
//! a frontend asks.

use std::ffi::{CStr, CString, c_char};
use std::path::PathBuf;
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
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
}

/// `lockstep on`, then `wait` for more updates than any run takes (the
/// `wait` reply comes only when they are done: left on its own thread).
fn lockstep(port: u16) {
    use std::io::{BufRead, BufReader, Write};
    let start = Instant::now();
    let stream = loop {
        match std::net::TcpStream::connect(("127.0.0.1", port)) {
            Ok(s) => break s,
            Err(e) => {
                assert!(
                    start.elapsed().as_secs() < 60,
                    "the harness on port {port}: {e}"
                );
                sleep(Duration::from_millis(100));
            }
        }
    };
    let mut out = stream.try_clone().unwrap();
    let mut replies = BufReader::new(stream);
    let mut ask = |line: &str| -> String {
        writeln!(out, "{line}").unwrap();
        let mut r = String::new();
        replies.read_line(&mut r).unwrap();
        r
    };
    eprintln!("audit: lockstep on: {}", ask("lockstep on").trim());
    std::thread::spawn(move || {
        writeln!(out, "wait 1000000").unwrap();
        let mut r = String::new();
        let _ = replies.read_line(&mut r);
    });
}

#[test]
#[ignore = "lane N3's audit: one scene a process, run by hand (docs/performance.md)"]
fn one_audit_run() {
    let dir = std::env::var("FFX_GAME_DIR").expect("FFX_GAME_DIR");
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    assert!(std::env::var("FFX_HARNESS_SEED").is_ok(), "a fixed seed");
    let out = PathBuf::from(std::env::var_os("FFXU_AUDIT").expect("FFXU_AUDIT"));
    let updates: usize = std::env::var("FFXU_AUDIT_UPDATES")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(300);
    let limit: u64 = std::env::var("FFXU_AUDIT_TIMEOUT")
        .ok()
        .and_then(|s| s.parse().ok())
        .unwrap_or(1500);
    let docs = out.with_extension("documents");
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(
        docs.join(".ffxu-sandbox"),
        "FFX Unity private documents v1\n",
    )
    .unwrap();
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
    unsafe { ffxu_set_focus(g, 1) };
    // ffx-rust's lockstep, with every update allowed: its cloth order and the flips held to their update
    if let Some(port) = std::env::var("FFX_HARNESS")
        .ok()
        .and_then(|p| p.parse::<u16>().ok())
    {
        lockstep(port);
    }
    let start = Instant::now();
    let mut said = Instant::now();
    while unsafe { ffxu_is_running(g) } == 1 {
        assert!(
            start.elapsed().as_secs() < limit,
            "the audit ran past {limit} s"
        );
        if said.elapsed().as_secs() >= 30 {
            eprintln!(
                "audit: update {} after {:.0} s",
                unsafe { ffxu_snapshot_update(g) },
                start.elapsed().as_secs_f64()
            );
            said = Instant::now();
        }
        sleep(Duration::from_millis(50));
    }
    unsafe { ffxu_stop(g, 10.0) };
    let text = std::fs::read_to_string(&out).unwrap_or_default();
    let lines = text.lines().count();
    eprintln!(
        "audit: {lines} lines in {:.0} s",
        start.elapsed().as_secs_f64()
    );
    assert_eq!(lines, updates, "every update of the window audited");
}
