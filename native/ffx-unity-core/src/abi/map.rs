// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B12, map): the C ABI of the map's own reads of the game.
//
// Header block: native/include/ffx_unity_map.h.

//! What the minimap and the room map read from the game's memory, besides
//! the state API's packets.
use std::sync::Arc;

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_script::vm::{Classes, block, ctrl, worker_offset};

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

/// `g_AtelCtrlWorks` (`0x01325ba0`): ctrl work 0 holds the field event's script block and workers.
const CTRL_WORKS: u32 = 0x0132_5ba0;
/// `g_CurrentMapNo` (`0x012fbc40`).
const CURRENT_MAP_NO: u32 = 0x012f_bc40;
/// `g_SaveScenario` (`g_SaveData + 0x0bec`, `u16`): `getScenerioFlag()`.
const SAVE_STORY_PROGRESS: u32 = SAVE_DATA + 0x0bec;
/// `AtelGetGuideMapActorInfo` marker flag for the red destination arrow (`rcbgGuideUpdateEx`).
const FLAG_DESTINATION: u32 = 0x2000;
/// Hard cap on the guide-map marker table entries scanned per read (matches `ffx-hook/src/minimap.rs`).
const MAX_GUIDE_MARKERS: u32 = 256;

/// Lane B183: one active field minimap destination marker in field space (y down).
/// Matches `ffxu_map_destination` in `native/include/ffx_unity_map.h`.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct FfxuMapDestination {
    pub x: f32,
    pub y: f32,
    pub z: f32,
    pub start_x: f32,
    pub start_z: f32,
    pub end_x: f32,
    pub end_z: f32,
    pub worker: u32,
    /// Bit 0: two-point line worker (types 2 and 5, smoothed direction in `rcbgGuideDrawPlayer`).
    pub flags: u32,
}

trait SafeRead {
    fn r8(&self, at: u32) -> Option<u8>;
    fn r16(&self, at: u32) -> Option<u16>;
    fn r32(&self, at: u32) -> Option<u32>;
}

impl SafeRead for Arc<Arena> {
    fn r8(&self, at: u32) -> Option<u8> {
        read::<u8>(self, at)
    }
    fn r16(&self, at: u32) -> Option<u16> {
        read::<u16>(self, at)
    }
    fn r32(&self, at: u32) -> Option<u32> {
        read::<u32>(self, at)
    }
}

fn rf32(mem: &impl SafeRead, at: u32) -> Option<f32> {
    Some(f32::from_bits(mem.r32(at)?))
}

