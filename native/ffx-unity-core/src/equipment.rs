// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B153, equipment-page).

//! Read-only reader for FFX's Triangle-menu Equipment page (`MainMask` bit 4 /
//! `0x10`, slot 4, `TkMenuCtrlEquip` `0x008cf020`).
//!
//! Runs as an update-boundary observer on the game's main thread. While the
//! Equipment bit is not set in `g_TkMenuMainActiveMask`, it stays lock-free and
//! allocates nothing. Never writes to guest memory: every read goes through
//! `Overlay` / `Source`, and stat previews are computed in pure Rust matching
//! `MsSetSaveParam` (`0x007860f0`).

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::bridge::ms_get_save_weapon;
use ffx_battle::save::{EQUIPMENT_SLOTS, Slot, ability_slots, weapon_listed};
use ffx_battle::save_param::bridge::chr_ability_map;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;
use ffx_kernel::bridge::{A_ABILITY, excel_data, ms_check_range};

use crate::battle::{Overlay, Source};

/// `g_TkMenuMainActiveMask`: bit 4 (`0x10`, slot 4) is the Equipment page.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const EQUIP_MENU_BIT: u32 = 1u32 << 4;
/// `g_TkMenuSlots` (`0x01840888`, 25 `u32` pointers): slot 4 is Equipment.
const MENU_SLOT_EQUIP: u32 = 0x0184_0888 + 4 * 4;

/// Equipment controller globals (`TkMenuCtrlEquip`, `ffx-menu/src/tk.rs`).
const EQUIP_WINDOW: u32 = 0x0186_a61c;
const MENU_EQUIP_ALT_MODE: u32 = 0x0186_a624;
const MENU_EQUIP_LIST_OPEN: u32 = 0x0186_a62c;

/// Shared menu globals.
const MENU_MAIN_IGNORE_JOIN: u32 = 0x0184_0870;
const MENU_HELP_RATIO2: u32 = 0x0184_0878;
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;
const MENU_PLAYERS: u32 = 0x0184_1c14;
const MENU_PLAYER_LIST_MAX: u32 = 0x0184_1c1c;
const MENU_PLAYER_LIST_MAX2: u32 = 0x0184_1c20;
const MENU_CURRENT_PLAYER_POS: u32 = 0x0184_1c28;
const MENU_ITEM_LIST: u32 = 0x0159_7770;
const YES_NO_WINDOW: u32 = 0x023c_c120;
const SAVE_MENU: u32 = 0x0113_079c;
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const MAX_TEXT_BYTES: u32 = 256;
/// `g_Equipment` record `+3` bit marking a celestial weapon (`TkFindLegendWeapon`, `0x008c30e0`).
const CELESTIAL_FLAG: u8 = 0x04;

/// `TkMenuCtrlEquip` states (`0x008cf020`).
const CTRL_SLOT_SELECT: u32 = 10;
const CTRL_LIST_ACTIVE: u32 = 19;
const CTRL_DIALOG_START: u32 = 21;
const CTRL_DIALOG_WAIT: u32 = 22;

/// Wire constants (`native/include/ffx_unity_equipment.h`).
pub const MAGIC: [u8; 4] = *b"FXEQ";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 72;
pub const GEAR_BYTES: usize = 40;
pub const MAX_PLAYERS: usize = 8;
pub const MAX_ENTRIES: usize = 201; // up to 200 gear slots + 1 armour unequip row

/// Header flags.
pub const FLAG_OPEN: u16 = 0x01;
pub const FLAG_LIST_OPEN: u16 = 0x02;
pub const FLAG_INPUT_READY: u16 = 0x04;
pub const FLAG_LIST_SCROLLING: u16 = 0x08;
pub const FLAG_DIALOG_OPEN: u16 = 0x10;
pub const FLAG_DIALOG_YESNO: u16 = 0x20;
pub const FLAG_CAN_SWITCH_MEMBER: u16 = 0x40;

/// Per-entry flags.
pub const ENTRY_VALID: u8 = 0x01;
pub const ENTRY_IS_ARMOR: u8 = 0x02;
pub const ENTRY_EQUIPPED_BY_CURRENT: u8 = 0x04;
pub const ENTRY_EQUIPPED_BY_OTHER: u8 = 0x08;
pub const ENTRY_UNEQUIP: u8 = 0x10;
pub const ENTRY_CELESTIAL: u8 = 0x20;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct EquipmentGear {
    pub slot_id: u16,
    pub entry_flags: u8,
    pub equip_flags: u8,
    pub gear_name_rec: u32,
    pub owner_chr: u8,
    pub equipped_by: u8,
    pub formula: u8,
    pub power: u8,
    pub crit: u8,
    pub slots: u8,
    pub abilities: [u16; 4],
    pub preview_max_hp: i32,
    pub preview_max_mp: i32,
    pub preview_stats: [u8; 8],
}

