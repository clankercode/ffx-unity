// Copyright (c) 2026 the gd-ffx contributors (Yutamago et al.)
// SPDX-License-Identifier: MIT OR Apache-2.0
// Ported from gd-ffx at dc64581.

//! The battle maps a field map's random encounters use, read from the
//! game's memory (ffx-rust's docs/formats/battle.md, "The encounter
//! table", and docs/formats/ps2-disc.md), for loading the next battle's
//! map ahead (docs/architecture.md, "Map transitions").
//!
//! - The encounter table (`btl.bin`, read at the start by `MsBtlListInit`):
//!   the fields at `*0x0112a9c8` (14 bytes each: `i16` map number, `i16`
//!   the block's offset, `i16` the first formation, the name), their count
//!   at `0x0112a9d0` (an `i16`: the word's upper half holds something else), the blocks at `*0x0112a9cc` (`u8` formations, `u8`
//!   groups, then each group: `u8` n, `u16` battle map, `u8` encounter
//!   rate (0: no random encounters), `u8` weight total, n pairs). A map's
//!   field is the first with its number (`MsBtlListFieldNum`), the number
//!   being `g_SaveData + 4` (the map a random encounter looks up,
//!   `TkGetNowEventJumpMapNo`), not the event map at `+0`.
//! - A group's battle map: its low ten bits a number, `0x400` a battle map
//!   (CD directory 0x1a) else a field map (0x13); the map is files `2 n`
//!   and `2 n + 1` of the directory (`yiBattleMapRead`/`yiFieldMapRead`),
//!   whose file numbers start at the directory's entry of `cdrom.fid`
//!   (`g_CdLib + 0x2c`, an `i16` per directory) and whose names are in
//!   `cdrom.fnd` (`g_CdLib + 0x30`: `u32` count, `count + 1` `u32` offsets
//!   from the table's start, then the `host0:/ffx/master/...` paths;
//!   `PcFileName_00a42c00`).

use std::sync::Arc;

use ffx_bridge::Mem as _;
use ffx_host::arena::{Arena, ArenaMem};
use ffx_host::exec::Shared;

const FIELDS: u32 = 0x0112_a9c8;
const BLOCKS: u32 = 0x0112_a9cc;
const FIELD_COUNT: u32 = 0x0112_a9d0;
const FIELD_SIZE: u32 = 14;
/// `g_SaveData + 4`: `now_eventjump_map_no`.
const JUMP_MAP: u32 = 0x0112_ca94;
/// `g_CdLib_FidTable`, `g_CdLib_NameTable`.
const FID_TABLE: u32 = 0x0231_0c6c;
const NAME_TABLE: u32 = 0x0231_0c70;
/// The CD directories of battle and field maps.
const BATTLE_MAPS: u32 = 0x1a;
const FIELD_MAPS: u32 = 0x13;

/// One group of a field's encounters.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Group {
    /// The group's battle map word (`0x400` a battle map, low ten bits
    /// its number).
    pub map: u16,
    /// Its encounter rate (0: no random encounters).
    pub rate: u8,
    /// The map's first file's name in `cdrom.fnd` (empty without one).
    pub file: String,
    /// Lane B614: its formations: each one's number and the weight the roll gives it now (the high nibble).
    pub formations: Vec<(u8, u8)>,
}

/// The map a random encounter looks up now (`g_SaveData + 4`) and its
/// field's groups; `None` before the table is read, or for a map without
/// a field.
#[must_use]
pub fn current(shared: &Shared) -> Option<(u16, Vec<Group>)> {
    let mem = Mem::new(shared.arena());
    let map: u16 = mem.get(JUMP_MAP)?;
    Some((map, groups(&mem, map)?))
}

/// Lane B614: the game has read its encounter table.
#[must_use]
pub fn ready(arena: &Arc<Arena>) -> bool {
    let mem = Mem::new(arena);
    let set = |at: u32| mem.get::<u32>(at).is_some_and(|v| v != 0);
    set(FIELDS) && set(BLOCKS) && mem.get::<u16>(FIELD_COUNT).is_some_and(|n| n != 0)
}

/// Lane B614: the groups of encounter map `map` in the game's own table; `None` for a map without a field, or
/// before the table is read. Map 0 is no map (`MsBtlListFieldNum`).
#[must_use]
pub fn of_map(arena: &Arc<Arena>, map: u16) -> Option<Vec<Group>> {
    if map == 0 {
        return None;
    }
    groups(&Mem::new(arena), map)
}

/// Lane B614: the encounter map a room's random battles roll by, and its groups, from the room's entrance table
/// (`Classic::room_entrances`): the first entrance's map the game's own table has. No room of the game leads to two (a
/// test on the player's archive says so). `None` for a room without random battles, or before the table is read.
#[must_use]
pub fn zone_of(arena: &Arc<Arena>, entrances: &[u16]) -> Option<(u16, Vec<Group>)> {
    entrances.iter().find_map(|&map| Some((map, of_map(arena, map)?)))
}

