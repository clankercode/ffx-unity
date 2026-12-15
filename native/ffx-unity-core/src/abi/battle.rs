// SPDX-License-Identifier: MIT OR Apache-2.0

//! The battle UI's ABI (lane B10; `native/include/ffx_unity_battle.h`).
use super::{Buf, with_game, write_error};
use crate::game::Game;
use std::ffi::c_char;
use std::ptr;
use std::sync::Mutex;

/// The bytes the last `ffxu_battle_view` handed out.
static HELD: Mutex<Vec<u8>> = Mutex::new(Vec::new());
/// Lane B432: the bytes the last `ffxu_autobattle_state` handed out.
static AUTOBATTLE_HELD: Mutex<Vec<u8>> = Mutex::new(Vec::new());

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_view(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |_| {
            let Ok(mut held) = HELD.lock() else { return 0 };
            *held = crate::battle::encode(&crate::battle::view());
            *out = Buf::from_slice(&held);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Lane B107: the newest update's pending gear spoil model ids (`battle::spoil_models_into`),
/// copied into the caller's `out` (at least `battle::MAX_SPOIL_MODELS` u16s). Kept apart from
/// `ffxu_battle_view` so the "FXBV" layout other lanes extend is not touched.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_spoil_models(g: *mut Game, out: *mut u16, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::battle::MAX_SPOIL_MODELS {
        return -1;
    }
    let mut models = [0u16; crate::battle::MAX_SPOIL_MODELS];
    let n = unsafe {
        with_game(g, |_| {
            crate::battle::spoil_models_into(&crate::battle::view(), &mut models)
        })
    };
    // SAFETY: the caller passes at least `cap` (>= MAX_SPOIL_MODELS) writable u16s, and `n` of
    // them come from the stack array.
    unsafe { ptr::copy_nonoverlapping(models.as_ptr(), out, n) };
    i32::try_from(n).unwrap_or(0)
}

/// Lane B284: the newest update's reserve members' equipped weapon and armour model ids
/// (`battle::reserve_gear_into`: `out[2c]` weapon, `out[2c + 1]` armour of character `c`, 0 none), copied into the
/// caller's `out` (at least `2 * battle::RESERVE_GEAR_CHARACTERS` u16s). Kept apart from `ffxu_battle_view` so the
/// "FXBV" layout other lanes extend is not touched. Returns the reserve members written, -1 for a short buffer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_reserve_gear(g: *mut Game, out: *mut u16, cap: u32) -> i32 {
    const N: usize = 2 * crate::battle::RESERVE_GEAR_CHARACTERS;
    if out.is_null() || (cap as usize) < N {
        return -1;
    }
    let mut gear = [0u16; N];
    let n = unsafe { with_game(g, |_| crate::battle::reserve_gear_into(&crate::battle::view(), &mut gear)) };
    // SAFETY: the caller passes at least `cap` (>= N) writable u16s.
    unsafe { ptr::copy_nonoverlapping(gear.as_ptr(), out, N) };
    i32::try_from(n).unwrap_or(0)
}

/// Lane B430: the battle's steals so far, each recorded from the game's own hit record by the hook on
/// the command calculation (`battle::register_steals`, `battle::stolen_into`; they
/// stay through the results screen, which the game shows once its battle state is gone, till the next
/// battle): at most `battle::MAX_STOLEN` records of `battle::STOLEN_RECORD` bytes
/// into the caller's `out` (as many as fit in `cap`). Kept apart from `ffxu_battle_view` so the
/// "FXBV" layout other lanes extend is not touched. Returns how many were written, -1 for a null `out`.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_stolen(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() {
        return -1;
    }
    let mut stolen = [0u8; crate::battle::STOLEN_RECORD * crate::battle::MAX_STOLEN];
    let all = unsafe {
        with_game(g, |_| crate::battle::stolen_into(&crate::battle::view(), &mut stolen))
    };
    let n = all.min(usize::try_from(cap).unwrap_or(0) / crate::battle::STOLEN_RECORD);
    // SAFETY: the caller passes at least `cap` writable bytes, and `n` records come from the stack
    // array.
    unsafe { ptr::copy_nonoverlapping(stolen.as_ptr(), out, n * crate::battle::STOLEN_RECORD) };
    i32::try_from(n).unwrap_or(0)
}

