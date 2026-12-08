// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B151, items-page).

//! Read-only reader for FFX's Triangle › Items page (MainMask bit `0x8`, slot 3,
//! `TkMenuCtrlItem` `0x008c5450`).
//!
//! Runs as an update-boundary observer on the game's main thread. While the
//! Items bit is clear in `g_TkMenuMainActiveMask`, it stays lock-free and
//! allocates nothing. Never writes to guest memory.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::save::bridge::ms_get_save_weapon;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;

use crate::battle::{Overlay, Source};

/// `g_TkMenuMainActiveMask`: bit `0x8` is slot 3 (Items page).
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const ITEMS_MENU_BIT: u32 = 1 << 3;
const WORLD_MAP_BIT: u32 = 1 << 0x17;
/// `g_TkMenuSlots` (`0x01840888`, 25 `u32` pointers): slot 3 is `TkMenuCtrlItem`.
const MENU_SLOT_ITEMS: u32 = 0x0184_0888 + 3 * 4;
/// `g_TkMenuHelpMessage` (`0x01841c00`): pointer to the current help string.
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;
/// `g_TkMenuMainIgnoreJoinFlag` (`0x01840870`).
const MENU_MAIN_IGNORE_JOIN: u32 = 0x0184_0870;
/// Party / aeon lists (`g_TkMenuPlayers`, `g_TkMenuSummons`).
const MENU_PLAYERS: u32 = 0x0184_1c14;
const MENU_PLAYER_LIST_MAX: u32 = 0x0184_1c1c;
const MENU_PLAYER_LIST_MAX2: u32 = 0x0184_1c20;
const MENU_SUMMONS: u32 = 0x0184_1c38;
const MENU_SUMMON_LIST_MAX: u32 = 0x0184_1c50;
/// `g_SaveData` menu flags (`+3` bit = kana) and `ply_save` array.
const SAVE_MENU: u32 = 0x0113_079c;
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const MAX_PLY_SAVE: u8 = 18;

/// Items page globals (`upstream/ffx-rust/crates/ffx-menu/src/item.rs` and `tk.rs`).
const MENU_ITEM_LIST: u32 = 0x0159_7770;
const MENU_IMPORTANT_LIST: u32 = 0x0159_6f70;
const MENU_ITEM_GEAR_WINDOW: u32 = 0x0186_a37c;
const MENU_IMPORTANT_COUNTER: u32 = 0x0186_a380;
const MENU_ITEM_LIST_COUNT: u32 = 0x0186_a384;
const MENU_ABILITY_SINGLE: u32 = 0x0186_a391;
const MENU_ITEM_USE_KIND: u32 = 0x0186_a392;
const MENU_ITEM_WINDOW: u32 = 0x0186_a394;
const MENU_ITEM_WINDOW2: u32 = 0x0186_a398;
const MENU_ITEM_TARGET_WINDOW: u32 = 0x0186_a39c;
const MENU_ITEM_NAME_WINDOW: u32 = 0x0186_a3a0;
const MENU_ITEM_TARGET_MASK: u32 = 0x0186_a3a4;
const MENU_ITEM_COMMAND: u32 = 0x0186_a3a8;
const SUB_CMD_WINDOW2: u32 = 0x023c_c124;
const SUB_CMD_WINDOW: u32 = 0x023c_c128;

/// Wire constants (`native/include/ffx_unity_items.h`).
pub const MAGIC: [u8; 4] = *b"FXIT";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 64;
pub const TARGET_BYTES: usize = 20;
pub const ITEM_ENTRY_BYTES: usize = 4;
pub const GEAR_ENTRY_BYTES: usize = 20;
pub const MAX_ITEMS: usize = 128;
pub const MAX_KEY_ITEMS: usize = 128;
pub const MAX_GEAR: usize = 200;
pub const MAX_TARGETS: usize = 10;
const MAX_TEXT_BYTES: u32 = 256;

/// Header flags (`ffx_unity_items.h`).
pub const FLAG_OPEN: u16 = 0x0001;
pub const FLAG_INPUT_READY: u16 = 0x0002;
pub const FLAG_LIST_SCROLLING: u16 = 0x0004;
pub const FLAG_SORT_OPEN: u16 = 0x0008;
pub const FLAG_SORT_IS_GEAR: u16 = 0x0010;
pub const FLAG_TARGET_OPEN: u16 = 0x0020;
pub const FLAG_TARGET_AEONS: u16 = 0x0040;
pub const FLAG_TARGET_SINGLE: u16 = 0x0080;
pub const FLAG_KEY_ITEMS_ENABLED: u16 = 0x0100;
pub const FLAG_SUB_MENU_OPEN: u16 = 0x0200;

/// Focus identifiers (`ffx_unity_items.h`).
pub const FOCUS_TRANSITION: u8 = 0;
pub const FOCUS_BAR: u8 = 1;
pub const FOCUS_ITEM_LIST_USE: u8 = 2;
pub const FOCUS_SORT_MENU: u8 = 3;
pub const FOCUS_ITEM_LIST_SORT: u8 = 4;
pub const FOCUS_GEAR_LIST_SORT: u8 = 5;
pub const FOCUS_KEY_ITEMS: u8 = 6;
pub const FOCUS_TARGET_SELECT: u8 = 7;
pub const FOCUS_SUB_MENU: u8 = 8;

