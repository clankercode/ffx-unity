// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B290, mod-actions): vetted game-changing actions for mods and the Esc menu, applied on the game thread.

//! Grant AP (`ffxu_grant_ap`).
//!
//! AP earned in battle reach a character's save record through the results screen's count-up
//! (`BtlEnd_CountApStep_008ba4e0` → `BtlEnd_AddAP_008bdaf0` → `MsSaveAddAP_00784610`):
//!
//! - at sphere level 99 or more (`ply_save +0x3b`) the AP still to pay are dropped;
//! - a step that reaches the next level at sphere level 98 is cut to what is missing (the character lands on 99 with
//!   no AP over), and the rest of the count is then dropped by the rule above;
//! - otherwise the step is added by `MsSaveAddAP`, which adds it to total and current AP (`+0x14`, `+0x18`, each
//!   kept within 0..=999,999,999) and pays levels while current AP reach `MsGetNextAP` and the level is below 99.
//!
//! The count-up's step size (`BtlEnd_ApStep`, about 1/189 of a level) only decides which step crosses from 98 to
//! 99; with the cut and the drop that follow it, the outcome is the same as adding the AP one level at a time, which
//! is what [`grant`] does: at most one `MsSaveAddAP` call per sphere level gained, plus one for the remainder. The
//! adds go through the game's own `MsSaveAddAP` on its main thread at the frame boundary
//! (`crate::game::run_frame_jobs`), after a gate read there ([`gate`]): never in battle (its results pay AP the
//! same way), with a Triangle menu or the sphere grid open, or while a room change is under way.

use std::collections::VecDeque;
use std::sync::{Mutex, PoisonError};

use ffx_bridge::Mem;
use serde_json::json;

use crate::battle::Source;

/// `MsSaveAddAP_00784610(chr, n)` (cdecl): the routine the battle results pay AP through.
pub const MS_SAVE_ADD_AP: u32 = 0x0078_4610;
/// `MsSaveItemUse(item, n)` (`0x00790550`, cdecl): the routine battle spoils and shops add items through.
pub const MS_SAVE_ITEM_USE: u32 = 0x0079_0550;
/// `g_SaveItemIds` (`0x70` × `u16`) and `g_SaveItemCounts` (`0x70` × `u8`).
const SAVE_ITEM_IDS: u32 = 0x0113_095c;
const SAVE_ITEM_COUNTS: u32 = 0x0113_0b5c;
const SAVE_ITEM_SLOTS: u32 = 0x70;
/// Valid standard inventory item IDs (`0x2000..=0x206f`).
pub const ITEM_ID_MIN: u32 = 0x2000;
pub const ITEM_ID_MAX: u32 = ITEM_ID_MIN + SAVE_ITEM_SLOTS - 1;
/// Maximum stack size of an inventory item in FFX.
pub const ITEM_MAX_COUNT: u32 = 99;
/// Maximum number of items one batch grant may add.
pub const MAX_GRANT_ITEMS: usize = 16;

/// `SaveData` base (`MsGetSaveEventAddress`, `0x00785240`). ATEL storage-0 starts at `+0x1ec` (`0x0112cc7c`).
pub const SAVE_DATA_BASE: u32 = 0x0112_ca90;
/// `hiku2100` `v3` (`save+0xa95`, `u8[2]` at `SaveData + 0xc81`): airship additional destination flags.
pub const AIRSHIP_DEST_FLAGS: u32 = SAVE_DATA_BASE + 0x0c81;
/// `hiku2100` `v5` (`save+0x265`, `u8[2]` at `SaveData + 0x451`): password-deciphered and visited-location flags.
pub const AIRSHIP_PASSWORD_FLAGS: u32 = SAVE_DATA_BASE + 0x0451;
/// The 9 discoverable airship destination bits in `v3` (Search: 0, 2, 7, 8, 9, 10; Password: 4, 5, 6).
/// Story/superboss bits (1 Sin, 3 Highbridge, 11 Penance) are excluded.
pub const AIRSHIP_DISCOVERABLE_MASK: u32 =
    (1 << 0) | (1 << 2) | (1 << 4) | (1 << 5) | (1 << 6) | (1 << 7) | (1 << 8) | (1 << 9) | (1 << 10);
/// Map ID of the airship NavMap (`hi/hiku2100`).
pub const AIRSHIP_NAVMAP_MAP: u32 = 382;
/// `TkMenuMain` bit for name/password entry (`0x4000`).
const MENU_NAME_ENTRY_MASK: u32 = 0x4000;
/// `g_SaveData`'s `ply_save` array (stride `0x94`).
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const PLY_TOTAL_AP: u32 = 0x14;
const PLY_AP: u32 = 0x18;
const PLY_FLAGS: u32 = 0x2c;
const PLY_SPHERE_LEVEL: u32 = 0x3b;
/// The party members AP can go to: Tidus .. Rikku (`0..=6`). Seymour (7) is a guest and the aeons earn no AP.
pub const MEMBERS: u32 = 7;
/// The most one request may grant a member (the game keeps AP within 999,999,999).
pub const MAX_AMOUNT: u32 = 99_999_999;
/// The amount that asks for "enough for the next sphere level" (each member's own `MsGetNextAP` less its AP).
pub const NEXT_LEVEL: u32 = 0;
/// The sphere level past which battle AP are dropped.
const LEVEL_CAP: u8 = 99;

/// `g_SphereGrid` running (`g_AbmapRunning`, 1 while the sphere grid screen runs).
const SPHERE_GRID_RUNNING: u32 = 0x01a8_5f70;
/// `g_SaveMachineState` (1..=6 a save being written, 0xb..=0x11 a save being loaded, 0x15..=0x1b the Al Bhed merge)
/// and `g_SaveScreenState` / `g_SaveScreenIsSave` (the game's save screen open).
const SAVE_MACHINE_STATE: u32 = 0x00ce_72e8;
const SAVE_SCREEN_STATE: u32 = 0x00cc_b994;
const SAVE_SCREEN_IS_SAVE: u32 = 0x00cc_b99c;

/// The maps that mean no game is loaded: `g_CurrentMapNo` is 0 before the game starts, then the title, the opening
/// and the attract movie. Every cheat gate and reader asks [`no_game_map`], so the list is written once (lane B370).
const NO_GAME_MAPS: [u32; 4] =
    [0, crate::map_jump::TITLE_MAP, crate::map_jump::OPENING_MAP, crate::map_jump::ATTRACT_MAP];

/// Whether `map` is one of [`NO_GAME_MAPS`]: no game is loaded there.
fn no_game_map(map: u32) -> bool {
    NO_GAME_MAPS.contains(&map)
}

/// What one member's grant did.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Grant {
    pub chr: u32,
    pub asked: u32,
    /// AP added to the save (total AP grew by this).
    pub added: u32,
    /// AP dropped at sphere level 99, as the battle results drop them.
    pub dropped: u32,
    pub level_before: u8,
    pub level_after: u8,
    pub ap_before: u32,
    pub ap_after: u32,
}

/// The save record `grant` works on: reads, and the game's `MsSaveAddAP`.
pub trait ApSave {
    fn level(&mut self, chr: u32) -> u8;
    fn ap(&mut self, chr: u32) -> u32;
    fn total(&mut self, chr: u32) -> u32;
    /// `MsGetNextAP(chr)`: the AP the next sphere level costs.
    fn next(&mut self, chr: u32) -> i32;
    /// `MsSaveAddAP(chr, n)`.
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String>;
}

/// `amount` AP to `chr` as the battle results would pay them (see the module's notes).
pub fn grant(save: &mut impl ApSave, chr: u32, amount: u32) -> Result<Grant, String> {
    let mut g = Grant {
        chr,
        asked: amount,
        level_before: save.level(chr),
        ap_before: save.ap(chr),
        ..Grant::default()
    };
    let total_before = save.total(chr);
    let mut rest = amount;
    // at most one pass per level (99), the cut at 98 and the remainder; the bound only guards against a broken table
    for _ in 0..=u32::from(LEVEL_CAP) + 2 {
        if rest == 0 {
            break;
        }
        let level = save.level(chr);
        if level >= LEVEL_CAP {
            break;
        }
        let next = save.next(chr);
        if next <= 0 {
            // MsSaveAddAP adds and pays no level for a table without a cost: the results do the same
            save.add(chr, rest)?;
            rest = 0;
            break;
        }
        // BtlEnd_CountApStep pays at most what the next level is missing per step, so each MsSaveAddAP call pays one
        // level at most; BtlEnd_AddAP's cut at 98 (the step that reaches 99 is what is missing) is this same rule, and
        // what is left once S.Lv 99 is reached is dropped below
        let missing = next.cast_unsigned().saturating_sub(save.ap(chr));
        let step = rest.min(missing.max(1));
        save.add(chr, step)?;
        rest -= step;
    }
    g.dropped = rest;
    g.level_after = save.level(chr);
    g.ap_after = save.ap(chr);
    g.added = save.total(chr).wrapping_sub(total_before);
    Ok(g)
}

/// Enough AP for `chr`'s next sphere level (what [`NEXT_LEVEL`] asks for), paid as [`grant`] pays them.
pub fn grant_next(save: &mut impl ApSave, chr: u32) -> Result<Grant, String> {
    if save.level(chr) >= LEVEL_CAP {
        return Err(format!("already at S.Lv {LEVEL_CAP}"));
    }
    let next = save.next(chr);
    if next <= 0 {
        return Err("no next sphere level in the kernel table".into());
    }
    let missing = next.cast_unsigned().saturating_sub(save.ap(chr)).max(1);
    grant(save, chr, missing)
}

/// A save record in plain memory, `MsSaveAddAP` and `MsGetNextAP` as ffx-rust ports them (the tests' stand-in for
/// the game's own code).
#[cfg(test)]
pub struct MemSave<M: Mem>(pub M);

fn ply(chr: u32) -> u32 {
    PLY_SAVE + PLY_SAVE_SIZE * chr
}

#[cfg(test)]
impl<M: Mem> ApSave for MemSave<M> {
    fn level(&mut self, chr: u32) -> u8 {
        self.0.read(ply(chr) + PLY_SPHERE_LEVEL)
    }
    fn ap(&mut self, chr: u32) -> u32 {
        self.0.read(ply(chr) + PLY_AP)
    }
    fn total(&mut self, chr: u32) -> u32 {
        self.0.read(ply(chr) + PLY_TOTAL_AP)
    }
    fn next(&mut self, chr: u32) -> i32 {
        ffx_battle::menu::bridge::ms_get_next_ap(&mut self.0, chr.cast_signed())
    }
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String> {
        ffx_battle::minor::bridge::ms_save_add_ap(&mut self.0, chr, n);
        Ok(())
    }
}

/// The live save: reads from the arena, adds through the game's own `MsSaveAddAP` (game thread only).
struct ExecSave<'a>(&'a mut ffx_host::exec::Exec);

impl ApSave for ExecSave<'_> {
    fn level(&mut self, chr: u32) -> u8 {
        self.0.mem().read(ply(chr) + PLY_SPHERE_LEVEL)
    }
    fn ap(&mut self, chr: u32) -> u32 {
        self.0.mem().read(ply(chr) + PLY_AP)
    }
    fn total(&mut self, chr: u32) -> u32 {
        self.0.mem().read(ply(chr) + PLY_TOTAL_AP)
    }
    fn next(&mut self, chr: u32) -> i32 {
        let mut mem = self.0.mem();
        ffx_battle::menu::bridge::ms_get_next_ap(&mut mem, chr.cast_signed())
    }
    fn add(&mut self, chr: u32, n: u32) -> Result<(), String> {
        self.0
            .call_cdecl(MS_SAVE_ADD_AP, &[chr, n])
            .map(|_| ())
            .map_err(|e| format!("MsSaveAddAP failed: {e}"))
    }
}

// ---- grant items ----------------------------------------------------------------------------------------------

/// What one item's grant did.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct ItemGrant {
    pub item: u32,
    pub asked: u32,
    pub added: u32,
    pub dropped: u32,
    pub count_before: u8,
    pub count_after: u8,
}

/// The save inventory `grant_item` works on: slot count reads, and the game's `MsSaveItemUse`.
pub trait ItemSave {
    fn item_count(&mut self, item: u32) -> u8;
    fn add_item(&mut self, item: u32, amount: u32) -> Result<i32, String>;
}

fn read_save_item_count(mem: &impl Mem, item: u32) -> u8 {
    for i in 0..SAVE_ITEM_SLOTS {
        let id: u16 = mem.read(SAVE_ITEM_IDS + i * 2);
        let count: u8 = mem.read(SAVE_ITEM_COUNTS + i);
        if u32::from(id) == item && count != 0 {
            return count;
        }
    }
    0
}

