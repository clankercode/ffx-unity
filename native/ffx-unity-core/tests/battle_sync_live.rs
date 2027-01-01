// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B603, mp-battle-tap).

//! The battle tap (`src/battle_sync.rs`) on the real game: developer save 7 (Besaid's beach), battle 6, on
//! ffx-host's virtual clock, parked and stepped one update at a time (as `fast_paths_battle_ab.rs`). One game
//! per process, so each test runs its own binary again as the child that plays. Skipped without `FFX_GAME_DIR`.
//!
//! What the tap says it captured is compared with the game's own memory, read through the dev memory export
//! (`ffxu_eval_read`) while the game is parked: a second way to the same bytes.

use std::ffi::{CStr, CString, c_char};
use std::path::{Path, PathBuf};
use std::process::Command;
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
    /// A menu point's number (lane B606).
    point: u32,
}
const START: u32 = 1;
const TURN: u32 = 2;
const MENU: u32 = 3;
const END: u32 = 4;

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
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_hidden(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_request_battle_leave(g: *mut Game) -> i32;
    fn ffxu_request_battle_force_end(g: *mut Game) -> i32;
    fn ffxu_battle_scene(g: *mut Game) -> u32;
    fn ffxu_battle_sync_arm(g: *mut Game, on: i32, rules: u32) -> i32;
    fn ffxu_battle_sync_start(g: *mut Game, out: *mut Start, block: *mut u8, cap: u32) -> i32;
    fn ffxu_battle_sync_status(g: *mut Game, out: *mut Status) -> i32;
    fn ffxu_battle_sync_events(g: *mut Game, after: u64, out: *mut Event, max: u32, lost: *mut u64) -> i32;
}

/// Which child this process is: `kind=folder`.
const CHILD: &str = "FFXU_BATTLE_SYNC_CHILD";
const SAVE_BLOCK: u32 = 0x0112_ca90;
const BLOCK: usize = 0x68c0;
const BRND: u32 = 0x0113_5ee0;
const CHR_TOP: u32 = 0x0113_34d4;
const RAND_FIXED: u32 = 0x0113_6410;
const COMMAND_CUES: u32 = 0x0112_bde1;
/// The game's auto-battle key and its flag (u32).
const F4: i64 = 0x3e;
const AUTO_BATTLE: u32 = 0x0133_d6e0;

