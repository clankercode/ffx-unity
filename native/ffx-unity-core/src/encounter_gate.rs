// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B614, mp-encounters).

//! Random battles as a mod may steer them: switched off, or held for a moment before they start.
//!
//! **The switch is not the game's.** The game's own word, `g_BattleEnable`, is never written here. While a mod wants
//! no random battles, the hook on the roll (`MsBattleEncountExe`) answers "none" and the game's function is not asked:
//! no step counts and nothing is drawn, as with the game's own word at 0. So that word always says what the GAME
//! wants, whatever a script did to it meanwhile, and it holds again the moment the mod's wish goes: nothing was saved
//! that could be put back wrongly.
//!
//! **The hold defers the start, not the request.** A roll that hits leaves `g_BtlExe` at 1, and `MsBattleProcess` asks
//! `MsBattleExe` for that battle every update until the byte is 0 again. While a mod holds, the hook on `MsBattleExe`
//! answers without calling it: the request stays the game's own, in the game's own memory, and every way out of a hold is
//! the same one, calling the game's function. Meanwhile `MsBattleCheck` says "battle", so no step is rolled, the field
//! menu stays shut and no map jump is taken. A room change drops the request, as it always did (`MsBattleExeClear`).
//!
//! **Story battles** ask through `MsBattleLabelExe` (`g_BtlExe` 2), which no hook here touches: one that comes during a
//! hold starts at once. A slot a script forces (`g_BtlForcedEncount` and its second word) comes through the roll, but
//! the game takes it before it reads any switch: it is neither vetoed nor held.
//!
//! **Nobody is left without battles, or stuck in a held one.** A wish holds for [`LEASE_MS`] after the frontend last said
//! it (it says it every frame): a frontend that dies without a word takes it along. No battle is held longer than
//! [`HOLD_MS`].
//!
//! With no wish every hook reads one atomic and calls `next`.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use ffx_battle::minor::bridge::ENCOUNT_ON;
use ffx_battle::process::bridge::{BATTLE_ENABLE, ENCOUNT_MODE, FORCED_ON, FORCED_ON2, GROUP_INDEX, SLOT_INDEX};
use ffx_battle::state::bridge::{EXE, FIELD_INDEX};
use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `MsBattleEncountExe(map, group, step)` (cdecl): a step's roll. -1 when a battle was asked for, else 0.
const ENCOUNT_EXE: u32 = 0x0078_0d10;
/// `MsBattleExe(mode, field, group, slot)` (cdecl): a battle starts (mode 0: from the field).
const BATTLE_EXE: u32 = 0x0078_1020;

/// Ctrl work 0's `+0x210` and `g_SaveData + 0x13`: see [`scripts_allow`].
const CTRL0_FLAGS: u32 = 0x0132_5db0;
const SAVE_BATTLE_STATUS: u32 = 0x0112_caa3;

/// How long a wish holds after the frontend last said it.
pub const LEASE_MS: u64 = 10_000;
/// The longest a battle is held (the desktop mod's limit): then it starts by itself.
pub const HOLD_MS: u64 = 8_000;

/// `ffxu_encounters_state`: what decides whether a step can lead to a random battle.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Status {
    /// The game's own switches: `g_BattleEnable`, and those of the field's scripts ([`scripts_allow`]).
    pub game_on: u32,
    /// `g_EncountMode`: the player's booster (0 none, 1 normal, 2 frequent).
    pub mode: u32,
    /// `g_BtlEncountOn`: 0 while somebody wears No Encounters (it counts in mode 1 only).
    pub gear_on: u32,
    /// A mod's wish for none holds.
    pub off: u32,
    /// A mod's wish to hold those that come holds.
    pub hold: u32,
    /// How many battles were held so far in this process: another number, another battle.
    pub held: u32,
    /// The held battle's label (`map << 16 | formation`); 0 when it cannot be read.
    pub label: u32,
    /// How long it is still held at most, in milliseconds; 0 when none is.
    pub left_ms: u32,
}
const _: () = assert!(size_of::<Status>() == 32);