impl Default for EquipmentGear {
    fn default() -> Self {
        Self {
            slot_id: 0xffff,
            entry_flags: 0,
            equip_flags: 0,
            gear_name_rec: 0,
            owner_chr: 0xff,
            equipped_by: 0xff,
            formula: 0,
            power: 0,
            crit: 0,
            slots: 0,
            abilities: [0xff; 4],
            preview_max_hp: 0,
            preview_max_mp: 0,
            preview_stats: [0; 8],
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct EquipmentState {
    pub flags: u16,
    pub update: u32,
    pub ctrl_state: u32,
    pub current_player: u8,
    pub player_pos: u8,
    pub player_count: u8,
    pub alt_mode: u8,
    pub list_cursor: i16,
    pub list_first: i16,
    pub list_visible: u16,
    pub list_count: u16,
    pub dialog_cursor: u16,
    pub equip_used: u16,
    pub equip_max: u16,
    pub weapon_count: u16,
    pub armour_count: u16,
    pub players: [u8; MAX_PLAYERS],
    pub hp: i32,
    pub max_hp: i32,
    pub mp: i32,
    pub max_mp: i32,
    pub stats: [u8; 8],
    pub worn_weapon: EquipmentGear,
    pub worn_armour: EquipmentGear,
    pub help: Vec<u8>,
    pub dialog_text: Vec<u8>,
    pub dialog_yes: Vec<u8>,
    pub dialog_no: Vec<u8>,
    pub entries: Vec<EquipmentGear>,
}

impl Default for EquipmentState {
    fn default() -> Self {
        Self {
            flags: 0,
            update: 0,
            ctrl_state: 0,
            current_player: 0xff,
            player_pos: 0,
            player_count: 0,
            alt_mode: 0,
            list_cursor: -1,
            list_first: 0,
            list_visible: 5,
            list_count: 0,
            dialog_cursor: 1,
            equip_used: 0,
            equip_max: EQUIPMENT_SLOTS as u16,
            weapon_count: 0,
            armour_count: 0,
            players: [0xff; MAX_PLAYERS],
            hp: 0,
            max_hp: 0,
            mp: 0,
            max_mp: 0,
            stats: [0; 8],
            worn_weapon: EquipmentGear::default(),
            worn_armour: EquipmentGear::default(),
            help: Vec::new(),
            dialog_text: Vec::new(),
            dialog_yes: Vec::new(),
            dialog_no: Vec::new(),
            entries: Vec::new(),
        }
    }
}

struct SourceReader<'a, S>(&'a S);

impl<S: Source> ffx_state::Reader for SourceReader<'_, S> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) -> bool {
        self.0.read(addr, out)
    }
}

fn pack_gear_name(name: u16, character: u8, kana: u8) -> u32 {
    u32::from(name) | (u32::from(character) << 16) | (u32::from(kana) << 24) | (1 << 31)
}

fn decode_abilities(r: &[u8; 22]) -> [u16; 4] {
    [
        u16::from_le_bytes([r[0xe], r[0xf]]),
        u16::from_le_bytes([r[0x10], r[0x11]]),
        u16::from_le_bytes([r[0x12], r[0x13]]),
        u16::from_le_bytes([r[0x14], r[0x15]]),
    ]
}

fn read_raw_text<S: Source>(source: &S, addr: u32, language: u8) -> Vec<u8> {
    if addr == 0 {
        return Vec::new();
    }
    let reader = SourceReader(source);
    crate::message_text::expand_game_text(&reader, language, addr, MAX_TEXT_BYTES)
}

fn read_plain_text<S: Source>(mem: &Overlay<'_, S>, addr: u32) -> Vec<u8> {
    if addr == 0 {
        return Vec::new();
    }
    let mut out = Vec::new();
    let mut i = 0u32;
    while i < MAX_TEXT_BYTES {
        let len = ffx_system::msg::skip_code(|j| {
            if i + j < MAX_TEXT_BYTES {
                mem.read::<u8>(addr.wrapping_add(i + j))
            } else {
                0
            }
        });
        if len == 0 || i + len > MAX_TEXT_BYTES {
            break;
        }
        for k in 0..len {
            out.push(mem.read::<u8>(addr.wrapping_add(i + k)));
        }
        i += len;
    }
    out
}

/// Auto-ability stat boost accumulation (`a_ability` `+0x55` pct, `+0x56` bitmask,
/// `+0x64` flags for Break HP Limit bit 9 / Break MP Limit bit 10).
#[derive(Clone, Copy, Default)]
struct AbilityBoosts {
    pct: [i32; 10],
    flags_4c: u16,
}

fn accumulate_abilities<S: Source>(
    mem: &Overlay<'_, S>,
    a_ability_table: u32,
    abilities: &[u16; 4],
    out: &mut AbilityBoosts,
) {
    if a_ability_table == 0 {
        return;
    }
    let segs = mem.read::<i16>(a_ability_table);
    if segs <= 0 || segs > 256 {
        return;
    }
    for &ab in abilities {
        if ab == 0 || ab == 0xff {
            continue;
        }
        let (r, _) = excel_data(mem, i32::from(ab & 0xfff), a_ability_table);
        if r == 0 {
            continue;
        }
        out.flags_4c |= mem.read::<u16>(r.wrapping_add(0x64));
        let bits = mem.read::<u16>(r.wrapping_add(0x56));
        let pct = i32::from(mem.read::<u8>(r.wrapping_add(0x55)));
        for (b, slot) in out.pct.iter_mut().enumerate() {
            if (bits & (1u16 << b)) != 0 {
                *slot = slot.wrapping_add(pct);
            }
        }
    }
}

