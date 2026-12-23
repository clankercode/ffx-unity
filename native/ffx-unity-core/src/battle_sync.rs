// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B603, mp-battle-tap).

//! The battle tap: what a shared battle needs to know about the battle this game plays, observed at
//! the same points as the desktop multiplayer mod (its `docs/design.md` 3.1; ours:
//! `docs/multiplayer-battle-tap.md`). It only reads the game.
//!
//! **Start.** `MsBattleExe(mode, field, group, slot)` (`0x00781020`), mode 0, starts a battle from the
//! field. The seed (the 68 `brnd` words, `rnd`'s two words, `g_BtlRandFixed`) and the 0x68C0-byte
//! save block are copied BEFORE the game's own function runs, since it draws and writes; the label
//! (`MsBattleGetNum`) and the forced first strike are read after it. A call that starts nothing (no
//! file for the formation) leaves the battle status 0 and is dropped.
//!
//! **Turns.** `MsRegistInputCue(chr, prio, turn, flag)` (`0x007b2430`; its Rust caller goes through the
//! hook table since `docs/upstream/ffx-rust-battle-hook-routes.patch`) accepts a turn. An accepted cue
//! (it returned non-zero) counts, the battle's first is turn 1, and the state is hashed right after the
//! game's function: its caller then raises some overdrive gauges, which are hashed bytes.
//!
//! Off by default. Disarmed, each hook reads one atomic and calls `next`. Arming takes effect at the
//! next battle's start, so a battle is either tapped whole or not at all.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_battle::actor::bridge::CHR_TOP;
use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `MsBattleExe(mode, field, group, slot)` (cdecl): a battle starts (mode 0: from the field).
const BATTLE_EXE: u32 = 0x0078_1020;
/// `MsRegistInputCue(chr, prio, turn, flag)` (cdecl): a turn is accepted (-1) or not (0: the cue is full).
const REGIST_INPUT_CUE: u32 = 0x007b_2430;

/// `brnd`'s states: 68 words.
const BRND: u32 = 0x0113_5ee0;
pub const BRND_WORDS: usize = 68;
/// `rnd`'s seed, and the second word `MsRandMize` sets.
const RND: u32 = 0x00c4_2200;
const RND2: u32 = 0x00c4_2204;
/// `g_BtlRandFixed` (u16).
const RAND_FIXED: u32 = 0x0113_6410;
/// `g_SaveData`: the live save block.
const SAVE_BLOCK: u32 = 0x0112_ca90;
pub const SAVE_BLOCK_LEN: usize = 0x68c0;
/// The encounter type's two bytes (`MsBattleLabelExe`'s `a` and `b`).
const ENCOUNT_TYPE: u32 = 0x0112_a9d4;
/// `g_BtlFirstAttackSet` (i8): -1 none, 1 the party, 2 the monsters.
const FIRST_ATTACK_SET: u32 = 0x0112_a923;
/// `g_BtlCommandCueCount` (u8).
const COMMAND_CUES: u32 = 0x0112_bde1;

/// The actor records the hash walks: slots 0..=0x1E of [`RECORD`] bytes from `CHR_TOP`'s pointer.
const SLOTS: u32 = 0x1f;
const RECORD: usize = 0xf90;
/// Non-zero in a slot that holds an actor.
const LIVE: usize = 0xdd2;
/// The hashed bytes of a record, in order (offset, length).
const HASHED: [(usize, usize); 8] = [
    (0x00e, 2),  // the character id
    (0x594, 8),  // max HP, max MP
    (0x5bc, 2),  // the overdrive gauge
    (0x5d0, 8),  // HP, MP
    (0x606, 18), // the statuses and their counters
    (0x65c, 8),  // the CTB wait and delay, cheer to jinx
    (0xdc8, 1),  // in the battle
    (0xdcc, 3),  // KO, escaped, stone
];

/// The Start rules byte's bits the tap must know (the protocol's `BattleRules`).
pub const RULE_PARITY_V1: u8 = 0x01;
pub const RULE_PARITY_V2: u8 = 0x02;
pub const RULE_PVP: u8 = 0x20;
pub const RULE_HASH_NO_CUES: u8 = 0x80;

