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
    fn r64(&self, at: u32) -> Option<u64>;
    fn mapped(&self, at: u32, len: usize) -> bool;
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
    fn r64(&self, at: u32) -> Option<u64> {
        read::<u64>(self, at)
    }
    fn mapped(&self, at: u32, len: usize) -> bool {
        self.is_mapped(at, len)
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

/// `g_YnMapSystem` (`0x0193bf80`): `+0x4` points to the guide object (`ffx-field/src/guide.rs`).
const YN_MAP_SYSTEM: u32 = 0x0193_bf80;
/// Guide object offsets (`ffx-field/src/guide.rs`, `object`).
const YN_SYSTEM_GUIDE: u32 = 0x4;
const GUIDE_MODEL: u32 = 0x0;
const GUIDE_WALK_MODEL: u32 = 0x8;
const GUIDE_FOG: u32 = 0x70;
/// Minimap model bounding-box origin offsets (`Guide_RevealFog`: `ox = [+0x90] * 10`, `oz = [+0xa8] * 10`).
const MODEL_BBOX_MIN_X: u32 = 0x90;
const MODEL_BBOX_MAX_Z: u32 = 0xa8;
/// Fog bitmap dimensions (`Guide_RevealFog`: 64x64 bits = 512 bytes, 40 world units per cell).
pub(crate) const FOG_GRID_SIZE: u32 = 64;
pub(crate) const FOG_BITMAP_BYTES: usize = 0x200;
const FOG_SCALE: f64 = 10.0;
const FOG_CELL_SIZE: f32 = 40.0;

/// Lane B371 (map-fog): cached guide fog bitmap and generation counter inside [`Game`].
pub(crate) struct MapFogCache {
    generation: u32,
    active: bool,
    origin_x_bits: u32,
    origin_z_bits: u32,
    revealed_bits: u32,
    words: [u64; 64],
}

impl Default for MapFogCache {
    fn default() -> Self {
        Self {
            generation: 0,
            active: false,
            origin_x_bits: 0,
            origin_z_bits: 0,
            revealed_bits: 0,
            words: [0u64; 64],
        }
    }
}

/// Lane B371 (map-fog): fog state and cell transform returned by [`ffxu_map_fog`].
/// Matches `ffxu_map_fog_info` in `native/include/ffx_unity_map.h`.
#[repr(C)]
#[derive(Debug, Clone, Copy, Default, PartialEq)]
pub struct FfxuMapFogInfo {
    pub generation: u32,
    pub active: u32,
    pub changed: u32,
    pub revealed_bits: u32,
    pub origin_x: f32,
    pub origin_z: f32,
    pub cell_size: f32,
    pub grid_size: u32,
}

#[inline]
fn next_fog_gen(g: u32) -> u32 {
    let n = g.wrapping_add(1);
    if n == 0 { 1 } else { n }
}

/// Lane B371 (map-fog): read-only, bounds-checked read of the guide's fog bitmap and cell transform.
/// Copies the 512-byte bitmap into `out_bitmap` only when active and `generation != last_generation`.
fn map_fog_in(
    mem: &impl SafeRead,
    cache: &mut MapFogCache,
    last_generation: u32,
    out_bitmap: Option<&mut [u8]>,
) -> FfxuMapFogInfo {
    let inactive = |cache: &mut MapFogCache| -> FfxuMapFogInfo {
        if cache.active || cache.generation == 0 {
            cache.active = false;
            cache.origin_x_bits = 0;
            cache.origin_z_bits = 0;
            cache.revealed_bits = 0;
            cache.words = [0u64; 64];
            cache.generation = next_fog_gen(cache.generation);
        }
        FfxuMapFogInfo {
            generation: cache.generation,
            active: 0,
            changed: u32::from(cache.generation != last_generation),
            revealed_bits: 0,
            origin_x: 0.0,
            origin_z: 0.0,
            cell_size: FOG_CELL_SIZE,
            grid_size: FOG_GRID_SIZE,
        }
    };

    let Some(sys) = mem.r32(YN_MAP_SYSTEM).filter(|&p| p != 0) else {
        return inactive(cache);
    };
    let Some(guide) = mem.r32(sys.wrapping_add(YN_SYSTEM_GUIDE)).filter(|&p| p != 0) else {
        return inactive(cache);
    };
    let Some(fog_ptr) = mem.r32(guide.wrapping_add(GUIDE_FOG)).filter(|&p| p != 0) else {
        return inactive(cache);
    };
    let own_mesh = mem.r32(guide.wrapping_add(GUIDE_MODEL)).unwrap_or(0);
    let mesh = if own_mesh != 0 {
        own_mesh
    } else {
        match mem.r32(guide.wrapping_add(GUIDE_WALK_MODEL)).filter(|&p| p != 0) {
            Some(p) => p,
            None => return inactive(cache),
        }
    };
    let (Some(ox_model), Some(oz_model)) = (
        rf32(mem, mesh.wrapping_add(MODEL_BBOX_MIN_X)),
        rf32(mem, mesh.wrapping_add(MODEL_BBOX_MAX_Z)),
    ) else {
        return inactive(cache);
    };
    #[allow(clippy::cast_possible_truncation)] // matches Guide_RevealFog: (f64::from(f32) * 10.0) as f32
    let origin_x = (f64::from(ox_model) * FOG_SCALE) as f32;
    #[allow(clippy::cast_possible_truncation)] // matches Guide_RevealFog: (f64::from(f32) * 10.0) as f32
    let origin_z = (f64::from(oz_model) * FOG_SCALE) as f32;
    if !origin_x.is_finite() || !origin_z.is_finite() || !mem.mapped(fog_ptr, FOG_BITMAP_BYTES) {
        return inactive(cache);
    }

    let mut same = cache.active
        && cache.origin_x_bits == origin_x.to_bits()
        && cache.origin_z_bits == origin_z.to_bits();
    let mut words = [0u64; 64];
    let mut revealed_bits = 0u32;
    for (i, slot) in words.iter_mut().enumerate() {
        let off = u32::try_from(i).unwrap_or(0).wrapping_mul(8);
        let Some(w) = mem.r64(fog_ptr.wrapping_add(off)) else {
            return inactive(cache);
        };
        *slot = w;
        if w != cache.words[i] {
            same = false;
        }
        revealed_bits += w.count_ones();
    }

    if !same || cache.generation == 0 {
        cache.active = true;
        cache.origin_x_bits = origin_x.to_bits();
        cache.origin_z_bits = origin_z.to_bits();
        cache.revealed_bits = revealed_bits;
        cache.words = words;
        cache.generation = next_fog_gen(cache.generation);
    }

    let changed = cache.generation != last_generation;
    if changed && let Some(dst) = out_bitmap && dst.len() >= FOG_BITMAP_BYTES {
        for (i, &w) in cache.words.iter().enumerate() {
            dst[i * 8..(i + 1) * 8].copy_from_slice(&w.to_le_bytes());
        }
    }

    FfxuMapFogInfo {
        generation: cache.generation,
        active: 1,
        changed: u32::from(changed),
        revealed_bits: cache.revealed_bits,
        origin_x,
        origin_z,
        cell_size: FOG_CELL_SIZE,
        grid_size: FOG_GRID_SIZE,
    }
}

/// Lane B371 (map-fog): reads the current guide's fog state into `info` and copies the 512-byte
/// bitmap into `bitmap_out` (`bitmap_cap >= 512`) only when active and changed since `last_generation`.
/// Returns 1 on success (active or inactive), 0 on invalid arguments or before the game runs.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_map_fog(
    g: *mut Game,
    last_generation: u32,
    info: *mut FfxuMapFogInfo,
    bitmap_out: *mut u8,
    bitmap_cap: u32,
) -> i32 {
    if g.is_null() || info.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |g| {
            let Some(shared) = g.shared().filter(|_| g.running()) else {
                return 0;
            };
            let out_slice = if !bitmap_out.is_null() && (bitmap_cap as usize) >= FOG_BITMAP_BYTES {
                // SAFETY: caller passes `bitmap_out` writable for at least `bitmap_cap` (>= 512) bytes.
                Some(std::slice::from_raw_parts_mut(bitmap_out, FOG_BITMAP_BYTES))
            } else {
                None
            };
            let res = map_fog_in(shared.arena(), &mut g.map_fog, last_generation, out_slice);
            // SAFETY: caller passes a valid writable `info` pointer.
            *info = res;
            1
        })
    }
}

