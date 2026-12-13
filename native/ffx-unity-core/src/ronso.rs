// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B270, ronso-hint).

//! Read-only reader for Kimahri's Ronso Rage state and per-enemy Lancet learn commands:
//!
//! - `joined`: `MsGetSavePlyJoin(3) != 0` (`g_PlySave[3] + 0x2c` bit 0, true whenever Kimahri is a
//!   party member, active or reserve).
//! - `in_battle`: active in the current battle (`g_BtlStatus != 0 && actor[3] + 0xdc8 != 0`).
//! - `rages`: Kimahri's learnt Ronso Rage command IDs, read through
//!   [`crate::status_overdrive::learned_overdrives_into`] (`STATUS_ROM` + `MsGetSaveCommand(3, id)`),
//!   the exact same source Triangle › Overdrive uses.
//! - `enemy_rages[k]` (`k = actor_index - 20`, `0..11`): the command ID enemy `20 + k` teaches via
//!   Lancet (`actor + 0xf88` -> `+6`, `u16`; `0` when absent or teaches none), the exact field
//!   `ffx-battle`'s Lancet transfer (`after_damage.rs`) reads.
//!
//! Never writes to guest memory and does no heap allocation on the hot path.

use ffx_battle::actor::bridge::{CHR_TOP, ms_get_chr};
use ffx_battle::menu::bridge::STATUS_ROM;
use ffx_battle::save::bridge::ms_get_save_ply_join;
use ffx_battle::state::bridge::STATUS as BATTLE_STATUS;
use ffx_bridge::Mem;

use crate::battle::{ACTORS, FIRST_MONSTER, Overlay, Source};
use crate::status_overdrive::{MAX_OVERDRIVE_TECHS, learned_overdrives_into};

/// Character index of Kimahri in `g_PlySave` and battle actors (`0..18`).
pub const KIMAHRI: u8 = 3;
/// Maximum number of learnt Ronso Rage command IDs returned (FFX has 12).
pub const MAX_RAGES: usize = MAX_OVERDRIVE_TECHS;
/// Maximum number of enemy actor slots (`20..31`, matching `crate::battle`).
pub const MAX_ENEMIES: usize = (ACTORS - FIRST_MONSTER) as usize;

/// Header written by `ffxu_ronso_record` (`native/include/ffx_unity_core.h`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
#[repr(C)]
pub struct Header {
    /// 1 when the game's kernel/save tables were read; 0 otherwise.
    pub valid: u32,
    /// 1 when Kimahri is a party member (active or reserve: `MsGetSavePlyJoin(3) != 0`).
    pub joined: u32,
    /// 1 when Kimahri is active on the battlefield in the current battle (`+0xdc8 != 0`).
    pub in_battle: u32,
    /// Number of learnt Ronso Rage command IDs written into the `rages` buffer.
    pub rage_count: u32,
}

/// Complete read-only Ronso Rage snapshot (stack-allocated, zero heap allocations).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Snapshot {
    pub header: Header,
    pub rages: [u16; MAX_RAGES],
    pub enemy_rages: [u16; MAX_ENEMIES],
}

/// Reads Kimahri's party/battle status, learnt Ronso Rages, and each active enemy's Lancet command
/// from guest memory (read-only).
#[must_use]
pub fn read<S: Source>(source: &S) -> Snapshot {
    let mut mem = Overlay::new(source);
    if STATUS_ROM.get(&mem) == 0 {
        return Snapshot::default();
    }
    let mut snap = Snapshot::default();
    snap.header.valid = 1;
    snap.header.joined = u32::from(ms_get_save_ply_join(&mem, u32::from(KIMAHRI)) != 0);
    let count = learned_overdrives_into(&mut mem, KIMAHRI, &mut snap.rages);
    #[allow(clippy::cast_possible_truncation)] // at most MAX_RAGES (32)
    {
        snap.header.rage_count = count as u32;
    }

    if BATTLE_STATUS.get(&mem) != 0 && CHR_TOP.get(&mem) != 0 {
        let kimahri_actor = ms_get_chr(&mem, u32::from(KIMAHRI));
        snap.header.in_battle = u32::from(mem.read::<u8>(kimahri_actor.wrapping_add(0xdc8)) != 0);
        for (k, slot) in snap.enemy_rages.iter_mut().enumerate() {
            #[allow(clippy::cast_possible_truncation)] // k < MAX_ENEMIES (11)
            let actor = ms_get_chr(&mem, FIRST_MONSTER + k as u32);
            if mem.read::<u8>(actor.wrapping_add(0xdc8)) == 0 {
                continue;
            }
            let loot: u32 = mem.read(actor.wrapping_add(0xf88));
            if loot != 0 {
                *slot = mem.read::<u16>(loot.wrapping_add(6));
            }
        }
    }
    snap
}

