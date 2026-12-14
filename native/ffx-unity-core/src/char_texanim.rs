// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B324, cid-tears).

//! Per-character texture animation overlay layers (`CHR_TEXTURE_ANIMATION` and
//! `CHR_TEXTURE_ANIMATION_UV`).
//!
//! Unlike map texture animations (which live in `g_TextureAnimationManager`'s
//! `+0x7c/+0x80` `TextureAnimationInfo` array), character face/eye/mouth/effect
//! texture animations (`textureAnimationChar.ags.phyre`) live in the same
//! manager's character tables:
//! - `+0x64/+0x68`: array of `0x20`-byte texture sets (`+0` texture count,
//!   `+4` pointer array of `PTexture2D*`, indexed in the character's `.ahwin32`
//!   order before `textureAnimationChar.ags.phyre`).
//! - `+0x6c/+0x70`: array of `12`-byte live character instances (`+0` set
//!   index, `+4` Phyre character render instance pointer = `Ch + 0x830`,
//!   `+8` pointer to `PSharray` of 8-byte `(params*, target*)` slots).
//!
//! Each `Mat_CTA` material's `ShaderParamBuffer` holds the exact state the
//! game's `PhyreChrLitShader.fx` pixel shader samples on up to 6 ordered layers:
//! - `AnimSampler`..`AnimSampler6` (`params + 0x04..+0x18`): 16-byte sampler
//!   record whose word `+12` is the bound `PTexture2D*`.
//! - `layer1`..`layer6` (`params + 0x20..+0x34`): `f32` layer weights (`0.0`
//!   or `1.0`), initialized to `0.0` in `addAnimatedMaterials`, set by
//!   `TextureAnimation_updateTarget_006b3660` and
//!   `TextureAnimationManager_setMaterialUV_006b33c0`, and cleared by
//!   `graphicCharacterClearSummonLayers_0063dad0`.
//! - `AnimTranslate_GAME`..`GAME6` (`+0x38..+0x4c`) & `AnimScale_GAME`..`GAME6`
//!   (`+0x50..+0x64`): per-layer `(tx, ty)` / `(sx, sy)` rects for both
//!   multi-layer patch animations and 2-layer vertical UV scrolls
//!   (`setMaterialUV`).
//! - `AnimTranslate_MAYA` (`+0x68`) & `AnimScale_MAYA` (`+0x6c`): baked eye
//!   rect used when `CHR_TEXTURE_ANIMATION_UV` (`params + 0x70 != 0`) is set
//!   on the shader (PCs `c001`..`c008`, `c043`).
//!
//! Reading the live `ShaderParamBuffer` directly matches every game write path
//! (`setAnimatedMaterialsChar`, `setMaterialUV`, `clearSummonLayers`) and the
//! actual D3D11 pixel shader. Snapshot observer at each update boundary, stored
//! in a 4-update ring buffer so any drawn update (at ×1..×4+) gets its exact
//! layer state.

use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

/// `g_TextureAnimationManager`.
const MANAGER: u32 = 0x00cc_caa8;
const SET_COUNT: u32 = 0x64;
const SET_BASE: u32 = 0x68;
const SET_SIZE: u32 = 0x20;
const INST_COUNT: u32 = 0x6c;
const INST_BASE: u32 = 0x70;
const INST_SIZE: u32 = 12;

/// `g_ChrArray` and `g_ChrCount` (`ffx-chara/src/layout.rs`).
const CHR_ARRAY: u32 = 0x023c_44e4;
const CHR_COUNT: u32 = 0x023c_44e0;
const CHR_SIZE: u32 = 0x880;
const CHR_ACTIVE: u32 = 0x002;
const CHR_RENDER_INSTANCE: u32 = 0x830;

const MAX_SLOTS: u32 = 256;
const MAX_SETS: u32 = 256;
const MAX_INSTS: u32 = 256;
const MAX_TEXTURES: u32 = 256;
const MAX_TARGETS: u32 = 64;
const MAX_LAYERS: usize = 6;
const MASK: u32 = 0x7fff_ffff;

/// Target record flag: `CHR_TEXTURE_ANIMATION_UV` material (`params + 0x70 != 0`, MAYA rect mode).
pub const FLAG_UV_MODE: u8 = 1;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"CTXA";

