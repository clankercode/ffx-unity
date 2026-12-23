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
    fn ffxu_request_save_borrow(g: *mut GameHandle, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_request_save_abort(g: *mut GameHandle) -> i32;
    fn ffxu_request_save_restore(
        g: *mut GameHandle,
        gil: u32,
        items: *const u32,
        count: u32,
        ap: *const u32,
    ) -> i32;
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_read(g: *mut GameHandle, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_set_paused(g: *mut GameHandle, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut GameHandle) -> i32;
    fn ffxu_take_save_borrow_events(g: *mut GameHandle, text: *mut c_char, cap: u32) -> i32;
}

const CHILD: &str = "FFXU_SAVE_BORROW_SCENE";
const DOCUMENTS: &str = "FFXU_SAVE_BORROW_DOCUMENTS";
const BESAID: i64 = 0x46;
const SAVE: u32 = 0x0112_ca90;
const SIZE: usize = 0x68c0;
const CONFIG: usize = 0x3d0c;
const GIL: usize = 0x3d48;
const NAMES: std::ops::Range<usize> = 0x634c..0x64b4;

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
        unsafe { ffxu_enable_dev_eval() };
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

    /// Parks the game between two updates: a request still runs, in one update of its own.
    fn park(&self, on: bool) {
        assert_eq!(unsafe { ffxu_set_paused(self.g, i32::from(on)) }, 1);
        self.wait("park", || unsafe { ffxu_is_paused(self.g) } == i32::from(on));
    }

    fn read(&self, addr: u32, len: usize) -> Vec<u8> {
        let mut out = vec![0; len];
        for (i, part) in (0u32..).zip(out.chunks_mut(4096)) {
            let n = u32::try_from(part.len()).unwrap();
            assert_eq!(unsafe { ffxu_eval_read(self.g, addr + 4096 * i, part.as_mut_ptr(), n) }, n as i32);
        }
        out
    }

    fn block(&self) -> Vec<u8> {
        self.read(SAVE, SIZE)
    }

    fn error(&self) -> String {
        text(|b, n| unsafe { ffxu_last_error(self.g, b, n) })
    }

    fn borrow(&self, host: &[u8]) -> String {
        let len = u32::try_from(host.len()).unwrap();
        assert_eq!(unsafe { ffxu_request_save_borrow(self.g, host.as_ptr(), len, 3) }, 1, "{}", self.error());
        self.result("save borrow")
    }

    /// The one "restored" event since the last look; the guard is off.
    fn restored(&self) -> serde_json::Value {
        let mut all = Vec::new();
        self.wait("restored", || {
            all.extend(self.events());
            all.iter().any(|e| e["kind"] == "restored")
        });
        assert_eq!(unsafe { ffxu_save_borrow_state(self.g) }, 0);
        let mut found: Vec<_> = all.into_iter().filter(|e| e["kind"] == "restored").collect();
        assert_eq!(found.len(), 1, "{found:?}");
        assert_eq!(found[0]["errors"], serde_json::json!([]), "{}", found[0]);
        found.remove(0)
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

/// Another player's block, made from this one's: other gil, items, names, config and grid kind, and a mark in
/// every part a battle does not read.
fn host_block(own: &[u8]) -> Vec<u8> {
    let mut b = own.to_vec();
    b[GIL..GIL + 4].copy_from_slice(&654_321u32.to_le_bytes());
    b[CONFIG] ^= 0x43;
    b[CONFIG + 1] ^= 0xc0;
    for i in NAMES {
        b[i] ^= 0x55;
    }
    b[0x3ecc..0x3ed0].copy_from_slice(&[0x00, 0x20, 0x01, 0x20]);
    b[0x40cc..0x40ce].copy_from_slice(&[42, 43]);
    b
}

fn u32_at(b: &[u8], at: usize) -> u32 {
    u32::from_le_bytes(b[at..at + 4].try_into().unwrap())
}

/// Where two blocks differ, as ranges (for the messages).
fn differences(a: &[u8], b: &[u8]) -> Vec<String> {
    let mut out: Vec<(usize, usize)> = Vec::new();
    for i in (0..a.len()).filter(|&i| a[i] != b[i]) {
        match out.last_mut() {
            Some(last) if last.1 == i => last.1 = i + 1,
            _ => out.push((i, i + 1)),
        }
    }
    out.iter().map(|(a, b)| format!("{a:#x}..{b:#x}")).collect()
}

/// The clock (+0xbc) runs in the update that serves a request.
fn without_clock(block: &[u8]) -> Vec<u8> {
    let mut b = block.to_vec();
    b[0xbc..0xc0].fill(0);
    b
}

#[test]
fn a_borrow_and_its_restore_give_the_block_back() {
    in_child("a_borrow_and_its_restore_give_the_block_back", |run| {
        assert_eq!(unsafe { ffxu_request_save_borrow(run.g, [0u8; 16].as_ptr(), 16, 3) }, 0);
        assert!(run.error().contains("26816 bytes"), "{}", run.error());
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_eq!(run.result("save abort"), "save abort: nothing is borrowed");

        run.park(true);
        let own = run.block();
        let host = host_block(&own);
        assert_eq!(run.borrow(&host), "save borrow: the live block is the host's");
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1);
        let live = run.block();
        let mut expected = host.clone();
        expected[NAMES].copy_from_slice(&own[NAMES]);
        let config = (u32_at(&own, CONFIG) & !0xc000) | (u32_at(&host, CONFIG) & 0xc000);
        expected[CONFIG..CONFIG + 4].copy_from_slice(&config.to_le_bytes());
        assert_eq!(differences(&without_clock(&live), &without_clock(&expected)), [""; 0]);

        // A second borrow before the battle keeps the first copy of the player's own.
        let mut second = host.clone();
        second[GIL] ^= 1;
        assert_eq!(run.borrow(&second), "save borrow: the live block is the host's");
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_eq!(run.result("save abort"), "save abort: the player's own block is back");
        let e = run.restored();
        assert_eq!((&e["exit"], &e["differs"]), (&"abort".into(), &0.into()), "{e}");
        assert_eq!(differences(&without_clock(&run.block()), &without_clock(&own)), [""; 0]);

        // With spoils: paid into the player's own block and nothing else.
        assert_eq!(run.borrow(&host), "save borrow: the live block is the host's");
        let (items, ap) = ([0x2000u32, 99, 0x2050, 3], [500u32, 0, 0, 0, 0, 0, 500]);
        assert_eq!(unsafe { ffxu_request_save_restore(run.g, 250, items.as_ptr(), 2, ap.as_ptr()) }, 1);
        assert_eq!(run.result("save restore"), "save restore: the player's own block is back");
        let e = run.restored();
        assert_eq!((&e["exit"], &e["differs"]), (&"restore".into(), &0.into()), "{e}");
        let paid = run.block();
        assert_eq!(u32_at(&paid, GIL), u32_at(&own, GIL) + 250, "{e}");
        let count = |b: &[u8], id: u16| {
            (0..0x70)
                .filter(|&i| b[0x3ecc + 2 * i..0x3ecc + 2 * i + 2] == id.to_le_bytes())
                .map(|i| u32::from(b[0x40cc + i]))
                .sum::<u32>()
        };
        assert_eq!(count(&paid, 0x2000), 99, "{e}");
        assert_eq!(count(&paid, 0x2050), count(&own, 0x2050) + 3, "{e}");
        let total = |b: &[u8], chr: usize| u32_at(b, 0x55cc + 0x94 * chr + 0x14);
        assert_eq!(total(&paid, 0), total(&own, 0) + 500, "{e}");
        let rikku = u32::from(own[0x55cc + 0x94 * 6 + 0x2c] & 0x11 != 0) * 500;
        assert_eq!(total(&paid, 6), total(&own, 6) + rikku, "only who has joined: {e}");
        run.park(false);
        assert!(run.call_writers().contains("auto 0 file 0"), "the writers write again");
    });
}
