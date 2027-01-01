// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B612, mp-ai-stream).

//! The monsters' private random stream (`src/battle_sync/ai_stream.rs`) on the real game. The battle is `kino01_00`:
//! Lamashtu chooses its moves with the script random that cosmetic draws share, so two games split on it without the
//! stream. A host's battle is recorded by the tap; a guest that stands in another save, with other random streams,
//! drives it from the recording alone and is recorded too. One game per process, on the virtual clock unless said.
//! Skipped without `FFX_GAME_DIR`. A recording holds a save block: it stays in a folder of its own, and goes with it.

mod fast_paths_common;

use std::cell::Cell;
use std::path::{Path, PathBuf};
use std::process::Command;
use std::time::Instant;

use fast_paths_common::{Booted, Game};
use serde_json::Value;

/// `ffxu_battle_start` (native/include/ffx_unity_core.h).
#[repr(C)]
struct Start {
    battle: u32,
    update: u32,
    scene: u32,
    first_strike: i32,
    encounter: [u32; 2],
    rules: u32,
    digests: [u32; 2],
    block_len: u32,
    brnd: [u32; 68],
    rnd: [u32; 2],
    rand_fixed: u32,
}

/// `ffxu_battle_sync_state`.
#[repr(C)]
#[derive(Clone, Copy, Default)]
struct Status {
    armed: u32,
    running: u32,
    battle: u32,
    turn: u32,
    actor: u32,
    hash: u32,
    update: u32,
}

