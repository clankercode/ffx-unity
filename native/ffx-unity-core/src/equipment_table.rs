// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B449, auto-sale-marks).

//! `g_Equipment` (200 slots of 22 bytes) as the newest update left it, kept only while a frontend
//! asks for it (`abi::equipment_table::ffxu_equipment_watch`).
//!
//! Runs as an update-boundary observer on the game's main thread. While nobody asks for the table it
//! reads nothing. Otherwise it copies the table once an update and takes a stamp of the bytes that say
//! which piece of gear each slot holds; when the stamp changes the copy is kept and a generation
//! counter moves, so a frontend polls one word a frame and reads the 4,400 bytes only after a change.
//! Never writes to guest memory, and allocates nothing after the first update.
//!
//! The stamp covers each slot's `+0` name, `+2` in use, `+4` owner, `+5` armour, `+0xb` slots and
//! `+0xe..+0x16` abilities. Not `+6`, who wears it: equipping changes no piece.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::bridge::EQUIPMENT;
use ffx_battle::save::{EQUIPMENT_SIZE, EQUIPMENT_SLOTS};
use ffx_host::arena::{Arena, ArenaRef};
use ffx_host::exec::Shared;

/// The table's bytes: 200 slots x 22.
pub const BYTES: usize = (EQUIPMENT_SLOTS * EQUIPMENT_SIZE) as usize;
/// One record's bytes.
pub const RECORD: usize = EQUIPMENT_SIZE as usize;

/// `(offset, length)` of the bytes of a slot that say which piece of gear it holds.
const IDENTITY: [(usize, usize); 6] = [(0x0, 2), (0x2, 1), (0x4, 1), (0x5, 1), (0xb, 1), (0xe, 8)];

/// The table of the newest update that changed it.
#[derive(Debug)]
pub struct Table {
    /// 0 until the first update after the watch was switched on, then one more each update that
    /// changes the stamp (never back to 0).
    pub generation: u32,
    /// The update whose table this is.
    pub update: u32,
    stamp: u64,
    pub bytes: Box<[u8; BYTES]>,
}

impl Default for Table {
    fn default() -> Self {
        Self {
            generation: 0,
            update: 0,
            stamp: 0,
            bytes: Box::new([0u8; BYTES]),
        }
    }
}

fn newest() -> &'static Mutex<Table> {
    static TABLE: OnceLock<Mutex<Table>> = OnceLock::new();
    TABLE.get_or_init(|| Mutex::new(Table::default()))
}

/// Whether a frontend asked for the table (set by the ABI, read by the observer).
static WANTED: AtomicBool = AtomicBool::new(false);

/// The stamp of a table: FNV-1a over every slot's identity bytes.
#[must_use]
pub fn stamp(table: &[u8]) -> u64 {
    let slot = EQUIPMENT_SIZE as usize;
    let mut h: u64 = 0xcbf2_9ce4_8422_2325;
    for record in table.chunks_exact(slot) {
        for (at, n) in IDENTITY {
            for &b in &record[at..at + n] {
                h ^= u64::from(b);
                h = h.wrapping_mul(0x100_0000_01b3);
            }
        }
    }
    h
}

/// Switches the watch on or off and returns whether it was on. Switching on forgets what was kept,
/// so the first update after it starts a new generation.
pub fn set_wanted(on: bool) -> bool {
    let was = WANTED.swap(on, Ordering::AcqRel);
    if on != was {
        newest().lock().unwrap_or_else(PoisonError::into_inner).generation = 0;
    }
    was
}

/// `(generation, update)` of the kept table; `(0, 0)` while none is kept.
#[must_use]
pub fn generation() -> (u32, u32) {
    let t = newest().lock().unwrap_or_else(PoisonError::into_inner);
    (t.generation, t.update)
}

/// Copies the kept table into `out` with its `(generation, update)`, or `None` while none is kept.
pub fn copy_into(out: &mut [u8; BYTES]) -> Option<(u32, u32)> {
    let t = newest().lock().unwrap_or_else(PoisonError::into_inner);
    if t.generation == 0 {
        return None;
    }
    out.copy_from_slice(t.bytes.as_slice());
    Some((t.generation, t.update))
}

/// The 22-byte record of `slot` (below 200) read now, when the slot is in use. Reads the game's memory as
/// `ffxu_snapshot` does: the game thread may be mid-update, so the caller asks again rather than trust one read.
pub fn read_record(shared: &Shared, slot: u32, out: &mut [u8; RECORD]) -> bool {
    if slot >= EQUIPMENT_SLOTS {
        return false;
    }
    let arena = shared.arena();
    let at = EQUIPMENT.ptr(&ArenaRef(arena.as_ref())).addr + slot * EQUIPMENT_SIZE;
    if !arena.is_mapped(at, RECORD) {
        return false;
    }
    arena.read_bytes(at, out);
    out[2] != 0
}

/// Forgets the kept table and switches the watch off (game stop).
pub fn reset() {
    WANTED.store(false, Ordering::Release);
    let mut t = newest().lock().unwrap_or_else(PoisonError::into_inner);
    t.generation = 0;
    t.update = 0;
}

/// Installs the update-boundary observer.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        if !WANTED.load(Ordering::Acquire) {
            return;
        }
        let Some(arena) = weak.upgrade() else {
            return;
        };
        let at = EQUIPMENT.ptr(&ArenaRef(arena.as_ref())).addr;
        if !arena.is_mapped(at, BYTES) {
            return;
        }
        let mut buf = [0u8; BYTES];
        arena.read_bytes(at, &mut buf);
        let stamp = stamp(&buf);
        let mut t = newest().lock().unwrap_or_else(PoisonError::into_inner);
        if t.generation == 0 || t.stamp != stamp {
            t.stamp = stamp;
            t.generation = t.generation.wrapping_add(1).max(1);
            t.update = snap.update;
            t.bytes.copy_from_slice(&buf);
        }
    }));
}

