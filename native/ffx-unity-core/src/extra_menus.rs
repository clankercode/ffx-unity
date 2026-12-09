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
use ffx_battle::save::bridge::ms_get_save_weapon;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;
use ffx_kernel::bridge::excel_data;

use crate::battle::{Overlay, Source};
use crate::formation::{read_help_bytes, read_u32_arena};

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

/// Wire format (`native/include/ffx_unity_extra_menus.h`).
pub const MAGIC: [u8; 4] = *b"FXXM";
pub const VERSION: u16 = 1;
pub const HEADER_BYTES: usize = 104;
pub const HELP_BYTES: usize = crate::formation::HELP_BYTES;
pub const LABELS: usize = 16;
pub const LABEL_BYTES: usize = 32;
pub const ROW_BYTES: usize = 12;
pub const MAX_ROWS: usize = 64;
pub const WINDOWS: usize = 4;
pub const BYTES: usize = HEADER_BYTES + HELP_BYTES + LABELS * LABEL_BYTES + ROW_BYTES * MAX_ROWS;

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

/// Labels: 0..3 the aeon command rows, 3..13 the stat names.
pub const LABEL_COMMANDS: usize = 0;
pub const LABEL_STATS: usize = 3;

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
fn table_record<S: Source>(mem: &Overlay<'_, S>, table: u32, index: u8) -> u32 {
    let t = mem.read::<u32>(table);
    if t == 0 || index == 0xff {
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
    if u32::from(index) >= count {
        return 0;
    }
    let first = excel_data(mem, 0, t).0;
    if first == 0 {
        return 0;
    }
    first.wrapping_add(8 * u32::from(index))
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

fn item_rows<S: Source>(mem: &Overlay<'_, S>, s: &mut ExtraMenusState, win: Window, table: u32) {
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
        let rec = table_record(mem, table, r.value);
        if rec != 0 {
            r.item = mem.read::<u16>(rec.wrapping_add(4));
            r.need = mem.read::<u8>(rec.wrapping_add(6));
            r.flags |= ROW_ITEM;
        }
    }
    #[allow(clippy::cast_possible_truncation)] // at most 512 / 64
    {
        s.row_base = base as u16;
        s.row_count = n as u8;
    }
}

fn read_aeons<S: Source>(mem: &Overlay<'_, S>, s: &mut ExtraMenusState, kana: u32) {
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

fn read_customize<S: Source>(mem: &mut Overlay<'_, S>, s: &mut ExtraMenusState, kana: u8) {
    s.windows[0] = window(mem, KAIZOU_WINDOW, Some(CTRL_KAIZOU));
    s.windows[2] = window(mem, KAIZOU_LIST_WINDOW, Some(CTRL_KAIZOU_LIST));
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
    for (i, r) in s.rows.iter_mut().take(n).enumerate() {
        #[allow(clippy::cast_possible_truncation)] // at most 512
        let id = mem.read::<u16>(list.wrapping_add(2 * (base + i) as u32));
        r.id = id;
        let rec = ms_get_save_weapon(mem, u32::from(id), 0);
        if rec != 0 && mem.read::<u8>(rec.wrapping_add(2)) != 0 {
            r.gear_name = mem.read::<u16>(rec);
            r.gear_character = mem.read::<u8>(rec.wrapping_add(4));
            r.gear_kana = kana;
            r.kind = mem.read::<u8>(rec.wrapping_add(5)); // 0 weapon, else armour
            r.flags |= ROW_GEAR;
        }
    }
    #[allow(clippy::cast_possible_truncation)] // at most 512 / 64
    {
        s.row_base = base as u16;
        s.row_count = n as u8;
    }
}

/// Reads the state (read-only through the overlay).
#[must_use]
pub fn read<S: Source>(source: &S, update: u32) -> ExtraMenusState {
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
        SLOT_AEONS => read_aeons(&mem, &mut s, kana),
        #[allow(clippy::cast_possible_truncation)] // 0 or 1
        SLOT_CUSTOMIZE => read_customize(&mut mem, &mut s, kana as u8),
        _ => {}
    }
    let help = mem.read::<u32>(MENU_HELP_MESSAGE);
    if help != 0 {
        s.help_len = read_help_bytes(&mem, help, &mut s.help);
    }
    s
}

/// Encodes `s` into the fixed `"FXXM"` v1 record.
#[must_use]
pub fn encode(s: &ExtraMenusState) -> [u8; BYTES] {
    let mut b = [0u8; BYTES];
    b[0..4].copy_from_slice(&MAGIC);
    b[4..6].copy_from_slice(&VERSION.to_le_bytes());
    #[allow(clippy::cast_possible_truncation)] // 1512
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
    b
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
        let s = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| read(&arena, snap.update)))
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
}