#[allow(unused_extern_crates)]
extern crate ffx_unity_core;
unsafe extern "C" {
    fn ffxu_enable_dev_eval();
    fn ffxu_eval_write(g: *mut Game, addr: u32, data: *const u8, len: u32) -> i32;
    fn ffxu_eval_read(g: *mut Game, addr: u32, buf: *mut u8, cap: u32) -> i32;
    fn ffxu_request_devsave(g: *mut Game, n: i64) -> i32;
    fn ffxu_request_battle(g: *mut Game, field: i64, group: i64, formation: i64) -> i32;
    fn ffxu_set_paused(g: *mut Game, on: i32) -> i32;
    fn ffxu_is_paused(g: *mut Game) -> i32;
    fn ffxu_step(g: *mut Game, updates: u32) -> i32;
    fn ffxu_set_fast(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_hidden(g: *mut Game, on: i32) -> i32;
    fn ffxu_set_focus(g: *mut Game, focused: i32);
    fn ffxu_scan_input(g: *mut Game, scan: i64, down: i32);
    fn ffxu_battle_sync_arm(g: *mut Game, on: i32, rules: u32) -> i32;
    fn ffxu_battle_sync_hold(g: *mut Game, on: i32) -> i32;
    fn ffxu_battle_sync_go(g: *mut Game) -> i32;
    fn ffxu_battle_sync_status(g: *mut Game, out: *mut Status) -> i32;
    fn ffxu_battle_sync_seats(g: *mut Game, owners: *const u8, count: u32) -> i32;
    fn ffxu_battle_sync_drive_start(g: *mut Game, s: *const Start, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_request_save_borrow(g: *mut Game, block: *const u8, len: u32, keep: u32) -> i32;
    fn ffxu_battle_sync_submit(g: *mut Game, battle: u32, turn: u32, actor: u32, point: u32, block: *const u8, len: u32, gil: i32) -> i32;
}

/// Which child this process is: its words, joined by `-`. And the host's recording, for a guest.
const CHILD: &str = "FFXU_AI_STREAM_CHILD";
const HOST: &str = "FFXU_AI_STREAM_HOST";
const RECORD: &str = "FFXU_BATTLE_TAP_RECORD";

/// The developer saves the two games stand in. The host's party wins this battle, and lives long enough for Lamashtu to
/// choose several times; a beginner's (7) falls in turn 8.
const HOST_SAVE: i64 = 60;
const GUEST_SAVE: i64 = 109;
/// Its slot in this battle.
const LAMASHTU: u32 = 0x16;
const V1: u32 = 0x01;
const V2: u32 = 0x03;
/// The turns a battle is played for, where the whole of it is not the matter: Lamashtu has chosen twice by then.
const ENOUGH: u32 = 14;
/// `g_BtlStatus` (u8): 0x16 is a loaded battle that waits, 1 one that runs.
const STATUS: u32 = 0x0112_a8e0;
const BRND: u32 = 0x0113_5ee0;
/// `brnd`'s generator 2: its multiplier (u32) and its XOR word (u16).
const MULTIPLIER: u32 = 0x00c4_2210;
const XOR: u32 = 0x00c4_231c;
/// The encounter table: its fields, how many, and their blocks.
const FIELDS: u32 = 0x0112_a9c8;
const FIELD_COUNT: u32 = 0x0112_a9d0;
const BLOCKS: u32 = 0x0112_a9cc;
/// The game's auto-battle key and its flag (u32).
const F4: i64 = 0x3e;
const AUTO_BATTLE: u32 = 0x0133_d6e0;

/// The game under test: parked and stepped, or running freely as a player's does.
struct Play {
    b: Booted,
    free: Cell<bool>,
}

impl Play {
    /// The game parked in the room of developer save `save`.
    fn boot(name: &str, save: i64) -> Self {
        unsafe { ffxu_enable_dev_eval() };
        let dir = PathBuf::from(std::env::var_os("FFX_GAME_DIR").unwrap());
        let p = Self { b: Booted::boot(&dir, name), free: false.into() };
        unsafe { ffxu_set_focus(p.b.g, 1) };
        assert_eq!(unsafe { ffxu_set_paused(p.b.g, 1) }, 1);
        assert!(p.b.wait(20, || unsafe { ffxu_is_paused(p.b.g) } == 1), "park");
        assert_eq!(unsafe { ffxu_set_fast(p.b.g, 1) }, 1);
        // nothing is drawn: a third less to do, and a battle is the same (`battle_sync_drive.rs`)
        assert_eq!(unsafe { ffxu_set_hidden(p.b.g, 1) }, 1);
        // the answer comes before the move
        let asked = p.b.state()["updates"].as_u64().unwrap();
        assert_eq!(unsafe { ffxu_request_devsave(p.b.g, save) }, 1);
        p.step_until(4000, "the developer save", || {
            let s = p.b.state();
            s["updates"].as_u64().is_some_and(|n| n > asked + 1)
                && s["event_frame"].as_u64().is_some_and(|n| n > 45)
        });
        (0..30).for_each(|_| p.step());
        p
    }

    fn run_free(&self) {
        assert_eq!(unsafe { ffxu_set_fast(self.b.g, 0) }, 1);
        assert_eq!(unsafe { ffxu_set_paused(self.b.g, 0) }, 1);
        self.free.set(true);
    }

    fn step(&self) {
        let from = self.b.update();
        let free = self.free.get();
        assert!(free || unsafe { ffxu_step(self.b.g, 1) } == 1);
        let parked = || free || unsafe { ffxu_is_paused(self.b.g) } == 1;
        assert!(self.b.wait(60, || parked() && self.b.update() > from), "the next update: {}", self.b.state());
    }

    fn step_until(&self, limit: u32, what: &str, mut ready: impl FnMut() -> bool) {
        for _ in 0..limit {
            if ready() {
                return;
            }
            self.step();
        }
        assert!(ready(), "{what} not after {limit} updates: {}", self.b.state());
    }

    fn memory<const N: usize>(&self, addr: u32) -> [u8; N] {
        let mut out = [0; N];
        assert_eq!(unsafe { ffxu_eval_read(self.b.g, addr, out.as_mut_ptr(), N as u32) } as usize, N);
        out
    }

    fn word(&self, addr: u32) -> u32 {
        u32::from_le_bytes(self.memory(addr))
    }

    fn write(&self, addr: u32, bytes: &[u8]) {
        assert_eq!(unsafe { ffxu_eval_write(self.b.g, addr, bytes.as_ptr(), bytes.len() as u32) }, 1);
    }

    fn status(&self) -> Status {
        let mut s = Status::default();
        assert_eq!(unsafe { ffxu_battle_sync_status(self.b.g, &mut s) }, 1);
        s
    }

    fn at_the_barrier(&self) -> bool {
        self.memory(STATUS) == [0x16]
    }

    /// Held at the barrier for `updates`, then let go.
    fn through_the_barrier(&self, updates: u32) {
        self.step_until(4000, "the barrier", || self.at_the_barrier());
        (0..updates).for_each(|_| self.step());
        assert!(self.at_the_barrier(), "held");
        assert_eq!(unsafe { ffxu_battle_sync_go(self.b.g) }, 1);
        self.step_until(600, "the battle after Go", || self.memory(STATUS) == [1]);
    }

    fn auto_battle(&self) {
        for _ in 0..3 {
            if self.word(AUTO_BATTLE) == 1 {
                return;
            }
            for down in [1, 0] {
                unsafe { ffxu_scan_input(self.b.g, F4, down) };
                (0..3).for_each(|_| self.step());
            }
        }
        assert_eq!(self.word(AUTO_BATTLE), 1, "auto-battle never came on");
    }

    /// The field, group and formation of battle `id` of the field called `name`.
    fn battle(&self, name: &str, id: u8) -> [i64; 3] {
        let (fields, blocks) = (self.word(FIELDS), self.word(BLOCKS));
        let count = u32::from(u16::from_le_bytes(self.memory(FIELD_COUNT)));
        let called = |f: &u32| {
            let field: [u8; 14] = self.memory(fields + 14 * f);
            field[6..].split(|&b| b == 0).next() == Some(name.as_bytes())
        };
        let field = (0..count).find(called).unwrap_or_else(|| panic!("no field {name}"));
        let block = blocks + u32::from(u16::from_le_bytes(self.memory(fields + 14 * field + 2)));
        let [groups] = self.memory(block + 1);
        let mut at = block + 2;
        for group in 0..groups {
            let [n] = self.memory(at);
            for k in 0..n {
                if self.memory(at + 5 + 2 * u32::from(k)) == [id] {
                    return [i64::from(field), i64::from(group), i64::from(k)];
                }
            }
            at += 5 + 2 * u32::from(n);
        }
        panic!("no battle {name}_{id:02}")
    }

    /// The battle's end, or [`ENOUGH`] turns of it; on the real clock always its end.
    fn played(&self) -> bool {
        let s = self.status();
        s.running == 0 || !self.free.get() && s.turn >= ENOUGH
    }

    /// Disarmed first: nothing is recorded past this update.
    fn stop(self) {
        unsafe { ffxu_battle_sync_arm(self.b.g, 0, 0) };
        unsafe { ffxu_set_paused(self.b.g, 0) };
        self.b.stop();
    }
}

/// The game's own step of generator 2, written out again.
fn step(s: u32) -> u32 {
    let x = s.wrapping_mul(0x0ebb_6bd7) ^ 0x2ba9;
    ((x.cast_signed() >> 16).cast_unsigned()).wrapping_add(x << 16)
}

fn unhex(s: &Value) -> Vec<u8> {
    let s = s.as_str().unwrap();
    (0..s.len() / 2).map(|k| u8::from_str_radix(&s[2 * k..2 * k + 2], 16).unwrap()).collect()
}

fn number(v: &Value) -> u32 {
    u32::try_from(v.as_u64().unwrap()).unwrap()
}

struct Turn {
    turn: u32,
    actor: u32,
    hash: u32,
    /// The hashed bytes but for the monsters' word: the battle itself.
    battle: Vec<u8>,
    /// The monsters' word.
    word: Option<u32>,
}

/// A battle as the tap recorded it.
struct Recorded {
    start: Start,
    block: Vec<u8>,
    turns: Vec<Turn>,
    /// What the party did: (turn, actor, block, gil).
    commands: Vec<(u32, u32, u32, Vec<u8>, i32)>,
    result: Option<u32>,
}

impl Recorded {
    fn read(path: &Path) -> Self {
        Self::parse(&std::fs::read_to_string(path).unwrap())
    }

    fn parse(text: &str) -> Self {
        let lines: Vec<Value> = text.lines().map(|l| serde_json::from_str(l).unwrap()).collect();
        let of = |kind: &'static str| lines.iter().filter(move |l| l["kind"] == kind);
        assert_eq!(of("start").count(), 1);
        let s = &lines[0];
        let seed = unhex(&s["seed"]);
        let word = |k: usize| u32::from_le_bytes(seed[4 * k..4 * k + 4].try_into().unwrap());
        let mut block = Vec::new();
        std::io::Read::read_to_end(&mut flate2::read::DeflateDecoder::new(&unhex(&s["block"])[..]), &mut block).unwrap();
        let start = Start {
            battle: 0,
            update: 0,
            scene: number(&s["scene"]),
            first_strike: s["first_strike"].as_i64().unwrap() as i32,
            encounter: [number(&s["encounter"][0]), number(&s["encounter"][1])],
            rules: number(&s["rules"]),
            digests: [0; 2],
            block_len: 0,
            brnd: std::array::from_fn(word),
            rnd: [word(68), word(69)],
            rand_fixed: u32::from(u16::from_le_bytes([seed[280], seed[281]])),
        };
        let turns = of("turn").map(|l| {
            let mut battle = unhex(&l["state"]);
            // 51 bytes an actor, 3 of the tail, and the word
            let word = (battle.len() % 51 == 7).then(|| battle.split_off(battle.len() - 4));
            Turn {
                turn: number(&l["turn"]),
                actor: number(&l["actor"]),
                hash: u32::from_str_radix(l["hash"].as_str().unwrap(), 16).unwrap(),
                battle,
                word: word.map(|w| u32::from_le_bytes(w.try_into().unwrap())),
            }
        });
        let commands = of("command").map(|l| {
            let gil = l["gil"].as_i64().unwrap() as i32;
            (number(&l["turn"]), number(&l["actor"]), number(&l["point"]), unhex(&l["block"]), gil)
        });
        Self {
            start,
            block,
            turns: turns.collect(),
            commands: commands.collect(),
            result: of("end").next().map(|l| number(&l["result"])),
        }
    }

    /// The monsters' draws up to each turn, counted by stepping the Start's word until it is the turn's.
    fn draws(&self) -> Vec<usize> {
        let mut at = (self.start.brnd[2], 0);
        let to = |word: u32| {
            for _ in 0..1000 {
                if at.0 == word {
                    return at.1;
                }
                at = (step(at.0), at.1 + 1);
            }
            panic!("{word:#x} is not on the Start's stream");
        };
        self.turns.iter().filter_map(|t| t.word).map(to).collect()
    }
}

/// How many turns two games played alike from the start: every hash, and the battle's own bytes alone.
fn alike(a: &Recorded, b: &Recorded) -> (usize, usize) {
    let both = || a.turns.iter().zip(&b.turns);
    let hashes = both().take_while(|(a, b)| (a.turn, a.actor, a.hash) == (b.turn, b.actor, b.hash)).count();
    let battles = both().take_while(|(a, b)| (a.turn, a.actor, &a.battle) == (b.turn, b.actor, &b.battle)).count();
    (hashes, battles)
}

fn tell(what: &str, a: &Recorded, b: &Recorded) {
    let (hashes, battles) = alike(a, b);
    let (n, m) = (a.turns.len(), b.turns.len());
    let (results, draws) = ((a.result, b.result), (a.draws().last().copied(), b.draws().last().copied()));
    eprintln!("{what}: {n} and {m} turns, the first {hashes} hashes and {battles} states equal; draws {draws:?}, results {results:?}");
}

fn whole(what: &str, a: &Recorded, b: &Recorded) {
    tell(what, a, b);
    assert_eq!((alike(a, b), b.turns.len()), ((a.turns.len(), a.turns.len()), a.turns.len()), "{what}: the games split");
    assert_eq!(a.result, b.result, "{what}");
}

/// The battle played by the auto-battle, held and let go as a host does it.
fn play_host(p: &Play, rules: u32) {
    // the constants in the source are this game's
    assert_eq!((p.word(MULTIPLIER), u16::from_le_bytes(p.memory(XOR))), (0x0ebb_6bd7, 0x2ba9));
    let [field, group, formation] = p.battle("kino01", 0);
    eprintln!("kino01_00 is battle {field},{group},{formation}");
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.b.g, 1, rules) }, 1);
    assert_eq!(unsafe { ffxu_battle_sync_hold(p.b.g, 1) }, 1);
    assert_eq!(unsafe { ffxu_request_battle(p.b.g, field, group, formation) }, 1);
    p.through_the_barrier(20);
    p.auto_battle();
    p.step_until(12000, "enough of the battle", || p.played());
}

