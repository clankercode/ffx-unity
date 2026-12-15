// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B162, status-page).

//! Read-only readers for FFX's Triangle › Status (`MainMask` bit 6 = `0x40`,
//! slot 6 `TkMenuCtrlStatus` `0x008d1e00`) and Triangle › Overdrive (`MainMask`
//! bit 21 = `0x200000`, slot 21 `TkMenuCtrlLimit` `0x008d0460`) pages.
//!
//! Runs as an update-boundary observer on the game's main thread. While neither
//! bit is set in `g_TkMenuMainActiveMask`, it stays lock-free and allocates
//! nothing. Never writes to guest memory.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex, OnceLock, PoisonError, Weak};

use ffx_battle::actor::bridge::ms_get_chr;
use ffx_battle::menu::bridge::{
    PLY_ROM, STATUS_ROM, ms_menu_get_help, ms_menu_get_text,
};
use ffx_battle::menu::next_ap;
use ffx_battle::save::bridge::{ms_get_save_command, ms_get_save_ply_join, ms_get_save_weapon};
use ffx_battle::save_param::bridge::chr_ability_map;
use ffx_battle::state::bridge::STATUS as BATTLE_STATUS;
use ffx_bridge::Mem;
use ffx_host::arena::Arena;
use ffx_host::exec::Shared;
use ffx_kernel::bridge::{A_ABILITY, COMMAND, excel_data};

use crate::battle::{Overlay, Source};
use crate::items::GearEntry;

/// `g_TkMenuMainActiveMask`.
const MENU_MAIN_MASK: u32 = 0x0184_08ec;
const STATUS_MENU_BIT: u32 = 1 << 6;
const OVERDRIVE_MENU_BIT: u32 = 1 << 21;
const WATCHED_BITS: u32 = STATUS_MENU_BIT | OVERDRIVE_MENU_BIT;

/// `g_TkMenuSlots` (`0x01840888`, 25 `u32` pointers).
const MENU_SLOT_STATUS: u32 = 0x0184_0888 + 6 * 4;
const MENU_SLOT_OVERDRIVE: u32 = 0x0184_0888 + 21 * 4;

/// Party list & current player in Triangle menu (`party_picker.rs`).
const MENU_MAIN_IGNORE_JOIN: u32 = 0x0184_0870;
const MENU_PLAYERS: u32 = 0x0184_1c14;
const MENU_PLAYER_LIST_MAX: u32 = 0x0184_1c1c;
const MENU_PLAYER_LIST_MAX2: u32 = 0x0184_1c20;
const MENU_CURRENT_PLAYER_POS: u32 = 0x0184_1c28;
const MENU_HELP_MESSAGE: u32 = 0x0184_1c00;

/// Overdrive menu windows and list (`tk.rs`: `TkMenuCtrlLimit`).
const LIMIT_WINDOW: u32 = 0x0186_a714;
const LIMIT_WINDOW2: u32 = 0x0186_a718;
const SUB_CMD_WINDOW: u32 = 0x023c_c128;
const MENU_ITEM_LIST: u32 = 0x0159_7770;
const MN2_OVERDRIVE_ORDER: u32 = 0x00c8_765c;

/// `g_SaveData` menu flags (`+3` bit = kana) and `ply_save` array.
const SAVE_MENU: u32 = 0x0113_079c;
const PLY_SAVE: u32 = 0x0113_205c;
const PLY_SAVE_SIZE: u32 = 0x94;
const MAX_PLY_SAVE: u8 = 18;
const MAX_TEXT_BYTES: u32 = 256;
const MAX_STATUS_ROM_SCAN: usize = 512;

/// Status wire constants (`native/include/ffx_unity_status_overdrive.h`).
pub const STATUS_MAGIC: [u8; 4] = *b"FXST";
pub const STATUS_VERSION: u16 = 1;
pub const STATUS_HEADER_BYTES: usize = 104;
pub const MAX_SUB_COMMANDS: usize = 48;
pub const MAX_STATUS_NAMES: usize = 48;

pub const ST_FLAG_OPEN: u16 = 0x0001;
pub const ST_FLAG_INPUT_READY: u16 = 0x0002;
pub const ST_FLAG_HAS_WEAPON: u16 = 0x0004;
pub const ST_FLAG_HAS_ARMOR: u16 = 0x0008;
pub const ST_FLAG_SLV_MAXED: u16 = 0x0010;
pub const ST_FLAG_IS_AEON: u16 = 0x0020;
pub const ST_FLAG_IN_SUB_PAGE: u16 = 0x0040;

/// Overdrive wire constants (`native/include/ffx_unity_status_overdrive.h`).
pub const OVERDRIVE_MAGIC: [u8; 4] = *b"FXOL";
pub const OVERDRIVE_VERSION: u16 = 1;
pub const OVERDRIVE_HEADER_BYTES: usize = 48;
pub const MAX_OVERDRIVE_MODES: usize = 20;
pub const MAX_OVERDRIVE_TECHS: usize = 32;
pub const LEARNABLE_MODE_COUNT: u8 = 17;

pub const OD_FLAG_OPEN: u16 = 0x0001;
pub const OD_FLAG_INPUT_READY: u16 = 0x0002;
pub const OD_FLAG_LIST_SCROLLING: u16 = 0x0004;
pub const OD_FLAG_IS_AEON: u16 = 0x0008;
pub const OD_FLAG_IS_YUNA_AEONS: u16 = 0x0010;

pub const OD_FOCUS_TRANSITION: u8 = 0;
pub const OD_FOCUS_BAR: u8 = 1;
pub const OD_FOCUS_OVERDRIVES: u8 = 2;
pub const OD_FOCUS_MODES: u8 = 3;

pub const MODE_FLAG_LEARNED: u8 = 0x01;
pub const MODE_FLAG_SELECTED: u8 = 0x02;
pub const MODE_FLAG_LEARNABLE: u8 = 0x04;

pub const TECH_KIND_GAP: u8 = 0;
pub const TECH_KIND_COMMAND: u8 = 1;
pub const TECH_KIND_AEON: u8 = 2;

/// Default order of the 17 Overdrive modes if `MN2_OVERDRIVE_ORDER` is zeroed
/// in a synthetic test.
const FALLBACK_OVERDRIVE_ORDER: [u8; 17] = [
    0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16,
];

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct StatusNameEntry {
    pub menu1_id: u16,
    pub text: Vec<u8>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct StatusPageState {
    pub update: u32,
    pub flags: u16,
    pub chr_id: u8,
    pub sub_page: i8,
    pub ctrl_state: u32,
    pub main_mask: u32,
    pub hp: u32,
    pub max_hp: u32,
    pub base_max_hp: u32,
    pub mp: u32,
    pub max_mp: u32,
    pub base_max_mp: u32,
    pub total_ap: u32,
    pub ap_toward_next: u32,
    pub next_slv_total_ap: u32,
    pub next_slv_remaining: u32,
    pub slv_available: u8,
    pub slv_spent: u8,
    pub limit_mode: u8,
    pub limit_charge: u8,
    pub limit_charge_max: u8,
    pub member_count: u8,
    pub elem_strike: u8,
    pub elem_absorb: u8,
    pub elem_immune: u8,
    pub elem_resist: u8,
    pub elem_weak: u8,
    pub effective_stats: [u8; 8],
    pub base_stats: [u8; 8],
    pub stat_boost_pct: [i16; 10],
    pub auto_status_perm: u16,
    pub auto_status_temp: u16,
    pub auto_status_extra: u16,
    pub active_status_perm: u16,
    pub active_status_temp: u16,
    pub active_status_extra: u16,
    pub sos_status_perm: u16,
    pub sos_status_temp: u16,
    pub sos_status_extra: u16,
    pub weapon: GearEntry,
    pub armor: GearEntry,
    pub status_resist: [u8; 25],
    pub status_resist_extra: u16,
    pub skill_learned: u16,
    pub skill_total: u16,
    pub special_learned: u16,
    pub special_total: u16,
    pub white_learned: u16,
    pub white_total: u16,
    pub black_learned: u16,
    pub black_total: u16,
    pub overdrive_learned: u16,
    pub overdrive_total: u16,
    pub auto_ability_count: u16,
    pub sub_commands: Vec<u16>,
    pub mode_name: Vec<u8>,
    pub weapon_caption: Vec<u8>,
    pub armor_caption: Vec<u8>,
    pub none_caption: Vec<u8>,
    pub sub_page_title: Vec<u8>,
    pub status_names: Vec<StatusNameEntry>,
}

impl Default for StatusPageState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            chr_id: 0xff,
            sub_page: -1,
            ctrl_state: 0,
            main_mask: 0,
            hp: 0,
            max_hp: 0,
            base_max_hp: 0,
            mp: 0,
            max_mp: 0,
            base_max_mp: 0,
            total_ap: 0,
            ap_toward_next: 0,
            next_slv_total_ap: 0,
            next_slv_remaining: 0,
            slv_available: 0,
            slv_spent: 0,
            limit_mode: 0,
            limit_charge: 0,
            limit_charge_max: 0,
            member_count: 0,
            elem_strike: 0,
            elem_absorb: 0,
            elem_immune: 0,
            elem_resist: 0,
            elem_weak: 0,
            effective_stats: [0; 8],
            base_stats: [0; 8],
            stat_boost_pct: [0; 10],
            auto_status_perm: 0,
            auto_status_temp: 0,
            auto_status_extra: 0,
            active_status_perm: 0,
            active_status_temp: 0,
            active_status_extra: 0,
            sos_status_perm: 0,
            sos_status_temp: 0,
            sos_status_extra: 0,
            weapon: GearEntry::default(),
            armor: GearEntry::default(),
            status_resist: [0; 25],
            status_resist_extra: 0,
            skill_learned: 0,
            skill_total: 0,
            special_learned: 0,
            special_total: 0,
            white_learned: 0,
            white_total: 0,
            black_learned: 0,
            black_total: 0,
            overdrive_learned: 0,
            overdrive_total: 0,
            auto_ability_count: 0,
            sub_commands: Vec::new(),
            mode_name: Vec::new(),
            weapon_caption: Vec::new(),
            armor_caption: Vec::new(),
            none_caption: Vec::new(),
            sub_page_title: Vec::new(),
            status_names: Vec::new(),
        }
    }
}