/// Lane B614: whether the game's own table has formation `label & 0xffff` on encounter map `label >> 16`, as
/// `MsFldGetScene` looks a battle's label up. `None` before the table is read: nobody can tell.
///
/// **For whoever starts a battle by a label another player sent** (lane B611, `bs.begin(label, first_strike)` and
/// `apply_start`): ask this first, on the game thread, right before `MsBattleLabelExe`. The game's function answers -1
/// for an unknown label as for a good one and starts nothing. The first strike goes through `battle_sync::drive`, which
/// puts the player's own setting back once the load has taken it: `g_BtlFirstAttackSet` has that one writer.
#[must_use]
pub fn has_label(arena: &Arc<Arena>, label: u32) -> Option<bool> {
    if !ready(arena) {
        return None;
    }
    let (map, formation) = ((label >> 16) as u16, label & 0xffff);
    Some(
        of_map(arena, map)
            .is_some_and(|g| g.iter().any(|g| g.formations.iter().any(|&(id, _)| u32::from(id) == formation))),
    )
}

/// Lane B614: the label (`map << 16 | formation`) of what a roll picked: the field's place in the table, the group and the
/// formation's place in it. `None` past the table's ends, or before it is read.
#[must_use]
pub fn label_of(arena: &Arc<Arena>, field: i16, group: u8, slot: u8) -> Option<u32> {
    let mem = Mem::new(arena);
    let fields: u32 = mem.get(FIELDS)?;
    let field = u32::try_from(field).ok()?;
    if fields == 0 || field >= u32::from(mem.get::<u16>(FIELD_COUNT)?) {
        return None;
    }
    let map: i16 = mem.get(fields + field * FIELD_SIZE)?;
    let map = u16::try_from(map).ok()?;
    let (id, _) = *groups(&mem, map)?.get(usize::from(group))?.formations.get(usize::from(slot))?;
    Some(u32::from(map) << 16 | u32::from(id))
}

/// What `MsBtlListFieldNum` and `MsBtlListGroup` find for map `map`.
fn groups(mem: &Mem, map: u16) -> Option<Vec<Group>> {
    let fields: u32 = mem.get(FIELDS)?;
    let blocks: u32 = mem.get(BLOCKS)?;
    let count = u32::from(mem.get::<u16>(FIELD_COUNT)?);
    if fields == 0 || blocks == 0 || count == 0 || count > 0x400 {
        return None;
    }
    let field = (0..count)
        .map(|i| fields + i * FIELD_SIZE)
        .find(|&f| mem.get::<i16>(f) == Some(map.cast_signed()))?;
    let block = blocks.wrapping_add(u32::from(mem.get::<i16>(field + 2)?.cast_unsigned()));
    let n_groups: u8 = mem.get(block + 1)?;
    let mut at = block + 2;
    let mut out = Vec::new();
    for _ in 0..n_groups {
        let n: u8 = mem.get(at)?;
        let lo: u8 = mem.get(at + 1)?;
        let hi: u8 = mem.get(at + 2)?;
        let word = u16::from_le_bytes([lo, hi]);
        let rate: u8 = mem.get(at + 3)?;
        let formations = (0..u32::from(n))
            .map(|k| Some((mem.get(at + 5 + 2 * k)?, mem.get::<u8>(at + 6 + 2 * k)? >> 4)))
            .collect::<Option<Vec<_>>>()?;
        out.push(Group {
            map: word,
            rate,
            file: map_file(mem, word).unwrap_or_default(),
            formations,
        });
        at += 5 + 2 * u32::from(n);
    }
    Some(out)
}

/// The name of the first file of map word `word` (`cdrom.fnd`).
fn map_file(mem: &Mem, word: u16) -> Option<String> {
    let dir = if word & 0x400 != 0 {
        BATTLE_MAPS
    } else {
        FIELD_MAPS
    };
    let fid: u32 = mem.get(FID_TABLE)?;
    let first: i16 = mem.get(fid + 2 * dir)?;
    if first < 0 || fid == 0 {
        return None;
    }
    let number = u32::from(first.cast_unsigned()) + 2 * u32::from(word & 0x3ff);
    file_name(mem, number)
}

/// Entry `n` of `cdrom.fnd`.
fn file_name(mem: &Mem, n: u32) -> Option<String> {
    let table: u32 = mem.get(NAME_TABLE)?;
    if table == 0 {
        return None;
    }
    let count: u32 = mem.get(table)?;
    if n >= count {
        return None;
    }
    let from: u32 = mem.get(table + 4 + 4 * n)?;
    let to: u32 = mem.get(table + 8 + 4 * n)?;
    if to <= from || to - from > 0x200 {
        return None;
    }
    let bytes: Vec<u8> = (from..to)
        .map_while(|o| mem.get::<u8>(table + o).filter(|&b| b != 0))
        .collect();
    Some(String::from_utf8_lossy(&bytes).into_owned())
}

