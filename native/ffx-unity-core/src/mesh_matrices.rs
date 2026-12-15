// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B419, mimic-look).

//! Per-frame extra character mesh instances pushed through `graphicAddMeshMatrix`
//! (`0x00639170`) and drawn by `PhyreScene_DrawMeshMatrices` (`0x0066b360`), plus
//! the active off-world character slots (`ClassCharacter +0x20 != 0`, placed in
//! PhyreScene cluster `+0x1234` instead of the normal world cluster `+0x11e4`).
//!
//! Omega Ruins Mimics (`m251`, `m252`, `m253`, `m256`) carry a 115-204 bone
//! monster skeleton and 24 rigid chest/metal parts (`MeshNode0..23`) whose base
//! elements are static tail bones. `graphicCharacterLoad` sets `character +0x20 = 1`
//! for them (putting their base meshes in the off-world cluster `+0x1234`), and
//! every frame `opp_mimic` (`0x0080eb50`) poses each floating piece on the
//! animated skeleton and submits it via `graphicAddMeshMatrix(c + 0x830, prod, id)`.
//! Certain battle weapon-swing effects (`magic_0555`, `magic_0544`) also push
//! extra character/weapon draws through `graphicAddMeshMatrix(inst, M, -1)`.
//!
//! Both hooks (`graphicAddMeshMatrix` and `graphicSceneClearList_0063dac0`) are
//! strictly read-only observers on the game's main thread that forward straight
//! to `next.call`.

use std::cell::RefCell;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// `graphicAddMeshMatrix(list, matrix, id)` (cdecl).
pub const ADD_MESH_MATRIX: u32 = 0x0063_9170;
/// `graphicSceneClearList_0063dac0()` (cdecl): clears `scene + 0x10d84`.
pub const CLEAR_MESH_LIST: u32 = 0x0063_dac0;

/// `g_ChrArray`: the first `Ch` record (`ffx-state/src/read.rs`).
const CHR_ARRAY: u32 = 0x023c_44e4;
/// `g_ChrCount`: how many records the array holds.
const CHR_COUNT: u32 = 0x023c_44e0;
const MAX_SLOTS: u32 = 256;
/// A `Ch` record's size and fields (`ffx-chara/src/layout.rs`).
const CHR_SIZE: u32 = 0x880;
const ACTIVE: u32 = 0x002;
const RENDER_INSTANCE: u32 = 0x830;
/// `list + 0x10` holds the `ClassCharacter*` (`h3_glue50.rs:83`).
const LIST_CHARACTER: u32 = 0x10;
/// `character + 0x20` is non-zero when `graphicCharacterLoad` put the character
/// in the off-world cluster `+0x1234` (`h3_glue14.rs:732`, `h3_glue50.rs:91`).
const CHARACTER_OFF_WORLD: u32 = 0x20;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"MMTX";

/// Maximum `graphicAddMeshMatrix` calls kept per update.
const MAX_PENDING: usize = 512;

/// Game memory, read-only: false when `at` is not mapped for `out`.
type Read<'a> = &'a dyn Fn(u32, &mut [u8]) -> bool;

fn u32_at(read: Read, at: u32) -> Option<u32> {
    let mut b = [0; 4];
    read(at, &mut b).then(|| u32::from_le_bytes(b))
}

fn u8_at(read: Read, at: u32) -> Option<u8> {
    let mut b = [0; 1];
    read(at, &mut b).then_some(b[0])
}

fn matrix_at(read: Read, at: u32) -> Option<[f32; 16]> {
    let mut b = [0u8; 64];
    if !read(at, &mut b) {
        return None;
    }
    let mut m = [0.0f32; 16];
    for (i, dst) in m.iter_mut().enumerate() {
        let o = i * 4;
        *dst = f32::from_le_bytes([b[o], b[o + 1], b[o + 2], b[o + 3]]);
    }
    Some(m)
}

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Pending {
    pub instance: u32,
    pub model_id: i16,
    pub matrix: [f32; 16],
}

thread_local! {
    static PENDING: RefCell<Vec<Pending>> = const { RefCell::new(Vec::new()) };
}

fn encode_model_id(raw: u32) -> Option<i16> {
    if raw == u32::MAX {
        Some(-1)
    } else {
        i16::try_from(raw).ok()
    }
}

