// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581.

//! Who made each effect draw (R7: effects by id; docs/remaster-plan.md, R7):
//! a stable owner for the draws of `ffx_host::vfx`'s capture, so a remade
//! effect can stand in for the classic one and the classic one's draws can
//! be hidden.
//!
//! A draw's instance key (`(lo, hi)`; ffx-rust's effects-draw.md,
//! "Instance keys and makers") names its maker by address: for a ppp
//! program `(g_pppCurrentProgram, object)`, the object at `hi`. Addresses
//! are not stable across runs; what owns the object is:
//!
//! - **A field program** (a map's own particle effect: the save sphere's
//!   glow, the sea's foam; scene-maps.md, "Map effects: the field-program
//!   table"): entry `i` of the map's table (`g_FpData`, `0x00d2c258`, `u16`
//!   count at `+4`) runs as the ppp part `g_FpRun + 0x80 i` (`0x00d2c260`),
//!   whose objects are listed from the part's `+0x30`, each linked by its
//!   first word (`pppCreatePObject`, ffx-vfx's part.rs). The owner is the
//!   entry: stable, the table is the map file's.
//! - **A spell overlay** (`magic_<id>.dll`): the object, or its birth
//!   record's program list (object `+8`, then `+0`), lies inside the
//!   overlay's image (`g_MagicFile_Handle` `0x00c64cac` up to its
//!   `SizeOfImage`; effects-draw.md, "Which draws are the spell's": the two
//!   tests never disagreed there). The owner is the spell
//!   (`g_MagicFile_MagicId`, `0x00c64ca0`).
//!
//! A field-program entry is placed by its table position unless its display
//! record (`g_FpDisp`) sets any of the low four bits (stuck to a character,
//! map or object) or `0x100` (`rcbgFPmRestart`, `rcbgFPmStartList`): then
//! the display record's matrix (`+0xc`) places it (effects-draw.md, "Which
//! field program"); such an entry counts as stuck here (its draws tell its
//! place).
//!
//! Other draws (the battle's shared effects, the op system's records, fixed
//! keys) have no owner yet (0).
//!
//! The owners are resolved on the game's main thread at the boundary of the
//! update the frame drew (a snapshot observer), while the objects the draws
//! name still exist, and kept for the last few updates; Unity's main thread
//! asks for the update it shows ([`owners`]).

use std::collections::{HashMap, VecDeque};
use std::sync::{Arc, Mutex, OnceLock, Weak};

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;

/// `g_FpData`: the current map's field-program table (0: none).
const FP_DATA: u32 = 0x00d2_c258;
/// `g_FpRun`: one 0x80-byte ppp part per entry.
const FP_RUN: u32 = 0x00d2_c260;
const FP_RUN_SIZE: u32 = 0x80;
/// `g_FpDisp`: one 0x4c-byte display record per entry (`+0` flags: 0x10
/// hidden, the low four bits the sticking to a character or object, 0x100
/// placed by the record's matrix at `+0xc`).
const FP_DISP: u32 = 0x00d3_0260;
const FP_DISP_SIZE: u32 = 0x4c;
/// `g_pppFpDisp`: the field effects' global display switch (0: all hidden).
const FP_DISP_ON: u32 = 0x00ce_c1f0;
/// `g_FpRun + 0`: entry not yet started (`-0x1000`).
const FP_NOT_STARTED: u32 = 0xffff_f000;
/// The display flags that put an entry at the display record's matrix
/// instead of its table position: the sticking bits and `0x100`.
const PLACED_BY_MATRIX: u32 = 0x10f;
/// A part's status byte (`0`: running, `1`: ended by `Fp_End`/`Fp_EndGroup`
/// or finished one-shot, `2`: pending `Fp_RestartMode2`).
const PART_STATUS: u32 = 0x1d;
/// A part's object list head.
const PART_OBJECTS: u32 = 0x30;
/// `g_MagicFile_MagicId`, `g_MagicFile_Handle`.
const MAGIC_ID: u32 = 0x00c6_4ca0;
const MAGIC_HANDLE: u32 = 0x00c6_4cac;
/// At most this many objects are walked per part (a broken list stops).
const MAX_OBJECTS: usize = 4096;
/// The most entries read from a table: as many run records as fit between
/// `g_FpRun` and `g_FpDisp` (128; 113 in the archive's largest table). A
/// larger count would read `g_FpDisp` as run records.
const MAX_ENTRIES: u32 = (FP_DISP - FP_RUN) / FP_RUN_SIZE;
const _: () = assert!(MAX_ENTRIES == 128 && FP_RUN + FP_RUN_SIZE * MAX_ENTRIES <= FP_DISP);

