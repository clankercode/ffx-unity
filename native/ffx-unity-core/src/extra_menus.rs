// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B196, aeon-tutorial).

//! Read-only reader for the PS2 menu slots FFXU had no page for: the aeon
//! menu (slot 7, `TkMenuCtrlSummon` `0x008cc330`), the customise menu (slot
//! 9, `TkMenuCtrlKaizou` `0x008d5540`) and the slots no option names
//! (0, 0x14, 0x17). The owner's 2026-12-10 report: the aeon-skill tutorial
//! after Belgemine (`TkMenuCtrlTuto`, slot 0x16, running slot 7 on a
//! tutorial save) drew nothing at all.
//!
//! The aeon menu: the command rows' kinds are bytes at `0x0186a5b0` (0
//! status, 1 growth items, 2 stats; count `0x0186a5fc`), drawn from menu
//! text 12 (`TkMenuSummonMes(kind)`); the sub-command window
//! `0x023cc128` holds their cursor. Its three sub-windows are the status
//! window (`0x0186a5a4`, control `0x008ccb60`), the growth list
//! (`0x0186a5a8`, control `0x008cd460`, rows in `g_TkMenuItemList`
//! `0x01597770`: `u16` command, kind 4 learnable / 5 learnt / 6 locked / 7
//! short of items, record index into the summon-growth table whose `u16 +4`
//! is the item and `u8 +6` the count) and the stat list (`0x0186a5ac`,
//! control `0x008cd6d0`, ten rows described at `0x00c5a608 + 0x1c k`: the
//! menu-text-12 name at `+4`, the `ply_save` offset at `+0xc`). Masks
//! `0x0186a600` (stat can grow) and `0x0186a604` (items there). The aeon is
//! `g_TkMenuSummons[g_TkMenuCurrentSummonPos]` (`0x01841c38`, `0x01841c54`).
//!
//! The customise menu: its weapon list window `0x0186aa30` over the `u16`
//! gear ids at `[0x0186aa38]` (count `u16 0x0186aa3c`), then the list
//! window `0x0186aa34` over `g_TkMenuItemList` built by kind 5 (ability id,
//! row kind 0xb usable .. 0x10, record index into the customise table).
//!
//! Runs as an update-boundary observer on the game's main thread, only while
//! one of those slots is in `g_TkMenuMainActiveMask`; lock-free and
//! allocation-free otherwise. Never writes guest memory (reads go through
//! the copy-on-write [`Overlay`]).

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::menu::bridge::ms_menu_get_text;
use ffx_battle::save::ability_slots;
use ffx_battle::save::bridge::{ms_get_save_item_num, ms_get_save_weapon};
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;
use ffx_kernel::bridge::excel_data;

use crate::aeon_preview::Cache;
use crate::battle::{Overlay, Source};
use crate::formation::{read_help_bytes, read_u32_arena};
use crate::shop::{GearPrices, with_gear_prices};
use crate::spoil_gear::SELL_UNKNOWN;

/// `g_TkMenuMainActiveMask` and `g_TkMenuSlots`.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const MENU_SLOTS: u32 = 0x0184_0888;
/// The slots read: 7 aeons, 9 customise, and 0, 0x14, 0x17 (registered with the main set, no option names them).
pub const SLOT_AEONS: u8 = 7;
pub const SLOT_CUSTOMIZE: u8 = 9;
pub const WATCHED: u32 = (1 << 7) | (1 << 9) | 1 | (1 << 0x14) | (1 << 0x17);
/// `TkMenuCtrlTuto`'s slot and its choice (`g_TkMenuTutoChoice`).
const SLOT_TUTORIAL: u32 = 0x16;
const TUTO_CHOICE: u32 = 0x0187_1528;
/// `g_TkMenuHelpMessage`.
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;
/// `g_SaveData`'s menu flags (`>> 3 & 1` kana).
const SAVE_MENU: u32 = 0x0113_079c;

/// The aeon menu.
const SUMMONS: u32 = 0x0184_1c38;
const SUMMON_COUNT: u32 = 0x0184_1c50;
const SUMMON_POS: u32 = 0x0184_1c54;
const SUMMON_KINDS: u32 = 0x0186_a5b0;
const SUMMON_KIND_COUNT: u32 = 0x0186_a5fc;
const SUB_CMD_WINDOW: u32 = 0x023c_c128;
const SUMMON_WINDOW: u32 = 0x0186_a5a0;
const SUMMON_STATUS_WINDOW: u32 = 0x0186_a5a4;
const SUMMON_GROW_WINDOW: u32 = 0x0186_a5a8;
const SUMMON_STAT_WINDOW: u32 = 0x0186_a5ac;
const CTRL_SUB_CMD: u32 = 0x008e_3880;
const CTRL_SUMMON: u32 = 0x008c_ced0;
const CTRL_STATUS: u32 = 0x008c_cb60;
const CTRL_GROW: u32 = 0x008c_d460;
const CTRL_STAT: u32 = 0x008c_d6d0;
const CTRL_KAIZOU: u32 = 0x008d_5830;
const CTRL_KAIZOU_LIST: u32 = 0x008d_5810;
const GROW_MASK: u32 = 0x0186_a600;
const AFFORD_MASK: u32 = 0x0186_a604;
const STAT_TABLE: u32 = 0x00c5_a608;
const STAT_ROW: u32 = 0x1c;
pub const STATS: usize = 10;
/// The kernel's summon-growth and customise tables (8-byte records: mask, `u16` command, `u16` item, count).
const SUMMON_GROW_TABLE: u32 = 0x0112_a960;
const KAIZOU_TABLE: u32 = 0x0112_a964;

/// The customise menu.
const KAIZOU_WINDOW: u32 = 0x0186_aa30;
const KAIZOU_LIST_WINDOW: u32 = 0x0186_aa34;
const KAIZOU_WEAPONS: u32 = 0x0186_aa38;
const KAIZOU_WEAPON_COUNT: u32 = 0x0186_aa3c;

/// `g_TkMenuItemList` (4-byte entries: `u16` id, kind, value).
const MENU_ITEM_LIST: u32 = 0x0159_7770;

/// Lane B211 (aeon-pages): what the styled pages need besides v1's rows.
/// `MsGetChrID`'s model table (`u32` a character), the kernel's summon-growth
/// table `MenuSummon_GrowEntry` reads past its learnable records, the customise
/// state, the yes/no window (`TkMn2GetListMax2`) and the save's characters.
const PLAYER_MODELS: u32 = 0x00c4_23a0;
const SUMMON_GROW_MAX: u32 = 0x0186_a23c;
const KAIZOU_STATE: u32 = 0x0186_aa68;
const YES_NO_WINDOW: u32 = 0x023c_c120;
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
/// The stat gains (`desc +0x18`): HP and MP (`NkzAeonGainHp`/`Mp`); the eight
/// others halve (`nkz_aeon_gain_half`).
const GAIN_HP: u32 = 0x00a5_c7b0;
const GAIN_MP: u32 = 0x00a5_c8d0;
const GAIN_HALF: [u32; 8] = [
    0x00a5_c660,
    0x00a5_c740,
    0x00a5_c910,
    0x00a5_c980,
    0x00a5_c9f0,
    0x00a5_c860,
    0x00a5_c6d0,
    0x00a5_c7f0,
];
/// The most dialog text bytes kept.
const DIALOG_TEXT: usize = 128;
const DIALOG_LABEL: usize = 32;

/// Wire format (`native/include/ffx_unity_extra_menus.h`).
pub const MAGIC: [u8; 4] = *b"FXXM";
pub const VERSION: u16 = 3;
pub const HEADER_BYTES: usize = 104;
pub const HELP_BYTES: usize = crate::formation::HELP_BYTES;
pub const LABELS: usize = 16;
pub const LABEL_BYTES: usize = 32;
pub const ROW_BYTES: usize = 12;
pub const MAX_ROWS: usize = 64;
pub const WINDOWS: usize = 4;
/// Version 1's part (1512 bytes), unchanged.
pub const V1_BYTES: usize = HEADER_BYTES + HELP_BYTES + LABELS * LABEL_BYTES + ROW_BYTES * MAX_ROWS;
/// Lane B211/B410's extension: the aeon (24), its stats (10 x 16), its command
/// lists (32 + 16 `u16`), one 20-byte extra per row, the gear the customise
/// lists are for (28) and the yes/no window (200).
pub const EXT_AEON: usize = V1_BYTES;
pub const AEON_BYTES: usize = 24;
pub const EXT_STATS: usize = EXT_AEON + AEON_BYTES;
pub const STAT_BYTES: usize = 16;
pub const EXT_COMMANDS: usize = EXT_STATS + STATS * STAT_BYTES;
pub const MAX_COMMANDS: usize = 32;
pub const MAX_OVERDRIVES: usize = 16;
pub const EXT_ROWS: usize = EXT_COMMANDS + 2 * (MAX_COMMANDS + MAX_OVERDRIVES);
pub const ROW_EXT_BYTES: usize = 20;
pub const EXT_GEAR: usize = EXT_ROWS + ROW_EXT_BYTES * MAX_ROWS;
pub const GEAR_BYTES: usize = 28;
pub const EXT_DIALOG: usize = EXT_GEAR + GEAR_BYTES;
pub const DIALOG_BYTES: usize = 8 + DIALOG_TEXT + 2 * DIALOG_LABEL;
pub const BYTES: usize = EXT_DIALOG + DIALOG_BYTES;

