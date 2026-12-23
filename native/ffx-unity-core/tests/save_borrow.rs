// SPDX-License-Identifier: MIT OR Apache-2.0

//! Lane B601 (mp-save-borrow): the save writers stay shut while the live save block is borrowed for a shared
//! battle. Every scene runs in its own process (the host boots once per process): the test runs its own
//! binary again with the scene's name in [`CHILD`]. Skipped without `FFX_GAME_DIR`.

use std::collections::BTreeMap;
use std::ffi::{CStr, CString, c_char};
use std::path::{Path, PathBuf};
use std::process::Command;
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct GameHandle {
    _private: [u8; 0],
}

// ffx_unity_core's exports (native/include/ffx_unity_core.h).
#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_start(dir: *const c_char, documents: *const c_char, error: *mut c_char, cap: u32) -> *mut GameHandle;
    fn ffxu_stop(g: *mut GameHandle, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut GameHandle) -> i32;
    fn ffxu_state(g: *mut GameHandle, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_last_error(g: *mut GameHandle, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut GameHandle) -> i64;
    fn ffxu_request_results(g: *mut GameHandle, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_request_devsave(g: *mut GameHandle, n: i64) -> i32;
    fn ffxu_request_map_jump(g: *mut GameHandle, map: i32, entrance: i32) -> i32;
    fn ffxu_save_availability(g: *mut GameHandle) -> i32;
    fn ffxu_request_save_pack(g: *mut GameHandle) -> i32;
    fn ffxu_saves_test_hook(g: *mut GameHandle, action: i32) -> i32;
    fn ffxu_save_borrow_state(g: *mut GameHandle) -> i32;
    fn ffxu_take_save_borrow_events(g: *mut GameHandle, text: *mut c_char, cap: u32) -> i32;
}

const CHILD: &str = "FFXU_SAVE_BORROW_SCENE";
const DOCUMENTS: &str = "FFXU_SAVE_BORROW_DOCUMENTS";
const BESAID: i64 = 0x46;

/// Runs `scene` in a process of its own (`test` is the calling test's name), or plays it when this is that process.
fn in_child(test: &str, scene: fn(&Run)) {
    if std::env::var(CHILD).is_ok_and(|name| name == test) {
        scene(&Run::boot(Path::new(&std::env::var(DOCUMENTS).unwrap())));
        return;
    }
    if ffx_import::test_support::game_dir(&format!("save_borrow::{test}")).is_none() {
        return;
    }
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap();
    let scratch = root.join(".scratch/native").join(format!("save-borrow-{test}-{}", std::process::id()));
    std::fs::create_dir_all(&scratch).unwrap();
    let status = Command::new(std::env::current_exe().unwrap())
        .args(["--exact", test, "--nocapture", "--test-threads=1"])
        .env(CHILD, test)
        .env(DOCUMENTS, scratch.join("documents"))
        .env("FFXU_VIRTUAL_CLOCK", "1")
        .status()
        .unwrap();
    assert!(status.success(), "{test}: {status}");
    std::fs::remove_dir_all(scratch).unwrap();
}

struct Run {
    g: *mut GameHandle,
    saves: PathBuf,
}

impl Drop for Run {
    fn drop(&mut self) {
        unsafe { ffxu_stop(self.g, 10.0) };
    }
}

fn text(read: impl FnOnce(*mut c_char, u32) -> i32) -> String {
    let mut bytes = vec![0; 65536];
    let len = read(bytes.as_mut_ptr(), 65536);
    assert!((0..65536).contains(&len), "text length {len}");
    unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy().into_owned()
}

impl Run {
    /// The game in Besaid (developer save 7) with free control.
    fn boot(documents: &Path) -> Self {
        let dir = CString::new(std::env::var("FFX_GAME_DIR").unwrap()).unwrap();
        let docs = CString::new(documents.to_str().unwrap()).unwrap();
        let mut error = [0; 512];
        let g = unsafe { ffxu_start(dir.as_ptr(), docs.as_ptr(), error.as_mut_ptr(), 512) };
        assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
        let run = Self {
            g,
            saves: documents.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster/FINAL FANTASY X"),
        };
        run.wait("boot", || {
            run.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && unsafe { ffxu_snapshot_update(g) } > 30
        });
        let asked = run.updates();
        assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
        run.field(BESAID, asked + 1);
        run
    }

    fn state(&self) -> serde_json::Value {
        serde_json::from_str(&text(|b, n| unsafe { ffxu_state(self.g, b, n) })).unwrap()
    }

    fn updates(&self) -> u64 {
        self.state()["updates"].as_u64().unwrap()
    }

    fn wait(&self, what: &str, mut ready: impl FnMut() -> bool) {
        let deadline = Instant::now() + Duration::from_secs(120);
        while !ready() {
            assert_eq!(unsafe { ffxu_is_running(self.g) }, 1, "{what}: {}", self.state());
            assert!(Instant::now() < deadline, "{what}: {}", self.state());
            sleep(Duration::from_millis(5));
        }
    }

    /// Waits for free control in `map` in an update after `after` (a request is answered before its move).
    fn field(&self, map: i64, after: u64) {
        self.wait(&format!("map {map}"), || {
            let s = self.state();
            s["map"] == map
                && s["updates"].as_u64().is_some_and(|n| n > after)
                && s["event_frame"].as_u64().is_some_and(|n| n > 30)
                && unsafe { ffxu_save_availability(self.g) } == 1
        });
    }

    /// The first request result that starts with `prefix` (or `err`).
    fn result(&self, prefix: &str) -> String {
        let mut found = None;
        self.wait(prefix, || {
            let lines: Vec<String> =
                serde_json::from_str(&text(|b, n| unsafe { ffxu_request_results(self.g, b, n) })).unwrap_or_default();
            found = lines.into_iter().find(|l| l.starts_with(prefix) || l.starts_with("err"));
            found.is_some()
        });
        found.unwrap()
    }

    fn events(&self) -> Vec<serde_json::Value> {
        let t = text(|b, n| unsafe { ffxu_take_save_borrow_events(self.g, b, n) });
        if t.is_empty() { Vec::new() } else { serde_json::from_str(&t).unwrap() }
    }

    /// Every file in the save folder, whole.
    fn slots(&self) -> BTreeMap<String, Vec<u8>> {
        std::fs::read_dir(&self.saves)
            .unwrap()
            .map(|e| e.unwrap())
            .filter(|e| e.file_type().unwrap().is_file())
            .map(|e| (e.file_name().into_string().unwrap(), std::fs::read(e.path()).unwrap()))
            .collect()
    }

    fn call_writers(&self) -> String {
        assert_eq!(unsafe { ffxu_saves_test_hook(self.g, 4) }, 1);
        self.result("save writers:")
    }
}

#[test]
fn a_borrowed_block_reaches_no_slot() {
    in_child("a_borrowed_block_reaches_no_slot", |run| {
        // Guard clear: the game's writers write, over whatever is in the autosave's slot.
        std::fs::create_dir_all(&run.saves).unwrap();
        let marker = b"not a save".to_vec();
        std::fs::write(run.saves.join("ffx_000"), &marker).unwrap();
        let clear = run.call_writers();
        assert!(clear.contains("auto 0 file 0") && clear.contains("menu state 5"), "{clear}");
        let written = run.slots();
        assert_eq!(written["ffx_000"].len(), 0x6900, "{clear}");
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 0);
        assert!(run.events().is_empty());

        // Guard set: every slot stays as it is, byte for byte.
        for name in written.keys() {
            std::fs::write(run.saves.join(name), &marker).unwrap();
        }
        let before = run.slots();
        assert_eq!(unsafe { ffxu_saves_test_hook(run.g, 5) }, 1);
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1);
        for _ in 0..2 {
            let held = run.call_writers();
            assert!(held.contains("auto -1 file 1 debug -1 menu state 6"), "{held}");
        }
        assert_eq!(unsafe { ffxu_request_save_pack(run.g) }, 0);
        assert_eq!(
            text(|b, n| unsafe { ffxu_last_error(run.g, b, n) }),
            "Saving is off during a shared battle."
        );
        assert_eq!(run.slots(), before);

        // A map entry packs and writes the autosave by itself: refused too.
        let asked = run.updates();
        assert_eq!(unsafe { ffxu_request_map_jump(run.g, 0x46, 0) }, 1);
        run.field(BESAID, asked + 60);
        assert_eq!(run.slots(), before);

        let mut refused: Vec<String> = run
            .events()
            .iter()
            .filter(|e| e["kind"] == "refused")
            .map(|e| e["writer"].as_str().unwrap().to_owned())
            .collect();
        refused.sort();
        let all = [
            "AutoSave_DebugSave",
            "SaveDataPreDebugSave",
            "autosave file",
            "debugSave",
            "save menu slot",
            "save pack (FFXU)",
        ];
        assert_eq!(refused.iter().filter(|w| *w != "gNeedAutoSave").collect::<Vec<_>>(), all, "once each");
    });
}