/// Computes post-equip `(max_hp, max_mp, stats[8])` matching `MsSetSaveParam`
/// (`0x007860f0`) without mutating guest memory.
fn compute_preview_stats(
    base: &[i32; 10],
    other_slot: &AbilityBoosts,
    candidate_slot: &AbilityBoosts,
) -> (i32, i32, [u8; 8]) {
    let mut vals = *base;
    for i in 0..10 {
        let b = other_slot.pct[i].wrapping_add(candidate_slot.pct[i]);
        if b != 0 {
            vals[i] = vals[i].wrapping_mul(b).wrapping_div(100).wrapping_add(vals[i]);
        }
    }
    let flags = other_slot.flags_4c | candidate_slot.flags_4c;
    let hp_cap = if (flags & 0x200) != 0 { 99_999 } else { 9_999 };
    let mp_cap = if (flags & 0x400) != 0 { 9_999 } else { 999 };
    let max_hp = ms_check_range(vals[8], 0, hp_cap);
    let max_mp = ms_check_range(vals[9], 0, mp_cap);
    let mut stats = [0u8; 8];
    for k in 0..8usize {
        let lo = i32::from(k != 6); // Luck (index 5? No: k != 6 is Evasion in MsSetSaveParam!)
        stats[k] = ms_check_range(vals[k], lo, 0xff) as u8;
    }
    (max_hp, max_mp, stats)
}

fn read_gear_record<S: Source>(
    mem: &mut Overlay<'_, S>,
    gear_id: u16,
    current_player: u8,
    kana: u8,
) -> Option<EquipmentGear> {
    let ptr = ms_get_save_weapon(mem, u32::from(gear_id), 0);
    if ptr == 0 {
        return None;
    }
    let r = mem.read::<[u8; 22]>(ptr);
    if r[2] == 0 {
        return None;
    }
    let name = u16::from_le_bytes([r[0], r[1]]);
    let owner_chr = r[4];
    let is_armor = r[5] != 0;
    let equipped_by = r[6];
    let abilities = decode_abilities(&r);
    let slots = ability_slots(abilities, r[0xb]).min(4);
    let mut entry_flags = ENTRY_VALID;
    if is_armor {
        entry_flags |= ENTRY_IS_ARMOR;
    }
    if equipped_by != 0xff {
        if equipped_by == current_player {
            entry_flags |= ENTRY_EQUIPPED_BY_CURRENT;
        } else {
            entry_flags |= ENTRY_EQUIPPED_BY_OTHER;
        }
    }
    // The game's own test for a celestial weapon (`TkFindLegendWeapon`, `0x008c30e0`): flag `+3` bit `0x4`. Bits
    // `0x1` and `0x8` mark other key weapons (Brotherhood carries one of them), which `TkBtlEndCheckLegendWeapon`'s
    // `& 0xd` lumps together. The HP/MP formulas `0x11..=0x13` are what celestials do, not what makes one.
    if !is_armor && (r[3] & CELESTIAL_FLAG) != 0 {
        entry_flags |= ENTRY_CELESTIAL;
    }
    Some(EquipmentGear {
        slot_id: gear_id,
        entry_flags,
        equip_flags: r[3],
        gear_name_rec: pack_gear_name(name, owner_chr, kana),
        owner_chr,
        equipped_by,
        formula: r[8],
        power: r[9],
        crit: r[0xa],
        slots,
        abilities,
        preview_max_hp: 0,
        preview_max_mp: 0,
        preview_stats: [0; 8],
    })
}

fn count_member_gear_and_used<S: Source>(
    mem: &mut Overlay<'_, S>,
    chr: u8,
) -> (u16, u16, u16) {
    let mut used = 0u16;
    let mut weapons = 0u16;
    let mut armours = 0u16;
    for i in 0..EQUIPMENT_SLOTS {
        let ptr = ms_get_save_weapon(mem, 0x5000 + i, 0);
        if ptr == 0 {
            continue;
        }
        let b = mem.read::<[u8; 5]>(ptr.wrapping_add(2));
        let slot = Slot::from_bytes(b);
        if slot.in_use == 0 {
            continue;
        }
        used += 1;
        if chr < 8 {
            if weapon_listed(slot, i32::from(chr), 0, false) {
                weapons += 1;
            } else if weapon_listed(slot, i32::from(chr), 1, false) {
                armours += 1;
            }
        }
    }
    (used, weapons, armours)
}