#[cfg(test)]
mod tests {
    use std::collections::HashMap;

    use ffx_battle::actor::ACTOR_SIZE;
    use ffx_battle::save::bridge::{PLY_SAVE, SHARED_COMMANDS};
    use ffx_battle::save::PLY_SAVE_SIZE;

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

    /// Installs a minimal `STATUS_ROM` Excel table listing Kimahri's 12 Ronso Rages (`0x3068..=0x3073`).
    fn install_status_rom(m: &mut FakeMem) {
        let rom = 0x0410_0000u32;
        m.w32(STATUS_ROM.sym, rom);
        // Excel header: 1 segment, first=0, last=0, stride=4, data_off=0x14
        m.w16(rom, 1);
        m.w16(rom + 0x08, 0);
        m.w16(rom + 0x0a, 0);
        m.w16(rom + 0x0c, 4);
        m.w32(rom + 0x10, 0x14);
        let list = rom + 0x14;
        // Include another character's entry first to ensure filtering by chr == 3 works.
        m.w8(list, 0); // Tidus
        m.w8(list + 1, 0);
        m.w16(list + 2, 0x3060);
        for (k, cmd) in (0x3068u16..=0x3073).enumerate() {
            let at = list + ((k + 1) as u32) * 4;
            m.w8(at, KIMAHRI);
            m.w8(at + 1, 0);
            m.w16(at + 2, cmd);
        }
        // Terminator byte 0xff
        m.w8(list + 13 * 4, 0xff);
    }

    #[test]
    fn unreadable_before_status_rom_loads() {
        let m = FakeMem::default();
        let snap = read(&m);
        assert_eq!(snap.header.valid, 0);
        assert_eq!(snap.header.joined, 0);
        assert_eq!(snap.header.in_battle, 0);
        assert_eq!(snap.header.rage_count, 0);
    }

