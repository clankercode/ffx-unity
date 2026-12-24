// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B614, mp-encounters).

//! Random battles as a mod may steer them: switched off.
//!
//! **The switch is not the game's.** The game's own word, `g_BattleEnable`, is never written here. While a mod wants
//! no random battles, the hook on the roll (`MsBattleEncountExe`) answers "none" and the game's function is not asked:
//! no step counts and nothing is drawn, as with the game's own word at 0. So that word always says what the GAME
//! wants, whatever a script did to it meanwhile, and it holds again the moment the mod's wish goes: nothing was saved
//! that could be put back wrongly.
//!
//! **Story battles** ask through `MsBattleLabelExe`, which no hook here touches. A slot a script forces
//! (`g_BtlForcedEncount` and its second word) comes through the roll, but the game takes it before it reads any
//! switch: so does the hook.
//!
//! **Nobody is left without battles.** A wish holds for [`LEASE_MS`] after the frontend last said it (it says it every
//! frame): a frontend that dies without a word takes it along.
//!
//! With no wish every hook reads one atomic and calls `next`.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use ffx_battle::minor::bridge::ENCOUNT_ON;
use ffx_battle::process::bridge::{BATTLE_ENABLE, ENCOUNT_MODE, FORCED_ON, FORCED_ON2};
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Link, Ret, Table};

/// `MsBattleEncountExe(map, group, step)` (cdecl): a step's roll. -1 when a battle was asked for, else 0.
const ENCOUNT_EXE: u32 = 0x0078_0d10;

/// How long a wish holds after the frontend last said it.
pub const LEASE_MS: u64 = 10_000;

/// `ffxu_encounters_state`: what decides whether a step can lead to a random battle.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct Status {
    /// `g_BattleEnable`: the game's own switch.
    pub game_on: u32,
    /// `g_EncountMode`: the player's booster (0 none, 1 normal, 2 frequent).
    pub mode: u32,
    /// `g_BtlEncountOn`: 0 while somebody wears No Encounters (it counts in mode 1 only).
    pub gear_on: u32,
    /// A mod's wish for none holds.
    pub off: u32,
}
const _: () = assert!(size_of::<Status>() == 16);

struct Gate {
    off: bool,
    /// When the frontend last said what it wants.
    said: u64,
}

impl Gate {
    const IDLE: Self = Self { off: false, said: 0 };

    fn busy(&self) -> bool {
        self.off
    }

    /// Drops the wishes nobody has repeated.
    fn expire(&mut self, now: u64) {
        if now.saturating_sub(self.said) > LEASE_MS {
            self.off = false;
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

/// [`want`]'s flags: no random battles.
pub const OFF: u32 = 1;

/// What the frontend wants from now on, for [`LEASE_MS`]: [`OFF`], or 0 for the game's own way.
pub fn want(flags: u32) {
    let now = now_ms();
    change(|g| {
        g.said = now;
        g.off = flags & OFF != 0;
    });
}

/// The game stopped: its memory is gone, and what was wanted of it.
pub fn reset() {
    change(|g| *g = Gate::IDLE);
}

/// The game's switches as they stand, and the wish.
pub fn status(arena: &Arc<Arena>) -> Status {
    let mem = ArenaMem { arena: Arc::clone(arena) };
    let (game_on, mode, gear_on) = (BATTLE_ENABLE.get(&mem) != 0, ENCOUNT_MODE.get(&mem), ENCOUNT_ON.get(&mem) != 0);
    let now = now_ms();
    change(|g| {
        g.expire(now);
        Status { game_on: u32::from(game_on), mode, gear_on: u32::from(gear_on), off: u32::from(g.off) }
    })
}

pub fn register(table: &mut Table) {
    assert!(table.chain(ENCOUNT_EXE, Link::Rust(on_encount_exe)));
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
    if forced(e) {
        return next.call(e, args);
    }
    let now = now_ms();
    let off = change(|g| {
        g.expire(now);
        g.off
    });
    if off { Ret::eax(0) } else { next.call(e, args) }
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_battle::state::bridge::EXE;
    use ffx_host::table::{Conv, Entry, Port};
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
        Ret::eax(u32::MAX)
    }

    fn game() -> Exec {
        let mut table = Table::new();
        for (at, name, port) in
            [(ENCOUNT_EXE, "test_encount_exe", game_encount_exe as fn(&mut Exec, &Args) -> Ret)]
        {
            table.register(at, Entry { name, conv: Conv::Cdecl, words: 4, port: Port::Exec(port) });
        }
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut mem = e.mem();
        BATTLE_ENABLE.set(&mut mem, 1);
        ENCOUNT_MODE.set(&mut mem, 1);
        ENCOUNT_ON.set(&mut mem, 1);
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
}