/// The seed as the protocol's `SeedBlock` lays it out: `brnd`, `rnd`, `rnd2`, `rand_fixed`.
pub const SEED_BYTES: usize = BRND_WORDS * 4 + 4 + 4 + 2;

/// A battle's start (`ffxu_battle_sync_start` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Start {
    /// The tapped battle's number in this process, from 1.
    pub battle: u32,
    /// The game update it started in.
    pub update: u32,
    /// The label: `map << 16 | formation`.
    pub scene: u32,
    /// The forced first strike: -1 none, 1 the party, 2 the monsters.
    pub first_strike: i32,
    /// The encounter type's two bytes.
    pub encounter_a: u32,
    pub encounter_b: u32,
    /// The rules byte the tap was armed with.
    pub rules: u32,
    /// FNV-1a 32 over the seed's [`SEED_BYTES`] and over the save block.
    pub seed_digest: u32,
    pub block_digest: u32,
    pub block_len: u32,
    pub brnd: [u32; BRND_WORDS],
    pub rnd: u32,
    pub rnd2: u32,
    pub rand_fixed: u32,
}

impl Default for Start {
    fn default() -> Self {
        Self {
            battle: 0,
            update: 0,
            scene: 0,
            first_strike: -1,
            encounter_a: 0,
            encounter_b: 0,
            rules: 0,
            seed_digest: 0,
            block_digest: 0,
            block_len: 0,
            brnd: [0; BRND_WORDS],
            rnd: 0,
            rnd2: 0,
            rand_fixed: 0,
        }
    }
}

impl Start {
    /// The seed in the protocol's layout (little-endian).
    pub fn seed_bytes(&self) -> [u8; SEED_BYTES] {
        let mut out = [0; SEED_BYTES];
        for (w, o) in self.brnd.iter().zip(out.as_chunks_mut::<4>().0) {
            *o = w.to_le_bytes();
        }
        let at = BRND_WORDS * 4;
        out[at..at + 4].copy_from_slice(&self.rnd.to_le_bytes());
        out[at + 4..at + 8].copy_from_slice(&self.rnd2.to_le_bytes());
        out[at + 8..].copy_from_slice(&self.rand_fixed.to_le_bytes()[..2]);
        out
    }
}

const FNV_OFFSET: u32 = 2_166_136_261;
const FNV_PRIME: u32 = 16_777_619;

/// FNV-1a 32 over `bytes`, going on from `h`.
fn fnv1a(h: u32, bytes: &[u8]) -> u32 {
    bytes.iter().fold(h, |h, &b| (h ^ u32::from(b)).wrapping_mul(FNV_PRIME))
}

/// The hashed values after the actor records.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Tail {
    rand_fixed: u16,
    /// `g_BtlCommandCueCount`: left out under [`RULE_HASH_NO_CUES`].
    cues: u8,
    /// The monsters' private random stream: only with both parity rules.
    ai_stream: u32,
}

/// One actor record's part of the hash: nothing for a slot without an actor.
fn hash_record(h: u32, record: &[u8]) -> u32 {
    if record[LIVE] == 0 {
        return h;
    }
    HASHED.iter().fold(h, |h, &(at, len)| fnv1a(h, &record[at..at + len]))
}

fn hash_tail(h: u32, rules: u8, tail: Tail) -> u32 {
    let mut h = fnv1a(h, &tail.rand_fixed.to_le_bytes());
    if rules & RULE_HASH_NO_CUES == 0 {
        h = fnv1a(h, &[tail.cues]);
    }
    const V2: u8 = RULE_PARITY_V1 | RULE_PARITY_V2;
    if rules & V2 == V2 {
        h = fnv1a(h, &tail.ai_stream.to_le_bytes());
    }
    h
}

/// The per-turn state hash over a whole table of actor records (`docs/multiplayer-battle-tap.md`).
#[cfg(test)]
fn state_hash(records: &[u8], rules: u8, tail: Tail) -> u32 {
    let (records, _) = records.as_chunks::<RECORD>();
    hash_tail(records.iter().fold(FNV_OFFSET, |h, r| hash_record(h, r)), rules, tail)
}

