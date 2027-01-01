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
    fn ffxu_load_availability(g: *mut GameHandle) -> i32;
    fn ffxu_step(g: *mut GameHandle, updates: u32) -> i32;
    fn ffxu_request_save_pack(g: *mut GameHandle) -> i32;
    fn ffxu_saves_test_hook(g: *mut GameHandle, action: i32) -> i32;
    fn ffxu_take_save_pack(g: *mut GameHandle, bytes: *mut u8, cap: u32, text: *mut c_char, text_cap: u32) -> i32;
    fn ffxu_request_load_pack(g: *mut GameHandle, bytes: *const u8, len: u32, book: i32) -> i32;
    fn ffxu_take_save_load(g: *mut GameHandle, text: *mut c_char, cap: u32) -> i32;
    fn ffxu_request_title(g: *mut GameHandle) -> i32;
    fn ffxu_enable_dev_battle_win();
    fn ffxu_request_battle(g: *mut GameHandle, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_request_battle_win(g: *mut GameHandle) -> i32;
    fn ffxu_request_battle_leave(g: *mut GameHandle) -> i32;
    fn ffxu_set_focus(g: *mut GameHandle, focused: i32);
    fn ffxu_set_hidden(g: *mut GameHandle, on: i32) -> i32;
    fn ffxu_scan_input(g: *mut GameHandle, scan: i64, down: i32);
    fn ffxu_eval_write(g: *mut GameHandle, addr: u32, data: *const u8, len: u32) -> i32;
    fn ffxu_eval_write_result(g: *mut GameHandle, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_save_borrow_commanded(g: *mut GameHandle, characters: u32) -> i32;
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
    fn ffxu_grant_ap(g: *mut GameHandle, mask: u32, amount: u32) -> i64;
    fn ffxu_grant_items(g: *mut GameHandle, ids: *const u32, amounts: *const u32, count: u32) -> i64;
    fn ffxu_grant_items_result(g: *mut GameHandle, ticket: i64, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_save_editor_apply(g: *mut GameHandle, request: *const c_char) -> i64;
    fn ffxu_ability_curator_apply(g: *mut GameHandle, request: *const c_char) -> i64;
    fn ffxu_learn_primers(g: *mut GameHandle, mask: u32) -> i64;
    fn ffxu_unlock_airship_destinations(g: *mut GameHandle, mask: u32) -> i64;
    fn ffxu_set_blitz_goals(g: *mut GameHandle, comp: u32, player: u32, goals: u32) -> i64;
    fn ffxu_char_rename_apply(
        g: *mut GameHandle,
        target: i32,
        name: *const c_char,
        error: *mut c_char,
        cap: u32,
    ) -> i32;
    fn ffxu_soundtrack_apply(g: *mut GameHandle, original: i32) -> i64;
    fn ffxu_cloister_start(g: *mut GameHandle, take_prize: i32) -> i32;
    fn ffxu_dev_clear_airship_destinations(g: *mut GameHandle) -> i64;
    fn ffxu_classic_open(g: *mut GameHandle, dir: *const c_char, cache: *const c_char) -> i32;
    fn ffxu_ability_curator_keep(g: *mut GameHandle, keep: *const c_char) -> i32;
    fn ffxu_parameters_enabled(g: *mut GameHandle) -> i32;
    fn ffxu_parameters_request(g: *mut GameHandle, action: i32) -> i64;
    fn ffxu_parameters_result(g: *mut GameHandle, ticket: i64) -> i64;
    fn ffxu_set_battle_party(g: *mut GameHandle, party: *const u8, len: u32) -> i32;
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
    /// The scene stopped the game itself.
    stopped: std::cell::Cell<bool>,
    _slot: ffx_import::test_support::GameSlot,
}

impl Drop for Run {
    fn drop(&mut self) {
        if !self.stopped.get() {
            unsafe { ffxu_stop(self.g, 10.0) };
        }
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
        unsafe {
            ffxu_enable_dev_eval();
            ffxu_enable_dev_battle_win();
        }
        let slot = ffx_import::test_support::game_slot();
        let g = unsafe { ffxu_start(dir.as_ptr(), docs.as_ptr(), error.as_mut_ptr(), 512) };
        assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
        let run = Self {
            g,
            saves: documents.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster/FINAL FANTASY X"),
            stopped: std::cell::Cell::new(false),
            _slot: slot,
        };
        run.wait("boot", || {
            run.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && unsafe { ffxu_snapshot_update(g) } > 30
        });
        // nothing here looks at a picture
        assert_eq!(unsafe { ffxu_set_hidden(g, 1) }, 1);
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
        let deadline = Instant::now() + Duration::from_secs(40);
        while !ready() {
            assert_eq!(unsafe { ffxu_is_running(self.g) }, 1, "{what}: {}", self.place());
            assert!(Instant::now() < deadline, "{what}: {}", self.place());
            sleep(Duration::from_millis(1));
        }
    }

    /// Where the game stands, for a failure's text.
    fn place(&self) -> String {
        let s = self.state();
        let word = |addr| {
            let mut b = [0u8; 4];
            let n = unsafe { ffxu_eval_read(self.g, addr, b.as_mut_ptr(), 4) };
            if n == 4 { format!("{:#x}", u32::from_le_bytes(b)) } else { "?".into() }
        };
        format!(
            "map {} update {} event frame {}; battle {} end {} {} busy {} jump {} menus {} reserve {} gains {}; {}",
            s["map"],
            s["updates"],
            s["event_frame"],
            word(0x0112_a8e0),
            word(0x0112_c9f0),
            word(0x0112_c9f4),
            word(0x0112_a8e4),
            word(0x0133_084c),
            word(0x0184_08ec),
            word(0x012f_bc38),
            word(0x0231_0ea0),
            s["outcome"]
        )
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

    /// The one "restored" event since the last look; the guard is off. Presses Confirm now and then: the results
    /// screen (after a flee too) and the game over's wait for it.
    fn restored(&self) -> serde_json::Value {
        let mut all = Vec::new();
        self.confirm_until("restored", || {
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
        let rikku = u32::from(own[0x55cc + 0x94 * 6 + 0x2c] & 0x10 != 0) * 500;
        assert_eq!(total(&paid, 6), total(&own, 6) + rikku, "only who has joined: {e}");
        run.park(false);
        assert!(run.call_writers().contains("auto 0 file 0"), "the writers write again");
    });
}

/// A battle of the player's own is won and its results come later in the scene: a borrow in between that ends
/// without a battle leaves what it earned.
#[test]
fn a_borrow_without_a_battle_keeps_the_players_own_gains() {
    in_child("a_borrow_without_a_battle_keeps_the_players_own_gains", |run| {
        let counts = [1u8, 1, 0, 0, 0, 0, 0, 0];
        let mut ap = [0u8; 8];
        ap[..4].copy_from_slice(&111u32.to_le_bytes());
        ap[4..].copy_from_slice(&222u32.to_le_bytes());
        run.write(0x0231_0ea0, &counts);
        run.write(0x0231_0f20, &ap);
        run.borrowed();
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_own(&run.restored(), "abort");
        assert_eq!(run.read(0x0231_0ea0, 8), counts);
        assert_eq!(run.read(0x0231_0f20, 8), ap);
    });
}

/// The guest commands the whole party.
const COMMANDED: u32 = 0x7f;

impl Run {
    /// Borrows [`host_block`] while the game is parked; the player's own block as it was. The commanded characters
    /// follow the request at once, before the borrow has run, as a caller may do.
    fn borrowed(&self) -> Vec<u8> {
        self.park(true);
        let own = self.block();
        let host = host_block(&own);
        assert_eq!(unsafe { ffxu_request_save_borrow(self.g, host.as_ptr(), SIZE as u32, 3) }, 1, "{}", self.error());
        assert_eq!(unsafe { ffxu_save_borrow_commanded(self.g, COMMANDED) }, 1);
        assert_eq!(self.result("save commanded"), "save commanded: 0x7f");
        assert_eq!(unsafe { ffxu_save_borrow_state(self.g) }, 1);
        self.events();
        self.park(false);
        own
    }

    /// Starts Besaid's battle 6 and waits until it is on (its own opening done).
    fn fight(&self) {
        assert_eq!(unsafe { ffxu_request_battle(self.g, 6, 0, 0) }, 1);
        self.wait("battle", || self.read(0x0112_a8e0, 1)[0] == 1);
        assert_eq!(unsafe { ffxu_save_borrow_state(self.g) }, 1);
    }

    /// Asks with `ask` until the battle is ending (a busy battle says so and is asked again).
    fn until_ending(&self, what: &str, ask: impl Fn()) {
        let mut next = 0;
        self.wait(what, || {
            let now = self.updates();
            if self.read(0x0112_a8e0, 1)[0] != 1 {
                return true;
            }
            if now >= next {
                ask();
                next = now + 30;
            }
            false
        });
    }

    /// Presses Confirm now and then until `done` (the results screen's pages).
    fn confirm_until(&self, what: &str, mut done: impl FnMut() -> bool) {
        unsafe { ffxu_set_focus(self.g, 1) };
        let mut n = 0u32;
        self.wait(what, || {
            if done() {
                return true;
            }
            unsafe { ffxu_scan_input(self.g, 0x1c, i32::from(n % 200 < 60)) };
            n += 1;
            false
        });
        unsafe { ffxu_scan_input(self.g, 0x1c, 0) };
    }

    fn write(&self, addr: u32, bytes: &[u8]) {
        assert_eq!(unsafe { ffxu_eval_write(self.g, addr, bytes.as_ptr(), bytes.len() as u32) }, 1, "{}", self.error());
        let mut said = String::new();
        self.wait("write", || {
            said = text(|b, n| unsafe { ffxu_eval_write_result(self.g, b, n) });
            !said.is_empty()
        });
        assert!(said.starts_with("eval write: "), "{said}");
    }
}

/// The restored block is the player's own: every byte at the moment it went back (`differs`, read natively before
/// the game's next step), and all but the clock in the first look from outside.
fn assert_own(e: &serde_json::Value, exit: &str) {
    assert_eq!((&e["exit"], &e["differs"]), (&exit.into(), &0.into()), "{e}");
    if !matches!(exit, "win" | "restore") {
        assert!(e["spoils"] == serde_json::json!({}) || e["spoils"]["gil"] == 0, "{e}");
    }
}

#[test]
fn a_win_restores_after_the_results_have_paid() {
    in_child("a_win_restores_after_the_results_have_paid", |run| a_win_is_paid(run, false));
}

/// The next shared battle's borrow comes while the results are up, and then the sharing ends.
#[test]
fn an_abort_under_the_results_keeps_the_win() {
    in_child("an_abort_under_the_results_keeps_the_win", |run| a_win_is_paid(run, true));
}

fn a_win_is_paid(run: &Run, abort: bool) {
    // AP an older battle left unpaid: not this battle's.
    run.write(0x0231_0f20, &40u32.to_le_bytes());
    let own = run.borrowed();
    run.fight();
    // What a fight earns, written where the game keeps it (the win is forced, no monster fell): 777 gil and
    // two items in the live block, 300 AP for Tidus and for Seymour, who both took part.
    let live = run.block();
    run.write(SAVE + GIL as u32, &(u32_at(&live, GIL) + 777).to_le_bytes());
    run.write(SAVE + 0x40cc, &[live[0x40cc] + 2]);
    for chr in [0u32, 7] {
        run.write(0x0231_0ec4 + chr, &[1]);
        let had = u32_at(&run.read(0x0231_0ed8 + 4 * chr, 4), 0);
        run.write(0x0231_0f20 + 4 * chr, &(had + 300).to_le_bytes());
    }
    run.until_ending("win", || assert_eq!(unsafe { ffxu_request_battle_win(run.g) }, 1));
    let mut paying = false;
    let mut all = Vec::new();
    run.confirm_until("results", || {
        let results = u32_at(&run.read(0x0184_08ec, 4), 0) & 0x20000 != 0;
        if results {
            if abort && !paying {
                let refused = "err save borrow refused: the last shared battle is not over yet";
                assert_eq!(run.borrow(&host_block(&own)), refused);
                assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
                assert_eq!(run.result("save abort"), "save abort: waits for the game to let go of the block");
            }
            paying = true;
            assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1, "still the host's while the results pay");
        }
        all.extend(run.events());
        all.iter().any(|e| e["kind"] == "restored")
    });
    let e = all.iter().find(|e| e["kind"] == "restored").unwrap();
    assert!(paying, "the results screen was seen: {e}");
    assert_own(e, "win");
    assert_eq!(e["errors"], serde_json::json!([]), "{e}");
    assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 0);
    run.field(BESAID, run.updates());
    let now = run.block();
    assert_eq!(e["spoils"], serde_json::json!({"gil": 777, "items": [[0x2000, 2]], "ap": [[0, 300]]}), "{e}");
    assert_eq!(u32_at(&now, GIL), u32_at(&own, GIL) + 777);
    assert_eq!(u32_at(&now, 0x55cc + 0x14), u32_at(&own, 0x55cc + 0x14) + 300, "Tidus's AP in all");
    assert_eq!(now[NAMES], own[NAMES]);
    assert_eq!(now[CONFIG..CONFIG + 4], own[CONFIG..CONFIG + 4]);
}

#[test]
fn a_flee_restores() {
    in_child("a_flee_restores", |run| {
        run.borrowed();
        run.fight();
        run.until_ending("flee", || assert_eq!(unsafe { ffxu_request_battle_leave(run.g) }, 1));
        assert_own(&run.restored(), "flee");
    });
}

#[test]
fn a_game_over_restores_before_the_title() {
    in_child("a_game_over_restores_before_the_title", |run| {
        run.borrowed();
        run.fight();
        // What `battle::lose_battle` writes (its request needs a self-test's argument): the party fell.
        run.until_ending("game over", || {
            run.write(0x0112_a8e4, &[0]);
            run.write(0x0112_c9f1, &[1]);
            run.write(0x0112_a8e0, &[2]);
        });
        assert_own(&run.restored(), "game over");
        run.wait("title", || run.state()["map"] == 0x17);
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 0);
    });
}

#[test]
fn an_abort_in_battle_restores_at_its_end() {
    in_child("an_abort_in_battle_restores_at_its_end", |run| {
        run.borrowed();
        run.fight();
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_eq!(run.result("save abort"), "save abort: waits for the battle to end");
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1, "the guard stays on");
        let before = run.slots();
        run.call_writers();
        assert_eq!(run.slots(), before);
        run.until_ending("leave", || assert_eq!(unsafe { ffxu_request_battle_leave(run.g) }, 1));
        assert_own(&run.restored(), "abort");
    });
}

