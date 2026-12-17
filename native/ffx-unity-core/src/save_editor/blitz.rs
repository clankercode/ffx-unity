// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B518, save-editor-5): the blitzball players of the save editor.

//! Slice 5 of the save editor (lane B518): blitzball player levels, tech slots, learned techs and the five equipped
//! tech slots. A section of [`super`] on the same queue, gate and C ABI as slices 1, 2 and 4.
//!
//! Save layout (offsets from `g_SaveData`, `upstream/ffx-rust/docs/formats/save.md`):
//! - **Team sizes** (`TEAM_SIZES_OFFSET` `0x0c74`, 6 × `u8`): team 5 is the Besaid Aurochs; the stadium refuses a match
//!   while `[5] < 6`, and a team holds at most [`ROSTER_SLOTS`] (`8`) players. Read-only here: this slice edits no
//!   roster entry or team size.
//! - **Team rosters** (`TEAM_ROSTERS_OFFSET` `0x1606`, 6 × 8 × `u8`): player ids `0..=59`; a slot past the team's
//!   size holds [`EMPTY_ROSTER`] (`60`).
//! - **Learned techs** (`LEARNED_PAGE1_OFFSET` `0x11ec` and `LEARNED_PAGE2_OFFSET` `0x12dc`, 60 × `u32`): tech `1..=30`
//!   is bit `tech` of page 1; tech `31..=60` is bit `tech - 30` of page 2. Bit 0 of page 1 is set in some shipped
//!   saves and is no tech: every write keeps all other bits as they were.
//! - **Equipped techs** (`EQUIPPED_OFFSET` `0x1452`, 60 × 5 × `u8`): empty is `0` (`0xff` is also empty to the game).
//! - **Tech slots in use** (`SLOTS_OFFSET` `0x157e`, 60 × `u8`): the game sets it from the level after a match, and a
//!   new level always sets it again here: `0` below level 3, then `1..=5` from levels 3, 7, 12, 20 and 30
//!   ([`level_slots`]).
//! - **Levels** (`LEVELS_OFFSET` `0x15ba`, 60 × `u8`): edited in `1..=99`.
//!
//! Every write is exact bytes: only the byte or bytes of the requested field change, plus the tech slot count that a
//! level sets and (when forgetting an equipped tech) the equipped slots holding that tech. Equipped techs must be
//! learned and their slot must be within the slot count in use; a level change leaves the equipped bytes as they are
//! (some shipped saves carry a leftover past the count, which the game ignores).

use serde_json::{Value, json};

use super::{SAVE_DATA_BASE, SaveBackend, SaveEdit, game_loaded, read_u8, read_u32};
use crate::battle::Source;

/// Offsets relative to `g_SaveData` (`SAVE_DATA_BASE`).
pub const TEAM_SIZES_OFFSET: u32 = 0x0c74;
pub const TEAM_ROSTERS_OFFSET: u32 = 0x1606;
pub const LEARNED_PAGE1_OFFSET: u32 = 0x11ec;
pub const LEARNED_PAGE2_OFFSET: u32 = 0x12dc;
pub const EQUIPPED_OFFSET: u32 = 0x1452;
pub const SLOTS_OFFSET: u32 = 0x157e;
pub const LEVELS_OFFSET: u32 = 0x15ba;

pub const PLAYERS: u8 = 60;
pub const TEAMS: u8 = 6;
pub const ROSTER_SLOTS: u8 = 8;
/// The Besaid Aurochs' team index; the team the stadium refuses while its size is below 6.
pub const AUROCHS_TEAM: u8 = 5;
/// What an unused roster slot holds (past the team's size).
pub const EMPTY_ROSTER: u8 = 60;
/// Free agents' team id ([`crate::blitz_scorers::FREE_AGENT_TEAM`]).
pub const FREE_AGENT_TEAM: u8 = 0xff;
/// The team listing order: the Aurochs first, then teams 0..=4.
pub const TEAM_ORDER: [u8; TEAMS as usize] = [AUROCHS_TEAM, 0, 1, 2, 3, 4];
/// Tech ids `1..=60` (30 per learned page).
pub const TECH_FIRST: u8 = 1;
pub const TECH_LAST: u8 = 60;
/// The five equipped tech slots of a player.
pub const TECH_SLOTS: u8 = 5;
/// The levels at which the game gives the 1st..5th tech slot (after a match, and on each level edit here).
pub const SLOT_THRESHOLDS: [u8; 5] = [3, 7, 12, 20, 30];
pub const MIN_LEVEL: u8 = 1;
pub const MAX_LEVEL: u8 = 99;

/// The tech slot count the game sets from `level`: `0` below 3, then `1, 2, 3, 4, 5` from 3, 7, 12, 20 and 30.
#[must_use]
pub fn level_slots(level: u8) -> u8 {
    let mut n = 0u8;
    for threshold in SLOT_THRESHOLDS {
        if level >= threshold {
            n += 1;
        } else {
            break;
        }
    }
    n
}

fn addr(offset: u32) -> u32 {
    SAVE_DATA_BASE + offset
}

fn equip_offset(player: u8, slot: u8) -> u32 {
    EQUIPPED_OFFSET + u32::from(player) * u32::from(TECH_SLOTS) + u32::from(slot)
}

/// The `u32` word and bit mask that hold tech `tech` (`1..=60`) of player `player` (`0..=59`), relative to
/// `g_SaveData`.
#[must_use]
pub fn tech_bit(player: u8, tech: u8) -> Option<(u32, u32)> {
    if player >= PLAYERS {
        return None;
    }
    match tech {
        1..=30 => Some((LEARNED_PAGE1_OFFSET + 4 * u32::from(player), 1u32 << tech)),
        31..=60 => Some((LEARNED_PAGE2_OFFSET + 4 * u32::from(player), 1u32 << (tech - 30))),
        _ => None,
    }
}

// ---- Reads ----------------------------------------------------------------------------------------------------------

