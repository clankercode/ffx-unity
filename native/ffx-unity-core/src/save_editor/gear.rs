// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B499, save-editor-3): the save editor's gear (weapons and armour) and their auto-abilities.

//! Slice 3 of the save editor (lane B499): a section of [`super`], on the same queue, gate and C ABI as slices 1, 2
//! and 4.
//!
//! - **Reading** ([`read_gear_json`]): every equipment slot in use (`g_SaveEquipment`, 200 slots of 22 bytes at
//!   `0x0113_0f2c`), in the game's order: its name record, owner, weapon or armour, slot count, auto-abilities,
//!   flags and who wears it. It also lists the auto-abilities the game's customize table (`g_RomKaizou`) allows for
//!   each type: the rows whose byte `+0` has bit 0 (weapon) or bit 1 (armour) set, their `u16` ability at `+2`.
//! - **Editing** ([`apply_set_gear_ability`], [`apply_clear_gear_ability`], [`apply_set_gear_slots`]): writes the
//!   exact bytes of one slot of the piece's four `u16` auto-abilities (`+0x0e`) or its slot count (`+0x0b`). Only an
//!   ability the customize table lists for the piece's type is accepted; clearing writes `0x00ff`, the game's empty
//!   marker; the slot count is `1..=4` and never fewer than the abilities present. After a change to a piece someone
//!   wears, the game's `MsSetSaveParam(chr)` (`0x007860f0`) runs for its wearer so the character's derived stats and
//!   auto-ability flags change at once.
//!
//! Nothing here adds or removes equipment. Names are the game's text: the host resolves them at run time.

use super::{SaveBackend, SaveEdit, game_loaded, ply, read_u8, read_u32};
use crate::battle::Source;
use serde_json::{Value, json};

fn read_u16(src: &impl Source, at: u32) -> Option<u16> {
    let lo = read_u8(src, at)?;
    let hi = read_u8(src, at.wrapping_add(1))?;
    Some(u16::from(lo) | (u16::from(hi) << 8))
}

/// `g_SaveEquipment`: 200 slots of 22 bytes.
pub const EQUIPMENT: u32 = 0x0113_0f2c;
pub const EQUIPMENT_SLOTS: u32 = 200;
pub const EQUIPMENT_SIZE: u32 = 22;

/// The `g_RomKaizou` global: holds a pointer to the customize table (the `MsGetExcelData` layout).
pub const KAIZOU_TABLE: u32 = 0x0112_a964;

/// The `ply_save` fields that hold the slot ids of a character's weapon and armour (`0xff` none).
pub const WPN_OFFSET: u32 = 0x2d;
pub const ARM_OFFSET: u32 = 0x2e;

/// A character's four `u16` auto-abilities and the slot count live here in the 22-byte record.
pub const RECORD_SLOTS: u32 = 0x0b;
pub const RECORD_ABILITIES: u32 = 0x0e;
/// The two empty ability words (`MsSetSaveParam` skips both; the game's customize routine writes `0x00ff`).
pub const ABILITY_EMPTY_ZERO: u16 = 0x0000;
pub const ABILITY_EMPTY_MARK: u16 = 0x00ff;

/// Auto-abilities are a_ability ids: `0x8000 + id` (`id` 12 bits).
pub const ABILITY_FIRST: u16 = 0x8000;
pub const ABILITY_LAST: u16 = 0x8fff;

/// Slot counts are `1..=4`.
pub const SLOTS_MIN: u8 = 1;
pub const SLOTS_MAX: u8 = 4;
/// No wearer / no owner marker.
pub const NOBODY: u8 = 0xff;

/// The customize table's mask bytes: bit 0 weapons, bit 1 armour.
pub const MASK_WEAPON: u8 = 1;
pub const MASK_ARMOR: u8 = 2;

/// Why an edit was refused: the slot holds no equipment.
pub const SLOT_EMPTY: &str = "that equipment slot is empty";

/// The size of one customize row.
const KAIZOU_ROW: u32 = 8;
const KAIZOU_ABILITY_OFFSET: u32 = 2;

/// The base address of equipment slot `slot` (`0..199`).
#[must_use]
pub fn gear_base(slot: u8) -> u32 {
    EQUIPMENT + EQUIPMENT_SIZE * u32::from(slot)
}

/// Whether `ability` is an a_ability word (`0x8000..=0x8fff`).
#[must_use]
pub fn is_ability(ability: u16) -> bool {
    (ABILITY_FIRST..=ABILITY_LAST).contains(&ability)
}

/// Whether `ability` is an empty word (`0x0000` or `0x00ff`), as `MsSetSaveParam` and the customize list read it.
#[must_use]
pub fn is_empty_ability(ability: u16) -> bool {
    ability == ABILITY_EMPTY_ZERO || ability == ABILITY_EMPTY_MARK
}

/// The number of abilities present in the four words (neither `0` nor `0x00ff`).
#[must_use]
pub fn abilities_present(abilities: [u16; 4]) -> u8 {
    let n = abilities.iter().filter(|&&a| !is_empty_ability(a)).count();
    u8::try_from(n).unwrap_or(SLOTS_MAX)
}

// ---- Byte helpers -------------------------------------------------------------------------------------------------

/// A byte reader over either a `Source` (for reads) or a [`SaveBackend`] (for edits).
struct Bytes<F: FnMut(u32) -> Option<u8>>(F);

impl<F: FnMut(u32) -> Option<u8>> Bytes<F> {
    fn u8(&mut self, at: u32) -> Option<u8> {
        (self.0)(at)
    }
    fn u16(&mut self, at: u32) -> Option<u16> {
        let lo = self.u8(at)?;
        let hi = self.u8(at.wrapping_add(1))?;
        Some(u16::from(lo) | (u16::from(hi) << 8))
    }
    fn u32(&mut self, at: u32) -> Option<u32> {
        let mut b = [0u8; 4];
        for (i, slot) in b.iter_mut().enumerate() {
            *slot = self.u8(at.wrapping_add(u32::try_from(i).ok()?))?;
        }
        Some(u32::from_le_bytes(b))
    }
}