/// The game under test, parked.
struct Play {
    g: *mut Game,
    _slot: ffx_import::test_support::GameSlot,
}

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

    /// One update, parked before and after.
    fn step(&self) {
        let from = self.update();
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

    /// Every event so far, polled in small steps as the frontend does.
    fn events(&self) -> Vec<Event> {
        let (mut all, mut lost) = (Vec::new(), 0);
        loop {
            let after = all.last().map_or(0, |e: &Event| e.seq);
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

    /// The state hash of the parked game, worked out here from the written definition
    /// (docs/multiplayer-battle-tap.md) and the dev memory export: nothing of the tap's.
    /// `later`: commands queued after the cue, left out of their count.
    fn state_hash(&self, later: u8) -> u32 {
        const PARTS: [(usize, usize); 8] = [
            (0x00e, 2), (0x594, 8), (0x5bc, 2), (0x5d0, 8), (0x606, 18), (0x65c, 8), (0xdc8, 1), (0xdcc, 3),
        ];
        let top = u32::from_le_bytes(self.memory(CHR_TOP, 4).try_into().unwrap());
        let table = self.memory(top, 0xf90 * 31);
        let mut bytes = Vec::new();
        for r in table.chunks(0xf90).filter(|r| r[0xdd2] != 0) {
            PARTS.iter().for_each(|&(at, n)| bytes.extend_from_slice(&r[at..at + n]));
        }
        bytes.extend(self.memory(RAND_FIXED, 2));
        bytes.push(self.memory(COMMAND_CUES, 1)[0].wrapping_sub(later));
        bytes.iter().fold(0x811c_9dc5u32, |h, b| (h ^ u32::from(*b)).wrapping_mul(0x0100_0193))
    }

    /// The game booted in `scratch`, parked in developer save 7's room.
    fn boot(scratch: &Path) -> Self {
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
        let p = Self { g, _slot: slot };
        unsafe { ffxu_set_focus(g, 1) };
        p.wait(120, "boot", || p.state()["event_frame"].as_u64().is_some_and(|n| n > 5) && p.update() > 30);
        assert_eq!(unsafe { ffxu_set_paused(g, 1) }, 1);
        p.wait(20, "park", || unsafe { ffxu_is_paused(g) } == 1);
        assert_eq!(unsafe { ffxu_set_fast(g, 1) }, 1);
        assert_eq!(unsafe { ffxu_set_hidden(g, 1) }, 1);
        // lane B468: the answer comes before the move
        let asked = p.state()["updates"].as_u64().unwrap();
        assert_eq!(unsafe { ffxu_request_devsave(g, 7) }, 1);
        p.step_until(4000, "devsave 7", || {
            let s = p.state();
            s["map"] == 0x46
                && s["updates"].as_u64().is_some_and(|n| n > asked + 1)
                && s["event_frame"].as_u64().is_some_and(|n| n > 45)
        });
        (0..30).for_each(|_| p.step());
        p
    }

    fn stop(self) {
        assert_eq!(unsafe { ffxu_set_paused(self.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_stop(self.g, 10.0) }, 1);
    }
}

/// Runs `test` again as the child `kind` with its own folder; the folder it left its files in.
fn child(test: &str, kind: &str, name: &str) -> PathBuf {
    child_with(test, kind, name, &[])
}

fn child_with(test: &str, kind: &str, name: &str, env: &[(&str, &Path)]) -> PathBuf {
    let root = Path::new(env!("CARGO_MANIFEST_DIR")).parent().unwrap().parent().unwrap();
    let folder = root.join(".scratch/native").join(format!("battle-sync-{name}-{}", std::process::id()));
    std::fs::create_dir_all(&folder).unwrap();
    let status = Command::new(std::env::current_exe().unwrap())
        .args(["--exact", test, "--nocapture", "--test-threads=1"])
        .env(CHILD, format!("{kind}={}", folder.display()))
        .env("FFXU_VIRTUAL_CLOCK", "1")
        .env_remove("FFXU_FAST_VERIFY")
        .env_remove("FFXU_BATTLE_TAP_RECORD")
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
    let there = ffx_import::test_support::game_dir(&format!("battle_sync_live::{test}")).is_some();
    if there {
        assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    }
    there
}

fn play_capture(folder: &Path) {
    let p = Play::boot(folder);
    assert!(p.start().is_none(), "nothing tapped before a battle");
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0x02) }, 0, "ParityV2 alone is refused");
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    assert_eq!(unsafe { ffxu_request_battle(p.g, 6, 0, 0) }, 1);
    // the game's own memory as it stood before the update the battle started in
    let (mut block, mut brnd) = (Vec::new(), Vec::new());
    p.step_until(3000, "the battle's start", || {
        if p.start().is_some() {
            return true;
        }
        block = p.memory(SAVE_BLOCK, BLOCK);
        brnd = p.memory(BRND, 68 * 4);
        false
    });
    let (s, captured) = p.start().unwrap();
    let live = p.memory(SAVE_BLOCK, BLOCK);
    let differs = |a: &[u8], b: &[u8]| (0..BLOCK).filter(|&k| a[k] != b[k]).collect::<Vec<_>>();
    let before = differs(&captured, &block);
    let words: Vec<usize> =
        (0..68).filter(|&k| s.brnd[k] != u32::from_le_bytes(brnd[4 * k..4 * k + 4].try_into().unwrap())).collect();
    eprintln!(
        "tapped battle {} at update {}: scene {:#x} first strike {} encounter {} {} seed {:08x} block {:08x}; \
         captured differs from the update before at {before:x?} (after the start: {} bytes), brnd words {words:?}",
        s.battle, s.update, s.scene, s.first_strike, s.encounter_a, s.encounter_b, s.seed_digest, s.block_digest,
        differs(&captured, &live).len(),
    );
    assert_eq!((s.battle, s.rules, s.block_len as usize), (1, 0, BLOCK));
    assert!(s.brnd.iter().filter(|w| **w != 0).count() >= 60, "a real seed: {:x?}", s.brnd);
    assert!(captured.iter().any(|b| *b != 0));
    // the block is the live one: only the play clock (+0xbc..+0xc0) moves within the update
    assert!(before.iter().all(|k| (0xbc..0xc0).contains(k)), "not the live block: {before:x?}");
    // the label is the battle the game says it plays
    p.step_until(3000, "the battle", || unsafe { ffxu_battle_scene(p.g) } != 0);
    assert_eq!(s.scene, unsafe { ffxu_battle_scene(p.g) });
    // a battle under way is the same battle still, and disarming keeps it readable
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
    (0..30).for_each(|_| p.step());
    let (again, kept) = p.start().unwrap();
    assert_eq!((again.battle, again.seed_digest, kept == captured), (1, s.seed_digest, true));
    p.stop();
}