/// List view identifiers (`ffx_unity_items.h`).
pub const LIST_VIEW_ITEMS: u8 = 0;
pub const LIST_VIEW_GEAR: u8 = 1;
pub const LIST_VIEW_KEY_ITEMS: u8 = 2;

/// Gear entry flags.
pub const GEAR_OCCUPIED: u8 = 0x01;
pub const GEAR_ARMOR: u8 = 0x02;
pub const GEAR_EQUIPPED: u8 = 0x04;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct TargetRow {
    pub chr_id: u8,
    pub member_flags: u8,
    pub hp: u32,
    pub max_hp: u32,
    pub mp: u32,
    pub max_mp: u32,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct ItemEntry {
    pub id: u16,
    pub count: u8,
    pub usable: u8,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct GearEntry {
    pub slot_id: u16,
    pub flags: u8,
    pub owner_chr: u8,
    pub gear_name_rec: u32,
    pub equipped_by: u8,
    pub slots: u8,
    pub power: u8,
    pub crit: u8,
    pub abilities: [u16; 4],
}

impl Default for GearEntry {
    fn default() -> Self {
        Self {
            slot_id: 0,
            flags: 0,
            owner_chr: 0xff,
            gear_name_rec: 0,
            equipped_by: 0xff,
            slots: 0,
            power: 0,
            crit: 0,
            abilities: [0xff; 4],
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ItemsState {
    pub update: u32,
    pub flags: u16,
    pub focus: u8,
    pub list_view: u8,
    pub ctrl_state: u32,
    pub bar_count: u8,
    pub bar_cursor: i8,
    pub sort_count: u8,
    pub sort_cursor: i8,
    pub list_total: u16,
    pub list_rows: u16,
    pub list_top: i16,
    pub list_visible_rows: u16,
    pub list_cursor: i16,
    pub list_picked: i16,
    pub list_columns: u8,
    pub pick_count: u8,
    pub target_cursor: i8,
    pub target_mask: u16,
    pub target_item_id: u16,
    pub target_use_kind: u8,
    pub key_item_counter: u16,
    pub main_mask: u32,
    pub targets: Vec<TargetRow>,
    pub items: Vec<ItemEntry>,
    pub gear: Vec<GearEntry>,
    pub bar_labels: [Vec<u8>; 4],
    pub sort_labels: [Vec<u8>; 2],
    pub help: Vec<u8>,
}

impl Default for ItemsState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            focus: FOCUS_TRANSITION,
            list_view: LIST_VIEW_ITEMS,
            ctrl_state: 0,
            bar_count: 0,
            bar_cursor: -1,
            sort_count: 0,
            sort_cursor: -1,
            list_total: 0,
            list_rows: 0,
            list_top: 0,
            list_visible_rows: 10,
            list_cursor: -1,
            list_picked: -1,
            list_columns: 2,
            pick_count: 0,
            target_cursor: -1,
            target_mask: 0,
            target_item_id: 0,
            target_use_kind: 0,
            key_item_counter: 0,
            main_mask: 0,
            targets: Vec::new(),
            items: Vec::new(),
            gear: Vec::new(),
            bar_labels: [Vec::new(), Vec::new(), Vec::new(), Vec::new()],
            sort_labels: [Vec::new(), Vec::new()],
            help: Vec::new(),
        }
    }
}

struct SourceReader<'a, S: Source>(&'a S);

impl<S: Source> ffx_state::Reader for SourceReader<'_, S> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) -> bool {
        self.0.read(addr, out)
    }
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
    let max = MAX_TEXT_BYTES as usize;
    let mut i = 0usize;
    while i < max {
        let len = ffx_system::msg::skip_code(|j| {
            let at = i + (j as usize);
            if at < max {
                mem.read::<u8>(addr.wrapping_add(at as u32))
            } else {
                0
            }
        }) as usize;
        if len == 0 || i + len > max {
            break;
        }
        for k in 0..len {
            out.push(mem.read::<u8>(addr.wrapping_add((i + k) as u32)));
        }
        i += len;
    }
    out
}

fn pack_gear_name(name: u16, character: u8, kana: u8) -> u32 {
    u32::from(name) | (u32::from(character) << 16) | (u32::from(kana) << 24) | (1 << 31)
}

fn sub_cmd_input_ready<S: Source>(mem: &Overlay<'_, S>, w: u32) -> bool {
    if w == 0 {
        return false;
    }
    let state = mem.read::<u32>(w.wrapping_add(0x28));
    let fade = mem.read::<u16>(w.wrapping_add(0x46));
    let answer = mem.read::<i8>(w.wrapping_add(0x45));
    state == 5 && fade == 0x1000 && answer == 0
}

