// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B606, mp-battle-drive).

//! Driving a battle (`src/battle_sync/drive.rs`) on the real game: a battle recorded by the battle tap is started
//! again from the recording alone, by a game that stands elsewhere in its random streams, and must be the same
//! battle. Developer save 7, battle 6, one game per process, as `battle_sync_live.rs` (whose harness this is).
//! Skipped without `FFX_GAME_DIR`. A recording holds a save block: it stays in the run folder, and goes with it.

use std::collections::BTreeMap;
use std::ffi::{CStr, CString, c_char};
use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::{Arc, Mutex, OnceLock, PoisonError};
use std::thread::sleep;
use std::time::{Duration, Instant};

#[repr(C)]
struct Game {
    _private: [u8; 0],
}

/// `ffxu_battle_start` (native/include/ffx_unity_core.h).
#[repr(C)]
#[derive(Clone, Debug)]
struct Start {
    battle: u32,
    update: u32,
    scene: u32,
    first_strike: i32,
    encounter_a: u32,
    encounter_b: u32,
    rules: u32,
    seed_digest: u32,
    block_digest: u32,
    block_len: u32,
    brnd: [u32; 68],
    rnd: u32,
    rnd2: u32,
    rand_fixed: u32,
}

/// `ffxu_battle_sync_state`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct Status {
    armed: u32,
    running: u32,
    battle: u32,
    turn: u32,
    actor: u32,
    hash: u32,
    update: u32,
}

/// `ffxu_battle_event`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct Event {
    seq: u64,
    kind: u32,
    battle: u32,
    update: u32,
    turn: u32,
    a: u32,
    b: u32,
    c: u32,
    /// A menu point's number.
    point: u32,
}
/// `ffxu_fiend_move`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct FiendMove {
    id: u32,
    mp: u32,
    usable: u32,
    scope: u32,
    choices: u32,
    targets: [u32; 0x1c],
}

/// `ffxu_battle_command`.
#[repr(C)]
#[derive(Clone, Copy, Debug, PartialEq)]
struct Told {
    seq: u64,
    battle: u32,
    turn: u32,
    point: u32,
    actor: u32,
    gil: i32,
    from: u32,
    taken: u32,
    reserved: u32,
    block: [u8; 0x48],
}
/// (turn, actor, block, gil, the menu point's number)
type Chosen = (u32, u32, Vec<u8>, i32, u32);
/// `ffxu_battle_duel`.
#[repr(C)]
#[derive(Clone, Debug)]
struct Duel {
    team_a: [u8; 3],
    team_b: [u8; 3],
    given: u8,
    flags: u8,
    shared_b: [u8; 0x20],
    bag_b: [u8; 0x150],
    abilities: [[u8; 0x1c]; 7],
}

/// `ffxu_battle_duel_state`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct DuelState {
    stage: u32,
    result: u32,
    forfeit: u32,
    hidden: u32,
}