/// Adds `amount` (1..=99) of `item` (`0x2000..=0x206f`) through `MsSaveItemUse`.
pub fn grant_item(save: &mut impl ItemSave, item: u32, amount: u32) -> Result<ItemGrant, String> {
    let before = save.item_count(item);
    let rc = save.add_item(item, amount)?;
    if rc != 0 {
        return Err("inventory is full".into());
    }
    let after = save.item_count(item);
    let added = u32::from(after.saturating_sub(before));
    let dropped = amount.saturating_sub(added);
    Ok(ItemGrant {
        item,
        asked: amount,
        added,
        dropped,
        count_before: before,
        count_after: after,
    })
}

#[cfg(test)]
impl<M: Mem> ItemSave for MemSave<M> {
    fn item_count(&mut self, item: u32) -> u8 {
        read_save_item_count(&self.0, item)
    }
    fn add_item(&mut self, item: u32, amount: u32) -> Result<i32, String> {
        Ok(ffx_battle::save::bridge::ms_save_item_use(&mut self.0, item, amount.cast_signed()))
    }
}

impl ItemSave for ExecSave<'_> {
    fn item_count(&mut self, item: u32) -> u8 {
        read_save_item_count(&self.0.mem(), item)
    }
    fn add_item(&mut self, item: u32, amount: u32) -> Result<i32, String> {
        self.0
            .call_cdecl(MS_SAVE_ITEM_USE, &[item, amount])
            .map(u32::cast_signed)
            .map_err(|e| format!("MsSaveItemUse failed: {e}"))
    }
}

/// Checks an item-grant request before it is queued.
pub fn check_item_request(items: &[(u32, u32)]) -> Result<(), String> {
    if items.is_empty() || items.len() > MAX_GRANT_ITEMS {
        return Err(format!("item count must be 1 to {MAX_GRANT_ITEMS}"));
    }
    for &(item, amount) in items {
        if !(ITEM_ID_MIN..=ITEM_ID_MAX).contains(&item) {
            return Err(format!(
                "no such item (id 0x{item:x}; valid items are 0x{ITEM_ID_MIN:x}..=0x{ITEM_ID_MAX:x})"
            ));
        }
        if amount == 0 || amount > ITEM_MAX_COUNT {
            return Err(format!("the amount must be 1 to {ITEM_MAX_COUNT}"));
        }
    }
    Ok(())
}

// ---- airship destinations -------------------------------------------------------------------------------------

/// What an airship destination unlock did.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct AirshipUnlock {
    pub mask_asked: u32,
    pub mask_before: u32,
    pub mask_after: u32,
    pub added: u32,
    pub already: u32,
}

/// The save bytes `unlock_airship` reads and writes (`v3` at `+0xc81`, `v5` at `+0x451`).
pub trait AirshipSave {
    fn dest_flags(&mut self) -> u16;
    fn set_dest_flags(&mut self, value: u16);
    fn password_flags(&mut self) -> u16;
    fn set_password_flags(&mut self, value: u16);
}

#[cfg(test)]
impl<M: Mem> AirshipSave for MemSave<M> {
    fn dest_flags(&mut self) -> u16 {
        let lo: u8 = self.0.read(AIRSHIP_DEST_FLAGS);
        let hi: u8 = self.0.read(AIRSHIP_DEST_FLAGS + 1);
        u16::from_le_bytes([lo, hi])
    }
    fn set_dest_flags(&mut self, value: u16) {
        let [lo, hi] = value.to_le_bytes();
        self.0.write(AIRSHIP_DEST_FLAGS, lo);
        self.0.write(AIRSHIP_DEST_FLAGS + 1, hi);
    }
    fn password_flags(&mut self) -> u16 {
        let lo: u8 = self.0.read(AIRSHIP_PASSWORD_FLAGS);
        let hi: u8 = self.0.read(AIRSHIP_PASSWORD_FLAGS + 1);
        u16::from_le_bytes([lo, hi])
    }
    fn set_password_flags(&mut self, value: u16) {
        let [lo, hi] = value.to_le_bytes();
        self.0.write(AIRSHIP_PASSWORD_FLAGS, lo);
        self.0.write(AIRSHIP_PASSWORD_FLAGS + 1, hi);
    }
}

impl AirshipSave for ExecSave<'_> {
    fn dest_flags(&mut self) -> u16 {
        let mem = self.0.mem();
        let lo: u8 = mem.read(AIRSHIP_DEST_FLAGS);
        let hi: u8 = mem.read(AIRSHIP_DEST_FLAGS + 1);
        u16::from_le_bytes([lo, hi])
    }
    fn set_dest_flags(&mut self, value: u16) {
        let [lo, hi] = value.to_le_bytes();
        let mut mem = self.0.mem();
        mem.write(AIRSHIP_DEST_FLAGS, lo);
        mem.write(AIRSHIP_DEST_FLAGS + 1, hi);
    }
    fn password_flags(&mut self) -> u16 {
        let mem = self.0.mem();
        let lo: u8 = mem.read(AIRSHIP_PASSWORD_FLAGS);
        let hi: u8 = mem.read(AIRSHIP_PASSWORD_FLAGS + 1);
        u16::from_le_bytes([lo, hi])
    }
    fn set_password_flags(&mut self, value: u16) {
        let [lo, hi] = value.to_le_bytes();
        let mut mem = self.0.mem();
        mem.write(AIRSHIP_PASSWORD_FLAGS, lo);
        mem.write(AIRSHIP_PASSWORD_FLAGS + 1, hi);
    }
}

/// Checks an airship unlock mask before it is queued.
pub fn check_airship_request(mask: u32) -> Result<(), String> {
    if mask == 0 || (mask & !AIRSHIP_DISCOVERABLE_MASK) != 0 {
        return Err(format!(
            "invalid airship destination mask 0x{mask:x} (discoverable bits: 0x{AIRSHIP_DISCOVERABLE_MASK:x})"
        ));
    }
    Ok(())
}

/// Reads the discoverable airship destination bits (`0..=0x07f5`), or `None` when no game is loaded.
#[must_use]
pub fn read_airship_destinations(src: &impl Source) -> Option<u32> {
    use crate::map_jump::CURRENT_MAP;
    let map = read_u32(src, CURRENT_MAP)?;
    if no_game_map(map) {
        return None;
    }
    let lo = read_u8(src, AIRSHIP_DEST_FLAGS)?;
    let hi = read_u8(src, AIRSHIP_DEST_FLAGS + 1)?;
    let raw = u32::from(u16::from_le_bytes([lo, hi]));
    Some(raw & AIRSHIP_DISCOVERABLE_MASK)
}

/// Matching `hiku2100` `v5` (`SaveData + 0x451..0x452`) password-deciphered bits for the 3 password destinations:
/// - Password #1 (`v3` bit 5): `v5[0] |= 0x80` (`0x0080`)
/// - Password #2 (`v3` bit 4): `v5[1] |= 0x01` (`0x0100`)
/// - Password #3 (`v3` bit 6): `v5[1] |= 0x02` (`0x0200`)
fn airship_password_v5_mask(dest_mask: u32) -> u16 {
    let mut bits = 0u16;
    if dest_mask & (1 << 5) != 0 {
        bits |= 0x0080;
    }
    if dest_mask & (1 << 4) != 0 {
        bits |= 0x0100;
    }
    if dest_mask & (1 << 6) != 0 {
        bits |= 0x0200;
    }
    bits
}

/// Sets the game's own destination-found flags (`v3` and, for password destinations, `v5`).
pub fn unlock_airship(save: &mut impl AirshipSave, mask: u32) -> Result<AirshipUnlock, String> {
    check_airship_request(mask)?;
    let raw_before = save.dest_flags();
    let mask_before = u32::from(raw_before) & AIRSHIP_DISCOVERABLE_MASK;
    let added = mask & !mask_before;
    let already = mask & mask_before;
    let raw_after = raw_before | (mask as u16);
    if raw_after != raw_before {
        save.set_dest_flags(raw_after);
    }
    let pw_bits = airship_password_v5_mask(mask);
    if pw_bits != 0 {
        let pw_before = save.password_flags();
        let pw_after = pw_before | pw_bits;
        if pw_after != pw_before {
            save.set_password_flags(pw_after);
        }
    }
    let mask_after = u32::from(raw_after) & AIRSHIP_DISCOVERABLE_MASK;
    Ok(AirshipUnlock { mask_asked: mask, mask_before, mask_after, added, already })
}

/// Dev-only test helper (not exposed to Lua mods): clears only the 9 discoverable bits in `v3` and the 3 matching
/// password-deciphered bits in `v5` so live self-tests on pre-unlocked developer saves (e.g. devsave 108) can verify
/// real `0x000 -> 0x004 -> 0x7f5` unlocks end-to-end without touching Sin/Highbridge/Penance or visited flags.
pub fn clear_airship_discoverable(save: &mut impl AirshipSave) {
    let raw_after = save.dest_flags() & !(AIRSHIP_DISCOVERABLE_MASK as u16);
    save.set_dest_flags(raw_after);
    let pw_mask = airship_password_v5_mask(AIRSHIP_DISCOVERABLE_MASK);
    let pw_after = save.password_flags() & !pw_mask;
    save.set_password_flags(pw_after);
}

/// Why airship destinations can't be unlocked now, or `None` when they can.
#[must_use]
pub fn gate_airship(src: &impl Source) -> Option<&'static str> {
    gate_inner(src, "not in battle", true)
}

/// Dev-only frame-boundary job that clears discoverable airship flags for `--selftest-airship-helper`.
pub(crate) fn run_airship_clear_for_test(exec: &mut ffx_host::exec::Exec) -> String {
    if let Some(why) = gate_airship(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let save = &mut ExecSave(&mut *exec);
    let before = u32::from(save.dest_flags()) & AIRSHIP_DISCOVERABLE_MASK;
    clear_airship_discoverable(save);
    let after = u32::from(save.dest_flags()) & AIRSHIP_DISCOVERABLE_MASK;
    eprintln!("ffx cheats: dev clear airship discoverable: before=0x{before:03x} after=0x{after:03x}");
    json!({ "ok": true, "mask_before": before, "mask_after": after }).to_string()
}

/// The airship-unlock job: the gate, then writes `v3` (and `v5` for password entries) on the game thread.
pub(crate) fn run_airship_unlock(exec: &mut ffx_host::exec::Exec, mask: u32) -> String {
    if let Some(why) = gate_airship(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let save = &mut ExecSave(&mut *exec);
    match unlock_airship(save, mask) {
        Ok(u) => {
            eprintln!(
                "ffx cheats: unlock airship mask=0x{:03x}: before=0x{:03x} after=0x{:03x} added=0x{:03x} already=0x{:03x}",
                u.mask_asked, u.mask_before, u.mask_after, u.added, u.already
            );
            json!({
                "ok": true,
                "mask_asked": u.mask_asked,
                "mask_before": u.mask_before,
                "mask_after": u.mask_after,
                "added": u.added,
                "already": u.already,
            })
            .to_string()
        }
        Err(e) => json!({ "ok": false, "error": e }).to_string(),
    }
}

// ---- the gate -------------------------------------------------------------------------------------------------

fn read_u8(src: &impl Source, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(at, &mut b).then_some(b[0])
}

fn read_u32(src: &impl Source, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(at, &mut b).then(|| u32::from_le_bytes(b))
}

/// Why AP can't be granted now, or `None` when they can: read on the game thread before the adds.
#[must_use]
pub fn gate(src: &impl Source) -> Option<&'static str> {
    gate_inner(src, "not in battle (the results pay AP there)", false)
}

/// Why items can't be granted now, or `None` when they can: read on the game thread before the adds.
#[must_use]
pub fn gate_items(src: &impl Source) -> Option<&'static str> {
    gate_inner(src, "not in battle", false)
}

fn gate_inner(src: &impl Source, battle_reason: &'static str, allow_airship_password: bool) -> Option<&'static str> {
    use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    if no_game_map(map) {
        return Some("no game is loaded");
    }
    if crate::save_borrow::borrowed() {
        return Some(crate::save_borrow::NOT_WHILE_BORROWED);
    }
    if read_u8(src, BATTLE).is_some_and(|v| v != 0) || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0) {
        return Some(battle_reason);
    }
    let menu_mask = read_u32(src, MENU_ACTIVE_MASK).unwrap_or(0);
    let menu_reserve = read_u32(src, MENU_RESERVE).unwrap_or(u32::MAX);
    let is_airship_password = allow_airship_password
        && map == AIRSHIP_NAVMAP_MAP
        && menu_mask == MENU_NAME_ENTRY_MASK
        && menu_reserve == u32::MAX;
    if !is_airship_password && (menu_mask != 0 || menu_reserve != u32::MAX) {
        return Some("not while a game menu is open");
    }
    if read_u32(src, SPHERE_GRID_RUNNING).is_some_and(|v| v != 0) {
        return Some("not while the sphere grid is open");
    }
    // a save sphere's screen, a save being written/loaded, or an Al Bhed merge: don't mutate save data mid-transfer
    if read_u32(src, SAVE_MACHINE_STATE).is_some_and(|v| matches!(v, 1..=6 | 0xb..=0x11 | 0x15..=0x1b))
        || (read_u32(src, SAVE_SCREEN_STATE).is_some_and(|v| v != 0)
            && read_u32(src, SAVE_SCREEN_IS_SAVE).is_some_and(|v| v == 1))
    {
        return Some("not while the save screen is open or a save is written or loaded");
    }
    if read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0) {
        return Some("not during a room change");
    }
    None
}

