// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B22, baaj-models).

//! The parts (models) of each character the game hides.
//!
//! A character's models are `0x38`-byte records from the pointer at `+0x1bc`
//! of its `Ch` record (the count a `u16` at `+6` of the header `+0x1c0`);
//! byte `+0x18` of a record is its hide flag. `Ch_ModelSetHide`
//! (`0x0082aea0`, ffx-rust's `ffx-chara/src/chr.rs`) sets it and hides the
//! render instance's mesh segments whose model id is that model
//! (`graphicCharacterInstanceSetMeshSegmentHide`); an event's
//! `Native_7080_ChrSetAltParts` shows one of models 1 and 2 and hides the
//! other (Rikku's goggles on or off), `Native_5054_ChrSetPartHide` hides
//! any. The state API's `ActorModel` does not carry the flag, so it is read
//! here at each update's boundary on the game's main thread (a snapshot
//! observer), the last few updates kept, so a frontend gets the parts of the
//! update it draws.

use std::sync::{Arc, Mutex, MutexGuard, OnceLock, PoisonError};

use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

/// `g_ChrArray`: the first `Ch` record (ffx-rust's `ffx-state/src/read.rs`).
const CHR_ARRAY: u32 = 0x023c_44e4;
/// `g_ChrCount`: how many records the array holds.
const CHR_COUNT: u32 = 0x023c_44e0;
const MAX_SLOTS: u32 = 256;
/// A `Ch` record's size and fields (ffx-rust's `ffx-chara/src/layout.rs`).
const CHR_SIZE: u32 = 0x880;
const ACTIVE: u32 = 0x002;
const MODELS: u32 = 0x1bc;
const MODEL_HEADER: u32 = 0x1c0;
const HEADER_MODELS: u32 = 6;
const MODEL_SIZE: u32 = 0x38;
const MODEL_HIDE: u32 = 0x18;
/// A mask holds this many models (no character has more: the state API reads at most 64).
const MAX_MODELS: u32 = 64;

/// The encoding's first four bytes.
pub const MAGIC: [u8; 4] = *b"PRTH";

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

/// The characters with a hidden part into `out` (cleared first): [`MAGIC`],
/// `update` and their count (both `u32`, little endian), then per character
/// its slot (`u16`), its model count (a byte, at most [`MAX_MODELS`]), a pad
/// byte and its hidden models as a `u64` mask (bit `i`: model `i`). A
/// character with nothing hidden is left out. False, with `out` empty, when
/// none has a hidden part.
pub fn read_into(read: Read, update: u32, out: &mut Vec<u8>) -> bool {
    out.clear();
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
        let (Some(list), Some(header)) = (
            u32_at(read, at.wrapping_add(MODELS)),
            u32_at(read, at.wrapping_add(MODEL_HEADER)),
        ) else {
            continue;
        };
        if list == 0 || header == 0 {
            continue;
        }
        let n = u32::from(u16_at(read, header.wrapping_add(HEADER_MODELS)).unwrap_or(0)).min(MAX_MODELS);
        let mut mask = 0u64;
        for i in 0..n {
            if u8_at(read, list.wrapping_add(i * MODEL_SIZE + MODEL_HIDE)).unwrap_or(0) & 1 != 0 {
                mask |= 1 << i;
            }
        }
        if mask == 0 {
            continue;
        }
        if kept == 0 {
            out.extend_from_slice(&MAGIC);
            out.extend_from_slice(&update.to_le_bytes());
            out.extend_from_slice(&0u32.to_le_bytes());
        }
        #[allow(clippy::cast_possible_truncation)] // slot < MAX_SLOTS, n <= MAX_MODELS
        {
            out.extend_from_slice(&(slot as u16).to_le_bytes());
            out.push(n as u8);
        }
        out.push(0);
        out.extend_from_slice(&mask.to_le_bytes());
        kept += 1;
    }
    if kept == 0 {
        return false;
    }
    out[8..12].copy_from_slice(&kept.to_le_bytes());
    true
}

/// How many updates' parts are kept: a frontend draws the snapshot it has,
/// which is the newest update or one or two before it.
const KEPT: usize = 4;

#[derive(Default)]
struct Slot {
    update: u32,
    filled: bool,
    bytes: Vec<u8>,
}

/// The last [`KEPT`] updates' hidden parts, written in place.
#[derive(Default)]
struct Kept {
    slots: [Slot; KEPT],
    next: usize,
    last: Option<u32>,
}

impl Kept {
    fn record(&mut self, read: Read, update: u32) {
        // the update counter went back (another game was loaded): what is kept is not of this one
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
        read_into(read, update, &mut slot.bytes);
    }