/// `ffxu_overdrive_state`.
#[repr(C)]
#[derive(Clone, Copy, Debug, Default, PartialEq)]
struct Limits {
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

/// `ffxu_overdrive_event`.
#[repr(C)]
#[derive(Clone, Copy, Debug)]
struct LimitEvent {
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

/// `ffxu_buf`.
#[repr(C)]
struct Buf {
    data: *const u8,
    len: u32,
}
const TURN: u32 = 2;
const MENU: u32 = 3;
const END: u32 = 4;
/// An END event's result.
const ABORTED: u32 = 4;
const READY: u32 = 6;
const BEGAN: u32 = 7;
const POINT: u32 = 8;
const COMMAND: u32 = 9;
const ABANDONED: u32 = 10;
const UNFIT: u32 = 11;
const LOCAL: u8 = 1;
const REMOTE: u8 = 2;
const HOST: u8 = 3;

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_write(g: *mut Game, addr: u32, data: *const u8, len: u32) -> i32;
    fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_start(dir: *const c_char, documents: *const c_char, error: *mut c_char, cap: u32) -> *mut Game;
    fn ffxu_stop(g: *mut Game, timeout: f64) -> i32;
    fn ffxu_is_running(g: *mut Game) -> i32;
    fn ffxu_state(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_snapshot_update(g: *mut Game) -> i64;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_hidden(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_battle_scene(g: *mut Game) -> u32;
    fn ffxu_battle_sync_arm(g: *mut Game, on: i32, rules: u32) -> i32;
    fn ffxu_battle_sync_start(g: *mut Game, out: *mut Start, block: *mut u8, cap: u32) -> i32;
    fn ffxu_battle_sync_status(g: *mut Game, out: *mut Status) -> i32;
    fn ffxu_battle_sync_drive_start(g: *mut Game, s: *const Start, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_battle_sync_go(g: *mut Game) -> i32;
    fn ffxu_battle_sync_drive_duel(g: *mut Game, s: *const Start, d: *const Duel, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_battle_sync_duel(g: *mut Game, out: *mut DuelState) -> i32;
    fn ffxu_battle_sync_duel_forfeit(g: *mut Game, who: u32) -> i32;
    fn ffxu_battle_sync_duel_facts(g: *mut Game, save: *mut u8, save_len: u32, tables: *mut u8, tables_len: u32) -> i32;
    fn ffxu_overdrive_sync_arm(g: *mut Game, on: i32, timeout_ms: u32) -> i32;
    fn ffxu_overdrive_sync_heartbeat(g: *mut Game) -> i32;
    fn ffxu_overdrive_sync_set_local_actors(g: *mut Game, mask: u32) -> i32;
    fn ffxu_overdrive_sync_status(g: *mut Game, out: *mut Limits) -> i32;
    fn ffxu_overdrive_sync_events(g: *mut Game, after: u64, out: *mut LimitEvent, max: u32, lost: *mut u64) -> i32;
    fn ffxu_overdrive_sync_inject_limit(g: *mut Game, battle: u32, chr: u32, seq: i32, count: i32, x: f32, y: f32) -> i32;
    fn ffxu_request_save_borrow(g: *mut Game, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_save_borrow_state(g: *mut Game) -> i32;
    fn ffxu_battle_sync_seats(g: *mut Game, owners: *const u8, count: u32) -> i32;
    fn ffxu_battle_sync_submit(g: *mut Game, battle: u32, turn: u32, actor: u32, point: u32, block: *const u8, len: u32, gil: i32) -> i32;
    fn ffxu_battle_sync_command(g: *mut Game, seq: u64, out: *mut Told) -> i32;
    fn ffxu_battle_view(g: *mut Game, out: *mut Buf) -> i32;
    fn ffxu_request_battle_leave(g: *mut Game) -> i32;
    fn ffxu_request_battle_force_end(g: *mut Game) -> i32;
    fn ffxu_request_title(g: *mut Game) -> i32;
    fn ffxu_request_map_jump(g: *mut Game, map: i32, entrance: i32) -> i32;
    fn ffxu_request_load_pack(g: *mut Game, bytes: *const u8, len: u32, book: i32) -> i32;
    fn ffxu_take_save_load(g: *mut Game, text: *mut c_char, cap: u32) -> i32;
    fn ffxu_request_save_pack(g: *mut Game) -> i32;
    fn ffxu_take_save_pack(g: *mut Game, bytes: *mut u8, cap: u32, about: *mut c_char, about_cap: u32) -> i32;
    fn ffxu_load_availability(g: *mut Game) -> i32;
    fn ffxu_request_results(g: *mut Game, buf: *mut c_char, cap: u32) -> i32;
    fn ffxu_battle_sync_hold(g: *mut Game, on: i32) -> i32;
    fn ffxu_battle_sync_begin(g: *mut Game, label: u32, first_strike: i32) -> i32;
    fn ffxu_battle_sync_enforce(g: *mut Game, on: i32) -> i32;
    fn ffxu_battle_sync_data_hash(g: *mut Game) -> u32;
    fn ffxu_battle_sync_fiend_moves(g: *mut Game, actor: u32, out: *mut FiendMove, cap: u32) -> i32;
    fn ffxu_request_save_abort(g: *mut Game) -> i32;
    fn ffxu_take_save_borrow_events(g: *mut Game, text: *mut c_char, cap: u32) -> i32;
    fn ffxu_set_speed(g: *mut Game, speed: f64) -> f64;
    fn ffxu_speed(g: *mut Game) -> f64;
    fn ffxu_speed_running(g: *mut Game) -> f64;
    fn ffxu_battle_sync_events(g: *mut Game, after: u64, out: *mut Event, max: u32, lost: *mut u64) -> i32;
}

/// Which child this process is: `kind=folder`.
const CHILD: &str = "FFXU_BATTLE_DRIVE_CHILD";
const SAVE_BLOCK: u32 = 0x0112_ca90;
const BLOCK: usize = 0x68c0;
const BRND: u32 = 0x0113_5ee0;
/// `g_BtlStatus` (u8).
const STATUS: u32 = 0x0112_a8e0;
/// `g_BtlExe`: the game was asked for a battle (2: by its label).
const REQUESTED: u32 = 0x0112_a8e2;
/// The game's auto-battle key and its flag (u32).
const F4: i64 = 0x3e;
const AUTO_BATTLE: u32 = 0x0133_d6e0;
/// The command window: the actor it is for, and the actors that have one open.
const WINDOW_OPEN: u32 = 0x023c_c08c;

/// The game under test, parked; or running freely, as a player's does ([`Play::run_free`]).
struct Play {
    g: *mut Game,
    free: std::cell::Cell<bool>,
    /// [`Play::events`] tells what came after this one.
    from: std::cell::Cell<u64>,
    _slot: ffx_import::test_support::GameSlot,
}

/// The children whose game draws as a player's does. The others run hidden, which draws nothing and costs a third less:
/// what is drawn has no say in a battle, and the same battle by one of these and by another game shows it.
const SHOWN: [&str; 2] = ["record-v1", "duel"];

impl Play {
    fn state(&self) -> serde_json::Value {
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

    /// One update, parked before and after; the next one of a game that runs freely.
    fn step(&self) {
        let from = self.update();
        if self.free.get() {
            return self.wait(60, "the next update", || self.update() > from);
        }
        assert_eq!(unsafe { ffxu_step(self.g, 1) }, 1);
        self.wait(20, "step", || unsafe { ffxu_is_paused(self.g) } == 1 && self.update() > from);
    }

    fn step_until(&self, limit: u32, what: &str, mut ready: impl FnMut() -> bool) {
        for _ in 0..limit {
            if ready() {
                return;
            }
            self.step();
        }
        assert!(ready(), "{what} not after {limit} updates: {}", self.state());
    }

    /// The game's memory at `addr`, read by the dev export and not by the tap.
    fn memory(&self, addr: u32, len: usize) -> Vec<u8> {
        let mut out = vec![0u8; len];
        for (k, part) in out.chunks_mut(4096).enumerate() {
            let n = unsafe { ffxu_eval_read(self.g, addr + 4096 * k as u32, part.as_mut_ptr(), part.len() as u32) };
            assert_eq!(n as usize, part.len(), "read {addr:#x}");
        }
        out
    }

    fn start(&self) -> Option<(Start, Vec<u8>)> {
        let mut start = std::mem::MaybeUninit::<Start>::zeroed();
        let mut block = vec![0u8; BLOCK];
        match unsafe { ffxu_battle_sync_start(self.g, start.as_mut_ptr(), block.as_mut_ptr(), BLOCK as u32) } {
            1 => Some((unsafe { start.assume_init() }, block)),
            0 => None,
            n => panic!("ffxu_battle_sync_start: {n}"),
        }
    }

    fn status(&self) -> Status {
        let mut s = Status::default();
        assert_eq!(unsafe { ffxu_battle_sync_status(self.g, &mut s) }, 1);
        s
    }

    /// Forgets the events so far: the next battle of the same game is looked at by itself.
    fn afresh(&self) {
        self.from.set(self.events().last().map_or(self.from.get(), |e| e.seq));
    }

    /// Every event since [`Play::afresh`], polled in small steps as the frontend does.
    fn events(&self) -> Vec<Event> {
        let (mut all, mut lost) = (Vec::new(), 0);
        loop {
            let after = all.last().map_or(self.from.get(), |e: &Event| e.seq);
            let mut out = [Event::default(); 5];
            let n = unsafe { ffxu_battle_sync_events(self.g, after, out.as_mut_ptr(), 5, &mut lost) };
            assert_eq!(lost, 0);
            all.extend_from_slice(&out[..usize::try_from(n).unwrap()]);
            if n < 5 {
                return all;
            }
        }
    }

    fn press(&self, scan: i64) {
        unsafe { ffxu_scan_input(self.g, scan, 1) };
        (0..3).for_each(|_| self.step());
        unsafe { ffxu_scan_input(self.g, scan, 0) };
        (0..3).for_each(|_| self.step());
    }

    fn auto_battle(&self) -> bool {
        self.memory(AUTO_BATTLE, 4) == [1, 0, 0, 0]
    }

    /// The game booted in `scratch`, parked in the room of developer save `save`.
    fn boot(scratch: &Path, save: i64) -> Self {
        let dir = std::env::var("FFX_GAME_DIR").unwrap();
        let docs = scratch.join("documents");
        let ini = docs.join("Square Enix/FINAL FANTASY X&X-2 HD Remaster");
        std::fs::create_dir_all(&ini).unwrap();
        std::fs::write(docs.join(".ffxu-sandbox"), "FFX Unity private documents v1\n").unwrap();
        std::fs::write(ini.join("GameSetting.ini"), "Language=en\r\n").unwrap();
        let dir_c = CString::new(dir).unwrap();
        let docs_c = CString::new(docs.to_str().unwrap()).unwrap();
        let mut error = [0; 512];
        let slot = ffx_import::test_support::game_slot();
        unsafe { ffxu_enable_dev_eval() };
        let g = unsafe { ffxu_start(dir_c.as_ptr(), docs_c.as_ptr(), error.as_mut_ptr(), 512) };
        assert!(!g.is_null(), "{}", unsafe { CStr::from_ptr(error.as_ptr()) }.to_string_lossy());
        let p = Self { g, free: false.into(), from: 0.into(), _slot: slot };
        unsafe { ffxu_set_focus(g, 1) };
        p.wait(120, "boot", || p.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && p.update() > 30);
        assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
        p.wait(20, "park", || unsafe { ffxu_is_paused(g) } == 1);
        assert_eq!(unsafe { ffxu_set_fast(g, 1) }, 1);
        let hidden = !as_child().is_some_and(|(kind, _)| SHOWN.contains(&&*kind));
        assert_eq!(unsafe { ffxu_set_hidden(g, hidden.into()) }, 1);
        p.go_to(save);
        p
    }

    /// Into the room of developer save `save`.
    fn go_to(&self, save: i64) {
        self.results();
        assert_eq!(unsafe { ffxu_request_devsave(self.g, save) }, 1);
        // lane B468: the answer comes before the move. The update that answers jumps, and only its end counts it.
        let (mut said, answer) = (String::new(), format!("developer save {save} map"));
        self.step_until(1200, "the developer save's answer", || {
            said += &self.results();
            said.contains(&answer)
        });
        let answered = self.state()["updates"].as_u64().unwrap();
        self.step_until(4000, "the developer save", || {
            let s = self.state();
            (save != 7 || s["map"] == 0x46)
                && s["updates"].as_u64().is_some_and(|n| n > answered)
                && s["event_frame"].as_u64().is_some_and(|n| n > 45)
        });
        (0..30).for_each(|_| self.step());
    }

    /// Into that room from wherever the game stands now, until the player has control there. The results of a battle that
    /// was left for a developer save stand over the next room, and hold it, until they are closed.
    fn back_to(&self, save: i64) {
        self.go_to(save);
        self.close_menus();
    }

    /// From here the game runs by itself at its own speed.
    fn run_free(&self) {
        assert_eq!(unsafe { ffxu_set_fast(self.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_set_paused(self.g, 0) }, 1);
        self.free.set(true);
    }

    /// Tells how fast the game ran since `update` at `at`.
    fn speed(&self, (update, at): (i64, Instant)) {
        let (n, s) = (self.update() - update, at.elapsed().as_secs_f64());
        eprintln!("{n} updates in {s:.1} s: {:.1} a second", n as f64 / s);
    }

    fn stop(self) {
        assert_eq!(unsafe { ffxu_set_paused(self.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_stop(self.g, 10.0) }, 1);
    }

    /// Stops in the middle of a battle that is recorded: nothing of it is recorded past this update.
    fn stop_here(self) {
        assert_eq!(unsafe { ffxu_battle_sync_arm(self.g, 0, 0) }, 1);
        self.stop();
    }
}

/// Runs `test` again as the child `kind` with its own folder; the folder it left its files in.
fn child_with(test: &str, kind: &str, name: &str, env: &[(&str, &Path)]) -> PathBuf {
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap();
    let folder = root.join(".scratch/native").join(format!("battle-drive-{name}-{}", std::process::id()));
    std::fs::create_dir_all(&folder).unwrap();
    // a `-real` child runs on the real clock, on the processors a `Load` keeps busy
    let real = kind.ends_with("-real");
    let exe = std::env::current_exe().unwrap();
    let mut command = Command::new(if real { Path::new("taskset") } else { &exe });
    if real {
        command.args(["-c", CPUS]).arg(&exe);
    }
    let status = command
        .args(["--exact", test, "--nocapture", "--test-threads=1"])
        .env(CHILD, format!("{kind}={}", folder.display()))
        .env("FFXU_VIRTUAL_CLOCK", if real { "0" } else { "1" })
        .env_remove("FFXU_FAST_VERIFY")
        .env_remove(RECORD)
        .envs(env.iter().copied())
        .status()
        .unwrap();
    assert!(status.success(), "{name}: {status}");
    folder
}

/// The child this process is, if it is one.
fn as_child() -> Option<(String, PathBuf)> {
    let v = std::env::var(CHILD).ok()?;
    let (kind, folder) = v.split_once('=').expect("kind=folder");
    Some((kind.to_owned(), folder.into()))
}

fn has_game(test: &str) -> bool {
    let there = ffx_import::test_support::game_dir(&format!("battle_sync_drive::{test}")).is_some();
    if there {
        assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    }
    there
}

/// A folder for recordings, which hold a save: this machine's run folder (`FFXU_XLEFT_DIR`) or the temporary
/// one, never the work tree. Gone with the test, passed or not.
struct Recordings(PathBuf);

impl Recordings {
    fn new(name: &str) -> Self {
        let base = std::env::var_os("FFXU_XLEFT_DIR").map_or_else(std::env::temp_dir, PathBuf::from);
        let dir = base.join(format!("battle-drive-{name}-{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        Self(dir)
    }
}

impl Drop for Recordings {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}


/// A recorded battle, read back from the tap's JSON lines.
struct Recorded {
    start: Start,
    block: Vec<u8>,
    /// (turn, actor, hash)
    turns: Vec<(u32, u32, u32)>,
    /// What the player chose.
    commands: Vec<Chosen>,
    /// It was played to its end, and not stopped after enough turns.
    ended: bool,
}

/// So many turns of save 7's battle 6 are two rounds of the party and two turns of the monster. Where the end of the battle
/// is not the point, this is enough of it.
const ENOUGH: usize = 7;

fn unhex(s: &serde_json::Value) -> Vec<u8> {
    let s = s.as_str().unwrap();
    (0..s.len() / 2).map(|k| u8::from_str_radix(&s[2 * k..2 * k + 2], 16).unwrap()).collect()
}

impl Recorded {
    fn read(path: &Path) -> Self {
        Self::parse(&std::fs::read_to_string(path).unwrap())
    }

    fn parse(text: &str) -> Self {
        let lines: Vec<serde_json::Value> = text.lines().map(|l| serde_json::from_str(l).unwrap()).collect();
        let s = &lines[0];
        assert_eq!(s["kind"], "start");
        let n = |v: &serde_json::Value| v.as_u64().unwrap() as u32;
        let seed = unhex(&s["seed"]);
        let word = |k: usize| u32::from_le_bytes(seed[4 * k..4 * k + 4].try_into().unwrap());
        let mut block = Vec::new();
        let packed = unhex(&s["block"]);
        std::io::Read::read_to_end(&mut flate2::read::DeflateDecoder::new(&packed[..]), &mut block).unwrap();
        assert_eq!(block.len(), BLOCK);
        let start = Start {
            battle: 0,
            update: 0,
            scene: n(&s["scene"]),
            first_strike: s["first_strike"].as_i64().unwrap() as i32,
            encounter_a: n(&s["encounter"][0]),
            encounter_b: n(&s["encounter"][1]),
            rules: n(&s["rules"]),
            seed_digest: 0,
            block_digest: 0,
            block_len: 0,
            brnd: std::array::from_fn(word),
            rnd: word(68),
            rnd2: word(69),
            rand_fixed: u32::from(u16::from_le_bytes([seed[280], seed[281]])),
        };
        let r_is_duel = start.rules & 0x20 != 0;
        let hash = |l: &serde_json::Value| u32::from_str_radix(l["hash"].as_str().unwrap(), 16).unwrap();
        let turns = lines.iter().filter(|l| l["kind"] == "turn").map(|l| (n(&l["turn"]), n(&l["actor"]), hash(l)));
        let commands = lines.iter().filter(|l| l["kind"] == "command").map(|l| {
            assert!(l["from"] == "menu" || r_is_duel, "{}", l["from"]);
            assert_eq!(l["taken"], true);
            (n(&l["turn"]), n(&l["actor"]), unhex(&l["block"]), l["gil"].as_i64().unwrap() as i32, n(&l["point"]))
        });
        // (a battle that nobody follows any more has the result 0)
        let ended = lines.iter().any(|l| l["kind"] == "end" && l["result"] != 0);
        Self { start, block, turns: turns.collect(), commands: commands.collect(), ended }
    }
}

impl Play {
    /// Asks for `r`'s battle, the player's own save borrowed first as every guest must (lane B611).
    fn drive(&self, r: &Recorded) -> i32 {
        assert_eq!(unsafe { ffxu_request_save_borrow(self.g, r.block.as_ptr(), BLOCK as u32, 0) }, 1);
        self.drive_unborrowed(r)
    }

    fn drive_unborrowed(&self, r: &Recorded) -> i32 {
        unsafe { ffxu_battle_sync_drive_start(self.g, &r.start, r.block.as_ptr(), BLOCK as u32, 0) }
    }

    fn turns(&self) -> Vec<(u32, u32, u32)> {
        self.events().iter().filter(|e| e.kind == TURN).map(|e| (e.turn, e.a, e.b)).collect()
    }

    /// The battle is over, or as far as `r` goes when that was stopped before its end.
    fn as_far_as(&self, r: &Recorded) -> bool {
        let s = self.status();
        s.running == 0 || !r.ended && s.turn as usize >= r.turns.len()
    }

    /// The turns so far are `r`'s first `most`, or all it has.
    fn same_turns(&self, r: &Recorded, most: usize) {
        let (turns, theirs) = (self.turns(), &r.turns[..most.min(r.turns.len())]);
        let same = turns.iter().zip(theirs).take_while(|(a, b)| a == b).count();
        for (a, b) in turns.iter().zip(theirs) {
            eprintln!("  turn {} actor {} hash {:08x} | {} {} {:08x}", a.0, a.1, a.2, b.0, b.1, b.2);
        }
        eprintln!("SAME: {} turns of {} recorded, driven {}, the first {same} equal", theirs.len(), r.turns.len(), turns.len());
        assert_eq!(turns, theirs);
    }

    fn f4_on(&self) {
        for _ in 0..3 {
            if !self.auto_battle() {
                self.press(F4);
            }
        }
        assert!(self.auto_battle(), "auto-battle never came on");
    }

    fn f4_off(&self) {
        for _ in 0..3 {
            if self.auto_battle() {
                self.press(F4);
            }
        }
        assert!(!self.auto_battle(), "auto-battle never went off");
    }
}

impl Play {
    fn told(&self, kind: u32) -> Option<Event> {
        self.events().into_iter().find(|e| e.kind == kind)
    }

    /// Held at the barrier for `updates`, then let go.
    fn through_the_barrier(&self, updates: u32) -> Event {
        self.step_until(3000, "the barrier", || self.told(READY).is_some());
        for _ in 0..updates {
            self.step();
            assert_eq!(self.memory(STATUS, 1), [0x16]);
        }
        assert_eq!((self.told(BEGAN), self.turns().len()), (None, 0));
        assert_eq!(unsafe { ffxu_battle_sync_go(self.g) }, 1);
        assert_eq!(unsafe { ffxu_battle_sync_go(self.g) }, 0);
        // the game's own waits (the message window, sounds, actors) may still run
        let from = self.told(READY).unwrap().update;
        self.step_until(600, "the battle after Go", || self.told(BEGAN).is_some());
        let began = self.told(BEGAN).unwrap();
        eprintln!("held {updates} updates; began {} after the barrier", began.update - from);
        began
    }
}

/// The rules of a battle that every game of today shares: both parity rules, and the hash without the cues. A room with players
/// of FFXU, the desktop mod and the web version has them (lane mp-crossimpl-coop-open).
const RULES_ALL: u32 = 0x83;

/// The battle played by the auto-battle, recorded by the switch; under ParityV1 as a host does it, held first.
fn play_recorded(folder: &Path, parity: bool, free: bool) {
    let p = Play::boot(folder, 7);
    if free {
        p.run_free();
    }
    if parity {
        assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0x01) }, 1);
        assert_eq!(unsafe { ffxu_battle_sync_hold(p.g, 1) }, 1);
    }
    assert_eq!(unsafe { ffxu_request_battle(p.g, 6, 0, 0) }, 1);
    if parity {
        let began = p.through_the_barrier(20);
        assert_eq!((began.a, began.b, began.c), (p.start().unwrap().0.seed_digest, 1, 0));
    }
    p.step_until(3000, "the battle", || unsafe { ffxu_battle_scene(p.g) } != 0);
    p.f4_on();
    let from = (p.update(), Instant::now());
    // only the battle without a parity rule is not played out: its start is the point
    p.step_until(9000, "the battle's end", || p.status().running == 0 || !parity && p.status().turn as usize >= ENOUGH);
    p.speed(from);
    p.stop_here();
}

/// Only how a battle starts by [`RULES_ALL`]: recorded, and left as soon as it has begun.
fn play_recorded_start(folder: &Path, battle: i64) {
    let p = Play::boot(folder, 109);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, RULES_ALL) }, 1);
    assert_eq!(unsafe { ffxu_battle_sync_hold(p.g, 1) }, 1);
    assert_eq!(unsafe { ffxu_request_battle(p.g, battle, 0, 0) }, 1);
    p.through_the_barrier(20);
    p.stop();
}

/// Where the recording for a child is.
const RECORDING: &str = "FFXU_BATTLE_DRIVE_RECORDING";

fn recording() -> Recorded {
    Recorded::read(Path::new(&std::env::var_os(RECORDING).unwrap()))
}

fn play_started(folder: &Path) {
    let r = recording();
    let parity = r.start.rules & 0x01 != 0;
    // another player's game: another save, and other random streams
    let p = Play::boot(folder, 109);
    let streams = [0x5a; 68 * 4];
    assert_eq!(unsafe { ffxu_eval_write(p.g, BRND, streams.as_ptr(), 68 * 4) }, 1);
    p.step();
    assert_ne!(p.memory(BRND, 68 * 4), r.start.brnd.iter().flat_map(|w| w.to_le_bytes()).collect::<Vec<_>>());
    let own = p.memory(SAVE_BLOCK, BLOCK);
    let others = (0..BLOCK).filter(|&k| own[k] != r.block[k]).count();
    eprintln!("the guest's own save differs from the host's in {others} bytes, map {}", p.state()["map"]);
    assert!(others > 1000, "not another save");
    assert_eq!(p.drive_unborrowed(&r), 2, "disarmed");
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    // lane B611: accepted, and refused at the boundary, as the player's own save is not kept
    assert_eq!((p.drive_unborrowed(&r), unsafe { ffxu_save_borrow_state(p.g) }), (0, 0));
    p.step();
    assert!(p.events().iter().any(|e| (e.kind, e.a) == (5, 11)), "started without a borrow");
    let now = p.memory(SAVE_BLOCK, BLOCK);
    let moved: Vec<_> = (0..BLOCK).filter(|&k| now[k] != own[k]).collect();
    assert!(moved.iter().all(|k| (0xbc..0xc0).contains(k)), "the live block changed at {moved:x?}");
    if parity {
        p.seat(seated(REMOTE, 0));
    }
    assert_eq!(p.drive(&r), 0);
    p.step_until(3000, "the driven battle's start", || p.status().running == 1);
    let (s, block) = p.start().unwrap();
    assert_eq!((s.scene, s.first_strike), (r.start.scene, r.start.first_strike));
    assert_eq!((s.brnd, s.rnd, s.rnd2, s.rand_fixed), (r.start.brnd, r.start.rnd, r.start.rnd2, r.start.rand_fixed));
    let differ: Vec<_> = (0..BLOCK).filter(|&k| block[k] != r.block[k]).collect();
    eprintln!("driven start: block differs at {differ:x?}");
    assert!(differ.iter().all(|k| (0xbc..0xc0).contains(k)), "only the play clock may move");
    assert_eq!(p.drive_unborrowed(&r), 0, "accepted, and refused at the boundary: a battle runs");
    p.step();
    assert!(p.events().iter().any(|e| (e.kind, e.a) == (5, 5)), "in battle");
    // held 6 times as long as the host was, or let go at once
    let began = p.through_the_barrier(if parity { 120 } else { 0 });
    eprintln!("rules {:#x}: the Start's seed {:08x}, began {began:x?}", r.start.rules, s.seed_digest);
    assert_eq!((began.b, began.c), (u32::from(parity), 0));
    assert_eq!(began.a == s.seed_digest, parity, "only ParityV1 undoes what the load drew");
    p.f4_on();
    if parity {
        hold_a_turn(&p);
    }
    p.step_until(9000, "enough turns", || p.status().turn as usize >= ENOUGH);
    p.same_turns(&r, ENOUGH);
    p.stop();
}

/// The party is played elsewhere, and its first turn waits for 10 s: nothing of the battle moves. Then the seats come over,
/// and this game's player (its auto-battle) plays on.
fn hold_a_turn(p: &Play) {
    assert_eq!(unsafe { ffxu_battle_sync_seats(p.g, seated(REMOTE, 0).as_ptr(), 0x1b) }, 0);
    p.step_until(3000, "a party turn", || p.told(POINT).is_some());
    let point = p.told(POINT).unwrap();
    assert_eq!(point.b, u32::from(REMOTE));
    // what the turn waits on, and what must stand still while it does
    let state = |p: &Play| {
        // the third word is drawn by the idle camera and motions too: what ParityV2 is for
        let mut streams = p.memory(BRND, 68 * 4);
        let idle = streams.splice(8..12, [0; 4]).collect::<Vec<_>>();
        ((streams, p.status().turn, p.turns(), p.memory(WINDOW_OPEN, 4)), idle)
    };
    p.step();
    let before = state(p);
    let mut views = std::collections::BTreeSet::new();
    let from = p.update();
    for _ in 0..300 {
        p.step();
        let mut view = Buf { data: std::ptr::null(), len: 0 };
        assert_eq!(unsafe { ffxu_battle_view(p.g, &mut view) }, 1);
        let v = unsafe { std::slice::from_raw_parts(view.data, view.len as usize) };
        // in battle, the acting actor, a list open, its actor, the battle active
        views.insert((v[12], v[22], v[52], v[56], v[75] >> 1 & 1));
    }
    eprintln!("10 S HOLD: turn {} actor {} waited {} updates; view states seen {views:x?}", point.turn, point.a, p.update() - from);
    let after = state(p);
    eprintln!("10 S HOLD: brnd[2] moved: {}", after.1 != before.1);
    assert_eq!(after.0, before.0, "the battle moved while a turn waited");
    assert_eq!(p.events().iter().filter(|e| e.kind == POINT).count(), 1);
    assert_eq!(p.told(MENU), None);
    p.seat(seated(LOCAL, 0));
    p.step_until(5, "the window", || p.told(MENU).is_some());
}

impl Play {
    /// What the monster in slot `actor` can do now.
    fn fiend(&self, actor: u32) -> Option<Vec<FiendMove>> {
        let mut out = [FiendMove::default(); 16];
        let n = unsafe { ffxu_battle_sync_fiend_moves(self.g, actor, out.as_mut_ptr(), 16) };
        usize::try_from(n).ok().map(|n| out[..n].to_vec())
    }

    fn submit(&self, battle: u32, (turn, actor, block, gil, point): &Chosen) -> i32 {
        let (at, len) = (block.as_ptr(), block.len() as u32);
        unsafe { ffxu_battle_sync_submit(self.g, battle, *turn, *actor, *point, at, len, *gil) }
    }

    /// The plain command for the menu point `at`.
    fn plain(&self, battle: u32, at: &Event) -> i32 {
        unsafe { ffxu_battle_sync_submit(self.g, battle, at.turn, at.a, at.point, std::ptr::null(), 0, 0) }
    }

    /// The commands told so far.
    fn commands(&self) -> Vec<Told> {
        let told = self.events().into_iter().filter(|e| e.kind == COMMAND).map(|e| {
            let mut c = std::mem::MaybeUninit::<Told>::zeroed();
            assert_eq!(unsafe { ffxu_battle_sync_command(self.g, e.seq, c.as_mut_ptr()) }, 1);
            let c = unsafe { c.assume_init() };
            assert_eq!((c.battle, c.turn, c.actor, c.from, c.taken, c.point), (e.battle, e.turn, e.a, e.b, e.c, e.point));
            c
        });
        told.collect()
    }
}

/// The command was chosen at the menu point `at`.
fn is_for(c: &Chosen, at: &Event) -> bool {
    (c.0, c.1, c.4) == (at.turn, at.a, at.point)
}

/// The guest of [`play_started`] with its party played elsewhere: every command comes from the recording, half of them
/// before the battle begins, or (`by_turns`) every other one.
fn play_commanded(folder: &Path, save: i64, free: bool, by_turns: bool) {
    let r = recording();
    assert!(!r.commands.is_empty(), "the recording has no commands");
    let p = Play::boot(folder, save);
    if free {
        p.run_free();
    }
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    let mut seats = [0u8; 0x1c];
    seats[..0x12].fill(REMOTE);
    assert_eq!(unsafe { ffxu_battle_sync_seats(p.g, seats.as_ptr(), 0x1c) }, 1);
    assert_eq!(p.drive(&r), 0);
    p.step_until(3000, "the driven battle's start", || p.status().running == 1);
    let battle = p.status().battle;
    // a wrong battle, a wrong size, another actor's
    assert_eq!(p.submit(battle + 1, &r.commands[0]), 1);
    let (turn, actor, block, gil, point) = r.commands[0].clone();
    assert_eq!(p.submit(battle, &(turn, actor, block[1..].to_vec(), gil, point)), 2);
    assert_eq!(p.submit(battle, &(turn, actor + 1, block, gil, point)), 2);
    // long before their turns, the rest when their turn waits
    let half = r.commands.len() / 2;
    let is_early = |k: usize| if by_turns { k.is_multiple_of(2) } else { k < half };
    let (early, late): (Vec<_>, Vec<_>) = r.commands.iter().enumerate().partition(|&(k, _)| is_early(k));
    for (_, c) in early {
        // and the plain one behind it: a game that was there in time played the command and refused that as late
        let at = Event { turn: c.0, a: c.1, point: c.4, ..Event::default() };
        assert_eq!((p.submit(battle, c), p.plain(battle, &at)), (0, 0), "a command, and the plain one behind it");
    }
    p.through_the_barrier(0);
    let mut answered = 0;
    let from = (p.update(), Instant::now());
    p.step_until(9000, "the battle's end", || {
        for at in p.points(false).into_iter().skip(answered) {
            answered += 1;
            late.iter().filter(|(_, c)| is_for(c, &at)).for_each(|(_, c)| assert_eq!(p.submit(battle, c), 0));
        }
        if let Some(e) = p.told(UNFIT) {
            let c = r.commands.iter().find(|c| is_for(c, &e)).map(|c| &c.2[..0x18]);
            panic!("UNFIT {}: turn {} actor {:#x}, though its own menu gave it: {c:02x?}", e.b, e.turn, e.a);
        }
        p.as_far_as(&r)
    });
    p.speed(from);
    let given = p.commands();
    eprintln!("COMMANDED: {} commands given", given.len());
    assert_eq!(p.told(MENU), None, "no menu was opened here");
    assert!(!p.auto_battle());
    assert!(given.iter().all(|c| (c.from, c.taken) == (1, 1)), "{given:?}");
    let given: Vec<_> = given.iter().map(|c| (c.turn, c.actor, c.block.to_vec(), c.gil, c.point)).collect();
    // on the real clock the parent compares, which knows what was hashed
    if !free {
        assert_eq!(given, r.commands);
        p.same_turns(&r, usize::MAX);
    }
    p.stop();
}

/// An actor's record (0xf90 bytes each, from `g_BtlChr`'s pointer): its HP is at +0x5d0.
const CHR_TOP: u32 = 0x0113_34d4;
/// The command cue: 0x48-byte entries, and how many (u8).
const COMMAND_CUE: u32 = 0x0112_ac70;
const COMMAND_CUES: u32 = 0x0112_bde1;

impl Play {
    fn word(&self, addr: u32) -> u32 {
        u32::from_le_bytes(self.memory(addr, 4).try_into().unwrap())
    }

    fn hp(&self, actor: u32) -> u32 {
        self.word(self.word(CHR_TOP) + 0xf90 * actor + 0x5d0)
    }

    /// The entries of the command cue.
    fn cue(&self) -> Vec<Vec<u8>> {
        let n = usize::from(self.memory(COMMAND_CUES, 1)[0]);
        self.memory(COMMAND_CUE, n * 0x48).chunks(0x48).map(<[u8]>::to_vec).collect()
    }
}

/// The guest of [`play_commanded`] with the monsters seated too. First their master is gone and the host leaves the turn to
/// the game: the same battle. Then the first monster's own move comes back as its next command, at the actor it did not
/// choose there itself. ([`play_unfit`] leaves every turn of a whole battle to the game.)
fn play_fiends(folder: &Path) {
    let r = recording();
    let p = Play::boot(folder, 109);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    let mut seats = [REMOTE; 0x1c];
    seats[0x14..].fill(HOST);
    assert_eq!(unsafe { ffxu_battle_sync_seats(p.g, seats.as_ptr(), 0x1c) }, 1);
    assert_eq!(p.drive(&r), 0);
    p.step_until(3000, "the driven battle's start", || p.status().running == 1);
    let battle = p.status().battle;
    r.commands.iter().for_each(|c| assert_eq!(p.submit(battle, c), 0));
    p.through_the_barrier(0);
    let points = || p.events().into_iter().filter(|e| e.kind == POINT && e.a >= 0x14).collect::<Vec<_>>();
    p.step_until(3000, "a monster's menu point", || !points().is_empty());
    let first = points()[0];
    assert_eq!(first.b, u32::from(HOST));
    // lane B611: what it can do, before anybody chose, and nothing for who is no monster
    let can = p.fiend(first.a).expect("the monster whose turn it is has moves");
    can.iter().for_each(|m| eprintln!("FIEND {:#x} CAN: {:#x} mp {} usable {} scope {} at {:x?}", first.a, m.id, m.mp, m.usable, m.scope, &m.targets[..m.choices as usize]));
    assert!(can.iter().any(|m| m.usable == 1), "{can:x?}");
    assert_eq!((p.fiend(0), p.fiend(0x13), p.fiend(0x1c)), (None, None, None));
    // it stays there until the host says so
    for _ in 0..120 {
        p.step();
        assert_eq!((p.status().turn, p.cue().len(), points().len()), (first.turn, 0, 1));
    }
    let mut answered = 0;
    // the move the monster chose itself: its entry with a command in it
    let mut own: Option<Vec<u8>> = None;
    let mut injected: Option<(Event, u32, u32)> = None;
    let mut lost = None;
    p.step_until(9000, "the battle's end", || {
        if own.is_none() {
            own = p.cue().into_iter().find(|c| u32::from(c[0]) == first.a && c[3] > 0);
            if let Some(own) = &own {
                let (id, at) = (u16::from_le_bytes([own[8], own[9]]), u32::from_le_bytes(own[0x10..0x14].try_into().unwrap()));
                let listed = can.iter().find(|m| m.id == u32::from(id)).is_some_and(|m| m.targets[..m.choices as usize].contains(&at));
                assert!(listed, "its own choice {id:#x} at {at:#x} is none of {can:x?}");
            }
        }
        if let Some((point, target, hp)) = injected
            && lost.is_none()
            && p.hp(target) != hp
        {
            lost = Some((p.status().turn, point.turn, hp, p.hp(target)));
        }
        for point in points().into_iter().skip(answered) {
            answered += 1;
            let Some(own) = own.as_ref().filter(|_| injected.is_none() && point.a == first.a) else {
                assert_eq!(p.plain(battle, &point), 0);
                continue;
            };
            let mut block = own.clone();
            // the marks the cue put over the block
            (block[1], block[2]) = (0, 0);
            block[4..8].fill(0);
            // left to itself it hits actor 4 in this turn of this battle, which the end of the test checks
            let target = 0;
            let id = u32::from(u16::from_le_bytes([block[8], block[9]]));
            let now = p.fiend(point.a).expect("a monster");
            assert!(now.iter().any(|m| m.id == id && m.usable == 1 && m.targets[..m.choices as usize].contains(&(1 << target))), "{now:x?}");
            block[0x10..0x14].copy_from_slice(&(1u32 << target).to_le_bytes());
            eprintln!("FIEND: its own move in turn {} for actor {target}: {:02x?}", point.turn, &block[..0x14]);
            assert_eq!(p.submit(battle, &(point.turn, point.a, block, 0, point.point)), 0);
            injected = Some((point, target, p.hp(target)));
        }
        // it hit, and the battle goes on
        p.status().running == 0 || lost.is_some() && injected.is_some_and(|(at, ..)| p.status().turn > at.turn + 1)
    });
    let turns = p.turns();
    let same = turns.iter().zip(&r.turns).take_while(|(a, b)| a == b).count();
    eprintln!("FIENDS: {answered} menu points; recorded {} turns, driven {}, the first {same} equal", r.turns.len(), turns.len());
    let given: Vec<_> = p.commands().into_iter().filter(|c| c.actor >= 0x14).collect();
    assert_eq!(given.len(), answered);
    assert!(given.iter().all(|c| (c.from, c.taken) == (1, 1)));
    let (point, target, _) = injected.expect("the monster never had a second turn");
    eprintln!("FIEND: the move of turn {} hit actor {target}: {lost:?}", point.turn);
    let (seen, ..) = lost.expect("the injected move hit nobody");
    assert_eq!(seen, point.turn, "hit in its own turn");
    assert!(turns.len() as u32 > point.turn, "the battle went on");
    assert_eq!(same as u32, point.turn, "another battle from the turn after, or it did what it would have done anyway");
    p.stop();
}

/// Where the fiends' commands of [`play_fiend_forms`] are, for the second game.
const FORMS: &str = "FFXU_BATTLE_DRIVE_FORMS";

impl Play {
    /// The targets the desktop mod's own fiend menu gives a move (`FiendMenu.Mask` there, public domain): itself for one without
    /// targets or on itself, all who stand of the side for one on a side, else one of them, for one on a group too.
    fn desktop_targets(&self, actor: u32, m: &FiendMove, pick: usize) -> u32 {
        let first = m.targets[pick % m.choices as usize];
        match m.scope {
            0 | 1 => 1 << first.trailing_zeros(),
            2 => {
                let side = if first.trailing_zeros() < 0x12 { 0..0x12 } else { 0x14..0x1c };
                let top = self.word(CHR_TOP);
                let on = |i: u32, o: u32| self.memory(top + 0xf90 * i + o, 1)[0] != 0;
                side.filter(|&i| on(i, 0xdd2) && on(i, 0xdc8) && !on(i, 0xdcc)).fold(0, |all, i| all | 1 << i)
            }
            _ => 1 << actor,
        }
    }
}

/// Lane mp-crossimpl-coop-open: a player of the desktop mod or the web version has the fiends. Their menus fill the targets by
/// a rule of their own, and every move of every monster is given that way here, one after another. The game takes each as it came,
/// and a second game, on another save, plays the same battle by them. The party acts on instinct.
fn play_fiend_forms(folder: &Path, save: i64) {
    /// By then every monster has made each of its moves.
    const POINTS: usize = 26;
    let (r, file) = (recording(), PathBuf::from(std::env::var_os(FORMS).unwrap()));
    assert_eq!(r.start.rules & RULES_ALL, RULES_ALL);
    let p = Play::boot(folder, save);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    let mut seats = [REMOTE; 0x1c];
    seats[0x12..0x14].fill(0);
    assert_eq!(unsafe { ffxu_battle_sync_seats(p.g, seats.as_ptr(), 0x1c) }, 1);
    assert_eq!(p.drive(&r), 0);
    p.step_until(3000, "the driven battle's start", || p.status().running == 1);
    let battle = p.status().battle;
    p.through_the_barrier(0);
    let first: Option<serde_json::Value> = std::fs::read_to_string(&file).ok().map(|t| serde_json::from_str(&t).unwrap());
    let (mut answered, mut given, mut others) = (0, Vec::new(), 0);
    let mut used = std::collections::BTreeMap::new();
    p.step_until(20_000, "enough menu points, or the battle's end", || {
        let points: Vec<_> = p.events().into_iter().filter(|e| e.kind == POINT).collect();
        for at in points.into_iter().skip(answered) {
            answered += 1;
            if at.a < 0x14 {
                assert_eq!(p.plain(battle, &at), 0);
                continue;
            }
            let block = match &first {
                Some(first) => unhex(&first["given"][given.len()][2]),
                None => {
                    let mut moves: Vec<_> = p.fiend(at.a).unwrap().into_iter().filter(|m| m.usable == 1).collect();
                    moves.sort_by_key(|m| m.scope == 0); // (a monster may not live to its last one)
                    let n: usize = *used.entry(at.a).and_modify(|n| *n += 1).or_insert(0);
                    let m = &moves[n % moves.len()];
                    let targets = p.desktop_targets(at.a, m, n / moves.len());
                    let own = m.targets[..m.choices as usize].contains(&targets);
                    others += u32::from(!own);
                    eprintln!("FORM: turn {} fiend {:#x} move {:#x} scope {} at {targets:#x}{}", at.turn, at.a, m.id, m.scope,
                        if own { "" } else { ", which is none of our menu's" });
                    let mut b = vec![0u8; 0x48];
                    (b[0], b[3]) = (at.a as u8, 1);
                    b[8..10].copy_from_slice(&(m.id as u16).to_le_bytes());
                    b[0x10..0x14].copy_from_slice(&targets.to_le_bytes());
                    b
                }
            };
            assert_eq!(p.submit(battle, &(at.turn, at.a, block.clone(), 0, at.point)), 0);
            given.push((at.turn, at.a, block));
        }
        if let Some(e) = p.told(UNFIT) {
            let c = given.iter().find(|c| (c.0, c.1) == (e.turn, e.a));
            panic!("UNFIT {}: turn {} actor {:#x}, as the desktop's menu gives it: {c:02x?}", e.b, e.turn, e.a);
        }
        p.status().running == 0 || answered >= POINTS
    });
    let turns = p.turns();
    let taken: Vec<_> = p.commands().into_iter().filter(|c| c.actor >= 0x14).collect();
    assert!(taken.iter().all(|c| (c.from, c.taken) == (1, 1)), "{taken:?}");
    assert!(given.len() >= 6 && taken.len() >= given.len() - 1, "{} given, {} taken", given.len(), taken.len());
    assert!(first.is_some() || others > 0, "every one is as our own menu gives it: this battle shows nothing");
    eprintln!("FORMS: {} commands of fiends in {} turns, {others} of them chosen here and not as our own menu gives them", given.len(), turns.len());
    let hex = |b: &[u8]| b.iter().map(|v| format!("{v:02x}")).collect::<String>();
    match first {
        None => {
            let given: Vec<_> = given.iter().map(|(turn, actor, block)| serde_json::json!([turn, actor, hex(block)])).collect();
            std::fs::write(&file, serde_json::json!({ "turns": turns, "given": given }).to_string()).unwrap();
        }
        Some(first) => {
            let all: Vec<_> = first["turns"].as_array().unwrap().iter().map(|t| [0, 1, 2].map(|k| t[k].as_u64().unwrap() as u32)).collect();
            assert_eq!(turns.iter().map(|t| [t.0, t.1, t.2]).collect::<Vec<_>>(), all, "another battle");
        }
    }
    p.stop();
}

/// The battle windows' levels (0xf0 bytes each, the open one's number in an i8), and the target cursor's slots and side.
const LEVELS: u32 = 0x0133_c950;
const DEPTH: u32 = 0x023c_c092;
const AIMED: u32 = 0x0133_d178;
const AIMED_SIDE: u32 = 0x0133_d200;
const UP: i64 = 0xc8;
const DOWN: i64 = 0xd0;
const LEFT: i64 = 0xcb;
const RIGHT: i64 = 0xcd;
/// The skip command's key, and Switch's.
const SKIP: i64 = 0x2f;
const SWITCH: i64 = 0x1e;

/// What the player does in the battle's windows.
#[derive(Clone, Copy)]
enum Press {
    Key(i64),
    /// The cursor goes to this entry of the open list, and confirms.
    Pick(u16),
    /// The target cursor goes to this slot, and confirms.
    Aim(u32),
}
use Press::{Aim, Key, Pick};

/// One menu point: what it is, the IDs of the command it must make, and how the player makes it.
type Step = (&'static str, (u16, u16), &'static [Press]);

/// Battles of developer save 109 against two monsters, played in the game's own windows. The first turn is actor 6's,
/// with 0 and 4 beside it. Between them every window a command can come from.
const TOURS: [(&str, &[Step]); 3] = [
    (
        "menu-party",
        &[
            ("item", (0x3001, 0x2001), &[Pick(0x3001), Pick(0x2001), Aim(6)]),
            ("weapon", (0x3004, 0x5067), &[Key(RIGHT), Pick(0x3004), Pick(0x5067)]),
            ("armor", (0x3005, 0x50a7), &[Key(RIGHT), Pick(0x3005), Pick(0x50a7)]),
            ("switch", (0x3002, 1), &[Key(SWITCH), Pick(1)]),
            ("summon", (0x3117, 8), &[Pick(0x3117), Pick(8)]),
            ("an aeon's spell", (0x3115, 0x3042), &[Pick(0x3115), Pick(0x3042), Aim(0x14)]),
            ("an aeon's shield", (0x3054, 0xff), &[Key(RIGHT), Pick(0x3054), Key(CONFIRM)]),
            ("an aeon leaves", (0x3056, 0xff), &[Key(RIGHT), Pick(0x3056), Key(CONFIRM)]),
            ("skip", (0x3021, 0xff), &[Key(SKIP)]),
            ("escape", (0x3003, 0xff), &[Key(RIGHT), Pick(0x3003), Key(CONFIRM)]),
        ],
    ),
    (
        "menu-gil",
        &[
            ("gil", (0x302a, 0x3121), &[Pick(0x3114), Pick(0x302a), Key(UP), Key(UP), Key(CONFIRM), Aim(0x15)]),
            ("attack on a friend", (0x3000, 0xff), &[Pick(0x3000), Aim(4)]),
            ("switch", (0x3002, 5), &[Key(SWITCH), Pick(5)]),
            (
                "two spells",
                (0x3029, 0x3042),
                &[Pick(0x3114), Pick(0x3029), Pick(0x3042), Aim(0x14), Pick(0x3041), Aim(0x14)],
            ),
            ("switch", (0x3002, 3), &[Key(SWITCH), Pick(3)]),
            ("overdrive", (0x311a, 0x3068), &[Key(LEFT), Pick(0x311a), Pick(0x3068), Aim(0x15)]),
        ],
    ),
    (
        "menu-aeon",
        &[
            ("two items", (0x311e, 0x2001), &[Key(LEFT), Pick(0x311e), Pick(0x2001), Pick(0x2004), Key(CONFIRM)]),
            ("switch", (0x3002, 1), &[Key(SWITCH), Pick(1)]),
            ("overdrive and summon", (0x3118, 8), &[Key(LEFT), Pick(0x3118), Pick(8)]),
            ("an aeon's attack", (0x30cb, 0xff), &[Pick(0x30cb), Aim(0x14)]),
            ("an aeon's overdrive", (0x30cd, 0xff), &[Key(LEFT), Pick(0x30cd), Key(CONFIRM)]),
        ],
    ),
];

/// Battle 20's three monsters outlast a turn of each sister. Their commands stand in no actor's record: the battle's
/// script writes their menu's list.
const SISTERS: (&str, &[Step]) = (
    "menu-sisters",
    &[
        ("switch", (0x3002, 1), &[Key(SWITCH), Pick(1)]),
        ("summon the sisters", (0x3117, 0x30ff), &[Pick(0x3117), Pick(0x30ff)]),
        ("a sister's first", (0x3124, 0xff), &[Pick(0x3124), Key(CONFIRM)]),
        ("a sister's first", (0x3124, 0xff), &[Pick(0x3124), Key(CONFIRM)]),
        ("a sister's first", (0x3124, 0xff), &[Pick(0x3124), Key(CONFIRM)]),
    ],
);

fn tour(name: &str) -> &'static [Step] {
    TOURS.iter().chain([&SISTERS]).find(|t| t.0 == name).expect("a tour").1
}

impl Play {
    fn u16(&self, addr: u32) -> u16 {
        u16::from_le_bytes(self.memory(addr, 2).try_into().unwrap())
    }

    /// The open list: where its cursor is, how many entries a row has, and the entries.
    fn list(&self) -> (usize, usize, Vec<u16>) {
        let w = LEVELS + 0xf0 * u32::from(self.memory(DEPTH, 1)[0]);
        let [at, n, step, cursor] = [0x20, 0x44, 0x38, 0x42].map(|o| w + o);
        let bytes = self.memory(self.word(at), 2 * usize::from(self.u16(n)));
        let entries = bytes.chunks(2).map(|b| u16::from_le_bytes([b[0], b[1]])).collect();
        (self.u16(cursor).into(), self.u16(step).into(), entries)
    }

    fn act(&self, press: Press) {
        match press {
            Key(k) => self.press(k),
            Pick(id) => {
                for _ in 0..80 {
                    let (at, step, list) = self.list();
                    let to = list.iter().position(|&e| e == id).unwrap_or_else(|| panic!("no {id:#x} in {list:x?}"));
                    if at == to {
                        break;
                    }
                    let row = at.abs_diff(to) >= step;
                    self.press(if to > at { if row { DOWN } else { RIGHT } } else if row { UP } else { LEFT });
                }
                self.press(CONFIRM);
            }
            Aim(slot) => {
                let there = || self.word(AIMED) == 1 << slot;
                // which keys go along a side and which across depends on where the camera stands
                let (mut along, mut across) = (DOWN, LEFT);
                for _ in 0..16 {
                    if there() {
                        break;
                    }
                    let now = || (self.u16(AIMED_SIDE), self.word(AIMED));
                    let was = now();
                    let crosses = (was.0 != 0) != (slot >= 0x14);
                    self.press(if crosses { across } else { along });
                    let is = now();
                    if is == was || (is.0 != was.0) != crosses {
                        (along, across) = (across, along);
                    }
                }
                assert!(there(), "cannot aim at {slot:#x}: {:#x}", self.word(AIMED));
                self.press(CONFIRM);
            }
        }
        // the windows open and close
        (0..15).for_each(|_| self.step());
    }
}

/// A battle the player plays in the game's own windows, recorded as a host records it: `steps`, and then the last of
/// them again until it ends, or the auto-battle when that was no escape.
fn play_menu(folder: &Path, steps: &[Step], battle: i64, rules: u32) {
    let p = Play::boot(folder, 109);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, rules) }, 1);
    assert_eq!(unsafe { ffxu_battle_sync_hold(p.g, 1) }, 1);
    assert_eq!(unsafe { ffxu_request_battle(p.g, battle, 0, 0) }, 1);
    p.through_the_barrier(20);
    let over = || p.status().running == 0;
    let last = steps.last().unwrap();
    let flees = last.1.0 == 0x3003;
    let again = std::iter::repeat_n(last, if flees { 20 } else { 0 });
    for (k, (what, ids, how)) in steps.iter().chain(again).enumerate() {
        p.step_until(3000, "a window", || over() || p.word(WINDOW_OPEN) != 0);
        if over() {
            assert!(k >= steps.len(), "the battle was over before: {what}");
            break;
        }
        (0..30).for_each(|_| p.step());
        how.iter().for_each(|&press| p.act(press));
        p.step_until(60, what, || p.commands().len() > k);
        let c = p.commands()[k];
        let id = |o: usize| u16::from_le_bytes([c.block[o], c.block[o + 1]]);
        eprintln!("MENU: turn {} actor {} {what}: {:x?} gil {}", c.turn, c.actor, &c.block[..0x28], c.gil);
        assert_eq!((c.from, c.taken, id(8), id(0xa)), (0, 1, ids.0, ids.1), "{what}");
    }
    if !over() {
        // what the last one did is in the next turns' hashes
        p.f4_on();
        let turn = p.status().turn;
        p.step_until(9000, "two turns more", || over() || p.status().turn >= turn + 2);
    }
    p.stop_here();
}

/// The next number of a fixed row of random ones.
struct Dice(u64);

impl Dice {
    fn next(&mut self) -> u32 {
        self.0 ^= self.0 << 13;
        self.0 ^= self.0 >> 7;
        self.0 ^= self.0 << 17;
        (self.0 >> 16) as u32
    }