/// Whether `chr` has joined the party (`ply_save +0x2c` bit 0, `MsGetSavePlyJoin`).
fn joined(src: &impl Source, chr: u32) -> bool {
    read_u8(src, ply(chr) + PLY_FLAGS).is_some_and(|f| f & 1 != 0)
}

/// Checks a request before it is queued: `mask` (bit per member `0..MEMBERS`) and `amount` (1 to [`MAX_AMOUNT`],
/// or [`NEXT_LEVEL`]).
pub fn check_request(mask: u32, amount: u32) -> Result<(), String> {
    if mask == 0 || mask >> MEMBERS != 0 {
        return Err(format!("no such party member (mask 0x{mask:x}; members are 0 Tidus .. 6 Rikku)"));
    }
    if amount > MAX_AMOUNT {
        return Err(format!("the amount must be from 1 to {MAX_AMOUNT} (0: to the next sphere level)"));
    }
    Ok(())
}

/// The job: the gate, then each joined member of `mask` in order. One JSON object for the result.
pub(crate) fn run(exec: &mut ffx_host::exec::Exec, mask: u32, amount: u32) -> String {
    if let Some(why) = gate(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let mut members = Vec::new();
    for chr in 0..MEMBERS {
        if mask & (1 << chr) == 0 {
            continue;
        }
        if !joined(exec.arena(), chr) {
            members.push(json!({ "chr": chr, "error": "not in the party" }));
            continue;
        }
        let save = &mut ExecSave(&mut *exec);
        let done = if amount == NEXT_LEVEL { grant_next(save, chr) } else { grant(save, chr, amount) };
        match done {
            Ok(g) => {
                eprintln!(
                    "ffx cheats: grant AP {} to member {chr}: added {}, dropped {}, S.Lv {} -> {}, AP {} -> {}",
                    g.asked, g.added, g.dropped, g.level_before, g.level_after, g.ap_before, g.ap_after
                );
                members.push(json!({
                    "chr": chr, "added": g.added, "dropped": g.dropped,
                    "level_before": g.level_before, "level_after": g.level_after,
                    "ap_before": g.ap_before, "ap_after": g.ap_after,
                }));
            }
            Err(e) => members.push(json!({ "chr": chr, "error": e })),
        }
    }
    let ok = members.iter().any(|m| m.get("error").is_none());
    let mut out = json!({ "ok": ok, "members": members });
    if !ok {
        out["error"] = json!("no party member could take AP");
    }
    out.to_string()
}

/// The item-grant job: the gate, then each `(item, amount)` in order through `MsSaveItemUse`.
pub(crate) fn run_items(exec: &mut ffx_host::exec::Exec, requests: &[(u32, u32)]) -> String {
    if let Some(why) = gate_items(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let mut items = Vec::with_capacity(requests.len());
    for &(item, amount) in requests {
        let save = &mut ExecSave(&mut *exec);
        match grant_item(save, item, amount) {
            Ok(g) => {
                eprintln!(
                    "ffx cheats: grant item 0x{:04x} x{}: added {}, dropped {}, count {} -> {}",
                    g.item, g.asked, g.added, g.dropped, g.count_before, g.count_after
                );
                items.push(json!({
                    "item": g.item, "asked": g.asked, "added": g.added, "dropped": g.dropped,
                    "count_before": g.count_before, "count_after": g.count_after,
                }));
            }
            Err(e) => items.push(json!({ "item": item, "error": e })),
        }
    }
    let ok = items.iter().any(|m| m.get("error").is_none());
    let mut out = json!({ "ok": ok, "items": items });
    if !ok {
        let msg = if items.len() == 1 {
            items[0].get("error").and_then(|v| v.as_str()).unwrap_or("no item could be added")
        } else {
            "no item could be added"
        };
        out["error"] = json!(msg);
    }
    out.to_string()
}

// ---- Al Bhed primers (lane B365) -------------------------------------------------------------------------------

/// Where a save file (`0x6900` bytes) keeps the 26 known-letter bits: a `u32` at `+0x3d50`, the game state block's
/// `+0x3d10` (`unlocked_primers` in ffx-rust's `docs/formats/save.md`). The developers' saves pin it (the test below):
/// its low 26 bits are exactly the held primer key items `0xa004..=0xa01d`.
pub const PRIMER_FILE_OFFSET: u32 = 0x3d50;
/// The 26 known-letter bits (`g_SaveData + 0x3d10`): the word `TOConvAlbhedWord` reads and `TOSetCollectBit` sets.
pub const PRIMER_KNOWN: u32 = SAVE_DATA_BASE + (PRIMER_FILE_OFFSET - 0x40);
/// The 26 letters.
pub const PRIMER_ALL: u32 = 0x03ff_ffff;
/// `TkMsImportantSet(n)` (`0x0088e790`, cdecl): what picking up the primer of letter `i` runs
/// (`Native_010d_ImportantSetIndexed(i)` calls it with `0xa004 + i`): the primer's key item (`MsImportantSet`), then the
/// letter's bit (`TOSetCollectBit`; its achievement call stops at once without Steam). The compilation sphere's own merge
/// ends with the same calls (`AtelFlushAlbhedDic`).
pub const TK_MS_IMPORTANT_SET: u32 = 0x0088_e790;
/// Key item of the primer of letter `bit` (`0..=25`).
const PRIMER_KEY_ITEM: u32 = 0xa004;

/// What learning primers did.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct PrimerGrant {
    pub mask_asked: u32,
    pub mask_before: u32,
    pub mask_after: u32,
    /// Letters asked for that the job made known.
    pub added: u32,
    /// Letters asked for that were known already.
    pub already: u32,
}

/// The save [`learn_primers`] works on: the known-letter word, and the game's `TkMsImportantSet`.
pub trait PrimerSave {
    fn primers_known(&mut self) -> u32;
    /// `TkMsImportantSet(0xa004 + bit)`: the pickup of the primer of letter `bit`.
    fn pick_up(&mut self, bit: u32) -> Result<(), String>;
}

/// Checks a primer request before it is queued: a non-empty subset of the 26 letters.
pub fn check_primer_request(mask: u32) -> Result<(), String> {
    if mask == 0 || (mask & !PRIMER_ALL) != 0 {
        return Err(format!("invalid primer mask 0x{mask:08x} (letters are bits 0..=25)"));
    }
    Ok(())
}

/// Reads the 26 known-letter bits, or `None` when no game is loaded.
#[must_use]
pub fn read_primers(src: &impl Source) -> Option<u32> {
    use crate::map_jump::CURRENT_MAP;
    let map = read_u32(src, CURRENT_MAP)?;
    if no_game_map(map) {
        return None;
    }
    Some(read_u32(src, PRIMER_KNOWN)? & PRIMER_ALL)
}

/// Whether a playable game is loaded (`CURRENT_MAP` is mapped and not in [`NO_GAME_MAPS`]).
#[must_use]
pub(crate) fn is_game_loaded(src: &impl Source) -> bool {
    use crate::map_jump::CURRENT_MAP;
    matches!(read_u32(src, CURRENT_MAP), Some(map) if !no_game_map(map))
}

fn read_u16(src: &impl Source, at: u32) -> Option<u16> {
    let mut b = [0u8; 2];
    src.read(at, &mut b).then(|| u16::from_le_bytes(b))
}

/// Learns the letters in `mask` as picking up their primers does: `TkMsImportantSet(0xa004 + bit)` for each letter not
/// known yet. Letters known already are left alone, and nothing else is written.
pub fn learn_primers(save: &mut impl PrimerSave, mask: u32) -> Result<PrimerGrant, String> {
    check_primer_request(mask)?;
    let mask_before = save.primers_known() & PRIMER_ALL;
    let mut missing = mask & !mask_before;
    for bit in 0..26u32 {
        if missing & (1 << bit) != 0 {
            save.pick_up(bit)?;
        }
    }
    let mask_after = save.primers_known() & PRIMER_ALL;
    missing &= !mask_after;
    if missing != 0 {
        return Err(format!("the game did not learn primer {}", missing.trailing_zeros() + 1));
    }
    // the pickup sets one letter: anything else it set would not be the primer's
    if mask_after & !mask_before & !mask != 0 {
        return Err("the game learned letters that were not asked for".into());
    }
    Ok(PrimerGrant {
        mask_asked: mask,
        mask_before,
        mask_after,
        added: mask_after & !mask_before,
        already: mask & mask_before,
    })
}

/// Why primers can't be learned now, or `None` when they can. Game menus are allowed (the helper's panel sits on the
/// compilation sphere's own screen), and so is the sphere's list while it waits for the player (`g_SaveMachineState`
/// `0x15..=0x17`, `0x19..=0x1b`); not the update that reads the file the player picked (`0x18`).
#[must_use]
pub fn gate_primers(src: &impl Source) -> Option<&'static str> {
    use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST};
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    if no_game_map(map) {
        return Some("no game is loaded");
    }
    if crate::save_borrow::borrowed() {
        return Some(crate::save_borrow::NOT_WHILE_BORROWED);
    }
    if read_u8(src, BATTLE).is_some_and(|v| v != 0) || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0) {
        return Some("not in battle");
    }
    if read_u32(src, SPHERE_GRID_RUNNING).is_some_and(|v| v != 0) {
        return Some("not while the sphere grid is open");
    }
    let machine = read_u32(src, SAVE_MACHINE_STATE).unwrap_or(0);
    let sphere_waits = matches!(machine, 0x15..=0x17 | 0x19..=0x1b);
    let save_screen = !sphere_waits
        && read_u32(src, SAVE_SCREEN_STATE).is_some_and(|v| v != 0)
        && read_u32(src, SAVE_SCREEN_IS_SAVE).is_some_and(|v| v == 1);
    // a save being written or loaded, or the sphere reading the chosen file: the save is not touched mid-transfer
    if matches!(machine, 1..=6 | 0xb..=0x11 | 0x18) || save_screen {
        return Some("not while a save is written or loaded");
    }
    if read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0) {
        return Some("not during a room change");
    }
    None
}

/// `achievementUnlockAchievement` as it is without Steam: it stops before writing anything (tests' stand-in for the call).
#[cfg(test)]
fn no_achievement<M: Mem>(_: &mut M, _: u32, _: &[u32]) -> u32 {
    0
}

#[cfg(test)]
impl<M: Mem> PrimerSave for MemSave<M> {
    fn primers_known(&mut self) -> u32 {
        self.0.read(PRIMER_KNOWN)
    }
    fn pick_up(&mut self, bit: u32) -> Result<(), String> {
        // `TkMsImportantSet(0xa004 + bit)` as ffx-rust ports it (`tk::tk_ms_important_set`): `MsImportantSet`, then
        // for a primer `TOSetCollectBit(bit)`; the job test below runs the routine itself through the host's table
        ffx_battle::save::bridge::ms_important_set(&mut self.0, PRIMER_KEY_ITEM + bit);
        ffx_system::tolib::bridge::collect_bit(&mut self.0, bit, no_achievement::<M>);
        Ok(())
    }
}

impl PrimerSave for ExecSave<'_> {
    fn primers_known(&mut self) -> u32 {
        self.0.mem().read(PRIMER_KNOWN)
    }
    fn pick_up(&mut self, bit: u32) -> Result<(), String> {
        self.0
            .call_cdecl(TK_MS_IMPORTANT_SET, &[PRIMER_KEY_ITEM + bit])
            .map(|_| ())
            .map_err(|e| format!("TkMsImportantSet failed: {e}"))
    }
}

/// The primer job: the gate, then one pickup per letter not known yet, on the game thread.
pub(crate) fn run_learn_primers(exec: &mut ffx_host::exec::Exec, mask: u32) -> String {
    if let Some(why) = gate_primers(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let save = &mut ExecSave(&mut *exec);
    match learn_primers(save, mask) {
        Ok(g) => {
            eprintln!(
                "ffx cheats: learn primers mask=0x{:07x}: before=0x{:07x} after=0x{:07x} added={} already={}",
                g.mask_asked,
                g.mask_before,
                g.mask_after,
                g.added.count_ones(),
                g.already.count_ones()
            );
            json!({
                "ok": true,
                "mask_asked": g.mask_asked,
                "mask_before": g.mask_before,
                "mask_after": g.mask_after,
                "added": g.added,
                "already": g.already,
            })
            .to_string()
        }
        Err(e) => {
            let after = save.primers_known() & PRIMER_ALL;
            json!({ "ok": false, "error": e, "mask_after": after }).to_string()
        }
    }
}

// ---- Blitzball top scorers (API 25) ----------------------------------------------------------------------------

/// Maximum saved goals assignable to one blitzball player in a competition (`u16` in `g_SaveData`).
pub const BLITZ_GOAL_MAX: u32 = 9999;

/// Result of setting one blitzball player's saved goal tally for a League or Tournament.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct BlitzGoalsChange {
    pub competition: u8,
    pub player: u32,
    pub goals_before: u16,
    pub goals_after: u16,
}

