// SPDX-License-Identifier: MIT OR Apache-2.0

//! The battle UI's ABI (lane B10; `native/include/ffx_unity_battle.h`).
use super::{Buf, with_game, write_error};
use crate::game::Game;
use std::ffi::c_char;
use std::ptr;
use std::sync::Mutex;

/// The bytes the last `ffxu_battle_view` handed out.
static HELD: Mutex<Vec<u8>> = Mutex::new(Vec::new());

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

/// The bytes the last `ffxu_battle_aeons` handed out.
static AEONS: Mutex<Vec<u8>> = Mutex::new(Vec::new());

/// Lane B189: the newest update's summon-list aeons ("FXAE",
/// `aeon_preview::encode`), read only while a Summon list is open. Kept apart
/// from `ffxu_battle_view` so the "FXBV" layout other lanes extend is not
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
            *held = crate::aeon_preview::encode(v.update, v.aeons.as_ref());
            *out = Buf::from_slice(&held);
            i32::from(!out.ptr.is_null())
        })
    }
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