/// Game memory, read-only: false when `at` is not mapped for `out`.
type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn u16_at(read: Read, at: u32) -> Option<u16> {
    let mut b = [0; 2];
    read(at, &mut b).then(|| u16::from_le_bytes(b))
}

fn u8_at(read: Read, at: u32) -> Option<u8> {
    let mut b = [0; 1];
    read(at, &mut b).then_some(b[0])
}

fn f32_at(read: Read, at: u32) -> Option<f32> {
    u32_at(read, at).map(f32::from_bits)
}

/// `PArray_Data_004d45a0(array)`: inline at `+4` when count is 1, pointer at
/// `+4` when count > 1, 0 when empty.
fn parray_data(read: Read, array: u32) -> Option<(u32, u32)> {
    if array == 0 {
        return None;
    }
    let count = u32_at(read, array)? & MASK;
    let data = match count {
        0 => 0,
        1 => array.wrapping_add(4),
        _ => u32_at(read, array.wrapping_add(4))?,
    };
    Some((count, data))
}

/// Resolves a character render instance's `(mesh, mat)` `PMaterial` parameter
/// buffer `(buf_addr, buf_size)`, checking both mesh and material array bounds.
fn material_param_buffer(read: Read, chr: u32, mesh: u32, mat: u32) -> Option<(u32, u32)> {
    let mesh_count = u32_at(read, chr)? & MASK;
    if mesh >= mesh_count {
        return None;
    }
    let objs = u32_at(read, chr.wrapping_add(4))?;
    if objs == 0 {
        return None;
    }
    let obj = u32_at(read, objs.wrapping_add(mesh.wrapping_mul(4)))?;
    if obj == 0 {
        return None;
    }
    let materials = u32_at(read, obj.wrapping_add(0x10))?;
    let (mat_count, data) = parray_data(read, materials)?;
    if data == 0 || mat >= mat_count {
        return None;
    }
    let material = u32_at(read, data.wrapping_add(mat.wrapping_mul(4)))?;
    if material == 0 {
        return None;
    }
    let buf = u32_at(read, material.wrapping_add(4))?;
    if buf == 0 {
        return None;
    }
    let buf_size = u32_at(read, buf)?;
    Some((buf, buf_size))
}

/// Validates a `PShaderParameterDefinition` (`+8` byte offset, `+0xa & 0x1fff`
/// byte size) against `buf_size` for a read of `need` bytes and returns its
/// offset in `buf`.
fn param_offset(read: Read, param: u32, buf_size: u32, need: u32) -> Option<u32> {
    if param == 0 {
        return None;
    }
    let offset = u32::from(u16_at(read, param.wrapping_add(8))?);
    let size = u32::from(u16_at(read, param.wrapping_add(0xa))? & 0x1fff);
    if offset < 4 || size < need || offset.saturating_add(size) > buf_size {
        return None;
    }
    Some(offset)
}

fn read_param_f32(read: Read, buf: u32, buf_size: u32, param: u32) -> Option<f32> {
    let offset = param_offset(read, param, buf_size, 4)?;
    let v = f32_at(read, buf.wrapping_add(offset))?;
    v.is_finite().then_some(v)
}

fn read_param_vec2(read: Read, buf: u32, buf_size: u32, param: u32) -> Option<(f32, f32)> {
    let offset = param_offset(read, param, buf_size, 8)?;
    let x = f32_at(read, buf.wrapping_add(offset))?;
    let y = f32_at(read, buf.wrapping_add(offset.wrapping_add(4)))?;
    (x.is_finite() && y.is_finite()).then_some((x, y))
}

/// Reads the `PTexture2D*` from a 16-byte sampler record (`+0` kind, `+4` 0,
/// `+8` sampler state, `+12` texture pointer) written by
/// `Render_SurfaceFormat_0066e4f0`.
fn read_param_texture(read: Read, buf: u32, buf_size: u32, param: u32) -> Option<u32> {
    let offset = param_offset(read, param, buf_size, 16)?;
    u32_at(read, buf.wrapping_add(offset.wrapping_add(12))).filter(|&p| p != 0)
}

#[derive(Clone, Copy, Default)]
struct Layer {
    tex: u16,
    tx: f32,
    ty: f32,
    sx: f32,
    sy: f32,
}

