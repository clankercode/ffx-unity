// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-overdrive, mod API 64).

//! The Overdrive sync (`src/overdrive_sync.rs`) on the real game, on ffx-host's virtual clock, parked and stepped one
//! update at a time. One game per process, so each test runs its own binary again as the child that plays. Skipped
//! without `FFX_GAME_DIR`.
//!
//! An "owner" plays a mini-game with real key presses. A "watcher" plays the same battle, is held in the same
//! Overdrive, presses keys that must do nothing, and gets the owner's result: from there on both battles must be the
//! same, turn by turn (the battle tap's state hash).

use std::collections::BTreeMap;
use std::ffi::{CStr, CString, c_char};
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError};
use std::thread::sleep;
use std::time::{Duration, Instant};

use serde_json::{Value, json};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

/// `ffxu_overdrive_event` (native/include/ffx_unity_core.h).
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq)]
struct Event {
    id: u64,
    kind: u32,
    battle: u32,
    update: u32,
    chr: u32,
    seq: i32,
    remote: u32,
    from: u32,
    count: i32,
    x: f32,
    y: f32,
    symbols: [u8; 12],
    brnd: [u32; 68],
    reserved: u32,
}
const OPEN: u32 = 1;
const RESULT: u32 = 2;
const FROM_PLAYER: u32 = 1;
const FROM_OWNER: u32 = 2;
const FROM_TIMEOUT: u32 = 3;
const FROM_RELEASE: u32 = 4;

/// `ffxu_overdrive_state`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct Sync {
    armed: u32,
    running: u32,
    battle: u32,
    role: u32,
    local_actors: u32,
    timeout_ms: u32,
    chr: i32,
    seq: i32,
    remote: u32,
    open_ms: u32,
    queued: u32,
    events: u32,
}

/// `ffxu_battle_event`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct BattleEvent {
    seq: u64,
    kind: u32,
    battle: u32,
    update: u32,
    turn: u32,
    a: u32,
    b: u32,
    c: u32,
    reserved: u32,
}
const TURN: u32 = 2;

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_start(dir: *const c_char, documents: *const c_char, error: *mut c_char, cap: u32) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_set_battle_party(g: *mut Game, party: *const u8, len: u32) -> i32;
    fn ffxu_selfcheck_full_gauge(g: *mut Game, actor: u32) -> i32;
    fn ffxu_selfcheck_unlock_wakka_reels(g: *mut Game) -> i32;
    fn ffxu_request_battle_leave(g: *mut Game) -> i32;
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_hidden(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_battle_sync_arm(g: *mut Game, on: i32, rules: u32) -> i32;
    fn ffxu_battle_sync_events(g: *mut Game, after: u64, out: *mut BattleEvent, max: u32, lost: *mut u64) -> i32;
    fn ffxu_overdrive_sync_arm(g: *mut Game, on: i32, timeout_ms: u32) -> i32;
    fn ffxu_overdrive_sync_set_local_actors(g: *mut Game, mask: u32) -> i32;
    fn ffxu_overdrive_sync_heartbeat(g: *mut Game) -> i32;
    fn ffxu_overdrive_sync_status(g: *mut Game, out: *mut Sync) -> i32;
    fn ffxu_overdrive_sync_events(g: *mut Game, after: u64, out: *mut Event, max: u32, lost: *mut u64) -> i32;
    fn ffxu_overdrive_sync_inject_limit(
        g: *mut Game, battle: u32, chr: u32, seq: i32, count: i32, x: f32, y: f32,
    ) -> i32;
    fn ffxu_overdrive_sync_inject_reel(
        g: *mut Game, battle: u32, chr: u32, seq: i32, symbols: *const u8, time: f32, start: f32, brnd: *const u32,
    ) -> i32;
}

