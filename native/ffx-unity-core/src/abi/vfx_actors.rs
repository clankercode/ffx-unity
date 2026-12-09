// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B181, battle-visuals-2): the C ABI of `crate::vfx_actors`.
//
// Header block: native/include/ffx_unity_vfx_actors.h.

//! Characters drawn or faded through the game's VFX pass.
use super::{Buf, with_game};
use crate::game::Game;

/// The characters drawn via VFX (`Ps2Lighting` / `DrawCharacter`) or faded via
/// `graphicCharacterInstanceSetMeshAlpha` as of `update` (the snapshot the
/// caller draws; negative: the newest), in `crate::vfx_actors::encode_into`'s
/// encoding; 0 with an empty buffer when none was recorded for that update.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_vfx_actor_draws(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            crate::vfx_actors::copy_into(u32::try_from(update).ok(), &mut g.vfx_actors);
            // SAFETY: the caller passes a writable ffxu_buf or null.
            let Some(out) = out.as_mut() else {
                return 0;
            };
            *out = Buf::from_slice(&g.vfx_actors);
            i32::from(!out.ptr.is_null())
        })
    }
}