    #[test]
    fn reads_joined_in_battle_rages_and_enemy_lancet_commands() {
        let mut m = FakeMem::default();
        install_status_rom(&mut m);

        // Before Kimahri joins: joined=0, in_battle=0, rages empty.
        let s0 = read(&m);
        assert_eq!(s0.header.valid, 1);
        assert_eq!(s0.header.joined, 0);
        assert_eq!(s0.header.in_battle, 0);
        assert_eq!(s0.header.rage_count, 0);

        // Kimahri joins (ply_save[3] + 0x2c bit 0 = 1) with Jump (0x3068) learnt.
        let ply3 = PLY_SAVE.sym + u32::from(KIMAHRI) * PLY_SAVE_SIZE;
        m.w8(ply3 + 0x2c, 1);
        // 0x3068 -> shared word 0 bit 8 (0x3068 - 0x3060 = 8).
        m.w16(SHARED_COMMANDS.sym, 1u16 << 8);

        let s1 = read(&m);
        assert_eq!(s1.header.joined, 1);
        assert_eq!(s1.header.in_battle, 0);
        assert_eq!(s1.header.rage_count, 1);
        assert_eq!(&s1.rages[..1], &[0x3068]);

        // Enter battle: Kimahri in reserve (+0xdc8 = 0), enemy 20 teaches Fire Breath (0x3069),
        // enemy 21 teaches nothing (0), enemy 22 has null loot pointer, enemy 23 inactive (+0xdc8 = 0).
        let top = 0x0500_0000u32;
        m.w32(CHR_TOP.sym, top);
        m.w32(BATTLE_STATUS.sym, 1);
        let e20 = top + 20 * ACTOR_SIZE;
        let loot20 = 0x0600_0000u32;
        m.w8(e20 + 0xdc8, 1);
        m.w32(e20 + 0xf88, loot20);
        m.w16(loot20 + 6, 0x3069);

        let e21 = top + 21 * ACTOR_SIZE;
        let loot21 = 0x0600_0200u32;
        m.w8(e21 + 0xdc8, 1);
        m.w32(e21 + 0xf88, loot21);
        m.w16(loot21 + 6, 0);

        let e22 = top + 22 * ACTOR_SIZE;
        m.w8(e22 + 0xdc8, 1);
        m.w32(e22 + 0xf88, 0);

        let e23 = top + 23 * ACTOR_SIZE;
        let loot23 = 0x0600_0400u32;
        m.w8(e23 + 0xdc8, 0);
        m.w32(e23 + 0xf88, loot23);
        m.w16(loot23 + 6, 0x3070);

        let s2 = read(&m);
        assert_eq!(s2.header.joined, 1);
        assert_eq!(s2.header.in_battle, 0);
        assert_eq!(s2.enemy_rages[0], 0x3069);
        assert_eq!(s2.enemy_rages[1], 0);
        assert_eq!(s2.enemy_rages[2], 0);
        assert_eq!(s2.enemy_rages[3], 0);

        // Swap Kimahri in (+0xdc8 = 1) and simulate Lancet learning Fire Breath (0x3069) + Nova (0x3073).
        let k_actor = top + u32::from(KIMAHRI) * ACTOR_SIZE;
        m.w8(k_actor + 0xdc8, 1);
        m.w16(SHARED_COMMANDS.sym, (1u16 << 8) | (1u16 << 9)); // 0x3068, 0x3069
        m.w16(SHARED_COMMANDS.sym + 2, 1u16 << 3); // 0x3073 (word 1 bit 3)

        let s3 = read(&m);
        assert_eq!(s3.header.in_battle, 1);
        assert_eq!(s3.header.rage_count, 3);
        assert_eq!(&s3.rages[..3], &[0x3068, 0x3069, 0x3073]);
    }