    fn below(&mut self, n: usize) -> usize {
        self.next() as usize % n
    }
}

/// `actor`'s block with these entries, each a command's IDs and its targets.
fn block_of(actor: u32, entries: &[(u16, u16, u32)]) -> Vec<u8> {
    let mut b = vec![0u8; 0x48];
    (b[0], b[3]) = (actor as u8, entries.len() as u8);
    for k in 0..3 {
        let (first, second, targets) = entries.get(k).copied().unwrap_or((0xff, 0xff, 0));
        let at = 8 + 0x10 * k;
        b[at..at + 2].copy_from_slice(&first.to_le_bytes());
        b[at + 2..at + 4].copy_from_slice(&second.to_le_bytes());
        b[at + 8..at + 12].copy_from_slice(&targets.to_le_bytes());
    }
    b
}

impl Play {
    /// The events after `seen`, which moves on: for more of them than are kept.
    fn since(&self, seen: &mut u64) -> Vec<Event> {
        let (mut out, mut lost) = ([Event::default(); 64], 0);
        let n = unsafe { ffxu_battle_sync_events(self.g, *seen, out.as_mut_ptr(), 64, &mut lost) };
        assert_eq!(lost, 0);
        let told = out[..usize::try_from(n).unwrap()].to_vec();
        *seen = told.last().map_or(*seen, |e| e.seq);
        told
    }