pub const FLAG_OPEN: u16 = 0x01;
pub const FLAG_TUTORIAL: u16 = 0x02;
pub const FLAG_KANA: u16 = 0x04;

/// What has the game's input.
pub const FOCUS_OTHER: u8 = 0;
pub const FOCUS_AEON_COMMANDS: u8 = 1;
pub const FOCUS_AEON_STATUS: u8 = 2;
pub const FOCUS_AEON_GROWTH: u8 = 3;
pub const FOCUS_AEON_STATS: u8 = 4;
pub const FOCUS_CUSTOMIZE_GEAR: u8 = 5;
pub const FOCUS_CUSTOMIZE_LIST: u8 = 6;
pub const FOCUS_AEON_LIST: u8 = 7;

/// Labels: 0..3 the aeon command rows, 3..13 the stat names, 13 and 14 the
/// captions of an aeon's two command lists (menu text 11, `0x15`/`0x16`).
pub const LABEL_COMMANDS: usize = 0;
pub const LABEL_STATS: usize = 3;
pub const LABEL_COMMAND_LIST: usize = 13;
pub const LABEL_OVERDRIVE_LIST: usize = 14;

/// Stat flags: the aeon can still grow it (below its limit), its growth
/// record was read.
pub const STAT_GROWS: u8 = 0x01;
pub const STAT_KNOWN: u8 = 0x02;

/// Row flags.
pub const ROW_ITEM: u8 = 0x01;
pub const ROW_GEAR: u8 = 0x02;

/// One of the menu's windows.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Window {
    pub present: bool,
    pub answer: i8,
    pub rows: u16,
    pub first: i16,
    pub cursor: i16,
    pub state: u32,
}

/// One list row.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Row {
    pub id: u16,
    pub kind: u8,
    pub value: u8,
    pub item: u16,
    pub need: u8,
    pub flags: u8,
    pub gear_name: u16,
    pub gear_character: u8,
    pub gear_kana: u8,
}

/// Lane B211: one stat of the aeon shown, as `MenuSummon_GrowInfo` and the
/// stat window see it.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Stat {
    /// The value drawn (`MenuSummon_GetStat(.., 1)`) and the most it can be (`desc +0x14`).
    pub value: u32,
    pub limit: u32,
    /// The sphere it takes (`u16 +4` of its growth record), how many
    /// (the gain function of the value, 1..=99), the rise (`u8 +6`) and how
    /// many the party has (`MsGetSaveItemNum`, at most 255).
    pub item: u16,
    pub need: u8,
    pub rise: u8,
    pub owned: u8,
    pub flags: u8,
}

/// Lane B211/B410: a row's extra: a gear row's four abilities, slots, wearer
/// (`equipped_by`, `0xff` none), owner character (`owner_chr`, record +4, `0xff`
/// none), record flags and sell price (`SELL_UNKNOWN` when unknown, `0` when
/// unsellable); an ability row's item count owned.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct RowExt {
    pub abilities: [u16; 4],
    pub slots: u8,
    pub equipped_by: u8,
    pub gear_flags: u8,
    pub owned: u8,
    pub owner_chr: u8,
    pub sell_price: u32,
}

impl Default for RowExt {
    fn default() -> Self {
        Self {
            abilities: [0xff; 4],
            slots: 0,
            equipped_by: 0xff,
            gear_flags: 0,
            owned: 0,
            owner_chr: 0xff,
            sell_price: SELL_UNKNOWN,
        }
    }
}

/// Lane B211: the piece the customise lists are for (the gear list's row).
#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct Gear {
    pub valid: bool,
    pub id: u16,
    pub row: RowExt,
    pub name: u16,
    pub character: u8,
    pub kana: u8,
    /// 0 weapon, else armour.
    pub kind: u8,
}

/// Lane B211: the game's yes/no or notice window over the menu
/// (`TkMn2GetListMax2`, `0x023cc120`).
#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct Dialog {
    pub present: bool,
    /// Yes and No rows (`+0x58` set), else a notice Confirm closes.
    pub choices: bool,
    pub state: u8,
    /// 0 Yes, 1 No (`+0x48`).
    pub cursor: i16,
    pub text: Vec<u8>,
    pub yes: Vec<u8>,
    pub no: Vec<u8>,
}

/// Read-only snapshot (fixed size, no allocation for the record itself).
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ExtraMenusState {
    pub update: u32,
    pub flags: u16,
    pub slot: u8,
    pub focus: u8,
    pub ctrl: u32,
    pub main_mask: u32,
    pub tuto_choice: i32,
    pub tuto_ctrl: u32,
    pub aeon: u8,
    pub aeon_count: u8,
    pub aeon_pos: u8,
    pub command_count: u8,
    pub command_kinds: [u8; 3],
    pub grow_mask: u32,
    pub afford_mask: u32,
    pub windows: [Window; WINDOWS],
    pub help_len: u8,
    pub row_count: u8,
    pub label_count: u8,
    pub row_base: u16,
    pub help: [u8; HELP_BYTES],
    pub labels: [[u8; LABEL_BYTES]; LABELS],
    pub rows: [Row; MAX_ROWS],
    /// Lane B211 (version 2).
    pub aeon_model: u16,
    /// The customise state (`0x0186aa68`).
    pub kaizou_state: u8,
    pub command_ids: u8,
    pub overdrive_ids: u8,
    /// The aeons listed (`g_TkMenuSummons`), `aeon_count` of them.
    pub roster: [u8; 16],
    pub stats: [Stat; STATS],
    pub commands: [u16; MAX_COMMANDS],
    pub overdrives: [u16; MAX_OVERDRIVES],
    pub row_ext: [RowExt; MAX_ROWS],
    pub gear: Gear,
    pub dialog: Dialog,
}

impl Default for ExtraMenusState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            slot: 0xff,
            focus: FOCUS_OTHER,
            ctrl: 0,
            main_mask: 0,
            tuto_choice: -1,
            tuto_ctrl: 0,
            aeon: 0xff,
            aeon_count: 0,
            aeon_pos: 0,
            command_count: 0,
            command_kinds: [0xff; 3],
            grow_mask: 0,
            afford_mask: 0,
            windows: [Window::default(); WINDOWS],
            help_len: 0,
            row_count: 0,
            label_count: 0,
            row_base: 0,
            help: [0; HELP_BYTES],
            labels: [[0; LABEL_BYTES]; LABELS],
            rows: [Row::default(); MAX_ROWS],
            aeon_model: 0,
            kaizou_state: 0,
            command_ids: 0,
            overdrive_ids: 0,
            roster: [0xff; 16],
            stats: [Stat::default(); STATS],
            commands: [0; MAX_COMMANDS],
            overdrives: [0; MAX_OVERDRIVES],
            row_ext: [RowExt::default(); MAX_ROWS],
            gear: Gear::default(),
            dialog: Dialog::default(),
        }
    }
}

/// The slot the page shows: aeons before customise before the others (lowest bit).
#[must_use]
pub fn pick_slot(mask: u32) -> Option<u8> {
    if mask & (1 << SLOT_AEONS) != 0 {
        return Some(SLOT_AEONS);
    }
    if mask & (1 << SLOT_CUSTOMIZE) != 0 {
        return Some(SLOT_CUSTOMIZE);
    }
    let rest = mask & WATCHED;
    #[allow(clippy::cast_possible_truncation)] // below 32
    (rest != 0).then(|| rest.trailing_zeros() as u8)
}

fn window<S: Source>(mem: &Overlay<'_, S>, global: u32, ctrl: Option<u32>) -> Window {
    let w = mem.read::<u32>(global);
    if w == 0 || mem.read::<u8>(w.wrapping_add(0x40)) == 0 || mem.read::<u8>(w.wrapping_add(0x41)) != 0 {
        return Window::default();
    }
    if ctrl.is_some_and(|c| mem.read::<u32>(w.wrapping_add(0xc)) != c) {
        return Window::default();
    }
    Window {
        present: true,
        answer: mem.read::<i8>(w.wrapping_add(0x45)),
        rows: mem.read::<u16>(w.wrapping_add(0x30)),
        first: mem.read::<i16>(w.wrapping_add(0x32)),
        cursor: mem.read::<i16>(w.wrapping_add(0x48)),
        state: mem.read::<u32>(w.wrapping_add(0x28)),
    }
}

fn put_label(s: &mut ExtraMenusState, i: usize, text: &[u8]) {
    if i >= LABELS {
        return;
    }
    let n = text.len().min(LABEL_BYTES - 1);
    s.labels[i] = [0; LABEL_BYTES];
    s.labels[i][..n].copy_from_slice(&text[..n]);
    #[allow(clippy::cast_possible_truncation)] // at most 16
    {
        s.label_count = s.label_count.max((i + 1) as u8);
    }
}