/// The level a map file's path names, as the scene names its levels
/// (`World.level`): `/btlmap/<area>/<map>/` or `/map/<area>/<map>/`
/// (`host0:/ffx/master/jppc/btlmap/cdsp/cdsp00_a/...` is
/// `/btlmap/cdsp/cdsp00_a/`).
#[must_use]
pub fn level_of(path: &str) -> Option<String> {
    let parts: Vec<&str> = path.split('/').collect();
    let at = parts.iter().position(|p| *p == "btlmap" || *p == "map")?;
    let (area, map) = (parts.get(at + 1)?, parts.get(at + 2)?);
    if area.is_empty() || map.is_empty() || at + 3 >= parts.len() {
        return None;
    }
    Some(format!("/{}/{area}/{map}/", parts[at]))
}

/// The game's memory, read where it is mapped.
struct Mem {
    arena: Arc<Arena>,
}

impl Mem {
    fn new(arena: &Arc<Arena>) -> Self {
        Self {
            arena: Arc::clone(arena),
        }
    }

    fn get<T: ffx_bridge::Value>(&self, at: u32) -> Option<T> {
        if !self.arena.is_mapped(at, std::mem::size_of::<T>()) {
            return None;
        }
        let mem = ArenaMem {
            arena: Arc::clone(&self.arena),
        };
        Some(mem.read(at))
    }
}

#[cfg(test)]
pub(crate) mod tests {
    use super::*;
    use ffx_host::exec::Exec;

    /// Puts an encounter table into `e`'s memory: map 50 (one group, event only) and map 70 (two groups; the second:
    /// rate 5, formations 4 and 9 at weights 3 and 7).
    pub(crate) fn put_table(e: &Exec) {
        const TABLE: u32 = 0x0200_1000;
        const BLOCK: u32 = 0x0200_1100;
        let mut mem = e.mem();
        for (i, (map, offset)) in [(50i16, 0i16), (70, 0x20)].into_iter().enumerate() {
            mem.write(TABLE + i as u32 * FIELD_SIZE, map);
            mem.write(TABLE + i as u32 * FIELD_SIZE + 2, offset);
        }
        for (at, bytes) in [
            (0, &[1u8, 1, /**/ 1, 0x02, 0x04, 0, 0, /**/ 77, 0x00][..]),
            (0x20, &[3, 2, /**/ 1, 0x01, 0x04, 0, 1, /**/ 0, 0x11, /**/ 2, 0x03, 0x04, 5, 10, /**/ 4, 0x33, 9, 0x77]),
        ] {
            for (k, b) in bytes.iter().enumerate() {
                mem.write(BLOCK + at + k as u32, *b);
            }
        }
        mem.write(FIELDS, TABLE);
        mem.write(BLOCKS, BLOCK);
        mem.write(FIELD_COUNT, 2u16);
    }

    #[test]
    fn a_label_is_looked_up_in_the_games_own_table() {
        let e = crate::test_support::test_exec(ffx_host::table::Table::new());
        let arena = e.arena();
        assert_eq!(has_label(arena, 70 << 16 | 9), None, "before the table is read nobody can tell");
        assert_eq!(label_of(arena, 0, 0, 0), None);
        assert!(!ready(arena));
        put_table(&e);
        assert!(ready(arena));
        let g = of_map(arena, 70).expect("map 70");
        assert_eq!(g.iter().map(|g| g.rate).collect::<Vec<_>>(), [0, 5]);
        assert_eq!(g[1].formations, [(4, 3), (9, 7)]);
        assert_eq!(of_map(arena, 0), None);
        assert_eq!(of_map(arena, 71), None);
        for (label, there) in [
            (70 << 16, true),
            (70 << 16 | 4, true),
            (70 << 16 | 9, true),
            (70 << 16 | 1, false), // a place in the group is no formation number
            (50 << 16 | 77, true), // an event's battle, which no step leads to
            (70 << 16 | 77, false),
            (70 << 16 | 0x109, false),
            (9, false),
            (u32::MAX, false),
        ] {
            assert_eq!(has_label(arena, label), Some(there), "{label:#x}");
        }
        assert_eq!(zone_of(arena, &[71, 71, 70]).map(|(map, g)| (map, g.len())), Some((70, 2)));
        assert_eq!(zone_of(arena, &[71, 0]), None);
        assert_eq!(zone_of(arena, &[]), None);
        assert_eq!(label_of(arena, 1, 1, 1), Some(70 << 16 | 9));
        assert_eq!(label_of(arena, 0, 0, 0), Some(50 << 16 | 77));
        for (field, group, slot) in [(-1, 0, 0), (2, 0, 0), (1, 2, 0), (1, 1, 2)] {
            assert_eq!(label_of(arena, field, group, slot), None, "{field} {group} {slot}");
        }
    }

    #[test]
    fn a_map_files_level_is_the_folder_under_its_area() {
        assert_eq!(
            level_of("host0:/ffx/master/jppc/btlmap/cdsp/cdsp00_a/bin/mapout.vpa").as_deref(),
            Some("/btlmap/cdsp/cdsp00_a/")
        );
        assert_eq!(
            level_of("host0:/ffx/master/jppc/map/bsil/bsil02/x").as_deref(),
            Some("/map/bsil/bsil02/")
        );
        assert_eq!(level_of("host0:/ffx/master/jppc/event/x"), None);
        assert_eq!(level_of("host0:/ffx/master/jppc/map/bsil"), None);
    }
}
