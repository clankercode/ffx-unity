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
//!   `+8` pointer to `PArray` of 8-byte `(params*, target*)` slots).
//!
//! Each `Mat_CTA` target slot holds up to 6 active overlay layers (or a single
//! scrolling UV layer when `params + 0x70 != 0`), updated by the game's own
//! `chr_texanim` (`TexAnim_SetMaterialsChar_0077fbf0` ->
//! `TextureAnimationManager_setAnimatedMaterialsChar` -> `update_target`
//! `0x006b3660`, and `TextureAnimationManager_setMaterialUV_006b33c0`).
//!
//! Read-only snapshot observer at each update boundary, stored in a 4-update
//! ring buffer so any drawn update (at ×1, ×2, ×4, or higher speed) gets its
//! exact layer state.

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
const MAX_ENTRIES: i32 = 64;
const MASK: u32 = 0x7fff_ffff;

/// Target record flag: `CHR_TEXTURE_ANIMATION_UV` scrolling-UV mode (`params + 0x70 != 0`).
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

/// Reads two floats `(x, y)` from a `PMaterial`'s `ShaderParamBuffer` using a
/// parameter descriptor (`param + 8` byte offset, `param + 0xa` size & 0x1fff).
fn read_param_vec2(read: Read, chr: u32, mesh: u32, mat: u32, param: u32) -> Option<(f32, f32)> {
    if param == 0 {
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
    let textures = u32_at(read, obj.wrapping_add(0x10))?;
    let (n, data) = parray_data(read, textures)?;
    if data == 0 || mat >= n {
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
    let offset = u32::from(u16_at(read, param.wrapping_add(8))?);
    if offset < 4 || offset.saturating_add(8) > buf_size {
        return None;
    }
    let x = f32_at(read, buf.wrapping_add(offset))?;
    let y = f32_at(read, buf.wrapping_add(offset.wrapping_add(4)))?;
    (x.is_finite() && y.is_finite()).then_some((x, y))
}

#[derive(Clone, Copy)]
struct Layer {
    tex: u16,
    tx: f32,
    ty: f32,
    sx: f32,
    sy: f32,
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
#[allow(clippy::too_many_lines)]
pub fn read_into(read: Read, update: u32, out: &mut Vec<u8>) -> bool {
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
    let mut active: Vec<(u32, u16)> = Vec::new();
    for slot in 0..chr_count.min(MAX_SLOTS) {
        let ch = chr_base.wrapping_add(slot * CHR_SIZE);
        if u8_at(read, ch.wrapping_add(CHR_ACTIVE)).unwrap_or(0) == 0 {
            continue;
        }
        if let Some(inst) = u32_at(read, ch.wrapping_add(CHR_RENDER_INSTANCE)).filter(|&p| p != 0) {
            #[allow(clippy::cast_possible_truncation)] // slot < MAX_SLOTS
            active.push((inst, slot as u16));
        }
    }
    if active.is_empty() {
        return false;
    }

    let mut tex_ptrs: Vec<u32> = Vec::new();
    let mut cached_set: Option<u32> = None;
    let mut layers: Vec<Layer> = Vec::with_capacity(6);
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
        let Some(&(_, actor_slot)) = active.iter().find(|&&(inst, _)| inst == chr) else {
            continue;
        };

        if cached_set != Some(set_idx) {
            tex_ptrs.clear();
            cached_set = Some(set_idx);
            let set = set_base.wrapping_add(set_idx * SET_SIZE);
            let tc = u32_at(read, set).unwrap_or(0) & MASK;
            if let Some(ta) = u32_at(read, set.wrapping_add(4)).filter(|&p| p != 0) {
                for t in 0..tc.min(MAX_TEXTURES) {
                    tex_ptrs.push(u32_at(read, ta.wrapping_add(t * 4)).unwrap_or(0));
                }
            }
        }
        if tex_ptrs.is_empty() {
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
            let (Some(params), Some(target)) =
                (u32_at(read, pair), u32_at(read, pair.wrapping_add(4)))
            else {
                continue;
            };
            if params == 0 || target == 0 {
                continue;
            }
            let (Some(mat_u), Some(mesh_u)) = (
                u32_at(read, params.wrapping_add(0x74)),
                u32_at(read, params.wrapping_add(0x78)),
            ) else {
                continue;
            };
            #[allow(clippy::cast_possible_wrap)]
            if (mat_u as i32) < 0 || (mesh_u as i32) < 0 || mat_u > u32::from(u16::MAX) || mesh_u > u32::from(u16::MAX) {
                continue;
            }
            let (Some(begin), Some(end), Some(entries_end)) = (
                u32_at(read, target),
                u32_at(read, target.wrapping_add(8)),
                u32_at(read, target.wrapping_add(0xc)),
            ) else {
                continue;
            };
            if entries_end == 0 {
                continue;
            }
            #[allow(clippy::cast_possible_wrap)]
            let n = (end.wrapping_sub(begin) as i32) >> 2;
            if n <= 0 || n > MAX_ENTRIES {
                continue;
            }

            let uv_mode = u8_at(read, params.wrapping_add(0x70)).unwrap_or(0) != 0;
            let wide = u8_at(read, params.wrapping_add(0x71)).unwrap_or(0) != 0;
            layers.clear();

            if uv_mode {
                let entry = entries_end.wrapping_sub(0x14);
                let Some(found) = u32_at(read, entry).filter(|&p| p != 0) else {
                    continue;
                };
                let Some(tex_idx) = tex_ptrs.iter().position(|&p| p == found) else {
                    continue;
                };
                // CHR_TEXTURE_ANIMATION_UV materials use either AnimTranslate_GAME / AnimScale_GAME
                // (params +0x38 / +0x50, written by TextureAnimationManager_setMaterialUV_006b33c0)
                // or baked Maya eye-rect params AnimTranslate_MAYA / AnimScale_MAYA (params +0x68 / +0x6c,
                // used by PCs c001/c002/c003/c005/c006/c007). Never fall back to full-UV (0,0)/(1,1):
                // that would smear an eye patch across the whole face.
                let game_rect = (|| {
                    let tp = u32_at(read, params.wrapping_add(0x38)).filter(|&p| p != 0)?;
                    let sp = u32_at(read, params.wrapping_add(0x50)).filter(|&p| p != 0)?;
                    let (tx, ty) = read_param_vec2(read, chr, mesh_u, mat_u, tp)?;
                    let (sx, sy) = read_param_vec2(read, chr, mesh_u, mat_u, sp)?;
                    (sx.abs() > 1e-4 && sy.abs() > 1e-4).then_some((tx, ty, sx, sy))
                })();
                let maya_rect = || {
                    let tp = u32_at(read, params.wrapping_add(0x68)).filter(|&p| p != 0)?;
                    let sp = u32_at(read, params.wrapping_add(0x6c)).filter(|&p| p != 0)?;
                    let (tx, ty) = read_param_vec2(read, chr, mesh_u, mat_u, tp)?;
                    let (sx, sy) = read_param_vec2(read, chr, mesh_u, mat_u, sp)?;
                    (sx.abs() > 1e-4 && sy.abs() > 1e-4).then_some((tx, ty, sx, sy))
                };
                let Some((tx, ty, sx, sy)) = game_rect.or_else(maya_rect) else {
                    continue;
                };
                #[allow(clippy::cast_possible_truncation)]
                layers.push(Layer {
                    tex: tex_idx as u16,
                    tx,
                    ty,
                    sx,
                    sy,
                });
            } else {
                // Exact mirror of TextureAnimation_updateTarget_006b3660 (ffx-prender/src/h3_glue43.rs).
                let flag: i32 = if wide { 3 } else { 0 };
                let caps = [flag + 2, flag + 1, flag, 2, 1, 0];
                let max_layers = if wide { 6 } else { 3 };
                for (l, &cap) in caps.iter().take(max_layers).enumerate() {
                    #[allow(clippy::cast_possible_truncation, clippy::cast_possible_wrap)]
                    let l_i = l as i32;
                    if n < l_i + 1 {
                        break;
                    }
                    let back = n - (l_i + 1);
                    let idx = back.min(cap);
                    #[allow(clippy::cast_sign_loss)]
                    let entry = entries_end.wrapping_sub((idx as u32 + 1).wrapping_mul(0x14));
                    let (Some(found), Some(tx), Some(ty), Some(sx), Some(sy)) = (
                        u32_at(read, entry),
                        f32_at(read, entry.wrapping_add(4)),
                        f32_at(read, entry.wrapping_add(8)),
                        f32_at(read, entry.wrapping_add(12)),
                        f32_at(read, entry.wrapping_add(16)),
                    ) else {
                        continue;
                    };
                    if found == 0
                        || !tx.is_finite()
                        || !ty.is_finite()
                        || !sx.is_finite()
                        || !sy.is_finite()
                        || sx.abs() <= 1e-4
                        || sy.abs() <= 1e-4
                    {
                        continue;
                    }
                    let Some(tex_idx) = tex_ptrs.iter().position(|&p| p == found) else {
                        continue;
                    };
                    #[allow(clippy::cast_possible_truncation)]
                    layers.push(Layer {
                        tex: tex_idx as u16,
                        tx,
                        ty,
                        sx,
                        sy,
                    });
                }
            }

            if layers.is_empty() {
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
                out.push(layers.len() as u8);
            }
            for layer in &layers {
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

    #[test]
    fn reads_multi_layer_overlay_in_oldest_to_newest_order() {
        let mut m = Memory::new();
        m.alloc(MANAGER, 16);
        m.alloc(CHR_COUNT, 16);
        let mgr = 0x1000_0000;
        let sets = 0x1000_1000;
        let tex_ptrs = 0x1000_1200;
        let insts = 0x1000_2000;
        let slots_arr = 0x1000_2200;
        let slots_entries = 0x1000_2300;
        let params = 0x1000_3000;
        let target = 0x1000_3200;
        let ids = 0x1000_3400;
        let entries = 0x1000_3600;
        let chrs = 0x2000_0000;
        let chr_inst = 0x3000_0000;
        for base in [
            mgr,
            sets,
            tex_ptrs,
            insts,
            slots_arr,
            slots_entries,
            params,
            target,
            ids,
            entries,
        ] {
            m.alloc(base, 0x200);
        }
        m.alloc(chrs, (CHR_SIZE * 10) as usize);

        // Cid in slot 8
        m.put_u32(CHR_COUNT, 10);
        m.put_u32(CHR_ARRAY, chrs);
        let cid = chrs + 8 * CHR_SIZE;
        m.put_u8(cid + CHR_ACTIVE, 1);
        m.put_u32(cid + CHR_RENDER_INSTANCE, chr_inst);

        // Manager with 1 set (11 textures) and 1 instance (Cid)
        m.put_u32(MANAGER, mgr);
        m.put_u32(mgr + SET_COUNT, 1 | 0x8000_0000);
        m.put_u32(mgr + SET_BASE, sets);
        m.put_u32(mgr + INST_COUNT, 1);
        m.put_u32(mgr + INST_BASE, insts);

        m.put_u32(sets, 11 | 0x8000_0000);
        m.put_u32(sets + 4, tex_ptrs);
        for t in 0..11u32 {
            m.put_u32(tex_ptrs + 4 * t, 0x4000_0000 + t * 0x100);
        }

        m.put_u32(insts, 0);
        m.put_u32(insts + 4, chr_inst);
        m.put_u32(insts + 8, slots_arr);

        // PArray<Pair> of 1 slot (always out-of-line pointer at +4, matching h3_glue43.rs:532-538)
        m.put_u32(slots_arr, 1);
        m.put_u32(slots_arr + 4, slots_entries);
        m.put_u32(slots_entries, params);
        m.put_u32(slots_entries + 4, target);

        m.put_u8(params + 0x70, 0); // overlay mode
        m.put_u8(params + 0x71, 1); // wide (up to 6 layers)
        m.put_u32(params + 0x74, 3); // mat 3
        m.put_u32(params + 0x78, 0); // mesh 0

        // 2 active layers: oldest = tex 6 (crying brow), newest = tex 9 (crying eye)
        m.put_u32(target, ids);
        m.put_u32(target + 8, ids + 8);
        m.put_u32(target + 0xc, entries + 0x28);
        // entry 0 (older)
        m.put_u32(entries, 0x4000_0000 + 6 * 0x100);
        m.put_f32(entries + 4, 0.0);
        m.put_f32(entries + 8, 0.0);
        m.put_f32(entries + 12, 0.25);
        m.put_f32(entries + 16, 0.5);
        // entry 1 (newer)
        m.put_u32(entries + 0x14, 0x4000_0000 + 9 * 0x100);
        m.put_f32(entries + 0x18, 0.125);
        m.put_f32(entries + 0x1c, 0.25);
        m.put_f32(entries + 0x20, 0.25);
        m.put_f32(entries + 0x24, 0.25);

        let read = |at: u32, out: &mut [u8]| m.read(at, out);
        let mut out = Vec::new();
        assert!(read_into(&read, 4923, &mut out));
        assert_eq!(&out[0..4], b"CTXA");
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 4923);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 1);
        assert_eq!(u16::from_le_bytes(out[12..14].try_into().unwrap()), 8); // slot
        assert_eq!(u16::from_le_bytes(out[14..16].try_into().unwrap()), 0); // mesh
        assert_eq!(u16::from_le_bytes(out[16..18].try_into().unwrap()), 3); // mat
        assert_eq!(out[18], 0); // overlay flags
        assert_eq!(out[19], 2); // 2 layers
        // layer 0 = older (tex 6)
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 6);
        assert_eq!(f32::from_le_bytes(out[32..36].try_into().unwrap()), 0.25);
        // layer 1 = newer (tex 9)
        assert_eq!(u16::from_le_bytes(out[40..42].try_into().unwrap()), 9);
        assert_eq!(f32::from_le_bytes(out[44..48].try_into().unwrap()), 0.125);
    }

    #[test]
    fn reads_uv_scroll_mode_from_shader_param_buffer() {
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
        let ids = 0x1000_3400;
        let entries = 0x1000_3600;
        let chrs = 0x2000_0000;
        let chr_inst = 0x3000_0000;
        let objs = 0x3000_1000;
        let obj0 = 0x3000_1200;
        let mat_arr = 0x3000_1400;
        let mat_ptrs = 0x3000_1600;
        let mat2 = 0x3000_1800;
        let pbuf = 0x3000_2000;
        let t_param = 0x3000_2400;
        let s_param = 0x3000_2600;
        for base in [
            mgr,
            sets,
            tex_ptrs,
            insts,
            slots_arr,
            slots_entries,
            params,
            target,
            ids,
            entries,
            chr_inst,
            objs,
            obj0,
            mat_arr,
            mat_ptrs,
            mat2,
            pbuf,
            t_param,
            s_param,
        ] {
            m.alloc(base, 0x200);
        }
        m.alloc(chrs, (CHR_SIZE * 2) as usize);

        m.put_u32(CHR_COUNT, 2);
        m.put_u32(CHR_ARRAY, chrs);
        m.put_u8(chrs + CHR_ACTIVE, 1);
        m.put_u32(chrs + CHR_RENDER_INSTANCE, chr_inst);

        m.put_u32(MANAGER, mgr);
        m.put_u32(mgr + SET_COUNT, 1);
        m.put_u32(mgr + SET_BASE, sets);
        m.put_u32(mgr + INST_COUNT, 1);
        m.put_u32(mgr + INST_BASE, insts);

        m.put_u32(sets, 2);
        m.put_u32(sets + 4, tex_ptrs);
        m.put_u32(tex_ptrs, 0x4000_0000);
        m.put_u32(tex_ptrs + 4, 0x4000_0100);

        m.put_u32(insts, 0);
        m.put_u32(insts + 4, chr_inst);
        m.put_u32(insts + 8, slots_arr);

        // PArray count = 2 (out-of-line pointer at +4)
        m.put_u32(slots_arr, 2 | 0x8000_0000);
        m.put_u32(slots_arr + 4, slots_entries);
        m.put_u32(slots_entries, params);
        m.put_u32(slots_entries + 4, target);

        m.put_u32(params + 0x38, t_param);
        m.put_u32(params + 0x50, s_param);
        m.put_u8(params + 0x70, 1); // UV mode
        m.put_u32(params + 0x74, 2); // mat 2
        m.put_u32(params + 0x78, 0); // mesh 0

        m.put_u32(chr_inst + 4, objs);
        m.put_u32(objs, obj0);
        m.put_u32(obj0 + 0x10, mat_arr);
        m.put_u32(mat_arr, 3);
        m.put_u32(mat_arr + 4, mat_ptrs);
        m.put_u32(mat_ptrs + 8, mat2);
        m.put_u32(mat2 + 4, pbuf);
        m.put_u32(pbuf, 0x80);
        m.put_u16(t_param + 8, 0x20);
        m.put_u16(s_param + 8, 0x28);
        m.put_f32(pbuf + 0x20, 0.35);
        m.put_f32(pbuf + 0x24, 0.72);
        m.put_f32(pbuf + 0x28, 1.02);
        m.put_f32(pbuf + 0x2c, 1.02);

        m.put_u32(target, ids);
        m.put_u32(target + 8, ids + 4);
        m.put_u32(target + 0xc, entries + 0x14);
        m.put_u32(entries, 0x4000_0100); // tex 1

        let mut out = Vec::new();
        assert!(read_into(&|at, buf| m.read(at, buf), 99, &mut out));
        assert_eq!(out[18], FLAG_UV_MODE);
        assert_eq!(out[19], 1);
        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 1);
        assert_eq!(f32::from_le_bytes(out[24..28].try_into().unwrap()), 0.35);
        assert_eq!(f32::from_le_bytes(out[28..32].try_into().unwrap()), 0.72);

        // When GAME params (+0x38/+0x50) are null, fall back to MAYA params (+0x68/+0x6c),
        // matching PCs like c001/c006 whose eye rect is baked in AnimTranslate_MAYA/AnimScale_MAYA.
        m.put_u32(params + 0x38, 0);
        m.put_u32(params + 0x50, 0);
        m.put_u32(params + 0x68, t_param);
        m.put_u32(params + 0x6c, s_param);
        m.put_f32(pbuf + 0x20, 0.004);
        m.put_f32(pbuf + 0x24, 0.535);
        m.put_f32(pbuf + 0x28, 0.133);
        m.put_f32(pbuf + 0x2c, 0.172);
        assert!(read_into(&|at, buf| m.read(at, buf), 100, &mut out));
        assert!((f32::from_le_bytes(out[24..28].try_into().unwrap()) - 0.004).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[28..32].try_into().unwrap()) - 0.535).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[32..36].try_into().unwrap()) - 0.133).abs() < 1e-6);
        assert!((f32::from_le_bytes(out[36..40].try_into().unwrap()) - 0.172).abs() < 1e-6);

        // When neither GAME nor MAYA params exist, omit the target instead of smearing full UV.
        m.put_u32(params + 0x68, 0);
        m.put_u32(params + 0x6c, 0);
        assert!(!read_into(&|at, buf| m.read(at, buf), 101, &mut out));
        assert!(out.is_empty());
    }
}
