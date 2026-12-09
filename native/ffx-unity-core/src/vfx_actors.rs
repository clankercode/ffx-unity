// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B181, battle-visuals-2).

//! Characters drawn or faded through the game's VFX pass.
//!
//! Some battle effects (notably an aeon's KO, dismiss and summon via `opu_mdc`,
//! `op1_mdc_draw` -> `PS2LightingSetup::registerWithPointLightEffect`
//! `0x006e5c90`) take over drawing a character in `PhyreScene_DrawMostVFX`
//! instead of the normal character pass: they call
//! `graphicCharacterInstanceSetVisible(inst, 0)` (which flips `Actor.Drawn` to
//! false in the snapshot), queue a VFX draw event (`PhyreScene_addVFXDrawEvent`
//! `0x00656940`, kind 3 `Ps2Lighting` or kind 5 `DrawCharacter`), and drive
//! the mesh's opacity via `graphicCharacterInstanceSetMeshAlpha` (`0x0063b810`)
//! instead of `Ch`'s `FADE_ALPHA` (`+0x354`).
//!
//! Without observing those two calls, FFXU hides the character on the first
//! frame `Actor.Drawn` flips false instead of smoothly dissolving it with the
//! game's own opacity curve. Both hooks are strictly read-only observers on
//! the game's main thread that forward straight to `next.call`.

use std::cell::RefCell;
use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::{Exec, Next, Shared};
use ffx_host::table::{Args, Link, Ret, Table};

/// `PhyreScene_addVFXDrawEvent(scene; event)` (thiscall, `ret 4`).
pub const ADD_VFX_DRAW_EVENT: u32 = 0x0065_6940;
/// `graphicCharacterInstanceSetMeshAlpha(inst, id, alpha)` (cdecl).
pub const SET_MESH_ALPHA: u32 = 0x0063_b810;

/// VFX draw event kinds that draw a character render instance (`event + 8`).
const EVENT_PS2_LIGHTING: u32 = 3;
const EVENT_DRAW_CHARACTER: u32 = 5;

/// `g_ChrArray`: the first `Ch` record (`ffx-state/src/read.rs`).
const CHR_ARRAY: u32 = 0x023c_44e4;
/// `g_ChrCount`: how many records the array holds.
const CHR_COUNT: u32 = 0x023c_44e0;
const MAX_SLOTS: u32 = 256;
/// A `Ch` record's size and fields (`ffx-chara/src/layout.rs`).
const CHR_SIZE: u32 = 0x880;
const ACTIVE: u32 = 0x002;
const RENDER_INSTANCE: u32 = 0x830;

/// Entry flag: character instance was queued for VFX drawing this update.
pub const FLAG_VFX_DRAWN: u16 = 1;
/// Entry flag: `graphicCharacterInstanceSetMeshAlpha` was called on this instance this update.
pub const FLAG_HAS_MESH_ALPHA: u16 = 2;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"VFXA";

/// Maximum distinct instances tracked in one update.
const MAX_PENDING: usize = 64;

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

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Pending {
    pub instance: u32,
    pub flags: u16,
    pub alpha: f32,
}

thread_local! {
    static PENDING: RefCell<Vec<Pending>> = const { RefCell::new(Vec::new()) };
}

fn note_pending(list: &mut Vec<Pending>, instance: u32, flag: u16, alpha: Option<f32>) {
    if instance == 0 {
        return;
    }
    if let Some(entry) = list.iter_mut().find(|e| e.instance == instance) {
        entry.flags |= flag;
        if let Some(a) = alpha {
            entry.alpha = a;
        }
        return;
    }
    if list.len() >= MAX_PENDING {
        return;
    }
    list.push(Pending {
        instance,
        flags: flag,
        alpha: alpha.unwrap_or(1.0),
    });
}

/// Hooks `PhyreScene_addVFXDrawEvent` and `graphicCharacterInstanceSetMeshAlpha`
/// as read-only observers before boot.
pub fn register(table: &mut Table) {
    assert!(table.chain(ADD_VFX_DRAW_EVENT, Link::Rust(on_add_vfx_draw_event)));
    assert!(table.chain(SET_MESH_ALPHA, Link::Rust(on_set_mesh_alpha)));
}

fn on_add_vfx_draw_event(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let event = args.stack.first().copied().unwrap_or(0);
        if event != 0 {
            let read = reader(e.arena());
            if let (Some(kind), Some(instance)) =
                (u32_at(&read, event), u32_at(&read, event.wrapping_add(8)))
                && instance != 0
                && (kind == EVENT_PS2_LIGHTING || kind == EVENT_DRAW_CHARACTER)
            {
                PENDING.with_borrow_mut(|p| note_pending(p, instance, FLAG_VFX_DRAWN, None));
            }
        }
    }
    next.call(e, args)
}

fn on_set_mesh_alpha(e: &mut Exec, args: &Args, next: Next) -> Ret {
    if e.is_main() {
        let instance = args.stack.first().copied().unwrap_or(0);
        if instance != 0 {
            let alpha_bits = args.stack.get(2).copied().unwrap_or(1.0f32.to_bits());
            let alpha = f32::from_bits(alpha_bits);
            if alpha.is_finite() {
                PENDING.with_borrow_mut(|p| {
                    note_pending(p, instance, FLAG_HAS_MESH_ALPHA, Some(alpha));
                });
            }
        }
    }
    next.call(e, args)
}