#[cfg(test)]
mod tests {
    use super::*;

    const SLOT: usize = EQUIPMENT_SIZE as usize;

    /// A 22-byte record: name `name`, in use, owner `owner`, armour `armor`, worn by `worn`.
    fn record(name: u16, owner: u8, armor: u8, worn: u8, slots: u8, abilities: [u16; 4]) -> [u8; SLOT] {
        let mut r = [0u8; SLOT];
        r[0..2].copy_from_slice(&name.to_le_bytes());
        r[2] = 1;
        r[4] = owner;
        r[5] = armor;
        r[6] = worn;
        r[0xb] = slots;
        for (k, &a) in abilities.iter().enumerate() {
            r[0x0e + 2 * k..0x10 + 2 * k].copy_from_slice(&a.to_le_bytes());
        }
        r
    }

    fn table(records: &[[u8; SLOT]]) -> Vec<u8> {
        let mut t = vec![0u8; BYTES];
        for (i, r) in records.iter().enumerate() {
            t[i * SLOT..(i + 1) * SLOT].copy_from_slice(r);
        }
        t
    }

    #[test]
    fn the_stamp_follows_which_piece_each_slot_holds() {
        let sword = record(0x21, 0, 0, 0xff, 2, [0x8001, 0, 0xff, 0xffff]);
        let base = table(&[sword, record(0x30, 1, 1, 0, 4, [0x8002, 0x8003, 0x8004, 0x8005])]);
        let s0 = stamp(&base);
        assert_ne!(s0, stamp(&vec![0u8; BYTES]), "a full table differs from an empty one");

        // Equipping or taking off changes no piece: same stamp.
        let mut worn = base.clone();
        worn[6] = 0;
        worn[SLOT + 6] = 1;
        assert_eq!(stamp(&worn), s0);
        // Nor do the flags, formula, power, crit or model bytes.
        let mut other = base.clone();
        other[3] = 4;
        other[8..0xb].copy_from_slice(&[0x11, 70, 5]);
        other[0xc..0xe].copy_from_slice(&0x1234u16.to_le_bytes());
        assert_eq!(stamp(&other), s0);

        // A changed ability, slot count, owner, kind, name, or a freed slot each move the stamp.
        let mut cases = Vec::new();
        let mut c = base.clone();
        c[0x10..0x12].copy_from_slice(&0x8020u16.to_le_bytes());
        cases.push(c);
        let mut c = base.clone();
        c[0xb] = 3;
        cases.push(c);
        let mut c = base.clone();
        c[4] = 3;
        cases.push(c);
        let mut c = base.clone();
        c[5] = 1;
        cases.push(c);
        let mut c = base.clone();
        c[0] = 0x22;
        cases.push(c);
        let mut c = base.clone();
        c[2] = 0;
        cases.push(c);
        for c in &cases {
            assert_ne!(stamp(c), s0);
        }
        // So does a piece arriving in a free slot, and a stale name left in a freed slot does not
        // hold the old stamp once the slot is freed.
        let mut arrived = base.clone();
        arrived[2 * SLOT..3 * SLOT].copy_from_slice(&sword);
        assert_ne!(stamp(&arrived), s0);
        // A freed slot's stale name and abilities still differ from a cleared slot: nothing is confused.
        let mut freed = vec![0u8; BYTES];
        freed[SLOT..2 * SLOT].copy_from_slice(&record(0x30, 1, 1, 0, 4, [0x8002, 0x8003, 0x8004, 0x8005]));
        assert_ne!(stamp(&cases[5]), stamp(&freed));

        // The same bytes in another table give the same stamp.
        let again = table(&[sword, record(0x30, 1, 1, 0, 4, [0x8002, 0x8003, 0x8004, 0x8005])]);
        assert_eq!(stamp(&again), s0);
    }

    #[test]
    fn nothing_is_kept_until_asked_for() {
        let mut out = [0u8; BYTES];
        assert!(!set_wanted(true), "off before the first ask");
        assert_eq!(generation(), (0, 0));
        assert!(copy_into(&mut out).is_none());
        assert!(set_wanted(false), "on after the ask");
        assert!(!set_wanted(false), "off again");
    }

    /// Lane B449 review: what the watch costs an update while nothing changed, the table read and the stamp, so
    /// the number is on record. Off, the observer returns at one atomic load and reads none of it. The bound is
    /// loose on purpose: a busy machine is several times slower than the microsecond or two this takes.
    #[test]
    fn an_update_with_nothing_changed_costs_microseconds() {
        let base = table(&[
            record(0x21, 0, 0, 0xff, 2, [0x8001, 0, 0xff, 0xffff]),
            record(0x30, 1, 1, 0, 4, [0x8002, 0x8003, 0x8004, 0x8005]),
        ]);
        let mut kept = [0u8; BYTES];
        const ROUNDS: u32 = 2_000;
        // Nothing here may be folded away: the copy's target and the stamp's input and result pass through black_box.
        let began = std::time::Instant::now();
        for _ in 0..ROUNDS {
            std::hint::black_box(&mut kept).copy_from_slice(&base);   // the table as the update left it (4,400 bytes)
            std::hint::black_box(stamp(std::hint::black_box(&kept)));          // the stamp over every slot's identity bytes
        }
        let ns = began.elapsed().as_nanos() / u128::from(ROUNDS);
        assert!(ns > 0, "the work was folded away: {ns} ns is not a measurement");
        println!("equipment watch: {ns} ns an update with nothing changed (the table read and the stamp)");
        assert!(ns < 20_000, "the watch costs {ns} ns an update: far more than a read and a hash should");
    }
}