fn play_turns(folder: &Path) {
    let p = Play::boot(folder);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    assert_eq!(unsafe { ffxu_request_battle(p.g, 6, 0, 0) }, 1);
    p.step_until(3000, "the battle's start", || p.status().running == 1);
    // the first command window, then the auto-battle (F4) as a player turns it on: it takes the party's turns
    p.step_until(3000, "a command window", || p.events().iter().any(|e| e.kind == MENU));
    for _ in 0..3 {
        if !p.auto_battle() {
            p.press(F4);
        }
    }
    assert!(p.auto_battle(), "auto-battle never came on");
    let (mut last, mut turns, mut queued, mut save) = (p.status(), Vec::new(), Vec::new(), Vec::new());
    for _ in 0..9000 {
        p.step();
        let s = p.status();
        if s.running == 0 {
            // parked in the update it ended in: the results have paid nothing yet
            save = p.memory(SAVE_BLOCK, BLOCK);
            break;
        }
        if s.turn == last.turn {
            continue;
        }
        assert_eq!((s.battle, s.turn), (1, last.turn + 1), "one more turn, none missed");
        // the update goes on after the cue, and a monster's own command joins the queue in the rest of it:
        // the parked game's bytes give the same hash, but for that one command in the count
        if p.state_hash(0) != s.hash {
            assert_eq!(p.state_hash(1), s.hash, "turn {} actor {}: not the game's state", s.turn, s.actor);
            queued.push((s.turn, s.actor));
        }
        turns.push((s.turn, s.actor, s.hash, s.update));
        last = s;
    }
    eprintln!("tapped turns: {}", turns.len());
    for (turn, actor, hash, update) in &turns {
        eprintln!("  turn {turn} actor {actor} hash {hash:08x} update {update}");
    }
    eprintln!("all {} hashes are the parked game's; one command queued since at (turn, actor) {queued:?}", turns.len());
    assert!(turns.len() >= 3, "the battle never took 3 turns: {}", p.state());
    // the events tell the same battle, whole
    let events = p.events();
    let start = p.start().unwrap().0;
    let first = events[0];
    assert_eq!((first.kind, first.a, first.b as i32, first.c), (START, start.scene, start.first_strike, start.seed_digest));
    let told: Vec<_> = events.iter().filter(|e| e.kind == TURN).map(|e| (e.turn, e.a, e.b, e.update)).collect();
    // (a turn accepted before the auto-battle came on is in the events alone)
    assert_eq!(told[told.len() - turns.len()..], turns[..]);
    assert!(told.iter().zip(1..).all(|(t, n)| t.0 == n), "turns are numbered from 1 without a gap: {told:?}");
    assert!(events.iter().zip(1..).all(|(e, n)| e.seq == n && e.battle == 1));
    let menus: Vec<_> = events.iter().filter(|e| e.kind == MENU).map(|e| (e.turn, e.a, e.update)).collect();
    let end = events[events.len() - 1];
    eprintln!("menu points: {menus:?}; end {end:?}");
    assert_eq!(events.iter().filter(|e| e.kind == END).count(), 1, "one end");
    assert_eq!((end.kind, end.turn), (END, told.len() as u32));
    assert!((1..=3).contains(&end.a), "won, fled or fell, as the game told it: {end:?}");
    // the protocol's End hash, of the live save but for its clock; a game over (c) has none
    let hashed = save[..0xbc].iter().chain(&save[0xc0..0x3d0c]);
    let hash = hashed.fold(0x811c_9dc5u32, |h, &b| (h ^ u32::from(b)).wrapping_mul(0x0100_0193));
    assert_eq!(end.point, if end.c == 1 { 0 } else { hash }, "the save hash: {end:?}");
    p.stop();
}

/// A battle left as a load leaves one (SaveController): `leave` asks it to end, `force` ends it at once.
fn play_left(kind: &str, folder: &Path) {
    const ABORTED: u32 = 4;
    let (ask, end_kind): (unsafe extern "C" fn(*mut Game) -> i32, u32) = match kind {
        "leave" => (ffxu_request_battle_leave, 3),
        "force" => (ffxu_request_battle_force_end, 5),
        _ => panic!("{kind}"),
    };
    let p = Play::boot(folder);
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 1, 0) }, 1);
    assert_eq!(unsafe { ffxu_request_battle(p.g, 6, 0, 0) }, 1);
    p.step_until(3000, "a command window", || p.events().iter().any(|e| e.kind == MENU));
    // the forced end wants a battle that has held still (`battle::FORCE_END_STILL_UPDATES`)
    (0..150).for_each(|_| p.step());
    for _ in 0..40 {
        assert_eq!(unsafe { ask(p.g) }, 1);
        (0..30).for_each(|_| p.step());
        if p.status().running == 0 {
            break;
        }
    }
    let events = p.events();
    let end = events[events.len() - 1];
    eprintln!("left by {kind}: {end:?}");
    assert_eq!((end.kind, end.battle, end.a, end.b, end.c), (END, 1, ABORTED, end_kind, 0), "{kind}");
    assert_eq!(events.iter().filter(|e| e.kind == END).count(), 1, "one end");
    p.stop();
}

