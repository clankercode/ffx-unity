// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B248, thunder-plains).

//! The Thunder Plains' lightning dodges, as the game's own event scripts count them (the owner, 2026-12-10: a counter
//! of the bolts dodged, under the minimap). The plains' events count every bolt, every bolt dodged and the longest run
//! in the save's script area (storage 0, `u16`s at `+0x210`, `+0x212`, `+0x214`), and the run in progress in the
//! event's own block (storage 6): a bolt that hits sets it back to 0. The Agency's record message (`ka/kami0100`) reads
//! the same three save words. Each event numbers these variables its own way:
//!
//! | event | bolts | dodged | best | run |
//! | --- | --- | --- | --- | --- |
//! | `ka/kami0000` (south plains) | `v15` | `v16` | `v17` | `v31` |
//! | `ka/kami0300` (north plains) | `v17` | `v18` | `v19` | `v30` |
//! | `ka/kami0100` (the Agency) | `v34` | `v35` | `v36` | none |
//!
//! Variables are found the way the VM finds them (`AtelGetVarAdrs` → `AtelGetRealVarAdrs`, `0x0086c2e0`): through the
//! event's variable table (ctrl work 0's script block, worker 0's header `+0x14`), each 8-byte descriptor giving the
//! type, the storage area and the offset; storage 0 is ctrl work 0's `+0x2c` (the save's script area), storage 6 the
//! block's `+0x20` + the block. Nothing is written to the game.

use ffx_script::vm::{block, ctrl, header, var};

use crate::battle::Source;

/// The ctrl works (`ffx_script::vm::bridge::CTRL_WORKS`); 0 runs the field's event.
const CTRL_WORKS: u32 = 0x0132_5ba0;
/// `g_EventName`: the running event's name (NUL-terminated ASCII, e.g. `ka/kami0000`).
const EVENT_NAME: u32 = 0x023c_bc60;
const EVENT_NAME_BYTES: usize = 32;

/// Where one event keeps the counters: its variable numbers for the bolts, the bolts dodged, the longest run and
/// the run in progress (`None` where the event has none).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Layout {
    pub strikes: u32,
    pub dodged: u32,
    pub best: u32,
    pub streak: Option<u32>,
}

/// The south plains (`ka/kami0000`, room kami00).
pub const SOUTH: Layout = Layout { strikes: 15, dodged: 16, best: 17, streak: Some(31) };
/// The north plains (`ka/kami0300`, room kami03).
pub const NORTH: Layout = Layout { strikes: 17, dodged: 18, best: 19, streak: Some(30) };
/// The Travel Agency (`ka/kami0100`): its record message reads the three save words; no run in progress there.
pub const AGENCY: Layout = Layout { strikes: 34, dodged: 35, best: 36, streak: None };

impl Layout {
    /// The layout of the event named `name` (`ka/kami0000`, NUL-padded), `None` for any other event.
    #[must_use]
    pub fn of_event(name: &[u8]) -> Option<Layout> {
        let end = name.iter().position(|&b| b == 0).unwrap_or(name.len());
        let name = &name[..end];
        match name.rsplit(|&b| b == b'/').next().unwrap_or(name) {
            b"kami0000" => Some(SOUTH),
            b"kami0300" => Some(NORTH),
            b"kami0100" => Some(AGENCY),
            _ => None,
        }
    }
}

/// The counters, as the C ABI hands them out (`ffxu_lightning_record`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(C)]
pub struct Record {
    /// 1 where a plains or Agency event runs and its variables were read; 0 otherwise (the rest is 0 then).
    pub known: u32,
    pub strikes: i32,
    pub dodged: i32,
    pub best: i32,
    pub streak: i32,
}

fn rd<const N: usize, S: Source>(src: &S, addr: u32) -> Option<[u8; N]> {
    let mut b = [0u8; N];
    (addr != 0 && src.read(addr, &mut b)).then_some(b)
}

fn rd_u32<S: Source>(src: &S, addr: u32) -> Option<u32> {
    rd::<4, S>(src, addr).map(u32::from_le_bytes)
}

fn rd_u16<S: Source>(src: &S, addr: u32) -> Option<u16> {
    rd::<2, S>(src, addr).map(u16::from_le_bytes)
}

/// The running event's script block and variable table.
struct Vars {
    block: u32,
    table: u32,
    storage0: u32,
}

impl Vars {
    fn find<S: Source>(src: &S) -> Option<Vars> {
        let blk = rd_u32(src, CTRL_WORKS + ctrl::BLOCK)?;
        if rd_u16(src, blk + block::WORKERS)? == 0 {
            return None;
        }
        let h0 = rd_u32(src, blk + block::HEADERS)?;
        let table = blk.wrapping_add(rd_u32(src, blk.wrapping_add(h0) + header::VARS)?);
        let storage0 = rd_u32(src, CTRL_WORKS + ctrl::STORAGE0)?;
        Some(Vars { block: blk, table, storage0 })
    }

