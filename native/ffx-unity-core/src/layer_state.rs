// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B164, water-edges).

//! Per-layer runtime transforms, alpha and UI-prerender draw flags for 2D map
//! layers (`swin02`/`slik00` travel route maps and other UI prerender overlays).
//!
//! `ffx-state`'s `Layers` snapshot exposes visibility (`Entries[i].Shown`) and
//! `off` (`PhyreScene +0x93d`), which is actually the UI prerender pass flag
//! (`PhyreScene_DrawUIPrerenderScene`, `h3_glue12.rs` / `h3e_render.rs`) rather
//! than "2D layers off". It does not carry each layer's runtime alpha
//! (`Yn_MapPartSetAlpha`: `rcbgLayer +0x43`, 0..=128) or its live `PMeshInstance`
//! offset/scale (`Yn_MapPartSetOffset`, `Yn_MapPartScaleTo` -> `PMeshInstance`
//! matrix floats `[1], [3], [8], [9]`).
//!
//! Like [`crate::texanim`], this observer reads at each update boundary only
//! while a frontend asks ([`copy_into`], [`watch`]), keeping the last four updates so
//! Unity reads the exact state of the snapshot it draws. It also counts its
//! changes ([`version`], lane B214): every read ends with the counter as of the
//! update it holds (LE32), so a frontend that decoded the states of one value
//! asks for [`version`] once a game update and copies and decodes again only
//! after the number moved (an alpha fade, an offset, the UI prerender flag),
//! not every frame.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

const G_PHYRE_SCENE: u32 = 0x00cc_b9d8;
const SCENE_2D_LOADED: u32 = 0x93c;
const SCENE_2D_UI_PRERENDER: u32 = 0x93d;
const SCENE_2D_LAYERS: u32 = 0x1128;
const SCENE_2D_COUNT: u32 = 0x1138;
const SCENE_2D_TABLE: u32 = 0x1140;
const SCENE_2D_SUPPRESS_UI: u32 = 0x1195;
const SCENE_2D_CURRENT: u32 = 0x11d8;
const SCENE_HUD_VISIBLE: u32 = 0x10dcc;
const MOVIE_FADING: u32 = 0x0134_0824;

const YN_MAP_SYSTEM: u32 = 0x0193_bf80;
const RCBG_LAYER_COUNT: u32 = 0x4;
const RCBG_LAYERS: u32 = 0x8;
const RCBG_LAYER_SIZE: u32 = 0xc0;
const RCBG_LAYER_ALPHA: u32 = 0x43;

const MAX_LAYERS: u32 = 256;

/// Encoding header magic.
pub const MAGIC: [u8; 4] = *b"LYRS";
/// Flag bit 0: UI prerender pass is active (`loaded && ui_prerender && (hud_visible || movie_fading)`).
pub const FLAG_UI_ACTIVE: u32 = 1 << 0;
/// Flag bit 1: `PhyreScene +0x1195` is set (suppresses UI prerender outside battle).
pub const FLAG_UI_SUPPRESSED: u32 = 1 << 1;
/// Flag bit 2 (lane B341): active 2D layers are hidden via `rcbgScene +0` bit 0 cleared or every
/// shown 2D layer in the current scene having its Phyre draw record unlinked
/// (`*(*(mesh + 0x1c) + 0x1c) != mesh`, e.g. `PhyreScene_resetMapObjects_0065f0e0` via
/// `Native_802d` in Spectral Keeper's `dome02_00.bin`, `dome0200`, `dome0500`, `ikai0100`).
pub const FLAG_LAYERS_UNLINKED: u32 = 1 << 2;

const MESH_DRAW_RECORD: u32 = 0x1c;
const DRAW_RECORD_OWNER: u32 = 0x1c;

type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u8_at(read: Read, at: u32) -> Option<u8> {
    let mut b = [0];
    read(at, &mut b).then_some(b[0])
}

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn i32_at(read: Read, at: u32) -> Option<i32> {
    u32_at(read, at).map(u32::cast_signed)
}

fn f32_at(read: Read, at: u32) -> Option<f32> {
    u32_at(read, at).map(f32::from_bits)
}

/// Converts a `PMeshInstance` 3x4 matrix's `(v[1], v[3], v[8], v[9])` into PS2
/// pixel transform `(sx, sy, tx, ty)` such that `px' = px * sx + tx` and
/// `py' = py * sy + ty`. Falls back to identity `(1, 1, 0, 0)` when the matrix
/// is missing or degenerate.
#[must_use]
pub fn matrix_to_pixel_transform(v1: f32, v3: f32, v8: f32, v9: f32) -> [f32; 4] {
    if !v1.is_finite()
        || !v3.is_finite()
        || !v8.is_finite()
        || !v9.is_finite()
        || v1.abs() < 1e-4
        || v3.abs() < 1e-4
    {
        return [1.0, 1.0, 0.0, 0.0];
    }
    let sx = -v1 / 2.5;
    let sy = -v3 / 2.5;
    let tx = (640.0 - v8) / 2.5;
    let ty = (560.0 - v9) / 2.5;
    if sx.is_finite() && sy.is_finite() && tx.is_finite() && ty.is_finite() {
        [sx, sy, tx, ty]
    } else {
        [1.0, 1.0, 0.0, 0.0]
    }
}

