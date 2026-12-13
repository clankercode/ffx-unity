// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B291, capture-helper). Shared with lane B289 (arena-ui): the arena reader lives here once.

//! Read-only reader for the monster arena's captures and the party's Capture weapons:
//!
//! - `captures[i]` (`0..LIST_ROWS`): how many times arena fiend `i` was captured (`MsGetMonsterCapture(i)`,
//!   `g_SaveData` `CAPTURES`, `0..=10`).
//! - `areas[i]` / `species[i]`: the arena list the game itself counts with (`AtelCheckCaptMonster`, `0x00872aa0`:
//!   [`LIST_ROWS`] rows of 8 bytes at `0x00c86708`, `NkzGetMonsterListNum` = 139). Row `+4` is the area the fiend
//!   lives in (mode 1; the Area Conquest areas are `2..=14`, the arena's own creations `100..=102`), row `+2` its
//!   species group (mode 0; `1001..=1015`, `1000` for none). Read from the running game, never shipped.
//! - `party[k]` / `party_capture[k]` (`k < 3`): the first three party members (in battle the battle party,
//!   `BATTLE_PARTY` `0x0112c895`; outside it the save's front line, `IN_PARTY` `0x011307e8`), and whether each one's
//!   equipped weapon (`g_PlySave[chr] + 0x2d` -> `g_Equipment` slot, abilities at `+0x0e..+0x16`) has Capture
//!   (`0x807a`, `ffx_battle::gear::CAPTURE`).
//! - `enemy_arena[k]` (`k = actor_index - 20`, `0..11`): which arena fiend enemy `20 + k` is (`actor + 0x6d6`, the
//!   index `MsMonsterCapture` adds to; [`NONE`] when the enemy is absent, inactive or not an arena fiend).
//!
//! The game's Area Conquest rule (`nagi0700`'s Area Conquest check, `CheckCaptMonster(area, 1)`): an area is done
//! when every arena fiend of the area was captured at least once. `ModState.AreaProgress` counts it the same way.
//!
//! Never writes to guest memory and does no heap allocation.

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::save::bridge::{CAPTURES, EQUIPMENT, IN_PARTY, PLY_SAVE};
use ffx_battle::save::{EQUIPMENT_SIZE, EQUIPMENT_SLOTS, PLY_SAVE_SIZE, PLAYERS};
use ffx_battle::state::bridge::STATUS as BATTLE_STATUS;
use ffx_bridge::{Global, Mem};

use crate::battle::{ACTORS, FIRST_MONSTER, Overlay, Source};

/// The arena list's rows (`NkzGetMonsterListNum`, `0x00a5cb20`: 139).
pub const LIST_ROWS: usize = 0x8b;
/// The arena list (`AtelCheckCaptMonster`'s table, 8 bytes a row).
const ARENA_LIST: u32 = 0x00c8_6708;
const ROW_BYTES: u32 = 8;
/// The battle's party: three `u8` slots (`ffx_battle::save::bridge::BATTLE_PARTY`, 0xff empty).
const BATTLE_PARTY: Global<[u8; 3]> = Global::new(0x0112_c895);
/// The Capture auto-ability (`ffx_battle::gear::CAPTURE`).
pub const CAPTURE_ABILITY: u16 = 0x807a;
/// Most captures the arena keeps of one fiend (`ffx_battle::save::CAPTURE_MAX`).
pub const CAPTURE_MAX: u8 = 10;
/// Party members the brief counts: the first three (the battle's active slots).
pub const MEMBERS: usize = 3;
/// Enemy actor slots (`20..31`, matching `crate::battle`).
pub const MAX_ENEMIES: usize = (ACTORS - FIRST_MONSTER) as usize;
/// `enemy_arena` / party value for "none".
pub const NONE: u16 = 0xffff;

/// Header written by `ffxu_capture_record` (`native/include/ffx_unity_core.h`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(C)]
pub struct Header {
    /// 1 when the save and the arena list were read; 0 otherwise (everything else is 0 then).
    pub valid: u32,
    /// 1 in battle (`g_BtlStatus != 0` with actors loaded): `party` is the battle party.
    pub in_battle: u32,
    /// 1 when one of the first three party members has a Capture weapon equipped.
    pub capture_ready: u32,
    /// Rows written into `captures` / `areas` / `species` ([`LIST_ROWS`] unless the buffers are shorter).
    pub rows: u32,
}