fn read_two_col_window<S: Source>(
    mem: &Overlay<'_, S>,
    w: u32,
    is_manual_sort: bool,
    is_active: bool,
    s: &mut ItemsState,
) {
    if w == 0 {
        return;
    }
    let w_state = mem.read::<u32>(w.wrapping_add(0x28));
    let answer = mem.read::<i8>(w.wrapping_add(0x45));
    let total = mem.read::<u32>(w.wrapping_add(0x94));
    let rows = mem.read::<u16>(w.wrapping_add(0x30));
    let top = mem.read::<i16>(w.wrapping_add(0x32));
    let target_top = mem.read::<i16>(w.wrapping_add(0x34));
    let vis = mem.read::<u16>(w.wrapping_add(0x3a));
    let scroll_timer = mem.read::<u16>(w.wrapping_add(0x46));

    s.list_columns = 2;
    s.list_rows = rows;
    s.list_top = top;
    s.list_visible_rows = if vis == 0 { 10 } else { vis };
    s.pick_count = if answer < 0 { 0 } else { answer.min(2) as u8 };

    let scrolling = matches!(w_state, 9..=16) || scroll_timer != 0 || top != target_top;
    if scrolling {
        s.flags |= FLAG_LIST_SCROLLING;
    }

    if is_active {
        if w_state == 2 && answer >= 0 && !scrolling {
            s.flags |= FLAG_INPUT_READY;
        }
        let cursor_row = i32::from(mem.read::<i16>(w.wrapping_add(0x48)));
        if is_manual_sort && answer == 1 {
            let pick_col = mem.read::<u32>(w.wrapping_add(0x58)).min(1) as i32;
            let pick_row = i32::from(mem.read::<i16>(w.wrapping_add(0x2c)));
            let cur_col = mem.read::<u32>(w.wrapping_add(0x5c)).min(1) as i32;
            s.list_picked = (pick_row * 2 + pick_col).clamp(-1, i32::from(i16::MAX)) as i16;
            s.list_cursor = (cursor_row * 2 + cur_col).clamp(-1, i32::from(i16::MAX)) as i16;
        } else {
            let cur_col = mem.read::<u32>(w.wrapping_add(0x58)).min(1) as i32;
            s.list_cursor = (cursor_row * 2 + cur_col).clamp(-1, i32::from(i16::MAX)) as i16;
        }
    }

    s.list_total = total.min(u32::from(u16::MAX)) as u16;
}