/// Lane B183: reads every visible destination marker (`flags & 0x2000`, worker `+0x36` bit 11 set)
/// from ctrl work 0's guide-map table, reproducing `AtelGetGuideMapActorInfo` (`0x0086b740`) and
/// `rcbgGuideUpdateEx` (`0x0091da80`) purely read-only without mutating game memory.
fn map_destinations_in(mem: &impl SafeRead, out: &mut [FfxuMapDestination]) -> usize {
    if out.is_empty() {
        return 0;
    }
    let Some(ctrl_flags) = mem.r8(CTRL_WORKS + ctrl::FLAGS) else {
        return 0;
    };
    if ctrl_flags & 1 == 0 {
        return 0;
    }
    let Some(blk) = mem.r32(CTRL_WORKS + ctrl::BLOCK).filter(|&b| b != 0) else {
        return 0;
    };
    let Some(expand_off) = mem.r32(blk.wrapping_add(block::EXPAND)).filter(|&o| o != 0) else {
        return 0;
    };
    let expand = blk.wrapping_add(expand_off);
    if expand == 0 {
        return 0;
    }
    let Some(table_off) = mem.r32(expand.wrapping_add(0x18)).filter(|&o| o != 0) else {
        return 0;
    };
    let table = blk.wrapping_add(table_off);
    let Some(raw_count) = mem.r32(table).map(u32::cast_signed) else {
        return 0;
    };
    if raw_count <= 0 {
        return 0;
    }
    let count = raw_count.cast_unsigned().min(MAX_GUIDE_MARKERS);
    let (Some(work_base), Some(workers), Some(actors), Some(c5b8), Some(c558), Some(c2e8)) = (
        mem.r32(CTRL_WORKS + ctrl::WORK).filter(|&w| w != 0),
        mem.r16(CTRL_WORKS + ctrl::WORKERS),
        mem.r16(CTRL_WORKS + ctrl::ACTORS),
        mem.r16(CTRL_WORKS + ctrl::CLASS_5B8),
        mem.r16(CTRL_WORKS + ctrl::CLASS_558),
        mem.r16(CTRL_WORKS + ctrl::CLASS_2E8),
    ) else {
        return 0;
    };
    let classes = Classes {
        actors,
        c5b8,
        c558,
        c2e8,
    };
    let worker_addr = |index: u32| -> u32 {
        let idx = if index >= u32::from(workers) {
            0
        } else {
            index.cast_signed()
        };
        work_base.wrapping_add(worker_offset(idx, classes))
    };
    let current_map = mem.r32(CURRENT_MAP_NO).unwrap_or(0);
    let story = mem.r16(SAVE_STORY_PROGRESS).unwrap_or(0);

    let mut written = 0usize;
    for i in 0..count {
        if written >= out.len() {
            break;
        }
        let entry = table.wrapping_add(i.wrapping_mul(8));
        let (Some(default_marker), Some(id_u16)) =
            (mem.r32(entry.wrapping_add(4)), mem.r16(entry.wrapping_add(8)))
        else {
            continue;
        };
        let id = u32::from(id_u16);
        let w = worker_addr(id);
        let Some(flags2) = mem.r16(w.wrapping_add(0x36)) else {
            continue;
        };
        // `AtelGetGuideMapActorInfo` returns `(worker +0x36 >> 11) & 1`; `rcbgGuideUpdateEx` skips 0.
        if (flags2 >> 11) & 1 == 0 {
            continue;
        }
        let Some(over) = mem.r32(w.wrapping_add(0xbc)) else {
            continue;
        };
        let mut marker = if over.cast_signed() < 0 {
            over & 0x7fff_ffff
        } else {
            default_marker
        };
        // Exact match with `rcbgGuideUpdateEx`: map 0x99 marker 6 at scenario 0x618 becomes 0x107.
        if current_map == 0x99 && i == 6 && story == 0x618 {
            marker = 0x107;
        }
        if marker & FLAG_DESTINATION == 0 {
            continue;
        }
        let Some(pos_id) = mem.r16(w.wrapping_add(0x2e)).map(u32::from) else {
            continue;
        };
        let w_pos = worker_addr(pos_id);
        let (Some(w_hdr), Some(pos_hdr)) = (
            mem.r32(w).filter(|&h| h != 0),
            mem.r32(w_pos).filter(|&h| h != 0),
        ) else {
            continue;
        };
        let (Some(w_kind), Some(pos_kind)) = (mem.r8(w_hdr), mem.r8(pos_hdr)) else {
            continue;
        };
        let pos_base = match pos_kind {
            4 => continue,
            5 | 6 => w_pos.wrapping_add(0x284),
            _ => w_pos.wrapping_add(0x558),
        };
        let (Some(sx), Some(sy), Some(sz)) = (
            rf32(mem, pos_base),
            rf32(mem, pos_base.wrapping_add(4)),
            rf32(mem, pos_base.wrapping_add(8)),
        ) else {
            continue;
        };
        let (x, y, z, ex, ez) = if pos_kind == 2 || pos_kind == 5 {
            let (Some(ex), Some(ey), Some(ez)) = (
                rf32(mem, pos_base.wrapping_add(0x30)),
                rf32(mem, pos_base.wrapping_add(0x34)),
                rf32(mem, pos_base.wrapping_add(0x38)),
            ) else {
                continue;
            };
            ((sx + ex) * 0.5, (sy + ey) * 0.5, (sz + ez) * 0.5, ex, ez)
        } else {
            (sx, sy, sz, sx, sz)
        };
        if ![x, y, z, sx, sz, ex, ez].iter().all(|v| v.is_finite()) {
            continue;
        }
        let is_line = u32::from(w_kind == 2 || w_kind == 5);
        out[written] = FfxuMapDestination {
            x,
            y,
            z,
            start_x: sx,
            start_z: sz,
            end_x: ex,
            end_z: ez,
            worker: id,
            flags: is_line,
        };
        written += 1;
    }
    written
}

