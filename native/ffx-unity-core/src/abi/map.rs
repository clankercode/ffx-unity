// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B12, map): the C ABI of the map's own reads of the game.
//
// Header block: native/include/ffx_unity_map.h.

//! What the minimap and the room map read from the game's memory, besides
//! the state API's packets.
use std::sync::Arc;

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};

use super::with_game;
use crate::game::Game;

/// `g_SaveData` (`0x0112ca90`), the save event record
/// (`MsGetSaveEventAddress`; ffx-rust's docs/formats/save.md).
const SAVE_DATA: u32 = 0x0112_ca90;
/// `+0xe`: the place the running script set (`AtelSetSaveDicIndex`).
const PLACE: u32 = SAVE_DATA + 0xe;
/// `+0xd4`, `+0xd6`: the forced place and its flag (`AtelSetForcePlaceId`).
const FORCED_PLACE: u32 = SAVE_DATA + 0xd4;
const FORCED: u32 = SAVE_DATA + 0xd6;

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

/// The place a save made now would carry, as the game works it out
/// (`AtelGetSaveDic`, `0x0086c410`): the forced place when its flag is set,
/// else the script's.
fn save_place(arena: &Arc<Arena>) -> Option<u16> {
    let forced = read::<u8>(arena, FORCED)? != 0;
    read::<u16>(arena, if forced { FORCED_PLACE } else { PLACE })
}

/// The current place's index for `ffxu_place_name`: what the save screens
/// name a save made here. -1 before the game runs or without its memory.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_save_place(g: *mut Game) -> i32 {
    if g.is_null() {
        return -1;
    }
    unsafe {
        with_game(g, |g| {
            g.shared()
                .filter(|_| g.running())
                .and_then(|s| save_place(s.arena()))
                .map_or(-1, i32::from)
        })
    }
}

/// `g_PhyreScene` (`0x00ccb9d8`); `+0xdc` its main camera, whose `+0xb8` is the near plane the scene projects with
/// (`getNearPlane`, `PhyreScene_getViewProjectionMatrix`; ffx-rust's docs/formats/render.md, "g_PhyreScene").
const PHYRE_SCENE: u32 = 0x00cc_b9d8;
const SCENE_CAMERA: u32 = 0xdc;
const CAMERA_NEAR: u32 = 0xb8;

/// Lane B163: the game camera's near plane, when it is a usable one (finite, above 0, below 1e4).
fn camera_near(arena: &Arc<Arena>) -> Option<f32> {
    let scene = read::<u32>(arena, PHYRE_SCENE).filter(|&s| s != 0)?;
    let camera = read::<u32>(arena, scene.wrapping_add(SCENE_CAMERA)).filter(|&c| c != 0)?;
    let near = f32::from_bits(read::<u32>(arena, camera.wrapping_add(CAMERA_NEAR))?);
    (near.is_finite() && near > 0.0 && near < 1.0e4).then_some(near)
}

/// Lane B163: the near plane the game's camera projects with (1 in the field rooms seen), so the frontend clips what
/// the game clips; an effect sheet passing between the camera and that plane is cut away there. -1 before the game
/// runs, without its memory, or with an unusable value.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_camera_near(g: *mut Game) -> f32 {
    if g.is_null() {
        return -1.0;
    }
    unsafe {
        with_game(g, |g| {
            g.shared()
                .filter(|_| g.running())
                .and_then(|s| camera_near(s.arena()))
                .unwrap_or(-1.0)
        })
    }
}

/// `g_ChrIdMapTable` (`0x013019d8`): one `u32` per walk-mesh kind. A triangle
/// of kind `0x30..0x3f` stands for the kind its entry holds (`Sg_IdMatchChr`,
/// `0x0083e4e0`; ffx-rust's docs/formats/main.md). Scripts set the entries
/// (`Native_4017_IdSetMapTable`) to open and close parts of a room, and every
/// map change clears them (`Sg_IdEventInitAll`).
const CHR_ID_MAP_TABLE: u32 = 0x0130_19d8;
/// The first switch kind and how many there are.
const SWITCH_FIRST: u32 = 0x30;
const SWITCH_KINDS: usize = 16;

/// Lane B167: the entries of the switch kinds `0x30..0x3f`, in order.
fn walk_kind_map(arena: &Arc<Arena>) -> Option<[u32; SWITCH_KINDS]> {
    let mut out = [0u32; SWITCH_KINDS];
    for (k, slot) in (SWITCH_FIRST..).zip(out.iter_mut()) {
        *slot = read::<u32>(arena, CHR_ID_MAP_TABLE.wrapping_add(4 * k))?;
    }
    Some(out)
}

/// Lane B167: copies the kinds the walk-mesh switch kinds `0x30..0x3f` stand
/// for right now (16 `u32`, `g_ChrIdMapTable`'s entries) into `out` (`cap` at
/// least 16) and returns 16, or 0 without a game, without its memory or
/// without room. Click-to-move resolves those triangles with it, as the game
/// does, so a part of the room a script has closed is not walked across.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_walk_kind_map(g: *mut Game, out: *mut u32, cap: u32) -> i32 {
    if g.is_null() || out.is_null() || (cap as usize) < SWITCH_KINDS {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            g.shared()
                .filter(|_| g.running())
                .and_then(|s| walk_kind_map(s.arena()))
                .map_or(0, |map| {
                    // SAFETY: the caller passes at least `cap` (>= 16) writable u32s.
                    std::ptr::copy_nonoverlapping(map.as_ptr(), out, SWITCH_KINDS);
                    i32::try_from(SWITCH_KINDS).unwrap_or(0)
                })
        })
    }
}

#[cfg(test)]
mod tests {
    use super::{ffxu_walk_kind_map, CHR_ID_MAP_TABLE, SWITCH_FIRST, SWITCH_KINDS};

    #[test]
    fn the_switch_kinds_are_the_tables_entries_0x30_to_0x3f() {
        assert_eq!(CHR_ID_MAP_TABLE + 4 * SWITCH_FIRST, 0x0130_1a98);
        assert_eq!(SWITCH_KINDS, 0x40 - 0x30);
    }

    #[test]
    fn no_game_or_no_room_copies_nothing() {
        let mut out = [7u32; SWITCH_KINDS];
        let cap = u32::try_from(SWITCH_KINDS).unwrap_or(0);
        // SAFETY: a null game is refused before anything is read or written.
        let n = unsafe { ffxu_walk_kind_map(std::ptr::null_mut(), out.as_mut_ptr(), cap) };
        assert_eq!(n, 0);
        assert!(out.iter().all(|&v| v == 7));
        // SAFETY: a short buffer is refused before anything is written.
        let n = unsafe { ffxu_walk_kind_map(std::ptr::null_mut(), out.as_mut_ptr(), cap - 1) };
        assert_eq!(n, 0);
    }
}