/// The host's battle from its recording. `v1`: without the rule. `other`: from another `brnd[2]`. `commanded`: the party's
/// commands are the recorded ones, not the auto-battle's. `scrambled`: the picture draws as it likes, so before every
/// update the word that it shares with the monsters is another one.
fn play_guest(p: &Play, kind: &str) {
    let mut r = Recorded::read(Path::new(&std::env::var_os(HOST).unwrap()));
    let has = |word: &str| kind.split('-').any(|w| w == word);
    if has("v1") {
        r.start.rules = V1;
    }
    if has("other") {
        r.start.brnd[2] ^= 0x5bd1_e995;
    }
    // another player's game: another save (boot), and other random streams
    p.write(BRND, &[0x5a; 68 * 4]);
    p.step();
    assert_eq!(unsafe { ffxu_battle_sync_arm(p.b.g, 1, 0) }, 1);
    let mut seats = [0u8; 0x1c];
    if has("commanded") {
        assert!(!r.commands.is_empty());
        seats[..0x12].fill(2);
    }
    assert_eq!(unsafe { ffxu_battle_sync_seats(p.b.g, seats.as_ptr(), 0x1c) }, 1);
    // the player's own save first, as every guest must (lane B611)
    assert_eq!(unsafe { ffxu_request_save_borrow(p.b.g, r.block.as_ptr(), r.block.len() as u32, 0) }, 1);
    assert_eq!(unsafe { ffxu_battle_sync_drive_start(p.b.g, &r.start, r.block.as_ptr(), r.block.len() as u32, 0) }, 0);
    p.step_until(3000, "the driven battle's start", || p.status().running == 1);
    let battle = p.status().battle;
    if has("commanded") {
        for (turn, actor, point, block, gil) in &r.commands {
            let len = block.len() as u32;
            assert_eq!(unsafe { ffxu_battle_sync_submit(p.b.g, battle, *turn, *actor, *point, block.as_ptr(), len, *gil) }, 0);
        }
    }
    p.through_the_barrier(300);
    if !has("commanded") {
        p.auto_battle();
    }
    let mut noise = 0x9e37_79b9u32;
    p.step_until(12000, "enough of the battle", || {
        if has("scrambled") {
            noise = noise.wrapping_mul(0x0019_660d).wrapping_add(0x3c6e_f35f);
            p.write(BRND + 8, &noise.to_le_bytes());
        }
        p.played()
    });
}