/// Lane B183: copies active field minimap destination markers (`flag 0x2000`, worker `+0x36` bit 11)
/// into `out` (up to `cap`) and returns how many were written, or 0 without a game/event/markers.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_map_destinations(
    g: *mut Game,
    out: *mut FfxuMapDestination,
    cap: u32,
) -> i32 {
    if g.is_null() || out.is_null() || cap == 0 {
        return 0;
    }
    let cap = (cap as usize).min(MAX_GUIDE_MARKERS as usize);
    unsafe {
        with_game(g, |g| {
            g.shared().filter(|_| g.running()).map_or(0, |s| {
                // SAFETY: caller passes `out` writable for at least `cap` entries.
                let slice = std::slice::from_raw_parts_mut(out, cap);
                i32::try_from(map_destinations_in(s.arena(), slice)).unwrap_or(0)
            })
        })
    }
}

#[cfg(test)]
mod tests {
    use std::collections::BTreeMap;

    use super::{
        CHR_ID_MAP_TABLE, CTRL_WORKS, CURRENT_MAP_NO, FLAG_DESTINATION, FfxuMapDestination,
        SAVE_STORY_PROGRESS, SWITCH_FIRST, SWITCH_KINDS, SafeRead, ffxu_map_destinations,
        ffxu_walk_kind_map, map_destinations_in,
    };
    use ffx_script::vm::{block, ctrl};

    #[derive(Default)]
    struct FakeMem(BTreeMap<u32, u8>);

