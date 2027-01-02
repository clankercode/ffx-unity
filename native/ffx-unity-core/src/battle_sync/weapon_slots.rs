// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-duel-six-actor-spike).

//! Weapon effects for more than four owners, in a duel (the desktop mod's `Battle/WeaponTable.Pure.cs`, public domain).
//!
//! The game keeps the weapons that have an effect in four slots ([`WEAPONS`] and three arrays beside it) and drops a
//! fifth without a word; that weapon's first effect then looks itself up and finds nothing. Six duelists can own one
//! each, so a weapon that finds the four taken goes into one of [`MORE`] slots kept here, and the functions other
//! code calls — including `opus_get_weapon_index`, which the game's own free and unit paths call — answer for those
//! too. The game's own slots, and all it says of them, stay as they are.
//!
//! A slot here is taken in a duel only. The effects are this game's own picture: nothing of them is hashed or drawn from
//! the battle's random numbers.

use std::sync::atomic::{AtomicBool, AtomicU32, Ordering};
use std::sync::{Mutex, MutexGuard, PoisonError};

use ffx_bridge::{Global, Mem};
use ffx_host::exec::{Exec, Next};
use ffx_host::table::{Args, Conv, Link, Ret, Table};

/// `op_et_weapon_init(oef2, no)`, `op_et_weapon_free(oef2)`, `op_et_weapon_free_all()`.
const INIT: u32 = 0x007f_cb60;
const FREE: u32 = 0x007f_ca90;
const FREE_ALL: u32 = 0x007f_caf0;
/// `op_et_weapon_unit(model)`: one more effect unit of a model's weapon.
const UNIT: u32 = 0x007f_c9b0;
/// `opus_weapon_index(oef2)`: its slot, or -1; asked whether something is a weapon.
const INDEX: u32 = 0x007f_e570;
/// `opus_get_weapon_index(obj)`, `opus_get_weapon_index_by_no(no)`, `opus_get_weapon_by_no(no)`.
/// `op_et_weapon_free` and `op_et_weapon_unit` call the first; `weapon_count` calls the second. None of the three
/// looks past the game's four unless hooked.
const GET_INDEX: u32 = 0x0080_1000;
const GET_INDEX_BY_NO: u32 = 0x0080_1030;
const GET_BY_NO: u32 = 0x0080_0fd0;
/// `opp_anmm_weapon_count(host, set, cmd, work)` and `opu_bind_etc(host, cmd)`: two effect commands that count.
const COUNT_COMMAND: u32 = 0x0081_1050;
const BIND_COMMAND: u32 = 0x0081_4520;
/// `op_oef2_set2(oef2)`, `opu_et_unit(oef2, group, part, id)`, `opu_unit_free_by_oef2(battle, oef2)`.
const SET_OEF2: u32 = 0x007e_3e30;
const ET_UNIT: u32 = 0x007f_d7f0;
const UNIT_FREE: u32 = 0x007f_df70;

/// `g_OpusWeapons` and `g_OpusWeaponNos`: the game's four weapons, and their numbers.
const WEAPONS: Global<u32> = Global::new(0x0119_fea0);
const WEAPON_NOS: Global<u8> = Global::new(0x0119_fe9c);
/// `g_OpusBattle`, and `g_EtChr`: the models that have effects ([`CHRS`] records), the weapon's number at `+0xe`.
const OPUS_BATTLE: Global<u32> = Global::new(0x012a_40c0);
const CHR: Global<[u32; 8]> = Global::new(0x012a_22c0);
const CHRS: u32 = 240;

/// The game's own slots, and those here.
const OWN: u32 = 4;
const MORE: usize = 4;

/// A weapon with an effect; `oef2` 0 in a free slot.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
struct Slot {
    oef2: u32,
    /// Its number: the owner's slot.
    no: u8,
    /// Units made of it so far, and the counter an effect steps up and down.
    units: u8,
    counter: u8,
}

const FREE_SLOT: Slot = Slot { oef2: 0, no: 0xff, units: 0, counter: 0 };

static MORE_SLOTS: Mutex<[Slot; MORE]> = Mutex::new([FREE_SLOT; MORE]);
/// One of them is taken: the one gate every hook but [`on_init`] reads first. Changed under the lock.
static TAKEN: AtomicBool = AtomicBool::new(false);
/// Guest addresses of the extra slots, so [`on_init`] can return the same shape as `op_et_weapon_init` (the address
/// of `g_OpusWeapons[i]`, a word that holds the weapon). 0 until the first one is asked for.
static SLOT_WORDS: AtomicU32 = AtomicU32::new(0);