fn note_pending(list: &mut Vec<Pending>, instance: u32, raw_id: u32, matrix: [f32; 16]) {
    if instance == 0 || list.len() >= MAX_PENDING {
        return;
    }
    let Some(model_id) = encode_model_id(raw_id) else {
        return;
    };
    list.push(Pending {
        instance,
        model_id,
        matrix,
    });
}

/// Hooks `graphicAddMeshMatrix` and `graphicSceneClearList_0063dac0` as
/// read-only observers before boot.
pub fn register(table: &mut Table) {
    assert!(table.chain(ADD_MESH_MATRIX, Link::Rust(on_add_mesh_matrix)));
    assert!(table.chain(CLEAR_MESH_LIST, Link::Rust(on_clear_mesh_list)));
}

fn on_add_mesh_matrix(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let instance = args.stack.first().copied().unwrap_or(0);
        let matrix_ptr = args.stack.get(1).copied().unwrap_or(0);
        let raw_id = args.stack.get(2).copied().unwrap_or(u32::MAX);
        if instance != 0 && matrix_ptr != 0 {
            let read = reader(e.arena());
            if let Some(matrix) = matrix_at(&read, matrix_ptr) {
                PENDING.with_borrow_mut(|p| note_pending(p, instance, raw_id, matrix));
            }
        }
    }
    next.call(e, args)
}

fn on_clear_mesh_list(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        PENDING.with_borrow_mut(Vec::clear);
    }
    next.call(e, args)
}

/// Resolves active off-world character slots and `pending` `graphicAddMeshMatrix`
/// calls into `out` (cleared first):
/// - `MAGIC` (`"MMTX"`), `update` (`u32` LE), `off_world_count` (`u32` LE),
///   `entry_count` (`u32` LE);
/// - `off_world_count` × `u16` LE slots (padded with 2 zero bytes when odd);
/// - `entry_count` × 68-byte records: `slot` (`u16` LE), `model_id` (`i16` LE,
///   `-1` for all models of the actor), and 16 `f32` LE matrix words.
///
/// Returns false (with `out` empty) when there are neither off-world slots nor
/// resolved mesh-matrix draws.
pub fn encode_into(read: Read, update: u32, pending: &[Pending], out: &mut Vec<u8>) -> bool {
    out.clear();
    let (Some(base), Some(count)) = (u32_at(read, CHR_ARRAY), u32_at(read, CHR_COUNT)) else {
        return false;
    };
    if base == 0 {
        return false;
    }

    let mut inst_to_slot: [(u32, u16); MAX_SLOTS as usize] = [(0, 0); MAX_SLOTS as usize];
    let mut inst_count = 0usize;
    let mut off_world: [u16; MAX_SLOTS as usize] = [0; MAX_SLOTS as usize];
    let mut off_world_count = 0usize;

    for slot in 0..count.min(MAX_SLOTS) {
        let at = base.wrapping_add(slot * CHR_SIZE);
        if u8_at(read, at.wrapping_add(ACTIVE)).unwrap_or(0) == 0 {
            continue;
        }
        let Some(inst) = u32_at(read, at.wrapping_add(RENDER_INSTANCE)) else {
            continue;
        };
        if inst == 0 {
            continue;
        }
        #[allow(clippy::cast_possible_truncation)] // slot < MAX_SLOTS <= u16::MAX
        let slot16 = slot as u16;
        inst_to_slot[inst_count] = (inst, slot16);
        inst_count += 1;

        if let Some(character) = u32_at(read, inst.wrapping_add(LIST_CHARACTER))
            && character != 0
            && u32_at(read, character.wrapping_add(CHARACTER_OFF_WORLD)).unwrap_or(0) != 0
        {
            off_world[off_world_count] = slot16;
            off_world_count += 1;
        }
    }

    let mut resolved_count = 0u32;
    let active_insts = &inst_to_slot[..inst_count];
    for p in pending {
        if active_insts.iter().any(|&(inst, _)| inst == p.instance) {
            resolved_count += 1;
        }
    }
    if off_world_count == 0 && resolved_count == 0 {
        return false;
    }

    let off_world_bytes = off_world_count * 2 + (off_world_count & 1) * 2;
    out.reserve(16 + off_world_bytes + (resolved_count as usize) * 68);
    out.extend_from_slice(&MAGIC);
    out.extend_from_slice(&update.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // off_world_count <= MAX_SLOTS
    out.extend_from_slice(&(off_world_count as u32).to_le_bytes());
    out.extend_from_slice(&resolved_count.to_le_bytes());
    for &slot in &off_world[..off_world_count] {
        out.extend_from_slice(&slot.to_le_bytes());
    }
    if off_world_count & 1 != 0 {
        out.extend_from_slice(&0u16.to_le_bytes());
    }
    for p in pending {
        let Some(&(_, slot)) = active_insts.iter().find(|&&(inst, _)| inst == p.instance) else {
            continue;
        };
        out.extend_from_slice(&slot.to_le_bytes());
        out.extend_from_slice(&p.model_id.to_le_bytes());
        for f in p.matrix {
            out.extend_from_slice(&f.to_le_bytes());
        }
    }
    true
}

/// How many updates' records are kept (matches `parts.rs` and `vfx_actors.rs`).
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
    fn record(&mut self, read: Read, update: u32, pending: &[Pending]) {
        if self.last.is_some_and(|l| update < l) {
            for s in &mut self.slots {
                s.filled = false;
                s.bytes.clear();
            }
        }
        self.last = Some(update);
        let slot = &mut self.slots[self.next];
        self.next = (self.next + 1) % KEPT;
        slot.update = update;
        slot.filled = true;
        encode_into(read, update, pending, &mut slot.bytes);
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
}

fn kept() -> MutexGuard<'static, Kept> {
    static K: OnceLock<Mutex<Kept>> = OnceLock::new();
    K.get_or_init(Mutex::default)
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
}