#[test]
fn a_save_load_restores_first() {
    in_child("a_save_load_restores_first", |run| {
        assert_eq!(unsafe { ffxu_request_save_pack(run.g) }, 1);
        let mut pack = vec![0u8; 0x6900];
        let mut said = vec![0; 4096];
        run.wait("pack", || unsafe {
            ffxu_take_save_pack(run.g, pack.as_mut_ptr(), 0x6900, said.as_mut_ptr(), 4096) == 1
        });
        let load = || {
            let asked = run.updates();
            assert_eq!(unsafe { ffxu_request_load_pack(run.g, pack.as_ptr(), 0x6900, 0) }, 1, "{}", run.error());
            asked
        };
        let loaded = |asked| {
            run.field(BESAID, asked + 30);
            run.wait("load answer", || unsafe { ffxu_take_save_load(run.g, said.as_ptr().cast_mut(), 4096) == 1 });
            run.block()
        };
        // What this load gives without a borrow (the game sets the names itself).
        let alone = loaded(load());
        run.borrowed();
        let asked = load();
        assert_own(&run.restored(), "load");
        let now = loaded(asked);
        for part in [0x3d0c..0x3d10, 0x3d48..0x3d4c, 0x3ecc..0x4200, 0x55cc..0x6034, NAMES] {
            assert_eq!(differences(&now[part.clone()], &alone[part.clone()]), [""; 0], "{part:#x?}");
        }
    });
}

