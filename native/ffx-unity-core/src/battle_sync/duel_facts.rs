// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane mp-duel-engine).

//! What a player's game knows of their own team before a duel: the live save block, and the two of its tables the level
//! sync works with. The sync itself is C#'s (`PvpSync`, `PvpSave.Team`), after the desktop multiplayer mod's
//! (`Game/PvpGame.cs`, public domain), which asks the same tables through the same function.

use ffx_bridge::{Global, Mem};
use ffx_kernel::bridge::{A_ABILITY, excel_data};

use super::{SAVE_BLOCK, SAVE_BLOCK_LEN};

/// `g_AbmapNodeKinds`: the kinds of a sphere grid's nodes, read with the grid.
const NODE_KINDS: Global<u32> = Global::new(0x01a8_60e0);
/// `g_BtlAbilityMap`: what the game itself made of the grid, 0x1c bytes a character.
const ABILITY_MAP: u32 = 0x0113_5e00;
const MAP_LEN: usize = 7 * 0x1c;

/// The records told of each table.
const RECORDS: usize = 256;
const KIND: usize = 4;
const GEAR: usize = 8;
/// [`tables`]: the kinds, the auto-abilities, the game's own sums, and which of the two tables were there.
pub const TABLES_LEN: usize = RECORDS * (KIND + GEAR) + MAP_LEN + 4;

/// The live save block into `out`.
pub fn save(mem: &impl Mem, out: &mut [u8; SAVE_BLOCK_LEN]) {
    mem.read_bytes(SAVE_BLOCK, out);
}

/// `ffxu_battle_sync_duel_facts`' second block, little-endian: for each of 256 node kinds its stats (u16) and how much
/// (u8), 4 bytes; for each of 256 auto-abilities its percent (u8), at 2 its stats and at 4 its flags (u16), 8 bytes; the
/// game's own sums; and a u32, bit 0 the kinds were there, bit 1 the abilities. An ID a table does not have is answered as
/// the game answers it: with the first record.
pub fn tables(mem: &impl Mem) -> [u8; TABLES_LEN] {
    let mut out = [0u8; TABLES_LEN];
    let (kinds, rest) = out.split_at_mut(RECORDS * KIND);
    let (gear, rest) = rest.split_at_mut(RECORDS * GEAR);
    let (map, there) = rest.split_at_mut(MAP_LEN);
    let (kinds_at, gear_at) = (NODE_KINDS.get(mem), A_ABILITY.get(mem));
    if kinds_at != 0 {
        for (to, id) in kinds.chunks_mut(KIND).zip(0..) {
            let r = excel_data(mem, id, kinds_at).0;
            mem.read_bytes(r.wrapping_add(0x10), &mut to[..2]);
            mem.read_bytes(r.wrapping_add(0x14), &mut to[2..3]);
        }
    }
    if gear_at != 0 {
        for (to, id) in gear.chunks_mut(GEAR).zip(0..) {
            let r = excel_data(mem, id, gear_at).0;
            mem.read_bytes(r.wrapping_add(0x55), &mut to[..1]);
            mem.read_bytes(r.wrapping_add(0x56), &mut to[2..4]);
            mem.read_bytes(r.wrapping_add(0x64), &mut to[4..6]);
        }
    }
    mem.read_bytes(ABILITY_MAP, map);
    there[0] = u8::from(kinds_at != 0) | u8::from(gear_at != 0) << 1;
    out
}

#[cfg(test)]
mod tests {
    use super::super::tests::{fresh, game};
    use super::*;

    /// A table of the IDs 0 to 2, each record `size` bytes that count up from its ID.
    fn table(mem: &mut impl Mem, at: u32, size: u16) {
        mem.write(at, 1u16);
        for (o, v) in [(8, 0u16), (10, 2), (12, size), (14, 3 * size)] {
            mem.write(at + o, v);
        }
        mem.write(at + 16, 20u32);
        for i in 0..3 * u32::from(size) {
            mem.write(at + 20 + i, (i / u32::from(size) * 0x20 + i % u32::from(size)) as u8);
        }
    }

    #[test]
    fn the_tables_are_told_as_the_game_answers() {
        let _one = fresh();
        let e = game();
        let mut mem = e.mem();
        let none = tables(&mem);
        assert_eq!(none[TABLES_LEN - 4..], [0; 4], "neither table is there");
        assert!(none[..RECORDS * (KIND + GEAR)].iter().all(|&b| b == 0));
        let at = e.shared().arena().map_anywhere(0x0300_0000, 0x1000, "tables").expect("memory");
        table(&mut mem, at, 0x18);
        table(&mut mem, at + 0x400, 0x70);
        NODE_KINDS.set(&mut mem, at);
        A_ABILITY.set(&mut mem, at + 0x400);
        mem.write(ABILITY_MAP + 0x1c * 6 + 0x1b, 0x77u8);
        let t = tables(&mem);
        let kind = |k: usize| &t[KIND * k..][..KIND];
        assert_eq!([kind(0), kind(2)], [&[0x10, 0x11, 0x14, 0], &[0x50, 0x51, 0x54, 0]]);
        let gear = |k: usize| &t[RECORDS * KIND + GEAR * k..][..GEAR];
        assert_eq!([gear(0), gear(1)], [&[0x55, 0, 0x56, 0x57, 0x64, 0x65, 0, 0], &[0x75, 0, 0x76, 0x77, 0x84, 0x85, 0, 0]]);
        assert_eq!((kind(3), gear(255)), (kind(0), gear(0)), "one it does not have: the first");
        assert_eq!((t[TABLES_LEN - 5], &t[TABLES_LEN - 4..]), (0x77, &[3, 0, 0, 0][..]));
        let mut block = [0; SAVE_BLOCK_LEN];
        save(&mem, &mut block);
        assert!((0..SAVE_BLOCK_LEN).all(|k| block[k] == (k * 31 % 251) as u8));
    }
}
