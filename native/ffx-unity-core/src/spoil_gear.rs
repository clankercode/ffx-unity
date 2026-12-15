// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B182, menus-2).

//! The gear the battle results screen shows as won, with what each piece is:
//! its kind, its character, its ability slots and abilities, and a weapon's
//! power, crit bonus and damage formula. The results screen's state
//! (`ffx-state`'s `BattleEnd.gear_spoils`) names each piece but carries none of
//! that, and the screen's hover card needs it (owner report 2026-12-09 22:00).
//!
//! Runs as an update-boundary observer on the game's main thread: while the
//! results screen's bit (`0x20000`) is not set in `g_TkMenuMainActiveMask` it
//! reads one word and allocates nothing. Never writes to guest memory.

use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::ability_slots;
use ffx_battle::save::bridge::ms_get_save_weapon;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};
use crate::shop::{GearPrices, with_gear_prices};

/// `g_TkMenuMainActiveMask`: bit `0x20000` is the battle results screen.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const BATTLE_END_BIT: u32 = 0x20000;
/// The gear won: `i8` count, then up to six `u16` `MsGetSaveWeapon` ids (ffx-state's `BTL_END_GEAR*`).
const GEAR_COUNT: u32 = 0x0231_0f72;
const GEAR_IDS: u32 = 0x0231_0f8e;
/// Lane B386: the gear held in the exchange (battle.rs `END_GEAR_*`): full flag, count and `u16` id list.
const END_GEAR_FULL: u32 = 0x0186_a184;
const END_GEAR_COUNT: u32 = 0x0186_a188;
const END_GEAR_LIST: u32 = 0x025c_c580;
/// The most pieces the results screen lists as won.
pub const MAX_GEAR: usize = 6;
/// The most held pieces the exchange lists (every equipment bag slot).
pub const MAX_HELD_GEAR: usize = 200;
/// One record's bytes in [`encode_into`]: see [`SpoilGear`].
pub const RECORD: usize = 24;
/// [`SpoilGear::sell`] when neither the game archive (`arms_rate.bin`) nor a weapon shop has provided
/// ability prices.
pub const SELL_UNKNOWN: u32 = u32::MAX;

/// One piece of gear won, as its save record (`MsGetSaveWeapon`'s 22 bytes) says.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct SpoilGear {
    /// The id the results screen lists (`0x7000 + i` for a spoil).
    pub id: u16,
    /// `+0`: the `w_name` record.
    pub name: u16,
    /// `+4`: the character it is for (0..6).
    pub character: u8,
    /// `+5`: 0 weapon, 1 armour.
    pub armor: bool,
    /// `+8`: the damage formula (1 the usual one).
    pub formula: u8,
    /// `+9`, `+0xa`: power and crit bonus.
    pub power: u8,
    pub crit: u8,
    /// `+0xb` with every filled slot counted (`ability_slots`).
    pub slots: u8,
    /// `+0xe`..: four auto-abilities (`0x8000 +` an `a_ability` id; `0xff` or 0 empty).
    pub abilities: [u16; 4],
    /// What the weapon shop would pay for it (`MenuShop_WeaponSellPrice`; 0 when it cannot be sold), from the
    /// ability prices loaded from `arms_rate.bin` at boot (and refreshed if a weapon shop opens;
    /// [`crate::shop::with_gear_prices`]); [`SELL_UNKNOWN`] only if no price table is available.
    pub sell: u32,
}

/// `MenuShop_WeaponSellPrice` of a piece with this save record, from the kept shop prices or [`SELL_UNKNOWN`].
fn sell_value(prices: Option<&GearPrices>, r: &[u8; 22], abilities: &[u16; 4]) -> u32 {
    prices.map_or(SELL_UNKNOWN, |p| p.sell_price(r[3], r[0xb], abilities))
}

/// Fixed-capacity stack list of won gear (at most [`MAX_GEAR`]), so neither the
/// update-boundary observer nor the C ABI allocates on the heap.
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
pub struct SpoilGearList {
    items: [SpoilGear; MAX_GEAR],
    len: usize,
}

