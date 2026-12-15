// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane R1, fx-remaster): the C ABI of `crate::fxevents`.
//
// Header block: native/include/ffx_unity_fx.h.

//! Game events for recreated effects (footsteps, deaths) and the owners of
//! the effect draws they replace.
use super::{Buf, with_game};
use crate::{fxevents, game::Game};

unsafe fn held(g: &mut Game, out: *mut Buf, bytes: Vec<u8>) -> i32 {
    g.held = bytes;
    // SAFETY: the caller passes a writable ffxu_buf or null.
    let Some(out) = (unsafe { out.as_mut() }) else {
        return 0;
    };
    *out = Buf::from_slice(&g.held);
    i32::from(!out.ptr.is_null())
}

/// The hooks installed, as bits (1 step sound, 2 walk effect, 4 walk unit,
/// 8 death effect); 0 before the game's start.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_fx_hooks() -> u32 {
    fxevents::hooks()
}

/// The events since the last successful call: 48 bytes each. A call without
/// `out` drains nothing.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_fx_events(g: *mut Game, out: *mut Buf) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe { with_game(g, |g| held(g, out, fxevents::take_events())) }
}

/// The newest update whose draw owners are stored, or -1.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_fx_owned_update() -> i64 {
    fxevents::owned_update().map_or(-1, i64::from)
}

/// The recreated effects' owners of update `update`'s effect draws.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_fx_draw_owners(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            let bytes = u32::try_from(update)
                .ok()
                .and_then(fxevents::owners)
                .map(|o| fxevents::encode_owners(&o))
                .unwrap_or_default();
            held(g, out, bytes)
        })
    }
}

/// Lane B110: bypasses the game's field-effect camera-frustum cull
/// (`pppCheckViewCylinder`) while an FFXU camera mode is drawing (`on != 0`),
/// or restores the game's own visibility test (`on == 0`, Game camera).
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_fx_set_cull_bypass(on: i32) {
    crate::vfx_cull::set_bypass(on != 0);
}

/// Lane B110: how many `pppCheckViewCylinder` checks were bypassed since boot.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_fx_cull_bypassed() -> u64 {
    crate::vfx_cull::bypassed()
}

/// Lane B393 (desert-sand): sets or clears FFXU's drawn camera view matrix (16
/// `f32` elements in FFX field-space `g_pppCameraMatrix` layout) used inside
/// `pppFpLoop` while own-camera bypass is active. Passing `valid == 0` or a
/// null pointer clears the override so Game camera mode is untouched.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_fx_set_own_camera(valid: i32, view_matrix_16: *const f32) {
    if valid == 0 || view_matrix_16.is_null() {
        crate::vfx_cull::set_own_camera(None);
        return;
    }
    // SAFETY: caller guarantees `view_matrix_16` points to 16 readable `f32` values when `valid != 0`.
    let slice = unsafe { std::slice::from_raw_parts(view_matrix_16, 16) };
    let mut m = [0f32; 16];
    m.copy_from_slice(slice);
    crate::vfx_cull::set_own_camera(Some(m));
}

/// Lane B393: how many `pppFpLoop` camera copies used FFXU's drawn camera since boot.
#[unsafe(no_mangle)]
pub extern "C" fn ffxu_fx_own_camera_applied() -> u64 {
    crate::vfx_cull::own_camera_applied()
}

/// Lane B110: the active map's field-program table (`g_FpData`) at `update`
/// (or the newest stored update when `update < 0`), carrying each entry's
/// source program index, live state flags, world position, and scale.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_fx_fp_entries(g: *mut Game, update: i64, out: *mut Buf) -> i32 {
    unsafe {
        with_game(g, |g| {
            let owners = if update < 0 {
                crate::fxowner::latest_owners()
            } else {
                u32::try_from(update).ok().and_then(crate::fxowner::owners)
            };
            let bytes = owners
                .map(|o| crate::fxowner::encode_fp_entries(&o.fp_entries))
                .unwrap_or_default();
            held(g, out, bytes)
        })
    }
}

/// Lane B354: the active Render World To Texture (`"RWTT"`) camera state from
/// `g_PhyreScene + 0xfc00` (96-byte `"RWTT"` record: magic, generation, enabled,
/// map_code, 16-float matrix, 4-float bounds `[left, right, bottom, top]`).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_fx_rwtt(g: *mut Game, out: *mut Buf) -> i32 {
    if out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let state = crate::rwtt::current();
            held(g, out, crate::rwtt::encode(&state))
        })
    }
}
