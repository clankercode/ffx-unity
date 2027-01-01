// SPDX-License-Identifier: MIT OR Apache-2.0

//! Live-game integration test for optional AP share:
//! 1. Verifies AP share defaults to disabled (`ffxu_ap_share() == 0`).
//! 2. Wins a Besaid battle (`devsave 11`, battle `3,0,0`) with AP share OFF and
//!    without swapping: reserve party members receive 0 AP.
//! 3. Enables AP share (`ffxu_set_ap_share(g, 1)`) and wins the same battle
//!    without swapping: every active and joined reserve party member receives
//!    AP, while unjoined characters still receive 0 AP.
//!
//! The game runs on the virtual clock (one tick an update) and is parked between
//! the test's looks at it: what a look finds still holds when the press it leads
//! to arrives, however slowly this thread or the game's runs.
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
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_request_results(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_save_availability(g: *mut Game) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_set_hidden(g: *mut Game, on: i32) -> i32;
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_battle_view(g: *mut Game, out: *mut Buf) -> i32;
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_set_ap_share(g: *mut Game, enabled: i32);
    fn ffxu_ap_share() -> i32;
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
        sleep(Duration::from_millis(1));
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Growth {
    next_ap: i32,
    ap: u32,
    slv: u8,
}

impl Growth {
    fn gained_over(self, before: Self) -> bool {
        self.slv > before.slv || (self.slv == before.slv && self.ap > before.ap)
    }
}

#[derive(Debug, Clone)]
struct View {
    in_battle: bool,
    battle_active: bool,
    active_party: Vec<u8>,
    reserve_party: Vec<u8>,
    has_monsters: bool,
    growth: Vec<Growth>,
}

fn view(g: *mut Game) -> View {
    let mut out = Buf {
        ptr: std::ptr::null(),
        len: 0,
    };
    assert_eq!(unsafe { ffxu_battle_view(g, &mut out) }, 1);
    let b = unsafe { std::slice::from_raw_parts(out.ptr, out.len as usize) }.to_vec();
    assert_eq!(&b[..4], b"FXBV");
    let u16_at = |o: usize| u16::from_le_bytes([b[o], b[o + 1]]);
    let u32_at = |o: usize| u32::from_le_bytes(b[o..o + 4].try_into().unwrap());
    let header = usize::from(u16_at(6));
    let count = usize::from(b[30]);
    let turns = usize::from(b[31]);
    let gear_rows = usize::from(u16_at(34));
    let size = usize::from(b[40]);
    let chars = usize::from(b[41]);
    let gear_row_size = usize::from(b[43]);
    let window_rows = usize::from(b[48]);
    let cells = usize::from(u16_at(64)) * usize::from(b[66]);
    let compare = if b[68] != 0 { usize::from(b[69]) } else { 0 };
    let reserve_count = usize::from(b[71]);
    let target_bytes = 4 * (usize::from(b[72]) + usize::from(b[73]));

    let mut active_party = Vec::new();
    let mut has_monsters = false;
    for i in 0..count {
        let r = &b[header + i * size..][..size];
        let idx = r[0];
        if idx < 8 {
            active_party.push(idx);
        } else if idx >= 20 {
            has_monsters = true;
        }
    }

    let g_at = header + count * size + 8 * turns;
    let growth = (0..chars)
        .map(|c| {
            let o = g_at + 12 * c;
            Growth {
                next_ap: u32_at(o).cast_signed(),
                ap: u32_at(o + 4),
                slv: b[o + 8],
            }
        })
        .collect();

    let mut reserve_at = g_at
        + 12 * chars
        + 4 * window_rows
        + gear_rows * gear_row_size
        + cells
        + compare
        + target_bytes;
    let mut reserve_party = Vec::new();
    for _ in 0..reserve_count {
        assert!(reserve_at + 24 <= b.len());
        reserve_party.push(b[reserve_at]);
        let statuses = usize::from(b[reserve_at + 6]);
        reserve_at += 24;
        for _ in 0..statuses {
            assert!(reserve_at < b.len());
            let n = usize::from(b[reserve_at]);
            reserve_at += 1 + n;
        }
    }

    View {
        in_battle: b[12] != 0,
        battle_active: (b[75] & 2) != 0,
        active_party,
        reserve_party,
        has_monsters,
        growth,
    }
}

/// Runs the parked game for `updates` updates.
fn step(g: *mut Game, updates: u32) {
    let from = unsafe { ffxu_snapshot_update(g) };
    assert_eq!(unsafe { ffxu_step(g, updates) }, 1);
    wait_for(g, 60, "step", || unsafe {
        ffxu_snapshot_update(g) >= from + i64::from(updates) && ffxu_is_paused(g) == 1
    });
}

/// Steps the parked game until `ready`, for at most `updates` updates: a bound in the game's own time.
fn step_until(g: *mut Game, updates: u32, what: &str, mut ready: impl FnMut() -> bool) {
    let end = unsafe { ffxu_snapshot_update(g) } + i64::from(updates);
    while unsafe { ffxu_snapshot_update(g) } < end {
        if ready() {
            return;
        }
        step(g, 4);
    }
    panic!("{what}: not after {updates} updates: {}", text(g, ffxu_state));
}

/// Whether the battle's results screen is up and still has something to confirm: its bit of `g_TkMenuMainActiveMask`,
/// and a state (`g_BtlEnd_State`, which `TkBtlEndCtrl` steps) before its last fade (0x1b, 0x2b) and its end (6 to 8).
/// It needs no Confirm from there on, and one pressed in its last updates is still down when the player has control.
fn results_take_confirm(g: *mut Game) -> bool {
    let word = |addr| {
        let mut b = [0u8; 4];
        assert_eq!(unsafe { ffxu_eval_read(g, addr, b.as_mut_ptr(), 4) }, 4);
        u32::from_le_bytes(b)
    };
    word(0x0184_08ec) & 0x20000 != 0 && !matches!(word(0x0186_9f08), 0x1b | 0x2b | 6..=8)
}

fn fight_besaid_battle(g: *mut Game, label: &str) -> (Vec<u8>, Vec<u8>, Vec<Growth>, Vec<Growth>) {
    let before = view(g).growth;
    assert_eq!(before.len(), 18);
    assert_eq!(unsafe { ffxu_request_battle(g, 3, 0, 0) }, 1);
    step_until(g, 3000, &format!("{label}: enter battle"), || {
        let v = view(g);
        v.in_battle && v.battle_active && v.has_monsters && !v.active_party.is_empty()
    });
    let started = view(g);
    let active = started.active_party.clone();
    let reserve = started.reserve_party.clone();
    eprintln!("{label}: active={active:?} reserve={reserve:?}");
    assert!(
        !reserve.is_empty(),
        "{label}: expected reserve party members on devsave 11, got active={active:?} reserve={reserve:?}"
    );

    // Confirm through the attacks and the results screen until the player has control in the field again, pressed only
    // where one of the two takes it. Developer save 11 stands at a save sphere: a Confirm that arrives once the player
    // has control opens the save screen, and the presses after it keep the game there (release 294, whose test looked,
    // then pressed while the game ran on).
    let mut pressed = 0;
    step_until(g, 12_000, &format!("{label}: battle and results screen"), || {
        let in_battle = view(g).in_battle;
        if !in_battle && unsafe { ffxu_save_availability(g) } == 1 {
            let now = unsafe { ffxu_snapshot_update(g) };
            eprintln!("{label}: control at update {now}, {} after the last press", now - pressed);
            return true;
        }
        if in_battle || results_take_confirm(g) {
            unsafe { ffxu_scan_input(g, 0x1c, 1) };
            step(g, 2);
            unsafe { ffxu_scan_input(g, 0x1c, 0) };
            step(g, 2);
            pressed = unsafe { ffxu_snapshot_update(g) };
        }
        false
    });
    step(g, 5);
    let after = view(g).growth;
    (active, reserve, before, after)
}

#[test]
fn ap_share_gives_reserve_and_active_party_ap_only_when_enabled() {
    let Some(dir) = ffx_import::test_support::game_dir(
        "ap_share::ap_share_gives_reserve_and_active_party_ap_only_when_enabled",
    ) else {
        return;
    };
    let dir = dir.to_str().unwrap().to_owned();
    assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    assert_eq!(unsafe { ffxu_ap_share() }, 0, "AP share must default to off");

    let root = Path::new(env!("CARGO_MANIFEST_DIR"))
        .parent()
        .unwrap()
        .parent()
        .unwrap();
    let scratch = root
        .join(".scratch/native")
        .join(format!("ap-share-{}", std::process::id()));
    let docs = scratch.join("documents");
    let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
    std::fs::create_dir_all(&ini).unwrap();
    std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
    std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();

    let dir_c = CString::new(dir).unwrap();
    let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
    let mut error = [0; 512];
    // This binary's one test: no other thread reads the environment yet.
    unsafe {
        std::env::set_var("FFXU_VIRTUAL_CLOCK", "1");
        ffxu_enable_dev_eval();
    }
    let _slot = ffx_import::test_support::game_slot();
    let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
    assert!(
        !g.is_null(),
        "{}",
        unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy()
    );
    struct Cleanup(*mut Game, std::path::PathBuf);
    impl Drop for Cleanup {
        fn drop(&mut self) {
            unsafe {
                ffxu_set_ap_share(std::ptr::null_mut(), 0);
                ffxu_stop(self.0, 10.0);
            }
            let _ = std::fs::remove_dir_all(&self.1);
        }
    }
    let guard = Cleanup(g, scratch.clone());

    let state = || -> serde_json::Value { serde_json::from_str(&text(g, ffxu_state)).unwrap() };
    wait_for(g, 60, "boot", || {
        state()["event_frame"].as_u64().is_some_and(|n| n > 5)
            && unsafe { ffxu_snapshot_update(g) } > 30
    });
    unsafe { ffxu_set_focus(g, 1) };
    assert_eq!(unsafe { ffxu_set_hidden(g, 1) }, 1);
    // devsave 11 (Besaid falls): 5 joined party members (3 active + 2 reserve) and 3 unjoined (Auron, Rikku, Seymour).
    assert_eq!(unsafe { ffxu_request_devsave(g, 11) }, 1);
    // Lane B468: the answer comes before the move. `story` is the save block's, so it names
    // the new place in the update that answers, while the event frame still counts the
    // title's (see `landed` in the library's tests). `updates` is read after the request, plus
    // one: never on a read from before it.
    let asked = state()["updates"].as_u64().unwrap();
    wait_for(g, 60, "devsave 11", || {
        let s = state();
        s["story"].as_u64().is_some_and(|st| st > 100)
            && s["updates"].as_u64().is_some_and(|n| n > asked + 1)
            && s["event_frame"].as_u64().is_some_and(|n| n > 45)
            && unsafe { ffxu_save_availability(g) } == 1
    });
    let _ = text(g, ffxu_request_results);
    // Parked from here on: only `step` runs the game.
    assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
    wait_for(g, 60, "park", || unsafe { ffxu_is_paused(g) } == 1);

    // 1. Vanilla (AP share OFF): reserve party members get 0 AP.
    let (active_off, reserve_off, before_off, after_off) = fight_besaid_battle(g, "ap-share OFF");
    assert!(
        active_off.iter().any(|&c| after_off[usize::from(c)].gained_over(before_off[usize::from(c)])),
        "at least one active party member should gain AP with AP share off"
    );
    for &r in &reserve_off {
        let i = usize::from(r);
        assert_eq!(
            after_off[i], before_off[i],
            "reserve member {r} must gain 0 AP while AP share is off"
        );
    }

    // 2. AP share ON: every active AND joined reserve party member gets AP; unjoined members stay at 0 gain.
    unsafe { ffxu_set_ap_share(g, 1) };
    assert_eq!(unsafe { ffxu_ap_share() }, 1);

    let (active_on, reserve_on, before_on, after_on) = fight_besaid_battle(g, "ap-share ON");
    for &c in active_on.iter().chain(reserve_on.iter()) {
        let i = usize::from(c);
        assert!(
            after_on[i].gained_over(before_on[i]),
            "party member {c} must gain AP with AP share on (before={:?}, after={:?})",
            before_on[i],
            after_on[i]
        );
    }
    for c in 0u8..8 {
        if !active_on.contains(&c) && !reserve_on.contains(&c) {
            let i = usize::from(c);
            assert_eq!(
                after_on[i], before_on[i],
                "unjoined character {c} must NOT gain AP with AP share on"
            );
        }
    }

    unsafe { ffxu_set_ap_share(g, 0) };
    assert_eq!(unsafe { ffxu_ap_share() }, 0);
    assert_eq!(unsafe { ffxu_stop(g, 10.0) }, 1);
    std::mem::forget(guard);
    std::fs::remove_dir_all(scratch).unwrap();
}