struct HeldAeons {
    update: u32,
    had: bool,
    bytes: Vec<u8>,
}

/// The bytes the last `ffxu_battle_aeons` handed out (reused across calls).
static AEONS: Mutex<HeldAeons> = Mutex::new(HeldAeons {
    update: 0,
    had: false,
    bytes: Vec::new(),
});

/// Lane B189: the newest update's summon-list aeons ("FXAE",
/// `aeon_preview::encode_into`), read only while a Summon list is open. Kept
/// apart from `ffxu_battle_view` so the "FXBV" layout other lanes extend is not
/// touched. Returns 1 with bytes (a header with no aeons outside a summon list),
/// 0 without a game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_aeons(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |_| {
            let Ok(mut held) = AEONS.lock() else { return 0 };
            let v = crate::battle::view();
            let has = v.aeons.is_some();
            if held.bytes.is_empty() || v.update == 0 || held.update != v.update || held.had != has {
                crate::aeon_preview::encode_into(&mut held.bytes, v.update, v.aeons.as_ref());
                held.update = v.update;
                held.had = has;
            }
            *out = Buf::from_slice(&held.bytes);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Lane B182: the battle results screen's gear won as `spoil_gear::RECORD`-byte records (owner, kind, slots,
/// abilities, power, crit, formula, and lane B360's sell price; `spoil_gear::encode_into`), at most `cap` bytes
/// into `out`. Returns how many
/// records were written, 0 while the screen is closed, -1 for a bad buffer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_end_gear(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::spoil_gear::RECORD {
        return -1;
    }
    let mut bytes = [0u8; crate::spoil_gear::RECORD * crate::spoil_gear::MAX_GEAR];
    let n = unsafe {
        with_game(g, |_| {
            let newest = crate::spoil_gear::newest_gear();
            crate::spoil_gear::encode_into(newest.as_slice(), &mut bytes)
        })
    };
    let count = n.min((cap as usize) / crate::spoil_gear::RECORD);
    let len = count * crate::spoil_gear::RECORD;
    // SAFETY: the caller passes at least `cap` writable bytes; `len` is a whole number of records <= cap.
    unsafe { ptr::copy_nonoverlapping(bytes.as_ptr(), out, len) };
    i32::try_from(count).unwrap_or(0)
}

/// Lane B386: the battle results screen's held gear in the exchange as `spoil_gear::RECORD`-byte records
/// (same 24-byte layout as `ffxu_battle_end_gear`, up to `MAX_HELD_GEAR` = 200 records). Returns how many
/// records were written, 0 while the screen is closed or equipment is not full, -1 for a bad buffer.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_end_held_gear(g: *mut Game, out: *mut u8, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < crate::spoil_gear::RECORD {
        return -1;
    }
    let cap_bytes = (cap as usize).min(crate::spoil_gear::RECORD * crate::spoil_gear::MAX_HELD_GEAR);
    let count = unsafe {
        with_game(g, |_| {
            // SAFETY: caller supplies at least `cap` writable bytes and `cap_bytes <= cap`.
            let dst = std::slice::from_raw_parts_mut(out, cap_bytes);
            crate::spoil_gear::encode_newest_held(dst)
        })
    };
    i32::try_from(count).unwrap_or(0)
}

/// Lane B320: `MsGetBattleScene` (`field << 16 | formation`, 0 outside battle
/// or without a game), kept apart from `ffxu_battle_view`'s bytes.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_scene(g: *mut Game) -> u32 {
    unsafe { with_game(g, |_| crate::battle::view().scene) }
}

/// The `i32` words `ffxu_battle_gil_input` writes.
pub const GIL_WORDS: usize = 8;