/// The same hash over the running battle's records, one record copied at a time.
fn live_hash(mem: &impl ffx_bridge::Mem, rules: u8) -> u32 {
    let top = CHR_TOP.get(mem);
    let mut record = [0u8; RECORD];
    let h = (0..SLOTS).fold(FNV_OFFSET, |h, slot| {
        mem.read_bytes(top.wrapping_add(slot * RECORD as u32), &mut record);
        hash_record(h, &record)
    });
    // arm() refuses ParityV2, so the stream this build does not have is never hashed
    let tail = Tail { rand_fixed: mem.read(RAND_FIXED), cues: mem.read(COMMAND_CUES), ai_stream: 0 };
    hash_tail(h, rules, tail)
}

/// Where the tap stands (`ffxu_battle_sync_status` in `native/include/ffx_unity_core.h`).
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Status {
    /// 1 while armed.
    pub armed: u32,
    /// 1 while a tapped battle runs.
    pub running: u32,
    /// The newest tapped battle's number (0 before the first), and its newest accepted turn: its number
    /// from 1 (0 before it), its actor's slot, the state hash and the game update.
    pub battle: u32,
    pub turn: u32,
    pub actor: u32,
    pub hash: u32,
    pub update: u32,
}

/// The one gate every hook reads first.
static ARMED: AtomicBool = AtomicBool::new(false);

struct State {
    /// The rules byte the next battle starts with.
    rules: u8,
    /// Battles tapped so far.
    battles: u32,
    /// A tapped battle runs.
    running: bool,
    /// The newest battle's start; `battle` 0 before the first.
    start: Start,
    /// Its newest accepted turn: number, actor, hash, update.
    turn: Status,
    /// Its save block, as the start found it.
    block: [u8; SAVE_BLOCK_LEN],
}

static STATE: Mutex<State> = Mutex::new(State {
    rules: 0,
    battles: 0,
    running: false,
    turn: Status { armed: 0, running: 0, battle: 0, turn: 0, actor: 0, hash: 0, update: 0 },
    start: Start {
        battle: 0,
        update: 0,
        scene: 0,
        first_strike: -1,
        encounter_a: 0,
        encounter_b: 0,
        rules: 0,
        seed_digest: 0,
        block_digest: 0,
        block_len: 0,
        brnd: [0; BRND_WORDS],
        rnd: 0,
        rnd2: 0,
        rand_fixed: 0,
    },
    block: [0; SAVE_BLOCK_LEN],
});