/// Runs the child this process is, if it is one.
fn as_child() -> bool {
    let Ok(kind) = std::env::var(CHILD) else { return false };
    let host = kind.starts_with("host");
    let p = Play::boot(&format!("ai-stream-{kind}"), if host { HOST_SAVE } else { GUEST_SAVE });
    if kind.ends_with("real") {
        p.run_free();
    }
    let from = (p.b.update(), Instant::now());
    if host {
        play_host(&p, if kind.contains("v1") { V1 } else { V2 });
    } else {
        play_guest(&p, &kind);
    }
    let (n, s) = (p.b.update() - from.0, from.1.elapsed().as_secs_f64());
    eprintln!("{kind}: {n} updates in {s:.1} s: {:.1} a second", n as f64 / s);
    p.stop();
    true
}

fn has_game(test: &str) -> bool {
    let there = fast_paths_common::game_dir(&format!("battle_sync_ai_stream::{test}")).is_some();
    if there {
        assert_eq!(std::env::var("FFX_NO_STEAM").as_deref(), Ok("1"));
    }
    there
}

/// The processors both games and the load share on the real clock, so the rest of the machine stays usable.
const CPUS: &str = "0-3";
const LOOPS: usize = 16;

/// Busy loops there; gone with this, or with this process.
struct Load(Vec<std::process::Child>);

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