    /// Gives a command for the menu point `at`, which waits, and steps until the game's side answers: why not, or none
    /// when it was used.
    fn offer(&self, battle: u32, at: &Event, block: &[u8], gil: i32, seen: &mut u64) -> Option<u32> {
        assert_eq!(self.submit(battle, &(at.turn, at.a, block.to_vec(), gil, at.point)), 0, "{block:02x?}");
        for _ in 0..30 {
            self.step();
            for e in self.since(seen) {
                match e.kind {
                    UNFIT => {
                        assert_eq!((e.turn, e.a, e.point, e.c), (at.turn, at.a, at.point, 0));
                        assert_eq!((self.status().turn, self.word(WINDOW_OPEN)), (at.turn, 0), "the turn waits on");
                        return Some(e.b);
                    }
                    COMMAND if (e.turn, e.a, e.point) == (at.turn, at.a, at.point) => return None,
                    _ => {}
                }
            }
        }
        panic!("no answer to {block:02x?} gil {gil}");
    }
}

/// Review 1's five blocks that ended or hung the game, and the same mistakes in a menu's own form: each is told as
/// unfit and changes nothing, so the recorded battle still comes out of the recorded commands.
fn play_unfit(folder: &Path) {
    const SHAPE: u32 = 1;
    const COMMAND_ID: u32 = 2;
    const TARGET: u32 = 5;
    const GIL: u32 = 6;
    let r = recording();
    let p = Play::guest(folder, &r, seated(REMOTE, HOST));
    let battle = p.status().battle;
    p.through_the_barrier(0);
    let party = [
        (COMMAND_ID, 0x206a, 0x206a, 0x10_0000, 0),
        (COMMAND_ID, 0x3000, 0x3000, u32::MAX, 0),
        (COMMAND_ID, 0x3000, 0x3000, 0x0fff_ffff, 0),
        (COMMAND_ID, 0x301f, 0x301f, u32::MAX, 0),
        (COMMAND_ID, 0x206a, 0xff, 0x10_0000, 0),
        (TARGET, 0x3000, 0xff, u32::MAX, 0),
        (TARGET, 0x3000, 0xff, 0x0fff_ffff, 0),
        (TARGET, 0x3000, 0xff, 0, 0),
        (GIL, 0x3000, 0xff, 0x10_0000, i32::MIN),
    ];
    // what a random run of review 1 gave the first monster
    let fiend = unhex(
        &"140000020000000082308230382c7b34330a5d76356f0cede89ec26c6bded90a1ad65c30f5bb093cbb94be9d09d333359c6508e71ed2f8ed6a2502910cbe9c2770fb623bbfc8ed47"
            .into(),
    );
    let (mut answered, mut refused, mut seen) = (0, 0, p.events().last().unwrap().seq);
    p.step_until(9000, "the battle's end", || {
        let points: Vec<_> = p.events().into_iter().filter(|e| e.kind == POINT).collect();
        for at in points.into_iter().skip(answered) {
            answered += 1;
            let first = !p.events().iter().any(|e| e.kind == UNFIT && (e.a >= 0x14) == (at.a >= 0x14));
            if first && at.a >= 0x14 {
                let mut block = fiend.clone();
                block[0] = at.a as u8;
                assert_eq!(p.offer(battle, &at, &block, -1_624_485_047, &mut seen), Some(SHAPE));
                refused += 1;
            } else if first {
                for (why, id, second, targets, gil) in party {
                    let mut block = block_of(at.a, &[(id, second, targets)]);
                    if id == second {
                        // review 1's form: the other entries all 0
                        block[0x18..].fill(0);
                    }
                    assert_eq!(p.offer(battle, &at, &block, gil, &mut seen), Some(why), "{id:#x} {second:#x} {targets:#x}");
                    refused += 1;
                }
            }
            match r.commands.iter().find(|c| is_for(c, &at)) {
                Some(c) => assert_eq!(p.submit(battle, c), 0),
                None => assert_eq!(p.plain(battle, &at), 0),
            }
        }
        p.status().running == 0
    });
    eprintln!("UNFIT: {refused} blocks refused at 2 menu points; {} turns, recorded {}", p.turns().len(), r.turns.len());
    assert_eq!(refused, party.len() + 1);
    assert_eq!(p.turns(), r.turns);
    assert_eq!(p.told(MENU), None, "no menu was opened here");
    p.stop();
}

/// Random blocks, and the menu's own with one field changed, tried at each menu point of a battle: each is refused or
/// used, and the battle comes to its end. The dice come from [`WILD_SEED`]; what was tried goes to `tried.txt`.
fn play_wild(folder: &Path) {
    const EACH: usize = 200;
    let mut r = recording();
    // a lost battle is no game over
    r.start.rules |= 0x40;
    let seed: u64 = std::env::var(WILD_SEED).unwrap().parse().unwrap();
    let mut dice = Dice(0x9e37_79b9_7f4a_7c15 ^ seed << 32);
    let p = Play::guest(folder, &r, seated(REMOTE, HOST));
    let battle = p.status().battle;
    p.through_the_barrier(0);
    let mut seen = 0;
    // random and changed ones: tried, used
    let mut count = [[0usize; 2]; 2];
    let mut why = [0usize; 7];
    let mut points = 0;
    loop {
        let mut at = None;
        p.step_until(4000, "the next menu point, or the battle's end", || {
            at = p.since(&mut seen).into_iter().rfind(|e| e.kind == POINT).or(at);
            at.is_some() || p.status().running == 0
        });
        let Some(at) = at else { break };
        if count.iter().all(|c| c[0] >= WILD_LEAST) {
            // enough of both, and the last one used was played: the next turn has come
            p.leave(false);
            break;
        }
        points += 1;
        let menus = p.menus_own(&r, &at);
        let mut used = false;
        for n in 0..2 * EACH {
            let changed = n % 2;
            let (mut block, mut gil) = menus[dice.below(menus.len())].clone();
            if changed == 0 {
                wild(&mut dice, &mut block, &mut gil);
            } else {
                change_one(&mut dice, &mut block, &mut gil);
            }
            count[changed][0] += 1;
            if let Some(w) = p.offer(battle, &at, &block, gil, &mut seen) {
                why[w as usize] += 1;
            } else {
                eprintln!("WILD: turn {} actor {:#x} used {:02x?} gil {gil}", at.turn, at.a, &block[..0x28]);
                count[changed][1] += 1;
                used = true;
                break;
            }
        }
        if !used {
            assert_eq!(p.plain(battle, &at), 0);
        }
    }
    let end = p.told_after_all(seen);
    eprintln!("WILD: seed {seed}: {points} menu points, random {:?}, changed {:?} (tried, used); refused by reason {why:?}", count[0], count[1]);
    eprintln!("WILD: seed {seed}: ended {end}, turn {}", p.status().turn);
    assert_eq!(p.word(WINDOW_OPEN), 0, "no menu was opened here");
    // the game goes on
    p.step_until(1800, "the field", || p.memory(STATUS, 1) == [0]);
    (0..120).for_each(|_| p.step());
    std::fs::write(folder.join("tried.txt"), format!("{} {}", count[0][0], count[1][0])).unwrap();
    p.stop();
}
/// The seed of [`play_wild`], and the least there must be of each of its two kinds.
const WILD_SEED: &str = "FFXU_BATTLE_DRIVE_WILD_SEED";
const WILD_LEAST: usize = 600;

impl Play {
    /// The END event's result, for a reader that kept up to `seen`.
    fn told_after_all(&self, seen: u64) -> u32 {
        let mut after = seen.saturating_sub(64);
        loop {
            let told = self.since(&mut after);
            if let Some(e) = told.iter().rfind(|e| e.kind == END) {
                return e.a;
            }
            assert!(!told.is_empty(), "an END event");
        }
    }

    /// Commands of the menu's for the menu point's actor: what the recording has for its kind; a monster's own moves.
    fn menus_own(&self, r: &Recorded, at: &Event) -> Vec<(Vec<u8>, i32)> {
        if at.a >= 0x14 {
            let moves = self.word(self.word(CHR_TOP) + 0xf90 * at.a + 0xf80) + 0x50;
            let ids = (0..16).map(|k| self.u16(moves + 2 * k)).filter(|&id| id != 0);
            return ids.flat_map(|id| [0, 4, 6].map(|t| (block_of(at.a, &[(id, 0, 1 << t)]), 0))).collect();
        }
        let aeon = |a: u32| a >= 8;
        let of_kind = r.commands.iter().filter(|c| aeon(c.1) == aeon(at.a));
        let own = of_kind.map(|c| {
            let mut block = c.2.clone();
            block[0] = at.a as u8;
            (block, c.3)
        });
        // an attack for a kind the recording has nothing of
        own.chain([(block_of(at.a, &[(if aeon(at.a) { 0x30cb } else { 0x3000 }, 0xff, 1 << 0x14)]), 0)]).collect()
    }
}

/// An ID of one of the game's tables, or none of any.
fn some_id(dice: &mut Dice) -> [u8; 2] {
    let table = [0x2000, 0x3000, 0x3100, 0x4000, 0x5000, 0x6000, 0][dice.below(7)];
    (table + dice.below(0x140) as u16).to_le_bytes()
}

fn some_targets(dice: &mut Dice) -> [u8; 4] {
    match dice.below(4) {
        0 => dice.next(),
        1 => dice.next() & 0x0fff_ffff,
        2 => dice.next() & dice.next() & 0x0070_007f,
        _ => 1 << dice.below(32),
    }
    .to_le_bytes()
}

/// A random block for the same actor: every byte, or in the menu's form with random IDs and targets.
fn wild(dice: &mut Dice, block: &mut [u8], gil: &mut i32) {
    if dice.below(2) == 0 {
        block[1..].iter_mut().for_each(|b| *b = dice.next() as u8);
        block[3] = dice.below(4) as u8;
        *gil = dice.next().cast_signed();
        return;
    }
    let entries: Vec<_> = (0..=dice.below(2))
        .map(|_| {
            let (first, second) = (some_id(dice), if dice.below(2) == 0 { [0xff, 0] } else { some_id(dice) });
            (u16::from_le_bytes(first), u16::from_le_bytes(second), u32::from_le_bytes(some_targets(dice)))
        })
        .collect();
    *gil = [0, 0, 0, dice.next().cast_signed()][dice.below(4)];
    block.copy_from_slice(&block_of(block[0].into(), &entries));
}

/// One field of a menu's command becomes another.
fn change_one(dice: &mut Dice, block: &mut [u8], gil: &mut i32) {
    let at = 8 + 0x10 * dice.below(usize::from(block[3].max(1)));
    match dice.below(6) {
        0 => block[at..at + 2].copy_from_slice(&some_id(dice)),
        1 => block[at + 2..at + 4].copy_from_slice(&some_id(dice)),
        2 | 3 => block[at + 8..at + 12].copy_from_slice(&some_targets(dice)),
        4 => *gil = dice.next().cast_signed(),
        // the count, or any other byte but the actor's
        _ => match dice.below(4) {
            0 => block[3] = (block[3] + 1 + dice.below(3) as u8) % 4,
            _ => {
                let k = 1 + dice.below(0x47);
                block[k] ^= if k == 3 { 1 } else { 1 + dice.below(0xff) as u8 };
            }
        },
    }
}

/// The party's slots and the monsters', each with one owner.
fn seated(party: u8, fiends: u8) -> [u8; 0x1c] {
    let mut seats = [0; 0x1c];
    seats[..0x12].fill(party);
    seats[0x14..].fill(fiends);
    seats
}

/// The bits of the monsters' slots in the window word.
const FIENDS_WINDOW: u32 = 0x0ff0_0000;

impl Play {
    fn arm(&self) {
        assert_eq!(unsafe { ffxu_battle_sync_arm(self.g, 1, 0) }, 1);
    }

    fn seat(&self, seats: [u8; 0x1c]) {
        assert_eq!(unsafe { ffxu_battle_sync_seats(self.g, seats.as_ptr(), 0x1c) }, 1);
    }

    /// The menu points told so far of the party, or of the monsters.
    fn points(&self, fiends: bool) -> Vec<Event> {
        self.events().into_iter().filter(|e| e.kind == POINT && (e.a >= 0x14) == fiends).collect()
    }

    /// Stands in developer save 109 with `r`'s battle driven up to its beginning.
    fn guest(folder: &Path, r: &Recorded, seats: [u8; 0x1c]) -> Self {
        let p = Self::boot(folder, 109);
        p.join(r, seats);
        p
    }

    /// Drives `r`'s battle up to its beginning.
    fn join(&self, r: &Recorded, seats: [u8; 0x1c]) {
        self.arm();
        self.seat(seats);
        assert_eq!(self.drive(r), 0);
        self.step_until(3000, "the driven battle's start", || self.status().running == 1);
    }

    /// Runs until no battle runs, by the game's own status; no monster ever gets the player's window.
    fn to_the_battles_end(&self) {
        self.step_until(9000, "the battle's end", || {
            assert_eq!(self.word(WINDOW_OPEN) & FIENDS_WINDOW, 0, "the player got a monster's window");
            self.memory(STATUS, 1) == [0]
        });
    }

    fn results(&self) -> String {
        let mut bytes = vec![0; 1 << 16];
        assert!(unsafe { ffxu_request_results(self.g, bytes.as_mut_ptr(), 1 << 16) } >= 0);
        unsafe { CStr::from_ptr(bytes.as_ptr()) }.to_string_lossy().into_owned()
    }

    /// Asks to leave the battle as the frontend's load does (`force`: at once by force), until it is over; how many
    /// updates that took.
    fn leave(&self, force: bool) -> i64 {
        let from = self.update();
        for k in 0..900 {
            if self.memory(STATUS, 1) == [0] {
                return self.update() - from;
            }
            if k % 15 == 0 {
                let ask = if force || k >= 90 { ffxu_request_battle_force_end } else { ffxu_request_battle_leave };
                assert_eq!(unsafe { ask(self.g) }, 1);
            }
            self.step();
        }
        panic!("the battle cannot be left: status {:x?}: {}", self.memory(STATUS, 1), self.results());
    }
}

/// Turns that wait for others come back to this game: a seat goes to 0, then the tap is disarmed at a later turn, or
/// (`rearm`) disarmed and armed again with the same seats before the game's next update. The battle goes on for longer than
/// a monster's turn takes to come round.
fn play_handed_back(folder: &Path, fiend: bool, rearm: bool, auto: bool) {
    let r = recording();
    let party = if fiend && auto { LOCAL } else { REMOTE };
    let away = seated(party, if fiend { HOST } else { 0 });
    let back = if fiend { seated(party, 0) } else { seated(0, 0) };
    let p = Play::guest(folder, &r, away);
    let battle = p.status().battle;
    if fiend && !auto {
        r.commands.iter().for_each(|c| assert_eq!(p.submit(battle, c), 0));
    }
    p.through_the_barrier(0);
    if auto {
        p.f4_on();
    }
    let waits = |n: usize| {
        p.step_until(3000, "a turn that waits", || p.points(fiend).len() > n);
        let point = p.points(fiend)[n];
        for _ in 0..60 {
            p.step();
            assert_eq!((p.status().turn, p.word(WINDOW_OPEN)), (point.turn, 0));
        }
        point
    };
    let window = |point: Event| {
        p.step_until(5, "the player's window", || p.word(WINDOW_OPEN) == 1 << point.a);
    };
    let goes_on = |point: Event| {
        p.step_until(1200, "the turn after it", || {
            assert_eq!(p.word(WINDOW_OPEN) & FIENDS_WINDOW, 0, "the player got a monster's window");
            p.status().turn > point.turn
        });
    };
    let first = waits(0);
    p.seat(back);
    if fiend {
        goes_on(first);
        let given = p.commands().into_iter().find(|c| (c.turn, c.actor) == (first.turn, first.a)).unwrap();
        assert_eq!((given.block[3], given.gil, given.from, given.taken), (0, 0, 2, 1), "the plain command, from here");
    } else {
        window(first);
        // before the next turn: a window that is open stays the player's
        p.seat(away);
        if !auto {
            let own = r.commands.iter().find(|c| (c.0, c.1) == (first.turn, first.a)).unwrap();
            assert_eq!(p.submit(battle, own), 0);
        }
        goes_on(first);
    }
    p.seat(away);
    let second = waits(1);
    // nothing of the game runs between these: it is parked
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
    if rearm {
        p.arm();
        p.seat(away);
    }
    let from = p.update();
    if !fiend {
        window(second);
    }
    if !auto {
        // the player finds a window of the party's
        p.step_until(3000, "a party window", || {
            let open = p.word(WINDOW_OPEN);
            assert_eq!(open & FIENDS_WINDOW, 0, "the player got a monster's window");
            open != 0
        });
        p.f4_on();
    }
    let all = || (0..0x1f).map(|k| p.hp(k)).collect::<Vec<_>>();
    let hp = all();
    for _ in 0..450 {
        p.step();
        assert_eq!(p.word(WINDOW_OPEN) & FIENDS_WINDOW, 0, "the player got a monster's window");
        assert_eq!(p.memory(STATUS, 1), [1], "the battle runs");
    }
    assert_ne!(all(), hp, "nobody did anything");
    eprintln!(
        "HANDED BACK: fiend {fiend} rearm {rearm} auto {auto}: turns {} and {}, over {} updates after",
        first.turn,
        second.turn,
        p.update() - from
    );
    p.stop();
}

/// A PC save's bytes.
const PACK: usize = 0x6900;
/// The game's open menus (u32), the battle results' bit, and the keys that close them.
const MENUS: u32 = 0x0184_08ec;
const RESULTS: u32 = 1 << 0x11;
const CONFIRM: i64 = 0x1c;
const CANCEL: i64 = 0x2d;

impl Play {
    /// The game's save as it is now, packed as a file: what a player's load brings back.
    fn pack(&self) -> Vec<u8> {
        let (mut bytes, mut about) = (vec![0u8; PACK], vec![0; 4096]);
        assert_eq!(unsafe { ffxu_request_save_pack(self.g) }, 1);
        let mut done = 0;
        self.step_until(60, "the save pack", || {
            done = unsafe { ffxu_take_save_pack(self.g, bytes.as_mut_ptr(), PACK as u32, about.as_mut_ptr(), 4096) };
            done != 0
        });
        assert_eq!(done, 1, "{}", unsafe { CStr::from_ptr(about.as_ptr()) }.to_string_lossy());
        bytes
    }

    /// Closes what the game shows after a battle that was left (its results), as the frontend does before a load, which
    /// waits behind an open menu.
    fn close_menus(&self) {
        for _ in 0..40 {
            (0..20).for_each(|_| self.step());
            match self.word(MENUS) {
                0 if unsafe { ffxu_load_availability(self.g) } == 1 => return,
                0 => {}
                open => self.press(if open & RESULTS != 0 { CONFIRM } else { CANCEL }),
            }
        }
        panic!("no place to load from: menus {:#x}, {}", self.word(MENUS), self.state());
    }

    /// The live save's story progress and place.
    fn story(&self) -> (Vec<u8>, Vec<u8>) {
        (self.memory(SAVE_BLOCK + 0xbec, 2), self.memory(SAVE_BLOCK + 0xe, 2))
    }
}

/// Every way out of a shared battle that a guest's own game has, one after another in one game: at the barrier, or (`point`)
/// at a turn that waits for another player. It is left for a load, by force, for a developer save or the title, as the
/// player's own battle is; or the sharing ends ("alone": what a stopped mod, a lost link and the Esc menu's way out all do)
/// and it is played on alone. The guest's whole block is its own again after each. At last the game stops in the middle.
fn play_left(folder: &Path, point: bool) {
    let r = recording();
    let p = Play::boot(folder, 109);
    for how in ["load", "force", "devsave", "title", "alone"] {
        leave_for(&p, &r, how, point);
        p.back_to(109);
    }
    p.share(&r, 0, point);
    let from = Instant::now();
    p.stop();
    eprintln!("STOPPED, point {point}, in {:.1} s", from.elapsed().as_secs_f64());
}

impl Play {
    /// `r`'s battle, asked for and held at the barrier, or at the first turn of the party.
    fn share(&self, r: &Recorded, fiends: u8, point: bool) {
        self.afresh();
        self.join(r, seated(REMOTE, fiends));
        if point {
            self.through_the_barrier(0);
            self.step_until(3000, "a party turn", || self.told(POINT).is_some());
        } else {
            self.step_until(3000, "the barrier", || self.told(READY).is_some());
        }
        assert_eq!(unsafe { ffxu_save_borrow_state(self.g) }, 1);
        self.borrow_events();
    }

