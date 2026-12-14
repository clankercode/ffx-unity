// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B19, room-animations): the C ABI of `crate::texanim`.
//
// Header block: native/include/ffx_unity_texanim.h.

//! The frame each of the map's texture animations shows.
use super::{Buf, with_game};
use crate::game::Game;

/// The texture animations of more than one frame as of `update` (the
/// snapshot the caller draws; negative: the newest), in
/// `crate::texanim::read_into`'s encoding; 0 with an empty buffer when the
/// room has none.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_texture_animations(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            let shared = g.shared();
            let newest = u32::try_from(crate::snapshots::global().update()).unwrap_or(0);
            // its own buffer: the calls that share `held` replace it each frame
            let update = u32::try_from(update).ok();
            crate::texanim::copy_into(update, shared.as_deref(), newest, &mut g.texanim);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.texanim);
            i32::from(!out.ptr.is_null())
        })
    }
}

/// Active character texture animation overlay layers as of `update` (the
/// snapshot the caller draws; negative: the newest), in
/// `crate::char_texanim::read_into`'s encoding; 0 with an empty buffer when no
/// character has active layers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_char_texture_animations(
    g: *mut Game,
    update: i64,
    out: *mut Buf,
) -> i32 {
    unsafe {
        with_game(g, |g| {
            let shared = g.shared();
            let newest = u32::try_from(crate::snapshots::global().update()).unwrap_or(0);
            let update = u32::try_from(update).ok();
            crate::char_texanim::copy_into(update, shared.as_deref(), newest, &mut g.char_texanim);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.char_texanim);
            i32::from(!out.ptr.is_null())
        })
    }
}