/// Lane B374: the open battle gil window (Bribe, Spare Change, Yojimbo's Pay)
/// as [`GIL_WORDS`] `i32`s: window kind, command, places, cursor place, gil
/// held, most, amount, gil left. Kept apart from `ffxu_battle_view`'s bytes.
/// Returns 1 with the words written, 0 with no gil window open (or no game),
/// -1 when `out` is null or `cap` is below [`GIL_WORDS`].
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battle_gil_input(g: *mut Game, out: *mut i32, cap: u32) -> i32 {
    if out.is_null() || (cap as usize) < GIL_WORDS {
        return -1;
    }
    let Some(s) = (unsafe { with_game(g, |_| crate::battle::view().gil) }) else {
        return 0;
    };
    let words: [i32; GIL_WORDS] = [
        i32::from(s.window),
        i32::from(s.command),
        i32::from(s.places),
        i32::from(s.digit),
        s.owned,
        s.most,
        s.amount,
        s.left,
    ];
    // SAFETY: the caller passes at least `cap` >= GIL_WORDS writable i32s.
    unsafe { ptr::copy_nonoverlapping(words.as_ptr(), out, GIL_WORDS) };
    1
}

#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_battler_name(
    g: *mut Game,
    index: i32,
    buf: *mut c_char,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return unsafe { write_error(buf, cap, "no game handle") };
    }
    unsafe {
        with_game(g, |_| {
            let view = crate::battle::view();
            let name = view
                .battlers
                .iter()
                .find(|b| i32::from(b.index) == index)
                .map_or(&[][..], |b| &b.name[..]);
            // the game's text has no zero byte inside
            if !buf.is_null() && (cap as usize) > name.len() {
                ptr::copy_nonoverlapping(name.as_ptr(), buf.cast::<u8>(), name.len());
                *buf.add(name.len()) = 0;
            }
            i32::try_from(name.len()).unwrap_or(-1)
        })
    }
}

/// Lane B432 (smart-autobattle, API 31): the newest update's auto-battle state ("FXAB":
/// turn_seq, actor, enemies with flying/armored/steal/elements, CTB order, actor commands).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_autobattle_state(g: *mut Game, out: *mut Buf) -> i32 {
    // SAFETY: the caller supplies a writable result pointer, or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::default();
    unsafe {
        with_game(g, |_| {
            let Ok(mut held) = AUTOBATTLE_HELD.lock() else { return 0 };
            crate::autobattle::encode_into(&mut held, &crate::autobattle::state());
            *out = Buf::from_slice(&held);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Lane B432 (smart-autobattle, API 31): enables (`on != 0`) or disables (`on == 0`) native
/// battle-pad takeover while F4 auto-battle is on. Safe with NULL `g` when disabling.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_autobattle_set_override(g: *mut Game, on: i32) -> i32 {
    if on == 0 {
        crate::autobattle::set_override(false);
        return 1;
    }
    if g.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |_| {
            crate::autobattle::set_override(true);
            1
        })
    }
}

/// Lane B432 (smart-autobattle, API 31): submits one turn decision for `turn_seq`.
/// `mode`: 0 fallback (the game's own pick), 1 defend, 2 command (`parent_id`, `cmd_id`,
/// `target_actor` 0xff = the game's target), 3 swap in reserve member `target_actor` (0..8).
/// Returns 1 if accepted, 0 if rejected (stale turn, duplicate, a turn given up after
/// `MAX_WAIT_UPDATES` without a decision, or override off), -1 without game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_autobattle_submit(
    g: *mut Game,
    turn_seq: u32,
    actor: u32,
    mode: u32,
    parent_id: u32,
    cmd_id: u32,
    target_actor: u32,
) -> i32 {
    if g.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |_| {
            let actor_u8 = u8::try_from(actor).unwrap_or(crate::autobattle::NO_ACTOR);
            let parent_u16 = u16::try_from(parent_id).unwrap_or(0);
            let cmd_u16 = u16::try_from(cmd_id).unwrap_or(0);
            let target_u8 = u8::try_from(target_actor).unwrap_or(crate::autobattle::TARGET_DEFAULT);
            i32::from(crate::autobattle::submit(
                turn_seq, actor_u8, mode, parent_u16, cmd_u16, target_u8,
            ))
        })
    }
}