/// Which child this process is: `kind=chr=reels=folder`.
const CHILD: &str = "FFXU_OVERDRIVE_SYNC_CHILD";
const CHR_TOP: u32 = 0x0113_34d4;
const BATTLE_STATUS: u32 = 0x0112_a8e0;
/// The actor whose command window is open (`i16`), the windows open, how deep in them (`i8`).
const WINDOW_CHR: u32 = 0x023c_c088;
const WINDOW_OPEN: u32 = 0x023c_c08c;
const DEPTH: u32 = 0x023c_c092;
const LIMIT_TIMER_FRAMES: u32 = 0x0133_f788;

const TIDUS: u32 = 0;
const AURON: u32 = 2;
const WAKKA: u32 = 4;
const LULU: u32 = 5;
/// Which of Wakka's reels (his command less 0x3074): each writes its symbols to a spin of its own.
const ELEMENT: u32 = 0;
const ATTACK: u32 = 1;
/// The level the test plays Lulu's turns to. Not as far as the time allows: played like that, the last turn sometimes
/// counted and sometimes did not (5 or 6 hits), with the sync off too.
const FURY: u8 = 4;

const CONFIRM: i64 = 0x1c;
const LEFT: i64 = 0xcb;
const RIGHT: i64 = 0xcd;

/// Where each character's Overdrive is played (docs/formats/overdrive.md, "How this was checked"), against foes that
/// outlive it: a hit and a miss must leave two different battles.
fn stage(chr: u32) -> (i64, u64, [i64; 3], [u8; 8]) {
    let party = |a, b, c| [a, b, c, 0xff, 0xff, 0xff, 0xff, 0xff];
    match chr {
        TIDUS => (12, 0, [34, 0, 0], party(0, 2, 1)),
        AURON => (12, 0, [34, 0, 0], party(2, 0, 1)),
        WAKKA => (7, 0x46, [6, 0, 0], party(4, 0, 1)),
        LULU => (12, 0, [31, 0, 3], party(5, 0, 1)),
        _ => panic!("{chr}"),
    }
}

/// The character's window's state word, 0 when closed; the reels' switch for Wakka.
fn window(chr: u32) -> u32 {
    match chr {
        TIDUS => 0x0133_d734,
        AURON => 0x0133_d6f4,
        LULU => 0x0133_d708,
        _ => 0x0133_c93f,
    }
}

/// The game under test, parked.
struct Play {
    g: *mut Game,
    /// The reels Wakka chooses.
    reels: u32,
    _slot: ffx_import::test_support::GameSlot,
}

impl Play {
    fn state(&self) -> Value {
        let mut bytes = vec![0; 16384];
        let len = unsafe { ffxu_state(self.g, bytes.as_mut_ptr(), 16384) };
        assert!((0..16384).contains(&len));
        serde_json::from_str(&unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy()).unwrap()
    }

    fn update(&self) -> i64 {
        unsafe { ffxu_snapshot_update(self.g) }
    }

    fn wait(&self, seconds: u64, what: &str, mut ready: impl FnMut() -> bool) {
        let deadline = Instant::now() + Duration::from_secs(seconds);
        while !ready() {
            assert_eq!(unsafe { ffxu_is_running(self.g) }, 1, "{what}: {}", self.state());
            assert!(Instant::now() < deadline, "{what}: {}", self.state());
            sleep(Duration::from_micros(200));
        }
    }

    /// One update, parked before and after.
    fn step(&self) {
        assert_eq!(unsafe { ffxu_overdrive_sync_heartbeat(self.g) }, 1);
        let from = self.update();
        assert_eq!(unsafe { ffxu_step(self.g, 1) }, 1);
        self.wait(20, "step", || unsafe { ffxu_is_paused(self.g) } == 1 && self.update() > from);
    }

    fn steps(&self, n: u32) {
        (0..n).for_each(|_| self.step());
    }

    fn step_until(&self, limit: u32, what: &str, mut ready: impl FnMut() -> bool) {
        for _ in 0..limit {
            if ready() {
                return;
            }
            self.step();
        }
        assert!(ready(), "{what} not after {limit} updates: {:?} {}", self.sync(), self.state());
    }