/// A test's recordings, outside the work tree: this machine's run folder (`FFXU_XLEFT_DIR`) or the temporary one.
struct Runs {
    test: &'static str,
    folder: PathBuf,
}

impl Runs {
    fn new(test: &'static str) -> Self {
        Self::new_in(test, "runs")
    }

    fn new_in(test: &'static str, name: &str) -> Self {
        let base = std::env::var_os("FFXU_XLEFT_DIR").map_or_else(std::env::temp_dir, PathBuf::from);
        let folder = base.join(format!("ai-stream-{test}-{name}-{}", std::process::id()));
        std::fs::create_dir_all(&folder).unwrap();
        Self { test, folder }
    }

    /// Plays `kind` in a process of its own; its recording. A guest plays the recording of `host`.
    fn play(&self, kind: &str, host: &str) -> Recorded {
        let path = |kind: &str| self.folder.join(format!("{kind}.jsonl"));
        let _ = std::fs::remove_file(path(kind));
        // a copy of its own: two guests may play from one host at once
        let from = if host == HOST_ONCE {
            let copy = path(&format!("host-for-{kind}"));
            std::fs::write(&copy, the_host(self.test)).unwrap();
            copy
        } else {
            path(host)
        };
        let exe = std::env::current_exe().unwrap();
        let real = kind.ends_with("real");
        let mut command = Command::new(if real { Path::new("taskset") } else { &exe });
        if real {
            command.args(["-c", CPUS]).arg(&exe);
        }
        let status = command
            .args(["--exact", self.test, "--nocapture", "--test-threads=1"])
            .env(CHILD, kind)
            .env(HOST, from)
            .env(RECORD, path(kind))
            .env("FFXU_VIRTUAL_CLOCK", if real { "0" } else { "1" })
            .env_remove("FFXU_FAST_VERIFY")
            .status()
            .unwrap();
        assert!(status.success(), "{kind}: {status}");
        Recorded::read(&path(kind))
    }
}