#[derive(Default)]
struct Scratch {
    active: Vec<(u32, u16)>,
    tex_ptrs: Vec<u32>,
}

/// Reads active character texture animation overlay layers for all active
/// `g_ChrArray` slots into `out` (cleared first):
/// - header: `MAGIC` (`"CTXA"`), `update` (`u32`), `record_count` (`u32`)
/// - per active target record (only targets with >= 1 active layer):
///   `slot` (`u16`), `mesh` (`u16`), `mat` (`u16`), `flags` (`u8`), `layers` (`u8`, 1..=6)
///   followed by `layers` entries of 20 bytes:
///   `tex_idx` (`u16`), `pad` (`u16`), `tx` (`f32`), `ty` (`f32`), `sx` (`f32`), `sy` (`f32`).
///
/// Returns false (with `out` empty) when there are no active layers.
pub fn read_into(read: Read, update: u32, out: &mut Vec<u8>) -> bool {
    let mut scratch = Scratch::default();
    read_into_with_scratch(read, update, out, &mut scratch)
}

#[allow(clippy::too_many_lines)]
fn read_into_with_scratch(read: Read, update: u32, out: &mut Vec<u8>, scratch: &mut Scratch) -> bool {
    out.clear();
    let Some(manager) = u32_at(read, MANAGER).filter(|&m| m != 0) else {
        return false;
    };
    let (Some(chr_base), Some(chr_count)) = (u32_at(read, CHR_ARRAY), u32_at(read, CHR_COUNT))
    else {
        return false;
    };
    if chr_base == 0 || chr_count == 0 {
        return false;
    }
    let set_count = u32_at(read, manager.wrapping_add(SET_COUNT)).unwrap_or(0) & MASK;
    let Some(set_base) = u32_at(read, manager.wrapping_add(SET_BASE)).filter(|&b| b != 0) else {
        return false;
    };
    let inst_count = u32_at(read, manager.wrapping_add(INST_COUNT)).unwrap_or(0) & MASK;
    let Some(inst_base) = u32_at(read, manager.wrapping_add(INST_BASE)).filter(|&b| b != 0) else {
        return false;
    };
    if set_count == 0 || inst_count == 0 {
        return false;
    }

    // Active render-instance -> g_ChrArray slot lookup.
    scratch.active.clear();
    for slot in 0..chr_count.min(MAX_SLOTS) {
        let ch = chr_base.wrapping_add(slot * CHR_SIZE);
        if u8_at(read, ch.wrapping_add(CHR_ACTIVE)).unwrap_or(0) == 0 {
            continue;
        }
        if let Some(inst) = u32_at(read, ch.wrapping_add(CHR_RENDER_INSTANCE)).filter(|&p| p != 0) {
            #[allow(clippy::cast_possible_truncation)] // slot < MAX_SLOTS
            scratch.active.push((inst, slot as u16));
        }
    }
    if scratch.active.is_empty() {
        return false;
    }

    let mut cached_set: Option<u32> = None;
    let mut layers = [Layer::default(); MAX_LAYERS];
    let mut kept = 0u32;

    for k in 0..inst_count.min(MAX_INSTS) {
        let rec = inst_base.wrapping_add(k * INST_SIZE);
        let (Some(set_idx), Some(chr), Some(slots_ptr)) = (
            u32_at(read, rec),
            u32_at(read, rec.wrapping_add(4)),
            u32_at(read, rec.wrapping_add(8)),
        ) else {
            continue;
        };
        if chr == 0 || slots_ptr == 0 || set_idx >= set_count.min(MAX_SETS) {
            continue;
        }
        let Some(&(_, actor_slot)) = scratch.active.iter().find(|&&(inst, _)| inst == chr) else {
            continue;
        };

        if cached_set != Some(set_idx) {
            scratch.tex_ptrs.clear();
            cached_set = Some(set_idx);
            let set = set_base.wrapping_add(set_idx * SET_SIZE);
            let tc = u32_at(read, set).unwrap_or(0) & MASK;
            if let Some(ta) = u32_at(read, set.wrapping_add(4)).filter(|&p| p != 0) {
                for t in 0..tc.min(MAX_TEXTURES) {
                    scratch
                        .tex_ptrs
                        .push(u32_at(read, ta.wrapping_add(t * 4)).unwrap_or(0));
                }
            }
        }
        if scratch.tex_ptrs.is_empty() {
            continue;
        }

        let Some(slot_count) = u32_at(read, slots_ptr).map(|c| c & MASK) else {
            continue;
        };
        let Some(slot_entries) = u32_at(read, slots_ptr.wrapping_add(4)).filter(|&p| p != 0) else {
            continue;
        };
        for s in 0..slot_count.min(MAX_TARGETS) {
            let pair = slot_entries.wrapping_add(s * 8);
            let Some(params) = u32_at(read, pair).filter(|&p| p != 0) else {
                continue;
            };
            let (Some(mat_u), Some(mesh_u)) = (
                u32_at(read, params.wrapping_add(0x74)),
                u32_at(read, params.wrapping_add(0x78)),
            ) else {
                continue;
            };
            #[allow(clippy::cast_possible_wrap)]
            if (mat_u as i32) < 0
                || (mesh_u as i32) < 0
                || mat_u > u32::from(u16::MAX)
                || mesh_u > u32::from(u16::MAX)
            {
                continue;
            }
            let Some((buf, buf_size)) = material_param_buffer(read, chr, mesh_u, mat_u) else {
                continue;
            };

            let uv_mode = u8_at(read, params.wrapping_add(0x70)).unwrap_or(0) != 0;
            let mut layer_count = 0usize;

            // Read the exact 6-layer state from the PMaterial's ShaderParamBuffer, matching
            // PhyreChrLitShader.fx across setAnimatedMaterialsChar, setMaterialUV, and
            // graphicCharacterClearSummonLayers.
            for l in 0..MAX_LAYERS {
                #[allow(clippy::cast_possible_truncation)]
                let off = (l as u32) * 4;
                let Some(weight_param) =
                    u32_at(read, params.wrapping_add(0x20 + off)).filter(|&p| p != 0)
                else {
                    continue;
                };
                let Some(weight) = read_param_f32(read, buf, buf_size, weight_param) else {
                    continue;
                };
                if weight <= 1e-3 {
                    continue;
                }
                let Some(sampler_param) =
                    u32_at(read, params.wrapping_add(0x04 + off)).filter(|&p| p != 0)
                else {
                    continue;
                };
                let Some(tex_ptr) = read_param_texture(read, buf, buf_size, sampler_param) else {
                    continue;
                };
                let Some(tex_idx) = scratch.tex_ptrs.iter().position(|&p| p == tex_ptr) else {
                    continue;
                };

                let game_rect = || {
                    let tp = u32_at(read, params.wrapping_add(0x38 + off)).filter(|&p| p != 0)?;
                    let sp = u32_at(read, params.wrapping_add(0x50 + off)).filter(|&p| p != 0)?;
                    let (tx, ty) = read_param_vec2(read, buf, buf_size, tp)?;
                    let (sx, sy) = read_param_vec2(read, buf, buf_size, sp)?;
                    (sx.abs() > 1e-4 && sy.abs() > 1e-4).then_some((tx, ty, sx, sy))
                };
                let maya_rect = || {
                    if l != 0 {
                        return None;
                    }
                    let tp = u32_at(read, params.wrapping_add(0x68)).filter(|&p| p != 0)?;
                    let sp = u32_at(read, params.wrapping_add(0x6c)).filter(|&p| p != 0)?;
                    let (tx, ty) = read_param_vec2(read, buf, buf_size, tp)?;
                    let (sx, sy) = read_param_vec2(read, buf, buf_size, sp)?;
                    (sx.abs() > 1e-4 && sy.abs() > 1e-4).then_some((tx, ty, sx, sy))
                };
                let rect = if uv_mode {
                    maya_rect().or_else(game_rect)
                } else {
                    game_rect()
                };
                let Some((tx, ty, sx, sy)) = rect else {
                    continue;
                };
                #[allow(clippy::cast_possible_truncation)]
                {
                    layers[layer_count] = Layer {
                        tex: tex_idx as u16,
                        tx,
                        ty,
                        sx,
                        sy,
                    };
                    layer_count += 1;
                }
            }

            if layer_count == 0 {
                continue;
            }
            if kept == 0 {
                out.extend_from_slice(&MAGIC);
                out.extend_from_slice(&update.to_le_bytes());
                out.extend_from_slice(&0u32.to_le_bytes());
            }
            #[allow(clippy::cast_possible_truncation)]
            {
                out.extend_from_slice(&actor_slot.to_le_bytes());
                out.extend_from_slice(&(mesh_u as u16).to_le_bytes());
                out.extend_from_slice(&(mat_u as u16).to_le_bytes());
                out.push(if uv_mode { FLAG_UV_MODE } else { 0 });
                out.push(layer_count as u8);
            }
            for layer in &layers[..layer_count] {
                out.extend_from_slice(&layer.tex.to_le_bytes());
                out.extend_from_slice(&0u16.to_le_bytes());
                out.extend_from_slice(&layer.tx.to_le_bytes());
                out.extend_from_slice(&layer.ty.to_le_bytes());
                out.extend_from_slice(&layer.sx.to_le_bytes());
                out.extend_from_slice(&layer.sy.to_le_bytes());
            }
            kept += 1;
        }
    }

    if kept == 0 {
        out.clear();
        return false;
    }
    out[8..12].copy_from_slice(&kept.to_le_bytes());
    true
}