    fn memory<const N: usize>(&self, addr: u32) -> [u8; N] {
        let mut out = [0u8; N];
        assert_eq!(unsafe { ffxu_eval_read(self.g, addr, out.as_mut_ptr(), N as u32) } as usize, N, "{addr:#x}");
        out
    }

    fn word(&self, addr: u32) -> u32 {
        u32::from_le_bytes(self.memory(addr))
    }

    fn half(&self, addr: u32) -> i16 {
        i16::from_le_bytes(self.memory(addr))
    }

    fn window(&self, chr: u32) -> i16 {
        if chr == WAKKA { self.memory::<1>(window(chr))[0].into() } else { self.half(window(chr)) }
    }

    fn in_battle(&self) -> bool {
        self.memory::<1>(BATTLE_STATUS) != [0]
    }

    /// Whether the actor's effect waits for its window (`+0xd24`).
    fn waiting(&self, chr: u32) -> bool {
        self.memory::<1>(self.word(CHR_TOP) + 0xf90 * chr + 0xd24) != [0]
    }

    fn sync(&self) -> Sync {
        let mut s = Sync::default();
        assert_eq!(unsafe { ffxu_overdrive_sync_status(self.g, &mut s) }, 1);
        s
    }

    fn told(&self) -> Vec<Event> {
        let mut out = [unsafe { std::mem::zeroed::<Event>() }; 32];
        let mut lost = 0;
        let n = unsafe { ffxu_overdrive_sync_events(self.g, 0, out.as_mut_ptr(), 32, &mut lost) };
        assert_eq!(lost, 0);
        out[..usize::try_from(n).unwrap()].to_vec()
    }

    /// The accepted turns so far: actor and state hash.
    fn turns(&self) -> Vec<(u32, u32)> {
        let mut out = vec![BattleEvent::default(); 1024];
        let mut lost = 0;
        let n = unsafe { ffxu_battle_sync_events(self.g, 0, out.as_mut_ptr(), 1024, &mut lost) };
        out.truncate(usize::try_from(n).unwrap());
        out.iter().filter(|e| e.kind == TURN).map(|e| (e.a, e.b)).collect()
    }

    fn tap(&self, scan: i64) {
        unsafe { ffxu_scan_input(self.g, scan, 1) };
        self.steps(2);
        unsafe { ffxu_scan_input(self.g, scan, 0) };
        self.steps(2);
    }

    /// The game booted in `scratch`, parked in the room where `chr`'s Overdrive is played.
    fn boot(scratch: &Path, chr: u32, reels: u32) -> Self {
        let (save, map, ..) = stage(chr);
        let dir = std::env::var("FFX_GAME_DIR").unwrap();
        let docs = scratch.join("documents");
        let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
        std::fs::create_dir_all(&ini).unwrap();
        std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
        std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
        let dir_c = CString::new(dir).unwrap();
        let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
        let mut error = [0; 512];
        unsafe { ffxu_enable_dev_eval() };
        let slot = ffx_import::test_support::game_slot();
        let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
        assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
        let p = Self { g, reels, _slot: slot };
        unsafe { ffxu_set_focus(g, 1) };
        p.wait(120, "boot", || p.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && p.update() > 30);
        assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
        p.wait(20, "park", || unsafe { ffxu_is_paused(g) } == 1);
        assert_eq!(unsafe { ffxu_set_fast(g, 1) }, 1);
        assert_eq!(unsafe { ffxu_set_hidden(g, 1) }, 1);
        let asked = p.state()["updates"].as_u64().unwrap();
        let before = p.state()["map"].as_u64();
        assert_eq!(unsafe { ffxu_request_devsave(g, save) }, 1);
        p.step_until(4000, "the developer save", || {
            let s = p.state();
            (if map != 0 { s["map"] == map } else { s["map"].as_u64() != before })
                && s["updates"].as_u64().is_some_and(|n| n > asked + 1)
                && s["event_frame"].as_u64().is_some_and(|n| n > 45)
        });
        p.steps(30);
        if reels != ELEMENT {
            assert_eq!(unsafe { ffxu_selfcheck_unlock_wakka_reels(g) }, 1);
            p.steps(5);
        }
        assert_eq!(unsafe { ffxu_battle_sync_arm(g, 1, 0) }, 1);
        p
    }