#[test]
fn a_developer_save_ends_the_borrow() {
    in_child("a_developer_save_ends_the_borrow", |run| {
        run.borrowed();
        assert_eq!(unsafe { ffxu_request_devsave(run.g, 11) }, 1);
        assert_eq!(run.restored()["exit"], "devsave");
    });
}

#[test]
fn the_way_to_the_title_restores() {
    in_child("the_way_to_the_title_restores", |run| {
        run.borrowed();
        assert_eq!(unsafe { ffxu_request_title(run.g) }, 1);
        assert_own(&run.restored(), "title");
        run.wait("title", || run.state()["map"] == 0x17);
    });
}

#[test]
fn a_stopped_game_holds_nothing() {
    in_child("a_stopped_game_holds_nothing", |run| {
        run.borrowed();
        run.fight();
        let state = || unsafe { ffxu_save_borrow_state(std::ptr::null_mut()) };
        assert_eq!(state(), 1);
        assert_eq!(unsafe { ffxu_stop(run.g, 10.0) }, 1);
        run.stopped.set(true);
        assert_eq!(state(), 0);
    });
}

const GRID_RUNNING: u32 = 0x01a8_5f70;
/// The sphere grid's part of the block: two bytes a node (kind, who activated it).
const GRID_NODES: usize = 0x21ec;
const NODES: std::ops::Range<usize> = GRID_NODES..GRID_NODES + 0x800;

