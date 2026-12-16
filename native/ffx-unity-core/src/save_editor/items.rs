// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B457, save-editor-4): the inventory, the key items and the Al Bhed primers of the save editor.

//! Slice 4 of the save editor (lane B457): a section of [`super`], on the same queue, gate and C ABI as slice 1.
//!
//! - **Items** ([`read_items_json`], [`apply_set_item_count`]): the inventory is `0x70` slots of a `u16` id
//!   (`0x0113095c`, `g_SaveData + 0x3ecc`) and a `u8` count (`0x01130b5c`, `+0x40cc`). A write is one call of the
//!   game's `MsSaveItemUse(item, n)`: it changes the count of the slot that holds the item (marks it got or used, and
//!   empties the slot with id `0xff` at 0), or puts a new item in the first free slot (`id == 0 || count == 0`), and
//!   rebuilds the battle item lists. A new item without a free slot is refused ("the inventory is full"); a count is
//!   `0..=99`, the game's own maximum for a slot.
//! - **Key items** ([`read_key_items_json`], [`apply_set_key_item`]): `g_SaveImportant` (`0x01130f1c`); key item `n` is
//!   bit `n & 0xf` of `u16` word `n >> 4`. Held goes through `MsImportantSet` and no longer held through
//!   `MsImportantReset`, the game's own two routines. The catalogue is read from the kernel's `important` table (`0xa000`
//!   on, until the record whose byte `+0x10` is `0xff`, the rule of `TkCalcImportantListMax`). [`STORY_KEY_ITEMS`]
//!   lists the key items an event script asks for with a constant id (native `0x0160`) and [`ENGINE_KEY_ITEMS`] the
//!   ones the game's own Aeons menu asks for; removing one of either needs `confirm`.
//! - **Al Bhed primers** ([`read_primers_json`], [`apply_set_primer`]): a primer is a key item (`0xa004 + letter`) and a
//!   letter bit (`g_SaveData + 0x3d10`, the word the Al Bhed text reads). Known goes through `TkMsImportantSet`, the
//!   pickup's own routine (the key item, then `TOSetCollectBit`); unknown is `MsImportantReset` with the letter bit
//!   cleared, which is what the game's debug reset does to each primer. The Primer Helper reads the same word.
//!
//! Item and key item names are the game's text: the host resolves them at run time; nothing here names them.

use serde_json::{Value, json};

use super::{SAVE_DATA_BASE, SaveBackend, SaveEdit, game_loaded, read_u8, read_u32};
use crate::battle::Source;
use crate::cheats::{ITEM_ID_MAX, ITEM_ID_MIN, ITEM_MAX_COUNT, PRIMER_ALL, PRIMER_KNOWN};

/// The inventory (`g_SaveItem`): `0x70` `u16` ids, then `0x70` `u8` counts.
pub const ITEM_IDS: u32 = 0x0113_095c;
pub const ITEM_COUNTS: u32 = 0x0113_0b5c;
pub const ITEM_SLOTS: u32 = 0x70;

/// `g_SaveImportant`: 8 `u16` words; key item `n` is bit `n & 0xf` of word `n >> 4`.
pub const IMPORTANT: u32 = 0x0113_0f1c;
/// Key items are ids `0xa000` on; `MsImportantGet` answers 0 from `0xa080` on.
pub const KEY_ITEM_FIRST: u16 = 0xa000;
pub const KEY_ITEM_LAST: u16 = 0xa07f;
/// `g_KernelImportant`: the kernel's `important` table, in the `MsGetExcelData` layout.
pub const KERNEL_IMPORTANT: u32 = 0x0113_34c0;
/// The byte of a key item record that ends the list (`TkCalcImportantListMax`): `0xff` on the first id after the last.
pub const KEY_ITEM_LIST_END: u32 = 0x10;

/// Native game routines, called on the game thread (`MsSaveItemUse` and `TkMsImportantSet` are `cheats`').
pub const MS_IMPORTANT_GET: u32 = 0x0079_0800;
pub const MS_IMPORTANT_SET: u32 = 0x0079_0930;
pub const MS_IMPORTANT_RESET: u32 = 0x0079_07a0;

/// The primer of letter `0` is key item `0xa004` (`TkMsImportantSet(0xa004 + letter)`).
pub const PRIMER_FIRST: u16 = 0xa004;
pub const PRIMER_COUNT: u8 = 26;
/// The save's count of primers picked up (`g_SaveData + 0xc4c`, `u8`): the pickup's script adds 1. Read-only here: the
/// editor sets letters, as the game's debug reset and the Primer Helper's "learn" do, and leaves the count alone.
pub const PRIMER_COUNT_OFFSET: u32 = 0x0c4c;

/// Why a new item could not be added: every slot is taken.
pub const INVENTORY_FULL: &str = "the inventory is full";
/// Why a key item a script asks for was not removed on the first press.
pub const STORY_CONFIRM: &str = "a key item the game checks for: press again to confirm";

/// The key items an event script asks whether the player has, with a constant id (`pushimm`/`pushc`, then native
/// `0x0160`): the census `story_key_items_match_shipped_scripts` regenerates this list from the shipped scripts. In the
/// shipped game they are the mirrors and the Rusty Sword of the celestial weapons, the crests and sigils, and the
/// Blossom Crown and Flower Scepter of the Magus Sisters: each a one-time pickup a later scene asks for, so the editor
/// removes one only on a second, confirmed press. Primers are not listed: they have their own routine and tab.
pub const STORY_KEY_ITEMS: &[u16] = &[
    0xa002, 0xa003, 0xa021, 0xa023, 0xa024, 0xa025, 0xa026, 0xa027, 0xa028, 0xa02a, 0xa02b, 0xa02c, 0xa02d, 0xa02e, 0xa02f,
    0xa030, 0xa031, 0xa032, 0xa033,
];

/// The key items the game's own code asks for (`MsImportantGet` with a constant id, outside the scripts): Summoner's
/// Soul, Aeon's Soul and record `0xa022` open the Aeons menu's Customize and Learn rows (`MenuSummon_Open`) and the
/// grow list (`TkMn2BuildItemList` kind 3). No script asks for them, but each is a one-time pickup: releasing one hides
/// a menu the player cannot get back, so it asks for a second press too. The test
/// `key_items_the_aeons_menu_checks_need_a_second_press` runs the game's menu routine and checks this list.
pub const ENGINE_KEY_ITEMS: &[u16] = &[0xa01e, 0xa01f, 0xa022];

/// Whether removing key item `id` asks for a second press: a shipped script or the game's own code asks for it.
#[must_use]
pub fn is_story_critical(id: u16) -> bool {
    STORY_KEY_ITEMS.contains(&id) || ENGINE_KEY_ITEMS.contains(&id)
}

/// Whether `item` is an item of the inventory (`0x2000..=0x206f`, what `MsSaveItemUse` and `grant_item` take).
#[must_use]
pub fn is_item(item: u16) -> bool {
    (ITEM_ID_MIN..=ITEM_ID_MAX).contains(&u32::from(item))
}

/// Whether `id` is a key item (`0xa000..=0xa07f`).
#[must_use]
pub fn is_key_item(id: u16) -> bool {
    (KEY_ITEM_FIRST..=KEY_ITEM_LAST).contains(&id)
}

/// The letter (`0..=25`) whose primer is key item `id`, if it is one.
#[must_use]
pub fn primer_letter(id: u16) -> Option<u8> {
    let letter = id.checked_sub(PRIMER_FIRST)?;
    (letter < u16::from(PRIMER_COUNT)).then(|| u8::try_from(letter).expect("below 26"))
}

/// The letter (`0..=25`) of primer `n` (`1..=26`, the game's numerals I..XXVI).
#[must_use]
pub fn primer_letter_of(n: u8) -> Option<u8> {
    let letter = n.checked_sub(1)?;
    (letter < PRIMER_COUNT).then_some(letter)
}

// ---- Reads ----------------------------------------------------------------------------------------------------------

fn read_u16(src: &impl Source, at: u32) -> Option<u16> {
    let lo = read_u8(src, at)?;
    let hi = read_u8(src, at + 1)?;
    Some(u16::from(lo) | (u16::from(hi) << 8))
}