/// The game's customize table (`g_RomKaizou`), as `(weapon, armour)` lists of ability words: rows whose mask byte
/// has the type's bit set, deduplicated in table order. Empty when the table is not loaded.
fn valid_abilities(mut b: Bytes<impl FnMut(u32) -> Option<u8>>) -> Option<(Vec<u16>, Vec<u16>)> {
    let table = b.u32(KAIZOU_TABLE)?;
    if table == 0 {
        return Some((Vec::new(), Vec::new()));
    }
    let first = u32::from(b.u16(table.wrapping_add(8))?);
    let last = u32::from(b.u16(table.wrapping_add(10))?);
    let stride = u32::from(b.u16(table.wrapping_add(12))?);
    let data = b.u32(table.wrapping_add(16))?;
    if last < first || stride < KAIZOU_ROW {
        return Some((Vec::new(), Vec::new()));
    }
    let count = last - first + 1;
    let base = table.wrapping_add(data);
    let mut weapon = Vec::new();
    let mut armor = Vec::new();
    for k in 0..count.min(0x1000) {
        let row = base.wrapping_add(stride.wrapping_mul(k));
        let mask = b.u8(row)?;
        let ability = b.u16(row.wrapping_add(KAIZOU_ABILITY_OFFSET))?;
        if is_empty_ability(ability) {
            continue;
        }
        if mask & MASK_WEAPON != 0 && !weapon.contains(&ability) {
            weapon.push(ability);
        }
        if mask & MASK_ARMOR != 0 && !armor.contains(&ability) {
            armor.push(ability);
        }
    }
    Some((weapon, armor))
}

fn source_bytes(src: &impl Source) -> Bytes<impl FnMut(u32) -> Option<u8> + '_> {
    Bytes(move |at| read_u8(src, at))
}

// ---- Read -----------------------------------------------------------------------------------------------------------

/// The name record the host resolves to the gear's name: `name | character << 16 | kana << 24`, the bytes
/// `ffxu_weapon_name` expects (the record's `+0`, `+4`, and the menu's kana bit).
fn name_record(name: u16, character: u8, kana: u8) -> u32 {
    u32::from(name) | (u32::from(character) << 16) | (u32::from(kana & 1) << 24)
}

/// One `g_SaveEquipment` record as stored (22 bytes): the fields the gear JSON reports.
struct GearRecord {
    name: u16,
    in_use: u8,
    flags: u8,
    character: u8,
    armor: u8,
    equipped_by: u8,
    slots: u8,
    abilities: [u16; 4],
}

fn read_record(src: &impl Source, slot: u8) -> Option<GearRecord> {
    let base = gear_base(slot);
    let name = read_u16(src, base)?;
    let in_use = read_u8(src, base + 2)?;
    let flags = read_u8(src, base + 3)?;
    let character = read_u8(src, base + 4)?;
    let armor = read_u8(src, base + 5)?;
    let equipped_by = read_u8(src, base + 6)?;
    let slots = read_u8(src, base + RECORD_SLOTS)?;
    let mut abilities = [0u16; 4];
    for (k, slot_ability) in abilities.iter_mut().enumerate() {
        *slot_ability = read_u16(src, base + RECORD_ABILITIES + 2 * k as u32)?;
    }
    Some(GearRecord { name, in_use, flags, character, armor, equipped_by, slots, abilities })
}

/// The gear section JSON, or `None` when no game is loaded: every equipment slot in use, in slot order, with its
/// owner, type, slot count, four ability words, flags and wearer; and the auto-abilities the customize table allows
/// for weapons and for armour.
#[must_use]
pub fn read_gear_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let kana = (read_u32(src, 0x0113_079c).unwrap_or(0) >> 3) & 1;
    let mut gear = Vec::new();
    for slot in 0..EQUIPMENT_SLOTS {
        let Ok(slot) = u8::try_from(slot) else {
            break;
        };
        let GearRecord { name, in_use, flags, character, armor, equipped_by, slots, abilities } = read_record(src, slot)?;
        if in_use == 0 {
            continue;
        }
        let record = name_record(name, character, kana as u8);
        let abilities_json: Vec<u16> = abilities.to_vec();
        let used = abilities_present(abilities);
        gear.push(json!({
            "slot": slot,
            "name": name,
            "name_record": record,
            "owner": character,
            "armor": armor != 0,
            "flags": flags,
            "equipped_by": if equipped_by == NOBODY { Value::Null } else { json!(equipped_by) },
            "slots": slots,
            "used": used,
            "abilities": abilities_json,
        }));
    }
    let (weapon, armor) = valid_abilities(source_bytes(src))?;
    Some(json!({
        "capacity": EQUIPMENT_SLOTS,
        "used": gear.len(),
        "gear": gear,
        "valid_ability_ids": {"weapon": weapon, "armor": armor},
    }))
}

// ---- Edits ----------------------------------------------------------------------------------------------------------

fn required_u64(v: &Value, field: &str, op: &str) -> Result<u64, String> {
    v.get(field)
        .and_then(Value::as_u64)
        .ok_or_else(|| format!("{op}: '{field}' must be a whole number"))
}

fn parse_slot(v: &Value, op: &str) -> Result<u8, String> {
    let raw = required_u64(v, "slot", op)?;
    if raw >= u64::from(EQUIPMENT_SLOTS) {
        return Err(format!("{op}: slot {raw} out of range (0..=199)"));
    }
    Ok(u8::try_from(raw).unwrap_or(0))
}

fn parse_index(v: &Value, op: &str) -> Result<u8, String> {
    let raw = required_u64(v, "index", op)?;
    if !(1..=u64::from(SLOTS_MAX)).contains(&raw) {
        return Err(format!("{op}: ability index {raw} out of range (1..=4)"));
    }
    Ok(raw as u8)
}