/// Reads the Items page's full state from guest memory (read-only).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn read<S: Source>(source: &S, update: u32, language: u8) -> ItemsState {
    let mut mem = Overlay::new(source);
    let mut s = ItemsState {
        update,
        ..ItemsState::default()
    };

    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    if (mask & ITEMS_MENU_BIT) == 0 {
        return s;
    }
    let ctrl_ptr = mem.read::<u32>(MENU_SLOT_ITEMS);
    if ctrl_ptr == 0 {
        return s;
    }

    s.flags |= FLAG_OPEN;
    s.main_mask = mask;
    s.ctrl_state = mem.read::<u32>(ctrl_ptr.wrapping_add(0x1c));

    let key_counter = mem.read::<u32>(MENU_IMPORTANT_COUNTER).min(MAX_KEY_ITEMS as u32) as u16;
    s.key_item_counter = key_counter;
    if key_counter > 0 {
        s.flags |= FLAG_KEY_ITEMS_ENABLED;
    }

    // Top bar (g_TkMenuSubCmdWindow).
    let bar_w = mem.read::<u32>(SUB_CMD_WINDOW);
    if bar_w != 0 {
        let count = usize::from(mem.read::<u16>(bar_w.wrapping_add(0x30))).min(4);
        s.bar_count = count as u8;
        s.bar_cursor = mem.read::<i16>(bar_w.wrapping_add(0x48)).clamp(-1, 3) as i8;
        for (k, slot) in s.bar_labels.iter_mut().enumerate().take(count) {
            let ptr = mem.read::<u32>(bar_w.wrapping_add(0x58 + (k as u32) * 12));
            *slot = read_plain_text(&mem, ptr);
        }
    }

    // Sort sub-menu (g_TkMenuSubCmdWindow2).
    let sort_w = mem.read::<u32>(SUB_CMD_WINDOW2);
    let sort_is_gear = matches!(s.ctrl_state, 30..=43);
    let sort_open = sort_w != 0 && matches!(s.ctrl_state, 21..=29 | 30..=34 | 37..=43);
    if sort_open {
        s.flags |= FLAG_SORT_OPEN;
        if sort_is_gear {
            s.flags |= FLAG_SORT_IS_GEAR;
        }
        let count = usize::from(mem.read::<u16>(sort_w.wrapping_add(0x30))).min(2);
        s.sort_count = count as u8;
        s.sort_cursor = mem.read::<i16>(sort_w.wrapping_add(0x48)).clamp(-1, 1) as i8;
        for (k, slot) in s.sort_labels.iter_mut().enumerate().take(count) {
            let ptr = mem.read::<u32>(sort_w.wrapping_add(0x58 + (k as u32) * 12));
            *slot = read_plain_text(&mem, ptr);
        }
    }

    // Target select window (g_TkMenuItemTargetWindow).
    let target_w = mem.read::<u32>(MENU_ITEM_TARGET_WINDOW);
    let target_open = target_w != 0 && matches!(s.ctrl_state, 11..=15 | 17..=18);
    if target_open {
        s.flags |= FLAG_TARGET_OPEN;
        let aeons = mem.read::<u32>(target_w.wrapping_add(0x58)) != 0;
        if aeons {
            s.flags |= FLAG_TARGET_AEONS;
        }
        if mem.read::<u8>(MENU_ABILITY_SINGLE) != 0 {
            s.flags |= FLAG_TARGET_SINGLE;
        }
        s.target_mask = mem.read::<u16>(MENU_ITEM_TARGET_MASK);
        s.target_item_id = mem.read::<u16>(MENU_ITEM_COMMAND);
        s.target_use_kind = mem.read::<u8>(MENU_ITEM_USE_KIND);
        s.target_cursor = mem.read::<i16>(target_w.wrapping_add(0x48)).clamp(-1, (MAX_TARGETS as i16) - 1) as i8;

        let count = if aeons {
            mem.read::<u32>(MENU_SUMMON_LIST_MAX)
        } else if mem.read::<u32>(MENU_MAIN_IGNORE_JOIN) != 0 {
            mem.read::<u32>(MENU_PLAYER_LIST_MAX2)
        } else {
            mem.read::<u32>(MENU_PLAYER_LIST_MAX)
        }
        .min(MAX_TARGETS as u32) as usize;

        let list_base = if aeons { MENU_SUMMONS } else { MENU_PLAYERS };
        s.targets.reserve(count);
        for i in 0..count {
            let chr = mem.read::<u8>(list_base.wrapping_add(i as u32));
            let mut row = TargetRow {
                chr_id: chr,
                ..TargetRow::default()
            };
            if chr < MAX_PLY_SAVE {
                let ply = PLY_SAVE.wrapping_add(u32::from(chr).wrapping_mul(PLY_SAVE_SIZE));
                row.hp = mem.read::<u32>(ply.wrapping_add(0x1c));
                row.mp = mem.read::<u32>(ply.wrapping_add(0x20));
                row.max_hp = mem.read::<u32>(ply.wrapping_add(0x24));
                row.max_mp = mem.read::<u32>(ply.wrapping_add(0x28));
                row.member_flags = mem.read::<u8>(ply.wrapping_add(0x2c));
            }
            s.targets.push(row);
        }
    }

    // World map (slot 0x17) or aeon name entry sub-menu.
    let name_w = mem.read::<u32>(MENU_ITEM_NAME_WINDOW);
    let sub_menu = matches!(s.ctrl_state, 7 | 8 | 17 | 18)
        || (mask & WORLD_MAP_BIT) != 0
        || (matches!(s.ctrl_state, 17 | 18) && name_w != 0);
    if sub_menu {
        s.flags |= FLAG_SUB_MENU_OPEN;
    }

    // Determine focus from TkMenuCtrlItem state machine.
    s.focus = match s.ctrl_state {
        53 => FOCUS_BAR,
        6 => FOCUS_ITEM_LIST_USE,
        25 | 34 => FOCUS_SORT_MENU,
        27 => FOCUS_ITEM_LIST_SORT,
        39 => FOCUS_GEAR_LIST_SORT,
        47 => FOCUS_KEY_ITEMS,
        13 => FOCUS_TARGET_SELECT,
        7 | 8 | 17 | 18 => FOCUS_SUB_MENU,
        _ => FOCUS_TRANSITION,
    };

    // Focus-specific input readiness for non-list focuses.
    match s.focus {
        FOCUS_BAR => {
            if sub_cmd_input_ready(&mem, bar_w) {
                s.flags |= FLAG_INPUT_READY;
            }
        }
        FOCUS_SORT_MENU => {
            if sub_cmd_input_ready(&mem, sort_w) {
                s.flags |= FLAG_INPUT_READY;
            }
        }
        FOCUS_TARGET_SELECT if target_w != 0 => {
            let t_state = mem.read::<u32>(target_w.wrapping_add(0x28));
            let t_ans = mem.read::<i8>(target_w.wrapping_add(0x45));
            if t_state == 5 && t_ans == 0 {
                s.flags |= FLAG_INPUT_READY;
            }
        }
        _ => {}
    }

    // Determine which list window is displayed beneath the bar.
    let item_w = mem.read::<u32>(MENU_ITEM_WINDOW);
    let key_w = mem.read::<u32>(MENU_ITEM_WINDOW2);
    let gear_w = mem.read::<u32>(MENU_ITEM_GEAR_WINDOW);

    s.list_view = if s.focus == FOCUS_KEY_ITEMS || (key_w != 0 && item_w == 0 && gear_w == 0) {
        LIST_VIEW_KEY_ITEMS
    } else if s.focus == FOCUS_GEAR_LIST_SORT || sort_is_gear || (gear_w != 0 && item_w == 0 && key_w == 0) {
        LIST_VIEW_GEAR
    } else {
        LIST_VIEW_ITEMS
    };

    match s.list_view {
        LIST_VIEW_ITEMS => {
            let active = matches!(s.focus, FOCUS_ITEM_LIST_USE | FOCUS_ITEM_LIST_SORT);
            read_two_col_window(&mem, item_w, s.focus == FOCUS_ITEM_LIST_SORT, active, &mut s);
            let total = if item_w != 0 {
                usize::from(s.list_total)
            } else {
                mem.read::<u32>(MENU_ITEM_LIST_COUNT) as usize
            }
            .min(MAX_ITEMS);
            s.list_total = total as u16;
            s.items.reserve(total);
            for i in 0..total {
                let at = MENU_ITEM_LIST.wrapping_add((i as u32) * 4);
                let id = mem.read::<u16>(at);
                let count = mem.read::<u8>(at.wrapping_add(2));
                let usable = mem.read::<u8>(at.wrapping_add(3));
                s.items.push(ItemEntry { id, count, usable });
            }
        }
        LIST_VIEW_KEY_ITEMS => {
            let active = s.focus == FOCUS_KEY_ITEMS;
            read_two_col_window(&mem, key_w, false, active, &mut s);
            let total = if key_w != 0 {
                usize::from(s.list_total)
            } else {
                usize::from(key_counter)
            }
            .min(MAX_KEY_ITEMS);
            s.list_total = total as u16;
            s.items.reserve(total);
            for i in 0..total {
                let id = mem.read::<u16>(MENU_IMPORTANT_LIST.wrapping_add((i as u32) * 2));
                let owned = u8::from(id != 0);
                s.items.push(ItemEntry {
                    id,
                    count: owned,
                    usable: owned,
                });
            }
        }
        LIST_VIEW_GEAR => {
            s.list_columns = 1;
            let kana = ((mem.read::<u32>(SAVE_MENU) >> 3) & 1) as u8;
            if gear_w != 0 {
                let w_state = mem.read::<u32>(gear_w.wrapping_add(0x28));
                let answer = mem.read::<i8>(gear_w.wrapping_add(0x45));
                let rows = mem.read::<u16>(gear_w.wrapping_add(0x30));
                let top = mem.read::<i16>(gear_w.wrapping_add(0x32));
                let target_top = mem.read::<i16>(gear_w.wrapping_add(0x34));
                let vis = mem.read::<u16>(gear_w.wrapping_add(0x3a));
                let scroll_timer = mem.read::<u16>(gear_w.wrapping_add(0x46));

                s.list_rows = rows;
                s.list_top = top;
                s.list_visible_rows = if vis == 0 { 9 } else { vis };
                s.pick_count = if answer < 0 { 0 } else { answer.min(2) as u8 };

                let scrolling = matches!(w_state, 7..=14) || scroll_timer != 0 || top != target_top;
                if scrolling {
                    s.flags |= FLAG_LIST_SCROLLING;
                }
                if s.focus == FOCUS_GEAR_LIST_SORT {
                    if w_state == 2 && answer >= 0 && !scrolling {
                        s.flags |= FLAG_INPUT_READY;
                    }
                    s.list_cursor = mem.read::<i16>(gear_w.wrapping_add(0x48));
                    if answer == 1 {
                        s.list_picked = mem.read::<i16>(gear_w.wrapping_add(0x2c));
                    }
                }
                let total = usize::from(rows).min(MAX_GEAR);
                s.list_total = total as u16;
                s.gear.reserve(total);
                for i in 0..total {
                    let at = MENU_ITEM_LIST.wrapping_add((i as u32) * 4);
                    let slot_id = mem.read::<u16>(at);
                    let occupied = mem.read::<u8>(at.wrapping_add(2)) != 0;
                    let mut entry = GearEntry {
                        slot_id,
                        ..GearEntry::default()
                    };
                    if occupied && slot_id != 0 {
                        let ptr = ms_get_save_weapon(&mut mem, u32::from(slot_id), 0);
                        if ptr != 0 {
                            let r = mem.read::<[u8; 22]>(ptr);
                            if r[2] != 0 {
                                entry.flags |= GEAR_OCCUPIED;
                                if r[5] != 0 {
                                    entry.flags |= GEAR_ARMOR;
                                }
                                if r[6] != 0xff {
                                    entry.flags |= GEAR_EQUIPPED;
                                }
                                let name = u16::from_le_bytes([r[0], r[1]]);
                                entry.owner_chr = r[4];
                                entry.gear_name_rec = pack_gear_name(name, r[4], kana);
                                entry.equipped_by = r[6];
                                entry.power = r[9];
                                entry.crit = r[0xa];
                                entry.slots = r[0xb];
                                entry.abilities = [
                                    u16::from_le_bytes([r[0xe], r[0xf]]),
                                    u16::from_le_bytes([r[0x10], r[0x11]]),
                                    u16::from_le_bytes([r[0x12], r[0x13]]),
                                    u16::from_le_bytes([r[0x14], r[0x15]]),
                                ];
                            }
                        }
                    }
                    s.gear.push(entry);
                }
            }
        }
        _ => {}
    }

    let help_ptr = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help_ptr != 0 {
        s.help = read_raw_text(source, help_ptr, language);
    }

    s
}