/// An owner's kind, in the owner word's top byte.
pub const KIND_FIELD: u32 = 1;
pub const KIND_MAGIC: u32 = 2;

/// An owner word: kind in bits 24..32, the entry or spell below.
#[must_use]
pub const fn owner(kind: u32, n: u32) -> u32 {
    (kind << 24) | (n & 0x00ff_ffff)
}

/// Lane B110: one entry of the active map's field-program table (`g_FpData`),
/// carrying its source program index, live run/visibility state, and exact
/// world transform (independent of game-camera culling).
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct FpEntry {
    pub entry_index: u16,
    pub prog_index: u16,
    pub entry_id: u16,
    /// Bit 0: active (`g_pppFpDisp != 0`, not hidden, not ended, started and running).
    /// Bit 1: has_objects (`g_FpRun + 0x30 != 0`).
    /// Bit 2: placed_by_matrix (`g_FpDisp + 0` has any bit of `0x10f`).
    /// Bit 3: hidden (`g_FpDisp + 0` has bit `0x10`).
    /// Bit 4: ended (`g_FpRun + 0x1d != 0`, set by `Fp_End` / `Fp_EndGroup`).
    pub state_flags: u16,
    pub pos: [f32; 3],
    pub scale: [f32; 3],
}

/// The owners of one frame's draws.
#[derive(Debug, Clone, Default, PartialEq)]
pub struct Owners {
    /// The update the frame drew.
    pub update: u32,
    /// One owner word per draw, in the frame's order (0: none).
    pub draws: Vec<u32>,
    /// Each field-program owner's place in render space (the entry's
    /// position, `(-x, -y, z)`), and its display flags (`g_FpDisp + 0`):
    /// with any of `0x10f` the entry is stuck to a character or
    /// object or placed by the display record's matrix (its draws then tell
    /// its place better).
    pub places: Places,
    /// Lane B110: every entry of `g_FpData` with its source program index,
    /// live state, world position, and scale.
    pub fp_entries: Vec<FpEntry>,
}

/// The game's memory, read where it is mapped.
struct Mem {
    mem: ArenaMem,
    arena: Arc<Arena>,
}

impl Mem {
    fn new(arena: &Arc<Arena>) -> Self {
        Self {
            mem: ArenaMem {
                arena: Arc::clone(arena),
            },
            arena: Arc::clone(arena),
        }
    }

    fn u32(&self, at: u32) -> Option<u32> {
        (at != 0 && self.arena.is_mapped(at, 4)).then(|| self.mem.read(at))
    }

    fn u8(&self, at: u32) -> Option<u8> {
        (at != 0 && self.arena.is_mapped(at, 1)).then(|| self.mem.read(at))
    }

    fn u16(&self, at: u32) -> Option<u16> {
        (at != 0 && self.arena.is_mapped(at, 2)).then(|| self.mem.read(at))
    }

    fn f32(&self, at: u32) -> Option<f32> {
        self.u32(at).map(f32::from_bits)
    }
}

/// Each field-program owner's place and display flags ([`Owners::places`]).
type Places = Vec<(u32, [f32; 3], u32)>;