/// Copies the off-world slots and `graphicAddMeshMatrix` draws as of `update`
/// (the snapshot drawn; `None`: the newest) into `out`.
pub fn copy_into(update: Option<u32>, out: &mut Vec<u8>) {
    kept().copy_into(update, out);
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

/// Registers the update-boundary observer before `snapshots::observe` so every
/// decoded snapshot sees its matching mesh-matrix draws and off-world flags.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        PENDING.with_borrow_mut(|pending| {
            kept().record(&reader(&arena), snap.update, pending);
            pending.clear();
        });
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(HashMap<u32, u8>);

    impl Fake {
        fn put(&mut self, at: u32, bytes: &[u8]) {
            for (i, b) in (0u32..).zip(bytes) {
                self.0.insert(at + i, *b);
            }
        }
        fn u32(&mut self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn read(&self, at: u32, out: &mut [u8]) -> bool {
            for (i, b) in (0u32..).zip(out.iter_mut()) {
                match self.0.get(&at.wrapping_add(i)) {
                    Some(v) => *b = *v,
                    None => return false,
                }
            }
            true
        }
    }

    const BASE: u32 = 0x1000_0000;

    fn game(slots: u32) -> Fake {
        let mut m = Fake::default();
        m.u32(CHR_ARRAY, BASE);
        m.u32(CHR_COUNT, slots);
        for s in 0..slots {
            m.put(BASE + s * CHR_SIZE + ACTIVE, &[0]);
        }
        m
    }

    fn character(m: &mut Fake, slot: u32, instance: u32, char_ptr: u32, off_world: bool) {
        let at = BASE + slot * CHR_SIZE;
        m.put(at + ACTIVE, &[1]);
        m.u32(at + RENDER_INSTANCE, instance);
        m.u32(instance + LIST_CHARACTER, char_ptr);
        m.u32(char_ptr + CHARACTER_OFF_WORLD, u32::from(off_world));
    }

    #[test]
    fn hooks_chain_onto_ported_entries() {
        let mut table = ffx_host::ports::table();
        for addr in [ADD_MESH_MATRIX, CLEAR_MESH_LIST] {
            assert!(table.get(addr).is_some(), "{addr:#x} is in ffx-host's table");
        }
        register(&mut table);
        for addr in [ADD_MESH_MATRIX, CLEAR_MESH_LIST] {
            let entry = table.get(addr).expect("still registered");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x} chained"
            );
        }
    }

    #[test]
    fn encodes_off_world_slots_and_mesh_matrix_entries() {
        let mut m = game(16);
        character(&mut m, 7, 0x2000_0000, 0x3000_0000, false);
        character(&mut m, 15, 0x2000_0100, 0x3000_0100, true);

        let mut mat1 = [0.0f32; 16];
        mat1[0] = 1.0;
        mat1[5] = 2.0;
        mat1[10] = 3.0;
        mat1[12] = -30.0;
        mat1[13] = -5.0;
        mat1[14] = 37.5;
        mat1[15] = 1.0;

        let mut mat2 = [0.0f32; 16];
        mat2[0] = -1.0;
        mat2[5] = 1.0;
        mat2[10] = 1.0;
        mat2[15] = 1.0;

        let mut pending = Vec::new();
        note_pending(&mut pending, 0x2000_0100, 5, mat1);
        note_pending(&mut pending, 0x2000_0000, u32::MAX, mat2);
        note_pending(&mut pending, 0xdead_beef, 1, mat1); // unknown instance

        let mut out = Vec::new();
        assert!(encode_into(&|a, o| m.read(a, o), 42, &pending, &mut out));
        assert_eq!(&out[..4], b"MMTX");
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 42);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 1);
        assert_eq!(u32::from_le_bytes(out[12..16].try_into().unwrap()), 2);
        // 1 off-world slot (15) + 2 bytes padding = 4 bytes
        assert_eq!(u16::from_le_bytes(out[16..18].try_into().unwrap()), 15);
        assert_eq!(u16::from_le_bytes(out[18..20].try_into().unwrap()), 0);
        // Entry 0: slot 15, model_id 5
        let e0 = 20;
        assert_eq!(u16::from_le_bytes(out[e0..e0 + 2].try_into().unwrap()), 15);
        assert_eq!(i16::from_le_bytes(out[e0 + 2..e0 + 4].try_into().unwrap()), 5);
        assert_eq!(f32::from_le_bytes(out[e0 + 4..e0 + 8].try_into().unwrap()), 1.0);
        assert_eq!(
            f32::from_le_bytes(out[e0 + 4 + 12 * 4..e0 + 4 + 13 * 4].try_into().unwrap()),
            -30.0
        );
        // Entry 1: slot 7, model_id -1 (u32::MAX)
        let e1 = e0 + 68;
        assert_eq!(u16::from_le_bytes(out[e1..e1 + 2].try_into().unwrap()), 7);
        assert_eq!(i16::from_le_bytes(out[e1 + 2..e1 + 4].try_into().unwrap()), -1);
        assert_eq!(f32::from_le_bytes(out[e1 + 4..e1 + 8].try_into().unwrap()), -1.0);
        assert_eq!(out.len(), e1 + 68);
    }

    #[test]
    fn off_world_slot_alone_still_emits_record_with_zero_entries() {
        let mut m = game(16);
        character(&mut m, 15, 0x2000_0100, 0x3000_0100, true);
        let mut out = Vec::new();
        assert!(encode_into(&|a, o| m.read(a, o), 9, &[], &mut out));
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 1);
        assert_eq!(u32::from_le_bytes(out[12..16].try_into().unwrap()), 0);
        assert_eq!(out.len(), 20);
    }

    #[test]
    fn nothing_off_world_and_no_draws_produces_empty_buffer() {
        let mut m = game(4);
        character(&mut m, 0, 0x2000_0000, 0x3000_0000, false);
        let mut out = vec![1, 2, 3];
        assert!(!encode_into(&|a, o| m.read(a, o), 5, &[], &mut out));
        assert!(out.is_empty());
    }

    #[test]
    fn kept_ring_answers_by_update_and_resets_on_reload() {
        let mut k = Kept::default();
        let mut m = game(4);
        character(&mut m, 2, 0x2000_0000, 0x3000_0000, true);
        let p = [Pending {
            instance: 0x2000_0000,
            model_id: 3,
            matrix: [0.0; 16],
        }];
        k.record(&|a, o| m.read(a, o), 10, &p);
        character(&mut m, 2, 0x2000_0000, 0x3000_0000, false);
        k.record(&|a, o| m.read(a, o), 11, &[]);
        let mut out = Vec::new();
        assert!(k.copy_into(Some(10), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 10);
        assert!(k.copy_into(Some(11), &mut out));
        assert!(out.is_empty());
        // Update counter going backwards clears older updates.
        character(&mut m, 2, 0x2000_0000, 0x3000_0000, true);
        k.record(&|a, o| m.read(a, o), 2, &p);
        assert!(k.copy_into(Some(10), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 2);
    }
}