/// Never held while the game's code runs.
fn slots() -> MutexGuard<'static, [Slot; MORE]> {
    MORE_SLOTS.lock().unwrap_or_else(PoisonError::into_inner)
}

fn change<R>(f: impl FnOnce(&mut [Slot; MORE]) -> R) -> R {
    let mut s = slots();
    let r = f(&mut s);
    TAKEN.store(s.iter().any(|s| s.oef2 != 0), Ordering::Release);
    r
}

/// All free again. Does not call the game: [`reset`] uses this after the arena is gone.
pub(super) fn clear() {
    change(|s| *s = [FREE_SLOT; MORE]);
    SLOT_WORDS.store(0, Ordering::Release);
}

/// Frees every extra weapon's units and forgets the slots. The game's four are not touched.
pub(super) fn free_extra(e: &mut Exec) {
    let held = change(|s| std::mem::replace(s, [FREE_SLOT; MORE]));
    let base = SLOT_WORDS.swap(0, Ordering::AcqRel);
    if base != 0 {
        e.release(base);
    }
    for s in held.iter().filter(|s| s.oef2 != 0) {
        free(e, s.oef2);
    }
}

type Hook = fn(&mut Exec, &Args, Next) -> Ret;

const HOOKS: [(u32, Hook); 10] = [
    (INIT, on_init),
    (FREE, on_free),
    (FREE_ALL, on_free_all),
    (UNIT, on_unit),
    (INDEX, on_index),
    (GET_INDEX, on_get_index),
    (GET_INDEX_BY_NO, on_get_index_by_no),
    (GET_BY_NO, on_get_by_no),
    (COUNT_COMMAND, on_count),
    (BIND_COMMAND, on_bind),
];

/// The functions hooked here, for a test's game that has none of them.
#[cfg(test)]
pub(super) fn hooked() -> impl Iterator<Item = u32> {
    HOOKS.into_iter().map(|h| h.0)
}

pub(super) fn register(table: &mut Table) {
    for (at, hook) in HOOKS {
        assert!(table.chain(at, Link::Rust(hook)), "no port at {at:#x}");
    }
}

fn own(mem: &impl Mem, k: u32) -> u32 {
    WEAPONS.ptr(mem).at(k).get(mem)
}

/// The slot here with the number `no`, when the game has none with it.
fn by_number(mem: &impl Mem, no: u32) -> Option<usize> {
    if !TAKEN.load(Ordering::Acquire) || (0..OWN).any(|k| u32::from(WEAPON_NOS.ptr(mem).at(k).get(mem)) == no) {
        return None;
    }
    slots().iter().position(|s| s.oef2 != 0 && u32::from(s.no) == no)
}

/// Whether this weapon is already in an extra slot, or which free one it just took. One lock, so a re-entrant init
/// cannot insert a second copy.
enum Placed {
    Have(usize),
    New,
}

fn on_init(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let (oef2, no) = (args.arg(Conv::Cdecl, 0), args.arg(Conv::Cdecl, 1));
    if oef2 == 0 || !super::duel::on() {
        return next.call(e, args);
    }
    // ours first, as the desktop mod looks: a game slot free again is not a second slot for a weapon that has one here
    if let Some(k) = change(|s| s.iter().position(|slot| slot.oef2 == oef2)) {
        return Ret::eax(slot_word(e, k, oef2));
    }
    if (0..OWN).any(|k| [0, oef2].contains(&own(&e.mem(), k))) {
        return next.call(e, args);
    }
    let no_byte = no.to_le_bytes()[0];
    let placed = change(|s| {
        // a re-entrant init may have taken the slot between the look above and here
        if let Some(k) = s.iter().position(|slot| slot.oef2 == oef2) {
            return Some(Placed::Have(k));
        }
        let k = s.iter().position(|slot| slot.oef2 == 0)?;
        s[k] = Slot { oef2, no: no_byte, ..FREE_SLOT };
        Some(Placed::New)
    });
    let Some(placed) = placed else {
        // the game's own answer for one too many
        return next.call(e, args);
    };
    if let Placed::Have(k) = placed {
        return Ret::eax(slot_word(e, k, oef2));
    }
    // it starts as one of the game's own does. Re-check after each call: a re-entrant free may have dropped the slot.
    ffx_host::log::note(&format!("ffx duel: weapon {no} has an effect beyond the game's four"));
    if !still(oef2) {
        return Ret::eax(4);
    }
    let _ = e.call_cdecl(SET_OEF2, &[oef2]);
    if !still(oef2) {
        return Ret::eax(4);
    }
    // `op_et_oef2_start` returns `opu_et_unit`'s result; a later init of the same weapon returns the slot word
    Ret::eax(e.call_cdecl(ET_UNIT, &[oef2, 0, 0, u32::MAX]).unwrap_or(0))
}