/// Whether a field-program entry is actively burning: global display is on,
/// the entry is neither hidden (`g_FpDisp + 0 & 0x10`) nor ended by a script
/// (`g_FpRun + 0x1d != 0`, `Fp_End` / `Fp_EndGroup`), and its frame counter has
/// started and reached 0 or below. Matches `pppFpSaveStat` / `fp_id_state`.
fn entry_active(fp_disp_on: bool, hidden: bool, ended: bool, counter_raw: u32) -> bool {
    fp_disp_on
        && !hidden
        && !ended
        && counter_raw != FP_NOT_STARTED
        && counter_raw.cast_signed() <= 0
}

/// The objects of each running field-program entry: object address ->
/// entry index; each entry's place; and the full `g_FpData` entry table.
fn field_objects(m: &Mem) -> (HashMap<u32, u32>, Places, Vec<FpEntry>) {
    let mut objects = HashMap::new();
    let mut places = Vec::new();
    let mut fp_entries = Vec::new();
    let Some(data) = m.u32(FP_DATA).filter(|&d| d != 0) else {
        return (objects, places, fp_entries);
    };
    let fp_disp_on = m.u32(FP_DISP_ON).unwrap_or(1) != 0;
    let count = u32::from(m.u16(data + 4).unwrap_or(0)).min(MAX_ENTRIES);
    fp_entries.reserve(count as usize);
    for i in 0..count {
        let part = FP_RUN + FP_RUN_SIZE * i;
        let disp = FP_DISP + FP_DISP_SIZE * i;
        let entry = data + 0x20 + 0x50 * i;
        let mut obj = m.u32(part + PART_OBJECTS).unwrap_or(0);
        let mut n = 0;
        let mut any = false;
        while obj != 0 && n < MAX_OBJECTS {
            if objects.insert(obj, i).is_some() {
                break; // a loop
            }
            any = true;
            obj = m.u32(obj).unwrap_or(0);
            n += 1;
        }
        let table_pos = [
            -m.f32(entry).unwrap_or(0.0),
            -m.f32(entry + 4).unwrap_or(0.0),
            m.f32(entry + 8).unwrap_or(0.0),
        ];
        let flags = m.u32(disp).unwrap_or(0);
        if any {
            places.push((owner(KIND_FIELD, i), table_pos, flags));
        }
        let placed_by_matrix = (flags & PLACED_BY_MATRIX) != 0;
        let pos = if placed_by_matrix {
            [
                -m.f32(disp + 0x3c).unwrap_or(0.0),
                -m.f32(disp + 0x40).unwrap_or(0.0),
                m.f32(disp + 0x44).unwrap_or(0.0),
            ]
        } else {
            [
                -m.f32(part + 0x40).unwrap_or(-table_pos[0]),
                -m.f32(part + 0x44).unwrap_or(-table_pos[1]),
                m.f32(part + 0x48).unwrap_or(table_pos[2]),
            ]
        };
        let scale = [
            m.f32(entry + 0x20).unwrap_or(1.0),
            m.f32(entry + 0x24).unwrap_or(1.0),
            m.f32(entry + 0x28).unwrap_or(1.0),
        ];
        let counter_raw = m.u32(part).unwrap_or(FP_NOT_STARTED);
        let hidden = (flags & 0x10) != 0;
        let ended = m.u8(part + PART_STATUS).unwrap_or(0) != 0;
        let active = entry_active(fp_disp_on, hidden, ended, counter_raw);
        let state_flags = u16::from(active)
            | (u16::from(any) << 1)
            | (u16::from(placed_by_matrix) << 2)
            | (u16::from(hidden) << 3)
            | (u16::from(ended) << 4);
        #[allow(clippy::cast_possible_truncation)]
        let prog_index = m.u32(entry + 0x34).unwrap_or(0) as u16;
        let entry_id = m.u16(entry + 0x44).unwrap_or(0);
        #[allow(clippy::cast_possible_truncation)]
        fp_entries.push(FpEntry {
            entry_index: i as u16,
            prog_index,
            entry_id,
            state_flags,
            pos,
            scale,
        });
    }
    (objects, places, fp_entries)
}