/// Never held while the game's code runs.
fn lock() -> MutexGuard<'static, State> {
    STATE.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Arms the tap for battles that start from now on, hashing under `rules` (the protocol's Start rules
/// byte). False, with the tap left as it was, for rules it cannot hash truthfully: ParityV2 needs the
/// monsters' private random stream (lane mp-ai-stream), a duel hashes more than the battle's state.
pub fn arm(rules: u32) -> bool {
    let Ok(rules) = u8::try_from(rules) else { return false };
    if rules & (RULE_PARITY_V2 | RULE_PVP) != 0 {
        return false;
    }
    lock().rules = rules;
    ARMED.store(true, Ordering::Release);
    true
}

/// Disarms it: every hook only calls `next` again, and a tapped battle under way is not followed any
/// more. What was captured stays readable.
pub fn disarm() {
    ARMED.store(false, Ordering::Release);
    lock().running = false;
}

pub fn status() -> Status {
    let s = lock();
    let armed = u32::from(ARMED.load(Ordering::Acquire));
    Status { armed, running: u32::from(s.running), battle: s.start.battle, ..s.turn }
}

/// The newest tapped battle's start and, with a `block` of at least [`SAVE_BLOCK_LEN`] bytes, its save
/// block (both of the same battle). `None` before the first.
pub fn start_into(block: Option<&mut [u8]>) -> Option<Start> {
    let s = lock();
    if s.start.battle == 0 {
        return None;
    }
    if let Some(out) = block {
        out.get_mut(..SAVE_BLOCK_LEN)?.copy_from_slice(&s.block);
    }
    Some(s.start)
}

/// Chains stack, the last one added running first: registered before `entry` (lane B512), so that a
/// forced encounter kind (`--battle-entry`) is in place when the tap reads it.
pub fn register(table: &mut Table) {
    assert!(table.chain(BATTLE_EXE, Link::Rust(on_battle_exe)));
    assert!(table.chain(REGIST_INPUT_CUE, Link::Rust(on_regist_input_cue)));
}

fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ARMED.load(Ordering::Acquire) || !e.is_main() || args.arg(Conv::Cdecl, 0) != 0 {
        return next.call(e, args);
    }
    let mut start = Start { block_len: SAVE_BLOCK_LEN as u32, ..Start::default() };
    let mut block = [0u8; SAVE_BLOCK_LEN];
    {
        let mem = e.mem();
        for (k, w) in start.brnd.iter_mut().enumerate() {
            *w = mem.read(BRND + 4 * k as u32);
        }
        start.rnd = mem.read(RND);
        start.rnd2 = mem.read(RND2);
        start.rand_fixed = u32::from(mem.read::<u16>(RAND_FIXED));
        start.encounter_a = u32::from(mem.read::<u8>(ENCOUNT_TYPE));
        start.encounter_b = u32::from(mem.read::<u8>(ENCOUNT_TYPE + 1));
        mem.read_bytes(SAVE_BLOCK, &mut block);
    }
    let ret = next.call(e, args);
    let mem = e.mem();
    // no file for the formation: nothing started
    if STATUS.get(&mem) == 0 {
        return ret;
    }
    start.update = e.shared().clock.frame();
    start.scene = ffx_battle::state::bridge::ms_battle_get_num(&mem);
    start.first_strike = i32::from(mem.read::<i8>(FIRST_ATTACK_SET));
    start.seed_digest = fnv1a(FNV_OFFSET, &start.seed_bytes());
    start.block_digest = fnv1a(FNV_OFFSET, &block);
    let mut s = lock();
    s.battles = s.battles.wrapping_add(1).max(1);
    start.battle = s.battles;
    start.rules = u32::from(s.rules);
    s.start = start;
    s.block = block;
    s.turn = Status::default();
    s.running = true;
    ret
}