impl SpoilGearList {
    #[must_use]
    pub fn as_slice(&self) -> &[SpoilGear] {
        &self.items[..self.len]
    }

    pub fn clear(&mut self) {
        self.len = 0;
    }

    fn push(&mut self, item: SpoilGear) {
        if self.len < MAX_GEAR {
            self.items[self.len] = item;
            self.len += 1;
        }
    }
}

/// Reads one save/spoil weapon record by `MsGetSaveWeapon` id (`0x7000 + i` won, `0x5000 + i` held).
fn read_record<S: Source>(mem: &mut Overlay<'_, S>, id: u16) -> Option<SpoilGear> {
    let at = ms_get_save_weapon(mem, u32::from(id), 0);
    if at == 0 {
        return None;
    }
    let r = mem.read::<[u8; 22]>(at);
    if r[2] == 0 {
        return None;
    }
    let abilities = [
        u16::from_le_bytes([r[0xe], r[0xf]]),
        u16::from_le_bytes([r[0x10], r[0x11]]),
        u16::from_le_bytes([r[0x12], r[0x13]]),
        u16::from_le_bytes([r[0x14], r[0x15]]),
    ];
    Some(SpoilGear {
        id,
        name: u16::from_le_bytes([r[0], r[1]]),
        character: r[4],
        armor: r[5] != 0,
        formula: r[8],
        power: r[9],
        crit: r[0xa],
        slots: ability_slots(abilities, r[0xb]).min(4),
        abilities,
        sell: with_gear_prices(|prices| sell_value(prices, &r, &abilities)),
    })
}

/// The pieces the results screen lists now (none while it is closed).
pub fn read<S: Source>(source: &S) -> SpoilGearList {
    let mut mem = Overlay::new(source);
    let mut out = SpoilGearList::default();
    if mem.read::<u32>(MENU_MAIN_MASK) & BATTLE_END_BIT == 0 {
        return out;
    }
    let n = usize::try_from(mem.read::<i8>(GEAR_COUNT).clamp(0, 6)).unwrap_or(0);
    for i in 0..n {
        #[allow(clippy::cast_possible_truncation)] // i < 6
        let id: u16 = mem.read(GEAR_IDS + 2 * i as u32);
        if let Some(g) = read_record(&mut mem, id) {
            out.push(g);
        }
    }
    out
}

/// Lane B386: the held pieces in the results screen's gear exchange (empty unless the screen is open and equipment is full).
pub fn read_held<S: Source>(source: &S, out: &mut Vec<SpoilGear>) {
    out.clear();
    let mut mem = Overlay::new(source);
    if mem.read::<u32>(MENU_MAIN_MASK) & BATTLE_END_BIT == 0 || mem.read::<u32>(END_GEAR_FULL) == 0 {
        return;
    }
    let list: u32 = mem.read(END_GEAR_LIST);
    if list == 0 {
        return;
    }
    #[allow(clippy::cast_possible_truncation, clippy::cast_possible_wrap)] // MAX_HELD_GEAR == 200
    let n = usize::try_from(mem.read::<i32>(END_GEAR_COUNT).clamp(0, MAX_HELD_GEAR as i32)).unwrap_or(0);
    for i in 0..n {
        #[allow(clippy::cast_possible_truncation)] // i < 200
        let id: u16 = mem.read(list.wrapping_add(2 * i as u32));
        if let Some(g) = read_record(&mut mem, id) {
            out.push(g);
        }
    }
}