impl Run {
    fn word(&self, addr: u32) -> u32 {
        u32_at(&self.read(addr, 4), 0)
    }

    /// One press of `scan`, held for a few updates.
    fn tap(&self, scan: i64) {
        unsafe { ffxu_set_focus(self.g, 1) };
        let from = self.updates();
        unsafe { ffxu_scan_input(self.g, scan, 1) };
        self.wait("key held", || self.updates() >= from + 3);
        unsafe { ffxu_scan_input(self.g, scan, 0) };
        self.wait("key released", || self.updates() >= from + 20);
    }

    /// Presses the keys of `round` in turn until `done`.
    fn press_until(&self, what: &str, round: &[i64], done: impl Fn() -> bool) {
        for &scan in round.iter().cycle().take(60) {
            if done() {
                return;
            }
            self.tap(scan);
        }
        panic!("{what}: {}", self.place());
    }

    /// Triangle, down to the Sphere Grid's row (menu id 3), Confirm.
    fn open_grid(&self) {
        self.tap(0x2f);
        self.wait("menu", || self.word(0x0184_08ec) != 0);
        self.press_until("the grid's row", &[0xd0], || {
            let row = self.word(0x0187_1548).min(15);
            self.word(0x0187_1568 + 8 * row) & 0xffff == 3
        });
        self.press_until("grid", &[0x1c], || self.word(GRID_RUNNING) == 1);
    }

    /// Borrows a host's block with 40 nodes activated otherwise; the player's own block.
    fn borrowed_nodes(&self) -> Vec<u8> {
        self.park(true);
        let own = self.block();
        let mut host = host_block(&own);
        for i in 300..340 {
            host[GRID_NODES + 2 * i + 1] ^= 0x7f;
        }
        assert_eq!(self.borrow(&host), "save borrow: the live block is the host's");
        self.events();
        self.park(false);
        own
    }

