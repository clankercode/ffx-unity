// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B436, jecht-sphere-map; lane B485, jecht-sphere-ten): the C ABI of the Jecht Spheres: the ones a
// room's event script places, and the story's tenth.
//
// Header block: native/include/ffx_unity_map.h.

//! What mods read about the Jecht Spheres: the ones a room's event script places, the save's bits, and the story's.
use std::sync::Arc;

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};

use super::with_game;
use crate::game::Game;
use crate::jecht_spheres::{FLAGS, PLACED_MASK as MASK, all_total, held, tenth};

/// `g_SaveData` (`0x0112ca90`); ATEL storage-0 starts `+0x1ec` later.
const SAVE_DATA: u32 = 0x0112_ca90;
const STORAGE0: u32 = 0x1ec;
/// The spheres' flags: `u8[2]` at ATEL storage-0 `0xa90` (`g_SaveData + 0xc7c`).
const SPHERE_FLAGS: u32 = SAVE_DATA + STORAGE0 + FLAGS;
/// `story_progress` (`u16`) at storage-0 `0xa00`.
const STORY: u32 = SAVE_DATA + STORAGE0 + 0xa00;

/// One Jecht Sphere a room's event script places. Matches `ffx_jecht_sphere` in `native/include/ffx_unity_map.h`.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct FfxuJechtSphere {
    pub x: f32,
    pub y: f32,
    pub z: f32,
    /// The sphere's bit of the save's flags (0..=8).
    pub bit: u32,
    /// 1 when the save holds that bit: the sphere was taken.
    pub taken: u32,
    /// 1 when the game shows the sphere now: the story is past its gate and it was not taken.
    pub shown: u32,
}

fn read<T: ffx_bridge::Value>(arena: &Arc<Arena>, at: u32) -> Option<T> {
    arena
        .is_mapped(at, std::mem::size_of::<T>())
        .then(|| {
            ArenaMem {
                arena: Arc::clone(arena),
            }
            .read(at)
        })
}

/// The save's two flag bytes (zeros before a save is in memory).
fn bytes(arena: &Arc<Arena>) -> [u8; 2] {
    [read(arena, SPHERE_FLAGS).unwrap_or(0), read(arena, SPHERE_FLAGS + 1).unwrap_or(0)]
}

/// Lane B436 (jecht-sphere-map): copies up to `cap` spheres of room `map` into `out`. Returns the room's count
/// (0 or more) once its script was read (`cap` may be smaller: then only `cap` rows), -1 before the game runs or
/// without the archive, -2 while the room's script is still being read on a thread (ask again).
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_jecht_spheres(
    g: *mut Game,
    map: u16,
    out: *mut FfxuJechtSphere,
    cap: u32,
) -> i32 {
    if g.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else {
                return -1;
            };
            let Some(placed) = crate::jecht_spheres::room(map) else {
                return -2;
            };
            let arena = shared.arena();
            let bytes = bytes(arena);
            let story = read::<u16>(arena, STORY).unwrap_or(0);
            for (i, p) in placed.iter().enumerate() {
                let taken = bytes[usize::from(p.bit / 8)] & (1 << (p.bit % 8)) != 0;
                let row = FfxuJechtSphere {
                    x: p.x,
                    y: p.y,
                    z: p.z,
                    bit: u32::from(p.bit),
                    taken: u32::from(taken),
                    shown: u32::from(!taken && story > p.story),
                };
                if !out.is_null() && u32::try_from(i).is_ok_and(|n| n < cap) {
                    // SAFETY: caller passes `out` writable for `cap` rows; `i < cap` here.
                    *out.add(i) = row;
                }
            }
            i32::try_from(placed.len()).unwrap_or(i32::MAX)
        })
    }
}

/// Lane B436 (jecht-sphere-map; lane B485, jecht-sphere-ten): how many of the ten spheres the save holds
/// (`*taken_out`: the nine placed and the story's), how many there are (`*total_out`: 10), which placed ones (bit
/// `n` of `*mask_out` is placed sphere `n`'s flag, `n = 0..=8`) and whether the story's is held (`*tenth_out`: 1
/// once `story_progress` reached the Spring scene's end). Returns 1 on success, 0 on invalid arguments or before
/// the game runs.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_jecht_sphere_progress(
    g: *mut Game,
    taken_out: *mut i32,
    total_out: *mut i32,
    mask_out: *mut u32,
    tenth_out: *mut i32,
) -> i32 {
    if g.is_null() || taken_out.is_null() || total_out.is_null() || mask_out.is_null() || tenth_out.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else {
                return 0;
            };
            let arena = shared.arena();
            let flags = bytes(arena);
            let story = read::<u16>(arena, STORY).unwrap_or(0);
            // SAFETY: caller passes valid writable pointers.
            *taken_out = i32::try_from(held(flags, story)).unwrap_or(i32::MAX);
            *total_out = i32::try_from(all_total()).unwrap_or(i32::MAX);
            *mask_out = u32::from(flags[0] & MASK[0]) | u32::from(flags[1] & MASK[1]) << 8;
            *tenth_out = i32::from(tenth(story));
            1
        })
    }
}