    /// Waits until the player's own save is back, and compares every byte of it. The results screen holds it until it is
    /// closed.
    fn own_again(&self, own: &[u8]) {
        let (mut events, mut waited) = (Vec::new(), 0);
        self.step_until(3000, "the player's own save", || {
            events.extend(self.borrow_events());
            waited += 1;
            if waited % 30 == 0 && self.word(MENUS) & RESULTS != 0 {
                self.press(CONFIRM);
            }
            unsafe { ffxu_save_borrow_state(self.g) == 0 }
        });
        events.extend(self.borrow_events());
        let now = self.block();
        let differ: Vec<_> = (0..BLOCK).filter(|&k| now[k] != own[k]).collect();
        eprintln!("OWN AGAIN: {} bytes differ: {events:?}", differ.len());
        assert!(differ.is_empty(), "not the guest's own block: {differ:x?}");
        let back = events.iter().find(|e| e["kind"] == "restored").expect("restored");
        assert_eq!((&back["differs"], &back["spoils"]["gil"]), (&0.into(), &0.into()));
    }
}

fn leave_for(p: &Play, r: &Recorded, how: &str, point: bool) {
    let (own, whole, story) = (p.pack(), p.block(), p.story());
    p.share(r, if how == "alone" { HOST } else { 0 }, point);
    assert_ne!(p.story(), story, "the host's save is live");
    let host = p.block();
    let others = (0..BLOCK).filter(|&k| whole[k] != host[k]).count();
    assert!(others > 1000, "not the host's block: {others} bytes differ");
    let abandoned = || p.events().iter().filter(|e| e.kind == ABANDONED).count();
    if how == "alone" {
        assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
        assert_eq!(unsafe { ffxu_request_save_abort(p.g) }, 1);
        // it begins by itself, and is the player's to finish, or to flee from
        p.step_until(3000, "the player's window", || p.word(WINDOW_OPEN) != 0);
        assert_eq!(unsafe { ffxu_save_borrow_state(p.g) }, 1, "given back under a battle");
        if point {
            p.leave(false);
        } else {
            p.f4_on();
            p.to_the_battles_end();
        }
        p.own_again(&whole);
        return p.close_menus();
    }
    // a load, the title and a map jump are refused in a battle, as in any other, and end no sharing: it is left first
    let load = || unsafe { ffxu_request_load_pack(p.g, own.as_ptr(), PACK as u32, 0) };
    let mut said = vec![0; 4096];
    let mut loaded = || unsafe { ffxu_take_save_load(p.g, said.as_mut_ptr(), 4096) };
    assert_eq!(load(), 1);
    assert_eq!(unsafe { ffxu_request_title(p.g) }, 1);
    unsafe { ffxu_request_map_jump(p.g, 0x46, 0) };
    (0..60).for_each(|_| p.step());
    assert_eq!(loaded(), -1);
    assert_eq!((p.memory(STATUS, 1)[0], abandoned()), (if point { 1 } else { 0x16 }, 0), "{}", p.results());
    let from = p.update();
    if how != "devsave" {
        let took = p.leave(how == "force");
        eprintln!("LEFT after {took} updates ({how}, point {point})");
        assert_eq!(p.told(END).map(|e| e.a), Some(ABORTED));
        p.own_again(&whole);
    }
    match how {
        "devsave" => assert_eq!(unsafe { ffxu_request_devsave(p.g, 7) }, 1),
        "title" => assert_eq!(unsafe { ffxu_request_title(p.g) }, 1),
        _ => {
            p.close_menus();
            assert_eq!(load(), 1);
            p.step_until(60, "the load", || loaded() == 1);
        }
    }
    let mut results = String::new();
    p.step_until(1800, how, || {
        results += &p.results();
        p.memory(STATUS, 1) == [0]
            && match how {
                // its map is the battle's own
                "devsave" => results.contains("developer save 7 map 70"),
                "title" => p.state()["map"] == 0x17,
                _ => p.story() == story && unsafe { ffxu_load_availability(p.g) } == 1,
            }
    });
    // the game goes on there
    (0..60).for_each(|_| p.step());
    eprintln!("LEFT for the {how} in {} updates", p.update() - from - 60);
    // one that had begun is told by its end alone
    assert_eq!((abandoned(), p.told(END).map(|e| e.a)), (usize::from(!point), Some(ABORTED)));
    assert_eq!(unsafe { ffxu_save_borrow_state(p.g) }, 0);
}

/// The play clock, the only bytes of a save block that move by themselves.
const PLAY_CLOCK: std::ops::Range<usize> = 0xbc..0xc0;

impl Play {
    /// The save block as it is now, without the play clock.
    fn block(&self) -> Vec<u8> {
        let mut block = self.memory(SAVE_BLOCK, BLOCK);
        block[PLAY_CLOCK].fill(0);
        block
    }

    fn borrow_events(&self) -> Vec<serde_json::Value> {
        let mut text = vec![0; 1 << 16];
        match unsafe { ffxu_take_save_borrow_events(self.g, text.as_mut_ptr(), 1 << 16) } {
            0 => Vec::new(),
            n if n > 0 => serde_json::from_str(&unsafe { CStr::from_ptr(text.as_ptr()) }.to_string_lossy()).unwrap(),
            n => panic!("ffxu_take_save_borrow_events: {n}"),
        }
    }
}

/// Lane B611: with the rules of a shared battle on, the game runs at its own speed and by itself, whatever is asked of it.
fn play_enforced(folder: &Path) {
    /// `g_PauseOn` and `g_PauseRequest`.
    const PAUSE: [u32; 2] = [0x0134_0828, 0x0134_0850];
    const POWERUP: u32 = 0x012f_b7cc;
    let r = recording();
    let p = Play::boot(folder, 109);
    assert!((unsafe { ffxu_set_speed(p.g, 4.0) } - 4.0).abs() < 1e-9);
    assert_eq!(unsafe { ffxu_battle_sync_enforce(p.g, 1) }, 1);
    // the tables two games compare: read with the game's start, and a battle changes nothing in them
    let tables = unsafe { ffxu_battle_sync_data_hash(p.g) };
    assert_ne!(tables, 0, "the battle tables");
    // no battle is shared yet: a pause is the player's
    (0..10).for_each(|_| p.step());
    assert!((unsafe { ffxu_speed_running(p.g) } - 4.0).abs() < 1e-9);
    p.arm();
    p.seat(seated(REMOTE, HOST));
    assert_eq!(p.drive(&r), 0);
    // the pause that is held lets go by itself
    p.free.set(true);
    p.wait(60, "the barrier", || p.told(READY).is_some());
    let runs = |what: &str| {
        assert_eq!(unsafe { ffxu_set_paused(p.g, 1) }, 0, "{what}: paused");
        assert_eq!((unsafe { ffxu_is_paused(p.g) }, PAUSE.map(|at| p.word(at)), p.word(POWERUP)), (0, [0; 2], 0), "{what}");
        assert!((unsafe { ffxu_speed(p.g) } - 4.0).abs() < 1e-9, "{what}: what was asked for is kept");
        assert!((unsafe { ffxu_speed_running(p.g) } - 1.0).abs() < 1e-9, "{what}: speed");
        let from = p.update();
        p.wait(20, what, || p.update() > from + 30);
    };
    runs("at the barrier");
    assert_eq!(unsafe { ffxu_battle_sync_go(p.g) }, 1);
    p.wait(120, "a party turn", || p.told(POINT).is_some());
    // the PC port's keys: F1 its speed booster, F2 Supercharge, F3 encounters
    for key in [0x3b, 0x3c] {
        p.press(key);
        runs("after a booster key");
    }
    for key in 1..0x3b {
        p.press(key);
    }
    runs("after every other key");
    assert_eq!(unsafe { ffxu_battle_sync_data_hash(p.g) }, tables);
    // over: the player's pause and speed are back
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
    p.wait(20, "the pause that was held", || unsafe { ffxu_is_paused(p.g) } == 1);
    p.free.set(false);
    p.step();
    p.step();
    assert!((unsafe { ffxu_speed_running(p.g) } - 4.0).abs() < 1e-9);
    eprintln!("ENFORCED: it ran at x1 by itself and is parked at x4 again");
    p.stop();
}

/// Lane B611: battles this game begins by their label, as a mod does for a fiend that touched somebody. A host's waits at
/// the barrier, a guest's is played at once; each has the first strike it was asked with, and the next one is not forced.
fn play_begun(folder: &Path) {
    const MENU_KEY: i64 = 0x2f;
    /// `g_BtlFirstAttack` and `g_BtlFirstAttackSet` (both i8).
    const FIRST_ATTACK: u32 = 0x0112_c9dc;
    const FORCED: u32 = 0x0112_a923;
    let label = recording().start.scene;
    let p = Play::boot(folder, 7);
    let begin = |label: u32, strike: i32| unsafe { ffxu_battle_sync_begin(p.g, label, strike) };
    let starts = || p.events().into_iter().filter(|e| e.kind == 1).collect::<Vec<_>>();
    assert_eq!(begin(label, 1), 2, "disarmed");
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0x03) }, 1);
    assert_eq!(begin(label, 3), 3, "no such first strike");
    for unknown in [0, label ^ 0xff, label ^ 0x7fff_0000, u32::MAX] {
        assert_eq!(begin(unknown, 1), 9, "{unknown:#x}");
    }
    p.press(MENU_KEY);
    p.step_until(120, "the menu", || p.word(MENUS) != 0);
    assert_eq!(begin(label, 1), 7, "a menu is open");
    p.close_menus();
    let own = p.block();
    for (n, (host, strike)) in [(true, 1i32), (false, 2), (true, -1)].into_iter().enumerate() {
        assert_eq!(unsafe { ffxu_battle_sync_hold(p.g, i32::from(host)) }, 1);
        assert_eq!(begin(label, strike), 0, "{n}: {}", p.state());
        // it waits, or the game has been asked by now
        assert!([5, 8].contains(&begin(label, strike)), "{n}: a second one");
        p.step_until(3000, "the begun battle", || starts().len() == n + 1);
        let (start, e) = (p.start().unwrap().0, starts()[n]);
        assert_eq!((e.a, e.b as i32, start.scene), (label, strike, label), "{n}");
        assert_eq!((start.encounter_a, start.encounter_b), (0, 0), "{n}: a random battle's type");
        assert_eq!(start.rules & 0x03, if host { 0x03 } else { 0x01 }, "{n}: only a held battle has the monsters' stream");
        assert_eq!(begin(label, 1), 5, "{n}: a battle runs");
        if host {
            p.step_until(3000, "the barrier", || p.events().iter().filter(|e| e.kind == READY).count() == n / 2 + 1);
            (0..60).for_each(|_| p.step());
            assert_eq!(p.memory(STATUS, 1), [0x16], "{n}: held");
            assert_eq!(unsafe { ffxu_battle_sync_go(p.g) }, 1);
        }
        p.step_until(3000, "the battle", || p.memory(STATUS, 1) == [1]);
        assert_eq!(p.memory(FORCED, 1), [0xff], "{n}: the next battle would be forced");
        let first = p.memory(FIRST_ATTACK, 1)[0];
        eprintln!("BEGUN {n}: host {host}, asked for strike {strike}, the battle has {first}");
        assert!(strike == -1 || i32::from(first) == strike, "{n}: strike {first}");
        // one is won, for what it brings the player's own save
        if n == 0 {
            p.f4_on();
            p.to_the_battles_end();
        } else {
            // it stays on from battle to battle, and one that always has a command on its way cannot be left
            p.f4_off();
            p.leave(false);
        }
        p.close_menus();
    }
    assert_eq!(p.events().iter().filter(|e| e.kind == 5).count(), 0, "refused");
    let differ = p.block().iter().zip(&own).filter(|(a, b)| a != b).count();
    assert!(differ > 0, "what was won is not in the player's own save");
    // a room that comes up: refused until the player stands in it, whatever is in the way
    assert_eq!(unsafe { ffxu_battle_sync_hold(p.g, 0) }, 1);
    assert_eq!(unsafe { ffxu_request_devsave(p.g, 7) }, 1);
    let mut said = Vec::new();
    // the room's own clock starts anew; the jump itself is over within an update
    p.step_until(600, "the move", || p.state()["event_frame"].as_u64().is_some_and(|n| n < 3));
    let from = p.update();
    p.step_until(4000, "the room", || {
        let answer = begin(label, 2);
        if said.last() != Some(&answer) {
            said.push(answer);
        }
        answer == 0
    });
    eprintln!("BEGUN: {} updates into the room, after the answers {said:?}", p.update() - from);
    assert!(said.len() > 1 && said.iter().all(|a| [0, 7, 12].contains(a)), "{said:?}");
    p.step_until(3000, "its battle", || starts().len() == 4);
    p.stop();
}

/// Start A, disarm, arm, start B before the game's next update: B is played, and nothing of A is written.
fn play_replaced_start(folder: &Path) {
    let a = recording();
    let p = Play::boot(folder, 109);
    let mut b = Recorded { start: a.start.clone(), block: a.block.clone(), turns: Vec::new(), commands: Vec::new(), ended: false };
    b.start.brnd[0] ^= 0xffff;
    b.start.rnd ^= 0xffff;
    // the play time's byte above the ones that move by themselves
    b.block[0xbf] ^= 1;
    p.arm();
    assert_eq!(p.drive(&a), 0);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
    p.arm();
    assert_eq!(p.drive(&b), 0);
    p.step_until(3000, "the driven battle's start", || p.status().running == 1);
    let (s, block) = p.start().unwrap();
    assert_eq!((s.brnd, s.rnd), (b.start.brnd, b.start.rnd), "another start's seed");
    assert_eq!(block[0xbf], b.block[0xbf], "another start's block");
    p.step_until(3000, "the barrier", || p.told(READY).is_some());
    assert_eq!(p.told(5), None, "the start that is played was told as refused");
    eprintln!("REPLACED START: the second one is played");
    p.stop();
}

/// A game that is behind gets a command that cannot be used, and the plain one after it, before the battle begins: the plain
/// one takes its place with nobody asked again. (A good one with a plain one behind it: [`play_commanded`].)
fn play_behind(folder: &Path) {
    let r = recording();
    let p = Play::guest(folder, &r, seated(REMOTE, 0));
    let battle = p.status().battle;
    let mut commands = r.commands.clone();
    commands.truncate(1);
    commands[0].2[0x10..0x14].fill(0xff);
    let at = Event { turn: commands[0].0, a: commands[0].1, point: commands[0].4, ..Event::default() };
    assert_eq!((p.submit(battle, &commands[0]), p.plain(battle, &at)), (0, 0), "a command, and the plain one behind it");
    p.through_the_barrier(0);
    let c = &commands[0];
    p.step_until(3000, "the menu point", || p.told(POINT).is_some());
    let from = p.update();
    p.step_until(600, "the turn after the bad command", || p.status().turn > c.0);
    let e = p.told(UNFIT).expect("the bad command is told");
    assert_eq!((e.turn, e.a, e.b, e.point), (c.0, c.1, 5, c.4));
    let given = p.commands()[0];
    assert_eq!((given.turn, given.actor, given.point, given.from, given.taken), (c.0, c.1, c.4, 1, 1));
    assert_eq!((given.block[3], given.gil), (0, 0), "the plain one");
    eprintln!("BEHIND: bad and plain before the menu point: the next turn came {} updates after it", p.update() - from);
    p.stop();
}

/// How the battle ends once that is decided (u8, 1: the party fell), and whether that is a game over (u8).
const END_FORCED: u32 = 0x0112_c9f1;
const GAME_OVER: u32 = 0x0112_c9f4;

/// The Game Over screen of a lost battle, which waits for the player: a developer save asked for there is refused with
/// the reason, and what was asked after it is answered. Once the screen is dismissed one is taken as ever.
fn play_game_over(folder: &Path) {
    let r = recording();
    assert_eq!(r.start.rules & 0x40, 0, "a lost battle is a game over");
    let p = Play::guest(folder, &r, seated(REMOTE, 0));
    p.through_the_barrier(0);
    p.step_until(3000, "a party turn", || p.told(POINT).is_some());
    // the party falls by the game's own end of a battle, at a turn that waits: no command is on its way
    assert_eq!(p.memory(STATUS, 1), [1]);
    for (at, value) in [(END_FORCED, 1u8), (STATUS, 2)] {
        assert_eq!(unsafe { ffxu_eval_write(p.g, at, &value, 1) }, 1);
    }
    p.step_until(1800, "the Game Over screen", || p.memory(STATUS, 1) == [0x1e] && p.memory(GAME_OVER, 1) != [0]);
    (0..120).for_each(|_| p.step());
    assert_eq!(unsafe { ffxu_load_availability(p.g) }, 11);
    p.results();
    assert_eq!(unsafe { ffxu_request_devsave(p.g, 7) }, 1);
    assert_eq!(unsafe { ffxu_request_battle_leave(p.g) }, 1);
    let mut said = String::new();
    p.step_until(30, "an answer to a developer save asked for in game over", || {
        said += &p.results();
        said.contains("battle leave refused")
    });
    eprintln!("GAME OVER: {said}");
    assert!(said.contains("err developer save refused: "), "{said}");
    assert_eq!((p.memory(STATUS, 1), p.status().running), (vec![0x1e], 1), "the screen stays");
    // it does not come back later either
    (0..120).for_each(|_| p.step());
    assert_eq!((p.memory(STATUS, 1), p.results().contains("developer save")), (vec![0x1e], false));
    for _ in 0..10 {
        if p.memory(STATUS, 1) == [0] {
            break;
        }
        p.press(CONFIRM);
        (0..60).for_each(|_| p.step());
    }
    assert_eq!(p.memory(STATUS, 1), [0], "the player dismissed it");
    assert_eq!(unsafe { ffxu_request_devsave(p.g, 7) }, 1);
    let mut said = String::new();
    p.step_until(1800, "the developer save", || {
        said += &p.results();
        said.contains("developer save 7 map 70")
    });
    (0..120).for_each(|_| p.step());
    p.stop();
}

// ---- a duel (lane mp-duel-six-actor-spike)

/// The duels' stage, and a duel's rules: ParityV1 and the duel's own.
const STAGE: u32 = 0x01a9_0005;
const DUEL_RULES: u32 = 0x21;
/// In the save block: the party (3) and the reserve (17), the shared commands, the items' IDs and counts.
const PARTIES: usize = 0x3d58;
const SHARED: usize = 0x3d6c;
const ITEM_IDS: usize = 0x3ecc;
const ITEM_COUNTS: usize = 0x40cc;
const ESCAPE_RULE: u32 = 0x0112_c9ff;
/// `g_BtlAbilityMap`: 0x1c bytes a character.
const ABILITY_MAP: u32 = 0x0113_5e00;
/// The battle's party (7), and the monster on the stage.
const BATTLE_PARTY: u32 = 0x0112_c895;
const HIDDEN: u32 = 0x14;
/// Where a model stands (`Ch_GetPos`), in its record.
const MODEL_POS: u32 = 0xc;
/// What a duelist does before it only attacks, each once: the window's command, what is picked in it, and whether it is for
/// the other team. All of them are for a group, which in a duel is a team.
const CHOICES: [(u16, u16, bool); 3] = [(0x3115, 0x3053, true), (0x3116, 0x3039, true), (0x3001, MEGA_POTION, false)];
const MEGA_POTION: u16 = 0x2003;
/// The lists of the open target window: how many, and the targets' bits.
const TARGETS: [(u32, u32); 2] = [(0x0133_d17c, 0x0133_d180), (0x0133_d1d0, 0x0133_d1d4)];