    /// Into the battle and through its menus to `chr`'s first Overdrive: everybody else attacks.
    fn choose_overdrive(&self, chr: u32) {
        let (.., [field, group, formation], party) = stage(chr);
        assert_eq!(unsafe { ffxu_set_battle_party(self.g, party.as_ptr(), 8) }, 1);
        assert_eq!(unsafe { ffxu_request_battle(self.g, field, group, formation) }, 1);
        assert_eq!(unsafe { ffxu_selfcheck_full_gauge(self.g, chr) }, 1);
        self.step_until(3000, "the battle", || self.in_battle());
        let mut moved = self.reels == ELEMENT;
        for _ in 0..600 {
            if self.waiting(chr) || self.window(chr) != 0 {
                if chr == WAKKA {
                    let command = self.half(self.word(CHR_TOP) + 0xf90 * WAKKA + 0xf5c);
                    assert_eq!(command as u32, 0x3074 + self.reels, "the reels chosen");
                }
                return;
            }
            if self.word(WINDOW_OPEN) == 0 {
                self.step();
                continue;
            }
            let mine = i32::from(self.half(WINDOW_CHR)) == chr as i32;
            let depth = self.memory::<1>(DEPTH);
            self.steps(10);
            // the Slots list, once: Attack Reels stand right of Element Reels
            let list = mine && depth == [2] && !moved;
            moved |= list;
            self.tap(if mine && depth == [0] { LEFT } else if list { RIGHT } else { CONFIRM });
            self.steps(10);
        }
        panic!("no Overdrive: window {} {}", self.half(WINDOW_CHR), self.state());
    }

    /// Plays the mini-game as a player does, by keys alone.
    fn play(&self, chr: u32) {
        match chr {
            TIDUS => self.play_bar(),
            AURON => self.play_sequence(),
            LULU => {
                self.step_until(200, "the window", || self.window(chr) == 4);
                let level = || self.memory::<1>(0x0133_d71f)[0];
                for k in 0..200 {
                    if self.window(chr) != 4 || level() >= FURY {
                        break;
                    }
                    self.tap(if k % 2 == 0 { LEFT } else { RIGHT });
                }
                assert_eq!((self.window(chr), level()), (4, FURY), "Lulu's turns, with time left");
            }
            _ => {
                for _ in 0..200 {
                    if self.window(chr) == 0 {
                        break;
                    }
                    self.steps(12);
                    self.tap(CONFIRM);
                }
            }
        }
        self.step_until(900, "the mini-game's end", || {
            self.told().last().is_none_or(|e| e.kind == RESULT) && self.window(chr) == 0 && !self.waiting(chr)
        });
    }

    /// One press a round, as the marker comes to the zone; how early is learnt from the misses.
    fn play_bar(&self) {
        let at = |o: u32| i32::from(self.half(0x0133_d736 + o));
        self.step_until(200, "the bar", || self.window(TIDUS) == 4);
        for lead in [2, 3, 1, 4, 5, 0].into_iter().cycle() {
            loop {
                if self.window(TIDUS) != 4 {
                    return;
                }
                let next = at(0xc) + lead * at(0xe);
                if at(0xe) > 0 && (at(6)..=at(8)).contains(&next) {
                    break;
                }
                self.step();
            }
            self.tap(CONFIRM);
            self.steps(3);
        }
    }