/// The save [`set_blitz_goals`] works on: reads and writes the `u16[60]` competition goal array.
pub trait BlitzGoalsSave {
    fn goals(&mut self, comp: u8, player: u32) -> u16;
    fn set_goals(&mut self, comp: u8, player: u32, value: u16);
}

fn blitz_goals_addr(comp: u8, player: u32) -> Option<u32> {
    use crate::blitz_scorers::{off, COMP_LEAGUE, COMP_TOURNAMENT, PLAYERS, SAVE_DATA};
    if player as usize >= PLAYERS {
        return None;
    }
    let table_off = match comp {
        COMP_LEAGUE => off::LEAGUE_GOALS,
        COMP_TOURNAMENT => off::TOURNEY_GOALS,
        _ => return None,
    };
    Some(SAVE_DATA + table_off + player * 2)
}

#[cfg(test)]
impl<M: Mem> BlitzGoalsSave for MemSave<M> {
    fn goals(&mut self, comp: u8, player: u32) -> u16 {
        let addr = blitz_goals_addr(comp, player).expect("validated blitz goal address");
        let lo: u8 = self.0.read(addr);
        let hi: u8 = self.0.read(addr + 1);
        u16::from_le_bytes([lo, hi])
    }
    fn set_goals(&mut self, comp: u8, player: u32, value: u16) {
        let addr = blitz_goals_addr(comp, player).expect("validated blitz goal address");
        let [lo, hi] = value.to_le_bytes();
        self.0.write(addr, lo);
        self.0.write(addr + 1, hi);
    }
}

impl BlitzGoalsSave for ExecSave<'_> {
    fn goals(&mut self, comp: u8, player: u32) -> u16 {
        let addr = blitz_goals_addr(comp, player).expect("validated blitz goal address");
        let mem = self.0.mem();
        let lo: u8 = mem.read(addr);
        let hi: u8 = mem.read(addr + 1);
        u16::from_le_bytes([lo, hi])
    }
    fn set_goals(&mut self, comp: u8, player: u32, value: u16) {
        let addr = blitz_goals_addr(comp, player).expect("validated blitz goal address");
        let [lo, hi] = value.to_le_bytes();
        let mut mem = self.0.mem();
        mem.write(addr, lo);
        mem.write(addr + 1, hi);
    }
}

/// Validates a blitzball goal-edit request before queuing it to the game thread.
pub fn check_blitz_goals_request(comp: u32, player: u32, goals: u32) -> Result<u8, String> {
    use crate::blitz_scorers::{COMP_LEAGUE, COMP_TOURNAMENT, PLAYERS};
    let comp_u8 = match comp {
        1 => COMP_LEAGUE,
        2 => COMP_TOURNAMENT,
        _ => return Err(format!("invalid blitz competition {comp} (expected 1 league or 2 tournament)")),
    };
    if player as usize >= PLAYERS {
        return Err(format!("invalid blitz player {player} (expected 0..{})", PLAYERS - 1));
    }
    if goals > BLITZ_GOAL_MAX {
        return Err(format!("goals must be from 0 to {BLITZ_GOAL_MAX}"));
    }
    Ok(comp_u8)
}

/// Sets one player's saved competition goals (`u16` in `LEAGUE_GOALS` or `TOURNEY_GOALS`).
pub fn set_blitz_goals(
    save: &mut impl BlitzGoalsSave,
    comp: u32,
    player: u32,
    goals: u32,
) -> Result<BlitzGoalsChange, String> {
    let comp_u8 = check_blitz_goals_request(comp, player, goals)?;
    let before = save.goals(comp_u8, player);
    #[allow(clippy::cast_possible_truncation)] // checked <= BLITZ_GOAL_MAX (9999)
    let want = goals as u16;
    if want != before {
        save.set_goals(comp_u8, player, want);
    }
    let after = save.goals(comp_u8, player);
    Ok(BlitzGoalsChange { competition: comp_u8, player, goals_before: before, goals_after: after })
}

/// Why blitzball goals cannot be edited now, or `None` when they can.
/// Allowed during a match, at half-time, on the stadium menu (`bltz0200`), and on the field once post-Luca
/// blitzball is unlocked (`STORY_PROGRESS > 582`). Refused with no game, in battle, in the sphere grid,
/// while saving/loading, during a room change, or before Luca blitzball unlocks.
#[must_use]
pub fn gate_blitz_goals(src: &impl Source) -> Option<&'static str> {
    use crate::blitz_scorers::{off, SAVE_DATA, STORY_AFTER_LUCA};
    use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST};
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    if no_game_map(map) {
        return Some("no game is loaded");
    }
    if crate::save_borrow::borrowed() {
        return Some(crate::save_borrow::NOT_WHILE_BORROWED);
    }
    if read_u8(src, BATTLE).is_some_and(|v| v != 0) || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0) {
        return Some("not in battle");
    }
    if read_u32(src, SPHERE_GRID_RUNNING).is_some_and(|v| v != 0) {
        return Some("not while the sphere grid is open");
    }
    let machine = read_u32(src, SAVE_MACHINE_STATE).unwrap_or(0);
    let save_screen = read_u32(src, SAVE_SCREEN_STATE).is_some_and(|v| v != 0)
        && read_u32(src, SAVE_SCREEN_IS_SAVE).is_some_and(|v| v == 1);
    if matches!(machine, 1..=6 | 0xb..=0x11 | 0x15..=0x1b) || save_screen {
        return Some("not while a save is written or loaded");
    }
    if read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0) {
        return Some("not during a room change");
    }
    let story = read_u16(src, SAVE_DATA + off::STORY_PROGRESS).unwrap_or(0);
    if story <= STORY_AFTER_LUCA {
        return Some("blitzball league is not unlocked yet");
    }
    None
}

/// The blitz-goals cheat job: runs the gate, writes the `u16` goal count on the game thread, and immediately
/// refreshes the cached `blitz_scorers` snapshot if active so HUD and Lua mods see the change without waiting
/// for another game tick.
pub(crate) fn run_set_blitz_goals(exec: &mut ffx_host::exec::Exec, comp: u32, player: u32, goals: u32) -> String {
    if let Some(why) = gate_blitz_goals(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let save = &mut ExecSave(&mut *exec);
    match set_blitz_goals(save, comp, player, goals) {
        Ok(c) => {
            if crate::blitz_scorers::is_active() {
                let st = crate::blitz::state();
                let updated = crate::blitz_scorers::read(exec.arena(), &st);
                crate::blitz_scorers::store(updated);
            }
            let comp_name =
                if c.competition == crate::blitz_scorers::COMP_LEAGUE { "league" } else { "tournament" };
            eprintln!(
                "ffx cheats: set blitz goals comp={comp_name} player={}: {} -> {}",
                c.player, c.goals_before, c.goals_after
            );
            json!({
                "ok": true,
                "competition": comp_name,
                "player": c.player,
                "goals_before": c.goals_before,
                "goals_after": c.goals_after,
            })
            .to_string()
        }
        Err(e) => json!({ "ok": false, "error": e }).to_string(),
    }
}

// ---- tickets ---------------------------------------------------------------------------------------------------

/// Results kept for the asker to pick up (older ones are forgotten).
const KEPT: usize = 32;

struct Tickets {
    next: i64,
    /// (ticket, result JSON once the job ran)
    done: VecDeque<(i64, Option<String>)>,
}

static TICKETS: Mutex<Tickets> = Mutex::new(Tickets { next: 0, done: VecDeque::new() });

fn tickets() -> std::sync::MutexGuard<'static, Tickets> {
    TICKETS.lock().unwrap_or_else(PoisonError::into_inner)
}

/// A new ticket, pending; `None` while [`KEPT`] tickets are all still pending. Only an answered ticket is forgotten
/// to make room: a pending one forgotten would be granted on the game thread and reported to its asker as unknown.
pub(crate) fn open_ticket() -> Option<i64> {
    let mut t = tickets();
    if t.done.len() >= KEPT {
        let answered = t.done.iter().position(|(_, r)| r.is_some())?;
        t.done.remove(answered);
    }
    t.next = t.next.checked_add(1).unwrap_or(1);
    let id = t.next;
    t.done.push_back((id, None));
    Some(id)
}

/// The job's answer for `ticket`.
pub(crate) fn close_ticket(ticket: i64, result: String) {
    let mut t = tickets();
    if let Some(slot) = t.done.iter_mut().find(|(id, _)| *id == ticket) {
        slot.1 = Some(result);
    }
}

/// `Some(None)` while pending, `Some(Some(json))` once done, `None` for an unknown (or forgotten) ticket.
pub(crate) fn ticket_result(ticket: i64) -> Option<Option<String>> {
    tickets().done.iter().find(|(id, _)| *id == ticket).map(|(_, r)| r.clone())
}

#[cfg(test)]
mod tests {
    use super::*;
    use ffx_bridge::VecMem;

    const BASE: u32 = 0x0112_0000;
    const TABLE: u32 = 0x0114_0000;
    const ITEM_TABLE: u32 = 0x0114_4000;
    const PLY_ROM: u32 = 0x0112_a938;
    const ITEM_ROM: u32 = 0x0112_a940;
    /// The maps with no game, as the tests write them: pinned against the gates' one list.
    const NO_GAME: [u32; 4] = [0, 23, 0x15c, 0x15d];

    /// A save with one kernel `ply_rom` table (all members share `cubic`, `quadratic`, `linear`) and `item` table.
    fn save(level: u8, ap: u32, cubic: u8, quadratic: u8, linear: u8) -> MemSave<VecMem> {
        let mut m = VecMem::new(BASE, 0x30000);
        m.write(PLY_ROM, TABLE);
        // excel table: one segment, records 0..=17, stride 0x20, data at +0x20
        m.write(TABLE, 1i16);
        m.write(TABLE + 8, 0u16);
        m.write(TABLE + 10, 17u16);
        m.write(TABLE + 12, 0x20u16);
        m.write(TABLE + 14, 0u16);
        m.write(TABLE + 16, 0x20u32);
        for chr in 0..18 {
            let r = TABLE + 0x20 + 0x20 * chr;
            m.write(r + 0x11, cubic);
            m.write(r + 0x12, quadratic);
            m.write(r + 0x13, linear);
        }
        // item excel table: records 0..=111, stride 0x20, data at +0x20
        m.write(ITEM_ROM, ITEM_TABLE);
        m.write(ITEM_TABLE, 1i16);
        m.write(ITEM_TABLE + 8, 0u16);
        m.write(ITEM_TABLE + 10, (SAVE_ITEM_SLOTS - 1) as u16);
        m.write(ITEM_TABLE + 12, 0x20u16);
        m.write(ITEM_TABLE + 14, 0u16);
        m.write(ITEM_TABLE + 16, 0x20u32);
        for slot in 0..SAVE_ITEM_SLOTS {
            m.write(SAVE_ITEM_IDS + slot * 2, 0xffu16);
        }
        for chr in 0..MEMBERS {
            m.write(ply(chr) + PLY_SPHERE_LEVEL, level);
            m.write(ply(chr) + PLY_AP, ap);
            m.write(ply(chr) + PLY_TOTAL_AP, 5000u32);
            m.write(ply(chr) + PLY_FLAGS, 1u8);
        }
        MemSave(m)
    }

    fn next_cost(n: i32) -> i32 {
        ffx_battle::menu::next_ap(n, 1, 2, 10)
    }

    /// The battle results' count-up, step by step (`BtlEnd_CountApStep` + `BtlEnd_AddAP`), as the oracle for
    /// [`grant`].
    fn results_count_up(s: &mut MemSave<VecMem>, chr: u32, amount: u32) {
        let mut rest = amount;
        loop {
            let next = s.next(chr);
            let mut step = ffx_menu::tk::bridge::btl_end_count_step(next.cast_unsigned());
            if s.level(chr) >= 99 {
                break;
            }
            let more = if step >= rest {
                step = rest;
                false
            } else {
                true
            };
            let saved = s.ap(chr);
            let mut ap = step;
            if next <= saved.wrapping_add(ap).cast_signed() && s.level(chr) == 98 {
                ap = next.cast_unsigned().wrapping_sub(saved);
            }
            s.add(chr, ap).unwrap();
            rest -= step;
            if !more {
                break;
            }
        }
    }