/// The host's battle under ParityV2, which both tests play on from.
const HOST_ONCE: &str = "host";

/// Its recording: played once, whoever asks first, and kept in memory (it holds a save).
fn the_host(test: &'static str) -> String {
    static KEPT: std::sync::OnceLock<String> = std::sync::OnceLock::new();
    let play = || {
        let runs = Runs::new_in(test, "the-host");
        runs.play(HOST_ONCE, "");
        std::fs::read_to_string(runs.folder.join("host.jsonl")).unwrap()
    };
    KEPT.get_or_init(play).clone()
}

/// Plays two kinds at once (as many games as there are places run side by side).
fn both(runs: &Runs, a: &str, b: &str) -> (Recorded, Recorded) {
    std::thread::scope(|s| {
        let a = s.spawn(|| runs.play(a, HOST_ONCE));
        let b = runs.play(b, HOST_ONCE);
        (a.join().unwrap(), b)
    })
}

impl Drop for Runs {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.folder);
    }
}

#[test]
fn monsters_that_choose_at_random_choose_alike() {
    let test = "monsters_that_choose_at_random_choose_alike";
    if as_child() || !has_game(test) {
        return;
    }
    let runs = Runs::new(test);
    let host = Recorded::parse(&the_host(test));
    for (t, draws) in host.turns.iter().zip(host.draws()) {
        eprintln!("  turn {} actor {} hash {:08x} word {:08x?} after {draws} draws", t.turn, t.actor, t.hash, t.word);
    }
    assert_eq!(host.start.rules, V2);
    assert!(host.draws().last().is_some_and(|&n| n >= 3), "no monster chose at random");
    // from one Start the battle is the same, whatever the picture draws from the game's word, and with the party
    // commanded; and what another word in the Start changes is what the monsters chose
    let (guest, other) = both(&runs, "guest-commanded-scrambled", "guest-other");
    whole("the picture draws other values", &host, &guest);
    tell("another seed", &host, &other);
    let split = alike(&host, &other).1;
    assert!(split < host.turns.len().min(other.turns.len()), "the monsters did not choose by the word");
    assert!(split > 0 && host.draws()[split] > 0, "split in turn {} with no choice made yet", split + 1);
    assert_eq!(host.turns[split - 1].actor, LAMASHTU);
}