    fn play_sequence(&self) {
        self.step_until(200, "the sequence", || self.window(AURON) == 4);
        for _ in 0..60 {
            if self.window(AURON) != 4 {
                return;
            }
            let done = self.half(0x0133_d6fc);
            let button = self.half(self.word(0x0133_d704) + 2 * done as u32) as u16;
            let key = match button {
                0x1000 => 0xc8, 0x2000 => 0xcd, 0x4000 => 0xd0, 0x8000 => 0xcb,
                0x0004 => 0x1f, 0x0008 => 0x20, 0x0001 => 0xc9, 0x0002 => 0xd1,
                0x0010 => 0x2f, 0x0020 => 0x2e, 0x0040 => 0x2d, 0x0080 => 0x2c,
                _ => panic!("button {button:#x}"),
            };
            unsafe { ffxu_scan_input(self.g, key, 1) };
            self.step();
            unsafe { ffxu_scan_input(self.g, key, 0) };
            for _ in 0..12 {
                self.step();
                if self.half(0x0133_d6fc) != done || self.window(AURON) != 4 {
                    break;
                }
            }
        }
    }

    /// The battle goes on after the Overdrive: two more turns, everybody attacking.
    fn play_on(&self) -> Vec<(u32, u32)> {
        let from = self.turns().len();
        for _ in 0..900 {
            if self.turns().len() >= from + 2 || !self.in_battle() {
                return self.turns();
            }
            if self.word(WINDOW_OPEN) == 0 {
                self.steps(5);
                continue;
            }
            self.steps(10);
            self.tap(CONFIRM);
            self.steps(10);
        }
        panic!("the battle stands still: {:?} {}", self.sync(), self.state());
    }

    /// Everything a peer could see of the actors that count: HP of the 31 slots.
    fn hp(&self) -> Vec<u32> {
        let top = self.word(CHR_TOP);
        (0..0x1f).map(|k| self.word(top + 0xf90 * k + 0x5d0)).collect()
    }

    fn stop(self) {
        assert_eq!(unsafe { ffxu_set_paused(self.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_stop(self.g, 10.0) }, 1);
    }
}

fn root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap().to_owned()
}

/// Runs `test` again as the child `kind` for `chr`. `input` is what a watcher is given; what it left is returned.
fn child(test: &str, kind: &str, chr: u32, input: &Value) -> Value {
    child_with(test, kind, chr, ELEMENT, input)
}

/// The same for a battle that more than one test looks at: it is played once, whoever asks first.
fn once(test: &str, kind: &str, chr: u32, reels: u32) -> Value {
    type Kept = Mutex<BTreeMap<String, Arc<OnceLock<Value>>>>;
    static KEPT: Kept = Mutex::new(BTreeMap::new());
    let name = format!("{kind} {chr} {reels}");
    let kept = KEPT.lock().unwrap_or_else(PoisonError::into_inner).entry(name).or_default().clone();
    kept.get_or_init(|| child_with(test, kind, chr, reels, &json!({}))).clone()
}

/// The same with `reels` for Wakka.
fn child_with(test: &str, kind: &str, chr: u32, reels: u32, input: &Value) -> Value {
    static NEXT_CHILD: AtomicU64 = AtomicU64::new(1);
    let seq = NEXT_CHILD.fetch_add(1, Ordering::Relaxed);
    let name = format!("overdrive-{kind}-{chr}-{reels}-{}-{seq}", std::process::id());
    let folder = root().join(".scratch/native").join(name);
    std::fs::create_dir_all(&folder).unwrap();
    std::fs::write(folder.join("in.json"), input.to_string()).unwrap();
    let status = Command::new(std::env::current_exe().unwrap())
        // the last argument lets the native library fill the gauge (`overdrive::self_check_running`); libtest takes it
        // for one more name
        .args(["--exact", "--nocapture", "--test-threads=1", "--", test, "--selftest-overdrive"])
        .env(CHILD, format!("{kind}={chr}={reels}={}", folder.display()))
        .env("FFXU_VIRTUAL_CLOCK", "1")
        .env_remove("FFXU_FAST_VERIFY")
        .env_remove("FFXU_BATTLE_TAP_RECORD")
        .status()
        .unwrap();
    assert!(status.success(), "{kind} {chr}: {status}");
    let out = std::fs::read_to_string(folder.join("out.json")).expect("the child ran");
    let _ = std::fs::remove_dir_all(folder);
    serde_json::from_str(&out).unwrap()
}