/// The save's own six, in two teams: those in front against the first three behind them.
fn teams(block: &mut [u8]) -> Duel {
    let mut lists: Vec<u8> = block[PARTIES..][..20].to_vec();
    let (front, behind) = lists.split_at_mut(3);
    behind.sort_by_key(|&c| (c > 6, c));
    assert!(front.iter().chain(&behind[..3]).all(|&c| c <= 6), "six are there: {front:?} {behind:?}");
    let (team_a, team_b) = ([front[0], front[1], front[2]], [behind[0], behind[1], behind[2]]);
    block[PARTIES..][..20].copy_from_slice(&lists);
    let mut bag_b = [0; 0x150];
    bag_b[..0xe0].copy_from_slice(&block[ITEM_IDS..][..0xe0]);
    bag_b[0xe0..].copy_from_slice(&block[ITEM_COUNTS..][..0x70]);
    let shared_b = block[SHARED..][..0x20].try_into().unwrap();
    let given = team_a.iter().chain(&team_b).fold(0, |m, c| m | 1 << c);
    let abilities = std::array::from_fn(|c| [0xc0 | c as u8; 0x1c]);
    Duel { team_a, team_b, given, flags: 0, shared_b, bag_b, abilities }
}

fn duel_start() -> Start {
    Start {
        battle: 0,
        update: 0,
        scene: STAGE,
        first_strike: -1,
        encounter_a: 0,
        encounter_b: 0,
        rules: DUEL_RULES,
        seed_digest: 0,
        block_digest: 0,
        block_len: 0,
        brnd: std::array::from_fn(|k| 0x0101_4207u32.wrapping_mul(2 * k as u32 + 1)),
        rnd: 0x1357_9bdf,
        rnd2: 0x0246_8ace,
        rand_fixed: 0x5a5a,
    }
}

impl Play {
    fn duel(&self) -> DuelState {
        let mut d = DuelState::default();
        assert_eq!(unsafe { ffxu_battle_sync_duel(self.g, &mut d) }, 1);
        d
    }

    fn actor(&self, i: u32, o: u32, len: usize) -> Vec<u8> {
        self.memory(self.word(CHR_TOP) + 0xf90 * i + o, len)
    }

    fn vector(&self, addr: u32) -> [f32; 4] {
        let b = self.memory(addr, 16);
        std::array::from_fn(|k| f32::from_le_bytes(b[4 * k..4 * k + 4].try_into().unwrap()))
    }

    /// In the battle, with HP, not KO'd, fled or stone.
    fn stands(&self, i: u32) -> bool {
        self.hp(i) as i32 > 0 && self.actor(i, 0xdc8, 1) == [1] && self.actor(i, 0xdcc, 3) == [0; 3]
    }

    /// Everything a duel needs, up to its battle's start.
    fn challenge(&self, start: &Start, block: &[u8], d: &Duel, seats: [u8; 0x1c]) {
        self.ask_for_duel(start, block, d, seats);
        self.step_until(3000, "the duel's start", || self.status().running == 1);
        assert_eq!(self.duel(), DuelState { stage: 1, forfeit: 3, ..DuelState::default() });
    }

    fn ask_for_duel(&self, start: &Start, block: &[u8], d: &Duel, seats: [u8; 0x1c]) {
        self.arm();
        self.seat(seats);
        assert_eq!(unsafe { ffxu_request_save_borrow(self.g, block.as_ptr(), BLOCK as u32, 0) }, 1);
        assert_eq!(unsafe { ffxu_battle_sync_drive_duel(self.g, start, d, block.as_ptr(), BLOCK as u32, 0) }, 0);
    }

    /// The six as they stand at the barrier.
    fn check_six(&self, d: &Duel) {
        let six: Vec<u32> = d.team_a.iter().chain(&d.team_b).map(|&c| c.into()).collect();
        assert_eq!(self.duel(), DuelState { stage: 2, result: 0, forfeit: 3, hidden: 1 << HIDDEN });
        let party: Vec<u8> = six.iter().map(|&c| c as u8).chain([0xff]).collect();
        assert_eq!(self.memory(BATTLE_PARTY, 7), party);
        for &c in &six {
            assert_eq!(self.memory(ABILITY_MAP + 0x1c * c, 0x1c), d.abilities[c as usize], "{c}'s own record");
        }
        let mut at = Vec::new();
        for (&c, k) in six.iter().zip(0u8..) {
            assert!(self.stands(c), "{c} stands");
            assert_eq!(self.actor(c, 0x4fd, 2), [3, k], "{c}'s place");
            assert_ne!(self.word(self.word(CHR_TOP) + 0xf90 * c), 0, "{c} has a model");
            let p = self.vector(self.word(self.word(CHR_TOP) + 0xf90 * c) + MODEL_POS);
            let angle = f32::from_le_bytes(self.actor(c, 0x514, 4).try_into().unwrap());
            let shows = self.actor(c, 0x16, 4);
            eprintln!("DUEL: {c} at place {k}: {:.1} {:.1} {:.1}, faces {angle:.3}, shows {shows:?}, HP {}", p[0], p[1], p[2], self.hp(c));
            at.push((p, angle));
        }
        for k in 0..3 {
            // the same middle between each and its mirror image, and each looks across it
            let middle = |k: usize| [0, 2].map(|c| (at[k].0[c] + at[k + 3].0[c]) / 2.0);
            assert!(middle(k).iter().zip(middle(0)).all(|(a, b)| (a - b).abs() < 0.1), "{k}: {:?} {:?}", middle(k), middle(0));
        }
        let centre = |of: &[([f32; 4], f32)]| [0, 2].map(|c| of.iter().map(|p| p.0[c]).sum::<f32>() / 3.0);
        for (k, (p, angle)) in at.iter().enumerate() {
            let to = centre(if k < 3 { &at[3..] } else { &at[..3] });
            let want = (to[1] - p[2]).atan2(to[0] - p[0]);
            assert!((angle - want).abs() < 0.01, "{k} faces {angle}, the others are at {want}");
        }
        assert_eq!(self.actor(HIDDEN, 0xdc8, 1), [0], "the monster is in no battle");
        assert_eq!(self.actor(HIDDEN, 0x17, 2), [0, 0], "nor to be seen");
    }

    /// The menu points of a duel, each answered with the first of [`CHOICES`] the actor has and has not used, else an
    /// attack on the first foe who stands. Until it is over, or `most` were answered; what was chosen.
    fn fight(&self, d: &Duel, most: usize) -> Vec<(u32, u32, u16)> {
        let battle = self.status().battle;
        let mut seen = self.told(BEGAN).unwrap().seq;
        let mut chosen: Vec<(u32, u32, u16)> = Vec::new();
        for _ in 0..30000 {
            if self.status().running == 0 || chosen.len() == most {
                return chosen;
            }
            self.step();
            let points: Vec<_> = self.since(&mut seen).into_iter().filter(|e| e.kind == POINT).collect();
            for at in points {
                assert_eq!(at.b, u32::from(REMOTE), "the seat of {}", at.a);
                let [friends, foes] = self.standing(d, at.a);
                // both sides at once is no choice of any menu
                let both = block_of(at.a, &[(0x3001, MEGA_POTION, friends | foes)]);
                assert!(self.offer(battle, &at, &both, 0, &mut seen).is_some());
                let used = |id: u16| chosen.iter().any(|c| (c.1, c.2) == (at.a, id));
                let picked = CHOICES.into_iter().filter(|c| !used(c.1)).find(|&(window, id, theirs)| {
                    let block = block_of(at.a, &[(window, id, if theirs { foes } else { friends })]);
                    self.offer(battle, &at, &block, 0, &mut seen).is_none()
                });
                if picked.is_none() {
                    let one = block_of(at.a, &[(0x3000, 0xff, 1 << foes.trailing_zeros())]);
                    assert_eq!(self.offer(battle, &at, &one, 0, &mut seen), None, "an attack of {}", at.a);
                }
                chosen.push((at.turn, at.a, picked.map_or(0x3000, |c| c.1)));
            }
        }
        panic!("no end: {:?} {}", self.duel(), self.state());
    }

    /// Those of the actor's own team and of the other who stand, a bit each.
    fn standing(&self, d: &Duel, actor: u32) -> [u32; 2] {
        let bits = |of: [u8; 3]| of.into_iter().filter(|&c| c != 0xff && self.stands(c.into())).fold(0u32, |m, c| m | 1 << c);
        let sides = [bits(d.team_a), bits(d.team_b)];
        if d.team_a.contains(&(actor as u8)) { sides } else { [sides[1], sides[0]] }
    }

    /// The field again, with the player's own save.
    fn after_the_duel(&self, own: &[u8], map: &[u8]) {
        assert_eq!((self.duel().stage, self.memory(ESCAPE_RULE, 1)), (3, vec![0]));
        let mut n = 0;
        self.step_until(3000, "the player's own save", || {
            n += 1;
            if n % 30 == 0 && self.word(MENUS) & RESULTS != 0 {
                self.press(CONFIRM);
            }
            unsafe { ffxu_save_borrow_state(self.g) == 0 }
        });
        let now = self.block();
        let differ: Vec<_> = (0..BLOCK).filter(|&k| now[k] != own[k]).collect();
        assert!(differ.is_empty(), "not the player's own block: {differ:x?}");
        assert!(self.memory(ABILITY_MAP, 7 * 0x1c) == map, "not the player's own records");
        assert_eq!(self.state()["map"].as_u64().map(|m| m != 0x17), Some(true), "no game over");
    }
}

/// The challenger's game: a duel of its save's own six to its end.
fn play_duel(folder: &Path) {
    let p = Play::boot(folder, 109);
    let (own, map) = (p.block(), p.memory(ABILITY_MAP, 7 * 0x1c));
    let mut block = p.memory(SAVE_BLOCK, BLOCK);
    let d = teams(&mut block);
    let start = duel_start();
    // an ordinary start never is one, and a duel needs the rule, the stage and its teams in the block
    let keeping = |s: &Start, d: &Duel, keep| unsafe { ffxu_battle_sync_drive_duel(p.g, s, d, block.as_ptr(), BLOCK as u32, keep) };
    let ask = |s: &Start, d: &Duel| keeping(s, d, 0);
    assert_eq!(unsafe { ffxu_battle_sync_drive_start(p.g, &start, block.as_ptr(), BLOCK as u32, 0) }, 4);
    assert_eq!(ask(&Start { rules: 1, ..start.clone() }, &d), 4);
    assert_eq!(ask(&Start { rules: 0x20, ..start.clone() }, &d), 4, "no ParityV1");
    assert_eq!(ask(&Start { first_strike: 1, ..start.clone() }, &d), 3);
    assert_eq!(ask(&Start { encounter_a: 1, ..start.clone() }, &d), 3);
    assert_eq!(ask(&Start { encounter_b: 1, ..start.clone() }, &d), 3);
    assert_eq!(keeping(&start, &d, 2), 3, "the player's own names");
    assert_eq!(unsafe { ffxu_battle_sync_duel_forfeit(p.g, 0) }, 0, "nothing was accepted");
    assert_eq!(ask(&Start { scene: STAGE + 1, ..start.clone() }, &d), 3);
    assert_eq!(ask(&start, &Duel { team_a: d.team_b, team_b: d.team_a, ..d.clone() }), 3);
    p.challenge(&start, &block, &d, seated(REMOTE, 0));
    p.step_until(3000, "the barrier", || p.told(READY).is_some());
    p.check_six(&d);
    p.through_the_barrier(20);
    let chosen = p.fight(&d, usize::MAX);
    p.tell_duel(&chosen);
    CHOICES.iter().for_each(|c| assert!(chosen.iter().any(|did| did.2 == c.1), "nobody chose {:#x}", c.1));
    p.after_the_duel(&own, &map);
    p.stop();
}

impl Play {
    fn tell_duel(&self, chosen: &[(u32, u32, u16)]) {
        let turns = self.turns();
        for t in &turns {
            let did = chosen.iter().find(|c| c.0 == t.0).map_or(0, |c| c.2);
            eprintln!("  turn {} actor {} hash {:08x} {did:#x}", t.0, t.1, t.2);
        }
        let end = self.told(END).expect("the end");
        eprintln!("DUEL: {} turns, end {:?}, {:?}", turns.len(), (end.a, end.b, end.c), self.duel());
        assert_eq!((end.a, end.b, end.c), (1, 2, 0), "a win to the game, and no game over");
        assert!((1..=3).contains(&self.duel().result));
        for of in [0u32..7, 7..0x1f] {
            let took = turns.iter().filter(|t| of.contains(&t.1)).count();
            assert_eq!(took > 0, of.start == 0, "only the six have turns");
        }
    }
}

/// The other duelist's game: another save in another room, other random streams, a longer wait at the barrier, and team
/// B's windows open, as they are its player's. The same start and commands make the same duel.
fn play_duel_there(folder: &Path) {
    let r = recording();
    let p = Play::boot(folder, 7);
    assert_eq!(unsafe { ffxu_eval_write(p.g, BRND, [0x5a; 68 * 4].as_ptr(), 68 * 4) }, 1);
    let (own, map) = (p.block(), p.memory(ABILITY_MAP, 7 * 0x1c));
    let d = teams(&mut r.block.clone());
    let mut seats = seated(REMOTE, 0);
    d.team_b.iter().for_each(|&c| seats[usize::from(c)] = LOCAL);
    p.challenge(&r.start, &r.block, &d, seats);
    p.step_until(3000, "the barrier", || p.told(READY).is_some());
    p.check_six(&d);
    p.through_the_barrier(300);
    let battle = p.status().battle;
    let mut seen = p.told(BEGAN).unwrap().seq;
    let mut opened = 0;
    p.step_until(30000, "the duel's end", || {
        for at in p.since(&mut seen) {
            opened += usize::from(at.kind == MENU);
            assert_ne!(at.kind, UNFIT, "{at:?}");
            if at.kind == POINT {
                let c = r.commands.iter().find(|c| is_for(c, &at)).unwrap_or_else(|| panic!("no command for {at:?}"));
                assert_eq!(p.submit(battle, c), 0);
            }
        }
        p.status().running == 0
    });
    p.tell_duel(&[]);
    assert_eq!(p.turns(), r.turns);
    let theirs = r.commands.iter().filter(|c| d.team_b.contains(&(c.1 as u8))).count();
    assert!(theirs > 0 && opened == theirs, "{opened} windows for {theirs} choices of team B");
    p.after_the_duel(&own, &map);
    p.stop();
}

/// Each turn's hash again, from what the recording says went into it and the protocol's layout.
fn check_duel_hashes(path: &Path) {
    let fnv = |h: u32, b: &[u8]| b.iter().fold(h, |h, &b| (h ^ u32::from(b)).wrapping_mul(0x0100_0193));
    let r = Recorded::read(path);
    let bag = |block: &[u8]| [&block[ITEM_IDS..][..0xe0], &block[ITEM_COUNTS..][..0x70]].concat();
    let bags = [bag(&r.block), teams(&mut r.block.clone()).bag_b.to_vec()].concat();
    let text = std::fs::read_to_string(path).unwrap();
    let lines = text.lines().map(|l| serde_json::from_str::<serde_json::Value>(l).unwrap());
    let states: Vec<_> = lines.filter(|l| l["kind"] == "turn").map(|l| unhex(&l["state"])).collect();
    assert!(!states.is_empty() && states.len() == r.turns.len());
    for (state, turn) in states.iter().zip(&r.turns) {
        // 0x33 bytes a live actor (its slot, then what is hashed), two and one of the battle, under ParityV2 the monsters'
        // private word, 8 more an actor, the forfeit
        let battle = if r.start.rules & 2 != 0 { 7 } else { 3 };
        let n = (state.len() - battle - 1) / (0x33 + 8);
        assert_eq!(state.len(), n * (0x33 + 8) + battle + 1);
        let (actors, rest) = state.split_at(n * 0x33);
        let h = actors.chunks(0x33).fold(0x811c_9dc5, |h, a| fnv(h, &a[1..]));
        let h = fnv(fnv(h, &rest[..battle]), &rest[battle..battle + 8 * n]);
        assert_eq!(fnv(fnv(h, &bags), &rest[battle + 8 * n..]), turn.2, "turn {}", turn.0);
    }
}

/// The other ways out of a duel, one after another in one game, and a battle of the player's own after each.
fn play_duel_out(folder: &Path, hows: &str) {
    let p = Play::boot(folder, 109);
    for how in hows.split('-') {
        leave_duel(&p, how);
        // the last one's next battle is played to its end
        play_the_next_battle(&p, hows.ends_with(how));
        p.back_to(109);
    }
    p.stop();
}

fn leave_duel(p: &Play, how: &str) {
    p.afresh();
    let (own, map) = (p.block(), p.memory(ABILITY_MAP, 7 * 0x1c));
    let mut block = p.memory(SAVE_BLOCK, BLOCK);
    let d = teams(&mut block);
    if how == "off" {
        return play_duel_off(p, &block, &d, &own, &map);
    }
    p.challenge(&duel_start(), &block, &d, seated(REMOTE, 0));
    let mut want = (1, 0);
    match how {
        // before Go: nobody has to be there for it
        "early" => {
            p.step_until(3000, "the barrier", || p.told(READY).is_some());
            assert_eq!(unsafe { ffxu_battle_sync_duel_forfeit(p.g, 2) }, 1);
            assert_eq!(unsafe { ffxu_battle_sync_go(p.g) }, 1);
            want.1 = 3;
        }
        "left" => {
            p.through_the_barrier(0);
            p.fight(&d, 2);
            assert_eq!(unsafe { ffxu_battle_sync_duel_forfeit(p.g, 1) }, 1);
            assert_eq!(unsafe { ffxu_battle_sync_duel_forfeit(p.g, 0) }, 0);
            want.1 = 5;
        }
        "escape" => {
            p.through_the_barrier(0);
            p.step_until(3000, "a turn", || p.told(POINT).is_some());
            let at = p.told(POINT).unwrap();
            let mut seen = at.seq;
            let taken = block_of(at.a, &[(0x3002, 6, 0)]);
            assert_eq!(p.offer(at.battle, &at, &taken, 0, &mut seen), Some(2), "no Switch");
            let escape = block_of(at.a, &[(0x3003, 0xff, 1 << at.a)]);
            assert_eq!(p.offer(at.battle, &at, &escape, 0, &mut seen), None);
            want.1 = if d.team_a.contains(&(at.a as u8)) { 4 } else { 5 };
        }
        // Flee marks everyone of both teams as fled: it is the side whose command it was that gives up
        "flee" => {
            p.through_the_barrier(0);
            let battle = p.status().battle;
            let mut seen = p.told(BEGAN).unwrap().seq;
            let mut by = None;
            for _ in 0..9000 {
                p.step();
                let Some(at) = p.since(&mut seen).into_iter().find(|e| e.kind == POINT) else { continue };
                let [friends, foes] = p.standing(&d, at.a);
                if p.offer(battle, &at, &block_of(at.a, &[(0x3114, 0x3018, friends)]), 0, &mut seen).is_none() {
                    by = Some(at.a as u8);
                    break;
                }
                let one = block_of(at.a, &[(0x3000, 0xff, 1 << foes.trailing_zeros())]);
                assert_eq!(p.offer(battle, &at, &one, 0, &mut seen), None);
            }
            want.1 = if d.team_a.contains(&by.expect("somebody who can flee")) { 4 } else { 5 };
        }
        // the player's load: the battle is thrown away
        _ => {
            p.through_the_barrier(0);
            p.step_until(3000, "a turn", || p.told(POINT).is_some());
            p.leave(false);
            want.0 = ABORTED;
        }
    }
    p.step_until(9000, "the duel's end", || p.status().running == 0);
    let end = p.told(END).unwrap();
    eprintln!("DUEL OUT {how}: {:?} {:?}", (end.a, end.b, end.c), p.duel());
    assert_eq!((end.a, p.duel().result), want);
    p.step_until(3000, "the field", || p.memory(STATUS, 1) == [0]);
    p.after_the_duel(&own, &map);
}

/// The player's next battle is the game's: monsters to fight, three in front, everyone's commands.
fn play_the_next_battle(p: &Play, to_its_end: bool) {
    p.close_menus();
    assert_eq!(unsafe { ffxu_request_battle(p.g, 6, 0, 0) }, 1);
    p.step_until(3000, "the next battle", || p.word(WINDOW_OPEN) != 0);
    assert_eq!(p.memory(BATTLE_PARTY + 3, 4), [0xff; 4]);
    assert!(p.stands(HIDDEN));
    if to_its_end {
        p.f4_on();
        p.to_the_battles_end();
    } else {
        p.leave(false);
    }
    p.close_menus();
}