/// Writes `gear` as [`RECORD`]-byte records into `out` (as many as fit): `u16` id, `u16` name, `u8` character,
/// `u8` kind (1 armour), `u8` formula, `u8` power, `u8` crit, `u8` slots, four `u16` abilities, `u16` 0 (spare),
/// `u32` sell price (lane B360; `0xffff_ffff` not known), little-endian. Returns how many records were written.
pub fn encode_into(gear: &[SpoilGear], out: &mut [u8]) -> usize {
    let mut n = 0;
    for (g, chunk) in gear.iter().zip(out.as_chunks_mut::<RECORD>().0.iter_mut()) {
        chunk[0..2].copy_from_slice(&g.id.to_le_bytes());
        chunk[2..4].copy_from_slice(&g.name.to_le_bytes());
        chunk[4] = g.character;
        chunk[5] = u8::from(g.armor);
        chunk[6] = g.formula;
        chunk[7] = g.power;
        chunk[8] = g.crit;
        chunk[9] = g.slots;
        for (k, a) in g.abilities.iter().enumerate() {
            chunk[10 + 2 * k..12 + 2 * k].copy_from_slice(&a.to_le_bytes());
        }
        chunk[18..20].fill(0);
        chunk[20..24].copy_from_slice(&g.sell.to_le_bytes());
        n += 1;
    }
    n
}

fn newest() -> &'static Mutex<SpoilGearList> {
    static V: OnceLock<Mutex<SpoilGearList>> = OnceLock::new();
    V.get_or_init(Mutex::default)
}

fn newest_held() -> &'static Mutex<Vec<SpoilGear>> {
    static V: OnceLock<Mutex<Vec<SpoilGear>>> = OnceLock::new();
    V.get_or_init(|| Mutex::new(Vec::new()))
}

/// The newest update's pieces (empty while the results screen is closed).
#[must_use]
pub fn newest_gear() -> SpoilGearList {
    *newest().lock().unwrap_or_else(PoisonError::into_inner)
}

/// Lane B386: encodes the newest update's held exchange gear directly into `out` (0 while closed or not full).
pub fn encode_newest_held(out: &mut [u8]) -> usize {
    let held = newest_held().lock().unwrap_or_else(PoisonError::into_inner);
    encode_into(held.as_slice(), out)
}

/// Replaces the kept pieces (for unit tests of the C boundary).
#[cfg(test)]
pub(crate) fn set_newest_for_test(list: SpoilGearList) {
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = list;
}

/// Replaces the kept held pieces (for unit tests of the C boundary).
#[cfg(test)]
pub(crate) fn set_newest_held_for_test(list: Vec<SpoilGear>) {
    *newest_held().lock().unwrap_or_else(PoisonError::into_inner) = list;
}

/// Clears the kept pieces when the game stops.
pub fn reset() {
    newest().lock().unwrap_or_else(PoisonError::into_inner).clear();
    newest_held().lock().unwrap_or_else(PoisonError::into_inner).clear();
}

fn read_u32(arena: &Arena, addr: u32) -> u32 {
    if !arena.is_mapped(addr, 4) {
        return 0;
    }
    let mut b = [0u8; 4];
    arena.read_bytes(addr, &mut b);
    u32::from_le_bytes(b)
}