    /// The parts as of `update` into `out` (cleared first): that update's,
    /// else the newest before it, else the oldest kept; the newest of all
    /// without an update. False when nothing is kept.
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

/// The hidden parts as of `update` (the snapshot a frontend draws; `None`:
/// the newest) copied into `out`, which keeps its storage: [`read_into`]'s
/// encoding. Empty: nothing hidden, or nothing read yet.
pub fn copy_into(update: Option<u32>, out: &mut Vec<u8>) {
    kept().copy_into(update, out);
}

/// Game memory, read-only and checked.
fn reader(arena: &Arena) -> impl Fn(u32, &mut [u8]) -> bool + '_ {
    move |at, out| {
        if !arena.is_mapped(at, out.len()) {
            return false;
        }
        arena.read_bytes(at, out);
        true
    }
}

/// Registers the observer that reads the hidden parts at each update's
/// boundary on the game `shared` (the boot's). A byte per model of each
/// active character: a few hundred bytes an update.
pub fn observe(shared: &Arc<Shared>) {
    let weak = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        kept().record(&reader(&arena), snap.update);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    /// A sparse fake of the game's memory (unmapped where nothing was put).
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
    const DATA: u32 = 0x2000_0000;

    /// A character in `slot` with `models` models, those in `hidden` hidden.
    fn character(m: &mut Fake, slot: u32, models: u16, hidden: &[u32]) {
        let at = BASE + slot * CHR_SIZE;
        let list = DATA + slot * 0x1000;
        let header = list + 0x800;
        m.put(at + ACTIVE, &[1]);
        m.u32(at + MODELS, list);
        m.u32(at + MODEL_HEADER, header);
        m.put(header + HEADER_MODELS, &models.to_le_bytes());
        for i in 0..u32::from(models) {
            m.put(list + i * MODEL_SIZE + MODEL_HIDE, &[u8::from(hidden.contains(&i))]);
        }
    }

    fn game(slots: u32) -> Fake {
        let mut m = Fake::default();
        m.u32(CHR_ARRAY, BASE);
        m.u32(CHR_COUNT, slots);
        for s in 0..slots {
            m.put(BASE + s * CHR_SIZE + ACTIVE, &[0]);
        }
        m
    }

    #[test]
    fn only_the_characters_with_a_hidden_part_with_their_masks() {
        // Tidus with nothing hidden, Rikku (c041) with her goggles' model 2 hidden, an inactive slot, a weapon
        let mut m = game(4);
        character(&mut m, 0, 3, &[]);
        character(&mut m, 1, 6, &[2]);
        character(&mut m, 3, 3, &[0, 2]);
        let mut out = Vec::new();
        assert!(read_into(&|a, o| m.read(a, o), 77, &mut out));
        assert_eq!(&out[..4], b"PRTH");
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 77);
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 2);
        assert_eq!(&out[12..16], &[1, 0, 6, 0]);
        assert_eq!(u64::from_le_bytes(out[16..24].try_into().unwrap()), 0b100);
        assert_eq!(&out[24..28], &[3, 0, 3, 0]);
        assert_eq!(u64::from_le_bytes(out[28..36].try_into().unwrap()), 0b101);
        assert_eq!(out.len(), 36);
    }

    #[test]
    fn nothing_hidden_is_an_empty_answer() {
        let mut m = game(2);
        character(&mut m, 0, 3, &[]);
        let mut out = vec![1, 2, 3];
        assert!(!read_into(&|a, o| m.read(a, o), 5, &mut out));
        assert!(out.is_empty());
        // no array at all
        let empty = Fake::default();
        assert!(!read_into(&|a, o| empty.read(a, o), 5, &mut out));
    }

    #[test]
    fn a_record_with_unmapped_models_is_skipped() {
        let mut m = game(2);
        character(&mut m, 1, 3, &[1]);
        // slot 0 active, its model list pointing nowhere
        m.put(BASE + ACTIVE, &[1]);
        m.u32(BASE + MODELS, 0x3000_0000);
        m.u32(BASE + MODEL_HEADER, 0x3000_1000);
        let mut out = Vec::new();
        assert!(read_into(&|a, o| m.read(a, o), 1, &mut out));
        assert_eq!(u32::from_le_bytes(out[8..12].try_into().unwrap()), 1);
        assert_eq!(&out[12..14], &[1, 0]);
    }

    #[test]
    fn the_update_drawn_or_the_newest_before_it() {
        let mut k = Kept::default();
        let mut m = game(1);
        character(&mut m, 0, 3, &[1]);
        k.record(&|a, o| m.read(a, o), 10);
        character(&mut m, 0, 3, &[]);
        k.record(&|a, o| m.read(a, o), 11);
        let mut out = Vec::new();
        assert!(k.copy_into(Some(10), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 10);
        // update 11 had nothing hidden: its answer is empty, not update 10's
        assert!(k.copy_into(Some(11), &mut out));
        assert!(out.is_empty());
        assert!(k.copy_into(Some(12), &mut out));
        assert!(out.is_empty());
        // a game loaded again: its update counter starts over
        character(&mut m, 0, 3, &[2]);
        k.record(&|a, o| m.read(a, o), 3);
        assert!(k.copy_into(Some(10), &mut out));
        assert_eq!(u32::from_le_bytes(out[4..8].try_into().unwrap()), 3);
    }
}
