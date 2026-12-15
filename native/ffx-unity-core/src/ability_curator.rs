// SPDX-License-Identifier: MIT OR Apache-2.0
// FFXU (lane B431, ability-unlearn): the Ability Curator's rules and typed edit.

//! Unlearning and re-learning abilities in the running game's save block (`MsGetSaveCommand` /
//! `MsSetSaveCommand` bits), with every rule as a class check over the game's own data:
//!
//! - **Game state** ([`gate`]): never in battle or with a battle pending, never while the sphere grid is open, never
//!   while the save machine or the save screen holds the block, never during a room change, never in a cutscene or
//!   with the menu locked, and never in another game menu. Allowed with no game menu open, and on Triangle ›
//!   Abilities while its list waits for input (the page's own list state, `TkMenuCtrlAbility` state 4).
//! - **What the story needs** ([`REFUSE_NOT_LISTED`]): only a command the game itself files under one of the
//!   owner's command lists can be touched. The basic battle commands (Attack, Item, ...) are in no list, so they
//!   stay.
//! - **Overdrive modes** ([`REFUSE_OVERDRIVE_MODE`]): commands of the menu category `0x0e` (the Abilities page's
//!   Special tab) stay.
//! - **Kimahri's starting Ronso Rages** ([`REFUSE_STARTING_RAGE`]): `0x3068` and `0x3069` stay, as in the save
//!   editor.
//! - **The only learned command in a group** ([`REFUSE_ONLY_IN_GROUP`]): a group is the game's own `(byte 0,
//!   byte 1)` run of `st_number.bin` records (`TkMenuGetCommandOffset` / `TkMenuGetCommandMax`), for every owner
//!   that files the command. No owner's group may lose its last learned command.
//!
//! The Sphere Grid node that taught an ability is not touched: only the learned bit changes, so the node stays
//! activated and the ability can be learned again from the mod's list.

use ffx_bridge::Mem;
use serde_json::{Value, json};

use crate::battle::Source;
use crate::save_editor::{
    AEON_COUNT, AEON_FIRST, CTRL_WORKS, MENU_ENABLED_GLOBAL, PARTY_MEMBERS, PLY_SAVE, PLY_SAVE_SIZE, SAVE_DATA_BASE,
    SAVE_MACHINE_STATE, SAVE_SCREEN_IS_SAVE, SAVE_SCREEN_STATE, SHARED_COMMANDS_OFFSET, SPHERE_GRID_RUNNING,
    is_starting_ronso_rage, no_game_map,
};

/// Every character with a `ply_save` record: 7 party members, the story guest slot, 10 aeons.
pub const OWNERS: u8 = PARTY_MEMBERS + 1 + AEON_COUNT;
/// Owners the Abilities page can show (the party members and the guest slot).
pub const PAGE_OWNERS: u8 = PARTY_MEMBERS + 1;
const COMMAND_FIRST: u16 = 0x3000;
const COMMAND_LAST: u16 = 0x3fff;
/// Commands from here live in `g_SaveSharedCommands` (one bit for everyone).
pub const SHARED_FIRST: u16 = 0x3060;
/// The command record's menu category (`+0x18`) of an Overdrive mode.
const OVERDRIVE_MODE_CATEGORY: u8 = 0x0e;
/// The status record that ends the command lists.
const STATUS_END: u8 = 0xff;
const MAX_STATUS_RECORDS: usize = 0x200;
/// The Abilities page's four lists (`MenuAbility_RefreshList`): skills, Overdrive modes, black magic, white magic.
pub const PAGE_KINDS: [u8; 4] = [0x40, 0x41, 0x44, 0x45];

/// `g_TkMenuSlots` slot 2 (`g_TkMenuAbilityRecord`); its `+0x1c` is `TkMenuCtrlAbility`'s state.
const MENU_SLOT_ABILITY: u32 = 0x0184_0888 + 8;
const CTRL_LIST: u32 = 4;
/// `g_TkMenuItemList`, its row count, and `g_TkMenuItemWindow`.
const MENU_ITEM_LIST: u32 = 0x0159_7770;
const MENU_ITEM_ROWS: u32 = 0x0186_a38c;
const ITEM_WINDOW: u32 = 0x0186_a394;

/// `MsSetSaveCommand(chr, id, on)` (`0x00785c50`): the game's own learn/forget.
pub const MS_SET_SAVE_COMMAND: u32 = 0x0078_5c50;
/// `MenuAbility_RefreshList(chr)` (`0x008c6800`): rebuilds the Abilities page's list.
pub const MENU_ABILITY_REFRESH_LIST: u32 = 0x008c_6800;
/// `MenuItem_RefreshHelp_008c7650(window)` (`0x008c7650`): the list window's help line.
pub const MENU_ITEM_REFRESH_HELP: u32 = 0x008c_7650;

/// Why an ability cannot be unlearned (the classes above).
pub const REFUSE_OWNER: &str = "not a character with a save record";
pub const REFUSE_NOT_LISTED: &str = "not one of this character's abilities";
pub const REFUSE_OVERDRIVE_MODE: &str = "Overdrive modes stay";
pub const REFUSE_STARTING_RAGE: &str = "Kimahri's starting Ronso Rages stay";
pub const REFUSE_ONLY_IN_GROUP: &str = "the only learned command in its group";
pub const REFUSE_NOT_LEARNED: &str = "not learned";

fn read_u8(src: &impl Source, at: u32) -> Option<u8> {
    let mut b = [0u8; 1];
    src.read(at, &mut b).then_some(b[0])
}

fn read_u32(src: &impl Source, at: u32) -> Option<u32> {
    let mut b = [0u8; 4];
    src.read(at, &mut b).then(|| u32::from_le_bytes(b))
}

/// Why an ability edit cannot run right now, or `None` when it is safe at a frame boundary.
///
/// Refuses: not running, no game loaded, in battle or battle pending, the sphere grid open, the save machine or the
/// save screen holding the block, a room change queued, another game menu open or reserved, the Abilities page in
/// any state but its list waiting for input, and a cutscene / scripted lock with no game menu open.
#[must_use]
pub fn gate(src: &impl Source) -> Option<&'static str> {
    use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
    let Some(map) = read_u32(src, CURRENT_MAP) else {
        return Some("the game is not running");
    };
    if no_game_map(map) {
        return Some("no game is loaded");
    }
    if read_u8(src, BATTLE).is_some_and(|v| v != 0) || read_u8(src, BATTLE_PENDING).is_some_and(|v| v != 0) {
        return Some("not in battle");
    }
    if read_u32(src, SPHERE_GRID_RUNNING).is_some_and(|v| v != 0) {
        return Some("not while the sphere grid is open");
    }
    if read_u32(src, SAVE_MACHINE_STATE).is_some_and(|v| matches!(v, 1..=6 | 0xb..=0x11 | 0x15..=0x1b))
        || (read_u32(src, SAVE_SCREEN_STATE).is_some_and(|v| v != 0)
            && read_u32(src, SAVE_SCREEN_IS_SAVE).is_some_and(|v| v == 1))
    {
        return Some("not while the save screen is open or a save is written or loaded");
    }
    if read_u32(src, JUMP_REQUEST).is_some_and(|v| v != 0) {
        return Some("not during a room change");
    }
    let mask = read_u32(src, MENU_ACTIVE_MASK).unwrap_or(0);
    if mask & crate::abilities::ABILITY_BIT != 0 {
        // The Abilities page is up: only while its list waits for input (no target window, no leave animation).
        let rec = read_u32(src, MENU_SLOT_ABILITY).unwrap_or(0);
        if rec == 0 || read_u32(src, rec.wrapping_add(0x1c)) != Some(CTRL_LIST) {
            return Some("not while the Abilities list is not waiting");
        }
        return None;
    }
    if mask != 0 || read_u32(src, MENU_RESERVE).unwrap_or(u32::MAX) != u32::MAX {
        return Some("not while a game menu is open");
    }
    let menu_enabled = read_u32(src, MENU_ENABLED_GLOBAL).unwrap_or(0) != 0;
    let ctrl_ok = read_u8(src, CTRL_WORKS).is_some_and(|b0| b0 & 0x03 == 0x03)
        && read_u8(src, CTRL_WORKS + 1).is_some_and(|b1| b1 & 0x10 != 0 && b1 & 0x04 == 0)
        && read_u8(src, CTRL_WORKS + 2).is_some_and(|b2| b2 & 0x20 == 0)
        && read_u8(src, CTRL_WORKS + 3).is_some_and(|b3| b3 & 0x87 == 0);
    if !menu_enabled || !ctrl_ok {
        return Some("not during a cutscene or while the menu is locked");
    }
    None
}

// ---- The game's own command lists -------------------------------------------------------------------------------

/// One `st_number.bin` record as the game's menus read it: list key `(kind, sub)` and command id.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct StatusEntry {
    pub kind: u8,
    pub sub: u8,
    pub cmd: u16,
}

/// A command list as the game keys it: every record with the same `(kind, sub)`.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash)]
pub struct ListRef {
    pub kind: u8,
    pub sub: u8,
}