fn still(oef2: u32) -> bool {
    TAKEN.load(Ordering::Acquire) && slots().iter().any(|s| s.oef2 == oef2)
}

/// The address of extra slot `k`, with `oef2` stored there, as `g_OpusWeapons[i]` would hold it. 4 if there is no memory
/// for the word (the game's answer when it drops a weapon).
fn slot_word(e: &mut Exec, k: usize, oef2: u32) -> u32 {
    let mut base = SLOT_WORDS.load(Ordering::Acquire);
    if base == 0 {
        let got = e.alloc((MORE as u32) * 4);
        if got == 0 {
            return 4;
        }
        match SLOT_WORDS.compare_exchange(0, got, Ordering::Release, Ordering::Acquire) {
            Ok(_) => base = got,
            Err(existing) => {
                e.release(got);
                base = existing;
            }
        }
    }
    let at = base + (k as u32) * 4;
    e.mem().write(at, oef2);
    at
}

fn free(e: &mut Exec, oef2: u32) {
    let battle = OPUS_BATTLE.get(&e.mem());
    let _ = e.call_cdecl(UNIT_FREE, &[battle, oef2]);
}

fn on_free(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let oef2 = args.arg(Conv::Cdecl, 0);
    let here = oef2 != 0
        && TAKEN.load(Ordering::Acquire)
        && change(|s| s.iter_mut().find(|s| s.oef2 == oef2).map(|s| *s = FREE_SLOT)).is_some();
    if !here {
        return next.call(e, args);
    }
    free(e, oef2);
    Ret::eax(0)
}

fn on_free_all(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if TAKEN.load(Ordering::Acquire) {
        free_extra(e);
    }
    ret
}

fn on_index(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    Ret::eax(index_of(args.arg(Conv::Cdecl, 0), ret.eax))
}

fn on_get_index(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    Ret::eax(index_of(args.arg(Conv::Cdecl, 0), ret.eax))
}

fn on_get_index_by_no(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    let no = args.arg(Conv::Cdecl, 0);
    if !TAKEN.load(Ordering::Acquire) || ret.eax.cast_signed() >= 0 {
        return ret;
    }
    by_number(&e.mem(), no).map_or(ret, |k| Ret::eax(OWN + k as u32))
}

fn on_get_by_no(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let ret = next.call(e, args);
    if !TAKEN.load(Ordering::Acquire) || ret.eax != 0 {
        return ret;
    }
    let no = args.arg(Conv::Cdecl, 0);
    let mem = e.mem();
    if (0..OWN).any(|k| u32::from(WEAPON_NOS.ptr(&mem).at(k).get(&mem)) == no) {
        return ret;
    }
    let found = slots().iter().find(|s| s.oef2 != 0 && u32::from(s.no) == no).map(|s| s.oef2);
    found.map_or(ret, Ret::eax)
}

/// The game's slot, or `4 + k` for an extra one. `native` is what the unhooked lookup returned (`-1` when it has none).
fn index_of(oef2: u32, native: u32) -> u32 {
    if !TAKEN.load(Ordering::Acquire) || oef2 == 0 || native.cast_signed() >= 0 {
        return native;
    }
    slots().iter().position(|s| s.oef2 == oef2).map_or(native, |k| OWN + k as u32)
}