    #[test]
    fn a_grant_pays_levels_as_the_battle_results_do() {
        for (level, ap, amount) in [(0u8, 0u32, 1u32), (0, 0, 10), (0, 9, 1), (3, 5, 777), (10, 0, 12_345), (40, 100, 250_000)] {
            let mut a = save(level, ap, 1, 2, 10);
            let mut b = save(level, ap, 1, 2, 10);
            let g = grant(&mut a, 2, amount).unwrap();
            results_count_up(&mut b, 2, amount);
            assert_eq!((a.level(2), a.ap(2), a.total(2)), (b.level(2), b.ap(2), b.total(2)), "level {level} ap {ap} +{amount}");
            assert_eq!(g.added + g.dropped, amount);
        }
    }

    #[test]
    fn levels_follow_the_cost_curve() {
        // level 0 costs next_ap(0) = 10: 10 AP is one level, 9 is none
        let mut s = save(0, 0, 1, 2, 10);
        assert_eq!(s.next(0), next_cost(0));
        let g = grant(&mut s, 0, 9).unwrap();
        assert_eq!((g.level_after, g.ap_after), (0, 9));
        let g = grant(&mut s, 0, 1).unwrap();
        assert_eq!((g.level_after, g.ap_after), (1, 0));
        // exactly the next three levels' costs: three levels, nothing over
        let cost: u32 = (1..4).map(|n| next_cost(n).cast_unsigned()).sum();
        let g = grant(&mut s, 0, cost).unwrap();
        assert_eq!((g.level_before, g.level_after, g.ap_after, g.added, g.dropped), (1, 4, 0, cost, 0));
    }

    #[test]
    fn at_98_the_step_to_99_is_cut_and_the_rest_dropped() {
        let mut s = save(98, 3, 1, 2, 10);
        let missing = s.next(1).cast_unsigned() - 3;
        let g = grant(&mut s, 1, missing + 500).unwrap();
        assert_eq!((g.level_after, g.ap_after), (99, 0));
        assert_eq!((g.added, g.dropped), (missing, 500));
        // at 99 everything is dropped
        let g = grant(&mut s, 1, 1000).unwrap();
        assert_eq!((g.added, g.dropped, g.level_after, g.ap_after), (0, 1000, 99, 0));
        // and the results agree
        let mut b = save(98, 3, 1, 2, 10);
        results_count_up(&mut b, 1, missing + 500);
        assert_eq!((b.level(1), b.ap(1)), (99, 0));
    }

    #[test]
    fn below_98_a_big_grant_stops_at_99() {
        let mut s = save(90, 0, 1, 2, 10);
        let g = grant(&mut s, 4, MAX_AMOUNT).unwrap();
        assert_eq!((g.level_after, g.ap_after), (99, 0));
        assert!(g.dropped > 0);
        let mut b = save(90, 0, 1, 2, 10);
        results_count_up(&mut b, 4, 2_000_000);
        assert_eq!((b.level(4), b.ap(4)), (99, 0));
    }

    #[test]
    fn other_members_are_untouched() {
        let mut s = save(5, 7, 1, 2, 10);
        grant(&mut s, 3, 5000).unwrap();
        for chr in [0, 1, 2, 4, 5, 6] {
            assert_eq!((s.level(chr), s.ap(chr), s.total(chr)), (5, 7, 5000), "member {chr}");
        }
    }

    #[test]
    fn requests_are_checked() {
        assert!(check_request(1, 100).is_ok());
        assert!(check_request(0x7f, MAX_AMOUNT).is_ok());
        assert!(check_request(0, 100).is_err());
        assert!(check_request(1 << 7, 100).is_err());
        assert!(check_request(1, NEXT_LEVEL).is_ok());
        assert!(check_request(1, MAX_AMOUNT + 1).is_err());
    }

    #[test]
    fn next_level_pays_exactly_one_sphere_level() {
        let mut s = save(7, 13, 1, 2, 10);
        let cost = s.next(5).cast_unsigned();
        let g = grant_next(&mut s, 5).unwrap();
        assert_eq!((g.level_before, g.level_after, g.ap_after, g.added), (7, 8, 0, cost - 13));
        let mut s = save(98, 0, 1, 2, 10);
        let g = grant_next(&mut s, 5).unwrap();
        assert_eq!((g.level_after, g.ap_after, g.dropped), (99, 0, 0));
        assert!(grant_next(&mut s, 5).unwrap_err().contains("99"));
    }