/// Reads whether a 2D `PMeshInstance` (`object`) is still linked to its Phyre draw record
/// (`*(*(object + 0x1c) + 0x1c) == object`), matching `ffx-state`'s 3D `scene_objects` rule and
/// `PhyreScene_resetMapObjects_0065f0e0` / `PhyreScene_linkMapObjects_0066f380` /
/// `PhyreScene_show2DLayer` / `PhyreScene_change2DSceneNum`. Returns `None` when `object == 0`
/// or its draw record is unmapped (synthetic test fixtures without bounds nodes).
fn layer_draw_link(read: Read, object: u32) -> Option<bool> {
    if object == 0 {
        return None;
    }
    let rec = u32_at(read, object.wrapping_add(MESH_DRAW_RECORD))?;
    if rec == 0 {
        return Some(false);
    }
    let owner = u32_at(read, rec.wrapping_add(DRAW_RECORD_OWNER))?;
    Some(owner == object)
}

/// Reads the current `rcbgScene`'s `(scene_visible_bit0, layer_count, layers_ptr)` from
/// `YN_MAP_SYSTEM -> map (+0) -> scene (+8)`.
///
/// `rcbgSceneInit` initializes `[scene + 0]` to `1`. `Native_802d` (`YnMapChain_clearBit0_0091a200`)
/// clears bit 0 and calls `PhyreScene_resetMapObjects`; `Native_802c` (`YnMapChain_setBit0_0091a220`)
/// sets bit 0 and calls `PhyreScene_linkMapObjects`. When `Native_802d` runs before async
/// `PhyreScene_fieldMapInitialize` finishes (e.g. direct battle warp `--battle=71,0,0` into `dome02`),
/// `fieldMapInitialize` calls `PhyreScene_change2DSceneNum(0)` which re-links the Phyre draw records,
/// while `[rcbgScene + 0]` bit 0 stays `0`.
fn yn_scene_state(read: Read) -> (Option<bool>, Option<(u32, u32)>) {
    let Some(sys) = u32_at(read, YN_MAP_SYSTEM).filter(|&p| p != 0) else {
        return (None, None);
    };
    let Some(map) = u32_at(read, sys).filter(|&p| p != 0) else {
        return (None, None);
    };
    let Some(scene) = u32_at(read, map.wrapping_add(8)).filter(|&p| p != 0) else {
        return (None, None);
    };
    let visible = u32_at(read, scene).map(|w| (w & 1) != 0);
    let layers = i32_at(read, scene.wrapping_add(RCBG_LAYER_COUNT))
        .filter(|&count| count > 0)
        .and_then(|count| {
            let ptr = u32_at(read, scene.wrapping_add(RCBG_LAYERS)).filter(|&p| p != 0)?;
            Some(((count as u32).min(MAX_LAYERS), ptr))
        });
    (visible, layers)
}