/// `MsGetExcelData`'s record of the 12-bit id `id12` in the kernel table at `table` (the first segment's first record
/// for an id outside every segment), as the game's own key item list walk reads it.
/// `kernel_tables_match_the_catalogues` checks it against the game's routine on the shipped table.
fn excel_record(src: &impl Source, table: u32, id12: u32) -> Option<u32> {
    let count = i32::from(i16::from_le_bytes([read_u8(src, table)?, read_u8(src, table + 1)?]));
    let mut seg = table + 8;
    let mut found = false;
    for _ in 0..count.max(0) {
        let first = u32::from(read_u16(src, seg)?);
        let last = u32::from(read_u16(src, seg + 2)?);
        if first <= id12 && id12 <= last {
            found = true;
            break;
        }
        seg += 12;
    }
    if !found {
        seg = table + 8;
    }
    let data = read_u32(src, seg + 8)?;
    if !found {
        return Some(table.wrapping_add(data));
    }
    let first = u32::from(read_u16(src, seg)?);
    let stride = u32::from(read_u16(src, seg + 4)?);
    Some(table.wrapping_add(data).wrapping_add(stride.wrapping_mul(id12.wrapping_sub(first))))
}

/// How many key items the loaded game has: `TkCalcImportantListMax`'s rule, ids `0xa000` on until the record whose
/// byte `+0x10` is `0xff`, at most 128 (the bits `g_SaveImportant` has). `MsImportantPtr` masks the id to 12 bits, so
/// record `n` is key item `0xa000 + n` whatever the caller's high bits.
pub fn key_item_count(src: &impl Source) -> Option<u16> {
    let table = read_u32(src, KERNEL_IMPORTANT)?;
    if table == 0 {
        return Some(0);
    }
    for n in 0..=u32::from(KEY_ITEM_LAST - KEY_ITEM_FIRST) {
        let record = excel_record(src, table, n)?;
        if read_u8(src, record.wrapping_add(KEY_ITEM_LIST_END))? == 0xff {
            return Some(u16::try_from(n).unwrap_or(u16::MAX));
        }
    }
    Some(KEY_ITEM_LAST - KEY_ITEM_FIRST + 1)
}

/// The 16 bytes of `g_SaveImportant`.
fn important_words(src: &impl Source) -> Option<[u16; 8]> {
    let mut words = [0u16; 8];
    for (i, word) in words.iter_mut().enumerate() {
        *word = read_u16(src, IMPORTANT + 2 * i as u32)?;
    }
    Some(words)
}

/// Whether key item `id` is held in `words` (`g_SaveImportant`).
#[must_use]
pub fn important_held(words: &[u16; 8], id: u16) -> bool {
    let bit = u32::from(id & 0x00ff);
    words[(bit >> 4) as usize] & (1u16 << (bit & 0xf)) != 0
}

/// The inventory section JSON, or `None` when no game is loaded: `held` lists the items in inventory (slot) order.
#[must_use]
pub fn read_items_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let mut held = Vec::new();
    let mut first_free = None;
    for slot in 0..ITEM_SLOTS {
        let id = read_u16(src, ITEM_IDS + 2 * slot)?;
        let count = read_u8(src, ITEM_COUNTS + slot)?;
        // free is the game's own rule (`MsSaveItemUse`): an empty id or a zero count
        if id == 0 || count == 0 {
            if first_free.is_none() {
                first_free = Some(slot);
            }
        } else {
            held.push(json!({ "slot": slot, "item": id, "count": count }));
        }
    }
    let used = u32::try_from(held.len()).unwrap_or(u32::MAX);
    Some(json!({
        "capacity": ITEM_SLOTS,
        "used": used,
        "free": ITEM_SLOTS.saturating_sub(used),
        "first_free": first_free,
        "held": held,
        "ids": (ITEM_ID_MIN..=ITEM_ID_MAX).collect::<Vec<u32>>(),
    }))
}

/// The key items section JSON, or `None` when no game is loaded: every key item of the loaded game's catalogue, in
/// id order, with `held` and `story` (its removal asks for a second press).
#[must_use]
pub fn read_key_items_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let total = key_item_count(src)?;
    let words = important_words(src)?;
    let mut items = Vec::new();
    let mut held_count = 0u32;
    for n in 0..total {
        let id = KEY_ITEM_FIRST + n;
        let held = important_held(&words, id);
        if held {
            held_count += 1;
        }
        items.push(json!({ "id": id, "held": held, "story": is_story_critical(id) }));
    }
    Some(json!({ "total": total, "held": held_count, "items": items }))
}

/// The primers section JSON, or `None` when no game is loaded: for each primer its letter bit and its key item, the
/// mask of known letters, and the save's own primer count (read-only).
#[must_use]
pub fn read_primers_json(src: &impl Source) -> Option<Value> {
    if !game_loaded(src) {
        return None;
    }
    let known = read_u32(src, PRIMER_KNOWN)? & PRIMER_ALL;
    let counter = read_u8(src, SAVE_DATA_BASE + PRIMER_COUNT_OFFSET)?;
    let words = important_words(src)?;
    let mut primers = Vec::new();
    for letter in 0..PRIMER_COUNT {
        let mask = 1u32 << letter;
        let id = PRIMER_FIRST + u16::from(letter);
        primers.push(json!({
            "n": letter + 1,
            "item": id,
            "known": known & mask != 0,
            "held": important_held(&words, id),
        }));
    }
    Some(json!({
        "known_mask": known,
        "known_count": known.count_ones(),
        "counter": counter,
        "primers": primers,
    }))
}

// ---- Edits ----------------------------------------------------------------------------------------------------------

fn required_u64(v: &Value, field: &str, op: &str) -> Result<u64, String> {
    v.get(field)
        .and_then(Value::as_u64)
        .ok_or_else(|| format!("{op}: '{field}' must be a whole number"))
}

fn optional_bool(v: &Value, field: &str) -> Result<bool, String> {
    match v.get(field) {
        None | Some(Value::Null) => Ok(false),
        Some(Value::Bool(b)) => Ok(*b),
        Some(_) => Err(format!("'{field}' must be a boolean")),
    }
}

/// `{"op":"set_item_count","item":0x2xxx,"count":0..=99}`.
pub(super) fn parse_set_item_count(v: &Value) -> Result<SaveEdit, String> {
    let raw = required_u64(v, "item", "set_item_count")?;
    let Ok(item) = u16::try_from(raw) else {
        return Err(format!("set_item_count: item 0x{raw:x} is not an item (0x{ITEM_ID_MIN:x}..=0x{ITEM_ID_MAX:x})"));
    };
    if !is_item(item) {
        return Err(format!("set_item_count: item 0x{item:04x} is not an item (0x{ITEM_ID_MIN:x}..=0x{ITEM_ID_MAX:x})"));
    }
    let count = required_u64(v, "count", "set_item_count")?;
    if count > u64::from(ITEM_MAX_COUNT) {
        return Err(format!("set_item_count: count {count} out of range (0..={ITEM_MAX_COUNT})"));
    }
    Ok(SaveEdit::SetItemCount { item, count: count as u8 })
}

/// `{"op":"set_key_item","item":0xa0xx,"held":bool,"confirm":bool}` (`confirm` is false when left out).
pub(super) fn parse_set_key_item(v: &Value) -> Result<SaveEdit, String> {
    let raw = required_u64(v, "item", "set_key_item")?;
    let Ok(id) = u16::try_from(raw) else {
        return Err(format!("set_key_item: item 0x{raw:x} is not a key item (0xa000..=0xa07f)"));
    };
    if !is_key_item(id) {
        return Err(format!("set_key_item: item 0x{id:04x} is not a key item (0xa000..=0xa07f)"));
    }
    let held = v
        .get("held")
        .and_then(Value::as_bool)
        .ok_or_else(|| "set_key_item: 'held' must be a boolean".to_string())?;
    let confirm = optional_bool(v, "confirm").map_err(|e| format!("set_key_item: {e}"))?;
    Ok(SaveEdit::SetKeyItem { id, held, confirm })
}

/// `{"op":"set_primer","n":1..=26,"known":bool}`.
pub(super) fn parse_set_primer(v: &Value) -> Result<SaveEdit, String> {
    let n = required_u64(v, "n", "set_primer")?;
    let Ok(n) = u8::try_from(n) else {
        return Err(format!("set_primer: primer {n} is not 1..=26"));
    };
    if primer_letter_of(n).is_none() {
        return Err(format!("set_primer: primer {n} is not 1..=26"));
    }
    let known = v
        .get("known")
        .and_then(Value::as_bool)
        .ok_or_else(|| "set_primer: 'known' must be a boolean".to_string())?;
    Ok(SaveEdit::SetPrimer { n, known })
}

fn backend_u16(save: &mut impl SaveBackend, addr: u32) -> u16 {
    u16::from(save.read_byte(addr)) | (u16::from(save.read_byte(addr + 1)) << 8)
}