/// Reads the Equipment page's full state from guest memory (read-only).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn read<S: Source>(source: &S, update: u32, language: u8) -> EquipmentState {
    let mut mem = Overlay::new(source);
    let mut s = EquipmentState {
        update,
        ..EquipmentState::default()
    };

    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    if (mask & EQUIP_MENU_BIT) == 0 {
        return s;
    }

    s.flags |= FLAG_OPEN;

    let ctrl_ptr = mem.read::<u32>(MENU_SLOT_EQUIP);
    if ctrl_ptr != 0 {
        s.ctrl_state = mem.read::<u32>(ctrl_ptr.wrapping_add(0x1c));
    }

    // Active menu member list (exact order L1/R1 cycles in TkMenuCtrlEquip).
    let ignore_join = mem.read::<u32>(MENU_MAIN_IGNORE_JOIN) != 0;
    let max_addr = if ignore_join {
        MENU_PLAYER_LIST_MAX2
    } else {
        MENU_PLAYER_LIST_MAX
    };
    let player_count = mem
        .read::<i32>(max_addr)
        .clamp(0, MAX_PLAYERS as i32) as u8;
    s.player_count = player_count;
    for (i, slot) in s.players.iter_mut().enumerate().take(usize::from(player_count)) {
        *slot = mem.read::<u8>(MENU_PLAYERS.wrapping_add(i as u32));
    }
    let pos_raw = mem.read::<u32>(MENU_CURRENT_PLAYER_POS);
    if player_count > 0 && pos_raw < u32::from(player_count) {
        s.player_pos = pos_raw as u8;
        s.current_player = s.players[usize::from(s.player_pos)];
    }

    let alt_mode = mem.read::<u32>(MENU_EQUIP_ALT_MODE);
    s.alt_mode = u8::from(alt_mode != 0);

    let list_open_flag = mem.read::<u32>(MENU_EQUIP_LIST_OPEN) != 0;
    let equip_win = mem.read::<u32>(EQUIP_WINDOW);
    let list_open = list_open_flag && equip_win != 0;
    if list_open {
        s.flags |= FLAG_LIST_OPEN;
    }

    let kana = ((mem.read::<u32>(SAVE_MENU) >> 3) & 1) as u8;

    // Current member stats and worn weapon/armour.
    let mut base_stats = [0i32; 10];
    let mut have_base = false;
    let a_ability_table = A_ABILITY.get(&mem);
    if s.current_player < 8 {
        let chr = u32::from(s.current_player);
        let p = PLY_SAVE.wrapping_add(chr.wrapping_mul(PLY_SAVE_SIZE));
        s.hp = mem.read::<i32>(p.wrapping_add(0x1c));
        s.max_hp = mem.read::<i32>(p.wrapping_add(0x24));
        s.mp = mem.read::<i32>(p.wrapping_add(0x20));
        s.max_mp = mem.read::<i32>(p.wrapping_add(0x28));
        for (k, stat) in s.stats.iter_mut().enumerate() {
            *stat = mem.read::<u8>(p.wrapping_add(0x2f + k as u32));
        }

        let (v, _) = chr_ability_map(&mem, chr);
        base_stats = v;
        have_base = true;

        let w_slot = mem.read::<u8>(p.wrapping_add(0x2d));
        if w_slot != 0xff
            && let Some(mut g) = read_gear_record(&mut mem, 0x5000u16 | u16::from(w_slot), s.current_player, kana)
        {
            g.preview_max_hp = s.max_hp;
            g.preview_max_mp = s.max_mp;
            g.preview_stats = s.stats;
            s.worn_weapon = g;
        }
        let a_slot = mem.read::<u8>(p.wrapping_add(0x2e));
        if a_slot != 0xff
            && let Some(mut g) = read_gear_record(&mut mem, 0x5000u16 | u16::from(a_slot), s.current_player, kana)
        {
            g.preview_max_hp = s.max_hp;
            g.preview_max_mp = s.max_mp;
            g.preview_stats = s.stats;
            s.worn_armour = g;
        }
    }

    let (used, weapon_count, armour_count) = count_member_gear_and_used(&mut mem, s.current_player);
    s.equip_used = used;
    s.weapon_count = weapon_count;
    s.armour_count = armour_count;

    // Precompute boosts for the OTHER slot (the one NOT being changed).
    let mut other_boosts = AbilityBoosts::default();
    if have_base {
        let other_gear = if s.alt_mode == 0 {
            &s.worn_armour
        } else {
            &s.worn_weapon
        };
        if (other_gear.entry_flags & ENTRY_VALID) != 0 {
            accumulate_abilities(&mem, a_ability_table, &other_gear.abilities, &mut other_boosts);
        }
    }

    // Help text line.
    let help_ptr = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help_ptr != 0 {
        s.help = read_raw_text(source, help_ptr, language);
    }

    // Yes/No dialog (HP/MP drop confirmation in TkMenuCtrlEquip states 21/22).
    let yn = mem.read::<u32>(YES_NO_WINDOW);
    let mut yn_input_ready = false;
    if yn != 0 && matches!(s.ctrl_state, CTRL_DIALOG_START | CTRL_DIALOG_WAIT) {
        let closing = mem.read::<u8>(yn.wrapping_add(0x41));
        let outcome = mem.read::<i8>(yn.wrapping_add(0x45));
        let yn_state = mem.read::<u32>(yn.wrapping_add(0x28));
        if closing == 0 && outcome == 0 && matches!(yn_state, 1..=3) {
            s.flags |= FLAG_DIALOG_OPEN;
            s.dialog_cursor = mem.read::<u16>(yn.wrapping_add(0x48));
            let text_ptr = mem.read::<u32>(yn.wrapping_add(0x24));
            let yes_ptr = mem.read::<u32>(yn.wrapping_add(0x58));
            let no_ptr = mem.read::<u32>(yn.wrapping_add(0x5c));
            s.dialog_text = read_raw_text(source, text_ptr, language);
            if yes_ptr != 0 {
                s.flags |= FLAG_DIALOG_YESNO;
                s.dialog_yes = read_plain_text(&mem, yes_ptr);
                s.dialog_no = read_plain_text(&mem, no_ptr);
            }
            yn_input_ready = matches!(yn_state, 1..=2);
        }
    }

    // List window state + entries.
    let mut list_input_ready = false;
    if list_open {
        s.list_cursor = mem.read::<i16>(equip_win.wrapping_add(0x48));
        s.list_first = mem.read::<i16>(equip_win.wrapping_add(0x32));
        s.list_visible = mem.read::<u16>(equip_win.wrapping_add(0x3a));
        s.list_count = mem.read::<u16>(equip_win.wrapping_add(0x30));
        let target_first = mem.read::<i16>(equip_win.wrapping_add(0x34));
        let scroll_timer = mem.read::<u16>(equip_win.wrapping_add(0x46));
        let win_state = mem.read::<u32>(equip_win.wrapping_add(0x28));
        let answer = mem.read::<i8>(equip_win.wrapping_add(0x45));
        if scroll_timer != 0 || s.list_first != target_first {
            s.flags |= FLAG_LIST_SCROLLING;
        }
        list_input_ready = s.ctrl_state == CTRL_LIST_ACTIVE && win_state == 2 && answer == 0;

        let count = usize::from(s.list_count).min(MAX_ENTRIES);
        s.entries.reserve(count);
        for i in 0..count {
            let id = mem.read::<u16>(MENU_ITEM_LIST.wrapping_add((i as u32) * 4));
            if id == 0 {
                // Armour unequip row (0x0100_0000 -> id 0 -> 0xff in picked).
                let mut g = EquipmentGear {
                    slot_id: 0xffff,
                    entry_flags: ENTRY_VALID | ENTRY_UNEQUIP | if s.alt_mode != 0 { ENTRY_IS_ARMOR } else { 0 },
                    owner_chr: s.current_player,
                    ..EquipmentGear::default()
                };
                if have_base {
                    let empty = AbilityBoosts::default();
                    let (hp, mp, st) = compute_preview_stats(&base_stats, &other_boosts, &empty);
                    g.preview_max_hp = hp;
                    g.preview_max_mp = mp;
                    g.preview_stats = st;
                }
                s.entries.push(g);
            } else if let Some(mut g) = read_gear_record(&mut mem, id, s.current_player, kana) {
                fill_entry_preview(&mem, &mut g, have_base, &base_stats, &other_boosts, a_ability_table, &s);
                s.entries.push(g);
            } else {
                s.entries.push(EquipmentGear {
                    slot_id: id,
                    ..EquipmentGear::default()
                });
            }
        }
    } else if s.current_player < 8 {
        // Slot-select screen: build preview list for the focused slot in exact MsGetSaveWeaponList order.
        let kind = i32::from(s.alt_mode);
        for slot_i in 0..EQUIPMENT_SLOTS {
            let id = 0x5000u16 + (slot_i as u16);
            let ptr = ms_get_save_weapon(&mut mem, u32::from(id), 0);
            if ptr == 0 {
                continue;
            }
            let b = mem.read::<[u8; 5]>(ptr.wrapping_add(2));
            let slot = Slot::from_bytes(b);
            if slot.in_use == 0 || !weapon_listed(slot, i32::from(s.current_player), kind, false) {
                continue;
            }
            if let Some(mut g) = read_gear_record(&mut mem, id, s.current_player, kana) {
                fill_entry_preview(&mem, &mut g, have_base, &base_stats, &other_boosts, a_ability_table, &s);
                s.entries.push(g);
            }
        }
        if s.alt_mode != 0 {
            let mut g = EquipmentGear {
                slot_id: 0xffff,
                entry_flags: ENTRY_VALID | ENTRY_UNEQUIP | ENTRY_IS_ARMOR,
                owner_chr: s.current_player,
                ..EquipmentGear::default()
            };
            if have_base {
                let empty = AbilityBoosts::default();
                let (hp, mp, st) = compute_preview_stats(&base_stats, &other_boosts, &empty);
                g.preview_max_hp = hp;
                g.preview_max_mp = mp;
                g.preview_stats = st;
            }
            s.entries.push(g);
        }
        s.list_count = s.entries.len() as u16;
    }

    // Input readiness & member switchability.
    let help_ratio2 = mem.read::<u32>(MENU_HELP_RATIO2);
    if (s.flags & FLAG_DIALOG_OPEN) != 0 {
        if yn_input_ready {
            s.flags |= FLAG_INPUT_READY;
        }
    } else if list_open {
        if list_input_ready {
            s.flags |= FLAG_INPUT_READY;
        }
    } else if s.ctrl_state == CTRL_SLOT_SELECT {
        s.flags |= FLAG_INPUT_READY;
        if s.player_count > 1 && help_ratio2 != 0 {
            s.flags |= FLAG_CAN_SWITCH_MEMBER;
        }
    }

    s
}