fn read_player_json(src: &impl Source, player: u8, team: u8) -> Option<Value> {
    let level = read_u8(src, addr(LEVELS_OFFSET + u32::from(player)))?;
    let slots = read_u8(src, addr(SLOTS_OFFSET + u32::from(player)))?;
    let mut equipped = Vec::new();
    for slot in 0..TECH_SLOTS {
        let raw = read_u8(src, addr(equip_offset(player, slot)))?;
        equipped.push(if raw == 0 || raw == 0xff { 0 } else { raw });
    }
    let p1 = read_u32(src, addr(LEARNED_PAGE1_OFFSET + 4 * u32::from(player)))?;
    let p2 = read_u32(src, addr(LEARNED_PAGE2_OFFSET + 4 * u32::from(player)))?;
    let mut learned = Vec::new();
    for tech in TECH_FIRST..=TECH_LAST {
        if learned_in((p1, p2), tech) {
            learned.push(tech);
        }
    }
    Some(json!({
        "player": player,
        "team": team,
        "level": level,
        "slots": slots,
        "slots_by_level": level_slots(level),
        "max_slots": TECH_SLOTS,
        "equipped": equipped,
        "learned": learned,
    }))
}

/// Whether the two learned-tech words hold tech `tech` (`1..=60`).
#[must_use]
pub fn learned_in(words: (u32, u32), tech: u8) -> bool {
    match tech {
        1..=30 => words.0 & (1u32 << tech) != 0,
        31..=60 => words.1 & (1u32 << (tech - 30)) != 0,
        _ => false,
    }
}

/// The blitzball section JSON, or `None` when no game is loaded: the six teams with the Aurochs (team 5) first, each
/// with its active players in roster order, then the free agents (players on no active roster).
#[must_use]
pub fn read_blitzball_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let mut sizes = [0u8; 6];
    for (t, size) in sizes.iter_mut().enumerate() {
        *size = read_u8(src, addr(TEAM_SIZES_OFFSET + t as u32))?;
    }
    let mut on_team = [false; 60];
    let mut teams = Vec::new();
    for team in TEAM_ORDER {
        let size = sizes[usize::from(team)];
        let active = size.min(ROSTER_SLOTS);
        let mut players = Vec::new();
        for slot in 0..active {
            let at = addr(TEAM_ROSTERS_OFFSET + u32::from(team) * u32::from(ROSTER_SLOTS) + u32::from(slot));
            let id = read_u8(src, at)?;
            if id == EMPTY_ROSTER || id >= PLAYERS {
                continue;
            }
            on_team[usize::from(id)] = true;
            players.push(read_player_json(src, id, team)?);
        }
        teams.push(json!({ "team": team, "size": size, "players": players }));
    }
    let mut free_agents = Vec::new();
    for player in 0..PLAYERS {
        if !on_team[usize::from(player)] {
            free_agents.push(read_player_json(src, player, FREE_AGENT_TEAM)?);
        }
    }
    Some(json!({ "players": PLAYERS, "teams": teams, "free_agents": free_agents }))
}

// ---- Edits ----------------------------------------------------------------------------------------------------------

fn blitz_u8(v: &Value, field: &str, min: u8, max: u8, op: &str) -> Result<u8, String> {
    let n = v
        .get(field)
        .and_then(Value::as_u64)
        .ok_or_else(|| format!("{op}: '{field}' must be a whole number {min}..={max}"))?;
    if n < u64::from(min) || n > u64::from(max) {
        return Err(format!("{op}: '{field}' {n} out of range ({min}..={max})"));
    }
    Ok(n as u8)
}

/// `{"op":"set_blitz_level","player":0..=59,"level":1..=99}`.
pub(super) fn parse_set_blitz_level(v: &Value) -> Result<SaveEdit, String> {
    let player = blitz_u8(v, "player", 0, PLAYERS - 1, "set_blitz_level")?;
    let level = blitz_u8(v, "level", MIN_LEVEL, MAX_LEVEL, "set_blitz_level")?;
    Ok(SaveEdit::SetBlitzLevel { player, level })
}

/// `{"op":"set_blitz_tech_learned","player":0..=59,"tech":1..=60,"learned":bool}`.
pub(super) fn parse_set_blitz_tech_learned(v: &Value) -> Result<SaveEdit, String> {
    let player = blitz_u8(v, "player", 0, PLAYERS - 1, "set_blitz_tech_learned")?;
    let tech = blitz_u8(v, "tech", TECH_FIRST, TECH_LAST, "set_blitz_tech_learned")?;
    let learned = v
        .get("learned")
        .and_then(Value::as_bool)
        .ok_or_else(|| "set_blitz_tech_learned: 'learned' must be a boolean".to_string())?;
    Ok(SaveEdit::SetBlitzTechLearned { player, tech, learned })
}

/// `{"op":"set_blitz_equipped","player":0..=59,"slot":0..=4,"tech":0..=60}` (`0` clears the slot).
pub(super) fn parse_set_blitz_equipped(v: &Value) -> Result<SaveEdit, String> {
    let player = blitz_u8(v, "player", 0, PLAYERS - 1, "set_blitz_equipped")?;
    let slot = blitz_u8(v, "slot", 0, TECH_SLOTS - 1, "set_blitz_equipped")?;
    let tech = blitz_u8(v, "tech", 0, TECH_LAST, "set_blitz_equipped")?;
    Ok(SaveEdit::SetBlitzEquipped { player, slot, tech })
}

fn backend_u32(save: &mut impl SaveBackend, addr: u32) -> u32 {
    u32::from(save.read_byte(addr))
        | (u32::from(save.read_byte(addr + 1)) << 8)
        | (u32::from(save.read_byte(addr + 2)) << 16)
        | (u32::from(save.read_byte(addr + 3)) << 24)
}

/// Sets level and the tech slot count from the level: only `LEVELS[player]` and `SLOTS[player]` change.
pub(super) fn apply_set_blitz_level(
    save: &mut impl SaveBackend,
    player: u8,
    level: u8,
) -> Result<Value, String> {
    if player >= PLAYERS {
        return Err(format!("player {player} out of range (0..={})", PLAYERS - 1));
    }
    if !(MIN_LEVEL..=MAX_LEVEL).contains(&level) {
        return Err(format!("level {level} out of range ({MIN_LEVEL}..={MAX_LEVEL})"));
    }
    let level_addr = addr(LEVELS_OFFSET + u32::from(player));
    let slots_addr = addr(SLOTS_OFFSET + u32::from(player));
    let level_before = save.read_byte(level_addr);
    let slots_before = save.read_byte(slots_addr);
    let slots_after = level_slots(level);
    if level_before != level {
        save.write_byte(level_addr, level);
    }
    if slots_before != slots_after {
        save.write_byte(slots_addr, slots_after);
    }
    let level_after = save.read_byte(level_addr);
    let slots_read = save.read_byte(slots_addr);
    if level_after != level || slots_read != slots_after {
        return Err(format!("the save kept level {level_after} with {slots_read} tech slots"));
    }
    Ok(json!({
        "ok": true,
        "op": "set_blitz_level",
        "player": player,
        "level_before": level_before,
        "level_after": level_after,
        "slots_before": slots_before,
        "slots_after": slots_read,
        "changed": level_before != level_after || slots_before != slots_read,
    }))
}