fn push_bytes(out: &mut Vec<u8>, bytes: &[u8]) {
    let len = bytes.len().min(u16::MAX as usize);
    out.extend_from_slice(&(len as u16).to_le_bytes());
    out.extend_from_slice(&bytes[..len]);
}

/// Encodes `s` into the `"FXIT"` v1 binary record.
#[must_use]
pub fn encode(s: &ItemsState) -> Vec<u8> {
    let target_count = s.targets.len().min(MAX_TARGETS);
    let entry_count = if s.list_view == LIST_VIEW_GEAR {
        s.gear.len().min(MAX_GEAR)
    } else {
        s.items.len().min(MAX_ITEMS)
    };
    let entry_bytes = if s.list_view == LIST_VIEW_GEAR {
        entry_count * GEAR_ENTRY_BYTES
    } else {
        entry_count * ITEM_ENTRY_BYTES
    };
    let mut out = Vec::with_capacity(HEADER_BYTES + target_count * TARGET_BYTES + entry_bytes + 256);

    let mut hdr = [0u8; HEADER_BYTES];
    hdr[0..4].copy_from_slice(&MAGIC);
    hdr[4..6].copy_from_slice(&VERSION.to_le_bytes());
    hdr[6..8].copy_from_slice(&(HEADER_BYTES as u16).to_le_bytes());
    hdr[8..12].copy_from_slice(&s.update.to_le_bytes());
    hdr[12..14].copy_from_slice(&s.flags.to_le_bytes());
    hdr[14] = s.focus;
    hdr[15] = s.list_view;
    hdr[16..20].copy_from_slice(&s.ctrl_state.to_le_bytes());
    hdr[20] = s.bar_count.min(4);
    hdr[21] = s.bar_cursor as u8;
    hdr[22] = s.sort_count.min(2);
    hdr[23] = s.sort_cursor as u8;
    hdr[24..26].copy_from_slice(&(entry_count as u16).to_le_bytes());
    hdr[26..28].copy_from_slice(&s.list_rows.to_le_bytes());
    hdr[28..30].copy_from_slice(&s.list_top.to_le_bytes());
    hdr[30..32].copy_from_slice(&s.list_visible_rows.to_le_bytes());
    hdr[32..34].copy_from_slice(&s.list_cursor.to_le_bytes());
    hdr[34..36].copy_from_slice(&s.list_picked.to_le_bytes());
    hdr[36] = s.list_columns;
    hdr[37] = s.pick_count;
    hdr[38] = target_count as u8;
    hdr[39] = s.target_cursor as u8;
    hdr[40..42].copy_from_slice(&s.target_mask.to_le_bytes());
    hdr[42..44].copy_from_slice(&s.target_item_id.to_le_bytes());
    hdr[44] = s.target_use_kind;
    hdr[46..48].copy_from_slice(&s.key_item_counter.to_le_bytes());
    hdr[48..52].copy_from_slice(&s.main_mask.to_le_bytes());
    out.extend_from_slice(&hdr);

    for t in s.targets.iter().take(target_count) {
        out.push(t.chr_id);
        out.push(t.member_flags);
        out.extend_from_slice(&0u16.to_le_bytes());
        out.extend_from_slice(&t.hp.to_le_bytes());
        out.extend_from_slice(&t.max_hp.to_le_bytes());
        out.extend_from_slice(&t.mp.to_le_bytes());
        out.extend_from_slice(&t.max_mp.to_le_bytes());
    }

    if s.list_view == LIST_VIEW_GEAR {
        for g in s.gear.iter().take(entry_count) {
            out.extend_from_slice(&g.slot_id.to_le_bytes());
            out.push(g.flags);
            out.push(g.owner_chr);
            out.extend_from_slice(&g.gear_name_rec.to_le_bytes());
            out.push(g.equipped_by);
            out.push(g.slots);
            out.push(g.power);
            out.push(g.crit);
            for a in g.abilities {
                out.extend_from_slice(&a.to_le_bytes());
            }
        }
    } else {
        for it in s.items.iter().take(entry_count) {
            out.extend_from_slice(&it.id.to_le_bytes());
            out.push(it.count);
            out.push(it.usable);
        }
    }

    for label in &s.bar_labels {
        push_bytes(&mut out, label);
    }
    for label in &s.sort_labels {
        push_bytes(&mut out, label);
    }
    push_bytes(&mut out, &s.help);
    out
}