fn fill_entry_preview<S: Source>(
    mem: &Overlay<'_, S>,
    g: &mut EquipmentGear,
    have_base: bool,
    base_stats: &[i32; 10],
    other_boosts: &AbilityBoosts,
    a_ability_table: u32,
    state: &EquipmentState,
) {
    if !have_base {
        return;
    }
    if (g.entry_flags & ENTRY_EQUIPPED_BY_CURRENT) != 0 {
        g.preview_max_hp = state.max_hp;
        g.preview_max_mp = state.max_mp;
        g.preview_stats = state.stats;
        return;
    }
    let mut cand = AbilityBoosts::default();
    accumulate_abilities(mem, a_ability_table, &g.abilities, &mut cand);
    let (hp, mp, st) = compute_preview_stats(base_stats, other_boosts, &cand);
    g.preview_max_hp = hp;
    g.preview_max_mp = mp;
    g.preview_stats = st;
}

fn write_gear(out: &mut Vec<u8>, g: &EquipmentGear) {
    out.extend(g.slot_id.to_le_bytes());
    out.push(g.entry_flags);
    out.push(g.equip_flags);
    out.extend(g.gear_name_rec.to_le_bytes());
    out.push(g.owner_chr);
    out.push(g.equipped_by);
    out.push(g.formula);
    out.push(g.power);
    out.push(g.crit);
    out.push(g.slots);
    for a in g.abilities {
        out.extend(a.to_le_bytes());
    }
    out.extend(0u16.to_le_bytes()); // reserved
    out.extend(g.preview_max_hp.to_le_bytes());
    out.extend(g.preview_max_mp.to_le_bytes());
    out.extend(g.preview_stats);
}