/// The sharing ends when the duel is accepted and has not started: nothing starts, and the save goes back. (The game is
/// asked for the stage and starts it within one step, so a disarm between those two is in drive.rs's own tests.)
fn play_duel_off(p: &Play, block: &[u8], d: &Duel, own: &[u8], map: &[u8]) {
    p.ask_for_duel(&duel_start(), block, d, seated(REMOTE, 0));
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
    assert_eq!(unsafe { ffxu_request_save_abort(p.g) }, 1);
    for _ in 0..120 {
        p.step();
        assert_eq!((p.memory(STATUS, 1), p.duel().stage), (vec![0], 0), "the stage started");
    }
    assert_eq!((p.memory(REQUESTED, 1), unsafe { ffxu_save_borrow_state(p.g) }), (vec![0], 0));
    assert!(p.block() == own && p.memory(ABILITY_MAP, 7 * 0x1c) == map, "not the player's own");
}

/// The game's own windows for a member of each team: its target window opens on the other team, and holds the three of
/// them and nobody of the stage.
fn play_duel_windows(folder: &Path) {
    let p = Play::boot(folder, 109);
    let mut block = p.memory(SAVE_BLOCK, BLOCK);
    let d = teams(&mut block);
    p.f4_on();
    p.challenge(&duel_start(), &block, &d, seated(LOCAL, 0));
    p.through_the_barrier(0);
    assert!(!p.auto_battle(), "the auto-battle that was on is off in the duel");
    let mut teams = [false; 2];
    for _ in 0..8 {
        if teams == [true; 2] || p.status().running == 0 {
            break;
        }
        p.step_until(3000, "a window", || p.word(WINDOW_OPEN) != 0);
        (0..30).for_each(|_| p.step());
        let chosen = p.commands().len();
        p.press(F4);
        (0..30).for_each(|_| p.step());
        assert!(!p.auto_battle() && p.word(WINDOW_OPEN) != 0 && p.commands().len() == chosen, "F4 chooses nothing in a duel");
        let actor = p.word(WINDOW_OPEN).trailing_zeros() as u8;
        let mine = usize::from(d.team_b.contains(&actor));
        let bits = |of: [u8; 3]| of.iter().filter(|c| p.stands(u32::from(**c))).map(|c| 1 << c).collect::<Vec<u32>>();
        let sides = [bits([d.team_a, d.team_b][mine]), bits([d.team_a, d.team_b][1 - mine])];
        let before = p.commands().len();
        p.act(Pick(0x3000));
        let listed = TARGETS.map(|(n, at)| (0..p.u16(n).into()).map(|k: u32| p.word(at + 4 * k)).collect::<Vec<_>>());
        let sort = |mut v: Vec<u32>| {
            v.sort_unstable();
            v
        };
        let aimed = p.word(AIMED);
        eprintln!("DUEL WINDOW: actor {actor}: {listed:x?}, aims at {aimed:#x}");
        assert_eq!(listed.map(sort), sides.clone().map(sort), "actor {actor}");
        assert!(sides[1].contains(&aimed), "it opens on a foe");
        // what the HUD tells a pick by (`BattleSides.PlayerChooses`): the window is open all through it, and shut after it,
        // while the level it was made on stays a target's (kind 1) in memory
        assert_eq!(p.word(WINDOW_OPEN), 1 << actor, "{actor} picks a target in its window");
        p.press(CONFIRM);
        p.step_until(60, "the attack", || p.commands().len() > before);
        let c = p.commands()[before];
        assert_eq!((c.actor, &c.block[8..10], &c.block[16..20]), (actor.into(), &[0, 0x30][..], &aimed.to_le_bytes()[..]));
        assert_eq!(p.word(WINDOW_OPEN), 0, "{actor} has chosen");
        teams[mine] = true;
    }
    assert_eq!(teams, [true; 2], "a window for each team");
    // a group is a whole team, the own one first for an item that heals
    p.step_until(3000, "a window", || p.word(WINDOW_OPEN) != 0);
    (0..30).for_each(|_| p.step());
    let actor = p.word(WINDOW_OPEN).trailing_zeros();
    let sides = p.standing(&d, actor);
    let before = p.commands().len();
    p.act(Pick(0x3001));
    p.act(Pick(MEGA_POTION));
    let listed = TARGETS.map(|(n, at)| (0..p.u16(n).into()).map(|k: u32| p.word(at + 4 * k)).collect::<Vec<_>>());
    eprintln!("DUEL WINDOW: actor {actor}, a group: {listed:x?}, aims at {:#x}", p.word(AIMED));
    assert_eq!((listed, p.word(AIMED)), (sides.map(|s| vec![s]), sides[0]));
    p.press(CONFIRM);
    p.step_until(60, "the item", || p.commands().len() > before);
    assert_eq!(p.commands()[before].block[16..20], sides[0].to_le_bytes());
    p.stop();
}

/// Records a duel on one game and plays it again on another.
#[test]
fn a_duel_of_six_is_the_same_on_two_games() {
    const TEST: &str = "a_duel_of_six_is_the_same_on_two_games";
    match as_child() {
        Some((k, folder)) if k == "duel" => return play_duel(&folder),
        Some((k, folder)) if k == "duel-there" => return play_duel_there(&folder),
        Some((k, _)) => panic!("no child {k}"),
        None => {}
    }
    if !has_game(TEST) {
        return;
    }
    let recordings = Recordings::new("duel");
    let (here, there) = (recordings.0.join("here.jsonl"), recordings.0.join("there.jsonl"));
    run_child(TEST, "duel", "duel", &[(RECORD, &here)]);
    run_child(TEST, "duel-there", "duel-there", &[(RECORDING, &here), (RECORD, &there)]);
    [here, there].iter().for_each(|path| check_duel_hashes(path));
}

// ---- Overdrives in a duel, under both parity rules (lane mp-duel-engine)

/// Who uses an Overdrive at their first menu point: the window's command, the Overdrive, whether it is for the whole other
/// team, and whether it has a mini-game. Tidus is on team A; Auron and Kimahri are on team B. (Auron's 0x3064 would throw
/// its target out of the battle, and who is out of it has given the duel up for their team, as on the desktop.)
const LIMITS: [(u32, u16, u16, bool, bool); 3] =
    [(0, 0x3119, 0x3060, false, true), (2, 0x311b, 0x3065, true, true), (3, 0x311a, 0x3068, false, false)];
/// Both parity rules and the duel's.
const DUEL_RULES_V2: u32 = 0x23;
/// A character's record in the save block, and in it the HP and their most, twice (u32), the gauge and its full mark (u8).
const PLY: usize = 0x55cc;
const PLY_LEN: usize = 0x94;
const PLY_HP: [usize; 2] = [0x1c, 0x24];
const PLY_GAUGE: usize = 0x39;
/// The state of Tidus' bar and of Auron's sequence (i16): 4 while it is played.
const BAR: u32 = 0x0133_d734;
const SEQUENCE: u32 = 0x0133_d6f4;

/// The duelists with full gauges, and HP that outlast an Overdrive.
fn with_full_gauges(block: &mut [u8]) {
    for chr in 0..7 {
        let ply = &mut block[PLY + PLY_LEN * chr..][..PLY_LEN];
        PLY_HP.iter().for_each(|&o| ply[o..o + 4].copy_from_slice(&12_000u32.to_le_bytes()));
        ply[PLY_GAUGE] = ply[PLY_GAUGE + 1];
    }
}

impl Play {
    fn limits(&self) -> Limits {
        let mut s = Limits::default();
        assert_eq!(unsafe { ffxu_overdrive_sync_status(self.g, &mut s) }, 1);
        s
    }

    /// Every mini-game's result so far.
    fn limit_results(&self) -> Vec<LimitEvent> {
        let mut out = [unsafe { std::mem::zeroed::<LimitEvent>() }; 32];
        let mut lost = 0;
        let n = unsafe { ffxu_overdrive_sync_events(self.g, 0, out.as_mut_ptr(), 32, &mut lost) };
        assert_eq!(lost, 0);
        out[..usize::try_from(n).unwrap()].iter().filter(|e| e.kind == 2).copied().collect()
    }

    fn arm_limits(&self, local: u32) {
        // never by the clock: a loaded machine is slow
        assert_eq!(unsafe { ffxu_overdrive_sync_arm(self.g, 1, 600_000) }, 1);
        assert_eq!(unsafe { ffxu_overdrive_sync_set_local_actors(self.g, local) }, 1);
    }

    /// The mini-game that is up, played as a player does, by keys alone: a press of the bar as its marker comes to the
    /// zone (how early is learnt from the misses), or the sequence button by button.
    fn play_limit(&self) {
        let half = |a: u32| self.u16(a) as i16;
        let mut leads = [2, 3, 1, 4, 5, 0].into_iter().cycle();
        let mut lead = leads.next().unwrap();
        for _ in 0..2000 {
            unsafe { ffxu_overdrive_sync_heartbeat(self.g) };
            if self.limits().chr < 0 {
                return;
            }
            if half(BAR) == 4 {
                let at = |o: u32| i32::from(half(BAR + 2 + o));
                let next = at(0xc) + lead * at(0xe);
                if at(0xe) > 0 && (at(6)..=at(8)).contains(&next) {
                    self.press(CONFIRM);
                    lead = leads.next().unwrap();
                    continue;
                }
            } else if half(SEQUENCE) == 4 {
                let done = half(0x0133_d6fc);
                let key = match self.u16(self.word(0x0133_d704) + 2 * done as u32) {
                    0x1000 => 0xc8,
                    0x2000 => 0xcd,
                    0x4000 => 0xd0,
                    0x8000 => 0xcb,
                    0x0004 => 0x1f,
                    0x0008 => 0x20,
                    0x0001 => 0xc9,
                    0x0002 => 0xd1,
                    0x0010 => 0x2f,
                    0x0020 => 0x2e,
                    0x0040 => 0x2d,
                    0x0080 => 0x2c,
                    button => panic!("button {button:#x}"),
                };
                self.press(key);
                continue;
            }
            self.step();
        }
        panic!("the mini-game never ends: {:?}", self.limits());
    }

    /// A duel up to Go in which this game plays the mini-games of the characters in `local`.
    fn challenge_with_limits(&self, start: &Start, block: &[u8], d: &Duel, local: u32, hold: u32) {
        self.arm_limits(local);
        self.challenge(start, block, d, seated(REMOTE, 0));
        self.step_until(3000, "the barrier", || self.told(READY).is_some());
        self.check_six(d);
        self.through_the_barrier(hold);
        assert_eq!((self.limits().running, self.limits().local_actors), (1, local));
    }
}

/// The challenger's game: everyone in [`LIMITS`] uses their Overdrive, the mini-games are played here, and the rest attack.
fn play_duel_limits(folder: &Path) {
    let p = Play::boot(folder, 109);
    let (own, map) = (p.block(), p.memory(ABILITY_MAP, 7 * 0x1c));
    // what C# makes a team of is what is in memory
    let (mut save, mut tables) = (vec![0u8; BLOCK], vec![0u8; 3272]);
    let facts = |save: &mut [u8], tables: &mut [u8], len| unsafe {
        ffxu_battle_sync_duel_facts(p.g, save.as_mut_ptr(), BLOCK as u32, tables.as_mut_ptr(), len)
    };
    assert_eq!((facts(&mut save, &mut tables, 3271), facts(&mut save, &mut tables, 3272)), (0, 1));
    assert!(save == p.memory(SAVE_BLOCK, BLOCK), "the live save");
    assert_eq!(tables[3268..], [3, 0, 0, 0], "both tables were read");
    assert!(tables[3072..3268] == map[..], "the game's own sums");
    assert!(tables[..1024].chunks(4).any(|k| k[2] != 0) && tables[1024..3072].chunks(8).any(|a| a[0] != 0));

    let mut block = p.memory(SAVE_BLOCK, BLOCK);
    with_full_gauges(&mut block);
    let d = teams(&mut block);
    let start = Start { rules: DUEL_RULES_V2, ..duel_start() };
    p.challenge_with_limits(&start, &block, &d, 0x7f, 20);
    let battle = p.status().battle;
    let mut seen = p.told(BEGAN).unwrap().seq;
    let mut used = Vec::new();
    for _ in 0..30000 {
        if p.status().running == 0 {
            break;
        }
        if p.limits().chr >= 0 {
            p.play_limit();
        }
        p.step();
        unsafe { ffxu_overdrive_sync_heartbeat(p.g) };
        let Some(at) = p.since(&mut seen).into_iter().find(|e| e.kind == POINT) else { continue };
        let foes = p.standing(&d, at.a)[1];
        let foe = 1 << foes.trailing_zeros();
        let limit = LIMITS.iter().find(|l| l.0 == at.a && !used.contains(&at.a));
        let block = limit.map_or_else(
            || block_of(at.a, &[(0x3000, 0xff, foe)]),
            |&(_, window, id, all, _)| block_of(at.a, &[(window, id, if all { foes } else { foe })]),
        );
        assert_eq!(p.offer(battle, &at, &block, 0, &mut seen), None, "{} with {limit:x?}", at.a);
        if limit.is_some() {
            used.push(at.a);
        }
    }
    assert_eq!(used.len(), LIMITS.len(), "each of them had a turn: {used:?}");
    let results = p.limit_results();
    let mut played: Vec<u32> = results.iter().map(|r| r.chr).collect();
    played.sort_unstable();
    assert_eq!(played, LIMITS.iter().filter(|l| l.4).map(|l| l.0).collect::<Vec<_>>(), "{results:?}");
    assert!(results.iter().all(|r| (r.remote, r.from, r.seq) == (0, 1, 1) && r.count > 0), "played here: {results:?}");
    let told: Vec<_> = results.iter().map(|r| serde_json::json!([r.chr, r.count, r.x.to_bits(), r.y.to_bits()])).collect();
    eprintln!("DUEL LIMITS: {used:?}, chr count x y {told:?}, {} turns", p.turns().len());
    std::fs::write(limits_file(&PathBuf::from(std::env::var_os(RECORD).unwrap())), serde_json::to_string(&told).unwrap()).unwrap();
    p.tell_duel(&[]);
    assert_eq!(unsafe { ffxu_overdrive_sync_arm(p.g, 0, 0) }, 1);
    p.after_the_duel(&own, &map);
    p.stop();
}

/// Where the results are kept, beside the recording.
fn limits_file(recording: &Path) -> PathBuf {
    recording.with_extension("limits")
}

/// The other duelist's game: another save, other random streams, a longer wait. It is held in both mini-games until the
/// results of the first game come, and its duel is the same one, turn by turn.
fn play_duel_limits_there(folder: &Path) {
    let r = recording();
    let kept = std::fs::read_to_string(limits_file(Path::new(&std::env::var_os(RECORDING).unwrap()))).unwrap();
    let results: Vec<[u64; 4]> = serde_json::from_str(&kept).unwrap();
    let p = Play::boot(folder, 7);
    assert_eq!(unsafe { ffxu_eval_write(p.g, BRND, [0x5a; 68 * 4].as_ptr(), 68 * 4) }, 1);
    let (own, map) = (p.block(), p.memory(ABILITY_MAP, 7 * 0x1c));
    let d = teams(&mut r.block.clone());
    assert_eq!(r.start.rules, DUEL_RULES_V2);
    p.challenge_with_limits(&r.start, &r.block, &d, 0, 200);
    let battle = p.status().battle;
    let mut seen = p.told(BEGAN).unwrap().seq;
    let mut held = 0;
    p.step_until(30000, "the duel's end", || {
        unsafe { ffxu_overdrive_sync_heartbeat(p.g) };
        let s = p.limits();
        if s.chr >= 0 && s.remote == 1 {
            let turns = p.turns().len();
            (0..90).for_each(|_| p.step());
            assert_eq!((p.limits().chr, p.turns().len()), (s.chr, turns), "held");
            let &[_, count, x, y] = results.iter().find(|r| r[0] == s.chr as u64).expect("its result");
            let (x, y) = (f32::from_bits(x as u32), f32::from_bits(y as u32));
            let taken = unsafe { ffxu_overdrive_sync_inject_limit(p.g, s.battle, s.chr as u32, s.seq, count as i32, x, y) };
            assert_eq!(taken, 1, "{s:?} {count} {x} {y}");
            held += 1;
        }
        for at in p.since(&mut seen) {
            assert_ne!(at.kind, UNFIT, "{at:?}");
            if at.kind == POINT {
                let c = r.commands.iter().find(|c| is_for(c, &at)).unwrap_or_else(|| panic!("no command for {at:?}"));
                assert_eq!(p.submit(battle, c), 0);
            }
        }
        p.status().running == 0
    });
    assert_eq!(held, results.len(), "both mini-games were the other game's");
    assert_eq!(p.turns(), r.turns);
    eprintln!("DUEL LIMITS THERE: {} turns, every hash the same", r.turns.len());
    p.tell_duel(&[]);
    assert_eq!(unsafe { ffxu_overdrive_sync_arm(p.g, 0, 0) }, 1);
    p.after_the_duel(&own, &map);
    p.stop();
}

/// ParityV2 and Overdrives of both teams in one duel: the same on two games with different saves.
#[test]
fn a_duels_overdrives_are_the_same_on_two_games() {
    const TEST: &str = "a_duels_overdrives_are_the_same_on_two_games";
    match as_child() {
        Some((k, folder)) if k == "duel-limits" => return play_duel_limits(&folder),
        Some((k, folder)) if k == "duel-limits-there" => return play_duel_limits_there(&folder),
        Some((k, _)) => panic!("no child {k}"),
        None => {}
    }
    if !has_game(TEST) {
        return;
    }
    let recordings = Recordings::new("duel-limits");
    let (here, there) = (recordings.0.join("here.jsonl"), recordings.0.join("there.jsonl"));
    run_child(TEST, "duel-limits", "duel-limits", &[(RECORD, &here)]);
    run_child(TEST, "duel-limits-there", "duel-limits-there", &[(RECORDING, &here), (RECORD, &there)]);
    [here, there].iter().for_each(|path| check_duel_hashes(path));
}

fn duel_children(test: &str, kinds: &[&str]) {
    match as_child() {
        Some((k, folder)) if k == "duel-windows" => play_duel_windows(&folder),
        Some((k, folder)) if k.starts_with("duel-falls") => play_duel_auto_life(&folder, k == "duel-falls-and-rises"),
        Some((k, folder)) if k.starts_with("duel-") => play_duel_out(&folder, &k[5..]),
        Some((k, _)) => panic!("no child {k}"),
        None if has_game(test) => {
            side_by_side(kinds, |kind| run_child(test, kind, kind, &[]));
        }
        None => {}
    }
}

#[test]
fn a_duels_windows_offer_the_other_team() {
    duel_children("a_duels_windows_offer_the_other_team", &["duel-windows"]);
}

#[test]
fn every_way_out_of_a_duel_leaves_the_players_own_game() {
    let kinds = ["duel-off-early-left", "duel-escape-flee-load"];
    duel_children("every_way_out_of_a_duel_leaves_the_players_own_game", &kinds);
}