fn on_unit(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if !TAKEN.load(Ordering::Acquire) {
        return next.call(e, args);
    }
    let model = args.arg(Conv::Cdecl, 0);
    let found = {
        let mem = e.mem();
        let record = |k: u32| CHR.ptr(&mem).at(k).addr;
        (0..CHRS)
            .find(|&k| model != 0 && mem.read::<u32>(record(k)) == model)
            .and_then(|k| Some((k, by_number(&mem, mem.read::<u16>(record(k) + 0xe).into())?)))
    };
    let Some((record, slot)) = found else { return next.call(e, args) };
    let (oef2, units) = change(|s| {
        let s = &mut s[slot];
        let n = s.units;
        s.units = n.wrapping_add(1);
        (s.oef2, n)
    });
    let id = ((u32::from(units) + 0x30_0000) << 8) + record;
    let _ = e.call_cdecl(ET_UNIT, &[oef2, 0, 9, id]);
    Ret::eax(id)
}

fn on_count(e: &mut Exec, args: &Args, next: Next) -> Ret {
    let [host, set, cmd, work] = [0, 1, 2, 3].map(|k| args.arg(Conv::Cdecl, k));
    let found = TAKEN.load(Ordering::Acquire).then(|| {
        let mem = e.mem();
        let part = (u32::from(mem.read::<u16>(work + 0x4c)) << 8).wrapping_add(mem.read(set + 0x20));
        by_number(&mem, mem.read::<u8>(part.wrapping_add(0x18)).into())
    });
    let Some(slot) = found.flatten() else { return next.call(e, args) };
    let down = e.mem().read::<u16>(host + 0x21a) & 0x1000 != 0;
    change(|s| {
        let n = &mut s[slot].counter;
        *n = if down { n.saturating_sub(1) } else { (*n + 1).min(0x7f) };
    });
    Ret::eax(cmd.wrapping_add(2))
}

fn on_bind(e: &mut Exec, args: &Args, next: Next) -> Ret {
    /// The command's kind that asks for a weapon's counter, and what it jumps above.
    const ASKS: i16 = 0xd;
    const ABOVE: u8 = 0x20;
    let [host, cmd] = [0, 1].map(|k| args.arg(Conv::Cdecl, k));
    let found = (TAKEN.load(Ordering::Acquire) && e.mem().read::<i16>(cmd + 2) == ASKS).then(|| {
        let mem = e.mem();
        let unit: u32 = mem.read(host + 0x220);
        by_number(&mem, mem.read::<u8>(unit.wrapping_add(0x18)).into())
    });
    let Some(slot) = found.flatten() else { return next.call(e, args) };
    let jumps = slots()[slot].counter > ABOVE;
    let by = if jumps { i32::from(e.mem().read::<i16>(cmd + 4)) } else { 6 };
    Ret::eax(cmd.wrapping_add_signed(by))
}

#[cfg(test)]
mod tests {
    use super::super::tests::fresh;
    use super::*;
    use ffx_host::table::{Entry, Port};

    /// Spare mapped memory of the test's image, for what the effect commands read.
    const AT: u32 = 0x0226_0000;
    const WEAPON: u32 = 0x1000;
    const BATTLE: u32 = 0x7777;

    thread_local! {
        static CALLS: std::cell::RefCell<Vec<(u32, Vec<u32>)>> = const { std::cell::RefCell::new(Vec::new()) };
    }

    thread_local! {
        static REENTER: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
    }

    fn told<const AT: u32, const WORDS: usize>(e: &mut Exec, args: &Args) -> Ret {
        CALLS.with_borrow_mut(|c| c.push((AT, args.stack[..WORDS].to_vec())));
        if AT == SET_OEF2 && REENTER.with(|c| c.replace(false)) {
            let oef2 = args.stack[0];
            let _ = e.call_cdecl(INIT, &[oef2, 9]);
        }
        Ret::eax(0x55)
    }

    /// The game's own functions on a bare image, with the three that make and free units only noted.
    fn game() -> Exec {
        let mut table = ffx_host::ports::ported();
        for (at, words, port) in [
            (SET_OEF2, 1, told::<SET_OEF2, 1> as fn(&mut Exec, &Args) -> Ret),
            (ET_UNIT, 4, told::<ET_UNIT, 4>),
            (UNIT_FREE, 2, told::<UNIT_FREE, 2>),
            // `dbgPrintf`
            (0x0062_f500, 0, told::<0x0062_f500, 0>),
        ] {
            table.register(at, Entry { name: "test_effects", conv: Conv::Cdecl, words, port: Port::Exec(port) });
        }
        register(&mut table);
        let e = crate::test_support::test_exec(table);
        let mut mem = e.mem();
        (0..OWN).for_each(|k| WEAPON_NOS.ptr(&mem).at(k).set(&mut mem, 0xff));
        OPUS_BATTLE.set(&mut mem, BATTLE);
        CALLS.with_borrow_mut(Vec::clear);
        e
    }