// The managed picker supplies a candidate, not authority: use the parked game's
// own triangle, zoom, switch table and height. Never queue a stale drop.
fn place(
    m: &mut impl ffx_bridge::Mem,
    actor: u32,
    triangle: i32,
    x: f32,
    z: f32,
    mapped: impl Fn(u32, usize) -> bool,
) -> bool {
    use ffx_chara::{chr::bridge as chr, layout as ch};
    use ffx_sg::state::bridge as id;
    let table = id::ID_TABLE.get(m);
    let verts = id::ID_VERTICES.get(m);
    let zoom = id::ID_ZOOM.get(m);
    if actor == 0
        || !mapped(actor, 0x82c)
        || table == 0
        || verts == 0
        || !(0..id::ID_COUNT.get(m)).contains(&triangle)
        || triangle > i32::from(i16::MAX)
        || !x.is_finite()
        || !z.is_finite()
        || !zoom.is_finite()
        || zoom <= 0.0
        || chr::SKIP_SET_POS3.get(m) != 0
    {
        return false;
    }
    let Some(entry) = table
        .checked_add(triangle.cast_unsigned() * 16)
        .filter(|&p| mapped(p, 16))
    else {
        return false;
    };
    let word = m.read::<u32>(entry + 12);
    let mut kind = word & 127;
    for _ in 0..SWITCH_KINDS {
        if !(48..64).contains(&kind) {
            break;
        }
        kind = m.read(CHR_ID_MAP_TABLE + kind * 4);
    }
    if matches!(kind, 1 | 14 | 48..=63) || (kind == 13 && m.read::<u32>(actor + 0x198) & 4 != 0) {
        return false;
    }
    let mut corners = [[0.0; 3]; 3];
    for (i, v) in (0..3u32).zip(&mut corners) {
        let Ok(n) = u32::try_from(m.read::<i16>(entry + i * 2)) else {
            return false;
        };
        let Some(p) = verts.checked_add(n * 8).filter(|&p| mapped(p, 6)) else {
            return false;
        };
        *v = [0, 2, 4].map(|k| f32::from(m.read::<i16>(p + k)));
    }
    let [a, b, c] = corners;
    let side = |a: [f32; 3], b: [f32; 3]| {
        (a[0] - x * zoom) * (b[2] - z * zoom) - (a[2] - z * zoom) * (b[0] - x * zoom)
    };
    let weights = [side(b, c), side(c, a), side(a, b)];
    let area = weights.iter().sum::<f32>();
    if !area.is_finite() || area >= 0.0 || weights.iter().any(|&w| w > 0.0) {
        return false;
    }
    let y = (weights[0] * a[1] + weights[1] * b[1] + weights[2] * c[1]) / area / zoom;
    if !y.is_finite() {
        return false;
    }
    chr::ch_set_pos3(m, actor, x, y, z);
    m.write(actor + ch::PNUM, i16::try_from(triangle).unwrap_or(-1));
    m.write(actor + id::CHR_TRIANGLE_WORD, word);
    true
}