/// Reads all 2D layer runtime states into `out` (cleared first):
/// - 16-byte header: `MAGIC` ("LYRS"), `update` (u32), `flags` (u32), `count` (u32);
/// - per layer (24 bytes): `scene` (i16), `id` (i16), `sx` (f32), `sy` (f32),
///   `tx` (f32), `ty` (f32), `alpha` (f32).
///
/// Returns false (with `out` empty) when `g_PhyreScene` has no 2D layers loaded.
pub fn read_into(read: Read, update: u32, out: &mut Vec<u8>) -> bool {
    out.clear();
    let Some(scene) = u32_at(read, G_PHYRE_SCENE).filter(|&p| p != 0) else {
        return false;
    };
    let loaded = u8_at(read, scene.wrapping_add(SCENE_2D_LOADED)).unwrap_or(0) != 0;
    let ui_prerender = u8_at(read, scene.wrapping_add(SCENE_2D_UI_PRERENDER)).unwrap_or(0) != 0;
    let suppress_ui = u8_at(read, scene.wrapping_add(SCENE_2D_SUPPRESS_UI)).unwrap_or(0) != 0;
    let hud_visible = u8_at(read, scene.wrapping_add(SCENE_HUD_VISIBLE)).unwrap_or(1) != 0;
    let movie_fading = u32_at(read, MOVIE_FADING).unwrap_or(0) != 0;
    let current_scene = i32_at(read, scene.wrapping_add(SCENE_2D_CURRENT)).unwrap_or(0);
    let layers_ok = u32_at(read, scene.wrapping_add(SCENE_2D_LAYERS)).unwrap_or(0) != 0;
    let count = u32_at(read, scene.wrapping_add(SCENE_2D_COUNT)).unwrap_or(0);
    let table = u32_at(read, scene.wrapping_add(SCENE_2D_TABLE)).unwrap_or(0);

    if !loaded || !layers_ok || table == 0 || count == 0 || count > MAX_LAYERS {
        return false;
    }

    let mut flags = 0u32;
    if ui_prerender && (hud_visible || movie_fading) {
        flags |= FLAG_UI_ACTIVE;
    }
    if suppress_ui {
        flags |= FLAG_UI_SUPPRESSED;
    }

    let (yn_visible, yn) = yn_scene_state(read);

    out.reserve(16 + (count as usize) * 24);
    out.extend_from_slice(&MAGIC);
    out.extend_from_slice(&update.to_le_bytes());
    out.extend_from_slice(&flags.to_le_bytes());
    out.extend_from_slice(&0u32.to_le_bytes());

    let mut written = 0u32;
    let mut active_linked = 0u32;
    let mut active_unlinked = 0u32;
    let mut active_unknown = 0u32;
    let mut entry = [0u8; 8];
    for i in 0..count {
        let slot = table.wrapping_add(i * 8);
        if !read(slot, &mut entry) {
            break;
        }
        let shown = entry[0] != 0;
        let scene_no = i16::from(entry[1].cast_signed());
        let id = i16::from_le_bytes([entry[2], entry[3]]);
        let object = u32::from_le_bytes([entry[4], entry[5], entry[6], entry[7]]);

        if shown && i32::from(scene_no) == current_scene {
            match layer_draw_link(read, object) {
                Some(true) => active_linked += 1,
                Some(false) => active_unlinked += 1,
                None => active_unknown += 1,
            }
        }

        let transform = if object != 0 {
            if let Some(mat) = u32_at(read, object.wrapping_add(4)).filter(|&m| m != 0) {
                match (
                    f32_at(read, mat.wrapping_add(4)),
                    f32_at(read, mat.wrapping_add(12)),
                    f32_at(read, mat.wrapping_add(32)),
                    f32_at(read, mat.wrapping_add(36)),
                ) {
                    (Some(v1), Some(v3), Some(v8), Some(v9)) => {
                        matrix_to_pixel_transform(v1, v3, v8, v9)
                    }
                    _ => [1.0, 1.0, 0.0, 0.0],
                }
            } else {
                [1.0, 1.0, 0.0, 0.0]
            }
        } else {
            [1.0, 1.0, 0.0, 0.0]
        };

        let alpha = if i32::from(scene_no) == current_scene && id >= 0 {
            if let Some((yn_count, yn_ptr)) = yn {
                let uid = id as u32;
                if uid < yn_count {
                    u8_at(
                        read,
                        yn_ptr
                            .wrapping_add(uid * RCBG_LAYER_SIZE)
                            .wrapping_add(RCBG_LAYER_ALPHA),
                    )
                    .map_or(1.0, |a| (f32::from(a) / 128.0).clamp(0.0, 1.0))
                } else {
                    1.0
                }
            } else {
                1.0
            }
        } else {
            1.0
        };

        out.extend_from_slice(&scene_no.to_le_bytes());
        out.extend_from_slice(&id.to_le_bytes());
        for f in transform {
            out.extend_from_slice(&f.to_le_bytes());
        }
        out.extend_from_slice(&alpha.to_le_bytes());
        written += 1;
    }

    if written == 0 {
        out.clear();
        return false;
    }
    let yn_hidden = yn_visible == Some(false);
    let all_active_unlinked =
        written == count && active_unlinked > 0 && active_linked == 0 && active_unknown == 0;
    if yn_hidden || all_active_unlinked {
        flags |= FLAG_LAYERS_UNLINKED;
        out[8..12].copy_from_slice(&flags.to_le_bytes());
    }
    out[12..16].copy_from_slice(&written.to_le_bytes());
    true
}

const KEPT: usize = 4;

#[derive(Default)]
struct Slot {
    update: u32,
    filled: bool,
    bytes: Vec<u8>,
    /// [`VERSION`] once this slot was recorded (its own change included).
    version: u32,
}

#[derive(Default)]
struct Kept {
    slots: [Slot; KEPT],
    next: usize,
    last: Option<u32>,
    /// The encoding read at the boundary before: the next one is compared with it.
    previous: Vec<u8>,
}

impl Kept {
    fn record(&mut self, read: Read, update: u32) {
        if self.last.is_some_and(|l| update < l) {
            self.clear();
        }
        self.last = Some(update);
        let slot = &mut self.slots[self.next];
        self.next = (self.next + 1) % KEPT;
        slot.update = update;
        slot.filled = true;
        read_into(read, update, &mut slot.bytes);
        // The header's update number (bytes 4..8) is all that differs between two quiet updates.
        if self.previous.get(8..) != slot.bytes.get(8..) {
            VERSION.fetch_add(1, Ordering::Release);
            self.previous.clone_from(&slot.bytes);
        }
        slot.version = VERSION.load(Ordering::Acquire);
    }

    /// The encoding kept for `update` (the newest not after it, the oldest when every one is), then
    /// LE32 [`Slot::version`]: the change counter as of that update, which a frontend keeps beside the
    /// states it decoded.
    fn copy_into(&self, update: Option<u32>, out: &mut Vec<u8>) -> bool {
        out.clear();
        let filled = || self.slots.iter().filter(|s| s.filled);
        let pick = match update {
            Some(u) => filled()
                .filter(|s| s.update <= u)
                .max_by_key(|s| s.update)
                .or_else(|| filled().min_by_key(|s| s.update)),
            None => filled().max_by_key(|s| s.update),
        };
        let Some(slot) = pick else { return false };
        out.extend_from_slice(&slot.bytes);
        out.extend_from_slice(&slot.version.to_le_bytes());
        true
    }

    fn clear(&mut self) {
        for slot in &mut self.slots {
            slot.filled = false;
            slot.bytes.clear();
        }
        self.last = None;
        // What a frontend kept is of an update it was not watched for: it reads again.
        self.previous.clear();
        VERSION.fetch_add(1, Ordering::Release);
    }
}

/// How often the states read at a boundary changed from the boundary before (and what is kept was
/// dropped): a frontend's decoded states stay the game's while the number stays the same.
static VERSION: AtomicU32 = AtomicU32::new(0);