    /// The answer of a ticket call (grants and edits share the queue).
    fn ticket(&self, ticket: i64) -> serde_json::Value {
        assert!(ticket > 0, "{}", self.error());
        let mut said = String::new();
        self.wait("ticket", || {
            let mut bytes = vec![0; 65536];
            let n = unsafe { ffxu_grant_items_result(self.g, ticket, bytes.as_mut_ptr(), 65536) };
            assert_ne!(n, -1, "ticket {ticket}");
            said = unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy().into_owned();
            n > 0
        });
        serde_json::from_str(&said).unwrap()
    }
}

/// The grid screen works on a copy of the block's nodes and writes it into the live block when it closes.
#[test]
fn an_abort_in_the_sphere_grid_waits() {
    in_child("an_abort_in_the_sphere_grid_waits", |run| {
        let own = run.borrowed_nodes();
        run.open_grid();

        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_eq!(run.result("save abort"), "save abort: waits for the game to let go of the block");
        let asked = run.updates();
        run.wait("some updates", || run.updates() > asked + 60);
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1, "the guard stays on");
        assert_eq!(unsafe { ffxu_request_save_pack(run.g) }, 0);

        // Cancel, Confirm (quit), then Cancel out of the menu.
        run.press_until("grid closed", &[0x2d, 0x1c], || run.word(GRID_RUNNING) == 0);
        run.press_until("menu closed", &[0x2d], || run.word(0x0184_08ec) == 0);
        let mut all = Vec::new();
        run.wait("restored", || {
            all.extend(run.events());
            all.iter().any(|e| e["kind"] == "restored")
        });
        assert_own(all.iter().find(|e| e["kind"] == "restored").unwrap(), "abort");
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 0);
        assert_eq!(differences(&run.block()[NODES], &own[NODES]), [""; 0]);
    });
}

/// The title and a load do not wait for the grid: its quit handler does not run after them.
#[test]
fn the_title_from_the_sphere_grid_restores_at_once() {
    in_child("the_title_from_the_sphere_grid_restores_at_once", |run| {
        let own = run.borrowed_nodes();
        run.open_grid();
        assert_eq!(unsafe { ffxu_request_title(run.g) }, 1);
        assert_own(&run.restored(), "title");
        run.wait("title", || run.state()["map"] == 0x17);
        let there = run.updates();
        run.wait("the title settles", || run.updates() > there + 120);
        assert_eq!(differences(&run.block()[NODES], &own[NODES]), [""; 0]);
    });
}

#[test]
fn a_load_from_the_sphere_grid_restores_at_once() {
    in_child("a_load_from_the_sphere_grid_restores_at_once", |run| {
        assert_eq!(unsafe { ffxu_request_save_pack(run.g) }, 1);
        let mut pack = vec![0u8; 0x6900];
        let mut said = vec![0; 4096];
        run.wait("pack", || unsafe {
            ffxu_take_save_pack(run.g, pack.as_mut_ptr(), 0x6900, said.as_mut_ptr(), 4096) == 1
        });
        let own = run.borrowed_nodes();
        run.open_grid();
        assert_eq!(unsafe { ffxu_request_load_pack(run.g, pack.as_ptr(), 0x6900, 0) }, 1, "{}", run.error());
        assert_own(&run.restored(), "load");
        // The game keeps the room change waiting under the open grid (the frontend closes the menus before it asks
        // for a load), and the grid takes no input any more: its nodes never reach the block.
        for scan in [0x2d, 0x1c, 0x2d, 0x1c, 0x2d, 0x1c] {
            run.tap(scan);
        }
        assert_eq!(differences(&run.block()[NODES], &own[NODES]), [""; 0]);
    });
}

#[test]
fn a_second_borrow_in_another_room_keeps_the_place() {
    in_child("a_second_borrow_in_another_room_keeps_the_place", |run| {
        let own = run.borrowed();
        let asked = run.updates();
        assert_eq!(unsafe { ffxu_request_map_jump(run.g, 0x43, 0) }, 1, "{}", run.error());
        run.wait("map 67", || {
            let s = run.state();
            s["map"] == 0x43 && s["updates"].as_u64().is_some_and(|n| n > asked + 60)
        });
        run.field(0x43, asked + 60);
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1);
        assert_eq!(run.borrow(&host_block(&own)), "save borrow: the live block is the host's");
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_eq!(run.result("save abort"), "save abort: the player's own block is back");
        let e = run.restored();
        assert_eq!((&e["exit"], &e["room_changed"]), (&"abort".into(), &true.into()), "{e}");
        assert_eq!(run.block()[..2], [0x43, 0], "the block names the room the player is in");
    });
}