    impl FakeMem {
        fn w8(&mut self, at: u32, v: u8) {
            self.0.insert(at, v);
        }
        fn w16(&mut self, at: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(at + i as u32, b);
            }
        }
        fn w32(&mut self, at: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(at + i as u32, b);
            }
        }
        fn wf32(&mut self, at: u32, v: f32) {
            self.w32(at, v.to_bits());
        }
    }

    impl SafeRead for FakeMem {
        fn r8(&self, at: u32) -> Option<u8> {
            self.0.get(&at).copied()
        }
        fn r16(&self, at: u32) -> Option<u16> {
            Some(u16::from_le_bytes([self.r8(at)?, self.r8(at + 1)?]))
        }
        fn r32(&self, at: u32) -> Option<u32> {
            Some(u32::from_le_bytes([
                self.r8(at)?,
                self.r8(at + 1)?,
                self.r8(at + 2)?,
                self.r8(at + 3)?,
            ]))
        }
    }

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
        let mut dests = [FfxuMapDestination::default(); 4];
        // SAFETY: a null game is refused before anything is read or written.
        let m = unsafe { ffxu_map_destinations(std::ptr::null_mut(), dests.as_mut_ptr(), 4) };
        assert_eq!(m, 0);
    }

    fn setup_event(mem: &mut FakeMem, entries: &[(u32, u16)]) -> (u32, u32) {
        let blk = 0x2000_0000u32;
        let expand_off = 0x100u32;
        let table_off = 0x200u32;
        let work_base = 0x3000_0000u32;
        mem.w8(CTRL_WORKS + ctrl::FLAGS, 1);
        mem.w32(CTRL_WORKS + ctrl::BLOCK, blk);
        mem.w32(CTRL_WORKS + ctrl::WORK, work_base);
        mem.w16(CTRL_WORKS + ctrl::WORKERS, 8);
        mem.w16(CTRL_WORKS + ctrl::ACTORS, 8);
        mem.w16(CTRL_WORKS + ctrl::CLASS_5B8, 0);
        mem.w16(CTRL_WORKS + ctrl::CLASS_558, 0);
        mem.w16(CTRL_WORKS + ctrl::CLASS_2E8, 0);
        mem.w32(blk + block::EXPAND, expand_off);
        mem.w32(blk + expand_off + 0x18, table_off);
        let table = blk + table_off;
        mem.w32(table, entries.len() as u32);
        for (i, &(marker, id)) in entries.iter().enumerate() {
            let e = table + (i as u32) * 8;
            mem.w32(e + 4, marker);
            mem.w16(e + 8, id);
        }
        (blk, work_base)
    }

    #[allow(clippy::too_many_arguments)]
    fn setup_worker(
        mem: &mut FakeMem,
        work_base: u32,
        idx: u32,
        kind: u8,
        visible: bool,
        over: u32,
        p0: [f32; 3],
        p1: Option<[f32; 3]>,
    ) {
        let w = work_base + idx * 0xb58;
        let hdr = 0x4000_0000u32 + idx * 0x10;
        mem.w32(w, hdr);
        mem.w8(hdr, kind);
        mem.w16(w + 0x2e, idx as u16);
        mem.w16(w + 0x36, if visible { 0x0800 } else { 0 });
        mem.w32(w + 0xbc, over);
        let pos = match kind {
            5 | 6 => w + 0x284,
            _ => w + 0x558,
        };
        mem.wf32(pos, p0[0]);
        mem.wf32(pos + 4, p0[1]);
        mem.wf32(pos + 8, p0[2]);
        if let Some(end) = p1 {
            mem.wf32(pos + 0x30, end[0]);
            mem.wf32(pos + 0x34, end[1]);
            mem.wf32(pos + 0x38, end[2]);
        }
    }

    #[test]
    fn reads_visible_point_and_line_destinations_with_overrides() {
        let mut mem = FakeMem::default();
        let (_, work) = setup_event(
            &mut mem,
            &[
                // 0: static destination, visible point worker (kind 1)
                (FLAG_DESTINATION | 1, 0),
                // 1: static destination, hidden (bit 11 clear) -> skipped
                (FLAG_DESTINATION | 1, 1),
                // 2: static 0, dynamically overridden with 0x8000_2000 (kind 2 two-point line)
                (0x101, 2),
                // 3: static destination, dynamically cleared by override 0x8000_0107 -> skipped
                (FLAG_DESTINATION | 1, 3),
                // 4: static destination, kind 4 (no position block) -> skipped
                (FLAG_DESTINATION | 1, 4),
            ],
        );
        setup_worker(&mut mem, work, 0, 1, true, 0, [10.0, -50.0, 20.0], None);
        setup_worker(&mut mem, work, 1, 1, false, 0, [1.0, 2.0, 3.0], None);
        setup_worker(
            &mut mem,
            work,
            2,
            2,
            true,
            0x8000_0000 | FLAG_DESTINATION,
            [100.0, -40.0, 10.0],
            Some([120.0, -60.0, 30.0]),
        );
        setup_worker(&mut mem, work, 3, 1, true, 0x8000_0107, [5.0, 0.0, 5.0], None);
        setup_worker(&mut mem, work, 4, 4, true, 0, [0.0, 0.0, 0.0], None);

        let mut out = [FfxuMapDestination::default(); 8];
        let n = map_destinations_in(&mem, &mut out);
        assert_eq!(n, 2);
        assert_eq!(
            out[0],
            FfxuMapDestination {
                x: 10.0,
                y: -50.0,
                z: 20.0,
                start_x: 10.0,
                start_z: 20.0,
                end_x: 10.0,
                end_z: 20.0,
                worker: 0,
                flags: 0,
            }
        );
        assert_eq!(
            out[1],
            FfxuMapDestination {
                x: 110.0,
                y: -50.0,
                z: 20.0,
                start_x: 100.0,
                start_z: 10.0,
                end_x: 120.0,
                end_z: 30.0,
                worker: 2,
                flags: 1,
            }
        );
    }

    #[test]
    fn map_99_marker_6_at_story_618_is_not_a_destination() {
        let mut mem = FakeMem::default();
        let entries = [(0u32, 0u16); 7];
        let mut entries = entries;
        entries[6] = (FLAG_DESTINATION | 1, 6);
        let (_, work) = setup_event(&mut mem, &entries);
        for i in 0..7 {
            setup_worker(&mut mem, work, i, 1, true, 0, [i as f32, 0.0, 0.0], None);
        }
        mem.w32(CURRENT_MAP_NO, 0x99);
        mem.w16(SAVE_STORY_PROGRESS, 0x618);
        let mut out = [FfxuMapDestination::default(); 4];
        assert_eq!(map_destinations_in(&mem, &mut out), 0);

        // At any other story point, marker 6 stays a destination.
        mem.w16(SAVE_STORY_PROGRESS, 0x619);
        assert_eq!(map_destinations_in(&mem, &mut out), 1);
        assert_eq!(out[0].worker, 6);
    }
}