/// The change counter of the states ([`VERSION`]).
#[must_use]
pub fn version() -> u32 {
    VERSION.load(Ordering::Acquire)
}

/// Asks the observer to keep reading (as [`copy_into`] does) without copying anything: a frontend
/// watching [`version`] calls this once a game update while it shows 2D layers.
pub fn watch() {
    WANTED.store(WANTED_UPDATES, Ordering::Release);
}

fn kept() -> MutexGuard<'static, Kept> {
    static K: OnceLock<Mutex<Kept>> = OnceLock::new();
    K.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

static WANTED: AtomicU32 = AtomicU32::new(0);
const WANTED_UPDATES: u32 = 90;

#[derive(Debug, PartialEq, Eq)]
enum Turn {
    Idle,
    Drop,
    Read,
}

fn turn(wanted: &AtomicU32) -> Turn {
    match wanted.load(Ordering::Acquire) {
        0 => Turn::Idle,
        1 => {
            wanted.store(0, Ordering::Release);
            Turn::Drop
        }
        n => {
            wanted.store(n - 1, Ordering::Release);
            Turn::Read
        }
    }
}

/// What was read at `update`, then LE32 the change counter as of that read ([`Kept::copy_into`]).
/// Nothing is kept, so the states are read where the game stands: the counter is taken first, so a
/// change recorded between the two reads costs one more read, never a missed one.
pub fn copy_into(update: Option<u32>, shared: Option<&Shared>, newest: u32, out: &mut Vec<u8>) {
    watch();
    if kept().copy_into(update, out) {
        return;
    }
    if let Some(shared) = shared {
        let version = version();
        read_into(&reader(shared.arena()), newest, out);
        out.extend_from_slice(&version.to_le_bytes());
    }
}

fn reader(arena: &Arena) -> impl Fn(u32, &mut [u8]) -> bool + '_ {
    move |at, out| {
        if !arena.is_mapped(at, out.len()) {
            return false;
        }
        arena.read_bytes(at, out);
        true
    }
}