/// The last of team B falls with Auto-Life on. With the duel's flag (`FFXU_DUEL_AUTO_LIFE`) the game brings them back, and the
/// duel goes on until they fall again. Without it that blow decides, as on the desktop.
fn play_duel_auto_life(folder: &Path, revives: bool) {
    const STATUSES: u32 = 0x616;
    const AUTO_LIFE: u16 = 0x200;
    let p = Play::boot(folder, 109);
    let (own, map) = (p.block(), p.memory(ABILITY_MAP, 7 * 0x1c));
    let mut block = p.memory(SAVE_BLOCK, BLOCK);
    with_full_gauges(&mut block);
    let six = teams(&mut block);
    // two in team B: the third of this save evades every attack
    let d = Duel { flags: u8::from(revives), team_b: [six.team_b[0], six.team_b[1], 0xff], ..six };
    p.challenge(&duel_start(), &block, &d, seated(REMOTE, 0));
    p.through_the_barrier(20);
    let [last, other] = [0, 1].map(|k| u32::from(d.team_b[k]));
    let at = |i: u32, o: u32| p.word(CHR_TOP) + 0xf90 * i + o;
    let write = |addr: u32, bytes: &[u8]| {
        assert_eq!(unsafe { ffxu_eval_write(p.g, addr, bytes.as_ptr(), bytes.len() as u32) }, 1);
    };
    let battle = p.status().battle;
    let mut seen = p.told(BEGAN).unwrap().seq;
    let (mut fell, mut rose, mut turns) = (0, 0, 0);
    let mut was_down = false;
    for _ in 0..9000 {
        p.step();
        // (once the battle is freed there is no actor to look at)
        if p.status().running == 0 || p.word(CHR_TOP) == 0 {
            break;
        }
        let down = p.actor(last, 0xdcc, 1) != [0];
        if down && !was_down {
            fell += 1;
            eprintln!("DUEL AUTO-LIFE: {last} fell, {:?}", p.duel());
        } else if was_down && !down {
            rose += 1;
            eprintln!("DUEL AUTO-LIFE: {last} is back with {} HP, {:?}", p.hp(last), p.duel());
            assert!(p.hp(last) as i32 > 0);
            assert!(!p.stands(other), "nobody else of the team stood meanwhile");
        }
        was_down = down;
        if revives && fell == 1 {
            assert_eq!(p.duel().result, 0, "nobody has won");
        }
        let Some(point) = p.since(&mut seen).into_iter().find(|e| e.kind == POINT) else { continue };
        // (the battle sets everyone's HP up as it begins) whatever hits team B fells them, and only the last one has Auto-Life
        if turns == 0 {
            write(at(last, STATUSES), &AUTO_LIFE.to_le_bytes());
        }
        turns += 1;
        for c in [last, other].into_iter().filter(|&c| p.stands(c)) {
            write(at(c, 0x5d0), &1i32.to_le_bytes());
        }
        let foes = p.standing(&d, point.a)[1];
        let foe = if foes & 1 << other != 0 { other } else { foes.trailing_zeros() };
        let one = block_of(point.a, &[(0x3000, 0xff, 1 << foe)]);
        assert_eq!(p.offer(battle, &point, &one, 0, &mut seen), None, "an attack of {} on {foe}", point.a);
    }
    assert!(fell > 0, "{last} never fell in {turns} turns");
    p.step_until(3000, "the duel's end", || p.status().running == 0);
    eprintln!("DUEL AUTO-LIFE: flag {revives}: fell {fell}, rose {rose}, {turns} turns, {:?}", p.duel());
    assert_eq!((p.status().running, p.duel().result), (0, 1), "team A has won");
    assert_eq!(fell, if revives { 2 } else { 1 });
    assert!(!revives || rose == 1, "{last} came back {rose} times");
    p.after_the_duel(&own, &map);
    p.stop();
}

#[test]
fn a_duel_goes_on_while_auto_life_brings_the_last_one_back() {
    duel_children("a_duel_goes_on_while_auto_life_brings_the_last_one_back", &["duel-falls", "duel-falls-and-rises"]);
}

/// The tap's own variable for a recording's path.
const RECORD: &str = "FFXU_BATTLE_TAP_RECORD";

/// [`child_with`], for a child that leaves nothing behind.
fn run_child(test: &str, kind: &str, name: &str, env: &[(&str, &Path)]) {
    let _ = std::fs::remove_dir_all(child_with(test, kind, name, env));
}

/// Does `run` for each of `kinds` on a thread of its own (as many games as there are places run at once), and tells every
/// one that failed.
fn side_by_side(kinds: &[&str], run: impl Fn(&str) + Sync) {
    let failed: Vec<_> = std::thread::scope(|s| {
        let all: Vec<_> = kinds.iter().map(|&kind| (kind, s.spawn(|| run(kind)))).collect();
        all.into_iter().filter_map(|(kind, play)| play.join().is_err().then_some(kind)).collect()
    });
    assert!(failed.is_empty(), "failed: {failed:?}");
}

/// What the child `record` records. It is played once, whoever asks first, and kept in memory: it holds a save.
fn recorded(test: &str, record: &str) -> String {
    static KEPT: Mutex<BTreeMap<String, Arc<OnceLock<String>>>> = Mutex::new(BTreeMap::new());
    let kept = KEPT.lock().unwrap_or_else(PoisonError::into_inner).entry(record.to_owned()).or_default().clone();
    let played = kept.get_or_init(|| {
        let recordings = Recordings::new(record);
        let path = recordings.0.join("battle.jsonl");
        run_child(test, record, record, &[(RECORD, &path)]);
        std::fs::read_to_string(&path).unwrap()
    });
    played.clone()
}

/// Plays each of `kinds` from the recording of `record`.
fn from_recording(test: &str, record: &str, kinds: &[&str]) {
    let recordings = Recordings::new(&format!("{test}-{record}"));
    let path = recordings.0.join("battle.jsonl");
    std::fs::write(&path, recorded(test, record)).unwrap();
    side_by_side(kinds, |kind| run_child(test, kind, &format!("{kind}-from-{record}"), &[(RECORDING, &path)]));
}

fn run_test(test: &str, record: &str, kinds: &[&str]) {
    match as_child() {
        Some((k, folder)) if k == "record" => play_recorded(&folder, false, false),
        Some((k, folder)) if k == "record-v1" => play_recorded(&folder, true, false),
        Some((k, folder)) if k == "record-real" => play_recorded(&folder, true, true),
        Some((k, folder)) if k == "commanded-real" => play_commanded(&folder, 109, true, false),
        Some((k, folder)) if k == "started" => play_started(&folder),
        Some((k, folder)) if k == "commanded" => play_commanded(&folder, 109, false, false),
        Some((k, folder)) if k == "commanded-7" => play_commanded(&folder, 7, false, false),
        Some((k, folder)) if k == "commanded-by-turns-7" => play_commanded(&folder, 7, false, true),
        Some((k, folder)) if k.starts_with("menu-") => {
            let (name, rules) = k.strip_suffix(BY_ALL_RULES).map_or((&*k, 0x01), |name| (name, RULES_ALL));
            play_menu(&folder, tour(name), if name == SISTERS.0 { 20 } else { 6 }, rules);
        }
        Some((k, folder)) if k.starts_with("start-") => play_recorded_start(&folder, k[6..].parse().unwrap()),
        Some((k, folder)) if k == "forms-109" => play_fiend_forms(&folder, 109),
        Some((k, folder)) if k == "forms-7" => play_fiend_forms(&folder, 7),
        Some((k, folder)) if k == "behind" => play_behind(&folder),
        Some((k, folder)) if k == "game-over" => play_game_over(&folder),
        Some((k, folder)) if k == "unfit" => play_unfit(&folder),
        Some((k, folder)) if k == "wild" => play_wild(&folder),
        Some((k, folder)) if k == "fiends" => play_fiends(&folder),
        Some((k, folder)) if k.starts_with("back") => {
            play_handed_back(&folder, k.contains("fiend"), k.contains("rearm"), k.contains("auto"));
        }
        Some((k, folder)) if k == "left" => play_left(&folder, false),
        Some((k, folder)) if k == "left-point" => play_left(&folder, true),
        Some((k, folder)) if k == "begun" => play_begun(&folder),
        Some((k, folder)) if k == "replaced" => play_replaced_start(&folder),
        Some((k, folder)) if k == "enforced" => play_enforced(&folder),
        Some((k, _)) => panic!("no child {k}"),
        None if has_game(test) => from_recording(test, record, kinds),
        None => {}
    }
}

#[test]
fn a_recorded_start_is_driven_to_the_same_battle() {
    run_test("a_recorded_start_is_driven_to_the_same_battle", "record", &["started"]);
}

/// And its first turn, another player's, waits for 10 s in which nothing moves ([`hold_a_turn`]).
#[test]
fn a_battle_held_at_the_barrier_begins_from_the_starts_seed() {
    run_test("a_battle_held_at_the_barrier_begins_from_the_starts_seed", "record-v1", &["started"]);
}

#[test]
fn a_battle_is_replayed_from_its_start_and_its_commands() {
    run_test("a_battle_is_replayed_from_its_start_and_its_commands", "record-v1", &["commanded"]);
}

#[test]
fn a_seated_fiend_waits_and_takes_a_players_command() {
    run_test("a_seated_fiend_waits_and_takes_a_players_command", "record-v1", &["fiends"]);
}

// Each pair of (whose turn, disarmed or armed again, auto-battle or not) is in one of these and the next two.
#[test]
fn a_fiends_turn_that_comes_back_never_opens_the_players_window() {
    let test = "a_fiends_turn_that_comes_back_never_opens_the_players_window";
    run_test(test, "record-v1", &["back-fiend-disarm-auto", "back-fiend-rearm"]);
}

#[test]
fn a_party_turn_that_comes_back_is_the_players() {
    let test = "a_party_turn_that_comes_back_is_the_players";
    run_test(test, "record-v1", &["back-party-disarm", "back-party-rearm-auto"]);
}

#[test]
fn every_way_out_gives_the_guest_its_whole_block_back() {
    run_test("every_way_out_gives_the_guest_its_whole_block_back", "record-v1", &["left", "left-point"]);
}

#[test]
fn a_shared_battle_is_never_paused_or_sped_up() {
    run_test("a_shared_battle_is_never_paused_or_sped_up", "record-v1", &["enforced"]);
}

#[test]
fn a_battle_begun_by_its_label_is_this_games_own() {
    run_test("a_battle_begun_by_its_label_is_this_games_own", "record-v1", &["begun"]);
}

#[test]
fn a_cancelled_start_writes_nothing() {
    run_test("a_cancelled_start_writes_nothing", "record-v1", &["replaced"]);
}

/// A tour's name with this behind it is played by [`RULES_ALL`], else by ParityV1 alone.
const BY_ALL_RULES: &str = "+all-rules";

/// Every command the party's windows give is taken, and every turn is equal in two games: by the rules of a battle with
/// today's desktop mod and web version (0x83: the monsters draw from their own stream, and the hash leaves the cues out), and
/// one tour by ParityV1 alone. What is taken does not hang on the rules.
#[test]
fn commands_made_in_the_games_own_windows_are_accepted() {
    let test = "commands_made_in_the_games_own_windows_are_accepted";
    if as_child().is_some() || !has_game(test) {
        return run_test(test, "", &[]);
    }
    side_by_side(&["menu-party+all-rules", "menu-gil", "menu-aeon+all-rules"], |tour| from_recording(test, tour, &["commanded-7"]));
}

/// See [`play_fiend_forms`]: the first game chooses, the second plays what it chose. In battle 27 a monster has a move without
/// targets, in 49 one on a group: for both the other games' menus give other targets than ours.
#[test]
fn a_fiends_commands_of_other_games_menus_are_played_the_same() {
    let test = "a_fiends_commands_of_other_games_menus_are_played_the_same";
    if as_child().is_some() || !has_game(test) {
        return run_test(test, "", &[]);
    }
    side_by_side(&["start-27", "start-49"], |start| {
        let recordings = Recordings::new(&format!("forms-{start}"));
        let (path, forms) = (recordings.0.join("battle.jsonl"), recordings.0.join("forms.json"));
        run_child(test, start, &format!("forms-{start}"), &[(RECORD, &path)]);
        for kind in ["forms-109", "forms-7"] {
            run_child(test, kind, &format!("{kind}-{start}"), &[(RECORDING, &path), (FORMS, &forms)]);
        }
    });
}

/// Review 2: each sister's command as her own menu gives it, then replayed on another save, by turns sent before the battle
/// begins and while her turn waits: none is refused, and every turn is equal.
#[test]
fn the_sisters_own_commands_are_accepted() {
    let test = "the_sisters_own_commands_are_accepted";
    if as_child().is_some() || !has_game(test) {
        return run_test(test, "", &[]);
    }
    let record = format!("{}{BY_ALL_RULES}", SISTERS.0);
    let r = Recorded::parse(&recorded(test, &record));
    let own = |a: u32| r.commands.iter().any(|c| c.1 == a && c.2[8..10] == 0x3124u16.to_le_bytes());
    assert!([0xf, 0x10, 0x11].into_iter().all(own), "a sister was never commanded: {:x?}", r.commands);
    let sisters = r.commands.iter().enumerate().filter(|(_, c)| [0xf, 0x10, 0x11].contains(&c.1));
    let early = sisters.map(|(k, _)| k.is_multiple_of(2)).collect::<std::collections::BTreeSet<_>>();
    assert_eq!(early.len(), 2, "one of them early and one late");
    from_recording(test, &record, &["commanded-by-turns-7"]);
}

#[test]
fn a_plain_command_behind_an_unfit_one_takes_its_place() {
    run_test("a_plain_command_behind_an_unfit_one_takes_its_place", "record-v1", &["behind"]);
}

#[test]
fn a_developer_save_asked_for_in_game_over_is_refused_at_once() {
    run_test("a_developer_save_asked_for_in_game_over_is_refused_at_once", "record-v1", &["game-over"]);
}

#[test]
fn commands_no_menu_gives_are_refused_and_change_nothing() {
    run_test("commands_no_menu_gives_are_refused_and_change_nothing", "record-v1", &["unfit"]);
}

/// At least [`WILD_LEAST`] random blocks and as many with one field changed, over as many battles as that takes.
#[test]
fn a_battle_outlives_random_commands() {
    let test = "a_battle_outlives_random_commands";
    if as_child().is_some() || !has_game(test) {
        return run_test(test, "", &[]);
    }
    let recordings = Recordings::new("wild");
    let path = recordings.0.join("battle.jsonl");
    std::fs::write(&path, recorded(test, "menu-party+all-rules")).unwrap();
    let mut tried = [0; 2];
    for seed in 1..=12 {
        let number = seed.to_string();
        let env = [(RECORDING, path.as_path()), (WILD_SEED, Path::new(&number))];
        let folder = child_with(test, "wild", &format!("wild-{seed}"), &env);
        let text = std::fs::read_to_string(folder.join("tried.txt")).unwrap();
        tried.iter_mut().zip(text.split(' ')).for_each(|(n, s)| *n += s.parse::<usize>().unwrap());
        let _ = std::fs::remove_dir_all(folder);
        eprintln!("WILD: after {seed} battles: {} random, {} changed", tried[0], tried[1]);
        if tried.iter().all(|&n| n >= WILD_LEAST) {
            return;
        }
    }
    panic!("too few were tried: {tried:?}");
}

/// The hashed bytes of an actor in a recording's `state`, after its slot number, in their order.
const FIELDS: [(&str, usize); 8] = [
    ("id", 2),
    ("max HP/MP", 8),
    ("overdrive", 2),
    ("HP/MP", 8),
    ("statuses", 18),
    ("CTB and stat steps", 8),
    ("in battle", 1),
    ("KO/escaped/stone", 3),
];

/// A recording's turns: (turn, actor, hash, the hashed bytes, update).
fn turn_states(path: &Path) -> Vec<(u64, u64, String, Vec<u8>, u64)> {
    let text = std::fs::read_to_string(path).unwrap();
    let lines = text.lines().map(|l| serde_json::from_str::<serde_json::Value>(l).unwrap());
    let turns = lines.filter(|l| l["kind"] == "turn").map(|l| {
        let n = |k: &str| l[k].as_u64().unwrap();
        (n("turn"), n("actor"), l["hash"].as_str().unwrap().to_owned(), unhex(&l["state"]), n("update"))
    });
    turns.collect()
}

/// Which hashed fields of which actors two states differ in.
fn differing(a: &[u8], b: &[u8]) -> Vec<String> {
    let parts = |s: &[u8]| {
        let (actors, tail) = s.split_at(s.len() - 3);
        let mut out = std::collections::BTreeMap::new();
        for actor in actors.chunks(51) {
            let mut at = 1;
            for (name, len) in FIELDS {
                out.insert(format!("actor {} {name}", actor[0]), actor[at..at + len].to_vec());
                at += len;
            }
        }
        out.insert("rand_fixed".to_owned(), tail[..2].to_vec());
        out.insert("cue count".to_owned(), tail[2..].to_vec());
        out
    };
    let (a, b) = (parts(a), parts(b));
    let names: std::collections::BTreeSet<_> = a.keys().chain(b.keys()).collect();
    let differ = names.into_iter().filter(|&k| a.get(k) != b.get(k));
    differ.map(|k| format!("{k}: {:02x?} | {:02x?}", a.get(k), b.get(k))).collect()
}

/// Busy loops on the processors the games run on, four for each; gone with this, or with this process.
struct Load(Vec<std::process::Child>);

/// Both games and the load share these, so the rest of the machine stays usable.
const CPUS: &str = "0-3";
const LOOPS: usize = 16;

impl Load {
    fn new() -> Self {
        let busy = "while kill -0 $PPID 2>/dev/null; do :; done";
        let one = |_| Command::new("taskset").args(["-c", CPUS, "sh", "-c", busy]).spawn().unwrap();
        Self((0..LOOPS).map(one).collect())
    }
}

impl Drop for Load {
    fn drop(&mut self) {
        for c in &mut self.0 {
            let _ = c.kill();
            let _ = c.wait();
        }
    }
}

#[test]
fn a_split_is_told_by_its_fields() {
    let actor = |slot: u8| [vec![slot], vec![7; 50]].concat();
    let a = [actor(0), actor(21), vec![1, 2, 3]].concat();
    assert_eq!(differing(&a, &a), Vec::<String>::new());
    let mut b = a.clone();
    b[51 + 1 + 2 + 8 + 2] = 9; // actor 21's HP, after its id, maxima and overdrive
    b[51 + 51 + 2] = 4;
    assert_eq!(
        differing(&a, &b),
        [
            "actor 21 HP/MP: Some([07, 07, 07, 07, 07, 07, 07, 07]) | Some([09, 07, 07, 07, 07, 07, 07, 07])",
            "cue count: Some([03]) | Some([04])"
        ]
    );
    // an actor only one of them has
    assert_eq!(differing(&a, &[actor(0), vec![1, 2, 3]].concat()).len(), FIELDS.len());
}

/// The second go/no-go: the replay by commands with both games on the real clock and the processors overloaded.
/// Only with `FFXU_BATTLE_DRIVE_REAL_CLOCK=1`: it takes minutes, and its answer is a measurement.
#[test]
fn a_battle_is_replayed_on_the_real_clock_under_load() {
    let test = "a_battle_is_replayed_on_the_real_clock_under_load";
    if as_child().is_some() || !has_game(test) {
        return run_test(test, "", &[]);
    }
    if std::env::var_os("FFXU_BATTLE_DRIVE_REAL_CLOCK").is_none() {
        eprintln!("SKIP (no FFXU_BATTLE_DRIVE_REAL_CLOCK): {test}");
        return;
    }
    let recordings = Recordings::new("real");
    let (host, guest) = (recordings.0.join("host.jsonl"), recordings.0.join("guest.jsonl"));
    let load = Load::new();
    run_child(test, "record-real", "record-real", &[(RECORD, &host)]);
    run_child(test, "commanded-real", "commanded-real", &[(RECORDING, &host), (RECORD, &guest)]);
    drop(load);
    let (a, b) = (turn_states(&host), turn_states(&guest));
    let same = a.iter().zip(&b).take_while(|(a, b)| (a.0, a.1, &a.2) == (b.0, b.1, &b.2)).count();
    for (a, b) in a.iter().zip(&b) {
        eprintln!("  turn {} actor {} hash {} update {} | {} {} {} {}", a.0, a.1, a.2, a.4, b.0, b.1, b.2, b.4);
    }
    eprintln!("GO/NO-GO 2: recorded {} turns, driven {}, the first {same} equal", a.len(), b.len());
    if let (Some(a), Some(b)) = (a.get(same), b.get(same)) {
        eprintln!("first split, turn {}: actor {} | {}", a.0, a.1, b.1);
        differing(&a.3, &b.3).iter().for_each(|d| eprintln!("  {d}"));
    }
    assert_eq!((a.len(), b.len()), (same, same), "the two games split");
}