/// Developer map only. One synchronous placement while the map holds the game.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn ffxu_map_place(
    g: *mut Game,
    room: u32,
    triangle: i32,
    x: f32,
    z: f32,
) -> i32 {
    if g.is_null() {
        return 0;
    }
    unsafe {
        with_game(g, |game| {
            game.with_parked_boundary(|s| {
                let arena = s.arena();
                let gate = crate::map_jump::read_gate(arena);
                let mut mem = ArenaMem {
                    arena: Arc::clone(arena),
                };
                if gate.current_map != room
                    || crate::map_jump::check_gate(&gate).is_err()
                    || crate::heading::CONTROL_ENABLE.get(&mem) == 0
                {
                    return 0;
                }
                let actor = crate::heading::PLAYER.get(&mem);
                i32::from(place(&mut mem, actor, triangle, x, z, |p, n| {
                    arena.is_mapped(p, n)
                }))
            })
            .unwrap_or(0)
        })
    }
}

#[cfg(test)]
mod placement_tests {
    use super::*;
    use ffx_bridge::{Mem, VecMem};
    use ffx_chara::layout as ch;
    use ffx_sg::state::bridge as id;

    #[test]
    fn place_only_on_live_open_floor() {
        let mut m = VecMem::new(0x00c4_0000, 0x800000);
        let actor = 0x0140_0000;
        let table = actor + 0x1000;
        let verts = table + 0x100;
        id::ID_ZOOM.set(&mut m, 2.0);
        id::ID_COUNT.set(&mut m, 1);
        id::ID_TABLE.set(&mut m, table);
        id::ID_VERTICES.set(&mut m, verts);
        m.write(table + 2, 1i16);
        m.write(table + 4, 2i16);
        m.write(verts + 12, 20i16);
        m.write(verts + 16, 20i16);
        m.write(verts + 18, -20i16);
        for (tri, x) in [(1, 2.), (-1, 2.), (0, 10.), (0, f32::NAN)] {
            assert!(!place(&mut m, actor, tri, x, 2., |_, _| true));
        }
        m.write(table + 12, 14u32);
        assert!(!place(&mut m, actor, 0, 2., 2., |_, _| true));
        assert_eq!(m.read::<f32>(actor + ch::POS), 0.);
        m.write(table + 12, 0x100u32);
        m.write(actor + ch::PNUM, -1i16);
        assert!(place(&mut m, actor, 0, 2., 2., |_, _| true));
        for offset in [ch::POS, ch::POS_NEXT] {
            assert_eq!(m.read::<f32>(actor + offset), 2.);
            assert_eq!(m.read::<f32>(actor + offset + 4), -2.);
        }
        assert_eq!(m.read::<i16>(actor + ch::PNUM), 0);
        assert_eq!(m.read::<u32>(actor + id::CHR_TRIANGLE_WORD), 0x100);
    }
}