/// Whether this process is the child: it plays, and leaves what it saw.
fn as_child() -> bool {
    let Ok(v) = std::env::var(CHILD) else { return false };
    let parts: Vec<_> = v.splitn(4, '=').collect();
    let [kind, chr, reels, folder] = parts[..] else { panic!("{v}") };
    let folder = Path::new(folder);
    let input = serde_json::from_str(&std::fs::read_to_string(folder.join("in.json")).unwrap()).unwrap();
    let out = play(kind, chr.parse().unwrap(), reels.parse().unwrap(), &input, folder);
    std::fs::write(folder.join("out.json"), out.to_string()).unwrap();
    true
}

fn has_game(test: &str) -> bool {
    let there = ffx_import::test_support::game_dir(&format!("overdrive_sync::{test}")).is_some();
    if there {
        assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    }
    there
}

fn play(kind: &str, chr: u32, reels: u32, input: &Value, folder: &Path) -> Value {
    let p = Play::boot(folder, chr, reels);
    let arm = |timeout| assert_eq!(unsafe { ffxu_overdrive_sync_arm(p.g, 1, timeout) }, 1);
    match kind {
        "off" => {}
        "owner" => {
            arm(0);
            assert_eq!(unsafe { ffxu_overdrive_sync_set_local_actors(p.g, 1 << chr) }, 1);
        }
        "timeout" => arm(1000),
        // never by the clock: a loaded machine is slow
        _ => arm(600_000),
    }
    p.choose_overdrive(chr);
    let before = p.turns();
    if matches!(kind, "off" | "owner") {
        p.play(chr);
        let events = p.told();
        let turns = p.play_on();
        eprintln!("{kind} {chr}: {} events, turns {turns:x?} hp {:?}", events.len(), p.hp());
        let mut out = json!({ "before": before.len(), "turns": turns, "hp": p.hp() });
        if kind == "owner" {
            let [open, r] = events[..] else { panic!("{events:?}") };
            assert_eq!((open.kind, open.chr, open.seq, open.remote), (OPEN, chr, 1, 0));
            assert_eq!((r.kind, r.chr, r.seq, r.remote, r.from), (RESULT, chr, 1, 0, FROM_PLAYER));
            eprintln!("the owner's result: count {} x {} y {} symbols {:x?}", r.count, r.x, r.y, r.symbols);
            if chr == WAKKA {
                let ran: Vec<_> = (0..4).filter(|&k| r.symbols[3 * k] != 0xff).collect();
                assert_eq!(ran, [reels as usize], "the spin of these reels alone");
            }
            out["result"] = json!({
                "count": r.count, "x": r.x.to_bits(), "y": r.y.to_bits(), "symbols": r.symbols, "brnd": r.brnd.to_vec(),
            });
        } else {
            assert!(events.is_empty(), "off: {events:?}");
        }
        p.stop();
        return out;
    }

    // held: the keys that play it do nothing, and a watcher's for longer than the mini-game itself lasts
    p.steps(5);
    let s = p.sync();
    assert_eq!((s.running, s.chr, s.seq, s.remote), (1, chr as i32, 1, 1), "{s:?}");
    if kind != "timeout" {
        let whole = match chr {
            WAKKA if reels == ELEMENT => 200,
            WAKKA => 10,
            _ => 60,
        };
        for k in 0..if kind == "watcher" { whole } else { 10 } {
            p.tap([CONFIRM, LEFT, RIGHT][k % 3]);
            if chr == WAKKA {
                assert_eq!(p.window(chr), 1, "the reels stay up");
                assert_eq!(f32::from_bits(p.word(LIMIT_TIMER_FRAMES)), 0.0, "and their timer stands still");
            } else {
                assert!(p.waiting(chr) && p.window(chr) == 0, "held, with no window: {}", p.window(chr));
            }
        }
        assert_eq!((p.told().len(), p.turns().len()), (1, before.len()), "nothing moved on");
    }
    match kind {
        // what a peer may send, and no window gives: no time limit at all
        "zero" => assert_eq!(unsafe { ffxu_overdrive_sync_inject_limit(p.g, s.battle, chr, 1, 0, 0.0, 0.0) }, 1),
        "watcher" => {
            let r = &input["result"];
            let bits = |k: &str| f32::from_bits(r[k].as_u64().unwrap() as u32);
            let (x, y) = (bits("x"), bits("y"));
            let taken = if chr == WAKKA {
                let list = |k: &str| r[k].as_array().unwrap().iter().map(|v| v.as_u64().unwrap() as u32).collect();
                let (symbols, brnd): (Vec<u32>, Vec<u32>) = (list("symbols"), list("brnd"));
                let symbols: Vec<u8> = symbols.iter().map(|&v| v as u8).collect();
                let inject = |symbols: &[u8]| unsafe {
                    ffxu_overdrive_sync_inject_reel(p.g, s.battle, 4, 1, symbols.as_ptr(), x, y, brnd.as_ptr())
                };
                // the same for the next kind of reels: not what is up here
                let mut others = symbols.clone();
                others.rotate_right(3);
                assert_eq!(inject(&others), -1, "{others:x?}");
                p.steps(30);
                assert_eq!((p.window(chr), p.told().len()), (1, 1), "still held");
                inject(&symbols)
            } else {
                let count = r["count"].as_i64().unwrap() as i32;
                unsafe { ffxu_overdrive_sync_inject_limit(p.g, s.battle, chr, 1, count, x, y) }
            };
            assert_eq!(taken, 1, "the owner's real result: {r}");
        }
        "disarm" => assert_eq!(unsafe { ffxu_overdrive_sync_arm(p.g, 0, 0) }, 1),
        "timeout" => sleep(Duration::from_millis(1100)),
        "leave" => {
            // a load asks again until the battle is left
            for _ in 0..60 {
                if !p.in_battle() {
                    break;
                }
                assert_eq!(unsafe { ffxu_request_battle_leave(p.g) }, 1);
                p.steps(30);
            }
            assert!(!p.in_battle(), "never left: {:?} {}", p.sync(), p.state());
            let events: Vec<_> = p.told().iter().map(|e| (e.kind, e.from)).collect();
            eprintln!("left with {events:?}");
            p.stop();
            return json!({});
        }
        _ => panic!("{kind}"),
    }
    p.step_until(900, "the Overdrive going on", || !p.waiting(chr) && p.window(chr) == 0);
    p.step_until(300, "its result", || p.told().len() == 2);
    let events = p.told();
    let turns = p.play_on();
    eprintln!("{kind} {chr}: turns {turns:x?} hp {:?}", p.hp());
    let from = events.get(1).map(|e| (e.kind, e.chr, e.seq, e.remote, e.from, e.count));
    let out = json!({
        "before": before.len(), "turns": turns, "hp": p.hp(), "from": from.map(|f| f.4), "count": from.map(|f| f.5),
    });
    p.stop();
    out
}