/// Learns (`learned`) or forgets tech `tech` of `player`: one bit of one page word; forgetting a tech that is
/// equipped clears its equipped slots too.
pub(super) fn apply_set_blitz_tech_learned(
    save: &mut impl SaveBackend,
    player: u8,
    tech: u8,
    learned: bool,
) -> Result<Value, String> {
    if player >= PLAYERS {
        return Err(format!("player {player} out of range (0..={})", PLAYERS - 1));
    }
    let Some((word_off, mask)) = tech_bit(player, tech) else {
        return Err(format!("tech {tech} is not {TECH_FIRST}..={TECH_LAST}"));
    };
    let word_addr = addr(word_off);
    let old = backend_u32(save, word_addr);
    let was = old & mask != 0;
    let new = if learned { old | mask } else { old & !mask };
    if new != old {
        for (i, b) in new.to_le_bytes().into_iter().enumerate() {
            let a = word_addr + i as u32;
            if save.read_byte(a) != b {
                save.write_byte(a, b);
            }
        }
    }
    let after = backend_u32(save, word_addr);
    let is_now = after & mask != 0;
    if is_now != learned {
        return Err(format!("the save left tech {tech} {}", if is_now { "learned" } else { "unlearned" }));
    }
    let mut cleared_slots = Vec::new();
    if !learned && is_now != was {
        for slot in 0..TECH_SLOTS {
            let a = addr(equip_offset(player, slot));
            if save.read_byte(a) == tech {
                save.write_byte(a, 0);
                cleared_slots.push(slot);
            }
        }
    }
    Ok(json!({
        "ok": true,
        "op": "set_blitz_tech_learned",
        "player": player,
        "tech": tech,
        "learned_before": was,
        "learned_after": is_now,
        "changed": was != is_now,
        "cleared_slots": cleared_slots,
    }))
}

