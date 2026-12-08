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