    fn call(e: &mut Exec, at: u32, words: &[u32]) -> u32 {
        e.call_cdecl(at, words).unwrap()
    }

    fn calls() -> Vec<(u32, Vec<u32>)> {
        CALLS.with_borrow_mut(std::mem::take).into_iter().filter(|c| c.0 != 0x0062_f500).collect()
    }

    /// Owner `no`'s model has record `no + 10`.
    fn model(e: &Exec, no: u32) -> u32 {
        let mem = &mut e.mem();
        let record = CHR.ptr(mem).at(no + 10).addr;
        mem.write(record, 0x9000 + no);
        mem.write(record + 0xe, no as u16);
        0x9000 + no
    }

    /// What the four functions with a number to look up say of owner `no`.
    fn asked(e: &mut Exec, no: u32) -> [u32; 5] {
        let (host, set, cmd, work, unit) = (AT, AT + 0x400, AT + 0x500, AT + 0x600, AT + 0x700);
        let model = model(e, no);
        let mut mem = e.mem();
        mem.write(set + 0x20, unit);
        mem.write(host + 0x220, unit);
        mem.write(unit + 0x18, no as u8);
        mem.write(cmd + 2, 0xdu16);
        mem.write(cmd + 4, 0x40u16);
        let first = call(e, BIND_COMMAND, &[host, cmd]) - cmd;
        (0..0x21).for_each(|_| assert_eq!(call(e, COUNT_COMMAND, &[host, set, cmd, work]), cmd + 2));
        let then = call(e, BIND_COMMAND, &[host, cmd]) - cmd;
        e.mem().write(host + 0x21a, 0x1000u16);
        call(e, COUNT_COMMAND, &[host, set, cmd, work]);
        e.mem().write(host + 0x21a, 0u16);
        let down = call(e, BIND_COMMAND, &[host, cmd]) - cmd;
        [first, then, down, call(e, UNIT, &[model]), call(e, UNIT, &[model])]
    }

    #[test]
    fn six_weapons_each_answer_as_the_first_does() {
        let _one = fresh();
        let mut e = game();
        super::super::duel::tests::pretend(true);
        for no in 0..6 {
            call(&mut e, INIT, &[WEAPON + no, no]);
            let started = [(SET_OEF2, vec![WEAPON + no]), (ET_UNIT, vec![WEAPON + no, 0, 0, u32::MAX])];
            assert_eq!(calls(), started, "owner {no} starts");
            call(&mut e, INIT, &[WEAPON + no, no]);
            assert_eq!(calls(), [], "once");
        }
        assert_eq!((0..OWN).map(|k| own(&e.mem(), k)).collect::<Vec<_>>(), [0x1000, 0x1001, 0x1002, 0x1003]);
        assert_eq!((0..7).map(|no| call(&mut e, INDEX, &[WEAPON + no])).collect::<Vec<_>>(), [0, 1, 2, 3, 4, 5, u32::MAX]);
        assert_eq!(call(&mut e, INDEX, &[0]), u32::MAX, "a free slot is no weapon");
        for no in 0..6 {
            let id = 0x3000_0000 + no + 10;
            assert_eq!(asked(&mut e, no), [6, 0x40, 6, id, id + 0x100], "owner {no}");
            let units = [id, id + 0x100].map(|id| (ET_UNIT, vec![WEAPON + no, 0, 9, id]));
            assert_eq!(calls(), units, "owner {no}");
        }
        // one of the game's four is free again: a weapon that has a slot here keeps to that one
        call(&mut e, FREE, &[WEAPON]);
        calls();
        call(&mut e, INIT, &[WEAPON + 4, 4]);
        assert_eq!((calls(), own(&e.mem(), 0)), (vec![], 0), "owner 4 has one slot");
        assert_eq!(call(&mut e, INDEX, &[WEAPON + 4]), 4);
        call(&mut e, INIT, &[WEAPON, 0]);
        assert_eq!((calls().len(), own(&e.mem(), 0)), (2, WEAPON), "the free one is the next new one's");
        // one leaves, and its slot is the next one's
        call(&mut e, FREE, &[WEAPON + 4]);
        assert_eq!(calls(), [(UNIT_FREE, vec![BATTLE, WEAPON + 4])]);
        assert_eq!(call(&mut e, INDEX, &[WEAPON + 4]), u32::MAX);
        call(&mut e, INIT, &[WEAPON + 9, 9]);
        calls();
        assert_eq!(call(&mut e, INDEX, &[WEAPON + 9]), 4);
        // the battle's end, even once the duel is over; the game frees its own without the table
        super::super::duel::tests::pretend(false);
        call(&mut e, FREE_ALL, &[]);
        assert_eq!(calls(), [9, 5].map(|no| (UNIT_FREE, vec![BATTLE, WEAPON + no])));
        assert_eq!((0..OWN).map(|k| own(&e.mem(), k)).collect::<Vec<_>>(), [0; 4]);
        assert!(!TAKEN.load(Ordering::Acquire));
        assert_eq!(*slots(), [FREE_SLOT; MORE]);
    }