/// What the game keeps per ability: reads, the status list, the command record, and the game's own functions.
pub trait CuratorBackend {
    fn read_u8(&mut self, addr: u32) -> u8;
    fn read_u16(&mut self, addr: u32) -> u16;
    fn read_u32(&mut self, addr: u32) -> u32;
    fn write_u16(&mut self, addr: u32, v: u16);
    fn write_u32(&mut self, addr: u32, v: u32);
    /// `MsMenuStatusNum(0, 0)`: the first record of the command lists.
    fn status_records(&mut self) -> u32;
    /// The `command.bin` record of `cmd` (`0` when the table has none).
    fn command_record(&mut self, cmd: u16) -> u32;
    /// `MsSetSaveCommand(chr, id, on)`.
    fn set_save_command(&mut self, chr: u8, cmd: u16, on: bool) -> Result<(), String>;
    /// `MenuAbility_RefreshList(chr)`.
    fn refresh_list(&mut self, chr: u8) -> Result<(), String>;
    /// `MenuItem_RefreshHelp_008c7650(window)`.
    fn refresh_help(&mut self, window: u32) -> Result<(), String>;
}

/// The command lists, record by record up to the `0xff` one (as `TkMenuGetCommandOffset` walks them).
#[must_use]
pub fn status_entries(b: &mut impl CuratorBackend) -> Vec<StatusEntry> {
    let mut out = Vec::new();
    let mut at = b.status_records();
    if at == 0 {
        return out;
    }
    for _ in 0..MAX_STATUS_RECORDS {
        let kind = b.read_u8(at);
        if kind == STATUS_END {
            break;
        }
        out.push(StatusEntry { kind, sub: b.read_u8(at.wrapping_add(1)), cmd: b.read_u16(at.wrapping_add(2)) });
        at = at.wrapping_add(4);
    }
    out
}

/// The command ids of one list, in table order.
#[must_use]
pub fn list_commands(entries: &[StatusEntry], list: ListRef) -> Vec<u16> {
    entries.iter().filter(|e| e.kind == list.kind && e.sub == list.sub).map(|e| e.cmd).collect()
}

/// The list key the game files a character's fixed battle command under (one command per character, none of them
/// on the Abilities page or in an Overdrive list): not an ability, so the curator never edits it.
pub const FIXED_COMMAND_SUB: u8 = 0x48;

/// Whether `e` belongs to the ability lists of `chr`: one of its own lists (Overdrive techniques for a party
/// member, command groups for an aeon), or, for the characters the Abilities page can show, one of the page's four.
#[must_use]
fn entry_of(chr: u8, e: &StatusEntry) -> bool {
    let own = e.kind == chr && e.sub != FIXED_COMMAND_SUB;
    let page = chr < PAGE_OWNERS && e.sub == 0 && PAGE_KINDS.contains(&e.kind);
    own || page
}

/// The ability lists the game files under `chr`: its own `(chr, sub)` lists, and for the characters the Abilities
/// page can show the page's four lists.
#[must_use]
pub fn owner_lists(entries: &[StatusEntry], chr: u8) -> Vec<ListRef> {
    let mut out: Vec<ListRef> = Vec::new();
    for e in entries {
        if entry_of(chr, e) && !out.contains(&ListRef { kind: e.kind, sub: e.sub }) {
            out.push(ListRef { kind: e.kind, sub: e.sub });
        }
    }
    out
}

/// Whether the game files `cmd` under one of `chr`'s ability lists.
#[must_use]
pub fn owner_has(entries: &[StatusEntry], chr: u8, cmd: u16) -> bool {
    entries.iter().any(|e| e.cmd == cmd && entry_of(chr, e))
}

/// The first of `chr`'s lists that holds `cmd`.
#[must_use]
pub fn list_of(entries: &[StatusEntry], chr: u8, cmd: u16) -> Option<ListRef> {
    owner_lists(entries, chr).into_iter().find(|l| list_commands(entries, *l).contains(&cmd))
}

/// Whether `cmd` is one every owner shares (from `0x3060`: `g_SaveSharedCommands`).
#[must_use]
pub const fn is_shared(cmd: u16) -> bool {
    cmd >= SHARED_FIRST
}

/// The `(address, mask)` of the learned bit of `cmd` for `chr`, as `MsGetSaveCommand` / `MsSetSaveCommand` find it.
#[must_use]
pub const fn command_bit(chr: u8, cmd: u16) -> Option<(u32, u16)> {
    if cmd < COMMAND_FIRST || cmd > COMMAND_LAST {
        return None;
    }
    if is_shared(cmd) {
        // the game's own index: (cmd - 0x60) & 0xfff, so 0x3060 is word 0 bit 0
        let i = ((cmd - 0x60) & 0xfff) as u32;
        Some((SAVE_DATA_BASE + SHARED_COMMANDS_OFFSET + 2 * (i >> 4), 1u16 << (i & 0xf)))
    } else {
        let i = (cmd & 0xfff) as u32;
        Some((PLY_SAVE + PLY_SAVE_SIZE * chr as u32 + 0x3e + 2 * (i >> 4), 1u16 << (i & 0xf)))
    }
}

/// Whether `chr` has learnt `cmd` (`MsGetSaveCommand`).
#[must_use]
pub fn learned(b: &mut impl CuratorBackend, chr: u8, cmd: u16) -> bool {
    command_bit(chr, cmd).is_some_and(|(addr, mask)| b.read_u16(addr) & mask != 0)
}

/// The command record's menu category (`+0x18`), if the table has the record.
#[must_use]
pub fn category(b: &mut impl CuratorBackend, cmd: u16) -> Option<u8> {
    let rec = b.command_record(cmd);
    (rec != 0).then(|| b.read_u8(rec.wrapping_add(0x18)))
}

/// Whether `cmd` is an Overdrive mode (menu category `0x0e`, the Abilities page's Special tab).
#[must_use]
pub fn overdrive_mode(b: &mut impl CuratorBackend, cmd: u16) -> bool {
    category(b, cmd) == Some(OVERDRIVE_MODE_CATEGORY)
}

/// How many commands of `list` owner `owner` has learnt.
#[must_use]
pub fn learned_in(b: &mut impl CuratorBackend, entries: &[StatusEntry], owner: u8, list: ListRef) -> usize {
    list_commands(entries, list).into_iter().filter(|&c| learned(b, owner, c)).count()
}

/// Whether the Sphere Grid teaches `cmd` (the grid's own command census).
#[must_use]
pub fn grid_taught(cmd: u16) -> bool {
    ffx_sg::savecmd::bridge::SAVE_COMMANDS.iter().any(|&(_, c)| c == u32::from(cmd))
}

/// Why the learned ability `cmd` of `chr` cannot be unlearned, or `None` when it can. Assumes `cmd` is learned.
#[must_use]
pub fn unlearn_refusal(b: &mut impl CuratorBackend, entries: &[StatusEntry], chr: u8, cmd: u16) -> Option<&'static str> {
    if chr >= OWNERS {
        return Some(REFUSE_OWNER);
    }
    if !owner_has(entries, chr, cmd) {
        return Some(REFUSE_NOT_LISTED);
    }
    if overdrive_mode(b, cmd) {
        return Some(REFUSE_OVERDRIVE_MODE);
    }
    if is_starting_ronso_rage(cmd) {
        return Some(REFUSE_STARTING_RAGE);
    }
    // No group the game files under an owner loses its last learned command. A command every owner shares
    // (`0x3060` and up) is one bit for all of them, so every owner that files it is asked; a per-character
    // command is only ever in its own owner's groups.
    let shared = is_shared(cmd);
    for owner in 0..OWNERS {
        if owner != chr && !shared {
            continue;
        }
        for list in owner_lists(entries, owner) {
            let commands = list_commands(entries, list);
            if !commands.contains(&cmd) {
                continue;
            }
            let others = commands.iter().filter(|&&c| c != cmd && learned(b, owner, c)).count();
            if others == 0 {
                return Some(REFUSE_ONLY_IN_GROUP);
            }
        }
    }
    None
}

// ---- Read-only sections -----------------------------------------------------------------------------------------

fn list_label(list: ListRef) -> &'static str {
    match (list.kind, list.sub) {
        (0x40, 0) => "skill",
        (0x41, 0) => "special",
        (0x44, 0) => "black",
        (0x45, 0) => "white",
        _ if list.kind >= PAGE_OWNERS => "aeon",
        _ => "own",
    }
}

fn command_json(b: &mut impl CuratorBackend, entries: &[StatusEntry], chr: u8, cmd: u16) -> Value {
    let has = learned(b, chr, cmd);
    let refuse = if !has { Some(REFUSE_NOT_LEARNED) } else { unlearn_refusal(b, entries, chr, cmd) };
    json!({
        "cmd": cmd,
        "learned": has,
        "shared": is_shared(cmd),
        "category": category(b, cmd),
        "overdrive_mode": overdrive_mode(b, cmd),
        "starting_rage": is_starting_ronso_rage(cmd),
        "grid_taught": grid_taught(cmd),
        "can_unlearn": has && refuse.is_none(),
        "refuse": refuse,
    })
}

/// One character's lists and what is learned in them.
#[must_use]
pub fn character_json(b: &mut impl CuratorBackend, entries: &[StatusEntry], chr: u8) -> Value {
    let mut lists = Vec::new();
    for list in owner_lists(entries, chr) {
        let commands = list_commands(entries, list);
        let learned_count = learned_in(b, entries, chr, list);
        let rows: Vec<Value> = commands.iter().map(|&c| command_json(b, entries, chr, c)).collect();
        lists.push(json!({
            "kind": list.kind,
            "sub": list.sub,
            "label": list_label(list),
            "learned": learned_count,
            "total": commands.len(),
            "commands": rows,
        }));
    }
    json!({
        "chr": chr,
        "page_lists": chr < PAGE_OWNERS,
        "lists": lists,
    })
}