/// Lane B432 (smart-autobattle, API 31): the owner holds the open turn itself (Pause). Suspends
/// the decision watchdog; cleared with the takeover. Always returns 1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_autobattle_set_hold(_g: *mut Game, on: i32) -> i32 {
    crate::autobattle::set_hold(on != 0);
    1
}

/// Lane B432 (smart-autobattle, API 31): an API 31 mod is running (`on != 0`) or none is. With
/// none the frame observer does nothing and any takeover is released. Always returns 1.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_autobattle_set_wanted(_g: *mut Game, on: i32) -> i32 {
    crate::autobattle::set_wanted(on != 0);
    1
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::spoil_gear::{RECORD, SpoilGear, SpoilGearList};

    #[test]
    fn battle_end_gear_rejects_bad_buffers_and_never_writes_partial_records() {
        let mut buf = [0xaau8; RECORD * 2 - 1];
        assert_eq!(unsafe { ffxu_battle_end_gear(ptr::null_mut(), ptr::null_mut(), 120) }, -1);
        assert_eq!(unsafe { ffxu_battle_end_gear(ptr::null_mut(), buf.as_mut_ptr(), 23) }, -1);
        assert_eq!(unsafe { ffxu_battle_end_gear(ptr::null_mut(), buf.as_mut_ptr(), 24) }, 0);
        assert!(buf.iter().all(|&b| b == 0xaa), "null game writes nothing");

        let mut list = SpoilGearList::default();
        let g = SpoilGear {
            id: 0x7000,
            name: 0x0123,
            character: 4,
            armor: false,
            formula: 1,
            power: 16,
            crit: 3,
            slots: 1,
            abilities: [0x801e, 0xff, 0xff, 0xff],
            sell: 0,
        };
        let mut encoded = [0u8; RECORD * 2];
        assert_eq!(crate::spoil_gear::encode_into(&[g, g], &mut encoded), 2);
        // Verify encode_into stops at whole records and leaves trailing bytes untouched
        let mut small = [0xbbu8; RECORD + 7];
        assert_eq!(crate::spoil_gear::encode_into(&[g, g], &mut small), 1);
        assert!(small[RECORD..].iter().all(|&b| b == 0xbb));
        // Verify reset clears newest_gear
        list.clear();
        crate::spoil_gear::set_newest_for_test(list);
        crate::spoil_gear::set_newest_held_for_test(vec![g]);
        crate::spoil_gear::reset();
        assert!(crate::spoil_gear::newest_gear().as_slice().is_empty());
        assert_eq!(crate::spoil_gear::encode_newest_held(&mut encoded), 0);

        // Verify ffxu_battle_end_held_gear rejects bad buffers and writes nothing without a game.
        assert_eq!(unsafe { ffxu_battle_end_held_gear(ptr::null_mut(), ptr::null_mut(), 120) }, -1);
        assert_eq!(unsafe { ffxu_battle_end_held_gear(ptr::null_mut(), buf.as_mut_ptr(), 23) }, -1);
        assert_eq!(unsafe { ffxu_battle_end_held_gear(ptr::null_mut(), buf.as_mut_ptr(), 24) }, 0);
        assert!(buf.iter().all(|&b| b == 0xaa), "null game writes nothing");
    }

    #[test]
    fn battle_scene_returns_zero_without_a_game() {
        assert_eq!(unsafe { ffxu_battle_scene(ptr::null_mut()) }, 0);
    }

    #[test]
    fn battle_gil_input_refuses_bad_buffers_and_writes_nothing_without_a_game() {
        let mut words = [7i32; GIL_WORDS];
        assert_eq!(unsafe { ffxu_battle_gil_input(ptr::null_mut(), ptr::null_mut(), 8) }, -1);
        assert_eq!(unsafe { ffxu_battle_gil_input(ptr::null_mut(), words.as_mut_ptr(), 7) }, -1);
        assert_eq!(unsafe { ffxu_battle_gil_input(ptr::null_mut(), words.as_mut_ptr(), 8) }, 0);
        assert!(words.iter().all(|&w| w == 7), "no game writes nothing");
    }
}