/// `{"op":"set_gear_ability","slot":0..199,"index":1..4,"ability":0x8000..0x8fff}`.
pub(super) fn parse_set_gear_ability(v: &Value) -> Result<SaveEdit, String> {
    let slot = parse_slot(v, "set_gear_ability")?;
    let index = parse_index(v, "set_gear_ability")?;
    let raw = required_u64(v, "ability", "set_gear_ability")?;
    let Ok(ability) = u16::try_from(raw) else {
        return Err(format!("set_gear_ability: ability 0x{raw:x} is not an auto-ability (0x8000..=0x8fff)"));
    };
    if !is_ability(ability) {
        return Err(format!("set_gear_ability: ability 0x{ability:04x} is not an auto-ability (0x8000..=0x8fff)"));
    }
    Ok(SaveEdit::SetGearAbility { slot, index, ability })
}

/// `{"op":"clear_gear_ability","slot":0..199,"index":1..4}`.
pub(super) fn parse_clear_gear_ability(v: &Value) -> Result<SaveEdit, String> {
    Ok(SaveEdit::ClearGearAbility {
        slot: parse_slot(v, "clear_gear_ability")?,
        index: parse_index(v, "clear_gear_ability")?,
    })
}

/// `{"op":"set_gear_slots","slot":0..199,"slots":1..4}`.
pub(super) fn parse_set_gear_slots(v: &Value) -> Result<SaveEdit, String> {
    let slot = parse_slot(v, "set_gear_slots")?;
    let raw = required_u64(v, "slots", "set_gear_slots")?;
    if !(u64::from(SLOTS_MIN)..=u64::from(SLOTS_MAX)).contains(&raw) {
        return Err(format!("set_gear_slots: slot count {raw} out of range (1..=4)"));
    }
    Ok(SaveEdit::SetGearSlots { slot, slots: raw as u8 })
}

fn backend_abilities(save: &mut impl SaveBackend, base: u32) -> [u16; 4] {
    let mut abilities = [0u16; 4];
    for (k, a) in abilities.iter_mut().enumerate() {
        let at = base + RECORD_ABILITIES + 2 * k as u32;
        *a = u16::from(save.read_byte(at)) | (u16::from(save.read_byte(at + 1)) << 8);
    }
    abilities
}

fn write_backend_u16(save: &mut impl SaveBackend, at: u32, v: u16) {
    for (i, b) in (0u32..).zip(v.to_le_bytes()) {
        save.write_byte(at + i, b);
    }
}

/// The pieces' wearers: every character whose `ply_save +0x2d` (weapon) or `+0x2e` (armour) points at `slot` (the
/// pointer `MsSetSaveParam` follows), or the record's `equipped_by` when no character points at it.
fn wearers(save: &mut impl SaveBackend, slot: u8) -> Vec<u8> {
    let mut out = Vec::new();
    for chr in 0..18u8 {
        let p = ply(chr);
        let wpn = save.read_byte(p + WPN_OFFSET);
        let arm = save.read_byte(p + ARM_OFFSET);
        if wpn == slot || arm == slot {
            out.push(chr);
        }
    }
    if out.is_empty() {
        let by = save.read_byte(gear_base(slot) + 6);
        if by != NOBODY && by < 18 {
            out.push(by);
        }
    }
    out
}

/// Runs `MsSetSaveParam(chr)` for each of `wearers`; returns the characters rebuilt.
fn rebuild(save: &mut impl SaveBackend, wearers: &[u8]) -> Result<Vec<u8>, String> {
    let mut rebuilt = Vec::with_capacity(wearers.len());
    for &chr in wearers {
        save.set_save_param(chr)?;
        rebuilt.push(chr);
    }
    Ok(rebuilt)
}

/// Checks the slot is not empty and returns its base address, armour flag, name record parts and ability words.
fn occupied(save: &mut impl SaveBackend, slot: u8) -> Result<(u32, bool, u16, u8, [u16; 4]), String> {
    let base = gear_base(slot);
    if save.read_byte(base + 2) == 0 {
        return Err(SLOT_EMPTY.to_string());
    }
    let armor = save.read_byte(base + 5) != 0;
    let name = u16::from(save.read_byte(base)) | (u16::from(save.read_byte(base + 1)) << 8);
    let character = save.read_byte(base + 4);
    let abilities = backend_abilities(save, base);
    Ok((base, armor, name, character, abilities))
}

fn equipped_by_json(save: &mut impl SaveBackend, base: u32) -> Value {
    let by = save.read_byte(base + 6);
    if by == NOBODY { Value::Null } else { json!(by) }
}

fn gear_kana(save: &mut impl SaveBackend) -> u8 {
    let at = 0x0113_079c;
    let mut word = 0u32;
    for i in 0..4u32 {
        word |= u32::from(save.read_byte(at + i)) << (8 * i);
    }
    ((word >> 3) & 1) as u8
}

