// SPDX-License-Identifier: MIT OR Apache-2.0

//! What the fast paths' live tests share (B205): booting the game headless in a private documents
//! folder, its state, and the verify counts (`ffxu_fast_paths_verify`).

#![allow(dead_code)]

use std::collections::BTreeMap;
use std::ffi::{CStr, CString, c_char};
use std::path::{Path, PathBuf};
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
pub struct Game {
    _private: [u8; 0],
}

unsafe extern "C" {
    fn ffxu_start(dir: *const c_char, documents: *const c_char, error: *mut c_char, cap: u32) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_fast_paths_verify(buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
}

/// The game folder from `FFX_GAME_DIR` (holding `data/FFX_Data.vbf`), or `None` after saying the
/// test skipped (and appending its name to `FFXU_TEST_SKIPS`, which `tools/native.sh test` counts).
pub fn game_dir(test: &str) -> Option<PathBuf> {
    let dir = std::env::var_os("FFX_GAME_DIR")
        .map(PathBuf::from)
        .filter(|d| d.join("data/FFX_Data.vbf").is_file());
    if dir.is_none() {
        eprintln!("SKIP (no game): {test}");
        if let Some(list) = std::env::var_os("FFXU_TEST_SKIPS")
            && let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(list)
        {
            use std::io::Write as _;
            let _ = writeln!(f, "{test}");
        }
    }
    dir
}

/// A booted game, stopped when dropped; its documents folder removed on a clean stop.
pub struct Booted {
    pub g: *mut Game,
    scratch: PathBuf,
}

impl Booted {
    /// Boots the game in `.scratch/native/<name>-<pid>` and waits for its first frames.
    pub fn boot(dir: &Path, name: &str) -> Self {
        let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap();
        let scratch = root.join(".scratch/native").join(format!("{name}-{}", std::process::id()));
        let docs = scratch.join("documents");
        let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
        std::fs::create_dir_all(&ini).unwrap();
        std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
        std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
        let dir_c = CString::new(dir.to_str().unwrap()).unwrap();
        let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
        let mut error = [0; 512];
        let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
        assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
        let b = Self { g, scratch };
        assert!(
            b.wait(120, || b.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && b.update() > 30),
            "boot: {}",
            b.state()
        );
        b
    }

    pub fn state(&self) -> serde_json::Value {
        let mut bytes = vec![0; 16384];
        let len = unsafe { ffxu_state(self.g, bytes.as_mut_ptr(), 16384) };
        assert!((0..16384).contains(&len));
        serde_json::from_str(&unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy()).unwrap()
    }

    pub fn update(&self) -> i64 {
        unsafe { ffxu_snapshot_update(self.g) }
    }

    pub fn running(&self) -> bool {
        unsafe { ffxu_is_running(self.g) == 1 }
    }

    /// Why the game stopped (the host's `stopped` text), if it did.
    pub fn stopped(&self) -> Option<String> {
        (!self.running()).then(|| self.state()["stopped"].as_str().unwrap_or("stopped").to_owned())
    }

    /// Waits up to `seconds` for `ready`; false on time out or when the game stopped.
    pub fn wait(&self, seconds: u64, mut ready: impl FnMut() -> bool) -> bool {
        let deadline = Instant::now() + Duration::from_secs(seconds);
        while !ready() {
            if !self.running() {
                return false;
            }
            if Instant::now() >= deadline {
                return false;
            }
            sleep(Duration::from_millis(20));
        }
        true
    }

    /// Lets the game run `updates` updates (at most `seconds`); the updates it ran.
    pub fn play(&self, updates: i64, seconds: u64) -> i64 {
        let from = self.update();
        self.wait(seconds, || self.update() >= from + updates);
        self.update() - from
    }

    /// Unthrottled updates (no frame limit, muted): a sweep runs as fast as the host can.
    pub fn fast(&self) {
        assert_eq!(unsafe { ffxu_set_fast(self.g, 1) }, 1);
    }

    pub fn devsave(&self, n: i64) -> bool {
        if unsafe { ffxu_request_devsave(self.g, n) } != 1 {
            return false;
        }
        let from = self.update();
        self.wait(120, || self.update() > from + 30)
    }

    pub fn battle(&self, field: i64) -> bool {
        unsafe { ffxu_request_battle(self.g, field, 0, 0) == 1 }
    }

    pub fn stop(self) {
        assert_eq!(unsafe { ffxu_stop(self.g, 10.0) }, 1);
        let _ = std::fs::remove_dir_all(&self.scratch);
        std::mem::forget(self);
    }
}

impl Drop for Booted {
    fn drop(&mut self) {
        unsafe {
            ffxu_stop(self.g, 10.0);
        }
    }
}

/// `name -> value` of one line of the verify text (`fast_verify::Stats::line` + call counts).
pub fn counts(name: &str) -> BTreeMap<String, u64> {
    let mut bytes = vec![0; 4096];
    let len = unsafe { ffxu_fast_paths_verify(bytes.as_mut_ptr(), 4096) };
    assert!((0..4096).contains(&len));
    let text = unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy().into_owned();
    let line = text
        .lines()
        .find(|l| l.split_whitespace().next() == Some(name))
        .unwrap_or_else(|| panic!("no {name} line in {text}"));
    let words: Vec<&str> = line.split_whitespace().skip(1).collect();
    words.chunks(2).map(|kv| (kv[0].to_owned(), kv[1].parse().unwrap())).collect()
}

/// `after - before`, per key.
pub fn delta(after: &BTreeMap<String, u64>, before: &BTreeMap<String, u64>) -> BTreeMap<String, u64> {
    after.iter().map(|(k, v)| (k.clone(), v - before.get(k).copied().unwrap_or(0))).collect()
}