/// The whole read-only snapshot (stack-allocated, zero heap allocations).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Snapshot {
    pub header: Header,
    pub party: [u8; MEMBERS],
    pub party_capture: [u8; MEMBERS],
    pub captures: [u8; LIST_ROWS],
    pub areas: [u8; LIST_ROWS],
    pub species: [u16; LIST_ROWS],
    pub enemy_arena: [u16; MAX_ENEMIES],
}

impl Default for Snapshot {
    fn default() -> Self {
        Self {
            header: Header::default(),
            party: [0xff; MEMBERS],
            party_capture: [0; MEMBERS],
            captures: [0; LIST_ROWS],
            areas: [0; LIST_ROWS],
            species: [0; LIST_ROWS],
            enemy_arena: [NONE; MAX_ENEMIES],
        }
    }
}

/// An area's Area Conquest progress: `(captured at least once, fiends in the area)`. The runtime counts the same
/// way from the copied rows (`ModState.AreaProgress`); this one pins the rule in the tests.
#[cfg(test)]
#[must_use]
pub fn area_progress(snap: &Snapshot, area: u8) -> (u32, u32) {
    let mut done = 0;
    let mut total = 0;
    for (i, &a) in snap.areas.iter().enumerate() {
        if a != area {
            continue;
        }
        total += 1;
        if snap.captures[i] >= 1 {
            done += 1;
        }
    }
    (done, total)
}

/// Whether character `chr`'s equipped weapon has Capture.
fn weapon_has_capture<M: Mem>(mem: &M, chr: u8) -> bool {
    if u32::from(chr) >= PLAYERS {
        return false;
    }
    let ply = PLY_SAVE.ptr(mem).addr + u32::from(chr) * PLY_SAVE_SIZE;
    let slot = u32::from(mem.read::<u8>(ply.wrapping_add(0x2d)));
    if slot >= EQUIPMENT_SLOTS {
        return false;
    }
    let gear = EQUIPMENT.ptr(mem).addr + slot * EQUIPMENT_SIZE;
    if mem.read::<u8>(gear.wrapping_add(2)) == 0 {
        return false;
    }
    (0..4u32).any(|k| mem.read::<u16>(gear.wrapping_add(0x0e + 2 * k)) == CAPTURE_ABILITY)
}

/// Reads the arena list, the captures, the first three party members' Capture weapons and each active enemy's arena
/// fiend from guest memory (read-only).
#[must_use]
pub fn read<S: Source>(source: &S) -> Snapshot {
    let mem = Overlay::new(source);
    let mut snap = Snapshot::default();
    let list = mem.rebase(ARENA_LIST);
    let mut any_area = false;
    for i in 0..LIST_ROWS {
        #[allow(clippy::cast_possible_truncation)] // i < LIST_ROWS (139)
        let row = list + (i as u32) * ROW_BYTES;
        let area = mem.read::<u16>(row.wrapping_add(4));
        snap.species[i] = mem.read::<u16>(row.wrapping_add(2));
        #[allow(clippy::cast_possible_truncation)] // area ids are below 0x100 (2..=14, 100..=102)
        {
            snap.areas[i] = if area < 0x100 { area as u8 } else { 0 };
        }
        any_area |= area != 0;
    }
    if !any_area {
        // The image isn't mapped (or not the game): nothing is known.
        return Snapshot::default();
    }
    snap.header.valid = 1;
    #[allow(clippy::cast_possible_truncation)]
    {
        snap.header.rows = LIST_ROWS as u32;
    }
    let caps = CAPTURES.ptr(&mem).addr;
    for (i, c) in snap.captures.iter_mut().enumerate() {
        #[allow(clippy::cast_possible_truncation)]
        let v = mem.read::<u8>(caps + i as u32);
        *c = v.min(CAPTURE_MAX);
    }

    let in_battle = BATTLE_STATUS.get(&mem) != 0 && CHR_TOP.get(&mem) != 0;
    snap.header.in_battle = u32::from(in_battle);
    snap.party = if in_battle {
        BATTLE_PARTY.get(&mem)
    } else {
        let at = IN_PARTY.ptr(&mem).addr;
        [mem.read::<u8>(at), mem.read::<u8>(at + 1), mem.read::<u8>(at + 2)]
    };
    for k in 0..MEMBERS {
        let has = weapon_has_capture(&mem, snap.party[k]);
        snap.party_capture[k] = u8::from(has);
        if has {
            snap.header.capture_ready = 1;
        }
    }

    if in_battle {
        for (k, slot) in snap.enemy_arena.iter_mut().enumerate() {
            #[allow(clippy::cast_possible_truncation)] // k < MAX_ENEMIES (11)
            let actor = ms_get_chr(&mem, FIRST_MONSTER + k as u32);
            if mem.read::<u8>(actor.wrapping_add(0xdc8)) == 0 {
                continue;
            }
            let id = mem.read::<u16>(actor.wrapping_add(0x6d6));
            if usize::from(id) < LIST_ROWS {
                *slot = id;
            }
        }
    }
    snap
}