fn backend_u32(save: &mut impl SaveBackend, addr: u32) -> u32 {
    u32::from(save.read_byte(addr))
        | (u32::from(save.read_byte(addr + 1)) << 8)
        | (u32::from(save.read_byte(addr + 2)) << 16)
        | (u32::from(save.read_byte(addr + 3)) << 24)
}

/// The slot holding `item` and its count: the first slot with that id and a nonzero count, the one `MsSaveItemUse`
/// changes and `MsGetSaveItemNum` counts. `None` when the inventory holds none.
fn held_item(save: &mut impl SaveBackend, item: u16) -> Option<(u32, u8)> {
    for slot in 0..ITEM_SLOTS {
        if backend_u16(save, ITEM_IDS + 2 * slot) == item {
            let count = save.read_byte(ITEM_COUNTS + slot);
            if count != 0 {
                return Some((slot, count));
            }
        }
    }
    None
}

/// Sets how many of `item` the inventory holds, with one `MsSaveItemUse`: the game changes the held slot's count (and
/// empties it at 0), or puts a new item in the first free slot, and rebuilds its battle item lists.
pub(super) fn apply_set_item_count(save: &mut impl SaveBackend, item: u16, count: u8) -> Result<Value, String> {
    if !is_item(item) {
        return Err(format!("item 0x{item:04x} is not an item"));
    }
    if u32::from(count) > ITEM_MAX_COUNT {
        return Err(format!("count {} out of range (0..={ITEM_MAX_COUNT})", u32::from(count)));
    }
    let (slot_before, before) = held_item(save, item).map_or((None, 0), |(slot, c)| (Some(slot), c));
    if before != count {
        let rc = save.save_item_use(u32::from(item), i32::from(count) - i32::from(before))?;
        if rc != 0 {
            return Err(if before == 0 {
                INVENTORY_FULL.to_string()
            } else {
                "the game did not change the count".to_string()
            });
        }
    }
    let (slot_after, after) = held_item(save, item).map_or((None, 0), |(slot, c)| (Some(slot), c));
    if after != count {
        return Err(format!("the game left {} of the item, not {count}", u32::from(after)));
    }
    Ok(json!({
        "ok": true,
        "op": "set_item_count",
        "item": item,
        "count_before": before,
        "count_after": after,
        "changed": before != after,
        "added": before == 0 && after != 0,
        "removed": before != 0 && after == 0,
        "slot": slot_after,
        "slot_before": slot_before,
    }))
}

/// Holds or releases key item `id` with the game's own routine. A primer goes by its own routine, and a key item the
/// story checks is released only with `confirm`.
pub(super) fn apply_set_key_item(
    save: &mut impl SaveBackend,
    id: u16,
    held: bool,
    confirm: bool,
) -> Result<Value, String> {
    if !is_key_item(id) {
        return Err(format!("0x{id:04x} is not a key item"));
    }
    if let Some(letter) = primer_letter(id) {
        return apply_set_primer(save, letter + 1, held);
    }
    let before = save.important_get(u32::from(id))? != 0;
    if held != before {
        if held {
            save.important_set(u32::from(id))?;
        } else {
            if is_story_critical(id) && !confirm {
                return Err(STORY_CONFIRM.to_string());
            }
            save.important_reset(u32::from(id))?;
        }
    }
    let after = save.important_get(u32::from(id))? != 0;
    if after != held {
        return Err(format!("the game left key item 0x{id:04x} {}", if after { "held" } else { "released" }));
    }
    Ok(json!({
        "ok": true,
        "op": "set_key_item",
        "item": id,
        "held_before": before,
        "held_after": after,
        "changed": before != after,
        "story": is_story_critical(id),
    }))
}

/// Knows or no longer knows primer `n`. Known is the pickup's own routine (`TkMsImportantSet`: the key item, then the
/// letter). Unknown is what the game's debug reset does to a primer: `MsImportantReset`, and the letter bit cleared.
/// Nothing else is written; the save's primer count is left as it was.
pub(super) fn apply_set_primer(save: &mut impl SaveBackend, n: u8, known: bool) -> Result<Value, String> {
    let Some(letter) = primer_letter_of(n) else {
        return Err(format!("primer {n} is not 1..=26"));
    };
    let id = PRIMER_FIRST + u16::from(letter);
    let mask = 1u32 << letter;
    let known_before = backend_u32(save, PRIMER_KNOWN) & mask != 0;
    let held_before = save.important_get(u32::from(id))? != 0;
    if known {
        if !(known_before && held_before) {
            save.tk_important_set(u32::from(id))?;
        }
    } else if known_before || held_before {
        save.important_reset(u32::from(id))?;
        if known_before {
            // TOSetCollectBit sets letters and clears all 26; one letter is cleared in its word
            let addr = PRIMER_KNOWN + u32::from(letter / 8);
            let old = save.read_byte(addr);
            save.write_byte(addr, old & !(1u8 << (letter % 8)));
        }
    }
    let known_after = backend_u32(save, PRIMER_KNOWN) & mask != 0;
    let held_after = save.important_get(u32::from(id))? != 0;
    if known_after != known || held_after != known {
        return Err(format!("the game left primer {n} {}", if known_after { "known" } else { "unknown" }));
    }
    let known_mask = backend_u32(save, PRIMER_KNOWN) & PRIMER_ALL;
    Ok(json!({
        "ok": true,
        "op": "set_primer",
        "n": n,
        "item": id,
        "known_before": known_before,
        "known_after": known_after,
        "held_before": held_before,
        "held_after": held_after,
        "changed": known_before != known_after || held_before != held_after,
        "known_count": known_mask.count_ones(),
    }))
}

/// What the unit tests need of the game's routines, each the port ffx-rust ships, so a rule runs in a test on the same
/// code as on `Exec` (which calls the game's own function at the address).
#[cfg(test)]
pub(super) mod test_support {
    use super::*;
    use ffx_bridge::Mem;

    /// `TOSetCollectBit(n)`, which `TkMsImportantSet` calls for a primer.
    pub(crate) const TO_SET_COLLECT_BIT: u32 = 0x0090_6b30;

    /// Puts a small kernel `item` table in a test memory where `g_KernelItem` points: ids `0..=0x7f`, records of
    /// `0x20` bytes, flags (`+0x1c`) 0 except for `usable` (flag 2: usable in battle).
    pub(crate) fn install_kernel_tables(mem: &mut ffx_bridge::VecMem) {
        install_kernel_tables_with(mem, &[]);
    }

    pub(crate) fn install_kernel_tables_with(mem: &mut ffx_bridge::VecMem, usable: &[u16]) {
        const TABLE: u32 = 0x0180_1000;
        const DATA: u32 = 0x0180_1100;
        mem.write(ffx_kernel::bridge::ITEM.sym, TABLE);
        mem.write(TABLE, 1i16); // one segment
        mem.write(TABLE + 8, 0x0000u16); // first
        mem.write(TABLE + 10, 0x007fu16); // last
        mem.write(TABLE + 12, 0x0020u16); // stride
        mem.write(TABLE + 14, 0x0000u16); // strings
        mem.write(TABLE + 16, DATA - TABLE); // data
        for id in 0..=0x7fu32 {
            let rec = DATA + 0x20 * id;
            for b in 0..0x20 {
                mem.write(rec + b, 0u8);
            }
            if usable.contains(&u16::try_from(id).unwrap_or(u16::MAX)) {
                mem.write(rec + 0x1c, 2u32);
            }
        }
    }

    pub(crate) fn ms_save_item_use(mem: &mut ffx_bridge::VecMem, item: u32, n: i32) -> i32 {
        ffx_battle::save::bridge::ms_save_item_use(mem, item, n)
    }

    pub(crate) fn ms_important_get(mem: &ffx_bridge::VecMem, id: u32) -> u32 {
        ffx_battle::save::bridge::ms_important_get(mem, id)
    }

    pub(crate) fn ms_important_set(mem: &mut ffx_bridge::VecMem, id: u32) {
        ffx_battle::save::bridge::ms_important_set(mem, id);
    }

    pub(crate) fn ms_important_reset(mem: &mut ffx_bridge::VecMem, id: u32) {
        ffx_battle::minor::bridge::ms_important_reset(mem, id);
    }

    /// `TkMsImportantSet` as ffx-rust ports it, its two calls answered by their ports.
    pub(crate) fn tk_ms_important_set(mem: &mut ffx_bridge::VecMem, id: u32) -> u32 {
        ffx_menu::tk::bridge::tk_ms_important_set(mem, id, &mut |mem, function, args| {
            match function {
                MS_IMPORTANT_SET => {
                    ms_important_set(mem, args[0]);
                    0
                }
                TO_SET_COLLECT_BIT => {
                    ffx_system::tolib::bridge::collect_bit(mem, args[0], |_, _, _| 0);
                    0
                }
                other => panic!("TkMsImportantSet called 0x{other:08x}"),
            }
        })
    }
}