/// What Triangle › Abilities shows and has under its cursor, with the rules' answer for that row.
#[must_use]
pub fn selection_json(b: &mut impl CuratorBackend, entries: &[StatusEntry], page: &crate::abilities::AbilitiesState) -> Value {
    let open = page.flags & crate::abilities::FLAG_OPEN != 0;
    let cursor = if open && page.rows > 0 && page.cursor_row >= 0 {
        let k = usize::from(page.column) + 2 * usize::try_from(page.cursor_row).unwrap_or(0);
        Some(k.min(usize::from(page.rows) - 1))
    } else {
        None
    };
    let cmd = cursor.map(|k| page.row[k].id);
    let (has, refuse, also) = match cmd {
        Some(c) if page.chr < OWNERS => {
            let has = learned(b, page.chr, c);
            let refuse = if !has { Some(REFUSE_NOT_LEARNED) } else { unlearn_refusal(b, entries, page.chr, c) };
            let also: Vec<u8> = if is_shared(c) {
                (0..OWNERS).filter(|&o| o != page.chr && entries.iter().any(|e| e.kind == o && e.cmd == c)).collect()
            } else {
                Vec::new()
            };
            (has, refuse, also)
        }
        _ => (false, None, Vec::new()),
    };
    json!({
        "page_open": open,
        "list_ready": page.flags & crate::abilities::FLAG_LIST_READY != 0,
        "chr": if open { page.chr } else { 0xff },
        "rows": page.rows,
        "cursor": cursor,
        "cmd": cmd,
        "category": cmd.and_then(|c| category(b, c)),
        "learned": has,
        "can_unlearn": has && refuse.is_none(),
        "refuse": refuse,
        "shared": cmd.is_some_and(is_shared),
        "also": also,
    })
}

/// Reads a named section: `"selection"` (the Abilities page's cursor) or `"character:N"` (`N` in `0..18`).
pub fn read_section(
    b: &mut impl CuratorBackend,
    page: &crate::abilities::AbilitiesState,
    section: &str,
) -> Result<Value, String> {
    let entries = status_entries(b);
    if section == "selection" {
        return Ok(selection_json(b, &entries, page));
    }
    if let Some(n) = section.strip_prefix("character:") {
        let chr: u8 = n.parse().map_err(|_| format!("unknown ability section '{section}'"))?;
        if chr >= OWNERS {
            return Err(format!("character index {chr} out of range (0..{})", OWNERS - 1));
        }
        return Ok(character_json(b, &entries, chr));
    }
    Err(format!("unknown ability section '{section}'"))
}

// ---- Typed edit -------------------------------------------------------------------------------------------------

/// A single validated ability edit.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum CuratorEdit {
    /// Learn (`true`) or unlearn (`false`) command `cmd` for owner `chr` (`0..18`).
    SetAbility { chr: u8, cmd: u16, learned: bool },
}

/// Parses and validates a JSON edit request before queuing it.
pub fn parse_edit(request_json: &str) -> Result<CuratorEdit, String> {
    let v: Value = serde_json::from_str(request_json).map_err(|e| format!("invalid ability edit JSON: {e}"))?;
    let op = v.get("op").and_then(Value::as_str).ok_or_else(|| "missing 'op' field".to_string())?;
    if op != "set_ability" {
        return Err(format!("unknown ability edit op '{op}'"));
    }
    let n = v.get("chr").and_then(Value::as_u64).ok_or_else(|| "set_ability: 'chr' must be 0..17".to_string())?;
    if n >= u64::from(OWNERS) {
        return Err(format!("set_ability: character index {n} out of range (0..{})", OWNERS - 1));
    }
    let c = v.get("cmd").and_then(Value::as_u64).ok_or_else(|| "set_ability: 'cmd' must be a command id".to_string())?;
    let Ok(cmd) = u16::try_from(c) else {
        return Err(format!("set_ability: command id {c} out of range (0x3000..0x3fff)"));
    };
    if !(COMMAND_FIRST..=COMMAND_LAST).contains(&cmd) {
        return Err(format!("set_ability: command id 0x{cmd:04x} out of range (0x3000..0x3fff)"));
    }
    let learned = v
        .get("learned")
        .and_then(Value::as_bool)
        .ok_or_else(|| "set_ability: 'learned' must be a boolean".to_string())?;
    Ok(CuratorEdit::SetAbility { chr: n as u8, cmd, learned })
}

/// Brings the open Abilities page's list window back in line with a rebuilt list, as the game's own member switch
/// does: lines and row count, a cursor that still points at a row, the top line, then the help text.
fn settle_page(b: &mut impl CuratorBackend, rows: u32) -> Result<(), String> {
    let w = b.read_u32(ITEM_WINDOW);
    if w == 0 {
        return Err("the Abilities list window is missing".into());
    }
    #[allow(clippy::cast_possible_truncation)] // at most 0x200 rows
    b.write_u16(w.wrapping_add(0x30), ((rows + 1) / 2) as u16);
    #[allow(clippy::cast_possible_truncation)] // at most 0x200 rows
    b.write_u16(w.wrapping_add(0x94), rows as u16);
    if rows == 0 {
        b.write_u16(w.wrapping_add(0x48), 0);
        b.write_u32(w.wrapping_add(0x58), 0);
        b.write_u16(w.wrapping_add(0x32), 0);
        b.write_u16(w.wrapping_add(0x34), 0);
        return b.refresh_help(w);
    }
    let last = rows - 1;
    let row = u32::from(b.read_u16(w.wrapping_add(0x48)));
    let column = b.read_u32(w.wrapping_add(0x58)).min(1);
    if row * 2 + column > last {
        #[allow(clippy::cast_possible_truncation)] // below `rows`
        b.write_u16(w.wrapping_add(0x48), (last / 2) as u16);
        b.write_u32(w.wrapping_add(0x58), last & 1);
    }
    let row = u32::from(b.read_u16(w.wrapping_add(0x48)));
    let top = u32::from(b.read_u16(w.wrapping_add(0x32)));
    let visible = u32::from(b.read_u16(w.wrapping_add(0x3a)));
    let wanted = if top > row {
        row
    } else if visible > 0 && row >= top + visible {
        row + 1 - visible
    } else {
        top
    };
    if wanted != top {
        #[allow(clippy::cast_possible_truncation)] // a list line
        b.write_u16(w.wrapping_add(0x32), wanted as u16);
        #[allow(clippy::cast_possible_truncation)] // a list line
        b.write_u16(w.wrapping_add(0x34), wanted as u16);
    }
    b.refresh_help(w)
}

/// Applies one validated [`CuratorEdit`]. `page_chr` is the character Triangle › Abilities shows, when it is open:
/// its list is rebuilt and its cursor kept on a row.
pub fn apply_edit(b: &mut impl CuratorBackend, edit: &CuratorEdit, page_chr: Option<u8>) -> Result<Value, String> {
    let CuratorEdit::SetAbility { chr, cmd, learned: want } = *edit;
    let entries = status_entries(b);
    if chr >= OWNERS {
        return Err(REFUSE_OWNER.into());
    }
    if !owner_has(&entries, chr, cmd) {
        return Err(REFUSE_NOT_LISTED.into());
    }
    let before = learned(b, chr, cmd);
    if before != want {
        if !want && let Some(why) = unlearn_refusal(b, &entries, chr, cmd) {
            return Err(why.into());
        }
        b.set_save_command(chr, cmd, want)?;
        if learned(b, chr, cmd) != want {
            return Err("the game did not keep the change".into());
        }
    }
    let after = learned(b, chr, cmd);
    let group = list_of(&entries, chr, cmd);
    let group_after = group.map_or(0, |l| learned_in(b, &entries, chr, l));
    let group_before = if before == after { group_after } else if want { group_after - 1 } else { group_after + 1 };
    let also: Vec<u8> = if is_shared(cmd) {
        (0..OWNERS).filter(|&o| o != chr && entries.iter().any(|e| e.kind == o && e.cmd == cmd)).collect()
    } else {
        Vec::new()
    };
    let mut rows_before = 0;
    let mut rows_after = 0;
    let mut page_refreshed = false;
    if page_chr == Some(chr) {
        rows_before = b.read_u32(MENU_ITEM_ROWS);
        b.refresh_list(chr)?;
        rows_after = b.read_u32(MENU_ITEM_ROWS);
        settle_page(b, rows_after)?;
        page_refreshed = true;
    }
    Ok(json!({
        "ok": true,
        "op": "set_ability",
        "chr": chr,
        "cmd": cmd,
        "learned_before": before,
        "learned_after": after,
        "changed": before != after,
        "shared": is_shared(cmd),
        "also": also,
        "category": category(b, cmd),
        "grid_taught": grid_taught(cmd),
        "group": group.map(|l| json!({ "kind": l.kind, "sub": l.sub, "label": list_label(l) })),
        "group_learned_before": group_before,
        "group_learned_after": group_after,
        "page_refreshed": page_refreshed,
        "rows_before": rows_before,
        "rows_after": rows_after,
    }))
}

/// The live backend: guest memory and the game's own functions on the game thread.
struct ExecCurator<'a>(&'a mut ffx_host::exec::Exec);