#[derive(Debug, Clone, PartialEq, Eq, Default)]
pub struct OverdriveModeEntry {
    pub mode_id: u8,
    pub flags: u8,
    pub game_list_index: i8,
    pub remaining: u16,
    pub required: u16,
    pub name: Vec<u8>,
    pub help: Vec<u8>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default)]
pub struct OverdriveTechEntry {
    pub id: u16,
    pub kind: u8,
    pub learned: u8,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct OverdriveMenuState {
    pub update: u32,
    pub flags: u16,
    pub focus: u8,
    pub chr_id: u8,
    pub ctrl_state: u32,
    pub main_mask: u32,
    pub bar_cursor: i8,
    pub selected_mode: u8,
    pub limit_charge: u8,
    pub limit_charge_max: u8,
    pub obtained_modes: u32,
    pub list_cursor: i16,
    pub list_top: i16,
    pub list_visible_rows: u16,
    pub list_total: u16,
    pub learned_mode_count: u8,
    pub member_count: u8,
    pub modes: Vec<OverdriveModeEntry>,
    pub techs: Vec<OverdriveTechEntry>,
    pub bar_labels: [Vec<u8>; 2],
    pub category_name: Vec<u8>,
    pub help: Vec<u8>,
}

impl Default for OverdriveMenuState {
    fn default() -> Self {
        Self {
            update: 0,
            flags: 0,
            focus: OD_FOCUS_TRANSITION,
            chr_id: 0xff,
            ctrl_state: 0,
            main_mask: 0,
            bar_cursor: -1,
            selected_mode: 0,
            limit_charge: 0,
            limit_charge_max: 0,
            obtained_modes: 0,
            list_cursor: -1,
            list_top: 0,
            list_visible_rows: 7,
            list_total: 0,
            learned_mode_count: 0,
            member_count: 0,
            modes: Vec::new(),
            techs: Vec::new(),
            bar_labels: [Vec::new(), Vec::new()],
            category_name: Vec::new(),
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

/// Lane B189: [`read_plain_text`] for the aeon preview's captions.
pub(crate) fn plain_text<S: Source>(mem: &Overlay<'_, S>, addr: u32) -> Vec<u8> {
    read_plain_text(mem, addr)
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

fn current_player_and_count<S: Source>(mem: &Overlay<'_, S>) -> (u8, u8) {
    let ignore_join = mem.read::<u32>(MENU_MAIN_IGNORE_JOIN) != 0;
    let count_addr = if ignore_join {
        MENU_PLAYER_LIST_MAX2
    } else {
        MENU_PLAYER_LIST_MAX
    };
    let count = mem.read::<i32>(count_addr).clamp(0, 8) as u8;
    let pos = mem.read::<i32>(MENU_CURRENT_PLAYER_POS);
    let chr = if pos >= 0 && (pos as u8) < count {
        mem.read::<u8>(MENU_PLAYERS.wrapping_add(pos as u32))
    } else if count > 0 {
        mem.read::<u8>(MENU_PLAYERS)
    } else {
        0xff
    };
    (chr, count)
}

fn read_gear_slot<S: Source>(mem: &mut Overlay<'_, S>, slot: u8, kana: u8) -> Option<GearEntry> {
    if slot == 0xff {
        return None;
    }
    let rec = ms_get_save_weapon(mem, u32::from(slot), 0);
    if rec == 0 {
        return None;
    }
    let in_use = mem.read::<u8>(rec.wrapping_add(2));
    if in_use == 0 {
        return None;
    }
    let owner = mem.read::<u8>(rec.wrapping_add(4));
    let armor = mem.read::<u8>(rec.wrapping_add(5));
    let equipped_by = mem.read::<u8>(rec.wrapping_add(6));
    let name = mem.read::<u16>(rec);
    let mut flags = crate::items::GEAR_OCCUPIED;
    if armor != 0 {
        flags |= crate::items::GEAR_ARMOR;
    }
    if equipped_by != 0xff {
        flags |= crate::items::GEAR_EQUIPPED;
    }
    Some(GearEntry {
        slot_id: u16::from(slot),
        flags,
        owner_chr: owner,
        gear_name_rec: pack_gear_name(name, owner, kana),
        equipped_by,
        slots: mem.read::<u8>(rec.wrapping_add(0xb)),
        power: mem.read::<u8>(rec.wrapping_add(9)),
        crit: mem.read::<u8>(rec.wrapping_add(0xa)),
        abilities: [
            mem.read::<u16>(rec.wrapping_add(0x0e)),
            mem.read::<u16>(rec.wrapping_add(0x10)),
            mem.read::<u16>(rec.wrapping_add(0x12)),
            mem.read::<u16>(rec.wrapping_add(0x14)),
        ],
    })
}

/// Scans `STATUS_ROM` for Overdrive commands of `chr_id` (`a == chr_id && b == 0`) that `chr_id` has learnt
/// (`MsGetSaveCommand(chr_id, id) != 0`), writing up to `out.len()` IDs into `out` and returning how many were
/// written. Shared by Triangle › Overdrive (`read_overdrive`) and the Ronso Rage reader (`crate::ronso`).
pub(crate) fn learned_overdrives_into<S: Source>(
    mem: &mut Overlay<'_, S>,
    chr_id: u8,
    out: &mut [u16],
) -> usize {
    let rom = STATUS_ROM.get(mem);
    if rom == 0 || out.is_empty() {
        return 0;
    }
    let (list, _) = excel_data(mem, 0, rom);
    if list == 0 {
        return 0;
    }
    let mut n = 0usize;
    let chr_i32 = i32::from(chr_id);
    for i in 0..MAX_STATUS_ROM_SCAN {
        let at = list.wrapping_add((i as u32) * 4);
        let a = mem.read::<u8>(at);
        if a == 0xff {
            break;
        }
        let b = mem.read::<u8>(at.wrapping_add(1));
        if a == chr_id && b == 0 {
            let id = mem.read::<u16>(at.wrapping_add(2));
            if ms_get_save_command(mem, chr_i32, u32::from(id)) != 0 {
                out[n] = id;
                n += 1;
                if n >= out.len() {
                    break;
                }
            }
        }
    }
    n
}

fn scan_status_rom_commands<S: Source>(
    mem: &Overlay<'_, S>,
    a_match: u8,
    b_match: u8,
) -> Vec<u16> {
    let rom = STATUS_ROM.get(mem);
    if rom == 0 {
        return Vec::new();
    }
    let (list, _) = excel_data(mem, 0, rom);
    if list == 0 {
        return Vec::new();
    }
    let mut out = Vec::new();
    for i in 0..MAX_STATUS_ROM_SCAN {
        let at = list.wrapping_add((i as u32) * 4);
        let a = mem.read::<u8>(at);
        if a == 0xff {
            break;
        }
        let b = mem.read::<u8>(at.wrapping_add(1));
        if a == a_match && b == b_match {
            out.push(mem.read::<u16>(at.wrapping_add(2)));
        }
    }
    out
}

fn count_group_learned<S: Source>(
    mem: &mut Overlay<'_, S>,
    chr: i32,
    a_match: u8,
    b_match: u8,
) -> (u16, u16) {
    let cmds = scan_status_rom_commands(mem, a_match, b_match);
    let mut learned = 0u16;
    for &id in &cmds {
        if ms_get_save_command(mem, chr, u32::from(id)) != 0 {
            learned = learned.saturating_add(1);
        }
    }
    (learned, cmds.len().min(u16::MAX as usize) as u16)
}

/// Number of playable party characters (`0..8`) with Sphere Levels and AP curves in `PLY_ROM`.
pub const PARTY_AP_COUNT: usize = 8;

/// One playable character's S.Lv AP progress (`ply_save` `+0x18`, `+0x3b`, `+0x3c`, and `MsGetNextAP`).
#[derive(Debug, Clone, Copy, Default, PartialEq, Eq)]
#[repr(C)]
pub struct PartyApEntry {
    pub ap_toward_next: u32,
    pub next_slv_total_ap: u32,
    pub slv_available: u8,
    pub slv_spent: u8,
    pub _pad: [u8; 2],
}

const _: () = assert!(std::mem::size_of::<PartyApEntry>() == 12);
const _: () = assert!(std::mem::align_of::<PartyApEntry>() == 4);

/// Reads AP toward the next Sphere Level and the AP required for it (`MsGetNextAP`) for all 8 playable characters.
/// Returns `None` while `PLY_ROM` is not mapped/loaded yet. Read-only and allocation-free.
#[must_use]
pub fn read_party_ap_progress<S: Source>(source: &S) -> Option<[PartyApEntry; PARTY_AP_COUNT]> {
    let mem = Overlay::new(source);
    if PLY_ROM.get(&mem) == 0 {
        return None;
    }
    let mut out = [PartyApEntry::default(); PARTY_AP_COUNT];
    for (idx, slot) in out.iter_mut().enumerate() {
        let chr = idx as u8;
        let ply = PLY_SAVE.wrapping_add(u32::from(chr).wrapping_mul(PLY_SAVE_SIZE));
        let ap_toward_next = mem.read::<u32>(ply.wrapping_add(0x18));
        let slv_available = mem.read::<u8>(ply.wrapping_add(0x3b));
        let slv_spent = mem.read::<u8>(ply.wrapping_add(0x3c));
        let slv_sum = i32::from(slv_available) + i32::from(slv_spent);
        let next_slv_total_ap = compute_next_ap_readonly(&mem, chr, slv_sum);
        *slot = PartyApEntry {
            ap_toward_next,
            next_slv_total_ap,
            slv_available,
            slv_spent,
            _pad: [0; 2],
        };
    }
    Some(out)
}

fn compute_next_ap_readonly<S: Source>(mem: &Overlay<'_, S>, chr: u8, slv_sum: i32) -> u32 {
    let table = PLY_ROM.get(mem);
    if table == 0 {
        return 0;
    }
    let (r, _) = excel_data(mem, i32::from(chr), table);
    if r == 0 {
        return 0;
    }
    let raw = if slv_sum > 100 {
        mem.read::<i32>(r.wrapping_add(0x14))
    } else {
        let cubic = i32::from(mem.read::<u8>(r.wrapping_add(0x11)));
        let quad = i32::from(mem.read::<u8>(r.wrapping_add(0x12)));
        let lin = i32::from(mem.read::<u8>(r.wrapping_add(0x13)));
        next_ap(slv_sum, cubic, quad, lin)
    };
    raw.max(0) as u32
}

fn push_status_name<S: Source>(
    mem: &Overlay<'_, S>,
    kana: u32,
    menu1_id: u16,
    out: &mut Vec<StatusNameEntry>,
) {
    if out.len() >= MAX_STATUS_NAMES || out.iter().any(|e| e.menu1_id == menu1_id) {
        return;
    }
    let addr = ms_menu_get_text(mem, 1, u32::from(menu1_id), kana);
    let text = read_plain_text(mem, addr);
    if !text.is_empty() {
        out.push(StatusNameEntry { menu1_id, text });
    }
}

/// Reads a command's localized name from `ffx_kernel::bridge::COMMAND` (matches `TkMn2GetCommandName`).
fn command_name_text<S: Source>(mem: &Overlay<'_, S>, id: u16, kana: u32) -> Vec<u8> {
    let table = COMMAND.get(mem);
    if table == 0 {
        return Vec::new();
    }
    let (record, strings) = excel_data(mem, i32::from(id & 0x0fff), table);
    if record == 0 || strings == 0 {
        return Vec::new();
    }
    let off = mem.read::<u16>(record.wrapping_add(kana * 4));
    read_plain_text(mem, strings.wrapping_add(u32::from(off)))
}

/// Reads the Status page's full state from guest memory (read-only).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn read_status<S: Source>(source: &S, update: u32, _language: u8) -> StatusPageState {
    let mut mem = Overlay::new(source);
    let mut s = StatusPageState {
        update,
        ..StatusPageState::default()
    };

    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    if (mask & STATUS_MENU_BIT) == 0 {
        return s;
    }
    let ctrl_ptr = mem.read::<u32>(MENU_SLOT_STATUS);
    if ctrl_ptr == 0 {
        return s;
    }

    s.flags |= ST_FLAG_OPEN;
    s.main_mask = mask;
    s.ctrl_state = mem.read::<u32>(ctrl_ptr.wrapping_add(0x1c));

    s.sub_page = match s.ctrl_state {
        6 => 0,
        8 => 1,
        10 => 2,
        12 => 3,
        14 => 4,
        _ => -1,
    };
    if s.sub_page >= 0 {
        s.flags |= ST_FLAG_IN_SUB_PAGE;
    }
    if s.ctrl_state == 4 || matches!(s.ctrl_state, 6 | 8 | 10 | 12 | 14) {
        s.flags |= ST_FLAG_INPUT_READY;
    }

    let (chr_id, member_count) = current_player_and_count(&mem);
    s.chr_id = chr_id;
    s.member_count = member_count;
    if chr_id >= MAX_PLY_SAVE {
        return s;
    }
    if chr_id >= 8 {
        s.flags |= ST_FLAG_IS_AEON;
    }

    let kana = (mem.read::<u32>(SAVE_MENU) >> 3) & 1;
    let ply = PLY_SAVE.wrapping_add(u32::from(chr_id).wrapping_mul(PLY_SAVE_SIZE));

    s.hp = mem.read::<u32>(ply.wrapping_add(0x1c));
    s.mp = mem.read::<u32>(ply.wrapping_add(0x20));
    s.max_hp = mem.read::<u32>(ply.wrapping_add(0x24));
    s.max_mp = mem.read::<u32>(ply.wrapping_add(0x28));
    s.total_ap = mem.read::<u32>(ply.wrapping_add(0x14));
    s.ap_toward_next = mem.read::<u32>(ply.wrapping_add(0x18));
    s.limit_mode = mem.read::<u8>(ply.wrapping_add(0x38));
    s.limit_charge = mem.read::<u8>(ply.wrapping_add(0x39));
    s.limit_charge_max = mem.read::<u8>(ply.wrapping_add(0x3a));
    s.slv_available = mem.read::<u8>(ply.wrapping_add(0x3b));
    s.slv_spent = mem.read::<u8>(ply.wrapping_add(0x3c));
    if s.slv_available >= 99 {
        s.flags |= ST_FLAG_SLV_MAXED;
    }

    for (k, slot) in s.effective_stats.iter_mut().enumerate() {
        *slot = mem.read::<u8>(ply.wrapping_add(0x2f + k as u32));
    }

    // Next S.Lv AP calculation (matching MsGetNextAP / MsGetSaveNextAP).
    if chr_id < 8 {
        let slv_sum = i32::from(s.slv_available) + i32::from(s.slv_spent);
        let req = compute_next_ap_readonly(&mem, chr_id, slv_sum);
        s.next_slv_total_ap = req;
        s.next_slv_remaining = if s.slv_available >= 99 {
            0
        } else {
            req.saturating_sub(s.ap_toward_next)
        };
    }

    // Equipped weapon & armour.
    let wpn_slot = mem.read::<u8>(ply.wrapping_add(0x2d));
    let arm_slot = mem.read::<u8>(ply.wrapping_add(0x2e));
    if let Some(w) = read_gear_slot(&mut mem, wpn_slot, kana as u8) {
        s.flags |= ST_FLAG_HAS_WEAPON;
        s.weapon = w;
    }
    if let Some(a) = read_gear_slot(&mut mem, arm_slot, kana as u8) {
        s.flags |= ST_FLAG_HAS_ARMOR;
        s.armor = a;
    }

    // Accumulate auto-ability effects from equipped weapon + armour (matching MsSetSaveParam & add_auto_ability).
    let a_table = A_ABILITY.get(&mem);
    let mut auto_count = 0u16;
    let mut gear_abilities = Vec::with_capacity(8);
    let gear_pieces: [(bool, GearEntry); 2] = [
        ((s.flags & ST_FLAG_HAS_WEAPON) != 0, s.weapon),
        ((s.flags & ST_FLAG_HAS_ARMOR) != 0, s.armor),
    ];
    for (present, piece) in gear_pieces {
        if !present {
            continue;
        }
        for ab in piece.abilities {
            if ab == 0 || ab == 0xff {
                continue;
            }
            auto_count = auto_count.saturating_add(1);
            gear_abilities.push(ab);
            if a_table == 0 {
                continue;
            }
            let (r, _) = excel_data(&mem, i32::from(ab & 0x0fff), a_table);
            if r == 0 {
                continue;
            }
            // Elemental affinities (+0x11..+0x15).
            s.elem_strike |= mem.read::<u8>(r.wrapping_add(0x11));
            s.elem_absorb |= mem.read::<u8>(r.wrapping_add(0x12));
            s.elem_immune |= mem.read::<u8>(r.wrapping_add(0x13));
            s.elem_resist |= mem.read::<u8>(r.wrapping_add(0x14));
            s.elem_weak |= mem.read::<u8>(r.wrapping_add(0x15));

            // Stat percentage boosts (+0x55 amount, +0x56 bitmask: 0..7 stats, 8 HP, 9 MP).
            let pct = i16::from(mem.read::<u8>(r.wrapping_add(0x55)));
            let bits = mem.read::<u16>(r.wrapping_add(0x56));
            for (b, slot) in s.stat_boost_pct.iter_mut().enumerate() {
                if (bits & (1u16 << b)) != 0 {
                    *slot = slot.saturating_add(pct);
                }
            }

            // Status resistances (+0x3c: 25 bytes, saturated to 255; +0x60: extra resist u16).
            for (k, slot) in s.status_resist.iter_mut().enumerate() {
                let add = mem.read::<u8>(r.wrapping_add(0x3c + k as u32));
                *slot = slot.saturating_add(add);
            }
            s.status_resist_extra |= mem.read::<u16>(r.wrapping_add(0x60));

            // Auto-statuses (+0x58 perm, +0x5a temp, +0x5c extra; +0x10 bit 0 = SOS only).
            let is_sos = (mem.read::<u8>(r.wrapping_add(0x10)) & 1) != 0;
            let p_bits = mem.read::<u16>(r.wrapping_add(0x58));
            let t_bits = mem.read::<u16>(r.wrapping_add(0x5a));
            let e_bits = mem.read::<u16>(r.wrapping_add(0x5c));
            if is_sos {
                s.sos_status_perm |= p_bits;
                s.sos_status_temp |= t_bits;
                s.sos_status_extra |= e_bits;
            } else {
                s.auto_status_perm |= p_bits;
                s.auto_status_temp |= t_bits;
                s.auto_status_extra |= e_bits;
            }
        }
    }
    s.auto_ability_count = auto_count;

    // Level-free base stats WITHOUT equipment bonuses.
    if chr_id < 8 {
        let (base_v, _) = chr_ability_map(&mem, u32::from(chr_id));
        let auto_fx = mem.read::<u16>(ply.wrapping_add(0x4c));
        let hp_cap = if (auto_fx & 0x200) != 0 { 99999 } else { 9999 };
        let mp_cap = if (auto_fx & 0x400) != 0 { 9999 } else { 999 };
        s.base_max_hp = base_v[8].clamp(0, hp_cap) as u32;
        s.base_max_mp = base_v[9].clamp(0, mp_cap) as u32;
        for k in 0..8 {
            let lo = if k == 6 { 0 } else { 1 };
            s.base_stats[k] = base_v[k].clamp(lo, 255) as u8;
        }
    } else {
        s.base_max_hp = s.max_hp;
        s.base_max_mp = s.max_mp;
        s.base_stats = s.effective_stats;
    }

    // Active statuses: KO if HP == 0; plus live battle actor statuses only while in battle.
    if s.hp == 0 {
        s.active_status_perm |= 0x0001;
    }
    if BATTLE_STATUS.get(&mem) != 0 {
        let actor = ms_get_chr(&mem, u32::from(chr_id));
        if actor != 0 {
            s.active_status_perm |= mem.read::<u16>(actor.wrapping_add(0x606));
            let mut temp_mask = 0u16;
            for i in 0..13u32 {
                if mem.read::<u8>(actor.wrapping_add(0x608 + i)) != 0 {
                    temp_mask |= 1u16 << i;
                }
            }
            s.active_status_temp |= temp_mask;
            s.active_status_extra |= mem.read::<u16>(actor.wrapping_add(0x616));
        }
    }

    // Learned abilities counts (matching TkMenuGetDispCommand / TkMenuCtrlStatus / eiAbmStart:
    // 0x40 Skill, 0x41 Special, 0x45 White Magic, 0x44 Black Magic).
    const CMD_GROUP_SKILL: u8 = 0x40;
    const CMD_GROUP_SPECIAL: u8 = 0x41;
    const CMD_GROUP_WHITE_MAGIC: u8 = 0x45;
    const CMD_GROUP_BLACK_MAGIC: u8 = 0x44;
    let chr_i32 = i32::from(chr_id);
    (s.skill_learned, s.skill_total) = count_group_learned(&mut mem, chr_i32, CMD_GROUP_SKILL, 0);
    (s.special_learned, s.special_total) =
        count_group_learned(&mut mem, chr_i32, CMD_GROUP_SPECIAL, 0);
    (s.white_learned, s.white_total) =
        count_group_learned(&mut mem, chr_i32, CMD_GROUP_WHITE_MAGIC, 0);
    (s.black_learned, s.black_total) =
        count_group_learned(&mut mem, chr_i32, CMD_GROUP_BLACK_MAGIC, 0);
    if chr_id == 1 {
        let mut aeon_count = 0u16;
        for c in 8..16u32 {
            if ms_get_save_ply_join(&mem, c) != 0 {
                aeon_count += 1;
            }
        }
        s.overdrive_learned = aeon_count;
        s.overdrive_total = 8;
    } else if chr_id < 8 {
        (s.overdrive_learned, s.overdrive_total) = count_group_learned(&mut mem, chr_i32, chr_id, 0);
    }

    // Active sub-page command list when the player pressed Confirm on Status (pages 0..4).
    if s.sub_page >= 0 {
        match s.sub_page {
            0 => {
                for id in gear_abilities.into_iter().take(MAX_SUB_COMMANDS) {
                    s.sub_commands.push(id);
                }
            }
            1..=4 => {
                let group = [
                    CMD_GROUP_SKILL,
                    CMD_GROUP_SPECIAL,
                    CMD_GROUP_WHITE_MAGIC,
                    CMD_GROUP_BLACK_MAGIC,
                ][(s.sub_page - 1) as usize];
                if let Some(&hdr_id) = scan_status_rom_commands(&mem, group, 0x48).first() {
                    s.sub_page_title = command_name_text(&mem, hdr_id, kana);
                }
                for id in scan_status_rom_commands(&mem, group, 0) {
                    if ms_get_save_command(&mut mem, chr_i32, u32::from(id)) != 0
                        && s.sub_commands.len() < MAX_SUB_COMMANDS
                    {
                        s.sub_commands.push(id);
                    }
                }
            }
            _ => {}
        }
    }

    // Localized strings from menu1 (table 1) and status_txt (table 11).
    if chr_id < 8 {
        let addr = ms_menu_get_text(&mem, 1, u32::from(s.limit_mode).wrapping_add(0x1033), kana);
        s.mode_name = read_plain_text(&mem, addr);
    }
    s.weapon_caption = read_plain_text(&mem, ms_menu_get_text(&mem, 11, 5, kana));
    s.armor_caption = read_plain_text(&mem, ms_menu_get_text(&mem, 11, 6, kana));
    s.none_caption = read_plain_text(&mem, ms_menu_get_text(&mem, 11, 0x17, kana));

    // Localized status names for any status present in resistances, active, auto, or SOS masks.
    let perm_all = s.active_status_perm | s.auto_status_perm | s.sos_status_perm;
    let temp_all = s.active_status_temp | s.auto_status_temp | s.sos_status_temp;
    let extra_all =
        s.active_status_extra | s.auto_status_extra | s.sos_status_extra | s.status_resist_extra;
    for i in 0..12u16 {
        if s.status_resist[usize::from(i)] > 0 || ((perm_all >> i) & 1) != 0 {
            push_status_name(&mem, kana, 0x1006 + i, &mut s.status_names);
        }
    }
    for i in 0..13u16 {
        if s.status_resist[12 + usize::from(i)] > 0 || ((temp_all >> i) & 1) != 0 {
            push_status_name(&mem, kana, 0x1012 + i, &mut s.status_names);
        }
    }
    for i in 0..15u16 {
        if ((extra_all >> i) & 1) != 0 {
            push_status_name(&mem, kana, 0x1020 + i, &mut s.status_names);
        }
    }

    s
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

fn read_sel_items_window<S: Source>(
    mem: &Overlay<'_, S>,
    w: u32,
    is_active: bool,
    s: &mut OverdriveMenuState,
) {
    if w == 0 {
        return;
    }
    let w_state = mem.read::<u32>(w.wrapping_add(0x28));
    let answer = mem.read::<i8>(w.wrapping_add(0x45));
    let total = mem.read::<u16>(w.wrapping_add(0x30));
    let top = mem.read::<i16>(w.wrapping_add(0x32));
    let target_top = mem.read::<i16>(w.wrapping_add(0x34));
    let vis = mem.read::<u16>(w.wrapping_add(0x3a));
    let scroll_timer = mem.read::<u16>(w.wrapping_add(0x46));
    let cursor = mem.read::<i16>(w.wrapping_add(0x48));

    s.list_total = total;
    s.list_top = top;
    s.list_visible_rows = if vis == 0 { 7 } else { vis };
    s.list_cursor = cursor;

    let scrolling = matches!(w_state, 4..=11) || scroll_timer != 0 || top != target_top;
    if scrolling {
        s.flags |= OD_FLAG_LIST_SCROLLING;
    }
    // TkMn2CtrlSelItemsWindow rests in w_state 2 while idle waiting for input and transitions to 3 on input.
    if is_active && matches!(w_state, 2 | 3) && answer == 0 && !scrolling {
        s.flags |= OD_FLAG_INPUT_READY;
    }
}

/// Reads the Overdrive page's full state from guest memory (read-only).
#[must_use]
#[allow(clippy::too_many_lines)]
pub fn read_overdrive<S: Source>(
    source: &S,
    update: u32,
    language: u8,
    thresholds: Option<[u16; 20]>,
) -> OverdriveMenuState {
    let mut mem = Overlay::new(source);
    let mut s = OverdriveMenuState {
        update,
        ..OverdriveMenuState::default()
    };

    let mask = mem.read::<u32>(MENU_MAIN_MASK);
    if (mask & OVERDRIVE_MENU_BIT) == 0 {
        return s;
    }
    let ctrl_ptr = mem.read::<u32>(MENU_SLOT_OVERDRIVE);
    if ctrl_ptr == 0 {
        return s;
    }

    s.flags |= OD_FLAG_OPEN;
    s.main_mask = mask;
    s.ctrl_state = mem.read::<u32>(ctrl_ptr.wrapping_add(0x1c));

    let (chr_id, member_count) = current_player_and_count(&mem);
    s.chr_id = chr_id;
    s.member_count = member_count;
    if chr_id >= MAX_PLY_SAVE {
        return s;
    }
    if chr_id >= 8 {
        s.flags |= OD_FLAG_IS_AEON;
    }
    if chr_id == 1 {
        s.flags |= OD_FLAG_IS_YUNA_AEONS;
    }

    let kana = (mem.read::<u32>(SAVE_MENU) >> 3) & 1;
    let ply = PLY_SAVE.wrapping_add(u32::from(chr_id).wrapping_mul(PLY_SAVE_SIZE));

    s.selected_mode = mem.read::<u8>(ply.wrapping_add(0x38));
    s.limit_charge = mem.read::<u8>(ply.wrapping_add(0x39));
    s.limit_charge_max = mem.read::<u8>(ply.wrapping_add(0x3a));
    s.obtained_modes = mem.read::<u32>(ply.wrapping_add(0x88));

    // Top sub-command bar (0 = Overdrives, 1 = Overdrive Modes).
    let bar_w = mem.read::<u32>(SUB_CMD_WINDOW);
    if bar_w != 0 {
        let cur = mem.read::<i16>(bar_w.wrapping_add(0x48));
        s.bar_cursor = cur.clamp(-1, 1) as i8;
        for (i, label) in s.bar_labels.iter_mut().enumerate() {
            let text_ptr = mem.read::<u32>(bar_w.wrapping_add(0x58 + (i as u32) * 12));
            *label = read_plain_text(&mem, text_ptr);
        }
    }
    // Fallback to status_txt (2, 3) if sub-cmd labels were not populated yet.
    for (i, id) in [2u32, 3u32].into_iter().enumerate() {
        if s.bar_labels[i].is_empty() {
            s.bar_labels[i] = read_plain_text(&mem, ms_menu_get_text(&mem, 11, id, kana));
        }
    }

    // Focus from TkMenuCtrlLimit state machine (tk.rs).
    s.focus = match s.ctrl_state {
        3 => OD_FOCUS_BAR,
        9 => OD_FOCUS_OVERDRIVES,
        6 => OD_FOCUS_MODES,
        _ => OD_FOCUS_TRANSITION,
    };

    let w1 = mem.read::<u32>(LIMIT_WINDOW);
    let w2 = mem.read::<u32>(LIMIT_WINDOW2);
    match s.focus {
        OD_FOCUS_BAR => {
            if sub_cmd_input_ready(&mem, bar_w) {
                s.flags |= OD_FLAG_INPUT_READY;
            }
            if s.bar_cursor == 1 && w2 != 0 {
                read_sel_items_window(&mem, w2, false, &mut s);
            } else if w1 != 0 {
                read_sel_items_window(&mem, w1, false, &mut s);
            }
        }
        OD_FOCUS_OVERDRIVES => {
            read_sel_items_window(&mem, w1, true, &mut s);
        }
        OD_FOCUS_MODES => {
            read_sel_items_window(&mem, w2, true, &mut s);
        }
        _ => {}
    }

    // Help line.
    let help_ptr = mem.read::<u32>(MENU_HELP_MESSAGE);
    s.help = read_raw_text(source, help_ptr, language);

    // Overdrive modes (for party members chr < 8; Aeons have no Overdrive modes).
    if chr_id < 8 {
        let mut raw_order = [0u8; 20];
        let mut any_nonzero = false;
        for (i, slot) in raw_order.iter_mut().enumerate() {
            let v = mem.read::<u8>(MN2_OVERDRIVE_ORDER.wrapping_add(i as u32));
            *slot = v;
            if v != 0 {
                any_nonzero = true;
            }
        }
        let order_slice: &[u8] = if any_nonzero {
            &raw_order
        } else {
            &FALLBACK_OVERDRIVE_ORDER
        };

        // Cross-check the live game list order in MENU_ITEM_LIST when LIMIT_WINDOW2 is active.
        let mut live_mode_indices: [i8; 20] = [-1; 20];
        let use_live_list = s.focus == OD_FOCUS_MODES || (s.focus == OD_FOCUS_BAR && s.bar_cursor == 1 && w2 != 0);
        if use_live_list && s.list_total > 0 {
            let n = usize::from(s.list_total).min(MAX_OVERDRIVE_MODES);
            for k in 0..n {
                let at = MENU_ITEM_LIST.wrapping_add((k as u32) * 4);
                let id = mem.read::<u16>(at);
                let kind = mem.read::<u8>(at.wrapping_add(2));
                if kind == 3 && (id as usize) < live_mode_indices.len() {
                    live_mode_indices[id as usize] = k as i8;
                }
            }
        }

        let mut seen = 0u32;
        let mut next_learned_idx = 0i8;
        for &mode_id in order_slice {
            if mode_id >= LEARNABLE_MODE_COUNT {
                continue;
            }
            let bit = 1u32 << mode_id;
            if (seen & bit) != 0 {
                continue;
            }
            seen |= bit;

            let learned = (s.obtained_modes & bit) != 0;
            let selected = s.selected_mode == mode_id;
            let remaining = mem.read::<u16>(ply.wrapping_add(0x60 + u32::from(mode_id) * 2));
            let required = thresholds
                .map(|t| t[usize::from(mode_id)])
                .unwrap_or(0xffff);
            let learnable = chr_id < 7 && required != 0 && required != 0xffff;

            let mut mflags = 0u8;
            if learned {
                mflags |= MODE_FLAG_LEARNED;
            }
            if selected {
                mflags |= MODE_FLAG_SELECTED;
            }
            if learnable {
                mflags |= MODE_FLAG_LEARNABLE;
            }

            let game_idx = if learned {
                let live = live_mode_indices[usize::from(mode_id)];
                let idx = if live >= 0 { live } else { next_learned_idx };
                next_learned_idx = next_learned_idx.saturating_add(1);
                idx
            } else {
                -1
            };

            let text_id = u32::from(mode_id).wrapping_add(0x1033);
            let name = read_plain_text(&mem, ms_menu_get_text(&mem, 1, text_id, kana));
            let help = read_plain_text(&mem, ms_menu_get_help(&mem, 1, text_id, kana));

            s.modes.push(OverdriveModeEntry {
                mode_id,
                flags: mflags,
                game_list_index: game_idx,
                remaining,
                required,
                name,
                help,
            });
        }
        s.learned_mode_count = next_learned_idx.max(0) as u8;
    }

    // Overdrive category title & techniques (Tab 0: Overdrives / Yuna's Aeons).
    if chr_id < 8 {
        let cat_cmds = scan_status_rom_commands(&mem, chr_id, 0x48);
        if let Some(&cat_id) = cat_cmds.first() {
            s.category_name = command_name_text(&mem, cat_id, kana);
        }
        if chr_id == 1 {
            for c in 8..16u16 {
                if ms_get_save_ply_join(&mem, u32::from(c)) != 0 {
                    s.techs.push(OverdriveTechEntry {
                        id: c,
                        kind: TECH_KIND_AEON,
                        learned: 1,
                    });
                }
            }
        } else {
            let use_live_techs = s.focus == OD_FOCUS_OVERDRIVES
                || (s.focus == OD_FOCUS_BAR && s.bar_cursor == 0 && w1 != 0);
            if use_live_techs && s.list_total > 0 {
                let n = usize::from(s.list_total).min(MAX_OVERDRIVE_TECHS);
                for k in 0..n {
                    let at = MENU_ITEM_LIST.wrapping_add((k as u32) * 4);
                    let id = mem.read::<u16>(at);
                    let kind = mem.read::<u8>(at.wrapping_add(2));
                    let val = mem.read::<u8>(at.wrapping_add(3));
                    s.techs.push(OverdriveTechEntry {
                        id,
                        kind: if val == 0 { TECH_KIND_GAP } else { kind },
                        learned: u8::from(val != 0),
                    });
                }
            } else {
                let mut ids = [0u16; MAX_OVERDRIVE_TECHS];
                let count = learned_overdrives_into(&mut mem, chr_id, &mut ids);
                for &id in &ids[..count] {
                    s.techs.push(OverdriveTechEntry {
                        id,
                        kind: TECH_KIND_COMMAND,
                        learned: 1,
                    });
                }
            }
        }
    }

    s
}

fn push_bytes(out: &mut Vec<u8>, bytes: &[u8]) {
    let len = bytes.len().min(u16::MAX as usize);
    out.extend_from_slice(&(len as u16).to_le_bytes());
    out.extend_from_slice(&bytes[..len]);
}

fn push_gear(out: &mut Vec<u8>, g: &GearEntry) {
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

/// Encodes `s` into the `"FXST"` v1 binary wire record.
#[must_use]
pub fn encode_status(s: &StatusPageState) -> Vec<u8> {
    let sub_count = s.sub_commands.len().min(MAX_SUB_COMMANDS);
    let name_count = s.status_names.len().min(MAX_STATUS_NAMES);
    let mut out = Vec::with_capacity(STATUS_HEADER_BYTES + 256 + sub_count * 2 + name_count * 20);

    // Header (104 bytes)
    out.extend_from_slice(&STATUS_MAGIC);
    out.extend_from_slice(&STATUS_VERSION.to_le_bytes());
    out.extend_from_slice(&(STATUS_HEADER_BYTES as u16).to_le_bytes());
    out.extend_from_slice(&s.update.to_le_bytes());
    out.extend_from_slice(&s.flags.to_le_bytes());
    out.push(s.chr_id);
    out.push(s.sub_page as u8);
    out.extend_from_slice(&s.ctrl_state.to_le_bytes());
    out.extend_from_slice(&s.main_mask.to_le_bytes());
    out.extend_from_slice(&s.hp.to_le_bytes());
    out.extend_from_slice(&s.max_hp.to_le_bytes());
    out.extend_from_slice(&s.base_max_hp.to_le_bytes());
    out.extend_from_slice(&s.mp.to_le_bytes());
    out.extend_from_slice(&s.max_mp.to_le_bytes());
    out.extend_from_slice(&s.base_max_mp.to_le_bytes());
    out.extend_from_slice(&s.total_ap.to_le_bytes());
    out.extend_from_slice(&s.ap_toward_next.to_le_bytes());
    out.extend_from_slice(&s.next_slv_total_ap.to_le_bytes());
    out.extend_from_slice(&s.next_slv_remaining.to_le_bytes());
    out.push(s.slv_available);
    out.push(s.slv_spent);
    out.push(s.limit_mode);
    out.push(s.limit_charge);
    out.push(s.limit_charge_max);
    out.push(s.member_count);
    out.push(s.elem_strike);
    out.push(s.elem_absorb);
    out.push(s.elem_immune);
    out.push(s.elem_resist);
    out.push(s.elem_weak);
    out.push(sub_count as u8);
    out.extend_from_slice(&s.effective_stats);
    out.extend_from_slice(&s.base_stats);
    out.extend_from_slice(&s.auto_status_perm.to_le_bytes());
    out.extend_from_slice(&s.auto_status_temp.to_le_bytes());
    out.extend_from_slice(&s.auto_status_extra.to_le_bytes());
    out.extend_from_slice(&s.active_status_perm.to_le_bytes());
    out.extend_from_slice(&s.active_status_temp.to_le_bytes());
    out.extend_from_slice(&s.active_status_extra.to_le_bytes());
    debug_assert_eq!(out.len(), STATUS_HEADER_BYTES);

    // Fixed body blocks
    for pct in s.stat_boost_pct {
        out.extend_from_slice(&pct.to_le_bytes());
    }
    push_gear(&mut out, &s.weapon);
    push_gear(&mut out, &s.armor);
    out.extend_from_slice(&s.status_resist);
    out.extend_from_slice(&s.status_resist_extra.to_le_bytes());
    out.push(name_count as u8);
    for v in [
        s.skill_learned,
        s.skill_total,
        s.special_learned,
        s.special_total,
        s.white_learned,
        s.white_total,
        s.black_learned,
        s.black_total,
        s.overdrive_learned,
        s.overdrive_total,
        s.auto_ability_count,
        s.sos_status_perm,
        s.sos_status_temp,
        s.sos_status_extra,
    ] {
        out.extend_from_slice(&v.to_le_bytes());
    }
    for &cmd in s.sub_commands.iter().take(sub_count) {
        out.extend_from_slice(&cmd.to_le_bytes());
    }

    // Strings
    push_bytes(&mut out, &s.mode_name);
    push_bytes(&mut out, &s.weapon_caption);
    push_bytes(&mut out, &s.armor_caption);
    push_bytes(&mut out, &s.none_caption);
    push_bytes(&mut out, &s.sub_page_title);
    for entry in s.status_names.iter().take(name_count) {
        out.extend_from_slice(&entry.menu1_id.to_le_bytes());
        push_bytes(&mut out, &entry.text);
    }

    out
}

/// Encodes `s` into the `"FXOL"` v1 binary wire record.
#[must_use]
pub fn encode_overdrive(s: &OverdriveMenuState) -> Vec<u8> {
    let mode_count = s.modes.len().min(MAX_OVERDRIVE_MODES);
    let tech_count = s.techs.len().min(MAX_OVERDRIVE_TECHS);
    let mut out =
        Vec::with_capacity(OVERDRIVE_HEADER_BYTES + mode_count * 40 + tech_count * 4 + 256);

    // Header (48 bytes)
    out.extend_from_slice(&OVERDRIVE_MAGIC);
    out.extend_from_slice(&OVERDRIVE_VERSION.to_le_bytes());
    out.extend_from_slice(&(OVERDRIVE_HEADER_BYTES as u16).to_le_bytes());
    out.extend_from_slice(&s.update.to_le_bytes());
    out.extend_from_slice(&s.flags.to_le_bytes());
    out.push(s.focus);
    out.push(s.chr_id);
    out.extend_from_slice(&s.ctrl_state.to_le_bytes());
    out.extend_from_slice(&s.main_mask.to_le_bytes());
    out.push(s.bar_cursor as u8);
    out.push(s.selected_mode);
    out.push(s.limit_charge);
    out.push(s.limit_charge_max);
    out.extend_from_slice(&s.obtained_modes.to_le_bytes());
    out.extend_from_slice(&s.list_cursor.to_le_bytes());
    out.extend_from_slice(&s.list_top.to_le_bytes());
    out.extend_from_slice(&s.list_visible_rows.to_le_bytes());
    out.extend_from_slice(&s.list_total.to_le_bytes());
    out.push(mode_count as u8);
    out.push(s.learned_mode_count);
    out.push(tech_count as u8);
    out.push(s.member_count);
    out.extend_from_slice(&0u32.to_le_bytes());
    debug_assert_eq!(out.len(), OVERDRIVE_HEADER_BYTES);

    for m in s.modes.iter().take(mode_count) {
        out.push(m.mode_id);
        out.push(m.flags);
        out.push(m.game_list_index as u8);
        out.push(0);
        out.extend_from_slice(&m.remaining.to_le_bytes());
        out.extend_from_slice(&m.required.to_le_bytes());
    }
    for t in s.techs.iter().take(tech_count) {
        out.extend_from_slice(&t.id.to_le_bytes());
        out.push(t.kind);
        out.push(t.learned);
    }

    for label in &s.bar_labels {
        push_bytes(&mut out, label);
    }
    push_bytes(&mut out, &s.category_name);
    push_bytes(&mut out, &s.help);
    for m in s.modes.iter().take(mode_count) {
        push_bytes(&mut out, &m.name);
        push_bytes(&mut out, &m.help);
    }

    out
}

// ---- Update-boundary observer & lock-free closed fast-path ----

static STATUS_OPEN: AtomicBool = AtomicBool::new(false);
static OVERDRIVE_OPEN: AtomicBool = AtomicBool::new(false);

fn status_cell() -> &'static Mutex<StatusPageState> {
    static CELL: OnceLock<Mutex<StatusPageState>> = OnceLock::new();
    CELL.get_or_init(|| Mutex::new(StatusPageState::default()))
}

fn overdrive_cell() -> &'static Mutex<OverdriveMenuState> {
    static CELL: OnceLock<Mutex<OverdriveMenuState>> = OnceLock::new();
    CELL.get_or_init(|| Mutex::new(OverdriveMenuState::default()))
}

fn threshold_cache() -> &'static Mutex<[Option<[u16; 20]>; 18]> {
    static CACHE: OnceLock<Mutex<[Option<[u16; 20]>; 18]>> = OnceLock::new();
    CACHE.get_or_init(|| Mutex::new([None; 18]))
}

fn cached_thresholds(chr: u8) -> Option<[u16; 20]> {
    if chr >= 18 {
        return None;
    }
    let idx = usize::from(chr);
    {
        let cache = threshold_cache().lock().unwrap_or_else(PoisonError::into_inner);
        if let Some(v) = cache[idx] {
            return Some(v);
        }
    }
    let loaded = crate::classic::classic().ply_save_limit_thresholds("us", chr)?;
    let mut cache = threshold_cache().lock().unwrap_or_else(PoisonError::into_inner);
    cache[idx] = Some(loaded);
    Some(loaded)
}

#[must_use]
pub fn is_status_open() -> bool {
    STATUS_OPEN.load(Ordering::Acquire)
}

#[must_use]
pub fn is_overdrive_open() -> bool {
    OVERDRIVE_OPEN.load(Ordering::Acquire)
}

#[must_use]
pub fn status_state() -> StatusPageState {
    status_cell()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .clone()
}

#[must_use]
pub fn overdrive_state() -> OverdriveMenuState {
    overdrive_cell()
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .clone()
}

pub fn reset() {
    STATUS_OPEN.store(false, Ordering::Release);
    OVERDRIVE_OPEN.store(false, Ordering::Release);
    *status_cell().lock().unwrap_or_else(PoisonError::into_inner) = StatusPageState::default();
    *overdrive_cell()
        .lock()
        .unwrap_or_else(PoisonError::into_inner) = OverdriveMenuState::default();
}

fn read_u32_arena(arena: &Arena, addr: u32) -> u32 {
    if !arena.is_mapped(addr, 4) {
        return 0;
    }
    let mut buf = [0u8; 4];
    arena.read_bytes(addr, &mut buf);
    u32::from_le_bytes(buf)
}

/// Registers the update-boundary observer for Status and Overdrive pages.
pub fn observe(shared: &Arc<Shared>) {
    reset();
    let weak: Weak<Arena> = Arc::downgrade(shared.arena());
    shared.observers.add(Arc::new(move |snap| {
        let Some(arena) = weak.upgrade() else {
            return;
        };
        let mask = read_u32_arena(&arena, MENU_MAIN_MASK);

        if (mask & WATCHED_BITS) == 0 {
            if STATUS_OPEN.swap(false, Ordering::AcqRel) {
                *status_cell().lock().unwrap_or_else(PoisonError::into_inner) =
                    StatusPageState::default();
            }
            if OVERDRIVE_OPEN.swap(false, Ordering::AcqRel) {
                *overdrive_cell()
                    .lock()
                    .unwrap_or_else(PoisonError::into_inner) = OverdriveMenuState::default();
            }
            return;
        }

        let update = snap.update;
        let language = snap.world.language;

        if (mask & STATUS_MENU_BIT) != 0 {
            let st = read_status(&arena, update, language);
            let open = (st.flags & ST_FLAG_OPEN) != 0;
            *status_cell().lock().unwrap_or_else(PoisonError::into_inner) = st;
            STATUS_OPEN.store(open, Ordering::Release);
        } else if STATUS_OPEN.swap(false, Ordering::AcqRel) {
            *status_cell().lock().unwrap_or_else(PoisonError::into_inner) =
                StatusPageState::default();
        }

        if (mask & OVERDRIVE_MENU_BIT) != 0 {
            let mem = Overlay::new(&arena);
            let (chr_id, _) = current_player_and_count(&mem);
            let thresholds = cached_thresholds(chr_id);
            let od = read_overdrive(&arena, update, language, thresholds);
            let open = (od.flags & OD_FLAG_OPEN) != 0;
            *overdrive_cell()
                .lock()
                .unwrap_or_else(PoisonError::into_inner) = od;
            OVERDRIVE_OPEN.store(open, Ordering::Release);
        } else if OVERDRIVE_OPEN.swap(false, Ordering::AcqRel) {
            *overdrive_cell()
                .lock()
                .unwrap_or_else(PoisonError::into_inner) = OverdriveMenuState::default();
        }
    }));
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::collections::BTreeMap;

    #[derive(Default)]
    struct FakeMem(BTreeMap<u32, u8>);

    impl FakeMem {
        fn w8(&mut self, addr: u32, v: u8) {
            self.0.insert(addr, v);
        }
        fn w16(&mut self, addr: u32, v: u16) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(addr + i as u32, b);
            }
        }
        fn w32(&mut self, addr: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(addr + i as u32, b);
            }
        }
    }