#[cfg(test)]
mod tests {
    use super::test_support::{install_kernel_tables_with, ms_important_get, ms_important_reset, ms_important_set, ms_save_item_use, tk_ms_important_set};
    use super::*;
    use crate::save_editor::apply_edit;
    use crate::save_editor::PRIMER_KNOWN_OFFSET;
    use ffx_bridge::{Mem, VecMem};
    use std::collections::HashMap;

    /// The id `MsSaveItemUse` writes into a slot whose count reached 0.
    const ITEM_EMPTY: u16 = 0x00ff;

    const TEST_MEM_BASE: u32 = 0x0110_0000;
    /// The save's item flags and the battle item lists, as addresses (checked against the game's own getters below).
    const ITEM_CHECK: u32 = 0x0113_0c5c;
    const ITEM_USE: u32 = 0x0113_0c7c;
    const ITEM_WINDOW: u32 = 0x0112_c6b6;

    /// The game routines the edits called, in order.
    #[derive(Debug, Clone, Copy, PartialEq, Eq)]
    enum Called {
        ItemUse(u32, i32),
        ImportantSet(u32),
        ImportantReset(u32),
        TkImportantSet(u32),
    }

    /// The save block in plain memory, on the game's ported routines. Slots 0..2 hold items `0x2000` x5, `0x2001` x1
    /// and `0x2002` x99; the rest are empty (`0xff`, 0). Items `0x2001` and `0x2002` are usable in battle.
    struct InvBackend {
        mem: VecMem,
        map: u32,
        calls: Vec<Called>,
    }

    fn put(mem: &mut VecMem, slot: u32, id: u16, count: u8) {
        mem.write(ITEM_IDS + 2 * slot, id);
        mem.write(ITEM_COUNTS + slot, count);
    }

    /// An address as its index in the test memory (which starts at `0x0110_0000`), for the expected diffs.
    fn off(addr: u32) -> usize {
        (addr - TEST_MEM_BASE) as usize
    }

    /// Every byte of the whole test memory that differs, as (index, before, after).
    fn diff(before: &[u8], after: &[u8]) -> Vec<(usize, u8, u8)> {
        before
            .iter()
            .zip(after)
            .enumerate()
            .filter(|(_, (a, b))| a != b)
            .map(|(i, (a, b))| (i, *a, *b))
            .collect()
    }

    impl InvBackend {
        fn new() -> Self {
            let mut mem = VecMem::new(0x0110_0000, 0x0080_0000);
            install_kernel_tables_with(&mut mem, &[1, 2, 7]);
            for slot in 0..ITEM_SLOTS {
                put(&mut mem, slot, ITEM_EMPTY, 0);
            }
            put(&mut mem, 0, 0x2000, 5);
            put(&mut mem, 1, 0x2001, 1);
            put(&mut mem, 2, 0x2002, 99);
            // the battle item lists as the game built them for this inventory
            ffx_battle::save::bridge::ms_set_item_window(&mut mem);
            Self { mem, map: 70, calls: Vec::new() }
        }
        fn whole(&self) -> Vec<u8> {
            self.mem.bytes.clone()
        }
    }

    impl SaveBackend for InvBackend {
        fn current_map(&mut self) -> u32 {
            self.map
        }
        fn read_byte(&mut self, addr: u32) -> u8 {
            self.mem.read(addr)
        }
        fn write_byte(&mut self, addr: u32, val: u8) {
            self.mem.write(addr, val);
        }
        fn set_ply_join(&mut self, _chr: u8, _on: bool) -> Result<(), String> {
            unreachable!("slice 1's party routine is not called by slice 4")
        }
        fn exchange_party(&mut self, _chr: u8, _slot: i32) -> Result<u32, String> {
            unreachable!("slice 1's party routine is not called by slice 4")
        }
        fn refresh_menu_party(&mut self) -> Result<(), String> {
            unreachable!("slice 1's party routine is not called by slice 4")
        }
        fn room_flags(&mut self) -> Result<Vec<crate::room_flags::RoomFlag>, String> {
            unreachable!("B445's room flags are not read by slice 4")
        }
        fn reload_room(&mut self, _map: u16, _entrance: u8) -> Result<String, String> {
            unreachable!("B445's room reload is not called by slice 4")
        }
        fn save_item_use(&mut self, item: u32, n: i32) -> Result<i32, String> {
            self.calls.push(Called::ItemUse(item, n));
            Ok(ms_save_item_use(&mut self.mem, item, n))
        }
        fn important_get(&mut self, id: u32) -> Result<u32, String> {
            Ok(ms_important_get(&self.mem, id))
        }
        fn important_set(&mut self, id: u32) -> Result<(), String> {
            self.calls.push(Called::ImportantSet(id));
            ms_important_set(&mut self.mem, id);
            Ok(())
        }
        fn important_reset(&mut self, id: u32) -> Result<(), String> {
            self.calls.push(Called::ImportantReset(id));
            ms_important_reset(&mut self.mem, id);
            Ok(())
        }
        fn tk_important_set(&mut self, id: u32) -> Result<(), String> {
            self.calls.push(Called::TkImportantSet(id));
            tk_ms_important_set(&mut self.mem, id);
            Ok(())
        }
    }