/// The record `index` of a kernel table (8-byte summon-growth / customise records); 0 when out of range.
fn table_record<S: Source>(mem: &Overlay<'_, S>, table: u32, index: u32) -> u32 {
    let t = mem.read::<u32>(table);
    if t == 0 {
        return 0;
    }
    let seg_count = mem.read::<i16>(t);
    if seg_count <= 0 || seg_count > 256 {
        return 0;
    }
    let seg = t.wrapping_add(8);
    let first_id = mem.read::<u16>(seg);
    let last_id = mem.read::<u16>(seg.wrapping_add(2));
    let stride = mem.read::<u16>(seg.wrapping_add(4));
    if stride != 8 || last_id < first_id {
        return 0;
    }
    let count = u32::from(last_id - first_id) + 1;
    if index >= count {
        return 0;
    }
    let first = excel_data(mem, 0, t).0;
    if first == 0 {
        return 0;
    }
    first.wrapping_add(8 * index)
}

fn row_window_base(count: usize, first: i16, cursor: i16) -> usize {
    if count <= MAX_ROWS {
        return 0;
    }
    let max_base = count - MAX_ROWS;
    let mut base = usize::try_from(first).unwrap_or(0).min(max_base);
    if let Ok(cur) = usize::try_from(cursor) {
        if cur < base {
            base = cur;
        } else if cur >= base + MAX_ROWS {
            base = (cur + 1 - MAX_ROWS).min(max_base);
        }
    }
    base
}

fn item_rows<S: Source>(mem: &mut Overlay<'_, S>, s: &mut ExtraMenusState, win: Window, table: u32) {
    let limit = usize::from(win.rows).min(0x200);
    let mut valid = 0usize;
    while valid < limit {
        #[allow(clippy::cast_possible_truncation)] // at most 512
        let at = MENU_ITEM_LIST + 4 * valid as u32;
        let id = mem.read::<u16>(at);
        let kind = mem.read::<u8>(at + 2);
        // 0 = empty growth slot, 0x11 = missing-item customise sentinel (0xff11_0000)
        if id == 0 || kind == 0 || kind == 0x11 {
            break;
        }
        valid += 1;
    }
    let base = row_window_base(valid, win.first, win.cursor);
    let n = (valid - base).min(MAX_ROWS);
    for (i, r) in s.rows.iter_mut().take(n).enumerate() {
        #[allow(clippy::cast_possible_truncation)] // at most 512
        let at = MENU_ITEM_LIST + 4 * (base + i) as u32;
        r.id = mem.read::<u16>(at);
        r.kind = mem.read::<u8>(at + 2);
        r.value = mem.read::<u8>(at + 3);
        let rec = if r.value == 0xff { 0 } else { table_record(mem, table, u32::from(r.value)) };
        if rec != 0 {
            r.item = mem.read::<u16>(rec.wrapping_add(4));
            r.need = mem.read::<u8>(rec.wrapping_add(6));
            r.flags |= ROW_ITEM;
        }
    }
    // lane B211: how many of each row's item the party has ("enough?")
    for i in 0..n {
        if s.rows[i].flags & ROW_ITEM != 0 {
            s.row_ext[i].owned = owned(mem, s.rows[i].item);
        }
    }
    #[allow(clippy::cast_possible_truncation)] // at most 512 / 64
    {
        s.row_base = base as u16;
        s.row_count = n as u8;
    }
}

/// `MsGetSaveItemNum(item)`, at most 255.
fn owned<S: Source>(mem: &mut Overlay<'_, S>, item: u16) -> u8 {
    u8::try_from(ms_get_save_item_num(mem, u32::from(item)).min(255)).unwrap_or(u8::MAX)
}

/// The spheres `MenuSummon_GrowInfo` asks for: the stat's gain function
/// (`desc +0x18`) of its value, clamped to 1..=99; `None` for a function
/// this reader does not know.
fn grow_need<S: Source>(mem: &Overlay<'_, S>, f: u32, chr: u32, value: u32) -> Option<u8> {
    let v = value.cast_signed();
    let g: i32 = if f == mem.rebase(GAIN_HP) {
        // sqrt(v) * 0.25 + 16, truncated, at least 1
        let x = f64::from(v).sqrt() * 0.25 + 16.0;
        #[allow(clippy::cast_possible_truncation)] // small, checked by the clamp
        let r = x.trunc() as i32;
        r.max(1)
    } else if f == mem.rebase(GAIN_MP) {
        let r = f64::from(v).sqrt();
        #[allow(clippy::cast_possible_truncation)]
        let r = ((r + r) / 3.0 + 10.0).trunc() as i32;
        r.max(1)
    } else if GAIN_HALF.iter().any(|&h| f == mem.rebase(h)) {
        if chr.wrapping_sub(8) > 9 {
            100
        } else {
            let h = v / 2;
            if h == 0 { 1 } else { h }
        }
    } else {
        return None;
    };
    u8::try_from(g.clamp(1, 99)).ok()
}

/// Lane B211: the aeon's ten stats as the stat window draws them and as
/// `MenuSummon_GrowInfo` prices them (`MenuSummon_GrowEntry(k)` is record
/// `k + MENU_SUMMON_GROW_MAX` of the summon-growth table).
fn read_stats<S: Source>(mem: &mut Overlay<'_, S>, s: &mut ExtraMenusState) {
    let chr = u32::from(s.aeon);
    if s.aeon == 0xff || chr >= 18 {
        return;
    }
    let ply = PLY_SAVE + chr * PLY_SAVE_SIZE;
    let grow_max = mem.read::<u32>(SUMMON_GROW_MAX);
    #[allow(clippy::needless_range_loop)] // k also indexes the game's tables
    for k in 0..STATS {
        #[allow(clippy::cast_possible_truncation)] // below 10
        let desc = STAT_TABLE + STAT_ROW * k as u32;
        let off = u32::from(mem.read::<u16>(desc + 0xc));
        let value = if mem.read::<u32>(desc + 0x10) == 4 {
            mem.read::<u32>(ply + off)
        } else {
            u32::from(mem.read::<u8>(ply + off))
        };
        let limit = mem.read::<u32>(desc + 0x14);
        let mut st = Stat {
            value,
            limit,
            ..Stat::default()
        };
        if value.cast_signed() < limit.cast_signed() {
            st.flags |= STAT_GROWS;
        }
        #[allow(clippy::cast_possible_truncation)] // below 10
        let rec = table_record(mem, SUMMON_GROW_TABLE, (k as u32).wrapping_add(grow_max));
        if rec != 0 {
            st.item = mem.read::<u16>(rec.wrapping_add(4));
            st.rise = mem.read::<u8>(rec.wrapping_add(6));
            st.owned = owned(mem, st.item);
            let f = mem.read::<u32>(desc + 0x18);
            if let Some(n) = grow_need(mem, f, chr, value) {
                st.need = n;
                st.flags |= STAT_KNOWN;
            }
        }
        s.stats[k] = st;
    }
}

/// Lane B211: the aeon's two command lists (`MenuSummon_BuildCommandList`),
/// its model (`MsGetChrID`'s table) and the lists' captions.
fn read_aeon_extras<S: Source>(mem: &mut Overlay<'_, S>, s: &mut ExtraMenusState, kana: u32, cache: &mut Cache) {
    for (i, r) in s.roster.iter_mut().enumerate().take(usize::from(s.aeon_count)) {
        #[allow(clippy::cast_possible_truncation)] // at most 16
        {
            *r = mem.read::<u8>(SUMMONS + i as u32);
        }
    }
    if s.aeon == 0xff || s.aeon >= 18 {
        return;
    }
    s.aeon_model = u16::try_from(mem.read::<u32>(PLAYER_MODELS + 4 * u32::from(s.aeon)) & 0xffff).unwrap_or(0);
    let records = crate::aeon_preview::records_cached(mem, cache).to_vec();
    let (first, second) = crate::aeon_preview::command_lists(mem, &records, s.aeon);
    let n = first.len().min(MAX_COMMANDS);
    s.commands[..n].copy_from_slice(&first[..n]);
    let m = second.len().min(MAX_OVERDRIVES);
    s.overdrives[..m].copy_from_slice(&second[..m]);
    #[allow(clippy::cast_possible_truncation)] // at most 32 / 16
    {
        s.command_ids = n as u8;
        s.overdrive_ids = m as u8;
    }
    for (label, id) in [(LABEL_COMMAND_LIST, 0x15u32), (LABEL_OVERDRIVE_LIST, 0x16)] {
        let text = crate::status_overdrive::plain_text(mem, ms_menu_get_text(mem, 11, id, kana));
        put_label(s, label, &text);
    }
}