/// The battle a step's roll asked for while a mod holds.
#[derive(Clone, Copy)]
struct Asked {
    scene: Scene,
    label: u32,
    since: u64,
}

/// The battle asked for: `g_BtlFieldIndex`, the group and the slot.
type Scene = (i16, u8, u8);

struct Gate {
    off: bool,
    hold: bool,
    /// When the frontend last said what it wants.
    said: u64,
    asked: Option<Asked>,
    /// [`Status::held`]. It outlives the game, so that a reader never takes a new battle for the last one.
    held: u32,
}

impl Gate {
    const IDLE: Self = Self { off: false, hold: false, said: 0, asked: None, held: 0 };

    fn busy(&self) -> bool {
        self.off || self.hold || self.asked.is_some()
    }

    /// What is wanted from now on. Without a hold, the battle held now is let go.
    fn wish(&mut self, off: bool, hold: bool) {
        self.off = off;
        self.hold = hold;
        if !hold {
            self.asked = None;
        }
    }

    /// Drops the wishes nobody has repeated.
    fn expire(&mut self, now: u64) {
        if now.saturating_sub(self.said) > LEASE_MS {
            self.wish(false, false);
        }
    }

    /// How long the battle at `scene` is still held.
    fn left(&self, scene: Scene, now: u64) -> u64 {
        match self.asked {
            Some(a) if a.scene == scene => HOLD_MS.saturating_sub(now.saturating_sub(a.since)),
            _ => 0,
        }
    }
}

static GATE: Mutex<Gate> = Mutex::new(Gate::IDLE);
/// [`Gate::busy`]: what every hook reads first.
static ACTIVE: AtomicBool = AtomicBool::new(false);

/// Changes the state and sets the flag to match. Never held while the game's code runs.
fn change<R>(f: impl FnOnce(&mut Gate) -> R) -> R {
    let mut g: MutexGuard<'_, Gate> = GATE.lock().unwrap_or_else(PoisonError::into_inner);
    let r = f(&mut g);
    ACTIVE.store(g.busy(), Ordering::Release);
    r
}

/// Milliseconds of real time (the game's own clock stands still while it is paused).
fn now_ms() -> u64 {
    #[cfg(test)]
    {
        tests::NOW.load(Ordering::Relaxed)
    }
    #[cfg(not(test))]
    {
        static START: std::sync::OnceLock<std::time::Instant> = std::sync::OnceLock::new();
        START.get_or_init(std::time::Instant::now).elapsed().as_millis() as u64
    }
}

/// [`want`]'s flags: no random battles; hold those that come. A call without [`HOLD`] lets the one held now go.
pub const OFF: u32 = 1;
pub const HOLD: u32 = 2;

/// What the frontend wants from now on, for [`LEASE_MS`]: [`OFF`] and [`HOLD`], or 0 for the game's own way.
pub fn want(flags: u32) {
    let now = now_ms();
    change(|g| {
        g.said = now;
        g.wish(flags & OFF != 0, flags & HOLD != 0);
    });
}

/// The game stopped: its memory is gone, and what was wanted of it.
pub fn reset() {
    change(|g| *g = Gate { held: g.held, ..Gate::IDLE });
}

fn scene(mem: &ArenaMem) -> Scene {
    (FIELD_INDEX.get(mem), GROUP_INDEX.get(mem), SLOT_INDEX.get(mem))
}

/// Whether the field's scripts let a step count, as `AtelUpdateBattleStatus` asks before it calls the roll: bit 0 of
/// ctrl work 0's `+0x210` (native 0x00aa, which 58 shipped events use; a room's set-up puts it on), and bit 1 or 2 of
/// `g_SaveData + 0x13` (native 0x00e2: the title's and test events' only; every script pass puts bit 1 on again first).
fn scripts_allow(mem: &ArenaMem) -> bool {
    mem.read::<u32>(CTRL0_FLAGS) & 1 != 0 && mem.read::<u8>(SAVE_BATTLE_STATUS) & 6 != 0
}