/// Resolves `pending` render-instance pointers to `g_ChrArray` slots and
/// encodes them into `out` (cleared first): [`MAGIC`], `update` and `count`
/// (both `u32` LE), then per slot: `slot` (`u16` LE), `flags` (`u16` LE) and
/// `alpha` (`f32` LE). Returns false (with `out` empty) when no pending
/// instance matches an active character slot.
pub fn encode_into(read: Read, update: u32, pending: &[Pending], out: &mut Vec<u8>) -> bool {
    out.clear();
    if pending.is_empty() {
        return false;
    }
    let (Some(base), Some(count)) = (u32_at(read, CHR_ARRAY), u32_at(read, CHR_COUNT)) else {
        return false;
    };
    if base == 0 {
        return false;
    }
    let mut kept = 0u32;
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
        let Some(entry) = pending.iter().find(|e| e.instance == inst) else {
            continue;
        };
        if kept == 0 {
            out.extend_from_slice(&MAGIC);
            out.extend_from_slice(&update.to_le_bytes());
            out.extend_from_slice(&0u32.to_le_bytes());
        }
        #[allow(clippy::cast_possible_truncation)] // slot < MAX_SLOTS <= u16::MAX
        out.extend_from_slice(&(slot as u16).to_le_bytes());
        out.extend_from_slice(&entry.flags.to_le_bytes());
        out.extend_from_slice(&entry.alpha.to_le_bytes());
        kept += 1;
    }
    if kept == 0 {
        return false;
    }
    out[8..12].copy_from_slice(&kept.to_le_bytes());
    true
}

/// How many updates' records are kept (matches `parts.rs`).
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

/// Copies the VFX actor draws as of `update` (the snapshot drawn; `None`: the
/// newest) into `out`. Empty when no character was VFX-drawn/faded that update.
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
/// decoded snapshot sees its matching VFX actor draws.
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

    fn character(m: &mut Fake, slot: u32, instance: u32) {
        let at = BASE + slot * CHR_SIZE;
        m.put(at + ACTIVE, &[1]);
        m.u32(at + RENDER_INSTANCE, instance);
    }

    #[test]
    fn hooks_chain_onto_ported_entries() {
        let mut table = ffx_host::ports::table();
        for addr in [ADD_VFX_DRAW_EVENT, SET_MESH_ALPHA] {
            assert!(table.get(addr).is_some(), "{addr:#x} is in ffx-host's table");
        }
        register(&mut table);
        for addr in [ADD_VFX_DRAW_EVENT, SET_MESH_ALPHA] {
            let entry = table.get(addr).expect("still registered");
            assert!(
                matches!(entry.port, ffx_host::table::Port::Chain(_)),
                "{addr:#x} chained"
            );
        }
    }

    #[test]
    fn merges_vfx_draw_and_mesh_alpha_and_resolves_slots() {
        let mut m = game(8);
        character(&mut m, 2, 0xaaaa_0002);
        character(&mut m, 4, 0xaaaa_0004);
        let mut pending = Vec::new();
        note_pending(&mut pending, 0xaaaa_0004, FLAG_VFX_DRAWN, None);
        note_pending(&mut pending, 0xaaaa_0004, FLAG_HAS_MESH_ALPHA, Some(0.625));
        note_pending(&mut pending, 0xaaaa_0002, FLAG_HAS_MESH_ALPHA, Some(0.25));
        note_pending(&mut pending, 0xdead_beef, FLAG_VFX_DRAWN, None); // unknown instance

        let mut out = Vec::new();
        assert!(encode_into(&|a, o| m.read(a, o), 120, &pending, &mut out));
        assert_eq!(&out[..4], b"VFXA");
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 120);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 2);
        assert_eq!(out.len(), 12 + 2 * 8);

        assert_eq!(u16::from_le_bytes(out[12..14].try_into().unwrap()), 2);
        assert_eq!(
            u16::from_le_bytes(out[14..16].try_into().unwrap()),
            FLAG_HAS_MESH_ALPHA
        );
        assert_eq!(f32::from_le_bytes(out[16..20].try_into().unwrap()), 0.25);

        assert_eq!(u16::from_le_bytes(out[20..22].try_into().unwrap()), 4);
        assert_eq!(
            u16::from_le_bytes(out[22..24].try_into().unwrap()),
            FLAG_VFX_DRAWN | FLAG_HAS_MESH_ALPHA
        );
        assert_eq!(f32::from_le_bytes(out[24..28].try_into().unwrap()), 0.625);
    }

    #[test]
    fn kept_ring_answers_by_update_and_resets_on_reload() {
        let mut k = Kept::default();
        let mut m = game(6);
        character(&mut m, 4, 0xaaaa_0004);
        let p = [Pending {
            instance: 0xaaaa_0004,
            flags: FLAG_VFX_DRAWN | FLAG_HAS_MESH_ALPHA,
            alpha: 0.5,
        }];
        k.record(&|a, o| m.read(a, o), 10, &p);
        k.record(&|a, o| m.read(a, o), 11, &[]);
        let mut out = Vec::new();
        assert!(k.copy_into(Some(10), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 10);
        assert!(k.copy_into(Some(11), &mut out));
        assert!(out.is_empty());
        // Update counter going backwards clears older updates.
        k.record(&|a, o| m.read(a, o), 2, &p);
        assert!(k.copy_into(Some(10), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 2);
    }
}