fn read_aeons<S: Source>(mem: &mut Overlay<'_, S>, s: &mut ExtraMenusState, kana: u32, cache: &mut Cache) {
    let count = mem.read::<i32>(SUMMON_COUNT).clamp(0, 16);
    let pos = mem.read::<i32>(SUMMON_POS).clamp(0, 15);
    #[allow(clippy::cast_sign_loss, clippy::cast_possible_truncation)] // clamped
    {
        s.aeon_count = count as u8;
        s.aeon_pos = pos as u8;
        s.aeon = if pos < count { mem.read::<u8>(SUMMONS + pos as u32) } else { 0xff };
    }
    let kinds = mem.read::<i32>(SUMMON_KIND_COUNT).clamp(0, 3);
    #[allow(clippy::cast_sign_loss, clippy::cast_possible_truncation)] // clamped
    {
        s.command_count = kinds as u8;
    }
    for k in 0..3usize {
        #[allow(clippy::cast_possible_truncation)] // below 3
        let kind = mem.read::<u8>(SUMMON_KINDS + k as u32);
        s.command_kinds[k] = if k < usize::from(s.command_count) { kind } else { 0xff };
        // TkMenuSummonMes(k): menu text 12, the command row's name
        #[allow(clippy::cast_possible_truncation)]
        let text = crate::status_overdrive::plain_text(mem, ms_menu_get_text(mem, 12, k as u32, kana));
        put_label(s, LABEL_COMMANDS + k, &text);
    }
    for k in 0..STATS {
        // the stat window draws `+4` (0x10 + k) through menu text 12 (`MenuSummon_Window2Draw_008ce750`)
        #[allow(clippy::cast_possible_truncation)] // below 10
        let name_id = mem.read::<u32>(STAT_TABLE + STAT_ROW * k as u32 + 4);
        let text = crate::status_overdrive::plain_text(mem, ms_menu_get_text(mem, 12, name_id, kana));
        put_label(s, LABEL_STATS + k, &text);
    }
    s.grow_mask = mem.read::<u32>(GROW_MASK);
    s.afford_mask = mem.read::<u32>(AFFORD_MASK);
    s.windows[0] = window(mem, SUB_CMD_WINDOW, Some(CTRL_SUB_CMD));
    s.windows[1] = window(mem, SUMMON_STATUS_WINDOW, Some(CTRL_STATUS));
    s.windows[2] = window(mem, SUMMON_GROW_WINDOW, Some(CTRL_GROW));
    s.windows[3] = window(mem, SUMMON_STAT_WINDOW, Some(CTRL_STAT));
    let summon_win = window(mem, SUMMON_WINDOW, Some(CTRL_SUMMON));
    s.focus = if s.windows[3].present {
        FOCUS_AEON_STATS
    } else if s.windows[2].present {
        FOCUS_AEON_GROWTH
    } else if s.windows[1].present {
        FOCUS_AEON_STATUS
    } else if summon_win.present && (!s.windows[0].present || s.windows[0].answer != 0) {
        FOCUS_AEON_LIST
    } else {
        FOCUS_AEON_COMMANDS
    };
    read_aeon_extras(mem, s, kana, cache);
    read_stats(mem, s);
    if s.focus == FOCUS_AEON_GROWTH {
        item_rows(mem, s, s.windows[2], SUMMON_GROW_TABLE);
    } else if s.focus == FOCUS_AEON_LIST {
        let n = usize::from(s.aeon_count).min(MAX_ROWS);
        for (i, r) in s.rows.iter_mut().take(n).enumerate() {
            #[allow(clippy::cast_possible_truncation)] // at most 16
            {
                r.id = u16::from(mem.read::<u8>(SUMMONS + i as u32));
            }
        }
        #[allow(clippy::cast_possible_truncation)] // at most 16
        {
            s.row_count = n as u8;
        }
    }
}

/// A gear record's abilities, slots, owner, wearer, flags and sell price (`MsGetSaveWeapon`'s 22 bytes).
fn gear_ext<S: Source>(mem: &Overlay<'_, S>, rec: u32) -> RowExt {
    with_gear_prices(|prices| gear_ext_with(mem, rec, prices))
}

fn gear_ext_with<S: Source>(mem: &Overlay<'_, S>, rec: u32, prices: Option<&GearPrices>) -> RowExt {
    let r = mem.read::<[u8; 22]>(rec);
    let abilities = [
        u16::from_le_bytes([r[0xe], r[0xf]]),
        u16::from_le_bytes([r[0x10], r[0x11]]),
        u16::from_le_bytes([r[0x12], r[0x13]]),
        u16::from_le_bytes([r[0x14], r[0x15]]),
    ];
    let sell_price = prices.map_or(SELL_UNKNOWN, |p| p.sell_price(r[3], r[0xb], &abilities));
    RowExt {
        abilities,
        slots: ability_slots(abilities, r[0xb]).min(4),
        equipped_by: r[6],
        gear_flags: r[3],
        owned: 0,
        owner_chr: r[4],
        sell_price,
    }
}

fn read_customize<S: Source>(mem: &mut Overlay<'_, S>, s: &mut ExtraMenusState, kana: u8) {
    s.windows[0] = window(mem, KAIZOU_WINDOW, Some(CTRL_KAIZOU));
    s.windows[2] = window(mem, KAIZOU_LIST_WINDOW, Some(CTRL_KAIZOU_LIST));
    s.kaizou_state = u8::try_from(mem.read::<u32>(KAIZOU_STATE).min(0xff)).unwrap_or(0xff);
    // lane B211: the piece under the gear list's cursor (the one the ability list is for)
    let list = mem.read::<u32>(KAIZOU_WEAPONS);
    let total = usize::from(mem.read::<u16>(KAIZOU_WEAPON_COUNT)).min(0x200);
    if let Ok(cur) = usize::try_from(s.windows[0].cursor)
        && list != 0
        && cur < total
    {
        #[allow(clippy::cast_possible_truncation)] // at most 512
        let id = mem.read::<u16>(list.wrapping_add(2 * cur as u32));
        let rec = ms_get_save_weapon(mem, u32::from(id), 0);
        if rec != 0 && mem.read::<u8>(rec.wrapping_add(2)) != 0 {
            s.gear = Gear {
                valid: true,
                id,
                row: gear_ext(mem, rec),
                name: mem.read::<u16>(rec),
                character: mem.read::<u8>(rec.wrapping_add(4)),
                kana,
                kind: mem.read::<u8>(rec.wrapping_add(5)),
            };
        }
    }
    if s.windows[2].present {
        s.focus = FOCUS_CUSTOMIZE_LIST;
        item_rows(mem, s, s.windows[2], KAIZOU_TABLE);
        return;
    }
    s.focus = FOCUS_CUSTOMIZE_GEAR;
    let list = mem.read::<u32>(KAIZOU_WEAPONS);
    if list == 0 {
        return;
    }
    let total = usize::from(mem.read::<u16>(KAIZOU_WEAPON_COUNT)).min(0x200);
    let base = row_window_base(total, s.windows[0].first, s.windows[0].cursor);
    let n = (total - base).min(MAX_ROWS);
    for i in 0..n {
        #[allow(clippy::cast_possible_truncation)] // at most 512
        let id = mem.read::<u16>(list.wrapping_add(2 * (base + i) as u32));
        let r = &mut s.rows[i];
        r.id = id;
        let rec = ms_get_save_weapon(mem, u32::from(id), 0);
        if rec != 0 && mem.read::<u8>(rec.wrapping_add(2)) != 0 {
            r.gear_name = mem.read::<u16>(rec);
            r.gear_character = mem.read::<u8>(rec.wrapping_add(4));
            r.gear_kana = kana;
            r.kind = mem.read::<u8>(rec.wrapping_add(5)); // 0 weapon, else armour
            r.flags |= ROW_GEAR;
            s.row_ext[i] = gear_ext(mem, rec);
        }
    }
    #[allow(clippy::cast_possible_truncation)] // at most 512 / 64
    {
        s.row_base = base as u16;
        s.row_count = n as u8;
    }
}

/// Lane B211: the states in which each menu waits on the yes/no or notice
/// window (`TkMenuCtrlSummon` 0x13..=0x17 for an ability, 0x1b..=0x1f for a
/// stat; `UpdateGearCustomizationMenuState` 3, 4 and 9..=13).
fn dialog_state(slot: u8, ctrl: u32, kaizou: u8) -> bool {
    match slot {
        SLOT_AEONS => matches!(ctrl, 0x13..=0x17 | 0x1b..=0x1f),
        SLOT_CUSTOMIZE => matches!(kaizou, 3 | 4 | 9..=13),
        _ => false,
    }
}

struct SourceReader<'a, S>(&'a S);

impl<S: Source> ffx_state::Reader for SourceReader<'_, S> {
    fn read_bytes(&self, addr: u32, out: &mut [u8]) -> bool {
        self.0.read(addr, out)
    }
}

/// Game text at `addr` without its codes, at most `limit` bytes.
fn plain<S: Source>(mem: &Overlay<'_, S>, addr: u32, limit: usize) -> Vec<u8> {
    let mut t = crate::status_overdrive::plain_text(mem, addr);
    t.truncate(limit);
    t
}

/// Lane B211: the game's yes/no or notice window while the open menu waits
/// on it (the text with its macros, e.g. the aeon's and the sphere's names).
fn read_dialog<S: Source>(source: &S, mem: &Overlay<'_, S>, s: &mut ExtraMenusState, language: u8) {
    if !dialog_state(s.slot, s.ctrl, s.kaizou_state) {
        return;
    }
    let w = mem.read::<u32>(YES_NO_WINDOW);
    if w == 0 || mem.read::<u8>(w.wrapping_add(0x41)) != 0 || mem.read::<i8>(w.wrapping_add(0x45)) != 0 {
        return;
    }
    let state = mem.read::<u32>(w.wrapping_add(0x28));
    if !matches!(state, 1..=3) {
        return;
    }
    let text = mem.read::<u32>(w.wrapping_add(0x24));
    let yes = mem.read::<u32>(w.wrapping_add(0x58));
    let no = mem.read::<u32>(w.wrapping_add(0x5c));
    let mut t = if text == 0 {
        Vec::new()
    } else {
        crate::message_text::expand_game_text(&SourceReader(source), language, text, 256)
    };
    t.truncate(DIALOG_TEXT);
    s.dialog = Dialog {
        present: true,
        choices: yes != 0,
        #[allow(clippy::cast_possible_truncation)] // 1..=3
        state: state as u8,
        cursor: mem.read::<i16>(w.wrapping_add(0x48)),
        text: t,
        yes: if yes == 0 { Vec::new() } else { plain(mem, yes, DIALOG_LABEL) },
        no: if no == 0 { Vec::new() } else { plain(mem, no, DIALOG_LABEL) },
    };
}