/// The owner's battle and a watcher's: one battle, turn by turn.
fn one_battle(test: &str, chr: u32, reels: u32) {
    if as_child() || !has_game(test) {
        return;
    }
    let owner = once(test, "owner", chr, reels);
    let watcher = child_with(test, "watcher", chr, reels, &owner);
    let (before, turns) = (owner["before"].as_u64().unwrap() as usize, owner["turns"].as_array().unwrap());
    assert!(turns.len() > before, "turns after the Overdrive: {turns:?}");
    assert!(chr == WAKKA || owner["result"]["count"].as_i64().unwrap() > 0, "no miss: {owner}");
    assert_eq!(watcher["from"], FROM_OWNER);
    assert_eq!(watcher["count"], owner["result"]["count"]);
    assert_eq!((&watcher["turns"], &watcher["hp"]), (&owner["turns"], &owner["hp"]), "one battle");
}

/// For a window and for the reels, which are all the hooks there are (Bushido's and Fury's windows go through those of
/// Swordplay's): the owner's battle is the one without the sync, and with another result, a miss, it is another battle.
#[test]
fn an_owners_battle_is_the_games_and_a_miss_is_another() {
    const TEST: &str = "an_owners_battle_is_the_games_and_a_miss_is_another";
    if as_child() || !has_game(TEST) {
        return;
    }
    for chr in [TIDUS, WAKKA] {
        let play = |kind: &str| once(TEST, kind, chr, ELEMENT);
        let (owner, off, miss) = (play("owner"), play("off"), play("timeout"));
        assert_eq!((&owner["turns"], &owner["hp"]), (&off["turns"], &off["hp"]), "watching the owner changes nothing");
        assert_eq!(miss["from"], FROM_TIMEOUT);
        assert_ne!((&miss["turns"], &miss["hp"]), (&owner["turns"], &owner["hp"]), "another result is another battle");
    }
}