/// Sets ability slot `index` (`1..=4`) of `slot` to `ability`, which must be one the customize table allows for the
/// piece's type, and rebuilds the wearer's derived stats when someone wears it.
pub(super) fn apply_set_gear_ability(
    save: &mut impl SaveBackend,
    slot: u8,
    index: u8,
    ability: u16,
) -> Result<Value, String> {
    if slot >= EQUIPMENT_SLOTS as u8 {
        return Err(format!("slot {slot} out of range (0..=199)"));
    }
    if !(1..=SLOTS_MAX).contains(&index) {
        return Err(format!("ability index {index} out of range (1..=4)"));
    }
    if !is_ability(ability) || is_empty_ability(ability) {
        return Err(format!("ability 0x{ability:04x} is not an auto-ability (0x8000..=0x8fff)"));
    }
    let (base, armor, name, character, abilities) = occupied(save, slot)?;
    let (valid_weapon, valid_armor) = valid_abilities(Bytes(|a| Some(save.read_byte(a))))
        .ok_or_else(|| "the game's customize table could not be read".to_string())?;
    let valid = if armor { &valid_armor } else { &valid_weapon };
    if !valid.contains(&ability) {
        let kind = if armor { "armor" } else { "weapon" };
        return Err(format!("ability 0x{ability:04x} is not a {kind} auto-ability"));
    }
    let slots = save.read_byte(base + RECORD_SLOTS);
    if index > slots {
        return Err(format!(
            "ability index {index} is beyond the gear's {slots} ability slot{}",
            if slots == 1 { "" } else { "s" }
        ));
    }
    // The game's customize menu never offers an ability the piece already holds (`build_kaizou_rows` marks it
    // taken), so one piece never carries the same auto-ability twice.
    if let Some(j) = abilities.iter().enumerate().position(|(j, &a)| j != usize::from(index - 1) && a == ability) {
        return Err(format!("ability 0x{ability:04x} is already in ability slot {}", j + 1));
    }
    let at = base + RECORD_ABILITIES + 2 * u32::from(index - 1);
    let before = abilities[usize::from(index - 1)];
    if before != ability {
        write_backend_u16(save, at, ability);
    }
    let after = u16::from(save.read_byte(at)) | (u16::from(save.read_byte(at + 1)) << 8);
    if after != ability {
        return Err(format!("the game did not keep ability 0x{ability:04x} in the slot"));
    }
    let changed = before != after;
    let wearers = wearers(save, slot);
    let rebuilt = if changed { rebuild(save, &wearers)? } else { Vec::new() };
    let now = backend_abilities(save, base);
    let record = name_record(name, character, gear_kana(save));
    Ok(json!({
        "ok": true,
        "op": "set_gear_ability",
        "slot": slot,
        "name": name,
        "name_record": record,
        "armor": armor,
        "index": index,
        "ability_before": before,
        "ability_after": after,
        "changed": changed,
        "slots": slots,
        "used": abilities_present(now),
        "abilities": now.to_vec(),
        "equipped_by": equipped_by_json(save, base),
        "wearers": wearers,
        "rebuilt": rebuilt,
    }))
}

/// Clears ability slot `index` (`1..=4`) of `slot`: writes the game's empty marker `0x00ff`, and rebuilds the
/// wearer's derived stats when someone wears it. Clearing an empty word changes nothing.
pub(super) fn apply_clear_gear_ability(save: &mut impl SaveBackend, slot: u8, index: u8) -> Result<Value, String> {
    if slot >= EQUIPMENT_SLOTS as u8 {
        return Err(format!("slot {slot} out of range (0..=199)"));
    }
    if !(1..=SLOTS_MAX).contains(&index) {
        return Err(format!("ability index {index} out of range (1..=4)"));
    }
    let (base, armor, name, character, abilities) = occupied(save, slot)?;
    let slots = save.read_byte(base + RECORD_SLOTS);
    if index > slots {
        return Err(format!(
            "ability index {index} is beyond the gear's {slots} ability slot{}",
            if slots == 1 { "" } else { "s" }
        ));
    }
    let at = base + RECORD_ABILITIES + 2 * u32::from(index - 1);
    let before = abilities[usize::from(index - 1)];
    if !is_empty_ability(before) {
        write_backend_u16(save, at, ABILITY_EMPTY_MARK);
    }
    let after = u16::from(save.read_byte(at)) | (u16::from(save.read_byte(at + 1)) << 8);
    if !is_empty_ability(after) {
        return Err("the game did not clear the ability slot".to_string());
    }
    let changed = before != after;
    let wearers = wearers(save, slot);
    let rebuilt = if changed { rebuild(save, &wearers)? } else { Vec::new() };
    let now = backend_abilities(save, base);
    let record = name_record(name, character, gear_kana(save));
    Ok(json!({
        "ok": true,
        "op": "clear_gear_ability",
        "slot": slot,
        "name": name,
        "name_record": record,
        "armor": armor,
        "index": index,
        "ability_before": before,
        "ability_after": after,
        "changed": changed,
        "slots": slots,
        "used": abilities_present(now),
        "abilities": now.to_vec(),
        "equipped_by": equipped_by_json(save, base),
        "wearers": wearers,
        "rebuilt": rebuilt,
    }))
}