/// The game's switches as they stand, and the wish.
pub fn status(arena: &Arc<Arena>) -> Status {
    let mem = ArenaMem { arena: Arc::clone(arena) };
    let game_on = BATTLE_ENABLE.get(&mem) != 0 && scripts_allow(&mem);
    let (mode, gear_on) = (ENCOUNT_MODE.get(&mem), ENCOUNT_ON.get(&mem) != 0);
    // a room change took the request back: nothing is held any more
    let (asks, scene) = (EXE.get(&mem) == 1, scene(&mem));
    let now = now_ms();
    change(|g| {
        g.expire(now);
        let left_ms = if asks { g.left(scene, now) as u32 } else { 0 };
        Status {
            game_on: u32::from(game_on),
            mode,
            gear_on: u32::from(gear_on),
            off: u32::from(g.off),
            hold: u32::from(g.hold),
            held: g.held,
            label: g.asked.filter(|_| left_ms != 0).map_or(0, |a| a.label),
            left_ms,
        }
    })
}

pub fn register(table: &mut Table) {
    assert!(table.chain(ENCOUNT_EXE, Link::Rust(on_encount_exe)));
    assert!(table.chain(BATTLE_EXE, Link::Rust(on_battle_exe)));
}

/// A script forces the next battle's slot: the roll's first branch, which asks no switch.
fn forced(e: &Exec) -> bool {
    let mem = ArenaMem { arena: Arc::clone(e.arena()) };
    FORCED_ON.get(&mem) != 0 && FORCED_ON2.get(&mem) != 0
}

fn on_encount_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() {
        return next.call(e, args);
    }
    let now = now_ms();
    let (off, hold) = change(|g| {
        g.expire(now);
        g.asked = None; // the game rolls only while nothing is asked for: that battle is gone
        (g.off, g.hold)
    });
    if forced(e) {
        return next.call(e, args);
    }
    if off {
        return Ret::eax(0);
    }
    let ret = next.call(e, args);
    let mem = ArenaMem { arena: Arc::clone(e.arena()) };
    if hold && EXE.get(&mem) == 1 {
        let scene = scene(&mem);
        let label = crate::encounters::label_of(e.arena(), scene.0, scene.1, scene.2).unwrap_or(0);
        change(|g| {
            // the wish may have gone while the game rolled
            if g.hold {
                g.held = g.held.wrapping_add(1);
                g.asked = Some(Asked { scene, label, since: now });
            }
        });
    }
    ret
}