/// The loaded spell overlay's image range and id, if one is loaded.
fn magic_range(m: &Mem) -> Option<(u32, u32, u32)> {
    let base = m.u32(MAGIC_HANDLE).filter(|&h| h != 0)?;
    let id = m.u32(MAGIC_ID)?;
    if id == u32::MAX {
        return None;
    }
    let pe = base.wrapping_add(m.u32(base + 0x3c)?);
    if m.u32(pe)? != 0x4550 {
        return None;
    }
    let size = m.u32(pe + 0x50)?;
    Some((base, base.wrapping_add(size), id))
}

/// The owners of `frame`'s draws, read from the game's memory now.
fn resolve(m: &Mem, frame: &ffx_host::vfx::Frame) -> Owners {
    let (objects, places, fp_entries) = field_objects(m);
    let magic = magic_range(m);
    let draws = frame
        .draws
        .iter()
        .map(|d| {
            #[allow(clippy::cast_possible_truncation)] // the high word
            let hi = (d.key >> 32) as u32;
            if hi == 0 {
                return 0;
            }
            if let Some(&i) = objects.get(&hi) {
                return owner(KIND_FIELD, i);
            }
            if let Some((lo, end, id)) = magic {
                let inside = |a: u32| a >= lo && a < end;
                // the object, or its birth record's program list (`+8`, `+0`)
                let list = m.u32(hi.wrapping_add(8)).and_then(|birth| m.u32(birth));
                if inside(hi) || list.is_some_and(inside) {
                    return owner(KIND_MAGIC, id);
                }
            }
            0
        })
        .collect();
    Owners {
        update: frame.update,
        draws,
        places,
        fp_entries,
    }
}

/// How many updates' owners are kept.
const KEPT: usize = 6;

fn kept() -> &'static Mutex<VecDeque<Arc<Owners>>> {
    static K: OnceLock<Mutex<VecDeque<Arc<Owners>>>> = OnceLock::new();
    K.get_or_init(|| Mutex::new(VecDeque::new()))
}

/// The owners of the frame that drew update `update`, if still kept.
#[must_use]
pub fn owners(update: u32) -> Option<Arc<Owners>> {
    kept()
        .lock()
        .ok()?
        .iter()
        .rev()
        .find(|o| o.update == update)
        .cloned()
}

/// Lane B110: the newest stored owners snapshot (for live `g_FpData` inspection).
#[must_use]
pub fn latest_owners() -> Option<Arc<Owners>> {
    kept().lock().ok()?.back().cloned()
}

/// Lane B110: encodes `fp_entries` as a little-endian byte buffer:
/// `u32 count`, then `count` 32-byte records:
/// `[u16 entry_index, u16 prog_index, u16 entry_id, u16 state_flags, f32 px, py, pz, sx, sy, sz]`.
#[must_use]
pub fn encode_fp_entries(entries: &[FpEntry]) -> Vec<u8> {
    let mut out = Vec::with_capacity(4 + entries.len() * 32);
    let count = u32::try_from(entries.len()).unwrap_or(u32::MAX);
    out.extend_from_slice(&count.to_le_bytes());
    for e in entries {
        out.extend_from_slice(&e.entry_index.to_le_bytes());
        out.extend_from_slice(&e.prog_index.to_le_bytes());
        out.extend_from_slice(&e.entry_id.to_le_bytes());
        out.extend_from_slice(&e.state_flags.to_le_bytes());
        for f in e.pos {
            out.extend_from_slice(&f.to_le_bytes());
        }
        for f in e.scale {
            out.extend_from_slice(&f.to_le_bytes());
        }
    }
    out
}