    #[test]
    fn game_data_ronso_rage_census_matches_status_rom() {
        let Some(dir) = crate::test_support::game_dir("ronso::game_data_ronso_rage_census_matches_status_rom")
        else {
            return;
        };
        crate::editor_mod::with_game(&dir, "en", |ctx| {
            // 1. Read Kimahri's Ronso Rages from kernel/st_number.bin (file 0x1d: STATUS_ROM).
            let status_path = ctx
                .game
                .archive
                .entries()
                .iter()
                .map(|e| e.path.as_str())
                .find(|p| {
                    p.starts_with("ffx_ps2/ffx/master/jppc/battle/kernel/")
                        && (p.ends_with("/st_number.bin") || p.ends_with("/status_rom.bin"))
                })
                .ok_or_else(|| {
                    let names: Vec<&str> = ctx
                        .game
                        .archive
                        .entries()
                        .iter()
                        .map(|e| e.path.as_str())
                        .filter(|p| p.starts_with("ffx_ps2/ffx/master/jppc/battle/kernel/"))
                        .collect();
                    format!("no st_number.bin; kernel files: {names:?}")
                })?
                .to_owned();
            let status_bytes = ctx.game.original(&status_path)?;
            let status_table =
                ffx_kernel::Table::parse(&status_bytes).map_err(|e| format!("{status_path}: {e}"))?;
            let mut status_rages = Vec::new();
            if let Some(rec) = status_table.record(0) {
                for &chunk in rec.as_chunks::<4>().0 {
                    if chunk[0] == 0xff {
                        break;
                    }
                    if chunk[0] == KIMAHRI && chunk[1] == 0 {
                        status_rages.push(u16::from_le_bytes([chunk[2], chunk[3]]));
                    }
                }
            }
            if status_rages.is_empty() {
                for id in status_table.ids() {
                    if let Some(rec) = status_table.record(id)
                        && rec.len() >= 4
                        && rec[0] == KIMAHRI
                        && rec[1] == 0
                    {
                        status_rages.push(u16::from_le_bytes([rec[2], rec[3]]));
                    }
                }
            }
            assert_eq!(
                status_rages.len(),
                12,
                "expected 12 Ronso Rages in {status_path} for Kimahri, got {status_rages:?}"
            );

            let cmd_bytes = ctx
                .game
                .original("ffx_ps2/ffx/master/new_uspc/battle/kernel/command.bin")?;
            let cmd_table =
                ffx_kernel::Table::parse(&cmd_bytes).map_err(|e| format!("command.bin: {e}"))?;
            let cmd_name = |cmd: u16| -> String {
                let rec_id = cmd & 0x0fff;
                cmd_table
                    .string(rec_id, 0)
                    .map(|s| ctx.charset.decode(s))
                    .unwrap_or_else(|| format!("0x{cmd:04x}"))
            };

            // 2. Monster names from monster1..3.bin (English).
            let mut mon_tables = Vec::new();
            for name in ["monster1.bin", "monster2.bin", "monster3.bin"] {
                let path = format!("ffx_ps2/ffx/master/new_uspc/battle/kernel/{name}");
                let bytes = ctx.game.original(&path)?;
                mon_tables.push(
                    ffx_kernel::Table::parse(&bytes).map_err(|e| format!("{name}: {e}"))?,
                );
            }
            let mon_name = |mid: u16| -> String {
                for t in &mon_tables {
                    if let Some(s) = t.string(mid, 0) {
                        let decoded = ctx.charset.decode(s);
                        if !decoded.is_empty() {
                            return decoded;
                        }
                    }
                }
                format!("m{mid:03}")
            };

            // 3. Scan every mNNN.bin section 4 (+6 u16) in the archive.
            let mut teaching = Vec::new();
            for mid in 0u16..1000 {
                let path = ffx_monster::archive_path(mid);
                let Ok(bytes) = ctx.game.original(&path) else {
                    continue;
                };
                let Ok(mon) = ffx_monster::MonsterFile::parse(bytes) else {
                    continue;
                };
                let Some(spoils) = mon.section(ffx_monster::SPOILS) else {
                    continue;
                };
                if spoils.len() < 8 {
                    continue;
                }
                let rage = u16::from_le_bytes([spoils[6], spoils[7]]);
                if rage != 0 {
                    assert!(
                        status_rages.contains(&rage),
                        "m{mid:03} ({}) teaches 0x{rage:04x} which is not in Kimahri's status.bin list",
                        mon_name(mid)
                    );
                    teaching.push((mid, mon_name(mid), rage, cmd_name(rage)));
                }
            }
            assert!(
                teaching.len() >= 20,
                "expected at least 20 teaching monsters, found {}",
                teaching.len()
            );
            let mut taught_rages: Vec<u16> = teaching.iter().map(|t| t.2).collect();
            taught_rages.sort_unstable();
            taught_rages.dedup();
            eprintln!(
                "ronso census: {} status.bin rages ({:?}), {} teaching monsters across {} distinct rages",
                status_rages.len(),
                status_rages
                    .iter()
                    .map(|&c| format!("0x{c:04x}={}", cmd_name(c)))
                    .collect::<Vec<_>>(),
                teaching.len(),
                taught_rages.len()
            );
            for (mid, mname, rage, rname) in &teaching {
                eprintln!("  m{mid:03} | {mname} | 0x{rage:04x} | {rname}");
            }
            Ok(())
        })
        .expect("ronso census failed");
    }
}