#[cfg(test)]
mod tests {
    use std::collections::BTreeMap;

    use super::{
        CHR_ID_MAP_TABLE, CTRL_WORKS, CURRENT_MAP_NO, FLAG_DESTINATION, FOG_BITMAP_BYTES,
        FOG_CELL_SIZE, FOG_GRID_SIZE, FfxuMapDestination, FfxuMapFogInfo, GUIDE_FOG, GUIDE_MODEL,
        GUIDE_WALK_MODEL, MODEL_BBOX_MAX_Z, MODEL_BBOX_MIN_X, MapFogCache, SAVE_STORY_PROGRESS,
        SWITCH_FIRST, SWITCH_KINDS, SafeRead, YN_MAP_SYSTEM, YN_SYSTEM_GUIDE,
        ffxu_map_destinations, ffxu_map_fog, ffxu_walk_kind_map, map_destinations_in, map_fog_in,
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
        fn r64(&self, at: u32) -> Option<u64> {
            let mut b = [0u8; 8];
            for (i, slot) in b.iter_mut().enumerate() {
                *slot = self.r8(at.wrapping_add(i as u32))?;
            }
            Some(u64::from_le_bytes(b))
        }
        fn mapped(&self, at: u32, len: usize) -> bool {
            (0..len).all(|i| self.0.contains_key(&at.wrapping_add(i as u32)))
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

    fn setup_guide_fog(
        mem: &mut FakeMem,
        fog_ptr: u32,
        use_walk_model: bool,
        ox_model: f32,
        oz_model: f32,
        bitmap: Option<&[u8; FOG_BITMAP_BYTES]>,
    ) {
        let sys = 0x5000_0000u32;
        let guide = 0x5000_1000u32;
        let mesh = 0x5000_2000u32;
        mem.w32(YN_MAP_SYSTEM, sys);
        mem.w32(sys + YN_SYSTEM_GUIDE, guide);
        if use_walk_model {
            mem.w32(guide + GUIDE_MODEL, 0);
            mem.w32(guide + GUIDE_WALK_MODEL, mesh);
        } else {
            mem.w32(guide + GUIDE_MODEL, mesh);
            mem.w32(guide + GUIDE_WALK_MODEL, 0);
        }
        mem.w32(guide + GUIDE_FOG, fog_ptr);
        mem.wf32(mesh + MODEL_BBOX_MIN_X, ox_model);
        mem.wf32(mesh + MODEL_BBOX_MAX_Z, oz_model);
        if let Some(bytes) = bitmap {
            for (i, &b) in bytes.iter().enumerate() {
                mem.w8(fog_ptr + i as u32, b);
            }
        }
    }

    #[test]
    fn fog_info_layout_matches_header() {
        // `ffxu_map_fog_info` in `ffx_unity_map.h` and `FfxGame.MapFogInfo`: eight 4-byte fields, 32 bytes.
        assert_eq!(std::mem::size_of::<FfxuMapFogInfo>(), 32);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, generation), 0);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, active), 4);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, changed), 8);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, revealed_bits), 12);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, origin_x), 16);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, origin_z), 20);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, cell_size), 24);
        assert_eq!(std::mem::offset_of!(FfxuMapFogInfo, grid_size), 28);
    }

    #[test]
    fn fog_read_null_game_or_info_refused() {
        let mut info = FfxuMapFogInfo::default();
        let mut buf = [0xAAu8; FOG_BITMAP_BYTES];
        // SAFETY: null game pointer is rejected before dereferencing.
        assert_eq!(
            unsafe { ffxu_map_fog(std::ptr::null_mut(), 0, &mut info, buf.as_mut_ptr(), 512) },
            0
        );
        assert!(buf.iter().all(|&b| b == 0xAA));
    }

    #[test]
    fn fog_read_inactive_when_fog_pointer_zero_and_skips_copy() {
        let mut mem = FakeMem::default();
        setup_guide_fog(&mut mem, 0, false, -120.0, 140.0, None);
        let mut cache = MapFogCache::default();
        let mut buf = [0x5Au8; FOG_BITMAP_BYTES];

        let info = map_fog_in(&mem, &mut cache, 0, Some(&mut buf));
        assert_eq!(info.active, 0);
        assert_eq!(info.revealed_bits, 0);
        assert!(info.generation > 0);
        assert_eq!(info.changed, 1);
        assert!(buf.iter().all(|&b| b == 0x5A), "inactive room must not write bitmap");

        let again = map_fog_in(&mem, &mut cache, info.generation, Some(&mut buf));
        assert_eq!(again.active, 0);
        assert_eq!(again.changed, 0);
        assert_eq!(again.generation, info.generation);
    }

    #[test]
    fn fog_read_matches_guide_reveal_formula_and_skips_copy_when_unchanged() {
        let mut mem = FakeMem::default();
        let fog_ptr = 0x5000_4000u32;
        let ox_model = -112.5f32;
        let oz_model = 135.25f32;
        let mut bmp = [0u8; FOG_BITMAP_BYTES];
        // Simulate Guide_RevealFog at world (x, z) = (-1125 + 10*40 + 15, 1352.5 - 20*40 - 10)
        // -> cell (10, 20) and its radius-2 diamond (13 bits).
        let world_x = ox_model * 10.0 + 10.0 * 40.0 + 15.0;
        let world_z = oz_model * 10.0 - 20.0 * 40.0 - 10.0;
        let ix = ((world_x - ox_model * 10.0) / 40.0) as i32;
        let iz = ((oz_model * 10.0 - world_z) / 40.0) as i32;
        assert_eq!((ix, iz), (10, 20));
        const DX: [i32; 13] = [0, -1, 0, 1, -2, -1, 0, 1, 2, -1, 0, 1, 0];
        const DZ: [i32; 13] = [-2, -1, -1, -1, 0, 0, 0, 0, 0, 1, 1, 1, 2];
        for (&dx, &dz) in DX.iter().zip(DZ.iter()) {
            let cx = (ix + dx).clamp(0, 63) as usize;
            let cz = (iz + dz).clamp(0, 63) as usize;
            let bit = cz * 64 + cx;
            bmp[bit >> 3] |= 1u8 << (bit & 7);
        }
        setup_guide_fog(&mut mem, fog_ptr, true, ox_model, oz_model, Some(&bmp));

        let mut cache = MapFogCache::default();
        let mut out = [0u8; FOG_BITMAP_BYTES];
        let info = map_fog_in(&mem, &mut cache, 0, Some(&mut out));
        assert_eq!(info.active, 1);
        assert_eq!(info.changed, 1);
        assert_eq!(info.revealed_bits, 13);
        assert_eq!(info.origin_x, -1125.0);
        assert_eq!(info.origin_z, 1352.5);
        assert_eq!(info.cell_size, FOG_CELL_SIZE);
        assert_eq!(info.grid_size, FOG_GRID_SIZE);
        assert_eq!(out, bmp);

        // Unchanged frame: sentinel stays intact (no 512-byte copy).
        let mut sentinel = [0xCCu8; FOG_BITMAP_BYTES];
        let same = map_fog_in(&mem, &mut cache, info.generation, Some(&mut sentinel));
        assert_eq!(same.active, 1);
        assert_eq!(same.changed, 0);
        assert_eq!(same.generation, info.generation);
        assert_eq!(same.revealed_bits, 13);
        assert!(
            sentinel.iter().all(|&b| b == 0xCC),
            "unchanged generation must not copy 512 bytes"
        );

        // Flip one new bit in memory: generation increments and new bitmap is copied.
        mem.w8(fog_ptr, mem.r8(fog_ptr).unwrap() | 1);
        let updated = map_fog_in(&mem, &mut cache, info.generation, Some(&mut sentinel));
        assert_eq!(updated.active, 1);
        assert_eq!(updated.changed, 1);
        assert_ne!(updated.generation, info.generation);
        assert_eq!(updated.revealed_bits, 14);
        assert_eq!(sentinel[0] & 1, 1);

        // Unmapped bitmap range is refused safely (active = 0).
        mem.w32(0x5000_1000 + GUIDE_FOG, 0x6000_0000);
        let unmapped = map_fog_in(&mem, &mut cache, updated.generation, Some(&mut sentinel));
        assert_eq!(unmapped.active, 0);
        assert_eq!(unmapped.changed, 1);
    }
}