#[cfg(test)]
mod tests {
    use std::collections::HashMap;

    use ffx_battle::actor::ACTOR_SIZE;

    use super::*;

    #[derive(Default)]
    struct FakeMem(HashMap<u32, u8>);

    impl FakeMem {
        fn w8(&mut self, addr: u32, v: u8) {
            self.0.insert(addr, v);
        }
        fn w16(&mut self, addr: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(addr.wrapping_add(i as u32), b);
            }
        }
        fn w32(&mut self, addr: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.w8(addr.wrapping_add(i as u32), b);
            }
        }
    }

    impl Source for FakeMem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, b) in out.iter_mut().enumerate() {
                *b = *self.0.get(&addr.wrapping_add(i as u32)).unwrap_or(&0);
            }
            true
        }
    }

    /// A made-up arena list: rows 0..3 in area 2, rows 3..5 in area 3, row 5 a creation (area 100), the rest 0.
    fn install_list(m: &mut FakeMem) {
        let areas = [2u16, 2, 2, 3, 3, 100];
        for (i, &a) in areas.iter().enumerate() {
            let row = ARENA_LIST + (i as u32) * ROW_BYTES;
            m.w16(row, (i + 1) as u16);
            m.w16(row + 2, 1000 + (i as u16 % 2));
            m.w16(row + 4, a);
        }
    }

    /// Gives character `chr` a weapon in equipment slot `slot` with the given abilities.
    fn equip(m: &mut FakeMem, chr: u8, slot: u8, abilities: [u16; 4]) {
        let ply = PLY_SAVE.sym + u32::from(chr) * PLY_SAVE_SIZE;
        m.w8(ply + 0x2d, slot);
        let gear = EQUIPMENT.sym + u32::from(slot) * EQUIPMENT_SIZE;
        m.w8(gear + 2, 1);
        for (k, a) in abilities.iter().enumerate() {
            m.w16(gear + 0x0e + 2 * k as u32, *a);
        }
    }

    #[test]
    fn nothing_known_without_the_arena_list() {
        let m = FakeMem::default();
        let s = read(&m);
        assert_eq!(s.header, Header::default());
        assert_eq!(s.enemy_arena, [NONE; MAX_ENEMIES]);
    }

    #[test]
    fn reads_list_captures_and_area_progress_by_the_at_least_once_rule() {
        let mut m = FakeMem::default();
        install_list(&mut m);
        m.w8(CAPTURES.sym, 10);
        m.w8(CAPTURES.sym + 1, 1);
        m.w8(CAPTURES.sym + 3, 0);
        m.w8(CAPTURES.sym + 4, 200); // corrupt: clamped to 10
        let s = read(&m);
        assert_eq!(s.header.valid, 1);
        assert_eq!(s.header.rows, LIST_ROWS as u32);
        assert_eq!(&s.areas[..6], &[2, 2, 2, 3, 3, 100]);
        assert_eq!(&s.species[..2], &[1000, 1001]);
        assert_eq!(&s.captures[..5], &[10, 1, 0, 0, 10]);
        // Area 2: rows 0 and 1 captured at least once, row 2 never -> 2/3.
        assert_eq!(area_progress(&s, 2), (2, 3));
        assert_eq!(area_progress(&s, 3), (1, 2));
        assert_eq!(area_progress(&s, 14), (0, 0));
    }

    #[test]
    fn field_party_capture_weapon_counts_only_the_first_three() {
        let mut m = FakeMem::default();
        install_list(&mut m);
        let at = IN_PARTY.sym;
        m.w8(at, 0);
        m.w8(at + 1, 4);
        m.w8(at + 2, 0xff);
        m.w8(at + 3, 5); // a fourth member (reserve) with Capture: never counted
        equip(&mut m, 0, 0, [0x8000, 0xff, 0xff, 0xff]);
        equip(&mut m, 5, 7, [CAPTURE_ABILITY, 0xff, 0xff, 0xff]);
        let s = read(&m);
        assert_eq!(s.header.in_battle, 0);
        assert_eq!(s.party, [0, 4, 0xff]);
        assert_eq!(s.party_capture, [0, 0, 0]);
        assert_eq!(s.header.capture_ready, 0);

        equip(&mut m, 4, 3, [0xff, 0xff, 0xff, CAPTURE_ABILITY]);
        let s = read(&m);
        assert_eq!(s.party_capture, [0, 1, 0]);
        assert_eq!(s.header.capture_ready, 1);
    }

    #[test]
    fn battle_uses_battle_party_and_reads_each_active_enemys_arena_fiend() {
        let mut m = FakeMem::default();
        install_list(&mut m);
        // Field front line has the Capture holder; the battle party does not.
        m.w8(IN_PARTY.sym, 5);
        equip(&mut m, 5, 7, [CAPTURE_ABILITY, 0xff, 0xff, 0xff]);
        let top = 0x0500_0000u32;
        m.w32(CHR_TOP.sym, top);
        m.w32(BATTLE_STATUS.sym, 1);
        for (k, c) in [0u8, 1, 2].into_iter().enumerate() {
            m.w8(BATTLE_PARTY.sym + k as u32, c);
        }
        let e20 = top + 20 * ACTOR_SIZE;
        m.w8(e20 + 0xdc8, 1);
        m.w16(e20 + 0x6d6, 4);
        let e21 = top + 21 * ACTOR_SIZE;
        m.w8(e21 + 0xdc8, 1);
        m.w16(e21 + 0x6d6, 0xff); // not an arena fiend
        let e22 = top + 22 * ACTOR_SIZE;
        m.w8(e22 + 0xdc8, 0); // inactive
        m.w16(e22 + 0x6d6, 2);

        let s = read(&m);
        assert_eq!(s.header.in_battle, 1);
        assert_eq!(s.party, [0, 1, 2]);
        assert_eq!(s.header.capture_ready, 0);
        assert_eq!(&s.enemy_arena[..4], &[4, NONE, NONE, NONE]);

        equip(&mut m, 2, 9, [0xff, CAPTURE_ABILITY, 0xff, 0xff]);
        let s = read(&m);
        assert_eq!(s.party_capture, [0, 0, 1]);
        assert_eq!(s.header.capture_ready, 1);
    }

    #[test]
    fn empty_equipment_slot_is_no_capture_weapon() {
        let mut m = FakeMem::default();
        install_list(&mut m);
        m.w8(IN_PARTY.sym, 1);
        equip(&mut m, 1, 6, [CAPTURE_ABILITY, 0xff, 0xff, 0xff]);
        m.w8(EQUIPMENT.sym + 6 * EQUIPMENT_SIZE + 2, 0); // the slot holds nothing
        assert_eq!(read(&m).header.capture_ready, 0);
        m.w8(PLY_SAVE.sym + PLY_SAVE_SIZE + 0x2d, 0xff); // no weapon
        assert_eq!(read(&m).header.capture_ready, 0);
    }
}
