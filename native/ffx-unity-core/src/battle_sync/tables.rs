// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B611, mp-battle-api).

//! A digest of the battle tables, for two games to compare before they share a battle: another table is another battle.

use ffx_bridge::{Global, Mem};
use ffx_kernel::bridge::{A_ABILITY, COMMAND, ITEM, MON_MAGIC1, MON_MAGIC2};

/// What a command does, from whoever: the party's, the monsters', the items', and what a piece of equipment does.
const TABLES: [Global<u32>; 5] = [COMMAND, MON_MAGIC1, MON_MAGIC2, ITEM, A_ABILITY];
/// A table: the segments' count (u16), and from 8 a descriptor of 12 bytes for each: the first and the last id, a
/// record's size and the records' length (u16 each), and where they are in the table (u32).
const SEGMENTS: u32 = 8;
const DESCRIPTOR: u32 = 12;
/// A record begins with four references into the table's strings (name, help and their second forms). They differ with the
/// language, and in nothing else do two languages' tables differ.
const STRINGS: usize = 16;

/// FNV-1a 32 over every table's records without their string references; 0 while the game has not read them all, or where
/// one is no table.
pub fn data_hash(mem: &impl Mem) -> u32 {
    let mut h = super::FNV_OFFSET;
    let mut record = Vec::new();
    for table in TABLES {
        let at = table.get(mem);
        let segments = if at == 0 { 0 } else { u32::from(mem.read::<u16>(at)) };
        if !(1..=SEGMENTS).contains(&segments) {
            return 0;
        }
        for k in 0..segments {
            let d = at + 8 + DESCRIPTOR * k;
            let [first, last, size, len] = [0, 2, 4, 6].map(|o| mem.read::<u16>(d + o));
            if usize::from(size) <= STRINGS || last < first || u32::from(size) * u32::from(last - first + 1) != u32::from(len) {
                return 0;
            }
            for word in [first, last, size] {
                h = super::fnv1a(h, &word.to_le_bytes());
            }
            let records = at.wrapping_add(mem.read(d + 8));
            record.resize(usize::from(size), 0);
            for r in 0..u32::from(last - first) + 1 {
                mem.read_bytes(records.wrapping_add(r * u32::from(size)), &mut record);
                h = super::fnv1a(h, &record[STRINGS..]);
            }
        }
    }
    h.max(1)
}

#[cfg(test)]
mod tests {
    use super::*;

    const RECORD: u32 = 20;

    /// Five tables of one segment with three records of 20 bytes.
    fn game() -> ffx_host::exec::Exec {
        let e = super::super::tests::game();
        let mut mem = e.mem();
        let base = e.shared().arena().map_anywhere(0x0300_0000, 0x1000, "tables").expect("memory");
        for (t, table) in (0u32..).zip(TABLES) {
            let at = base + 0x100 * t;
            table.set(&mut mem, at);
            mem.write(at, 1u16);
            for (o, v) in [(8, 0u16), (10, 2), (12, 20), (14, 60)] {
                mem.write(at + o, v);
            }
            mem.write(at + 16, 20u32);
            for i in 0..3 * RECORD {
                mem.write(at + 20 + i, (t * 7 + i) as u8);
            }
        }
        e
    }

    #[test]
    fn the_digest_knows_every_record_and_no_language() {
        let _one = super::super::tests::fresh();
        let e = game();
        let mut mem = e.mem();
        let whole = data_hash(&mem);
        assert_ne!(whole, 0);
        assert_eq!(data_hash(&mem), whole);
        for table in TABLES {
            let records = table.get(&mem) + 20;
            for i in 0..3 * RECORD {
                let was: u8 = mem.read(records + i);
                mem.write(records + i, was ^ 0x40);
                let same = data_hash(&mem) == whole;
                assert_eq!(same, i % RECORD < 16, "byte {i}: only the string references may differ");
                mem.write(records + i, was);
            }
        }
        assert_eq!(data_hash(&mem), whole);
    }

    #[test]
    fn a_table_that_is_not_there_yet_has_no_digest() {
        let _one = super::super::tests::fresh();
        let e = game();
        let mut mem = e.mem();
        for table in TABLES {
            let at = table.get(&mem);
            table.set(&mut mem, 0);
            assert_eq!(data_hash(&mem), 0);
            table.set(&mut mem, at);
            // no segment, a hundred, records that do not fill the length, a record that is all references, ids backwards
            for (o, bad) in [(0, 0u16), (0, 100), (14, 61), (12, 16), (8, 3)] {
                let was: u16 = mem.read(at + o);
                mem.write(at + o, bad);
                assert_eq!(data_hash(&mem), 0, "{o} {bad}");
                mem.write(at + o, was);
            }
        }
        assert_ne!(data_hash(&mem), 0);
    }
}