    fn set_count(b: &mut InvBackend, item: u16, count: u8) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetItemCount { item, count })
    }

    #[test]
    fn item_count_changes_only_the_held_slots_count_byte_and_the_got_or_used_flag() {
        let mut b = InvBackend::new();
        let before = b.whole();
        let r = set_count(&mut b, 0x2000, 37).expect("set 37");
        assert_eq!(r["count_before"], 5);
        assert_eq!(r["count_after"], 37);
        assert_eq!(r["changed"], true);
        assert_eq!(r["added"], false);
        assert_eq!(r["removed"], false);
        assert_eq!(r["slot"], 0);
        assert_eq!(b.calls, [Called::ItemUse(0x2000, 32)]);
        // in the whole memory only the slot's count and the item's "acquired" flag changed
        assert_eq!(diff(&before, &b.whole()), vec![(off(ITEM_COUNTS), 5, 37), (off(ITEM_CHECK), 0, 0x01)]);

        let before = b.whole();
        let r = set_count(&mut b, 0x2000, 20).expect("set 20");
        assert_eq!(r["count_after"], 20);
        assert_eq!(b.calls[1], Called::ItemUse(0x2000, -17));
        // taking away marks the item "used", not "acquired"
        assert_eq!(diff(&before, &b.whole()), vec![(off(ITEM_COUNTS), 37, 20), (off(ITEM_USE), 0, 0x01)]);

        // the last slot's item, and the maximum
        let r = set_count(&mut b, 0x2002, 99).expect("already 99");
        assert_eq!(r["changed"], false);
        assert_eq!(b.calls.len(), 2);
        assert_eq!(b.mem.read::<u8>(ITEM_COUNTS + 2), 99);
    }

    #[test]
    fn item_count_zero_removes_the_item_the_way_the_game_does() {
        let mut b = InvBackend::new();
        let before = b.whole();
        let r = set_count(&mut b, 0x2001, 0).expect("remove");
        assert_eq!(r["count_before"], 1);
        assert_eq!(r["count_after"], 0);
        assert_eq!(r["removed"], true);
        assert_eq!(r["changed"], true);
        assert_eq!(r["slot"], Value::Null);
        assert_eq!(b.calls, [Called::ItemUse(0x2001, -1)]);
        // the slot's id becomes 0xff and its count 0, the item is marked "used", and the battle list closes up
        assert_eq!(
            diff(&before, &b.whole()),
            vec![
                (off(ITEM_WINDOW), 0x01, 0x02),
                (off(ITEM_WINDOW + 2), 0x02, 0xff),
                (off(ITEM_WINDOW + 3), 0x20, 0x00),
                (off(ITEM_IDS + 2), 0x01, 0xff),
                (off(ITEM_IDS + 3), 0x20, 0x00),
                (off(ITEM_COUNTS + 1), 1, 0),
                (off(ITEM_USE), 0, 0x02),
            ]
        );
        // an item the inventory does not have: count 0 is nothing to do
        let calls = b.calls.len();
        let r = set_count(&mut b, 0x2050, 0).expect("nothing");
        assert_eq!(r["changed"], false);
        assert_eq!(b.calls.len(), calls);
    }

    #[test]
    fn item_count_adds_a_missing_item_to_the_first_free_slot() {
        let mut b = InvBackend::new();
        let before = b.whole();
        let r = set_count(&mut b, 0x2005, 3).expect("add");
        assert_eq!(r["count_before"], 0);
        assert_eq!(r["count_after"], 3);
        assert_eq!(r["added"], true);
        assert_eq!(r["removed"], false);
        assert_eq!(r["slot"], 3);
        assert_eq!(r["slot_before"], Value::Null);
        assert_eq!(b.calls, [Called::ItemUse(0x2005, 3)]);
        // the first free slot's id and count; nothing else (the game's add path marks the item neither got nor
        // used: only a count that changes does)
        assert_eq!(
            diff(&before, &b.whole()),
            vec![(off(ITEM_IDS + 6), 0xff, 0x05), (off(ITEM_IDS + 7), 0x00, 0x20), (off(ITEM_COUNTS + 3), 0, 3)]
        );
        // a battle-usable item joins the end of the battle list
        let before = b.whole();
        set_count(&mut b, 0x2007, 1).expect("add usable");
        assert_eq!(
            diff(&before, &b.whole()),
            vec![
                (off(ITEM_WINDOW + 4), 0xff, 0x07),
                (off(ITEM_WINDOW + 5), 0x00, 0x20),
                (off(ITEM_IDS + 8), 0xff, 0x07),
                (off(ITEM_IDS + 9), 0x00, 0x20),
                (off(ITEM_COUNTS + 4), 0, 1),
            ]
        );
        // the addresses these diffs are written against are the game's own
        assert_eq!(ffx_battle::save::bridge::ms_get_item_check(&b.mem), ITEM_CHECK);
        assert_eq!(ffx_battle::save::bridge::ms_get_save_item_use(&b.mem), ITEM_USE);
        assert_eq!(ITEM_IDS - SAVE_DATA_BASE, 0x3ecc, "g_SaveItem is g_SaveData + 0x3ecc");
        assert_eq!(ITEM_COUNTS - SAVE_DATA_BASE, 0x40cc);
        assert_eq!(IMPORTANT - SAVE_DATA_BASE, 0x448c, "g_SaveImportant");
        assert_eq!(PRIMER_KNOWN - SAVE_DATA_BASE, PRIMER_KNOWN_OFFSET);
    }

    #[test]
    fn item_count_takes_a_zero_count_slot_as_free_like_the_game() {
        let mut b = InvBackend::new();
        // slot 1 still names its item but holds none of it: free to the game, and not held
        put(&mut b.mem, 1, 0x2001, 0);
        let before = b.whole();
        let r = set_count(&mut b, 0x2001, 4).expect("add over the hole");
        assert_eq!(r["count_before"], 0);
        assert_eq!(r["added"], true);
        assert_eq!(r["slot"], 1);
        assert_eq!(b.calls, [Called::ItemUse(0x2001, 4)]);
        assert_eq!(diff(&before, &b.whole()), vec![(off(ITEM_COUNTS + 1), 0, 4)]);
        // an id of 0 is a free slot too
        put(&mut b.mem, 1, 0x2001, 0);
        put(&mut b.mem, 1, 0x0000, 0);
        let r = set_count(&mut b, 0x2004, 2).expect("add into id 0");
        assert_eq!(r["slot"], 1);
    }

    #[test]
    fn item_count_refuses_a_full_inventory_and_writes_nothing() {
        let mut b = InvBackend::new();
        for slot in 0..ITEM_SLOTS {
            put(&mut b.mem, slot, 0x2000, 1);
        }
        let before = b.whole();
        let err = set_count(&mut b, 0x206f, 1).expect_err("full");
        assert_eq!(err, INVENTORY_FULL);
        assert_eq!(b.calls, [Called::ItemUse(0x206f, 1)]);
        assert_eq!(b.whole(), before, "a refused add writes nothing");
        // a held item still changes in a full inventory
        let r = set_count(&mut b, 0x2000, 2).expect("held");
        assert_eq!(r["slot"], 0);
        assert_eq!(b.mem.read::<u8>(ITEM_COUNTS), 2);
        // 112 different items fill it: none can be added, each can still be counted
        for (i, slot) in (0..ITEM_SLOTS).enumerate() {
            put(&mut b.mem, slot, 0x2000 + i as u16, 1);
        }
        ffx_battle::save::bridge::ms_set_item_window(&mut b.mem);
        assert!(set_count(&mut b, 0x2000, 1).expect("same").is_object());
        let before = b.whole();
        let r = set_count(&mut b, 0x206f, 0).expect("remove the last");
        assert_eq!(r["removed"], true);
        let r = set_count(&mut b, 0x206f, 1).expect("and it fits again");
        assert_eq!(r["slot"], 111);
        // back where it was, bar the "used" mark the game sets when a count falls (item `0x6f`: word 6, bit 15)
        assert_eq!(diff(&before, &b.whole()), vec![(off(ITEM_USE + 13), 0, 0x80)]);
    }

    #[test]
    fn key_item_hold_and_release_write_only_the_one_bit() {
        let mut b = InvBackend::new();
        b.mem.write(PRIMER_KNOWN + 3, 0x55u8); // letters' neighbours: must not change
        let original = b.whole();
        for n in 0..=0x7fu16 {
            let id = KEY_ITEM_FIRST + n;
            if primer_letter(id).is_some() {
                continue;
            }
            let r = apply_edit(&mut b, &SaveEdit::SetKeyItem { id, held: true, confirm: false }).expect("hold");
            assert_eq!(r["held_before"], false);
            assert_eq!(r["held_after"], true);
            assert_eq!(r["changed"], true);
            let bit = u32::from(id & 0xff);
            let byte = IMPORTANT + 2 * (bit >> 4) + u32::from(bit & 8 != 0);
            assert_eq!(diff(&original, &b.whole()), vec![(off(byte), 0, 1 << (bit & 7))], "key item 0x{id:04x}");
            assert_eq!(ms_important_get(&b.mem, u32::from(id)), 1);

            let r = apply_edit(&mut b, &SaveEdit::SetKeyItem { id, held: false, confirm: true }).expect("release");
            assert_eq!(r["held_after"], false);
            assert_eq!(b.whole(), original, "releasing key item 0x{id:04x} restores every byte");
        }
        // asking for the state it is already in writes nothing
        let calls = b.calls.len();
        let r = apply_edit(&mut b, &SaveEdit::SetKeyItem { id: 0xa000, held: false, confirm: false }).expect("same");
        assert_eq!(r["changed"], false);
        assert_eq!(b.calls.len(), calls);
    }

    #[test]
    fn story_key_item_removal_needs_a_second_press() {
        let story = STORY_KEY_ITEMS.first().copied().expect("the census lists story key items");
        let mut b = InvBackend::new();
        apply_edit(&mut b, &SaveEdit::SetKeyItem { id: story, held: true, confirm: false }).expect("hold");
        let before = b.whole();
        let calls = b.calls.len();
        let err = apply_edit(&mut b, &SaveEdit::SetKeyItem { id: story, held: false, confirm: false })
            .expect_err("first press");
        assert_eq!(err, STORY_CONFIRM);
        assert_eq!(b.calls.len(), calls, "a refused removal calls no game routine");
        assert_eq!(b.whole(), before, "and writes nothing");
        let r = apply_edit(&mut b, &SaveEdit::SetKeyItem { id: story, held: false, confirm: true }).expect("second press");
        assert_eq!(r["held_after"], false);
        assert_eq!(r["story"], true);
        assert_eq!(b.calls[calls], Called::ImportantReset(u32::from(story)));
        assert!(!diff(&before, &b.whole()).is_empty());
        // every listed id is a key item outside the primers, and the list has no duplicate
        let mut sorted = STORY_KEY_ITEMS.to_vec();
        sorted.sort_unstable();
        assert_eq!(sorted, STORY_KEY_ITEMS, "STORY_KEY_ITEMS is sorted");
        for &id in STORY_KEY_ITEMS {
            assert!(is_key_item(id) && primer_letter(id).is_none(), "0x{id:04x}");
            assert!(is_story_critical(id));
        }
        assert!(!is_story_critical(PRIMER_FIRST));
        assert!(!is_story_critical(0xa07f));
    }

    /// The game's own Aeons menu (`MenuSummon_Open`, Triangle › Aeons) asks `MsImportantGet` for Summoner's Soul and
    /// Aeon's Soul (and `0xa022`) to show its Customize and Learn rows: no script asks for them, but releasing one hides
    /// a menu the player cannot get back, so each needs the confirm press too.
    #[test]
    fn key_items_the_aeons_menu_checks_need_a_second_press() {
        let mut mem = VecMem::new(0x0040_0000, 0x0200_0000);
        let important = mem.rebase(0x0079_0800);
        let mut asked = Vec::new();
        let mut call = |_: &mut VecMem, f: u32, args: &[u32]| {
            if f == important {
                asked.push(args[0]);
            }
            0
        };
        let mut remap = |_: &mut VecMem, _: bool, v: f32| f64::from(v);
        ffx_menu::tk::bridge::menu_summon_open(&mut mem, 0x0100_0000, 0x0100_0100, &mut remap, &mut call);
        asked.sort_unstable();
        asked.dedup();
        assert_eq!(asked, [0xa01e, 0xa01f, 0xa022], "the key items the Aeons menu checks");
        for id in asked {
            let id = u16::try_from(id).expect("a key item id");
            assert!(is_story_critical(id), "0x{id:04x}: the game checks it");
            let mut b = InvBackend::new();
            apply_edit(&mut b, &SaveEdit::SetKeyItem { id, held: true, confirm: false }).expect("hold");
            let err = apply_edit(&mut b, &SaveEdit::SetKeyItem { id, held: false, confirm: false }).expect_err("first press");
            assert_eq!(err, STORY_CONFIRM);
        }
        // Jecht's Sphere (0xa020) is asked for by no script and no game routine: it releases in one press
        assert!(!is_story_critical(0xa020));
    }

    #[test]
    fn primer_learn_and_forget_write_its_key_item_bit_and_its_letter_bit_only() {
        let mut b = InvBackend::new();
        b.mem.write(SAVE_DATA_BASE + PRIMER_COUNT_OFFSET, 7u8); // the save's own primer count stays
        b.mem.write(IMPORTANT + 14, 0x8421u16); // key items of another word: must not change
        for n in 1..=26u8 {
            let letter = n - 1;
            let original = b.whole();
            let id = PRIMER_FIRST + u16::from(letter);
            let known = set_primer(&mut b, n, true).expect("learn");
            assert_eq!(known["known_before"], false);
            assert_eq!(known["known_after"], true);
            assert_eq!(known["held_after"], true);
            assert_eq!(known["changed"], true);
            assert_eq!(known["known_count"], u32::from(n));
            let bit = u32::from(id & 0xff);
            let key_byte = IMPORTANT + 2 * (bit >> 4) + u32::from(bit & 8 != 0);
            let letter_byte = PRIMER_KNOWN + u32::from(letter / 8);
            let d = diff(&original, &b.whole());
            assert_eq!(d.iter().map(|(i, _, _)| *i).collect::<Vec<_>>(), [off(letter_byte), off(key_byte)], "primer {n}: only");
            assert_eq!(d[0].2 & !d[0].1, 1 << (letter % 8), "primer {n}: its letter bit");
            assert_eq!(d[1].2 & !d[1].1, 1 << (bit & 7), "primer {n}: its key item bit");
        }
        // the pickup's own routine, once per primer
        assert_eq!(b.calls.len(), 26);
        assert!(b.calls.iter().enumerate().all(|(i, c)| *c == Called::TkImportantSet(u32::from(PRIMER_FIRST) + i as u32)));
        assert_eq!(backend_u32(&mut b, PRIMER_KNOWN), PRIMER_ALL);
        assert_eq!(b.mem.read::<u8>(SAVE_DATA_BASE + PRIMER_COUNT_OFFSET), 7, "the count is not the editor's");
        assert_eq!(ms_important_get(&b.mem, 0x1a), 1, "MsImportantGet answers for primer XXVI");

        // learning a known primer writes nothing
        let calls = b.calls.len();
        let r = set_primer(&mut b, 26, true).expect("known");
        assert_eq!(r["changed"], false);
        assert_eq!(b.calls.len(), calls);

        // forgetting clears both bits, as the debug reset does per primer; the other 25 stay (word 0 holds the key
        // items of primers I..XII, bits 4..15: `0xf0`)
        let before = b.whole();
        let r = set_primer(&mut b, 3, false).expect("forget");
        assert_eq!(r["known_after"], false);
        assert_eq!(r["held_after"], false);
        assert_eq!(r["known_count"], 25);
        assert_eq!(b.calls[calls], Called::ImportantReset(u32::from(PRIMER_FIRST) + 2));
        assert_eq!(diff(&before, &b.whole()), vec![(off(PRIMER_KNOWN), 0xff, 0xfb), (off(IMPORTANT), 0xf0, 0xb0)]);
        let _r = set_primer(&mut b, 26, false).expect("forget the last");
        assert_eq!(diff(&before, &b.whole()).len(), 4, "letter 3 and letter 26: two bits each");

        // a primer never known: nothing to do
        let calls = b.calls.len();
        let r = set_primer(&mut b, 3, false).expect("unknown");
        assert_eq!(r["changed"], false);
        assert_eq!(b.calls.len(), calls);
        assert_eq!(b.mem.read::<u8>(SAVE_DATA_BASE + PRIMER_COUNT_OFFSET), 7);
    }

    #[test]
    fn primer_repair_and_key_item_op_agree_with_the_primer_op() {
        // the letter bit without the key item: learning runs the pickup again, forgetting clears the letter
        let mut b = InvBackend::new();
        b.mem.write(PRIMER_KNOWN, 0x02u8);
        let r = set_primer(&mut b, 2, true).expect("learn");
        assert_eq!(r["known_before"], true);
        assert_eq!(r["held_before"], false);
        assert_eq!(r["changed"], true);
        assert_eq!(ms_important_get(&b.mem, 5), 1);
        b.mem.write(PRIMER_KNOWN, 0x02u8);
        let r = set_primer(&mut b, 2, false).expect("forget");
        assert_eq!(r["changed"], true);
        assert_eq!(backend_u32(&mut b, PRIMER_KNOWN) & 2, 0);
        // a key item op on a primer is the primer op (its letter follows)
        let r = apply_edit(&mut b, &SaveEdit::SetKeyItem { id: PRIMER_FIRST + 9, held: true, confirm: false })
            .expect("as a key item");
        assert_eq!(r["op"], "set_primer");
        assert_eq!(r["n"], 10);
        assert_eq!(backend_u32(&mut b, PRIMER_KNOWN) & (1 << 9), 1 << 9);
    }

    fn set_primer(b: &mut InvBackend, n: u8, known: bool) -> Result<Value, String> {
        apply_edit(b, &SaveEdit::SetPrimer { n, known })
    }

    #[test]
    fn slice_4_edits_parse_and_validate() {
        use crate::save_editor::parse_edit;
        assert_eq!(
            parse_edit(r#"{"op":"set_item_count","item":8192,"count":37}"#),
            Ok(SaveEdit::SetItemCount { item: 0x2000, count: 37 })
        );
        assert_eq!(
            parse_edit(r#"{"op":"set_key_item","item":40960,"held":true}"#),
            Ok(SaveEdit::SetKeyItem { id: 0xa000, held: true, confirm: false })
        );
        assert_eq!(
            parse_edit(r#"{"op":"set_key_item","item":40985,"held":false,"confirm":true}"#),
            Ok(SaveEdit::SetKeyItem { id: 0xa019, held: false, confirm: true })
        );
        assert_eq!(parse_edit(r#"{"op":"set_primer","n":26,"known":false}"#), Ok(SaveEdit::SetPrimer { n: 26, known: false }));
        for bad in [
            r#"{"op":"set_item_count","item":8191,"count":1}"#,
            r#"{"op":"set_item_count","item":8304,"count":1}"#,
            r#"{"op":"set_item_count","item":8192,"count":100}"#,
            r#"{"op":"set_item_count","item":8192}"#,
            r#"{"op":"set_item_count","item":"Potion","count":1}"#,
            r#"{"op":"set_item_count","item":8192.5,"count":1}"#,
            r#"{"op":"set_key_item","item":8192,"held":true}"#,
            r#"{"op":"set_key_item","item":41088,"held":true}"#,
            r#"{"op":"set_key_item","item":40960,"held":"yes"}"#,
            r#"{"op":"set_key_item","item":40960,"held":true,"confirm":1}"#,
            r#"{"op":"set_primer","n":0,"known":true}"#,
            r#"{"op":"set_primer","n":27,"known":true}"#,
            r#"{"op":"set_primer","n":1,"known":"no"}"#,
        ] {
            assert!(parse_edit(bad).is_err(), "{bad}");
        }
        // the rules hold on edits built by hand too
        let mut b = InvBackend::new();
        assert!(apply_edit(&mut b, &SaveEdit::SetItemCount { item: 0x1fff, count: 1 }).is_err());
        assert!(apply_edit(&mut b, &SaveEdit::SetItemCount { item: 0x2000, count: 100 }).is_err());
        assert!(apply_edit(&mut b, &SaveEdit::SetKeyItem { id: 0x2000, held: true, confirm: false }).is_err());
        assert!(apply_edit(&mut b, &SaveEdit::SetPrimer { n: 27, known: true }).is_err());
        assert!(b.calls.is_empty());
    }

    /// A read-only memory as a map of bytes.
    struct Src(HashMap<u32, u8>);

    impl Src {
        fn loaded() -> Self {
            use crate::map_jump::CURRENT_MAP;
            let mut s = Self(HashMap::new());
            for (i, b) in u32::from(crate::save_editor::OMEG00_MAP).to_le_bytes().into_iter().enumerate() {
                s.0.insert(CURRENT_MAP + i as u32, b);
            }
            s
        }
        fn put(&mut self, at: u32, bytes: &[u8]) {
            for (i, b) in bytes.iter().enumerate() {
                self.0.insert(at + i as u32, *b);
            }
        }
        fn u16(&mut self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&mut self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn zeros(&mut self, at: u32, len: u32) {
            self.put(at, &vec![0u8; len as usize]);
        }
        /// The game's empty inventory: every slot `0xff` with none of it.
        fn empty_inventory(&mut self) {
            for slot in 0..ITEM_SLOTS {
                self.u16(ITEM_IDS + 2 * slot, ITEM_EMPTY);
                self.0.insert(ITEM_COUNTS + slot, 0);
            }
        }
        /// The kernel `important` table with `count` key items, at the game's pointer.
        fn important_table(&mut self, count: u16) {
            const TABLE: u32 = 0x0180_2000;
            const DATA: u32 = 0x0180_2100;
            self.u32(KERNEL_IMPORTANT, TABLE);
            self.put(TABLE, &1i16.to_le_bytes());
            self.u16(TABLE + 8, 0);
            self.u16(TABLE + 10, 0x7f);
            self.u16(TABLE + 12, 0x20);
            self.u16(TABLE + 14, 0);
            self.u32(TABLE + 16, DATA - TABLE);
            for n in 0..=0x7fu32 {
                self.0.insert(DATA + 0x20 * n + KEY_ITEM_LIST_END, if n < u32::from(count) { 0 } else { 0xff });
            }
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
    fn slice_4_reads_return_none_without_game_and_list_in_the_games_order() {
        use crate::map_jump::{ATTRACT_MAP, CURRENT_MAP, OPENING_MAP, TITLE_MAP};
        for section in ["items", "key_items", "primers"] {
            assert!(crate::save_editor::read_section(&Src(HashMap::new()), section).unwrap().is_none(), "{section} with nothing running");
            for map in [0, TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
                let mut s = Src::loaded();
                s.u32(CURRENT_MAP, map);
                assert!(crate::save_editor::read_section(&s, section).unwrap().is_none(), "{section} on map {map}");
            }
        }
        assert!(crate::save_editor::read_section(&Src::loaded(), "bogus").is_err());

        // items: held ones in slot order, the free count by the game's rule
        let mut s = Src::loaded();
        s.empty_inventory();
        s.u16(ITEM_IDS + 2 * 7, 0x2002);
        s.0.insert(ITEM_COUNTS + 7, 99);
        s.u16(ITEM_IDS, 0x2000);
        s.0.insert(ITEM_COUNTS, 5);
        s.u16(ITEM_IDS + 4, 0x2001); // named, but none of it: free
        s.0.insert(ITEM_COUNTS + 2, 0);
        let v = read_items_json(&s).unwrap();
        assert_eq!(v["capacity"], 112);
        assert_eq!(v["used"], 2);
        assert_eq!(v["free"], 110);
        assert_eq!(v["first_free"], 1);
        assert_eq!(v["held"], json!([{ "slot": 0, "item": 0x2000, "count": 5 }, { "slot": 7, "item": 0x2002, "count": 99 }]));
        assert_eq!(v["ids"].as_array().unwrap().len(), 112);
        assert_eq!(v["ids"][0], 0x2000);
        assert_eq!(v["ids"][111], 0x206f);
        s.0.remove(&ITEM_COUNTS); // an unreadable inventory is no inventory
        assert!(read_items_json(&s).is_none());

        // key items: the catalogue from the kernel table, each with its bit
        let mut s = Src::loaded();
        s.zeros(IMPORTANT, 16);
        s.u32(KERNEL_IMPORTANT, 0);
        assert_eq!(read_key_items_json(&s).unwrap()["total"], 0, "no table: no key items to list");
        s.important_table(80);
        s.zeros(IMPORTANT, 16);
        s.u16(IMPORTANT, 0x0001); // key item 0
        s.u16(IMPORTANT + 2 * 3, 0x8000); // key item 63
        s.u16(IMPORTANT + 2 * 4, 0x0001); // key item 64
        s.u16(IMPORTANT + 2 * 7, 0x0001); // key item 112: past the catalogue, not listed
        let v = read_key_items_json(&s).unwrap();
        assert_eq!(v["total"], 80);
        assert_eq!(v["held"], 3);
        let items = v["items"].as_array().unwrap();
        assert_eq!(items.len(), 80);
        assert_eq!(items[0], json!({ "id": 0xa000, "held": true, "story": false }));
        assert_eq!(items[1]["id"], 0xa001);
        assert_eq!(items[63]["held"], true);
        assert_eq!(items[64]["held"], true);
        assert_eq!(items[79]["held"], false);
        assert_eq!(items[79]["id"], 0xa04f);
        assert_eq!(key_item_count(&s), Some(80));
        // a table whose end marker is missing: the bits the save has, and no more
        s.important_table(0x80);
        assert_eq!(key_item_count(&s), Some(128));

        // primers: letters, key items and the save's count
        let mut s = Src::loaded();
        s.u32(PRIMER_KNOWN, 0x0000_0006);
        s.0.insert(SAVE_DATA_BASE + PRIMER_COUNT_OFFSET, 2u8);
        s.zeros(IMPORTANT, 16);
        s.u16(IMPORTANT, 0x0040); // the key item of primer III (0xa006: word 0, bit 6) only
        let v = read_primers_json(&s).unwrap();
        assert_eq!(v["known_mask"], 6);
        assert_eq!(v["known_count"], 2);
        assert_eq!(v["counter"], 2);
        let primers = v["primers"].as_array().unwrap();
        assert_eq!(primers.len(), 26);
        assert_eq!(primers[0], json!({ "n": 1, "item": 0xa004, "known": false, "held": false }));
        assert_eq!(primers[1]["known"], true);
        assert_eq!(primers[1]["held"], false);
        assert_eq!(primers[2]["known"], true);
        assert_eq!(primers[2]["held"], true);
        assert_eq!(primers[25]["item"], 0xa01d);
    }

    // ---- Game-gated: the shipped scripts, tables and the developers' saves ------------------------------------------------

    /// Every key item a shipped script asks for with a constant id, sorted: `pushimm`/`pushc` then `func 0x0160`
    /// (`Native_0160`: `MsImportantGet`). Also how many asks had no constant id and how many scripts were read
    /// (event scripts, then battle and monster scripts).
    fn key_items_scripts_ask_for(importer: &ffx_import::Importer) -> (Vec<u16>, usize, [usize; 3]) {
        use ffx_script::opcode::by_name;
        use ffx_script::{Container, Instr, Script};
        let func = by_name("func").unwrap();
        let func_facc = by_name("func_facc").unwrap();
        let pushimm = by_name("pushimm").unwrap();
        let pushc = by_name("pushc").unwrap();
        let native_of = |i: &Instr| (i.opcode == func || i.opcode == func_facc).then_some(i.operand).flatten();
        let int_of = |s: &Script, w: usize, i: &Instr| -> Option<i32> {
            if i.opcode == pushimm {
                Some(i32::from(i.operand?.cast_signed()))
            } else if i.opcode == pushc {
                s.int_const(w, i.operand?)
            } else {
                None
            }
        };
        let mut asked = Vec::new();
        let (mut unresolved, mut files) = (0, [0usize; 3]);
        let kinds = [
            ("ffx_ps2/ffx/master/jppc/event/obj/", ".ebp"),
            ("ffx_ps2/ffx/master/jppc/battle/btl/", ".bin"),
            ("ffx_ps2/ffx/master/jppc/battle/mon/", ".bin"),
        ];
        for (kind, path) in kinds.iter().flat_map(|&(dir, ext)| {
            importer.list(dir).into_iter().filter(move |p| p.ends_with(ext)).map(move |p| (dir, p))
        }) {
            let Some(name) = path.rsplit('/').next().and_then(|n| n.rsplit_once('.')).map(|(n, _)| n) else { continue };
            // the regional copies (`cn_`, `psv_`, `psvcn_`) and `test39` are not the shipped game's scripts
            if name.starts_with("cn_") || name.starts_with("psv_") || name.starts_with("psvcn_") || name == "test39" {
                continue;
            }
            let Ok(raw) = importer.read(&path) else { continue };
            let Ok(c) = Container::parse(raw) else { continue };
            files[kinds.iter().position(|k| k.0 == kind).unwrap_or(0)] += 1;
            let s = &c.script;
            for (w_idx, w) in s.workers().iter().enumerate() {
                let Ok(code) = s.decode(w.range.clone()) else { continue };
                for win in code.windows(2) {
                    if native_of(&win[1]) != Some(0x0160) {
                        continue;
                    }
                    match int_of(s, w_idx, &win[0]) {
                        Some(id) => asked.push((id as u16) & 0x00ff),
                        None => unresolved += 1,
                    }
                }
            }
        }
        asked.sort_unstable();
        asked.dedup();
        (asked, unresolved, files)
    }

    /// Game-gated census: `STORY_KEY_ITEMS` is exactly the set of key items the shipped scripts ask for with a
    /// constant id: the event scripts (the battle and monster scripts ask for none).
    #[test]
    fn story_key_items_match_shipped_scripts() {
        let Some(dir) = crate::test_support::game_dir("save_editor::items::story_key_items_match_shipped_scripts")
        else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open importer");
        let (asked, unresolved, files) = key_items_scripts_ask_for(&importer);
        let asked: Vec<u16> = asked.into_iter().map(|n| KEY_ITEM_FIRST + n).collect();
        assert!(files[0] >= 320 && files[1] >= 800 && files[2] >= 350, "read {files:?} event, battle and monster scripts");
        let mut listed = STORY_KEY_ITEMS.to_vec();
        listed.sort_unstable();
        listed.dedup();
        assert_eq!(listed, STORY_KEY_ITEMS, "STORY_KEY_ITEMS is sorted and has no duplicate");
        assert_eq!(asked, listed, "{unresolved} asks had no constant id");
        assert_eq!(unresolved, 0, "an ask without a constant id could hide a key item");
    }

    /// Game memory as a read-only [`Source`].
    struct MemSrc<'a>(&'a VecMem);
    impl Source for MemSrc<'_> {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            self.0.read_bytes(addr, out);
            true
        }
    }

    /// Game-gated: the kernel tables agree with the editor's catalogues. `item.bin` has exactly the `0x70` items the
    /// inventory can hold. With `important.bin` in memory as the game holds it (the file is the `MsGetExcelData`
    /// layout), the editor's record walk and list length are the game's own (`MsImportantPtr`, `TkCalcImportantListMax`).
    #[test]
    fn kernel_tables_match_the_catalogues() {
        let Some(dir) = crate::test_support::game_dir("save_editor::items::kernel_tables_match_the_catalogues") else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open importer");
        let items = ffx_kernel::Table::parse(&importer.read("ffx_ps2/ffx/master/new_uspc/battle/kernel/item.bin").expect("item.bin"))
            .expect("parse item.bin");
        assert_eq!(items.ids().collect::<Vec<u16>>(), (0..=0x6fu16).collect::<Vec<u16>>(), "the inventory's 0x70 item ids");
        assert_eq!((ITEM_ID_MAX - ITEM_ID_MIN + 1, ITEM_SLOTS), (0x70, 0x70), "what `MsSaveItemUse` takes is what fits");

        let bytes = importer.read("ffx_ps2/ffx/master/new_uspc/battle/kernel/important.bin").expect("important.bin");
        let parsed = ffx_kernel::Table::parse(&bytes).expect("parse important.bin");
        const TABLE: u32 = 0x0180_1000;
        let mut mem = VecMem::new(0x0110_0000, 0x0080_0000);
        mem.write_bytes(TABLE, &bytes);
        mem.write(KERNEL_IMPORTANT, TABLE);
        let total = u32::from(key_item_count(&MemSrc(&mem)).expect("the table is mapped"));
        assert_eq!(total, ffx_menu::tk::bridge::tk_calc_important_list_max(&mut mem), "the editor's list is the game's key item list");
        for n in 0..=u32::from(KEY_ITEM_LAST - KEY_ITEM_FIRST) {
            let id = u32::from(KEY_ITEM_FIRST) + n;
            let mine = excel_record(&MemSrc(&mem), TABLE, n);
            let game = ffx_battle::save::bridge::ms_important_ptr(&mut mem, id, 0);
            assert_eq!(mine, Some(game), "key item {n}: the record the game reads");
        }
        let table_len = parsed.ids().count();
        assert!(total < u32::try_from(table_len).unwrap_or(u32::MAX), "{table_len} records in the table, the list ends at {total}");
        assert_eq!(parsed.record(u16::try_from(total).unwrap_or(u16::MAX)).map(|r| r[KEY_ITEM_LIST_END as usize]), Some(0xff), "the end marker");
        for id in parsed.ids().take(total as usize) {
            assert_ne!(parsed.record(id).map(|r| r[KEY_ITEM_LIST_END as usize]), Some(0xff), "key item {id} would end the list early");
        }
        assert!(total < 0x80, "{total} key items fit the 128 bits");
        assert!(u32::from(PRIMER_FIRST - KEY_ITEM_FIRST) + u32::from(PRIMER_COUNT) <= total, "the primers are in the list");
        for &id in STORY_KEY_ITEMS {
            assert!(u32::from(id - KEY_ITEM_FIRST) < total, "story key item 0x{id:04x} is in the list");
        }
    }

    /// Game-gated: the developers' saves pin the inventory the editor's rules assume: no item in two slots, every
    /// held item a real id with 1..=99, an empty slot `0xff` with none of it, no key item bit past the catalogue, and
    /// the held primer key items equal to the known letters (which `cheats.rs` pins too).
    #[test]
    fn developer_saves_keep_the_inventory_rules() {
        let Some(dir) = crate::test_support::game_dir("save_editor::items::developer_saves_keep_the_inventory_rules")
        else {
            return;
        };
        let imp = ffx_import::Importer::open(&dir).expect("open importer");
        let mut checked = 0u32;
        let mut holey = 0u32;
        for n in 1..=110u16 {
            let Ok(b) = imp.read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}")) else { continue };
            assert_eq!(b.len(), 0x64f8, "developer save {n}: header and block without the tail");
            // a save file is the block with 0x40 bytes in front
            let at = |save_off: usize| save_off + 0x40;
            let mut seen = std::collections::HashSet::new();
            let mut used_before_hole = false;
            for slot in 0..ITEM_SLOTS as usize {
                let id = u16::from_le_bytes([b[at(0x3ecc) + 2 * slot], b[at(0x3ecc) + 2 * slot + 1]]);
                let count = b[at(0x40cc) + slot];
                if id == 0 || count == 0 {
                    assert_eq!((id, count), (u32::from(ITEM_EMPTY) as u16, 0), "developer save {n}: free slot {slot} is 0xff with none of it, not 0x{id:04x} x{count}");
                    if used_before_hole {
                        holey += 1;
                    }
                    continue;
                }
                assert!(is_item(id), "developer save {n}: slot {slot} holds 0x{id:04x}");
                assert!((1..=99).contains(&count), "developer save {n}: slot {slot} holds {count}");
                assert!(seen.insert(id), "developer save {n}: item 0x{id:04x} in two slots");
                used_before_hole = true;
            }
            let mut held_bits = 0u128;
            for (i, word) in b[at(0x448c)..at(0x448c) + 16].as_chunks::<2>().0.iter().enumerate() {
                held_bits |= u128::from(u16::from_le_bytes(*word)) << (16 * i);
            }
            let bits = u32::from_le_bytes([b[at(0x3d10)], b[at(0x3d10) + 1], b[at(0x3d10) + 2], b[at(0x3d10) + 3]]) & PRIMER_ALL;
            let primer_key_items = (held_bits >> u32::from(PRIMER_FIRST - KEY_ITEM_FIRST)) & u128::from(PRIMER_ALL);
            assert_eq!(u32::try_from(primer_key_items).unwrap_or(u32::MAX), bits, "developer save {n}: primer key items are the known letters");
            assert_eq!(b[at(0xc4c)], u8::try_from(bits.count_ones()).unwrap_or(u8::MAX), "developer save {n}: AlBhedPrimersFound");
            checked += 1;
        }
        assert!(checked > 0, "no developer save in the archive");
        assert!(holey > 0, "some developer save has a hole in its inventory (the rule `id == 0 || count == 0` is free)");
    }
}
