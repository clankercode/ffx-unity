// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B193, petrify-look): the C ABI of `crate::actor_hsv`.
//
// Header block: native/include/ffx_unity_actor_hsv.h.

//! Per-character HSV pass state and Petrify (stone) status.
use super::{Buf, with_game};
use crate::game::Game;

/// The active characters' HSV pass state, dynamic shade colour tint, and Petrify
/// (stone) status as of `update` (the snapshot the caller draws; negative: the
/// newest), in `crate::actor_hsv::encode_into`'s `"AHS2"` encoding; 0 with an
/// empty buffer when none was recorded for that update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_actor_hsv(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::actor_hsv::copy_into(u32::try_from(update).ok(), &mut g.actor_hsv);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.actor_hsv);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Development self-test only (lane B326): queues setting battle actor `actor`'s
/// status flags (`+0x606`, `+0xdce`, `+0x616`) on the game main thread via
/// `op_et_astatus_effect_off` and `MsStatusEffectCheck`. Refused unless both
/// `ffxu_enable_dev_battle_win` was called at start and `--selftest-status-tint`
/// is present.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_dev_set_battle_status(
    g: *mut Game,
    actor: u32,
    status1: u32,
    stone: u32,
    status2: u32,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            let (Ok(s1), Ok(st), Ok(s2)) = (
                u16::try_from(status1),
                u8::try_from(stone),
                u16::try_from(status2),
            ) else {
                return 0;
            };
            i32::from(g.dev_set_battle_status(actor, s1, st, s2))
        })
    }
}

/// Lane B580 (endgame-battle-ui): queues clearing the party's eternal
/// Auto-Life on the game main thread at the next frame boundary (actor byte
/// `+0x3b` and statuses-2 bit `0x200` on allies `0x00..=0x13` only; the
/// final battle's script grants it, so the `no-auto-life` mod's option can
/// take it away). Refused outside a battle (0 with `ffxu_last_error` set).
/// Returns 1 when queued.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_clear_party_eternal_autolife(g: *mut Game) -> i32 {
    unsafe {
        with_game(g, |g| {
            i32::from(g.clear_party_eternal_autolife())
        })
    }
}