fn on_regist_input_cue(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !ARMED.load(Ordering::Acquire) || ret.eax == 0 || !e.is_main() {
        return ret;
    }
    let update = e.shared().clock.frame();
    let mut s = lock();
    if s.running {
        s.turn.turn += 1;
        s.turn.actor = args.arg(Conv::Cdecl, 0) & 0xff;
        s.turn.hash = live_hash(&e.mem(), s.start.rules as u8);
        s.turn.update = update;
    }
    ret
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_battle::state::bridge::{FIELD_INDEX, FIELD_RECORDS, SCENE_GROUP};
    use ffx_host::table::{Entry, Port};

    /// The tap's state is the process's: one test at a time, each from a fresh one.
    fn fresh() -> MutexGuard<'static, ()> {
        static ONE: Mutex<()> = Mutex::new(());
        let one = ONE.lock().unwrap_or_else(PoisonError::into_inner);
        disarm();
        let mut s = lock();
        s.rules = 0;
        s.battles = 0;
        s.start = Start::default();
        s.block = [0; SAVE_BLOCK_LEN];
        s.turn = Status::default();
        drop(s);
        one
    }

    /// 31 records: a pattern in slots 0, 1, 2 and 30, of which 1 holds no actor.
    fn records() -> Vec<u8> {
        let mut t = vec![0u8; RECORD * SLOTS as usize];
        for slot in [0, 1, 2, 30] {
            for k in 0..RECORD {
                t[slot * RECORD + k] = (slot * 7 + k * 13 + (k >> 8)) as u8;
            }
            t[slot * RECORD + LIVE] = u8::from(slot != 1);
        }
        t
    }

    /// The answers were worked out by a separate script (Python) from the written definition.
    #[test]
    fn the_state_hash_known_answers() {
        let tail = Tail { rand_fixed: 0xbeef, cues: 5, ai_stream: 0x1234_5678 };
        let mut t = records();
        for (rules, want) in [
            (0, 0x9164_d735),
            (RULE_PARITY_V1, 0x9164_d735),
            (RULE_HASH_NO_CUES, 0xee84_6112),
            (RULE_PARITY_V1 | RULE_PARITY_V2, 0x6556_bbb5),
            (RULE_PARITY_V1 | RULE_PARITY_V2 | RULE_HASH_NO_CUES, 0x31ac_ff62),
        ] {
            assert_eq!(state_hash(&t, rules, tail), want, "rules {rules:#x}");
        }
        assert_eq!(state_hash(&vec![0; t.len()], 0, tail), 0x8744_9a7f, "no actor: the tail alone");
        // every hashed byte counts, and no other byte of a record does
        let base = state_hash(&t, 0, tail);
        let counted: Vec<usize> = (0..RECORD)
            .filter(|&k| k != LIVE)
            .filter(|&k| {
                t[2 * RECORD + k] ^= 0xff;
                let differs = state_hash(&t, 0, tail) != base;
                t[2 * RECORD + k] ^= 0xff;
                differs
            })
            .collect();
        let want: Vec<usize> = HASHED.iter().flat_map(|&(at, len)| at..at + len).collect();
        assert_eq!(counted, want);
        assert_eq!(want.len(), 50);
    }

    /// The multiplayer project's published vectors, read where they are: `FFXU_MP_VECTORS` is the folder
    /// with `hash-no-cues-vectors.json` and `parity-v2-vectors.json`. Skipped without it.
    #[test]
    fn the_state_hash_agrees_with_the_published_vectors() {
        let Some(dir) = std::env::var_os("FFXU_MP_VECTORS") else {
            eprintln!("SKIP (no FFXU_MP_VECTORS): the published state hash vectors");
            return;
        };
        let hex = |s: &str| -> Vec<u8> {
            (0..s.len() / 2).map(|k| u8::from_str_radix(&s[2 * k..2 * k + 2], 16).unwrap()).collect()
        };
        let mut checked = 0;
        for (file, list) in [("hash-no-cues-vectors.json", "cases"), ("parity-v2-vectors.json", "battle_hash")] {
            let text = std::fs::read_to_string(std::path::Path::new(&dir).join(file)).unwrap();
            let doc: serde_json::Value = serde_json::from_str(&text).unwrap();
            for case in doc[list].as_array().unwrap() {
                let word = |k: &str| u32::from_str_radix(case[k].as_str().unwrap(), 16).unwrap();
                let v2 = case["v2"].as_bool().unwrap();
                let rules = case["rules"].as_u64().map_or(if v2 { 3 } else { 1 }, |r| r as u8);
                let mut t = vec![0u8; RECORD * SLOTS as usize];
                for slot in case["slots"].as_array().unwrap() {
                    let at = RECORD * usize::from_str_radix(slot["slot"].as_str().unwrap(), 16).unwrap();
                    t[at + LIVE] = 1;
                    let parts = slot["parts"].as_array().unwrap();
                    assert_eq!(parts.len(), HASHED.len());
                    for (&(off, len), part) in HASHED.iter().zip(parts) {
                        t[at + off..at + off + len].copy_from_slice(&hex(part.as_str().unwrap()));
                    }
                }
                let tail = Tail {
                    rand_fixed: word("rand_fixed") as u16,
                    cues: case["cues"].as_u64().unwrap() as u8,
                    ai_stream: word("ai_stream"),
                };
                assert_eq!(state_hash(&t, rules, tail), word("hash"), "{file}: {}", case["name"]);
                checked += 1;
            }
        }
        eprintln!("published state hash vectors: {checked} equal");
        assert!(checked >= 20);
    }

    #[test]
    fn accepted_cues_count_and_are_hashed_before_the_caller_goes_on() {
        let _one = fresh();
        let mut e = game();
        let t = records();
        e.mem().write_bytes(RECORDS, &t);
        CHR_TOP.set(&mut e.mem(), RECORDS);
        let cue = |e: &mut Exec, chr: u32| e.call_cdecl(REGIST_INPUT_CUE, &[chr, 0, 1, 0]).unwrap();
        // disarmed, and armed before a battle the tap saw start: the game's answer, nothing counted
        assert_eq!(cue(&mut e, 3), u32::MAX);
        assert!(arm(u32::from(RULE_HASH_NO_CUES)));
        assert_eq!(cue(&mut e, 3), u32::MAX);
        assert_eq!((status().turn, status().running), (0, 0));
        e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap();
        e.mem().write(RAND_FIXED, 0xbeefu16);
        assert_eq!((status().battle, status().running, status().turn), (1, 1, 0));
        assert_eq!(cue(&mut e, 3), u32::MAX);
        let one = status();
        assert_eq!((one.turn, one.actor, one.hash), (1, 3, 0xee84_6112), "the first accepted cue is turn 1");
        // a full cue: refused by the game, no turn
        assert_eq!(cue(&mut e, FULL), 0);
        assert_eq!(status(), one);
        // the hash sees what the game's function itself wrote
        assert_eq!(cue(&mut e, WRITES), u32::MAX);
        let mut after = t;
        after[0xdc8] ^= 0xff;
        let tail = Tail { rand_fixed: 0xbeef, cues: 0, ai_stream: 0 };
        assert_eq!((status().turn, status().hash), (2, state_hash(&after, RULE_HASH_NO_CUES, tail)));
        // the rules are the battle's own: arming anew mid-battle changes the next battle's
        assert!(arm(0));
        cue(&mut e, 3);
        assert_eq!((status().turn, status().hash), (3, state_hash(&after, RULE_HASH_NO_CUES, tail)));
        // disarmed mid-battle, the battle is not taken up again
        disarm();
        assert!(arm(0));
        cue(&mut e, 3);
        assert_eq!((status().turn, status().running), (3, 0));
    }

    /// The test game's cue: full for `FULL`, and for `WRITES` it changes a hashed byte.
    const FULL: u32 = 9;
    const WRITES: u32 = 10;
    fn game_regist_input_cue(e: &mut Exec, args: &Args) -> Ret {
        match args.arg(Conv::Cdecl, 0) {
            FULL => return Ret::eax(0),
            WRITES => {
                let at = CHR_TOP.get(&e.mem()) + 0xdc8;
                let b: u8 = e.mem().read(at);
                e.mem().write(at, b ^ 0xff);
            }
            _ => {}
        }
        Ret::eax(u32::MAX)
    }

    /// A spare mapped place in the image for the scene's records.
    const FIELDS: u32 = 0x0200_0000;
    const GROUP: u32 = 0x0200_0100;
    /// And one for the actor records.
    const RECORDS: u32 = 0x0201_0000;

    /// What the game's function does to what the tap reads: it draws, writes the save and brings the
    /// battle up. A formation without a file (`slot` 9) starts nothing, as the game's returns early.
    fn game_battle_exe(e: &mut Exec, args: &Args) -> Ret {
        let mut mem = e.mem();
        for k in 0..BRND_WORDS as u32 {
            mem.write(BRND + 4 * k, 0xdead_0000u32 + k);
        }
        mem.write(RND, 0xdead_beefu32);
        mem.write(RAND_FIXED, 0xdeadu16);
        mem.write(SAVE_BLOCK + 0x3d48, 0xffff_ffffu32);
        if args.arg(Conv::Cdecl, 3) == 9 {
            return Ret::eax(0);
        }
        mem.write(FIELDS, 0x46i16);
        mem.write(GROUP, 6u8);
        FIELD_INDEX.set(&mut mem, 0);
        FIELD_RECORDS.set(&mut mem, FIELDS);
        SCENE_GROUP.set(&mut mem, GROUP);
        mem.write(FIRST_ATTACK_SET, 2i8);
        STATUS.set(&mut mem, 4);
        Ret::eax(0x1234)
    }

    fn game() -> Exec {
        let mut table = Table::new();
        table.register(
            BATTLE_EXE,
            Entry { name: "test_battle_exe", conv: Conv::Cdecl, words: 4, port: Port::Exec(game_battle_exe) },
        );
        table.register(
            REGIST_INPUT_CUE,
            Entry { name: "test_regist_input_cue", conv: Conv::Cdecl, words: 4, port: Port::Exec(game_regist_input_cue) },
        );
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut mem = e.mem();
        for k in 0..BRND_WORDS as u32 {
            mem.write(BRND + 4 * k, 1000 + k);
        }
        mem.write(RND, 0x1111_1111u32);
        mem.write(RND2, 0x2222_2222u32);
        mem.write(RAND_FIXED, 0xbeefu16);
        mem.write(ENCOUNT_TYPE, 1u8);
        mem.write(ENCOUNT_TYPE + 1, 3u8);
        for k in 0..SAVE_BLOCK_LEN as u32 {
            mem.write(SAVE_BLOCK + k, (k * 31 % 251) as u8);
        }
        e
    }

    #[test]
    fn the_start_is_what_the_game_held_before_it_drew() {
        let _one = fresh();
        let mut e = game();
        assert!(arm(0x80));
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap(), 0x1234, "the game's own answer");
        let mut block = vec![0u8; SAVE_BLOCK_LEN];
        let s = start_into(Some(&mut block)).expect("a start");
        assert!((0..BRND_WORDS).all(|k| s.brnd[k] == 1000 + k as u32), "before the draws: {:x?}", s.brnd);
        assert_eq!((s.rnd, s.rnd2, s.rand_fixed), (0x1111_1111, 0x2222_2222, 0xbeef));
        assert!((0..SAVE_BLOCK_LEN).all(|k| block[k] == (k * 31 % 251) as u8), "before the save was written");
        // the label and the first strike as the game left them after it
        assert_eq!((s.scene, s.first_strike), (0x0046_0006, 2));
        assert_eq!((s.encounter_a, s.encounter_b, s.rules, s.battle), (1, 3, 0x80, 1));
        let seed = s.seed_bytes();
        assert_eq!(seed.len(), 282, "the protocol's SeedBlock");
        assert_eq!(seed[..4], 1000u32.to_le_bytes());
        assert_eq!(seed[272..], [0x11, 0x11, 0x11, 0x11, 0x22, 0x22, 0x22, 0x22, 0xef, 0xbe]);
        assert_eq!(s.seed_digest, fnv1a(FNV_OFFSET, &seed));
        assert_eq!(s.block_digest, fnv1a(FNV_OFFSET, &block));
    }

    #[test]
    fn nothing_is_kept_disarmed_or_when_no_battle_starts() {
        let _one = fresh();
        let mut e = game();
        // disarmed: the game's function, and nothing else
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 0]).unwrap(), 0x1234);
        assert_eq!(start_into(None), None);
        assert!(arm(0));
        // the boot's read (mode -1) is no battle
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(BATTLE_EXE, &[u32::MAX, 0, 0, 1]).unwrap();
        assert_eq!(start_into(None), None);
        // a formation without a file
        STATUS.set(&mut e.mem(), 0);
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[0, 0, 0, 9]).unwrap(), 0);
        assert_eq!(start_into(None), None);
    }

    #[test]
    fn rules_the_tap_cannot_hash_are_refused() {
        let _one = fresh();
        assert!(!arm(0x03) && !arm(0x20) && !arm(0x100));
        assert!((status().armed == 0), "a refusal leaves the tap as it was");
        assert!(arm(0x81) && (status().armed == 1));
        assert!(!arm(0x02));
        assert!((status().armed == 1) && lock().rules == 0x81);
        disarm();
        assert!((status().armed == 0));
    }

    #[test]
    fn fnv_known_answers() {
        assert_eq!(fnv1a(FNV_OFFSET, b""), 0x811c_9dc5);
        assert_eq!(fnv1a(FNV_OFFSET, b"a"), 0xe40c_292c);
        assert_eq!(fnv1a(FNV_OFFSET, b"foobar"), 0xbf9c_f968);
    }
}