/// Puts `tech` (`0` clears) into equipped slot `slot`: only learned techs, a slot within the count in use, and no tech
/// in two slots.
pub(super) fn apply_set_blitz_equipped(
    save: &mut impl SaveBackend,
    player: u8,
    slot: u8,
    tech: u8,
) -> Result<Value, String> {
    if player >= PLAYERS {
        return Err(format!("player {player} out of range (0..={})", PLAYERS - 1));
    }
    if slot >= TECH_SLOTS {
        return Err(format!("slot {slot} out of range (0..={})", TECH_SLOTS - 1));
    }
    if tech > TECH_LAST {
        return Err(format!("tech {tech} out of range (0 clears, {TECH_FIRST}..={TECH_LAST})"));
    }
    if tech != 0 {
        let slots = save.read_byte(addr(SLOTS_OFFSET + u32::from(player)));
        if slot >= slots {
            return Err(format!("slot {slot} is past the slot count in use ({slots})"));
        }
        let (word_off, mask) = tech_bit(player, tech).expect("tech validated");
        if backend_u32(save, addr(word_off)) & mask == 0 {
            return Err(format!("tech {tech} is not learned"));
        }
        for other in 0..TECH_SLOTS {
            if other != slot && save.read_byte(addr(equip_offset(player, other))) == tech {
                return Err(format!("tech {tech} is already equipped in slot {other}"));
            }
        }
    }
    let a = addr(equip_offset(player, slot));
    let before = save.read_byte(a);
    if before != tech {
        save.write_byte(a, tech);
    }
    let after = save.read_byte(a);
    if after != tech {
        return Err(format!("the save kept tech {after} in slot {slot}"));
    }
    Ok(json!({
        "ok": true,
        "op": "set_blitz_equipped",
        "player": player,
        "slot": slot,
        "tech_before": before,
        "tech_after": after,
        "changed": before != after,
    }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::save_editor::apply_edit;
    use ffx_bridge::{Mem, VecMem};
    use std::collections::HashMap;

    const TEST_MEM_BASE: u32 = 0x0110_0000;

    fn off(addr: u32) -> usize {
        (addr - TEST_MEM_BASE) as usize
    }

    fn diff(before: &[u8], after: &[u8]) -> Vec<(usize, u8, u8)> {
        before
            .iter()
            .zip(after)
            .enumerate()
            .filter(|(_, (a, b))| a != b)
            .map(|(i, (a, b))| (i, *a, *b))
            .collect()
    }

    /// The save block in plain memory: every edit is a byte read or write.
    struct BlitzBackend {
        mem: VecMem,
        map: u32,
        writes: Vec<(u32, u8)>,
    }

    impl BlitzBackend {
        fn new() -> Self {
            Self { mem: VecMem::new(0x0110_0000, 0x0080_0000), map: 70, writes: Vec::new() }
        }
        fn whole(&self) -> Vec<u8> {
            self.mem.bytes.clone()
        }
        fn u8(&self, offset: u32) -> u8 {
            self.mem.read(addr(offset))
        }
        fn set_u8(&mut self, offset: u32, v: u8) {
            self.mem.write(addr(offset), v);
        }
        fn u32(&self, offset: u32) -> u32 {
            u32::from_le_bytes([
                self.u8(offset),
                self.u8(offset + 1),
                self.u8(offset + 2),
                self.u8(offset + 3),
            ])
        }
        fn set_u32(&mut self, offset: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.set_u8(offset + i as u32, b);
            }
        }
        fn learn(&mut self, player: u8, tech: u8) {
            let (w, mask) = tech_bit(player, tech).expect("tech");
            let cur = self.u32(w);
            self.set_u32(w, cur | mask);
        }
    }

    impl SaveBackend for BlitzBackend {
        fn current_map(&mut self) -> u32 {
            self.map
        }
        fn read_byte(&mut self, addr: u32) -> u8 {
            self.mem.read(addr)
        }
        fn write_byte(&mut self, addr: u32, val: u8) {
            self.mem.write(addr, val);
            self.writes.push((addr, val));
        }
        fn set_ply_join(&mut self, _chr: u8, _on: bool) -> Result<(), String> {
            unreachable!("slice 1's party routine is not called by slice 5")
        }
        fn exchange_party(&mut self, _chr: u8, _slot: i32) -> Result<u32, String> {
            unreachable!("slice 1's party routine is not called by slice 5")
        }
        fn refresh_menu_party(&mut self) -> Result<(), String> {
            unreachable!("slice 1's party routine is not called by slice 5")
        }
        fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String> {
            unreachable!("B445's room flags are not read by slice 5")
        }
        fn reload_room(&mut self, _map: u16, _entrance: u8) -> Result<String, String> {
            unreachable!("B445's room reload is not called by slice 5")
        }
        fn save_item_use(&mut self, _item: u32, _n: i32) -> Result<i32, String> {
            unreachable!("slice 4's item routine is not called by slice 5")
        }
        fn important_get(&mut self, _id: u32) -> Result<u32, String> {
            unreachable!("slice 4's key item routine is not called by slice 5")
        }
        fn important_set(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's key item routine is not called by slice 5")
        }
        fn important_reset(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's key item routine is not called by slice 5")
        }
        fn tk_important_set(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's key item routine is not called by slice 5")
        }
    }

    fn set_level(b: &mut BlitzBackend, player: u8, level: u8) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetBlitzLevel { player, level })
    }

    fn set_learned(b: &mut BlitzBackend, player: u8, tech: u8, learned: bool) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetBlitzTechLearned { player, tech, learned })
    }

    fn set_equipped(b: &mut BlitzBackend, player: u8, slot: u8, tech: u8) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetBlitzEquipped { player, slot, tech })
    }

    #[test]
    fn slot_thresholds_match_the_games_rule() {
        assert_eq!(level_slots(0), 0);
        assert_eq!(level_slots(1), 0);
        assert_eq!(level_slots(2), 0);
        assert_eq!(level_slots(3), 1);
        assert_eq!(level_slots(6), 1);
        assert_eq!(level_slots(7), 2);
        assert_eq!(level_slots(11), 2);
        assert_eq!(level_slots(12), 3);
        assert_eq!(level_slots(19), 3);
        assert_eq!(level_slots(20), 4);
        assert_eq!(level_slots(29), 4);
        assert_eq!(level_slots(30), 5);
        assert_eq!(level_slots(99), 5);
    }

    #[test]
    fn set_level_writes_level_and_slot_count_only() {
        let mut b = BlitzBackend::new();
        // player 2: level 6 (1 slot), with an equipped tech and a learned word to prove they are left alone
        b.set_u8(LEVELS_OFFSET + 2, 6);
        b.set_u8(SLOTS_OFFSET + 2, 1);
        b.learn(2, 5);
        b.set_u8(equip_offset(2, 0), 5);
        // a neighbour player to prove nothing else changes
        b.set_u8(LEVELS_OFFSET + 3, 9);
        b.set_u8(SLOTS_OFFSET + 3, 2);

        let before = b.whole();
        let r = set_level(&mut b, 2, 12).expect("set level 12");
        assert_eq!(r["ok"], true);
        assert_eq!(r["op"], "set_blitz_level");
        assert_eq!(r["player"], 2);
        assert_eq!(r["level_before"], 6);
        assert_eq!(r["level_after"], 12);
        assert_eq!(r["slots_before"], 1);
        assert_eq!(r["slots_after"], 3);
        assert_eq!(r["changed"], true);
        assert_eq!(b.u8(LEVELS_OFFSET + 2), 12);
        assert_eq!(b.u8(SLOTS_OFFSET + 2), 3);
        assert_eq!(
            diff(&before, &b.whole()),
            vec![(off(addr(SLOTS_OFFSET + 2)), 1, 3), (off(addr(LEVELS_OFFSET + 2)), 6, 12)],
            "only the level byte and the slot count byte change"
        );

        // the threshold boundaries: 30 -> 5 slots; lower back to 3 -> 1 slot; equipped bytes stay
        let r = set_level(&mut b, 2, 30).expect("30");
        assert_eq!(r["slots_before"], 3);
        assert_eq!(r["slots_after"], 5);
        assert_eq!(b.u8(SLOTS_OFFSET + 2), 5);
        assert_eq!(b.u8(equip_offset(2, 0)), 5, "the equipped byte is left as it was");
        let r = set_level(&mut b, 2, 3).expect("3");
        assert_eq!(r["slots_after"], 1);
        let r = set_level(&mut b, 2, 1).expect("1");
        assert_eq!(r["slots_after"], 0);
        assert_eq!(b.u8(equip_offset(2, 0)), 5, "even past the count the equipped byte is left as it was");
        // 99 is the top
        let r = set_level(&mut b, 2, 99).expect("99");
        assert_eq!(r["level_after"], 99);
        assert_eq!(r["slots_after"], 5);

        // asking for the state it is already in writes nothing
        let before = b.whole();
        b.writes.clear();
        let r = set_level(&mut b, 2, 99).expect("same");
        assert_eq!(r["changed"], false);
        assert_eq!(r["level_before"], 99);
        assert_eq!(b.writes, [], "no write for the same value");
        assert_eq!(b.whole(), before);
    }

    #[test]
    fn learn_and_forget_set_and_clear_exactly_one_bit() {
        let mut b = BlitzBackend::new();
        // player 4 page 1: bit 0 (not a tech, shipped saves carry it) and bit 29 set; bit 31 as garbage to keep
        b.set_u32(LEARNED_PAGE1_OFFSET + 4 * 4, 0x8000_0001 | (1u32 << 29));
        // page 2: bit 0 clear, bit 30 (tech 60) and bit 31 set
        b.set_u32(LEARNED_PAGE2_OFFSET + 4 * 4, 0x8000_0000 | (1u32 << 30));
        // player 5 untouched
        b.set_u32(LEARNED_PAGE1_OFFSET + 4 * 5, 0x0000_0007);

        // learn tech 12 (page 1, bit 12, byte 1 of the word)
        let before = b.whole();
        let r = set_learned(&mut b, 4, 12, true).expect("learn 12");
        assert_eq!(r["ok"], true);
        assert_eq!(r["op"], "set_blitz_tech_learned");
        assert_eq!(r["player"], 4);
        assert_eq!(r["tech"], 12);
        assert_eq!(r["learned_before"], false);
        assert_eq!(r["learned_after"], true);
        assert_eq!(r["changed"], true);
        assert_eq!(r["cleared_slots"], json!([]));
        assert_eq!(b.u32(LEARNED_PAGE1_OFFSET + 4 * 4), 0x8000_0001 | (1u32 << 29) | (1u32 << 12));
        assert_eq!(
            diff(&before, &b.whole()),
            vec![(off(addr(LEARNED_PAGE1_OFFSET + 4 * 4 + 1)), 0x00, 0x10)],
            "exactly bit 12 changes"
        );

        // learning again writes nothing
        b.writes.clear();
        let r = set_learned(&mut b, 4, 12, true).expect("already learned");
        assert_eq!(r["learned_before"], true);
        assert_eq!(r["changed"], false);
        assert_eq!(b.writes, []);

        // forget it: only that bit clears; bit 0, bit 29 and bit 31 stay
        let before = b.whole();
        let r = set_learned(&mut b, 4, 12, false).expect("forget 12");
        assert_eq!(r["learned_before"], true);
        assert_eq!(r["learned_after"], false);
        assert_eq!(r["changed"], true);
        assert_eq!(b.u32(LEARNED_PAGE1_OFFSET + 4 * 4), 0x8000_0001 | (1u32 << 29));
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(LEARNED_PAGE1_OFFSET + 4 * 4 + 1)), 0x10, 0x00)]);

        // tech 30: page 1 bit 30; tech 31: page 2 bit 1; tech 60: page 2 bit 30
        let before = b.whole();
        set_learned(&mut b, 4, 30, true).expect("learn 30");
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(LEARNED_PAGE1_OFFSET + 4 * 4 + 3)), 0xa0, 0xe0)]);
        let before = b.whole();
        set_learned(&mut b, 4, 31, true).expect("learn 31");
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(LEARNED_PAGE2_OFFSET + 4 * 4)), 0x00, 0x02)]);
        let before = b.whole();
        set_learned(&mut b, 4, 60, false).expect("forget 60");
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(LEARNED_PAGE2_OFFSET + 4 * 4 + 3)), 0xc0, 0x80)]);
        assert_eq!(b.u32(LEARNED_PAGE2_OFFSET + 4 * 4), 0x8000_0002, "bit 30 cleared, bit 31 and bit 1 stay");

        // player 5's word is untouched throughout
        assert_eq!(b.u32(LEARNED_PAGE1_OFFSET + 4 * 5), 0x0000_0007);
    }

    #[test]
    fn forgetting_an_equipped_tech_clears_its_equipped_slots() {
        let mut b = BlitzBackend::new();
        b.set_u8(SLOTS_OFFSET + 1, 4);
        for tech in [5u8, 9, 17] {
            b.learn(1, tech);
        }
        b.set_u8(equip_offset(1, 0), 5);
        b.set_u8(equip_offset(1, 1), 9);
        b.set_u8(equip_offset(1, 2), 5);
        // a leftover past the count holding the same tech is cleared too
        b.set_u8(equip_offset(1, 4), 5);
        // another player's slot with tech 5 is untouched
        b.set_u8(equip_offset(2, 0), 5);

        let before = b.whole();
        let r = set_learned(&mut b, 1, 5, false).expect("forget 5");
        assert_eq!(r["learned_after"], false);
        assert_eq!(r["cleared_slots"], json!([0, 2, 4]));
        assert_eq!(b.u8(equip_offset(1, 0)), 0);
        assert_eq!(b.u8(equip_offset(1, 1)), 9);
        assert_eq!(b.u8(equip_offset(1, 2)), 0);
        assert_eq!(b.u8(equip_offset(1, 4)), 0);
        assert_eq!(b.u8(equip_offset(2, 0)), 5);
        let (word, mask) = tech_bit(1, 5).expect("bit");
        assert_eq!(diff(&before, &b.whole()), vec![
            (off(addr(word)), 0x20, 0x00),
            (off(addr(equip_offset(1, 0))), 5, 0),
            (off(addr(equip_offset(1, 2))), 5, 0),
            (off(addr(equip_offset(1, 4))), 5, 0),
        ]);
        assert_eq!(mask, 0x20);

        // forgetting a tech that was not equipped (or not learned) clears nothing else
        let before = b.whole();
        let r = set_learned(&mut b, 1, 3, false).expect("forget unlearned");
        assert_eq!(r["learned_before"], false);
        assert_eq!(r["learned_after"], false);
        assert_eq!(r["changed"], false);
        assert_eq!(r["cleared_slots"], json!([]));
        assert_eq!(b.whole(), before, "nothing to forget: no write");
    }

    #[test]
    fn equip_writes_one_slot_byte_and_zero_clears_it() {
        let mut b = BlitzBackend::new();
        b.set_u8(SLOTS_OFFSET, 3);
        for tech in [3u8, 17, 45] {
            b.learn(0, tech);
        }
        b.set_u8(equip_offset(0, 0), 3);

        // equip 17 into slot 1
        let before = b.whole();
        let r = set_equipped(&mut b, 0, 1, 17).expect("equip 17");
        assert_eq!(r["ok"], true);
        assert_eq!(r["op"], "set_blitz_equipped");
        assert_eq!(r["player"], 0);
        assert_eq!(r["slot"], 1);
        assert_eq!(r["tech_before"], 0);
        assert_eq!(r["tech_after"], 17);
        assert_eq!(r["changed"], true);
        assert_eq!(b.u8(equip_offset(0, 1)), 17);
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(equip_offset(0, 1))), 0, 17)]);

        // replace slot 0's 3 with a page 2 tech (45), then clear it with 0
        let r = set_equipped(&mut b, 0, 0, 45).expect("replace with 45");
        assert_eq!(r["tech_before"], 3);
        assert_eq!(r["tech_after"], 45);
        assert_eq!(r["changed"], true);
        let before = b.whole();
        let r = set_equipped(&mut b, 0, 0, 0).expect("clear");
        assert_eq!(r["tech_before"], 45);
        assert_eq!(r["tech_after"], 0);
        assert_eq!(r["changed"], true);
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(equip_offset(0, 0))), 45, 0)]);
        // clearing an empty slot writes nothing
        b.writes.clear();
        let r = set_equipped(&mut b, 0, 2, 0).expect("clear empty");
        assert_eq!(r["changed"], false);
        assert_eq!(b.writes, []);

        // the same tech into the same slot: no change, no write
        b.writes.clear();
        let r = set_equipped(&mut b, 0, 1, 17).expect("same");
        assert_eq!(r["changed"], false);
        assert_eq!(b.writes, []);

        // clearing a slot past the count in use is allowed (it removes a leftover)
        b.set_u8(equip_offset(0, 4), 9);
        let before = b.whole();
        let r = set_equipped(&mut b, 0, 4, 0).expect("clear past count");
        assert_eq!(r["tech_before"], 9);
        assert_eq!(r["tech_after"], 0);
        assert_eq!(diff(&before, &b.whole()), vec![(off(addr(equip_offset(0, 4))), 9, 0)]);
    }

    #[test]
    fn equip_refuses_an_unlearned_tech() {
        let mut b = BlitzBackend::new();
        b.set_u8(SLOTS_OFFSET, 5);
        b.learn(0, 3);
        let before = b.whole();
        b.writes.clear();
        let err = set_equipped(&mut b, 0, 0, 4).expect_err("unlearned page 1");
        assert_eq!(err, "tech 4 is not learned");
        let err = set_equipped(&mut b, 0, 0, 31).expect_err("unlearned page 2");
        assert_eq!(err, "tech 31 is not learned");
        assert_eq!(b.writes, []);
        assert_eq!(b.whole(), before, "a refused equip writes nothing");
        // learning it first makes the equip work
        set_learned(&mut b, 0, 4, true).expect("learn");
        let r = set_equipped(&mut b, 0, 0, 4).expect("equip learned");
        assert_eq!(r["tech_after"], 4);
    }

    #[test]
    fn equip_refuses_a_slot_past_the_slot_count_in_use() {
        let mut b = BlitzBackend::new();
        b.set_u8(SLOTS_OFFSET, 1);
        for tech in [3u8, 17] {
            b.learn(0, tech);
        }
        let before = b.whole();
        b.writes.clear();
        let err = set_equipped(&mut b, 0, 1, 17).expect_err("slot 1 of 1");
        assert_eq!(err, "slot 1 is past the slot count in use (1)");
        assert_eq!(b.writes, []);
        assert_eq!(b.whole(), before, "a refused equip writes nothing");
        // slot 0 is inside the count
        set_equipped(&mut b, 0, 0, 3).expect("slot 0 of 1");

        // no slots at all (level 1): slot 0 is refused too
        b.set_u8(SLOTS_OFFSET + 1, 0);
        b.learn(1, 3);
        let err = set_equipped(&mut b, 1, 0, 3).expect_err("slot 0 of 0");
        assert_eq!(err, "slot 0 is past the slot count in use (0)");

        // raising the level raises the count the next equip sees
        set_level(&mut b, 0, 30).expect("level 30");
        assert_eq!(b.u8(SLOTS_OFFSET), 5);
        let r = set_equipped(&mut b, 0, 4, 17).expect("slot 4 of 5");
        assert_eq!(r["tech_after"], 17);
    }

    #[test]
    fn equip_refuses_a_tech_already_equipped_in_another_slot() {
        let mut b = BlitzBackend::new();
        b.set_u8(SLOTS_OFFSET, 5);
        for tech in [3u8, 17] {
            b.learn(0, tech);
        }
        set_equipped(&mut b, 0, 0, 3).expect("slot 0");
        let before = b.whole();
        b.writes.clear();
        let err = set_equipped(&mut b, 0, 2, 3).expect_err("duplicate");
        assert_eq!(err, "tech 3 is already equipped in slot 0");
        assert_eq!(b.writes, []);
        assert_eq!(b.whole(), before);
        // moving it is clear slot 0 then equip slot 2
        set_equipped(&mut b, 0, 0, 0).expect("clear 0");
        let r = set_equipped(&mut b, 0, 2, 3).expect("equip 2");
        assert_eq!(r["tech_after"], 3);
    }

    #[test]
    fn parse_edit_validates_blitzball_requests() {
        assert_eq!(
            crate::save_editor::parse_edit(r#"{"op":"set_blitz_level","player":3,"level":25}"#).unwrap(),
            SaveEdit::SetBlitzLevel { player: 3, level: 25 }
        );
        assert_eq!(
            crate::save_editor::parse_edit(r#"{"op":"set_blitz_tech_learned","player":59,"tech":60,"learned":true}"#)
                .unwrap(),
            SaveEdit::SetBlitzTechLearned { player: 59, tech: 60, learned: true }
        );
        assert_eq!(
            crate::save_editor::parse_edit(r#"{"op":"set_blitz_equipped","player":0,"slot":4,"tech":0}"#).unwrap(),
            SaveEdit::SetBlitzEquipped { player: 0, slot: 4, tech: 0 }
        );
        for bad in [
            r#"{"op":"set_blitz_level","player":60,"level":5}"#,
            r#"{"op":"set_blitz_level","player":0,"level":0}"#,
            r#"{"op":"set_blitz_level","player":0,"level":100}"#,
            r#"{"op":"set_blitz_level","player":0}"#,
            r#"{"op":"set_blitz_level","level":5}"#,
            r#"{"op":"set_blitz_tech_learned","player":0,"tech":0,"learned":true}"#,
            r#"{"op":"set_blitz_tech_learned","player":0,"tech":61,"learned":true}"#,
            r#"{"op":"set_blitz_tech_learned","player":0,"tech":5,"learned":1}"#,
            r#"{"op":"set_blitz_tech_learned","player":60,"tech":5,"learned":true}"#,
            r#"{"op":"set_blitz_equipped","player":0,"slot":5,"tech":0}"#,
            r#"{"op":"set_blitz_equipped","player":0,"slot":0,"tech":61}"#,
            r#"{"op":"set_blitz_equipped","player":0,"slot":0}"#,
            r#"{"op":"set_blitz_equipped","player":60,"slot":0,"tech":0}"#,
        ] {
            assert!(crate::save_editor::parse_edit(bad).is_err(), "{bad}");
        }
        // bad ranges through apply_edit too, writing nothing
        let mut b = BlitzBackend::new();
        let before = b.whole();
        assert!(set_level(&mut b, 60, 5).is_err());
        assert!(set_level(&mut b, 0, 0).is_err());
        assert!(set_level(&mut b, 0, 100).is_err());
        assert!(set_learned(&mut b, 60, 5, true).is_err());
        assert!(set_learned(&mut b, 0, 0, true).is_err());
        assert!(set_learned(&mut b, 0, 61, true).is_err());
        assert!(set_equipped(&mut b, 60, 0, 0).is_err());
        assert!(set_equipped(&mut b, 0, 5, 0).is_err());
        assert!(set_equipped(&mut b, 0, 0, 61).is_err());
        assert_eq!(b.writes, []);
        assert_eq!(b.whole(), before);
    }

    /// A read-only memory as a map of bytes, and the gate's field-ready flags.
    struct Src(HashMap<u32, u8>);

    impl Src {
        fn field_ready() -> Self {
            use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
            let mut s = Self(HashMap::new());
            s.u32(CURRENT_MAP, u32::from(crate::save_editor::OMEG00_MAP));
            s.u8(BATTLE, 0);
            s.u8(BATTLE_PENDING, 0);
            s.u32(MENU_ACTIVE_MASK, 0);
            s.u32(MENU_RESERVE, u32::MAX);
            s.u32(crate::save_editor::SPHERE_GRID_RUNNING, 0);
            s.u32(crate::save_editor::SAVE_MACHINE_STATE, 0);
            s.u32(crate::save_editor::SAVE_SCREEN_STATE, 0);
            s.u32(crate::save_editor::SAVE_SCREEN_IS_SAVE, 0);
            s.u32(JUMP_REQUEST, 0);
            s.u32(crate::save_editor::MENU_ENABLED_GLOBAL, 1);
            s.u8(crate::save_editor::CTRL_WORKS, 0x03);
            s.u8(crate::save_editor::CTRL_WORKS + 1, 0x10);
            s.u8(crate::save_editor::CTRL_WORKS + 2, 0x00);
            s.u8(crate::save_editor::CTRL_WORKS + 3, 0x00);
            s
        }
        fn loaded() -> Self {
            let mut s = Self::field_ready();
            // the whole blitzball block starts zeroed; empty roster slots hold 60
            for offset in (TEAM_SIZES_OFFSET..TEAM_SIZES_OFFSET + 6)
                .chain(LEARNED_PAGE1_OFFSET..LEARNED_PAGE2_OFFSET + 4 * u32::from(PLAYERS))
                .chain(EQUIPPED_OFFSET..LEVELS_OFFSET + u32::from(PLAYERS))
            {
                s.put_u8(offset, 0);
            }
            for offset in TEAM_ROSTERS_OFFSET..TEAM_ROSTERS_OFFSET + u32::from(TEAMS) * u32::from(ROSTER_SLOTS) {
                s.put_u8(offset, EMPTY_ROSTER);
            }
            s
        }
        fn u8(&mut self, a: u32, v: u8) {
            self.0.insert(a, v);
        }
        fn u32(&mut self, a: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(a + i as u32, b);
            }
        }
        fn put_u8(&mut self, offset: u32, v: u8) {
            self.0.insert(addr(offset), v);
        }
        fn put_u32(&mut self, offset: u32, v: u32) {
            self.u32(addr(offset), v);
        }
    }

    impl Source for Src {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, slot) in out.iter_mut().enumerate() {
                let Some(&b) = self.0.get(&(addr + i as u32)) else { return false };
                *slot = b;
            }
            true
        }
    }

    #[test]
    fn gate_refuses_during_a_blitzball_game() {
        let free = Src::field_ready();
        assert_eq!(crate::save_editor::gate(&free), None);
        let mut in_game = Src::field_ready();
        in_game.u8(crate::blitz::BLTZ_FLAG, 1);
        assert_eq!(
            crate::save_editor::gate(&in_game),
            Some("not during a blitzball game"),
            "the bltz event flag refuses edits during a blitzball match or its menus"
        );
        let mut zero = Src::field_ready();
        zero.u8(crate::blitz::BLTZ_FLAG, 0);
        assert_eq!(crate::save_editor::gate(&zero), None);
    }

    #[test]
    fn slice_5_reads_return_none_without_game_and_list_teams_aurochs_first() {
        use crate::map_jump::{ATTRACT_MAP, CURRENT_MAP, OPENING_MAP, TITLE_MAP};
        assert!(crate::save_editor::read_section(&Src(HashMap::new()), "blitzball").unwrap().is_none());
        for map in [0, TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
            let mut s = Src::loaded();
            s.u32(CURRENT_MAP, map);
            assert!(crate::save_editor::read_section(&s, "blitzball").unwrap().is_none(), "map {map}");
        }

        let mut s = Src::loaded();
        // team 5 (Aurochs) has 8 players, teams 0..4 have 6 each
        let sizes = [6u8, 6, 6, 6, 6, 8];
        let rosters: [&[u8]; 6] = [
            &[7, 8, 9, 10, 11, 12],
            &[13, 14, 15, 16, 17, 18],
            &[19, 20, 21, 22, 23, 24],
            &[25, 26, 27, 28, 29, 30],
            &[31, 32, 33, 34, 35, 36],
            &[0, 2, 44, 4, 5, 50, 3, 6],
        ];
        for t in 0..6usize {
            s.put_u8(TEAM_SIZES_OFFSET + t as u32, sizes[t]);
            for slot in 0..8usize {
                let id = rosters[t].get(slot).copied().unwrap_or(EMPTY_ROSTER);
                s.put_u8(TEAM_ROSTERS_OFFSET + (t * 8 + slot) as u32, id);
            }
        }
        // player 0 (Tidus, Aurochs): level 12 -> 3 slots, learned 3, 17, 45, equipped 3, 17, 45
        s.put_u8(LEVELS_OFFSET, 12);
        s.put_u8(SLOTS_OFFSET, 3);
        s.put_u32(LEARNED_PAGE1_OFFSET, (1u32 << 3) | (1u32 << 17));
        s.put_u32(LEARNED_PAGE2_OFFSET, 1u32 << (45 - 30));
        s.put_u8(EQUIPPED_OFFSET, 3);
        s.put_u8(EQUIPPED_OFFSET + 1, 17);
        s.put_u8(EQUIPPED_OFFSET + 2, 45);
        // player 1 (free agent): level 5 -> 1 slot; 0xff in an equipped slot reads as empty
        s.put_u8(LEVELS_OFFSET + 1, 5);
        s.put_u8(SLOTS_OFFSET + 1, 1);
        s.put_u8(EQUIPPED_OFFSET + 5, 0xff);
        s.put_u32(LEARNED_PAGE1_OFFSET + 4, 1u32 << 0); // the stray bit 0 is no tech
        // player 7 (team 0 first player): level 2 -> 0 slots
        s.put_u8(LEVELS_OFFSET + 7, 2);

        let v = crate::save_editor::read_section(&s, "blitzball").unwrap().expect("loaded");
        assert_eq!(v["players"], 60);
        let teams = v["teams"].as_array().unwrap();
        assert_eq!(teams.len(), 6);
        assert_eq!(teams[0]["team"], AUROCHS_TEAM, "the Aurochs are first");
        assert_eq!(teams[0]["size"], 8);
        assert_eq!(teams[1]["team"], 0);
        assert_eq!(teams[2]["team"], 1);
        assert_eq!(teams[5]["team"], 4);
        let aurochs = teams[0]["players"].as_array().unwrap();
        assert_eq!(aurochs.len(), 8);
        assert_eq!(aurochs[0]["player"], 0);
        assert_eq!(aurochs[0]["team"], AUROCHS_TEAM);
        assert_eq!(aurochs[0]["level"], 12);
        assert_eq!(aurochs[0]["slots"], 3);
        assert_eq!(aurochs[0]["slots_by_level"], 3);
        assert_eq!(aurochs[0]["max_slots"], 5);
        assert_eq!(aurochs[0]["equipped"], json!([3, 17, 45, 0, 0]));
        assert_eq!(aurochs[0]["learned"], json!([3, 17, 45]));
        assert_eq!(aurochs[1]["player"], 2);
        assert_eq!(aurochs[7]["player"], 6);

        let team0 = teams[1]["players"].as_array().unwrap();
        assert_eq!(team0.len(), 6);
        assert_eq!(team0[0]["player"], 7);
        assert_eq!(team0[0]["level"], 2);
        assert_eq!(team0[0]["slots"], 0);
        assert_eq!(team0[0]["slots_by_level"], 0);

        // free agents: the 22 ids on no roster, in id order; player 1 has no tech (bit 0 is not tech 0)
        let free = v["free_agents"].as_array().unwrap();
        assert_eq!(free.len(), 60 - (8 + 5 * 6));
        assert_eq!(free[0]["player"], 1);
        assert_eq!(free[0]["team"], FREE_AGENT_TEAM);
        assert_eq!(free[0]["level"], 5);
        assert_eq!(free[0]["slots"], 1);
        assert_eq!(free[0]["slots_by_level"], 1);
        assert_eq!(free[0]["equipped"], json!([0, 0, 0, 0, 0]));
        assert_eq!(free[0]["learned"], json!([]));
        assert_eq!(free[1]["player"], 37);

        // a missing byte means no section
        s.0.remove(&addr(LEVELS_OFFSET));
        assert!(read_blitzball_json(&s).is_none());
    }

    /// Game-gated: the developers' saves pin the rules this slice relies on: every team size fits the 8-slot roster,
    /// slots past a team's size hold 60, tech slot counts equal the level rule (3, 7, 12, 20, 30), bit 31 is unused
    /// and page 2's bit 0 is clear (page 1's bit 0 is set in some shipped saves and is no tech), and every equipped
    /// tech is a real, learned tech (an empty slot is 0 or 0xff).
    #[test]
    fn developer_saves_keep_the_blitzball_rules() {
        let Some(dir) = crate::test_support::game_dir("save_editor::blitz::developer_saves_keep_the_blitzball_rules")
        else {
            return;
        };
        let imp = ffx_import::Importer::open(&dir).expect("open importer");
        let mut checked = 0u32;
        let mut stray_bit0 = 0u32;
        for n in 1..=110u16 {
            let Ok(b) = imp.read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}")) else { continue };
            assert_eq!(b.len(), 0x64f8, "developer save {n}: header and block without the tail");
            let at = |save_off: usize| save_off + 0x40;
            let byte = |off: usize| b[at(off)];
            let word = |off: usize| u32::from_le_bytes([b[at(off)], b[at(off) + 1], b[at(off) + 2], b[at(off) + 3]]);
            for team in 0..TEAMS as usize {
                let size = usize::from(byte(0x0c74 + team));
                assert!((1..=8).contains(&size), "developer save {n}: team {team} size {size}");
                for slot in 0..8usize {
                    let id = byte(0x1606 + team * 8 + slot);
                    if slot < size {
                        assert!(id < 60, "developer save {n}: team {team} slot {slot} active player {id}");
                    } else {
                        assert_eq!(id, EMPTY_ROSTER, "developer save {n}: team {team} slot {slot} past the size holds {id}");
                    }
                }
            }
            for player in 0..PLAYERS as usize {
                let level = byte(0x15ba + player);
                let slots = byte(0x157e + player);
                assert!(level <= MAX_LEVEL, "developer save {n}: player {player} level {level}");
                assert_eq!(
                    slots,
                    level_slots(level),
                    "developer save {n}: player {player} level {level} slots {slots}"
                );
                let p1 = word(0x11ec + 4 * player);
                let p2 = word(0x12dc + 4 * player);
                assert_eq!(p1 & 0x8000_0000, 0, "developer save {n}: player {player} page 1 bit 31");
                assert_eq!(p2 & 0x8000_0001, 0, "developer save {n}: player {player} page 2 bit 31 / bit 0");
                if p1 & 1 != 0 {
                    stray_bit0 += 1;
                }
                for slot in 0..TECH_SLOTS as usize {
                    let tech = byte(0x1452 + player * 5 + slot);
                    if tech == 0 || tech == 0xff {
                        continue;
                    }
                    assert!(tech <= TECH_LAST, "developer save {n}: player {player} slot {slot} tech {tech}");
                    assert!(
                        learned_in((p1, p2), tech),
                        "developer save {n}: player {player} slot {slot} holds unlearned tech {tech}"
                    );
                }
            }
            checked += 1;
        }
        assert!(checked > 0, "no developer save in the archive");
        assert!(stray_bit0 > 0, "some developer save has page 1 bit 0 set (the stray bit the writes preserve)");
    }
}