    /// Variable `n`'s first element, widened to `i32`; `None` when its type isn't an integer, its storage isn't 0 or
    /// 6, or memory isn't mapped.
    fn get<S: Source>(&self, src: &S, n: u32) -> Option<i32> {
        let word = rd_u32(src, self.table.wrapping_add(n * var::SIZE) + var::WORD)?;
        let base = match var::storage(word) {
            0 => self.storage0,
            6 => self.block.wrapping_add(rd_u32(src, self.block + block::STORAGE6)?),
            _ => return None,
        };
        let at = base.wrapping_add(var::offset(word));
        Some(match var::kind(word) {
            var::U8 => i32::from(rd::<1, S>(src, at)?[0]),
            var::I8 => i32::from(i8::from_le_bytes(rd::<1, S>(src, at)?)),
            var::U16 => i32::from(rd_u16(src, at)?),
            var::I16 => i32::from(i16::from_le_bytes(rd::<2, S>(src, at)?)),
            var::U32 | var::I32 => i32::from_le_bytes(rd::<4, S>(src, at)?),
            _ => return None,
        })
    }
}

/// Reads the counters of the running event. Any other event, a load in progress or memory that isn't mapped: not
/// known.
#[must_use]
pub fn read<S: Source>(src: &S) -> Record {
    let Some(name) = rd::<EVENT_NAME_BYTES, S>(src, EVENT_NAME) else { return Record::default() };
    let Some(layout) = Layout::of_event(&name) else { return Record::default() };
    let Some(vars) = Vars::find(src) else { return Record::default() };
    let (Some(strikes), Some(dodged), Some(best)) =
        (vars.get(src, layout.strikes), vars.get(src, layout.dodged), vars.get(src, layout.best))
    else {
        return Record::default();
    };
    let streak = match layout.streak {
        Some(n) => match vars.get(src, n) {
            Some(v) => v,
            None => return Record::default(),
        },
        None => 0,
    };
    Record { known: 1, strikes, dodged, best, streak }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    /// The game's memory: a byte map. Reading a byte that is not in it fails, as an unmapped page does.
    #[derive(Default)]
    struct Mem(RefCell<HashMap<u32, u8>>);
    impl Mem {
        fn put(&self, at: u32, b: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, v) in b.iter().enumerate() {
                m.insert(at + i as u32, *v);
            }
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
    }
    impl Source for Mem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, slot) in out.iter_mut().enumerate() {
                match m.get(&(addr + i as u32)) {
                    Some(b) => *slot = *b,
                    None => return false,
                }
            }
            true
        }
    }

    const BLOCK: u32 = 0x0400_0040;
    const HEADER0: u32 = 0x200;
    const TABLE_OFF: u32 = 0x1000;
    const ST6_OFF: u32 = 0x0004_8ef0;
    const SAVE: u32 = 0x0112_ca90;
    /// The message system's pointer the lane's first reader took for the variables (`*0x0112a0a4`).
    const MSG_VARS: u32 = 0x0112_a0a4;

    /// The words the game's scripts give these variables (dumped from the event files): `u16` (type 2) in storage 0
    /// at `+0x210/0x212/0x214`, the run `u16` in storage 6 (`+0x12` in kami0000, `+0x10` in kami0300).
    fn word(kind: u32, storage: u32, off: u32) -> u32 {
        (kind << 28) | (storage << 25) | off
    }

    /// A running event `name` whose variable table is `layout`'s, with the save words and the run set; every other
    /// variable 0..64 is a storage-6 neighbour holding 999 so a wrong number shows.
    fn game(name: &[u8], layout: Layout, strikes: u16, dodged: u16, best: u16, streak: u16) -> Mem {
        let m = Mem::default();
        let mut n = [0u8; EVENT_NAME_BYTES];
        n[..name.len()].copy_from_slice(name);
        m.put(EVENT_NAME, &n);
        m.u32(CTRL_WORKS + ctrl::BLOCK, BLOCK);
        m.u32(CTRL_WORKS + ctrl::STORAGE0, SAVE);
        m.u16(BLOCK + block::WORKERS, 64);
        m.u32(BLOCK + block::HEADERS, HEADER0);
        m.u32(BLOCK + HEADER0 + header::VARS, TABLE_OFF);
        m.u32(BLOCK + block::STORAGE6, ST6_OFF);
        for v in 0..64u32 {
            let w = if v == layout.strikes {
                word(var::U16, 0, 0x210)
            } else if v == layout.dodged {
                word(var::U16, 0, 0x212)
            } else if v == layout.best {
                word(var::U16, 0, 0x214)
            } else if Some(v) == layout.streak {
                word(var::U16, 6, 0x12)
            } else {
                m.u16(BLOCK + ST6_OFF + 0x100 + 2 * v, 999);
                word(var::U16, 6, 0x100 + 2 * v)
            };
            m.u32(BLOCK + TABLE_OFF + v * var::SIZE, w);
            m.u16(BLOCK + TABLE_OFF + v * var::SIZE + var::LENGTH, 1);
        }
        m.u16(SAVE + 0x210, strikes);
        m.u16(SAVE + 0x212, dodged);
        m.u16(SAVE + 0x214, best);
        m.u16(BLOCK + ST6_OFF + 0x12, streak);
        // the message system's pointer, as a live game has it: pointing at other numbers
        m.u32(MSG_VARS, 0x0200_0000);
        for i in 0..64u32 {
            m.u32(0x0200_0000 + 4 * i, 777);
        }
        m
    }

    #[test]
    fn each_event_reads_its_own_variable_numbers_from_the_save_and_the_block() {
        let m = game(b"ka/kami0000", SOUTH, 37, 21, 12, 7);
        assert_eq!(read(&m), Record { known: 1, strikes: 37, dodged: 21, best: 12, streak: 7 });
        let m = game(b"ka/kami0300", NORTH, 40, 22, 12, 1);
        assert_eq!(read(&m), Record { known: 1, strikes: 40, dodged: 22, best: 12, streak: 1 });
        // the Agency: the save's words, no run in progress
        let m = game(b"ka/kami0100", AGENCY, 40, 22, 12, 5);
        assert_eq!(read(&m), Record { known: 1, strikes: 40, dodged: 22, best: 12, streak: 0 });
    }

    #[test]
    fn the_north_plains_numbers_are_not_the_south_ones() {
        // kami0300 laid out as kami0000 would put v15..v17 elsewhere: reading the north event with the south's
        // numbers gives the neighbours (999), so the layouts must differ
        let m = game(b"ka/kami0300", NORTH, 40, 22, 12, 1);
        let south_numbers = Vars::find(&m).unwrap().get(&m, SOUTH.strikes);
        assert_eq!(south_numbers, Some(999));
        assert_eq!(read(&m).strikes, 40);
    }

    #[test]
    fn a_hit_resets_only_the_run_and_values_past_i16_stay_unsigned() {
        let m = game(b"ka/kami0000", SOUTH, 38, 21, 12, 0);
        assert_eq!(read(&m), Record { known: 1, strikes: 38, dodged: 21, best: 12, streak: 0 });
        let m = game(b"ka/kami0000", SOUTH, 40_000, 1, 1, 1);
        assert_eq!(read(&m).strikes, 40_000, "u16 words widen without a sign");
    }

    #[test]
    fn other_events_and_unmapped_memory_are_not_known() {
        let m = game(b"ka/kami0200", SOUTH, 1, 1, 1, 1);
        assert_eq!(read(&m), Record::default(), "another event");
        let m = game(b"bl/bltz0000", SOUTH, 1, 1, 1, 1);
        assert_eq!(read(&m), Record::default(), "blitzball");
        assert_eq!(read(&Mem::default()), Record::default(), "nothing mapped");
        // the block present but the save area not mapped (a load in progress)
        let m = game(b"ka/kami0000", SOUTH, 1, 1, 1, 1);
        m.u32(CTRL_WORKS + ctrl::STORAGE0, 0x7f00_0000);
        assert_eq!(read(&m), Record::default(), "save area not mapped");
        // no workers yet
        let m = game(b"ka/kami0000", SOUTH, 1, 1, 1, 1);
        m.u16(BLOCK + block::WORKERS, 0);
        assert_eq!(read(&m), Record::default(), "empty block");
    }

    #[test]
    fn event_names_match_on_the_base_name_only() {
        assert_eq!(Layout::of_event(b"ka/kami0000\0junk"), Some(SOUTH));
        assert_eq!(Layout::of_event(b"kami0300"), Some(NORTH));
        assert_eq!(Layout::of_event(b"ka/kami0100"), Some(AGENCY));
        assert_eq!(Layout::of_event(b"ka/kami00000"), None);
        assert_eq!(Layout::of_event(b""), None);
    }

    /// The layouts against the game's own event files: each event's counter variables have the words the reader
    /// expects (storage 0 `u16` at `+0x210/0x212/0x214`, the run in storage 6), and the plains' scripts add to them
    /// (game-gated).
    #[test]
    fn the_layouts_match_the_games_event_scripts() {
        let Some(dir) = crate::test_support::game_dir("lightning::the_layouts_match_the_games_event_scripts") else {
            return;
        };
        let imp = ffx_import::Importer::open(&dir).expect("open importer");
        let table = imp.map_table();
        for (name, layout) in [("kami0000", SOUTH), ("kami0300", NORTH), ("kami0100", AGENCY)] {
            let e = table
                .levels
                .iter()
                .flat_map(|l| l.events.iter())
                .find(|e| e.name.eq_ignore_ascii_case(name))
                .unwrap_or_else(|| panic!("{name} in the map table"));
            let c = ffx_script::Container::parse(imp.read(&e.script).expect("event script")).expect("container");
            let v = |n: u32| c.script.variable(0, u16::try_from(n).unwrap()).expect("variable").0;
            assert_eq!(v(layout.strikes), word(var::U16, 0, 0x210), "{name} bolts");
            assert_eq!(v(layout.dodged), word(var::U16, 0, 0x212), "{name} dodged");
            assert_eq!(v(layout.best), word(var::U16, 0, 0x214), "{name} best");
            if let Some(n) = layout.streak {
                assert_eq!(var::storage(v(n)), 6, "{name} run: the event's block");
                assert_eq!(var::kind(v(n)), var::U16, "{name} run: u16");
            }
        }
    }
}