impl CuratorBackend for ExecCurator<'_> {
    fn read_u8(&mut self, addr: u32) -> u8 {
        self.0.mem().read(addr)
    }
    fn read_u16(&mut self, addr: u32) -> u16 {
        self.0.mem().read(addr)
    }
    fn read_u32(&mut self, addr: u32) -> u32 {
        self.0.mem().read(addr)
    }
    fn write_u16(&mut self, addr: u32, v: u16) {
        self.0.mem().write(addr, v);
    }
    fn write_u32(&mut self, addr: u32, v: u32) {
        self.0.mem().write(addr, v);
    }
    fn status_records(&mut self) -> u32 {
        let mut mem = self.0.mem();
        ffx_battle::menu::bridge::ms_menu_status_num(&mut mem, 0, 0)
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        let mut mem = self.0.mem();
        let table: u32 = mem.read(crate::abilities::COMMAND_TABLE);
        if table == 0 {
            return 0;
        }
        ffx_kernel::bridge::excel_data(&mut mem, i32::from(cmd & 0xfff), table).0
    }
    fn set_save_command(&mut self, chr: u8, cmd: u16, on: bool) -> Result<(), String> {
        self.0
            .call_cdecl(MS_SET_SAVE_COMMAND, &[u32::from(chr), u32::from(cmd), u32::from(on)])
            .map(|_| ())
            .map_err(|e| format!("MsSetSaveCommand failed: {e}"))
    }
    fn refresh_list(&mut self, chr: u8) -> Result<(), String> {
        self.0
            .call_cdecl(MENU_ABILITY_REFRESH_LIST, &[u32::from(chr)])
            .map(|_| ())
            .map_err(|e| format!("MenuAbility_RefreshList failed: {e}"))
    }
    fn refresh_help(&mut self, window: u32) -> Result<(), String> {
        self.0
            .call_cdecl(MENU_ITEM_REFRESH_HELP, &[window])
            .map(|_| ())
            .map_err(|e| format!("MenuItem_RefreshHelp failed: {e}"))
    }
}

/// A read-only backend over a snapshot of guest memory (the state queries).
pub struct ArenaCurator<'a>(pub crate::battle::Overlay<'a, std::sync::Arc<ffx_host::arena::Arena>>);

impl CuratorBackend for ArenaCurator<'_> {
    fn read_u8(&mut self, addr: u32) -> u8 {
        self.0.read(addr)
    }
    fn read_u16(&mut self, addr: u32) -> u16 {
        self.0.read(addr)
    }
    fn read_u32(&mut self, addr: u32) -> u32 {
        self.0.read(addr)
    }
    fn write_u16(&mut self, _addr: u32, _v: u16) {}
    fn write_u32(&mut self, _addr: u32, _v: u32) {}
    fn status_records(&mut self) -> u32 {
        ffx_battle::menu::bridge::ms_menu_status_num(&mut self.0, 0, 0)
    }
    fn command_record(&mut self, cmd: u16) -> u32 {
        let table: u32 = self.0.read(crate::abilities::COMMAND_TABLE);
        if table == 0 {
            return 0;
        }
        ffx_kernel::bridge::excel_data(&mut self.0, i32::from(cmd & 0xfff), table).0
    }
    fn set_save_command(&mut self, _chr: u8, _cmd: u16, _on: bool) -> Result<(), String> {
        Err("read-only".into())
    }
    fn refresh_list(&mut self, _chr: u8) -> Result<(), String> {
        Err("read-only".into())
    }
    fn refresh_help(&mut self, _window: u32) -> Result<(), String> {
        Err("read-only".into())
    }
}

/// The Abilities page's state from a snapshot (shared by the state query and the edit).
#[must_use]
pub fn page_state(arena: &std::sync::Arc<ffx_host::arena::Arena>) -> crate::abilities::AbilitiesState {
    crate::abilities::read(arena, 0)
}