/// Reads the state (read-only through the overlay) with language 0 and no
/// cache, for the checks.
#[cfg(test)]
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> ExtraMenusState {
    read_with(source, update, 0, &mut Cache::default())
}

/// Reads the state (read-only through the overlay); `cache` keeps the
/// aeon command records across updates.
#[must_use]
pub fn read_with<S: Source>(source: &S, update: u32, language: u8, cache: &mut Cache) -> ExtraMenusState {
    let mut mem = Overlay::new(source);
    let mut s = ExtraMenusState {
        update,
        ..ExtraMenusState::default()
    };
    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    s.main_mask = mask;
    let Some(slot) = pick_slot(mask) else { return s };
    let rec = mem.read::<u32>(MENU_SLOTS + 4 * u32::from(slot));
    if rec == 0 {
        return s;
    }
    s.slot = slot;
    s.ctrl = mem.read::<u32>(rec.wrapping_add(0x1c));
    s.flags |= FLAG_OPEN;
    if mask & (1 << SLOT_TUTORIAL) != 0 {
        s.flags |= FLAG_TUTORIAL;
        s.tuto_choice = mem.read::<i32>(TUTO_CHOICE);
        let tuto = mem.read::<u32>(MENU_SLOTS + 4 * SLOT_TUTORIAL);
        if tuto != 0 {
            s.tuto_ctrl = mem.read::<u32>(tuto.wrapping_add(0x1c));
        }
    }
    let kana = (mem.read::<u32>(SAVE_MENU) >> 3) & 1;
    if kana != 0 {
        s.flags |= FLAG_KANA;
    }
    match slot {
        SLOT_AEONS => read_aeons(&mut mem, &mut s, kana, cache),
        #[allow(clippy::cast_possible_truncation)] // 0 or 1
        SLOT_CUSTOMIZE => read_customize(&mut mem, &mut s, kana as u8),
        _ => {}
    }
    let help = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help != 0 {
        s.help_len = read_help_bytes(&mem, help, &mut s.help);
    }
    read_dialog(source, &mem, &mut s, language);
    s
}

/// Encodes `s` into the fixed `"FXXM"` record (version 2: v1's part, then lane B211's blocks).
#[must_use]
pub fn encode(s: &ExtraMenusState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // below 4096
    b[6..8].copy_from_slice(&(BYTES as u16).to_le_bytes());
    b[8..12].copy_from_slice(&s.update.to_le_bytes());
    b[12..14].copy_from_slice(&s.flags.to_le_bytes());
    b[14] = s.slot;
    b[15] = s.focus;
    b[16..20].copy_from_slice(&s.ctrl.to_le_bytes());
    b[20..24].copy_from_slice(&s.main_mask.to_le_bytes());
    b[24..28].copy_from_slice(&s.tuto_choice.to_le_bytes());
    b[28..32].copy_from_slice(&s.tuto_ctrl.to_le_bytes());
    b[32] = s.aeon;
    b[33] = s.aeon_count;
    b[34] = s.aeon_pos;
    b[35] = s.command_count;
    b[36..39].copy_from_slice(&s.command_kinds);
    b[40..44].copy_from_slice(&s.grow_mask.to_le_bytes());
    b[44..48].copy_from_slice(&s.afford_mask.to_le_bytes());
    for (i, w) in s.windows.iter().enumerate() {
        let at = 48 + 12 * i;
        b[at] = u8::from(w.present);
        b[at + 1] = w.answer.to_le_bytes()[0];
        b[at + 2..at + 4].copy_from_slice(&w.rows.to_le_bytes());
        b[at + 4..at + 6].copy_from_slice(&w.first.to_le_bytes());
        b[at + 6..at + 8].copy_from_slice(&w.cursor.to_le_bytes());
        b[at + 8..at + 12].copy_from_slice(&w.state.to_le_bytes());
    }
    let help_len = usize::from(s.help_len).min(HELP_BYTES);
    #[allow(clippy::cast_possible_truncation)] // at most 128
    {
        b[96] = help_len as u8;
    }
    let rows = usize::from(s.row_count).min(MAX_ROWS);
    #[allow(clippy::cast_possible_truncation)] // at most 64
    {
        b[97] = rows as u8;
    }
    b[98] = s.label_count.min(16);
    b[100..102].copy_from_slice(&s.row_base.to_le_bytes());
    b[HEADER_BYTES..HEADER_BYTES + help_len].copy_from_slice(&s.help[..help_len]);
    let labels = HEADER_BYTES + HELP_BYTES;
    for (i, l) in s.labels.iter().enumerate() {
        let at = labels + i * LABEL_BYTES;
        b[at..at + LABEL_BYTES].copy_from_slice(l);
    }
    let base = labels + LABELS * LABEL_BYTES;
    for (i, r) in s.rows.iter().take(rows).enumerate() {
        let at = base + i * ROW_BYTES;
        b[at..at + 2].copy_from_slice(&r.id.to_le_bytes());
        b[at + 2] = r.kind;
        b[at + 3] = r.value;
        b[at + 4..at + 6].copy_from_slice(&r.item.to_le_bytes());
        b[at + 6] = r.need;
        b[at + 7] = r.flags;
        b[at + 8..at + 10].copy_from_slice(&r.gear_name.to_le_bytes());
        b[at + 10] = r.gear_character;
        b[at + 11] = r.gear_kana;
    }
    encode_v2(s, &mut b);
    b
}

fn encode_row_ext(r: &RowExt, b: &mut [u8]) {
    for (k, a) in r.abilities.iter().enumerate() {
        b[2 * k..2 * k + 2].copy_from_slice(&a.to_le_bytes());
    }
    b[8] = r.slots;
    b[9] = r.equipped_by;
    b[10] = r.gear_flags;
    b[11] = r.owned;
    b[12] = r.owner_chr;
    b[16..20].copy_from_slice(&r.sell_price.to_le_bytes());
}

fn put_bytes(b: &mut [u8], text: &[u8], limit: usize) -> u8 {
    let n = text.len().min(limit);
    b[..n].copy_from_slice(&text[..n]);
    u8::try_from(n).unwrap_or(u8::MAX)
}

/// Lane B211: version 2's blocks after the v1 part.
fn encode_v2(s: &ExtraMenusState, b: &mut [u8; BYTES]) {
    let a = EXT_AEON;
    b[a..a + 2].copy_from_slice(&s.aeon_model.to_le_bytes());
    b[a + 2] = s.kaizou_state;
    b[a + 3] = s.command_ids.min(32);
    b[a + 4] = s.overdrive_ids.min(16);
    b[a + 8..a + 24].copy_from_slice(&s.roster);
    for (k, st) in s.stats.iter().enumerate() {
        let at = EXT_STATS + k * STAT_BYTES;
        b[at..at + 4].copy_from_slice(&st.value.to_le_bytes());
        b[at + 4..at + 8].copy_from_slice(&st.limit.to_le_bytes());
        b[at + 8..at + 10].copy_from_slice(&st.item.to_le_bytes());
        b[at + 10] = st.need;
        b[at + 11] = st.rise;
        b[at + 12] = st.owned;
        b[at + 13] = st.flags;
    }
    for (k, c) in s.commands.iter().enumerate() {
        let at = EXT_COMMANDS + 2 * k;
        b[at..at + 2].copy_from_slice(&c.to_le_bytes());
    }
    for (k, c) in s.overdrives.iter().enumerate() {
        let at = EXT_COMMANDS + 2 * (MAX_COMMANDS + k);
        b[at..at + 2].copy_from_slice(&c.to_le_bytes());
    }
    for (i, r) in s.row_ext.iter().enumerate() {
        let at = EXT_ROWS + i * ROW_EXT_BYTES;
        encode_row_ext(r, &mut b[at..at + ROW_EXT_BYTES]);
    }
    let g = EXT_GEAR;
    b[g] = u8::from(s.gear.valid);
    b[g + 1] = s.gear.kind;
    b[g + 2..g + 4].copy_from_slice(&s.gear.id.to_le_bytes());
    b[g + 4..g + 6].copy_from_slice(&s.gear.name.to_le_bytes());
    b[g + 6] = s.gear.character;
    b[g + 7] = s.gear.kana;
    encode_row_ext(&s.gear.row, &mut b[g + 8..g + 8 + ROW_EXT_BYTES]);
    let d = EXT_DIALOG;
    b[d] = u8::from(s.dialog.present);
    b[d + 1] = u8::from(s.dialog.choices);
    b[d + 2] = s.dialog.state;
    b[d + 4..d + 6].copy_from_slice(&s.dialog.cursor.to_le_bytes());
    b[d + 3] = put_bytes(&mut b[d + 8..d + 8 + DIALOG_TEXT], &s.dialog.text, DIALOG_TEXT);
    let y = d + 8 + DIALOG_TEXT;
    b[d + 6] = put_bytes(&mut b[y..y + DIALOG_LABEL], &s.dialog.yes, DIALOG_LABEL);
    b[d + 7] = put_bytes(&mut b[y + DIALOG_LABEL..y + 2 * DIALOG_LABEL], &s.dialog.no, DIALOG_LABEL);
}