/// `MsBattleProcess` asks every update while `g_BtlExe` is set and no battle runs.
fn on_battle_exe(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !ACTIVE.load(Ordering::Acquire) || !e.is_main() || args.arg(Conv::Cdecl, 0) != 0 {
        return next.call(e, args);
    }
    let (asks, scene) = {
        let mem = ArenaMem { arena: Arc::clone(e.arena()) };
        (EXE.get(&mem) == 1, scene(&mem))
    };
    let now = now_ms();
    let wait = change(|g| {
        g.expire(now);
        let wait = asks && g.left(scene, now) != 0;
        if !wait {
            g.asked = None;
        }
        wait
    });
    if wait { Ret::eax(0) } else { next.call(e, args) }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::encounters::tests::put_table;
    use ffx_battle::state::bridge::STATUS;
    use ffx_host::table::{Entry, Port};
    use std::sync::atomic::AtomicU64;

    /// The tests' clock, in milliseconds.
    pub(super) static NOW: AtomicU64 = AtomicU64::new(0);

    /// The state is the process's: one test at a time, each from a fresh one.
    fn fresh() -> MutexGuard<'static, ()> {
        let one = crate::battle_sync::one_game();
        reset();
        NOW.store(1_000_000, Ordering::Relaxed);
        one
    }

    fn pass(ms: u64) {
        NOW.fetch_add(ms, Ordering::Relaxed);
    }

    /// A step the game answers with a battle whenever its own switch is on (`MsBattleEncountExe`).
    fn game_encount_exe(e: &mut Exec, _: &Args) -> Ret {
        let mut mem = e.mem();
        let forced = FORCED_ON.get(&mem) != 0 && FORCED_ON2.get(&mem) != 0;
        if !forced && BATTLE_ENABLE.get(&mem) == 0 {
            return Ret::eax(0);
        }
        EXE.set(&mut mem, 1);
        FIELD_INDEX.set(&mut mem, 1);
        GROUP_INDEX.set(&mut mem, 1);
        SLOT_INDEX.set(&mut mem, 1);
        Ret::eax(u32::MAX)
    }

    /// `MsBattleExe`: the request is taken and the battle runs.
    fn game_battle_exe(e: &mut Exec, _: &Args) -> Ret {
        EXE.set(&mut e.mem(), 0);
        STATUS.set(&mut e.mem(), 1);
        Ret::eax(0x1234)
    }

    /// `MsBattleProcess` outside a battle: a battle asked for starts. Whether one did.
    fn update(e: &mut Exec) -> bool {
        let mem = ArenaMem { arena: Arc::clone(e.arena()) };
        if EXE.get(&mem) != 0 {
            let (f, g, s) = scene(&mem);
            e.call_cdecl(BATTLE_EXE, &[0, f as u32, u32::from(g), u32::from(s)]).unwrap();
        }
        STATUS.get(&e.mem()) != 0
    }

    /// A step's roll hits while a mod holds: the game asks for a battle, and it does not start.
    fn held() -> Exec {
        let mut e = game();
        want(HOLD);
        e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        assert!(!update(&mut e) && !update(&mut e), "held");
        assert_eq!(EXE.get(&e.mem()), 1, "the request stays the game's own");
        e
    }

    fn game() -> Exec {
        let mut table = Table::new();
        for (at, name, port) in [
            (ENCOUNT_EXE, "test_encount_exe", game_encount_exe as fn(&mut Exec, &Args) -> Ret),
            (BATTLE_EXE, "test_battle_exe", game_battle_exe),
        ] {
            table.register(at, Entry { name, conv: Conv::Cdecl, words: 4, port: Port::Exec(port) });
        }
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut mem = e.mem();
        BATTLE_ENABLE.set(&mut mem, 1);
        ENCOUNT_MODE.set(&mut mem, 1);
        ENCOUNT_ON.set(&mut mem, 1);
        mem.write(CTRL0_FLAGS, 1u32);
        mem.write(SAVE_BATTLE_STATUS, 2u8);
        put_table(&e);
        e
    }

    /// Whether a step led to a battle; the request is taken back.
    fn step(e: &mut Exec) -> bool {
        let r = e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        let asked = EXE.get(&e.mem()) != 0;
        assert_eq!(asked, r == u32::MAX, "the answer and the request agree");
        EXE.set(&mut e.mem(), 0);
        asked
    }

    #[test]
    fn off_vetoes_the_roll_and_leaves_the_games_own_switch_alone() {
        let _one = fresh();
        let mut e = game();
        assert!(step(&mut e), "nothing wanted: the game's own");
        want(OFF);
        assert!(!step(&mut e));
        assert_eq!(BATTLE_ENABLE.get(&e.mem()), 1, "the game's word is never written");
        let s = status(e.arena());
        assert_eq!((s.game_on, s.mode, s.gear_on, s.off), (1, 1, 1, 1));
        want(0);
        assert!(step(&mut e));
        assert_eq!(status(e.arena()).off, 0);
    }

    /// Set by the functions behind the scripts' natives 0x00aa and 0x00e2, on the game's own ports.
    #[test]
    fn a_field_scripts_switch_is_the_games_word_too() {
        const SET_STATUS: u32 = 0x0086_f3d0; // Native_00aa_SetBattleStatus
        const SET_STATUS_SYS: u32 = 0x0086_f430; // Native_00e2_SetBattleStatusSys
        let _one = fresh();
        let mut e = crate::test_support::test_exec(ffx_host::ports::table());
        BATTLE_ENABLE.set(&mut e.mem(), 1);
        for f in [SET_STATUS, SET_STATUS_SYS] {
            e.call_cdecl(f, &[1]).unwrap();
        }
        assert_eq!(status(e.arena()).game_on, 1);
        for f in [SET_STATUS, SET_STATUS_SYS] {
            e.call_cdecl(f, &[0]).unwrap();
            assert_eq!(status(e.arena()).game_on, 0, "{f:#x}: a script has them off");
            assert_eq!(BATTLE_ENABLE.get(&e.mem()), 1, "in a word of its own");
            e.call_cdecl(f, &[1]).unwrap();
            assert_eq!(status(e.arena()).game_on, 1, "{f:#x}");
        }
        // the roll takes the byte's other bit (AtelGetBattleStatusDummyEnc) as well
        e.mem().write(SAVE_BATTLE_STATUS, 4u8);
        assert_eq!(status(e.arena()).game_on, 1);
    }

    #[test]
    fn a_scripts_forced_slot_is_no_random_battle_and_goes_through() {
        let _one = fresh();
        let mut e = game();
        want(OFF);
        FORCED_ON.set(&mut e.mem(), 1);
        assert!(!step(&mut e), "one word alone forces nothing");
        FORCED_ON2.set(&mut e.mem(), 1);
        assert!(step(&mut e), "the game takes it before it reads any switch");
    }

    #[test]
    fn what_a_script_set_meanwhile_is_what_holds_afterwards() {
        let _one = fresh();
        let mut e = game();
        // on before, switched off by the game while a mod's wish holds
        want(OFF);
        BATTLE_ENABLE.set(&mut e.mem(), 0);
        want(0);
        assert!(!step(&mut e), "the game wants none");
        assert_eq!(status(e.arena()).game_on, 0);
        // off before, switched on by the game meanwhile
        want(OFF);
        BATTLE_ENABLE.set(&mut e.mem(), 1);
        assert!(!step(&mut e));
        want(0);
        assert!(step(&mut e), "the game wants them");
    }

    #[test]
    fn a_wish_nobody_repeats_ends_by_itself() {
        let _one = fresh();
        let mut e = game();
        want(OFF);
        pass(LEASE_MS);
        assert!(!step(&mut e));
        want(OFF); // said again: from here on
        pass(LEASE_MS);
        assert!(!step(&mut e));
        pass(1);
        assert!(step(&mut e), "the frontend is gone");
        assert!(!ACTIVE.load(Ordering::Acquire));
    }

    #[test]
    fn a_stopped_game_takes_the_wish_along() {
        let _one = fresh();
        let mut e = game();
        want(OFF);
        assert!(!step(&mut e));
        reset();
        assert!(step(&mut e));
    }

    #[test]
    fn a_rolled_battle_is_held_told_and_starts_when_let_go() {
        let _one = fresh();
        let before = status(game().arena()).held;
        let mut e = held();
        pass(3_000);
        let s = status(e.arena());
        assert_eq!((s.hold, s.held, s.left_ms), (1, before + 1, 5_000));
        assert_eq!(s.label, 70 << 16 | 9, "map 70, group 1, slot 1");
        want(HOLD);
        assert!(!update(&mut e), "said again: the same battle");
        want(0);
        assert!(update(&mut e));
        let s = status(e.arena());
        assert_eq!((s.hold, s.held, s.label, s.left_ms), (0, before + 1, 0, 0));
        assert!(!ACTIVE.load(Ordering::Acquire));
    }

    #[test]
    fn let_go_and_hold_again_starts_this_one_and_holds_the_next() {
        let _one = fresh();
        let mut e = held();
        want(0);
        want(HOLD);
        assert!(update(&mut e));
        STATUS.set(&mut e.mem(), 0);
        e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        assert!(!update(&mut e));
    }

    #[test]
    fn a_held_battle_starts_by_itself_after_the_limit() {
        let _one = fresh();
        let mut e = held();
        // the frontend lives and says it every frame
        for _ in 0..HOLD_MS / 1_000 - 1 {
            pass(1_000);
            want(HOLD);
            assert!(!update(&mut e));
        }
        pass(999);
        want(HOLD);
        assert!(!update(&mut e));
        assert_eq!(status(e.arena()).left_ms, 1);
        pass(1);
        want(HOLD);
        assert!(update(&mut e), "8 s are over");
        assert_eq!(status(e.arena()).left_ms, 0);
    }

    #[test]
    fn a_frontend_that_is_gone_holds_nothing() {
        let _one = fresh();
        let mut e = game();
        want(HOLD);
        pass(LEASE_MS); // the last word, then nothing
        e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        assert!(!update(&mut e));
        pass(1);
        assert!(update(&mut e));
    }

    #[test]
    fn a_stopped_game_forgets_the_held_battle_and_counts_on() {
        let _one = fresh();
        let mut e = held();
        let n = status(e.arena()).held;
        reset();
        let s = status(e.arena());
        assert_eq!((s.held, s.left_ms), (n, 0));
        assert!(update(&mut e));
        let again = held();
        assert_eq!(status(again.arena()).held, n + 1);
    }

    #[test]
    fn a_story_battle_is_never_held_not_even_during_a_hold() {
        let _one = fresh();
        let mut e = game();
        want(HOLD | OFF);
        EXE.set(&mut e.mem(), 2);
        assert!(update(&mut e), "no roll asked for it");
        // one that takes the place of a held one, the very same formation included
        let mut e = held();
        EXE.set(&mut e.mem(), 2);
        assert_eq!(status(e.arena()).left_ms, 0);
        assert!(update(&mut e));
    }

    #[test]
    fn a_scripts_forced_slot_is_not_held() {
        let _one = fresh();
        let mut e = game();
        want(HOLD);
        FORCED_ON.set(&mut e.mem(), 1);
        FORCED_ON2.set(&mut e.mem(), 1);
        e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        assert!(update(&mut e));
        // nor right after a held battle of the same formation that a room change took back
        let mut e = held();
        EXE.set(&mut e.mem(), 0);
        FORCED_ON.set(&mut e.mem(), 1);
        FORCED_ON2.set(&mut e.mem(), 1);
        e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        assert!(update(&mut e), "the script's battle is not the one that was held");
    }

    #[test]
    fn a_battle_no_roll_asked_for_is_not_held() {
        let _one = fresh();
        let mut e = game();
        want(HOLD);
        EXE.set(&mut e.mem(), 1); // ffx-host's own request writes the same byte
        assert!(update(&mut e));
        // nor one put in a held one's place
        let mut e = held();
        SLOT_INDEX.set(&mut e.mem(), 0);
        assert!(update(&mut e));
    }

    #[test]
    fn a_room_change_takes_the_request_and_the_hold_with_it() {
        let _one = fresh();
        let mut e = held();
        EXE.set(&mut e.mem(), 0); // MsBattleExeClear
        assert_eq!(status(e.arena()).left_ms, 0);
        assert!(!update(&mut e), "no battle, as the game has it");
        e.call_cdecl(ENCOUNT_EXE, &[0x46, 0, 0]).unwrap();
        assert_eq!(status(e.arena()).left_ms, HOLD_MS as u32, "the next one is a new one");
    }

    #[test]
    fn the_games_other_ways_into_a_battle_are_its_own() {
        let _one = fresh();
        let mut e = held();
        assert_eq!(e.call_cdecl(BATTLE_EXE, &[1, 1, 1, 1]).unwrap(), 0x1234, "mode 1 is not the field's");
    }
}