/// Runs one queued [`CuratorEdit`] on the game thread at a frame boundary: re-checks [`gate`], applies the edit,
/// logs one line, and returns the JSON result string.
pub(crate) fn run(exec: &mut ffx_host::exec::Exec, edit: &CuratorEdit) -> String {
    if let Some(why) = gate(exec.arena()) {
        return json!({ "ok": false, "error": why }).to_string();
    }
    let page = page_state(exec.arena());
    let page_chr = (page.flags & crate::abilities::FLAG_OPEN != 0 && page.chr < OWNERS).then_some(page.chr);
    let mut backend = ExecCurator(exec);
    match apply_edit(&mut backend, edit, page_chr) {
        Ok(v) => {
            eprintln!("ffx ability_curator: applied {edit:?}: {v}");
            v.to_string()
        }
        Err(e) => {
            eprintln!("ffx ability_curator: refused {edit:?}: {e}");
            json!({ "ok": false, "error": e }).to_string()
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::abilities::{ABILITY_BIT, AbilitiesState, FLAG_LIST_READY, FLAG_OPEN, Row};
    use ffx_bridge::{Mem, VecMem};
    use std::collections::HashMap;

    const STATUS_BASE: u32 = 0x0180_0000;
    /// `MsMenuStatusNum`'s table pointer (`st_number.bin`).
    const STATUS_ROM: u32 = 0x0112_a958;
    const TABLE: u32 = 0x0182_0000;
    const CMD_BASE: u32 = TABLE + 0x100;
    const LIST_W: u32 = 0x0183_0000;
    const REC: u32 = 0x00c5_a320;

    /// The shape of the shipped `st_number.bin`, cut down: the page's four lists, two party members' own lists,
    /// two aeons' lists, and the three Magus Sisters sharing one command.
    const LISTS: &[(u8, u8, &[u16])] = &[
        (0x40, 0, &[0x3006, 0x3007, 0x305a]),
        (0x41, 0, &[0x3016, 0x3017]),
        (0x44, 0, &[0x3041, 0x3042]),
        (0x45, 0, &[0x302b, 0x302c]),
        (0x00, 0, &[0x3060, 0x3061]),
        (0x03, 0, &[0x3068, 0x3069, 0x306a]),
        (0x08, 1, &[0x30cc]),
        (0x08, 2, &[0x30cd, 0x30ce]),
        (0x0f, 2, &[0x30e5, 0x30ea]),
        (0x10, 2, &[0x30e7, 0x30ea]),
        (0x11, 2, &[0x30e9, 0x30ea]),
    ];
    /// The shipped categories of the page's commands: skills 3, Overdrive modes `0x0e`, black 1, white 2.
    const CATEGORIES: &[(u16, u8)] = &[
        (0x3006, 3),
        (0x3007, 3),
        (0x305a, 3),
        (0x3016, 0x0e),
        (0x3017, 0x0e),
        (0x3041, 1),
        (0x3042, 1),
        (0x302b, 2),
        (0x302c, 2),
    ];

    struct MemCurator {
        mem: VecMem,
        list_calls: u32,
        help_calls: u32,
    }

    impl MemCurator {
        fn new() -> Self {
            let mut mem = VecMem::new(0x0110_0000, 0x0080_0000);
            // st_number.bin as the game reads it: the table pointer, one segment, record 0 = the 4-byte records
            mem.write(STATUS_ROM, STATUS_BASE);
            mem.write(STATUS_BASE, 1u16);
            mem.write(STATUS_BASE + 8, 0u16);
            mem.write(STATUS_BASE + 10, 0u16);
            mem.write(STATUS_BASE + 12, 4u16);
            mem.write(STATUS_BASE + 14, 0u16);
            mem.write(STATUS_BASE + 16, 0x10u32);
            let mut at = STATUS_BASE + 0x10;
            for (kind, sub, cmds) in LISTS {
                for &cmd in *cmds {
                    mem.write(at, *kind);
                    mem.write(at + 1, *sub);
                    mem.write(at + 2, cmd);
                    at += 4;
                }
            }
            mem.write(at, STATUS_END);
            // one kernel segment of command records: ids 0..=0xff, 0x60 bytes each
            mem.write(crate::abilities::COMMAND_TABLE, TABLE);
            mem.write(TABLE, 1u16);
            mem.write(TABLE + 8, 0u16);
            mem.write(TABLE + 10, 0xffu16);
            mem.write(TABLE + 12, 0x60u16);
            mem.write(TABLE + 14, 0u16);
            mem.write(TABLE + 16, 0x100u32);
            for id in 0..=0xffu32 {
                mem.write(CMD_BASE + id * 0x60 + 0x18, 4u8);
            }
            for (cmd, cat) in CATEGORIES {
                mem.write(CMD_BASE + u32::from(cmd & 0xfff) * 0x60 + 0x18, *cat);
            }
            for chr in 0..u32::from(OWNERS) {
                mem.write(PLY_SAVE + chr * PLY_SAVE_SIZE + 0x20, 99u32);
            }
            mem.write(ITEM_WINDOW, LIST_W);
            mem.write(LIST_W + 0x3a, 9u16);
            Self { mem, list_calls: 0, help_calls: 0 }
        }

        fn learn(&mut self, chr: u8, cmd: u16) {
            ffx_battle::ability::bridge::ms_set_save_command(&mut self.mem, u32::from(chr), u32::from(cmd), 1);
        }

        fn forget(&mut self, chr: u8, cmd: u16) {
            ffx_battle::ability::bridge::ms_set_save_command(&mut self.mem, u32::from(chr), u32::from(cmd), 0);
        }

        fn entries(&mut self) -> Vec<StatusEntry> {
            status_entries(self)
        }

        /// The command ids the game's own `MenuAbility_RefreshList` put in the page's list.
        fn page_list(&mut self) -> Vec<u16> {
            let rows = self.mem.read::<u32>(MENU_ITEM_ROWS);
            (0..rows).map(|i| self.mem.read::<u16>(MENU_ITEM_LIST + 4 * i)).collect()
        }

        fn snapshot(&self) -> Vec<u8> {
            let mut out = Vec::new();
            for a in (PLY_SAVE..PLY_SAVE + u32::from(OWNERS) * PLY_SAVE_SIZE).chain(SAVE_DATA_BASE..SAVE_DATA_BASE + 0x4000) {
                out.push(self.mem.read::<u8>(a));
            }
            out
        }
    }

    impl CuratorBackend for MemCurator {
        fn read_u8(&mut self, addr: u32) -> u8 {
            self.mem.read(addr)
        }
        fn read_u16(&mut self, addr: u32) -> u16 {
            self.mem.read(addr)
        }
        fn read_u32(&mut self, addr: u32) -> u32 {
            self.mem.read(addr)
        }
        fn write_u16(&mut self, addr: u32, v: u16) {
            self.mem.write(addr, v);
        }
        fn write_u32(&mut self, addr: u32, v: u32) {
            self.mem.write(addr, v);
        }
        fn status_records(&mut self) -> u32 {
            ffx_battle::menu::bridge::ms_menu_status_num(&mut self.mem, 0, 0)
        }
        fn command_record(&mut self, cmd: u16) -> u32 {
            CMD_BASE + u32::from(cmd & 0xfff) * 0x60
        }
        fn set_save_command(&mut self, chr: u8, cmd: u16, on: bool) -> Result<(), String> {
            ffx_battle::ability::bridge::ms_set_save_command(&mut self.mem, u32::from(chr), u32::from(cmd), u32::from(on));
            Ok(())
        }
        fn refresh_list(&mut self, chr: u8) -> Result<(), String> {
            ffx_menu::tk::bridge::menu_ability_refresh_list(&mut self.mem, u32::from(chr));
            self.list_calls += 1;
            Ok(())
        }
        fn refresh_help(&mut self, _window: u32) -> Result<(), String> {
            self.help_calls += 1;
            Ok(())
        }
    }

    struct MapSource(HashMap<u32, u8>);

    impl MapSource {
        fn field_ready() -> Self {
            use crate::map_jump::{BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE};
            let mut m = Self(HashMap::new());
            m.u32(CURRENT_MAP, 258);
            m.u8(BATTLE, 0);
            m.u8(BATTLE_PENDING, 0);
            m.u32(MENU_ACTIVE_MASK, 0);
            m.u32(MENU_RESERVE, u32::MAX);
            m.u32(SPHERE_GRID_RUNNING, 0);
            m.u32(SAVE_MACHINE_STATE, 0);
            m.u32(SAVE_SCREEN_STATE, 0);
            m.u32(SAVE_SCREEN_IS_SAVE, 0);
            m.u32(JUMP_REQUEST, 0);
            m.u32(MENU_ENABLED_GLOBAL, 1);
            m.u8(CTRL_WORKS, 0x03);
            m.u8(CTRL_WORKS + 1, 0x10);
            m.u8(CTRL_WORKS + 2, 0x00);
            m.u8(CTRL_WORKS + 3, 0x00);
            m.u32(MENU_SLOT_ABILITY, REC);
            m.u32(REC + 0x1c, CTRL_LIST);
            m
        }
        /// The Triangle menu with the Abilities page (slot 2) up and its list waiting.
        fn page() -> Self {
            let mut m = Self::field_ready();
            m.u32(crate::map_jump::MENU_ACTIVE_MASK, 0x2 | ABILITY_BIT);
            m
        }
        fn u8(&mut self, a: u32, v: u8) {
            self.0.insert(a, v);
        }
        fn u32(&mut self, a: u32, v: u32) {
            for (i, b) in v.to_le_bytes().into_iter().enumerate() {
                self.0.insert(a + i as u32, b);
            }
        }
    }

    impl Source for MapSource {
        fn read(&self, addr: u32, out: &mut [u8]) -> bool {
            for (i, slot) in out.iter_mut().enumerate() {
                let Some(&b) = self.0.get(&(addr + i as u32)) else {
                    return false;
                };
                *slot = b;
            }
            true
        }
    }

    // ---- the game state class -----------------------------------------------------------------------------------

    #[test]
    fn gate_allows_free_field_and_the_abilities_list_only() {
        use crate::map_jump::{
            ATTRACT_MAP, BATTLE, BATTLE_PENDING, CURRENT_MAP, JUMP_REQUEST, MENU_ACTIVE_MASK, MENU_RESERVE,
            OPENING_MAP, TITLE_MAP,
        };
        assert_eq!(gate(&MapSource::field_ready()), None);
        assert_eq!(gate(&MapSource::page()), None);
        assert_eq!(gate(&MapSource(HashMap::new())), Some("the game is not running"));

        for m_id in [0, TITLE_MAP, OPENING_MAP, ATTRACT_MAP] {
            let mut s = MapSource::field_ready();
            s.u32(CURRENT_MAP, m_id);
            assert_eq!(gate(&s), Some("no game is loaded"), "map {m_id}");
        }
        for addr in [BATTLE, BATTLE_PENDING] {
            for s in [MapSource::field_ready(), MapSource::page()] {
                let mut s = s;
                s.u8(addr, 1);
                assert_eq!(gate(&s), Some("not in battle"), "address {addr:#x}");
            }
        }
        for s in [MapSource::field_ready(), MapSource::page()] {
            let mut s = s;
            s.u32(SPHERE_GRID_RUNNING, 1);
            assert_eq!(gate(&s), Some("not while the sphere grid is open"));
        }
        for machine in (1..=6).chain(0xb..=0x11).chain(0x15..=0x1b) {
            for s in [MapSource::field_ready(), MapSource::page()] {
                let mut s = s;
                s.u32(SAVE_MACHINE_STATE, machine);
                assert_eq!(
                    gate(&s),
                    Some("not while the save screen is open or a save is written or loaded"),
                    "save machine {machine:#x}"
                );
            }
        }
        for s in [MapSource::field_ready(), MapSource::page()] {
            let mut s = s;
            s.u32(SAVE_SCREEN_STATE, 1);
            s.u32(SAVE_SCREEN_IS_SAVE, 1);
            assert_eq!(gate(&s), Some("not while the save screen is open or a save is written or loaded"));
            s.u32(SAVE_SCREEN_IS_SAVE, 0);
            assert_eq!(gate(&s), None, "a load screen does not write the block");
        }
        for s in [MapSource::field_ready(), MapSource::page()] {
            let mut s = s;
            s.u32(JUMP_REQUEST, 1);
            assert_eq!(gate(&s), Some("not during a room change"));
        }

        // any other game menu, or one about to open
        let mut s = MapSource::field_ready();
        s.u32(MENU_ACTIVE_MASK, 0x1);
        assert_eq!(gate(&s), Some("not while a game menu is open"));
        let mut s = MapSource::field_ready();
        s.u32(MENU_RESERVE, 0);
        assert_eq!(gate(&s), Some("not while a game menu is open"));

        // the Abilities page in any state but its list waiting (opening, the target window, leaving)
        for ctrl in [0, 1, 2, 3, 5, 7, 0xb, 0x12] {
            let mut s = MapSource::page();
            s.u32(REC + 0x1c, ctrl);
            assert_eq!(gate(&s), Some("not while the Abilities list is not waiting"), "state {ctrl}");
        }
        let mut s = MapSource::page();
        s.u32(MENU_SLOT_ABILITY, 0);
        assert_eq!(gate(&s), Some("not while the Abilities list is not waiting"));

        // cutscenes and scripted locks with no game menu open
        let mut s = MapSource::field_ready();
        s.u32(MENU_ENABLED_GLOBAL, 0);
        assert_eq!(gate(&s), Some("not during a cutscene or while the menu is locked"));
        for (offset, value) in [(0, 0x01), (0, 0x02), (1, 0x00), (1, 0x04), (1, 0x14), (2, 0x20), (3, 0x01), (3, 0x80)] {
            let mut s = MapSource::field_ready();
            s.u8(CTRL_WORKS + offset, value);
            assert_eq!(
                gate(&s),
                Some("not during a cutscene or while the menu is locked"),
                "ctrl+{offset} = {value:#x}"
            );
        }
        // the page's own list state is the proof there: a locked field menu cannot be up
        let mut s = MapSource::page();
        s.u32(MENU_ENABLED_GLOBAL, 0);
        assert_eq!(gate(&s), None);
    }

    // ---- the refusal classes ------------------------------------------------------------------------------------

    #[test]
    fn unlearn_refuses_what_the_story_needs() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        // the basic battle commands and anything else no list of the owner holds
        for cmd in [0x3000, 0x3001, 0x3002, 0x3003, 0x3004, 0x3005, 0x3008, 0x3054, 0x3123] {
            b.learn(0, cmd);
            b.learn(8, cmd);
            assert_eq!(unlearn_refusal(&mut b, &entries, 0, cmd), Some(REFUSE_NOT_LISTED), "Tidus {cmd:#x}");
            assert_eq!(unlearn_refusal(&mut b, &entries, 8, cmd), Some(REFUSE_NOT_LISTED), "aeon {cmd:#x}");
            assert_eq!(
                apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd, learned: false }, None).unwrap_err(),
                REFUSE_NOT_LISTED
            );
            assert!(learned(&mut b, 0, cmd) && learned(&mut b, 8, cmd), "the bits stay");
        }
        // one character's ability is not another's: Tidus's own Overdrive list is not an aeon's
        b.learn(0, 0x3060);
        b.learn(0, 0x3061);
        assert_eq!(unlearn_refusal(&mut b, &entries, 1, 0x3060), Some(REFUSE_NOT_LISTED));
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3060), None);
        // no save record
        for chr in [OWNERS, OWNERS + 1, 200] {
            assert_eq!(unlearn_refusal(&mut b, &entries, chr, 0x3006), Some(REFUSE_OWNER), "owner {chr}");
        }
    }

    #[test]
    fn unlearn_refuses_overdrive_modes() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x3006, 0x3007, 0x305a, 0x3016, 0x3017, 0x3041, 0x3042] {
            b.learn(1, cmd);
        }
        assert!(overdrive_mode(&mut b, 0x3016) && overdrive_mode(&mut b, 0x3017));
        assert!(!overdrive_mode(&mut b, 0x3006));
        for cmd in [0x3016, 0x3017] {
            assert_eq!(unlearn_refusal(&mut b, &entries, 1, cmd), Some(REFUSE_OVERDRIVE_MODE), "{cmd:#x}");
            assert_eq!(
                apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 1, cmd, learned: false }, None).unwrap_err(),
                REFUSE_OVERDRIVE_MODE
            );
            assert!(learned(&mut b, 1, cmd));
        }
        // an Overdrive mode outside the page's lists is refused as unlisted first
        assert_eq!(unlearn_refusal(&mut b, &entries, 1, 0x3021), Some(REFUSE_NOT_LISTED));
    }

    #[test]
    fn unlearn_refuses_a_characters_only_command_in_a_group() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        // two skills: either can go, the last one cannot
        b.learn(0, 0x3006);
        b.learn(0, 0x3007);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3006), None);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3007), None);
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3006, learned: false }, None).is_ok());
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3007), Some(REFUSE_ONLY_IN_GROUP));
        assert_eq!(
            apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3007, learned: false }, None).unwrap_err(),
            REFUSE_ONLY_IN_GROUP
        );
        assert!(learned(&mut b, 0, 0x3007));

        // the one white spell, and a third skill learned later, do not change the skill group's last one
        b.learn(0, 0x302b);
        b.learn(0, 0x305a);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x302b), Some(REFUSE_ONLY_IN_GROUP));
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3007), Some(REFUSE_ONLY_IN_GROUP));
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x305a), None);

        // another member's skills are their own group: Tidus's last skill is not Yuna's
        b.learn(1, 0x3006);
        b.learn(1, 0x3007);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3007), Some(REFUSE_ONLY_IN_GROUP));
        assert_eq!(unlearn_refusal(&mut b, &entries, 1, 0x3006), None);

        // the character's own list (Overdrive techniques) is a group too
        b.learn(0, 0x3060);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3060), Some(REFUSE_ONLY_IN_GROUP));
        b.learn(0, 0x3061);
        assert_eq!(unlearn_refusal(&mut b, &entries, 0, 0x3060), None);
    }

    #[test]
    fn unlearn_refuses_an_aeons_only_command_in_a_group() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        b.learn(8, 0x30cc);
        b.learn(8, 0x30cd);
        b.learn(8, 0x30ce);
        // group 1 holds one command: it can never go
        assert_eq!(unlearn_refusal(&mut b, &entries, 8, 0x30cc), Some(REFUSE_ONLY_IN_GROUP));
        // group 2 holds two: one can go, then the other cannot
        assert_eq!(unlearn_refusal(&mut b, &entries, 8, 0x30cd), None);
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 8, cmd: 0x30cd, learned: false }, None).is_ok());
        assert_eq!(unlearn_refusal(&mut b, &entries, 8, 0x30ce), Some(REFUSE_ONLY_IN_GROUP));
        assert_eq!(
            apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 8, cmd: 0x30cc, learned: false }, None).unwrap_err(),
            REFUSE_ONLY_IN_GROUP
        );
        assert!(learned(&mut b, 8, 0x30cc) && learned(&mut b, 8, 0x30ce) && !learned(&mut b, 8, 0x30cd));
    }

    #[test]
    fn unlearn_refuses_kimahris_starting_rages() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x3068, 0x3069, 0x306a] {
            b.learn(3, cmd);
        }
        assert_eq!(unlearn_refusal(&mut b, &entries, 3, 0x3068), Some(REFUSE_STARTING_RAGE));
        assert_eq!(unlearn_refusal(&mut b, &entries, 3, 0x3069), Some(REFUSE_STARTING_RAGE));
        assert_eq!(unlearn_refusal(&mut b, &entries, 3, 0x306a), None);
        for cmd in [0x3068, 0x3069] {
            assert_eq!(
                apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 3, cmd, learned: false }, None).unwrap_err(),
                REFUSE_STARTING_RAGE
            );
            assert!(learned(&mut b, 3, cmd));
        }
        // and with a Rage learned by Lancet on top, the starting ones still stay
        b.learn(3, 0x306b);
        assert_eq!(unlearn_refusal(&mut b, &entries, 3, 0x3068), Some(REFUSE_STARTING_RAGE));
        assert_eq!(unlearn_refusal(&mut b, &entries, 3, 0x306b), None);
    }

    #[test]
    fn unlearn_of_a_shared_command_keeps_every_owners_group() {
        let mut b = MemCurator::new();
        let entries = b.entries();
        for cmd in [0x30e5, 0x30e7, 0x30e9, 0x30ea] {
            b.learn(0x0f, cmd);
        }
        assert!(learned(&mut b, 0x10, 0x30ea) && learned(&mut b, 0x11, 0x30ea), "one bit for the three sisters");
        // every sister's group 2 has two learned commands
        for chr in [0x0f, 0x10, 0x11] {
            assert_eq!(unlearn_refusal(&mut b, &entries, chr, 0x30ea), None, "sister {chr:#x}");
        }
        let ok = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0x0f, cmd: 0x30ea, learned: false }, None).unwrap();
        assert_eq!(ok["also"], json!([0x10, 0x11]));
        assert_eq!(ok["shared"], true);
        assert!(!learned(&mut b, 0x10, 0x30ea) && !learned(&mut b, 0x11, 0x30ea));
        // learned again for one sister: all three have it
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0x10, cmd: 0x30ea, learned: true }, None).is_ok());
        assert!(learned(&mut b, 0x0f, 0x30ea) && learned(&mut b, 0x11, 0x30ea));

        // Cindy's other command goes: then the shared one is her group's last, so it stays for all three
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0x0f, cmd: 0x30e5, learned: false }, None).is_ok());
        for chr in [0x0f, 0x10, 0x11] {
            assert_eq!(unlearn_refusal(&mut b, &entries, chr, 0x30ea), Some(REFUSE_ONLY_IN_GROUP), "sister {chr:#x}");
        }
        // Sandy keeps two, so asking for her group is not the problem: the rule is per owner
        assert_eq!(learned_in(&mut b, &entries, 0x10, ListRef { kind: 0x10, sub: 2 }), 2);
        assert_eq!(learned_in(&mut b, &entries, 0x0f, ListRef { kind: 0x0f, sub: 2 }), 1);
    }

    #[test]
    fn learn_again_is_allowed_for_every_listed_ability() {
        let mut b = MemCurator::new();
        // what the rules refuse to unlearn can still be asked for (it is already there: nothing changes)
        b.learn(0, 0x3006);
        b.learn(0, 0x3007);
        b.learn(0, 0x3016);
        b.learn(3, 0x3068);
        for (chr, cmd) in [(0, 0x3016), (3, 0x3068), (0, 0x3007)] {
            let same = apply_edit(&mut b, &CuratorEdit::SetAbility { chr, cmd, learned: true }, None).unwrap();
            assert_eq!(same["changed"], false);
            assert_eq!(same["learned_before"], true);
        }
        // an unlearned ability comes back
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3006, learned: false }, None).is_ok());
        let back = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3006, learned: true }, None).unwrap();
        assert_eq!(back["learned_before"], false);
        assert_eq!(back["learned_after"], true);
        assert_eq!(back["changed"], true);
        assert!(learned(&mut b, 0, 0x3006));
        // a bit cleared behind the mod's back comes back too, whatever the unlearn rules say
        b.forget(0, 0x3016);
        b.forget(3, 0x3068);
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3016, learned: true }, None).is_ok());
        assert!(apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 3, cmd: 0x3068, learned: true }, None).is_ok());
        // but nothing outside the owner's lists is ever granted
        assert_eq!(
            apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3000, learned: true }, None).unwrap_err(),
            REFUSE_NOT_LISTED
        );
        assert!(!learned(&mut b, 0, 0x3000));
    }

    // ---- the edit ----------------------------------------------------------------------------------------------

    #[test]
    fn apply_writes_only_the_one_bit_and_reports_the_group() {
        let mut b = MemCurator::new();
        for cmd in [0x3006, 0x3007, 0x305a, 0x302b] {
            b.learn(2, cmd);
        }
        for cmd in [0x3006, 0x3007] {
            b.learn(0, cmd);
        }
        let before = b.snapshot();
        let (addr, mask) = command_bit(2, 0x3006).unwrap();
        let ok = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 2, cmd: 0x3006, learned: false }, None).unwrap();
        assert_eq!(ok["ok"], true);
        assert_eq!(ok["op"], "set_ability");
        assert_eq!(ok["chr"], 2);
        assert_eq!(ok["cmd"], 0x3006);
        assert_eq!(ok["learned_before"], true);
        assert_eq!(ok["learned_after"], false);
        assert_eq!(ok["changed"], true);
        assert_eq!(ok["shared"], false);
        assert_eq!(ok["also"], json!([]));
        assert_eq!(ok["category"], 3);
        assert_eq!(ok["grid_taught"], false);
        assert_eq!(ok["group"], json!({ "kind": 0x40, "sub": 0, "label": "skill" }));
        assert_eq!(ok["group_learned_before"], 3);
        assert_eq!(ok["group_learned_after"], 2);
        assert_eq!(ok["page_refreshed"], false);
        assert_eq!(ok["rows_before"], 0);
        assert_eq!(ok["rows_after"], 0);

        let after = b.snapshot();
        let changed: Vec<usize> = before.iter().zip(&after).enumerate().filter(|(_, (x, y))| x != y).collect::<Vec<_>>().into_iter().map(|(i, _)| i).collect();
        assert_eq!(changed.len(), 1, "one byte differs: {changed:?}");
        let ply_len = u32::from(OWNERS) * PLY_SAVE_SIZE;
        let at = if (changed[0] as u32) < ply_len { PLY_SAVE + changed[0] as u32 } else { SAVE_DATA_BASE + changed[0] as u32 - ply_len };
        assert_eq!(at & !1, addr & !1, "the learned word of that character and command");
        assert_eq!(before[changed[0]] & (mask as u8), 0);
        assert_eq!(after[changed[0]] & (mask as u8), mask as u8);
        assert!(!learned(&mut b, 2, 0x3006));
        assert!(learned(&mut b, 0, 0x3006), "another character's bit is untouched");

        // a grid-taught skill says so, and asking twice changes nothing the second time
        let grid = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 2, cmd: 0x305a, learned: false }, None).unwrap();
        assert_eq!(grid["grid_taught"], true);
        let again = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 2, cmd: 0x305a, learned: false }, None).unwrap();
        assert_eq!(again["changed"], false);
        assert_eq!(again["learned_before"], false);
        assert_eq!(again["group_learned_before"], 1);
        assert_eq!(again["group_learned_after"], 1);
    }

    #[test]
    fn apply_refreshes_the_open_page_and_keeps_the_cursor_on_a_row() {
        let mut b = MemCurator::new();
        for cmd in [0x3006, 0x3007, 0x305a, 0x3016, 0x3017, 0x3041, 0x3042] {
            b.learn(0, cmd);
        }
        b.refresh_list(0).unwrap();
        assert_eq!(b.page_list(), vec![0x3006, 0x3007, 0x305a, 0x3016, 0x3017, 0x3041, 0x3042]);
        // the cursor on the last row (row 3, column 0), the top line far below it
        b.mem.write(LIST_W + 0x48, 3u16);
        b.mem.write(LIST_W + 0x58, 0u32);
        b.mem.write(LIST_W + 0x32, 3u16);
        b.mem.write(LIST_W + 0x34, 3u16);
        b.mem.write(LIST_W + 0x30, 4u16);
        b.mem.write(LIST_W + 0x94, 7u16);
        let calls = b.list_calls;

        let ok = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3042, learned: false }, Some(0)).unwrap();
        assert_eq!(ok["page_refreshed"], true);
        assert_eq!(ok["rows_before"], 7);
        assert_eq!(ok["rows_after"], 6);
        assert_eq!(b.list_calls, calls + 1, "the game's own MenuAbility_RefreshList rebuilt the list");
        assert_eq!(b.page_list(), vec![0x3006, 0x3007, 0x305a, 0x3016, 0x3017, 0x3041]);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x30), 3, "(rows + 1) / 2 lines");
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x94), 6);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x48), 2, "the last row, left column");
        assert_eq!(b.mem.read::<u32>(LIST_W + 0x58), 0);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x32), 2, "the top line follows the cursor down");
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x34), 2);
        assert_eq!(b.help_calls, 1, "the help text is refreshed once");

        // a cursor that still points at a row is left alone; the page of another character is not touched
        b.mem.write(LIST_W + 0x48, 1u16);
        b.mem.write(LIST_W + 0x58, 1u32);
        let other = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x3041, learned: false }, Some(1)).unwrap();
        assert_eq!(other["page_refreshed"], false);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x48), 1);
        assert_eq!(b.mem.read::<u32>(LIST_W + 0x58), 1);

        // the last row of a full column pair: the cursor moves to the left column of the last row
        b.mem.write(LIST_W + 0x48, 3u16);
        b.mem.write(LIST_W + 0x58, 1u32);
        let last = apply_edit(&mut b, &CuratorEdit::SetAbility { chr: 0, cmd: 0x305a, learned: false }, Some(0)).unwrap();
        assert_eq!(last["rows_after"], 4);
        assert_eq!(b.mem.read::<u16>(LIST_W + 0x48), 1);
        assert_eq!(b.mem.read::<u32>(LIST_W + 0x58), 1);
    }

    #[test]
    fn parse_edit_validates_inputs() {
        assert_eq!(
            parse_edit(r#"{"op":"set_ability","chr":3,"cmd":12312,"learned":false}"#),
            Ok(CuratorEdit::SetAbility { chr: 3, cmd: 0x3018, learned: false })
        );
        assert_eq!(
            parse_edit(r#"{"op":"set_ability","chr":17,"cmd":12490,"learned":true}"#),
            Ok(CuratorEdit::SetAbility { chr: 17, cmd: 0x30ca, learned: true })
        );
        for bad in [
            "not json",
            r#"{"chr":0,"cmd":12312,"learned":false}"#,
            r#"{"op":"set_ronso_rage","chr":0,"cmd":12312,"learned":false}"#,
            r#"{"op":"set_ability","chr":18,"cmd":12312,"learned":false}"#,
            r#"{"op":"set_ability","chr":-1,"cmd":12312,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"cmd":12287,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"cmd":16384,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"cmd":12312}"#,
            r#"{"op":"set_ability","chr":0,"cmd":12312,"learned":"no"}"#,
            r#"{"op":"set_ability","cmd":12312,"learned":false}"#,
            r#"{"op":"set_ability","chr":0,"learned":false}"#,
        ] {
            assert!(parse_edit(bad).is_err(), "{bad}");
        }
    }

    // ---- the read-only sections ---------------------------------------------------------------------------------

    fn page_with(chr: u8, rows: &[(u16, u8)], cursor: (i16, u8)) -> AbilitiesState {
        let mut s = AbilitiesState { flags: FLAG_OPEN | FLAG_LIST_READY, chr, rows: rows.len() as u16, cursor_row: cursor.0, column: cursor.1, ..AbilitiesState::default() };
        for (i, (id, cat)) in rows.iter().enumerate() {
            s.row[i] = Row { id: *id, category: *cat, ..Row::default() };
        }
        s
    }

    #[test]
    fn sections_describe_the_selection_and_the_characters_lists() {
        let mut b = MemCurator::new();
        for cmd in [0x3006, 0x3007, 0x305a, 0x3016] {
            b.learn(0, cmd);
        }
        let shut = read_section(&mut b, &AbilitiesState::default(), "selection").unwrap();
        assert_eq!(shut["page_open"], false);
        assert_eq!(shut["cmd"], Value::Null);
        assert_eq!(shut["can_unlearn"], false);

        // the cursor on row 1, column 0 of three rows: the third ability
        let page = page_with(0, &[(0x3006, 3), (0x3007, 3), (0x305a, 3)], (1, 0));
        let sel = read_section(&mut b, &page, "selection").unwrap();
        assert_eq!(sel["page_open"], true);
        assert_eq!(sel["list_ready"], true);
        assert_eq!(sel["chr"], 0);
        assert_eq!(sel["rows"], 3);
        assert_eq!(sel["cursor"], 2);
        assert_eq!(sel["cmd"], 0x305a);
        assert_eq!(sel["learned"], true);
        assert_eq!(sel["can_unlearn"], true);
        assert_eq!(sel["refuse"], Value::Null);
        assert_eq!(sel["shared"], false);

        // an Overdrive mode under the cursor, a shared command, and one that is not learned
        let modes = page_with(0, &[(0x3016, 0x0e), (0x3017, 0x0e)], (0, 1));
        let sel = read_section(&mut b, &modes, "selection").unwrap();
        assert_eq!(sel["cmd"], 0x3017);
        assert_eq!(sel["can_unlearn"], false);
        assert_eq!(sel["refuse"], REFUSE_OVERDRIVE_MODE);
        let shared = page_with(3, &[(0x3068, 4), (0x3069, 4), (0x306a, 4)], (1, 0));
        let sel = read_section(&mut b, &shared, "selection").unwrap();
        assert_eq!(sel["cmd"], 0x306a);
        assert_eq!(sel["shared"], true);
        assert_eq!(sel["learned"], false);
        assert_eq!(sel["refuse"], REFUSE_NOT_LEARNED);
        let last = page_with(0, &[(0x3006, 3)], (0, 0));
        b.forget(0, 0x3007);
        b.forget(0, 0x305a);
        let sel = read_section(&mut b, &last, "selection").unwrap();
        assert_eq!(sel["cmd"], 0x3006);
        assert_eq!(sel["refuse"], REFUSE_ONLY_IN_GROUP);

        // one character: the page's four lists and its own
        let me = read_section(&mut b, &AbilitiesState::default(), "character:0").unwrap();
        assert_eq!(me["chr"], 0);
        assert_eq!(me["page_lists"], true);
        let lists = me["lists"].as_array().unwrap();
        let labels: Vec<&str> = lists.iter().map(|l| l["label"].as_str().unwrap()).collect();
        assert_eq!(labels, vec!["skill", "special", "black", "white", "own"]);
        assert_eq!(lists[0]["kind"], 0x40);
        assert_eq!(lists[0]["total"], 3);
        assert_eq!(lists[0]["learned"], 1);
        let rows = lists[0]["commands"].as_array().unwrap();
        assert_eq!(rows[0]["cmd"], 0x3006);
        assert_eq!(rows[0]["learned"], true);
        assert_eq!(rows[0]["can_unlearn"], false);
        assert_eq!(rows[0]["refuse"], REFUSE_ONLY_IN_GROUP);
        assert_eq!(rows[0]["grid_taught"], false);
        assert_eq!(rows[1]["cmd"], 0x3007);
        assert_eq!(rows[1]["learned"], false);
        assert_eq!(rows[1]["refuse"], REFUSE_NOT_LEARNED);
        assert_eq!(rows[2]["cmd"], 0x305a);
        assert_eq!(rows[2]["grid_taught"], true);
        assert_eq!(lists[1]["commands"][0]["overdrive_mode"], true);
        assert_eq!(lists[1]["commands"][0]["refuse"], REFUSE_OVERDRIVE_MODE);

        // an aeon: its own lists only
        let aeon = read_section(&mut b, &AbilitiesState::default(), "character:8").unwrap();
        assert_eq!(aeon["page_lists"], false);
        let lists = aeon["lists"].as_array().unwrap();
        assert_eq!(lists.len(), 2);
        assert_eq!(lists[0]["label"], "aeon");
        assert_eq!((lists[0]["kind"].as_u64(), lists[0]["sub"].as_u64()), (Some(8), Some(1)));
        assert_eq!(lists[0]["commands"][0]["shared"], true);

        assert!(read_section(&mut b, &AbilitiesState::default(), "character:18").is_err());
        assert!(read_section(&mut b, &AbilitiesState::default(), "character:x").is_err());
        assert!(read_section(&mut b, &AbilitiesState::default(), "party").is_err());
    }

    #[test]
    fn command_bit_matches_the_games_own_get_and_set() {
        let mut b = MemCurator::new();
        for chr in 0..OWNERS {
            for cmd in [0x3000u16, 0x3006, 0x305e, 0x305f, 0x3060, 0x3068, 0x3073, 0x30b7, 0x30ca, 0x30ea, 0x3fff] {
                let game = |m: &mut VecMem| ffx_battle::save::bridge::ms_get_save_command(m, i32::from(chr), u32::from(cmd));
                assert_eq!(game(&mut b.mem), 0, "chr {chr} cmd {cmd:#x} starts clear");
                let (addr, mask) = command_bit(chr, cmd).unwrap();
                b.mem.write(addr, b.mem.read::<u16>(addr) | mask);
                assert_eq!(game(&mut b.mem), 1, "chr {chr} cmd {cmd:#x} set through the address");
                assert!(learned(&mut b, chr, cmd));
                b.mem.write(addr, b.mem.read::<u16>(addr) & !mask);
                assert_eq!(game(&mut b.mem), 0);

                b.learn(chr, cmd);
                assert_eq!(game(&mut b.mem), 1, "chr {chr} cmd {cmd:#x} set through MsSetSaveCommand");
                assert_eq!(b.mem.read::<u16>(addr) & mask, mask);
                b.forget(chr, cmd);
                assert_eq!(game(&mut b.mem), 0);
                assert!(!learned(&mut b, chr, cmd));
            }
        }
        assert_eq!(command_bit(0, 0x2fff), None);
        assert_eq!(command_bit(0, 0x4000), None);
        // the shared words are the save block's own: Kimahri's first Rage is save+0x3d6d bit 0
        assert_eq!(command_bit(3, 0x3068), Some((SAVE_DATA_BASE + 0x3d6d, 1)));
        assert_eq!(command_bit(3, 0x3073), Some((SAVE_DATA_BASE + 0x3d6e, 8)));
    }

    // ---- the shipped data ---------------------------------------------------------------------------------------

    #[test]
    fn shipped_lists_match_the_rules_classes() {
        let Some(dir) = crate::test_support::game_dir("ability_curator::shipped_lists_match_the_rules_classes") else {
            return;
        };
        let importer = ffx_import::Importer::open(&dir).expect("open game archive");
        let status = ffx_kernel::Table::parse(
            &importer.read("ffx_ps2/ffx/master/jppc/battle/kernel/st_number.bin").expect("read st_number.bin"),
        )
        .expect("parse st_number.bin");
        let commands = ffx_kernel::Table::parse(
            &importer.read("ffx_ps2/ffx/master/new_uspc/battle/kernel/command.bin").expect("read command.bin"),
        )
        .expect("parse command.bin");
        let mut entries = Vec::new();
        for id in status.ids() {
            let Some(rec) = status.record(id) else { continue };
            if rec.len() < 4 {
                continue;
            }
            if rec[0] == STATUS_END {
                break;
            }
            entries.push(StatusEntry { kind: rec[0], sub: rec[1], cmd: u16::from_le_bytes([rec[2], rec[3]]) });
        }
        let category = |cmd: u16| commands.record(cmd & 0xfff).map(|r| r[0x18]);
        let cmds = |kind: u8, sub: u8| list_commands(&entries, ListRef { kind, sub });

        // the Abilities page's four lists: 82 per-character commands, no overlaps
        let (skills, modes, black, white) = (cmds(0x40, 0), cmds(0x41, 0), cmds(0x44, 0), cmds(0x45, 0));
        assert_eq!((skills.len(), modes.len(), black.len(), white.len()), (22, 22, 19, 22));
        let page: Vec<u16> = skills.iter().chain(&modes).chain(&black).chain(&white).copied().collect();
        let mut unique = page.clone();
        unique.sort_unstable();
        unique.dedup();
        assert_eq!(unique.len(), page.len(), "no command is in two page lists");
        assert!(page.iter().all(|&c| c >= COMMAND_FIRST && c < SHARED_FIRST), "page abilities are per-character bits");
        assert!(skills.iter().all(|&c| category(c) == Some(3)));
        assert!(modes.iter().all(|&c| category(c) == Some(OVERDRIVE_MODE_CATEGORY)), "the Special tab is Overdrive modes");
        assert!(black.iter().all(|&c| category(c) == Some(1)));
        assert!(white.iter().all(|&c| category(c) == Some(2)));

        // what the story needs is in no ability list: the basic battle commands
        let ability: Vec<u16> = (0..OWNERS)
            .flat_map(|o| owner_lists(&entries, o))
            .flat_map(|l| list_commands(&entries, l))
            .collect();
        for cmd in 0x3000..=0x3005 {
            assert!(!ability.contains(&cmd), "basic command {cmd:#x} is in no ability list");
        }
        for cmd in 0x3001..=0x3005 {
            assert!(!entries.iter().any(|e| e.cmd == cmd), "basic command {cmd:#x} is in no list at all");
        }
        // the fixed battle commands (sub 0x48): one per character, none of them an ability
        for e in &entries {
            if e.sub != FIXED_COMMAND_SUB {
                continue;
            }
            let list = ListRef { kind: e.kind, sub: e.sub };
            assert_eq!(list_commands(&entries, list), vec![e.cmd], "fixed command list {:#x}/{:#x}", e.kind, e.sub);
            assert!(!ability.contains(&e.cmd), "fixed command {:#x} is no ability", e.cmd);
            assert!(e.kind < PARTY_MEMBERS, "fixed command {:#x} belongs to a party member", e.cmd);
        }
        // every listed command has a record, and every list is a command list
        for e in &entries {
            assert!(category(e.cmd).is_some(), "command {:#x} has a record", e.cmd);
        }

        // Kimahri's Ronso Rages, the first two of them his starting ones
        assert_eq!(cmds(3, 0), (0x3068..=0x3073).collect::<Vec<u16>>());
        assert!(is_starting_ronso_rage(0x3068) && is_starting_ronso_rage(0x3069));

        // party members' own lists are shared commands (Overdrive techniques); so are the aeons'
        for chr in 0..PARTY_MEMBERS {
            assert!(!cmds(chr, 0).is_empty(), "party member {chr} has an own list");
            assert!(cmds(chr, 0).iter().all(|&c| c >= SHARED_FIRST));
        }
        for aeon in AEON_FIRST..OWNERS {
            let lists = owner_lists(&entries, aeon);
            assert!(!lists.is_empty(), "aeon {aeon} has lists");
            for l in lists {
                assert!(list_commands(&entries, l).iter().all(|&c| c >= SHARED_FIRST));
            }
        }
        // the three Magus Sisters share one command
        assert!(cmds(0x0f, 2).contains(&0x30ea) && cmds(0x10, 2).contains(&0x30ea) && cmds(0x11, 2).contains(&0x30ea));

        // what the page shows a party member: the four lists and the own one
        let tidus = owner_lists(&entries, 0);
        assert!(PAGE_KINDS.iter().all(|&k| tidus.contains(&ListRef { kind: k, sub: 0 })));
        assert!(tidus.contains(&ListRef { kind: 0, sub: 0 }));
        assert_eq!(owner_lists(&entries, 8).len(), 2);
    }
}