    impl Source for FakeMem {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, slot) in out.iter_mut().enumerate() {
                *slot = self.0.get(&(addr.wrapping_add(i as u32))).copied().unwrap_or(0);
            }
            true
        }
    }

    #[test]
    fn closed_returns_default_and_clears_flags() {
        let m = FakeMem::default();
        let st = read_status(&m, 10, 1);
        assert_eq!(st.flags & ST_FLAG_OPEN, 0);
        let od = read_overdrive(&m, 10, 1, None);
        assert_eq!(od.flags & OD_FLAG_OPEN, 0);
    }

    #[test]
    fn status_reads_stats_equipment_elements_resistances_and_encodes() {
        let mut m = FakeMem::default();
        m.w32(MENU_MAIN_MASK, STATUS_MENU_BIT | 2);
        m.w32(MENU_SLOT_STATUS, 0x0300_0000);
        m.w32(0x0300_001c, 4); // main Status state
        m.w32(MENU_PLAYER_LIST_MAX, 3);
        m.w32(MENU_CURRENT_PLAYER_POS, 0);
        m.w8(MENU_PLAYERS, 0); // Tidus

        let ply = PLY_SAVE;
        m.w32(ply + 0x04, 520); // base_hp
        m.w32(ply + 0x08, 12); // base_mp
        for (k, v) in [15u8, 10, 5, 5, 10, 18, 10, 10].into_iter().enumerate() {
            m.w8(ply + 0x0c + k as u32, v);
        }
        m.w32(ply + 0x14, 1234); // total_ap
        m.w32(ply + 0x18, 40); // ap_toward_next
        m.w32(ply + 0x1c, 520); // hp
        m.w32(ply + 0x20, 12); // mp
        m.w32(ply + 0x24, 572); // max_hp (+10%)
        m.w32(ply + 0x28, 12); // max_mp
        m.w8(ply + 0x2d, 0); // weapon slot 0
        m.w8(ply + 0x2e, 1); // armor slot 1
        for (k, v) in [18u8, 10, 5, 5, 10, 18, 10, 10].into_iter().enumerate() {
            m.w8(ply + 0x2f + k as u32, v);
        }
        m.w8(ply + 0x38, 1); // Comrade
        m.w8(ply + 0x39, 55);
        m.w8(ply + 0x3a, 100);
        m.w8(ply + 0x3b, 4); // slv_available
        m.w8(ply + 0x3c, 2); // slv_spent

        // Equipment slots at g_Equipment (0x0113_0f2c, 22 bytes each).
        let eq0 = 0x0113_0f2c;
        m.w16(eq0, 1);
        m.w8(eq0 + 2, 1); // in_use
        m.w8(eq0 + 4, 0); // Tidus
        m.w8(eq0 + 5, 0); // weapon
        m.w8(eq0 + 6, 0); // equipped_by Tidus
        m.w8(eq0 + 9, 16); // power
        m.w8(eq0 + 0xa, 3); // crit
        m.w8(eq0 + 0xb, 2); // slots
        m.w16(eq0 + 0x0e, 0x8001); // ability 1 (Str +20% + Firestrike)
        m.w16(eq0 + 0x10, 0x00ff);
        m.w16(eq0 + 0x12, 0x00ff);
        m.w16(eq0 + 0x14, 0x00ff);

        let eq1 = eq0 + 22;
        m.w16(eq1, 2);
        m.w8(eq1 + 2, 1);
        m.w8(eq1 + 4, 0);
        m.w8(eq1 + 5, 1); // armor
        m.w8(eq1 + 6, 0);
        m.w8(eq1 + 0xb, 2);
        m.w16(eq1 + 0x0e, 0x8002); // ability 2 (HP +10%, Fire Eater, Poisonproof, Auto-Haste)
        m.w16(eq1 + 0x10, 0x00ff);
        m.w16(eq1 + 0x12, 0x00ff);
        m.w16(eq1 + 0x14, 0x00ff);

        // Minimal kernel Excel table for A_ABILITY (108-byte records).
        let a_base = 0x0400_0000;
        m.w32(A_ABILITY.sym, a_base);
        // Header: +0 i16 segment count(1); seg at +8: u16 first(0), u16 last(3), u16 stride(108), u16 str_off(0), u32 data_off(0x14)
        m.w16(a_base, 1);
        m.w16(a_base + 0x08, 0);
        m.w16(a_base + 0x0a, 3);
        m.w16(a_base + 0x0c, 108);
        m.w32(a_base + 0x10, 0x14);
        let rec1 = a_base + 0x14 + 108;
        m.w8(rec1 + 0x11, 0x01); // Firestrike
        m.w8(rec1 + 0x55, 20); // +20%
        m.w16(rec1 + 0x56, 0x0001); // Strength bit
        let rec2 = a_base + 0x14 + 216;
        m.w8(rec2 + 0x12, 0x01); // Absorb Fire
        m.w8(rec2 + 0x55, 10); // +10%
        m.w16(rec2 + 0x56, 1 << 8); // HP bit
        m.w8(rec2 + 0x3c + 3, 255); // Poisonproof (status index 3)
        m.w16(rec2 + 0x5a, 1 << 11); // Auto-Haste (temp counter 11)

        let st = read_status(&m, 42, 1);
        assert_eq!(st.flags & ST_FLAG_OPEN, ST_FLAG_OPEN);
        assert_eq!(st.flags & ST_FLAG_INPUT_READY, ST_FLAG_INPUT_READY);
        assert_eq!(st.flags & ST_FLAG_HAS_WEAPON, ST_FLAG_HAS_WEAPON);
        assert_eq!(st.flags & ST_FLAG_HAS_ARMOR, ST_FLAG_HAS_ARMOR);
        assert_eq!(st.chr_id, 0);
        assert_eq!(st.base_stats[0], 15);
        assert_eq!(st.effective_stats[0], 18);
        assert_eq!(st.stat_boost_pct[0], 20);
        assert_eq!(st.stat_boost_pct[8], 10);
        assert_eq!(st.elem_strike, 0x01);
        assert_eq!(st.elem_absorb, 0x01);
        assert_eq!(st.status_resist[3], 255);
        assert_eq!(st.auto_status_temp, 1 << 11);
        assert_eq!(st.auto_ability_count, 2);

        let wire = encode_status(&st);
        assert_eq!(&wire[0..4], &STATUS_MAGIC);
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), STATUS_VERSION);
        assert_eq!(u16::from_le_bytes([wire[6], wire[7]]), STATUS_HEADER_BYTES as u16);

        // B256 item 3: Snapshot.Save.Members[chr] (what SphereGridView.RenderStats displays) reads
        // ply_save +0x24/+0x28/+0x2f..+0x36 — the MsSetSaveParam equipment-adjusted effective stats
        // (matching the game's own Sphere Grid status panel AbmapPadEntryDrawStat 0x00a4fa30), NOT
        // the unboosted base stats at +0x04/+0x08/+0x0c..+0x13.
        let snap = ffx_state::read(&|addr, out: &mut [u8]| m.read(addr, out), 42, 0.0);
        assert!(snap.save.valid);
        let tidus = &snap.save.members[0];
        assert_eq!(tidus.max_hp, st.max_hp);
        assert_eq!(tidus.max_hp, 572);
        assert_ne!(tidus.max_hp, st.base_max_hp);
        assert_eq!(tidus.max_mp, st.max_mp);
        assert_eq!(tidus.stats.as_slice(), &st.effective_stats);
        assert_eq!(tidus.stats[0], 18);
        assert_ne!(tidus.stats[0], st.base_stats[0]);
    }

    #[test]
    fn overdrive_reads_modes_progress_and_game_indices() {
        let mut m = FakeMem::default();
        m.w32(MENU_MAIN_MASK, OVERDRIVE_MENU_BIT | 2);
        m.w32(MENU_SLOT_OVERDRIVE, 0x0310_0000);
        m.w32(0x0310_001c, 6); // ModesList focus
        m.w32(MENU_PLAYER_LIST_MAX, 2);
        m.w32(MENU_CURRENT_PLAYER_POS, 0);
        m.w8(MENU_PLAYERS, 0);

        let ply = PLY_SAVE;
        m.w8(ply + 0x38, 2); // selected = Stoic (2)
        m.w8(ply + 0x39, 75);
        m.w8(ply + 0x3a, 100);
        m.w32(ply + 0x88, (1 << 0) | (1 << 2) | (1 << 5)); // learned: 0, 2, 5
        m.w16(ply + 0x60 + 2, 40); // mode 1 remaining = 40

        // LIMIT_WINDOW2 idle-ready (w_state == 2) at cursor 1 (Stoic)
        let w2 = 0x0320_0000;
        m.w32(LIMIT_WINDOW2, w2);
        m.w32(w2 + 0x28, 2);
        m.w16(w2 + 0x30, 3);
        m.w16(w2 + 0x3a, 7);
        m.w16(w2 + 0x48, 1);

        let mut req = [100u16; 20];
        req[0] = 0xffff; // starting mode
        req[1] = 100;
        let od = read_overdrive(&m, 99, 1, Some(req));
        assert_eq!(od.flags & OD_FLAG_OPEN, OD_FLAG_OPEN);
        assert_eq!(od.flags & OD_FLAG_INPUT_READY, OD_FLAG_INPUT_READY);
        assert_eq!(od.focus, OD_FOCUS_MODES);
        assert_eq!(od.modes.len(), 17);
        assert_eq!(od.learned_mode_count, 3);
        assert_eq!(od.modes[0].game_list_index, 0);
        assert_eq!(od.modes[1].game_list_index, -1);
        assert_eq!(od.modes[1].remaining, 40);
        assert_eq!(od.modes[1].required, 100);
        assert_eq!(od.modes[2].game_list_index, 1);
        assert_eq!(od.modes[2].flags & MODE_FLAG_SELECTED, MODE_FLAG_SELECTED);
        assert_eq!(od.modes[5].game_list_index, 2);

        let wire = encode_overdrive(&od);
        assert_eq!(&wire[0..4], &OVERDRIVE_MAGIC);
        assert_eq!(u16::from_le_bytes([wire[4], wire[5]]), OVERDRIVE_VERSION);
        assert_eq!(
            u16::from_le_bytes([wire[6], wire[7]]),
            OVERDRIVE_HEADER_BYTES as u16
        );
    }

    #[test]
    fn party_ap_progress_returns_none_when_ply_rom_unloaded() {
        let m = FakeMem::default();
        assert!(read_party_ap_progress(&m).is_none());
    }

    #[test]
    fn party_ap_progress_reads_polynomial_post100_and_max_slv() {
        let mut m = FakeMem::default();
        // Minimal PLY_ROM Excel table (8 records, stride 0x20, data at +0x14).
        let rom = 0x0410_0000;
        m.w32(PLY_ROM.sym, rom);
        m.w16(rom, 1);
        m.w16(rom + 0x08, 0);
        m.w16(rom + 0x0a, 7);
        m.w16(rom + 0x0c, 0x20);
        m.w32(rom + 0x10, 0x14);
        for chr in 0..PARTY_AP_COUNT {
            let rec = rom + 0x14 + (chr as u32) * 0x20;
            // FFX-style curve coefficients: cubic=2, quad=5, lin=10, flat post-100 cap=22000.
            m.w8(rec + 0x11, 2);
            m.w8(rec + 0x12, 5);
            m.w8(rec + 0x13, 10);
            m.w32(rec + 0x14, 22_000);
        }

        // chr 0 (Tidus): slv_avail=2, slv_spent=8 -> n=10, next_ap(10, 2, 5, 10) = 110 + 20 + 50 = 180.
        let p0 = PLY_SAVE;
        m.w32(p0 + 0x18, 90);
        m.w8(p0 + 0x3b, 2);
        m.w8(p0 + 0x3c, 8);

        // chr 1 (Yuna): slv_avail=5, slv_spent=100 -> n=105 (>100) -> flat cap 22000.
        let p1 = PLY_SAVE + PLY_SAVE_SIZE;
        m.w32(p1 + 0x18, 11_000);
        m.w8(p1 + 0x3b, 5);
        m.w8(p1 + 0x3c, 100);

        // chr 2 (Auron): slv_avail=99 (max S.Lv), slv_spent=50 -> n=149 -> flat cap 22000.
        let p2 = PLY_SAVE + 2 * PLY_SAVE_SIZE;
        m.w32(p2 + 0x18, 0);
        m.w8(p2 + 0x3b, 99);
        m.w8(p2 + 0x3c, 50);

        let entries = read_party_ap_progress(&m).expect("PLY_ROM loaded");
        assert_eq!(entries[0].ap_toward_next, 90);
        assert_eq!(entries[0].next_slv_total_ap, 180);
        assert_eq!(entries[0].slv_available, 2);
        assert_eq!(entries[0].slv_spent, 8);

        assert_eq!(entries[1].ap_toward_next, 11_000);
        assert_eq!(entries[1].next_slv_total_ap, 22_000);
        assert_eq!(entries[1].slv_available, 5);
        assert_eq!(entries[1].slv_spent, 100);

        assert_eq!(entries[2].ap_toward_next, 0);
        assert_eq!(entries[2].next_slv_total_ap, 22_000);
        assert_eq!(entries[2].slv_available, 99);
        assert_eq!(entries[2].slv_spent, 50);

        // chr 3 (untouched): slv_avail=0, slv_spent=0 -> n=0, next_ap(0, 2, 5, 10) = 10.
        assert_eq!(entries[3].ap_toward_next, 0);
        assert_eq!(entries[3].next_slv_total_ap, 10);
    }

    #[test]
    fn party_ap_entry_layout_matches_c_abi() {
        assert_eq!(std::mem::size_of::<PartyApEntry>(), 12);
        assert_eq!(std::mem::align_of::<PartyApEntry>(), 4);
        assert_eq!(std::mem::offset_of!(PartyApEntry, ap_toward_next), 0);
        assert_eq!(std::mem::offset_of!(PartyApEntry, next_slv_total_ap), 4);
        assert_eq!(std::mem::offset_of!(PartyApEntry, slv_available), 8);
        assert_eq!(std::mem::offset_of!(PartyApEntry, slv_spent), 9);
    }

    #[test]
    fn status_white_and_black_learned_match_status_rom_groups() {
        // Per TkMenuCtrlStatus (0x008d1e00) and eiAbmStart (0x00a54b40):
        //   0x40 = Skill, 0x41 = Special, 0x45 = White Magic, 0x44 = Black Magic.
        // Build a synthetic STATUS_ROM with distinct totals and learned counts for 0x45 vs 0x44
        // so swapping white_learned/black_learned fails immediately.
        let mut m = FakeMem::default();
        m.w32(MENU_MAIN_MASK, STATUS_MENU_BIT | 2);
        m.w32(MENU_SLOT_STATUS, 0x0300_0000);
        m.w32(0x0300_001c, 4); // status overview ready
        m.w32(MENU_PLAYER_LIST_MAX, 1);
        m.w32(MENU_CURRENT_PLAYER_POS, 0);
        m.w8(MENU_PLAYERS, 0);

        // Minimal STATUS_ROM Excel table (1 segment, record 0 = array of 4-byte [group, kind, id_lo, id_hi], 0xff terminator).
        let rom = 0x0420_0000;
        m.w32(STATUS_ROM.sym, rom);
        m.w16(rom, 1);
        m.w16(rom + 0x08, 0);
        m.w16(rom + 0x0a, 0);
        m.w16(rom + 0x0c, 64);
        m.w32(rom + 0x10, 0x14);
        let list = rom + 0x14;
        // White Magic (group 0x45): 2 commands (0x3030, 0x3031)
        // Black Magic (group 0x44): 3 commands (0x3040, 0x3041, 0x3042)
        let entries: &[(u8, u8, u16)] = &[
            (0x45, 0, 0x3030),
            (0x45, 0, 0x3031),
            (0x44, 0, 0x3040),
            (0x44, 0, 0x3041),
            (0x44, 0, 0x3042),
        ];
        for (i, &(grp, kind, id)) in entries.iter().enumerate() {
            let at = list + (i as u32) * 4;
            m.w8(at, grp);
            m.w8(at + 1, kind);
            m.w16(at + 2, id);
        }
        m.w8(list + (entries.len() as u32) * 4, 0xff);

        // Mark learned bits in ply_save[0] ability bitfield (+0x3e, bit = command_id & 0xfff):
        //   White (0x45): 1 of 2 learned (0x3030)
        //   Black (0x44): 2 of 3 learned (0x3040, 0x3041)
        let set_cmd = |mem: &mut FakeMem, id: u16| {
            let bit = u32::from(id & 0x0fff);
            let addr = PLY_SAVE + 0x3e + (bit >> 3);
            let cur = mem.0.get(&addr).copied().unwrap_or(0);
            mem.w8(addr, cur | (1u8 << (bit & 7)));
        };
        set_cmd(&mut m, 0x3030);
        set_cmd(&mut m, 0x3040);
        set_cmd(&mut m, 0x3041);

        let st = read_status(&m, 10, 1);
        assert_eq!(st.white_total, 2, "white_total must count group 0x45");
        assert_eq!(st.white_learned, 1, "white_learned must count group 0x45");
        assert_eq!(st.black_total, 3, "black_total must count group 0x44");
        assert_eq!(st.black_learned, 2, "black_learned must count group 0x44");

        // Verify sub_page 3 (White Magic) and sub_page 4 (Black Magic) agree with the counts.
        m.w32(0x0300_001c, 12); // ctrl_state 12 => sub_page 3 = White Magic (0x45)
        let st_white = read_status(&m, 11, 1);
        assert_eq!(st_white.sub_page, 3);
        assert_eq!(st_white.sub_commands, vec![0x3030]);
        assert_eq!(st_white.white_learned as usize, st_white.sub_commands.len());

        m.w32(0x0300_001c, 14); // ctrl_state 14 => sub_page 4 = Black Magic (0x44)
        let st_black = read_status(&m, 12, 1);
        assert_eq!(st_black.sub_page, 4);
        assert_eq!(st_black.sub_commands, vec![0x3040, 0x3041]);
        assert_eq!(st_black.black_learned as usize, st_black.sub_commands.len());
    }
}