fn write_bytes(out: &mut Vec<u8>, bytes: &[u8]) {
    let n = bytes.len().min(u16::MAX as usize);
    out.extend((n as u16).to_le_bytes());
    out.extend_from_slice(&bytes[..n]);
}

/// Encodes `s` into the `"FXEQ"` v1 wire format.
#[must_use]
pub fn encode(s: &EquipmentState) -> Vec<u8> {
    let entry_count = s.entries.len().min(MAX_ENTRIES);
    let cap = HEADER_BYTES
        + 2 * GEAR_BYTES
        + 8
        + s.help.len()
        + s.dialog_text.len()
        + s.dialog_yes.len()
        + s.dialog_no.len()
        + entry_count * GEAR_BYTES;
    let mut b = Vec::with_capacity(cap);

    // Header (72 bytes)
    b.extend(MAGIC);
    b.extend(VERSION.to_le_bytes());
    b.extend(s.flags.to_le_bytes());
    b.extend(s.update.to_le_bytes());
    b.extend(s.ctrl_state.to_le_bytes());
    b.push(s.current_player);
    b.push(s.player_pos);
    b.push(s.player_count);
    b.push(s.alt_mode);
    b.extend(s.list_cursor.to_le_bytes());
    b.extend(s.list_first.to_le_bytes());
    b.extend(s.list_visible.to_le_bytes());
    b.extend(s.list_count.to_le_bytes());
    b.extend(s.dialog_cursor.to_le_bytes());
    b.extend(s.equip_used.to_le_bytes());
    b.extend(s.equip_max.to_le_bytes());
    b.extend(s.weapon_count.to_le_bytes());
    b.extend(s.armour_count.to_le_bytes());
    b.extend((entry_count as u16).to_le_bytes());
    b.extend(s.players);
    b.extend(s.hp.to_le_bytes());
    b.extend(s.max_hp.to_le_bytes());
    b.extend(s.mp.to_le_bytes());
    b.extend(s.max_mp.to_le_bytes());
    b.extend(s.stats);
    debug_assert_eq!(b.len(), HEADER_BYTES);

    // Worn weapon & armour (80 bytes)
    write_gear(&mut b, &s.worn_weapon);
    write_gear(&mut b, &s.worn_armour);
    debug_assert_eq!(b.len(), HEADER_BYTES + 2 * GEAR_BYTES);

    // Variable text blobs
    write_bytes(&mut b, &s.help);
    write_bytes(&mut b, &s.dialog_text);
    write_bytes(&mut b, &s.dialog_yes);
    write_bytes(&mut b, &s.dialog_no);

    // Entries
    for e in s.entries.iter().take(entry_count) {
        write_gear(&mut b, e);
    }
    b
}