/// Sets the slot count (`1..=4`) of `slot`, refusing fewer slots than the abilities present or than its last filled
/// ability slot; rebuilds the wearer's derived stats when someone wears it.
pub(super) fn apply_set_gear_slots(save: &mut impl SaveBackend, slot: u8, slots: u8) -> Result<Value, String> {
    if slot >= EQUIPMENT_SLOTS as u8 {
        return Err(format!("slot {slot} out of range (0..=199)"));
    }
    if !(SLOTS_MIN..=SLOTS_MAX).contains(&slots) {
        return Err(format!("slot count {slots} out of range (1..=4)"));
    }
    let (base, armor, name, character, abilities) = occupied(save, slot)?;
    let used = abilities_present(abilities);
    if slots < used {
        return Err(format!(
            "the gear has {used} auto-abilit{}; its slot count cannot be fewer",
            if used == 1 { "y" } else { "ies" }
        ));
    }
    // A Clear leaves its word empty in place, so abilities can sit past an empty word; the count must still cover
    // the last one (the game applies all four words, so one past the count would stay active but out of sight).
    if let Some(last) = abilities.iter().rposition(|&a| !is_empty_ability(a)) {
        let highest = last as u8 + 1;
        if slots < highest {
            return Err(format!("ability slot {highest} holds an auto-ability; its slot count cannot be fewer"));
        }
    }
    let before = save.read_byte(base + RECORD_SLOTS);
    if before != slots {
        save.write_byte(base + RECORD_SLOTS, slots);
    }
    let after = save.read_byte(base + RECORD_SLOTS);
    if after != slots {
        return Err(format!("the game did not keep {slots} slots"));
    }
    let changed = before != after;
    let wearers = wearers(save, slot);
    let rebuilt = if changed { rebuild(save, &wearers)? } else { Vec::new() };
    let record = name_record(name, character, gear_kana(save));
    Ok(json!({
        "ok": true,
        "op": "set_gear_slots",
        "slot": slot,
        "name": name,
        "name_record": record,
        "armor": armor,
        "slots_before": before,
        "slots_after": after,
        "used": used,
        "changed": changed,
        "abilities": abilities.to_vec(),
        "equipped_by": equipped_by_json(save, base),
        "wearers": wearers,
        "rebuilt": rebuilt,
    }))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::map_jump::CURRENT_MAP;
    use crate::save_editor::{apply_edit, parse_edit, read_section};
    use ffx_bridge::{Mem, VecMem};

    const BASE: u32 = 0x0110_0000;
    const LEN: usize = 0x0130_0000;
    const KAIZOU_T: u32 = 0x0181_0000;
    const A_ABILITY_T: u32 = 0x0181_2000;

    /// The game routines the edits called, in order.
    #[derive(Debug, Clone, Copy, PartialEq, Eq)]
    enum Called {
        SetSaveParam(u8),
    }

    struct GearBackend {
        mem: VecMem,
        calls: Vec<Called>,
    }

    /// Game memory as a read-only [`Source`].
    struct MemSrc<'a>(&'a VecMem);

    impl Source for MemSrc<'_> {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            self.0.read_bytes(addr, out);
            true
        }
    }

    fn off(addr: u32) -> usize {
        (addr - BASE) as usize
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

    /// A small `a_ability` table: id 1 is HP +20% (record `+0x55` = 20, `+0x56` bit 8), ids 2..=5 do nothing.
    fn install_a_ability(mem: &mut VecMem) {
        const STRIDE: u32 = 0x6c;
        mem.write(A_ABILITY_T, 1i16);
        mem.write(A_ABILITY_T + 8, 0u16);
        mem.write(A_ABILITY_T + 10, 5u16);
        mem.write(A_ABILITY_T + 12, u16::try_from(STRIDE).unwrap());
        mem.write(A_ABILITY_T + 14, 0u16);
        mem.write(A_ABILITY_T + 16, 0x20u32);
        let rec = A_ABILITY_T + 0x20 + STRIDE;
        mem.write(rec + 0x55, 20u8);
        mem.write(rec + 0x56, 1u16 << 8);
        mem.write(ffx_kernel::bridge::A_ABILITY.sym, A_ABILITY_T);
    }

    /// The customize table: six 8-byte rows.
    /// row 0: weapon, 0x8001; row 1: armour, 0x8002; row 2: both, 0x8003; row 3: weapon, 0x8001 (duplicate);
    /// row 4: weapon, 0x8004; row 5: neither, 0x8005.
    fn install_kaizou(mem: &mut VecMem) {
        const DATA: u32 = KAIZOU_T + 0x20;
        mem.write(KAIZOU_TABLE, KAIZOU_T);
        mem.write(KAIZOU_T, 1i16);
        mem.write(KAIZOU_T + 8, 0u16);
        mem.write(KAIZOU_T + 10, 5u16);
        mem.write(KAIZOU_T + 12, 8u16);
        mem.write(KAIZOU_T + 14, 0u16);
        mem.write(KAIZOU_T + 16, 0x20u32);
        for (k, mask, ability) in [
            (0u32, 1u8, 0x8001u16),
            (1, 2, 0x8002),
            (2, 3, 0x8003),
            (3, 1, 0x8001),
            (4, 1, 0x8004),
            (5, 0, 0x8005),
        ] {
            let row = DATA + 8 * k;
            mem.write(row, mask);
            mem.write(row + 2, ability);
            mem.write(row + 4, 0x2001u16);
        }
    }

    #[allow(clippy::too_many_arguments)] // one argument per record field keeps the fixtures readable
    fn put_gear(
        mem: &mut VecMem,
        slot: u8,
        name: u16,
        in_use: u8,
        flags: u8,
        character: u8,
        armor: u8,
        equipped_by: u8,
        slots: u8,
        abilities: [u16; 4],
    ) {
        let base = gear_base(slot);
        mem.write(base, name);
        mem.write(base + 2, in_use);
        mem.write(base + 3, flags);
        mem.write(base + 4, character);
        mem.write(base + 5, armor);
        mem.write(base + 6, equipped_by);
        mem.write(base + RECORD_SLOTS, slots);
        for (k, a) in abilities.iter().enumerate() {
            mem.write(base + RECORD_ABILITIES + 2 * k as u32, *a);
        }
    }

    impl GearBackend {
        fn new() -> Self {
            let mut mem = VecMem::new(BASE, LEN);
            mem.write(CURRENT_MAP, 1u32);
            install_a_ability(&mut mem);
            install_kaizou(&mut mem);
            // slot 0: Tidus's weapon (in use, equipped), slots 2, abilities [0x8002, empty, empty, empty]
            put_gear(&mut mem, 0, 0x0001, 1, 0, 0, 0, 0, 2, [0x8002, 0, 0xff, 0xff]);
            // slot 1: Yuna's armour (in use, unequipped), slots 1, abilities [0x8003, ...]
            put_gear(&mut mem, 1, 0x0002, 1, 0, 1, 1, NOBODY, 1, [0x8003, 0xff, 0xff, 0xff]);
            // slot 2: empty
            // slot 3: Tidus's spare weapon (in use, unequipped), slots 1, no abilities
            put_gear(&mut mem, 3, 0x0003, 1, 0, 0, 0, NOBODY, 1, [0, 0xff, 0xff, 0xff]);
            // every character starts with no gear pointers
            for chr in 0..18u8 {
                let p = ply(chr);
                mem.write(p + WPN_OFFSET, 0xffu8);
                mem.write(p + ARM_OFFSET, 0xffu8);
            }
            // Yuna's armour worn by Yuna (slot 1)
            let y = ply(1);
            mem.write(y + ARM_OFFSET, 1u8);
            // Tidus wears slot 0, joined, base 100 HP, 10 MP, 5 of each stat
            let t = ply(0);
            mem.write(t + 4, 100u32);
            mem.write(t + 8, 10u32);
            mem.write_bytes(t + 0x0c, &[5; 8]);
            mem.write(t + 0x2c, 0x01u8);
            mem.write(t + WPN_OFFSET, 0u8);
            mem.write(t + ARM_OFFSET, 0xffu8);
            mem.write(y + 0x2c, 0x01u8);
            mem.write(y + 4, 50u32);
            mem.write(y + 8, 5u32);
            mem.write_bytes(y + 0x0c, &[5; 8]);
            ffx_battle::save_param::bridge::ms_set_save_param(&mut mem, 0);
            ffx_battle::save_param::bridge::ms_set_save_param(&mut mem, 1);
            Self { mem, calls: Vec::new() }
        }
        fn whole(&self) -> Vec<u8> {
            self.mem.bytes.clone()
        }
        fn max_hp(&self, chr: u8) -> u32 {
            self.mem.read(ply(chr) + 0x24)
        }
    }

    impl SaveBackend for GearBackend {
        fn current_map(&mut self) -> u32 {
            1
        }
        fn read_byte(&mut self, addr: u32) -> u8 {
            self.mem.read(addr)
        }
        fn write_byte(&mut self, addr: u32, val: u8) {
            self.mem.write(addr, val);
        }
        fn set_ply_join(&mut self, _chr: u8, _on: bool) -> Result<(), String> {
            unreachable!("slice 1's edits")
        }
        fn exchange_party(&mut self, _chr: u8, _slot: i32) -> Result<u32, String> {
            unreachable!("slice 1's edits")
        }
        fn refresh_menu_party(&mut self) -> Result<(), String> {
            unreachable!("slice 1's edits")
        }
        fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String> {
            unreachable!("lane B445's edits")
        }
        fn reload_room(&mut self, _map: u16, _entrance: u8) -> Result<String, String> {
            unreachable!("lane B445's edits")
        }
        fn save_item_use(&mut self, _item: u32, _n: i32) -> Result<i32, String> {
            unreachable!("slice 4's edits")
        }
        fn important_get(&mut self, _id: u32) -> Result<u32, String> {
            unreachable!("slice 4's edits")
        }
        fn important_set(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's edits")
        }
        fn important_reset(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's edits")
        }
        fn tk_important_set(&mut self, _id: u32) -> Result<(), String> {
            unreachable!("slice 4's edits")
        }
        fn set_save_param(&mut self, chr: u8) -> Result<(), String> {
            self.calls.push(Called::SetSaveParam(chr));
            ffx_battle::save_param::bridge::ms_set_save_param(&mut self.mem, u32::from(chr));
            Ok(())
        }
    }

    fn set_ability(b: &mut GearBackend, slot: u8, index: u8, ability: u16) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetGearAbility { slot, index, ability })
    }

    fn clear_ability(b: &mut GearBackend, slot: u8, index: u8) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::ClearGearAbility { slot, index })
    }

    fn set_slots(b: &mut GearBackend, slot: u8, slots: u8) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetGearSlots { slot, slots })
    }

    fn j(text: &str) -> String {
        text.replace('\'', "\"")
    }

    // ---- reads --------------------------------------------------------------------------------------------------

    #[test]
    fn gear_section_lists_slots_in_use_in_order_with_abilities_and_valid_ids() {
        let b = GearBackend::new();
        let out = read_section(&MemSrc(&b.mem), "gear").expect("gear").expect("a game is loaded");
        assert_eq!(out["capacity"], 200);
        assert_eq!(out["used"], 3);
        let rows = out["gear"].as_array().expect("gear rows");
        let slots: Vec<u64> = rows.iter().map(|r| r["slot"].as_u64().unwrap_or(0)).collect();
        assert_eq!(slots, vec![0, 1, 3], "only slots in use, in slot order");
        // slot 0: Tidus's equipped weapon
        assert_eq!(rows[0]["name"], 0x0001);
        assert_eq!(rows[0]["name_record"], 0x00000001u32);
        assert_eq!(rows[0]["owner"], 0);
        assert_eq!(rows[0]["armor"], false);
        assert_eq!(rows[0]["equipped_by"], 0);
        assert_eq!(rows[0]["slots"], 2);
        assert_eq!(rows[0]["used"], 1);
        assert_eq!(rows[0]["abilities"], json!([0x8002, 0, 0xff, 0xff]));
        assert_eq!(rows[0]["flags"], 0);
        // slot 1: Yuna's unequipped armour
        assert_eq!(rows[1]["armor"], true);
        assert_eq!(rows[1]["equipped_by"], Value::Null);
        assert_eq!(rows[1]["used"], 1);
        // slot 3: the spare weapon, no abilities
        assert_eq!(rows[2]["used"], 0);
        // the game's customize table, deduplicated and per type
        assert_eq!(out["valid_ability_ids"]["weapon"], json!([0x8001, 0x8003, 0x8004]));
        assert_eq!(out["valid_ability_ids"]["armor"], json!([0x8002, 0x8003]));

        let none = read_section(&MemSrc(&b.mem), "nope");
        assert!(none.is_err(), "unknown section fails");
    }

    #[test]
    fn gear_section_is_none_without_a_game() {
        let mut mem = VecMem::new(BASE, 0x0030_0000);
        mem.write(CURRENT_MAP, 0u32);
        assert!(read_gear_json(&MemSrc(&mem)).is_none());
    }

    // ---- ability set ---------------------------------------------------------------------------------------------

    #[test]
    fn set_gear_ability_writes_the_exact_two_bytes_and_rebuilds_the_equipped_wearer() {
        let mut b = GearBackend::new();
        assert_eq!(b.max_hp(0), 100, "no HP boost yet");
        let before = b.whole();
        let r = set_ability(&mut b, 0, 2, 0x8001).expect("set HP +20%");
        assert_eq!(r["ability_before"], 0);
        assert_eq!(r["ability_after"], 0x8001);
        assert_eq!(r["changed"], true);
        assert_eq!(r["used"], 2);
        assert_eq!(r["slots"], 2);
        assert_eq!(r["armor"], false);
        assert_eq!(r["wearers"], json!([0]));
        assert_eq!(r["rebuilt"], json!([0]));
        assert_eq!(b.calls, [Called::SetSaveParam(0)]);
        // ability slot 2 of slot 0: base + 0x0e + 2 = base + 0x10: 0x8001 little-endian
        assert_eq!(b.mem.read::<u16>(gear_base(0) + RECORD_ABILITIES + 2), 0x8001);
        // the wearer's derived maximum HP changed at once: 100 → 120 (HP +20%)
        assert_eq!(b.max_hp(0), 120);
        // the whole-memory diff: the two ability bytes and the rebuilt max HP
        let d = diff(&before, &b.whole());
        assert_eq!(d[0], (off(gear_base(0) + RECORD_ABILITIES + 2), 0x00, 0x01));
        assert_eq!(d[1], (off(gear_base(0) + RECORD_ABILITIES + 3), 0x00, 0x80));
        // 100 = 0x64 → 120 = 0x78; nothing else in the whole memory changes
        assert_eq!(d[2..], [(off(ply(0) + 0x24), 0x64, 0x78)].to_vec(), "no other byte of memory changes");
    }

    #[test]
    fn set_gear_ability_on_unequipped_gear_writes_only_its_two_bytes_and_rebuilds_nobody() {
        let mut b = GearBackend::new();
        let before = b.whole();
        let r = set_ability(&mut b, 3, 1, 0x8004).expect("set an ability on the spare weapon");
        assert_eq!(r["used"], 1);
        assert_eq!(r["wearers"], json!([]));
        assert_eq!(r["rebuilt"], json!([]));
        assert_eq!(b.calls, []);
        assert_eq!(
            diff(&before, &b.whole()),
            vec![
                (off(gear_base(3) + RECORD_ABILITIES), 0x00, 0x04),
                (off(gear_base(3) + RECORD_ABILITIES + 1), 0x00, 0x80),
            ]
        );
    }

    #[test]
    fn set_gear_ability_accepts_an_ability_valid_for_both_types_on_armour() {
        let mut b = GearBackend::new();
        let r = set_ability(&mut b, 1, 1, 0x8003).expect("0x8003 is listed for both types");
        assert_eq!(r["armor"], true);
        assert_eq!(r["changed"], false, "already there");
        assert_eq!(r["ability_after"], 0x8003);
        assert_eq!(b.calls, [], "nothing changed, nothing rebuilt");
    }

    #[test]
    fn set_gear_ability_refuses_an_unknown_ability_for_the_piece_type() {
        let mut b = GearBackend::new();
        let before = b.whole();
        // 0x8002 is armour-only, 0x8005 is listed for neither
        for (slot, ability, kind) in [(0u8, 0x8002u16, "weapon"), (0, 0x8005, "weapon"), (1, 0x8001, "armor"), (1, 0x8005, "armor")] {
            let e = set_ability(&mut b, slot, 1, ability).expect_err("refused");
            assert!(e.contains(&format!("not a {kind} auto-ability")), "{e}");
        }
        assert_eq!(diff(&before, &b.whole()), vec![], "a refused edit writes nothing");
        assert_eq!(b.calls, []);
    }

    #[test]
    fn edits_refuse_empty_slots_and_indexes_beyond_the_slot_count() {
        let mut b = GearBackend::new();
        let before = b.whole();
        assert_eq!(set_ability(&mut b, 2, 1, 0x8001).unwrap_err(), SLOT_EMPTY);
        assert_eq!(clear_ability(&mut b, 2, 1).unwrap_err(), SLOT_EMPTY);
        assert_eq!(set_slots(&mut b, 2, 2).unwrap_err(), SLOT_EMPTY);
        // slot 1 has 1 slot: index 2 is beyond it
        let e = set_ability(&mut b, 1, 2, 0x8002).unwrap_err();
        assert!(e.contains("beyond the gear's 1 ability slot"), "{e}");
        let e = clear_ability(&mut b, 1, 2).unwrap_err();
        assert!(e.contains("beyond the gear's 1 ability slot"), "{e}");
        assert_eq!(diff(&before, &b.whole()), vec![]);
        assert_eq!(b.calls, []);
    }

    // ---- ability clear -------------------------------------------------------------------------------------------

    #[test]
    fn clear_gear_ability_writes_the_empty_marker_and_rebuilds_the_wearer() {
        let mut b = GearBackend::new();
        let before = b.whole();
        let r = clear_ability(&mut b, 0, 1).expect("clear slot 1 of the weapon");
        assert_eq!(r["ability_before"], 0x8002);
        assert_eq!(r["ability_after"], ABILITY_EMPTY_MARK);
        assert_eq!(r["changed"], true);
        assert_eq!(r["used"], 0);
        assert_eq!(r["rebuilt"], json!([0]));
        assert_eq!(b.calls, [Called::SetSaveParam(0)]);
        assert_eq!(
            diff(&before, &b.whole()),
            vec![
                (off(gear_base(0) + RECORD_ABILITIES), 0x02, 0xff),
                (off(gear_base(0) + RECORD_ABILITIES + 1), 0x80, 0x00),
            ]
        );
        // clearing an already empty word changes nothing and rebuilds nobody
        let before = b.whole();
        b.calls.clear();
        let r = clear_ability(&mut b, 0, 2).expect("clear an empty slot");
        assert_eq!(r["changed"], false);
        assert_eq!(r["ability_before"], 0);
        assert_eq!(r["ability_after"], 0);
        assert_eq!(r["rebuilt"], json!([]));
        assert_eq!(b.calls, []);
        assert_eq!(diff(&before, &b.whole()), vec![]);
    }

    // ---- slot count ----------------------------------------------------------------------------------------------

    #[test]
    fn set_gear_slots_writes_the_count_and_refuses_fewer_than_the_abilities_present() {
        let mut b = GearBackend::new();
        // slot 0 has one ability present: 2 → 1 is allowed and rebuilds Tidus
        let before = b.whole();
        let r = set_slots(&mut b, 0, 1).expect("lower the count to 1");
        assert_eq!(r["slots_before"], 2);
        assert_eq!(r["slots_after"], 1);
        assert_eq!(r["used"], 1);
        assert_eq!(r["changed"], true);
        assert_eq!(r["rebuilt"], json!([0]));
        assert_eq!(b.calls, [Called::SetSaveParam(0)]);
        assert_eq!(diff(&before, &b.whole()), vec![(off(gear_base(0) + RECORD_SLOTS), 2, 1)]);
        // the spare (unequipped, no abilities): 1 → 2 rebuilds nobody
        let r = set_slots(&mut b, 3, 2).expect("raise the spare to 2");
        assert_eq!(r["slots_after"], 2);
        assert_eq!(r["equipped_by"], Value::Null);
        assert_eq!(r["rebuilt"], json!([]));
        // fill both ability slots of the spare (both weapon-valid)
        set_ability(&mut b, 3, 1, 0x8001).expect("fill ability slot 1");
        set_ability(&mut b, 3, 2, 0x8003).expect("fill ability slot 2");
        b.calls.clear();
        // now the spare has 2 present: 1 is refused
        let before = b.whole();
        let e = set_slots(&mut b, 3, 1).expect_err("two abilities present");
        assert!(e.contains("has 2 auto-abilities"), "{e}");
        assert!(e.contains("cannot be fewer"), "{e}");
        assert_eq!(diff(&before, &b.whole()), vec![]);
        assert_eq!(b.calls, []);
        // the same count changes nothing
        let r = set_slots(&mut b, 3, 2).expect("same count");
        assert_eq!(r["changed"], false);
        assert_eq!(r["rebuilt"], json!([]));
    }

    #[test]
    fn set_gear_ability_refuses_an_ability_the_piece_already_has_in_another_slot() {
        // Review (B499): the game's customize list marks an ability the piece already has as taken (row kind 0xc,
        // `build_kaizou_rows`), so one piece never holds the same auto-ability twice.
        let mut b = GearBackend::new();
        set_ability(&mut b, 3, 1, 0x8001).expect("the spare weapon takes 0x8001 in ability slot 1");
        set_slots(&mut b, 3, 2).expect("two slots");
        b.calls.clear();
        let before = b.whole();
        let e = set_ability(&mut b, 3, 2, 0x8001).expect_err("0x8001 is already in ability slot 1");
        assert!(e.contains("already in ability slot 1"), "{e}");
        assert_eq!(diff(&before, &b.whole()), vec![], "a refused edit writes nothing");
        assert_eq!(b.calls, []);
        // the same ability in its own slot is a no-op, not a duplicate
        let r = set_ability(&mut b, 3, 1, 0x8001).expect("same slot, same ability");
        assert_eq!(r["changed"], false);
    }

    #[test]
    fn set_gear_slots_refuses_a_count_that_leaves_an_ability_past_it() {
        // Review (B499): a clear leaves a hole, so "fewer than the abilities present" is not enough: [empty, X] with
        // 2 slots must not go to 1, or X sits past the count where the game's customize screen cannot reach it while
        // `MsSetSaveParam` (which reads all four words) still applies it.
        let mut b = GearBackend::new();
        clear_ability(&mut b, 0, 1).expect("empty ability slot 1 of Tidus's weapon");
        set_ability(&mut b, 0, 2, 0x8001).expect("ability slot 2 holds HP +20%");
        b.calls.clear();
        let before = b.whole();
        let e = set_slots(&mut b, 0, 1).expect_err("ability slot 2 holds an ability");
        assert!(e.contains("ability slot 2 holds an auto-ability"), "{e}");
        assert!(e.contains("cannot be fewer"), "{e}");
        assert_eq!(diff(&before, &b.whole()), vec![]);
        assert_eq!(b.calls, []);
    }

    #[test]
    fn equipped_armour_edit_rebuilds_its_wearer() {
        let mut b = GearBackend::new();
        // Yuna wears slot 1 (armour, ability 0x8003 gives nothing); swap in 0x8002 and the rebuild is called
        let r = set_ability(&mut b, 1, 1, 0x8002).expect("set armour ability");
        assert_eq!(r["rebuilt"], json!([1]));
        assert_eq!(b.calls, [Called::SetSaveParam(1)]);
    }

    // ---- parsing -------------------------------------------------------------------------------------------------

    #[test]
    fn parse_edit_accepts_gear_ops_and_validates_their_arguments() {
        assert_eq!(
            parse_edit(&j("{'op':'set_gear_ability','slot':0,'index':2,'ability':32769}")).expect("parse"),
            SaveEdit::SetGearAbility { slot: 0, index: 2, ability: 0x8001 }
        );
        assert_eq!(
            parse_edit(&j("{'op':'clear_gear_ability','slot':199,'index':4}")).expect("parse"),
            SaveEdit::ClearGearAbility { slot: 199, index: 4 }
        );
        assert_eq!(
            parse_edit(&j("{'op':'set_gear_slots','slot':3,'slots':1}")).expect("parse"),
            SaveEdit::SetGearSlots { slot: 3, slots: 1 }
        );
        for (bad, needle) in [
            ("{'op':'set_gear_ability','slot':200,'index':1,'ability':32769}", "slot 200 out of range"),
            ("{'op':'set_gear_ability','slot':0,'index':0,'ability':32769}", "ability index 0 out of range"),
            ("{'op':'set_gear_ability','slot':0,'index':5,'ability':32769}", "ability index 5 out of range"),
            ("{'op':'set_gear_ability','slot':0,'index':1,'ability':32767}", "not an auto-ability"),
            ("{'op':'set_gear_ability','slot':0,'index':1,'ability':36864}", "not an auto-ability"),
            ("{'op':'clear_gear_ability','slot':0,'index':5}", "ability index 5 out of range"),
            ("{'op':'set_gear_slots','slot':0,'slots':0}", "slot count 0 out of range"),
            ("{'op':'set_gear_slots','slot':0,'slots':5}", "slot count 5 out of range"),
            ("{'op':'set_gear_slots','slot':0,'slots':2}", ""),
        ] {
            let r = parse_edit(&j(bad));
            if needle.is_empty() {
                assert!(r.is_ok(), "{bad}: {r:?}");
            } else {
                let e = r.expect_err(bad);
                assert!(e.contains(needle), "{bad}: {e}");
            }
        }
    }
}