/// Registers the observer that resolves each update's draws on the game
/// `shared` (the boot's; only while the effect capture is on).
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Shared> = Arc::downgrade(shared);
    shared.observers.add(Arc::new(move |snap| {
        let Some(shared) = weak.upgrade() else { return };
        if !shared.vfx.enabled() {
            return;
        }
        let Some(frame) = shared.vfx.frame(snap.update) else {
            return;
        };
        let m = Mem::new(shared.arena());
        let o = Arc::new(resolve(&m, &frame));
        if let Ok(mut k) = kept().lock() {
            if k.len() >= KEPT {
                k.pop_front();
            }
            k.push_back(o);
        }
    }));
}

/// [`Owners`] as one array of words: the draw count, the owner of each draw,
/// then per place its owner, x, y, z (`f32` bits) and the display flags.
#[must_use]
pub fn encode(o: &Owners) -> Vec<i32> {
    let mut v = Vec::with_capacity(1 + o.draws.len() + 5 * o.places.len());
    v.push(i32::try_from(o.draws.len()).unwrap_or(i32::MAX));
    v.extend(o.draws.iter().map(|&w| w.cast_signed()));
    for &(w, p, flags) in &o.places {
        v.push(w.cast_signed());
        v.extend(p.iter().map(|f| f.to_bits().cast_signed()));
        v.push(flags.cast_signed());
    }
    v
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn owner_words_and_their_encoding() {
        assert_eq!(owner(KIND_FIELD, 12), 0x0100_000c);
        assert_eq!(owner(KIND_MAGIC, 0x4c), 0x0200_004c);
        let o = Owners {
            update: 5,
            draws: vec![0, owner(KIND_FIELD, 3)],
            places: vec![(owner(KIND_FIELD, 3), [1.0, -2.0, 3.5], 0x100)],
            fp_entries: vec![FpEntry {
                entry_index: 3,
                prog_index: 5,
                entry_id: 12,
                state_flags: 3,
                pos: [1.0, -2.0, 3.5],
                scale: [0.5, 0.5, 0.5],
            }],
        };
        let v = encode(&o);
        assert_eq!(v[0], 2);
        assert_eq!(v[2], 0x0100_0003);
        assert_eq!(v[3], 0x0100_0003);
        assert_eq!(f32::from_bits(v[5].cast_unsigned()), -2.0);
        assert_eq!(v[7], 0x100);
        assert_ne!(0x100 & PLACED_BY_MATRIX, 0);
        assert_eq!(
            0x10 & PLACED_BY_MATRIX,
            0,
            "hidden is not placed by the matrix"
        );
        let enc = encode_fp_entries(&o.fp_entries);
        assert_eq!(enc.len(), 4 + 32);
        assert_eq!(u32::from_le_bytes(enc[0..4].try_into().unwrap()), 1);
        assert_eq!(u16::from_le_bytes(enc[4..6].try_into().unwrap()), 3);
        assert_eq!(u16::from_le_bytes(enc[6..8].try_into().unwrap()), 5);
        assert_eq!(u16::from_le_bytes(enc[8..10].try_into().unwrap()), 12);
        assert_eq!(u16::from_le_bytes(enc[10..12].try_into().unwrap()), 3);
        assert_eq!(f32::from_le_bytes(enc[16..20].try_into().unwrap()), -2.0);
        assert_eq!(f32::from_le_bytes(enc[24..28].try_into().unwrap()), 0.5);
    }

    #[test]
    fn fp_end_marks_entry_inactive() {
        assert!(entry_active(true, false, false, 0));
        assert!(entry_active(true, false, false, (-1i32).cast_unsigned()));
        assert!(!entry_active(true, false, true, 0), "Fp_End stops active fire");
        assert!(
            !entry_active(true, false, true, (-5i32).cast_unsigned()),
            "Fp_End stops already-running fire immediately"
        );
        assert!(!entry_active(false, false, false, 0), "global disp off");
        assert!(!entry_active(true, true, false, 0), "hidden flag");
        assert!(!entry_active(true, false, false, FP_NOT_STARTED), "not started");
        assert!(!entry_active(true, false, false, 10), "countdown still pending");
    }
}