/// Installs the update-boundary observer.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |_| {
        let Some(arena) = weak.upgrade() else { return };
        let open = read_u32(&arena, MENU_MAIN_MASK) & BATTLE_END_BIT != 0;
        let mut kept = newest().lock().unwrap_or_else(PoisonError::into_inner);
        if !open {
            kept.clear();
            let mut held = newest_held().lock().unwrap_or_else(PoisonError::into_inner);
            if !held.is_empty() {
                held.clear();
            }
            return;
        }
        let read = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena))).unwrap_or_default();
        *kept = read;
        drop(kept);
        let mut held = newest_held().lock().unwrap_or_else(PoisonError::into_inner);
        if read_u32(&arena, END_GEAR_FULL) == 0 {
            if !held.is_empty() {
                held.clear();
            }
            return;
        }
        if std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read_held(&arena, &mut held))).is_err() {
            held.clear();
        }
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, b) in (0u32..).zip(out.iter_mut()) {
                *b = m.get(&(addr + i)).copied().unwrap_or(0);
            }
            true
        }
    }

    /// `MsGetSaveWeapon(0x7000 + i)`: the battle's spoil records (`g_BtlCountsBattle + 0xfe`, 22 bytes each).
    fn spoil_record(i: u32) -> u32 {
        use ffx_battle::reward::bridge::{GEAR_RECORD, GEAR_RECORDS, SPOILS};
        SPOILS + GEAR_RECORDS + i * GEAR_RECORD
    }

    #[test]
    fn nothing_while_the_results_screen_is_closed() {
        let m = Fake::default();
        m.put(GEAR_COUNT, &[1]);
        m.put(GEAR_IDS, &0x7000u16.to_le_bytes());
        assert!(read(&m).as_slice().is_empty());
    }

    #[test]
    fn a_won_weapon_reads_its_owner_slots_abilities_and_stats() {
        let m = Fake::default();
        m.put(MENU_MAIN_MASK, &BATTLE_END_BIT.to_le_bytes());
        m.put(GEAR_COUNT, &[2]);
        m.put(GEAR_IDS, &0x7000u16.to_le_bytes());
        m.put(GEAR_IDS + 2, &0x7001u16.to_le_bytes());
        let r = spoil_record(0);
        // name 0x0123, in use, Wakka's (4), a weapon, formula 1, power 16, crit 3, 2 slots, Firestrike + empty
        m.put(r, &[0x23, 0x01, 1, 0, 4, 0, 0xff, 0, 1, 16, 3, 2, 0, 0]);
        m.put(r + 0xe, &[0x1e, 0x80, 0xff, 0x00, 0xff, 0x00, 0xff, 0x00]);
        // record 1 is not in use: skipped
        let gear = read(&m);
        assert_eq!(gear.as_slice().len(), 1);
        let g = gear.as_slice()[0];
        assert_eq!((g.id, g.name, g.character, g.armor), (0x7000, 0x0123, 4, false));
        assert_eq!((g.formula, g.power, g.crit, g.slots), (1, 16, 3, 2));
        assert_eq!(g.abilities, [0x801e, 0xff, 0xff, 0xff]);
    }

    #[test]
    fn negative_or_oversized_counts_are_clamped_and_0xff_ids_skipped() {
        let m = Fake::default();
        m.put(MENU_MAIN_MASK, &BATTLE_END_BIT.to_le_bytes());
        m.put(GEAR_COUNT, &[0xff]); // -1 as i8
        assert!(read(&m).as_slice().is_empty());

        m.put(GEAR_COUNT, &[100]); // > MAX_GEAR (6)
        for i in 0..6u32 {
            let id: u16 = if i == 0 { 0xff } else { 0x7000 + u16::try_from(i).unwrap() };
            m.put(GEAR_IDS + 2 * i, &id.to_le_bytes());
            let r = spoil_record(i);
            m.put(r, &[0x01, 0x00, 1, 0, 0, 0, 0xff, 0, 1, 16, 3, 0, 0, 0]);
        }
        let gear = read(&m);
        assert_eq!(gear.as_slice().len(), 5, "0xff skipped; count clamped to MAX_GEAR");
    }

    #[test]
    fn records_encode_little_endian_and_stop_at_the_buffer() {
        let g = SpoilGear {
            id: 0x7002,
            name: 0x0456,
            character: 2,
            armor: true,
            formula: 0,
            power: 0,
            crit: 0,
            slots: 4,
            abilities: [0x8001, 0x8002, 0x00ff, 0x0000],
            sell: 0x0123_4567,
        };
        let mut out = [0xaau8; RECORD * 2 - 1];
        assert_eq!(encode_into(&[g, g], &mut out), 1, "only whole records");
        assert_eq!(&out[..12], &[0x02, 0x70, 0x56, 0x04, 2, 1, 0, 0, 0, 4, 0x01, 0x80]);
        assert_eq!(&out[12..20], &[0x02, 0x80, 0xff, 0x00, 0x00, 0x00, 0, 0]);
        assert_eq!(&out[20..24], &[0x67, 0x45, 0x23, 0x01], "the sell price is the last word");
    }

    /// Lane B360: a piece won carries what the weapon shop's Sell list would pay for it (a quarter of its
    /// value, 0 when its flags refuse), or "not known" when no shop has opened this game.
    #[test]
    fn a_won_piece_carries_the_sell_price_of_its_save_record() {
        let m = Fake::default();
        // ability price table at 0x21_0000: one segment, id 0x1e only, 4-byte records from +0x20
        let header = [
            1, 0, 0, 0, 0, 0, 0, 0, 0x1e, 0, 0x1e, 0, 4, 0, 0, 0, 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        ];
        m.put(0x21_0000, &header);
        m.put(0x21_0020, &200u32.to_le_bytes());
        let prices = GearPrices::read_shared(&Overlay::new(&m), 0x21_0000);

        // Firestrike in the first of 2 slots: (200 + 50) * 1.5 * 1.0 = 375, a quarter of it 93
        let r = [0x23, 0x01, 1, 0, 4, 0, 0xff, 0, 1, 16, 3, 2, 0, 0, 0x1e, 0x80, 0xff, 0, 0xff, 0, 0xff, 0];
        let abilities = [0x801e, 0xff, 0xff, 0xff];
        assert_eq!(sell_value(Some(&prices), &r, &abilities), 93);
        assert_eq!(sell_value(None, &r, &abilities), SELL_UNKNOWN, "no shop, no price");
        let mut unsellable = r;
        unsellable[3] = 0x4;
        assert_eq!(sell_value(Some(&prices), &unsellable, &abilities), 0, "the flags say it cannot be sold");

        // four empty slots are worth 100,000 however many they hold: 25,000
        let empty = [0x23, 0x01, 1, 0, 4, 1, 0xff, 0, 0, 0, 0, 4, 0, 0, 0xff, 0, 0xff, 0, 0xff, 0, 0xff, 0];
        assert_eq!(sell_value(Some(&prices), &empty, &[0xff; 4]), 25_000);
    }

    #[test]
    fn held_gear_reads_exchange_list_only_when_full_and_uses_same_record_format() {
        let m = Fake::default();
        let list_ptr: u32 = 0x0260_0000;
        m.put(MENU_MAIN_MASK, &BATTLE_END_BIT.to_le_bytes());
        m.put(END_GEAR_LIST, &list_ptr.to_le_bytes());
        m.put(END_GEAR_COUNT, &2i32.to_le_bytes());
        m.put(list_ptr, &0x5000u16.to_le_bytes());
        m.put(list_ptr + 2, &0x5001u16.to_le_bytes());

        // Not full yet: reads nothing.
        let mut out = Vec::new();
        read_held(&m, &mut out);
        assert!(out.is_empty());

        // Populate save bag slot 0 (0x5000) via MsGetSaveWeapon's table (`g_SaveData + 0x5c30`, 22 bytes each).
        let save_bag0 = 0x0113_0000u32 + 0x5c30; // Wait: check exact address via ms_get_save_weapon below!
        let _ = save_bag0;
        m.put(END_GEAR_FULL, &1u32.to_le_bytes());
        let mut ov = Overlay::new(&m);
        let at0 = ms_get_save_weapon(&mut ov, 0x5000, 0);
        let at1 = ms_get_save_weapon(&mut ov, 0x5001, 0);
        assert_ne!(at0, 0);
        assert_ne!(at1, 0);
        // Slot 0: in use, Tidus (0), weapon, formula 1, power 16, crit 3, 2 slots, ability 0x8001
        m.put(at0, &[0x11, 0x00, 1, 0, 0, 0, 0xff, 0, 1, 16, 3, 2, 0, 0, 0x01, 0x80, 0xff, 0, 0xff, 0, 0xff, 0]);
        // Slot 1: not in use (r[2] == 0): skipped
        m.put(at1, &[0; 22]);
        read_held(&m, &mut out);
        assert_eq!(out.len(), 1);
        assert_eq!((out[0].id, out[0].name, out[0].character, out[0].armor, out[0].slots), (0x5000, 0x0011, 0, false, 2));
        assert_eq!(out[0].abilities, [0x8001, 0xff, 0xff, 0xff]);
    }
}
