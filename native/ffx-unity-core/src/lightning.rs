// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B248, thunder-plains).

//! The Thunder Plains' lightning dodges, as the game's own event scripts count them (the owner, 2026-12-10: a counter
//! of the bolts dodged, under the minimap). The plains' events `ka/kami0000` (worker 12) and `ka/kami0300` (worker 18)
//! keep them in the script's variables (`*0x0112a0a4`, 32-bit words: `ffx_system::msg::bridge::SCRIPT_VARS`): every
//! bolt adds one to `v15`; a bolt dodged adds one to `v31`, the run in progress, and to `v16`, the total; a bolt that
//! hits sets `v31` back to 0; `v17` keeps the longest run. The Agency's message (`ka/kami0100`) reports the strikes,
//! the total and the longest run. Nothing is written to the game.

use crate::battle::Source;

/// The script's variables (`*0x0112a0a4`): one 32-bit word each.
pub const SCRIPT_VARS: u32 = 0x0112_a0a4;
/// The bolts so far (`v15`).
pub const STRIKES: u32 = 15;
/// The bolts dodged in all (`v16`).
pub const DODGED: u32 = 16;
/// The longest run of dodged bolts (`v17`).
pub const BEST: u32 = 17;
/// The run in progress (`v31`).
pub const STREAK: u32 = 31;

/// The counters, as the C ABI hands them out (`ffxu_lightning_record`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(C)]
pub struct Record {
    /// 1 when the game runs and its variables were read; 0 otherwise (the rest is 0 then).
    pub known: u32,
    pub strikes: i32,
    pub dodged: i32,
    pub best: i32,
    pub streak: i32,
}

/// Reads the counters. A variable table that is not mapped (no game, a load in progress) is not known.
#[must_use]
pub fn read<S: Source>(src: &S) -> Record {
    let mut at = [0u8; 4];
    let mut words = [0u8; (STREAK as usize + 1) * 4];
    if !src.read(SCRIPT_VARS, &mut at) || !src.read(u32::from_le_bytes(at), &mut words) {
        return Record::default();
    }
    let word = |i: u32| {
        let b = &words[(i * 4) as usize..(i * 4 + 4) as usize];
        i32::from_le_bytes([b[0], b[1], b[2], b[3]])
    };
    Record {
        known: 1,
        strikes: word(STRIKES),
        dodged: word(DODGED),
        best: word(BEST),
        streak: word(STREAK),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::HashMap;

    /// The game's memory: a byte map. Reading an address that is not in it fails, as an unmapped page does.
    #[derive(Default)]
    struct Mem(HashMap<u32, u8>);
    impl crate::battle::Source for Mem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            if !self.0.contains_key(&addr) {
                return false;
            }
            for (i, b) in out.iter_mut().enumerate() {
                *b = self.0.get(&(addr + i as u32)).copied().unwrap_or(0);
            }
            true
        }
    }

    fn memory(table: Option<u32>, words: &[(u32, i32)]) -> Mem {
        let mut m = Mem::default();
        if let Some(table) = table {
            for (i, b) in table.to_le_bytes().iter().enumerate() {
                m.0.insert(SCRIPT_VARS + i as u32, *b);
            }
            for i in 0..(STREAK + 1) * 4 {
                m.0.insert(table + i, 0);
            }
            for &(i, value) in words {
                for (k, b) in value.to_le_bytes().iter().enumerate() {
                    m.0.insert(table + i * 4 + k as u32, *b);
                }
            }
        }
        m
    }

    #[test]
    fn the_counters_are_the_scripts_variables() {
        let m = memory(Some(0x0200_0000), &[(15, 37), (16, 21), (17, 12), (31, 7)]);
        assert_eq!(
            read(&m),
            Record { known: 1, strikes: 37, dodged: 21, best: 12, streak: 7 }
        );
        // a bolt that hits: the run in progress back to 0, the rest kept
        let m = memory(Some(0x0200_0000), &[(15, 38), (16, 21), (17, 12), (31, 0)]);
        assert_eq!(read(&m).streak, 0);
        assert_eq!(read(&m).dodged, 21);
    }

    #[test]
    fn without_a_variable_table_nothing_is_known() {
        assert_eq!(read(&memory(None, &[])), Record::default(), "no table pointer");
        let mut m = memory(None, &[]);
        for (i, b) in 0x7f00_0000u32.to_le_bytes().iter().enumerate() {
            m.0.insert(SCRIPT_VARS + i as u32, *b);
        }
        assert_eq!(read(&m), Record::default(), "a table that is not mapped");
        assert_eq!(read(&memory(None, &[])), Record::default(), "no pointer at all");
        // neighbours are not the counters
        let m = memory(Some(0x0200_0000), &[(14, 99), (18, 99), (30, 99), (32, 99)]);
        assert_eq!(
            read(&m),
            Record { known: 1, strikes: 0, dodged: 0, best: 0, streak: 0 }
        );
    }
}
