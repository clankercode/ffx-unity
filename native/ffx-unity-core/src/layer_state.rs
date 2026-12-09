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
//! while a frontend asks ([`copy_into`]), keeping the last four updates so
//! Unity reads the exact state of the snapshot it draws.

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

/// Reads the current `rcbgScene`'s `(layer_count, layers_ptr)` from
/// `YN_MAP_SYSTEM -> map (+0) -> scene (+8)`.
fn yn_layers(read: Read) -> Option<(u32, u32)> {
    let sys = u32_at(read, YN_MAP_SYSTEM).filter(|&p| p != 0)?;
    let map = u32_at(read, sys).filter(|&p| p != 0)?;
    let scene = u32_at(read, map.wrapping_add(8)).filter(|&p| p != 0)?;
    let count = i32_at(read, scene.wrapping_add(RCBG_LAYER_COUNT))?;
    if count <= 0 {
        return None;
    }
    let ptr = u32_at(read, scene.wrapping_add(RCBG_LAYERS)).filter(|&p| p != 0)?;
    Some(((count as u32).min(MAX_LAYERS), ptr))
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

    let yn = yn_layers(read);

    out.reserve(16 + (count as usize) * 24);
    out.extend_from_slice(&MAGIC);
    out.extend_from_slice(&update.to_le_bytes());
    out.extend_from_slice(&flags.to_le_bytes());
    out.extend_from_slice(&0u32.to_le_bytes());

    let mut written = 0u32;
    let mut entry = [0u8; 8];
    for i in 0..count {
        let slot = table.wrapping_add(i * 8);
        if !read(slot, &mut entry) {
            break;
        }
        let scene_no = i16::from(entry[1].cast_signed());
        let id = i16::from_le_bytes([entry[2], entry[3]]);
        let object = u32::from_le_bytes([entry[4], entry[5], entry[6], entry[7]]);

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
    out[12..16].copy_from_slice(&written.to_le_bytes());
    true
}

const KEPT: usize = 4;

#[derive(Default)]
struct Slot {
    update: u32,
    filled: bool,
    bytes: Vec<u8>,
}

#[derive(Default)]
struct Kept {
    slots: [Slot; KEPT],
    next: usize,
    last: Option<u32>,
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
    }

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
        true
    }

    fn clear(&mut self) {
        for slot in &mut self.slots {
            slot.filled = false;
            slot.bytes.clear();
        }
        self.last = None;
    }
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

pub fn copy_into(update: Option<u32>, shared: Option<&Shared>, newest: u32, out: &mut Vec<u8>) {
    WANTED.store(WANTED_UPDATES, Ordering::Release);
    if kept().copy_into(update, out) {
        return;
    }
    if let Some(shared) = shared {
        read_into(&reader(shared.arena()), newest, out);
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

pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |_| {
        match turn(&WANTED) {
            Turn::Idle => return,
            Turn::Drop => {
                kept().clear();
                return;
            }
            Turn::Read => {}
        }
        let Some(s) = weak.upgrade() else { return };
        let update = u32::try_from(crate::snapshots::global().update()).unwrap_or(0);
        kept().record(&reader(s.arena()), update);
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
}