/// What every edit of the live block answers while it is borrowed.
const REFUSED: &str = "Not during a shared multiplayer battle.";

/// Every export that writes the live block and can be called without a player, each with a request that would change
/// it; `Err` is what the refusal said. **A new writer of the block gets a line here** (and a gate). Those that need a
/// self-check's command line refuse this process anyway: their gate is `game::Job::writes_save`'s.
type Writer = (&'static str, fn(&Run) -> Result<(), String>);
const WRITERS: [Writer; 15] = [
    ("save editor", |run| {
        let edit = CString::new(r#"{"op":"set_ronso_rage","cmd":12403,"unlocked":true}"#).unwrap();
        run.edit(unsafe { ffxu_save_editor_apply(run.g, edit.as_ptr()) })
    }),
    ("items", |run| run.edit(unsafe { ffxu_grant_items(run.g, [0x2000].as_ptr(), [7].as_ptr(), 1) })),
    ("AP", |run| run.edit(unsafe { ffxu_grant_ap(run.g, 1, 100) })),
    ("ability curator", |run| {
        let ability = CString::new(r#"{"op":"set_ability","chr":0,"cmd":12294,"learned":true}"#).unwrap();
        run.edit(unsafe { ffxu_ability_curator_apply(run.g, ability.as_ptr()) })
    }),
    ("primers", |run| run.edit(unsafe { ffxu_learn_primers(run.g, 0x3ff_ffff) })),
    ("airship", |run| run.edit(unsafe { ffxu_unlock_airship_destinations(run.g, 0x7f5) })),
    ("airship, cleared", |run| run.edit(unsafe { ffxu_dev_clear_airship_destinations(run.g) })),
    ("blitzball goals", |run| run.edit(unsafe { ffxu_set_blitz_goals(run.g, 1, 0, 9) })),
    ("rename", |run| {
        let mut said = vec![0; 512];
        let name = CString::new("Guest").unwrap();
        match unsafe { ffxu_char_rename_apply(run.g, 0, name.as_ptr(), said.as_mut_ptr(), 512) } {
            -1 => Err(unsafe { CStr::from_ptr(said.as_ptr()) }.to_str().unwrap().to_owned()),
            _ => Ok(()),
        }
    }),
    ("soundtrack", |run| match unsafe { ffxu_soundtrack_apply(run.g, 1) } {
        0 => Err(run.error()),
        _ => Ok(()),
    }),
    ("cloister", |run| {
        assert_eq!(unsafe { ffxu_cloister_start(run.g, 0) }, 1);
        let said = run.result("cloister");
        said.strip_prefix("err cloister skip refused: ").map_or(Ok(()), |why| Err(why.to_owned()))
    }),
    ("booster, items", |run| run.booster(0)),
    ("booster, abilities", |run| run.booster(1)),
    ("booster, gil", |run| run.booster(2)),
    ("battle party", |run| {
        match unsafe { ffxu_set_battle_party(run.g, [6u8, 5, 4, 3, 2, 1, 0, 0xff].as_ptr(), 8) } {
            0 => Err(run.error()),
            _ => {
                // Served at a frame's start: the next request's update has it.
                run.park(false);
                run.result("battle party updated");
                run.park(true);
                Ok(())
            }
        }
    }),
];

impl Run {
    /// The answer of a ticket call as a writer's.
    fn edit(&self, ticket: i64) -> Result<(), String> {
        let said = self.ticket(ticket);
        if said["ok"] == false { Err(said["error"].as_str().unwrap().to_owned()) } else { Ok(()) }
    }

    /// The Esc menu's boosters (0 every item, 1 every ability, 2 the most gil); the game is parked, as they need.
    fn booster(&self, action: i32) -> Result<(), String> {
        // The last request's update may still run: until the game is parked again this one is not even looked at.
        self.wait("parked", || unsafe { ffxu_is_paused(self.g) } == 1);
        let ticket = unsafe { ffxu_parameters_request(self.g, action) };
        if ticket == 0 {
            return Err(self.error());
        }
        self.wait("booster", || unsafe { ffxu_parameters_result(self.g, ticket) } != 0);
        if unsafe { ffxu_parameters_result(self.g, ticket) } > 0 { Ok(()) } else { Err("refused late".into()) }
    }
}

#[test]
fn every_writer_is_refused_while_borrowed() {
    in_child("every_writer_is_refused_while_borrowed", |run| {
        run.wait("boosters", || unsafe { ffxu_parameters_enabled(run.g) } == 1);
        run.borrowed();
        run.park(true);
        assert_eq!(run.events(), Vec::<serde_json::Value>::new());
        // One look at the whole block after each, so that a writer nobody thought of is named.
        let mut wrong = Vec::new();
        if unsafe { ffxu_parameters_enabled(run.g) } != 0 {
            wrong.push("the boosters' rows are not grey".to_owned());
        }
        for (name, ask) in WRITERS {
            let before = without_clock(&run.block());
            // Another error text first: the last writer's refusal must not pass for this one's.
            assert_eq!(unsafe { ffxu_request_save_borrow(run.g, std::ptr::null(), 0, 0) }, 0);
            let said = ask(run);
            if said != Err(REFUSED.to_owned()) {
                wrong.push(format!("{name}: {said:?}"));
            }
            let changed = differences(&without_clock(&run.block()), &before);
            if !changed.is_empty() {
                wrong.push(format!("{name} changed {changed:?}"));
            }
        }
        assert!(wrong.is_empty(), "{wrong:#?}");
        // Told to the player once, with the edits' text and not the saves'.
        let told: Vec<_> = run.events().into_iter().filter(|e| e["writer"] == "boosters (Esc menu)").collect();
        assert_eq!(told.len(), 1, "{told:?}");
        assert_eq!((&told[0]["kind"], &told[0]["text"]), (&"refused".into(), &REFUSED.into()));

        // The player's own block again: they work, whatever pack of the host's the game's buffer still holds.
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        run.restored();
        run.park(false);
        run.wait("boosters again", || unsafe { ffxu_parameters_enabled(run.g) } == 1);
        run.park(true);
        assert_eq!(run.booster(2), Ok(()));
        assert_eq!(u32_at(&run.block(), GIL), 999_999_999);
    });
}

/// The one writer that nobody calls: at every boundary the curator unlearns again what its list names.
#[test]
fn the_curators_list_waits_for_the_players_own_block() {
    in_child("the_curators_list_waits_for_the_players_own_block", |run| {
        // The curator reads the starting abilities from the game's archive, which a player always has open.
        let dir = CString::new(std::env::var("FFX_GAME_DIR").unwrap()).unwrap();
        let cache = Path::new(&std::env::var(DOCUMENTS).unwrap()).with_file_name("cache");
        let cache = CString::new(cache.to_str().unwrap()).unwrap();
        assert_eq!(unsafe { ffxu_classic_open(run.g, dir.as_ptr(), cache.as_ptr()) }, 1, "{}", run.error());
        // Every ability first, so that the list has something to unlearn in both blocks.
        run.wait("boosters", || unsafe { ffxu_parameters_enabled(run.g) } == 1);
        run.park(true);
        assert_eq!(run.booster(1), Ok(()));
        run.borrowed();
        let abilities = |b: &[u8]| (0..7).flat_map(|c| b[0x560a + 0x94 * c..0x5616 + 0x94 * c].to_vec()).collect::<Vec<_>>();
        let before = abilities(&run.block());
        // Lulu's magic, all of it: the curator leaves her starting spells and the last one of a list.
        let magic: Vec<u32> = (0x3040..0x3060).collect();
        let lulu = CString::new(serde_json::json!({"keep": [[], [], [], [], [], magic]}).to_string()).unwrap();
        assert_eq!(unsafe { ffxu_ability_curator_keep(run.g, lulu.as_ptr()) }, 32, "{}", run.error());
        let from = run.updates();
        run.wait("some updates", || run.updates() > from + 60);
        assert_eq!(unsafe { ffxu_save_borrow_state(run.g) }, 1);
        assert_eq!(differences(&abilities(&run.block()), &before), [""; 0]);
        assert_eq!(unsafe { ffxu_request_save_abort(run.g) }, 1);
        assert_own(&run.restored(), "abort");
        run.wait("unlearned in the player's own", || abilities(&run.block()) != before);
    });
}

/// The battle's reward record: who counts, the AP (+0x80), the gil (+0xcc), the items (+0xd0, +0xd4, +0xe4).
const REWARD: u32 = 0x0231_0ea0;

/// When a scene leaves the shared battle's gains behind.
#[derive(Clone, Copy, PartialEq)]
enum Moment {
    BeforeResults,
    Results,
}

impl Run {
    /// A save of the player's own, for a load.
    fn pack(&self) -> Vec<u8> {
        assert_eq!(unsafe { ffxu_request_save_pack(self.g) }, 1);
        let mut pack = vec![0u8; 0x6900];
        let mut said = vec![0; 4096];
        self.wait("pack", || unsafe {
            ffxu_take_save_pack(self.g, pack.as_mut_ptr(), 0x6900, said.as_mut_ptr(), 4096) == 1
        });
        pack
    }

    /// One update of the parked game.
    fn step(&self) {
        let from = self.updates();
        assert_eq!(unsafe { ffxu_step(self.g, 1) }, 1, "{}", self.error());
        self.wait("step", || self.updates() > from && unsafe { ffxu_is_paused(self.g) } == 1);
    }

    /// Borrows, fights, earns gil, AP and items, and stops the game at `moment`, parked. The window before the results
    /// is an update or so, so the game is stepped there.
    fn earned(&self, moment: Moment) {
        self.borrowed();
        self.fight();
        self.write(REWARD + 0x24, &[1]);
        self.write(REWARD + 0x80, &300u32.to_le_bytes());
        self.write(REWARD + 0xcc, &7777u32.to_le_bytes());
        self.write(REWARD + 0xd0, &[1]);
        self.write(REWARD + 0xd4, &0x2000u16.to_le_bytes());
        self.write(REWARD + 0xe4, &[5]);
        self.park(true);
        for n in 0..3000 {
            let battle = self.read(0x0112_a8e0, 1)[0];
            if battle == 1 && n % 30 == 0 {
                assert_eq!(unsafe { ffxu_request_battle_leave(self.g) }, 1);
            }
            let results = self.word(0x0184_08ec) & 0x20000 != 0;
            let there = match moment {
                Moment::Results => results,
                Moment::BeforeResults => battle == 0 && matches!(unsafe { ffxu_load_availability(self.g) }, 1 | 7),
            };
            if there {
                assert_eq!(results, moment == Moment::Results, "{}", self.place());
                assert_eq!(u32_at(&self.read(REWARD + 0xcc, 4), 0), 7777, "not paid yet");
                assert_eq!(unsafe { ffxu_save_borrow_state(self.g) }, 1);
                return;
            }
            self.step();
        }
        panic!("the moment never came: {}", self.place());
    }

    /// Lets the game run past the time of the results, with Confirm pressed: nothing of the shared battle was paid.
    fn brought_nothing(&self, own: &[u8]) {
        self.park(false);
        let from = self.updates();
        // Not free control: a Confirm too many talks to somebody.
        self.confirm_until("the results' time", || {
            self.updates() > from + 600
                && self.read(0x0112_a8e0, 1)[0] == 0
                && self.word(0x0184_08ec) & 0x20000 == 0
                && self.word(0x012f_bc38) == u32::MAX
        });
        let now = self.block();
        let tidus = 0x55cc + 0x14;
        assert_eq!(u32_at(&now, GIL), u32_at(own, GIL), "gil");
        assert_eq!(differences(&now[tidus..tidus + 8], &own[tidus..tidus + 8]), [""; 0], "Tidus's AP");
        assert_eq!(differences(&now[0x3ecc..0x41cc], &own[0x3ecc..0x41cc]), [""; 0], "items");
        self.no_reward();
    }

    /// The reward record is empty but for the numbers of its gear.
    fn no_reward(&self) {
        let mut left = self.read(REWARD, 0x1b0);
        left[0xee..0xfe].fill(0);
        assert_eq!(differences(&left, &[0; 0x1b0]), [""; 0], "the reward record");
    }

    fn load(&self, pack: &[u8]) {
        assert_eq!(unsafe { ffxu_request_load_pack(self.g, pack.as_ptr(), 0x6900, 0) }, 1, "{}", self.error());
    }
}

fn a_load_brings_nothing(run: &Run, moment: Moment) {
    let pack = run.pack();
    let own = run.block();
    run.earned(moment);
    run.load(&pack);
    assert_own(&run.restored(), "load");
    run.brought_nothing(&own);
}

#[test]
fn a_load_before_the_results_brings_nothing() {
    in_child("a_load_before_the_results_brings_nothing", |run| a_load_brings_nothing(run, Moment::BeforeResults));
}

/// The screen has its own count of the gil by then.
#[test]
fn a_load_under_the_results_brings_nothing() {
    in_child("a_load_under_the_results_brings_nothing", |run| a_load_brings_nothing(run, Moment::Results));
}

/// Not in the battle: a developer save there hangs the game, borrowed or not.
fn a_developer_save_brings_nothing(run: &Run, moment: Moment) {
    let own = run.block();
    run.earned(moment);
    assert_eq!(unsafe { ffxu_request_devsave(run.g, 7) }, 1);
    run.step();
    assert_eq!(run.restored()["exit"], "devsave");
    run.brought_nothing(&own);
}

#[test]
fn a_developer_save_before_the_results_brings_nothing() {
    in_child("a_developer_save_before_the_results_brings_nothing", |run| {
        a_developer_save_brings_nothing(run, Moment::BeforeResults);
    });
}

#[test]
fn a_developer_save_under_the_results_brings_nothing() {
    in_child("a_developer_save_under_the_results_brings_nothing", |run| {
        a_developer_save_brings_nothing(run, Moment::Results);
    });
}

#[test]
fn the_title_before_the_results_leaves_no_reward() {
    in_child("the_title_before_the_results_leaves_no_reward", |run| {
        let own = run.block();
        run.earned(Moment::BeforeResults);
        assert_eq!(unsafe { ffxu_request_title(run.g) }, 1);
        assert_own(&run.restored(), "title");
        run.no_reward();
        run.park(false);
        run.wait("title", || run.state()["map"] == 0x17);
        assert_eq!(u32_at(&run.block(), GIL), u32_at(&own, GIL));
        run.no_reward();
    });
}