static OPEN: AtomicBool = AtomicBool::new(false);

fn newest() -> &'static Mutex<ExtraMenusState> {
    static STATE: OnceLock<Mutex<ExtraMenusState>> = OnceLock::new();
    STATE.get_or_init(Mutex::default)
}

/// Clears cached state on game stop.
pub fn reset() {
    OPEN.store(false, Ordering::Release);
    *newest().lock().unwrap_or_else(PoisonError::into_inner) = ExtraMenusState::default();
}

/// Whether one of the slots was open on the newest update.
#[must_use]
pub fn is_open() -> bool {
    OPEN.load(Ordering::Acquire)
}

/// The newest update's state, encoded under the lock.
#[must_use]
pub fn encoded() -> [u8; BYTES] {
    encode(&newest().lock().unwrap_or_else(PoisonError::into_inner))
}

/// Registers the update-boundary observer (reads only while a watched slot is active).
pub fn observe(shared: &Arc<Shared>) {
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    let cache = Mutex::new(Cache::default());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else { return };
        if read_u32_arena(&arena, MENU_MAIN_MASK) & WATCHED == 0 {
            if OPEN.swap(false, Ordering::AcqRel) {
                *newest().lock().unwrap_or_else(PoisonError::into_inner) = ExtraMenusState {
                    update: snap.update,
                    ..ExtraMenusState::default()
                };
            }
            return;
        }
        let mut cache = cache.lock().unwrap_or_else(PoisonError::into_inner);
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
            read_with(&arena, snap.update, snap.world.language, &mut cache)
        }))
            .unwrap_or_else(|_| ExtraMenusState {
                update: snap.update,
                ..ExtraMenusState::default()
            });
        let open = s.flags & FLAG_OPEN != 0;
        *newest().lock().unwrap_or_else(PoisonError::into_inner) = s;
        OPEN.store(open, Ordering::Release);
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::cell::RefCell;
    use std::collections::HashMap;

    #[derive(Default)]
    struct Fake(RefCell<HashMap<u32, u8>>);

    const REC: u32 = 0x00c5_a400;
    const TUTO_REC: u32 = 0x00c5_a8d8;
    const SUB: u32 = 0x0190_0000;
    const GROW_W: u32 = 0x0190_0100;
    const STAT_W: u32 = 0x0190_0200;
    const TABLE: u32 = 0x0200_0000;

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
        fn u32(&self, at: u32, v: u32) {
            self.put(at, &v.to_le_bytes());
        }
        fn win(&self, global: u32, w: u32, ctrl: u32, rows: u16, cursor: i16) {
            self.u32(global, w);
            self.u8(w + 0x40, 1);
            self.u32(w + 0xc, ctrl);
            self.u16(w + 0x30, rows);
            self.u16(w + 0x48, cursor.cast_unsigned());
        }
        fn aeon_menu(&self, mask: u32) {
            self.u32(MENU_MAIN_MASK, mask);
            self.u32(MENU_SLOTS + 4 * 7, REC);
            self.u32(REC + 0x1c, 0xd);
            self.put(SUMMONS, &[8, 9, 10]);
            self.u32(SUMMON_COUNT, 3);
            self.u32(SUMMON_POS, 1);
            self.put(SUMMON_KINDS, &[0, 1, 2]);
            self.u32(SUMMON_KIND_COUNT, 3);
            self.win(SUB_CMD_WINDOW, SUB, 0x008e_3880, 3, 2);
        }
        /// A growth table of one segment with 8-byte records.
        fn grow_table(&self) {
            self.u32(SUMMON_GROW_TABLE, TABLE);
            self.u16(TABLE, 1);
            let seg = TABLE + 8;
            self.u16(seg, 0);
            self.u16(seg + 2, 0x20);
            self.u16(seg + 4, 8);
            self.u16(seg + 6, 0);
            self.u32(seg + 8, 0x100);
        }
    }

    impl Source for Fake {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            let m = self.0.borrow();
            for (i, slot) in out.iter_mut().enumerate() {
                *slot = *m.get(&addr.wrapping_add(i as u32)).unwrap_or(&0);
            }
            true
        }
    }

    #[test]
    fn shut_without_a_watched_slot() {
        let mem = Fake::default();
        assert_eq!(read(&mem, 1).flags, 0);
        mem.u32(MENU_MAIN_MASK, 0x2 | 0x8); // the main menu and Items
        let s = read(&mem, 2);
        assert_eq!(s.flags, 0);
        assert_eq!(s.slot, 0xff);
    }

    #[test]
    fn pick_prefers_aeons_then_customize_then_lowest() {
        assert_eq!(pick_slot(0), None);
        assert_eq!(pick_slot(0x40_0080), Some(7));
        assert_eq!(pick_slot((1 << 9) | (1 << 0x14)), Some(9));
        assert_eq!(pick_slot((1 << 0x14) | (1 << 0x17)), Some(0x14));
        assert_eq!(pick_slot(1 << 0x16), None, "the tutorial slot alone is not a page");
        assert_eq!(pick_slot(0x2 | 0x8 | (1 << 19)), None);
    }

    #[test]
    fn aeon_commands_in_the_tutorial() {
        let mem = Fake::default();
        mem.aeon_menu(0x40_0080); // the owner's mask: slot 0x16 + slot 7
        mem.u32(MENU_SLOTS + 4 * SLOT_TUTORIAL, TUTO_REC);
        mem.u32(TUTO_REC + 0x1c, 6);
        mem.u32(TUTO_CHOICE, 4);
        let s = read(&mem, 9);
        assert_eq!(s.flags & (FLAG_OPEN | FLAG_TUTORIAL), FLAG_OPEN | FLAG_TUTORIAL);
        assert_eq!((s.slot, s.focus, s.ctrl), (7, FOCUS_AEON_COMMANDS, 0xd));
        assert_eq!((s.tuto_choice, s.tuto_ctrl), (4, 6));
        assert_eq!((s.aeon, s.aeon_count, s.aeon_pos), (9, 3, 1));
        assert_eq!((s.command_count, s.command_kinds), (3, [0, 1, 2]));
        assert!(s.windows[0].present);
        assert_eq!(s.windows[0].cursor, 2);
        assert!(!s.windows[1].present && !s.windows[2].present && !s.windows[3].present);
    }

    #[test]
    fn growth_list_rows_carry_item_and_count() {
        let mem = Fake::default();
        mem.aeon_menu(0x80);
        mem.grow_table();
        mem.win(SUMMON_GROW_WINDOW, GROW_W, CTRL_GROW, 2, 1);
        // rows: command 0x3010 learnable (kind 4, record 3), command 0x3011 learnt (kind 5, record 0xff)
        mem.u16(MENU_ITEM_LIST, 0x3010);
        mem.u8(MENU_ITEM_LIST + 2, 4);
        mem.u8(MENU_ITEM_LIST + 3, 3);
        mem.u16(MENU_ITEM_LIST + 4, 0x3011);
        mem.u8(MENU_ITEM_LIST + 6, 5);
        mem.u8(MENU_ITEM_LIST + 7, 0xff);
        let rec = TABLE + 0x100 + 8 * 3;
        mem.u16(rec + 4, 0x2040);
        mem.u8(rec + 6, 12);
        let s = read(&mem, 3);
        assert_eq!(s.focus, FOCUS_AEON_GROWTH);
        assert_eq!(s.row_count, 2);
        assert_eq!((s.rows[0].id, s.rows[0].kind, s.rows[0].item, s.rows[0].need), (0x3010, 4, 0x2040, 12));
        assert_eq!(s.rows[0].flags & ROW_ITEM, ROW_ITEM);
        assert_eq!((s.rows[1].id, s.rows[1].kind, s.rows[1].flags), (0x3011, 5, 0));
        assert_eq!(s.windows[2].cursor, 1);
    }

    #[test]
    fn a_closing_or_foreign_window_does_not_count() {
        let mem = Fake::default();
        mem.aeon_menu(0x80);
        mem.win(SUMMON_STAT_WINDOW, STAT_W, CTRL_STAT, 10, 0);
        assert_eq!(read(&mem, 1).focus, FOCUS_AEON_STATS);
        mem.u8(STAT_W + 0x41, 1); // closing
        assert_eq!(read(&mem, 2).focus, FOCUS_AEON_COMMANDS);
        mem.u8(STAT_W + 0x41, 0);
        mem.u32(STAT_W + 0xc, 0x0012_3456); // the slot now holds another window
        assert_eq!(read(&mem, 3).focus, FOCUS_AEON_COMMANDS);
    }

    #[test]
    fn other_slots_report_their_slot_and_help() {
        let mem = Fake::default();
        mem.u32(MENU_MAIN_MASK, 1 << 0x17);
        mem.u32(MENU_SLOTS + 4 * 0x17, REC);
        mem.u32(MENU_HELP_MESSAGE, 0x0300_0000);
        mem.put(0x0300_0000, &[0x30, 0x31, 0]);
        let s = read(&mem, 4);
        assert_eq!((s.slot, s.focus, s.help_len), (0x17, FOCUS_OTHER, 2));
    }

    #[test]
    fn encode_layout() {
        let mut s = ExtraMenusState {
            update: 7,
            flags: FLAG_OPEN | FLAG_TUTORIAL,
            slot: 7,
            focus: FOCUS_AEON_GROWTH,
            tuto_choice: 4,
            aeon: 8,
            row_count: 1,
            ..ExtraMenusState::default()
        };
        s.windows[2] = Window { present: true, answer: -1, rows: 5, first: 1, cursor: 3, state: 2 };
        s.rows[0] = Row { id: 0x3010, kind: 4, value: 3, item: 0x2040, need: 12, flags: ROW_ITEM, ..Row::default() };
        put_label(&mut s, 3, b"abc");
        let b = encode(&s);
        assert_eq!(&b[0..4], b"FXXM");
        assert_eq!(u16::from_le_bytes([b[6], b[7]]) as usize, BYTES);
        assert_eq!((b[14], b[15], b[32]), (7, FOCUS_AEON_GROWTH, 8));
        assert_eq!(i32::from_le_bytes([b[24], b[25], b[26], b[27]]), 4);
        let w = 48 + 24;
        assert_eq!((b[w], b[w + 1] as i8, b[w + 6]), (1, -1, 3));
        assert_eq!((b[97], b[98]), (1, 4));
        let label = HEADER_BYTES + HELP_BYTES + 3 * LABEL_BYTES;
        assert_eq!(&b[label..label + 4], b"abc\0");
        let row = HEADER_BYTES + HELP_BYTES + LABELS * LABEL_BYTES;
        assert_eq!(u16::from_le_bytes([b[row], b[row + 1]]), 0x3010);
        assert_eq!((b[row + 2], b[row + 6], b[row + 7]), (4, 12, ROW_ITEM));
    }

    #[test]
    fn sentinel_and_out_of_bounds_rows_are_filtered() {
        let mem = Fake::default();
        mem.aeon_menu(0x80);
        mem.grow_table(); // 0..=0x20 -> 33 records
        mem.win(SUMMON_GROW_WINDOW, GROW_W, CTRL_GROW, 5, 0);
        // row 0: valid, out-of-bounds record index (0x21 >= 33) -> no ROW_ITEM
        mem.u16(MENU_ITEM_LIST, 0x3010);
        mem.u8(MENU_ITEM_LIST + 2, 4);
        mem.u8(MENU_ITEM_LIST + 3, 0x21);
        // row 1: Customize-style missing sentinel (id 0, kind 0x11, value 0xff) -> stops list
        mem.u16(MENU_ITEM_LIST + 4, 0);
        mem.u8(MENU_ITEM_LIST + 6, 0x11);
        mem.u8(MENU_ITEM_LIST + 7, 0xff);
        // row 2: empty growth slot (all zero) -> never read
        let s = read(&mem, 5);
        assert_eq!(s.row_count, 1);
        assert_eq!(s.rows[0].id, 0x3010);
        assert_eq!(s.rows[0].flags & ROW_ITEM, 0, "out-of-bounds record index must not read past table");
    }

    #[test]
    fn aeon_list_focus_and_foreign_customize_window_guard() {
        let mem = Fake::default();
        mem.aeon_menu(0x80);
        // sub-command answered (+0x45 = 1) and summon list open -> FOCUS_AEON_LIST
        mem.u8(SUB + 0x45, 1);
        mem.win(SUMMON_WINDOW, 0x0190_0300, CTRL_SUMMON, 3, 0);
        let s = read(&mem, 6);
        assert_eq!(s.focus, FOCUS_AEON_LIST);
        assert_eq!(s.row_count, 3);
        assert_eq!((s.rows[0].id, s.rows[1].id, s.rows[2].id), (8, 9, 10));
        // sub-command waiting (+0x45 = 0) -> FOCUS_AEON_COMMANDS even while summon window stays open
        mem.u8(SUB + 0x45, 0);
        assert_eq!(read(&mem, 7).focus, FOCUS_AEON_COMMANDS);

        // Customize: recycled KAIZOU_LIST_WINDOW with foreign ctrl stays on FOCUS_CUSTOMIZE_GEAR
        let cm = Fake::default();
        cm.u32(MENU_MAIN_MASK, 1 << SLOT_CUSTOMIZE);
        cm.u32(MENU_SLOTS + 4 * u32::from(SLOT_CUSTOMIZE), REC);
        cm.win(KAIZOU_WINDOW, SUB, CTRL_KAIZOU, 2, 0);
        cm.win(KAIZOU_LIST_WINDOW, GROW_W, 0x0012_3456, 3, 0);
        assert_eq!(read(&cm, 8).focus, FOCUS_CUSTOMIZE_GEAR);
        cm.u32(GROW_W + 0xc, CTRL_KAIZOU_LIST);
        assert_eq!(read(&cm, 9).focus, FOCUS_CUSTOMIZE_LIST);
    }

    #[test]
    fn long_lists_window_around_cursor() {
        let mem = Fake::default();
        mem.aeon_menu(0x80);
        mem.grow_table();
        mem.win(SUMMON_GROW_WINDOW, GROW_W, CTRL_GROW, 80, 75);
        mem.u16(GROW_W + 0x32, 70);
        for i in 0..80u32 {
            let at = MENU_ITEM_LIST + 4 * i;
            mem.u16(at, 0x3000 + i as u16);
            mem.u8(at + 2, 4);
            mem.u8(at + 3, 0xff);
        }
        let s = read(&mem, 10);
        assert_eq!(s.row_count as usize, MAX_ROWS);
        assert_eq!(s.row_base, 16);
        assert_eq!(s.rows[0].id, 0x3010);
        assert_eq!(s.rows[75 - 16].id, 0x3000 + 75);
        let b = encode(&s);
        assert_eq!(u16::from_le_bytes([b[100], b[101]]), 16);
    }

    #[test]
    fn gain_functions_match_the_game() {
        let mem = Fake::default();
        let o = Overlay::new(&mem);
        // HP: trunc(sqrt(v) / 4 + 16); MP: trunc(2 sqrt(v) / 3 + 10); the rest half, at least 1
        assert_eq!(grow_need(&o, GAIN_HP, 8, 400), Some(21));
        assert_eq!(grow_need(&o, GAIN_MP, 8, 36), Some(14));
        assert_eq!(grow_need(&o, GAIN_HALF[0], 8, 31), Some(15));
        assert_eq!(grow_need(&o, GAIN_HALF[3], 9, 1), Some(1));
        assert_eq!(grow_need(&o, GAIN_HALF[3], 9, 250), Some(99), "clamped to 99");
        assert_eq!(grow_need(&o, GAIN_HALF[1], 3, 10), Some(99), "a non-aeon pays 100, clamped");
        assert_eq!(grow_need(&o, 0x0040_0000, 8, 10), None);
    }

    #[test]
    fn stats_carry_value_limit_sphere_and_price() {
        let mem = Fake::default();
        mem.aeon_menu(0x80); // aeon 9 shown
        mem.grow_table();
        mem.u32(SUMMON_GROW_MAX, 2);
        let ply = PLY_SAVE + 9 * PLY_SAVE_SIZE;
        // stat 0: HP, u32 at +0x14 of the save, limit 99999, gain HP
        mem.u16(STAT_TABLE + 0xc, 0x14);
        mem.u32(STAT_TABLE + 0x10, 4);
        mem.u32(STAT_TABLE + 0x14, 99_999);
        mem.u32(STAT_TABLE + 0x18, GAIN_HP);
        mem.u32(ply + 0x14, 400);
        // stat 2: strength, u8 at +0x40, at its limit 255
        let d2 = STAT_TABLE + 2 * STAT_ROW;
        mem.u16(d2 + 0xc, 0x40);
        mem.u32(d2 + 0x10, 1);
        mem.u32(d2 + 0x14, 255);
        mem.u32(d2 + 0x18, GAIN_HALF[0]);
        mem.u8(ply + 0x40, 255);
        // growth records 2 (HP) and 4 (strength): sphere and rise
        let rec = |k: u32| TABLE + 0x100 + 8 * k;
        mem.u16(rec(2) + 4, 0x2046);
        mem.u8(rec(2) + 6, 20);
        mem.u16(rec(4) + 4, 0x2047);
        mem.u8(rec(4) + 6, 1);
        let s = read(&mem, 1);
        let hp = s.stats[0];
        assert_eq!((hp.value, hp.limit, hp.item, hp.rise, hp.need), (400, 99_999, 0x2046, 20, 21));
        assert_eq!(hp.flags, STAT_GROWS | STAT_KNOWN);
        let st = s.stats[2];
        assert_eq!((st.value, st.item, st.need), (255, 0x2047, 99));
        assert_eq!(st.flags, STAT_KNOWN, "at its limit: does not grow");
        assert_eq!(&s.roster[..4], &[8, 9, 10, 0xff]);
        let b = encode(&s);
        let at = EXT_STATS;
        assert_eq!(u32::from_le_bytes([b[at], b[at + 1], b[at + 2], b[at + 3]]), 400);
        assert_eq!((u16::from_le_bytes([b[at + 8], b[at + 9]]), b[at + 10], b[at + 11]), (0x2046, 21, 20));
        assert_eq!(b[at + 13], STAT_GROWS | STAT_KNOWN);
        assert_eq!(&b[EXT_AEON + 8..EXT_AEON + 12], &[8, 9, 10, 0xff]);
    }

    #[test]
    fn the_yes_no_window_only_while_the_menu_waits_on_it() {
        const W: u32 = 0x0190_0400;
        const YES: u32 = 0x0190_0500;
        let mem = Fake::default();
        mem.aeon_menu(0x80);
        mem.u32(YES_NO_WINDOW, W);
        mem.u32(W + 0x28, 2);
        mem.u16(W + 0x48, 1);
        mem.u32(W + 0x58, YES);
        mem.u32(W + 0x5c, YES);
        mem.put(YES, &[0x50, 0x51, 0]);
        assert!(!read(&mem, 1).dialog.present, "state 0xd does not ask");
        mem.u32(REC + 0x1c, 0x1d); // TkMenuCtrlSummon waits on a stat's yes/no
        let s = read(&mem, 2);
        assert!(s.dialog.present && s.dialog.choices);
        assert_eq!((s.dialog.state, s.dialog.cursor), (2, 1));
        assert_eq!(s.dialog.yes, vec![0x50, 0x51]);
        let b = encode(&s);
        let d = EXT_DIALOG;
        assert_eq!((b[d], b[d + 1], b[d + 2], b[d + 6]), (1, 1, 2, 2));
        assert_eq!(i16::from_le_bytes([b[d + 4], b[d + 5]]), 1);
        assert_eq!(&b[d + 8 + DIALOG_TEXT..d + 10 + DIALOG_TEXT], &[0x50, 0x51]);
        mem.u8(W + 0x41, 1); // closing
        assert!(!read(&mem, 3).dialog.present);
        mem.u8(W + 0x41, 0);
        mem.u32(W + 0x28, 0); // idle
        assert!(!read(&mem, 4).dialog.present);
    }

    #[test]
    fn encode_v3_gear_and_row_extras() {
        let mut s = ExtraMenusState { aeon_model: 0x1234, kaizou_state: 7, command_ids: 2, ..ExtraMenusState::default() };
        s.commands[1] = 0x3021;
        s.overdrives[0] = 0x3080;
        s.row_ext[3] = RowExt {
            abilities: [0x8000, 0xff, 0xff, 0xff],
            slots: 2,
            equipped_by: 1,
            gear_flags: 4,
            owned: 9,
            owner_chr: 2,
            sell_price: 12_345,
        };
        s.gear = Gear { valid: true, id: 0x40, row: s.row_ext[3], name: 0x21, character: 2, kana: 0, kind: 1 };
        let b = encode(&s);
        assert_eq!(BYTES, 3300);
        assert_eq!(u16::from_le_bytes([b[4], b[5]]), 3);
        assert_eq!(u16::from_le_bytes([b[EXT_AEON], b[EXT_AEON + 1]]), 0x1234);
        assert_eq!((b[EXT_AEON + 2], b[EXT_AEON + 3]), (7, 2));
        assert_eq!(u16::from_le_bytes([b[EXT_COMMANDS + 2], b[EXT_COMMANDS + 3]]), 0x3021);
        let od = EXT_COMMANDS + 2 * MAX_COMMANDS;
        assert_eq!(u16::from_le_bytes([b[od], b[od + 1]]), 0x3080);
        let r = EXT_ROWS + 3 * ROW_EXT_BYTES;
        assert_eq!(u16::from_le_bytes([b[r], b[r + 1]]), 0x8000);
        assert_eq!((b[r + 8], b[r + 9], b[r + 10], b[r + 11], b[r + 12]), (2, 1, 4, 9, 2));
        assert_eq!(u32::from_le_bytes([b[r + 16], b[r + 17], b[r + 18], b[r + 19]]), 12_345);
        let g = EXT_GEAR;
        assert_eq!((b[g], b[g + 1], u16::from_le_bytes([b[g + 2], b[g + 3]])), (1, 1, 0x40));
        assert_eq!((u16::from_le_bytes([b[g + 4], b[g + 5]]), b[g + 6]), (0x21, 2));
        assert_eq!((b[g + 8 + 8], b[g + 8 + 12]), (2, 2));
        assert_eq!(u32::from_le_bytes([b[g + 8 + 16], b[g + 8 + 17], b[g + 8 + 18], b[g + 8 + 19]]), 12_345);
        // an empty row extra: abilities 0xff, no wearer, no owner, sell price unknown
        let e = EXT_ROWS;
        assert_eq!((b[e], b[e + 9], b[e + 12]), (0xff, 0xff, 0xff));
        assert_eq!(u32::from_le_bytes([b[e + 16], b[e + 17], b[e + 18], b[e + 19]]), SELL_UNKNOWN);
    }

    #[test]
    fn customize_gear_reads_owner_equipped_and_sell_price() {
        let mem = Fake::default();
        // Ability price table at 0x21_0000: one segment, id 0x1e -> base price 200
        let header = [
            1, 0, 0, 0, 0, 0, 0, 0, 0x1e, 0, 0x1e, 0, 4, 0, 0, 0, 0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        ];
        mem.put(0x21_0000, &header);
        mem.put(0x21_0020, &200u32.to_le_bytes());
        let prices = GearPrices::read_shared(&Overlay::new(&mem), 0x21_0000);

        let mut ov = Overlay::new(&mem);
        let at0 = ms_get_save_weapon(&mut ov, 0x5000, 0);
        let at1 = ms_get_save_weapon(&mut ov, 0x5001, 0);
        let at2 = ms_get_save_weapon(&mut ov, 0x5002, 0);
        // Piece 0: Auron (owner 2), UNEQUIPPED (equipped_by 0xff), 2 slots, Firestrike (0x801e) -> 93 gil
        mem.put(at0, &[0x23, 0x01, 1, 0, 2, 0, 0xff, 0, 1, 16, 3, 2, 0, 0, 0x1e, 0x80, 0xff, 0, 0xff, 0, 0xff, 0]);
        // Piece 1: Tidus (owner 0), EQUIPPED by Tidus (equipped_by 0), 4 empty slots -> 25,000 gil
        mem.put(at1, &[0x24, 0x01, 1, 0, 0, 0, 0, 0, 1, 16, 3, 4, 0, 0, 0xff, 0, 0xff, 0, 0xff, 0, 0xff, 0]);
        // Piece 2: Yuna (owner 1), celestial flag 0x04 -> unsellable (0 gil), unequipped
        mem.put(at2, &[0x25, 0x01, 1, 4, 1, 0, 0xff, 0, 1, 16, 3, 4, 0, 0, 0x1e, 0x80, 0xff, 0, 0xff, 0, 0xff, 0]);

        let ov = Overlay::new(&mem);
        let e0 = gear_ext_with(&ov, at0, Some(&prices));
        assert_eq!((e0.owner_chr, e0.equipped_by, e0.slots, e0.sell_price), (2, 0xff, 2, 93));
        let e0_no_prices = gear_ext_with(&ov, at0, None);
        assert_eq!(e0_no_prices.sell_price, SELL_UNKNOWN);
        let e1 = gear_ext_with(&ov, at1, Some(&prices));
        assert_eq!((e1.owner_chr, e1.equipped_by, e1.slots, e1.sell_price), (0, 0, 4, 25_000));
        let e2 = gear_ext_with(&ov, at2, Some(&prices));
        assert_eq!((e2.owner_chr, e2.equipped_by, e2.gear_flags, e2.sell_price), (1, 0xff, 4, 0));

        // Full read_customize path: verifies both rows[i]/row_ext[i] and s.gear carry owner_chr and equipped_by
        let list_ptr: u32 = 0x0260_0000;
        mem.u32(MENU_MAIN_MASK, 1 << SLOT_CUSTOMIZE);
        mem.u32(MENU_SLOTS + 4 * u32::from(SLOT_CUSTOMIZE), REC);
        mem.win(KAIZOU_WINDOW, SUB, CTRL_KAIZOU, 3, 0);
        mem.u32(KAIZOU_WEAPONS, list_ptr);
        mem.u16(KAIZOU_WEAPON_COUNT, 3);
        mem.u16(list_ptr, 0x5000);
        mem.u16(list_ptr + 2, 0x5001);
        mem.u16(list_ptr + 4, 0x5002);
        let st = read(&mem, 42);
        assert_eq!(st.focus, FOCUS_CUSTOMIZE_GEAR);
        assert_eq!(st.row_count, 3);
        assert_eq!((st.row_ext[0].owner_chr, st.row_ext[0].equipped_by), (2, 0xff));
        assert_eq!((st.row_ext[1].owner_chr, st.row_ext[1].equipped_by), (0, 0));
        assert_eq!((st.row_ext[2].owner_chr, st.row_ext[2].equipped_by), (1, 0xff));
        assert_eq!((st.gear.character, st.gear.row.owner_chr, st.gear.row.equipped_by), (2, 2, 0xff));
    }
}