    struct Fake(std::collections::HashMap<u32, u8>);
    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, b) in out.iter_mut().enumerate() {
                *b = *self.0.get(&(addr + i as u32)).unwrap_or(&0);
            }
            true
        }
    }
    impl Fake {
        fn field() -> Self {
            let mut f = Fake(std::collections::HashMap::new());
            f.put32(crate::map_jump::CURRENT_MAP, 66);
            f.put32(crate::map_jump::MENU_RESERVE, u32::MAX);
            f
        }
        fn put32(&mut self, at: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(at + i as u32, b);
            }
        }
    }

    #[test]
    fn the_gate_refuses_battle_menus_and_title() {
        assert_eq!(gate(&Fake::field()), None);
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE, 1);
        assert!(gate(&f).unwrap().contains("battle"));
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE_PENDING, 1);
        assert!(gate(&f).unwrap().contains("battle"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_ACTIVE_MASK, 2);
        assert!(gate(&f).unwrap().contains("menu"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_RESERVE, 3);
        assert!(gate(&f).unwrap().contains("menu"));
        let mut f = Fake::field();
        f.put32(SPHERE_GRID_RUNNING, 1);
        assert!(gate(&f).unwrap().contains("sphere grid"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::JUMP_REQUEST, 1);
        assert!(gate(&f).unwrap().contains("room"));
        // name entry is a Triangle-menu slot (0x4000)
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_ACTIVE_MASK, 0x4000);
        assert!(gate(&f).unwrap().contains("menu"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::CURRENT_MAP, 23);
        assert!(gate(&f).unwrap().contains("no game"));
    }

    /// The gates and readers share one list of the maps with no game (lane B370), and it is the four it always was:
    /// 0 before init, the title, the opening and the attract movie (`map_jump`'s own names), and no other map.
    #[test]
    fn the_no_game_maps_are_one_list_and_the_four_they_always_were() {
        assert_eq!(NO_GAME_MAPS, NO_GAME);
        assert_eq!(crate::map_jump::TITLE_MAP, 0x17);
        assert_eq!(crate::map_jump::OPENING_MAP, 0x15c);
        assert_eq!(crate::map_jump::ATTRACT_MAP, 0x15d);
        for map in NO_GAME {
            assert!(no_game_map(map), "map {map:#x}");
        }
        for map in [1u32, 70, 265, 382, 0x15b, 0x15e, u32::MAX] {
            assert!(!no_game_map(map), "map {map:#x} is a loaded game's");
        }
    }

    /// Every `ffxu.cheats` write and reader refuses every map that is not a loaded game, not only the title (review
    /// of B365: the older gates were pinned at map 23 alone): 0 before init, 23 the title, 0x15c/0x15d the opening and
    /// the attract movie.
    #[test]
    fn every_cheat_gate_refuses_every_no_game_map() {
        for map in NO_GAME {
            let mut f = Fake::field();
            f.put32(crate::map_jump::CURRENT_MAP, map);
            assert_eq!(gate(&f), Some("no game is loaded"), "grant_ap, map {map:#x}");
            assert_eq!(gate_items(&f), Some("no game is loaded"), "grant_items, map {map:#x}");
            assert_eq!(gate_airship(&f), Some("no game is loaded"), "unlock_airship, map {map:#x}");
            assert_eq!(gate_primers(&f), Some("no game is loaded"), "learn_primers, map {map:#x}");
            assert_eq!(read_airship_destinations(&f), None, "airship destinations, map {map:#x}");
            assert_eq!(read_primers(&f), None, "primers, map {map:#x}");
        }
    }

    #[test]
    fn the_gate_refuses_the_save_screen_and_a_save_being_written() {
        for state in [1u32, 6, 0x15, 0x1b] {
            let mut f = Fake::field();
            f.put32(SAVE_MACHINE_STATE, state);
            assert!(gate(&f).unwrap().contains("save"), "save machine state {state:#x}");
        }
        let mut f = Fake::field();
        f.put32(SAVE_MACHINE_STATE, 7);
        assert_eq!(gate(&f), None, "a save machine at rest");
        let mut f = Fake::field();
        f.put32(SAVE_SCREEN_STATE, 1);
        f.put32(SAVE_SCREEN_IS_SAVE, 1);
        assert!(gate(&f).unwrap().contains("save screen"));
        let mut f = Fake::field();
        f.put32(SAVE_SCREEN_STATE, 1);
        assert_eq!(gate(&f), None, "a load screen state with no save");
        // active load states of SaveDataMachine_Update (0xb..=0x11) must be refused; 0xa is idle after load
        for state in [0xbu32, 0xe, 0x11] {
            let mut f = Fake::field();
            f.put32(SAVE_MACHINE_STATE, state);
            assert!(gate(&f).unwrap().contains("save"), "load machine state {state:#x}");
            assert!(gate_items(&f).unwrap().contains("save"), "item gate load machine state {state:#x}");
        }
        let mut f = Fake::field();
        f.put32(SAVE_MACHINE_STATE, 0xa);
        assert_eq!(gate(&f), None, "idle after load");
        assert_eq!(gate_items(&f), None, "item gate idle after load");
    }

    #[test]
    fn tickets_answer_once_done_and_forget_old_ones() {
        // the store is process-wide: this is the only test that opens tickets
        let t = open_ticket().unwrap();
        assert_eq!(ticket_result(t), Some(None));
        close_ticket(t, "{\"ok\":true}".into());
        assert_eq!(ticket_result(t), Some(Some("{\"ok\":true}".into())));
        // KEPT more answered tickets push the first answer out
        for _ in 0..KEPT {
            let n = open_ticket().unwrap();
            close_ticket(n, "{}".into());
        }
        assert_eq!(ticket_result(t), None);
        // a pending ticket is never forgotten: with KEPT pending, a new one is refused until one is answered
        let mut pending = Vec::new();
        for _ in 0..KEPT {
            pending.push(open_ticket().expect("room while answered tickets remain"));
        }
        assert_eq!(open_ticket(), None, "every kept ticket is pending");
        for &p in &pending {
            assert_eq!(ticket_result(p), Some(None), "ticket {p} still pending");
        }
        close_ticket(pending[0], "{}".into());
        assert!(open_ticket().is_some(), "an answered ticket makes room");
        assert_eq!(ticket_result(pending[1]), Some(None));
    }

    #[test]
    fn item_requests_are_checked() {
        assert!(check_item_request(&[(0x2046, 99)]).is_ok());
        assert!(check_item_request(&[(0x2046, 99), (0x2047, 99), (0x2048, 99), (0x2049, 99)]).is_ok());
        assert!(check_item_request(&[]).is_err());
        assert!(check_item_request(&[(0x2046, 0)]).is_err());
        assert!(check_item_request(&[(0x2046, 100)]).is_err());
        assert!(check_item_request(&[(0x1fff, 1)]).is_err());
        assert!(check_item_request(&[(0x2070, 1)]).is_err());
        assert!(check_item_request(&[(0xa000, 1)]).is_err()); // key item
        assert!(check_item_request(&[(0x5000, 1)]).is_err()); // equipment
        assert!(check_item_request(&[(0x2046, u32::MAX)]).is_err()); // negative as u32
        let too_many = vec![(0x2046, 1); MAX_GRANT_ITEMS + 1];
        assert!(check_item_request(&too_many).is_err());
    }

    #[test]
    fn grant_item_adds_caps_at_99_and_reports_full_inventory() {
        let mut s = save(0, 0, 1, 2, 10);
        // Fresh inventory: Power Sphere goes into slot 0 at 99
        let g = grant_item(&mut s, 0x2046, 99).unwrap();
        assert_eq!((g.count_before, g.count_after, g.added, g.dropped), (0, 99, 99, 0));
        assert_eq!(s.item_count(0x2046), 99);
        // Already at 99: 0 added, 99 dropped
        let g = grant_item(&mut s, 0x2046, 99).unwrap();
        assert_eq!((g.count_before, g.count_after, g.added, g.dropped), (99, 99, 0, 99));
        // Partial stack: 15 -> 99 (+84, 15 dropped)
        let g = grant_item(&mut s, 0x2047, 15).unwrap();
        assert_eq!((g.count_before, g.count_after, g.added, g.dropped), (0, 15, 15, 0));
        let g = grant_item(&mut s, 0x2047, 99).unwrap();
        assert_eq!((g.count_before, g.count_after, g.added, g.dropped), (15, 99, 84, 15));
        // All four basic spheres fit cleanly
        for id in [0x2046u32, 0x2047, 0x2048, 0x2049] {
            let _ = grant_item(&mut s, id, 99).unwrap();
            assert_eq!(s.item_count(id), 99);
        }
        // Full inventory (all 112 slots occupied by other items): adding a new item fails cleanly
        let mut full = save(0, 0, 1, 2, 10);
        for slot in 0..SAVE_ITEM_SLOTS {
            full.0.write(SAVE_ITEM_IDS + slot * 2, (0x2000 + slot) as u16);
            full.0.write(SAVE_ITEM_COUNTS + slot, 1u8);
        }
        // Replace slot 0x46 (Power Sphere) with a duplicate of 0x2000 so 0x2046 is absent and no slot is free
        full.0.write(SAVE_ITEM_IDS + 0x46 * 2, 0x2000u16);
        let err = grant_item(&mut full, 0x2046, 99).unwrap_err();
        assert!(err.contains("full"), "unexpected error: {err}");
    }

    #[test]
    fn item_gate_matches_ap_gate_with_clean_battle_reason() {
        assert_eq!(gate_items(&Fake::field()), None);
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE, 1);
        assert_eq!(gate_items(&f), Some("not in battle"));
        let mut f = Fake::field();
        f.put32(SPHERE_GRID_RUNNING, 1);
        assert!(gate_items(&f).unwrap().contains("sphere grid"));
    }

    #[test]
    fn airship_requests_accept_only_discoverable_bits() {
        assert_eq!(AIRSHIP_DISCOVERABLE_MASK, 0x07f5);
        for bit in [0u32, 2, 4, 5, 6, 7, 8, 9, 10] {
            assert!(check_airship_request(1 << bit).is_ok(), "bit {bit}");
        }
        assert!(check_airship_request(AIRSHIP_DISCOVERABLE_MASK).is_ok());
        assert!(check_airship_request(0).is_err());
        for forbidden in [1u32, 3, 11, 12, 15, 31] {
            assert!(check_airship_request(1 << forbidden).is_err(), "forbidden bit {forbidden}");
            assert!(check_airship_request(AIRSHIP_DISCOVERABLE_MASK | (1 << forbidden)).is_err());
        }
    }

    #[test]
    fn unlock_airship_search_sets_v3_and_leaves_v5_and_story_bits_alone() {
        let mut s = save(0, 0, 1, 2, 10);
        // Pre-set Sin (bit 1), Highbridge (bit 3), and Penance (bit 11) in v3, plus a visited bit in v5
        s.set_dest_flags((1 << 1) | (1 << 3) | (1 << 11));
        s.set_password_flags(0x0001); // visited Baaj bit in v5[0]
        let search_mask = (1 << 0) | (1 << 2) | (1 << 7) | (1 << 8) | (1 << 9) | (1 << 10);
        let u = unlock_airship(&mut s, search_mask).unwrap();
        assert_eq!(u.mask_before, 0);
        assert_eq!(u.mask_after, search_mask);
        assert_eq!(u.added, search_mask);
        assert_eq!(u.already, 0);
        assert_eq!(s.dest_flags(), (search_mask as u16) | (1 << 1) | (1 << 3) | (1 << 11));
        assert_eq!(s.password_flags(), 0x0001, "Search destinations must not touch v5");
        // Idempotent repeat reports already found
        let u2 = unlock_airship(&mut s, 1 << 2).unwrap();
        assert_eq!((u2.added, u2.already), (0, 1 << 2));
        // Dev test clear removes only discoverable bits and preserves Sin/Highbridge/Penance + visited bits
        clear_airship_discoverable(&mut s);
        assert_eq!(s.dest_flags(), (1 << 1) | (1 << 3) | (1 << 11));
        assert_eq!(s.password_flags(), 0x0001);
    }

    #[test]
    fn unlock_airship_passwords_set_both_v3_and_v5_like_hiku2100() {
        let mut s = save(0, 0, 1, 2, 10);
        // Existing visited bits in v5 (0x003f in v5[0], 0x007c in v5[1]) must survive
        s.set_password_flags(0x7c3f);
        // Password #1 (bit 5 -> v3[0] |= 32, v5[0] |= 128)
        let u1 = unlock_airship(&mut s, 1 << 5).unwrap();
        assert_eq!((u1.added, s.dest_flags(), s.password_flags()), (1 << 5, 1 << 5, 0x7cbf));
        // Password #2 (bit 4 -> v3[0] |= 16, v5[1] |= 1)
        let u2 = unlock_airship(&mut s, 1 << 4).unwrap();
        assert_eq!((u2.added, s.dest_flags(), s.password_flags()), (1 << 4, (1 << 5) | (1 << 4), 0x7dbf));
        // Password #3 (bit 6 -> v3[0] |= 64, v5[1] |= 2)
        let u3 = unlock_airship(&mut s, 1 << 6).unwrap();
        assert_eq!(
            (u3.added, s.dest_flags(), s.password_flags()),
            (1 << 6, (1 << 5) | (1 << 4) | (1 << 6), 0x7fbf)
        );
    }

    #[test]
    fn read_airship_destinations_returns_discoverable_bits_only() {
        let mut f = Fake::field();
        f.put32(AIRSHIP_DEST_FLAGS, (1 << 1) | (1 << 2) | (1 << 3) | (1 << 5) | (1 << 11));
        assert_eq!(read_airship_destinations(&f), Some((1 << 2) | (1 << 5)));
        let mut title = Fake::field();
        title.put32(crate::map_jump::CURRENT_MAP, 23);
        assert_eq!(read_airship_destinations(&title), None);
    }

    #[test]
    fn airship_gate_refuses_unsafe_states_and_allows_hiku21_password() {
        assert_eq!(gate_airship(&Fake::field()), None);
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE, 1);
        assert_eq!(gate_airship(&f), Some("not in battle"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::JUMP_REQUEST, 1);
        assert!(gate_airship(&f).unwrap().contains("room"));
        let mut f = Fake::field();
        f.put32(SAVE_MACHINE_STATE, 2);
        assert!(gate_airship(&f).unwrap().contains("save"));
        let mut f = Fake::field();
        f.put32(SPHERE_GRID_RUNNING, 1);
        assert!(gate_airship(&f).unwrap().contains("sphere grid"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_ACTIVE_MASK, 2);
        assert!(gate_airship(&f).unwrap().contains("menu"));
        // Name entry on a non-airship map (character/aeon rename) is still refused
        let mut f = Fake::field();
        f.put32(crate::map_jump::MENU_ACTIVE_MASK, MENU_NAME_ENTRY_MASK);
        assert!(gate_airship(&f).unwrap().contains("menu"));
        // Airship password screen on hiku21 (map 382, menu mask 0x4000) is allowed
        let mut nav_pw = Fake::field();
        nav_pw.put32(crate::map_jump::CURRENT_MAP, AIRSHIP_NAVMAP_MAP);
        nav_pw.put32(crate::map_jump::MENU_ACTIVE_MASK, MENU_NAME_ENTRY_MASK);
        assert_eq!(gate_airship(&nav_pw), None);
    }

    /// Lane B415: the grant-ap mod's sphere list, pinned against the game's kernel item table. The mod
    /// grants every sphere by its numeric ID (`0x2000` + kernel item index) and writes no name: the
    /// names on its buttons come from the game at run time (`ffxu.data.item_name`, served by
    /// `classic().kernel_name`). It does not scan the table in Lua because a measured scan is ~2.9 ms
    /// per record over 112 records — about 330 ms, three times the mod's 100 ms load budget — so the
    /// mod carries a list of IDs and this test is what keeps every ID honest. It reads the IDs out of
    /// the mod's `main.lua`, reads the kernel item table (English), collects every item whose name ends
    /// in "Sphere" over the grant range `0x2000 + 0..=0x6f`, and demands the two match exactly (a
    /// wrong, stale or missing ID in either place fails); that the mod writes none of the game's
    /// names; and that in every language the game folder has, each sphere has a name that fits what
    /// the mod writes it on: a button (the host cuts a label at 32 characters) and the descriptions
    /// (160). A row's label joins its spheres' names, and the host cuts that at 64: the mod splits a
    /// group's rows by that width as well as by count (the review found French reading 66 on four),
    /// so here the rows are built again for each language the way the mod builds them, and each one
    /// fits and they all stay inside the host's 32 entries a mod may add. The split itself, on the
    /// real Lua, is EditMode's (`BundledGrantApRowsSplitByLabelWidthSoNoRowLabelIsCut`).
    #[test]
    fn grant_ap_sphere_list_matches_the_kernel() {
        const GRANT_AP_LUA: &str =
            "../../unity/FFXUnity/Assets/StreamingAssets/mods/grant-ap/main.lua";
        /// `ModHost.ButtonLabelLength`
        const BUTTON_LABEL: usize = 32;
        /// `ModHost.ActionLabelLength`
        const ROW_LABEL: usize = 64;
        /// `ModHost.ActionDescriptionLength`
        const DESCRIPTION: usize = 160;
        /// `ModHost.MaxActions`: the rows a mod may add, this mod's other ones included (the party row, seven
        /// member rows, All 4 and the status-window checkbox)
        const MAX_ACTIONS: usize = 32;
        const OTHER_ROWS: usize = 10;
        /// how the mod joins a row's spheres on its label (`ROW_LABEL_SEP` in its main.lua)
        const ROW_SEP: &str = " · ";
        let lua =
            std::fs::read_to_string(std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join(GRANT_AP_LUA))
                .expect("the bundled grant-ap's main.lua");
        let ids = grant_ap_lua_table(&lua, "SPHERE_IDS");
        let all4 = grant_ap_lua_table(&lua, "BASIC_ALL4");
        let groups = grant_ap_sphere_groups(&lua);
        assert_eq!(ids.len(), 30, "the kernel item table's spheres");
        assert!(
            ids.iter().all(|id| (0x2000..=0x206f).contains(id)),
            "every ID is inside the grant range"
        );
        assert!(ids.windows(2).all(|w| w[0] < w[1]), "kernel table order, no ID twice");
        let mut grouped = groups.iter().flat_map(|g| g.1.iter().copied()).collect::<Vec<_>>();
        grouped.sort_unstable();
        assert_eq!(grouped, ids, "every sphere is in exactly one of the mod's groups");
        assert!(
            groups.iter().all(|g| (1..=4).contains(&g.0)),
            "a row holds at most 4 spheres (8 buttons)"
        );
        assert_eq!(
            grant_ap_lua_number(&lua, "ROW_LABEL_MAX"),
            ROW_LABEL as u64,
            "the mod splits its rows by the host's label width (ModHost.ActionLabelLength)"
        );
        assert_eq!(all4, vec![0x2046, 0x2047, 0x2048, 0x2049], "the All 4 button's spheres");
        assert!(
            lua.contains("ffxu.data.item_name("),
            "the names come from the game at run time"
        );

        let Some(dir) = crate::test_support::game_dir("cheats::grant_ap_sphere_list_matches_the_kernel")
        else {
            return;
        };
        let g = crate::editor_mod::game(&dir).expect("open game");
        let mut spheres = Vec::new();
        for id in 0..=0x6fu64 {
            let rec = crate::kernel_editor::values(&g, None, "en", "item", id)
                .unwrap_or_else(|e| panic!("item {id}: {e}"));
            let name = rec
                .get("name")
                .and_then(|v| v.as_str())
                .unwrap_or("")
                .trim()
                .to_string();
            if name.ends_with("Sphere") {
                spheres.push((0x2000 + id, name));
            }
        }
        assert_eq!(
            ids,
            spheres.iter().map(|(id, _)| *id).collect::<Vec<_>>(),
            "the mod's IDs are the kernel item table's spheres (grant id = 0x2000 + table index)"
        );
        for (_, name) in &spheres {
            assert!(
                !writes_name_whole(&lua, name),
                "main.lua writes the game's name '{name}': the mod carries IDs, the names come from the game"
            );
        }

        // every language the game folder has, through the lookup the mod uses at run time: each sphere
        // is named, and its name fits everywhere the mod writes it: a button (an English name without
        // its " Sphere" suffix), its row's label (the row's spheres joined with " · "), and the
        // descriptions (the game's whole name). The codes are the ones FFXU passes
        // (MessageView.LanguageCode)
        let imp = ffx_import::Importer::open(&dir).expect("open importer");
        let mut languages = Vec::new();
        for code in ["us", "jp", "fr", "sp", "de", "it", "kr", "ch"] {
            let Ok(charset) = imp.charset(code) else {
                continue;
            };
            if imp.kernel_name(code, 0x2046).is_none() {
                continue; // this game folder has no kernel of that language
            }
            languages.push(code);
            let mut names = std::collections::BTreeMap::new();
            for (id, _) in &spheres {
                let grant = u16::try_from(*id).expect("a grant id");
                let raw = imp
                    .kernel_name(code, grant)
                    .unwrap_or_else(|| panic!("{code}: item 0x{id:x} has no name"));
                let name = charset.decode(&raw);
                assert!(!name.trim().is_empty(), "{code}: item 0x{id:x} has an empty name");
                names.insert(*id, name.trim().to_string());
            }
            // the mod's `sphere_label`: in English a trailing "Sphere" goes
            let label = |id: u64| -> String {
                let name = &names[&id];
                if code == "us" {
                    name.strip_suffix("Sphere").unwrap_or(name).trim_end().to_string()
                } else {
                    name.clone()
                }
            };
            let fits = |what: &str, text: &str, most: usize| {
                let units = text.encode_utf16().count();
                assert!(
                    units <= most,
                    "{code}: {what} reads '{text}': {units} characters, the host cuts at {most}"
                );
            };
            for (id, name) in &names {
                fits(
                    &format!("item 0x{id:x} on a button"),
                    &format!("{} ×99", label(*id)),
                    BUTTON_LABEL,
                );
                fits(
                    &format!("item 0x{id:x}'s button description"),
                    &format!("Add 99 {name} to the inventory (capped at 99 each)."),
                    DESCRIPTION,
                );
            }
            // the rows the mod builds in this language (its `sphere_rows`: spheres in order, a row taking one
            // more while it holds fewer than the group's `per_row` and its label stays within 64): every row's
            // label fits, and with the mod's other rows they stay inside what the host takes from a mod (over
            // that, `ffxu.menu.row` refuses and the mod stops)
            let mut rows = Vec::new();
            let mut widest = 0usize;
            for (per_row, items) in &groups {
                let widths = items.iter().map(|id| label(*id).encode_utf16().count()).collect::<Vec<_>>();
                for row in grant_ap_pack_rows(&widths, *per_row, ROW_LABEL) {
                    let text = row.iter().map(|i| label(items[*i])).collect::<Vec<_>>().join(ROW_SEP);
                    fits(&format!("a row's label ({} spheres)", row.len()), &text, ROW_LABEL);
                    widest = widest.max(text.encode_utf16().count());
                    rows.push(row);
                }
            }
            let sphere_rows = rows.len();
            assert!(
                OTHER_ROWS + rows.len() <= MAX_ACTIONS,
                "{code}: the mod's sphere rows come to {}, {} with its other rows: the host takes {MAX_ACTIONS}",
                rows.len(),
                OTHER_ROWS + rows.len()
            );
            eprintln!("{code}: {sphere_rows} sphere rows, the widest {widest} of {ROW_LABEL}");
            let four = all4.iter().map(|id| names[id].as_str()).collect::<Vec<_>>();
            fits(
                "the All 4 button's description",
                &format!(
                    "Add 99 {} and {} to the inventory.",
                    four[..four.len() - 1].join(", "),
                    four[four.len() - 1]
                ),
                DESCRIPTION,
            );
        }
        assert!(
            languages.contains(&"us"),
            "the game folder has the English kernel the list above was read from (found {languages:?})"
        );
    }

    /// Whether `text` writes the game's item `name` whole: not as part of a longer word ("Skill Sphere" inside
    /// the mod's own heading "Magic & Skill Spheres" is no item's name).
    fn writes_name_whole(text: &str, name: &str) -> bool {
        let mut rest = text;
        while let Some(i) = rest.find(name) {
            let word_char = |c: Option<char>| c.is_some_and(char::is_alphanumeric);
            if !word_char(rest[i + name.len()..].chars().next()) && !word_char(rest[..i].chars().next_back()) {
                return true;
            }
            rest = &rest[i + name.len()..];
        }
        false
    }

    /// The IDs of the grant-ap mod's `local <name> = { ... }` table of hexadecimal IDs, in file order.
    fn grant_ap_lua_table(lua: &str, name: &str) -> Vec<u64> {
        let head = format!("local {name} = {{");
        let Some(at) = lua.find(&head) else {
            panic!("the bundled grant-ap's {name} table");
        };
        let start = at + head.len();
        let end = start + lua[start..].find('}').expect("the table's end");
        hex_ids(&lua[start..end])
    }

    /// The hexadecimal IDs of a comma-separated list (`0x2046, 0x2047, ...`).
    fn hex_ids(text: &str) -> Vec<u64> {
        text.split(',')
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .map(|s| {
                u64::from_str_radix(s.strip_prefix("0x").expect("a hexadecimal ID"), 16)
                    .expect("an ID")
            })
            .collect()
    }

    /// The grant-ap mod's sphere groups: its `GROUPS` table as `(per_row, items)`, in file order.
    fn grant_ap_sphere_groups(lua: &str) -> Vec<(usize, Vec<u64>)> {
        let head = "local GROUPS = {";
        let start = lua.find(head).expect("the mod's GROUPS table") + head.len();
        let end = start + lua[start..].find("\n}").expect("the table's end");
        let mut groups = Vec::new();
        let mut rest = &lua[start..end];
        while let Some(i) = rest.find("per_row = ") {
            let after = &rest[i + "per_row = ".len()..];
            let digits: String = after.chars().take_while(char::is_ascii_digit).collect();
            let per_row: usize = digits.parse().expect("per_row");
            let items = after.find("items = {").expect("items after per_row") + "items = {".len();
            let close = items + after[items..].find('}').expect("the items' end");
            groups.push((per_row, hex_ids(&after[items..close])));
            rest = &after[close..];
        }
        groups
    }

    /// The grant-ap mod's `local <name> = <number>` (a whole number).
    fn grant_ap_lua_number(lua: &str, name: &str) -> u64 {
        let head = format!("local {name} = ");
        let start = lua.find(&head).unwrap_or_else(|| panic!("the mod's {name}")) + head.len();
        let digits: String = lua[start..].chars().take_while(char::is_ascii_digit).collect();
        digits.parse().unwrap_or_else(|e| panic!("{name} = '{digits}': {e}"))
    }

    /// The grant-ap mod's row split (its `sphere_rows` in main.lua), on labels of `widths` UTF-16 units, in
    /// order: a row takes one more while it holds fewer than `per_row` and the label (the widths joined by
    /// ` · `) stays within `most`. A label too wide for a row of its own has one anyway.
    fn grant_ap_pack_rows(widths: &[usize], per_row: usize, most: usize) -> Vec<Vec<usize>> {
        let sep = " · ".encode_utf16().count();
        let (mut rows, mut row, mut width) = (Vec::new(), Vec::new(), 0usize);
        for (i, w) in widths.iter().enumerate() {
            let mut added = *w;
            if !row.is_empty() {
                added += sep;
            }
            if row.len() >= per_row || width + added > most {
                rows.push(std::mem::take(&mut row));
                width = 0;
                added = *w;
            }
            row.push(i);
            width += added;
        }
        if !row.is_empty() {
            rows.push(row);
        }
        rows
    }

    #[test]
    fn hiku2100_script_variables_match_airship_save_offsets() {
        let Some(dir) = crate::test_support::game_dir("cheats::hiku2100_script_variables_match_airship_save_offsets") else {
            return;
        };
        use ffx_script::vm::var;
        let imp = ffx_import::Importer::open(&dir).expect("open importer");
        let table = imp.map_table();
        let e = table
            .levels
            .iter()
            .flat_map(|l| l.events.iter())
            .find(|e| e.name.eq_ignore_ascii_case("hiku2100"))
            .expect("hiku2100 in map table");
        let c = ffx_script::Container::parse(imp.read(&e.script).expect("hiku2100.ebp")).expect("container");
        let v3 = c.script.variable(0, 3).expect("v3").0;
        let v5 = c.script.variable(0, 5).expect("v5").0;
        assert_eq!((var::storage(v3), var::kind(v3), var::offset(v3)), (0, var::U8, 0x0a95));
        assert_eq!((var::storage(v5), var::kind(v5), var::offset(v5)), (0, var::U8, 0x0265));
        assert_eq!(SAVE_DATA_BASE + 0x1ec + var::offset(v3), AIRSHIP_DEST_FLAGS);
        assert_eq!(SAVE_DATA_BASE + 0x1ec + var::offset(v5), AIRSHIP_PASSWORD_FLAGS);
    }

    // ---- Al Bhed primers (lane B365) ------------------------------------------------------------------------------

    /// A save knowing the letters in `bits`: their primers are held key items, and so are two other key items. The
    /// game's own primer counter (`AlBhedPrimersFound`) and tutorial flag are set as a later save holds them.
    fn primer_save(bits: u32) -> MemSave<VecMem> {
        let mut m = VecMem::new(BASE, 0x30000);
        m.write(PRIMER_KNOWN, bits);
        for bit in 0..26u32 {
            if bits & (1 << bit) != 0 {
                ffx_battle::save::bridge::ms_important_set(&mut m, PRIMER_KEY_ITEM + bit);
            }
        }
        ffx_battle::save::bridge::ms_important_set(&mut m, 3);
        ffx_battle::save::bridge::ms_important_set(&mut m, 0x50);
        m.write(SAVE_DATA_BASE + 0xc4c, u8::try_from(bits.count_ones()).expect("at most 26"));
        m.write(SAVE_DATA_BASE + 0xc86, 1u8);
        MemSave(m)
    }

    /// A save whose pickups never take (the game's routine did nothing).
    struct NoTake(u32);
    impl PrimerSave for NoTake {
        fn primers_known(&mut self) -> u32 {
            self.0
        }
        fn pick_up(&mut self, _bit: u32) -> Result<(), String> {
            Ok(())
        }
    }

    #[test]
    fn primer_requests_accept_only_the_26_letters() {
        assert_eq!(PRIMER_ALL, 0x03ff_ffff);
        assert_eq!(PRIMER_KNOWN, 0x0113_07a0, "the word TOConvAlbhedWord reads");
        assert_eq!(PRIMER_FILE_OFFSET, 0x3d50);
        assert_eq!(PRIMER_KNOWN - SAVE_DATA_BASE, PRIMER_FILE_OFFSET - 0x40, "file +0x3d50 is SaveData + 0x3d10");
        assert!(check_primer_request(1).is_ok());
        assert!(check_primer_request(1 << 25).is_ok());
        assert!(check_primer_request(PRIMER_ALL).is_ok());
        assert!(check_primer_request(0).is_err());
        for forbidden in [26u32, 27, 31] {
            assert!(check_primer_request(1 << forbidden).is_err(), "bit {forbidden}");
        }
        assert!(check_primer_request(PRIMER_ALL | (1 << 26)).is_err());
        assert!(check_primer_request(u32::MAX).is_err());
    }

    #[test]
    fn learning_a_primer_is_its_pickup_and_changes_nothing_else() {
        let have = (1 << 0) | (1 << 3);
        let ask = (1 << 1) | (1 << 3) | (1 << 5) | (1 << 25);
        let mut s = primer_save(have);
        // the same bytes by hand: the letters' bits and the picked-up primers' key items, nothing more
        let mut want = s.0.clone();
        want.write(PRIMER_KNOWN, have | ask);
        for bit in [1u32, 5, 25] {
            ffx_battle::save::bridge::ms_important_set(&mut want, PRIMER_KEY_ITEM + bit);
        }
        let g = learn_primers(&mut s, ask).unwrap();
        assert_eq!((g.mask_asked, g.mask_before, g.mask_after), (ask, have, have | ask));
        assert_eq!((g.added, g.already), ((1 << 1) | (1 << 5) | (1 << 25), 1 << 3));
        assert_eq!(s.0.bytes, want.bytes, "a letter's bit and its primer's key item: nothing else of the save");
        assert_eq!(ffx_battle::save::bridge::ms_important_get(&s.0, 3), 1, "other key items stay held");
        assert_eq!(ffx_battle::save::bridge::ms_important_get(&s.0, 0x50), 1);
        for bit in [2u32, 4, 24] {
            assert_eq!(
                ffx_battle::save::bridge::ms_important_get(&s.0, PRIMER_KEY_ITEM + bit),
                0,
                "primer {bit} was not picked up"
            );
        }
    }

    #[test]
    fn learning_goes_from_none_to_some_to_all_and_repeats_as_known() {
        let mut s = primer_save(0);
        assert_eq!(s.primers_known(), 0);
        let g = learn_primers(&mut s, 0x7).unwrap();
        assert_eq!((g.mask_before, g.mask_after, g.added, g.already), (0, 0x7, 0x7, 0));
        let g = learn_primers(&mut s, PRIMER_ALL).unwrap();
        assert_eq!((g.mask_after, g.added, g.already), (PRIMER_ALL, PRIMER_ALL & !0x7, 0x7));
        let g = learn_primers(&mut s, PRIMER_ALL).unwrap();
        assert_eq!((g.added, g.already, g.mask_after), (0, PRIMER_ALL, PRIMER_ALL));
        for bit in 0..26u32 {
            assert_eq!(ffx_battle::save::bridge::ms_important_get(&s.0, PRIMER_KEY_ITEM + bit), 1, "primer {bit}");
        }
        assert!(learn_primers(&mut s, 1 << 26).is_err());
    }

    #[test]
    fn a_letter_the_game_did_not_learn_is_reported() {
        let e = learn_primers(&mut NoTake(0), 1 << 4).unwrap_err();
        assert!(e.contains('5'), "names the primer by number: {e}");
    }

    #[test]
    fn reading_primers_gives_the_26_letters_or_nothing_without_a_game() {
        let mut f = Fake::field();
        f.put32(PRIMER_KNOWN, PRIMER_ALL | (1 << 26) | (1 << 31));
        assert_eq!(read_primers(&f), Some(PRIMER_ALL));
        let mut f = Fake::field();
        f.put32(PRIMER_KNOWN, (1 << 4) | (1 << 19));
        assert_eq!(read_primers(&f), Some((1 << 4) | (1 << 19)));
        assert!(is_game_loaded(&Fake::field()));
        for map in NO_GAME {
            let mut f = Fake::field();
            f.put32(crate::map_jump::CURRENT_MAP, map);
            assert_eq!(read_primers(&f), None, "map {map}");
            assert!(!is_game_loaded(&f), "map {map}");
        }
    }

    #[test]
    fn the_primer_gate_allows_menus_and_the_sphere_screen_and_refuses_the_rest() {
        assert_eq!(gate_primers(&Fake::field()), None);
        // a game menu (the Triangle menu, or the menu the sphere's screen runs in) is allowed
        for mask in [2u32, 0x4000] {
            let mut f = Fake::field();
            f.put32(crate::map_jump::MENU_ACTIVE_MASK, mask);
            assert_eq!(gate_primers(&f), None, "menu mask {mask:#x}");
        }
        // the compilation sphere's list while it waits for the player, with its Flash screen up
        for state in [0x15u32, 0x16, 0x17, 0x19, 0x1a, 0x1b] {
            let mut f = Fake::field();
            f.put32(SAVE_MACHINE_STATE, state);
            f.put32(SAVE_SCREEN_STATE, 1);
            f.put32(SAVE_SCREEN_IS_SAVE, 1);
            f.put32(crate::map_jump::MENU_ACTIVE_MASK, 0x4000);
            assert_eq!(gate_primers(&f), None, "the sphere's screen, save machine state {state:#x}");
        }
        // the sphere reading the file the player picked
        let mut f = Fake::field();
        f.put32(SAVE_MACHINE_STATE, 0x18);
        assert!(gate_primers(&f).unwrap().contains("save"));
        // a save being written or loaded
        for state in [1u32, 4, 6, 0xb, 0xe, 0x11] {
            let mut f = Fake::field();
            f.put32(SAVE_MACHINE_STATE, state);
            assert!(gate_primers(&f).unwrap().contains("save"), "save machine state {state:#x}");
        }
        // a save sphere's screen
        let mut f = Fake::field();
        f.put32(SAVE_SCREEN_STATE, 1);
        f.put32(SAVE_SCREEN_IS_SAVE, 1);
        assert!(gate_primers(&f).unwrap().contains("save"));
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE, 1);
        assert_eq!(gate_primers(&f), Some("not in battle"));
        let mut f = Fake::field();
        f.0.insert(crate::map_jump::BATTLE_PENDING, 1);
        assert_eq!(gate_primers(&f), Some("not in battle"));
        let mut f = Fake::field();
        f.put32(SPHERE_GRID_RUNNING, 1);
        assert!(gate_primers(&f).unwrap().contains("sphere grid"));
        let mut f = Fake::field();
        f.put32(crate::map_jump::JUMP_REQUEST, 1);
        assert!(gate_primers(&f).unwrap().contains("room"));
        for map in NO_GAME {
            let mut f = Fake::field();
            f.put32(crate::map_jump::CURRENT_MAP, map);
            assert_eq!(gate_primers(&f), Some("no game is loaded"), "map {map}");
        }
    }

    /// The developers' saves pin the field: in every one the word at file `+0x3d50` has no bit above the 26 letters,
    /// as many bits as `AlBhedPrimersFound` (`+0xc8c`) says, and exactly the held primer key items (`+0x44cc`).
    #[test]
    fn developer_saves_keep_the_primer_bits_at_0x3d50() {
        let Some(dir) = crate::test_support::game_dir("cheats::developer_saves_keep_the_primer_bits_at_0x3d50") else {
            return;
        };
        let imp = ffx_import::Importer::open(&dir).expect("open importer");
        let mut checked = 0u32;
        let mut union = 0u32;
        for n in 1..=110u16 {
            let Ok(b) = imp.read(&format!("ffx_data/gamedata/ps3data/savesforviewer/{n}")) else {
                continue;
            };
            assert_eq!(b.len(), 0x64f8, "developer save {n}: header and block without the tail");
            let u32_at = |o: usize| u32::from_le_bytes([b[o], b[o + 1], b[o + 2], b[o + 3]]);
            let bits = u32_at(PRIMER_FILE_OFFSET as usize);
            assert_eq!(bits & !PRIMER_ALL, 0, "developer save {n}: bits above the 26 letters");
            assert_eq!(bits.count_ones(), u32::from(b[0xc8c]), "developer save {n}: AlBhedPrimersFound");
            let mut held = 0u32;
            for i in 0..26u32 {
                let id = (PRIMER_KEY_ITEM + i) & 0xfff;
                let at = 0x44cc + 2 * (id / 16) as usize;
                let word = u16::from_le_bytes([b[at], b[at + 1]]);
                if word & (1 << (id % 16)) != 0 {
                    held |= 1 << i;
                }
            }
            assert_eq!(held, bits, "developer save {n}: primer key items");
            union |= bits;
            checked += 1;
        }
        assert!(checked > 0, "no developer save in the archive");
        assert_ne!(union, 0, "the developers' saves between them know letters");
    }

    /// The job over the game's own routine (`TkMsImportantSet` and what it calls), through the host's table.
    #[test]
    fn the_job_learns_through_the_games_own_routine_and_refuses_without_a_game() {
        use crate::map_jump::{BATTLE, CURRENT_MAP, MENU_ACTIVE_MASK, MENU_RESERVE};
        use ffx_host::table::{Args, Conv, Entry, Port, Ret};
        // the one call of the pickup's path that has no port (it runs from the game's code, which the test image lacks):
        // saving is on, as it is in play, so the achievement call goes on to its no-Steam return
        fn saving_on(_: &mut ffx_host::exec::Exec, _: &Args) -> Ret {
            Ret::eax(1)
        }
        let mut table = ffx_host::ports::table();
        table.register(
            0x006f_2190,
            Entry { name: "SaveDataManager_isSaveEnabled", conv: Conv::Thiscall, words: 0, port: Port::Exec(saving_on) },
        );
        let mut exec = crate::test_support::test_exec(table);
        // nothing written with no game loaded: before the game runs, the title, the opening, the attract movie
        for map in NO_GAME {
            exec.mem().write(CURRENT_MAP, map);
            let out = run_learn_primers(&mut exec, PRIMER_ALL);
            assert!(out.contains("\"ok\":false") && out.contains("no game is loaded"), "map {map}: {out}");
            assert_eq!(exec.mem().read::<u32>(PRIMER_KNOWN), 0, "map {map}");
        }
        // a game in a room, a menu open, the compilation sphere's list waiting: learned as a pickup does
        let have = (1 << 0) | (1 << 25);
        let ask = (1 << 0) | (1 << 7) | (1 << 12) | (1 << 25);
        exec.mem().write(CURRENT_MAP, 66u32);
        exec.mem().write(MENU_ACTIVE_MASK, 0x4000u32);
        exec.mem().write(MENU_RESERVE, u32::MAX);
        exec.mem().write(SAVE_MACHINE_STATE, 0x16u32);
        exec.mem().write(PRIMER_KNOWN, have);
        let out = run_learn_primers(&mut exec, ask);
        assert!(out.contains("\"ok\":true"), "{out}");
        assert_eq!(exec.mem().read::<u32>(PRIMER_KNOWN), ask);
        // the two picked-up primers are held key items now; the letters known already are left alone
        for (bit, held) in [(0u32, false), (7, true), (12, true), (13, false), (25, false)] {
            assert_eq!(
                ffx_battle::save::bridge::ms_important_get(&exec.mem(), PRIMER_KEY_ITEM + bit),
                u32::from(held),
                "primer {bit}"
            );
        }
        // in battle: refused, nothing written
        exec.mem().write(BATTLE, 1u8);
        let out = run_learn_primers(&mut exec, 1 << 3);
        assert!(out.contains("not in battle"), "{out}");
        assert_eq!(exec.mem().read::<u32>(PRIMER_KNOWN) & (1 << 3), 0);
    }

    #[test]
    fn blitz_goals_request_validation_and_writes() {
        use crate::blitz_scorers::{off, COMP_LEAGUE, COMP_TOURNAMENT, SAVE_DATA};

        assert!(check_blitz_goals_request(0, 0, 10).is_err());
        assert!(check_blitz_goals_request(3, 0, 10).is_err());
        assert!(check_blitz_goals_request(1, 60, 10).is_err());
        assert!(check_blitz_goals_request(1, 0, BLITZ_GOAL_MAX + 1).is_err());
        assert_eq!(check_blitz_goals_request(1, 0, 24).unwrap(), COMP_LEAGUE);
        assert_eq!(check_blitz_goals_request(2, 59, BLITZ_GOAL_MAX).unwrap(), COMP_TOURNAMENT);

        let mut mem = MemSave(VecMem::new(SAVE_DATA, 0x2000));
        // Seed Tidus=25, Wakka=12 in league; Tidus=7 in tournament
        mem.set_goals(COMP_LEAGUE, 0, 25);
        mem.set_goals(COMP_LEAGUE, 1, 12);
        mem.set_goals(COMP_TOURNAMENT, 0, 7);

        let res = set_blitz_goals(&mut mem, 1, 0, 24).unwrap();
        assert_eq!(res.goals_before, 25);
        assert_eq!(res.goals_after, 24);
        assert_eq!(mem.goals(COMP_LEAGUE, 0), 24);
        assert_eq!(mem.goals(COMP_LEAGUE, 1), 12, "other players untouched");
        assert_eq!(mem.goals(COMP_TOURNAMENT, 0), 7, "tournament untouched");
        // Verify exact byte address in g_SaveData
        assert_eq!(mem.0.read::<u8>(SAVE_DATA + off::LEAGUE_GOALS), 24);
        assert_eq!(mem.0.read::<u8>(SAVE_DATA + off::LEAGUE_GOALS + 1), 0);

        // Tournament write leaves league untouched
        let tres = set_blitz_goals(&mut mem, 2, 0, 300).unwrap();
        assert_eq!(tres.goals_before, 7);
        assert_eq!(tres.goals_after, 300);
        assert_eq!(mem.goals(COMP_LEAGUE, 0), 24);
        assert_eq!(
            u16::from_le_bytes([
                mem.0.read::<u8>(SAVE_DATA + off::TOURNEY_GOALS),
                mem.0.read::<u8>(SAVE_DATA + off::TOURNEY_GOALS + 1),
            ]),
            300
        );
    }

    #[test]
    fn blitz_goals_gate_refuses_unsafe_states_and_allows_blitz_and_field() {
        use crate::blitz_scorers::{off, SAVE_DATA, STORY_AFTER_LUCA};
        use crate::map_jump::{BATTLE, CURRENT_MAP, JUMP_REQUEST};

        let mut exec = crate::test_support::test_exec(ffx_host::ports::table());
        for map in NO_GAME {
            exec.mem().write(CURRENT_MAP, map);
            assert_eq!(gate_blitz_goals(exec.arena()), Some("no game is loaded"), "map {map}");
        }
        exec.mem().write(CURRENT_MAP, 347u32); // blitzball stadium
        exec.mem().write(SAVE_DATA + off::STORY_PROGRESS, STORY_AFTER_LUCA);
        assert_eq!(gate_blitz_goals(exec.arena()), Some("blitzball league is not unlocked yet"));

        exec.mem().write(SAVE_DATA + off::STORY_PROGRESS, STORY_AFTER_LUCA + 1);
        assert_eq!(gate_blitz_goals(exec.arena()), None);

        exec.mem().write(BATTLE, 1u8);
        assert_eq!(gate_blitz_goals(exec.arena()), Some("not in battle"));
        exec.mem().write(BATTLE, 0u8);

        exec.mem().write(SPHERE_GRID_RUNNING, 1u32);
        assert_eq!(gate_blitz_goals(exec.arena()), Some("not while the sphere grid is open"));
        exec.mem().write(SPHERE_GRID_RUNNING, 0u32);

        exec.mem().write(SAVE_MACHINE_STATE, 3u32);
        assert_eq!(gate_blitz_goals(exec.arena()), Some("not while a save is written or loaded"));
        exec.mem().write(SAVE_MACHINE_STATE, 0u32);

        exec.mem().write(JUMP_REQUEST, 1u32);
        assert_eq!(gate_blitz_goals(exec.arena()), Some("not during a room change"));
        exec.mem().write(JUMP_REQUEST, 0u32);

        // End-to-end job write on post-Luca stadium map
        exec.mem().write(SAVE_DATA + off::LEAGUE_GOALS, 25u16);
        let out = run_set_blitz_goals(&mut exec, 1, 0, 24);
        assert!(out.contains("\"ok\":true") && out.contains("\"goals_before\":25") && out.contains("\"goals_after\":24"), "{out}");
        assert_eq!(exec.mem().read::<u16>(SAVE_DATA + off::LEAGUE_GOALS), 24);
    }
}