#[test]
fn a_watchers_battle_is_the_owners_with_swordplay() {
    one_battle("a_watchers_battle_is_the_owners_with_swordplay", TIDUS, ELEMENT);
}

#[test]
fn a_watchers_battle_is_the_owners_with_bushido() {
    one_battle("a_watchers_battle_is_the_owners_with_bushido", AURON, ELEMENT);
}

#[test]
fn a_watchers_battle_is_the_owners_with_fury() {
    one_battle("a_watchers_battle_is_the_owners_with_fury", LULU, ELEMENT);
}

#[test]
fn a_watchers_battle_is_the_owners_with_slots() {
    one_battle("a_watchers_battle_is_the_owners_with_slots", WAKKA, ELEMENT);
}

/// Attack Reels (0x3075), whose symbols are the second spin's: the first is 0xff.
#[test]
fn a_watchers_battle_is_the_owners_with_attack_reels() {
    one_battle("a_watchers_battle_is_the_owners_with_attack_reels", WAKKA, ATTACK);
}

/// The ways a hold ends without the owner's result, in the real game: the battle plays on. (A frontend that falls silent
/// for 10 s is disarmed, as one that asks for it is: that, and the seat that comes here, are in the module's unit tests.)
#[test]
fn a_held_overdrive_never_hangs_the_battle() {
    const TEST: &str = "a_held_overdrive_never_hangs_the_battle";
    if as_child() || !has_game(TEST) {
        return;
    }
    for (kind, from) in [("disarm", FROM_RELEASE), ("timeout", FROM_TIMEOUT)] {
        let out = once(TEST, kind, TIDUS, ELEMENT);
        assert_eq!((&out["from"], &out["count"]), (&json!(from), &json!(0)), "{kind}: a miss");
        assert!(out["turns"].as_array().unwrap().len() as u64 > out["before"].as_u64().unwrap(), "{kind}");
    }
    child(TEST, "leave", TIDUS, &json!({}));
    assert_eq!(child(TEST, "zero", TIDUS, &json!({}))["from"], FROM_OWNER);
}

/// The same for the reels, which stop by themselves on real symbols. (Let go by a disarm they are the player's own again:
/// that is in the module's unit tests, and "off" plays them.)
#[test]
fn held_reels_never_hang_the_battle() {
    const TEST: &str = "held_reels_never_hang_the_battle";
    if as_child() || !has_game(TEST) {
        return;
    }
    let out = once(TEST, "timeout", WAKKA, ELEMENT);
    assert_eq!(out["from"], FROM_TIMEOUT);
}