/// Registers the observer that reads the states at each update's boundary on the game `shared`
/// (the boot's), while a frontend asks for them. It is registered before the snapshot observer
/// (lane B214): the states of an update are kept, and counted, before that update's snapshot is
/// published, so a frontend drawing it never misses the update's slot.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |snap| {
        match turn(&WANTED) {
            Turn::Idle => return,
            Turn::Drop => {
                kept().clear();
                return;
            }
            Turn::Read => {}
        }
        let Some(s) = weak.upgrade() else { return };
        kept().record(&reader(s.arena()), snap.update);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    #[test]
    fn pixel_transform_matches_identity_offset_and_center_scale() {
        // Initial matrix: v1=-2.5, v3=-2.5, v8=640, v9=560 -> identity (1, 1, 0, 0)
        assert_eq!(matrix_to_pixel_transform(-2.5, -2.5, 640.0, 560.0), [1.0, 1.0, 0.0, 0.0]);

        // After change_layer_offset(dx=+12, dy=-8): v8 = 640 + 12*(-2.5) = 610, v9 = 560 + (-8)*(-2.5) = 580
        let [sx, sy, tx, ty] = matrix_to_pixel_transform(-2.5, -2.5, 610.0, 580.0);
        assert!((sx - 1.0).abs() < 1e-5);
        assert!((sy - 1.0).abs() < 1e-5);
        assert!((tx - 12.0).abs() < 1e-5);
        assert!((ty - (-8.0)).abs() < 1e-5);

        // After change_layer_scale(w=512, h=448, sx=6, sy=6):
        // v1=-15, v3=-15, v8=640 + 12.5*256 = 3840, v9=560 + 12.5*224 = 3360
        let [sx, sy, tx, ty] = matrix_to_pixel_transform(-15.0, -15.0, 3840.0, 3360.0);
        assert!((sx - 6.0).abs() < 1e-5);
        assert!((sy - 6.0).abs() < 1e-5);
        // Center (256, 224) stays fixed under 6x zoom
        assert!((256.0 * sx + tx - 256.0).abs() < 1e-4);
        assert!((224.0 * sy + ty - 224.0).abs() < 1e-4);
        // Degenerate zero scale falls back to identity
        assert_eq!(matrix_to_pixel_transform(0.0, 0.0, 0.0, 0.0), [1.0, 1.0, 0.0, 0.0]);
    }

    #[test]
    fn read_into_decodes_ui_prerender_flags_alpha_and_transform() {
        let mut mem: HashMap<u32, u8> = HashMap::new();
        let write = |m: &mut HashMap<u32, u8>, addr: u32, bytes: &[u8]| {
            for (i, &b) in bytes.iter().enumerate() {
                m.insert(addr + i as u32, b);
            }
        };
        let scene = 0x1000_0000u32;
        let table = 0x1002_0000u32;
        let obj0 = 0x1003_0000u32;
        let mat0 = 0x1003_1000u32;
        let sys = 0x1004_0000u32;
        let map = 0x1004_0100u32;
        let rcbg = 0x1004_0200u32;
        let layers = 0x1004_1000u32;

        write(&mut mem, G_PHYRE_SCENE, &scene.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_LOADED, &[1]);
        write(&mut mem, scene + SCENE_2D_UI_PRERENDER, &[1]);
        write(&mut mem, scene + SCENE_2D_SUPPRESS_UI, &[0]);
        write(&mut mem, scene + SCENE_HUD_VISIBLE, &[1]);
        write(&mut mem, MOVIE_FADING, &0u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_CURRENT, &0i32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_LAYERS, &1u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_COUNT, &1u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_TABLE, &table.to_le_bytes());

        // Entry 0: shown=1, scene=0, id=0, object=obj0
        write(&mut mem, table, &[1, 0, 0, 0]);
        write(&mut mem, table + 4, &obj0.to_le_bytes());
        write(&mut mem, obj0 + 4, &mat0.to_le_bytes());
        // Matrix with offset dx=-10, dy=+20
        write(&mut mem, mat0 + 4, &(-2.5f32).to_le_bytes());
        write(&mut mem, mat0 + 12, &(-2.5f32).to_le_bytes());
        write(&mut mem, mat0 + 32, &(640.0f32 + (-10.0) * (-2.5)).to_le_bytes());
        write(&mut mem, mat0 + 36, &(560.0f32 + 20.0 * (-2.5)).to_le_bytes());

        // YN_MAP_SYSTEM -> map -> rcbgScene -> layers[0] alpha = 64 (0.5)
        write(&mut mem, YN_MAP_SYSTEM, &sys.to_le_bytes());
        write(&mut mem, sys, &map.to_le_bytes());
        write(&mut mem, map + 8, &rcbg.to_le_bytes());
        write(&mut mem, rcbg + RCBG_LAYER_COUNT, &1i32.to_le_bytes());
        write(&mut mem, rcbg + RCBG_LAYERS, &layers.to_le_bytes());
        write(&mut mem, layers + RCBG_LAYER_ALPHA, &[64]);

        let reader = |addr: u32, buf: &mut [u8]| -> bool {
            for (i, slot) in buf.iter_mut().enumerate() {
                let Some(&b) = mem.get(&(addr + i as u32)) else {
                    return false;
                };
                *slot = b;
            }
            true
        };

        let mut out = Vec::new();
        assert!(read_into(&reader, 114, &mut out));
        assert_eq!(&out[0..4], &MAGIC);
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 114);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), FLAG_UI_ACTIVE);
        assert_eq!(u32::from_le_bytes(out[12..16].try_into().unwrap()), 1);
        assert_eq!(out.len(), 16 + 24);
        let tx = f32::from_le_bytes(out[28..32].try_into().unwrap());
        let ty = f32::from_le_bytes(out[32..36].try_into().unwrap());
        let alpha = f32::from_le_bytes(out[36..40].try_into().unwrap());
        assert!((tx - (-10.0)).abs() < 1e-4);
        assert!((ty - 20.0).abs() < 1e-4);
        assert!((alpha - 0.5).abs() < 1e-4);
    }

    /// One shown layer (`scene0layer0`, identity transform) over an opaque base, its runtime alpha byte
    /// at `ALPHA`: the memory the version test fades.
    struct OneLayer(HashMap<u32, u8>);
    const ALPHA: u32 = 0x5000_0043;

    impl OneLayer {
        fn new(alpha: u8) -> Self {
            let mut m: HashMap<u32, u8> = HashMap::new();
            let write = |m: &mut HashMap<u32, u8>, at: u32, bytes: &[u8]| {
                for (i, &b) in bytes.iter().enumerate() {
                    m.insert(at + i as u32, b);
                }
            };
            let (scene, table, layers) = (0x1000_0000u32, 0x1002_0000u32, 0x5000_0000u32);
            write(&mut m, G_PHYRE_SCENE, &scene.to_le_bytes());
            write(&mut m, scene + SCENE_2D_LOADED, &[1]);
            write(&mut m, scene + SCENE_2D_LAYERS, &1u32.to_le_bytes());
            write(&mut m, scene + SCENE_2D_COUNT, &1u32.to_le_bytes());
            write(&mut m, scene + SCENE_2D_TABLE, &table.to_le_bytes());
            // entry 0 (8 bytes): shown, scene 0, id 0, no object (the identity transform)
            write(&mut m, table, &[1, 0, 0, 0, 0, 0, 0, 0]);
            write(&mut m, YN_MAP_SYSTEM, &0x6000_0000u32.to_le_bytes());
            write(&mut m, 0x6000_0000, &0x6000_0100u32.to_le_bytes());
            write(&mut m, 0x6000_0100 + 8, &0x6000_0200u32.to_le_bytes());
            write(&mut m, 0x6000_0200 + RCBG_LAYER_COUNT, &1i32.to_le_bytes());
            write(&mut m, 0x6000_0200 + RCBG_LAYERS, &layers.to_le_bytes());
            write(&mut m, ALPHA, &[alpha]);
            Self(m)
        }
        fn read(&self, at: u32, out: &mut [u8]) -> bool {
            for (i, slot) in (0u32..).zip(out.iter_mut()) {
                let Some(&b) = self.0.get(&(at.wrapping_add(i))) else {
                    return false;
                };
                *slot = b;
            }
            true
        }
    }

    fn alpha_of(kept: &Kept, update: u32) -> f32 {
        let mut out = Vec::new();
        assert!(kept.copy_into(Some(update), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), update);
        f32::from_le_bytes(out[36..40].try_into().unwrap())
    }

    /// The counter is the process's (tests run together): the tests that move it take turns.
    fn turn() -> MutexGuard<'static, ()> {
        static TURN: Mutex<()> = Mutex::new(());
        TURN.lock().unwrap_or_else(PoisonError::into_inner)
    }

    fn tail_version(out: &[u8]) -> u32 {
        u32::from_le_bytes(out[out.len() - 4..].try_into().unwrap())
    }

    fn hex(b: &[u8]) -> String {
        use std::fmt::Write;
        let mut s = String::with_capacity(2 * b.len());
        for x in b {
            let _ = write!(s, "{x:02x}");
        }
        s
    }

    /// One layer (`OneLayer`, alpha 64) at update 10 as the frontend decodes it, the counter left out: "LYRS",
    /// update 10, no flags, one entry (scene 0, id 0, the identity transform, alpha 1/2). The same bytes are in
    /// `MapLayersTests.TheLayerStateBufferIsTheOneBothSidesShare`, so an encoding changed here without the
    /// frontend fails one of the two (lane B214 review).
    const GOLDEN: &str = "4c5952530a0000000000000001000000\
                          000000000000803f0000803f00000000000000000000003f";

    /// The layout of the C ABI (native/include/ffx_unity_classic.h): the encoding, then LE32 the counter.
    #[test]
    fn the_encoding_is_the_one_the_frontend_decodes() {
        let _turn = turn();
        let mut kept = Kept::default();
        let mem = OneLayer::new(64);
        kept.record(&|at, out| mem.read(at, out), 10);
        let mut out = Vec::new();
        assert!(kept.copy_into(Some(10), &mut out));
        assert_eq!(hex(&out[..out.len() - 4]), GOLDEN);
        assert_eq!(out.len(), GOLDEN.len() / 2 + 4);
        assert_eq!(&out[out.len() - 4..], &version().to_le_bytes(), "then the counter, least significant byte first");
        assert_eq!(tail_version(&out), version());
        // the counter of a frontend's example (0x0102_0304) is the four bytes it puts there
        assert_eq!(0x0102_0304u32.to_le_bytes(), [0x04, 0x03, 0x02, 0x01]);
    }

    /// Lane B214: the version counts changes, not updates, so a frontend with the states of one value
    /// needs no other until it moves.
    #[test]
    fn the_version_moves_only_when_the_states_change() {
        let _turn = turn();
        let mut kept = Kept::default();
        let before = version();
        let mut mem = OneLayer::new(64);
        kept.record(&|at, out| mem.read(at, out), 10);
        assert_eq!(version(), before.wrapping_add(1), "the first read is a change");
        kept.record(&|at, out| mem.read(at, out), 11);
        kept.record(&|at, out| mem.read(at, out), 12);
        assert_eq!(version(), before.wrapping_add(1), "a quiet update (the header's number alone) is none");
        assert!((alpha_of(&kept, 12) - 0.5).abs() < 1e-6, "the update asked for is the one kept");

        // the layer fades in three steps: one change each
        for (i, step) in [40u8, 16, 0].into_iter().enumerate() {
            mem.0.insert(ALPHA, step);
            kept.record(&|at, out| mem.read(at, out), 13 + i as u32);
            assert_eq!(version(), before.wrapping_add(2 + i as u32), "alpha {step} is a change");
        }
        assert_eq!(alpha_of(&kept, 15), 0.0);

        // not asked for any more (what is kept is dropped), then again: what a frontend kept is not trusted
        kept.clear();
        assert_eq!(version(), before.wrapping_add(5), "dropping what is kept is a change");
        kept.record(&|at, out| mem.read(at, out), 16);
        assert_eq!(version(), before.wrapping_add(6));

        // the game's updates going back (a load) drops what is kept too
        kept.record(&|at, out| mem.read(at, out), 2);
        assert_eq!(version(), before.wrapping_add(8), "the drop and the first read after it");
        assert!((alpha_of(&kept, 2) - 0.0).abs() < 1e-6);

        // layers unloaded and loaded again; nothing to nothing is no change
        let none = |_: u32, _: &mut [u8]| false;
        let mut unload = Kept::default();
        unload.record(&none, 30);
        assert_eq!(version(), before.wrapping_add(8), "nothing to nothing is none");
        let mut out = Vec::new();
        assert!(unload.copy_into(Some(30), &mut out));
        assert_eq!(out.len(), 4, "no layers: the counter alone");
        assert_eq!(tail_version(&out), version());
        unload.record(&|at, out| mem.read(at, out), 31);
        assert_eq!(version(), before.wrapping_add(9), "nothing to something is a change");
        unload.record(&none, 32);
        assert_eq!(version(), before.wrapping_add(10), "something to nothing is a change");
    }

    /// A read carries the counter of the update it holds, not the newest: the game may have changed
    /// the states since (updates the snapshot drawn does not hold), and the frontend asks again for
    /// those instead of keeping what it decoded of the older update.
    #[test]
    fn a_read_carries_the_counter_of_its_update() {
        let _turn = turn();
        let mut kept = Kept::default();
        let mut out = Vec::new();
        let mut mem = OneLayer::new(64);
        kept.record(&|at, out| mem.read(at, out), 20);
        let read_at = version();
        kept.record(&|at, out| mem.read(at, out), 21);
        assert_eq!(version(), read_at, "the same states over two updates are one change");
        mem.0.insert(ALPHA, 16);
        kept.record(&|at, out| mem.read(at, out), 22);
        assert!(version() > read_at, "the game went on after the update asked for");

        assert!(kept.copy_into(Some(20), &mut out));
        assert_eq!(tail_version(&out), read_at, "the counter of what was read, not the newest");
        assert!((alpha_of(&kept, 20) - 0.5).abs() < 1e-6);
        assert_eq!(out.len(), 16 + 24 + 4, "the encoding, then the counter");
        assert!(kept.copy_into(Some(19), &mut out), "before anything was kept: the oldest");
        assert!(kept.copy_into(Some(21), &mut out));
        assert_eq!(tail_version(&out), read_at, "21 holds no change either");
        assert!(kept.copy_into(None, &mut out), "the newest");
        assert_eq!(tail_version(&out), version(), "it holds every change");
        assert!((alpha_of(&kept, 22) - 0.125).abs() < 1e-6, "16 / 128");
    }

    /// Lane B341: `PhyreScene_resetMapObjects_0065f0e0` (`Native_802d`, called by Spectral Keeper's
    /// `dome02_00.bin` and by `dome0200`/`dome0500`/`ikai0100`) unlinks every 2D `PMeshInstance`
    /// (`*(*(mesh + 0x1c) + 0x1c) = 0`) without touching `SCENE_2D_TABLE`'s `shown` byte.
    /// `read_into` must report `FLAG_LAYERS_UNLINKED` (bit 2) and bump the version when active
    /// layers are unlinked, clear it when `PhyreScene_linkMapObjects` (`Native_802c`) restores the
    /// back-pointer, and ignore unlinked entries belonging to inactive scenes.
    #[test]
    fn unlinked_2d_draw_records_set_flag_and_move_version() {
        let _turn = turn();
        let mut mem: HashMap<u32, u8> = HashMap::new();
        let write = |m: &mut HashMap<u32, u8>, addr: u32, bytes: &[u8]| {
            for (i, &b) in bytes.iter().enumerate() {
                m.insert(addr + i as u32, b);
            }
        };
        let scene = 0x1000_0000u32;
        let table = 0x1002_0000u32;
        let obj0 = 0x1003_0000u32;
        let rec0 = 0x1003_2000u32;
        let obj1 = 0x1003_4000u32;
        let rec1 = 0x1003_6000u32;

        write(&mut mem, G_PHYRE_SCENE, &scene.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_LOADED, &[1]);
        write(&mut mem, scene + SCENE_2D_UI_PRERENDER, &[0]);
        write(&mut mem, scene + SCENE_2D_CURRENT, &0i32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_LAYERS, &1u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_COUNT, &2u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_TABLE, &table.to_le_bytes());

        // Entry 0: active scene 0, id 0, linked (`rec0 + 0x1c == obj0`)
        write(&mut mem, table, &[1, 0, 0, 0]);
        write(&mut mem, table + 4, &obj0.to_le_bytes());
        write(&mut mem, obj0 + 0x1c, &rec0.to_le_bytes());
        write(&mut mem, rec0 + 0x1c, &obj0.to_le_bytes());

        // Entry 1: inactive scene 1, id 0, unlinked (`rec1 + 0x1c == 0`)
        write(&mut mem, table + 8, &[1, 1, 0, 0]);
        write(&mut mem, table + 12, &obj1.to_le_bytes());
        write(&mut mem, obj1 + 0x1c, &rec1.to_le_bytes());
        write(&mut mem, rec1 + 0x1c, &0u32.to_le_bytes());

        let flags_of = |kept: &Kept, update: u32| -> u32 {
            let mut out = Vec::new();
            assert!(kept.copy_into(Some(update), &mut out));
            u32::from_le_bytes(out[8..12].try_into().unwrap())
        };
        let read_mem = |m: &HashMap<u32, u8>, addr: u32, buf: &mut [u8]| -> bool {
            for (i, slot) in buf.iter_mut().enumerate() {
                let Some(&b) = m.get(&(addr + i as u32)) else {
                    return false;
                };
                *slot = b;
            }
            true
        };

        let mut kept = Kept::default();
        kept.record(&|a, b| read_mem(&mem, a, b), 10);
        let v0 = version();
        assert_eq!(flags_of(&kept, 10) & FLAG_LAYERS_UNLINKED, 0, "inactive scene unlinked does not hide active scene");

        // PhyreScene_resetMapObjects clears rec0 + 0x1c -> 0 while entry[0] stays 1
        write(&mut mem, rec0 + 0x1c, &0u32.to_le_bytes());
        kept.record(&|a, b| read_mem(&mem, a, b), 11);
        assert_eq!(flags_of(&kept, 11) & FLAG_LAYERS_UNLINKED, FLAG_LAYERS_UNLINKED, "unlinked active layer sets FLAG_LAYERS_UNLINKED");
        assert_eq!(version(), v0.wrapping_add(1), "unlinking bumps layer-state version");

        // PhyreScene_linkMapObjects restores rec0 + 0x1c -> obj0
        write(&mut mem, rec0 + 0x1c, &obj0.to_le_bytes());
        kept.record(&|a, b| read_mem(&mem, a, b), 12);
        assert_eq!(flags_of(&kept, 12) & FLAG_LAYERS_UNLINKED, 0, "re-linking clears FLAG_LAYERS_UNLINKED");
        assert_eq!(version(), v0.wrapping_add(2), "re-linking bumps layer-state version");

        // Native_802d clears rcbgScene +0 bit 0 even if async fieldMapInitialize re-linked rec0 + 0x1c
        let (sys, map, rcbg) = (0x2000_0000u32, 0x2000_0100u32, 0x2000_0200u32);
        write(&mut mem, YN_MAP_SYSTEM, &sys.to_le_bytes());
        write(&mut mem, sys, &map.to_le_bytes());
        write(&mut mem, map + 8, &rcbg.to_le_bytes());
        write(&mut mem, rcbg, &1u32.to_le_bytes());
        kept.record(&|a, b| read_mem(&mem, a, b), 13);
        assert_eq!(flags_of(&kept, 13) & FLAG_LAYERS_UNLINKED, 0, "rcbgScene bit 0 set keeps layers drawn");

        write(&mut mem, rcbg, &0u32.to_le_bytes());
        kept.record(&|a, b| read_mem(&mem, a, b), 14);
        assert_eq!(flags_of(&kept, 14) & FLAG_LAYERS_UNLINKED, FLAG_LAYERS_UNLINKED, "rcbgScene bit 0 cleared hides layers even when Phyre draw records were re-linked");
        assert_eq!(version(), v0.wrapping_add(3), "clearing rcbgScene bit 0 bumps version");

        write(&mut mem, rcbg, &1u32.to_le_bytes());
        kept.record(&|a, b| read_mem(&mem, a, b), 15);
        assert_eq!(flags_of(&kept, 15) & FLAG_LAYERS_UNLINKED, 0, "Native_802c restoring rcbgScene bit 0 shows layers again");
        assert_eq!(version(), v0.wrapping_add(4), "restoring rcbgScene bit 0 bumps version");
    }

    /// Review (lane B341): a room with no shown active layers, only some shown layers unlinked, an
    /// unreadable draw record, or a table read truncated mid-room-change must not set
    /// `FLAG_LAYERS_UNLINKED` (false positive would blank the whole room's 2D background).
    #[test]
    fn partial_or_unreadable_table_does_not_mark_layers_unlinked() {
        let mut mem: HashMap<u32, u8> = HashMap::new();
        let write = |m: &mut HashMap<u32, u8>, addr: u32, bytes: &[u8]| {
            for (i, &b) in bytes.iter().enumerate() {
                m.insert(addr + i as u32, b);
            }
        };
        let scene = 0x1000_0000u32;
        let table = 0x1002_0000u32;
        let obj0 = 0x1003_0000u32;
        let rec0 = 0x1003_2000u32;
        let obj1 = 0x1003_4000u32;
        let rec1 = 0x1003_6000u32;

        write(&mut mem, G_PHYRE_SCENE, &scene.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_LOADED, &[1]);
        write(&mut mem, scene + SCENE_2D_UI_PRERENDER, &[0]);
        write(&mut mem, scene + SCENE_2D_CURRENT, &0i32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_LAYERS, &1u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_COUNT, &2u32.to_le_bytes());
        write(&mut mem, scene + SCENE_2D_TABLE, &table.to_le_bytes());

        let read_flags = |m: &HashMap<u32, u8>| -> u32 {
            let mut out = Vec::new();
            assert!(read_into(
                &|addr, buf| {
                    for (i, slot) in buf.iter_mut().enumerate() {
                        let Some(&b) = m.get(&(addr + i as u32)) else {
                            return false;
                        };
                        *slot = b;
                    }
                    true
                },
                1,
                &mut out,
            ));
            u32::from_le_bytes(out[8..12].try_into().unwrap())
        };

        // Case 1: room with no shown active layers (entry 0 hidden, entry 1 in inactive scene)
        write(&mut mem, table, &[0, 0, 0, 0]);
        write(&mut mem, table + 4, &obj0.to_le_bytes());
        write(&mut mem, obj0 + 0x1c, &rec0.to_le_bytes());
        write(&mut mem, rec0 + 0x1c, &0u32.to_le_bytes());
        write(&mut mem, table + 8, &[1, 1, 0, 0]);
        write(&mut mem, table + 12, &obj1.to_le_bytes());
        write(&mut mem, obj1 + 0x1c, &rec1.to_le_bytes());
        write(&mut mem, rec1 + 0x1c, &0u32.to_le_bytes());
        assert_eq!(
            read_flags(&mem) & FLAG_LAYERS_UNLINKED,
            0,
            "room with no shown active layers must not count as unlinked"
        );

        // Case 2: one shown active layer unlinked, second shown active layer still linked
        write(&mut mem, table, &[1, 0, 0, 0]);
        write(&mut mem, table + 8, &[1, 0, 1, 0]);
        write(&mut mem, rec1 + 0x1c, &obj1.to_le_bytes());
        assert_eq!(
            read_flags(&mem) & FLAG_LAYERS_UNLINKED,
            0,
            "partially unlinked scene must stay drawn"
        );

        // Case 3: one shown active layer unlinked, second shown active layer has unreadable draw record (e.g. unmapped mid-transition)
        for off in 0..4u32 {
            mem.remove(&(rec1 + 0x1c + off));
        }
        assert_eq!(
            read_flags(&mem) & FLAG_LAYERS_UNLINKED,
            0,
            "unreadable draw record on another shown active layer must not count as all-unlinked"
        );

        // Case 4: table read truncated mid-room-change (entry 0 unlinked, entry 1 unmapped)
        for off in 0..8u32 {
            mem.remove(&(table + 8 + off));
        }
        assert_eq!(
            read_flags(&mem) & FLAG_LAYERS_UNLINKED,
            0,
            "truncated table read must not count as all-unlinked"
        );
    }
}