    /// Outside a duel the hooks change nothing: a fifth weapon is dropped, with the game's own answer.
    #[test]
    fn without_a_duel_the_fifth_weapon_is_the_games_affair() {
        let _one = fresh();
        let mut e = game();
        for no in 0..4 {
            assert_eq!(call(&mut e, INIT, &[WEAPON + no, no]), 0x55);
        }
        calls();
        assert_eq!(call(&mut e, INIT, &[WEAPON + 4, 4]), 4);
        assert_eq!(calls(), []);
        assert_eq!(call(&mut e, INDEX, &[WEAPON + 4]), u32::MAX);
        assert!(!TAKEN.load(Ordering::Acquire));
        // and in one, more than eight are
        super::super::duel::tests::pretend(true);
        let answers: Vec<_> = (4..9).map(|no| call(&mut e, INIT, &[WEAPON + no, no])).collect();
        assert_eq!(answers, [0x55, 0x55, 0x55, 0x55, 4]);
        super::super::duel::tests::pretend(false);
        clear();
    }

    /// The lookups `op_et_weapon_free` and `weapon_count` call see an extra slot, a second init returns a slot word,
    /// a re-entrant init does not take another, and ending the duel frees the units.
    #[test]
    fn extra_slots_are_looked_up_and_freed_with_the_duel() {
        let _one = fresh();
        let mut e = game();
        super::super::duel::tests::pretend(true);
        for no in 0..OWN {
            call(&mut e, INIT, &[WEAPON + no, no]);
        }
        calls();
        call(&mut e, INIT, &[WEAPON + 4, 4]);
        calls();
        let again = call(&mut e, INIT, &[WEAPON + 4, 4]);
        assert_ne!(again, WEAPON + 4, "not the object");
        assert_ne!(again, 4, "not dropped");
        assert_eq!(e.mem().read::<u32>(again), WEAPON + 4, "the slot word holds the weapon");
        assert_eq!(call(&mut e, GET_INDEX, &[WEAPON + 4]), 4);
        assert_eq!(call(&mut e, GET_INDEX_BY_NO, &[4]), 4);
        assert_eq!(call(&mut e, GET_BY_NO, &[4]), WEAPON + 4);
        assert_eq!(call(&mut e, GET_INDEX, &[WEAPON]), 0, "a game slot is still the game's");
        REENTER.with(|c| c.set(true));
        call(&mut e, INIT, &[WEAPON + 5, 5]);
        assert_eq!(slots().iter().filter(|s| s.oef2 == WEAPON + 5).count(), 1, "no second slot");
        assert_eq!(call(&mut e, GET_INDEX, &[WEAPON + 5]), 5);
        calls();
        super::super::duel::tests::pretend(false);
        // a running duel whose battle is already gone: `over` frees the extra units, not only `FREE_ALL`
        super::super::duel::test_begin(&mut e);
        super::super::duel::over(&mut e);
        let freed: Vec<u32> = calls().into_iter().filter(|c| c.0 == UNIT_FREE).map(|c| c.1[1]).collect();
        assert!(freed.contains(&(WEAPON + 4)) && freed.contains(&(WEAPON + 5)), "{freed:?}");
        assert!(!TAKEN.load(Ordering::Acquire));
    }
}