/// Fast-path flag: false while Equipment is closed so the observer and ABI stay lock-free.
static EQUIPMENT_OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<EquipmentState> {
    static STATE: OnceLock<Mutex<EquipmentState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears cached Equipment state on game stop.
pub fn reset() {
    EQUIPMENT_OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = EquipmentState::default();
}

/// Whether Equipment was open on the newest game update.
#[must_use]
pub fn is_open() -> bool {
    EQUIPMENT_OPEN.load(Ordering::Acquire)
}

/// The newest update's Equipment state.
#[must_use]
pub fn state() -> EquipmentState {
    newest().lock().unwrap_or_else(PoisonError::into_inner).clone()
}

fn read_u32_arena(arena: &Arena, addr: u32) -> u32 {
    if !arena.is_mapped(addr, 4) {
        return 0;
    }
    let mut buf = [0u8; 4];
    arena.read_bytes(addr, &mut buf);
    u32::from_le_bytes(buf)
}

/// Installs the update-boundary observer (call before `snapshots::observe`).
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else {
            return;
        };
        let mask = read_u32_arena(&arena, MENU_MAIN_MASK);
        if (mask & EQUIP_MENU_BIT) == 0 {
            if EQUIPMENT_OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) = EquipmentState {
                    update: snap.update,
                    ..EquipmentState::default()
                };
            }
            return;
        }
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read(&arena, snap.update, snap.world.language)
        }))
        .unwrap_or_else(|_| EquipmentState {
            update: snap.update,
            ..EquipmentState::default()
        });
        EQUIPMENT_OPEN.store((s.flags & FLAG_OPEN) != 0, Ordering::Release);
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;
    use ffx_battle::save_param::bridge::{ms_equip_save_weapon, ms_set_save_param};

    const TEST_EQUIPMENT_ADDR: u32 = 0x0113_0f2c;
    const TEST_A_ABILITY_ADDR: u32 = 0x0112_a944;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    impl Fake {
        fn put(&self, at: u32, bytes: &[u8]) {
            let mut m = self.0.borrow_mut();
            for (i, b) in (0u32..).zip(bytes) {
                m.insert(at + i, *b);
            }
        }
        fn u8(&self, at: u32, v: u8) {
            self.put(at, &[v]);
        }
        fn u16(&self, at: u32, v: u16) {
            self.put(at, &v.to_le_bytes());
        }
        fn i16(&self, at: u32, v: i16) {
            self.put(at, &v.to_le_bytes());
        }
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn i32(&self, at: u32, v: i32) {
            self.put(at, &v.to_le_bytes());
        }
        fn excel(&self, table_addr: u32, first_id: u16, records: &[&[u8]], stride: u16) {
            self.i16(table_addr, 1);
            self.u16(table_addr + 8, first_id);
            self.u16(table_addr + 10, first_id + (records.len() as u16) - 1);
            self.u16(table_addr + 12, stride);
            self.u16(table_addr + 14, 0);
            self.u32(table_addr + 16, 0x20);
            for (i, rec) in records.iter().enumerate() {
                self.put(table_addr + 0x20 + (i as u32) * u32::from(stride), rec);
            }
        }
        #[allow(clippy::too_many_arguments)]
        fn put_gear(
            &self,
            slot: u32,
            name: u16,
            flags: u8,
            chr: u8,
            armor: u8,
            equipped_by: u8,
            formula: u8,
            power: u8,
            crit: u8,
            slots: u8,
            abilities: [u16; 4],
        ) {
            let base = TEST_EQUIPMENT_ADDR + slot * 22;
            let mut r = [0u8; 22];
            r[0..2].copy_from_slice(&name.to_le_bytes());
            r[2] = 1; // in_use
            r[3] = flags;
            r[4] = chr;
            r[5] = armor;
            r[6] = equipped_by;
            r[8] = formula;
            r[9] = power;
            r[0xa] = crit;
            r[0xb] = slots;
            for (i, a) in abilities.iter().enumerate() {
                r[0xe + 2 * i..0x10 + 2 * i].copy_from_slice(&a.to_le_bytes());
            }
            self.put(base, &r);
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            let mut all = true;
            for (i, b) in out.iter_mut().enumerate() {
                if let Some(&v) = m.get(&addr.wrapping_add(i as u32)) {
                    *b = v;
                } else {
                    *b = 0;
                    all = false;
                }
            }
            all
        }
    }

    #[test]
    fn closed_equipment_reads_empty_and_encodes_header() {
        let f = Fake::default();
        let s = read(&f, 77, 1);
        assert_eq!(s.flags, 0);
        assert_eq!(s.current_player, 0xff);
        let bytes = encode(&s);
        assert_eq!(&bytes[0..4], b"FXEQ");
        assert_eq!(u16::from_le_bytes([bytes[4], bytes[5]]), VERSION);
        assert_eq!(u32::from_le_bytes([bytes[8], bytes[9], bytes[10], bytes[11]]), 77);
    }

    #[test]
    fn reads_open_list_unequip_row_and_matches_ms_set_save_param() {
        let f = Fake::default();
        f.u32(MENU_MAIN_MASK, EQUIP_MENU_BIT);
        f.u32(MENU_SLOT_EQUIP, 0x0040_0000);
        f.u32(0x0040_001c, CTRL_LIST_ACTIVE);
        f.i32(MENU_PLAYER_LIST_MAX, 3);
        f.put(MENU_PLAYERS, &[0, 1, 4]); // Tidus, Yuna, Wakka
        f.u32(MENU_CURRENT_PLAYER_POS, 0); // Tidus
        f.u32(MENU_EQUIP_ALT_MODE, 1); // Armour
        f.u32(MENU_EQUIP_LIST_OPEN, 1);
        f.u32(EQUIP_WINDOW, 0x0040_1000);
        f.u32(0x0040_1028, 2); // input ready
        f.u16(0x0040_1030, 3); // 3 rows (2 armours + unequip)
        f.i16(0x0040_1032, 0); // first
        f.i16(0x0040_1034, 0); // target_first
        f.u16(0x0040_103a, 5); // visible
        f.i16(0x0040_1048, 1); // cursor on row 1

        // Build a_ability table with two auto-abilities:
        // id 0x8001 (idx 1): HP +20% (bit 8 in +0x56, pct 20 at +0x55)
        // id 0x8002 (idx 2): Strength +10% (bit 0 in +0x56, pct 10 at +0x55) + Break HP Limit (0x200 at +0x64)
        let ab0 = [0u8; 108];
        let mut ab1 = [0u8; 108];
        ab1[0x55] = 20;
        ab1[0x56..0x58].copy_from_slice(&(1u16 << 8).to_le_bytes());
        let mut ab2 = [0u8; 108];
        ab2[0x55] = 10;
        ab2[0x56..0x58].copy_from_slice(&(1u16 << 0).to_le_bytes());
        ab2[0x64..0x66].copy_from_slice(&0x0200u16.to_le_bytes());
        let ab_table = 0x0050_0000;
        f.excel(ab_table, 0, &[&ab0, &ab1, &ab2], 108);
        f.u32(TEST_A_ABILITY_ADDR, ab_table);

        // Tidus base ply_save (chr 0): base HP 1000, MP 100, stats [20, 15, 10, 10, 18, 17, 12, 11]
        let p = PLY_SAVE;
        f.i32(p + 0x04, 1000);
        f.i32(p + 0x08, 100);
        f.put(p + 0x0c, &[20, 15, 10, 10, 18, 17, 12, 11]);
        f.i32(p + 0x1c, 1200);
        f.i32(p + 0x20, 100);
        f.i32(p + 0x24, 1200); // currently wearing armour 1 (HP +20%)
        f.i32(p + 0x28, 100);
        f.u8(p + 0x2c, 0x11);
        f.u8(p + 0x2d, 0); // worn weapon slot 0
        f.u8(p + 0x2e, 1); // worn armour slot 1
        f.put(p + 0x2f, &[20, 15, 10, 10, 18, 17, 12, 11]);

        // Gear slots:
        // slot 0: Tidus celestial weapon (worn), flag 0x04 (TkFindLegendWeapon), power 16, crit 3, 2 slots, no boost
        f.put_gear(0, 10, 0x04, 0, 0, 0, 0x01, 16, 3, 2, [0xff, 0xff, 0xff, 0xff]);
        // slot 1: Tidus armour (worn), HP +20%
        f.put_gear(1, 20, 0x00, 0, 1, 0, 0, 0, 0, 2, [0x8001, 0xff, 0xff, 0xff]);
        // slot 2: Tidus armour (worn by Yuna in synthetic test!), Str +10% + Break HP Limit
        f.put_gear(2, 21, 0x00, 0, 1, 1, 0, 0, 0, 4, [0x8002, 0xff, 0xff, 0xff]);

        // MENU_ITEM_LIST: slot 1, slot 2, unequip (0)
        f.u16(MENU_ITEM_LIST, 0x5001);
        f.u16(MENU_ITEM_LIST + 4, 0x5002);
        f.u32(MENU_ITEM_LIST + 8, 0x0100_0000);

        let s = read(&f, 99, 1);
        assert_ne!(s.flags & FLAG_OPEN, 0);
        assert_ne!(s.flags & FLAG_LIST_OPEN, 0);
        assert_ne!(s.flags & FLAG_INPUT_READY, 0);
        assert_eq!(s.current_player, 0);
        assert_eq!(s.alt_mode, 1);
        assert_eq!(s.list_cursor, 1);
        assert_eq!(s.entries.len(), 3);
        assert_ne!(s.worn_weapon.entry_flags & ENTRY_CELESTIAL, 0);
        assert_ne!(s.entries[0].entry_flags & ENTRY_EQUIPPED_BY_CURRENT, 0);
        assert_ne!(s.entries[1].entry_flags & ENTRY_EQUIPPED_BY_OTHER, 0);
        assert_eq!(s.entries[1].equipped_by, 1);
        assert_ne!(s.entries[2].entry_flags & ENTRY_UNEQUIP, 0);

        // Cross-check entry 1 preview stats directly against ffx-rust's MsEquipSaveWeapon + MsSetSaveParam!
        let mut sim = Overlay::new(&f);
        ms_equip_save_weapon(&mut sim, 0, 1, 0x5002);
        ms_set_save_param(&mut sim, 0);
        assert_eq!(s.entries[1].preview_max_hp, sim.read::<i32>(p + 0x24));
        assert_eq!(s.entries[1].preview_max_mp, sim.read::<i32>(p + 0x28));
        for (k, &stat) in s.entries[1].preview_stats.iter().enumerate() {
            assert_eq!(stat, sim.read::<u8>(p + 0x2f + k as u32));
        }
        assert_eq!(s.entries[1].preview_max_hp, 1000);
        assert_eq!(s.entries[1].preview_stats[0], 22); // 20 + 10% = 22

        // Cross-check unequip row (entry 2) against MsEquipSaveWeapon(0, 1, 0xff) + MsSetSaveParam!
        let mut sim2 = Overlay::new(&f);
        ms_equip_save_weapon(&mut sim2, 0, 1, 0xff);
        ms_set_save_param(&mut sim2, 0);
        assert_eq!(s.entries[2].preview_max_hp, sim2.read::<i32>(p + 0x24));
        assert_eq!(s.entries[2].preview_stats[0], sim2.read::<u8>(p + 0x2f));
        assert_eq!(s.entries[2].preview_max_hp, 1000);
        assert_eq!(s.entries[2].preview_stats[0], 20);
    }

    #[test]
    fn celestial_is_flag_bit_4_only() {
        // TkFindLegendWeapon (0x008c30e0) tests `+3 & 4`. Key weapons (Brotherhood) carry 0x1 or 0x8 and are not
        // celestial, and a formula of 0x11..=0x13 alone is not a mark either.
        let f = Fake::default();
        f.put_gear(3, 30, 0x04, 0, 0, 0xff, 0x11, 16, 3, 4, [0xff; 4]); // celestial (Caladbolg-like)
        f.put_gear(4, 31, 0x01, 0, 0, 0xff, 0x01, 16, 3, 4, [0xff; 4]); // Brotherhood-like key weapon
        f.put_gear(7, 34, 0x08, 0, 0, 0xff, 0x01, 16, 3, 4, [0xff; 4]); // the other key-weapon bit
        f.put_gear(5, 32, 0x00, 0, 0, 0xff, 0x11, 16, 3, 4, [0xff; 4]); // plain weapon with an HP formula
        f.put_gear(6, 33, 0x04, 0, 1, 0xff, 0x00, 0, 0, 4, [0xff; 4]); // armour never counts
        let mut mem = Overlay::new(&f);
        let celestial = |mem: &mut Overlay<'_, Fake>, slot: u16| {
            read_gear_record(mem, 0x5000 | slot, 0, 0).map(|g| g.entry_flags & ENTRY_CELESTIAL != 0)
        };
        assert_eq!(celestial(&mut mem, 3), Some(true));
        assert_eq!(celestial(&mut mem, 4), Some(false));
        assert_eq!(celestial(&mut mem, 5), Some(false));
        assert_eq!(celestial(&mut mem, 6), Some(false));
        assert_eq!(celestial(&mut mem, 7), Some(false));
    }
}