/// Fast-path flag: false while Items is closed so the observer and ABI stay lock-free.
static ITEMS_OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<ItemsState> {
    static STATE: OnceLock<Mutex<ItemsState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears cached Items state on game stop.
pub fn reset() {
    ITEMS_OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = ItemsState::default();
}

/// Whether the Items page was open on the newest game update.
#[must_use]
pub fn is_open() -> bool {
    ITEMS_OPEN.load(Ordering::Acquire)
}

/// The newest update's Items page state.
#[must_use]
pub fn state() -> ItemsState {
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

/// Registers the update-boundary observer that reads Items page state only while open.
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        let mask = read_u32_arena(&arena, MENU_MAIN_MASK);
        if (mask & ITEMS_MENU_BIT) == 0 {
            if ITEMS_OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) = ItemsState::default();
            }
            return;
        }
        let s = read(&arena, snap.update, snap.world.language);
        let open = (s.flags & FLAG_OPEN) != 0;
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
        ITEMS_OPEN.store(open, Ordering::Release);
    }));
}

#[cfg(test)]
mod tests {
    use std::collections::BTreeMap;

    use super::*;

    #[derive(Default)]
    struct FakeMem(BTreeMap<u32, u8>);

    impl FakeMem {
        fn put_u8(&mut self, addr: u32, v: u8) {
            self.0.insert(addr, v);
        }
        fn put_u16(&mut self, addr: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.put_u8(addr + i as u32, b);
            }
        }
        fn put_i16(&mut self, addr: u32, v: i16) {
            self.put_u16(addr, v as u16);
        }
        fn put_u32(&mut self, addr: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.put_u8(addr + i as u32, b);
            }
        }
        fn put_bytes(&mut self, addr: u32, data: &[u8]) {
            for (i, &b) in data.iter().enumerate() {
                self.put_u8(addr + i as u32, b);
            }
        }
    }

    impl Source for FakeMem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, slot) in out.iter_mut().enumerate() {
                *slot = self.0.get(&addr.wrapping_add(i as u32)).copied().unwrap_or(0);
            }
            true
        }
    }

    fn seed_open(m: &mut FakeMem, ctrl_state: u32) {
        m.put_u32(MENU_MAIN_MASK, ITEMS_MENU_BIT | 0x2);
        m.put_u32(MENU_SLOT_ITEMS, 0x0040_0000);
        m.put_u32(0x0040_0000 + 0x1c, ctrl_state);
        // Top bar with 4 entries.
        let bar = 0x0041_0000u32;
        m.put_u32(SUB_CMD_WINDOW, bar);
        m.put_u16(bar + 0x30, 4);
        m.put_i16(bar + 0x48, 0);
        m.put_u32(bar + 0x28, 5);
        m.put_u16(bar + 0x46, 0x1000);
        for (k, text) in [[0x50u8, 0x00], [0x51, 0x00], [0x52, 0x00], [0x53, 0x00]]
            .iter()
            .enumerate()
        {
            let p = 0x0042_0000 + (k as u32) * 16;
            m.put_bytes(p, text);
            m.put_u32(bar + 0x58 + (k as u32) * 12, p);
        }
    }

    #[test]
    fn closed_returns_empty_state() {
        let m = FakeMem::default();
        let s = read(&m, 42, 1);
        assert_eq!(s.flags & FLAG_OPEN, 0);
        assert_eq!(s.focus, FOCUS_TRANSITION);
    }

    #[test]
    fn reads_use_list_two_columns_and_encodes() {
        let mut m = FakeMem::default();
        seed_open(&mut m, 6);
        let w = 0x0043_0000u32;
        m.put_u32(MENU_ITEM_WINDOW, w);
        m.put_u32(w + 0x28, 2);
        m.put_u8(w + 0x45, 0);
        m.put_u32(w + 0x94, 4);
        m.put_u16(w + 0x30, 2);
        m.put_i16(w + 0x32, 0);
        m.put_i16(w + 0x34, 0);
        m.put_u16(w + 0x3a, 10);
        m.put_i16(w + 0x48, 1);
        m.put_u32(w + 0x58, 1); // row 1, col 1 => flat slot 3
        // Slot 0: Potion x5 usable; Slot 1: empty; Slot 2: Grenade x2 unusable; Slot 3: Phoenix Down x3 usable
        m.put_u16(MENU_ITEM_LIST, 0x2000);
        m.put_u8(MENU_ITEM_LIST + 2, 5);
        m.put_u8(MENU_ITEM_LIST + 3, 1);
        m.put_u16(MENU_ITEM_LIST + 8, 0x2018);
        m.put_u8(MENU_ITEM_LIST + 10, 2);
        m.put_u8(MENU_ITEM_LIST + 11, 0);
        m.put_u16(MENU_ITEM_LIST + 12, 0x2006);
        m.put_u8(MENU_ITEM_LIST + 14, 3);
        m.put_u8(MENU_ITEM_LIST + 15, 1);

        let s = read(&m, 99, 1);
        assert_ne!(s.flags & FLAG_OPEN, 0);
        assert_ne!(s.flags & FLAG_INPUT_READY, 0);
        assert_eq!(s.focus, FOCUS_ITEM_LIST_USE);
        assert_eq!(s.list_view, LIST_VIEW_ITEMS);
        assert_eq!(s.list_columns, 2);
        assert_eq!(s.list_cursor, 3);
        assert_eq!(s.items.len(), 4);
        assert_eq!(s.items[0], ItemEntry { id: 0x2000, count: 5, usable: 1 });
        assert_eq!(s.items[1], ItemEntry { id: 0, count: 0, usable: 0 });
        assert_eq!(s.items[2], ItemEntry { id: 0x2018, count: 2, usable: 0 });
        assert_eq!(s.items[3], ItemEntry { id: 0x2006, count: 3, usable: 1 });

        let enc = encode(&s);
        assert_eq!(&enc[0..4], b"FXIT");
        assert_eq!(u16::from_le_bytes([enc[4], enc[5]]), VERSION);
        assert_eq!(enc[14], FOCUS_ITEM_LIST_USE);
        assert_eq!(i16::from_le_bytes([enc[32], enc[33]]), 3);
    }

    #[test]
    fn reads_bar_focus_and_key_items_enabled_flag() {
        let mut m = FakeMem::default();
        seed_open(&mut m, 53);
        m.put_u32(MENU_IMPORTANT_COUNTER, 3);
        let key_w = 0x0044_0000u32;
        m.put_u32(MENU_ITEM_WINDOW2, key_w);
        m.put_u32(key_w + 0x94, 3);
        m.put_u16(key_w + 0x30, 2);
        m.put_u16(MENU_IMPORTANT_LIST, 0xa000);
        m.put_u16(MENU_IMPORTANT_LIST + 4, 0xa005);

        let s = read(&m, 100, 1);
        assert_eq!(s.focus, FOCUS_BAR);
        assert_ne!(s.flags & FLAG_INPUT_READY, 0);
        assert_ne!(s.flags & FLAG_KEY_ITEMS_ENABLED, 0);
        assert_eq!(s.list_view, LIST_VIEW_KEY_ITEMS);
        assert_eq!(s.items.len(), 3);
        assert_eq!(s.items[0].id, 0xa000);
        assert_eq!(s.items[1].id, 0);
        assert_eq!(s.items[2].id, 0xa005);
    }

    #[test]
    fn reads_manual_sort_grabbed_and_second_cursor() {
        let mut m = FakeMem::default();
        seed_open(&mut m, 27);
        let w = 0x0043_0000u32;
        m.put_u32(MENU_ITEM_WINDOW, w);
        m.put_u32(w + 0x28, 2);
        m.put_u8(w + 0x45, 1); // first slot grabbed
        m.put_u32(w + 0x94, 6);
        m.put_u16(w + 0x30, 3);
        m.put_i16(w + 0x2c, 0); // grabbed row 0
        m.put_u32(w + 0x58, 1); // grabbed col 1 => slot 1
        m.put_i16(w + 0x48, 2); // second cursor row 2
        m.put_u32(w + 0x5c, 0); // second cursor col 0 => slot 4

        let s = read(&m, 101, 1);
        assert_eq!(s.focus, FOCUS_ITEM_LIST_SORT);
        assert_eq!(s.pick_count, 1);
        assert_eq!(s.list_picked, 1);
        assert_eq!(s.list_cursor, 4);
    }

    #[test]
    fn reads_target_select_party_and_mask() {
        let mut m = FakeMem::default();
        seed_open(&mut m, 13);
        let tw = 0x0045_0000u32;
        m.put_u32(MENU_ITEM_TARGET_WINDOW, tw);
        m.put_u32(tw + 0x28, 5);
        m.put_u8(tw + 0x45, 0);
        m.put_u32(tw + 0x58, 0); // party
        m.put_i16(tw + 0x48, 1);
        m.put_u8(MENU_ABILITY_SINGLE, 1);
        m.put_u16(MENU_ITEM_TARGET_MASK, 0b0010);
        m.put_u16(MENU_ITEM_COMMAND, 0x2000);
        m.put_u8(MENU_ITEM_USE_KIND, 0);
        m.put_u32(MENU_PLAYER_LIST_MAX, 2);
        m.put_u8(MENU_PLAYERS, 0);
        m.put_u8(MENU_PLAYERS + 1, 1);
        // Member 0 full HP, Member 1 hurt.
        let p0 = PLY_SAVE;
        m.put_u32(p0 + 0x1c, 520);
        m.put_u32(p0 + 0x24, 520);
        let p1 = PLY_SAVE + PLY_SAVE_SIZE;
        m.put_u32(p1 + 0x1c, 200);
        m.put_u32(p1 + 0x24, 475);

        let s = read(&m, 102, 1);
        assert_eq!(s.focus, FOCUS_TARGET_SELECT);
        assert_ne!(s.flags & FLAG_TARGET_OPEN, 0);
        assert_ne!(s.flags & FLAG_TARGET_SINGLE, 0);
        assert_ne!(s.flags & FLAG_INPUT_READY, 0);
        assert_eq!(s.target_cursor, 1);
        assert_eq!(s.target_mask, 0b0010);
        assert_eq!(s.target_item_id, 0x2000);
        assert_eq!(s.targets.len(), 2);
        assert_eq!(s.targets[0].hp, 520);
        assert_eq!(s.targets[1].hp, 200);
        assert_eq!(s.targets[1].max_hp, 475);
    }
}