/// The first turns of the battle as the auto-battle plays them, watched by nothing but the recorder.
fn play_recorded(folder: &Path) {
    let p = Play::boot(folder);
    assert_eq!(p.status().armed, 1, "the recording switch arms the tap");
    assert_eq!(unsafe { ffxu_request_battle(p.g, 6, 0, 0) }, 1);
    p.step_until(3000, "the battle", || unsafe { ffxu_battle_scene(p.g) } != 0);
    for _ in 0..3 {
        if !p.auto_battle() {
            p.press(F4);
        }
    }
    assert!(p.auto_battle(), "auto-battle never came on");
    p.step_until(9000, "the turns", || p.status().turn >= 7);
    // nothing of it is recorded past this update
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.g, 0, 0) }, 1);
    p.stop();
}

/// A folder for recordings, which hold a save: this machine's run folder (`FFXU_XLEFT_DIR`) or the temporary
/// one, never the work tree. Gone with the test, passed or not.
struct Recordings(PathBuf);

impl Recordings {
    fn new() -> Self {
        let base = std::env::var_os("FFXU_XLEFT_DIR").map_or_else(std::env::temp_dir, PathBuf::from);
        let dir = base.join(format!("battle-tap-{}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        Self(dir)
    }
}

impl Drop for Recordings {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

#[test]
fn two_recorded_runs_give_equal_hashes() {
    const TEST: &str = "two_recorded_runs_give_equal_hashes";
    if let Some((_, folder)) = as_child() {
        return play_recorded(&folder);
    }
    if !has_game(TEST) {
        return;
    }
    let recordings = Recordings::new();
    let run = |name: &str| -> Vec<serde_json::Value> {
        let path = recordings.0.join(format!("{name}.jsonl"));
        let folder = child_with(TEST, "record", name, &[("FFXU_BATTLE_TAP_RECORD", &path)]);
        let _ = std::fs::remove_dir_all(folder);
        let text = std::fs::read_to_string(&path).unwrap();
        text.lines().map(|l| serde_json::from_str(l).unwrap()).collect()
    };
    let (a, b) = (run("record-a"), run("record-b"));
    let of = |run: &[serde_json::Value], kind: &str| -> Vec<serde_json::Value> {
        run.iter().filter(|l| l["kind"] == kind).cloned().collect()
    };
    // the start holds the save block: name what differs, never print it
    let (sa, sb) = (&a[0], &b[0]);
    assert_eq!((&sa["kind"], &sb["kind"]), (&"start".into(), &"start".into()));
    let differ: Vec<_> = sa.as_object().unwrap().keys().filter(|k| sa[*k] != sb[*k]).collect();
    let key = |t: &serde_json::Value| (t["turn"].clone(), t["actor"].clone(), t["hash"].clone());
    let (ta, tb) = (of(&a, "turn"), of(&b, "turn"));
    let same = ta.iter().zip(&tb).take_while(|(x, y)| key(x) == key(y)).count();
    eprintln!(
        "recorded: {} and {} turns, the first {same} equal; seeds {} {}; the starts differ in {differ:?}; ends {} {}",
        ta.len(), tb.len(), sa["seed_digest"], sb["seed_digest"], a[a.len() - 1], b[b.len() - 1],
    );
    assert_eq!(sa["seed"], sb["seed"], "the runs did not start from one seed");
    assert!(ta.len() >= 7, "too few turns to mean anything");
    assert_eq!((same, ta.len()), (ta.len(), tb.len()), "the hash lists differ after turn {same}");
    assert_eq!(a[a.len() - 1]["result"], b[b.len() - 1]["result"]);
}

#[test]
fn a_battle_left_for_a_load_is_aborted() {
    const TEST: &str = "a_battle_left_for_a_load_is_aborted";
    if let Some((kind, folder)) = as_child() {
        return play_left(&kind, &folder);
    }
    if !has_game(TEST) {
        return;
    }
    for kind in ["leave", "force"] {
        let folder = child(TEST, kind, kind);
        let _ = std::fs::remove_dir_all(folder);
    }
}

#[test]
fn accepted_turns_are_hashed() {
    const TEST: &str = "accepted_turns_are_hashed";
    if let Some((_, folder)) = as_child() {
        return play_turns(&folder);
    }
    if !has_game(TEST) {
        return;
    }
    let folder = child(TEST, "turns", "turns");
    let _ = std::fs::remove_dir_all(folder);
}

#[test]
fn a_battles_start_is_the_live_seed_and_block() {
    const TEST: &str = "a_battles_start_is_the_live_seed_and_block";
    if let Some((_, folder)) = as_child() {
        return play_capture(&folder);
    }
    if !has_game(TEST) {
        return;
    }
    let folder = child(TEST, "capture", "capture");
    let _ = std::fs::remove_dir_all(folder);
}