/// How many updates' character texture animation states are kept.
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
    scratch: Scratch,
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
        read_into_with_scratch(read, update, &mut slot.bytes, &mut self.scratch);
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

/// Copies the character texture animation state as of `update` into `out`.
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

/// Registers the snapshot observer that records active character texture
/// animation layers at each game update boundary while the frontend asks.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        match turn(&WANTED) {
            Turn::Idle => return,
            Turn::Drop => {
                kept().clear();
                return;
            }
            Turn::Read => {}
        }
        let Some(arena) = weak.upgrade() else { return };
        kept().record(&reader(&arena), snap.update);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    struct Memory {
        regions: BTreeMap<u32, Vec<u8>>,
    }

    impl Memory {
        fn new() -> Self {
            Self {
                regions: BTreeMap::new(),
            }
        }

        fn alloc(&mut self, base: u32, size: usize) {
            self.regions.insert(base, vec![0; size]);
        }

        fn put_u32(&mut self, at: u32, v: u32) {
            self.write(at, &v.to_le_bytes());
        }

        fn put_u16(&mut self, at: u32, v: u16) {
            self.write(at, &v.to_le_bytes());
        }

        fn put_u8(&mut self, at: u32, v: u8) {
            self.write(at, &[v]);
        }

        fn put_f32(&mut self, at: u32, v: f32) {
            self.put_u32(at, v.to_bits());
        }

        fn write(&mut self, at: u32, src: &[u8]) {
            for (&base, buf) in &mut self.regions {
                if at >= base {
                    let off = (at - base) as usize;
                    if off + src.len() <= buf.len() {
                        buf[off..off + src.len()].copy_from_slice(src);
                        return;
                    }
                }
            }
            panic!("unmapped write at {at:#x}");
        }

        fn read(&self, at: u32, out: &mut [u8]) -> bool {
            for (&base, buf) in &self.regions {
                if at >= base {
                    let off = (at - base) as usize;
                    if off + out.len() <= buf.len() {
                        out.copy_from_slice(&buf[off..off + out.len()]);
                        return true;
                    }
                }
            }
            false
        }
    }

    /// Minimal fixture with 1 character slot, 1 texture set (11 textures), 1 mesh/material
    /// with a `ShaderParamBuffer` and parameter descriptors for all 6 layers + MAYA params.
    struct Fixture {
        m: Memory,
        params: u32,
        pbuf: u32,
        chr_inst: u32,
        next_desc: u32,
        next_pbuf_off: u16,
    }

    impl Fixture {
        fn new(slot: u32, mesh: u32, mat: u32, uv_mode: bool) -> Self {
            let mut m = Memory::new();
            m.alloc(MANAGER, 16);
            m.alloc(CHR_COUNT, 16);
            let mgr = 0x1000_0000;
            let sets = 0x1000_1000;
            let tex_ptrs = 0x1000_1200;
            let insts = 0x1000_2000;
            let slots_arr = 0x1000_2200;
            let slots_entries = 0x1000_2400;
            let params = 0x1000_3000;
            let target = 0x1000_3200;
            let descs = 0x1000_4000;
            let chrs = 0x2000_0000;
            let chr_inst = 0x3000_0000;
            let objs = 0x3000_1000;
            let obj0 = 0x3000_1200;
            let mat_arr = 0x3000_1400;
            let mat_ptrs = 0x3000_1600;
            let mat_obj = 0x3000_1800;
            let pbuf = 0x3000_2000;
            for (base, sz) in [
                (mgr, 0x200),
                (sets, 0x200),
                (tex_ptrs, 0x200),
                (insts, 0x200),
                (slots_arr, 0x200),
                (slots_entries, 0x200),
                (params, 0x200),
                (target, 0x200),
                (descs, 0x1000),
                (chr_inst, 0x200),
                (objs, 0x200),
                (obj0, 0x200),
                (mat_arr, 0x200),
                (mat_ptrs, 0x200),
                (mat_obj, 0x200),
                (pbuf, 0x400),
            ] {
                m.alloc(base, sz);
            }
            m.alloc(chrs, (CHR_SIZE * (slot + 2)) as usize);

            m.put_u32(CHR_COUNT, slot + 2);
            m.put_u32(CHR_ARRAY, chrs);
            let ch = chrs + slot * CHR_SIZE;
            m.put_u8(ch + CHR_ACTIVE, 1);
            m.put_u32(ch + CHR_RENDER_INSTANCE, chr_inst);

            m.put_u32(MANAGER, mgr);
            m.put_u32(mgr + SET_COUNT, 1 | 0x8000_0000);
            m.put_u32(mgr + SET_BASE, sets);
            m.put_u32(mgr + INST_COUNT, 1);
            m.put_u32(mgr + INST_BASE, insts);

            m.put_u32(sets, 11 | 0x8000_0000);
            m.put_u32(sets + 4, tex_ptrs);
            for t in 0..11u32 {
                m.put_u32(tex_ptrs + 4 * t, Self::tex_ptr(t));
            }

            m.put_u32(insts, 0);
            m.put_u32(insts + 4, chr_inst);
            m.put_u32(insts + 8, slots_arr);

            m.put_u32(slots_arr, 1);
            m.put_u32(slots_arr + 4, slots_entries);
            m.put_u32(slots_entries, params);
            m.put_u32(slots_entries + 4, target);

            m.put_u8(params + 0x70, u8::from(uv_mode));
            m.put_u8(params + 0x71, 1);
            m.put_u32(params + 0x74, mat);
            m.put_u32(params + 0x78, mesh);

            m.put_u32(chr_inst, mesh + 1);
            m.put_u32(chr_inst + 4, objs);
            m.put_u32(objs + mesh * 4, obj0);
            m.put_u32(obj0 + 0x10, mat_arr);
            m.put_u32(mat_arr, mat + 2);
            m.put_u32(mat_arr + 4, mat_ptrs);
            m.put_u32(mat_ptrs + mat * 4, mat_obj);
            m.put_u32(mat_obj + 4, pbuf);
            m.put_u32(pbuf, 0x400);

            Self {
                m,
                params,
                pbuf,
                chr_inst,
                next_desc: descs,
                next_pbuf_off: 0x10,
            }
        }

        const fn tex_ptr(idx: u32) -> u32 {
            0x4000_0000 + idx * 0x100
        }

        fn alloc_param(&mut self, size: u16) -> (u32, u32) {
            let desc = self.next_desc;
            self.next_desc += 0x20;
            let off = self.next_pbuf_off;
            self.next_pbuf_off += size;
            self.m.put_u16(desc + 8, off);
            self.m.put_u16(desc + 0xa, size);
            (desc, self.pbuf + u32::from(off))
        }

        fn set_game_layer(&mut self, l: u32, weight: f32, tex: u32, rect: [f32; 4]) {
            let (wd, w_at) = self.alloc_param(4);
            self.m.put_u32(self.params + 0x20 + 4 * l, wd);
            self.m.put_f32(w_at, weight);

            let (sd, s_at) = self.alloc_param(16);
            self.m.put_u32(self.params + 0x04 + 4 * l, sd);
            self.m.put_u32(s_at, 0x42);
            self.m.put_u32(s_at + 12, tex);

            let (td, t_at) = self.alloc_param(8);
            self.m.put_u32(self.params + 0x38 + 4 * l, td);
            self.m.put_f32(t_at, rect[0]);
            self.m.put_f32(t_at + 4, rect[1]);

            let (scd, sc_at) = self.alloc_param(8);
            self.m.put_u32(self.params + 0x50 + 4 * l, scd);
            self.m.put_f32(sc_at, rect[2]);
            self.m.put_f32(sc_at + 4, rect[3]);
        }

        fn set_maya_layer0(&mut self, weight: f32, tex: u32, rect: [f32; 4]) {
            let (wd, w_at) = self.alloc_param(4);
            self.m.put_u32(self.params + 0x20, wd);
            self.m.put_f32(w_at, weight);

            let (sd, s_at) = self.alloc_param(16);
            self.m.put_u32(self.params + 0x04, sd);
            self.m.put_u32(s_at, 0x42);
            self.m.put_u32(s_at + 12, tex);

            let (td, t_at) = self.alloc_param(8);
            self.m.put_u32(self.params + 0x68, td);
            self.m.put_f32(t_at, rect[0]);
            self.m.put_f32(t_at + 4, rect[1]);

            let (scd, sc_at) = self.alloc_param(8);
            self.m.put_u32(self.params + 0x6c, scd);
            self.m.put_f32(sc_at, rect[2]);
            self.m.put_f32(sc_at + 4, rect[3]);
        }
    }

    #[test]
    fn reads_multi_layer_overlay_in_oldest_to_newest_order() {
        let mut f = Fixture::new(8, 0, 3, false);
        // Layer 0 = tex 6 (crying brow), layer 1 = off (weight 0), layer 2 = tex 9 (crying eye),
        // layer 3 = dummy shadow map (unknown ptr -> skipped).
        f.set_game_layer(0, 1.0, Fixture::tex_ptr(6), [0.0, 0.0, 0.25, 0.5]);
        f.set_game_layer(1, 0.0, Fixture::tex_ptr(1), [0.0, 0.0, 0.25, 0.5]);
        f.set_game_layer(2, 1.0, Fixture::tex_ptr(9), [0.125, 0.25, 0.25, 0.25]);
        f.set_game_layer(3, 1.0, 0xDEAD_BEEF, [0.0, 0.0, 0.25, 0.5]);

        let mut out = Vec::new();
        assert!(read_into(&|at, buf| f.m.read(at, buf), 4923, &mut out));
        assert_eq!(&out[0..4], b"CTXA");
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 4923);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 1);
        assert_eq!(u16::from_le_bytes(out[12..14].try_into().unwrap()), 8); // slot
        assert_eq!(u16::from_le_bytes(out[14..16].try_into().unwrap()), 0); // mesh
        assert_eq!(u16::from_le_bytes(out[16..18].try_into().unwrap()), 3); // mat
        assert_eq!(out[18], 0); // GAME overlay flags
        assert_eq!(out[19], 2); // 2 active layers
        // layer 0 = older (tex 6)
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 6);
        assert_eq!(f32::from_le_bytes(out[32..36].try_into().unwrap()), 0.25);
        // layer 1 = newer (tex 9)
        assert_eq!(u16::from_le_bytes(out[40..42].try_into().unwrap()), 9);
        assert_eq!(f32::from_le_bytes(out[44..48].try_into().unwrap()), 0.125);
    }

    #[test]
    fn reads_set_material_uv_two_layer_scroll_even_with_empty_target() {
        // Mirrors TextureAnimationManager_setMaterialUV_006b33c0: writes layer 0 (u', v')
        // and layer 1 (u', v' - 1.0) at scale (1.02, 1.02) directly to ShaderParamBuffer
        // without populating target's history vector.
        let mut f = Fixture::new(0, 0, 2, false);
        f.set_game_layer(0, 1.0, Fixture::tex_ptr(1), [0.35, 0.72, 1.02, 1.02]);
        f.set_game_layer(1, 1.0, Fixture::tex_ptr(1), [0.35, -0.28, 1.02, 1.02]);

        let mut out = Vec::new();
        assert!(read_into(&|at, buf| f.m.read(at, buf), 99, &mut out));
        assert_eq!(out[18], 0);
        assert_eq!(out[19], 2);
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 1);
        assert!((f32::from_le_bytes(out[24..28].try_into().unwrap()) - 0.35).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[28..32].try_into().unwrap()) - 0.72).abs() < 1e-6);
        assert_eq!(u16::from_le_bytes(out[40..42].try_into().unwrap()), 1);
        assert!((f32::from_le_bytes(out[48..52].try_into().unwrap()) - (-0.28)).abs() < 1e-6);
    }

    #[test]
    fn reads_maya_uv_mode_and_omits_when_rects_or_weights_absent() {
        // PCs c001/c002/c003/c005/c006/c007: CHR_TEXTURE_ANIMATION_UV uses baked
        // AnimTranslate_MAYA / AnimScale_MAYA (params +0x68 / +0x6c) on layer 0 only.
        let mut f = Fixture::new(0, 0, 2, true);
        f.set_maya_layer0(1.0, Fixture::tex_ptr(1), [0.004, 0.535, 0.133, 0.172]);

        let mut out = Vec::new();
        assert!(read_into(&|at, buf| f.m.read(at, buf), 100, &mut out));
        assert_eq!(out[18], FLAG_UV_MODE);
        assert_eq!(out[19], 1);
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 1);
        assert!((f32::from_le_bytes(out[24..28].try_into().unwrap()) - 0.004).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[28..32].try_into().unwrap()) - 0.535).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[32..36].try_into().unwrap()) - 0.133).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[36..40].try_into().unwrap()) - 0.172).abs() < 1e-6);

        // graphicCharacterClearSummonLayers zeroes layer1 -> target disappears cleanly.
        f.set_maya_layer0(0.0, Fixture::tex_ptr(1), [0.004, 0.535, 0.133, 0.172]);
        assert!(!read_into(&|at, buf| f.m.read(at, buf), 101, &mut out));
        assert!(out.is_empty());

        // Missing MAYA & GAME rect descriptors -> omit target instead of smearing full UV.
        f.set_maya_layer0(1.0, Fixture::tex_ptr(1), [0.004, 0.535, 0.133, 0.172]);
        f.m.put_u32(f.params + 0x68, 0);
        f.m.put_u32(f.params + 0x6c, 0);
        assert!(!read_into(&|at, buf| f.m.read(at, buf), 102, &mut out));
        assert!(out.is_empty());
    }

    #[test]
    fn enforces_mesh_bounds_and_ring_buffer_update_lookup() {
        let mut f = Fixture::new(2, 0, 1, false);
        f.set_game_layer(0, 1.0, Fixture::tex_ptr(4), [0.1, 0.2, 0.3, 0.4]);

        // Out-of-bounds mesh index must be rejected cleanly without out-of-range reads.
        f.m.put_u32(f.chr_inst, 0); // 0 meshes
        let mut out = Vec::new();
        assert!(!read_into(&|at, buf| f.m.read(at, buf), 1, &mut out));
        assert!(out.is_empty());

        // Restore valid mesh count and test Kept ring buffer across 4+ updates (x1..x4 speed).
        f.m.put_u32(f.chr_inst, 1);
        let mut kept = Kept::default();
        for u in 10..16u32 {
            f.set_game_layer(0, 1.0, Fixture::tex_ptr(u % 11), [0.1, 0.2, 0.3, 0.4]);
            kept.record(&|at, buf| f.m.read(at, buf), u);
        }
        // Kept holds 12..=15.
        assert!(kept.copy_into(Some(14), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 14);
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 3); // 14 % 11

        assert!(kept.copy_into(None, &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 15);

        // Older than ring buffer falls back to oldest kept (12).
        assert!(kept.copy_into(Some(5), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 12);

        // Update counter moving backwards (new game / reload) clears stale history.
        f.set_game_layer(0, 1.0, Fixture::tex_ptr(2), [0.1, 0.2, 0.3, 0.4]);
        kept.record(&|at, buf| f.m.read(at, buf), 2);
        assert!(kept.copy_into(Some(15), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 2);
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 2);

        // Turn state machine: Idle -> Read -> Drop -> Idle.
        let wanted = AtomicU32::new(0);
        assert_eq!(turn(&wanted), Turn::Idle);
        wanted.store(2, Ordering::Release);
        assert_eq!(turn(&wanted), Turn::Read);
        assert_eq!(turn(&wanted), Turn::Drop);
        assert_eq!(turn(&wanted), Turn::Idle);
    }
}