#[test]
fn without_the_rule_the_picture_decides() {
    let test = "without_the_rule_the_picture_decides";
    if as_child() || !has_game(test) {
        return;
    }
    let runs = Runs::new(test);
    let (guest, scrambled) = both(&runs, "guest-v1", "guest-v1-scrambled");
    for r in [&guest, &scrambled] {
        assert_eq!(r.start.rules, V1);
        assert!(r.turns.iter().all(|t| t.word.is_none()));
    }
    // one game twice, on the virtual clock: only the word that the picture shares differs
    tell("ParityV1, the guest with and without them", &guest, &scrambled);
    let split = alike(&guest, &scrambled).1;
    assert!(split < guest.turns.len(), "the monsters do not use the picture's word");
    // turn `split` is the last one alike: what was done in it came out differently
    assert_eq!(guest.turns[split - 1].actor, LAMASHTU, "the split is not a choice of the monster that draws");
}

/// Both games on the real clock and the processors overloaded, `FFXU_AI_STREAM_REAL_CLOCK` times (minutes each; skipped
/// without it). The same without the rule is told beside it: a measurement, whatever it says.
#[test]
fn monsters_choose_alike_on_the_real_clock_under_load() {
    let test = "monsters_choose_alike_on_the_real_clock_under_load";
    if as_child() || !has_game(test) {
        return;
    }
    let Some(times) = std::env::var("FFXU_AI_STREAM_REAL_CLOCK").ok().and_then(|n| n.parse::<u32>().ok()) else {
        eprintln!("SKIP (no FFXU_AI_STREAM_REAL_CLOCK=times): {test}");
        return;
    };
    let runs = Runs::new(test);
    let load = Load::new();
    let mut split = 0;
    for k in 1..=times {
        let host = runs.play("host-v1-real", "");
        tell(&format!("REAL CLOCK {k}, ParityV1"), &host, &runs.play("guest-commanded-real", "host-v1-real"));
        let host = runs.play("host-real", "");
        let guest = runs.play("guest-commanded-real", "host-real");
        tell(&format!("REAL CLOCK {k}, ParityV2"), &host, &guest);
        split += u32::from(alike(&host, &guest).0 != host.turns.len() || guest.turns.len() != host.turns.len());
    }
    drop(load);
    assert_eq!(split, 0, "of {times} battles under ParityV2");
}
