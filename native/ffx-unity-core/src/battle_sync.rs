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
//! Off by default. Disarmed, each hook reads one atomic and calls `next`. Arming takes effect at the
//! next battle's start, so a battle is either tapped whole or not at all.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_battle::state::bridge::STATUS;
use ffx_bridge::Mem as _;
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `MsBattleExe(mode, field, group, slot)` (cdecl): a battle starts (mode 0: from the field).
const BATTLE_EXE: u32 = 0x0078_1020;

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

/// The Start rules byte's bits the tap must know (the protocol's `BattleRules`).
pub const RULE_PARITY_V2: u8 = 0x02;
pub const RULE_PVP: u8 = 0x20;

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

/// The one gate every hook reads first.
static ARMED: AtomicBool = AtomicBool::new(false);

struct State {
    /// The rules byte the next battle starts with.
    rules: u8,
    /// Battles tapped so far.
    battles: u32,
    /// The newest battle's start; `battle` 0 before the first.
    start: Start,
    /// Its save block, as the start found it.
    block: [u8; SAVE_BLOCK_LEN],
}

static STATE: Mutex<State> = Mutex::new(State {
    rules: 0,
    battles: 0,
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

/// Disarms it: every hook only calls `next` again. What was captured stays readable.
pub fn disarm() {
    ARMED.store(false, Ordering::Release);
}

#[cfg(test)]
fn armed() -> bool {
    ARMED.load(Ordering::Acquire)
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
        drop(s);
        one
    }

    /// A spare mapped place in the image for the scene's records.
    const FIELDS: u32 = 0x0200_0000;
    const GROUP: u32 = 0x0200_0100;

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
        assert!(!armed(), "a refusal leaves the tap as it was");
        assert!(arm(0x81) && armed());
        assert!(!arm(0x02));
        assert!(armed() && lock().rules == 0x81);
        disarm();
        assert!(!armed());
    }

    #[test]
    fn fnv_known_answers() {
        assert_eq!(fnv1a(FNV_OFFSET, b""), 0x811c_9dc5);
        assert_eq!(fnv1a(FNV_OFFSET, b"a"), 0xe40c_292c);
        assert_eq!(fnv1a(FNV_OFFSET, b"foobar"), 0xbf9c_f968);
    }
}
